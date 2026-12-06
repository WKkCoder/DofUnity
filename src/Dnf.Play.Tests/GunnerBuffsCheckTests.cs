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
    /// <summary>
    /// 一个合成技能的形状:列数、静态位个数、可见的等级行数、[maximum level]、是不是被动、施法时间、成长类型最高级、取格函数、末尾多出的零散值个数、静态位的取值;
    /// <paramref name="Duel"/> 为真时另带一份"对战表"([pvp] 段,形状同普通表,每个值都是负数)。
    /// </summary>
    private sealed record Spec(int Columns, int Statics, int Rows = 3, int MaxLevel = 3, bool Passive = false, int[] CastTime = null, int[] Growtype = null,
        Func<int, int, int> Cell = null, int Stray = 0, int StaticValue = 1, bool Duel = false);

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
            lines.Add(GunnerBuffKit.Line("[static data]", Enumerable.Repeat(spec.StaticValue, spec.Statics).ToArray()));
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
        for (int i = 0; i < spec.Stray; i++)
        {
            flat.Add(1);                                                                // 末尾多出的零散值:整数个数不再是列数的整倍数
        }
        lines.Add(GunnerBuffKit.Line("[level info]", flat.ToArray()));
        if (spec.Duel)
        {
            // 对战表:静态位与数据行的形状都同普通表,但每个值都是负数;核对只该读普通表,误读对战表时"正数""非负"的判断都会失败
            lines.Add(new ScriptLine("[pvp]", Array.Empty<ScriptValue>()));
            if (spec.Statics > 0)
            {
                lines.Add(GunnerBuffKit.Line("[static data]", Enumerable.Repeat(-7, spec.Statics).ToArray()));
            }
            lines.Add(GunnerBuffKit.Line("[level info]", new[] { spec.Columns }.Concat(Enumerable.Repeat(-7, spec.Rows * spec.Columns)).ToArray()));
            lines.Add(new ScriptLine("[/pvp]", Array.Empty<ScriptValue>()));
        }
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
        Assert.Equal(job, report.Job);                                                   // 报告记得自己是哪个职业的
        Assert.Equal((5, 4, 1, 1), (report.TimedRegistered, report.AmmoRegistered, report.PassivesGood, report.PassivesWanted));
        Assert.Equal((5 * 3, 4 * 3), (report.DurationLevels, report.AmmoLevels));       // 五条 × 三个等级、四条 × 三个等级
        Assert.Equal(8, report.Unwired.Count);                                           // M4X:S21 的五个发数上限列有了消费者,从未接线清单挪进有消费者的项数;MS-1:S05 的冰冻三列也挪走(11 → 8)
        Assert.Equal(21, report.Consumed);                                               // 18 + S05 的冰冻几率、等级、持续三列(MS-1)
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
    [InlineData(new[] { 2 }, 5, 2)]                       // 只有一项、比 [maximum level] 小:取那一项(不是只有两项以上才认成长类型表)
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
    [InlineData("S21", 7, 0)]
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
    [InlineData("S04", 2, 2)]
    [InlineData("S05", 5, 0)]            // MS-1:两个百分点列 + 冰冻几率、等级、持续三列都有消费者(此前是 2 项有消费者、3 项未接线)
    [InlineData("S06", 2, 0)]
    [InlineData("S10", 2, 0)]
    public void TheAmmoBuffsCountTheirTwoPercentColumnsAndTheWiredFreezeColumnsAsConsumedAndListTheRest(string label, int consumed, int unwired)
    {
        var items = new List<GunnerBuffsCheck.DataItem>();
        int count = 0;
        GunnerBuffsCheck.Classify(ThrowOf(JobCombatProfile.GunnerJob, label), items, ref count);
        Assert.Equal((consumed, unwired), (count, items.Count));
    }

    [Fact]
    public void TheUnwiredListIsTheRegisteredPlaceholdersInRegistrationOrderWithLabelColumnAndCategoryWord()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.FemaleGunnerJob);
        var expected = new (string Label, bool IsStatic, int Index, UnwiredCategory Category)[]
        {
            ("S22", false, 1, UnwiredCategory.FloatPower),
            ("S23", false, 1, UnwiredCategory.RobotMaxHp), ("S23", false, 2, UnwiredCategory.RobotStrength),
            ("S23", false, 3, UnwiredCategory.RobotIntelligence), ("S23", false, 4, UnwiredCategory.RobotMoveSpeed),
            ("S25", false, 1, UnwiredCategory.HitRate),
            ("S04", true, 2, UnwiredCategory.ExplosionCap), ("S04", true, 3, UnwiredCategory.SecondExplosionRate),
        };                                                                               // MS-1:S05 的冰冻三列(列 1、2、4)有了消费者,不在清单里
        Assert.Equal(expected, report.Unwired.Select(i => (i.Label, i.IsStatic, i.Index, i.Category)).ToArray());
    }

    // ------------------------------------------------------------------ 终端输出

    [Fact]
    public void ThePassingOutputIsTheCountsLineSummaryAndTheUnwiredListAndNothingElse()
    {
        string[] lines = GunnerBuffsCheck.Describe(Check(JobCombatProfile.GunnerJob)).ToArray();
        Assert.Equal(12, lines.Length);                                                  // MS-1:未接线清单少三行(15 → 12)
        Assert.Equal("  登记:限时增益 5/5 条(0x11)、弹药制增益 4/4 条(0x0d);被动 1/1 条读得到且列数对", lines[0]);
        Assert.Equal("  逐级核对:限时增益时长列 15 个等级、弹药制增益弹药数列 12 个等级", lines[1]);
        Assert.Equal("  已落表、未接线(没有消费者)8 项:列 6 项、静态位 2 项", lines[2]);
        Assert.Equal("  有消费者(纯函数已写)、射击链已调用(命中结算与空中开枪方案) 21 项", lines[11]);
        foreach (string line in lines.Skip(3).Take(8))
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
        string failure = Assert.Single(report.Failures, f => f.Contains("没有写类别词"));   // 类别词这一项只算 S23 自己:后面的 S24、S25 不受它连累
        Assert.Contains("S23", failure);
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

    // ------------------------------------------------------------------ 第三棒变异阶段补的:登记数、数据形状、可学等级、被动共用、动作帧数与核对项计数的规则

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S04")]
    [InlineData(JobCombatProfile.GunnerJob, "S06")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S05")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S10")]
    public void ADuplicateAmmoRegistrationFailsLikeADuplicateTimedOneAndIsNotCounted(int job, string label)
    {
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Concat(SkillRecipes.Default.AllJobThrows.Where(e => e.Job == job && e.Recipe.Label == label)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: throws);
        // 重复的那一条不计入、也不再往下核对,所以被动引用的最大列号可能跟着变小而多出别的失败(丢掉的恰是引用被动较高列号的那条时);这里只钉"重复恰报一次、且不计数"
        Assert.Single(report.Failures, f => f.Contains(label) && f.Contains("应恰有一条(实际 2 条)"));
        Assert.Equal(3, report.AmmoRegistered);
    }

    [Fact]
    public void ARegistrationOfAnotherJobUnderTheSameSkillNumberIsNotAClashInEitherDirection()
    {
        int job = JobCombatProfile.GunnerJob;
        const int someOtherJob = 9;
        // 别的职业在 0x0d 里登记了与本职业 S21 同号的一条,在 0x11 里登记了与本职业 S04 同号的一条:都不算本职业的撞号,也不进本职业的计数
        ThrowRecipe elsewhereInAmmo = SkillRecipes.GunnerHoldingS04(BuffOf(job, "S21").SkillId, ThrowOf(job, "S04").Holding!.PassiveSkillId);
        BuffRecipe elsewhereInTimed = SkillRecipes.GunnerBuffS21(ThrowOf(job, "S04").SkillId);
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Append(new JobThrowEntry(someOtherJob, elsewhereInAmmo)).ToList();
        List<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs.Append(new JobBuffEntry(someOtherJob, elsewhereInTimed)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, buffs: buffs, throws: throws);
        Assert.Empty(report.Failures);
        Assert.Equal((5, 4), (report.TimedRegistered, report.AmmoRegistered));
    }

    [Fact]
    public void ASkillThatIsNotActiveIsReportedOnceAndItsDataAreNotCheckedAnyFurther()
    {
        // 脚本是被动技能、列数与等级行数也对不上:只报"不是主动技能"这一条,不再数列数、等级与时长(也不把它的等级数计进去)
        GunnerBuffsCheck.JobReport timed = Check(JobCombatProfile.GunnerJob, With("S25", s => s with { Passive = true, Columns = 9, Rows = 1 }));
        AssertOnlyFailure(timed, "S25", "不是主动技能");
        Assert.Equal(4 * 3, timed.DurationLevels);
        GunnerBuffsCheck.JobReport ammo = Check(JobCombatProfile.FemaleGunnerJob, With("S05", s => s with { Passive = true, Columns = 9, Rows = 1 }));
        AssertOnlyFailure(ammo, "S05", "不是主动技能");
        Assert.Equal(3 * 3, ammo.AmmoLevels);
    }

    [Fact]
    public void AnAmmoBuffWhoseScriptIsPassiveIsNotAnActiveSkillEither()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S06", s => s with { Passive = true })), "S06", "不是主动技能");
        AssertOnlyFailure(Check(JobCombatProfile.FemaleGunnerJob, With("S04", s => s with { Passive = true })), "S04", "不是主动技能");
    }

    [Theory]
    [InlineData("S22", 1)]
    [InlineData("S25", 2)]
    [InlineData("S06", 1)]
    [InlineData("S05", 4)]
    public void ALevelTableWhoseValueCountIsNotAWholeNumberOfRowsFailsTheShapeCheckEvenWithEnoughRows(string label, int stray)
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With(label, s => s with { Stray = stray }));
        AssertOnlyFailure(report, label, "结构不自洽或行数不到最高级");
    }

    [Theory]
    [InlineData("S23")]
    [InlineData("S10")]
    public void AMaximumLevelOfZeroFailsTheShapeCheckAndTheLearnableLevelsAndTheValueChecksToo(string label)
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.FemaleGunnerJob, With(label, s => s with { MaxLevel = 0 }));
        Assert.Equal(3, report.Failures.Count);
        Assert.Contains(report.Failures, f => f.Contains(label) && f.Contains("结构不自洽或行数不到最高级"));
        Assert.Contains(report.Failures, f => f.Contains(label) && f.Contains("没有可学等级"));
        Assert.Contains(report.Failures, f => f.Contains(label) && (f.Contains("时长列") || f.Contains("弹药数列")));
    }

    [Fact]
    public void AnAmmoBuffWithNoLearnableLevelFailsBothTheLevelCountAndTheAmmoCountChecks()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("S10", s => s with { Growtype = new[] { 0, 0 } }));
        Assert.Equal(2, report.Failures.Count);
        Assert.Contains(report.Failures, f => f.Contains("S10") && f.Contains("没有可学等级"));
        Assert.Contains(report.Failures, f => f.Contains("S10") && f.Contains("弹药数列"));
        Assert.Equal(3 * 3, report.AmmoLevels);                                        // 另三条各 3 级,这一条一级也没数
    }

    [Fact]
    public void APassiveWithNoLearnableLevelFailsBothTheLevelCountAndTheNonNegativeChecks()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Growtype = new[] { 0, 0 } }));
        Assert.Equal(2, report.Failures.Count);
        Assert.Contains(report.Failures, f => f.Contains("被动") && f.Contains("没有可学等级"));
        Assert.Contains(report.Failures, f => f.Contains("被动") && f.Contains("被引用的列"));
        Assert.Equal((0, 1), (report.PassivesGood, report.PassivesWanted));
    }

    [Fact]
    public void AnActiveScriptInThePassiveSlotIsReportedOnceAndItsShapeIsNotCheckedFurther()
    {
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Passive = false, Columns = 1 }));
        AssertOnlyFailure(report, "被动", "不是被动技能");
        Assert.Equal((0, 1), (report.PassivesGood, report.PassivesWanted));
    }

    [Fact]
    public void ANegativePassiveValueAnywhereInTheReferencedColumnsAndLearnableLevelsFailsAndZeroIsFine()
    {
        foreach ((int badLevel, int badColumn) in new[] { (1, 0), (1, 1), (3, 0), (3, 1) })
        {
            Func<int, int, int> cell = (level, column) => level == badLevel && column == badColumn ? -1 : 3;
            AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Cell = cell })), "被动", "被引用的列在某个可学等级上是负数");
        }
        GunnerBuffsCheck.JobReport zero = Check(JobCombatProfile.GunnerJob, With("Pa", s => s with { Cell = (level, column) => 0 }));
        Assert.Empty(zero.Failures);
        Assert.Equal(1, zero.PassivesGood);
    }

    [Fact]
    public void TwoDifferentPassivesAmongTheAmmoBuffsFailTheSharedPassiveCheck()
    {
        int job = JobCombatProfile.GunnerJob;
        int passiveId = ThrowOf(job, "S04").Holding!.PassiveSkillId;
        ThrowRecipe other = SkillRecipes.GunnerHoldingS06(ThrowOf(job, "S06").SkillId, passiveId + 1);
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Where(e => !(e.Job == job && e.Recipe.Label == "S06")).Append(new JobThrowEntry(job, other)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: throws);
        Assert.Contains(report.Failures, f => f.Contains("应共用同一条被动(实际 2 条)"));
        Assert.Equal(2, report.PassivesWanted);
    }

    [Fact]
    public void WithNoAmmoBuffRegisteredThereIsNoPassiveToShareAndNothingToComplainAboutOnThatScore()
    {
        int job = JobCombatProfile.FemaleGunnerJob;
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Where(e => e.Job != job).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: throws);
        Assert.Equal(4, report.Failures.Count);                                       // 只有四条弹药制增益各一条"应恰有一条(实际 0 条)"
        Assert.All(report.Failures, f => Assert.Contains("应恰有一条(实际 0 条)", f));
        Assert.Equal((0, 0, 0), (report.AmmoRegistered, report.PassivesWanted, report.PassivesGood));
    }

    [Fact]
    public void ATimedBuffNeedsABuffMotionWithAtLeastOneFrame()
    {
        Assert.Empty(Check(JobCombatProfile.GunnerJob, motion: _ => new GunnerBuffsCheck.MotionFacts(1, false)).Failures);
    }

    [Fact]
    public void AnAmmoBuffsChargePoseWithNoFrameFailsAndOneWithASingleFramePasses()
    {
        GunnerBuffsCheck.JobReport empty = Check(JobCombatProfile.GunnerJob,
            motion: tag => tag == "[throw motion 1-1]" ? new GunnerBuffsCheck.MotionFacts(0, false) : new GunnerBuffsCheck.MotionFacts(3, false));
        Assert.Equal(4, empty.Failures.Count);
        Assert.All(empty.Failures, f => Assert.Contains("[throw motion 1-1]", f));
        Assert.Empty(Check(JobCombatProfile.GunnerJob, motion: tag => tag.StartsWith("[throw") ? new GunnerBuffsCheck.MotionFacts(1, false) : new GunnerBuffsCheck.MotionFacts(3, false)).Failures);
    }

    [Fact]
    public void ANegativeStageOneDurationSlotFailsAndZeroIsFine()
    {
        AssertOnlyFailure(Check(JobCombatProfile.GunnerJob, With("S06", s => s with { StaticValue = -1 })), "S06", "阶段 1 的时长位是负数");
        Assert.Empty(Check(JobCombatProfile.GunnerJob, With("S06", s => s with { StaticValue = 0 })).Failures);
    }

    // ------------------------------------------------------------------ 核对项计数

    [Fact]
    public void EveryCheckIsCountedAndOnlyTheFailedOnesAreRecordedWithTheirText()
    {
        var report = new GunnerBuffsCheck.JobReport(JobCombatProfile.GunnerJob);
        report.Check(true, "a");
        report.Check(false, "b");
        report.Check(true, "c");
        report.Check(false, "d");
        Assert.Equal(4, report.Checks);
        Assert.Equal(new[] { "b", "d" }, report.Failures);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AConsistentCatalogRunsTheHandCountedNumberOfChecks(int job)
    {
        // 登记:九条各 2 项(条数、跨族撞号)= 18;限时增益每条 9 项(类别词、发数上限项成套、主动、形状 3 项、可学等级、时长列、动作)= 45;
        // 弹药制增益每条 13 项(类别词、主动、形状 3 项加静态位 1 项、施法时间、阶段 1 时长位、可学等级、弹药列、列 A 与 B、两段动作)= 52;被动:共用 1 项加那一条的 6 项(类型、形状 3 项、可学等级、非负)= 7
        Assert.Equal(18 + 45 + 52 + 7, Check(job).Checks);
    }

    // ------------------------------------------------------------------ 登记引用量与分类的规则(合成配方,手算;真实登记碰不到的分支也要钉住)

    private static BuffRecipe SyntheticTimed(int durationColumn, int primaryStatic, int primaryColumn, params BuffStatEntry[] extras)
    {
        BuffRecipe recipe = new BuffRecipe(901, BuffStat.MagicalAttack, durationColumn, primaryStatic, primaryColumn).WithLabel("X1");
        return extras.Length == 0 ? recipe : recipe.WithExtraStats(extras);
    }

    private static BuffStatEntry SyntheticExtra(int staticIndex, int column, UnwiredCategory category)
    {
        return new BuffStatEntry(BuffStatIds.InternalRobotStrength, staticIndex, column, 1.0, BuffValueMode.Sum, BuffCondition.None, category);
    }

    private static ThrowRecipe SyntheticAmmo(int shootStatic, int ammoColumn, int columnA, int columnB, int[] listColumns = null, params UnwiredColumn[] unwired)
    {
        List<UnwiredColumn> list = (listColumns ?? Array.Empty<int>()).Select(c => new UnwiredColumn(false, c, UnwiredCategory.FreezeLevel)).ToList();
        var spec = new GunnerHoldingSpec("X1", 0, ammoColumn, columnA, AdditionalPercentKind.Physical, columnB, ConditionalRateTarget.None, false, 951, 0, list, unwired);
        return ThrowRecipe.ForHolding(901, shootStatic, 1, spec);
    }

    [Fact]
    public void TheTimedFootprintIsTheHighestOfTheDurationColumnTheAmountSourcesAndTheUnwiredItems()
    {
        Assert.Equal((7, -1), GunnerBuffsCheck.Footprint(SyntheticTimed(7, -1, 2)));                                                         // 时长列最大
        Assert.Equal((6, -1), GunnerBuffsCheck.Footprint(SyntheticTimed(1, -1, 3,
            SyntheticExtra(-1, 6, UnwiredCategory.RobotStrength), SyntheticExtra(-1, 2, UnwiredCategory.RobotStrength))));                   // 额外属性的取数列最大
        Assert.Equal((0, 0), GunnerBuffsCheck.Footprint(SyntheticTimed(0, 0, -1)));                                                          // 取数来源是静态位 0:进静态位、不进列
        Assert.Equal((0, 5), GunnerBuffsCheck.Footprint(SyntheticTimed(0, 3, -1,
            SyntheticExtra(5, -1, UnwiredCategory.RobotStrength), SyntheticExtra(1, -1, UnwiredCategory.RobotStrength))));                   // 静态位取最大下标
        Assert.Equal((4, 9), GunnerBuffsCheck.Footprint(SyntheticTimed(0, -1, 1).WithUnwired(
            new UnwiredColumn(true, 9, UnwiredCategory.ShotCap), new UnwiredColumn(false, 4, UnwiredCategory.ShotCap), new UnwiredColumn(true, 2, UnwiredCategory.ShotCap))));   // 未接线项:列与静态位各取最大
    }

    [Fact]
    public void TheAmmoFootprintIsTheHighestOfTheThreeColumnsTheListedColumnsTheUnwiredItemsAndTheStageOneSlot()
    {
        Assert.Equal((9, 2), GunnerBuffsCheck.Footprint(SyntheticAmmo(2, 9, 3, 4)));                                                         // 弹药数列最大
        Assert.Equal((8, 2), GunnerBuffsCheck.Footprint(SyntheticAmmo(2, 1, 8, 4)));                                                         // 列 A 最大
        Assert.Equal((7, 2), GunnerBuffsCheck.Footprint(SyntheticAmmo(2, 1, 3, 7)));                                                         // 列 B 最大
        Assert.Equal((5, 0), GunnerBuffsCheck.Footprint(SyntheticAmmo(0, 1, 1, 1, new[] { 5 })));                                            // 异常状态表的列最大
        Assert.Equal((3, 8), GunnerBuffsCheck.Footprint(SyntheticAmmo(5, 1, 2, 3, null, new UnwiredColumn(true, 8, UnwiredCategory.ShotCap))));   // 未接线静态位比阶段 1 时长位大
        Assert.Equal((3, 6), GunnerBuffsCheck.Footprint(SyntheticAmmo(6, 1, 2, 3, null, new UnwiredColumn(true, 4, UnwiredCategory.ShotCap))));   // 阶段 1 时长位比未接线静态位大
        Assert.Equal((9, 1), GunnerBuffsCheck.Footprint(SyntheticAmmo(1, 0, 0, 0, new[] { 6 }, new UnwiredColumn(false, 9, UnwiredCategory.ShotCap))));   // 未接线的列
        Assert.Equal((0, 0), GunnerBuffsCheck.Footprint(SyntheticAmmo(0, 0, 0, 0)));
    }

    [Fact]
    public void ClassifyingATimedRecipeCountsTheConsumedEntriesAndListsTheOthersAsColumnOrStaticSlots()
    {
        BuffRecipe recipe = SyntheticTimed(0, -1, 1,
            SyntheticExtra(0, -1, UnwiredCategory.RobotStrength), SyntheticExtra(-1, 5, UnwiredCategory.RobotMaxHp))
            .WithUnwired(new UnwiredColumn(true, 7, UnwiredCategory.ShotCap), new UnwiredColumn(false, 0, UnwiredCategory.HitRate));
        var items = new List<GunnerBuffsCheck.DataItem>();
        int consumed = 0;
        GunnerBuffsCheck.Classify(recipe, items, ref consumed);
        Assert.Equal(1, consumed);                                                     // 只有主属性(魔法攻击、加和)有消费者
        Assert.Equal(
            new[]
            {
                ("X1", true, 0, UnwiredCategory.RobotStrength), ("X1", false, 5, UnwiredCategory.RobotMaxHp),
                ("X1", true, 7, UnwiredCategory.ShotCap), ("X1", false, 0, UnwiredCategory.HitRate),
            },
            items.Select(i => (i.Label, i.IsStatic, i.Index, i.Category)).ToArray());
    }


    // ------------------------------------------------------------------ 变异扫描补:最少的合法形状(只有 1 级)也要过

    [Fact]
    public void ASingleLevelSkillWithPositiveColumnsStillPassesEveryShapeAndLevelCheck()
    {
        // 只有 1 级:[maximum level] 为 1、数据一行。"至少一级"不能被写成"多于一级":形状、可学等级、时长列、弹药列、被动列的判断都要放行
        Dictionary<string, Spec> specs = DefaultSpecs();
        foreach (string label in specs.Keys.ToArray())
        {
            specs[label] = specs[label] with { Rows = 1, MaxLevel = 1 };
        }
        GunnerBuffsCheck.JobReport report = Check(JobCombatProfile.GunnerJob, specs);
        Assert.Empty(report.Failures);
        Assert.Equal((5 * 1, 4 * 1), (report.DurationLevels, report.AmmoLevels));
        Assert.Equal((1, 1), (report.PassivesGood, report.PassivesWanted));
    }

    // ------------------------------------------------------------------ 变异扫描补:读普通表不读对战表、数值下限、施法时间一项、类别词归属

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheDataChecksReadTheNormalTablesAndNeverTheDuelTables(int job)
    {
        // 每条技能都另带一份全是负数的对战表:核对读的是普通表,照样通过;误读对战表时,时长列、弹药列、列 A、列 B、阶段 1 时长位与被动列的判断都会失败
        Dictionary<string, Spec> specs = DefaultSpecs();
        foreach (string label in specs.Keys.ToArray())
        {
            specs[label] = specs[label] with { Duel = true };
        }
        GunnerBuffsCheck.JobReport report = Check(job, specs);
        Assert.Empty(report.Failures);
        Assert.Equal((5 * 3, 4 * 3), (report.DurationLevels, report.AmmoLevels));
        Assert.Equal((1, 1), (report.PassivesGood, report.PassivesWanted));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheSmallestLegalValuesPassEveryDataCheck(int job)
    {
        // 正数的下限是 1(时长列、弹药列),非负的下限是 0(静态位),施法时间只有一项也算有数据:都要放行
        Dictionary<string, Spec> specs = DefaultSpecs();
        foreach (string label in specs.Keys.ToArray())
        {
            Spec spec = specs[label];
            specs[label] = spec with { Cell = (level, column) => 1, StaticValue = 0, CastTime = spec.CastTime == null ? null : new[] { 100 } };
        }
        GunnerBuffsCheck.JobReport report = Check(job, specs);
        Assert.Empty(report.Failures);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S04")]
    [InlineData(JobCombatProfile.GunnerJob, "S05")]
    [InlineData(JobCombatProfile.GunnerJob, "S06")]
    [InlineData(JobCombatProfile.GunnerJob, "S10")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S04")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S05")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S06")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S10")]
    public void ThePassiveColumnTheCheckRequiresIsTheHighestOverTheAmmoBuffsWhicheverOneReferencesIt(int job, string highLabel)
    {
        // 四条弹药制增益共用一条被动,各自引用被动的哪一列可以不同:要求的列数由其中最大的决定,与哪一条引用它、排第几无关
        // (只让一条引用第 1 列、其余引用第 0 列,轮流换那一条;被动数据有两列)
        List<JobThrowEntry> Throws(Func<string, int> columnOf) => SkillRecipes.Default.AllJobThrows
            .Select(e => e.Job == job && e.Recipe.Holding != null ? new JobThrowEntry(job, WithPassiveColumn(e.Recipe, columnOf(e.Recipe.Label))) : e).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: Throws(label => label == highLabel ? 1 : 0));
        Assert.Empty(report.Failures);
        Assert.Equal((1, 1), (report.PassivesGood, report.PassivesWanted));

        // 对照:四条都只引用第 0 列时,被动数据多出来的那一列要报"登记可能漏了列"
        Assert.Contains(Check(job, throws: Throws(label => 0)).Failures, f => f.Contains("数据的列数比登记引用的多"));
    }

    private static ThrowRecipe WithPassiveColumn(ThrowRecipe good, int column)
    {
        GunnerHoldingSpec h = good.Holding!;
        var spec = new GunnerHoldingSpec(h.Label, h.ModeIndex, h.AmmoColumn, h.ColumnA, h.KindA, h.ColumnB, h.TargetB, h.TargetBNeedsTypeMatch, h.PassiveSkillId, column, h.List, h.Unwired);
        return ThrowRecipe.ForHolding(good.SkillId, good.ShootStaticIndex, good.PoseSelector, spec);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S04")]
    [InlineData(JobCombatProfile.GunnerJob, "S05")]
    [InlineData(JobCombatProfile.GunnerJob, "S06")]
    [InlineData(JobCombatProfile.GunnerJob, "S10")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S04")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S05")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S06")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S10")]
    public void AnUnconsumedAmmoItemWithoutACategoryWordFailsOnlyItsOwnBuff(int job, string label)
    {
        // 弹药制增益的"已落表"项缺类别词:只算它自己那一条(不连累登记顺序里排在后面的几条,也不是"别的条目缺类别词才算")
        ThrowRecipe good = ThrowOf(job, label);
        GunnerHoldingSpec h = good.Holding!;
        var bare = new GunnerHoldingSpec(h.Label, h.ModeIndex, h.AmmoColumn, h.ColumnA, h.KindA, h.ColumnB, h.TargetB, h.TargetBNeedsTypeMatch, h.PassiveSkillId, h.PassiveColumn,
            h.List, h.Unwired.Append(new UnwiredColumn(false, 0, UnwiredCategory.None)));
        var recipe = ThrowRecipe.ForHolding(good.SkillId, good.ShootStaticIndex, good.PoseSelector, bare);
        List<JobThrowEntry> throws = SkillRecipes.Default.AllJobThrows.Where(e => !(e.Job == job && e.Recipe.Label == label)).Append(new JobThrowEntry(job, recipe)).ToList();
        GunnerBuffsCheck.JobReport report = Check(job, throws: throws);
        AssertOnlyFailure(report, label, "没有写类别词");
    }

    // ------------------------------------------------------------------ M4X:S21 的发数上限项"成套"核对(合成配方,手算;每个比较的两侧各有失败样本)

    private static BuffStatEntry CapItem(int kind, int column, BuffValueMode mode = BuffValueMode.Sum, BuffCondition condition = BuffCondition.JumpShotOnly, int staticIndex = -1, int stat = -1,
        bool keepColumn = false)
    {
        return new BuffStatEntry(stat >= 0 ? stat : GunnerBuffRules.ShotCapStatOf(kind), staticIndex, staticIndex >= 0 && !keepColumn ? -1 : column, 1.0, mode, condition, UnwiredCategory.ShotCap);
    }

    private static BuffStatEntry[] FiveCaps(int firstColumn = 2)
    {
        return Enumerable.Range(0, 5).Select(k => CapItem(k, firstColumn + k)).ToArray();
    }

    private static BuffRecipe TimedWith(int skillId, params BuffStatEntry[] extras)
    {
        BuffRecipe recipe = new BuffRecipe(skillId, BuffStat.MagicalAttack, 0, -1, 1).WithLabel("S21");
        return extras.Length == 0 ? recipe : recipe.WithExtraStats(extras);
    }

    /// <summary>
    /// 一个样本:名字、整组项(<see cref="GunnerBuffsCheck.ShotCapRow"/>)、能用 <see cref="BuffStatEntry"/> 造出来的配方(造不出的组合为 null)、该不该算成套。
    /// 配方样本的行由配方的各项逐字段抄出来(测试自己抄,不借用产品里的转换),两条路径都要得出同一个结论。
    /// </summary>
    private sealed record CapSample(string Name, GunnerBuffsCheck.ShotCapRow[] Rows, BuffRecipe Recipe, bool WellFormed);

    private static CapSample FromRecipe(string name, BuffRecipe recipe, bool wellFormed)
    {
        GunnerBuffsCheck.ShotCapRow[] rows = recipe.AllStatEntries()
            .Select(e => new GunnerBuffsCheck.ShotCapRow(e.StatType, e.AmountStaticIndex, e.AmountColumn, e.Mode, e.Condition)).ToArray();
        return new CapSample(name, rows, recipe, wellFormed);
    }

    /// <summary>
    /// 样本表:成套的 5 个、不成套的 17 个(其中 1 个只能走行层);表的大小在 <see cref="TheShotCapSampleTableKeepsItsSize"/> 里钉住。
    /// 最后那个样本是 M4X 验收里存活的变异(去掉"列号为负就拒"那一支)对应的:<see cref="BuffStatEntry"/> 的构造器不让"静态位下标与列号同时为负"的项存在,
    /// 所以这一支靠配方样本永远卡不住,只能走行层;样本其余各处(五项、都不是静态位、加和、只在跳射生效、各枪种一项、取数列从最小列起按枪种顺序连续)全对,
    /// 唯一的毛病是第一列是 -1——没有这一支时 -1 会被当成"最小的那一列",整组被判成套。
    /// </summary>
    private static IEnumerable<CapSample> ShotCapSamples()
    {
        BuffStatEntry[] good = FiveCaps();
        yield return FromRecipe("没有这类项", TimedWith(901), true);
        yield return FromRecipe("只有别的属性号", TimedWith(901, SyntheticExtra(-1, 2, UnwiredCategory.RobotStrength)), true);
        yield return FromRecipe("五项成套(列 2 到 6)", TimedWith(901, good), true);
        yield return FromRecipe("五项成套但整体右移(列 4 到 8)", TimedWith(901, FiveCaps(4)), true);
        yield return FromRecipe("五项成套且从第 0 列起(列 0 到 4)", TimedWith(901, FiveCaps(0)), true);
        yield return FromRecipe("缺最后一个枪种", TimedWith(901, good.Take(4).ToArray()), false);
        yield return FromRecipe("缺第一个枪种", TimedWith(901, good.Skip(1).ToArray()), false);
        yield return FromRecipe("多一项(同枪种再来一项)", TimedWith(901, good.Append(CapItem(4, 7)).ToArray()), false);
        yield return FromRecipe("五项但有枪种重复、有枪种缺(火枪的属性号写成自动的)", TimedWith(901, good[0], good[1], CapItem(2, 4, stat: GunnerBuffRules.ShotCapStatOf(GunKinds.Auto)), good[3], good[4]), false);
        yield return FromRecipe("缺第一个枪种、最后一个枪种又多一项(列 3 到 7)", TimedWith(901, good[1], good[2], good[3], good[4], CapItem(4, 7)), false);
        yield return FromRecipe("有一项取数来自静态位", TimedWith(901, good[0], good[1], CapItem(2, 0, staticIndex: 0), good[3], good[4]), false);
        yield return FromRecipe("有一项取数静态位是 0、同时还带着一个对得上的列号", TimedWith(901, good[0], good[1], CapItem(2, 4, staticIndex: 0, keepColumn: true), good[3], good[4]), false);
        yield return FromRecipe("有一项取值方式是百分比", TimedWith(901, good[0], good[1], CapItem(2, 4, mode: BuffValueMode.Percent), good[3], good[4]), false);
        yield return FromRecipe("有一项条件是无条件", TimedWith(901, good[0], good[1], CapItem(2, 4, condition: BuffCondition.None), good[3], good[4]), false);
        yield return FromRecipe("有一项条件是只认左轮", TimedWith(901, good[0], good[1], CapItem(2, 4, condition: BuffCondition.RevolverOnly), good[3], good[4]), false);
        yield return FromRecipe("有一项条件是技能白名单", TimedWith(901, good[0], good[1], CapItem(2, 4, condition: BuffCondition.SkillWhitelist), good[3], good[4]), false);
        yield return FromRecipe("最后一个枪种的列号偏大(2 3 4 5 7)", TimedWith(901, good.Take(4).Append(CapItem(4, 7)).ToArray()), false);
        yield return FromRecipe("最后一个枪种的列号偏小(2 3 4 5 5)", TimedWith(901, good.Take(4).Append(CapItem(4, 5)).ToArray()), false);
        yield return FromRecipe("前两个枪种的列号对调(3 2 4 5 6)", TimedWith(901, CapItem(0, 3), CapItem(1, 2), good[2], good[3], good[4]), false);
        yield return FromRecipe("列号整个倒过来(6 5 4 3 2)", TimedWith(901, Enumerable.Range(0, 5).Select(k => CapItem(k, 6 - k)).ToArray()), false);
        yield return FromRecipe("第一个枪种的列号偏大(3 3 4 5 6)", TimedWith(901, CapItem(0, 3), good[1], good[2], good[3], good[4]), false);
        yield return new CapSample("五项取数列号从 -1 起连续(-1 0 1 2 3;构造器造不出,只能走行层)",
            Enumerable.Range(0, 5).Select(k => new GunnerBuffsCheck.ShotCapRow(GunnerBuffRules.ShotCapStatOf(k), -1, k - 1, BuffValueMode.Sum, BuffCondition.JumpShotOnly)).ToArray(),
            null, false);
    }

    [Fact]
    public void TheShotCapSampleTableKeepsItsSize()
    {
        CapSample[] samples = ShotCapSamples().ToArray();
        Assert.Equal(22, samples.Length);
        Assert.Equal(5, samples.Count(s => s.WellFormed));
        Assert.Equal(17, samples.Count(s => !s.WellFormed));
        Assert.Equal(1, samples.Count(s => s.Recipe == null));                      // 只能走行层的样本恰好一个(-1 起的那个)
        Assert.Equal(samples.Length, samples.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void TheShotCapSetIsWellFormedExactlyForTheHandJudgedSamples()
    {
        foreach (CapSample sample in ShotCapSamples())
        {
            string why = sample.Name + ":该是 " + (sample.WellFormed ? "成套" : "不成套");
            Assert.True(sample.WellFormed == GunnerBuffsCheck.ShotCapItemsWellFormed(sample.Rows), "行层 " + why);
            if (sample.Recipe != null)
            {
                Assert.True(sample.WellFormed == GunnerBuffsCheck.ShotCapItemsWellFormed(sample.Recipe), "配方层 " + why);
            }
        }
    }

    [Fact]
    public void TheBuffStatEntryConstructorRefusesAnEntryWithNeitherAStaticIndexNorAColumn()
    {
        // "取数列号为负就拒"这一支在配方层永远是冗余的(列号为负时构造器要求静态位非负,静态位非负那一支先拒了),
        // 所以它的样本只能走行层;这里钉住"配方层造不出这个组合"这个前提:构造器若放宽,配方层也该补一个同样的样本
        int stat = GunnerBuffRules.ShotCapStatOf(0);
        Assert.Throws<ArgumentException>(() => new BuffStatEntry(stat, -1, -1));
        Assert.Equal(-1, new BuffStatEntry(stat, 0, -1).AmountColumn);               // 静态位非负、列号为负:造得出,走"取数来自静态位"那一支
        Assert.Equal(0, new BuffStatEntry(stat, -1, 0).AmountColumn);                // 列号非负、静态位为负:正常的列项
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheRealRegistrationsShotCapItemsAreWellFormedAndOnlyS21HasThem(int job)
    {
        foreach (string label in GunnerBuffsCheck.TimedLabels)
        {
            Assert.True(GunnerBuffsCheck.ShotCapItemsWellFormed(BuffOf(job, label)), label);
        }
        Assert.Equal(5, BuffOf(job, "S21").AllStatEntries().Count(e => e.Category == UnwiredCategory.ShotCap));
        foreach (string label in new[] { "S22", "S23", "S24", "S25" })
        {
            Assert.DoesNotContain(BuffOf(job, label).AllStatEntries(), e => e.Category == UnwiredCategory.ShotCap);
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ABrokenShotCapSetFailsTheCheckOnlyForTheBuffThatHasIt(int job)
    {
        BuffStatEntry[] swapped = { CapItem(0, 3), CapItem(1, 2), CapItem(2, 4), CapItem(3, 5), CapItem(4, 6) };
        BuffRecipe broken = TimedWith(BuffOf(job, "S21").SkillId, swapped);
        List<JobBuffEntry> buffs = SkillRecipes.Default.AllJobBuffs.Where(e => !(e.Job == job && e.Recipe.Label == "S21")).Append(new JobBuffEntry(job, broken)).ToList();
        AssertOnlyFailure(Check(job, buffs: buffs), "S21", "发数上限项不成套");

        BuffRecipe fine = TimedWith(BuffOf(job, "S21").SkillId, FiveCaps());
        List<JobBuffEntry> fineBuffs = SkillRecipes.Default.AllJobBuffs.Where(e => !(e.Job == job && e.Recipe.Label == "S21")).Append(new JobBuffEntry(job, fine)).ToList();
        Assert.Empty(Check(job, buffs: fineBuffs).Failures);                         // 同样的位置、成套的五项:通过(两侧都有样本)
    }
}
