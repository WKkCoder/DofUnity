namespace Dnf.NetFake.Tests;

/// <summary>
/// 命令行旋钮 <c>--card-reveal-ms &lt;0..60000&gt;</c>(S-6):解析的取值范围与非法输入、严格与非严格的效果、环境变量打开严格模式时的效果、
/// 启动行回显("只有给了才追加",没给时与加旋钮之前字节一致)、用法行、以及严格缺省 4000。
/// </summary>
public sealed class FakeCardRevealCommandLineTests
{
    private const string BaseStartLine = "DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300";

    private static FakeCommandLine Parse(string env, params string[] args)
    {
        Assert.True(FakeCommandLine.TryParse(args, env, out FakeCommandLine result), "应当解析成功: " + string.Join(" ", args));
        return result;
    }

    private static void AssertRejected(params string[] args)
    {
        Assert.False(FakeCommandLine.TryParse(args, null, out FakeCommandLine result), "应当被拒绝: " + string.Join(" ", args));
        Assert.Null(result);
    }

    [Fact]
    public void Without_the_option_the_value_is_null_and_the_strict_scenario_keeps_the_4000_default()
    {
        FakeCommandLine cl = Parse(null, "--strict");

        Assert.Null(cl.CardRevealMs);
        Assert.Equal(4000, cl.ToScenario().Strict.CardRevealMs);
        Assert.Equal(FakeStrictOptions.DefaultCardRevealMs, cl.ToScenario().Strict.CardRevealMs);
    }

    [Fact]
    public void The_maximum_is_60000()
    {
        Assert.Equal(60000, FakeCommandLine.MaxCardRevealMs);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("2500", 2500)]
    [InlineData("4000", 4000)]
    [InlineData("59999", 59999)]
    [InlineData("60000", 60000)]
    public void A_value_inside_the_range_is_read_and_flows_into_the_strict_scenario(string text, int expected)
    {
        FakeCommandLine cl = Parse(null, "--strict", "--card-reveal-ms", text);

        Assert.Equal(expected, cl.CardRevealMs);
        FakeChannelScenario scenario = cl.ToScenario();
        Assert.True(scenario.Strict.Enabled);
        Assert.Equal(expected, scenario.Strict.CardRevealMs);
    }

    [Theory]
    [InlineData("60001")]
    [InlineData("100000")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData(" 5")]
    [InlineData("5 ")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("4e3")]
    [InlineData("")]
    [InlineData("2147483648")]
    public void An_out_of_range_or_malformed_value_is_rejected(string text)
    {
        AssertRejected("--strict", "--card-reveal-ms", text);
        AssertRejected("--card-reveal-ms", text);
    }

    [Fact]
    public void The_option_missing_its_value_is_rejected()
    {
        AssertRejected("--card-reveal-ms");
        AssertRejected("--strict", "--card-reveal-ms");
    }

    [Fact]
    public void Without_strict_mode_the_option_is_accepted_but_not_applied()
    {
        FakeCommandLine cl = Parse(null, "--card-reveal-ms", "7");

        Assert.False(cl.Strict);
        Assert.Equal(7, cl.CardRevealMs);                                       // 读到了
        FakeChannelScenario scenario = cl.ToScenario();
        Assert.False(scenario.Strict.Enabled);
        Assert.Equal(FakeStrictOptions.DefaultCardRevealMs, scenario.Strict.CardRevealMs);   // 没落到剧本里
    }

    [Fact]
    public void The_strict_environment_variable_makes_the_option_take_effect_like_the_flag()
    {
        FakeCommandLine cl = Parse("1", "--card-reveal-ms", "0");

        Assert.True(cl.Strict);
        Assert.Equal(0, cl.ToScenario().Strict.CardRevealMs);
        Assert.Equal(BaseStartLine + " card_reveal_ms=0", cl.StrictStartLine());
    }

