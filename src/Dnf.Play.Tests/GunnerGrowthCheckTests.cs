using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Tests;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerGrowthWorld;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check profile</c> 的"成长来源"一节(<see cref="GunnerGrowthCheck"/>,神枪手线 M2)的纯逻辑测试:用 <see cref="GunnerGrowthWorld"/> 的合成数据,
/// 逐行核对它该打印的个数与布尔、该记的失败项。数据与标量 S 的算法见 <see cref="GunnerGrowthWorld"/>;取样等级点 1、14、15、16、49、50、51、60(共 8 个),
/// 组合(成长类型,觉醒)= (0,0)、(1,0)、(1,1)、(1,2)、(4,0)、(4,2)。期望的个数是按同一规则逐点手算的(面板物攻 = 物攻项整数值 = 倍数 × S,魔攻同理;缺省倍数 3 与 5)。
/// </summary>
public sealed partial class GunnerGrowthCheckTests
{
    private const string Retreat = "退路(屏蔽自己职业的角色脚本):进度造得出且不取自自己职业 是,成长与鬼剑士曲线(改动前)相同 是,技能侧与取自己成长时逐项相同 是";

    private const string Control = "非枪手职业共 9 个(含鬼剑士):成长来源不变(鬼剑士取自己的,其余退回鬼剑士曲线,都不取自职业自己的脚本)(符合)";

    private static string Header(string initial = "是", int blocks = 3, string same = "是")
    {
        return "角色脚本成长:[initial value] " + initial + ",成长类型块 " + blocks + " 个(鬼剑士 3 个,相同 " + same + ")";
    }

    /// <summary>一个组合的输出行(生命与魔法上限的"不同"个数缺省相同,共用 <paramref name="diff"/>;两者不同时用 <paramref name="hpDiff"/>、<paramref name="mpDiff"/> 分别给,-1 = 用 diff)。</summary>
    private static string Pick(int growtype, int awakening, int diff, int paHigher, int paLower, int maHigher, int maLower, int fromOwn = 8, string kept = "是",
        int hpDiff = -1, int mpDiff = -1)
    {
        return "成长类型 " + growtype + " 觉醒 " + awakening + ":取自自己职业 " + fromOwn + "/8,生命上限不同 " + (hpDiff < 0 ? diff : hpDiff) + "/8,魔法上限不同 " + (mpDiff < 0 ? diff : mpDiff)
            + "/8,面板物攻高于鬼剑士 " + paHigher + "/8、低于 " + paLower + "/8,面板魔攻高于鬼剑士 " + maHigher + "/8、低于 " + maLower + "/8,字段不变 " + kept;
    }

