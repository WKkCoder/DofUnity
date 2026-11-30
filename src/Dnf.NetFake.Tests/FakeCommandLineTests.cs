namespace Dnf.NetFake.Tests;

/// <summary>命令行与环境变量:默认不开严格模式;<c>--strict</c> 或 <c>DNF_NETFAKE_STRICT=1</c> 才开;两个时长选项的取值范围。</summary>
public sealed class FakeCommandLineTests
{
    private static FakeCommandLine Parse(string env, params string[] args)
    {
        Assert.True(FakeCommandLine.TryParse(args, env, out FakeCommandLine result), "应当解析成功: " + string.Join(" ", args));
        return result;
    }

    private static void AssertRejected(string env, params string[] args)
    {
        Assert.False(FakeCommandLine.TryParse(args, env, out FakeCommandLine result), "应当被拒绝: " + string.Join(" ", args));
        Assert.Null(result);
    }

    [Fact]
    public void Defaults_leave_strict_mode_off_with_the_documented_timings()
    {
        FakeCommandLine cl = Parse(null);

        Assert.False(cl.Strict);
        Assert.Equal(120, cl.LoadTimeoutSeconds);
        Assert.Equal(300, cl.KeepaliveSeconds);
        Assert.False(cl.Help);
        Assert.Equal(FakeFaultMode.None, cl.Fault);
        Assert.Equal(FakeReturnSignalMode.AreaPair, cl.ReturnSignal);
        Assert.Equal(1, cl.RoomCount);
        Assert.Equal(2, cl.MonsterCount);
        Assert.Equal(1, cl.DungeonId);
        Assert.Equal("syn01", cl.ChannelName);
        Assert.Null(cl.ReadyFile);
        Assert.Null(cl.DevRootDir);

        FakeChannelScenario scenario = cl.ToScenario();
        Assert.False(scenario.Strict.Enabled);
    }

    [Fact]
    public void The_strict_flag_turns_strict_mode_on()
    {
        Assert.True(Parse(null, "--strict").Strict);
        Assert.True(Parse("0", "--strict").Strict);
    }

    [Fact]
    public void The_environment_variable_set_to_1_turns_strict_mode_on_without_any_flag()
    {
        Assert.True(Parse("1").Strict);
        Assert.True(Parse("1", "--rooms", "2").Strict);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("on")]
    [InlineData("11")]
    [InlineData(" 1")]
    public void Any_other_environment_value_leaves_strict_mode_off(string env)
    {
        Assert.False(Parse(env).Strict);
    }

    [Fact]
    public void The_environment_variable_name_is_the_documented_one()
    {
        Assert.Equal("DNF_NETFAKE_STRICT", FakeStrictOptions.EnvironmentVariableName);
    }

    [Fact]
    public void The_two_duration_options_are_read_and_flow_into_the_scenario()
    {
        FakeCommandLine cl = Parse(null, "--strict", "--load-timeout-seconds", "7", "--keepalive-seconds", "11");

        Assert.Equal(7, cl.LoadTimeoutSeconds);
        Assert.Equal(11, cl.KeepaliveSeconds);

        FakeChannelScenario scenario = cl.ToScenario();
        Assert.True(scenario.Strict.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(7), scenario.Strict.LoadTimeout);
        Assert.Equal(TimeSpan.FromSeconds(11), scenario.Strict.KeepaliveInterval);
    }

    [Fact]
    public void The_duration_options_without_strict_are_accepted_but_leave_the_mode_off()
    {
        FakeCommandLine cl = Parse(null, "--load-timeout-seconds", "5");

        Assert.False(cl.Strict);
        Assert.False(cl.ToScenario().Strict.Enabled);
    }

    [Theory]
    [InlineData("--load-timeout-seconds", "0")]
    [InlineData("--load-timeout-seconds", "86401")]
    [InlineData("--load-timeout-seconds", "-5")]
    [InlineData("--load-timeout-seconds", "abc")]
    [InlineData("--load-timeout-seconds", "1.5")]
    [InlineData("--keepalive-seconds", "0")]
    [InlineData("--keepalive-seconds", "86401")]
    [InlineData("--keepalive-seconds", "x")]
    public void Out_of_range_or_malformed_durations_are_rejected(string option, string value)
    {
        AssertRejected(null, option, value);
    }

