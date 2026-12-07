using Dnf.Game;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:怪物身上的状态集合与施加(<see cref="MonsterActor.ApplyStatus"/>)。规则(手算,合成状态表见 <see cref="MonsterStatusKit.Table"/>):
/// (1) 惰性:没被挂过状态的怪物没有状态集合,推进时间也不建;第一次挂的尝试(哪怕没掷中)才建;(2) 四种结果:掷骰小于几率才中(几率 = 百分数 ÷ 100,
/// 1000 是必中,0 永不中),已有同种状态时更久的替换(Refreshed)、不更久的保留(Kept,时长相等也保留);(3) 没有效果的情形一律 Ignored 且不建集合:
/// 槽或表为空、怪物已死或已消失、状态等级不大于 0(MS-1-F2 R3:客户端受击入口先返回、不掷骰;钉在 MonsterStatusLevelZeroTests)、时长不是正数;(4) 持续时间:槽里写了毫秒数就原样用(不折半),没写(0)按表里的默认时长(威力 1 按等级插值)并按怪物折半(1 级眩晕 3 秒 → 1500、冰冻 2 秒 → 1000);
/// (5) 同种状态不叠加;不同种可以并存,受控种类取剩得最久的(同样久取先挂的);(6) 死亡、消失清空。
/// </summary>
public class MonsterActorStatusTests
{
    private static readonly ActiveStatusTable Tab = Table();

    private static MonsterActor Monster(RoomCombatTests.Arena arena, int index = 0) => arena.Session.Monsters[index];

    // ------------------------------------------------------------------ 惰性

