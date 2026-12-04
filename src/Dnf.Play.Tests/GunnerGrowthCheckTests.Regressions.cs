using System.Reflection;
using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Play.Tests.GunnerGrowthWorld;

namespace Dnf.Play.Tests;

/// <summary>
/// 成长来源核对的"退化注入"测试:核对函数收一个造进度的函数(<see cref="GunnerGrowthCheck.ProgressFactory"/>),这里一次只把进度的<b>一个字段</b>弄坏
/// (或让它造不出来),证明核对里的每一条判据都真起作用,而不是只在数据恰好健康时碰巧通过。
/// 生产代码里没有任何路径会写出这些退化值,所以带私有 setter 的属性用反射改写(只在测试里)。
/// 判据都落在核对输出的行上(组合行的"字段不变"、退路行的三个布尔),所以每个用例都逐行比对。
/// </summary>
public sealed partial class GunnerGrowthCheckTests
{
    private static readonly (int Growtype, int Awakening)[] PickList = { (0, 0), (1, 0), (1, 1), (1, 2), (4, 0), (4, 2) };

    private static readonly BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>改写进度上带私有 setter 的属性(造一个退化的进度)。</summary>
    private static void Poke(HeroProgress progress, string property, object value)
    {
        typeof(HeroProgress).GetProperty(property, AnyMember)!.GetSetMethod(true)!.Invoke(progress, new[] { value });
    }

    private static string RetreatLine(string reachable = "是", string curve = "是", string skill = "是")
    {
        return "退路(屏蔽自己职业的角色脚本):进度造得出且不取自自己职业 " + reachable + ",成长与鬼剑士曲线(改动前)相同 " + curve + ",技能侧与取自己成长时逐项相同 " + skill;
    }

    /// <summary>六个组合的输出行(健康数据:各项 8/8、物攻与魔攻都高于鬼剑士)。</summary>
    private static string[] PickLines(string kept = "是", int fromOwn = 8, int others = 8)
    {
        var lines = new string[PickList.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = Pick(PickList[i].Growtype, PickList[i].Awakening, others, others, 0, others, 0, fromOwn, kept);
        }
        return lines;
    }

    private static string[] AllLines(string[] picks, string retreat = null)
    {
        return new[] { Header() }.Concat(picks).Append(retreat ?? RetreatLine()).ToArray();
    }

    /// <summary>
    /// 造进度时在 <paramref name="poke"/> 里改写字段;<paramref name="inMain"/> 为真时对"正常数据"(主循环与退路里取自己成长的那一份)生效,
    /// <paramref name="inMasked"/> 为真时对"屏蔽了自己脚本的数据"(退路里的那一份)生效。
    /// </summary>
    private static GunnerGrowthCheck.ProgressFactory Regressed(GameData main, bool inMain, bool inMasked, Action<HeroProgress> poke)
    {
        return (d, j, g, a, l) =>
        {
            HeroProgress p = GunnerGrowthCheck.Make(d, j, g, a, l);
            if (p != null && (ReferenceEquals(d, main) ? inMain : inMasked))
            {
                poke(p);
            }
            return p;
        };
    }

    // 每个组合的进度(正常数据)都被弄坏一个字段:六个组合的"字段不变"都变成"否"(6 项失败);
    // 退路里"取自己成长"的那一份(同一份正常数据)也被弄坏,所以技能侧逐项比较也变成"否"(再 1 项失败);其余各项照旧。
    [Theory]
    [InlineData("IsJobFallback")]
    [InlineData("Job")]
    [InlineData("OnlineJob")]
    [InlineData("Growtype")]
    [InlineData("Awakening")]
    public void A_regressed_field_of_the_progress_fails_every_pick_on_its_own(string field)
    {
        GameData data = MakeData();
        Action<HeroProgress> poke = field switch
        {
            "IsJobFallback" => p => Poke(p, "IsJobFallback", false),
            "Job" => p => p.Job = 1,
            "OnlineJob" => p => Poke(p, "OnlineJob", Female),
            "Growtype" => p => Poke(p, "Growtype", 1),
            "Awakening" => p => Poke(p, "Awakening", 1),
            _ => throw new ArgumentException(field),
        };

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, Regressed(data, inMain: true, inMasked: false, poke));