    [Theory]
    [InlineData("--load-timeout-seconds")]
    [InlineData("--keepalive-seconds")]
    [InlineData("--ready-file")]
    [InlineData("--write-dev-root")]
    [InlineData("--fault")]
    [InlineData("--rooms")]
    [InlineData("--monsters")]
    [InlineData("--dungeon-id")]
    [InlineData("--channel-name")]
    public void An_option_missing_its_value_is_rejected(string option)
    {
        AssertRejected(null, option);
    }

    [Fact]
    public void The_duration_limits_themselves_are_accepted()
    {
        Assert.Equal(1, Parse(null, "--load-timeout-seconds", "1").LoadTimeoutSeconds);
        Assert.Equal(86400, Parse(null, "--load-timeout-seconds", "86400").LoadTimeoutSeconds);
        Assert.Equal(1, Parse(null, "--keepalive-seconds", "1").KeepaliveSeconds);
        Assert.Equal(86400, Parse(null, "--keepalive-seconds", "86400").KeepaliveSeconds);
    }

    [Fact]
    public void The_two_fault_knobs_are_off_by_default()
    {
        FakeCommandLine cl = Parse(null, "--strict");

        Assert.Null(cl.EplpRejectCode);
        Assert.False(cl.WithholdReturnString);
        FakeChannelScenario scenario = cl.ToScenario();
        Assert.Null(scenario.Strict.EplpRejectCode);
        Assert.False(scenario.Strict.WithholdReturnString);
    }

    [Fact]
    public void The_two_fault_knobs_are_read_and_flow_into_the_strict_scenario()
    {
        FakeCommandLine cl = Parse(null, "--strict", "--eplp-reject-code", "133", "--withhold-return-string");

        Assert.Equal((byte)133, cl.EplpRejectCode);
        Assert.True(cl.WithholdReturnString);
        FakeChannelScenario scenario = cl.ToScenario();
        Assert.True(scenario.Strict.Enabled);
        Assert.Equal((byte)133, scenario.Strict.EplpRejectCode);
        Assert.True(scenario.Strict.WithholdReturnString);
    }

    [Fact]
    public void The_fault_knobs_without_strict_are_accepted_but_not_applied()
    {
        FakeCommandLine cl = Parse(null, "--eplp-reject-code", "8", "--withhold-return-string");

        Assert.False(cl.Strict);
        FakeChannelScenario scenario = cl.ToScenario();
        Assert.False(scenario.Strict.Enabled);
        Assert.Null(scenario.Strict.EplpRejectCode);
        Assert.False(scenario.Strict.WithholdReturnString);
    }

