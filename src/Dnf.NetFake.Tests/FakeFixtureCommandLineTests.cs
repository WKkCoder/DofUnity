namespace Dnf.NetFake.Tests;

/// <summary>
/// 第一个角色的夹具选项(<c>--job</c>、<c>--level</c>、<c>--equip</c>、<c>--skill</c>、<c>--sp</c>)的命令行解析:
/// 默认全关、值域边界、非法与重复、与其余选项自由组合、用法文字。号码全是编的,假服不查任何目录。
/// </summary>
public sealed class FakeFixtureCommandLineTests
{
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
    public void Without_any_fixture_option_everything_is_off_and_the_first_character_keeps_the_scenario_defaults()
    {
        FakeCommandLine cl = Parse(null);

        Assert.Null(cl.Job);
        Assert.Null(cl.Level);
        Assert.Empty(cl.Equips);
        Assert.Empty(cl.Skills);
        Assert.Equal((ushort)0, cl.PveRemainSp);

        FakeChannelScenario scenario = cl.ToScenario();
        Assert.Single(scenario.Characters);
        FakeCharacterDef first = scenario.Characters[0];
        Assert.Equal((ushort)901, first.Uid);
        Assert.Equal("Hero901", first.Name);
        Assert.Equal((byte)0, first.Job);
        Assert.Equal((byte)15, first.Level);
        Assert.Empty(first.Equips);
        Assert.Empty(first.Skills);
        Assert.Equal((ushort)0, first.PveRemainSp);
    }

    [Fact]
    public void All_five_options_are_read_and_land_on_the_first_character_only()
    {
        FakeCommandLine cl = Parse(null,
            "--job", "2", "--level", "70",
            "--equip", "10=970001", "--equip", "3=970002",
            "--skill", "0=91:5", "--skill", "198=92:1", "--skill", "6=93:0",
            "--sp", "12");

        Assert.Equal((byte)2, cl.Job);
        Assert.Equal((byte)70, cl.Level);
        Assert.Equal(new[] { new FakeEquipEntry(10, 970001u), new FakeEquipEntry(3, 970002u) }, cl.Equips);
        Assert.Equal(new[] { new FakeSkillEntry(0, 91, 5), new FakeSkillEntry(198, 92, 1), new FakeSkillEntry(6, 93, 0) }, cl.Skills);
        Assert.Equal((ushort)12, cl.PveRemainSp);

        FakeChannelScenario scenario = cl.ToScenario();
        Assert.Single(scenario.Characters);
        FakeCharacterDef first = scenario.Characters[0];
        Assert.Equal((byte)2, first.Job);
        Assert.Equal((byte)70, first.Level);
        Assert.Equal(new[] { new FakeEquipEntry(10, 970001u), new FakeEquipEntry(3, 970002u) }, first.Equips);
        Assert.Equal(new[] { new FakeSkillEntry(0, 91, 5), new FakeSkillEntry(198, 92, 1), new FakeSkillEntry(6, 93, 0) }, first.Skills);
        Assert.Equal((ushort)12, first.PveRemainSp);
        // 夹具之外的角色字段与选角的唯一号不动
        Assert.Equal((ushort)901, first.Uid);
        Assert.Equal("Hero901", first.Name);
        Assert.Equal((ushort)901, scenario.CharacterUniqueId);
    }

    [Fact]
    public void Giving_only_the_job_or_only_the_level_leaves_the_other_field_at_its_default()
    {
        FakeCharacterDef jobOnly = Parse(null, "--job", "2").ToScenario().Characters[0];
        Assert.Equal((byte)2, jobOnly.Job);
        Assert.Equal((byte)15, jobOnly.Level);
        Assert.Empty(jobOnly.Equips);
        Assert.Empty(jobOnly.Skills);

        FakeCharacterDef levelOnly = Parse(null, "--level", "60").ToScenario().Characters[0];
        Assert.Equal((byte)0, levelOnly.Job);
        Assert.Equal((byte)60, levelOnly.Level);
    }

