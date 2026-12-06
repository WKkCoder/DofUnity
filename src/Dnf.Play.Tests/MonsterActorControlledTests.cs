using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:受控的怪物在每一步里怎么走(<see cref="MonsterActor.Update"/>)。规则:
/// (1) 受控期间怪物自己的时钟整段停:不走路、阶段与阶段计时、AI 时钟、动画帧、出招序号一个也不变(逐步指纹逐字段比);
/// (2) 到期那一步剩下的时间照常推进,进度一点不丢也不多:受控的怪物是自由的那个"错开了受控步数"的孪生——到期之后每一步的指纹与自由的那个对应步完全相同;
/// (3) 状态的时钟是墙钟:受控期间 <see cref="MonsterActor.ControlRemainingMs"/> 每步减 10 毫秒,不受命中停顿(<see cref="MonsterActor.PauseMs"/>)影响;
/// (4) 受控与命中停顿是同一种"定住":同时在就都停、各自按自己的到期时刻恢复(重叠的那一段只定住一次,取并集);
/// (5) 召唤物的存活倒计时按墙钟照走;(6) 受控的怪物照样挨得到打、打得死;(7) 冰冻被带火的一击打碎、眩晕不被任何命中解除;(8) 怪物彼此独立、首领与普通怪物同样受控;
/// (9) 出招途中被控住的怪物这一招被打断回站立、到期后重新决定(MS-1-F2 R4,见 MonsterActorControlledTests.AttackInterrupt.cs)——所以本文件"整段定住、到期接着走"的用例只含受控时不在出招的怪物
/// (发呆、走路、刚起步);原来三行"出招途中"的断言(出招程序与阶段计时整段定住、到期接着出完这一招)已按 R4 改写成那个文件里的新用例。
/// 房间:主角站在 (300, 100) 不动。怪物摆在 x = 900 时离得太远发现不了主角,站着发呆(只有动画帧与 AI 时钟在走);摆在 x = 600 一类的近处会追过来(每步走 2.225 像素)、
/// 到离主角约 69 像素处出招、出完招再发呆。每个用例都造"对照房间"(自由的一个)与"受控房间"(同种子同摆位),先一起走若干步让怪物进入想测的那一段(发呆、走路、出招),
/// 再给其中一个挂状态。
/// </summary>
public partial class MonsterActorControlledTests
{
    private const int Far = 900;

    private const int Warm = 30;

    private static readonly ActiveStatusTable Tab = Table();

    /// <summary>处处可走的行走区(召唤物落点用)。</summary>
    private sealed class FreeArea : IWalkArea
    {
        public bool IsUnrestricted => true;

        public bool Contains(double x, double y) => true;
    }

    /// <summary>两个一模一样的房间:自由的对照与被控制的孪生。</summary>
    private sealed class Twins : IDisposable
    {
        public Twins(int x = Far, int warm = Warm, bool boss = false, int monsters = 1)
        {
            int[] xs = Enumerable.Range(0, monsters).Select(i => x + i * 40).ToArray();
            Free = Arena(xs, boss: boss);
            Twin = Arena(xs, boss: boss);
            Run(Free.Session, warm);
            Run(Twin.Session, warm);
            Assert.Equal(Sig(FreeMonster), Sig(TwinMonster));                          // 前提:走完预热两边一模一样
        }

        public RoomCombatTests.Arena Free { get; }

        public RoomCombatTests.Arena Twin { get; }

        public MonsterActor FreeMonster => Free.Session.Monsters[0];

        public MonsterActor TwinMonster => Twin.Session.Monsters[0];

        public void Dispose()
        {
            Free.Dispose();
            Twin.Dispose();
        }
    }

    /// <summary>从此刻起(第 0 条)每走一步记一条指纹。</summary>
    private static List<string> Record(RoomCombatSession s, MonsterActor m, int steps)
    {
        var list = new List<string> { Sig(m) };
        for (int i = 0; i < steps; i++)
        {
            Run(s, 1);
            list.Add(Sig(m));
        }
        return list;
    }

    /// <summary>断言:受控孪生的前 <paramref name="frozen"/> 步全停在原处,之后每一步与自由的那个错开 <paramref name="frozen"/> 步完全相同。</summary>
    private static void AssertFrozenThenTimeShifted(List<string> free, List<string> twin, int frozen, int after)
    {
        for (int i = 1; i <= frozen; i++)
        {
            Assert.Equal(twin[0], twin[i]);                                            // 第 i 步:一个字段也不变
        }
        Assert.NotEqual(free[0], free[frozen]);                                        // 非空洞:同一段时间里自由的那个确实在动
        for (int k = 0; k <= after; k++)
        {
            Assert.Equal(free[k], twin[frozen + k]);                                   // 到期之后:进度接着走,与自由的那个错开受控步数
        }
    }

