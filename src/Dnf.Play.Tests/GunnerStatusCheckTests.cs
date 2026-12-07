using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check status</c> 的判据(全是不依赖游戏数据的纯函数)用合成采样记录直接驱动,每个比较位置两侧都有失败样例:
/// 好样本全绿;改坏一处,恰好对应那一条判据变红(按提示文字里的关键字认,不是只数红了几条)。数字全是编的(几率、毫秒、等级与原版数据无关)。
/// 字面表(状态族、接线类别词、占位清单、取样常量)另外钉成字面值:改表要有意识地同步改这里。
/// </summary>
public sealed class GunnerStatusCheckTests
{
    private static List<string> Reds(List<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    private static void Green(List<(bool Ok, string What)> checks)
    {
        List<string> reds = Reds(checks);
        Assert.True(reds.Count == 0, "不该红:" + string.Join(" / ", reds));
    }

    private static void RedWith(List<(bool Ok, string What)> checks, string fragment)
    {
        Assert.True(checks.Any(c => !c.Ok && c.What.Contains(fragment)), "应当有一条含\"" + fragment + "\"的判据变红;实际红的:" + string.Join(" / ", Reds(checks)));
    }

    // ------------------------------------------------------------------ 字面表与常量

    [Fact]
    public void TheFamilyTableIsPinnedToTheLiteralPairing()
    {
        Assert.Equal(
            new[]
            {
                ("S05", ActiveStatusKind.Freeze, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration),
                ("S33", ActiveStatusKind.Stun, UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration),
            },
            Families);
        Assert.Equal("S05", FreezeLabel);
        Assert.Equal("S33", StunLabel);
    }

    [Fact]
    public void TheWiredCategorySetIsExactlyTheSixLiterals()
    {
        Assert.Equal(6, WiredCategories.Length);
        Assert.Equal(
            new HashSet<UnwiredCategory>
            {
                UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration,
                UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration,
            },
            new HashSet<UnwiredCategory>(WiredCategories));
    }

    [Fact]
    public void ThePlaceholderListIsThePinnedSevenItems()
    {
        // MS-1-F2 之后:首领抗性(数据驱动)与几率、持续的量纲读法(千分数读通)两项去掉;新登记类钩子免疫、表默认持续折半、S05 几率量纲、眩晕等受击与倒地(顺序也钉死:命令末尾那一行按这个顺序打)
        Assert.Equal(7, Placeholders.Length);
        Assert.Equal(new[] { "动画与着色", "受击加成", "召唤物存活倒计时按墙钟", "类钩子免疫", "表默认持续折半", "S05 几率量纲", "眩晕等受击与倒地" }, Placeholders);
        Assert.Equal(7, Placeholders.Distinct().Count());
        Assert.DoesNotContain("Boss 抗性", Placeholders);
        Assert.DoesNotContain("几率与持续的量纲读法", Placeholders);
    }

    [Fact]
    public void TheSamplingConstantsArePinned()
    {
        Assert.Equal(10, StepMs);
        Assert.Equal(40, WarmSteps);
        Assert.Equal(25, ControlSteps);
        Assert.Equal(20, AfterSteps);
        Assert.Equal(600, FarDistance);
        Assert.Equal(new[] { 120, 200 }, NearDistances);
        Assert.Equal(100, BystanderGap);
        Assert.Equal(200, ChanceSamples);
        Assert.Equal(0.12, ChanceTolerance);
        Assert.Equal(2f, FreezeTableSeconds);
        Assert.Equal(3f, StunTableSeconds);
        Assert.Equal(100, LevelRateForProb);
        Assert.Equal(10, LevelGapUp);
        Assert.Equal(50.0, LevelBasePercent);
        Assert.Equal((40, 7, 900), (FoldChance, FoldLevel, FoldDuration));
        Assert.Equal(4.0f, FoldChanceExpected);                 // 几率列合成值 40 折出的槽里几率:千分数 ×0.1 = 4.0(字面写死,不从产品的换算函数取)
        Assert.Equal(1e-6, DimensionMargin);                    // 量纲取样的掷骰余量与封顶:阈值 ∓ 1e-6、封顶 0.999999
        Assert.Equal(0.999999, DimensionRollCap);
        Assert.Equal(1e-6, Epsilon);
        Assert.Equal(new[] { 40, 80, 120, 170, 230, 300, 380 }, DefaultStunGaps);
        Assert.Equal(new[] { 220, 300, 380 }, DefaultFreezeGaps);
        Assert.Equal((150, 800, 400, 300, 5000), (DefaultPlainGap, CastCap, ShotCap, PlainSteps, LongStatusMs));
        Assert.Equal((600, 3), (AttackCatchCap, AttackLead));         // MS-1-F2 R4:等出招最多看 600 步;挂状态最多晚于出招起点 3 步(见 GunnerStatusCheckWorldTests.Interrupt)
    }

    [Fact]
    public void TheMonsterTableDefaultIsHalfOfTheSyntheticTableSeconds()
    {
        Assert.Equal(1000.0, TableDefaultMs(ActiveStatusKind.Freeze));        // 2 秒 × 1000 ÷ 2
        Assert.Equal(1500.0, TableDefaultMs(ActiveStatusKind.Stun));          // 3 秒 × 1000 ÷ 2
    }

    [Fact]
    public void TheSyntheticTableGivesAFreshMonsterStatusTheHandComputedDefaultDurations()
    {
        // 表本身(不经过采样器):一级冰冻 2000 毫秒、眩晕 3000 毫秒,怪物折半——期望值在这里再手算一遍,与 TableDefaultMs 互相钉住
        ActiveStatusTable table = Table();
        Assert.Equal(2000.0, ActiveStatusFormulas.BaseDurationMs(table, (int)ActiveStatusKind.Freeze, 1));
        Assert.Equal(3000.0, ActiveStatusFormulas.BaseDurationMs(table, (int)ActiveStatusKind.Stun, 1));
        Assert.Equal(100f, table.LevelRateForProb);
        Assert.Equal(0f, table.LevelRateForPower);
    }

    [Theory]
    [InlineData(-1, new[] { 2, 5 })]
    [InlineData(2, new[] { 2 })]
    [InlineData(5, new[] { 5 })]
    public void TheJobSelectionFollowsTheFilter(int filter, int[] expected)
    {
        Assert.Equal(expected, SelectedJobs(filter));
    }

    // ------------------------------------------------------------------ 登记

    private static UnwiredColumn Col(UnwiredCategory category, int index, bool isStatic = false) => new UnwiredColumn(isStatic, index, category);

    private static List<UnwiredColumn> FreezeColumns() => new()
    {
        Col(UnwiredCategory.FreezeLevel, 3), Col(UnwiredCategory.FreezeChance, 4), Col(UnwiredCategory.FreezeDuration, 5), Col(UnwiredCategory.ShotCap, 9, isStatic: true),
    };

    private static List<UnwiredColumn> StunColumns() => new()
    {
        Col(UnwiredCategory.StunChance, 2), Col(UnwiredCategory.StunLevel, 3), Col(UnwiredCategory.StunDuration, 4), Col(UnwiredCategory.KnockbackRatio, 5),
    };

    [Fact]
    public void TheSourceSetIsGreenWhenEveryJobHasExactlyOneOfEach()
    {
        Green(CheckSources(new[] { (2, "S05"), (2, "S33"), (5, "S05"), (5, "S33") }, new[] { 2, 5 }));
    }

    [Fact]
    public void ASourceSetWithAMissingDuplicateOrForeignEntryIsRed()
    {
        var jobs = new[] { 2, 5 };
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S33"), (5, "S05") }, jobs), "缺 1 条");
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S05"), (2, "S33"), (5, "S05"), (5, "S33") }, jobs), "1 条重复");
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S33"), (5, "S05"), (5, "S33"), (5, "S58") }, jobs), "多出 1 条");
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S33"), (5, "S05"), (5, "S33"), (0, "S05") }, jobs), "多出 1 条");
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S33") }, jobs), "缺 2 条");
        Green(CheckSources(new[] { (5, "S05"), (5, "S33") }, new[] { 5 }));                // 只核对一个职业时,另一个职业的登记不算预期
        RedWith(CheckSources(new[] { (2, "S05"), (2, "S33"), (5, "S05"), (5, "S33") }, new[] { 5 }), "多出 2 条");
    }

    [Fact]
    public void AWellFormedColumnListFoldsIntoExactlyOneSlotOfTheRightKindInEitherColumnOrder()
    {
        Green(CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, FreezeColumns()), "合成"));
        Green(CheckPayloadSource(new PayloadSource(2, "S33", ActiveStatusKind.Stun, StunColumns()), "合成"));
        var reversed = FreezeColumns();
        reversed.Reverse();
        Green(CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, reversed), "合成"));       // 值按类别取,与列的先后无关
    }

    [Fact]
    public void ADroppedOrDoubledOrWrongFamilyColumnIsRed()
    {
        foreach (UnwiredCategory dropped in new[] { UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeDuration })
        {
            var columns = FreezeColumns().Where(c => c.Category != dropped).ToList();
            var checks = CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, columns), "合成");
            RedWith(checks, "应恰有一项(实际 0 项)");
            RedWith(checks, "折出的槽应恰有一个(实际 0 个)");
        }
        foreach (UnwiredCategory doubled in new[] { UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeDuration })
        {
            var columns = FreezeColumns();
            columns.Add(Col(doubled, 8));
            var checks = CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, columns), "合成");
            RedWith(checks, "应恰有一项(实际 2 项)");
            RedWith(checks, "折出的槽应恰有一个(实际 0 个)");
        }
        // 种类交换:S05 的登记里放眩晕三项
        var swapped = CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, StunColumns()), "合成");
        RedWith(swapped, "应恰有一项(实际 0 项)");
        RedWith(swapped, "另一族状态的类别词 3 项");
        // 预期种类与匿名号对不上
        RedWith(CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Stun, FreezeColumns()), "合成"), "预期种类与登记的匿名号对不上");
        RedWith(CheckPayloadSource(new PayloadSource(2, "S33", ActiveStatusKind.Freeze, StunColumns()), "合成"), "预期种类与登记的匿名号对不上");
        // 不属于本批的匿名号
        RedWith(CheckPayloadSource(new PayloadSource(2, "S58", ActiveStatusKind.Freeze, FreezeColumns()), "合成"), "不是本批的怪物载荷技能");
        // 另一族的词多混进来一项(种类都对,但混了另一族的)
        var mixed = FreezeColumns();
        mixed.Add(Col(UnwiredCategory.StunChance, 7));
        RedWith(CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, mixed), "合成"), "另一族状态的类别词 1 项");
        // 几率、等级、持续任何一项是 [static data] 的位都不行
        foreach (UnwiredCategory staticOne in new[] { UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeDuration })
        {
            var columns = FreezeColumns().Select(c => c.Category == staticOne ? Col(staticOne, c.Index, isStatic: true) : c).ToList();
            RedWith(CheckPayloadSource(new PayloadSource(2, "S05", ActiveStatusKind.Freeze, columns), "合成"), "[static data]");
        }
    }

    [Fact]
    public void TheWiredSetIsGreenForTheSixAndRedForOneMoreOrOneFewer()
    {
        Green(CheckWiredSet(WiredCategories));
        RedWith(CheckWiredSet(WiredCategories.Concat(new[] { UnwiredCategory.KnockbackRatio }).ToList()), "多出 1 个");
        RedWith(CheckWiredSet(WiredCategories.Skip(1).ToList()), "缺 1 个");
        RedWith(CheckWiredSet(new List<UnwiredCategory>()), "缺 6 个");
        Green(CheckWiredSet(WiredCategories.Reverse().ToList()));
    }

    [Fact]
    public void TheDefaultRegistryHasOneFreezeAndOneStunPayloadPerGunnerJobAndEachOfThemFoldsCleanly()
    {
        var jobs = new[] { 2, 5 };
        List<PayloadSource> sources = SampleSources(SkillRecipes.Default, jobs);
        Assert.Equal(4, sources.Count);
        Green(CheckSources(sources.Select(s => (s.Job, s.Label)).ToList(), jobs));
        foreach (PayloadSource source in sources)
        {
            Green(CheckPayloadSource(source, "职业 " + source.Job + " " + source.Label));
        }
        Green(CheckWiredSet(Enum.GetValues<UnwiredCategory>().Where(MonsterStatusRules.IsWired).ToList()));
        Assert.Equal(new[] { 2, 5 }, SampleSources(SkillRecipes.Default, jobs).Select(s => s.Job).Distinct().OrderBy(j => j));
        Assert.Single(SampleSources(SkillRecipes.Default, new[] { 5 }), s => s.Label == "S05");
    }

    [Fact]
    public void TheUnwiredListIsWhateverTheRegisteredPayloadSkillsStillHaveThatNobodyConsumes()
    {
        foreach (int job in new[] { 2, 5 })
        {
            List<UnwiredCategory> left = UnwiredOf(SkillRecipes.Default.AllJobThrows, SkillRecipes.Default.AllJobRecipes, job);
            Assert.DoesNotContain(left, MonsterStatusRules.IsWired);
            Assert.Contains(UnwiredCategory.KnockbackRatio, left);                 // S33 的击退比率列只落表
            // 独立再数一遍:S05 的列表与静态位、S33 的登记项里不属于六个接线类别词的
            int expected = 0;
            foreach (JobThrowEntry e in SkillRecipes.Default.AllJobThrows)
            {
                if (e.Job == job && e.Recipe.Label == "S05")
                {
                    expected += e.Recipe.Holding.List.Concat(e.Recipe.Holding.Unwired).Count(c => !WiredCategories.Contains(c.Category));
                }
            }
            foreach (JobRecipeEntry e in SkillRecipes.Default.AllJobRecipes)
            {
                if (e.Job == job && e.Label == "S33")
                {
                    expected += e.Recipe.UnwiredColumns.Count(c => !WiredCategories.Contains(c.Category));
                }
            }
            Assert.Equal(expected, left.Count);
        }
    }

    [Fact]
    public void TheTwoClosingLinesSayHowManyAreLeftUnwiredAndHowManyArePlaceholders()
    {
        Assert.Equal("未接线项 3 个(KnockbackRatio、StiffnessRatio):已落表、还没有消费者的数据位,只计数不取数",
            UnwiredLine(3, new[] { UnwiredCategory.StiffnessRatio, UnwiredCategory.KnockbackRatio, UnwiredCategory.KnockbackRatio }));
        Assert.StartsWith("未接线项 0 个():", UnwiredLine(0, Array.Empty<UnwiredCategory>()));
        Assert.Equal("占位项 7 个(动画与着色、受击加成、召唤物存活倒计时按墙钟、类钩子免疫、表默认持续折半、S05 几率量纲、眩晕等受击与倒地……):读不到原版规则、先按推断写的地方,读到后只改一处", PlaceholderLine());
    }

    [Fact]
    public void TheDimensionHealthCountsSlotsAndReportsOnlyBooleans()
    {
        (int count, bool chance, bool duration) = Health(new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 1, 300), ActiveStatusEntry.Create(ActiveStatusKind.Stun, 100f, 2, 1) });
        Assert.Equal((2, true, true), (count, chance, duration));
        Assert.Equal((1, false, true), Health(new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, 100.5f, 1, 300) }));      // 几率超过 100:不是百分数读法
        Assert.Equal((1, false, true), Health(new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, 0f, 1, 300) }));          // 几率为 0 不算在 (0, 100] 内
        Assert.Equal((1, true, false), Health(new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 1, 0) }));           // 持续不为正
        Assert.Equal((0, true, true), Health(Array.Empty<ActiveStatusEntry>()));
        Assert.Equal((2, false, true), Health(new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 1, 300), ActiveStatusEntry.Create(ActiveStatusKind.Stun, 200f, 1, 300) }));   // 一个越界整体就是否
    }

    // ------------------------------------------------------------------ 施加:几率

    private static List<ApplyTrial> Trials(double percent, params double[] rolls)
    {
        return rolls.Select(r =>
        {
            bool hit = r * 100.0 < percent;
            return new ApplyTrial(r, hit ? ActiveStatusApply.Applied : ActiveStatusApply.Missed, hit, hit ? 300.0 : 0.0);
        }).ToList();
    }

    private static readonly double[] TenRolls = { 0.05, 0.15, 0.25, 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, 0.95 };

    [Fact]
    public void TheChanceCriterionIsGreenForHonestSamplesAtZeroMiddleAndCertain()
    {
        Green(CheckChance(Trials(0, 0.0, 0.5, 0.999999), 0, ChanceTolerance, "x"));
        Green(CheckChance(Trials(1000f, 0.0, 0.5, 0.999999), 1000f, ChanceTolerance, "x"));
        Green(CheckChance(Trials(50, TenRolls), 50, ChanceTolerance, "x"));
        Green(CheckChance(Trials(50, 0.4999999, 0.5), 50, ChanceTolerance, "x"));                    // 阈值上下各一个:小于才挂,等于不挂
    }

    [Fact]
    public void AWrongOutcomeAtAnyRollIsRedOnBothSides()
    {
        List<ApplyTrial> trials = Trials(50, TenRolls);
        var appliedTooMuch = trials.ToList();
        appliedTooMuch[8] = appliedTooMuch[8] with { Result = ActiveStatusApply.Applied, Locked = true, RemainingMs = 300 };      // 0.85 不该挂上
        RedWith(CheckChance(appliedTooMuch, 50, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
        var missedTooMuch = trials.ToList();
        missedTooMuch[1] = missedTooMuch[1] with { Result = ActiveStatusApply.Missed, Locked = false, RemainingMs = 0 };         // 0.15 该挂上
        RedWith(CheckChance(missedTooMuch, 50, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
        // 边界:等于几率时不挂(严格小于)、略小于时挂
        RedWith(CheckChance(new List<ApplyTrial> { new(0.5, ActiveStatusApply.Applied, true, 300) }, 50, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
        RedWith(CheckChance(new List<ApplyTrial> { new(0.4999999, ActiveStatusApply.Missed, false, 0) }, 50, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
        // 几率 0 挂上了一个、必中漏了一个
        RedWith(CheckChance(new List<ApplyTrial> { new(0.0, ActiveStatusApply.Applied, true, 300) }, 0, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
        RedWith(CheckChance(new List<ApplyTrial> { new(0.999999, ActiveStatusApply.Missed, false, 0) }, 1000f, 1.0, "x"), "与\"掷骰 < 几率\"不一致");
    }

    [Fact]
    public void AppliedAndLockedMustAgreeInBothDirections()
    {
        RedWith(CheckChance(new List<ApplyTrial> { new(0.05, ActiveStatusApply.Applied, false, 300) }, 50, 1.0, "x"), "对不上");       // 挂上了却不受控
        RedWith(CheckChance(new List<ApplyTrial> { new(0.05, ActiveStatusApply.Applied, true, 0) }, 50, 1.0, "x"), "对不上");         // 受控但剩余为 0
        RedWith(CheckChance(new List<ApplyTrial> { new(0.95, ActiveStatusApply.Missed, true, 300) }, 50, 1.0, "x"), "对不上");        // 没挂上却受控
        Green(CheckChance(new List<ApplyTrial> { new(0.95, ActiveStatusApply.Missed, false, 0) }, 50, 1.0, "x"));
    }

    [Fact]
    public void TheObservedShareMustBeNearTheExpectedShareOnBothSides()
    {
        double[] low = { 0.01, 0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4, 0.45 };      // 逐个都"小于 0.5":全挂上,比例 1.0
        double[] high = { 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95, 0.99 };     // 全不挂,比例 0
        RedWith(CheckChance(Trials(50, low), 50, ChanceTolerance, "x"), "比例");
        RedWith(CheckChance(Trials(50, high), 50, ChanceTolerance, "x"), "比例");
        Green(CheckChance(Trials(50, TenRolls), 50, ChanceTolerance, "x"));
        // 容差:5 个里挂上 4 个(0.8)偏离 0.5 的 0.3,容差 0.2 时红、0.35 时绿
        double[] four = { 0.1, 0.2, 0.3, 0.4, 0.9 };
        RedWith(CheckChance(Trials(50, four), 50, 0.2, "x"), "比例");
        Green(CheckChance(Trials(50, four), 50, 0.35, "x"));
        // 几率 1000 的期望比例封顶 1.0,几率 0 是 0
        RedWith(CheckChance(Trials(50, TenRolls), 1000f, 1.0, "x"), "不一致");
        Assert.DoesNotContain(CheckChance(new List<ApplyTrial>(), 50, 1.0, "x"), c => c.Ok);
        RedWith(CheckChance(new List<ApplyTrial>(), 50, 1.0, "x"), "没有样本");
    }

    // ------------------------------------------------------------------ 施加:等级差、持续、叠加、并存、打碎

    private static List<LevelTrial> GoodLevels() => new()
    {
        new LevelTrial(40, 30, 0.525, true),      // 高 10 级:50% × 1.1 = 55%,0.525 挂上(不修正是 0.5,挂不上)
        new LevelTrial(30, 30, 0.4975, true),     // 相等:不改,0.4975 < 0.5
        new LevelTrial(30, 30, 0.5025, false),
        new LevelTrial(0, 30, 0.4975, false),     // 状态等级 0:对怪物不生效(MS-1-F2 R3),0.4975 在基准几率 50% 之内也挂不上(旧规则会挂上)
        new LevelTrial(0, 30, 0.0, false),        // 最小的掷骰值也挂不上
        new LevelTrial(25, 30, 0.4975, false),    // 低 5 级:50% × 0.95 = 47.5%,0.4975 挂不上(不修正是 0.5,挂得上)
    };

    [Fact]
    public void TheLevelDirectionCriterionIsGreenForTheHandComputedSamples()
    {
        Green(CheckLevelDirection(GoodLevels(), 50.0, "x"));
    }

    [Fact]
    public void FlippingAnySingleLevelSampleTurnsTheCriterionRed()
    {
        for (int i = 0; i < GoodLevels().Count; i++)
        {
            List<LevelTrial> trials = GoodLevels();
            trials[i] = trials[i] with { Applied = !trials[i].Applied };
            // 状态等级 0 的样本有自己的判据(挂上了就红,不看掷骰值);其余样本看"掷骰 < 修正后的几率"
            string fragment = trials[i].StatusLevel == 0 ? "个状态等级为 0 的样本挂上了" : "与等级差修正后的几率不一致";
            RedWith(CheckLevelDirection(trials, 50.0, "x"), fragment);
        }
    }

    [Fact]
    public void AMissingLevelClassTurnsTheCriterionRed()
    {
        RedWith(CheckLevelDirection(GoodLevels().Where(t => !(t.StatusLevel > t.VictimLevel)).ToList(), 50.0, "x"), "没有\"状态等级高于怪物\"");
        RedWith(CheckLevelDirection(GoodLevels().Where(t => !(t.StatusLevel < t.VictimLevel && t.StatusLevel != 0)).ToList(), 50.0, "x"), "没有\"状态等级低于怪物\"");
        RedWith(CheckLevelDirection(GoodLevels().Where(t => !(t.StatusLevel == t.VictimLevel)).ToList(), 50.0, "x"), "没有\"等级相等\"");
        RedWith(CheckLevelDirection(GoodLevels().Where(t => t.StatusLevel != 0).ToList(), 50.0, "x"), "没有\"状态等级为 0\"");
    }

    [Fact]
    public void AFirstLevelMonsterHasNoLowerStatusLevelToSampleSoTheLoweringClassIsNotDemandedOnlyThere()
    {
        var levelOne = new List<LevelTrial>
        {
            new(11, 1, 0.525, true),       // 高 10 级:55%
            new(1, 1, 0.4975, true),
            new(1, 1, 0.5025, false),
            new(0, 1, 0.4975, false),
            new(0, 1, 0.0, false),
        };
        Green(CheckLevelDirection(levelOne, 50.0, "x"));
        // 怪物等级一旦不低于 2,没有降低方向的样本就红(同一组样本,只把怪物等级换成 30)
        var thirty = levelOne.Select(t => new LevelTrial(t.StatusLevel == 11 ? 40 : t.StatusLevel == 1 ? 30 : 0, 30, t.Roll, t.Applied)).ToList();
        RedWith(CheckLevelDirection(thirty, 50.0, "x"), "没有\"状态等级低于怪物\"");
    }

    [Fact]
    public void TheLevelCriterionUsesTheBasePercentItIsGiven()
    {
        // 基准几率换成 80:同样的掷骰值都远低于阈值,"挂不上"的样本变成错的
        RedWith(CheckLevelDirection(GoodLevels(), 80.0, "x"), "与等级差修正后的几率不一致");
    }

    [Fact]
    public void TheDurationCriterionIsGreenWhenWrittenIsUsedAsIsAndMissingTakesTheHalvedTableDefault()
    {
        var good = new List<DurationTrial> { new(750, 750.0), new(0, 1000.0), new(-5, 1000.0) };
        Green(CheckDuration(good, 1000.0, "x"));
    }

    [Fact]
    public void ADurationThatIsHalvedOrUnhalvedOrTreatsNegativeAsDataIsRed()
    {
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 375.0), new(0, 1000.0), new(-5, 1000.0) }, 1000.0, "x"), "持续毫秒数不对");     // 写了的被折半
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0), new(0, 2000.0), new(-5, 1000.0) }, 1000.0, "x"), "持续毫秒数不对");    // 默认没折半
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0), new(0, 1000.0), new(-5, -5.0) }, 1000.0, "x"), "持续毫秒数不对");      // 负数当数据
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0), new(0, 1000.0), new(-5, 0.0) }, 1000.0, "x"), "持续毫秒数不对");       // 负数得 0
    }

    [Fact]
    public void ADurationSampleSetMissingEitherClassIsRed()
    {
        RedWith(CheckDuration(new List<DurationTrial> { new(0, 1000.0), new(-5, 1000.0) }, 1000.0, "x"), "没有\"槽里写了持续\"");
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0), new(900, 900.0) }, 1000.0, "x"), "没有\"槽里没写持续\"");
    }

    [Theory]
    [InlineData("kind", "折出的槽种类不对")]
    [InlineData("chance", "几率没有落在几率字段上")]
    [InlineData("level", "等级没有落在等级字段上")]
    [InlineData("duration", "持续没有落在持续字段上")]
    public void AFoldThatDriftsInAnyOneFieldMakesThatLandingCriterionRedAndOnlyThat(string field, string fragment)
    {
        ActiveStatusEntry[] Drifted(IReadOnlyList<UnwiredColumn> columns, IReadOnlyList<int> values)
        {
            return MonsterStatusRules.Fold(columns, values).Select(e => ActiveStatusEntry.Create(
                field == "kind" ? ActiveStatusKind.Stun : e.Kind,
                e.Probability + (field == "chance" ? 0.5f : 0f),
                e.Level + (field == "level" ? 1 : 0),
                e.Duration + (field == "duration" ? 1 : 0))).ToArray();
        }
        var source = new PayloadSource(2, "S05", ActiveStatusKind.Freeze, FreezeColumns());
        Green(CheckPayloadSource(source, "合成", Drifted).Where(c => !c.What.Contains(fragment)).ToList());      // 其余各项仍绿:漂移只让对应那一项红
        RedWith(CheckPayloadSource(source, "合成", Drifted), fragment);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(-0.5)]
    [InlineData(0.01)]
    public void AMeasuredDurationOffByAFractionOfAMillisecondIsRedAndTinyNoiseIsNot(double offBy)
    {
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0 + offBy), new(0, 1000.0), new(-5, 1000.0) }, 1000.0, "x"), "持续毫秒数不对");
        RedWith(CheckDuration(new List<DurationTrial> { new(750, 750.0), new(0, 1000.0 + offBy), new(-5, 1000.0) }, 1000.0, "x"), "持续毫秒数不对");
        Green(CheckDuration(new List<DurationTrial> { new(750, 750.0 + 1e-9), new(0, 1000.0 - 1e-9), new(-5, 1000.0) }, 1000.0, "x"));
    }

    private static List<StackStep> GoodStacking() => new()
    {
        new StackStep(500, ActiveStatusApply.Applied, 500, 1),
        new StackStep(300, ActiveStatusApply.Kept, 500, 1),
        new StackStep(900, ActiveStatusApply.Refreshed, 900, 1),
        new StackStep(900, ActiveStatusApply.Kept, 900, 1),
        new StackStep(200, ActiveStatusApply.Kept, 900, 1),
    };

    [Fact]
    public void TheStackingCriterionIsGreenForNewShorterLongerSameAndShorterAgain()
    {
        Green(CheckStacking(GoodStacking(), "x"));
    }

    [Fact]
    public void AnyWrongStackingResultRemainingOrCountIsRed()
    {
        for (int i = 0; i < GoodStacking().Count; i++)
        {
            foreach (ActiveStatusApply wrong in new[] { ActiveStatusApply.Applied, ActiveStatusApply.Refreshed, ActiveStatusApply.Kept, ActiveStatusApply.Missed })
            {
                List<StackStep> steps = GoodStacking();
                if (steps[i].Result == wrong)
                {
                    continue;
                }
                steps[i] = steps[i] with { Result = wrong };
                RedWith(CheckStacking(steps, "x"), "结果不对");
            }
        }
        List<StackStep> remaining = GoodStacking();
        remaining[1] = remaining[1] with { RemainingMs = 300 };                  // 更短的把剩余改短了
        RedWith(CheckStacking(remaining, "x"), "剩余毫秒不对");
        remaining = GoodStacking();
        remaining[2] = remaining[2] with { RemainingMs = 500 };                  // 更久的没刷新
        RedWith(CheckStacking(remaining, "x"), "剩余毫秒不对");
        List<StackStep> count = GoodStacking();
        count[3] = count[3] with { ActiveCount = 2 };
        RedWith(CheckStacking(count, "x"), "不止一个");
        count[3] = count[3] with { ActiveCount = 0 };
        RedWith(CheckStacking(count, "x"), "不止一个");
    }

    [Fact]
    public void AStackingSequenceMissingShorterLongerOrSameIsRed()
    {
        RedWith(CheckStacking(new List<StackStep> { new(500, ActiveStatusApply.Applied, 500, 1), new(900, ActiveStatusApply.Refreshed, 900, 1), new(900, ActiveStatusApply.Kept, 900, 1) }, "x"), "没有\"更短\"");
        RedWith(CheckStacking(new List<StackStep> { new(500, ActiveStatusApply.Applied, 500, 1), new(300, ActiveStatusApply.Kept, 500, 1), new(500, ActiveStatusApply.Kept, 500, 1) }, "x"), "没有\"更久\"");
        RedWith(CheckStacking(new List<StackStep> { new(500, ActiveStatusApply.Applied, 500, 1), new(300, ActiveStatusApply.Kept, 500, 1), new(900, ActiveStatusApply.Refreshed, 900, 1) }, "x"), "没有\"一样久\"");
    }

    [Fact]
    public void TheKindPairCriterionReportsTheLongerRemainingAndTheFirstAppliedOnTies()
    {
        var good = new List<KindPair>
        {
            new(ActiveStatusKind.Freeze, 800, ActiveStatusKind.Stun, 500, 2, ActiveStatusKind.Freeze),
            new(ActiveStatusKind.Freeze, 500, ActiveStatusKind.Stun, 800, 2, ActiveStatusKind.Stun),
            new(ActiveStatusKind.Freeze, 600, ActiveStatusKind.Stun, 600, 2, ActiveStatusKind.Freeze),
        };
        Green(CheckKinds(good, "x"));
        for (int i = 0; i < good.Count; i++)
        {
            var wrongReport = good.ToList();
            wrongReport[i] = wrongReport[i] with { Reported = wrongReport[i].Reported == ActiveStatusKind.Freeze ? ActiveStatusKind.Stun : ActiveStatusKind.Freeze };
            RedWith(CheckKinds(wrongReport, "x"), "报告的种类");
            var notTwo = good.ToList();
            notTwo[i] = notTwo[i] with { ActiveCount = 1 };
            RedWith(CheckKinds(notTwo, "x"), "没有并存");
        }
        RedWith(CheckKinds(good.Take(2).ToList(), "x"), "样本不足");
    }

    [Fact]
    public void OnlyAFireHitShattersFreezeAndNothingRemovesStun()
    {
        var good = new List<ShatterTrial>
        {
            new(ActiveStatusKind.Freeze, false, true), new(ActiveStatusKind.Freeze, true, false),
            new(ActiveStatusKind.Stun, false, true), new(ActiveStatusKind.Stun, true, true),
        };
        Green(CheckShatter(good, "x"));
        for (int i = 0; i < good.Count; i++)
        {
            var flipped = good.ToList();
            flipped[i] = flipped[i] with { LockedAfter = !flipped[i].LockedAfter };
            RedWith(CheckShatter(flipped, "x"), "受击结果不对");
            RedWith(CheckShatter(good.Where((_, j) => j != i).ToList(), "x"), "缺\"");
        }
    }

    // ------------------------------------------------------------------ 行为

    private static MonsterSample Base(double ai = 100) => new MonsterSample(10, 20, 0, MonsterPhase.Walk, 30, ai, 1, 2, "a", false, 0);

    /// <summary>受控 n 步的合格采样:[0..n] 进度字段相同,k &lt; n 时受控,到期之后的第一步时钟走了一步。</summary>
    private static List<MonsterSample> ControlledTrace(int n, Func<int, MonsterSample, MonsterSample> tweak = null)
    {
        var list = new List<MonsterSample>();
        for (int k = 0; k <= n + 1; k++)
        {
            MonsterSample s = k <= n ? Base() : Base(110);
            s = s with { Locked = k < n, RemainingMs = Math.Max(0, (n - k) * 10) };
            list.Add(tweak == null ? s : tweak(k, s));
        }
        return list;
    }

    [Fact]
    public void AFrozenTraceThatResumesRightOnTheExpiryStepIsGreen()
    {
        Green(CheckControlled(ControlledTrace(25), 25, "x"));
        Green(CheckControlled(ControlledTrace(3), 3, "x"));
    }

    private static readonly (string Field, Func<MonsterSample, MonsterSample> Break)[] FieldBreakers =
    {
        ("X", s => s with { X = s.X + 1 }),
        ("Y", s => s with { Y = s.Y + 1 }),
        ("Z", s => s with { Z = s.Z + 1 }),
        ("阶段", s => s with { Phase = MonsterPhase.Attack }),
        ("阶段计时", s => s with { PhaseMs = s.PhaseMs + 1 }),
        ("AI 时钟", s => s with { AiClockMs = s.AiClockMs + 1 }),
        ("出招序号", s => s with { AttackIndex = s.AttackIndex + 1 }),
        ("动画帧", s => s with { Frame = s.Frame + 1 }),
        ("动画路径", s => s with { Anim = "b" }),
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void ChangingAnyProgressFieldDuringControlIsRedAndChangingItAfterExpiryIsNotAFault(int which)
    {
        (string field, Func<MonsterSample, MonsterSample> breaker) = FieldBreakers[which];
        // 受控的中间一步改动这个字段:红(每个字段各自被比到)
        var checks = CheckControlled(ControlledTrace(25, (k, s) => k == 12 ? breaker(s) : s), 25, "x");
        RedWith(checks, "步怪物的位置、阶段、阶段计时、AI 时钟、动画帧或出招序号变了");
        Assert.True(Reds(checks).Count >= 1, field);
        // 受控的第一步与最后一步(边界)也要被比到
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 1 ? breaker(s) : s), 25, "x"), "变了");
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 25 ? breaker(s) : s), 25, "x"), "变了");
        // 到期之后的一步本来就该变,再改动一个字段仍然是在恢复:不算故障
        Green(CheckControlled(ControlledTrace(25, (k, s) => k == 26 ? breaker(s) : s), 25, "x"));
    }

    [Fact]
    public void ControlThatEndsEarlyLateOrNeverResumesIsRed()
    {
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 5 ? s with { Locked = false } : s), 25, "x"), "不处于受控");       // 早解除
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 0 ? s with { Locked = false } : s), 25, "x"), "不处于受控");       // 起点就不受控
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 24 ? s with { Locked = false } : s), 25, "x"), "不处于受控");      // 到期前最后一步
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 25 ? s with { Locked = true } : s), 25, "x"), "到期那一步结束时怪物仍处于受控");  // 多受控了一步
        RedWith(CheckControlled(ControlledTrace(25, (k, s) => k == 26 ? Base() : s), 25, "x"), "多持续了一步");                           // 到期后第一步时钟没走
        RedWith(CheckControlled(ControlledTrace(25).Take(26).ToList(), 25, "x"), "采样不足");
        RedWith(CheckControlled(new List<MonsterSample>(), 25, "x"), "采样不足");
    }

    private static MonsterSample Prog(int k) => new MonsterSample(100 + 5 * k, 20, 0, MonsterPhase.Walk, 30 + 10 * k, 1000 + 10 * k, 1, 2 + k % 3, "a", false, 0);

    private static List<MonsterSample> FreeTrace(int count) => Enumerable.Range(0, count).Select(Prog).ToList();

    private static List<MonsterSample> HeldTrace(int n, int after, Func<int, MonsterSample> resume = null)
    {
        var list = new List<MonsterSample>();
        for (int i = 0; i <= n + after; i++)
        {
            MonsterSample s = i <= n ? Prog(0) : (resume == null ? Prog(i - n) : resume(i - n));
            list.Add(s with { Locked = i < n });
        }
        return list;
    }

    [Fact]
    public void AControlledTwinThatResumesOnTheExpiryStepMatchesTheFreeTwinShiftedByTheControlSteps()
    {
        Green(CheckTimeShift(HeldTrace(25, 20), FreeTrace(46), 25, 20, "x"));
        Green(CheckTimeShift(HeldTrace(25, 20), FreeTrace(26), 25, 20, "x"));        // 自由孪生只需要覆盖到 controlSteps
    }

    [Fact]
    public void ATwinThatResumesOneStepLateOrEarlyOrLosesProgressIsRed()
    {
        RedWith(CheckTimeShift(HeldTrace(25, 20, k => Prog(k - 1)), FreeTrace(46), 25, 20, "x"), "不相同");       // 晚一步恢复
        RedWith(CheckTimeShift(HeldTrace(25, 20, k => Prog(k + 1)), FreeTrace(46), 25, 20, "x"), "不相同");       // 早一步恢复
        RedWith(CheckTimeShift(HeldTrace(25, 20, k => Prog(k) with { PhaseMs = 0 }), FreeTrace(46), 25, 20, "x"), "不相同");   // 进度丢了
        // 只有最后一步(k = afterSteps)不同也要红:比对要覆盖到 afterSteps 那一步
        RedWith(CheckTimeShift(HeldTrace(25, 20, k => k == 20 ? Prog(k) with { X = 0 } : Prog(k)), FreeTrace(46), 25, 20, "x"), "不相同");
        // 第一步(k = 0)也要比到
        var held = HeldTrace(25, 20);
        held[25] = held[25] with { X = 0 };
        RedWith(CheckTimeShift(held, FreeTrace(46), 25, 20, "x"), "不相同");
    }

    [Fact]
    public void TheFreeTwinMustNeverBeLockedAndMustActuallyMove()
    {
        var lockedFree = FreeTrace(46);
        lockedFree[3] = lockedFree[3] with { Locked = true };
        RedWith(CheckTimeShift(HeldTrace(25, 20), lockedFree, 25, 20, "x"), "自由孪生不该受控");
        var standing = Enumerable.Range(0, 46).Select(_ => Prog(0)).ToList();
        var standingHeld = Enumerable.Range(0, 46).Select(i => Prog(0) with { Locked = i < 25 }).ToList();
        RedWith(CheckTimeShift(standingHeld, standing, 25, 20, "x"), "比对没有意义");
        RedWith(CheckTimeShift(HeldTrace(25, 20).Take(30).ToList(), FreeTrace(46), 25, 20, "x"), "采样不足");
        RedWith(CheckTimeShift(HeldTrace(25, 20), FreeTrace(10), 25, 20, "x"), "采样不足");
    }

    [Fact]
    public void ABystanderMatchingTheFreeTwinStepByStepIsGreenAndAnyDeviationOrLockIsRed()
    {
        Green(CheckBystander(FreeTrace(11), FreeTrace(11), "x"));
        var changed = FreeTrace(11);
        changed[4] = changed[4] with { X = 0 };
        RedWith(CheckBystander(changed, FreeTrace(11), "x"), "与自由孪生不同");
        changed = FreeTrace(11);
        changed[10] = changed[10] with { Anim = "z" };
        RedWith(CheckBystander(changed, FreeTrace(11), "x"), "与自由孪生不同");
        changed = FreeTrace(11);
        changed[0] = changed[0] with { Phase = MonsterPhase.Hurt };
        RedWith(CheckBystander(changed, FreeTrace(11), "x"), "与自由孪生不同");
        var locked = FreeTrace(11);
        locked[3] = locked[3] with { Locked = true };
        RedWith(CheckBystander(locked, FreeTrace(11), "x"), "不该受控");
        var standing = Enumerable.Range(0, 11).Select(_ => Prog(0)).ToList();
        RedWith(CheckBystander(standing, standing, "x"), "比对没有意义");
        RedWith(CheckBystander(FreeTrace(10), FreeTrace(11), "x"), "采样不足");
        RedWith(CheckBystander(FreeTrace(1), FreeTrace(1), "x"), "采样不足");
    }

    [Fact]
    public void AHittableMonsterLosesExactlyTheDamageStaysControlledAndDiesCleanly()
    {
        var good = new HitObs(1000, 1, 999, true, false, true, false, false, 0);
        Green(CheckHittable(good, "x"));
        RedWith(CheckHittable(good with { HpAfter = 1000 }, "x"), "血量应恰减去伤害");
        RedWith(CheckHittable(good with { HpAfter = 998 }, "x"), "血量应恰减去伤害");
        RedWith(CheckHittable(good with { FirstKilled = true }, "x"), "不该返回");
        RedWith(CheckHittable(good with { LockedAfter = false }, "x"), "不该解除受控");
        RedWith(CheckHittable(good with { SecondKilled = false }, "x"), "应返回\"打死了\"");
        RedWith(CheckHittable(good with { AliveAfterKill = true }, "x"), "应已死亡");
        RedWith(CheckHittable(good with { LockedAfterKill = true }, "x"), "死亡的怪物不该算受控");
        RedWith(CheckHittable(good with { ActiveAfterKill = 1 }, "x"), "应清空");
    }

    // ------------------------------------------------------------------ 载荷流程、默认路径、隔离

    [Fact]
    public void APayloadFlowRollsAtLeastOnceAndNoMoreThanItHitsAndAppliesNoMoreThanItRolls()
    {
        Green(CheckPayloadFlow(new PayloadObs(1, 1, 1, true), true, "x"));
        Green(CheckPayloadFlow(new PayloadObs(2, 1, 0, true), true, "x"));
        RedWith(CheckPayloadFlow(new PayloadObs(0, 0, 0, true), true, "x"), "没有打中");
        RedWith(CheckPayloadFlow(new PayloadObs(1, 1, 0, false), true, "x"), "第一次命中里就死了");
        RedWith(CheckPayloadFlow(new PayloadObs(1, 0, 0, true), true, "x"), "没有给怪物掷过骰");
        RedWith(CheckPayloadFlow(new PayloadObs(1, 2, 0, true), true, "x"), "掷骰次数多于命中次数");
        RedWith(CheckPayloadFlow(new PayloadObs(1, 1, 2, true), true, "x"), "挂上的次数多于掷骰次数");
    }

    [Fact]
    public void AFlowWithoutPayloadNeverRollsAndNeverApplies()
    {
        Green(CheckPayloadFlow(new PayloadObs(1, 0, 0, true), false, "x"));
        RedWith(CheckPayloadFlow(new PayloadObs(1, 1, 0, true), false, "x"), "不该掷骰");
        RedWith(CheckPayloadFlow(new PayloadObs(1, 0, 1, true), false, "x"), "不该挂上");
        RedWith(CheckPayloadFlow(new PayloadObs(0, 0, 0, true), false, "x"), "没有打中");
    }

    [Fact]
    public void ALethalHitHitsAndKillsAndNeverRollsOrApplies()
    {
        Green(CheckLethalHit(new PayloadObs(1, 0, 0, false), "x"));
        RedWith(CheckLethalHit(new PayloadObs(0, 0, 0, false), "x"), "没有打中");
        RedWith(CheckLethalHit(new PayloadObs(1, 0, 0, true), "x"), "没有打死怪物");
        RedWith(CheckLethalHit(new PayloadObs(1, 1, 0, false), "x"), "不该再掷骰");
        RedWith(CheckLethalHit(new PayloadObs(1, 0, 1, false), "x"), "不该挂上状态");
        RedWith(CheckLethalHit(new PayloadObs(2, 3, 0, false), "x"), "掷了 3 次");
    }

    private static IReadOnlyList<ActiveStatusEntry> Stun(float chance = 40f, int level = 7, int duration = 900)
    {
        return new[] { ActiveStatusEntry.Create(ActiveStatusKind.Stun, chance, level, duration) };
    }

    [Fact]
    public void ASlotPayloadNeedsAtLeastOneCarryingStageOfTheRightKindWithPositiveChanceAndDurationAndTheSameEverywhere()
    {
        IReadOnlyList<ActiveStatusEntry> none = Array.Empty<ActiveStatusEntry>();
        Green(CheckSlotPayload(new[] { Stun() }, ActiveStatusKind.Stun, "x"));
        Green(CheckSlotPayload(new[] { none, Stun(), none, Stun() }, ActiveStatusKind.Stun, "x"));           // 没带载荷的阶段不算
        RedWith(CheckSlotPayload(new[] { none, none }, ActiveStatusKind.Stun, "x"), "没有任何一个阶段带怪物载荷");
        RedWith(CheckSlotPayload(Array.Empty<IReadOnlyList<ActiveStatusEntry>>(), ActiveStatusKind.Stun, "x"), "没有任何一个阶段带怪物载荷");
        RedWith(CheckSlotPayload(new[] { Stun() }, ActiveStatusKind.Freeze, "x"), "种类不对");
        RedWith(CheckSlotPayload(new[] { Stun(chance: 0f) }, ActiveStatusKind.Stun, "x"), "几率不为正");
        RedWith(CheckSlotPayload(new[] { Stun(chance: -1f) }, ActiveStatusKind.Stun, "x"), "几率不为正");
        RedWith(CheckSlotPayload(new[] { Stun(duration: 0) }, ActiveStatusKind.Stun, "x"), "持续不为正");
        RedWith(CheckSlotPayload(new[] { Stun(), Stun(chance: 41f) }, ActiveStatusKind.Stun, "x"), "不是同一份");
        RedWith(CheckSlotPayload(new[] { Stun(), Stun(level: 8) }, ActiveStatusKind.Stun, "x"), "不是同一份");
        RedWith(CheckSlotPayload(new[] { Stun(), Stun(duration: 901) }, ActiveStatusKind.Stun, "x"), "不是同一份");
        RedWith(CheckSlotPayload(new[] { Stun(), new[] { ActiveStatusEntry.Create(ActiveStatusKind.Freeze, 40f, 7, 900) } }, ActiveStatusKind.Stun, "x"), "不是同一份");
        RedWith(CheckSlotPayload(new[] { Stun(), new[] { Stun()[0], Stun()[0] } }, ActiveStatusKind.Stun, "x"), "不是同一份");           // 个数不同
    }

    [Fact]
    public void TheDefaultPathNeverRollsNeverBuildsASetAndKeepsTheDigestIdentical()
    {
        var good = new DefaultObs(3, 0, false, "AB", "AB");
        Green(CheckDefaultPath(good, "x"));
        RedWith(CheckDefaultPath(good with { Hits = 0 }, "x"), "没有打中");
        RedWith(CheckDefaultPath(good with { Rolls = 1 }, "x"), "掷了 1 次骰");
        RedWith(CheckDefaultPath(good with { StatusCreated = true }, "x"), "建了状态集");
        RedWith(CheckDefaultPath(good with { DigestOff = "AC" }, "x"), "指纹不同");
    }

    [Fact]
    public void DeathClearsTheDeadAndSparesTheOthers()
    {
        var good = new DeathObs(false, false, 0, true, 4950, 4950);
        Green(CheckDeath(good, "x"));
        RedWith(CheckDeath(good with { DeadAlive = true }, "x"), "应已死亡");
        RedWith(CheckDeath(good with { DeadLocked = true }, "x"), "不该算受控");
        RedWith(CheckDeath(good with { DeadActive = 1 }, "x"), "应清空");
        RedWith(CheckDeath(good with { OtherLocked = false }, "x"), "不该因此解除受控");
        RedWith(CheckDeath(good with { OtherRemainingMs = 4940 }, "x"), "被改动了");
        RedWith(CheckDeath(good with { OtherRemainingMs = 4960 }, "x"), "被改动了");
    }

    [Fact]
    public void ClearingTheSessionStatusesUnlocksEveryoneAndKillsNoOne()
    {
        var good = new ClearObs(false, false, 0, 0, true, true);
        Green(CheckClear(good, "x"));
        RedWith(CheckClear(good with { FirstLocked = true }, "x"), "仍有怪物受控");
        RedWith(CheckClear(good with { SecondLocked = true }, "x"), "仍有怪物受控");
        RedWith(CheckClear(good with { FirstActive = 1 }, "x"), "没有清空");
        RedWith(CheckClear(good with { SecondActive = 1 }, "x"), "没有清空");
        RedWith(CheckClear(good with { FirstAlive = false }, "x"), "死活");
        RedWith(CheckClear(good with { SecondAlive = false }, "x"), "死活");
    }
    // ------------------------------------------------------------------ 几率列的量纲(MS-1-F2 R1)

    private static ChanceDimObs Dim(int raw, bool below, bool above) => new ChanceDimObs(2, "S33", 1, raw, below, above);

    /// <summary>诚实的样本:列值 ÷ 1000 是成功概率;阈值之下必挂、之上必不挂;阈值不小于 1(列值 ≥ 1000)时两侧都挂。</summary>
    private static List<ChanceDimObs> GoodDim() => new()
    {
        Dim(1, true, false), Dim(10, true, false), Dim(250, true, false), Dim(500, true, false), Dim(999, true, false), Dim(1000, true, true), Dim(10000, true, true),
    };

    /// <summary>按"几率读成列值的 factor 倍(百分数)"造出的观察:几率 = 列值 × factor 个百分点,掷骰值取判据自己的两个边界掷骰;<c>factor = 0.1</c> 就是对的读法。</summary>
    private static List<ChanceDimObs> Misread(double factor)
    {
        return GoodDim().Select(g =>
        {
            double chance = Math.Min(g.RawColumn * factor / 100.0, 1.0);
            (double below, double above) = DimensionRolls(g.RawColumn);
            return Dim(g.RawColumn, below < chance, above < chance);
        }).ToList();
    }

    [Fact]
    public void TheExpectedChanceIsTheColumnOverOneThousandAndTheTwoRollsSitOneMillionthEitherSideOfItCappedBelowOne()
    {
        Assert.Equal(0.5, ExpectedChance(500));
        Assert.Equal(0.001, ExpectedChance(1));
        Assert.Equal(1.0, ExpectedChance(1000));
        Assert.Equal(10.0, ExpectedChance(10000));
        foreach ((int raw, double below, double above) in new[]
        {
            (500, 0.499999, 0.500001), (1, 0.000999, 0.001001), (999, 0.998999, 0.999001),
            (1000, 0.999999, 0.999999),         // 阈值恰为 1:两侧都封顶
            (1001, 0.999999, 0.999999), (10000, 0.999999, 0.999999),
        })
        {
            (double b, double a) = DimensionRolls(raw);
            Assert.Equal(below, b, 12);
            Assert.Equal(above, a, 12);
        }
    }

    [Fact]
    public void TheDimensionCriterionIsGreenForTheHandComputedHonestSamplesAndAnEquivalentModelOfTheCorrectReading()
    {
        Green(CheckChanceDimension(GoodDim(), "x"));
        Assert.Equal(GoodDim(), Misread(0.1));            // 对的读法(列值 ×0.1 个百分点)造出的观察与手写的好样本逐项相同
        Assert.Equal((0, 0), DimensionMismatches(GoodDim()));
    }

    [Fact]
    public void AnySingleSampleSideThatIsFlippedTurnsTheMatchingSideRed()
    {
        for (int i = 0; i < GoodDim().Count; i++)
        {
            List<ChanceDimObs> below = GoodDim();
            below[i] = below[i] with { LandedJustBelow = !below[i].LandedJustBelow };
            RedWith(CheckChanceDimension(below, "x"), "阈值之下的掷骰没有挂上");
            Assert.Equal((1, 0), DimensionMismatches(below));

            List<ChanceDimObs> above = GoodDim();
            above[i] = above[i] with { LandedJustAbove = !above[i].LandedJustAbove };
            RedWith(CheckChanceDimension(above, "x"), "阈值之上的掷骰结果不对");
            Assert.Equal((0, 1), DimensionMismatches(above));
        }
    }

    [Fact]
    public void ReadingTheColumnAsAPercentageOrTooLargeAFactorIsRedOnTheAboveSideOnly()
    {
        foreach (double factor in new[] { 1.0, 0.2 })           // 按百分数原样读(×1)与 ×0.2:几率读大了,阈值之上的掷骰挂上了
        {
            List<ChanceDimObs> obs = Misread(factor);
            RedWith(CheckChanceDimension(obs, "x"), "有 5 个等级在阈值之上的掷骰结果不对");
            Assert.DoesNotContain(Reds(CheckChanceDimension(obs, "x")), r => r.Contains("阈值之下的掷骰没有挂上"));         // 只红在上侧,下侧那一条是绿的
            Assert.Equal((0, 5), DimensionMismatches(obs));
        }
    }

    [Fact]
    public void ReadingTheColumnWithTooSmallAFactorIsRedOnTheBelowSideAndOnTheCertainColumnAsWell()
    {
        foreach (double factor in new[] { 0.01, 0.05 })         // ×0.01 与 ×0.05:几率读小了,阈值之下的掷骰挂不上;列值 1000(阈值恰为 1)两侧都挂不上
        {
            List<ChanceDimObs> obs = Misread(factor);
            RedWith(CheckChanceDimension(obs, "x"), "有 6 个等级在\"列值 ÷ 1000\"这个阈值之下的掷骰没有挂上");
            RedWith(CheckChanceDimension(obs, "x"), "有 1 个等级在阈值之上的掷骰结果不对");
            Assert.Equal((6, 1), DimensionMismatches(obs));
        }
    }

    [Fact]
    public void NoSamplesAndANonPositiveColumnAreEachRedOnTheirOwn()
    {
        RedWith(CheckChanceDimension(new List<ChanceDimObs>(), "x"), "没有取到可核对的等级");
        List<ChanceDimObs> withZero = GoodDim();
        withZero.Add(Dim(0, true, false));
        RedWith(CheckChanceDimension(withZero, "x"), "几率列不为正的等级");
        List<ChanceDimObs> withNegative = GoodDim();
        withNegative.Add(Dim(-5, true, false));
        RedWith(CheckChanceDimension(withNegative, "x"), "几率列不为正的等级");
        Green(CheckChanceDimension(GoodDim(), "x").Where(c => c.What.Contains("几率列不为正")).ToList());          // 好样本时这一条是绿的
    }

    [Fact]
    public void AnySingleHonestSampleOnItsOwnIsEnoughForTheDimensionCriterionToBeGreen()
    {
        // "至少取到一个等级"的边界另一侧:恰好一个样本不算少(`Count > 1` / `Count >= 2` 的过严写法必须红)
        foreach (ChanceDimObs one in GoodDim())
        {
            Green(CheckChanceDimension(new List<ChanceDimObs> { one }, "x"));
            Assert.Equal((0, 0), DimensionMismatches(new List<ChanceDimObs> { one }));
        }
    }

    [Fact]
    public void TheDimensionLineSaysHowManyLevelsWereSampledOnEachSideAndHowManyPlacesDisagree()
    {
        Assert.Equal("怪物载荷几率量纲:职业 2 S33:取样 7 个等级,边界两侧各 7 次,0 处不符", ChanceDimensionLine(2, "S33", GoodDim()));
        Assert.Equal("怪物载荷几率量纲:职业 5 S05:取样 7 个等级,边界两侧各 7 次,7 处不符", ChanceDimensionLine(5, "S05", Misread(0.01)));          // 6 + 1
        Assert.Equal("怪物载荷几率量纲:职业 5 S05:取样 7 个等级,边界两侧各 7 次,5 处不符", ChanceDimensionLine(5, "S05", Misread(1.0)));
        Assert.Equal("怪物载荷几率量纲:职业 2 S33:取样 0 个等级,边界两侧各 0 次,0 处不符", ChanceDimensionLine(2, "S33", new List<ChanceDimObs>()));
    }

    // ------------------------------------------------------------------ 量纲体检(MS-1-F2 R1 起计失败)

    [Fact]
    public void TheHealthCriterionIsGreenForSlotsInRangeAndRedOnEachSideOfEachBound()
    {
        Green(CheckHealth((3, true, true), "x"));
        RedWith(CheckHealth((0, true, true), "x"), "没有带槽的等级");
        RedWith(CheckHealth((2, false, true), "x"), "几率读数不在 (0, 100] 内");
        RedWith(CheckHealth((2, true, false), "x"), "持续读数不为正");
        Assert.Equal(3, CheckHealth((1, true, true), "x").Count);
    }

    [Fact]
    public void TheHealthReadingFeedsTheCriterionOnBothSidesOfTheChanceRangeAndOfTheDuration()
    {
        ActiveStatusEntry Slot(float chance, int duration) => ActiveStatusEntry.Create(ActiveStatusKind.Stun, chance, 1, duration);
        // (0, 100]:0 与负数红(几率读小到不是正数)、100 绿、100.5 红(超过 100:量纲读大了)
        Green(CheckHealth(Health(new[] { Slot(0.1f, 300), Slot(100f, 300) }), "x"));
        RedWith(CheckHealth(Health(new[] { Slot(0f, 300) }), "x"), "几率读数不在");
        RedWith(CheckHealth(Health(new[] { Slot(-1f, 300) }), "x"), "几率读数不在");
        RedWith(CheckHealth(Health(new[] { Slot(100.5f, 300) }), "x"), "几率读数不在");
        RedWith(CheckHealth(Health(new[] { Slot(1000f, 300) }), "x"), "几率读数不在");         // 必中的哨兵值也超过 100:体检只看折出来的普通几率
        // 持续:1 绿、0 与负数红
        Green(CheckHealth(Health(new[] { Slot(50f, 1) }), "x"));
        RedWith(CheckHealth(Health(new[] { Slot(50f, 0) }), "x"), "持续读数不为正");
        RedWith(CheckHealth(Health(new[] { Slot(50f, -1) }), "x"), "持续读数不为正");
        RedWith(CheckHealth(Health(Array.Empty<ActiveStatusEntry>()), "x"), "没有带槽的等级");
    }

    [Fact]
    public void AFoldThatReadsTheChanceColumnWithTheWrongScaleMakesTheLandingCriterionRed()
    {
        // 登记折叠的几率落点判据对着字面期望 4.0(合成列值 40 的千分数读法):按百分数原样进槽(40)、×0.01(0.4)、×0.2(8)都红
        var source = new PayloadSource(2, "S05", ActiveStatusKind.Freeze, FreezeColumns());
        foreach (float wrongPercent in new[] { 40f, 0.4f, 8f, 3.99f, 4.01f })
        {
            ActiveStatusEntry[] Drifted(IReadOnlyList<UnwiredColumn> columns, IReadOnlyList<int> values)
            {
                return MonsterStatusRules.Fold(columns, values).Select(e => ActiveStatusEntry.Create(e.Kind, wrongPercent, e.Level, e.Duration)).ToArray();
            }
            RedWith(CheckPayloadSource(source, "合成", Drifted), "几率没有落在几率字段上");
        }
        // 对的读法(4.0)绿;"差一位"的浮点误差(4.0000005)不红
        ActiveStatusEntry[] Exact(IReadOnlyList<UnwiredColumn> columns, IReadOnlyList<int> values)
        {
            return MonsterStatusRules.Fold(columns, values).Select(e => ActiveStatusEntry.Create(e.Kind, 4.0000005f, e.Level, e.Duration)).ToArray();
        }
        Green(CheckPayloadSource(source, "合成", Exact));
    }
}
