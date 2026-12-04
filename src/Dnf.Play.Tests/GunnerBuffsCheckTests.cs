using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4 的检查命令 <c>gunner-check buffs</c> 的纯逻辑(<see cref="GunnerBuffsCheck.CheckJob"/> 与 <see cref="GunnerBuffsCheck.Describe"/>):
/// 用合成技能目录(列数、静态位数、等级数都是手算出来的登记引用量,列值全是虚构数)对着默认登记表跑,钉住"什么情况下算通过、什么情况下算哪一类失败"
/// 以及终端输出只含匿名号、序号、个数与枚举词。技能号只取自登记表、只用来互相比较,不写死;不读真数据。
/// </summary>
public sealed class GunnerBuffsCheckTests
{
    /// <summary>一个合成技能的形状:列数、静态位个数、可见的等级行数、[maximum level]、是不是被动、施法时间、成长类型最高级、取格函数。</summary>
    private sealed record Spec(int Columns, int Statics, int Rows = 3, int MaxLevel = 3, bool Passive = false, int[] CastTime = null, int[] Growtype = null,
        Func<int, int, int> Cell = null);

    private static readonly int[] Cast = { 100, 300 };

    /// <summary>每个匿名号登记引用量的手算结果(与默认登记表一致):限时增益只用列,弹药制增益还引用阶段 1 的时长位(S04 另引用到静态位 3)。</summary>
    private static Dictionary<string, Spec> DefaultSpecs()
    {
        return new Dictionary<string, Spec>
        {
            ["S21"] = new Spec(7, 0),
            ["S22"] = new Spec(2, 0),
            ["S23"] = new Spec(5, 0),
            ["S24"] = new Spec(2, 0),
            ["S25"] = new Spec(3, 0),
            ["S04"] = new Spec(3, 4, CastTime: Cast),
            ["S05"] = new Spec(6, 1, CastTime: Cast),
            ["S06"] = new Spec(3, 1, CastTime: Cast),
            ["S10"] = new Spec(3, 1, CastTime: Cast),
            ["Pa"] = new Spec(2, 0, Passive: true),
        };
    }

    private static BuffRecipe BuffOf(int job, string label)
    {
        return SkillRecipes.Default.AllJobBuffs.Single(e => e.Job == job && e.Recipe.Label == label).Recipe;
    }

    private static ThrowRecipe ThrowOf(int job, string label)
    {
        return SkillRecipes.Default.AllJobThrows.Single(e => e.Job == job && e.Recipe.Label == label).Recipe;
    }

    private static int IdOf(int job, string label)
    {
        if (label == "Pa")
        {
            return ThrowOf(job, "S04").Holding!.PassiveSkillId;
        }
        return label.StartsWith("S2") ? BuffOf(job, label).SkillId : ThrowOf(job, label).SkillId;
    }

