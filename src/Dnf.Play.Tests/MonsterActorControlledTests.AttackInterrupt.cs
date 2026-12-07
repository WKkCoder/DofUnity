using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 R4:出招途中被控住(冰冻、眩晕)的怪物,这一招被打断(N-14 静态读码:被控的攻击者被打断)。规则:
/// (1) 受控的第一步里,阶段从出招换成站立(走受击打断出招的同一条路径),阶段计时回 0、AI 时钟这一步没走、出招次数(<see cref="MonsterActor.SwingNumber"/>)不变——不算出完招、也不是新的一招;
/// (2) 受控期间怪物停在这个站立的起点,一个字段也不变;
/// (3) 不进攻击冷却:受控到期之后的第一步在站立里重新决定,新的一招从阶段计时 0 起、出招次数加 1(对照:自己出完招的怪物要等冷却);
/// (4) 只有真的挂上受控状态才打断:掷骰没中、等级为 0、被抗性挡下的槽什么也不改变,怪物与没挨过这一下的对照逐步相同;
/// (5) 只有受控打断出招:命中停顿只定住(出招程序与阶段计时整段停、到期接着走),受击硬直里的怪物不变;
/// (6) 与命中停顿重叠时仍在受控的第一步打断,定住的时长仍是两者的并集。
/// 房间与夹具同 <see cref="MonsterActorControlledTests"/>:主角站在 (300, 100) 不动,怪物摆在 x = 400,走到离主角约 69 像素处(第 15 步前后)出招,出招动画放 100 多毫秒以上。
/// 原来三行"出招途中"的旧断言("出招程序与阶段计时整段定住、到期接着出完这一招,与自由的孪生只差受控步数")在这里改写成第 (1)(2)(3) 条。
/// </summary>
public partial class MonsterActorControlledTests
{
    /// <summary>一步结束时怪物的可观察状态:阶段、阶段计时、AI 时钟、出招次数、逐字段指纹(位置、阶段、计时、帧、动画、出招序号)、是否受控。</summary>
    private readonly record struct Snap(MonsterPhase Phase, long PhaseMs, long AiClockMs, long Swing, string Prog, bool Locked);

    private static Snap Take(MonsterActor m)
    {
        return new Snap(m.Phase, m.PhaseMs, m.AiClockMs, m.SwingNumber, Sig(m) + "#" + m.SwingNumber, m.ControlLocked);
    }

    /// <summary>从此刻起(第 0 条)每走一步记一条。</summary>
    private static List<Snap> Trace(RoomCombatSession s, MonsterActor m, int steps)
    {
        var list = new List<Snap> { Take(m) };
        for (int i = 0; i < steps; i++)
        {
            Run(s, 1);
            list.Add(Take(m));
        }
        return list;
    }

    /// <summary>
    /// 断言 (1)(2)(3):<paramref name="t"/>[0] 是挂状态那一刻(怪物在出招),被定住了 <paramref name="frozen"/> 步(受控与命中停顿的并集),[frozen + 1] 是定住结束之后的第一步;
    /// <paramref name="swing0"/>、<paramref name="ai0"/> 是挂状态那一刻的出招次数与 AI 时钟。
    /// </summary>
    private static void AssertInterruptedThenRedecided(List<Snap> t, int frozen, long swing0, long ai0)
    {
        Assert.Equal(MonsterPhase.Attack, t[0].Phase);                                  // 前提:挂上那一刻在出招
        Assert.Equal(MonsterPhase.Wait, t[1].Phase);                                    // 受控第一步:出招被打断,回到站立
        Assert.Equal(0, t[1].PhaseMs);                                                  // 站立从阶段计时 0 起
        Assert.Equal(ai0, t[1].AiClockMs);                                              // 这一步怪物自己的时钟没走
        Assert.Equal(swing0, t[1].Swing);                                               // 不算出完招、也不是新的一招
        for (int k = 2; k <= frozen; k++)
        {
            Assert.Equal(t[1].Prog, t[k].Prog);                                         // 受控期间整段停在站立的起点
        }
        Assert.Equal(MonsterPhase.Attack, t[frozen + 1].Phase);                         // 到期之后的第一步:重新决定,又出招(没有冷却)
        Assert.Equal(swing0 + 1, t[frozen + 1].Swing);                                  // 新的一招:出招次数加 1
        Assert.Equal(0, t[frozen + 1].PhaseMs);                                         // 新的一招从阶段计时 0 起
        Assert.Equal(ai0 + StepMs, t[frozen + 1].AiClockMs);                            // AI 时钟从到期那一步起接着走
        for (int j = 1; j <= 5; j++)
        {
            Assert.Equal(swing0 + 1, t[frozen + 1 + j].Swing);                          // 之后接着播这一招,不再重来
            Assert.Equal(StepMs * j, t[frozen + 1 + j].PhaseMs);                        // 阶段计时一步 10 毫秒
        }
    }

