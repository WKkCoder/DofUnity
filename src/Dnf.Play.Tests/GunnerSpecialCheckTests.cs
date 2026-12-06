using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerSpecialCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check special</c> 的判据(<see cref="GunnerSpecialCheck"/> 里不依赖游戏数据的纯函数)的两侧测试:
/// M4W-F1 的教训是"只拦一侧的判据会放过另一侧的同类错误",所以这里每个比较位置都有"刚好够"的通过样例与"差一点"的失败样例,上下两侧各一份
/// (整数边界差 1、毫秒边界差一步、浮点边界差一个容差),而且每个失败样例都只让它对应的那一项红(<see cref="AssertOnly"/>),不会被别的项顺带抓到而掩盖这一项漏拦。
/// 样例数值全是合成的(与本机数据无关);要用引擎常量的地方(起点帧、尾量分子)一律写常量名。
/// <para>
/// 另有两类钉子:禁止表与期望表钉成字面集合(数据驱动的循环会随表一起缩水,表被删一项测试也跟着少一项),
/// 以及本检查里独立写的两条公式(挥击因子、终结弹步时长)与生产代码里的同名公式在一整张表上逐点相等。
/// </para>
/// </summary>
public sealed class GunnerSpecialCheckTests
{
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

    /// <summary>恰好一项判据红,而且说明里带 <paramref name="phrase"/>。</summary>
    private static void AssertOnly(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 1 && failed[0].Contains(phrase, StringComparison.Ordinal),
            "期望恰有一项失败且含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>至少有一项红,而且其中一项的说明带 <paramref name="phrase"/>(一个坏样例同时违反两个条件时用)。</summary>
    private static void AssertFails(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Any(w => w.Contains(phrase, StringComparison.Ordinal)), "期望有一项失败含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    // ------------------------------------------------------------------ 期望表钉成字面集合

    [Fact]
    public void TheExpectedLabelSetIsPinnedAsALiteral()
    {
        // 预期集合是数据驱动循环的源头:表缩水时下面所有"逐条"测试一起缩水,所以集合本身钉成字面量
        Assert.Equal(new[] { "S46", "S47", "S48", "S49" }, Labels);
        Assert.Equal(new[] { "S58", "S33", "S30", "S21", "S04" }, OtherKeyLabels.ToArray());
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload }, ChainSteps);
    }

    [Theory]
    [InlineData("S46", GunnerShotCancelClass.Unconditional, false, true, false, true, false)]
    [InlineData("S47", GunnerShotCancelClass.Unconditional, false, false, false, true, true)]
    [InlineData("S48", GunnerShotCancelClass.ConditionalOnObject, false, true, false, true, false)]
    [InlineData("S49", GunnerShotCancelClass.Unconditional, true, false, true, false, false)]
    public void TheExpectationTablePerLabelIsPinnedAsALiteral(string label, GunnerShotCancelClass cancel, bool endsStanding, bool hasFactor, bool ownBase, bool reload, bool boost)
    {
        Assert.Equal(cancel, ExpectedCancel(label));
        Assert.Equal(endsStanding, ExpectedEndsStanding(label));
        Assert.Equal(hasFactor, HasSwingFactor(label));
        Assert.Equal(ownBase, HasOwnFinisherBase(label));
        Assert.Equal(reload, ExpectsReload(label));
        Assert.Equal(boost, IsBoost(label));
    }

    [Fact]
    public void TheAliasHelpersArePinnedAsALiteral()
    {
        Assert.Equal("S46", AliasSourceLabel);
        Assert.True(IsAlias("S48"));
        Assert.False(IsAlias("S46"));
        Assert.False(IsAlias("S47"));
        Assert.False(IsAlias("S49"));
        Assert.False(CancelsNormalChain("S48"));
        Assert.True(CancelsNormalChain("S46"));
        Assert.True(CancelsNormalChain("S47"));
        Assert.True(CancelsNormalChain("S49"));
        Assert.Equal(new[] { "S46", "S48" }, LearnFor("S48").ToArray());           // 别名技能先学它借用的那一条
        Assert.Equal(new[] { "S46" }, LearnFor("S46").ToArray());
        Assert.Equal(new[] { "S47" }, LearnFor("S47").ToArray());
        Assert.Equal(new[] { "S49" }, LearnFor("S49").ToArray());
    }

    [Fact]
    public void TheSpecialChainStepsToProbeIncludeTheReloadStepOnlyForTheReloadingKind()
    {
        Assert.Equal(new[] { GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload }, SpecialSteps("S46").ToArray());
        Assert.Equal(new[] { GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload }, SpecialSteps("S48").ToArray());
        Assert.Equal(new[] { GroundShotStep.Swing2, GroundShotStep.Finisher }, SpecialSteps("S49").ToArray());
    }