    [Fact]
    public void The_start_line_without_the_option_is_byte_identical_to_the_one_before_it_existed()
    {
        Assert.Equal(BaseStartLine, Parse(null, "--strict").StrictStartLine());
        Assert.Equal(BaseStartLine, Parse("1").StrictStartLine());
        Assert.Equal(
            "DNF_NETFAKE strict on load_timeout_s=7 keepalive_s=9 eplp_reject_code=133 withhold_return_string=on",
            Parse(null, "--strict", "--load-timeout-seconds", "7", "--keepalive-seconds", "9", "--eplp-reject-code", "133", "--withhold-return-string").StrictStartLine());
    }

    [Fact]
    public void The_start_line_echoes_the_option_only_when_it_was_given_even_when_it_equals_the_default()
    {
        Assert.Equal(BaseStartLine + " card_reveal_ms=2500", Parse(null, "--strict", "--card-reveal-ms", "2500").StrictStartLine());
        Assert.Equal(BaseStartLine + " card_reveal_ms=4000", Parse(null, "--strict", "--card-reveal-ms", "4000").StrictStartLine());
        Assert.Equal(BaseStartLine + " card_reveal_ms=0", Parse(null, "--strict", "--card-reveal-ms", "0").StrictStartLine());
        Assert.Equal(BaseStartLine + " card_reveal_ms=60000", Parse(null, "--strict", "--card-reveal-ms", "60000").StrictStartLine());
    }

    [Fact]
    public void The_start_line_puts_the_new_knob_after_the_two_fault_knobs()
    {
        Assert.Equal(
            BaseStartLine + " eplp_reject_code=8 withhold_return_string=on card_reveal_ms=500",
            Parse(null, "--strict", "--card-reveal-ms", "500", "--withhold-return-string", "--eplp-reject-code", "8").StrictStartLine());
        Assert.Equal(
            BaseStartLine + " withhold_return_string=on card_reveal_ms=500",
            Parse(null, "--strict", "--withhold-return-string", "--card-reveal-ms", "500").StrictStartLine());
        Assert.Equal(
            BaseStartLine + " eplp_reject_code=8 card_reveal_ms=500",
            Parse(null, "--strict", "--eplp-reject-code", "8", "--card-reveal-ms", "500").StrictStartLine());
    }

    [Fact]
    public void The_usage_line_names_the_option_its_range_the_default_and_that_it_only_works_in_strict_mode()
    {
        string usage = FakeCommandLine.UsageText;

        Assert.Contains("[--card-reveal-ms <0..60000>]", usage);
        Assert.Contains("选牌 1/74 之后这么多毫秒内到的结算菜单命令 1/75 被静默忽略", usage);
        Assert.Contains("缺省 4000", usage);
        Assert.Contains("0 = 不等", usage);
        Assert.EndsWith("只在严格模式生效)", usage);
        Assert.Equal(1, CountOf(usage, "--card-reveal-ms"));
    }

    [Fact]
    public void The_existing_options_still_parse_next_to_the_new_one()
    {
        FakeCommandLine cl = Parse(null,
            "--ready-file", "ready.txt", "--fault", "settle_incomplete", "--rooms", "3", "--strict", "--card-reveal-ms", "10",
            "--job", "2", "--level", "70");

        Assert.Equal("ready.txt", cl.ReadyFile);
        Assert.Equal(FakeFaultMode.SettleIncomplete, cl.Fault);
        Assert.Equal(3, cl.RoomCount);
        Assert.Equal(10, cl.CardRevealMs);
        Assert.Equal((byte)2, cl.Job);
        Assert.Equal((byte)70, cl.Level);
    }

    [Fact]
    public void Help_still_stops_parsing_before_the_new_option_is_read()
    {
        FakeCommandLine cl = Parse(null, "--help", "--card-reveal-ms", "bogus");

        Assert.True(cl.Help);
        Assert.Null(cl.CardRevealMs);
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(part, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += part.Length;
        }
        return count;
    }
}