    // 默认合成世界:枪手 17 / 19 / 23 / 37 / 29 / 31,女枪手 41 / 43 / 47 / 61 / 53 / 59,鬼剑士 11 / 2 / 3 / 13 / 5 / 7:
    // 两个枪手在每个组合的每个取样等级点上,标量 S 都大于鬼剑士(0,0)曲线上的(例如 1 级 17 > 11、60 级成长类型 4 觉醒 2 时 283 > 129),所以"不同 8/8、高于 8/8、低于 0/8"。
    [Theory]
    [InlineData(Gunner)]
    [InlineData(Female)]
    public void The_check_passes_and_prints_the_counts_for_each_gunner_job(int job)
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeData(), job);

        Assert.Equal(0, report.Failures);
        Assert.Equal(32, report.Items.Count);                // 2 个前提 + 2 个脚本结构 + 6 个组合 × 4 项 + 1 个屏蔽成功 + 3 个退路项
        Assert.Equal(
            new[]
            {
                Header(),
                Pick(0, 0, 8, 8, 0, 8, 0),
                Pick(1, 0, 8, 8, 0, 8, 0),
                Pick(1, 1, 8, 8, 0, 8, 0),
                Pick(1, 2, 8, 8, 0, 8, 0),
                Pick(4, 0, 8, 8, 0, 8, 0),
                Pick(4, 2, 8, 8, 0, 8, 0),
                Retreat,
            },
            report.Lines);
    }

    // 枪手数值与鬼剑士完全相同:组合 (0,0) 的曲线与鬼剑士(0,0)曲线逐点相同,生命与魔法"不同"为 0——这两项判不通过(恰好 2 项失败);
    // 其余组合:成长类型 1 在 16 级起(16、49、50、51、60 共 5 点)不同且更高(成长类型 2 的单位量 3 大于 2),
    // 成长类型 4 没有块、15 级以后不再增长,同样 5 点不同、但更低。取自自己职业仍是 8/8。
    [Fact]
    public void The_check_fails_the_difference_items_when_the_gunner_numbers_equal_the_swordman_ones()
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeData(gunnerPlan: SlayerPlan), Gunner);

        Assert.Equal(2, report.Failures);
        Assert.Equal(
            new[]
            {
                "成长类型 0 觉醒 0:生命上限在所有取样等级点上都与鬼剑士曲线相同",
                "成长类型 0 觉醒 0:魔法上限在所有取样等级点上都与鬼剑士曲线相同",
            },
            report.Items.Where(i => !i.Ok).Select(i => i.What).ToArray());
        Assert.Equal(
            new[]
            {
                Header(),
                Pick(0, 0, 0, 0, 0, 0, 0),
                Pick(1, 0, 5, 5, 0, 5, 0),
                Pick(1, 1, 5, 5, 0, 5, 0),
                Pick(1, 2, 5, 5, 0, 5, 0),
                Pick(4, 0, 5, 0, 5, 0, 5),
                Pick(4, 2, 5, 0, 5, 0, 5),
                Retreat,
            },
            report.Lines);
    }

    // 生命上限与魔法上限的"不同"判据各看各的:枪手的生命(或魔法)那一项借鬼剑士的单位量(整块逐点相同),另一项仍是自己的(17 / 19 / 23 / 37 / 29 / 31)。
    // 组合 (0,0) 上被借的那一项与鬼剑士(0,0)曲线逐级相同(不同 0/8),恰好只有它的判据失败,另一项仍是 8/8、判据通过;
    // 别的组合换了块(成长类型 1 起的块、觉醒块、没有块),被借的那一项自 16 级起也不同了:16、49、50、51、60 共 5/8(1、14、15 级仍相同)。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_life_and_mana_limits_are_judged_apart(bool lifeBorrowed)
    {
        GrowthPlan plan = lifeBorrowed ? GunnerPlan with { HpLike = SlayerPlan } : GunnerPlan with { MpLike = SlayerPlan };

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeData(gunnerPlan: plan), Gunner);

        string borrowed = lifeBorrowed ? "生命" : "魔法";
        Assert.Equal(new[] { "成长类型 0 觉醒 0:" + borrowed + "上限在所有取样等级点上都与鬼剑士曲线相同" }, report.Items.Where(i => !i.Ok).Select(i => i.What).ToArray());
        int own = 8;                                         // 没借的那一项:所有点都不同
        Assert.Equal(
            new[]
            {
                Header(),
                Pick(0, 0, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 0 : own, mpDiff: lifeBorrowed ? own : 0),
                Pick(1, 0, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 5 : own, mpDiff: lifeBorrowed ? own : 5),
                Pick(1, 1, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 5 : own, mpDiff: lifeBorrowed ? own : 5),
                Pick(1, 2, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 5 : own, mpDiff: lifeBorrowed ? own : 5),
                Pick(4, 0, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 5 : own, mpDiff: lifeBorrowed ? own : 5),
                Pick(4, 2, 0, 8, 0, 8, 0, hpDiff: lifeBorrowed ? 5 : own, mpDiff: lifeBorrowed ? own : 5),
                Retreat,
            },
            report.Lines);
    }

    // 物攻倍数 1、魔攻倍数 11、其余倍数照旧的"弱枪手"(5 / 1 / 1 / 1 / 1 / 1):物攻在所有点上都低于鬼剑士;
    // 魔攻 1 级 11 × 5 = 55 与鬼剑士 5 × 11 = 55 相等,成长类型 0 与 1 的组合在其余 7 点高于(8/8 里差一个相等),
    // 成长类型 4 没有块:3 点高于、4 点低于、1 点相等——物攻与魔攻的"高于/低于"分别数,不会串。
    [Fact]
    public void The_check_counts_physical_and_magical_panel_attack_separately()
    {
        var weak = new GrowthPlan(5, 1, 1, 1, 1, 1, PhysicalAttackScale: 1, MagicalAttackScale: 11);

        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeData(gunnerPlan: weak), Gunner);

        Assert.Equal(0, report.Failures);
        Assert.Equal(
            new[]
            {
                Header(),
                Pick(0, 0, 8, 0, 8, 7, 0),
                Pick(1, 0, 8, 0, 8, 7, 0),
                Pick(1, 1, 8, 0, 8, 7, 0),
                Pick(1, 2, 8, 0, 8, 7, 0),
                Pick(4, 0, 8, 0, 8, 3, 4),
                Pick(4, 2, 8, 0, 8, 3, 4),
                Retreat,
            },
            report.Lines);
    }

    // 枪手的角色脚本没有 [initial value](进度退回鬼剑士曲线):前提那一项失败,每个组合 4 项都失败(字段不对、不等于自己的曲线、生命与魔法与鬼剑士相同)= 1 + 24 项;
    // 退路本身不受影响(脚本本来就不可用,屏蔽与否一样),三项退路检查仍通过。
    [Fact]
    public void The_check_fails_when_the_gunner_chr_has_no_initial_block()
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeDataWith(Gunner, ChrState.NoInitial), Gunner);

        Assert.Equal(25, report.Failures);
        Assert.Contains(report.Items, i => !i.Ok && i.What == "自己职业的角色脚本没有 [initial value] 块");
        Assert.Equal(Header("否"), report.Lines[0]);
        Assert.Equal(Pick(1, 1, 0, 0, 0, 0, 0, fromOwn: 0, kept: "否"), report.Lines[3]);
        Assert.Equal(Retreat, report.Lines[^1]);
    }

    // 只有 [initial value]、没有任何成长类型块:脚本结构那一项失败(恰好 1 项);曲线是平的(1 级 17 对鬼剑士 11,之后鬼剑士涨、它不涨),仍然取自自己、仍然不同。
    [Fact]
    public void The_check_fails_when_the_gunner_chr_has_no_growtype_block()
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeDataWith(Gunner, ChrState.InitialOnly), Gunner);

        Assert.Equal(1, report.Failures);
        Assert.Contains(report.Items, i => !i.Ok && i.What == "自己职业的角色脚本一个成长类型块都没有");
        Assert.Equal(Header("是", 0, "否"), report.Lines[0]);
    }

    [Theory]
    [InlineData(ChrState.NotListed)]
    [InlineData(ChrState.FileMissing)]
    public void The_check_reports_an_unreadable_chr_and_stops_there(ChrState state)
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.Evaluate(MakeDataWith(Female, state), Female);

        Assert.Equal(1, report.Failures);
        Assert.Equal(new[] { (true, "鬼剑士的角色脚本读不出,没有对照"), (false, "自己职业的角色脚本读不出") }, report.Items);
        Assert.Empty(report.Lines);
    }

    [Fact]
    public void The_check_does_not_throw_when_the_data_has_no_characters_at_all()
    {
        var empty = new GameData(new Fixture().Build());

        GunnerGrowthCheck.Report gunner = GunnerGrowthCheck.Evaluate(empty, Gunner);
        GunnerGrowthCheck.Report control = GunnerGrowthCheck.EvaluateControl(empty);

        Assert.Equal(2, gunner.Failures);
        Assert.Empty(gunner.Lines);
        Assert.Equal(1, control.Failures);
        Assert.Empty(control.Lines);
    }

    // 对照:鬼剑士取自己的成长、其余 8 个非枪手职业退回鬼剑士曲线,共 9 个职业(0 到 10 里去掉 2 与 5)。
    [Fact]
    public void The_control_section_passes_when_only_the_gunners_take_their_own_growth()
    {
        GunnerGrowthCheck.Report report = GunnerGrowthCheck.EvaluateControl(MakeData());

        Assert.Equal(0, report.Failures);
        Assert.Equal(new[] { Control }, report.Lines);
        Assert.Equal(2, report.Items.Count);                 // 鬼剑士脚本读得出 + 成长来源不变
    }

    // ───────────────────────── 屏蔽脚本来源 ─────────────────────────

    [Fact]
    public void The_masked_source_hides_only_the_named_script_whatever_its_spelling()
    {
        MemoryScriptSource inner = new MemoryScriptSource().Add("character/gunner/test.chr", "a").Add("character/other/test.chr", "b");
        var masked = new MaskedScriptSource(inner, "Character\\Gunner\\Test.chr");

        Assert.False(masked.TryRead("character/gunner/test.chr", out byte[] hidden));
        Assert.Null(hidden);
        Assert.True(masked.TryRead("character/other/test.chr", out byte[] shown));
        Assert.NotNull(shown);
        Assert.False(masked.TryRead("CHARACTER\\Gunner/./Test.CHR", out byte[] spelled));      // 读的人换了写法(大小写、反斜杠、点段)也一样读不到
        Assert.Null(spelled);
        Assert.True(inner.TryRead("character/gunner/test.chr", out _));        // 原来源没动
    }

    // 读的路径也按 PVF 规则规范化:内层来源自己会把读来的路径规范化时(换了写法的读本来读得到),屏蔽也要拦住——
    // 不能指望内层只认规范写法(MemoryScriptSource 就是这样,所以上一个测试里换写法的读靠内层本身就读不到,证明不了这一点)。
    [Fact]
    public void The_masked_source_hides_the_script_from_an_inner_source_that_normalizes_what_it_reads()
    {
        var masked = new MaskedScriptSource(new NormalizingSource("character/gunner/test.chr", "character/other/test.chr"), "character/gunner/test.chr");

        Assert.False(masked.TryRead("CHARACTER\\Gunner/./Test.CHR", out byte[] spelled));
        Assert.Null(spelled);
        Assert.False(masked.TryRead("character/other/../gunner/test.chr", out byte[] folded));
        Assert.Null(folded);
        Assert.True(masked.TryRead("Character\\Other\\TEST.chr", out byte[] shown));        // 没藏的脚本换了写法照样读得到(规范化由内层负责)
        Assert.NotNull(shown);
    }

    /// <summary>读的时候先把路径规范化再查的内层来源(测试用)。</summary>
    private sealed class NormalizingSource : IScriptSource
    {
        private readonly HashSet<string> _paths;

        public NormalizingSource(params string[] paths)
        {
            _paths = new HashSet<string>(paths.Select(PvfPath.Normalize));
        }

        public bool TryRead(string path, out byte[] data)
        {
            data = _paths.Contains(PvfPath.Normalize(path)) ? new byte[] { 1 } : null;
            return data != null;
        }
    }

    [Fact]
    public void The_masked_source_needs_an_inner_source()
    {
        ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => new MaskedScriptSource(null!, "a.chr"));
        Assert.Equal("inner", ex.ParamName);
    }
}
