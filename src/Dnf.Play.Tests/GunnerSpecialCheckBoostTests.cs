using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerSpecialCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check special</c> 里 S47(挥击步变速)的判据与期望(<see cref="GunnerSpecialCheck"/> 里不依赖游戏数据的纯函数)的两侧测试,
/// 做法同 <see cref="GunnerSpecialCheckTests"/>:每个比较位置都有"刚好够"的通过样例与"差一点"的失败样例,上下两侧各一份,而且每个失败样例只让它对应的那一项红。
/// 样例数值全是合成的。要点:
/// <list type="bullet">
/// <item>变速因子的期望(<see cref="ExpectedBoostFactor"/>)在检查里独立写了一遍,这里与生产代码的 <see cref="GroundShotPlan.SwingPermilleWith"/> 在一整张表上逐点相等;</item>
/// <item>"加速链里按别的键"的期望表(<see cref="ExpectedInBoostChain"/>)钉成字面表;</item>
/// <item>两个挥击步各自按"量到的步数 × 一步 × 因子 ≈ 基线的同一步"比较,连发、终结弹、换弹三步与基线相同(差在一步内,上下各红)。</item>
/// </list>
/// 手算:男性方案挥击 1 占 190 毫秒、挥击 2 占 500 毫秒(量到的是 19 步与 50 步);加项 1000(千分,方案 1000)的因子是 2.0,加速链里是 9 步与 25 步(缩放后 180 与 500,各差 10 与 0 毫秒,
/// 在 (1 + 2.0) 步 = 30 毫秒的容差里);加项 250 的因子 1.25:挥击 1 步数 s 缩放后 12.5 × s,基线 190 毫秒,容差 22.5,所以 17 步(212.5,恰差 22.5)绿、18 步(225)红,14 步(175)绿、13 步(162.5)红。
/// </summary>
public sealed class GunnerSpecialCheckBoostTests
{
    private const GroundShotStep S1 = GroundShotStep.Swing1;
    private const GroundShotStep Bu = GroundShotStep.Burst;
    private const GroundShotStep S2 = GroundShotStep.Swing2;
    private const GroundShotStep Fi = GroundShotStep.Finisher;
    private const GroundShotStep Re = GroundShotStep.Reload;

    // ------------------------------------------------------------------ 工具

    private static string[] Failed(IEnumerable<(bool Ok, string What)> checks)
    {
        return checks.Where(c => !c.Ok).Select(c => c.What).ToArray();
    }

    private static void AssertGreen(IEnumerable<(bool Ok, string What)> checks)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 0, "期望全部通过,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    private static void AssertOnly(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 1 && failed[0].Contains(phrase, StringComparison.Ordinal),
            "期望恰有一项失败且含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    private static void AssertFails(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Any(w => w.Contains(phrase, StringComparison.Ordinal)), "期望有一项失败含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    private static NormalFacts Cycle(int swing1 = 19, int burst = 30, int swing2 = 50, int finisher = 20, int reload = 22, int bullets = 4, int overridden = 0, int skillDamage = 0,
        bool anySpecial = false)
    {
        return new NormalFacts(new[] { (S1, swing1), (Bu, burst), (S2, swing2), (Fi, finisher), (Re, reload) }, bullets, overridden, skillDamage, anySpecial);
    }

    /// <summary>基线(加速之前)的一轮、加速链的一轮、加速之后的一轮;缺省是方案 1000 加项 1000(因子 2.0)的一套自洽的量值。</summary>
    private static BoostObs Boost(NormalFacts? boosted = null, NormalFacts? before = null, NormalFacts? after = null, int plan = 1000, int add = 1000)
    {
        NormalFacts b = before ?? Cycle();
        return new BoostObs(b, boosted ?? Cycle(swing1: 9, swing2: 25), after ?? b, plan, add);
    }

    // ------------------------------------------------------------------ 变速因子的期望