    [Fact]
    public void Each_value_range_accepts_both_of_its_limits()
    {
        Assert.Equal((byte)0, Parse(null, "--job", "0").Job);
        Assert.Equal((byte)10, Parse(null, "--job", "10").Job);
        Assert.Equal((byte)1, Parse(null, "--level", "1").Level);
        Assert.Equal((byte)99, Parse(null, "--level", "99").Level);
        Assert.Equal(new FakeEquipEntry(0, 1u), Assert.Single(Parse(null, "--equip", "0=1").Equips));
        Assert.Equal(new FakeEquipEntry(21, 4294967295u), Assert.Single(Parse(null, "--equip", "21=4294967295").Equips));
        Assert.Equal(new FakeSkillEntry(0, 1, 0), Assert.Single(Parse(null, "--skill", "0=1:0").Skills));
        Assert.Equal(new FakeSkillEntry(255, 255, 255), Assert.Single(Parse(null, "--skill", "255=255:255").Skills));
        Assert.Equal((ushort)0, Parse(null, "--skill", "0=1:1", "--sp", "0").PveRemainSp);
        Assert.Equal((ushort)65535, Parse(null, "--skill", "0=1:1", "--sp", "65535").PveRemainSp);
    }

    [Theory]
    [InlineData("--job", "11")]
    [InlineData("--job", "-1")]
    [InlineData("--job", "+2")]
    [InlineData("--job", " 2")]
    [InlineData("--job", "2.0")]
    [InlineData("--job", "two")]
    [InlineData("--job", "")]
    [InlineData("--job", "256")]
    [InlineData("--job", "4294967298")]
    [InlineData("--level", "0")]
    [InlineData("--level", "100")]
    [InlineData("--level", "-1")]
    [InlineData("--level", "x")]
    [InlineData("--level", "")]
    [InlineData("--level", "256")]
    [InlineData("--level", "4294967297")]
    [InlineData("--sp", "65536")]
    [InlineData("--sp", "-1")]
    [InlineData("--sp", "1.5")]
    [InlineData("--sp", "x")]
    [InlineData("--sp", "")]
    public void Out_of_range_or_malformed_scalar_values_are_rejected(string option, string value)
    {
        // --sp 要有 --skill 才合法:这里带上一个合法的 --skill,保证被拒的原因只可能是 --sp 自己的值
        AssertRejected(option == "--sp"
            ? new[] { "--skill", "0=1:1", option, value }
            : new[] { option, value });
    }

    [Theory]
    [InlineData("22=5")]
    [InlineData("255=5")]
    [InlineData("-1=5")]
    [InlineData("+10=5")]
    [InlineData(" 10=5")]
    [InlineData("10=0")]
    [InlineData("10=4294967296")]
    [InlineData("10=-5")]
    [InlineData("10=5.5")]
    [InlineData("10=x")]
    [InlineData("10=")]
    [InlineData("=5")]
    [InlineData("10")]
    [InlineData("10:5")]
    [InlineData("10=5=6")]
    [InlineData("a=5")]
    [InlineData("")]
    public void A_malformed_or_out_of_range_equip_value_is_rejected(string value)
    {
        AssertRejected("--equip", value);
    }

    [Theory]
    [InlineData("256=1:1")]
    [InlineData("-1=1:1")]
    [InlineData("+0=1:1")]
    [InlineData(" 0=1:1")]
    [InlineData("0=0:1")]
    [InlineData("0=256:1")]
    [InlineData("0=1:256")]
    [InlineData("0=1:-1")]
    [InlineData("0=1:1.5")]
    [InlineData("0=a:1")]
    [InlineData("0=1:a")]
    [InlineData("0=1")]
    [InlineData("0=1:")]
    [InlineData("0=:1")]
    [InlineData("=1:1")]
    [InlineData("0:1=1")]
    [InlineData("0=1:1:1")]
    [InlineData("0:1:1")]
    [InlineData("011")]
    [InlineData("")]
    public void A_malformed_or_out_of_range_skill_value_is_rejected(string value)
    {
        AssertRejected("--skill", value);
    }

    [Theory]
    [InlineData("--job")]
    [InlineData("--level")]
    [InlineData("--equip")]
    [InlineData("--skill")]
    [InlineData("--sp")]
    public void A_fixture_option_missing_its_value_is_rejected(string option)
    {
        AssertRejected(option);
        // 夹具选项排在别的合法选项之后、值缺失,同样被拒
        AssertRejected("--rooms", "2", "--skill", "0=1:1", option);
    }