    private static SkillDef Build(int id, Spec spec)
    {
        var lines = new List<ScriptLine>
        {
            new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, spec.Passive ? "[passive]" : "[active]") }),
            GunnerBuffKit.Line("[maximum level]", spec.MaxLevel),
        };
        if (spec.CastTime != null)
        {
            lines.Add(GunnerBuffKit.Line("[casting time]", spec.CastTime));
        }
        if (spec.Growtype != null)
        {
            lines.Add(GunnerBuffKit.Line("[growtype maximum level]", spec.Growtype));
        }
        if (spec.Statics > 0)
        {
            lines.Add(GunnerBuffKit.Line("[static data]", Enumerable.Repeat(1, spec.Statics).ToArray()));
        }
        Func<int, int, int> cell = spec.Cell ?? ((level, column) => 100 * level + column + 1);
        var flat = new List<int> { spec.Columns };
        for (int level = 1; level <= spec.Rows; level++)
        {
            for (int column = 0; column < spec.Columns; column++)
            {
                flat.Add(cell(level, column));
            }
        }
        lines.Add(GunnerBuffKit.Line("[level info]", flat.ToArray()));
        return new SkillDef(id, "skill/test/m4check_" + id + ".skl", lines.ToArray());
    }

    private static readonly Func<string, GunnerBuffsCheck.MotionFacts?> AllMotionsFine = _ => new GunnerBuffsCheck.MotionFacts(3, false);

    private static GunnerBuffsCheck.JobReport Check(int job, Dictionary<string, Spec> specs = null, Func<string, GunnerBuffsCheck.MotionFacts?> motion = null,
        IReadOnlyList<JobBuffEntry> buffs = null, IReadOnlyList<JobThrowEntry> throws = null)
    {
        Dictionary<string, Spec> use = specs ?? DefaultSpecs();
        var catalog = new SkillCatalog(job, use.Select(kv => Build(IdOf(job, kv.Key), kv.Value)));
        return GunnerBuffsCheck.CheckJob(job, buffs ?? SkillRecipes.Default.AllJobBuffs, throws ?? SkillRecipes.Default.AllJobThrows, catalog, motion ?? AllMotionsFine);
    }

    private static Dictionary<string, Spec> With(string label, Func<Spec, Spec> change)
    {
        Dictionary<string, Spec> specs = DefaultSpecs();
        specs[label] = change(specs[label]);
        return specs;
    }

    private static void AssertOnlyFailure(GunnerBuffsCheck.JobReport report, string label, string fragment)
    {
        string failure = Assert.Single(report.Failures);
        Assert.Contains(label, failure);
        Assert.Contains(fragment, failure);
    }

    // ------------------------------------------------------------------ 通过的情形与计数

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AConsistentCatalogPassesAndTheCountsAreTheHandComputedOnes(int job)
    {
        GunnerBuffsCheck.JobReport report = Check(job);
        Assert.Empty(report.Failures);
        Assert.Equal((5, 4, 1, 1), (report.TimedRegistered, report.AmmoRegistered, report.PassivesGood, report.PassivesWanted));
        Assert.Equal((5 * 3, 4 * 3), (report.DurationLevels, report.AmmoLevels));       // 五条 × 三个等级、四条 × 三个等级
        Assert.Equal(16, report.Unwired.Count);
        Assert.Equal(13, report.Consumed);
    }

    [Fact]
    public void OnlyTheLearnableLevelsAreCheckedWhenTheGrowtypeTableLimitsThem()
    {
        Dictionary<string, Spec> specs = DefaultSpecs();
        foreach (string label in specs.Keys.ToArray())
        {
            specs[label] = specs[label] with { Growtype = new[] { 0, 2, 1 } };           // 可学最高 2 级,[maximum level] 是 3
        }
        specs["S22"] = specs["S22"] with { Cell = (level, column) => level == 3 && column == 0 ? 0 : 100 * level + column + 1 };   // 只有第 3 级时长为 0:不可学,不算
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, specs);
        Assert.Empty(report.Failures);
        Assert.Equal((5 * 2, 4 * 2), (report.DurationLevels, report.AmmoLevels));
    }

    [Theory]
    [InlineData(new[] { 0, 2, 3 }, 5, 3)]
    [InlineData(new[] { 9 }, 4, 4)]
    [InlineData(new int[0], 6, 6)]
    [InlineData(new[] { 0, 0 }, 6, 0)]
    public void LearnableLevelsAreTheBestGrowtypeLimitCappedByTheMaximumLevel(int[] growtype, int maxLevel, int expected)
    {
        Assert.Equal(expected, GunnerBuffsCheck.LearnableLevels(Build(1, new Spec(1, 0, MaxLevel: maxLevel, Growtype: growtype))));
    }

    // ------------------------------------------------------------------ 登记引用量与分类(手算)

    [Theory]
    [InlineData("S21", 6, -1)]
    [InlineData("S22", 1, -1)]
    [InlineData("S23", 4, -1)]
    [InlineData("S24", 1, -1)]
    [InlineData("S25", 2, -1)]
    public void TheTimedBuffsReferenceTheHandComputedColumns(string label, int maxColumn, int maxStatic)
    {
        Assert.Equal((maxColumn, maxStatic), GunnerBuffsCheck.Footprint(BuffOf(JobCombatProfile.GunnerJob, label)));
    }

    [Theory]
    [InlineData("S04", 2, 3)]
    [InlineData("S05", 5, 0)]
    [InlineData("S06", 2, 0)]
    [InlineData("S10", 2, 0)]
    public void TheAmmoBuffsReferenceTheHandComputedColumnsAndStaticSlots(string label, int maxColumn, int maxStatic)
    {
        Assert.Equal((maxColumn, maxStatic), GunnerBuffsCheck.Footprint(ThrowOf(JobCombatProfile.GunnerJob, label)));
    }

    [Theory]
    [InlineData("S21", 2, 5)]
    [InlineData("S22", 0, 1)]
    [InlineData("S23", 0, 4)]
    [InlineData("S24", 1, 0)]
    [InlineData("S25", 2, 1)]
    public void TheTimedBuffsSplitIntoConsumedAndUnwiredItems(string label, int consumed, int unwired)
    {
        var items = new List<GunnerBuffsCheck.DataItem>();
        int count = 0;
        GunnerBuffsCheck.Classify(BuffOf(JobCombatProfile.GunnerJob, label), items, ref count);
        Assert.Equal((consumed, unwired), (count, items.Count));
        Assert.All(items, i => Assert.Equal(label, i.Label));
        Assert.All(items, i => Assert.NotEqual(UnwiredCategory.None, i.Category));
    }

    [Theory]
    [InlineData("S04", 2)]
    [InlineData("S05", 3)]
    [InlineData("S06", 0)]
    [InlineData("S10", 0)]
    public void TheAmmoBuffsCountTheirTwoPercentColumnsAsConsumedAndListTheRest(string label, int unwired)
    {
        var items = new List<GunnerBuffsCheck.DataItem>();
        int count = 0;
        GunnerBuffsCheck.Classify(ThrowOf(JobCombatProfile.GunnerJob, label), items, ref count);
        Assert.Equal((2, unwired), (count, items.Count));
    }

    [Fact]
    public void TheUnwiredListIsTheRegisteredPlaceholdersInRegistrationOrderWithLabelColumnAndCategoryWord()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.FemaleGunnerJob);
        var expected = new (string Label, bool IsStatic, int Index, UnwiredCategory Category)[]
        {
            ("S21", false, 2, UnwiredCategory.ShotCap), ("S21", false, 3, UnwiredCategory.ShotCap), ("S21", false, 4, UnwiredCategory.ShotCap),
            ("S21", false, 5, UnwiredCategory.ShotCap), ("S21", false, 6, UnwiredCategory.ShotCap),
            ("S22", false, 1, UnwiredCategory.FloatPower),
            ("S23", false, 1, UnwiredCategory.RobotMaxHp), ("S23", false, 2, UnwiredCategory.RobotStrength),
            ("S23", false, 3, UnwiredCategory.RobotIntelligence), ("S23", false, 4, UnwiredCategory.RobotMoveSpeed),
            ("S25", false, 1, UnwiredCategory.HitRate),
            ("S04", true, 2, UnwiredCategory.ExplosionCap), ("S04", true, 3, UnwiredCategory.SecondExplosionRate),
            ("S05", false, 1, UnwiredCategory.FreezeLevel), ("S05", false, 2, UnwiredCategory.FreezeChance), ("S05", false, 4, UnwiredCategory.FreezeDuration),
        };
        Assert.Equal(expected, report.Unwired.Select(i => (i.Label, i.IsStatic, i.Index, i.Category)).ToArray());
    }

    // ------------------------------------------------------------------ 终端输出

    [Fact]
    public void ThePassingOutputIsTheCountsLineSummaryAndTheUnwiredListAndNothingElse()
    {
        string[] lines = GunnerBuffsCheck.Describe(Check(JobCombatProfile.GunnerJob)).ToArray();
        Assert.Equal(20, lines.Length);
        Assert.Equal("  登记:限时增益 5/5 条(0x11)、弹药制增益 4/4 条(0x0d);被动 1/1 条读得到且列数对", lines[0]);
        Assert.Equal("  逐级核对:限时增益时长列 15 个等级、弹药制增益弹药数列 12 个等级", lines[1]);
        Assert.Equal("  已落表、未接线(没有消费者)16 项:列 14 项、静态位 2 项", lines[2]);
        Assert.Equal("  有消费者(纯函数已写)、射击链还没有调用 13 项", lines[19]);
        foreach (string line in lines.Skip(3).Take(16))
        {
            Assert.Matches(new Regex("^    S[0-9]{2} (列|静态位) [0-9]+ [A-Za-z]+$"), line);       // 只有匿名号、种类、序号与枚举词
        }
    }

    [Fact]
    public void AnItemIsDescribedByLabelKindIndexAndCategoryWordOnly()
    {
        Assert.Equal("S21 列 2 ShotCap", new GunnerBuffsCheck.DataItem("S21", false, 2, UnwiredCategory.ShotCap).Describe());
        Assert.Equal("S04 静态位 3 SecondExplosionRate", new GunnerBuffsCheck.DataItem("S04", true, 3, UnwiredCategory.SecondExplosionRate).Describe());
    }

    // ------------------------------------------------------------------ 数据形状的失败

    [Fact]
    public void ASkillMissingFromTheCatalogFailsOnlyThatLabel()
    {
        Dictionary<string, Spec> specs = DefaultSpecs();
        specs.Remove("S22");
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, specs), "S22", "技能脚本读不到");
    }

    [Fact]
    public void ATimedBuffWhoseScriptIsPassiveIsNotAnActiveSkill()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S25", s => s with { Passive = true })), "S25", "不是主动技能");
    }

    [Fact]
    public void ALevelTableWithOneColumnTooManyMeansTheRegistrationMayHaveMissedAColumn()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S21", s => s with { Columns = 8 })), "S21", "数据的列数比登记引用的多");
    }

    [Fact]
    public void ALevelTableWithOneColumnTooFewMeansAReferencedColumnIsOutOfRange()
    {
        AssertOnlyFailure(Check(JobCombatProfile.FemaleGunnerJob, With("S24", s => s with { Columns = 1 })), "S24", "列号越界");
    }

    [Fact]
    public void AnAmmoBuffWithOneColumnTooManyOrTooFewFailsTheSameWay()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S05", s => s with { Columns = 7 })), "S05", "数据的列数比登记引用的多");
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S10", s => s with { Columns = 2 })), "S10", "列号越界");
    }

    [Fact]
    public void FewerLevelRowsThanTheMaximumLevelFailsTheShapeCheck()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S22", s => s with { Rows = 2 })), "S22", "行数不到最高级");
    }

    [Fact]
    public void AStaticDataTableShorterThanTheReferencedSlotFails()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S04", s => s with { Statics = 3 })), "S04", "[static data] 不够长");
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S06", s => s with { Statics = 0 })), "S06", "[static data] 不够长");     // 阶段 1 的时长位也是引用
    }

    [Fact]
    public void ASkillWithNoLearnableLevelFailsBothTheLevelCountAndThePositiveValueChecks()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("S24", s => s with { Growtype = new[] { 0, 0 } }));
        Assert.Equal(2, report.Failures.Count);
        Assert.Contains(report.Failures, f => f.Contains("S24") && f.Contains("没有可学等级"));
        Assert.Contains(report.Failures, f => f.Contains("S24") && f.Contains("时长列"));
    }

    // ------------------------------------------------------------------ 列值的失败

    [Fact]
    public void ATimedBuffWithAZeroDurationAtAnyLearnableLevelFails()
    {
        foreach (int badLevel in new[] { 1, 2, 3 })
        {
            Func<int, int, int> cell = (level, column) => level == badLevel && column == 0 ? 0 : 100 * level + column + 1;
            GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("S23", s => s with { Cell = cell }));
            AssertOnlyFailure(report, "S23", "时长列在某个可学等级上不是正数");
            Assert.Equal(15, report.DurationLevels);                                      // 照样把五条的 15 个等级都数完
        }
    }

    [Fact]
    public void ANegativeDurationFailsToo()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S21", s => s with { Cell = (level, column) => column == 0 ? -5 : 1 })), "S21", "时长列");
    }

    [Fact]
    public void AnAmmoBuffWithAZeroAmmoCountAtAnyLearnableLevelFails()
    {
        foreach (int badLevel in new[] { 1, 2, 3 })
        {
            Func<int, int, int> cell = (level, column) => level == badLevel && column == 0 ? 0 : 100 * level + column + 1;
            AssertOnlyFailure(Check(JobCombatProfile.FemaleGunnerJob, With("S06", s => s with { Cell = cell })), "S06", "弹药数列在某个可学等级上不是正数");
        }
    }

    [Fact]
    public void ANegativePercentColumnAOrBFailsButZeroIsFine()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S10", s => s with { Cell = (level, column) => column == 1 && level == 1 ? -1 : 5 })), "S10", "列 A 或列 B");
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S04", s => s with { Cell = (level, column) => column == 2 && level == 3 ? -1 : 5 })), "S04", "列 A 或列 B");
        Assert.Empty(Check(JobCombatProfile.GunnerJob, With("S10", s => s with { Cell = (level, column) => column == 0 ? 7 : 0 })).Failures);
    }

    [Fact]
    public void AnAmmoBuffWithoutACastingTimeFailsBecausePhaseZeroHasNoSource()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S05", s => s with { CastTime = null })), "S05", "没有施法时间数据");
    }

    // ------------------------------------------------------------------ 被动的失败

    [Fact]
    public void AMissingPassiveIsReportedOnceAndNotCountedAsGood()
    {
        Dictionary<string, Spec> specs = DefaultSpecs();
        specs.Remove("Pa");
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, specs);
        AssertOnlyFailure(report, "被动", "技能脚本读不到或不是被动技能");
        Assert.Equal((0, 1), (report.PassivesGood, report.PassivesWanted));
    }

    [Fact]
    public void APassiveScriptThatIsActiveIsRejected()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Passive = false })), "被动", "不是被动技能");
    }

    [Fact]
    public void ThePassiveColumnCountMustEqualTheHighestReferencedColumnPlusOne()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Columns = 1 })), "被动", "列号越界");           // 有一条引用了第 1 列
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Columns = 3 })), "被动", "数据的列数比登记引用的多");
    }

    [Fact]
    public void ANegativePassiveValueInAReferencedColumnFails()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Cell = (level, column) => column == 1 && level == 2 ? -1 : 3 }));
        AssertOnlyFailure(report, "被动", "被引用的列在某个可学等级上是负数");
        Assert.Equal(0, report.PassivesGood);
    }

    // ------------------------------------------------------------------ 动画的失败

    [Fact]
    public void ATimedBuffNeedsABuffMotionWithFramesAndNoAttackBox()
    {
        foreach (GunnerBuffsCheck.MotionFacts? bad in new GunnerBuffsCheck.MotionFacts?[] { null, new GunnerBuffsCheck.MotionFacts(0, false), new GunnerBuffsCheck.MotionFacts(4, true) })
        {
            GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, motion: tag => tag == GunnerBuffsCheck.BuffMotionTag ? bad : new GunnerBuffsCheck.MotionFacts(3, false));
            Assert.Equal(5, report.Failures.Count);                                       // 五条限时增益各报一次
            Assert.All(report.Failures, f => Assert.Contains(GunnerBuffsCheck.BuffMotionTag, f));
        }
    }

    [Fact]
    public void AnAmmoBuffNeedsBothThrowMotionsWithFramesButAttackBoxesAreNotRequiredToBeAbsent()
    {
        GunnerBuffsCheck.JobReport first = Check(JobCombatProfile.GunnerJob, motion: tag => tag == "[throw motion 1-1]" ? null : new GunnerBuffsCheck.MotionFacts(3, false));
        Assert.Equal(4, first.Failures.Count);
        Assert.All(first.Failures, f => Assert.Contains("[throw motion 1-1]", f));

        GunnerBuffsCheck.JobReport second = Check(JobCombatProfile.GunnerJob, motion: tag => tag == "[throw motion 1-2]" ? new GunnerBuffsCheck.MotionFacts(0, false) : new GunnerBuffsCheck.MotionFacts(3, false));
        Assert.Equal(4, second.Failures.Count);
        Assert.All(second.Failures, f => Assert.Contains("[throw motion 1-2]", f));

        Assert.Empty(Check(JobCombatProfile.GunnerJob, motion: tag => tag.StartsWith("[throw") ? new GunnerBuffsCheck.MotionFacts(2, true) : new GunnerBuffsCheck.MotionFacts(3, false)).Failures);
    }

    // ------------------------------------------------------------------ 登记的失败

    [Fact]
    public void AMissingRegistrationFailsAndItsDataChecksAreSkipped()
    {
        int job = JobCombatProfile.GunnerJob;
        List<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs.Where(e => !(e.Job == job && e.Recipe.Label == "S24")).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, buffs: buffs);
        AssertOnlyFailure(report, "S24", "应恰有一条(实际 0 条)");
        Assert.Equal(4, report.TimedRegistered);

        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Where(e => !(e.Job == job && e.Recipe.Label == "S06")).ToList();
        GunnerBuffsCheck.JobReport ammo = Check(job, throws: throws);
        AssertOnlyFailure(ammo, "S06", "应恰有一条(实际 0 条)");
        Assert.Equal(3, ammo.AmmoRegistered);
    }

    [Fact]
    public void ADuplicateRegistrationFails()
    {
        int job = JobCombatProfile.FemaleGunnerJob;
        List<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs.Concat(SkillRecipes.Default.AllJobBuffs.Where(e => e.Job == job && e.Recipe.Label == "S21")).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, buffs: buffs);
        AssertOnlyFailure(report, "S21", "应恰有一条(实际 2 条)");
        Assert.Equal(4, report.TimedRegistered);
    }

    [Fact]
    public void EntriesOfTheOtherJobDoNotCountForThisJob()
    {
        int job = JobCombatProfile.GunnerJob;
        List<JobBuffEntry> otherOnly = SkillRecipes.Default.AllJobBuffs.Where(e => e.Job != job).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, buffs: otherOnly);
        Assert.Equal(5, report.Failures.Count);
        Assert.All(report.Failures, f => Assert.Contains("应恰有一条(实际 0 条)", f));
        Assert.Equal(0, report.TimedRegistered);
    }

    [Fact]
    public void ASkillNumberRegisteredInBothStateFamiliesFails()
    {
        int job = JobCombatProfile.GunnerJob;
        // 把 S04 的配方换成用 S21 的技能号建的(号仍标 S04):同一个号既在 0x11 又在 0x0d
        ThrowRecipe clash = SkillRecipes.GunnerHoldingS04(BuffOf(job, "S21").SkillId, ThrowOf(job, "S04").Holding!.PassiveSkillId);
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Where(e => !(e.Job == job && e.Recipe.Label == "S04")).Append(new JobThrowEntry(job, clash)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: throws);
        Assert.Contains(report.Failures, f => f.Contains("S21") && f.Contains("同一技能号还登记在 0x0d 里"));
        Assert.Contains(report.Failures, f => f.Contains("S04") && f.Contains("同一技能号还登记在 0x11 里"));
    }

    [Fact]
    public void AnUnconsumedItemWithoutACategoryWordFails()
    {
        int job = JobCombatProfile.GunnerJob;
        BuffRecipe bare = BuffOf(job, "S23").WithExtraStats(new BuffStatEntry(BuffStatIds.InternalRobotStrength, -1, 2, 1.0, BuffValueMode.Sum, BuffCondition.None));
        List<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs.Where(e => !(e.Job == job && e.Recipe.Label == "S23")).Append(new JobBuffEntry(job, bare)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, buffs: buffs);
        Assert.Contains(report.Failures, f => f.Contains("S23") && f.Contains("没有写类别词"));
    }

    [Fact]
    public void TheJobsOfTheTwoGunnerClassesAreCheckedIndependently()
    {
        // 只给枪手造目录:女枪手的技能目录是空的,九条加被动全部读不到,而枪手那份不受影响
        var gunnerOnly = new SkillCatalog(JobCombatProfile.GunnerJob, DefaultSpecs().Select(kv => Build(IdOf(JobCombatProfile.GunnerJob, kv.Key), kv.Value)));
        GunnerBuffsCheck.JobReport good = GunnerBuffsCheck.CheckJob(JobCombatProfile.GunnerJob, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows, gunnerOnly, AllMotionsFine);
        Assert.Empty(good.Failures);
        GunnerBuffsCheck.JobReport empty = GunnerBuffsCheck.CheckJob(JobCombatProfile.FemaleGunnerJob, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows,
            new SkillCatalog(JobCombatProfile.FemaleGunnerJob, Array.Empty<SkillDef>()), AllMotionsFine);
        Assert.Equal(5 + 4 + 1, empty.Failures.Count(f => f.Contains("技能脚本读不到")));
    }
}
