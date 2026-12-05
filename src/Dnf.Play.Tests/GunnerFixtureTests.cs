using System.Globalization;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.NetFake;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerFixtureKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 V1 的夹具挑选命令 <c>gunner-fixture</c> 里与数据来源无关的纯逻辑(<see cref="GunnerFixture"/> 的 <c>ParseRequest</c>、<c>Targets</c>、<c>HighestLevelAt</c>、<c>DefaultLevel</c>、
/// <c>ResolveLevel</c>、<c>Place</c>、<c>Tokens</c>、<c>Violations</c>、<c>Describe</c>、<c>GearAt</c>、<c>WriteTokens</c>),以及"给假服的参数记号真的被假服的命令行解析器接受"的跨项目对账。
/// 技能目录、等级、槽号与物品号全是虚构的小数;九条增益的技能号只取自默认登记表(只用来互相比较,不写死);不读真数据。
/// 每条规则都配"过得去"与"刚好不行"两侧的例子(上下界两头、少一条与多一条两头),这样改坏任何一侧都会有一条测试变红。
/// </summary>
public sealed class GunnerFixtureTests
{
    private static GunnerFixture.Target Hand(string label, int required, int range, int maxLevel, bool passive = false)
    {
        return new GunnerFixture.Target(label, 100 + label.Length + maxLevel, Def(1, required, range, maxLevel), passive);
    }

    // ------------------------------------------------------------------ 命令行

    private static GunnerFixture.Request Parse(int job, params string[] tokens) => GunnerFixture.ParseRequest(new Options { JobFilter = job }, tokens);

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void WithoutAnyTokenTheDefaultsAreGunZeroBatchOneAndTheDataDecidesTheLevel(int job)
    {
        GunnerFixture.Request request = Parse(job);
        Assert.Equal(new GunnerFixture.Request(job, 0, 0, 1, false, null), request);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(10)]
    public void OnlyTheTwoGunnerJobsAreAccepted(int job)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(job));
        Assert.Contains("--only-job", error.Message);
    }

    [Fact]
    public void EveryTokenIsParsedAndEchoedBack()
    {
        var opts = new Options { JobFilter = JobCombatProfile.FemaleGunnerJob, DumpFile = "out-file" };
        GunnerFixture.Request request = GunnerFixture.ParseRequest(opts, new[] { "gun=3", "batch=2", "level=70", "print" });
        Assert.Equal(new GunnerFixture.Request(JobCombatProfile.FemaleGunnerJob, 70, 3, 2, true, "out-file"), request);
    }

    [Theory]
    [InlineData("level=1", 1)]
    [InlineData("level=85", 85)]
    [InlineData("level=40", 40)]
    public void ALevelTokenAtEitherEndOfTheRangeIsAccepted(string token, int expected)
    {
        Assert.Equal(expected, Parse(JobCombatProfile.GunnerJob, token).Level);
    }

    [Theory]
    [InlineData("level=0")]
    [InlineData("level=86")]
    [InlineData("level=")]
    [InlineData("level=abc")]
    [InlineData("level=+5")]
    [InlineData("level=-1")]
    [InlineData("level=5 ")]
    [InlineData("level=12345")]
    [InlineData("level")]
    public void ALevelTokenOutsideTheRangeOrNotPlainDigitsIsRejected(string token)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(JobCombatProfile.GunnerJob, token));
        Assert.Contains("level=", error.Message);
    }

    [Theory]
    [InlineData("batch=1", 1)]
    [InlineData("batch=2", 2)]
    public void BothBatchesAreAccepted(string token, int expected)
    {
        Assert.Equal(expected, Parse(JobCombatProfile.GunnerJob, token).Batch);
    }

    [Theory]
    [InlineData("batch=0")]
    [InlineData("batch=3")]
    [InlineData("batch=")]
    [InlineData("batch=x")]
    public void ABatchOtherThanOneOrTwoIsRejected(string token)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(JobCombatProfile.GunnerJob, token));
        Assert.Contains("batch=", error.Message);
    }

    [Theory]
    [InlineData("gun=0", 0)]
    [InlineData("gun=4", 4)]
    [InlineData("gun=99", 99)]
    public void AGunKindAtEitherEndIsAcceptedAndTheDataDecidesWhetherItExists(string token, int expected)
    {
        Assert.Equal(expected, Parse(JobCombatProfile.GunnerJob, token).GunKind);
    }

    [Theory]
    [InlineData("gun=100")]
    [InlineData("gun=-1")]
    [InlineData("gun=")]
    [InlineData("gun=two")]
    public void AGunKindOutsideTheRangeIsRejected(string token)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(JobCombatProfile.GunnerJob, token));
        Assert.Contains("gun=", error.Message);
    }

    [Fact]
    public void ALevelOptionAboveOneCountsAsGivenAndTheDefaultOfOneMeansNotGiven()
    {
        Assert.Equal(60, GunnerFixture.ParseRequest(new Options { JobFilter = 2, HeroLevel = 60 }, Array.Empty<string>()).Level);
        Assert.Equal(2, GunnerFixture.ParseRequest(new Options { JobFilter = 2, HeroLevel = 2 }, Array.Empty<string>()).Level);
        Assert.Equal(0, GunnerFixture.ParseRequest(new Options { JobFilter = 2, HeroLevel = 1 }, Array.Empty<string>()).Level);
    }

    [Fact]
    public void TheLevelOptionAndTheLevelTokenMayRepeatEachOtherButNotDisagree()
    {
        Assert.Equal(60, GunnerFixture.ParseRequest(new Options { JobFilter = 2, HeroLevel = 60 }, new[] { "level=60" }).Level);
        UserError error = Assert.Throws<UserError>(() => GunnerFixture.ParseRequest(new Options { JobFilter = 2, HeroLevel = 60 }, new[] { "level=61" }));
        Assert.Contains("--level", error.Message);
    }

    [Theory]
    [InlineData("gun=1", "gun=2")]
    [InlineData("batch=1", "batch=1")]
    [InlineData("level=50", "level=50")]
    [InlineData("print", "print")]
    public void ATokenGivenTwiceIsRejectedEvenWithTheSameValue(string first, string second)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(JobCombatProfile.GunnerJob, first, second));
        Assert.Contains("不止一次", error.Message);
    }

    [Theory]
    [InlineData("print=1")]
    [InlineData("dump")]
    [InlineData("Gun=1")]
    [InlineData("=1")]
    [InlineData("")]
    public void AnUnknownTokenIsRejectedAndTheMessageListsWhatIsUnderstood(string token)
    {
        UserError error = Assert.Throws<UserError>(() => Parse(JobCombatProfile.GunnerJob, token));
        Assert.Contains(GunnerFixture.TokenHelp, error.Message);
    }

    // ------------------------------------------------------------------ 登记与技能目录

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheNineBuffsAndThePassiveAreResolvedInTheFixedOrderFromTheRegistry(int job)
    {
        List<GunnerFixture.Target> targets = TargetsOf(job, out List<string> problems);
        Assert.Empty(problems);
        Assert.Equal(Nine.Concat(new[] { "Pa" }).ToArray(), targets.Select(t => t.Label).ToArray());
        Assert.Equal(Nine.Concat(new[] { "Pa" }).Select(l => RegisteredId(job, l)).ToArray(), targets.Select(t => t.SkillId).ToArray());
        Assert.Equal(new[] { "Pa" }, targets.Where(t => t.Passive).Select(t => t.Label).ToArray());
        Assert.All(targets, t => Assert.Equal(t.SkillId, t.Def.Id));
    }

    [Fact]
    public void TheNineBuffsAreTheFiveTimedOnesFollowedByTheFourAmmoOnes()
    {
        Assert.Equal(new[] { "S21", "S22", "S23", "S24", "S25", "S04", "S05", "S06", "S10" }, GunnerFixture.AllLabels);
    }

    [Theory]
    [InlineData("S21")]
    [InlineData("S25")]
    [InlineData("S04")]
    [InlineData("S10")]
    [InlineData("Pa")]
    public void AnEntryMissingFromTheSkillCatalogIsOneProblemNamingOnlyThatLabelAndTheRestAreStillResolved(string missing)
    {
        const int job = JobCombatProfile.GunnerJob;
        List<GunnerFixture.Target> targets = TargetsOf(job, out List<string> problems, Catalog(job, 10, missing));
        string problem = Assert.Single(problems);
        Assert.StartsWith(missing + ":", problem);
        Assert.Contains("读不到", problem);
        Assert.DoesNotContain(targets, t => t.Label == missing);
        Assert.Equal(9, targets.Count);                                                    // 十条里只少这一条
    }

    [Fact]
    public void ARegistryWithNoEntryOrTwoEntriesForALabelIsAProblemInBothFamilies()
    {
        const int job = JobCombatProfile.GunnerJob;
        IReadOnlyList<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs;
        IReadOnlyList<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows;

        // 限时增益族(0x11):S22 一条也没有 → 实际 0 条;S23 登记了两次 → 实际 2 条
        var timedProblems = new List<string>();
        List<JobBuffEntry> brokenBuffs = buffs.Where(e => !(e.Job == job && e.Recipe.Label == "S22")).Concat(buffs.Where(e => e.Job == job && e.Recipe.Label == "S23")).ToList();
        GunnerFixture.Targets(job, brokenBuffs, throws, Catalog(job), timedProblems);
        Assert.Equal(2, timedProblems.Count);
        Assert.Contains(timedProblems, p => p.StartsWith("S22:") && p.Contains("实际 0 条"));
        Assert.Contains(timedProblems, p => p.StartsWith("S23:") && p.Contains("实际 2 条"));

        // 弹药制族(0x0d):S05 一条也没有、S06 登记了两次
        var ammoProblems = new List<string>();
        List<JobThrowEntry> brokenThrows = throws.Where(e => !(e.Job == job && e.Recipe.Label == "S05")).Concat(throws.Where(e => e.Job == job && e.Recipe.Label == "S06")).ToList();
        GunnerFixture.Targets(job, buffs, brokenThrows, Catalog(job), ammoProblems);
        Assert.Equal(2, ammoProblems.Count);
        Assert.Contains(ammoProblems, p => p.StartsWith("S05:") && p.Contains("实际 0 条"));
        Assert.Contains(ammoProblems, p => p.StartsWith("S06:") && p.Contains("实际 2 条"));
    }

    [Fact]
    public void OnlyTheEntriesOfTheAskedJobCount()
    {
        // 登记表里只留女枪手的条目、却按枪手去问:五条限时增益与四条弹药制都是"实际 0 条"(被动跟着弹药制,没有条目就没有被动)
        var problems = new List<string>();
        List<JobBuffEntry> onlyFemale = SkillRecipes.Default.AllJobBuffs.Where(e => e.Job == JobCombatProfile.FemaleGunnerJob).ToList();
        List<JobThrowEntry> onlyFemaleThrows = SkillRecipes.Default.AllJobThrows.Where(e => e.Job == JobCombatProfile.FemaleGunnerJob).ToList();
        List<GunnerFixture.Target> targets = GunnerFixture.Targets(JobCombatProfile.GunnerJob, onlyFemale, onlyFemaleThrows, Catalog(JobCombatProfile.GunnerJob), problems);
        Assert.Empty(targets);
        Assert.Equal(9, problems.Count);
        Assert.All(problems, p => Assert.Contains("实际 0 条", p));
    }

    // ------------------------------------------------------------------ 等级

    [Theory]
    [InlineData(19, 0)]
    [InlineData(20, 1)]
    [InlineData(24, 1)]
    [InlineData(25, 2)]
    [InlineData(29, 2)]
    [InlineData(30, 3)]
    [InlineData(34, 3)]
    [InlineData(35, 4)]
    [InlineData(85, 4)]
    public void TheHighestLevelLearnableStepsUpAtEachRequiredHeroLevel(int heroLevel, int expected)
    {
        Assert.Equal(expected, GunnerFixture.HighestLevelAt(Def(1, 20, 5, 4), heroLevel));
    }

    [Fact]
    public void AnUnlockLevelWithoutASpacingUnlocksEveryLevelAtOnce()
    {
        SkillDef def = Def(1, 20, 0, 3);
        Assert.Equal(0, GunnerFixture.HighestLevelAt(def, 19));
        Assert.Equal(3, GunnerFixture.HighestLevelAt(def, 20));
    }

    [Theory]
    [InlineData(new[] { 0, 2, 3 }, 10, 3)]          // 成长类型里最高的 3,比 [maximum level] 的 10 小
    [InlineData(new[] { 0, 2, 3 }, 2, 2)]           // [maximum level] 的 2 比成长类型的 3 小
    [InlineData(null, 6, 6)]                        // 没有成长类型表就取 [maximum level]
    public void TheLearnableCapIsTheSmallerOfTheGrowtypeMaximumAndTheMaximumLevel(int[] growtype, int maxLevel, int expected)
    {
        Assert.Equal(expected, GunnerFixture.HighestLevelAt(Def(1, 1, 0, maxLevel, growtype), 99));
    }

    [Fact]
    public void TheUnlockLevelIsTheRequiredLevelOfLevelOne()
    {
        Assert.Equal(37, GunnerFixture.UnlockLevel(Def(1, 37, 5, 4)));
    }

    [Fact]
    public void TheDefaultLevelIsTheFloorUnlessASkillNeedsMore()
    {
        Assert.Equal(GunnerFixture.FloorLevel, GunnerFixture.DefaultLevel(Array.Empty<GunnerFixture.Target>()));
        Assert.Equal(GunnerFixture.FloorLevel, GunnerFixture.DefaultLevel(new[] { Hand("S21", 10, 0, 1), Hand("S22", GunnerFixture.FloorLevel, 0, 1) }));         // 刚好等于下限:还是下限
        Assert.Equal(GunnerFixture.FloorLevel + 1, GunnerFixture.DefaultLevel(new[] { Hand("S21", 10, 0, 1), Hand("S22", GunnerFixture.FloorLevel + 1, 0, 1) }));     // 差一级就抬高
    }

    [Fact]
    public void TheFloorIsTheSameLevelTheWireCheckUsesAndNotAboveTheGameLevelCap()
    {
        Assert.Equal(GunnerWireCheck.WireHeroLevel, GunnerFixture.FloorLevel);
        Assert.True(GunnerFixture.FloorLevel <= Leveling.MaxLevel);
    }

    [Fact]
    public void ResolvingWithoutARequestedLevelUsesTheDefaultAndFlagsNothingWhenEverythingUnlocks()
    {
        var problems = new List<string>();
        int level = GunnerFixture.ResolveLevel(0, new[] { Hand("S21", 10, 0, 1), Hand("S22", 40, 0, 1) }, problems);
        Assert.Equal(GunnerFixture.FloorLevel, level);
        Assert.Empty(problems);
    }

    [Fact]
    public void AnUnlockLevelAboveTheGameLevelCapIsOneProblemAndNothingElse()
    {
        var problems = new List<string>();
        int level = GunnerFixture.ResolveLevel(0, new[] { Hand("S21", Leveling.MaxLevel + 1, 0, 1) }, problems);
        Assert.Equal(Leveling.MaxLevel + 1, level);                                            // 默认等级被抬到 86,超过上限
        Assert.Equal(1, problems.Count(p => p.Contains("等级上限")));
        Assert.Empty(new List<string>());
        var atCap = new List<string>();
        Assert.Equal(Leveling.MaxLevel, GunnerFixture.ResolveLevel(0, new[] { Hand("S21", Leveling.MaxLevel, 0, 1) }, atCap));        // 恰好等于上限:没问题
        Assert.Empty(atCap);
    }

    [Theory]
    [InlineData(60, 0)]         // 刚好够:没问题
    [InlineData(59, 1)]         // 差一级:就这一条有问题
    public void ARequestedLevelBelowASkillUnlockIsReportedForThatSkillOnly(int requested, int expectedProblems)
    {
        var problems = new List<string>();
        GunnerFixture.ResolveLevel(requested, new[] { Hand("S21", 10, 0, 1), Hand("S24", 60, 0, 1), Hand("S25", 50, 0, 1) }, problems);
        Assert.Equal(expectedProblems, problems.Count);
        Assert.All(problems, p => Assert.StartsWith("S24:", p));
    }

    [Fact]
    public void ARequestedLevelIsUsedAsIsEvenWhenTheDefaultWouldBeHigher()
    {
        var problems = new List<string>();
        Assert.Equal(30, GunnerFixture.ResolveLevel(30, new[] { Hand("S21", 10, 0, 1) }, problems));
        Assert.Empty(problems);
    }

    // ------------------------------------------------------------------ 摆放

    private static string[] LabelsIn(IEnumerable<GunnerFixture.Placement> placements, int firstSlot, int lastSlot)
        => placements.Where(p => p.Slot >= firstSlot && p.Slot <= lastSlot).OrderBy(p => p.Slot).Select(p => p.Label).ToArray();

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    public void TheMainRowTakesTheBatchInKeyOrderTheExtensionRowTakesTheRestAndThePassiveIsLearnedOnly(int job, int batch)
    {
        List<GunnerFixture.Target> targets = TargetsOf(job, out _);
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(batch, targets, 85);
        string[] main = GunnerFixture.Batches[batch - 1];
        Assert.Equal(main, LabelsIn(placed, 0, 5));
        Assert.Equal(Nine.Where(l => !main.Contains(l)).ToArray(), LabelsIn(placed, 198, 203));            // 剩下的按固定次序
        Assert.Equal(new[] { "Pa" }, LabelsIn(placed, 6, 197));
        Assert.Equal(Enumerable.Range(0, main.Length).ToArray(), placed.Where(p => p.Slot < 6).Select(p => p.Slot).OrderBy(s => s).ToArray());   // 主行从槽 0 起、不留空
        Assert.Equal(6, placed.Single(p => p.Label == "Pa").Slot);
    }

    [Theory]
    [InlineData(1, new[] { "S05", "S06", "S10" })]
    [InlineData(2, new[] { "S22", "S23", "S25" })]
    public void TheExtensionRowOfEachBatchHoldsExactlyTheThreeBuffsTheMainRowLeftOut(int batch, string[] expected)
    {
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(batch, TargetsOf(JobCombatProfile.GunnerJob, out _), 85);
        Assert.Equal(expected, LabelsIn(placed, 198, 203));
        Assert.Equal(new[] { 198, 199, 200 }, placed.Where(p => p.Slot >= 198).Select(p => p.Slot).OrderBy(s => s).ToArray());
    }

    [Fact]
    public void TheTwoBatchesTogetherCoverAllNineBuffsAndEachBatchFillsTheMainRowExactly()
    {
        Assert.Equal(Nine.OrderBy(x => x).ToArray(), GunnerFixture.Batches.SelectMany(b => b).Distinct().OrderBy(x => x).ToArray());
        Assert.All(GunnerFixture.Batches, b => Assert.Equal(GunnerFixture.MainRowCells, b.Length));
        Assert.All(GunnerFixture.Batches, b => Assert.Equal(b.Length, b.Distinct().Count()));
        Assert.All(GunnerFixture.Batches, b => Assert.All(b, l => Assert.Contains(l, Nine)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EverySkillIsPlacedExactlyOnceWithUniqueSlotsAndItsOwnHighestLevel(int batch)
    {
        const int job = JobCombatProfile.GunnerJob;
        List<GunnerFixture.Target> targets = TargetsOf(job, out _);
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(batch, targets, 85);
        Assert.Equal(targets.Count, placed.Count);
        Assert.Equal(placed.Count, placed.Select(p => p.Slot).Distinct().Count());
        Assert.Equal(placed.Count, placed.Select(p => p.SkillId).Distinct().Count());
        Assert.Equal(targets.Select(t => t.Label).OrderBy(x => x).ToArray(), placed.Select(p => p.Label).OrderBy(x => x).ToArray());
        foreach (GunnerFixture.Placement p in placed)
        {
            Assert.Equal(RegisteredId(job, p.Label), p.SkillId);
            Assert.Equal(CapOf(p.Label), p.Level);                                         // 解锁等级统一 10、没有间隔:85 级下每条都是各自的上限
        }
        Assert.Equal(placed.OrderBy(p => p.Slot).ToList(), placed);                        // 按槽号升序
    }

    [Fact]
    public void ThePlacedLevelFollowsTheHeroLevel()
    {
        // 解锁等级 20、间隔 10、上限各自不同的目录:英雄等级 35 时能学的档数比 85 时少
        var targets = new List<GunnerFixture.Target>();
        foreach (string label in Nine)
        {
            targets.Add(new GunnerFixture.Target(label, 100 + Array.IndexOf(Nine, label), Def(100 + Array.IndexOf(Nine, label), 20, 10, 9), false));
        }
        Assert.All(GunnerFixture.Place(1, targets, 35), p => Assert.Equal(2, p.Level));      // 20、30 两档解锁
        Assert.All(GunnerFixture.Place(1, targets, 85), p => Assert.Equal(7, p.Level));      // 20 到 80 七档解锁
        Assert.All(GunnerFixture.Place(1, targets, 99), p => Assert.Equal(8, p.Level));      // 90 以内:20 到 90 八档(上限 9 档还没到)
    }

    [Fact]
    public void AMissingBuffIsSkippedWithoutLeavingAGapInTheMainRow()
    {
        List<GunnerFixture.Target> targets = TargetsOf(JobCombatProfile.GunnerJob, out _);
        targets.RemoveAll(t => t.Label == "S22");                                           // 批次 1 的第二个
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(1, targets, 85);
        Assert.Equal(new[] { "S21", "S23", "S24", "S25", "S04" }, LabelsIn(placed, 0, 5));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, placed.Where(p => p.Slot < 6).Select(p => p.Slot).OrderBy(s => s).ToArray());
        Assert.DoesNotContain(placed, p => p.Label == "S22");
        Assert.Equal(new[] { "S05", "S06", "S10" }, LabelsIn(placed, 198, 203));
    }

    [Fact]
    public void WhenTheExtensionRowIsFullTheRestOnlyGoIntoTheLearnedList()
    {
        List<GunnerFixture.Target> targets = TargetsOf(JobCombatProfile.GunnerJob, out _);
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(1, targets, 85, extensionCells: 2);
        Assert.Equal(new[] { "S05", "S06" }, LabelsIn(placed, 198, 203));                   // 只放得下两格
        Assert.Equal(new[] { "S10", "Pa" }, LabelsIn(placed, 6, 197));                      // 放不下的先进已学(槽 6 起),被动排在后面
        Assert.Equal(new[] { 6, 7 }, placed.Where(p => p.Slot >= 6 && p.Slot < 198).Select(p => p.Slot).OrderBy(s => s).ToArray());
        Assert.Equal(new[] { 198, 199 }, placed.Where(p => p.Slot >= 198).Select(p => p.Slot).OrderBy(s => s).ToArray());
    }

    [Fact]
    public void ExtraPassivesAndUnknownLabelsGoIntoTheLearnedListAfterTheBuffs()
    {
        List<GunnerFixture.Target> targets = TargetsOf(JobCombatProfile.GunnerJob, out _);
        targets.Add(new GunnerFixture.Target("Pb", 4242, Def(4242, 10, 0, 2), true));
        List<GunnerFixture.Placement> placed = GunnerFixture.Place(1, targets, 85);
        Assert.Equal(new[] { "Pa", "Pb" }, LabelsIn(placed, 6, 197));
        Assert.Equal(new[] { 6, 7 }, placed.Where(p => p.Slot >= 6 && p.Slot < 198).Select(p => p.Slot).OrderBy(s => s).ToArray());
    }

    // ------------------------------------------------------------------ 整套夹具与参数记号

    private static GunnerFixture.Plan HandPlan(int job = 2, int level = 60, long weapon = 4000000000L, int sp = 1234, params (int Slot, int Id, int Level)[] skills)
    {
        IEnumerable<GunnerFixture.Placement> placements = skills.Select((s, i) => new GunnerFixture.Placement("X" + i, s.Slot, s.Id, s.Level));
        return new GunnerFixture.Plan(job, level, 0, weapon, 1, placements.ToList(), sp);
    }

    [Fact]
    public void TheTokensAreTheFakeServerOptionsWithSkillsInSlotOrder()
    {
        GunnerFixture.Plan plan = HandPlan(skills: new[] { (198, 13, 2), (0, 11, 3), (6, 14, 5), (1, 12, 1) });
        Assert.Equal(
            new[] { "--job", "2", "--level", "60", "--equip", "10=4000000000", "--skill", "0=11:3", "--skill", "1=12:1", "--skill", "6=14:5", "--skill", "198=13:2", "--sp", "1234" },
            GunnerFixture.Tokens(plan));
    }

    [Fact]
    public void TheWeaponIsAlwaysWornInTheWeaponSlot()
    {
        Assert.Equal(10, GunnerFixture.WeaponSlot);
        Assert.Equal(EquipmentParts.Weapon, GunnerFixture.WeaponSlot);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    public void TheTokensOfARealisticPlanAreAcceptedByTheFakeServerCommandLineAndComeBackUnchanged(int job, int batch)
    {
        var request = new GunnerFixture.Request(job, 0, 0, batch, false, null);
        List<GunnerFixture.Target> targets = TargetsOf(job, out _);
        GunnerFixture.Plan plan = GunnerFixture.Assemble(request, 85, 123456, targets);
        Assert.Empty(GunnerFixture.Violations(plan));

        Assert.True(FakeCommandLine.TryParse(GunnerFixture.Tokens(plan).ToArray(), null, out FakeCommandLine parsed));
        Assert.False(parsed.Help);
        Assert.Equal((byte)job, parsed.Job);
        Assert.Equal((byte)85, parsed.Level);
        Assert.Equal(new[] { new FakeEquipEntry(10, 123456u) }, parsed.Equips.ToArray());
        Assert.Equal(plan.Skills.OrderBy(p => p.Slot).Select(p => new FakeSkillEntry((byte)p.Slot, (byte)p.SkillId, (byte)p.Level)).ToArray(), parsed.Skills.ToArray());
        Assert.Equal((ushort)GunnerFixture.FixtureSkillPoints, parsed.PveRemainSp);
    }

    // ------------------------------------------------------------------ 与假服命令行的逐项对账

    /// <summary>假服命令行是否收这套参数、本命令的自检是否放行:返回 (假服收, 自检放行)。</summary>
    private static (bool Fake, bool Mine) Both(GunnerFixture.Plan plan)
    {
        bool fake = FakeCommandLine.TryParse(GunnerFixture.Tokens(plan).ToArray(), null, out _);
        return (fake, GunnerFixture.Violations(plan).Count == 0);
    }

    [Fact]
    public void TheLimitsOfTheChecksMirrorTheFakeServerCommandLine()
    {
        Assert.Equal(FakeCommandLine.MaxSkillEntries, GunnerFixture.MaxSkillEntries);
        Assert.True(GunnerFixture.WeaponSlot <= FakeCommandLine.MaxEquipSlot);
    }

    [Fact]
    public void ThePlansAtTheEdgesOfTheFakeServerRangesAreJudgedTheSameByBothSides()
    {
        var one = new[] { (0, 1, 1) };
        // 职业:两边都收到 10,11 都不收
        Assert.Equal((true, true), Both(HandPlan(job: FakeCommandLine.MaxJob, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(job: FakeCommandLine.MaxJob + 1, skills: one)));
        // 等级:1 到 99
        Assert.Equal((true, true), Both(HandPlan(level: FakeCommandLine.MinLevel, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(level: FakeCommandLine.MinLevel - 1, skills: one)));
        Assert.Equal((true, true), Both(HandPlan(level: FakeCommandLine.MaxLevel, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(level: FakeCommandLine.MaxLevel + 1, skills: one)));
        // 武器物品号:1 到 uint.MaxValue
        Assert.Equal((true, true), Both(HandPlan(weapon: 1, skills: one)));
        Assert.Equal((true, true), Both(HandPlan(weapon: uint.MaxValue, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(weapon: 0, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(weapon: (long)uint.MaxValue + 1, skills: one)));
        // 技能号 1 到 255
        Assert.Equal((true, true), Both(HandPlan(skills: new[] { (0, 255, 1) })));
        Assert.Equal((false, false), Both(HandPlan(skills: new[] { (0, 256, 1) })));
        Assert.Equal((false, false), Both(HandPlan(skills: new[] { (0, 0, 1) })));       // 技能号 0 在线上表示空槽:假服不收
        // 技能等级上限 255
        Assert.Equal((true, true), Both(HandPlan(skills: new[] { (0, 1, 255) })));
        Assert.Equal((false, false), Both(HandPlan(skills: new[] { (0, 1, 256) })));
        // 剩余技能点 0 到 65535
        Assert.Equal((true, true), Both(HandPlan(sp: 65535, skills: one)));
        Assert.Equal((false, false), Both(HandPlan(sp: 65536, skills: one)));
        Assert.Equal((true, true), Both(HandPlan(sp: 0, skills: one)));
        // 有剩余技能点却没有技能:假服不收(--sp 需要 --skill)
        Assert.Equal((false, false), Both(HandPlan(sp: 5)));
        // 槽号:假服收 0 到 255,本命令只放行三段(0 到 203);重复槽号两边都不收
        Assert.Equal((true, true), Both(HandPlan(skills: new[] { (203, 1, 1) })));
        Assert.Equal((false, false), Both(HandPlan(skills: new[] { (256, 1, 1) })));
        Assert.Equal((false, false), Both(HandPlan(skills: new[] { (3, 1, 1), (3, 2, 1) })));
    }

    [Fact]
    public void WhereTheChecksAreStricterThanTheFakeServerTheFakeServerWouldAcceptButTheChecksRefuse()
    {
        // 假服只计数、不显示的槽(204 及以上)、等级 0(占格不学会)、同一技能号放两处:假服都收,本命令一律不放(夹具里没有这样的东西)
        Assert.Equal((true, false), Both(HandPlan(skills: new[] { (204, 1, 1) })));
        Assert.Equal((true, false), Both(HandPlan(skills: new[] { (255, 1, 1) })));
        Assert.Equal((true, false), Both(HandPlan(skills: new[] { (0, 1, 0) })));
        Assert.Equal((true, false), Both(HandPlan(skills: new[] { (0, 7, 1), (1, 7, 1) })));
    }

    [Fact]
    public void TheSkillCountLimitIsTheSameOnBothSidesAtTwoFiftyFiveAndTwoFiftySix()
    {
        // 255 条:假服收(条数上限),本命令的"技能条数"一项不报(别的项会报:槽号 204 以上不放);256 条:两边都在条数上拦
        var at255 = Enumerable.Range(0, 255).Select(i => (i, i + 1, 1)).ToArray();
        var at256 = Enumerable.Range(0, 256).Select(i => (i, (i % 255) + 1, 1)).ToArray();
        GunnerFixture.Plan p255 = HandPlan(skills: at255);
        GunnerFixture.Plan p256 = HandPlan(skills: at256);
        Assert.True(FakeCommandLine.TryParse(GunnerFixture.Tokens(p255).ToArray(), null, out _));
        Assert.False(FakeCommandLine.TryParse(GunnerFixture.Tokens(p256).ToArray(), null, out _));
        Assert.DoesNotContain(GunnerFixture.Violations(p255), b => b.Contains("技能条数"));
        Assert.Contains(GunnerFixture.Violations(p256), b => b.Contains("技能条数"));
    }

    // ------------------------------------------------------------------ 自检(假服能收的范围与摆放规则)

    private static void AssertViolation(GunnerFixture.Plan plan, string fragment)
    {
        List<string> bad = GunnerFixture.Violations(plan);
        Assert.Contains(bad, b => b.Contains(fragment));
    }

    [Fact]
    public void APlanInsideEveryRangeHasNoViolations()
    {
        Assert.Empty(GunnerFixture.Violations(HandPlan(skills: new[] { (0, 1, 1), (5, 2, 255), (6, 3, 1), (197, 4, 1), (198, 5, 1), (203, 6, 1) })));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 0)]
    [InlineData(-1, 1)]
    [InlineData(11, 1)]
    public void TheJobMustBeInTheFakeServerRange(int job, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(job: job, skills: new[] { (0, 1, 1) })).Count(b => b.Contains("职业")));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(99, 0)]
    [InlineData(0, 1)]
    [InlineData(100, 1)]
    public void TheLevelMustBeInTheFakeServerRange(int level, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(level: level, skills: new[] { (0, 1, 1) })).Count(b => b.Contains("等级超出")));
    }

    [Theory]
    [InlineData(1L, 0)]
    [InlineData((long)uint.MaxValue, 0)]
    [InlineData(0L, 1)]
    [InlineData((long)uint.MaxValue + 1, 1)]
    [InlineData(-5L, 1)]
    public void TheWeaponItemMustBeAUnsignedNonZeroNumber(long item, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(weapon: item, skills: new[] { (0, 1, 1) })).Count(b => b.Contains("武器物品号")));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(65535, 0)]
    [InlineData(-1, 1)]
    [InlineData(65536, 1)]
    public void TheSkillPointsMustBeInTheFakeServerRange(int sp, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(sp: sp, skills: new[] { (0, 1, 1) })).Count(b => b.Contains("剩余技能点超出")));
    }

    [Fact]
    public void SkillPointsWithoutAnySkillAreRefusedButZeroPointsWithoutSkillsAreFine()
    {
        AssertViolation(HandPlan(sp: 5), "没有技能");
        Assert.DoesNotContain(GunnerFixture.Violations(HandPlan(sp: 0)), b => b.Contains("没有技能"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 0)]
    [InlineData(6, 0)]
    [InlineData(197, 0)]
    [InlineData(198, 0)]
    [InlineData(203, 0)]
    [InlineData(204, 1)]
    [InlineData(255, 1)]
    [InlineData(-1, 1)]
    [InlineData(256, 1)]
    public void ASlotMustFallInTheMainTheLearnedOrTheExtensionSegment(int slot, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(skills: new[] { (slot, 7, 1) })).Count(b => b.Contains("槽号")));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(255, 0)]
    [InlineData(0, 1)]
    [InlineData(256, 1)]
    public void ASkillIdMustBeBetweenOneAndTwoFiftyFive(int id, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(skills: new[] { (0, id, 1) })).Count(b => b.Contains("技能号超出")));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(255, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, 2)]            // 小于 0 既超出假服的范围,又不是"学会了"
    [InlineData(256, 1)]
    public void ASkillLevelMustBeLearnedAndFitInAByte(int level, int expected)
    {
        Assert.Equal(expected, GunnerFixture.Violations(HandPlan(skills: new[] { (0, 7, level) })).Count(b => b.Contains("等级")));
    }

    [Fact]
    public void TwoSkillsInTheSameSlotOrTheSameSkillTwiceAreRefusedButDistinctOnesAreFine()
    {
        AssertViolation(HandPlan(skills: new[] { (3, 7, 1), (3, 8, 1) }), "槽号有重复");
        AssertViolation(HandPlan(skills: new[] { (3, 7, 1), (4, 7, 1) }), "同一条技能");
        Assert.Empty(GunnerFixture.Violations(HandPlan(skills: new[] { (3, 7, 1), (4, 8, 1) })));
    }

    [Fact]
    public void MoreSkillsThanTheFakeServerTakesAreRefusedWhileTheWholeValidRangeIsNot()
    {
        // 合法的槽号一共 204 个(0..203)、技能号 1..255:204 条各占一槽各用一个技能号是合法的;再多一条(槽号重复、落在范围外)就会被拦
        var all = Enumerable.Range(0, 204).Select(i => (i, i + 1, 1)).ToArray();
        Assert.Empty(GunnerFixture.Violations(HandPlan(skills: all)));
        var tooMany = Enumerable.Range(0, 256).Select(i => (i, (i % 255) + 1, 1)).ToArray();
        AssertViolation(HandPlan(skills: tooMany), "技能条数");
    }

    // ------------------------------------------------------------------ 汇总只有个数与枚举词

    [Fact]
    public void TheSummaryNamesOnlyCountsAndWords()
    {
        GunnerFixture.Plan plan = HandPlan(job: 5, skills: new[] { (0, 11, 3), (1, 12, 1), (6, 14, 5), (198, 13, 2), (199, 15, 2) });
        string[] lines = GunnerFixture.Describe(plan, 1, levelFromRequest: false).ToArray();
        Assert.Equal(new[]
        {
            "夹具:职业 5,批次 1,主角等级来自缺省规则",
            "  武器 1 把(枪的种类 0);技能 5 条(主行 2 格、扩展行 2 格、只进已学 1 条,其中被动 1 条)",
        }, lines);
        Assert.Contains("命令行", GunnerFixture.Describe(plan, 0, levelFromRequest: true).First());
        // 汇总里没有任何技能号、物品号与等级(手算的计划里用了 11 到 15、4000000000、60 这些号)
        Assert.DoesNotContain("4000000000", string.Join("\n", lines));
        Assert.DoesNotContain("60", string.Join("\n", lines));
    }

    // ------------------------------------------------------------------ 能穿的装备

    private static ItemInfo Gear(int code, int minimumLevel, bool equipment = true)
    {
        return new ItemInfo(code, "equipment/test/g" + code + ".equ", equipment ? ItemKind.Equipment : ItemKind.Stackable) { Part = EquipmentParts.Weapon, MinimumLevel = minimumLevel };
    }

    [Fact]
    public void OnlyEquipmentWhoseMinimumLevelIsNotAboveTheHeroLevelIsKept()
    {
        var items = new List<ItemInfo>
        {
            Gear(1, 0), Gear(2, 49), Gear(3, 50), Gear(4, 51), null, Gear(5, 10, equipment: false),
        };
        Assert.Equal(new[] { 1, 2, 3 }, GunnerFixture.GearAt(items, 50).Select(i => i.Code).ToArray());               // 刚好等于 50 的留下,51 的不要
        Assert.Equal(new[] { 1 }, GunnerFixture.GearAt(items, 48).Select(i => i.Code).ToArray());                     // 48:只剩下 0 级要求的
        Assert.Equal(new[] { 1, 2, 3, 4 }, GunnerFixture.GearAt(items, 85).Select(i => i.Code).ToArray());
        Assert.Empty(GunnerFixture.GearAt(Array.Empty<ItemInfo>(), 85));
    }

    // ------------------------------------------------------------------ 写文件

    [Fact]
    public void TheTokensAreWrittenOnePerLineAndOnlyTheOwnerCanReadTheFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "v1-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "args.txt");
            var tokens = new[] { "--job", "2", "--equip", "10=7", "--skill", "0=1:2" };
            GunnerFixture.WriteTokens(path, tokens);
            Assert.Equal(string.Join("\n", tokens) + "\n", File.ReadAllText(path));
            Assert.Equal(tokens, File.ReadAllLines(path));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }

            // 覆盖写:更短的新内容不留旧内容的尾巴
            GunnerFixture.WriteTokens(path, new[] { "--job", "5" });
            Assert.Equal("--job\n5\n", File.ReadAllText(path));
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);      // 无 BOM
            Assert.DoesNotContain((byte)'\r', bytes);                                                        // 行尾只有 LF
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