    // ------------------------------------------------------------------ 打断本身

    [Theory]
    [InlineData(ActiveStatusKind.Stun, 300, 30, 25)]            // 出招途中(阶段计时 100):原"出招途中"第一行改写
    [InlineData(ActiveStatusKind.Freeze, 300, 30, 25)]          // 同上、冰冻
    [InlineData(ActiveStatusKind.Stun, 100, 10, 15)]            // 出招的第一步(阶段计时 0):原"出招途中"第三行改写
    [InlineData(ActiveStatusKind.Freeze, 100, 10, 15)]
    [InlineData(ActiveStatusKind.Stun, 10, 1, 25)]              // 只受控一步:这一步结束时就到期,下一步重新决定
    public void AnAttackingMonsterThatGetsControlledIsInterruptedBackToWaitingAndRedecidesWhenTheControlEnds(ActiveStatusKind kind, int durationMs, int frozenSteps,
        int warmSteps)
    {
        using var w = new Twins(400, warmSteps);
        MonsterActor twin = w.TwinMonster;
        Assert.Equal(MonsterPhase.Attack, twin.Phase);                                  // 前提:两边都在出招
        Assert.Equal(MonsterPhase.Attack, w.FreeMonster.Phase);
        long swing0 = twin.SwingNumber;
        long ai0 = twin.AiClockMs;
        Assert.True(swing0 >= 1);
        Assert.Equal(ActiveStatusApply.Applied, twin.ApplyStatus(Entry(kind, duration: durationMs), Tab, 0.0));
        List<Snap> controlled = Trace(w.Twin.Session, twin, frozenSteps + 8);
        List<Snap> free = Trace(w.Free.Session, w.FreeMonster, 3);
        AssertInterruptedThenRedecided(controlled, frozenSteps, swing0, ai0);
        Assert.True(controlled[frozenSteps - 1].Locked);                                // 状态本身照常:到期前一步结束时仍受控
        Assert.False(controlled[frozenSteps].Locked);                                   // 到期那一步结束时不再受控
        // 对照(非空洞):自由的那个第一步仍在出招、计时照走、出招次数不变
        Assert.Equal(MonsterPhase.Attack, free[1].Phase);
        Assert.Equal(free[0].PhaseMs + StepMs, free[1].PhaseMs);
        Assert.Equal(swing0, free[1].Swing);
    }

