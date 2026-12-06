using Dnf.Game;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条(MS-1 验收遗留 P024):零毫秒的一步(<c>Update(0, …)</c>)。规则:
/// 没受控的怪物走零毫秒的一步,与 MS-1 之前一样仍然做决策(<c>Think</c>)——只是什么时间也没走:位置、AI 时钟不变,换了阶段的话阶段计时从 0 起。
/// "没受控"包括三种:从没挂过状态、挂过状态但已到期、状态集合还在但受控毫秒为 0(同一个条件)。
/// 这一条钉的是 <c>MonsterActor.Update</c> 里"受控毫秒大于 0 才从这一步里扣、扣光就返回"那个条件的边界:写成"大于等于 0"时,
/// 没受控的怪物在零毫秒的一步里会在扣空 0 之后被当成"没有时间"直接返回,不再做决策——与 MS-1 之前的行为不同(对一般的 10 毫秒一步看不出来,所以只能用零毫秒的一步钉)。
/// 房间与夹具同 <see cref="MonsterActorControlledTests"/>:怪物摆在 x = 900,离主角太远、站着发呆;主角"走进视野"用直接给 <c>Update</c> 传一个近些的主角坐标来做。
/// </summary>
public partial class MonsterActorControlledTests
{
    /// <summary>主角到怪物的横向距离:在视野(<see cref="MonsterTuning.SightX"/>)之内、又远在出招射程之外,决策只可能是"走过去"。</summary>
    private const double SightedGap = 250.0;

    [Theory]
    [InlineData(0)]            // 从没挂过状态:状态集合都没建
    [InlineData(1)]            // 挂过一次只有一步的眩晕:这一步结束时就到期,状态集合还在、受控毫秒为 0
    [InlineData(2)]            // 挂过一次冰冻、已到期:同上、换一种控制
    public void AZeroLengthStepOfAMonsterThatIsNotControlledStillMakesItsDecisionWithoutSpendingAnyTime(int history)
    {
        using var w = new Twins();
        MonsterActor m = w.FreeMonster;
        if (history == 1)
        {
            Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 10), Tab, 0.0));
            Run(w.Free.Session, 3);
        }
        else if (history == 2)
        {
            Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 10), Tab, 0.0));
            Run(w.Free.Session, 3);
        }
        Assert.False(m.ControlLocked);                                                   // 前提:此刻没受控
        Assert.Equal(MonsterPhase.Wait, m.Phase);                                        // 前提:离主角太远,站着发呆
        double x0 = m.X;
        long ai0 = m.AiClockMs;

        m.Update(0.0, x0 - SightedGap, m.Y, true, new FreeArea());

        Assert.Equal(MonsterPhase.Walk, m.Phase);                                        // 主角进了视野:这一小步决定了要走过去(阶段变了)
        Assert.Equal(0, m.PhaseMs);                                                      // 新阶段从计时 0 起
        Assert.Equal(x0, m.X);                                                           // 零毫秒:一步也没走
        Assert.Equal(ai0, m.AiClockMs);                                                  // AI 时钟一毫秒也没走

        // 对照:同一个怪物这时再走一个 10 毫秒的一步,已经是在走(位置变了、AI 时钟前进):上面的"阶段变了"不是什么都没发生的假象
        m.Update(StepMs, x0 - SightedGap, m.Y, true, new FreeArea());
        Assert.Equal(MonsterPhase.Walk, m.Phase);
        Assert.NotEqual(x0, m.X);
        Assert.Equal(ai0 + StepMs, m.AiClockMs);
    }

    [Fact]
    public void ANegativeStepCountsAsZeroAndATinyPositiveStepSpendsOnlyItsOwnTime()
    {
        // 零毫秒的两侧:负数的一步按 0 处理(同样做决策、不花时间);一个很小的正数的一步照常做决策、并且只花掉那一点时间
        using var neg = new Twins();
        MonsterActor a = neg.FreeMonster;
        double x0 = a.X;
        long ai0 = a.AiClockMs;
        a.Update(-5.0, x0 - SightedGap, a.Y, true, new FreeArea());
        Assert.Equal(MonsterPhase.Walk, a.Phase);                                        // 负数当 0:决策照做
        Assert.Equal(x0, a.X);
        Assert.Equal(ai0, a.AiClockMs);

        using var tiny = new Twins();
        MonsterActor b = tiny.FreeMonster;
        long bi0 = b.AiClockMs;
        b.Update(1.0, b.X - SightedGap, b.Y, true, new FreeArea());
        Assert.Equal(MonsterPhase.Walk, b.Phase);
        Assert.Equal(bi0 + 1, b.AiClockMs);                                              // 1 毫秒:时钟走了 1 毫秒
    }
}