    [Fact]
    public void TheJobFilterSelectsOneGunnerJobOrBoth()
    {
        Assert.Equal(new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob }, SelectedJobs(-1));
        Assert.Equal(new[] { JobCombatProfile.GunnerJob }, SelectedJobs(JobCombatProfile.GunnerJob));
        Assert.Equal(new[] { JobCombatProfile.FemaleGunnerJob }, SelectedJobs(JobCombatProfile.FemaleGunnerJob));
    }

    // ------------------------------------------------------------------ 两条独立写的公式

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(25, 1.25)]
    [InlineData(50, 1.5)]
    [InlineData(100, 2.0)]
    [InlineData(-50, 0.5)]
    [InlineData(-99, 0.01)]
    [InlineData(-100, 1.0)]            // 因子恰为 0 不是正数:按 1.0
    [InlineData(-101, 1.0)]            // 因子为负:按 1.0
    [InlineData(-1000, 1.0)]
    [InlineData(100000, 1001.0)]
    public void TheExpectedSwingFactorIsOnePlusColumnTimesOnePercentAndOneWhenNotPositive(int column, double expected)
    {
        Assert.Equal(expected, ExpectedSwingFactor(column), 9);
        Assert.Equal(GunnerSpecialShotRules.SwingFactor(column), ExpectedSwingFactor(column), 9);       // 与生产代码的同一条公式逐点相等
    }

    [Theory]
    [InlineData(40, 60, 1000, null, 200L)]             // 100 + 100000 ÷ 1000
    [InlineData(40, 60, 1000, 100, 200L)]              // 底数 100 与普通尾量逐位相等
    [InlineData(40, 60, 2000, null, 150L)]             // 换弹更快:100 + 100000 ÷ 2000
    [InlineData(40, 60, 500, null, 300L)]
    [InlineData(40, 60, 1, null, 100100L)]             // 换弹速度千分取最小值
    [InlineData(0, 0, 1, null, 100000L)]
    [InlineData(0, 0, 3, null, 33333L)]                // 整数除法向零取整
    [InlineData(40, 60, 1000, 150, 250L)]              // 技能自己的底数
    [InlineData(40, 60, 1000, 0, 100L)]
    [InlineData(40, 60, 1000, -50, 100L)]              // 底数为负按 0
    [InlineData(40, 60, 3, 100, 33433L)]
    [InlineData(40, 60, 100000, 1, 100L)]              // 换弹速度千分极大:尾量被除到 0
    [InlineData(40, 60, 1, int.MaxValue, 2147483647100L)]       // 底数极大也不溢出
    public void TheExpectedFinisherMsIsTheDelayPlusGapPlusTheTailBaseTimesOneThousandOverTheReloadSpeed(int delay, int gap, int reload, int? baseValue, long expected)
    {
        Assert.Equal(expected, ExpectedFinisherMs(delay, gap, reload, baseValue));
    }

    [Theory]
    [InlineData(40, 60, 1000)]
    [InlineData(40, 60, 2000)]
    [InlineData(0, 0, 1)]
    [InlineData(25, 75, 820)]
    [InlineData(100, 0, 3)]
    [InlineData(0, 7, 250000)]
    public void TheIndependentFinisherFormulaAgreesWithTheProductionOneOnAGrid(int delay, int gap, int reload)
    {
        var plan = new GroundShotPlan(5, delay, gap, 1000, reload);
        Assert.Equal(plan.FinisherEndMs, ExpectedFinisherMs(delay, gap, reload, null));
        foreach (int baseValue in new[] { -5, 0, 1, 99, 100, 150, 4000 })
        {
            Assert.Equal(plan.FinisherEndMsFor(baseValue), ExpectedFinisherMs(delay, gap, reload, baseValue));
        }
    }

    // ------------------------------------------------------------------ 登记

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static readonly string[] Expected = { "S46", "S47", "S48", "S49" };

    /// <summary>登记表里每条技能该有的取消类别(这里独立再写一遍,与检查里的期望表互相印证):S48 是条件类,别的是无条件。</summary>
    private static GunnerShotCancelClass ClassOf(string label) => label == "S48" ? GunnerShotCancelClass.ConditionalOnObject : GunnerShotCancelClass.Unconditional;

    private static readonly ShotScopeProbe Clean = new ShotScopeProbe(0, 0, 0);

    private static List<RegisteredShot> FullRegistration()
    {
        return Jobs.SelectMany(j => Expected.Select(l => new RegisteredShot(j, l, ClassOf(l)))).ToList();
    }

    private static List<(bool Ok, string What)> Registration(IReadOnlyList<RegisteredShot> entries, ShotScopeProbe probe)
    {
        return CheckRegistration(entries, Jobs, Expected, probe);
    }

    [Fact]
    public void ACompleteRegistrationWithACleanProbeIsGreen()
    {
        AssertGreen(Registration(FullRegistration(), Clean));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S46")]
    [InlineData(JobCombatProfile.GunnerJob, "S47")]
    [InlineData(JobCombatProfile.GunnerJob, "S48")]
    [InlineData(JobCombatProfile.GunnerJob, "S49")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S46")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S47")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S48")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S49")]
    public void ARegistrationMissingOneEntryOfOneJobIsRed(int job, string label)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Remove(new RegisteredShot(job, label, ClassOf(label)));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的登记里少了 " + label);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S46")]
    [InlineData(JobCombatProfile.GunnerJob, "S47")]
    [InlineData(JobCombatProfile.GunnerJob, "S48")]
    [InlineData(JobCombatProfile.GunnerJob, "S49")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S46")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S47")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S48")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S49")]
    public void ARegistrationWithOneEntryTwiceIsRed(int job, string label)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Add(new RegisteredShot(job, label, ClassOf(label)));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的登记里 " + label + " 重复了");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ARegistrationWithAnExtraEntryOutsideTheExpectedSetIsRed(int job)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Add(new RegisteredShot(job, "S99", GunnerShotCancelClass.Unconditional));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的登记里多了 1 条本批预期之外的项");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void AnEntryRegisteredUnderAJobOutsideTheGunnerFamilyIsRed(int job)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Add(new RegisteredShot(job, "S46", GunnerShotCancelClass.Unconditional));
        AssertOnly(Registration(entries, Clean), "登记在枪手系之外的职业下的项有 1 条");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnEntryWithoutAnAnonymousLabelIsRed(int job)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Add(new RegisteredShot(job, "", GunnerShotCancelClass.Unconditional));
        AssertFails(Registration(entries, Clean), "有 1 条登记没有匿名号");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S46", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.GunnerJob, "S46", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    [InlineData(JobCombatProfile.GunnerJob, "S47", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.GunnerJob, "S47", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    [InlineData(JobCombatProfile.GunnerJob, "S48", GunnerShotCancelClass.None, "ConditionalOnObject")]
    [InlineData(JobCombatProfile.GunnerJob, "S48", GunnerShotCancelClass.Unconditional, "ConditionalOnObject")]
    [InlineData(JobCombatProfile.GunnerJob, "S49", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.GunnerJob, "S49", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S46", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S46", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S47", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S47", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S48", GunnerShotCancelClass.None, "ConditionalOnObject")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S48", GunnerShotCancelClass.Unconditional, "ConditionalOnObject")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S49", GunnerShotCancelClass.None, "Unconditional")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S49", GunnerShotCancelClass.ConditionalOnObject, "Unconditional")]
    public void AnEntryWhoseCancelClassIsNotTheExpectedOneIsRedWhicheverWrongClassItHas(int job, string label, GunnerShotCancelClass wrong, string expectedName)
    {
        List<RegisteredShot> entries = FullRegistration();
        entries.Remove(new RegisteredShot(job, label, ClassOf(label)));
        entries.Add(new RegisteredShot(job, label, wrong));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的 " + label + " 的取消类别不是预期的 " + expectedName);
    }

    [Theory]
    [InlineData(1, 0, 0, "被别的职业或不带职业的查询查到了 1 次")]
    [InlineData(7, 0, 0, "被别的职业或不带职业的查询查到了 7 次")]
    [InlineData(0, 1, 0, "被自己的职业查不到 1 次")]
    [InlineData(0, 3, 0, "被自己的职业查不到 3 次")]
    [InlineData(0, 0, 1, "同时登记在另一张作用域表里 1 次")]
    [InlineData(0, 0, 2, "同时登记在另一张作用域表里 2 次")]
    public void EachNonZeroScopeProbeCountMakesExactlyItsOwnCheckRed(int leaked, int misses, int overlaps, string phrase)
    {
        AssertOnly(Registration(FullRegistration(), new ShotScopeProbe(leaked, misses, overlaps)), phrase);
    }

    [Fact]
    public void TheDefaultRegistryPassesTheRegistrationCheckAndListsExactlyTheEightExpectedEntries()
    {
        (List<RegisteredShot> entries, ShotScopeProbe probe) = SampleRegistration(SkillRecipes.Default);
        Assert.Equal(new ShotScopeProbe(0, 0, 0), probe);
        Assert.Equal(
            new HashSet<RegisteredShot>
            {
                new(JobCombatProfile.GunnerJob, "S46", GunnerShotCancelClass.Unconditional),
                new(JobCombatProfile.GunnerJob, "S47", GunnerShotCancelClass.Unconditional),
                new(JobCombatProfile.GunnerJob, "S48", GunnerShotCancelClass.ConditionalOnObject),
                new(JobCombatProfile.GunnerJob, "S49", GunnerShotCancelClass.Unconditional),
                new(JobCombatProfile.FemaleGunnerJob, "S46", GunnerShotCancelClass.Unconditional),
                new(JobCombatProfile.FemaleGunnerJob, "S47", GunnerShotCancelClass.Unconditional),
                new(JobCombatProfile.FemaleGunnerJob, "S48", GunnerShotCancelClass.ConditionalOnObject),
                new(JobCombatProfile.FemaleGunnerJob, "S49", GunnerShotCancelClass.Unconditional),
            },
            entries.ToHashSet());
        Assert.Equal(8, entries.Count);
        AssertGreen(Registration(entries, probe));
    }

    private static SkillRecipes WithShotUnder(int job)
    {
        return SkillRecipes.Default.WithJobScoped(jobShots: new[] { new JobShotEntry(job, SkillRecipes.GunnerSpecialS46(SpecialShotData.S46Id), "S46", GunnerShotCancelClass.Unconditional) });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(10)]
    public void AShotRegisteredUnderAJobOutsideTheGunnerFamilyIsSeenAsALeakOnEveryOtherJobAndAsAnOutsideEntry(int job)
    {
        // 探测对每个非枪手职业(0 到 10)都问一遍:S46 这个号在枪手两职业各一条、再加这一条越界的,每条都被越界的职业查到 → 3 次
        (List<RegisteredShot> entries, ShotScopeProbe probe) = SampleRegistration(WithShotUnder(job));
        Assert.Equal(new ShotScopeProbe(3, 0, 0), probe);
        Assert.Equal(9, entries.Count);
        List<(bool Ok, string What)> checks = Registration(entries, probe);
        AssertFails(checks, "被别的职业或不带职业的查询查到了 3 次");
        AssertFails(checks, "登记在枪手系之外的职业下的项有 1 条");
    }

    [Theory]
    [InlineData("jobBuffs")]
    [InlineData("jobGuards")]
    [InlineData("jobThrows")]
    [InlineData("jobRecipes")]
    public void ASkillAlsoRegisteredInAnotherScopedTableUnderTheSameJobIsCountedAsAnOverlapOnce(string table)
    {
        int id = SpecialShotData.S46Id;
        int job = JobCombatProfile.GunnerJob;
        SkillRecipes recipes = table switch
        {
            "jobBuffs" => SkillRecipes.Default.WithJobScoped(jobBuffs: new[] { new JobBuffEntry(job, SkillRecipes.GunnerBuffS21(id)) }),
            "jobGuards" => SkillRecipes.Default.WithJobScoped(jobGuards: new[] { new JobGuardEntry(job, new GuardRecipe(id, 0, 0, 0, 1, 2, 3)) }),
            "jobThrows" => SkillRecipes.Default.WithJobScoped(jobThrows: new[] { new JobThrowEntry(job, SkillRecipes.GunnerHoldingS04(id, id + 100000)) }),
            _ => SkillRecipes.Default.WithJobScoped(jobRecipes: new[] { new JobRecipeEntry(job, SkillRecipes.GunnerAttackS33(id), "X1") }),
        };
        (List<RegisteredShot> entries, ShotScopeProbe probe) = SampleRegistration(recipes);
        Assert.Equal(new ShotScopeProbe(0, 0, 1), probe);
        List<(bool Ok, string What)> checks = Registration(entries, probe);
        AssertFails(checks, "同时登记在另一张作用域表里 1 次");
        // 普通配方表里的同号项会改变这条技能的取消类别(配方的类别优先),所以那一种多红一项取消类别;其余三种只红重叠这一项
        Assert.Equal(table == "jobRecipes" ? 2 : 1, Failed(checks).Length);
    }

    [Fact]
    public void ASkillRegisteredInAnotherScopedTableUnderAnotherJobIsNotAnOverlap()
    {
        // 重叠按"同一个(职业,技能号)"算:别的职业下登记同一个号不算本批的重叠(别的职业的表本来就各管各的)
        SkillRecipes recipes = SkillRecipes.Default.WithJobScoped(jobBuffs: new[] { new JobBuffEntry(0, SkillRecipes.GunnerBuffS21(SpecialShotData.S46Id)) });
        (List<RegisteredShot> _, ShotScopeProbe probe) = SampleRegistration(recipes);
        Assert.Equal(0, probe.ClassOverlaps);
    }

    // ------------------------------------------------------------------ 时间线 → 事实

    private static IEnumerable<GroundShotStep> Rep(params (GroundShotStep Step, int Ticks)[] runs)
    {
        foreach ((GroundShotStep step, int ticks) in runs)
        {
            for (int i = 0; i < ticks; i++)
            {
                yield return step;
            }
        }
    }

    private static ChainTimeline Tl(IEnumerable<GroundShotStep> steps, int[] releases = null, int[] bullets = null, int firstFrame = 2, bool[] special = null, bool pos = true,
        bool face = true, bool standing = true)
    {
        List<GroundShotStep> s = steps.ToList();
        List<bool> flags = special != null ? special.ToList() : s.Select(x => x != GroundShotStep.None).ToList();
        return new ChainTimeline(s, flags, releases ?? Array.Empty<int>(), bullets ?? Array.Empty<int>(), firstFrame, pos, face, standing);
    }

    private const GroundShotStep S1 = GroundShotStep.Swing1;
    private const GroundShotStep Bu = GroundShotStep.Burst;
    private const GroundShotStep S2 = GroundShotStep.Swing2;
    private const GroundShotStep Fi = GroundShotStep.Finisher;
    private const GroundShotStep Re = GroundShotStep.Reload;
    private const GroundShotStep No = GroundShotStep.None;

    [Fact]
    public void ATypicalReloadingChainTimelineYieldsTheExpectedFacts()
    {
        // 挥击 2 三步、终结弹五步(第 3 步是它的第一步,放行在第 5 步)、换弹四步、再一步已结束
        ChainFacts f = Derive(Tl(Rep((S2, 3), (Fi, 5), (Re, 4), (No, 1)), releases: new[] { 5 }, bullets: new[] { 5 }, firstFrame: 2));
        Assert.Equal(
            new ChainFacts(S2, false, false, true, true, true, true, true, true, 1, 1, 2, 30, 50, 20, true, true, true),
            f);
    }

    [Fact]
    public void ATypicalStandingEndChainTimelineHasNoReload()
    {
        ChainFacts f = Derive(Tl(Rep((S2, 2), (Fi, 6), (No, 1)), releases: new[] { 4 }, bullets: new[] { 4 }));
        Assert.False(f.SawReload);
        Assert.Equal((20, 60, 20), (f.SwingMs, f.FinisherMs, f.ReleaseOffsetMs));
        Assert.True(f.OrderOk && f.Finished);
    }

    [Fact]
    public void ANormalLookingChainFromSwingOneShowsTheFirstStepAndTheEarlyStepsItMustNotHave()
    {
        ChainFacts f = Derive(Tl(Rep((S1, 2), (Bu, 3), (S2, 2), (Fi, 2), (Re, 2), (No, 1))));
        Assert.Equal(S1, f.FirstStep);
        Assert.True(f.SawSwing1 && f.SawBurst && f.SawSwing2 && f.SawFinisher && f.SawReload && f.OrderOk);
    }

    /// <summary>"没挪位"与"没转身"两个布尔各回各的事实字段;用一真一假的不对称样本钉住(两个都真或都假看不出两个字段被调换)。</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ThePositionAndFacingFlagsGoToTheirOwnFactsAndAreNeverSwapped(bool pos, bool face)
    {
        ChainFacts f = Derive(Tl(Rep((S2, 2), (Fi, 2), (No, 1)), pos: pos, face: face));

        Assert.Equal((pos, face), (f.PositionKept, f.FacingKept));
    }

    [Fact]
    public void TheStepSequenceIsOrderOkOnlyWhenItNeverGoesBackAndNeverBreaksInTheMiddle()
    {
        Assert.False(Derive(Tl(Rep((Fi, 2), (S2, 2), (No, 1)))).OrderOk);                      // 回头:终结弹 → 挥击 2
        Assert.False(Derive(Tl(Rep((S2, 2), (Fi, 2), (S2, 2), (No, 1)))).OrderOk);             // 挥击 2 又出现(不是紧挨着的重复)
        Assert.False(Derive(Tl(Rep((S2, 2), (No, 1), (Fi, 2), (No, 1)))).OrderOk);             // 中途断了又起来
        Assert.False(Derive(Tl(Rep((S2, 2), (Fi, 2), (Bu, 2), (No, 1)))).OrderOk);             // 终结弹之后回到连发
        Assert.False(Derive(Tl(Rep((S2, 1), (Fi, 1), (Re, 1), (Fi, 1), (No, 1)))).OrderOk);    // 换弹之后又回终结弹
        Assert.True(Derive(Tl(Rep((S2, 2), (Fi, 2), (Re, 2), (No, 1)))).OrderOk);
        Assert.True(Derive(Tl(Rep((S2, 1), (Fi, 1), (No, 3)))).OrderOk);                       // 链结束之后的 None 不算断
    }

    [Fact]
    public void TheSpecialFlagIsThroughoutOnlyWhenEveryActiveTickCarriesIt()
    {
        var steps = Rep((S2, 2), (Fi, 2), (No, 1)).ToList();
        Assert.True(Derive(Tl(steps, special: new[] { true, true, true, true, false })).SpecialThroughout);        // 结束那一步标记灭了不算丢
        Assert.False(Derive(Tl(steps, special: new[] { true, false, true, true, false })).SpecialThroughout);      // 中间一步丢了
        Assert.False(Derive(Tl(steps, special: new[] { false, true, true, true, false })).SpecialThroughout);      // 第一步就没亮
        Assert.False(Derive(Tl(steps, special: new[] { true, true, true, false, false })).SpecialThroughout);      // 最后一个活动步没亮
        Assert.False(Derive(Tl(steps, special: new[] { true, true })).SpecialThroughout);                          // 标记记录比步数短:缺的按没亮算
    }

    [Fact]
    public void AChainThatWasStillRunningAtTheCapIsNotFinished()
    {
        Assert.True(Derive(Tl(Rep((S2, 2), (Fi, 2), (No, 1)))).Finished);
        Assert.False(Derive(Tl(Rep((S2, 2), (Fi, 2)))).Finished);
        Assert.False(Derive(Tl(Array.Empty<GroundShotStep>())).Finished);
    }

    [Fact]
    public void TheReleaseOffsetIsMeasuredFromTheFirstFinisherTickAndOnlyWhenBothExist()
    {
        // 终结弹第一步在下标 3
        ChainTimeline Make(int[] releases) => Tl(Rep((S2, 3), (Fi, 7), (No, 1)), releases: releases);
        Assert.Equal(0, Derive(Make(new[] { 3 })).ReleaseOffsetMs);
        Assert.Equal(50, Derive(Make(new[] { 8 })).ReleaseOffsetMs);
        Assert.Equal(-10, Derive(Make(new[] { 2 })).ReleaseOffsetMs);                        // 放在终结弹步之前:负偏移(判据会判"放早")
        Assert.Equal(0, Derive(Make(Array.Empty<int>())).ReleaseOffsetMs);                   // 没有放行:偏移无意义,记 0
        Assert.Equal(0, Derive(Tl(Rep((S2, 3), (No, 1)), releases: new[] { 2 })).ReleaseOffsetMs);     // 没见到终结弹步:同上
        ChainFacts twice = Derive(Make(new[] { 5, 7 }));
        Assert.Equal((2, 20), (twice.Releases, twice.ReleaseOffsetMs));                      // 偏移取第一次放行
    }

    [Fact]
    public void TheDurationsCountEveryTickOfTheStepAndTheCountersAreCopiedThrough()
    {
        ChainFacts f = Derive(Tl(Rep((S2, 4), (Fi, 6), (Re, 2), (No, 1)), bullets: new[] { 5, 7, 9 }, releases: new[] { 6, 9 }, firstFrame: 3, pos: false, face: false, standing: false));
        Assert.Equal((40, 60), (f.SwingMs, f.FinisherMs));
        Assert.Equal((2, 3, 3), (f.Releases, f.Bullets, f.FirstFrame));
        Assert.False(f.PositionKept);
        Assert.False(f.FacingKept);
        Assert.False(f.EndedStanding);
    }

    [Fact]
    public void AnEmptyTimelineYieldsAnEmptyFactSheet()
    {
        ChainFacts f = Derive(Tl(Array.Empty<GroundShotStep>()));
        Assert.Equal(No, f.FirstStep);
        Assert.False(f.SawSwing2 || f.SawFinisher || f.SawReload || f.SawSwing1 || f.SawBurst);
        Assert.Equal((0, 0, 0), (f.SwingMs, f.FinisherMs, f.Releases));
    }

    // ------------------------------------------------------------------ 链形状

    private static ChainFacts Good(bool reload) => new ChainFacts(S2, false, false, true, true, reload, true, true, true, 1, 1, 2, 100, 500, 40, true, true, true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGoodChainShapeIsGreenForBothKinds(bool reload)
    {
        AssertGreen(CheckShape(Good(reload), reload, "T"));
    }

    [Theory]
    [InlineData(GroundShotStep.Swing1)]
    [InlineData(GroundShotStep.Burst)]
    [InlineData(GroundShotStep.Finisher)]
    [InlineData(GroundShotStep.Reload)]
    [InlineData(GroundShotStep.None)]
    public void AFirstStepThatIsNotSwingTwoIsRedWhicheverStepItIs(GroundShotStep first)
    {
        AssertOnly(CheckShape(Good(true) with { FirstStep = first }, true, "T"), "第一步不是挥击 2");
    }

    [Fact]
    public void AChainThatShowsSwingOneOrBurstIsRedOnTheMatchingCheckOnly()
    {
        AssertOnly(CheckShape(Good(true) with { SawSwing1 = true }, true, "T"), "出现了挥击 1");
        AssertOnly(CheckShape(Good(true) with { SawBurst = true }, true, "T"), "出现了连发步");
    }

    [Fact]
    public void AChainWithoutAFinisherIsRed()
    {
        AssertOnly(CheckShape(Good(false) with { SawFinisher = false }, false, "T"), "没有走到终结弹步");
    }

    [Fact]
    public void AChainWhoseStepsGoBackOrBreakIsRed()
    {
        AssertOnly(CheckShape(Good(true) with { OrderOk = false }, true, "T"), "步序不是只进不退");
    }

    [Fact]
    public void TheReloadStepMustBePresentExactlyWhenTheKindExpectsItInBothDirections()
    {
        AssertOnly(CheckShape(Good(false), true, "T"), "缺换弹步");                 // 该有没有(S46 缺换弹)
        AssertOnly(CheckShape(Good(true), false, "T"), "不该有换弹步");              // 不该有却有(S49 出换弹)
        AssertGreen(CheckShape(Good(true), true, "T"));
        AssertGreen(CheckShape(Good(false), false, "T"));
    }

    [Fact]
    public void ALostSpecialFlagAnUnfinishedChainAndAChainThatEndsNotStandingAreEachRedOnTheirOwn()
    {
        AssertOnly(CheckShape(Good(true) with { SpecialThroughout = false }, true, "T"), "特殊标记在链走的过程中丢了");
        AssertOnly(CheckShape(Good(true) with { Finished = false }, true, "T"), "上限内没有结束");
        AssertOnly(CheckShape(Good(true) with { EndedStanding = false }, true, "T"), "结束后主角不在站立");
    }

    [Fact]
    public void AHeroThatMovedOrTurnedDuringTheChainIsRedOnTheMatchingCheckOnly()
    {
        AssertOnly(CheckShape(Good(true) with { PositionKept = false }, true, "T"), "主角挪了位");
        AssertOnly(CheckShape(Good(true) with { FacingKept = false }, true, "T"), "主角转了身");
    }

    // ------------------------------------------------------------------ 放行

    [Fact]
    public void ExactlyOneReleaseAtTheDelayIsGreen()
    {
        AssertGreen(CheckRelease(Good(true) with { Releases = 1, ReleaseOffsetMs = 40 }, 40, "T"));
    }

    [Fact]
    public void ZeroAndTwoReleasesAreEachRedOnTheirOwnCountCheck()
    {
        AssertOnly(CheckRelease(Good(true) with { Releases = 0 }, 40, "T"), "没有放行");
        AssertOnly(CheckRelease(Good(true) with { Releases = 2 }, 40, "T"), "放行了不止一次");
        AssertOnly(CheckRelease(Good(true) with { Releases = 5 }, 40, "T"), "放行了不止一次");
    }

    [Theory]
    [InlineData(40, 30, true)]          // 恰好早一步:差在一步之内,绿
    [InlineData(40, 29, false)]         // 再早 1 毫秒:红(放早)
    [InlineData(40, 50, true)]          // 恰好晚一步:绿
    [InlineData(40, 51, false)]         // 再晚 1 毫秒:红(放晚)
    [InlineData(40, 40, true)]
    [InlineData(0, -10, true)]          // tA 为 0:允许放在终结弹步的前一步(余量带进下一步)
    [InlineData(0, -11, false)]
    [InlineData(0, 10, true)]
    [InlineData(0, 11, false)]
    [InlineData(45, 35, true)]          // tA 不是整步:上下各一步
    [InlineData(45, 34, false)]
    [InlineData(45, 55, true)]
    [InlineData(45, 56, false)]
    public void TheReleaseOffsetMustBeWithinOneStepOfTheDelayOnBothSides(int delay, int offset, bool green)
    {
        List<(bool Ok, string What)> checks = CheckRelease(Good(true) with { Releases = 1, ReleaseOffsetMs = offset }, delay, "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, offset < delay ? "放行早于终结弹步的 tA" : "放行晚于终结弹步的 tA");
        }
    }

    [Fact]
    public void TheOffsetIsNotComparedWhenThereIsNotExactlyOneReleaseOrNoFinisherWasSeen()
    {
        // 偏移离谱,但放行次数不对或没见到终结弹步:只有那一项红,不会再叠一项偏移的红
        AssertOnly(CheckRelease(Good(true) with { Releases = 0, ReleaseOffsetMs = 999 }, 40, "T"), "没有放行");
        AssertOnly(CheckRelease(Good(true) with { Releases = 2, ReleaseOffsetMs = 999 }, 40, "T"), "放行了不止一次");
        AssertGreen(CheckRelease(Good(true) with { Releases = 1, SawFinisher = false, ReleaseOffsetMs = 999 }, 40, "T"));
    }

    // ------------------------------------------------------------------ 首帧

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(9, false)]
    public void TheFirstFrameMustBeTheStartFrameOrTheOneAfterIt(int frame, bool green)
    {
        List<(bool Ok, string What)> checks = CheckFirstFrame(frame, SpecialShotPlan.StartFrame, "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, frame < SpecialShotPlan.StartFrame ? "早于起点帧" : "晚于起点帧一帧以上");
        }
    }

    [Fact]
    public void TheFirstFrameCheckFollowsTheStartFrameItIsGiven()
    {
        AssertGreen(CheckFirstFrame(5, 5, "T"));
        AssertGreen(CheckFirstFrame(6, 5, "T"));
        AssertOnly(CheckFirstFrame(4, 5, "T"), "早于起点帧");
        AssertOnly(CheckFirstFrame(7, 5, "T"), "晚于起点帧一帧以上");
    }

    // ------------------------------------------------------------------ 挥击因子

    [Theory]
    [InlineData(100, 100, 1.0, true)]
    [InlineData(120, 100, 1.0, true)]         // 容差 = (1 + 1) 步 = 20:恰好偏慢 20 毫秒,绿
    [InlineData(121, 100, 1.0, false)]        // 再慢 1 毫秒:红
    [InlineData(80, 100, 1.0, true)]          // 恰好偏快 20 毫秒:绿
    [InlineData(79, 100, 1.0, false)]         // 再快 1 毫秒:红
    [InlineData(50, 100, 2.0, true)]          // 因子 2:特殊链的挥击 2 是参照的一半
    [InlineData(65, 100, 2.0, true)]          // 容差 (1 + 2) 步 = 30:缩放后 130,恰好偏慢 30,绿
    [InlineData(66, 100, 2.0, false)]         // 缩放后 132:红
    [InlineData(35, 100, 2.0, true)]          // 缩放后 70:恰好偏快 30,绿
    [InlineData(34, 100, 2.0, false)]         // 缩放后 68:红
    [InlineData(200, 100, 0.5, true)]         // 因子 0.5:特殊链的挥击 2 是参照的两倍
    [InlineData(230, 100, 0.5, true)]         // 容差 (1 + 0.5) 步 = 15:缩放后 115,恰好偏慢 15,绿
    [InlineData(231, 100, 0.5, false)]        // 缩放后 115.5:红
    [InlineData(170, 100, 0.5, true)]         // 缩放后 85:恰好偏快 15,绿
    [InlineData(169, 100, 0.5, false)]        // 缩放后 84.5:红
    public void TheScaledSwingMustMatchTheReferenceWithinOnePlusFactorStepsOnBothSides(int special, int reference, double factor, bool green)
    {
        List<(bool Ok, string What)> checks = CheckSwingRatio(special, reference, factor, "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, special * factor > reference ? "比因子预期的慢" : "比因子预期的快");
        }
    }

    [Theory]
    [InlineData(300, 300, 1.5)]       // 因子 1.5 没有乘上:特殊链的挥击 2 与参照一样长,缩放后 450 对 300
    [InlineData(300, 300, 2.0)]
    public void ASwingWhoseFactorWasNeverAppliedIsRedAsTooSlow(int special, int reference, double factor)
    {
        AssertOnly(CheckSwingRatio(special, reference, factor, "T"), "比因子预期的慢");
    }

    [Theory]
    [InlineData(300, 300, 0.5)]       // 因子 0.5 却没有除:缩放后 150 对 300
    [InlineData(100, 300, 1.0)]       // 因子乘过头:快了三倍
    public void ASwingThatIsTooShortForTheFactorIsRedAsTooFast(int special, int reference, double factor)
    {
        AssertOnly(CheckSwingRatio(special, reference, factor, "T"), "比因子预期的快");
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    public void AnUnmeasuredSwingDurationIsRed(int special, int reference)
    {
        AssertFails(CheckSwingRatio(special, reference, 1.0, "T"), "挥击 2 的时长量不到");
    }

    // ------------------------------------------------------------------ 终结弹步时长

    [Theory]
    [InlineData(500, 500L, true)]
    [InlineData(490, 500L, true)]       // 恰好短一步:绿
    [InlineData(489, 500L, false)]      // 再短 1 毫秒:红
    [InlineData(510, 500L, true)]       // 恰好长一步:绿
    [InlineData(511, 500L, false)]      // 再长 1 毫秒:红
    [InlineData(0, 11L, false)]         // 没量到(0)而公式有值:比公式短一步以上
    [InlineData(0, 10L, true)]
    [InlineData(100020, 100000L, false)]
    [InlineData(100010, 100000L, true)]
    [InlineData(99990, 100000L, true)]
    [InlineData(99989, 100000L, false)]
    public void TheFinisherStepMustLastTheFormulaValueWithinOneStepOnBothSides(int measured, long expected, bool green)
    {
        List<(bool Ok, string What)> checks = CheckFinisherDuration(measured, expected, "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, measured < expected ? "终结弹步比公式短" : "终结弹步比公式长");
        }
    }

    // ------------------------------------------------------------------ 子弹与伤害

    private static BulletObs GoodBullet() => new BulletObs(1, new BulletSnap(true, true, 230, 0, true), 230, 0, 230, 0);

    private static BulletObs GoodBulletWithFixed() => new BulletObs(1, new BulletSnap(true, true, 330, 60, true), 330, 60, 330, 60);

    [Fact]
    public void AGoodBulletIsGreenWithAndWithoutAFixedPart()
    {
        AssertGreen(CheckBullet(GoodBullet(), "T"));
        AssertGreen(CheckBullet(GoodBulletWithFixed(), "T"));
    }

    [Fact]
    public void ZeroBulletsAndTwoOrMoreBulletsAreEachRedOnTheirOwnCountCheck()
    {
        AssertOnly(CheckBullet(GoodBullet() with { Count = 0 }, "T"), "一次特殊射击没有放出子弹");
        AssertOnly(CheckBullet(GoodBullet() with { Count = 2 }, "T"), "一次特殊射击放出了不止一颗子弹");
        AssertOnly(CheckBullet(GoodBullet() with { Count = 3 }, "T"), "一次特殊射击放出了不止一颗子弹");
    }

    [Fact]
    public void ABulletWithoutAnOverrideOrNotSkillDamageOrWithAnAlteredTemplateIsRedOnTheMatchingCheckOnly()
    {
        AssertOnly(CheckBullet(GoodBullet() with { Bullet = new BulletSnap(false, true, 230, 0, true) }, "T"), "没有带技能伤害覆盖");
        AssertOnly(CheckBullet(GoodBullet() with { Bullet = new BulletSnap(true, false, 230, 0, true) }, "T"), "攻击信息不是技能伤害");
        AssertOnly(CheckBullet(GoodBullet() with { Bullet = new BulletSnap(true, true, 230, 0, false) }, "T"), "与模板不一致");
    }

    [Fact]
    public void TheBulletRateAndFixedPartAreComparedToTheSlotNumbersOnBothSides()
    {
        AssertOnly(CheckBullet(GoodBullet() with { Bullet = new BulletSnap(true, true, 229, 0, true) }, "T"), "子弹的伤害百分比比槽上折好的低");
        AssertOnly(CheckBullet(GoodBullet() with { Bullet = new BulletSnap(true, true, 231, 0, true) }, "T"), "子弹的伤害百分比比槽上折好的高");
        AssertOnly(CheckBullet(GoodBulletWithFixed() with { Bullet = new BulletSnap(true, true, 330, 59, true) }, "T"), "子弹的固定伤害比槽上折好的低");
        AssertOnly(CheckBullet(GoodBulletWithFixed() with { Bullet = new BulletSnap(true, true, 330, 61, true) }, "T"), "子弹的固定伤害比槽上折好的高");
    }

    [Fact]
    public void TheSlotNumbersAreComparedToTheSkillDataColumnsOnBothSides()
    {
        // 子弹与槽一致(都带着错的数),槽与数据列不一致:只有"槽 vs 数据列"那一项红
        BulletObs lowRate = new BulletObs(1, new BulletSnap(true, true, 229, 0, true), 229, 0, 230, 0);
        BulletObs highRate = new BulletObs(1, new BulletSnap(true, true, 231, 0, true), 231, 0, 230, 0);
        BulletObs lowFixed = new BulletObs(1, new BulletSnap(true, true, 330, 59, true), 330, 59, 330, 60);
        BulletObs highFixed = new BulletObs(1, new BulletSnap(true, true, 330, 61, true), 330, 61, 330, 60);
        AssertOnly(CheckBullet(lowRate, "T"), "槽上折好的伤害百分比比技能数据列低");
        AssertOnly(CheckBullet(highRate, "T"), "槽上折好的伤害百分比比技能数据列高");
        AssertOnly(CheckBullet(lowFixed, "T"), "槽上折好的固定伤害比技能数据列低");
        AssertOnly(CheckBullet(highFixed, "T"), "槽上折好的固定伤害比技能数据列高");
    }

    [Fact]
    public void TheSlotVersusDataComparisonStillRunsWhenNoBulletWasFired()
    {
        BulletObs none = new BulletObs(0, default, 229, 0, 230, 0);
        List<(bool Ok, string What)> checks = CheckBullet(none, "T");
        Assert.Contains(checks, c => !c.Ok && c.What.Contains("没有放出子弹", StringComparison.Ordinal));
        Assert.Contains(checks, c => !c.Ok && c.What.Contains("槽上折好的伤害百分比比技能数据列低", StringComparison.Ordinal));
        Assert.Equal(2, Failed(checks).Length);
    }

    // ------------------------------------------------------------------ 普通链子弹

    [Fact]
    public void NormalBulletsWithoutOverridesAreGreen()
    {
        AssertGreen(CheckNormalBullets(new NormalBulletObs(8, 0, 0), "T"));
        AssertGreen(CheckNormalBullets(new NormalBulletObs(1, 0, 0), "T"));
    }

    [Fact]
    public void NoNormalBulletSampleAnOverriddenBulletAndASkillDamageBulletAreEachRed()
    {
        AssertOnly(CheckNormalBullets(new NormalBulletObs(0, 0, 0), "T"), "没有取到普通链的子弹样本");
        AssertOnly(CheckNormalBullets(new NormalBulletObs(8, 1, 0), "T"), "普通链有 1 颗子弹带了覆盖");
        AssertOnly(CheckNormalBullets(new NormalBulletObs(8, 3, 0), "T"), "普通链有 3 颗子弹带了覆盖");
        AssertOnly(CheckNormalBullets(new NormalBulletObs(8, 0, 1), "T"), "普通链有 1 颗子弹的攻击信息是技能伤害");
        AssertOnly(CheckNormalBullets(new NormalBulletObs(8, 0, 2), "T"), "普通链有 2 颗子弹的攻击信息是技能伤害");
    }

    // ------------------------------------------------------------------ 命中

    [Theory]
    [InlineData(new[] { 0, 0, 1, 1, 0 })]
    [InlineData(new[] { 1 })]
    [InlineData(new[] { 0, 1 })]
    public void AnInReachMonsterHitOnceAndNothingBehindIsGreen(int[] front)
    {
        AssertGreen(CheckHits(front, new[] { 0 }, "T"));
    }

    [Fact]
    public void NoHitAtAnyFrontDistanceIsRed()
    {
        AssertOnly(CheckHits(new[] { 0, 0, 0 }, new[] { 0 }, "T"), "一次都没被子弹打到");
    }

    [Theory]
    [InlineData(new[] { 0, 2 })]
    [InlineData(new[] { 3, 0, 0 })]
    public void AFrontMonsterHitMoreThanOnceByTheSameCastIsRed(int[] front)
    {
        AssertOnly(CheckHits(front, new[] { 0 }, "T"), "被同一次施放的子弹打了两次以上");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AMonsterBehindTheHeroThatWasHitIsRed(int hits)
    {
        AssertOnly(CheckHits(new[] { 0, 1 }, new[] { hits }, "T"), "身后的怪被子弹打到了");
    }

    [Fact]
    public void MissingFrontOrBehindSamplesAreRed()
    {
        AssertFails(CheckHits(Array.Empty<int>(), new[] { 0 }, "T"), "样本没有摆出来");
        AssertFails(CheckHits(new[] { 1 }, Array.Empty<int>(), "T"), "样本没有摆出来");
    }

    // ------------------------------------------------------------------ 取消

    private static GunnerAttackCheck.RefusalObs Refusal(SkillCastResult result = SkillCastResult.Busy, bool inSkill = false, int mpBefore = 100, int mpAfter = 100,
        double cooldownBefore = 5000, double cooldownAfter = 4990) => new(result, inSkill, mpBefore, mpAfter, cooldownBefore, cooldownAfter, StepMs);

    private static SpecialCancelObs Allowed(int spent = 13, double cooldownBefore = 0, double cooldownAfter = 6000, bool special = true, GroundShotStep after = GroundShotStep.Swing2,
        GroundShotStep restart = GroundShotStep.Swing1, SkillCastResult result = SkillCastResult.Cast)
    {
        return new SpecialCancelObs(Refusal(result, false, 100, 100 - spent, cooldownBefore, cooldownAfter), GroundShotStep.Burst, after, true, special, restart);
    }

    [Fact]
    public void ACleanAllowedCancelIsGreen()
    {
        AssertGreen(CheckCancelAllowed(Allowed(), 13, "T"));
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.NotBound)]
    public void AMemberKeyThatWasNotCastIsRedWhicheverRefusalItGot(SkillCastResult result)
    {
        AssertFails(CheckCancelAllowed(Allowed(result: result), 13, "T"), "链里按成员技能键没有放出来");
    }

    [Fact]
    public void ACastThatDidNotStartTheSpecialChainIsRed()
    {
        AssertOnly(CheckCancelAllowed(Allowed(special: false), 13, "T"), "放出之后特殊链没有起来");
    }

    [Theory]
    [InlineData(GroundShotStep.Swing1)]
    [InlineData(GroundShotStep.Burst)]
    [InlineData(GroundShotStep.Finisher)]
    [InlineData(GroundShotStep.Reload)]
    [InlineData(GroundShotStep.None)]
    public void AFirstSpecialStepThatIsNotSwingTwoIsRedWhicheverStepItIs(GroundShotStep after)
    {
        AssertOnly(CheckCancelAllowed(Allowed(after: after), 13, "T"), "放出之后特殊链的第一步不是挥击 2");
    }

    [Theory]
    [InlineData(12, "耗蓝扣少了")]
    [InlineData(0, "耗蓝扣少了")]
    [InlineData(14, "耗蓝扣多了")]
    [InlineData(26, "耗蓝扣多了")]
    public void SpendingLessOrMoreMpThanTheCostIsRedOnTheMatchingSide(int spent, string phrase)
    {
        AssertOnly(CheckCancelAllowed(Allowed(spent: spent), 13, "T"), phrase);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6000, 6000)]
    [InlineData(6000, 5990)]
    public void ACooldownThatDidNotGoUpIsRed(double before, double after)
    {
        AssertOnly(CheckCancelAllowed(Allowed(cooldownBefore: before, cooldownAfter: after), 13, "T"), "冷却没有启动");
    }

    [Theory]
    [InlineData(GroundShotStep.None)]
    [InlineData(GroundShotStep.Swing2)]
    [InlineData(GroundShotStep.Burst)]
    [InlineData(GroundShotStep.Reload)]
    public void ARestartThatIsNotSwingOneIsRedWhicheverStepItIs(GroundShotStep restart)
    {
        AssertOnly(CheckCancelAllowed(Allowed(restart: restart), 13, "T"), "特殊链结束后攻击键没有从第 1 步重新起手");
    }

    private static SpecialCancelObs Denied(SkillCastResult result = SkillCastResult.Busy, bool inSkill = false, int mpAfter = 100, double cooldownAfter = 4990, bool active = true,
        GroundShotStep stepAfter = GroundShotStep.Burst, bool special = false)
    {
        return new SpecialCancelObs(Refusal(result, inSkill, 100, mpAfter, 5000, cooldownAfter), GroundShotStep.Burst, stepAfter, active, special, GroundShotStep.None);
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    public void ACleanDeniedCancelIsGreenForTheExpectedResult(SkillCastResult expected)
    {
        AssertGreen(CheckCancelDenied(Denied(expected), expected, "T"));
    }

    [Fact]
    public void ADeniedCancelWithTheWrongResultAnotherSkillStartedMpSpentOrCooldownTouchedIsRedOnTheMatchingCheck()
    {
        AssertOnly(CheckCancelDenied(Denied(SkillCastResult.Cast), SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy");
        AssertOnly(CheckCancelDenied(Denied(SkillCastResult.Cooldown), SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy");
        AssertOnly(CheckCancelDenied(Denied(SkillCastResult.Busy), SkillCastResult.Cooldown, "T"), "被挡住时的结果不是 Cooldown");
        AssertOnly(CheckCancelDenied(Denied(inSkill: true), SkillCastResult.Busy, "T"), "被挡住了主角却进了技能动作");
        AssertOnly(CheckCancelDenied(Denied(mpAfter: 99), SkillCastResult.Busy, "T"), "被挡住了还扣了魔法值");
        AssertOnly(CheckCancelDenied(Denied(cooldownAfter: 6000), SkillCastResult.Busy, "T"), "被挡住时冷却被动过");      // 重置
        AssertOnly(CheckCancelDenied(Denied(cooldownAfter: 0), SkillCastResult.Busy, "T"), "被挡住时冷却被动过");         // 清零
    }

    [Fact]
    public void ADeniedCancelThatBrokeRewoundOrTurnedTheChainIntoASpecialChainIsRed()
    {
        AssertOnly(CheckCancelDenied(Denied(active: false), SkillCastResult.Busy, "T"), "被挡住了开枪链却断了");                       // 只断(步号不倒退)
        AssertFails(CheckCancelDenied(Denied(active: false, stepAfter: GroundShotStep.None), SkillCastResult.Busy, "T"), "被挡住了开枪链却断了");
        AssertOnly(CheckCancelDenied(Denied(stepAfter: GroundShotStep.Swing1), SkillCastResult.Busy, "T"), "被挡住了开枪链却倒退了");
        AssertOnly(CheckCancelDenied(Denied(special: true), SkillCastResult.Busy, "T"), "被挡住了开枪链却变成了特殊链");
        AssertGreen(CheckCancelDenied(Denied(stepAfter: GroundShotStep.Swing2), SkillCastResult.Busy, "T"));              // 进了下一步:没倒退
    }

    private static SpecialCancelObs InSpecial(SkillCastResult result = SkillCastResult.Busy, bool inSkill = false, int mpAfter = 100, double cooldownAfter = 4990, bool active = true,
        GroundShotStep stepAfter = GroundShotStep.Finisher, bool special = true)
    {
        return new SpecialCancelObs(Refusal(result, inSkill, 100, mpAfter, 5000, cooldownAfter), GroundShotStep.Finisher, stepAfter, active, special, GroundShotStep.None);
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cooldown)]
    public void ACleanRefusalInsideTheSpecialChainIsGreenForTheExpectedResult(SkillCastResult expected)
    {
        AssertGreen(CheckCancelInSpecial(InSpecial(expected), expected, "T"));
    }

    [Fact]
    public void ARefusalInsideTheSpecialChainWithTheWrongResultAnotherSkillStartedMpSpentOrCooldownTouchedIsRed()
    {
        AssertOnly(CheckCancelInSpecial(InSpecial(SkillCastResult.Cast), SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy");
        AssertOnly(CheckCancelInSpecial(InSpecial(SkillCastResult.Busy), SkillCastResult.Cooldown, "T"), "被挡住时的结果不是 Cooldown");
        AssertOnly(CheckCancelInSpecial(InSpecial(SkillCastResult.Cooldown), SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy");
        AssertOnly(CheckCancelInSpecial(InSpecial(inSkill: true), SkillCastResult.Busy, "T"), "被挡住了主角却进了技能动作");
        AssertOnly(CheckCancelInSpecial(InSpecial(mpAfter: 87), SkillCastResult.Busy, "T"), "被挡住了还扣了魔法值");
        AssertOnly(CheckCancelInSpecial(InSpecial(cooldownAfter: 6000), SkillCastResult.Busy, "T"), "被挡住时冷却被动过");
    }

    [Fact]
    public void ARefusalInsideTheSpecialChainThatBrokeRewoundOrLeftTheSpecialChainIsRed()
    {
        AssertFails(CheckCancelInSpecial(InSpecial(active: false, stepAfter: GroundShotStep.None, special: false), SkillCastResult.Busy, "T"), "被挡住了特殊链却断了");
        AssertOnly(CheckCancelInSpecial(InSpecial(stepAfter: GroundShotStep.Swing2), SkillCastResult.Busy, "T"), "被挡住了特殊链却倒退了");
        AssertOnly(CheckCancelInSpecial(InSpecial(special: false), SkillCastResult.Busy, "T"), "被挡住了特殊链却不再是特殊链");
        AssertGreen(CheckCancelInSpecial(InSpecial(stepAfter: GroundShotStep.Reload), SkillCastResult.Busy, "T"));        // 进了下一步:没倒退
    }

    private static SpecialCancelObs BusyHero(SkillCastResult result = SkillCastResult.Busy, bool inSkill = false, int mpAfter = 100, double cooldownAfter = 0, bool active = false,
        bool special = false)
    {
        return new SpecialCancelObs(new GunnerAttackCheck.RefusalObs(result, inSkill, 100, mpAfter, 0, cooldownAfter, StepMs), GroundShotStep.None, GroundShotStep.None, active, special,
            GroundShotStep.None);
    }

    [Fact]
    public void ACleanBusyHeroRefusalIsGreen()
    {
        AssertGreen(CheckBusyHero(BusyHero(), "T"));
    }

    [Fact]
    public void ABusyHeroThatCastAnywayOrSpentMpOrStartedTheChainIsRedOnTheMatchingCheck()
    {
        AssertFails(CheckBusyHero(BusyHero(SkillCastResult.Cast), "T"), "被挡住时的结果不是 Busy");
        AssertFails(CheckBusyHero(BusyHero(SkillCastResult.Cooldown), "T"), "被挡住时的结果不是 Busy");
        AssertOnly(CheckBusyHero(BusyHero(inSkill: true), "T"), "被挡住了主角却进了技能动作");
        AssertOnly(CheckBusyHero(BusyHero(mpAfter: 87), "T"), "被挡住了还扣了魔法值");
        AssertOnly(CheckBusyHero(BusyHero(cooldownAfter: 6000), "T"), "被挡住时冷却被动过");
        AssertOnly(CheckBusyHero(BusyHero(active: true), "T"), "主角忙的时候特殊链起来了");
        AssertOnly(CheckBusyHero(BusyHero(special: true), "T"), "主角忙的时候特殊链起来了");
    }

    // ------------------------------------------------------------------ 别名(S48 借 S46)

    private static AliasObs Alias(SkillCastResult aliasResult = SkillCastResult.Cast, bool inSpecial = true, double before = 3000, double after = 2990, int elapsed = StepMs,
        double afterAliasFirst = 0, SkillCastResult sourceResult = SkillCastResult.Cast)
    {
        return new AliasObs(aliasResult, inSpecial, before, after, elapsed, afterAliasFirst, sourceResult);
    }

    [Fact]
    public void ACleanAliasObservationIsGreen()
    {
        AssertGreen(CheckAlias(Alias(), "T"));
    }

    [Theory]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.NotBound)]
    public void AnAliasThatCannotBeCastWhileTheSourceCoolsIsRedWhateverTheRefusalIs(SkillCastResult result)
    {
        AssertOnly(CheckAlias(Alias(aliasResult: result), "T"), "被别名的技能在冷却中时别名技能放不出来(结果是 " + result + ")");
    }

    [Fact]
    public void AnAliasCastWhileTheSourceCoolsThatDidNotStartTheSpecialChainIsRed()
    {
        AssertOnly(CheckAlias(Alias(inSpecial: false), "T"), "被别名的技能在冷却中时放出别名技能没有起特殊链");
    }

    [Theory]
    [InlineData(10, 0, true)]               // 放出之后还剩一点冷却:样本摆得出来
    [InlineData(1, 0, true)]                // 最小的正数
    [InlineData(0, 0, false)]               // 放出之后没进冷却:样本摆不出来
    public void TheSourceMustBeCoolingForTheIndependenceSampleToCountAndTheBoundaryIsExact(double before, double after, bool green)
    {
        List<(bool Ok, string What)> checks = CheckAlias(Alias(before: before, after: after), "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, "被别名的技能放出之后没有进冷却");
        }
    }

    [Theory]
    [InlineData(3000, 2990, true)]          // 恰好过去一步
    [InlineData(3000, 2980, true)]          // 容差一步:偏小的边界
    [InlineData(3000, 2979, false)]         // 偏小再差一点:红
    [InlineData(3000, 3000, true)]          // 一步没走:偏大的边界
    [InlineData(3000, 3001, false)]         // 反倒变多了:红(重新启动)
    [InlineData(3000, 6000, false)]         // 重新启动成整段冷却
    [InlineData(3000, 0, false)]            // 重置成 0
    public void TheSourceCooldownMustOnlyRunDownByTheElapsedTimeAndBothSidesOfTheToleranceAreChecked(double before, double after, bool green)
    {
        List<(bool Ok, string What)> checks = CheckAlias(Alias(before: before, after: after), "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, "放别名技能时被别名技能的冷却被动过");
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]                  // 最小的正数:被启动了
    [InlineData(6000, false)]
    public void CastingTheAliasFirstMustNotStartTheCooldownOfTheSource(double sourceCooldown, bool green)
    {
        List<(bool Ok, string What)> checks = CheckAlias(Alias(afterAliasFirst: sourceCooldown), "T");
        if (green)
        {
            AssertGreen(checks);
        }
        else
        {
            AssertOnly(checks, "别名技能放出后被别名技能的冷却被启动了");
        }
    }

    [Theory]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.NotBound)]
    public void TheSourceCastRightAfterTheAliasMustWorkWhateverTheRefusalIs(SkillCastResult result)
    {
        AssertOnly(CheckAlias(Alias(sourceResult: result), "T"), "别名技能放出后被别名技能放不出来(结果是 " + result + ")");
    }

    // ------------------------------------------------------------------ 回归

    private static NormalFacts Cycle(int swing1 = 20, int burst = 30, int swing2 = 22, int finisher = 50, int reload = 30, int bullets = 5, int overridden = 0, int skillDamage = 0,
        bool anySpecial = false)
    {
        return new NormalFacts(new[] { (S1, swing1), (Bu, burst), (S2, swing2), (Fi, finisher), (Re, reload) }, bullets, overridden, skillDamage, anySpecial);
    }

    [Fact]
    public void TwoIdenticalFullNormalCyclesAreGreen()
    {
        AssertGreen(CheckRegression(Cycle(), Cycle(), "T"));
    }

    [Fact]
    public void ACycleThatDoesNotWalkAllFiveStepsIsRedOnItsOwnSideOnly()
    {
        NormalFacts shortCycle = new NormalFacts(new[] { (S1, 20), (Bu, 30), (S2, 22), (Fi, 50) }, 5, 0, 0, false);
        AssertFails(CheckRegression(shortCycle, Cycle(), "T"), "特殊射击之前的普通链没有走满五步");
        AssertFails(CheckRegression(Cycle(), shortCycle, "T"), "特殊射击之后的普通链没有走满五步");
        Assert.DoesNotContain(Failed(CheckRegression(shortCycle, Cycle(), "T")), w => w.Contains("之后的普通链没有走满五步", StringComparison.Ordinal));
        Assert.DoesNotContain(Failed(CheckRegression(Cycle(), shortCycle, "T")), w => w.Contains("之前的普通链没有走满五步", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void AnyStepOfTheAfterCycleBeingOneTickLongerOrShorterIsRed(int delta)
    {
        AssertOnly(CheckRegression(Cycle(), Cycle(swing1: 20 + delta), "T"), "步序或某一步的时长变了");
        AssertOnly(CheckRegression(Cycle(), Cycle(burst: 30 + delta), "T"), "步序或某一步的时长变了");
        AssertOnly(CheckRegression(Cycle(), Cycle(swing2: 22 + delta), "T"), "步序或某一步的时长变了");
        AssertOnly(CheckRegression(Cycle(), Cycle(finisher: 50 + delta), "T"), "步序或某一步的时长变了");
        AssertOnly(CheckRegression(Cycle(), Cycle(reload: 30 + delta), "T"), "步序或某一步的时长变了");
    }

    [Fact]
    public void ARepeatedStepOrderThatIsNotTheFiveStepOrderIsRedEvenIfBothCyclesMatch()
    {
        NormalFacts odd = new NormalFacts(new[] { (S1, 20), (S2, 30), (Bu, 22), (Fi, 50), (Re, 30) }, 5, 0, 0, false);
        List<(bool Ok, string What)> checks = CheckRegression(odd, odd, "T");
        Assert.Equal(2, Failed(checks).Length);                                  // 之前之后各一项"没走满五步";两轮彼此一致所以没有第三项
    }

    [Theory]
    [InlineData(4, 5)]
    [InlineData(6, 5)]
    public void ADifferentBulletCountBetweenTheTwoCyclesIsRed(int before, int after)
    {
        AssertOnly(CheckRegression(Cycle(bullets: before), Cycle(bullets: after), "T"), "放出的子弹数变了");
    }

    [Fact]
    public void ACycleWithoutAnyBulletIsRedOnTheSampleCheckOnly()
    {
        AssertOnly(CheckRegression(Cycle(bullets: 0), Cycle(bullets: 0), "T"), "普通链的一轮里没有取到子弹");
        AssertFails(CheckRegression(Cycle(bullets: 0), Cycle(bullets: 5), "T"), "普通链的一轮里没有取到子弹");
        AssertFails(CheckRegression(Cycle(bullets: 5), Cycle(bullets: 0), "T"), "普通链的一轮里没有取到子弹");
    }

    [Fact]
    public void AnOverriddenOrSkillDamageBulletOnEitherSideOfTheSpecialShotIsRed()
    {
        AssertOnly(CheckRegression(Cycle(overridden: 1), Cycle(overridden: 1), "T"), "普通链的子弹带了覆盖");
        AssertOnly(CheckRegression(Cycle(), Cycle(overridden: 1), "T"), "普通链的子弹带了覆盖");
        AssertOnly(CheckRegression(Cycle(overridden: 1), Cycle(), "T"), "普通链的子弹带了覆盖");
        AssertOnly(CheckRegression(Cycle(skillDamage: 2), Cycle(skillDamage: 2), "T"), "普通链的子弹的攻击信息是技能伤害");
        AssertOnly(CheckRegression(Cycle(), Cycle(skillDamage: 1), "T"), "普通链的子弹的攻击信息是技能伤害");
        AssertOnly(CheckRegression(Cycle(skillDamage: 1), Cycle(), "T"), "普通链的子弹的攻击信息是技能伤害");
    }

    [Fact]
    public void ALitSpecialFlagOnEitherCycleIsRed()
    {
        AssertOnly(CheckRegression(Cycle(anySpecial: true), Cycle(anySpecial: true), "T"), "普通链里特殊标记亮了");
        AssertOnly(CheckRegression(Cycle(), Cycle(anySpecial: true), "T"), "普通链里特殊标记亮了");
        AssertOnly(CheckRegression(Cycle(anySpecial: true), Cycle(), "T"), "普通链里特殊标记亮了");
    }

    [Fact]
    public void TheNormalBulletTotalsAddTheTwoCyclesUp()
    {
        Assert.Equal(new NormalBulletObs(9, 3, 1), NormalBulletsOf(Cycle(bullets: 4, overridden: 1, skillDamage: 1), Cycle(bullets: 5, overridden: 2)));
    }
}