    [Fact]
    public void The_same_equip_slot_twice_is_a_usage_error_even_with_the_same_item()
    {
        AssertRejected("--equip", "10=970001", "--equip", "10=970002");
        AssertRejected("--equip", "10=970001", "--equip", "10=970001");
        // 不同槽放同一个物品号是合法的(两只戒指之类)
        FakeCommandLine cl = Parse(null, "--equip", "10=970001", "--equip", "9=970001");
        Assert.Equal(2, cl.Equips.Count);
    }

    [Fact]
    public void The_same_skill_slot_twice_is_a_usage_error_even_with_the_same_skill()
    {
        AssertRejected("--skill", "0=91:1", "--skill", "0=92:2");
        AssertRejected("--skill", "0=91:1", "--skill", "0=91:1");
        // 不同槽放同一个技能号是合法的(树里同一技能出现在主行和页槽)
        FakeCommandLine cl = Parse(null, "--skill", "0=91:1", "--skill", "6=91:1");
        Assert.Equal(2, cl.Skills.Count);
    }

    [Fact]
    public void A_duplicate_slot_is_rejected_even_when_other_options_sit_between_the_two()
    {
        AssertRejected("--equip", "10=970001", "--job", "2", "--level", "9", "--equip", "10=970002");
        AssertRejected("--skill", "5=91:1", "--rooms", "2", "--sp", "3", "--skill", "5=92:1");
    }

    [Fact]
    public void Repeating_a_scalar_fixture_option_keeps_the_last_value_like_the_existing_options()
    {
        FakeCommandLine cl = Parse(null, "--job", "2", "--job", "5", "--level", "10", "--level", "80", "--skill", "0=91:1", "--sp", "1", "--sp", "9");

        Assert.Equal((byte)5, cl.Job);
        Assert.Equal((byte)80, cl.Level);
        Assert.Equal((ushort)9, cl.PveRemainSp);
    }

    [Fact]
    public void The_sp_option_alone_is_a_usage_error_because_there_is_no_skill_packet_to_carry_it()
    {
        AssertRejected("--sp", "5");
        AssertRejected("--sp", "0");
        AssertRejected("--job", "2", "--equip", "10=970001", "--sp", "5");
    }

    [Fact]
    public void The_sp_option_works_in_either_order_with_the_skill_option()
    {
        FakeCommandLine skillFirst = Parse(null, "--skill", "0=91:1", "--sp", "7");
        FakeCommandLine spFirst = Parse(null, "--sp", "7", "--skill", "0=91:1");

        Assert.Equal((ushort)7, skillFirst.PveRemainSp);
        Assert.Equal((ushort)7, spFirst.PveRemainSp);
        Assert.Equal((ushort)7, spFirst.ToScenario().Characters[0].PveRemainSp);
    }

    [Fact]
    public void Without_a_sp_option_the_remaining_points_are_zero()
    {
        Assert.Equal((ushort)0, Parse(null, "--skill", "0=91:1").ToScenario().Characters[0].PveRemainSp);
    }

    [Fact]
    public void Up_to_255_skill_entries_are_accepted_and_the_256th_is_a_usage_error()
    {
        // 槽号 0..255 共 256 个互不相同的值;技能包里每棵树的条数是一个字节,所以至多 255 条
        string[] Entries(int count)
        {
            var args = new List<string>();
            for (int slot = 0; slot < count; slot++)
            {
                args.Add("--skill");
                args.Add(slot + "=" + (1 + (slot % 255)) + ":1");
            }
            return args.ToArray();
        }

        Assert.Equal(255, Parse(null, Entries(255)).Skills.Count);
        AssertRejected(Entries(256));
    }

    [Fact]
    public void An_equip_list_may_fill_every_slot_the_host_knows()
    {
        var args = new List<string>();
        for (int slot = 0; slot <= 21; slot++)
        {
            args.Add("--equip");
            args.Add(slot + "=" + (970100 + slot));
        }

        FakeCommandLine cl = Parse(null, args.ToArray());
        Assert.Equal(22, cl.Equips.Count);
        Assert.Equal(new FakeEquipEntry(21, 970121u), cl.Equips[21]);
    }