    [Theory]
    [InlineData(1000, 0, 1.0)]
    [InlineData(1000, 250, 1.25)]
    [InlineData(1000, 500, 1.5)]
    [InlineData(1000, 1000, 2.0)]
    [InlineData(1250, 250, 1.2)]
    [InlineData(800, 200, 1.25)]
    [InlineData(1000, -500, 0.5)]
    [InlineData(1000, -999, 0.001)]       // 和恰为 1 千分:不夹
    [InlineData(1000, -1000, 0.001)]      // 和为 0:夹到下限 1 千分
    [InlineData(1000, -1001, 0.001)]      // 和为负:夹到下限 1 千分
    [InlineData(1000, -50000, 0.001)]
    [InlineData(1, 1, 2.0)]
    [InlineData(1, 0, 1.0)]
    [InlineData(2000000, 1000000, 1.5)]
    [InlineData(0, 100, 1.0)]             // 方案速度不是正数:按 1.0(另有一项判据红)
    [InlineData(-5, 100, 1.0)]
    public void TheExpectedBoostFactorIsPlanPlusAddOverPlanFlooredAtOnePermille(int plan, int add, double expected)
    {
        Assert.Equal(expected, ExpectedBoostFactor(plan, add), 9);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1250)]
    [InlineData(800)]
    [InlineData(3)]
    [InlineData(100000)]
    public void TheIndependentBoostFactorAgreesWithTheProductionSwingPermilleOnAGrid(int plan)
    {
        var p = new GroundShotPlan(5, 40, 60, plan, 1000);
        foreach (int add in new[] { -100000, -1001, -1000, -999, -500, -1, 0, 1, 7, 250, 500, 1000, 4096 })
        {
            Assert.Equal(p.SwingPermilleWith(add) / (double)plan, ExpectedBoostFactor(plan, add), 9);
        }
    }

    // ------------------------------------------------------------------ 加速链里按别的键的期望表

    [Theory]
    [InlineData("S47", "S47", SkillCastResult.Cooldown)]        // 自己的键:冷却(冷却检查在忙之前)
    [InlineData("S47", "S46", SkillCastResult.Cast)]            // 无条件类的特殊射击:放得出
    [InlineData("S47", "S49", SkillCastResult.Cast)]
    [InlineData("S47", "S48", SkillCastResult.Busy)]            // 条件类:忙
    [InlineData("S47", "S21", SkillCastResult.Busy)]            // 非成员:忙
    [InlineData("S47", "S04", SkillCastResult.Busy)]
    [InlineData("S47", "X99", SkillCastResult.Busy)]            // 不认识的:忙
    [InlineData("S46", "S46", SkillCastResult.Cooldown)]        // 表只看"自己的键"与"无条件类":换个 owner 同理
    [InlineData("S46", "S47", SkillCastResult.Cast)]
    public void TheKeyPressedInsideTheBoostedChainHasTheExpectedResultPerLabel(string owner, string other, SkillCastResult expected)
    {
        Assert.Equal(expected, ExpectedInBoostChain(owner, other));
    }

    // ------------------------------------------------------------------ 冷却内的样本:冷却还没过(两步的余量)

    [Theory]
    [InlineData(1300, 300, true)]       // 剩 1000
    [InlineData(351, 300, true)]        // 剩 51
    [InlineData(330, 300, true)]        // 剩 30
    [InlineData(321, 300, true)]        // 剩 21:比两步(20)多 1,算还没过
    [InlineData(320, 300, false)]       // 剩 20:恰为两步,不算
    [InlineData(319, 300, false)]       // 剩 19
    [InlineData(301, 300, false)]       // 剩 1
    [InlineData(300, 300, false)]       // 剩 0
    [InlineData(200, 300, false)]       // 过去的比冷却还长
    [InlineData(5000, 0, true)]
    [InlineData(21, 0, true)]
    [InlineData(20, 0, false)]
    [InlineData(0, 0, false)]           // 没有冷却:没有冷却内的样本
    [InlineData(-100, 50, false)]
    public void ACoolingSampleNeedsMoreThanTwoStepsOfCooldownLeft(int cooldownMs, int elapsedMs, bool expected)
    {
        Assert.Equal(20, 2 * StepMs);       // 表里的数按一步 10 毫秒手算;一步的长度改了这张表要跟着改
        Assert.Equal(expected, CoolingStillRunning(cooldownMs, elapsedMs));
    }

    // ------------------------------------------------------------------ 各步占的步数

    [Fact]
    public void TheTicksOfAStepAreTheSumOverAllItsRunsAndZeroWhenTheStepNeverCame()
    {
        var f = new NormalFacts(new[] { (S1, 7), (Bu, 3), (S1, 5), (Re, 4) }, 1, 0, 0, false);
        Assert.Equal(12, TicksOf(f, S1));
        Assert.Equal(3, TicksOf(f, Bu));
        Assert.Equal(4, TicksOf(f, Re));
        Assert.Equal(0, TicksOf(f, S2));
        Assert.Equal(0, TicksOf(f, Fi));
        Assert.Equal(0, TicksOf(new NormalFacts(Array.Empty<(GroundShotStep, int)>(), 0, 0, 0, false), S1));
    }

    // ------------------------------------------------------------------ 链形状

    [Fact]
    public void AGoodBoostedChainShapeIsGreen()
    {
        AssertGreen(CheckBoostShape(Boost(), "T"));
    }

    [Fact]
    public void ABoostedChainThatDoesNotWalkAllFiveStepsFromSwingOneInOrderIsRed()
    {
        var withoutReload = new NormalFacts(new[] { (S1, 9), (Bu, 30), (S2, 25), (Fi, 20) }, 4, 0, 0, false);
        var withoutSwing1 = new NormalFacts(new[] { (Bu, 30), (S2, 25), (Fi, 20), (Re, 22) }, 4, 0, 0, false);
        var swapped = new NormalFacts(new[] { (S1, 9), (S2, 25), (Bu, 30), (Fi, 20), (Re, 22) }, 4, 0, 0, false);
        var repeated = new NormalFacts(new[] { (S1, 9), (Bu, 30), (S2, 25), (Fi, 20), (Re, 22), (S1, 9) }, 4, 0, 0, false);
        var empty = new NormalFacts(Array.Empty<(GroundShotStep, int)>(), 4, 0, 0, false);
        foreach (NormalFacts bad in new[] { withoutReload, withoutSwing1, swapped, repeated, empty })
        {
            AssertOnly(CheckBoostShape(Boost(boosted: bad), "T"), "加速链没有从挥击 1 起走满五步");
        }
    }

    [Fact]
    public void ALitSpecialFlagInTheBoostedChainIsRed()
    {
        AssertOnly(CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, anySpecial: true)), "T"), "加速链里特殊标记亮了");
    }

    [Fact]
    public void ABoostedChainWithoutAnyBulletIsRedOnTheSampleCheckOnly()
    {
        // 基线也没有子弹:只有"没有放出子弹"一项红(多少的两项比较都是 0 对 0)
        AssertOnly(CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, bullets: 0), before: Cycle(bullets: 0)), "T"), "加速链没有放出子弹");
        // 基线有子弹:少放了,"没有放出子弹"与"比普通链少"两项都红
        List<(bool Ok, string What)> checks = CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, bullets: 0)), "T");
        AssertFails(checks, "加速链没有放出子弹");
        AssertFails(checks, "加速链放出的子弹比普通链少");
    }

    [Theory]
    [InlineData(3, "加速链放出的子弹比普通链少")]
    [InlineData(1, "加速链放出的子弹比普通链少")]
    [InlineData(5, "加速链放出的子弹比普通链多")]
    [InlineData(40, "加速链放出的子弹比普通链多")]
    public void ADifferentBulletCountThanTheBaselineCycleIsRedOnTheMatchingSide(int bullets, string phrase)
    {
        AssertOnly(CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, bullets: bullets)), "T"), phrase);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AnOverriddenOrSkillDamageBulletInTheBoostedChainIsRedOnTheMatchingCheck(int n)
    {
        AssertOnly(CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, overridden: n)), "T"), "加速链有 " + n + " 颗子弹带了覆盖");
        AssertOnly(CheckBoostShape(Boost(boosted: Cycle(swing1: 9, swing2: 25, skillDamage: n)), "T"), "加速链有 " + n + " 颗子弹的攻击信息是技能伤害");
    }

    // ------------------------------------------------------------------ 时长

    [Fact]
    public void AGoodBoostedChainDurationIsGreen()
    {
        AssertGreen(CheckBoostDurations(Boost(), "T"));
    }

    [Theory]
    [InlineData(1000, 250, 14, 40)]        // 因子 1.25:基线 190 / 500 毫秒;挥击 1 取 14 步(缩放后 175,偏快 15,绿)与挥击 2 取 40 步(缩放后 500)
    [InlineData(1000, 250, 17, 40)]        // 挥击 1 取 17 步:缩放后 212.5,恰好偏慢 22.5,绿
    [InlineData(1000, 500, 13, 33)]        // 因子 1.5:挥击 1 取 13 步(缩放后 195),挥击 2 取 33 步(缩放后 495)
    [InlineData(1000, 1000, 9, 25)]        // 因子 2.0
    [InlineData(1250, 250, 16, 42)]        // 方案 1250 加项 250:因子 1.2;挥击 1 取 16 步(缩放后 192),挥击 2 取 42 步(缩放后 504)
    [InlineData(1000, -500, 38, 100)]      // 加项为负:因子 0.5(另有"加项不是正数"一项红,这里只看挥击步的两条绿)
    public void TheTwoSwingStepsAreComparedToTheBaselineScaledByTheFactorOfTheSampledPlanAndAdd(int plan, int add, int swing1, int swing2)
    {
        List<(bool Ok, string What)> checks = CheckBoostDurations(Boost(boosted: Cycle(swing1: swing1, swing2: swing2), plan: plan, add: add), "T");
        string[] failed = Failed(checks);
        Assert.DoesNotContain(failed, w => w.Contains("挥击 1", StringComparison.Ordinal) || w.Contains("挥击 2", StringComparison.Ordinal));
        Assert.Equal(add > 0 ? 0 : 1, failed.Length);
    }

    [Theory]
    [InlineData(18, "T 挥击 1 比因子预期的慢")]        // 因子 1.25:18 步缩放后 225,偏慢 35 > 22.5
    [InlineData(40, "T 挥击 1 比因子预期的慢")]
    [InlineData(13, "T 挥击 1 比因子预期的快")]        // 13 步缩放后 162.5,偏快 27.5 > 22.5
    [InlineData(1, "T 挥击 1 比因子预期的快")]
    public void ASwingOneStepOffTheFactorByMoreThanTheToleranceIsRedOnTheMatchingSideOnly(int swing1, string phrase)
    {
        AssertOnly(CheckBoostDurations(Boost(boosted: Cycle(swing1: swing1, swing2: 40), add: 250), "T"), phrase);
    }

    [Theory]
    [InlineData(43, "T 挥击 2 比因子预期的慢")]        // 因子 1.25:挥击 2 基线 500;43 步缩放后 537.5,偏慢 37.5 > 22.5
    [InlineData(50, "T 挥击 2 比因子预期的慢")]        // 没有加速(与基线一样长)
    [InlineData(37, "T 挥击 2 比因子预期的快")]        // 37 步缩放后 462.5,偏快 37.5
    [InlineData(10, "T 挥击 2 比因子预期的快")]
    public void ASwingTwoStepOffTheFactorByMoreThanTheToleranceIsRedOnTheMatchingSideOnly(int swing2, string phrase)
    {
        AssertOnly(CheckBoostDurations(Boost(boosted: Cycle(swing1: 15, swing2: swing2), add: 250), "T"), phrase);
    }

    [Fact]
    public void OnlyOneOfTheTwoSwingsBeingBoostedIsRedOnTheOtherOne()
    {
        // 因子 2.0:只加速了挥击 2(挥击 1 与基线一样长)→ 挥击 1 偏慢;只加速了挥击 1 → 挥击 2 偏慢
        AssertOnly(CheckBoostDurations(Boost(boosted: Cycle(swing1: 19, swing2: 25)), "T"), "T 挥击 1 比因子预期的慢");
        AssertOnly(CheckBoostDurations(Boost(boosted: Cycle(swing1: 9, swing2: 50)), "T"), "T 挥击 2 比因子预期的慢");
        // 两个都没加速:两项都红
        List<(bool Ok, string What)> none = CheckBoostDurations(Boost(boosted: Cycle()), "T");
        AssertFails(none, "T 挥击 1 比因子预期的慢");
        AssertFails(none, "T 挥击 2 比因子预期的慢");
    }

    [Fact]
    public void AnUnmeasuredSwingStepIsRed()
    {
        var noSwing1 = new NormalFacts(new[] { (Bu, 30), (S2, 25), (Fi, 20), (Re, 22) }, 4, 0, 0, false);
        AssertFails(CheckBoostDurations(Boost(boosted: noSwing1), "T"), "T 挥击 1 的时长量不到");
        var noSwing2 = new NormalFacts(new[] { (S1, 9), (Bu, 30), (Fi, 20), (Re, 22) }, 4, 0, 0, false);
        AssertFails(CheckBoostDurations(Boost(boosted: noSwing2), "T"), "T 挥击 2 的时长量不到");
        NormalFacts noBaseline = new NormalFacts(new[] { (Bu, 30), (Fi, 20), (Re, 22) }, 4, 0, 0, false);
        AssertFails(CheckBoostDurations(Boost(before: noBaseline), "T"), "T 挥击 1 的时长量不到");
        AssertFails(CheckBoostDurations(Boost(before: noBaseline), "T"), "T 挥击 2 的时长量不到");
    }

    [Theory]
    [InlineData(GroundShotStep.Burst, "连发")]
    [InlineData(GroundShotStep.Finisher, "终结弹")]
    [InlineData(GroundShotStep.Reload, "换弹")]
    public void TheThreeOtherStepsMustKeepTheBaselineLengthWithinOneTickOnBothSides(GroundShotStep step, string name)
    {
        foreach (int delta in new[] { -1, 0, 1 })
        {
            AssertGreen(CheckBoostDurations(Boost(boosted: WithStep(Cycle(swing1: 9, swing2: 25), step, delta)), "T"));
        }
        foreach (int delta in new[] { -2, -9 })
        {
            AssertOnly(CheckBoostDurations(Boost(boosted: WithStep(Cycle(swing1: 9, swing2: 25), step, delta)), "T"), "加速链的" + name + "步比普通链短");
        }
        foreach (int delta in new[] { 2, 9 })
        {
            AssertOnly(CheckBoostDurations(Boost(boosted: WithStep(Cycle(swing1: 9, swing2: 25), step, delta)), "T"), "加速链的" + name + "步比普通链长");
        }
    }

    /// <summary>某一步的步数在基线(缺省的 <see cref="Cycle"/>)的基础上加 <paramref name="delta"/>,别的步照加速链的缺省值。</summary>
    private static NormalFacts WithStep(NormalFacts cycle, GroundShotStep step, int delta)
    {
        var steps = new List<(GroundShotStep Step, int Ticks)>();
        foreach ((GroundShotStep s, int ticks) in cycle.Steps)
        {
            steps.Add((s, s == step ? ticks + delta : ticks));
        }
        return new NormalFacts(steps, cycle.Bullets, cycle.Overridden, cycle.SkillDamage, cycle.AnySpecial);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void TheAddReadFromTheSkillDataMustBePositive(int add, bool green)
    {
        // 加项为 -1、0、1:因子 0.999、1.0、1.001,加速链与基线一样长也能过比例判据(容差吸收);只有"加项不是正数"这一项会红(0 与负数红、1 绿)
        List<(bool Ok, string What)> checks = CheckBoostDurations(Boost(boosted: Cycle(), add: add), "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, "技能数据里读到的挥击速度加项不是正数");
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1000, true)]
    [InlineData(0, false)]
    [InlineData(-1000, false)]
    public void ThePlanSwingSpeedMustBePositive(int plan, bool green)
    {
        // 方案速度非正:因子按 1.0,加速链与基线一样长 → 比例判据绿;加项取 0 以外的正数时只有"方案的挥击速度不是正数"一项红
        // 方案 1(千分)加项 1:因子 2.0,加速链的两个挥击步是基线的一半(10 步缩放后 200 对 190、25 步缩放后 500 对 500)
        NormalFacts boosted = plan == 1 ? Cycle(swing1: 10, swing2: 25) : Cycle();
        List<(bool Ok, string What)> checks = CheckBoostDurations(Boost(boosted: boosted, plan: plan, add: 1), "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, "开枪方案的挥击速度不是正数");
        }
    }

    // ------------------------------------------------------------------ 取消(普通链里按 S47 的键)

    private static GunnerAttackCheck.RefusalObs Refusal(SkillCastResult result, int mpBefore, int mpAfter, double cooldownBefore, double cooldownAfter)
    {
        return new GunnerAttackCheck.RefusalObs(result, false, mpBefore, mpAfter, cooldownBefore, cooldownAfter, StepMs);
    }

    private static SpecialCancelObs Allowed(int spent = 11, double cooldownBefore = 0, double cooldownAfter = 5000, bool special = false, bool active = true,
        GroundShotStep after = GroundShotStep.Swing1, SkillCastResult result = SkillCastResult.Cast)
    {
        return new SpecialCancelObs(Refusal(result, 100, 100 - spent, cooldownBefore, cooldownAfter), GroundShotStep.Burst, after, active, special, GroundShotStep.None);
    }

    [Fact]
    public void ACleanBoostCancelIsGreen()
    {
        AssertGreen(CheckBoostCancelAllowed(Allowed(), 11, "T"));
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.NotBound)]
    public void AKeyThatWasNotCastIsRedWhicheverRefusalItGot(SkillCastResult result)
    {
        AssertFails(CheckBoostCancelAllowed(Allowed(result: result), 11, "T"), "链里按它的键没有放出来");
    }

    [Fact]
    public void ACastThatLeftNoChainRunningIsRed()
    {
        AssertOnly(CheckBoostCancelAllowed(Allowed(active: false), 11, "T"), "放出之后加速链没有起来");
    }

    [Fact]
    public void ACastThatStartedASpecialChainInsteadOfAnOrdinaryOneIsRed()
    {
        AssertOnly(CheckBoostCancelAllowed(Allowed(special: true), 11, "T"), "放出之后起的是特殊链");
    }

    [Theory]
    [InlineData(GroundShotStep.Burst)]
    [InlineData(GroundShotStep.Swing2)]
    [InlineData(GroundShotStep.Finisher)]
    [InlineData(GroundShotStep.Reload)]
    [InlineData(GroundShotStep.None)]
    public void AFirstBoostedStepThatIsNotSwingOneIsRedWhicheverStepItIs(GroundShotStep after)
    {
        AssertOnly(CheckBoostCancelAllowed(Allowed(after: after), 11, "T"), "放出之后加速链的第一步不是挥击 1");
    }

    [Theory]
    [InlineData(10, "耗蓝扣少了")]
    [InlineData(0, "耗蓝扣少了")]
    [InlineData(12, "耗蓝扣多了")]
    [InlineData(22, "耗蓝扣多了")]
    public void SpendingLessOrMoreMpThanTheCostIsRedOnTheMatchingSide(int spent, string phrase)
    {
        AssertOnly(CheckBoostCancelAllowed(Allowed(spent: spent), 11, "T"), phrase);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5000, 5000)]
    [InlineData(5000, 4990)]
    public void ACooldownThatDidNotGoUpIsRed(double before, double after)
    {
        AssertOnly(CheckBoostCancelAllowed(Allowed(cooldownBefore: before, cooldownAfter: after), 11, "T"), "冷却没有启动");
    }

    // ------------------------------------------------------------------ 挥击比例判据的步名参数

    [Fact]
    public void TheSwingRatioCheckNamesTheSwingStepItWasGivenAndKeepsSwingTwoAsTheDefault()
    {
        Assert.Contains(CheckSwingRatio(100, 100, 1.0, "T"), c => c.What == "T 挥击 2 的时长量不到");
        Assert.Contains(CheckSwingRatio(100, 100, 1.0, "T", "挥击 1"), c => c.What == "T 挥击 1 的时长量不到");
        AssertOnly(CheckSwingRatio(300, 300, 2.0, "T", "挥击 1"), "T 挥击 1 比因子预期的慢");
        AssertOnly(CheckSwingRatio(100, 300, 1.0, "T", "挥击 1"), "T 挥击 1 比因子预期的快");
    }
}
