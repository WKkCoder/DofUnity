using Dnf.Play;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2 角色门(<see cref="OnlineAutoGate"/>)与门参数(<c>-dnfonlineauto-maxlevel</c>、<c>-dnfonlineauto-requireslayer</c>)的纯函数测试:
/// 判定的全组合表(期望值全是手算的字面量)、边界(等级恰等于上限通过、两条都不合格先报职业)、
/// 参数解析的合法/非法/边界、<see cref="OnlineAutoOptions.ToString"/> 的输出(缺省一字节不变、不带任何账号口令路径)。
/// </summary>
public sealed class OnlineAutoGateTests
{
    private static OnlineAutoOptions Gate(int? maxLevel, bool requireSlayer)
    {
        return new OnlineAutoOptions(maxLevel: maxLevel, requireSlayer: requireSlayer);
    }

    // ------------------------------------------------------------------ 判定表

    [Fact]
    public void The_swordman_job_id_the_gate_compares_against_is_zero()
    {
        // 门不发明职业映射,只认 OnlineHeroProfile.SwordmanJobId;这里把它钉成字面量 0(线上职业字节里鬼剑士 = 0),被改了测试会先红。
        Assert.Equal(0, OnlineHeroProfile.SwordmanJobId);
    }

    [Theory]
    // 没开门:什么角色都通过
    [InlineData(null, false, 0, 1, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, false, 0, 99, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, false, 3, 255, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, false, 255, 0, OnlineAutoGateVerdict.Pass)]
    // 只要求鬼剑士:职业 0 通过(与等级无关),其余职业一律拒绝
    [InlineData(null, true, 0, 1, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, true, 0, 99, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, true, 0, 255, OnlineAutoGateVerdict.Pass)]
    [InlineData(null, true, 1, 1, OnlineAutoGateVerdict.RejectJob)]
    [InlineData(null, true, 2, 99, OnlineAutoGateVerdict.RejectJob)]
    [InlineData(null, true, 255, 50, OnlineAutoGateVerdict.RejectJob)]
    // 只设等级上限 10:等级 ≤ 10 通过(恰好 10 通过),> 10 拒绝;职业无关
    [InlineData(10, false, 0, 0, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, false, 0, 9, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, false, 0, 10, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, false, 0, 11, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(10, false, 0, 99, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(10, false, 0, 255, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(10, false, 7, 10, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, false, 7, 11, OnlineAutoGateVerdict.RejectLevel)]
    // 等级上限的两端:1 与 99
    [InlineData(1, false, 0, 0, OnlineAutoGateVerdict.Pass)]
    [InlineData(1, false, 0, 1, OnlineAutoGateVerdict.Pass)]
    [InlineData(1, false, 0, 2, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(99, false, 0, 99, OnlineAutoGateVerdict.Pass)]
    [InlineData(99, false, 0, 100, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(99, false, 0, 255, OnlineAutoGateVerdict.RejectLevel)]
    // 两个条件都开(等级上限 10 + 要求鬼剑士):职业先于等级报
    [InlineData(10, true, 0, 10, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, true, 0, 0, OnlineAutoGateVerdict.Pass)]
    [InlineData(10, true, 0, 11, OnlineAutoGateVerdict.RejectLevel)]
    [InlineData(10, true, 1, 10, OnlineAutoGateVerdict.RejectJob)]
    [InlineData(10, true, 1, 9, OnlineAutoGateVerdict.RejectJob)]
    [InlineData(10, true, 1, 11, OnlineAutoGateVerdict.RejectJob)]
    [InlineData(10, true, 255, 255, OnlineAutoGateVerdict.RejectJob)]
    public void Evaluate_returns_the_hand_computed_verdict_for_every_combination(int? maxLevel, bool requireSlayer, int job, int level, OnlineAutoGateVerdict expected)
    {
        Assert.Equal(expected, OnlineAutoGate.Evaluate((byte)job, (byte)level, Gate(maxLevel, requireSlayer)));
    }

    [Fact]
    public void Evaluate_rejects_a_null_options_argument()
    {
        Assert.Throws<ArgumentNullException>(() => OnlineAutoGate.Evaluate(0, 1, null));
    }

    [Fact]
    public void The_reason_codes_are_job_and_level_and_a_pass_has_none()
    {
        Assert.Equal("job", OnlineAutoGate.Reason(OnlineAutoGateVerdict.RejectJob));
        Assert.Equal("level", OnlineAutoGate.Reason(OnlineAutoGateVerdict.RejectLevel));
        Assert.Null(OnlineAutoGate.Reason(OnlineAutoGateVerdict.Pass));
    }

    // ------------------------------------------------------------------ 选项

    [Fact]
    public void The_gate_is_off_by_default_and_the_default_text_is_unchanged()
    {
        var def = new OnlineAutoOptions();
        Assert.Null(def.MaxLevel);
        Assert.False(def.RequireSlayer);
        Assert.False(def.GateEnabled);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", def.ToString());
    }

    [Fact]
    public void The_gate_is_enabled_by_either_condition_and_shows_up_in_the_text_as_numbers_and_flags_only()
    {
        Assert.True(Gate(10, false).GateEnabled);
        Assert.True(Gate(null, true).GateEnabled);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10)", Gate(10, false).ToString());
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,requireSlayer=true)", Gate(null, true).ToString());
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=99,requireSlayer=true)", Gate(99, true).ToString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public void The_level_limit_accepts_the_two_ends_of_its_range(int limit)
    {
        Assert.Equal(limit, new OnlineAutoOptions(maxLevel: limit).MaxLevel);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-1)]
    public void The_level_limit_outside_1_to_99_is_refused_by_the_constructor(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineAutoOptions(maxLevel: limit));
    }

    // ------------------------------------------------------------------ 解析

    private static (bool Ok, OnlineAutoOptions Options, string Ignored, string Error) Parse(params string[] args)
    {
        bool ok = OnlineAutoOptions.TryParse(args, onlineMode: true, out OnlineAutoOptions options, out string ignored, out string error);
        return (ok, options, ignored, error);
    }

    [Fact]
    public void Both_gate_flags_parse_next_to_the_older_ones_and_do_not_swallow_their_neighbours()
    {
        var r = Parse("-dnfonline", "-dnfonlineauto", "-dnfonlineauto-requireslayer", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-char", "2");

        Assert.True(r.Ok);
        Assert.Null(r.Error);
        Assert.Null(r.Ignored);
        Assert.NotNull(r.Options);
        Assert.Equal(10, r.Options.MaxLevel);
        Assert.True(r.Options.RequireSlayer);
        Assert.Equal(2, r.Options.CharacterSlot);                    // 无值的 requireslayer 没把后面的 -dnfonlineauto-maxlevel 当成自己的值
    }

    [Fact]
    public void Without_the_gate_flags_the_options_have_no_gate()
    {
        var r = Parse("-dnfonline", "-dnfonlineauto");

        Assert.True(r.Ok);
        Assert.NotNull(r.Options);
        Assert.Null(r.Options.MaxLevel);
        Assert.False(r.Options.RequireSlayer);
        Assert.False(r.Options.GateEnabled);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("10", 10)]
    [InlineData("99", 99)]
    [InlineData("010", 10)]
    public void The_level_limit_value_parses_inside_the_range_including_both_ends(string text, int expected)
    {
        var r = Parse("-dnfonline", "-dnfonlineauto", "-dnfonlineauto-maxlevel", text);

        Assert.True(r.Ok);
        Assert.Equal(expected, r.Options.MaxLevel);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("10x")]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("-dnfonlineauto-requireslayer")]
    public void A_bad_level_limit_value_is_refused_with_the_exact_error_code_and_no_options(string text)
    {
        var r = Parse("-dnfonline", "-dnfonlineauto", "-dnfonlineauto-maxlevel", text);

        Assert.False(r.Ok);
        Assert.Null(r.Options);
        Assert.Equal("BadMaxLevel", r.Error);
    }

    [Fact]
    public void A_level_limit_flag_with_no_value_at_all_is_refused()
    {
        var r = Parse("-dnfonline", "-dnfonlineauto", "-dnfonlineauto-maxlevel");

        Assert.False(r.Ok);
        Assert.Equal("BadMaxLevel", r.Error);
    }

    [Fact]
    public void A_bad_level_limit_is_refused_even_when_the_online_switch_is_missing()
    {
        // 与既有参数一致:值写错总是报错(不因为没带 -dnfonline 被悄悄忽略),无人值守时写错的门不能当没写
        bool ok = OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-maxlevel", "0" }, onlineMode: false, out OnlineAutoOptions options, out string ignored, out string error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Null(ignored);
        Assert.Equal("BadMaxLevel", error);
    }

    [Fact]
    public void Gate_flags_without_the_auto_switch_or_without_online_mode_yield_no_options()
    {
        var noAuto = Parse("-dnfonline", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-requireslayer");
        Assert.True(noAuto.Ok);
        Assert.Null(noAuto.Options);
        Assert.Null(noAuto.Ignored);

        bool ok = OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-maxlevel", "10" }, onlineMode: false, out OnlineAutoOptions opt, out string ignored, out string error);
        Assert.True(ok);
        Assert.Null(opt);
        Assert.Equal("NeedsDnfonline", ignored);
        Assert.Null(error);
    }

    [Fact]
    public void The_options_text_with_the_gate_never_echoes_credentials_or_paths()
    {
        var r = Parse(
            "-dnfonline", "-dnfonlineuser", "SecretUser901", "-dnfnetroot", "/secret/local/path",
            "-dnfonlineauto", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-requireslayer");

        Assert.True(r.Ok);
        string text = r.Options.ToString();
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10,requireSlayer=true)", text);
        Assert.DoesNotContain("SecretUser901", text);
        Assert.DoesNotContain("/secret/local/path", text);
    }
}