    [Fact]
    public void The_reject_code_limits_are_accepted()
    {
        Assert.Equal((byte)1, Parse(null, "--eplp-reject-code", "1").EplpRejectCode);
        Assert.Equal((byte)255, Parse(null, "--eplp-reject-code", "255").EplpRejectCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("256")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")]
    public void An_out_of_range_or_malformed_reject_code_is_rejected(string value)
    {
        AssertRejected(null, "--eplp-reject-code", value);
    }

    [Fact]
    public void The_reject_code_option_missing_its_value_is_rejected()
    {
        AssertRejected(null, "--eplp-reject-code");
    }

    [Fact]
    public void The_strict_start_line_without_knobs_is_byte_identical_to_the_one_before_the_knobs_existed()
    {
        Assert.Equal("DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300", Parse(null, "--strict").StrictStartLine());
        Assert.Equal(
            "DNF_NETFAKE strict on load_timeout_s=7 keepalive_s=9",
            Parse(null, "--strict", "--load-timeout-seconds", "7", "--keepalive-seconds", "9").StrictStartLine());
    }

    [Fact]
    public void The_strict_start_line_names_only_the_knobs_that_were_given()
    {
        Assert.Equal(
            "DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300 eplp_reject_code=133",
            Parse(null, "--strict", "--eplp-reject-code", "133").StrictStartLine());
        Assert.Equal(
            "DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300 withhold_return_string=on",
            Parse(null, "--strict", "--withhold-return-string").StrictStartLine());
        Assert.Equal(
            "DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300 eplp_reject_code=8 withhold_return_string=on",
            Parse(null, "--strict", "--withhold-return-string", "--eplp-reject-code", "8").StrictStartLine());
    }

    [Fact]
    public void The_usage_line_lists_both_knobs_with_their_ranges_and_says_they_only_work_in_strict_mode()
    {
        Assert.Contains("[--eplp-reject-code <1..255>]", FakeCommandLine.UsageText);
        Assert.Contains("[--withhold-return-string]", FakeCommandLine.UsageText);
        Assert.Contains("命令 1/75 被拒", FakeCommandLine.UsageText);
        Assert.Contains("3 字节失败应答 [0, 码, 命令]", FakeCommandLine.UsageText);
        Assert.Contains("被受理但不推回城通知", FakeCommandLine.UsageText);
        Assert.Contains("这两个只在严格模式生效", FakeCommandLine.UsageText);
        // 既有选项的用法一字不丢
        Assert.StartsWith("用法: dnf-netfake [--ready-file <路径>] [--write-dev-root <目录>] ", FakeCommandLine.UsageText);
        Assert.Contains("[--strict] [--load-timeout-seconds <1..86400>] [--keepalive-seconds <1..86400>]", FakeCommandLine.UsageText);
        Assert.Contains("DNF_NETFAKE_STRICT=1", FakeCommandLine.UsageText);
    }

    [Fact]
    public void The_existing_options_still_parse_as_before()
    {
        FakeCommandLine cl = Parse(null,
            "--ready-file", "ready.txt", "--write-dev-root", "root", "--fault", "settle_incomplete", "--return-signal", "noti2",
            "--rooms", "3", "--monsters", "4", "--dungeon-id", "5", "--channel-name", "synx");

        Assert.Equal("ready.txt", cl.ReadyFile);
        Assert.Equal("root", cl.DevRootDir);
        Assert.Equal(FakeFaultMode.SettleIncomplete, cl.Fault);
        Assert.Equal(FakeReturnSignalMode.Noti2, cl.ReturnSignal);
        Assert.Equal(3, cl.RoomCount);
        Assert.Equal(4, cl.MonsterCount);
        Assert.Equal(5, cl.DungeonId);
        Assert.Equal("synx", cl.ChannelName);
    }

    [Theory]
    [InlineData("--rooms", "0")]
    [InlineData("--rooms", "9")]
    [InlineData("--monsters", "0")]
    [InlineData("--monsters", "17")]
    [InlineData("--dungeon-id", "65536")]
    [InlineData("--fault", "nope")]
    [InlineData("--return-signal", "other")]
    [InlineData("--channel-name", "")]
    [InlineData("--bogus", "1")]
    public void The_existing_validation_still_applies(string option, string value)
    {
        AssertRejected(null, option, value);
    }

    [Fact]
    public void Help_is_recognised_and_stops_parsing()
    {
        Assert.True(Parse(null, "-h").Help);
        Assert.True(Parse(null, "--help", "--bogus").Help);
    }

    [Fact]
    public void The_scenario_lays_the_rooms_out_in_a_row_with_numbered_monsters()
    {
        FakeChannelScenario scenario = Parse(null, "--rooms", "3", "--monsters", "2", "--dungeon-id", "77").ToScenario();

        Assert.Equal(3, scenario.Rooms.Count);
        for (int r = 0; r < 3; r++)
        {
            Assert.Equal(r, scenario.Rooms[r].CellX);
            Assert.Equal(0, scenario.Rooms[r].CellY);
            Assert.Equal(905 + r, scenario.Rooms[r].MapId);
            Assert.Equal(new[] { 9100 + (100 * r), 9101 + (100 * r) }, scenario.Rooms[r].MonsterServerIds);
        }
        Assert.Contains((ushort)77, scenario.Permissions.ConvertAll(p => p.DungeonId));
    }
}