    [Fact]
    public void The_given_order_is_kept_and_the_option_order_does_not_matter_for_the_result()
    {
        FakeCommandLine a = Parse(null, "--equip", "10=970001", "--skill", "0=91:1", "--job", "2", "--equip", "3=970002", "--level", "50");
        FakeCommandLine b = Parse(null, "--level", "50", "--job", "2", "--equip", "10=970001", "--equip", "3=970002", "--skill", "0=91:1");

        Assert.Equal(a.Job, b.Job);
        Assert.Equal(a.Level, b.Level);
        Assert.Equal(a.Equips, b.Equips);
        Assert.Equal(a.Skills, b.Skills);
        Assert.Equal(new[] { new FakeEquipEntry(10, 970001u), new FakeEquipEntry(3, 970002u) }, a.Equips);
    }

    [Fact]
    public void The_fixture_options_combine_freely_with_every_existing_option_in_both_modes()
    {
        string[] fixture = { "--job", "2", "--level", "70", "--equip", "10=970001", "--skill", "0=91:5", "--sp", "3" };
        string[] others =
        {
            "--ready-file", "ready.txt", "--write-dev-root", "root", "--fault", "mid_disconnect", "--return-signal", "noti2",
            "--rooms", "3", "--monsters", "4", "--dungeon-id", "5", "--channel-name", "synx",
            "--strict", "--load-timeout-seconds", "7", "--keepalive-seconds", "9", "--eplp-reject-code", "133", "--withhold-return-string",
        };

        // 夹具选项在前、在后、夹在中间,结果一样
        foreach (string[] args in new[] { Concat(fixture, others), Concat(others, fixture), Concat(others.Take(8).ToArray(), fixture, others.Skip(8).ToArray()) })
        {
            FakeCommandLine cl = Parse(null, args);

            Assert.True(cl.Strict);
            Assert.Equal("ready.txt", cl.ReadyFile);
            Assert.Equal("root", cl.DevRootDir);
            Assert.Equal(FakeFaultMode.MidDisconnect, cl.Fault);
            Assert.Equal(FakeReturnSignalMode.Noti2, cl.ReturnSignal);
            Assert.Equal(3, cl.RoomCount);
            Assert.Equal(4, cl.MonsterCount);
            Assert.Equal(5, cl.DungeonId);
            Assert.Equal("synx", cl.ChannelName);
            Assert.Equal((byte)2, cl.Job);
            Assert.Equal((byte)70, cl.Level);
            Assert.Equal(new FakeEquipEntry(10, 970001u), Assert.Single(cl.Equips));
            Assert.Equal(new FakeSkillEntry(0, 91, 5), Assert.Single(cl.Skills));
            Assert.Equal((ushort)3, cl.PveRemainSp);
            // 严格模式启动行只由时长与两个故障旋钮决定,夹具选项不进去
            Assert.Equal("DNF_NETFAKE strict on load_timeout_s=7 keepalive_s=9 eplp_reject_code=133 withhold_return_string=on", cl.StrictStartLine());

            FakeChannelScenario scenario = cl.ToScenario();
            Assert.True(scenario.Strict.Enabled);
            Assert.Equal(FakeFaultMode.MidDisconnect, scenario.Fault);
            Assert.Equal(3, scenario.Rooms.Count);
            Assert.Equal((byte)2, scenario.Characters[0].Job);
        }

        // 不开严格模式:同样能给,旋钮被接受但不生效,夹具照落
        FakeCommandLine defaultMode = Parse(null, Concat(fixture, new[] { "--fault", "select_refused", "--rooms", "2" }));
        Assert.False(defaultMode.Strict);
        Assert.Equal(FakeFaultMode.SelectRefused, defaultMode.ToScenario().Fault);
        Assert.Equal((byte)70, defaultMode.ToScenario().Characters[0].Level);

        // 环境变量打开严格模式时也一样
        Assert.True(Parse("1", fixture).Strict);
        Assert.Equal((byte)2, Parse("1", fixture).ToScenario().Characters[0].Job);
    }

