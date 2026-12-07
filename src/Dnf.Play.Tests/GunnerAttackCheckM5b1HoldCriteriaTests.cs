using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerAttackCheck;
using static Dnf.Play.Tests.CheckAssert;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 在神枪手线 M5b-1 新增的第二批纯判据的两侧测试(G.8):保持阶段与交接缝(<see cref="GunnerAttackCheck.CheckHoldTimeline"/>、
/// <see cref="GunnerAttackCheck.CheckNoHold"/>、<see cref="GunnerAttackCheck.CheckHoldInterrupted"/>)、互斥(<see cref="GunnerAttackCheck.CheckBusy"/>、
/// <see cref="GunnerAttackCheck.CheckStateRefusal"/>)与回归(<see cref="GunnerAttackCheck.CheckRegression"/>)。
/// 与 <see cref="GunnerAttackCheckM5b1CriteriaTests"/> 同一个约定:每个比较位置都有"刚好够"的通过样例与"差一点"的失败样例,上下两侧各一份,
/// 每个失败样例只让它对应的那一项红(<see cref="CheckAssert.Only"/>);同一个样例必然违反两项时用 <see cref="CheckAssert.Exactly"/> 点名。判据是纯函数,所以样例里的数字允许前后矛盾(例如
/// "满时调用次数 0、之后总次数 1"),那只是为了让一个位置单独变红;真实采样里这些数字是同一个计数器在不同时刻的读数。
/// </summary>
public sealed class GunnerAttackCheckM5b1HoldCriteriaTests
{
    // ------------------------------------------------------------------ 保持阶段时间线

    private const int MinHold = 200;

    /// <summary>
    /// 一次正常的保持采样:命中 1 次、进入时主角被按住、跟踪的就是被打中的怪(序号 7)、进入时与差 1 毫秒时都没调交接缝、满 200 毫秒时恰调一次(保持时间恰 200)、之后不再调;
    /// <paramref name="answer"/> 为真时接手方接手(保持阶段记为已接手、主角仍在技能里、仍被按住),为假时结束并清账。
    /// </summary>
    private static HoldObs Good(bool answer = false, bool alive = true)
    {
        return new HoldObs(
            Entered: true, Hits: 1, HeldAtEntry: true, TargetId: 7, TrackedAtEntry: 7, CallsAtEntry: 0, CallsBefore: 0, CallsAtBoundary: 1, CallsLater: 1,
            ElapsedAtCall: MinHold, PresentAtCall: alive, TrackedAtCall: 7,
            PhaseAtEnd: answer ? AuxHoldPhase.TakenOver : AuxHoldPhase.None, InSkillAtEnd: answer, HeldAtEnd: answer);
    }

    private static List<(bool Ok, string What)> Timeline(HoldObs o, bool alive = true, bool answer = false, int minHold = MinHold)
    {
        return CheckHoldTimeline(o, minHold, alive, answer, "T");
    }

    [Theory]
    [InlineData(true, false)]      // 目标活着、接手方不接手:结束并清账
    [InlineData(true, true)]       // 目标活着、接手方接手:技能不结束
    [InlineData(false, false)]     // 目标在保持中死了:如实告知不在场
    public void ACompleteHoldTimelineIsGreenInEachOfTheThreeScenarios(bool alive, bool answer)
    {
        Green(Timeline(Good(answer, alive), alive, answer));
    }

    [Fact]
    public void AMissedHitIsRedAsNoHitAndNothingElse()
    {
        Only(Timeline(Good() with { Hits = 0 }), "没有打中前方的怪");
    }

    [Fact]
    public void AHitThatDidNotEnterTheHoldPhaseIsRedAndStopsThere()
    {
        // 没进保持阶段:后面那些读数都没有意义,只报"没进",不再往下判
        List<(bool Ok, string What)> checks = Timeline(Good() with { Entered = false });
        Only(checks, "打中了仍存活的怪却没有进保持阶段");
        Assert.Equal(2, checks.Count);
    }

    [Fact]
    public void NoHitAndNoEntryAreBothReportedWhenBothAreWrong()
    {
        Exactly(Timeline(Good() with { Hits = 0, Entered = false }), "没有打中前方的怪", "打中了仍存活的怪却没有进保持阶段");
    }

    [Fact]
    public void AHeroThatWasNotHeldAtEntryIsRed()
    {
        Only(Timeline(Good() with { HeldAtEntry = false }), "进保持阶段时主角没有被按住");
    }

    [Theory]
    [InlineData(6)]       // 序号差 1(小)
    [InlineData(8)]       // 序号差 1(大)
    [InlineData(-1)]      // 没跟踪任何怪
    public void TrackingAnotherMonsterThanTheOneThatWasHitIsRedAtEntry(int tracked)
    {
        Only(Timeline(Good() with { TrackedAtEntry = tracked }), "保持阶段跟踪的不是被打中的怪物");
    }

    [Fact]
    public void ACallAtTheMomentOfEntryIsRed()
    {
        Only(Timeline(Good() with { CallsAtEntry = 1 }), "刚进保持阶段就调了交接缝");
    }

    [Fact]
    public void ACallOneMillisecondBeforeTheMinimumHoldIsRedAsEarly()
    {
        Only(Timeline(Good() with { CallsBefore = 1 }), "保持没满最短毫秒就调了交接缝");
    }

    [Fact]
    public void NoCallAtTheMinimumHoldIsRedAsMissing()
    {
        Only(Timeline(Good() with { CallsAtBoundary = 0 }), "保持满了最短毫秒却没有调交接缝");
    }

    [Fact]
    public void TwoCallsAtTheMinimumHoldAreRedAsMoreThanOnce()
    {
        Only(Timeline(Good() with { CallsAtBoundary = 2 }), "保持满了最短毫秒调了不止一次交接缝");
    }

    [Fact]
    public void ASecondCallAfterTheHandoverIsRed()
    {
        Only(Timeline(Good() with { CallsLater = 2 }), "交接之后又调了交接缝");
    }

    [Fact]
    public void ACastThatHitMoreThanOnceStillEntersTheHoldPhaseAndIsGreen()
    {
        // "命中数 ≥ 1":一次施放里多段命中也算打中了(只写"恰好 1 次"的判据会把多段命中的技能判红)
        Green(Timeline(Good() with { Hits = 2 }));
        Green(Timeline(Good() with { Hits = 5 }));
    }

    [Fact]
    public void ASeamThatWasNeverCalledAtAllIsRedAsMissingAndNotAsCalledAgain()
    {
        // 满时没调、之后的总次数也是 0(整段保持里一次都没调):只红"没有调交接缝"一项;"交接之后又调了"是 ≤ 1,0 次不红
        Only(Timeline(Good() with { CallsAtBoundary = 0, CallsLater = 0 }), "保持满了最短毫秒却没有调交接缝");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void ACallCountBelowZeroIsNotZeroEitherAtEntryAndBeforeTheMinimum(int count)
    {
        // 计数读数必须恰好是 0:负数(计数倒退,探测坏了)也红,只写"≤ 0"的判据会放过
        Only(Timeline(Good() with { CallsAtEntry = count }), "刚进保持阶段就调了交接缝");
        Only(Timeline(Good() with { CallsBefore = count }), "保持没满最短毫秒就调了交接缝");
    }

    [Fact]
    public void TheHoldTimeTheSeamWasToldIsCheckedAgainstTheMinimumOnBothSides()
    {
        Only(Timeline(Good() with { ElapsedAtCall = MinHold - 1 }), "交接缝收到的保持时间不足最短毫秒");
        Only(Timeline(Good() with { ElapsedAtCall = MinHold + 1 }), "交接缝收到的保持时间超出最短毫秒");
        Green(Timeline(Good() with { ElapsedAtCall = MinHold }));
    }

    [Fact]
    public void TheMinimumHoldIsTheParameterAndNotAConstant()
    {
        // 同一份样本换最短保持:要求 150 时 200 超出,要求 250 时 200 不足
        Only(Timeline(Good(), minHold: 150), "交接缝收到的保持时间超出最短毫秒");
        Only(Timeline(Good(), minHold: 250), "交接缝收到的保持时间不足最短毫秒");
    }

    [Fact]
    public void AMonsterThatIsAliveButReportedAbsentIsRed()
    {
        Only(Timeline(Good(alive: true) with { PresentAtCall = false }, alive: true), "目标还活着,交接缝却被告知不在场");
    }

    [Fact]
    public void AMonsterThatIsDeadButReportedPresentIsRed()
    {
        Only(Timeline(Good(alive: false) with { PresentAtCall = true }, alive: false), "目标已经死了,交接缝却被告知仍在场");
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(-1)]
    public void ASeamToldAboutAnotherMonsterIsRed(int tracked)
    {
        Only(Timeline(Good() with { TrackedAtCall = tracked }), "交接缝收到的怪物序号不是被打中的那个");
    }

    [Fact]
    public void ATakenOverAnswerThatWasNotRecordedAsTakenOverIsRed()
    {
        Only(Timeline(Good(answer: true) with { PhaseAtEnd = AuxHoldPhase.None }, answer: true), "交接缝接手(回答 true)之后没有记为已接手");
        Only(Timeline(Good(answer: true) with { PhaseAtEnd = AuxHoldPhase.Holding }, answer: true), "交接缝接手(回答 true)之后没有记为已接手");
    }

    [Fact]
    public void ATakenOverAnswerThatEndedTheSkillOrReleasedTheHeroIsRed()
    {
        Only(Timeline(Good(answer: true) with { InSkillAtEnd = false }, answer: true), "交接缝接手之后技能被结束了");
        Only(Timeline(Good(answer: true) with { HeldAtEnd = false }, answer: true), "交接缝接手之后主角不再被按住");
    }

    [Fact]
    public void ADeclinedAnswerThatLeftTheHoldRecordedIsRed()
    {
        Only(Timeline(Good(answer: false) with { PhaseAtEnd = AuxHoldPhase.TakenOver }, answer: false), "交接缝没接手(回答 false)之后保持阶段没有清掉");
        Only(Timeline(Good(answer: false) with { PhaseAtEnd = AuxHoldPhase.Holding }, answer: false), "交接缝没接手(回答 false)之后保持阶段没有清掉");
    }

    [Fact]
    public void ADeclinedAnswerThatLeftTheSkillRunningOrTheHeroHeldIsRed()
    {
        Only(Timeline(Good(answer: false) with { InSkillAtEnd = true }, answer: false), "交接缝没接手之后技能没有结束");
        Only(Timeline(Good(answer: false) with { HeldAtEnd = true }, answer: false), "交接缝没接手之后主角仍被按住");
    }

    [Fact]
    public void TheAnswerFlagSelectsWhichEndStateIsExpected()
    {
        // 同一份"接手"样本按"没接手"判:三项末态都不对;反过来同理(回答的真假决定了期望的末态,不是写死一边)
        Exactly(Timeline(Good(answer: true), answer: false), "交接缝没接手(回答 false)之后保持阶段没有清掉", "交接缝没接手之后技能没有结束", "交接缝没接手之后主角仍被按住");
        Exactly(Timeline(Good(answer: false), answer: true), "交接缝接手(回答 true)之后没有记为已接手", "交接缝接手之后技能被结束了", "交接缝接手之后主角不再被按住");
    }

    // ------------------------------------------------------------------ 不保持

    private static HoldObs Quiet(int hits)
    {
        return new HoldObs(false, hits, CallsLater: 0, PhaseAtEnd: AuxHoldPhase.None);
    }

    [Fact]
    public void ASkillThatNeverEntersTheHoldPhaseIsGreenWhenTheHitCountMatchesTheExpectation()
    {
        Green(CheckNoHold(Quiet(0), false, "T"));       // 没命中的 S31
        Green(CheckNoHold(Quiet(1), true, "T"));        // 命中了的 S30
        Green(CheckNoHold(Quiet(2), true, "T"));        // 命中不止一次也只要求"至少一次"
    }

    [Fact]
    public void AHitWhereNoneWasExpectedIsRedAsAMeaninglessControl()
    {
        Only(CheckNoHold(Quiet(1), false, "T"), "本该没有命中却有命中,对照没有意义");
        Only(CheckNoHold(Quiet(2), false, "T"), "本该没有命中却有命中,对照没有意义");
    }

    [Fact]
    public void NoHitWhereOneWasExpectedIsRedAsAMeaninglessControl()
    {
        Only(CheckNoHold(Quiet(0), true, "T"), "没有打中前方的怪,对照没有意义");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void ANegativeCountIsNotTheExpectedZeroEitherForASkillThatMustNotHold(int count)
    {
        // 命中数、调用数的预期都是"恰好 0"(命中数为假时的预期):负数读数也红
        Only(CheckNoHold(Quiet(count), false, "T"), "本该没有命中却有命中,对照没有意义");
        Only(CheckNoHold(Quiet(1) with { CallsLater = count }, true, "T"), "不该调交接缝却调了");
        Only(CheckHoldInterrupted(Interrupted() with { CallsLater = count }, "T"), "保持中被打断之后还调了交接缝");
    }

    [Fact]
    public void EnteringTheHoldPhaseIsRedForASkillThatMustNotHold()
    {
        Only(CheckNoHold(Quiet(1) with { Entered = true }, true, "T"), "不该进保持阶段却进了");
    }

    [Fact]
    public void ACallToTheSeamIsRedForASkillThatMustNotHold()
    {
        Only(CheckNoHold(Quiet(1) with { CallsLater = 1 }, true, "T"), "不该调交接缝却调了");
    }

    [Theory]
    [InlineData(AuxHoldPhase.Holding)]
    [InlineData(AuxHoldPhase.TakenOver)]
    public void ALeftoverHoldRecordIsRedForASkillThatMustNotHold(AuxHoldPhase leftover)
    {
        Only(CheckNoHold(Quiet(1) with { PhaseAtEnd = leftover }, true, "T"), "结束时保持阶段没有清掉");
    }

    // ------------------------------------------------------------------ 保持中被打断

    private static HoldObs Interrupted()
    {
        return new HoldObs(true, 1, CallsLater: 0, PhaseAtEnd: AuxHoldPhase.None);
    }

    [Fact]
    public void AnInterruptedHoldWithoutACallAndWithoutARecordIsGreen()
    {
        Green(CheckHoldInterrupted(Interrupted(), "T"));
    }

    [Fact]
    public void AnInterruptSampleThatNeverEnteredTheHoldPhaseIsRedAsUnarranged()
    {
        Only(CheckHoldInterrupted(Interrupted() with { Entered = false }, "T"), "没进保持阶段,打断样本无从摆起");
    }

    [Fact]
    public void ACallToTheSeamAfterTheInterruptionIsRed()
    {
        Only(CheckHoldInterrupted(Interrupted() with { CallsLater = 1 }, "T"), "保持中被打断之后还调了交接缝");
    }

    [Theory]
    [InlineData(AuxHoldPhase.Holding)]
    [InlineData(AuxHoldPhase.TakenOver)]
    public void AHoldRecordLeftAfterTheInterruptionIsRed(AuxHoldPhase leftover)
    {
        Only(CheckHoldInterrupted(Interrupted() with { PhaseAtEnd = leftover }, "T"), "保持中被打断之后保持阶段没有清掉");
    }

    // ------------------------------------------------------------------ 互斥:进行中(含保持阶段)再按键

    private static RefusalObs Press(SkillCastResult result = SkillCastResult.Busy, bool inSkill = true, int mpBefore = 50, int mpAfter = 50, double cooldownBefore = 100, double cooldownAfter = 90)
    {
        return new RefusalObs(result, inSkill, mpBefore, mpAfter, cooldownBefore, cooldownAfter, 10);
    }

    private static BusyObs BusySample(RefusalObs press, bool premise = true, int skillBefore = 3, int skillAfter = 3, int castsBefore = 1, int castsAfter = 1)
    {
        return new BusyObs(premise, press, skillBefore, skillAfter, castsBefore, castsAfter);
    }

    [Fact]
    public void ABlockedPressInsideARunningSkillIsGreen()
    {
        Green(CheckBusy(BusySample(Press()), SkillCastResult.Busy, "T"));
        Green(CheckBusy(BusySample(Press(SkillCastResult.Cooldown)), SkillCastResult.Cooldown, "T"));         // 同一个键:冷却
    }

    [Fact]
    public void AFalsePremiseIsRed()
    {
        Only(CheckBusy(BusySample(Press(), premise: false), SkillCastResult.Busy, "T"), "前提不成立");
    }

    [Theory]
    [InlineData(SkillCastResult.Cast)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.NotBound)]
    public void AnyResultOtherThanTheExpectedBusyIsRed(SkillCastResult result)
    {
        Only(CheckBusy(BusySample(Press(result)), SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy");
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cast)]
    [InlineData(SkillCastResult.NoMp)]
    public void TheSameKeyExpectsACooldownAndAnythingElseIsRed(SkillCastResult result)
    {
        Only(CheckBusy(BusySample(Press(result)), SkillCastResult.Cooldown, "T"), "被挡住时的结果不是 Cooldown");
    }

    [Fact]
    public void AHeroPushedOutOfTheRunningSkillByTheBlockedPressIsRed()
    {
        Only(CheckBusy(BusySample(Press(inSkill: false)), SkillCastResult.Busy, "T"), "被挡住之后主角却离开了原来的技能");
    }

    [Fact]
    public void ABlockedPressThatSpentManaIsRedAndRecoveryIsNot()
    {
        Only(CheckBusy(BusySample(Press(mpAfter: 49)), SkillCastResult.Busy, "T"), "被挡住了还扣了魔法值");
        Green(CheckBusy(BusySample(Press(mpAfter: 51)), SkillCastResult.Busy, "T"));        // 恢复可以让魔法值变大
    }

    [Theory]
    [InlineData(90.0, true)]      // 前后之差恰等于过去的毫秒数
    [InlineData(80.0, true)]      // 差一步以内:容差一步,通过
    [InlineData(100.0, true)]     // 没动(冷却也该在走,但容差一步)
    [InlineData(79.0, false)]     // 比容差多走了 1:红(冷却被缩短或清零)
    [InlineData(101.0, false)]    // 倒着长了:红(冷却被重置或新启动)
    public void TheCooldownMustHaveRunOnlyByTheElapsedTimeWithAToleranceOfOneStep(double after, bool green)
    {
        List<(bool Ok, string What)> checks = CheckBusy(BusySample(Press(cooldownAfter: after)), SkillCastResult.Busy, "T");
        if (green)
        {
            Green(checks);
        }
        else
        {
            Only(checks, "被挡住时冷却被动过");
        }
    }

    [Fact]
    public void ADifferentSkillBeingCastAfterTheBlockedPressIsRed()
    {
        Only(CheckBusy(BusySample(Press(), skillAfter: 4), SkillCastResult.Busy, "T"), "被挡住之后主角正在放的技能变了");
        Only(CheckBusy(BusySample(Press(), skillAfter: 2), SkillCastResult.Busy, "T"), "被挡住之后主角正在放的技能变了");
    }

    [Fact]
    public void AChangedCastCounterIsRedInBothDirections()
    {
        Only(CheckBusy(BusySample(Press(), castsAfter: 2), SkillCastResult.Busy, "T"), "被挡住了施放总次数却变了");
        Only(CheckBusy(BusySample(Press(), castsBefore: 2, castsAfter: 1), SkillCastResult.Busy, "T"), "被挡住了施放总次数却变了");
    }

    // ------------------------------------------------------------------ 互斥:腾空、受伤、倒地时按键

    private static StateRefusalObs State(RefusalObs press, bool premise = true) => new StateRefusalObs(premise, press);

    [Fact]
    public void ABlockedPressInAnAirborneHurtOrDownStateIsGreen()
    {
        Green(CheckStateRefusal(State(Press(inSkill: false)), "T"));
    }

    [Fact]
    public void AHeroThatCouldNotBePutInTheStateIsRedAsAFalsePremise()
    {
        Only(CheckStateRefusal(State(Press(inSkill: false), premise: false), "T"), "前提不成立(没能把主角弄进这个状态)");
    }

    [Theory]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.NotBound)]
    public void AResultThatIsNotBusyIsRedBecauseTheStateItselfMustBlockTheCast(SkillCastResult result)
    {
        // 被冷却或蓝量挡住不算"状态不放宽":期望恰是 Busy
        Only(CheckStateRefusal(State(Press(result, inSkill: false)), "T"), "被挡住时的结果不是 Busy");
    }

    [Fact]
    public void ACastThatWentThroughIsRedAsNotBusyAndAsEnteringTheSkill()
    {
        Exactly(CheckStateRefusal(State(Press(SkillCastResult.Cast, inSkill: true)), "T"), "被挡住时的结果不是 Busy", "被挡住了主角却进了技能动作");
    }

    [Fact]
    public void ABusyResultThatStillPutTheHeroInTheSkillIsRed()
    {
        Only(CheckStateRefusal(State(Press(inSkill: true)), "T"), "被挡住了主角却进了技能动作");
    }

    [Fact]
    public void AStateRefusalThatSpentManaOrMovedTheCooldownIsRed()
    {
        Only(CheckStateRefusal(State(Press(inSkill: false, mpAfter: 49)), "T"), "被挡住了还扣了魔法值");
        Only(CheckStateRefusal(State(Press(inSkill: false, cooldownAfter: 79)), "T"), "被挡住时冷却被动过");
        Only(CheckStateRefusal(State(Press(inSkill: false, cooldownAfter: 101)), "T"), "被挡住时冷却被动过");
    }

    // ------------------------------------------------------------------ 回归:学了 S31 与没学

    private static RegressionObs Reg(int end = 200, int hits = 1, long damage = 100, int cost = 9, int cooldown = 5000)
    {
        return new RegressionObs(end, hits, damage, cost, cooldown);
    }

    [Fact]
    public void IdenticalObservationsWithAndWithoutTheNewSkillAreGreen()
    {
        Green(CheckRegression(Reg(), Reg(), "T"));
    }

    [Fact]
    public void AControlWithoutAnyHitIsRedAsMeaninglessOnly()
    {
        Only(CheckRegression(Reg(hits: 0), Reg(hits: 0), "T"), "对照组没有命中,回归对照没有意义");
    }

    [Theory]
    [InlineData(190, 200, "学了 S31 之后状态结束得更早")]
    [InlineData(210, 200, "学了 S31 之后状态结束得更晚")]
    public void TheEndTimeMustMatchOnBothSides(int with, int without, string phrase)
    {
        Only(CheckRegression(Reg(end: with), Reg(end: without), "T"), phrase);
    }

    [Theory]
    [InlineData(0, 1, "学了 S31 之后命中次数变少了")]
    [InlineData(2, 1, "学了 S31 之后命中次数变多了")]
    public void TheHitCountMustMatchOnBothSides(int with, int without, string phrase)
    {
        Only(CheckRegression(Reg(hits: with), Reg(hits: without), "T"), phrase);
    }

    [Theory]
    [InlineData(99, 100, "学了 S31 之后总伤害变低了")]
    [InlineData(101, 100, "学了 S31 之后总伤害变高了")]
    public void TheTotalDamageMustMatchOnBothSides(long with, long without, string phrase)
    {
        Only(CheckRegression(Reg(damage: with), Reg(damage: without), "T"), phrase);
    }

    [Theory]
    [InlineData(8, 9, "学了 S31 之后耗蓝变少了")]
    [InlineData(10, 9, "学了 S31 之后耗蓝变多了")]
    public void TheManaCostMustMatchOnBothSides(int with, int without, string phrase)
    {
        Only(CheckRegression(Reg(cost: with), Reg(cost: without), "T"), phrase);
    }

    [Theory]
    [InlineData(4999, 5000, "学了 S31 之后冷却变短了")]
    [InlineData(5001, 5000, "学了 S31 之后冷却变长了")]
    public void TheCooldownMustMatchOnBothSides(int with, int without, string phrase)
    {
        Only(CheckRegression(Reg(cooldown: with), Reg(cooldown: without), "T"), phrase);
    }

    // ------------------------------------------------------------------ 替身交接缝与情景表

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRecordingSeamKeepsEveryContextInOrderAndAnswersWithItsFlag(bool answer)
    {
        var recorder = new HoldRecorder { Answer = answer };
        IAuxCastHandover seam = recorder;
        var first = new AuxCastHandoverContext(default, true, 7, 200);
        var second = new AuxCastHandoverContext(default, false, -1, 210);
        Assert.Equal(answer, seam.TryHandOver(in first));
        Assert.Equal(answer, seam.TryHandOver(in second));
        Assert.Equal(2, recorder.Calls.Count);
        Assert.Equal(7, recorder.Calls[0].TrackedMonsterId);
        Assert.Equal(200, recorder.Calls[0].ElapsedMs);
        Assert.True(recorder.Calls[0].TrackedPresent);
        Assert.Equal(-1, recorder.Calls[1].TrackedMonsterId);
        Assert.False(recorder.Calls[1].TrackedPresent);
    }

    [Fact]
    public void TheRecordingSeamStartsEmptyAndDeclinesByDefault()
    {
        var recorder = new HoldRecorder();
        var ctx = new AuxCastHandoverContext(default, true, 1, 200);
        Assert.Empty(recorder.Calls);
        Assert.False(recorder.Answer);
        Assert.False(recorder.TryHandOver(in ctx));
    }

    [Fact]
    public void TheHoldScenariosArePinnedAsFiveNamedValues()
    {
        // 删掉或加一个情景,命令的保持核对就少了或多了一类样本:字面钉住
        Assert.Equal(
            new[] { "Alive", "AliveTaken", "Dead", "Interrupted", "NoHit" },
            Enum.GetNames(typeof(HoldScenario)));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Enum.GetValues(typeof(HoldScenario)).Cast<int>().ToArray());
    }

    [Fact]
    public void TheHeroStatesAndTheSessionCutsArePinnedAsNamedValues()
    {
        Assert.Equal(new[] { "Airborne", "Hurt", "Down" }, Enum.GetNames(typeof(HeroState)));
        Assert.Equal(new[] { "None", "WithoutS31", "LenderMissing", "LenderZero" }, Enum.GetNames(typeof(SessionCut)));
        Assert.Equal(new[] { "Forward", "None", "Reverse", "UpOnly", "DownOnly" }, Enum.GetNames(typeof(LungeInput)));
    }
}