    // ------------------------------------------------------------------ 整段定住、到期接着走

    [Theory]
    [InlineData(ActiveStatusKind.Stun, 300, 30, 900, 30)]           // 站着发呆(动画帧与 AI 时钟在走)
    [InlineData(ActiveStatusKind.Freeze, 300, 30, 900, 30)]
    [InlineData(ActiveStatusKind.Stun, 300, 30, 600, 30)]           // 走路途中
    [InlineData(ActiveStatusKind.Freeze, 100, 10, 600, 30)]
    [InlineData(ActiveStatusKind.Stun, 10, 1, 600, 30)]
    [InlineData(ActiveStatusKind.Stun, 300, 30, 400, 10)]           // 刚起步
    [InlineData(ActiveStatusKind.Freeze, 20, 2, 400, 10)]
    // (出招途中的三行已按 MS-1-F2 R4 改写:被控的出招被打断,见 MonsterActorControlledTests.AttackInterrupt.cs)
    public void AControlledMonsterStandsStillForExactlyTheDurationThenRunsAsATimeShiftedTwinOfTheFreeOne(ActiveStatusKind kind, int durationMs, int frozenSteps, int x,
        int warmSteps)
    {
        using var w = new Twins(x, warmSteps);
        Assert.Equal(ActiveStatusApply.Applied, w.TwinMonster.ApplyStatus(Entry(kind, duration: durationMs), Tab, 0.0));
        List<string> free = Record(w.Free.Session, w.FreeMonster, frozenSteps + 40);
        List<string> twin = Record(w.Twin.Session, w.TwinMonster, frozenSteps + 40);
        AssertFrozenThenTimeShifted(free, twin, frozenSteps, 40);
    }