    [Fact]
    public void ANewMonsterHasNoStatusSetAndRunningTimeNeverCreatesOne()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Null(m.Status);
        Assert.False(m.ControlLocked);
        Assert.Equal(ActiveStatusKind.None, m.ControlKind);
        Assert.Equal(0.0, m.ControlRemainingMs);
        Run(arena.Session, 50);
        Assert.Null(m.Status);                                              // 推进时间不建集合(没挂过状态的怪物只多一次空判断)
        m.ClearStatus();                                                    // 清空与通知在没有集合时什么也不做、不抛异常
        m.NotifyStatusHit(true, true);
        Assert.Null(m.Status);
    }

    [Fact]
    public void TheFirstApplyAttemptCreatesTheSetEvenWhenTheRollMissesAndOtherMonstersAreUntouched()
    {
        using var arena = Arena(new[] { 700, 710 });
        MonsterActor first = Monster(arena, 0);
        MonsterActor second = Monster(arena, 1);
        Assert.Equal(ActiveStatusApply.Missed, first.ApplyStatus(Entry(ActiveStatusKind.Stun, 10f), Tab, 0.99));
        Assert.NotNull(first.Status);                                       // 尝试过就建了集合
        Assert.False(first.ControlLocked);                                  // 但没掷中:没有受控
        Assert.Null(second.Status);                                         // 另一个怪物没有被波及
    }

    // ------------------------------------------------------------------ 四种结果与几率

    [Theory]
    [InlineData(50f, 0.0, ActiveStatusApply.Applied)]
    [InlineData(50f, 0.4999, ActiveStatusApply.Applied)]
    [InlineData(50f, 0.5, ActiveStatusApply.Missed)]                      // 掷骰恰等于几率:没中(只有严格小于才中)
    [InlineData(50f, 0.99, ActiveStatusApply.Missed)]
    [InlineData(0f, 0.0, ActiveStatusApply.Missed)]                       // 几率 0:连掷出 0 也不中
    [InlineData(1000f, 0.999999, ActiveStatusApply.Applied)]              // 1000:必中,掷出多大都中
    [InlineData(100f, 0.999999, ActiveStatusApply.Applied)]               // 100 个百分点 = 必中
    [InlineData(1f, 0.0099, ActiveStatusApply.Applied)]
    [InlineData(1f, 0.01, ActiveStatusApply.Missed)]
    public void TheRollMustBeStrictlyBelowTheChanceAndThousandIsCertain(float chance, double roll, ActiveStatusApply expected)
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(expected, m.ApplyStatus(Entry(ActiveStatusKind.Stun, chance), Tab, roll));
        Assert.Equal(expected == ActiveStatusApply.Applied, m.ControlLocked);
    }

    [Fact]
    public void AnAppliedStunLocksForExactlyTheDataMillisecondsAndNamesItsKind()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        Assert.True(m.ControlLocked);
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);
        Assert.Equal(300.0, m.ControlRemainingMs);
        Assert.Single(m.Status.Active);
    }

    [Fact]
    public void ALongerSameKindStatusRefreshesAndAShorterOrEqualOneIsKeptWithoutStacking()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Refreshed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 500), Tab, 0.0));     // 更久:换成 500
        Assert.Equal(500.0, m.ControlRemainingMs);
        Assert.Equal(ActiveStatusApply.Kept, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));          // 更短:保留 500
        Assert.Equal(500.0, m.ControlRemainingMs);
        Assert.Equal(ActiveStatusApply.Kept, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 500), Tab, 0.0));          // 一样久:保留
        Assert.Equal(500.0, m.ControlRemainingMs);
        Assert.Single(m.Status.Active);                                                                                      // 始终只有一个,不叠加
    }

    [Fact]
    public void ADifferentKindCoexistsAndTheLongestRemainingOneNamesTheControl()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 500), Tab, 0.0);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        Assert.Equal(2, m.Status.Active.Count);
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);               // 冰冻剩得久
        Assert.Equal(500.0, m.ControlRemainingMs);
        Run(arena.Session, 30);                                              // 300 毫秒后眩晕到期,冰冻还剩 200
        Assert.Single(m.Status.Active);
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);
        Assert.Equal(200.0, m.ControlRemainingMs);
        Run(arena.Session, 20);
        Assert.False(m.ControlLocked);                                       // 冰冻也到期
    }

    [Fact]
    public void WhenTwoKindsRemainEquallyLongTheFirstAppliedNamesTheControl()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 300), Tab, 0.0);
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);                  // 同样久取先挂上的
        using var arena2 = Arena(new[] { 700 });
        MonsterActor n = Monster(arena2);
        n.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 300), Tab, 0.0);
        n.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0);
        Assert.Equal(ActiveStatusKind.Freeze, n.ControlKind);
    }

    // ------------------------------------------------------------------ 持续时间的来源

    // 状态等级 0 不在这里:等级不大于 0 的槽对怪物不生效(MS-1-F2 R3),见 MonsterStatusLevelZeroTests
    [Theory]
    [InlineData(ActiveStatusKind.Stun, 1, 1500)]                           // 1 级:表里 3 秒 → 3000,怪物折半 → 1500
    [InlineData(ActiveStatusKind.Stun, 6, 2250)]                           // 6 级:3 + (6 − 3) × 5 / 10 = 4.5 秒 → 4500,折半 → 2250
    [InlineData(ActiveStatusKind.Freeze, 1, 1000)]                         // 表里 2 秒 → 2000,怪物折半 → 1000
    [InlineData(ActiveStatusKind.Freeze, 6, 1500)]                         // 6 级:2 + (4 − 2) × 5 / 10 = 3 秒 → 3000,折半 → 1500
    public void ADurationOfZeroTakesTheTableDefaultOfTheStatusLevelHalvedForMonsters(ActiveStatusKind kind, int level, int expectedMs)
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(kind, level: level, duration: 0), Tab, 0.0));
        Assert.Equal((double)expectedMs, m.ControlRemainingMs);
    }

    [Fact]
    public void ALevelOneStatusTakesTheFullLevelValueOfATableThatHasOnlyOneLevel()
    {
        // 最高等级只有 1 的表:一级取"满级值"(6 秒,怪物折半 → 3000),不是"一级值"(3 秒 → 1500)。
        // (旧版这里还有"等级 0 先抬到 1 再读表"的另一半:等级 0 的槽现在对怪物不生效,那一半挪到 MonsterStatusLevelZeroTests)
        var power1 = new float[ActiveStatusTable.KindCount * 2];
        power1[(int)ActiveStatusKind.Stun * 2] = 3f;
        power1[(int)ActiveStatusKind.Stun * 2 + 1] = 6f;
        ActiveStatusTable oneLevel = ActiveStatusTable.Synthetic(1, new int[ActiveStatusTable.KindCount], power1, new float[ActiveStatusTable.KindCount * 2], null, 1f, 1f, 400, 0f, 0f, 0f);
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 1, duration: 0), oneLevel, 0.0));
        Assert.Equal(3000.0, m.ControlRemainingMs);
    }

    [Theory]
    [InlineData(ActiveStatusKind.Stun, 3000)]
    [InlineData(ActiveStatusKind.Freeze, 2000)]
    [InlineData(ActiveStatusKind.Stun, 1)]
    public void ADurationWrittenInTheSlotIsUsedAsIsWithoutHalving(ActiveStatusKind kind, int ms)
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(kind, duration: ms), Tab, 0.0));
        Assert.Equal((double)ms, m.ControlRemainingMs);
    }

    [Fact]
    public void ANegativeDurationIsTreatedLikeZeroAndFallsBackToTheTableDefault()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: -50), Tab, 0.0));
        Assert.Equal(1500.0, m.ControlRemainingMs);
    }

    [Fact]
    public void WithNoTableDefaultAndNoSlotDurationTheStatusIsIgnored()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        ActiveStatusTable noDefault = Table(0f, 0f, 0f, 0f);
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 0), noDefault, 0.0));
        Assert.Null(m.Status);                                              // 没有效果的不建集合
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 120), noDefault, 0.0));      // 槽里写了毫秒数就不看表
        Assert.Equal(120.0, m.ControlRemainingMs);
    }

    // ------------------------------------------------------------------ 等级差(怪物自己的等级就是受害者等级)

    [Fact]
    public void TheMonstersOwnLevelIsTheVictimLevelSoALowerMonsterLevelRaisesTheChance()
    {
        // 概率的等级差比率 100(每级差 ±1 个百分点,因子 1 + 差 × 0.01);状态等级 10、几率 50:怪物 5 级 → 差 +5 → 因子 1.05 → 52.5%;怪物 15 级 → 因子 0.95 → 47.5%
        ActiveStatusTable leveled = Table(levelRateForProb: 100f);
        using var low = Arena(new[] { 700 }, monsterLevel: 5);
        using var high = Arena(new[] { 700 }, monsterLevel: 15);
        Assert.Equal(5, Monster(low).Level);
        Assert.Equal(15, Monster(high).Level);
        Assert.Equal(ActiveStatusApply.Applied, Monster(low).ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 10), leveled, 0.51));       // 0.51 < 0.525
        Assert.Equal(ActiveStatusApply.Missed, Monster(high).ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 10), leveled, 0.51));       // 0.51 ≥ 0.475
        Assert.Equal(ActiveStatusApply.Applied, Monster(high).ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 10), leveled, 0.47));      // 0.47 < 0.475
    }

    [Fact]
    public void ALevelOneStatusIsAdjustedByTheLevelDifferenceAndACertainChanceIsNeverAdjusted()
    {
        // (旧版这里还有"等级 0 不修正"的一半:等级 0 的槽现在对怪物不生效,见 MonsterStatusLevelZeroTests;改成钉"等级 1 照样修正")
        // 比率 100:每级差 1 个百分点;状态等级 1、怪物 15 级 → 差 14、因子 1 − 0.14 = 0.86 → 50% 变 43%
        ActiveStatusTable leveled = Table(levelRateForProb: 100f);
        using var high = Arena(new[] { 700 }, monsterLevel: 15);
        MonsterActor m = Monster(high);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 1), leveled, 0.42));       // 0.42 < 0.43
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 1), leveled, 0.44));        // 不修正的话 0.44 < 0.5 会中
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 1000f, level: 10), leveled, 0.999));   // 必中不修正
    }

    // ------------------------------------------------------------------ 没有效果的情形

    [Fact]
    public void ANullSlotANullTableAreIgnoredWithoutCreatingTheSet()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(null, Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun), null, 0.0));
        Assert.Null(m.Status);
    }

    [Fact]
    public void ADeadOrGoneMonsterCannotBeControlledAndItsStatusIsClearedWhenItDies()
    {
        using var arena = Arena(new[] { 700, 710 }, hp: 100);
        MonsterActor dying = Monster(arena, 0);
        MonsterActor other = Monster(arena, 1);
        Assert.Equal(ActiveStatusApply.Applied, dying.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0));
        Assert.True(dying.ControlLocked);

        Assert.True(dying.ApplyHit(100, false, 0, false));                  // 致命一击:血量归零
        Assert.False(dying.IsAlive);
        Assert.False(dying.ControlLocked);                                  // 死了不算受控
        Assert.Empty(dying.Status.Active);                                  // 且被命中结算里的 ApplyHit 当场清空
        Assert.Equal(ActiveStatusApply.Ignored, dying.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));   // 已死:不再挂
        Assert.Empty(dying.Status.Active);

        int guard = 0;
        while (!dying.IsGone && guard++ < 2000)
        {
            Run(arena.Session, 1);
        }
        Assert.True(dying.IsGone);
        Assert.Equal(ActiveStatusApply.Ignored, dying.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));   // 已消失:不再挂
        Assert.Empty(dying.Status.Active);
        Assert.Null(other.Status);                                           // 另一个怪物不受影响
    }

    [Fact]
    public void ADeathThatDoesNotGoThroughApplyHitStillClearsTheStatusOnTheNextStep()
    {
        using var arena = Arena(new[] { 700 }, hp: 100);
        MonsterActor m = Monster(arena);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 5000), Tab, 0.0);
        Assert.True(m.ControlLocked);
        m.ActSelf.SetHp(0);                                                 // 脚本一类的死法(不走命中结算)
        Assert.False(m.IsAlive);
        Assert.False(m.ControlLocked);                                      // 清空要等下一步,但死了的怪物这一刻起就不算受控
        Assert.Equal(ActiveStatusKind.None, m.ControlKind);
        Assert.Equal(0.0, m.ControlRemainingMs);
        Run(arena.Session, 1);
        Assert.False(m.IsAlive);
        Assert.False(m.ControlLocked);
        Assert.Empty(m.Status.Active);                                       // Update 开头的清空兜底
    }

    [Fact]
    public void AKindThatDoesNotLockControlIsNeverTheControlEvenWhenItOutlastsTheStun()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Slow, duration: 500), Tab, 0.0));
        Assert.Single(m.Status.Active);                                     // 挂上了,但减速不让怪物失去控制
        Assert.False(m.ControlLocked);
        Assert.Equal(ActiveStatusKind.None, m.ControlKind);
        Assert.Equal(0.0, m.ControlRemainingMs);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        Assert.Equal(2, m.Status.Active.Count);
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);                 // 减速剩得更久(500 > 300),受控的种类仍是眩晕
        Assert.Equal(300.0, m.ControlRemainingMs);
    }

    [Fact]
    public void ClearStatusRemovesEverythingAndTheMonsterCanBeControlledAgain()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 5000), Tab, 0.0);
        m.ClearStatus();
        Assert.False(m.ControlLocked);
        Assert.Empty(m.Status.Active);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
    }

    // ------------------------------------------------------------------ 首领

    [Fact]
    public void ABossIsTreatedLikeAnOrdinaryMonsterAndThereIsNoBossSwitchAnyMore()
    {
        // MS-1-F2 R2(N-14):"首领是否抵抗"的布尔门删掉了——抗性是 .mob 里的数据(钉在 MonsterStatusResistanceTests);没有抗性数据的首领与普通怪物同等对待
        using var arena = Arena(new[] { 700 }, boss: true);
        MonsterActor boss = Monster(arena);
        Assert.True(boss.IsBoss);
        Assert.Equal(ActiveStatusApply.Applied, boss.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        Assert.True(boss.ControlLocked);
        Assert.Equal(300.0, boss.ControlRemainingMs);                        // 与普通怪物同样的时长,不折减
        Assert.Null(typeof(MonsterStatusRules).Assembly.GetType("Dnf.Play.MonsterStatusTuning"));   // 旧的布尔开关类已整个删除(钉死,免得被悄悄加回来)
    }
}