    [Theory]
    [InlineData(1)]     // 受控只剩 1 毫秒:仍然是"被控住"(判断是"大于 0"而不是"大于 1"),出招照样被打断
    [InlineData(2)]
    [InlineData(5)]
    public void AControlShorterThanAStepStillInterruptsAnAttackingMonsterOnTheStepItLands(int durationMs)
    {
        using var w = new Twins(400, 25);
        MonsterActor twin = w.TwinMonster;
        Assert.Equal(MonsterPhase.Attack, twin.Phase);                                  // 前提:两边都在出招
        Assert.Equal(MonsterPhase.Attack, w.FreeMonster.Phase);
        long swing0 = twin.SwingNumber;
        Assert.True(swing0 >= 1);
        Assert.Equal(ActiveStatusApply.Applied, twin.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: durationMs), Tab, 0.0));
        Run(w.Twin.Session, 1);
        Run(w.Free.Session, 1);
        Assert.Equal(swing0, w.FreeMonster.SwingNumber);                                // 对照:没挨状态的接着放这一招,出招次数不变
        Assert.Equal(swing0 + 1, twin.SwingNumber);                                     // 受控的:这一招在这一步里被打断,站立里(剩下的时间照常推进)又重新决定了新的一招
        Assert.Equal(MonsterPhase.Attack, twin.Phase);
    }

    [Fact]
    public void AnAttackingBossIsInterruptedLikeAnyOtherMonster()
    {
        using var w = new Twins(400, 25, boss: true);
        Assert.True(w.TwinMonster.IsBoss);
        long swing0 = w.TwinMonster.SwingNumber;
        long ai0 = w.TwinMonster.AiClockMs;
        Assert.Equal(ActiveStatusApply.Applied, w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        AssertInterruptedThenRedecided(Trace(w.Twin.Session, w.TwinMonster, 38), 30, swing0, ai0);
    }

    // ------------------------------------------------------------------ 不算出完招:不进冷却

    [Fact]
    public void AnInterruptionIsNotAFinishedAttackSoItStartsNoCooldownWhileAFinishedOneDoes()
    {
        using var w = new Twins(400, 25);
        long swing0 = w.TwinMonster.SwingNumber;
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 100), Tab, 0.0);
        Run(w.Twin.Session, 10);
        Assert.Equal(MonsterPhase.Wait, w.TwinMonster.Phase);                           // 受控的十步里一直在站立
        Run(w.Twin.Session, 1);
        Assert.Equal(MonsterPhase.Attack, w.TwinMonster.Phase);                         // 受控一结束就又出招:被打断的那一招没有启动攻击冷却
        Assert.Equal(swing0 + 1, w.TwinMonster.SwingNumber);

        // 对照:自由的那个把这一招自己出完(阶段回到站立),下一招要等攻击冷却(夹具里 1500 毫秒 = 150 步),不会马上出
        MonsterActor free = w.FreeMonster;
        int finished = 0;
        while (free.Phase == MonsterPhase.Attack && finished < 200)
        {
            Run(w.Free.Session, 1);
            finished++;
        }
        Assert.Equal(MonsterPhase.Wait, free.Phase);                                    // 前提:出完了
        Assert.Equal(swing0, free.SwingNumber);
        int rest = 0;
        while (free.Phase != MonsterPhase.Attack && rest < 400)
        {
            Run(w.Free.Session, 1);
            rest++;
        }
        Assert.InRange(rest, 100, 200);                                                 // 冷却是一百多步(夹具里 150 步),远不是"下一步"
        Assert.Equal(swing0 + 1, free.SwingNumber);
    }

    // ------------------------------------------------------------------ 只有真的挂上才打断

    [Theory]
    [InlineData(50f, 1, 0, 0.9)]                                  // 掷骰没中(几率 50%,掷 0.9)
    [InlineData(0f, 1, 0, 0.0)]                                   // 几率 0:恒不挂上(掷最小的 0 也不)
    [InlineData(100f, 1, 100, 0.0)]                               // 被满抗性挡下(几率 100% 折成 0)
    [InlineData(100f, 1, 150, 0.0)]                               // 抗性超过 100 也一样(折到负数钳 0)
    [InlineData(ActiveStatusFormulas.CertainProbability, 0, 0, 0.0)]    // 状态等级 0:对怪物不生效(R3)
    public void AControlThatDoesNotLandLeavesAnAttackingMonsterExactlyAsTheUntouchedOne(float chance, int level, int resistance, double roll)
    {
        using var w = new Twins(400, 25);
        MonsterActor twin = w.TwinMonster;
        Assert.Equal(MonsterPhase.Attack, twin.Phase);                                  // 前提:在出招
        var resist = new int[17];
        resist[3] = resistance;                                                         // 眩晕的抗性下标 3
        twin.SetStatusResistance(resist);
        ActiveStatusApply result = twin.ApplyStatus(Entry(ActiveStatusKind.Stun, chance, level, 300), Tab, roll);
        Assert.Equal(level == 0 ? ActiveStatusApply.Ignored : ActiveStatusApply.Missed, result);
        bool sawAttack = false;
        bool sawFinish = false;
        for (int i = 0; i < 60; i++)
        {
            Run(w.Twin.Session, 1);
            Run(w.Free.Session, 1);
            Assert.Equal(Take(w.FreeMonster).Prog, Take(twin).Prog);                    // 每一步与没挨这一下的那个逐字段相同
            Assert.False(twin.ControlLocked);
            sawAttack |= twin.Phase == MonsterPhase.Attack;
            sawFinish |= sawAttack && twin.Phase == MonsterPhase.Wait;
        }
        Assert.True(sawAttack && sawFinish);                                            // 非空洞:这 60 步里它继续出招、自己出完了
    }

    [Fact]
    public void AControlThatLandsInterruptsEvenWhenTheChanceIsOnePercentAndTheRollIsLucky()
    {
        using var w = new Twins(400, 25);
        long swing0 = w.TwinMonster.SwingNumber;
        long ai0 = w.TwinMonster.AiClockMs;
        Assert.Equal(ActiveStatusApply.Applied, w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Freeze, 1f, 1, 100), Tab, 0.0));     // 几率 1%,掷 0 恰好中
        AssertInterruptedThenRedecided(Trace(w.Twin.Session, w.TwinMonster, 18), 10, swing0, ai0);
    }

    // ------------------------------------------------------------------ 只有受控打断:命中停顿只定住

    [Theory]
    [InlineData(100, 10)]
    [InlineData(300, 30)]
    [InlineData(10, 1)]
    public void AHitStopFreezesAnAttackingMonsterWithoutInterruptingIt(int pauseMs, int frozenSteps)
    {
        using var w = new Twins(400, 25);
        w.TwinMonster.Pause(pauseMs);
        List<string> free = Record(w.Free.Session, w.FreeMonster, frozenSteps + 40);
        List<string> twin = Record(w.Twin.Session, w.TwinMonster, frozenSteps + 40);
        Assert.Contains("|Attack|", twin[1]);                                           // 停顿的第一步仍在出招
        AssertFrozenThenTimeShifted(free, twin, frozenSteps, 40);                       // 整段定住在出招的那一刻、到期接着出完这一招(与自由的那个只差停顿步数)
    }

    [Theory]
    [InlineData(100, 300, 30)]            // 停顿更久:定住 30 步,受控在第 10 步结束时到期
    [InlineData(300, 100, 30)]            // 受控更久
    [InlineData(100, 100, 10)]
    [InlineData(40, 25, 4)]               // 都不是整步
    public void ControlAndHitStopOnAnAttackingMonsterInterruptItOnTheFirstStepAndFreezeItForTheirUnion(int controlMs, int pauseMs, int frozenSteps)
    {
        using var w = new Twins(400, 25);
        long swing0 = w.TwinMonster.SwingNumber;
        long ai0 = w.TwinMonster.AiClockMs;
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: controlMs), Tab, 0.0);
        w.TwinMonster.Pause(pauseMs);
        AssertInterruptedThenRedecided(Trace(w.Twin.Session, w.TwinMonster, frozenSteps + 8), frozenSteps, swing0, ai0);
    }

    // ------------------------------------------------------------------ 受击硬直里不变

    [Fact]
    public void AMonsterInItsHurtPhaseWhenControlledStaysInItAndIsOnlyFrozen()
    {
        using var w = new Twins(400, 25);
        Assert.False(w.FreeMonster.ApplyHit(10, false, 0, false));
        Assert.False(w.TwinMonster.ApplyHit(10, false, 0, false));
        Assert.Equal(MonsterPhase.Hurt, w.TwinMonster.Phase);                           // 前提:挨了一下,在受击硬直里(出招被受击打断)
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 100), Tab, 0.0);
        List<string> free = Record(w.Free.Session, w.FreeMonster, 30);
        List<string> twin = Record(w.Twin.Session, w.TwinMonster, 30);
        Assert.Contains("|Hurt|", twin[1]);                                             // 受控第一步仍是受击,没有被换成站立
        AssertFrozenThenTimeShifted(free, twin, 10, 20);                                // 整段定住、到期接着走完硬直
    }

    [Fact]
    public void InterruptingOneAttackingMonsterLeavesTheOtherUntouched()
    {
        using var w = new Twins(400, 25, monsters: 2);
        MonsterActor other = w.Twin.Session.Monsters[1];
        MonsterActor otherFree = w.Free.Session.Monsters[1];
        Assert.Equal(Sig(otherFree), Sig(other));
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        for (int i = 0; i < 60; i++)
        {
            Run(w.Twin.Session, 1);
            Run(w.Free.Session, 1);
            Assert.Equal(Sig(otherFree), Sig(other));                                   // 别的怪物每一步都与自由房间里的相同
            Assert.False(other.ControlLocked);
        }
        Assert.NotEqual(Sig(w.FreeMonster), Sig(w.TwinMonster));                        // 非空洞:被控的那只确实不同了
    }
}