    [Theory]
    [InlineData(300, 30)]
    [InlineData(100, 10)]
    public void TheStatusClockIsTheWallClockSoTheControlEndsOnTimeAndTheBoundaryStepIsExact(int durationMs, int frozenSteps)
    {
        using var w = new Twins();
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: durationMs), Tab, 0.0);
        for (int step = 1; step <= frozenSteps; step++)
        {
            Run(w.Twin.Session, 1);
            bool lastStep = step == frozenSteps;
            Assert.Equal(!lastStep, w.TwinMonster.ControlLocked);                       // 最后一步结束时状态恰好到期;之前每步结束都还在
            Assert.Equal(lastStep ? 0.0 : durationMs - 10.0 * step, w.TwinMonster.ControlRemainingMs);
        }
        Run(w.Twin.Session, 1);
        Assert.False(w.TwinMonster.ControlLocked);
        Assert.Equal(0.0, w.TwinMonster.ControlRemainingMs);
    }

    [Fact]
    public void AnExpiryInTheMiddleOfAStepStopsTheMonsterOnlyForTheControlledPartOfThatStep()
    {
        // 25 毫秒:第 1、2 步整步定住,第 3 步先定住 5 毫秒、剩下 5 毫秒照常走(时钟与位置都只走半步);怪物在匀速走路
        using var w = new Twins(600);
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 25), Tab, 0.0);
        MonsterActor free = w.FreeMonster;
        MonsterActor twin = w.TwinMonster;
        double x0 = free.X;
        long ai0 = free.AiClockMs;
        long phase0 = free.PhaseMs;
        Run(w.Free.Session, 1);
        double step = free.X - x0;                                                       // 自由的那个每步走的距离(朝主角,所以是负数)
        Run(w.Free.Session, 1);
        Assert.NotEqual(0.0, step);                                                      // 前提:这一段在走路
        Assert.Equal(step, free.X - x0 - step, 9);                                       // 前提:每步走的一样多(匀速)

        Run(w.Twin.Session, 2);
        Assert.Equal(x0, twin.X);                                                        // 前两步:纹丝不动
        Assert.Equal((ai0, phase0), (twin.AiClockMs, twin.PhaseMs));
        Run(w.Twin.Session, 1);                                                          // 第 3 步:定 5 毫秒、走 5 毫秒
        Assert.Equal(x0 + step / 2.0, twin.X, 9);
        Assert.Equal(ai0 + 5, twin.AiClockMs);
        Assert.Equal(phase0 + 5, twin.PhaseMs);
        Run(w.Twin.Session, 1);                                                          // 之后每步照常走满
        Assert.Equal(x0 + step * 1.5, twin.X, 9);
        Assert.Equal(ai0 + 15, twin.AiClockMs);
        Assert.False(twin.ControlLocked);
    }

    [Fact]
    public void ABossIsFrozenAndResumedExactlyLikeAnOrdinaryMonster()
    {
        using var w = new Twins(boss: true);
        Assert.True(w.TwinMonster.IsBoss);
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        List<string> free = Record(w.Free.Session, w.FreeMonster, 70);
        List<string> twin = Record(w.Twin.Session, w.TwinMonster, 70);
        AssertFrozenThenTimeShifted(free, twin, 30, 40);
    }

    [Fact]
    public void ControllingOneMonsterLeavesTheOthersExactlyAsTheyWouldHaveBeen()
    {
        using var w = new Twins(monsters: 3);
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 500), Tab, 0.0);
        for (int step = 1; step <= 80; step++)
        {
            Run(w.Free.Session, 1);
            Run(w.Twin.Session, 1);
            Assert.Equal(Sig(w.Free.Session.Monsters[1]), Sig(w.Twin.Session.Monsters[1]));       // 第 2 只照常
            Assert.Equal(Sig(w.Free.Session.Monsters[2]), Sig(w.Twin.Session.Monsters[2]));       // 第 3 只照常
        }
        Assert.Null(w.Twin.Session.Monsters[1].Status);                                           // 它们连状态集合都没建
    }

    // ------------------------------------------------------------------ 与命中停顿的重叠

    [Theory]
    [InlineData(300, 100, 30)]            // 受控更久:定住 30 步(停顿那 10 步在受控里面)
    [InlineData(100, 300, 30)]            // 停顿更久:定住 30 步
    [InlineData(300, 300, 30)]
    [InlineData(100, 100, 10)]
    [InlineData(100, 0, 10)]              // 只有受控
    [InlineData(0, 100, 10)]              // 只有停顿(对照:并集规则退化成单个)
    [InlineData(25, 40, 4)]               // 都不是整步:并集 40 毫秒 = 4 步
    [InlineData(40, 25, 4)]
    public void ControlAndHitStopFreezeTheMonsterForTheirUnionNotTheirSum(int controlMs, int pauseMs, int frozenSteps)
    {
        using var w = new Twins();
        if (controlMs > 0)
        {
            w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: controlMs), Tab, 0.0);
        }
        if (pauseMs > 0)
        {
            w.TwinMonster.Pause(pauseMs);
        }
        List<string> free = Record(w.Free.Session, w.FreeMonster, frozenSteps + 40);
        List<string> twin = Record(w.Twin.Session, w.TwinMonster, frozenSteps + 40);
        AssertFrozenThenTimeShifted(free, twin, frozenSteps, 40);
    }

    // 停顿与受控都不是整步、并且在同一个 10 毫秒的小步里先后到期:这一步里先被停顿用掉一段,受控的尾巴再扣掉"超出停顿的那一部分",
    // 所以怪物累计恰好比自由的那个少"两者中更久的那个"(并集),不是两者之和。
    [Theory]
    [InlineData(27, 25)]
    [InlineData(25, 27)]
    [InlineData(13, 17)]
    [InlineData(37, 33)]
    public void WhenThePauseAndTheControlEndInsideTheSameStepTheMonsterLosesExactlyTheirUnion(int controlMs, int pauseMs)
    {
        using var w = new Twins();
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: controlMs), Tab, 0.0);
        w.TwinMonster.Pause(pauseMs);
        Run(w.Free.Session, 8);
        Run(w.Twin.Session, 8);
        double union = Math.Max(controlMs, pauseMs);
        Assert.Equal(union, w.FreeMonster.AiClockMs - w.TwinMonster.AiClockMs, 6);
        Assert.Equal(union, w.FreeMonster.PhaseMs - w.TwinMonster.PhaseMs, 6);
    }

    [Fact]
    public void AControlledMonsterMakesNoNewDecisionWhenTheHeroWalksIntoItsRangeWhileTheFreeOneDoes()
    {
        using var w = new Twins();                                         // 两个房间里怪物都在远处(x = 900)发呆,主角在 (300, 100)
        MonsterActor free = w.FreeMonster;
        double x0 = free.X;
        double y0 = free.Y;
        string frozen = Sig(w.TwinMonster);
        Assert.Equal(ActiveStatusApply.Applied, w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 4000), Tab, 0.0));    // 400 步,走完下面的循环仍受控
        bool freeMoved = false;
        for (int i = 0; i < 300; i++)
        {
            w.Free.Session.Update(StepMs, 1, 0, false, false);             // 两个房间里主角都向怪物走去
            w.Twin.Session.Update(StepMs, 1, 0, false, false);
            freeMoved |= free.X != x0 || free.Y != y0;
            Assert.True(w.TwinMonster.ControlLocked);
            Assert.Equal(frozen, Sig(w.TwinMonster));                      // 受控的怪物一个字段也不变:没有发现主角、没有起步、没有出招
        }
        Assert.True(freeMoved);                                            // 非空洞:自由的那个发现了主角、走动了
    }

    [Fact]
    public void AHitStopThatStartsInsideTheControlAndOutlastsItExtendsTheFreezeToTheEndOfTheHitStop()
    {
        using var w = new Twins();
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        List<string> free = Record(w.Free.Session, w.FreeMonster, 80);
        var twin = new List<string> { Sig(w.TwinMonster) };
        for (int step = 1; step <= 80; step++)
        {
            if (step == 26)
            {
                w.TwinMonster.Pause(100);              // 第 25 步结束时来一次命中停顿:停到第 35 步,控制到第 30 步结束
            }
            Run(w.Twin.Session, 1);
            twin.Add(Sig(w.TwinMonster));
        }
        AssertFrozenThenTimeShifted(free, twin, 35, 40);
    }

    [Fact]
    public void TheStatusClockKeepsRunningWhileAHitStopOutlastsTheControl()
    {
        using var w = new Twins();
        w.TwinMonster.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        w.TwinMonster.Pause(500);
        Run(w.Twin.Session, 30);
        Assert.False(w.TwinMonster.ControlLocked);                                       // 状态按墙钟到期,没有因为停顿而延后
        Assert.Equal(200.0, w.TwinMonster.PauseMs, 9);                                    // 停顿还剩 200 毫秒
        Run(w.Twin.Session, 20);
        Assert.Equal(0.0, w.TwinMonster.PauseMs, 9);
    }

    // ------------------------------------------------------------------ 召唤物的存活倒计时

    [Fact]
    public void ASummonedMonstersLifeCountdownKeepsRunningWhileItIsControlledAndItDiesWhenTheLifeEnds()
    {
        using var arena = Arena(new[] { Far });
        MonsterActor m = arena.Session.Monsters[0];
        Assert.True(m.PlaceSummoned(Far, 100, 0, false, new FreeArea(), null, 500));
        Assert.Equal(500.0, m.LifeLeftMs, 9);
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        Run(arena.Session, 30);
        Assert.Equal(200.0, m.LifeLeftMs, 9);                                            // 受控的 300 毫秒里倒计时照走(墙钟)
        Assert.True(m.ControlLocked);
        Assert.True(m.IsAlive);
        Run(arena.Session, 20);                                                          // 再 200 毫秒:寿命到,即使还被冰冻着也消失
        Assert.False(m.IsAlive);
        Assert.False(m.ControlLocked);
        Assert.Empty(m.Status.Active);
    }

    // ------------------------------------------------------------------ 受控的怪物仍然挨得到打

    [Fact]
    public void AControlledMonsterStillTakesDamageAndKeepsItsStunUntilItDies()
    {
        using var arena = Arena(new[] { Far }, hp: 100);
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 5000), Tab, 0.0);
        Assert.False(m.ApplyHit(30, false, 0, false));                                   // 返回值是"这一下是否打死了它"
        Assert.Equal(70, m.Hp);                                                          // 挨得到打
        Assert.True(m.ControlLocked);                                                    // 眩晕不被普通命中解除
        Assert.False(m.ApplyHit(30, false, 0, false));
        Assert.Equal(40, m.Hp);
        Assert.True(m.ControlLocked);
        Assert.True(m.ApplyHit(40, false, 0, false));                                    // 打得死
        Assert.False(m.IsAlive);
        Assert.False(m.ControlLocked);
        Assert.Empty(m.Status.Active);
    }

    // ------------------------------------------------------------------ 冰冻怕火、眩晕不怕

    [Theory]
    [InlineData(false, false, true, true)]       // 普通命中:两个都在
    [InlineData(true, false, true, true)]        // 有受击反应的命中:冰冻与眩晕都不解除(只叫醒睡着的)
    [InlineData(false, true, false, true)]       // 带火属性:只打碎冰冻
    [InlineData(true, true, false, true)]
    public void OnlyAFireHitShattersTheFreezeAndNoHitRemovesTheStun(bool reaction, bool fire, bool freezeLeft, bool stunLeft)
    {
        using var arena = Arena(new[] { Far });
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 4000), Tab, 0.0);
        m.NotifyStatusHit(reaction, fire);
        Assert.Equal(freezeLeft, m.Status.Active.Any(s => s.Kind == ActiveStatusKind.Freeze));
        Assert.Equal(stunLeft, m.Status.Active.Any(s => s.Kind == ActiveStatusKind.Stun));
        Assert.Equal(freezeLeft || stunLeft, m.ControlLocked);
        if (!freezeLeft)
        {
            Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);                          // 冰冻碎了,剩下的眩晕接着管
            Assert.Equal(4000.0, m.ControlRemainingMs);
        }
    }

    [Fact]
    public void AFireHitOnAMonsterWithOnlyAStunLeavesTheStunAlone()
    {
        using var arena = Arena(new[] { Far });
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        m.NotifyStatusHit(true, true);
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);
        Assert.Equal(300.0, m.ControlRemainingMs);
    }
}