    [Fact]
    public void The_strict_start_line_and_the_scenario_basics_do_not_change_when_only_fixture_options_are_added()
    {
        FakeCommandLine plain = Parse(null, "--strict");
        FakeCommandLine withFixture = Parse(null, "--strict", "--job", "2", "--level", "70", "--equip", "10=970001", "--skill", "0=91:5", "--sp", "3");

        Assert.Equal("DNF_NETFAKE strict on load_timeout_s=120 keepalive_s=300", withFixture.StrictStartLine());
        Assert.Equal(plain.StrictStartLine(), withFixture.StrictStartLine());

        FakeChannelScenario a = plain.ToScenario();
        FakeChannelScenario b = withFixture.ToScenario();
        Assert.Equal(a.Fault, b.Fault);
        Assert.Equal(a.ReturnSignal, b.ReturnSignal);
        Assert.Equal(a.ChannelName, b.ChannelName);
        Assert.Equal(a.Permissions, b.Permissions);
        Assert.Equal(a.Rooms.Count, b.Rooms.Count);
        Assert.Equal(a.Strict.LoadTimeout, b.Strict.LoadTimeout);
        Assert.Equal(a.Strict.KeepaliveInterval, b.Strict.KeepaliveInterval);
    }

    [Fact]
    public void Help_still_stops_parsing_before_the_fixture_consistency_check()
    {
        Assert.True(Parse(null, "--help", "--sp", "3").Help);
        Assert.True(Parse(null, "-h").Help);
    }

    [Fact]
    public void The_usage_line_lists_the_five_options_with_their_ranges_and_the_rules()
    {
        string usage = FakeCommandLine.UsageText;

        Assert.Contains("[--job <0..10>]", usage);
        Assert.Contains("[--level <1..99>]", usage);
        Assert.Contains("[--equip <槽 0..21>=<物品号 1..4294967295>]...", usage);
        Assert.Contains("[--skill <槽 0..255>=<技能号 1..255>:<等级 0..255>]...", usage);
        Assert.Contains("[--sp <0..65535>]", usage);
        Assert.Contains("只作用于第一个角色", usage);
        Assert.Contains("默认都关", usage);
        Assert.Contains("时装 0..9、武器 10、其余装备 11..21", usage);
        Assert.Contains("0..5 主行、198..203 扩展行、6..197 只进已学列表、204 起只被计数", usage);
        Assert.Contains("等级 0 占着格子但不算已学", usage);
        Assert.Contains("同一个槽不能给两次", usage);
        Assert.Contains("至多 255 条", usage);
        Assert.Contains("不给 --skill 就不发技能包", usage);
        Assert.Contains("PvP 干扰树", usage);
        Assert.Contains("只能与 --skill 一起给", usage);
    }

    [Fact]
    public void The_usage_line_keeps_every_existing_option_text_and_only_appends_the_new_one_at_the_end()
    {
        string usage = FakeCommandLine.UsageText;

        Assert.StartsWith("用法: dnf-netfake [--ready-file <路径>] [--write-dev-root <目录>] [--fault none|auth_fail|select_refused|mid_disconnect|settle_incomplete|malformed_reply] [--return-signal area|noti2] [--rooms 1..8] [--monsters 1..16] [--dungeon-id <u16>] [--channel-name <名>] [--strict] ", usage);
        Assert.Contains("[--strict] [--load-timeout-seconds <1..86400>] [--keepalive-seconds <1..86400>] [--eplp-reject-code <1..255>] [--withhold-return-string]  (严格模式也可用环境变量 DNF_NETFAKE_STRICT=1 打开;", usage);
        Assert.Contains("这两个只在严格模式生效)  [--job <0..10>]", usage);
        // 新增选项只出现在既有用法之后
        Assert.True(usage.IndexOf("[--job", StringComparison.Ordinal) > usage.IndexOf("这两个只在严格模式生效", StringComparison.Ordinal));
        // S-6:夹具选项的说明原样在,翻牌等待旋钮只追加在整行最后(原先这里断言整行以"只能与 --skill 一起给)"结尾)
        Assert.Contains("只能与 --skill 一起给)  [--card-reveal-ms <0..60000>]  (", usage);
        Assert.EndsWith("缺省 4000,0 = 不等;只在严格模式生效)", usage);
    }

    private static string[] Concat(params string[][] parts)
    {
        return parts.SelectMany(p => p).ToArray();
    }
}