        Assert.Equal(7, report.Failures);
        Assert.Equal(AllLines(PickLines(kept: "否"), RetreatLine(skill: "否")), report.Lines);
    }

    // 进度说"成长不取自自己职业"(其余字段都对):成长块的下标退回成长类型与觉醒本身(0 与 0),
    // 所以只有组合 (0,0) 的取值与曲线仍然对得上——只有它的"字段不变"单独因这一项变成"否"。
    [Fact]
    public void A_progress_that_denies_the_job_growth_fails_the_default_pick_on_that_alone()
    {
        GameData data = MakeData();

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, Regressed(data, inMain: true, inMasked: false, p => Poke(p, "GrowthFromJob", false)));

        Assert.Equal(Pick(0, 0, 8, 8, 0, 8, 0, kept: "否"), report.Lines[1]);
    }

    // 成长下标不对但属性值碰巧一样(成长类型 4 与 5、觉醒 1 与 2 在合成数据里都没有块,15 级起增量全 0;注意 9 不行:超出成长类型个数的下标连 15 级前也不给增量):
    // 只有"下标取档案值"这一项能抓到。
    [Theory]
    [InlineData(4, 0, 5, 0, 4)]
    [InlineData(4, 2, 4, 1, 5)]
    public void A_wrong_growth_index_on_the_progress_fails_only_that_pick(int growtype, int awakening, int builtGrowtype, int builtAwakening, int pickIndex)
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
            ReferenceEquals(d, data) && g == growtype && a == awakening
                ? GunnerGrowthCheck.Make(d, j, builtGrowtype, builtAwakening, l)
                : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        string[] picks = PickLines();
        picks[pickIndex] = Pick(growtype, awakening, 8, 8, 0, 8, 0, kept: "否");
        Assert.Equal(1, report.Failures);
        Assert.Equal(AllLines(picks), report.Lines);
    }

    // 进度的等级不是要的等级(60 级的那一点造成了 59 级):每个组合"字段不变"为否;组合 (0,0)、(1,0)、(1,1)、(1,2) 在 59 级与 60 级的属性不同(7/8),各再加 1 项失败;
    // 成长类型 4 没有块、59 级与 60 级的属性相同(仍是 8/8),不再加。共 4 × 2 + 2 × 1 = 10 项;退路里取自己成长的那一份同样差一级,技能侧比较为否(再 1 项)。
    [Fact]
    public void A_progress_at_the_wrong_level_fails_every_pick()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
            GunnerGrowthCheck.Make(d, j, g, a, ReferenceEquals(d, data) && l == 60 ? 59 : l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        string[] picks = PickLines(kept: "否", fromOwn: 7);
        picks[4] = Pick(4, 0, 8, 8, 0, 8, 0, kept: "否");
        picks[5] = Pick(4, 2, 8, 8, 0, 8, 0, kept: "否");
        Assert.Equal(11, report.Failures);
        Assert.Equal(AllLines(picks, RetreatLine(skill: "否")), report.Lines);
    }

    // 60 级那一点造不出进度:该点不计入任何个数(都是 7/8),"字段不变"为否;不抛异常。
    // 退路里取自己成长的那一份在 60 级也造不出:三项退路判据都为否(再 3 项失败)。
    [Fact]
    public void A_missing_progress_is_counted_as_a_failure_and_never_throws()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => ReferenceEquals(d, data) && l == 60 ? null : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        Assert.Equal(15, report.Failures);
        Assert.Equal(AllLines(PickLines(kept: "否", fromOwn: 7, others: 7), RetreatLine("否", "否", "否")), report.Lines);
    }

    // 退路里屏蔽后的那一份在 60 级造不出:三项退路判据都为否(恰好 3 项失败),组合行照旧。
    [Fact]
    public void A_missing_retreat_progress_fails_the_three_retreat_items_and_never_throws()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => !ReferenceEquals(d, data) && l == 60 ? null : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        Assert.Equal(3, report.Failures);
        Assert.Equal(AllLines(PickLines(), RetreatLine("否", "否", "否")), report.Lines);
    }

    // 退路里只有"取自己成长的那一份"在 60 级造不出(屏蔽的那份是好的):同样三项都为否——两份里任何一份缺都算数。
    // 同时组合 (1,1) 在 60 级也缺一点(它与退路用同一组成长类型与觉醒)。
    [Fact]
    public void A_missing_normal_progress_in_the_retreat_fails_the_three_retreat_items_too()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
            ReferenceEquals(d, data) && g == 1 && a == 1 && l == 60 ? null : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        string[] picks = PickLines();
        picks[2] = Pick(1, 1, 7, 7, 0, 7, 0, fromOwn: 7, kept: "否");
        Assert.Equal(2 + 3, report.Failures);                       // 组合 (1,1):字段与"取自己 7/8"两项;退路三项
        Assert.Equal(AllLines(picks, RetreatLine("否", "否", "否")), report.Lines);
    }

    // ───────────────────────── 退路三项各自的判据 ─────────────────────────

    // 退路里屏蔽后的进度被改坏一个字段;三项判据(造得出且不取自职业 / 曲线同鬼剑士 / 技能侧同取自己成长时)各自独立。
    [Theory]
    [InlineData("GrowthFromJob", "否", "是", "是")]        // 说成长取自职业,下标仍是 0 与 0:只有"不取自职业"这一项不成立
    [InlineData("Growtype", "否", "否", "否")]              // 成长类型不是 0:不是退路的样子,曲线跟着变,技能侧的成长类型也不同
    [InlineData("Awakening", "否", "否", "否")]
    [InlineData("Job", "是", "是", "否")]                   // 只有技能侧不同
    public void A_regressed_retreat_progress_fails_exactly_the_items_it_breaks(string field, string reachable, string curve, string skill)
    {
        GameData data = MakeData();
        Action<HeroProgress> poke = field switch
        {
            "GrowthFromJob" => p => Poke(p, "GrowthFromJob", true),
            "Growtype" => p => Poke(p, "Growtype", 1),
            "Awakening" => p => Poke(p, "Awakening", 1),
            "Job" => p => p.Job = 1,
            _ => throw new ArgumentException(field),
        };

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, Regressed(data, inMain: false, inMasked: true, poke));

        int failing = (reachable == "否" ? 1 : 0) + (curve == "否" ? 1 : 0) + (skill == "否" ? 1 : 0);
        Assert.Equal(failing, report.Failures);
        Assert.Equal(AllLines(PickLines(), RetreatLine(reachable, curve, skill)), report.Lines);
    }

    // "不是退路"的退路:屏蔽的那份其实造成了取自自己成长的进度(用没屏蔽的数据造):不取自职业与曲线两项为否,技能侧两份一样所以为是。
    [Fact]
    public void A_retreat_that_did_not_retreat_fails_the_reachability_and_the_curve()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => GunnerGrowthCheck.Make(data, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        Assert.Equal(2, report.Failures);
        Assert.Equal(AllLines(PickLines(), RetreatLine("否", "否", "是")), report.Lines);
    }

    // IsJobFallback 在退路里不是 true:退路两份都改坏(技能侧比较仍相同),只有"造得出且不取自职业"这一项为否;主循环里六个组合的"字段不变"也为否(6 项)。
    [Fact]
    public void A_retreat_progress_that_is_no_longer_a_fallback_fails_the_reachability()
    {
        GameData data = MakeData();

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, Regressed(data, inMain: true, inMasked: true, p => Poke(p, "IsJobFallback", false)));

        Assert.Equal(6 + 1, report.Failures);
        Assert.Equal(AllLines(PickLines(kept: "否"), RetreatLine("否", "是", "是")), report.Lines);
    }

    // ───────────────────────── 对照一节的判据 ─────────────────────────

    [Fact]
    public void A_missing_control_progress_fails_the_control_without_throwing()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => j == 1 && l == 60 ? null : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.EvaluateControl(data, factory);

        Assert.Equal(1, report.Failures);
        Assert.Equal(new[] { Control.Replace("(符合)", "(不符)") }, report.Lines);
    }

    // 对照里"成长不取自职业自己的脚本":鬼剑士那一格被造成取自枪手脚本的进度,而枪手的数值与鬼剑士完全相同(属性对得上)——只有"不取自职业"这一项能抓到。
    [Fact]
    public void A_control_progress_that_takes_the_job_growth_fails_even_when_the_numbers_match()
    {
        GameData data = MakeData(gunnerPlan: SlayerPlan);
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => GunnerGrowthCheck.Make(d, j == Slayer ? Gunner : j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.EvaluateControl(data, factory);

        Assert.Equal(1, report.Failures);
        Assert.Equal(new[] { Control.Replace("(符合)", "(不符)") }, report.Lines);
    }

    // 对照里属性值不对但不是取自职业的脚本:其它职业那一格被造成鬼剑士按 (1,1) 取的进度(不是退回 (0,0) 曲线)——只有"属性等于期望曲线"这一项能抓到。
    [Fact]
    public void A_control_progress_with_the_wrong_curve_fails()
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => j == 1 ? GunnerGrowthCheck.Make(d, Slayer, g, a, l) : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.EvaluateControl(data, factory);

        Assert.Equal(1, report.Failures);
        Assert.Equal(new[] { Control.Replace("(符合)", "(不符)") }, report.Lines);
    }

    // 对照取样的两个等级点(1 级与 60 级)缺一不可:只在其中一点上给错的进度(取自枪手自己的脚本,1 级起初始值就不同),也要被抓到。
    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    public void The_control_samples_both_the_first_and_the_last_level(int wrongLevel)
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) => j == 1 && l == wrongLevel ? GunnerGrowthCheck.Make(d, Gunner, g, a, l) : GunnerGrowthCheck.Make(d, j, g, a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.EvaluateControl(data, factory);

        Assert.Equal(1, report.Failures);
    }

    // ───────────────────────── 取样点与退路设置本身 ─────────────────────────

    // 核对向"造进度函数"要的正好是文档写的那些点:六个组合 × 八个等级点(正常数据),再加退路里的 (1,1) × 八个等级点——正常数据与屏蔽数据各一份。
    [Fact]
    public void The_check_asks_for_exactly_the_documented_levels_picks_and_retreat_settings()
    {
        GameData data = MakeData();
        var main = new List<(int, int, int)>();
        var masked = new List<(int, int, int)>();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
        {
            (ReferenceEquals(d, data) ? main : masked).Add((g, a, l));
            return GunnerGrowthCheck.Make(d, j, g, a, l);
        };

        GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        int[] levels = { 1, 14, 15, 16, 49, 50, 51, 60 };
        var expectedMain = new List<(int, int, int)>();
        foreach ((int g, int a) in PickList)
        {
            foreach (int l in levels)
            {
                expectedMain.Add((g, a, l));
            }
        }
        foreach (int l in levels)
        {
            expectedMain.Add((1, 1, l));
        }
        Assert.Equal(expectedMain, main);
        Assert.Equal(levels.Select(l => (1, 1, l)).ToList(), masked);
    }

    // 对照一节要的是 9 个非枪手职业(含鬼剑士),每个职业 1 级与 60 级两点,成长类型与觉醒都按退路的设置(1 与 1)。
    [Fact]
    public void The_control_asks_for_every_non_gunner_job_at_the_first_and_last_level()
    {
        var asked = new List<(int, int, int, int)>();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
        {
            asked.Add((j, g, a, l));
            return GunnerGrowthCheck.Make(d, j, g, a, l);
        };

        GunnerGrowthCheck.EvaluateControl(MakeData(), factory);

        var expected = new List<(int, int, int, int)>();
        foreach (int job in new[] { 0, 1, 3, 4, 6, 7, 8, 9, 10 })
        {
            expected.Add((job, 1, 1, 1));
            expected.Add((job, 1, 1, 60));
        }
        Assert.Equal(expected, asked);
    }

    // 退路设置里的成长类型与觉醒都要非 0:屏蔽后的进度若只认其中一个(这里造成鬼剑士那一格),核对必须看得出曲线不同——
    // 设置里哪一个是 0,对应的这一行就看不出。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_retreat_that_honors_only_part_of_the_profile_is_caught(bool honorGrowtype)
    {
        GameData data = MakeData();
        GunnerGrowthCheck.ProgressFactory factory = (d, j, g, a, l) =>
            ReferenceEquals(d, data)
                ? GunnerGrowthCheck.Make(d, j, g, a, l)
                : GunnerGrowthCheck.Make(d, Slayer, honorGrowtype ? g : 0, honorGrowtype ? 0 : a, l);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(data, Gunner, factory);

        Assert.Equal(3, report.Failures);
        Assert.Equal(AllLines(PickLines(), RetreatLine("否", "否", "否")), report.Lines);
    }

    // ───────────────────────── 结果交给宿主 ─────────────────────────

    [Fact]
    public void A_report_replays_its_lines_indented_and_its_items_with_the_name_in_front()
    {
        var report = new GunnerGrowthCheck.Report();
        report.Lines.Add("第一行");
        report.Lines.Add("第二行");
        report.Check(true, "通过的项");
        report.Check(false, "失败的项");
        report.Check(true, "又一项");
        var printed = new List<string>();
        var checks = new List<(bool, string)>();

        report.Replay("职业 2", (ok, what) => checks.Add((ok, what)), printed.Add);

        Assert.Equal(new[] { "  第一行", "  第二行" }, printed);
        Assert.Equal(new[] { (true, "职业 2 通过的项"), (false, "职业 2 失败的项"), (true, "职业 2 又一项") }, checks);
        Assert.Equal(1, report.Failures);
    }

    // ───────────────────────── 技能侧比较 ─────────────────────────

    /// <summary>另一份取自同一份数据、同一个档案的联网鬼剑士进度(技能侧与 <paramref name="job"/> 版本逐项相同的基准)。</summary>
    private static HeroProgress Twin(int job, int growTypeByte = 0x00, int level = 60)
    {
        return Hero(job, growTypeByte, level);
    }

    [Fact]
    public void Two_identical_progresses_have_the_same_skill_side()
    {
        Assert.True(GunnerGrowthCheck.SameSkillSide(Twin(Gunner), Twin(Gunner)));
        Assert.True(GunnerGrowthCheck.SameSkillSide(Twin(Slayer, 0x12), Twin(Slayer, 0x12)));
    }

    // 每次只让一个字段不同(对第二份改写)。
    [Theory]
    [InlineData("Job")]
    [InlineData("IsJobFallback")]
    [InlineData("OnlineJob")]
    [InlineData("Growtype")]
    [InlineData("Awakening")]
    [InlineData("Level")]
    public void A_single_different_field_makes_the_skill_sides_differ(string field)
    {
        HeroProgress a = Twin(Gunner);
        HeroProgress b = Twin(Gunner);
        switch (field)
        {
            case "Job":
                b.Job = 1;
                break;
            case "IsJobFallback":
                Poke(b, field, false);
                break;
            case "OnlineJob":
                Poke(b, field, Female);
                break;
            case "Growtype":
            case "Awakening":
            case "Level":
                Poke(b, field, 1);
                break;
        }

        Assert.False(GunnerGrowthCheck.SameSkillSide(a, b));
        Assert.False(GunnerGrowthCheck.SameSkillSide(b, a));
    }

    // 技能目录的个数不同(其余都相同:同一个枪手、同一份档案,只是鬼剑士的技能目录多了一项没人白送的技能)。
    [Fact]
    public void A_different_skill_catalog_size_makes_the_skill_sides_differ()
    {
        HeroProgress three = Twin(Gunner);
        HeroProgress four = Hero(Gunner, 0x00, 60, MakeData(extraSlayerSkills: 1));

        Assert.Equal(3, three.Skills.Catalog.Count);
        Assert.Equal(4, four.Skills.Catalog.Count);
        Assert.Equal(LearnedFlat(three), LearnedFlat(four));         // 其余几项都相同
        Assert.Equal(three.SkillPoints, four.SkillPoints);
        Assert.Equal(three.AwakeningPoints, four.AwakeningPoints);
        Assert.False(GunnerGrowthCheck.SameSkillSide(three, four));
        Assert.False(GunnerGrowthCheck.SameSkillSide(four, three));
    }

    // 技能点不同、觉醒点不同、主技能簿已学的技能不同(其余字段都相同):各自都能被抓到。
    [Fact]
    public void Different_skill_points_awakening_points_and_learned_skills_make_the_skill_sides_differ()
    {
        HeroProgress points = Twin(Gunner);
        HeroProgress morePoints = Twin(Gunner);
        morePoints.Skills.AddPoints(1, 0);
        Assert.False(GunnerGrowthCheck.SameSkillSide(points, morePoints));

        HeroProgress awaken = Twin(Gunner);
        HeroProgress moreAwaken = Twin(Gunner);
        moreAwaken.Skills.AddPoints(0, 1);
        Assert.False(GunnerGrowthCheck.SameSkillSide(awaken, moreAwaken));

        HeroProgress plain = Twin(Slayer);
        HeroProgress gifted = Twin(Slayer, 0x01);
        Poke(gifted, "Growtype", 0);                             // 成长类型改回一样,只剩白送的技能不同
        Assert.NotEqual(plain.Skills.LearnedCount, gifted.Skills.LearnedCount);
        Assert.Equal(plain.SkillPoints, gifted.SkillPoints);     // 白送的技能不占技能点:技能点相同,只有已学的技能不同
        Assert.False(GunnerGrowthCheck.SameSkillSide(plain, gifted));
        Assert.False(GunnerGrowthCheck.SameSkillSide(gifted, plain));
    }
}
