using Dnf.Play;

namespace Dnf.Client.Tests;

/// <summary>
/// V2a 按键时间表(<c>-dnfonlineauto-keys &lt;时间表&gt;</c>,缺省关)在 <see cref="OnlineAutoOptions"/> 里的构造、解析、护栏与 <c>ToString</c>。
/// 语法就是 <see cref="CombatScript.Parse"/> 的("秒:动作,秒:动作",动作用 + 连起来);这里在它前面加几道护栏:
/// 出招指令的键(z、buff、holdz)不收;文本 ≤ 512 字符、项数 ≤ 64、每项时刻 0..3600 秒(NaN 与无穷大算越界);空串、缺参数、格式不对都不收。
/// 出错一律是脱敏错误 <c>BadKeys</c>(不回显时间表的任何内容),与只进城 <c>BadCombo</c> 一样不分有没有联网、有没有主开关,写错的开关不会被悄悄当没写。
/// 期望值全是手写字面量(合成时间表,没有任何真实编号)。
/// </summary>
public sealed class OnlineAutoOptionsKeysTests
{
    private const string Sample = "6:none,6.4:jump,6.8:attack,8:none";

    private static OnlineAutoOptions Parse(params string[] args)
    {
        Assert.True(OnlineAutoOptions.TryParse(args, onlineMode: true, out OnlineAutoOptions options, out string ignored, out string error), error);
        Assert.Null(ignored);
        Assert.NotNull(options);
        return options;
    }

    private static string ParseError(bool onlineMode, params string[] args)
    {
        Assert.False(OnlineAutoOptions.TryParse(args, onlineMode, out OnlineAutoOptions options, out _, out string error));
        Assert.Null(options);
        return error;
    }

    private static OnlineAutoOptions ParseKeys(string schedule)
    {
        return Parse("-dnfonlineauto", "-dnfonlineauto-keys", schedule);
    }

    private static string KeysError(string schedule)
    {
        return ParseError(true, "-dnfonlineauto", "-dnfonlineauto-keys", schedule);
    }

    /// <summary>一项 "1.000…0:none"(值仍是 1 秒),整串恰好 <paramref name="length"/> 个字符。</summary>
    private static string OfLength(int length)
    {
        return "1." + new string('0', length - "1.:none".Length) + ":none";
    }

    private static string Repeat(string item, int count)
    {
        return string.Join(",", Enumerable.Repeat(item, count));
    }

    // ---------- 缺省 ----------

    [Fact]
    public void The_defaults_have_no_key_script_and_the_text_form_is_unchanged()
    {
        var options = new OnlineAutoOptions();

        Assert.Null(options.KeyScriptText);
        Assert.Equal(0, options.KeyScriptItems);
        Assert.False(options.HasKeyScript);
        Assert.Null(options.CreateKeyScript());
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", options.ToString());
    }

    [Fact]
    public void The_limits_are_the_documented_literals()
    {
        Assert.Equal(512, OnlineAutoOptions.MaxKeyScriptLength);
        Assert.Equal(64, OnlineAutoOptions.MaxKeyScriptItems);
        Assert.Equal(3600, OnlineAutoOptions.MaxKeyScriptSeconds);
    }

    [Fact]
    public void Without_the_flag_there_is_no_key_script_and_every_other_field_is_as_before()
    {
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto", "-dnfonlineauto-char", "2", "-dnfonlineauto-dungeon", "3", "2", "-dnfonlineauto-settle", "retry,town",
            "-dnfonlineauto-mincleartime", "30", "-dnfonlineauto-maxlevel", "40", "-dnfonlineauto-requireslayer",
            "-dnfonlineauto-killlimit", "7", "-dnfonlineauto-startroomonly", "-dnfonlineauto-selectsec", "4");

        Assert.Null(options.KeyScriptText);
        Assert.Equal(0, options.KeyScriptItems);
        Assert.False(options.HasKeyScript);
        Assert.Null(options.CreateKeyScript());
        Assert.Equal(2, options.CharacterSlot);
        Assert.Equal(3, options.DungeonId);
        Assert.Equal(2, options.DungeonMode);
        Assert.Equal(2, options.SettlementChoices.Count);
        Assert.Equal(30, options.MinClearTimeSeconds);
        Assert.Equal(40, options.MaxLevel);
        Assert.True(options.RequireSlayer);
        Assert.Equal(7, options.KillLimit);
        Assert.True(options.StartRoomOnly);
        Assert.Equal(4, options.SelectSeconds);
        Assert.False(options.TownOnly);
        Assert.Equal("OnlineAutoOptions(char=2,dungeon=3,mode=2,settleCount=2,minClearSec=30,maxLevel=40,requireSlayer=true,killLimit=7,startRoomOnly=true,selectSec=4)", options.ToString());
    }

    // ---------- 合法的时间表 ----------

    [Theory]
    [InlineData("6:none,6.4:jump,6.8:attack,8:none", 4)]
    [InlineData("0:none", 1)]
    [InlineData("0:jump", 1)]
    [InlineData("3600:jump", 1)]
    [InlineData("0:none,3600:none", 2)]
    [InlineData("0.5:left+attack,1:right+jump,1.5:up+down", 3)]
    [InlineData("1:a,2:s,3:d,4:f,5:g,6:h", 6)]
    [InlineData("1:holda,2:holds,3:holdd,4:holdf,5:holdg,6:holdh,7:none", 7)]
    [InlineData("0.5:holdx,1:attack+holdx,2:none", 3)]
    [InlineData("1:holda+holdx+left", 1)]
    [InlineData("2:jump,1:none", 2)]
    [InlineData("1:none,,2:jump,", 2)]
    public void A_legal_schedule_is_accepted_stored_whole_and_counted(string schedule, int items)
    {
        OnlineAutoOptions options = ParseKeys(schedule);

        Assert.True(options.HasKeyScript);
        Assert.Equal(schedule, options.KeyScriptText);
        Assert.Equal(items, options.KeyScriptItems);
        CombatScript script = options.CreateKeyScript();
        Assert.NotNull(script);
        Assert.Equal(items, script.Count);
    }

    [Fact]
    public void A_legal_schedule_parses_to_the_same_script_the_text_describes()
    {
        CombatScript script = ParseKeys(Sample).CreateKeyScript();

        Assert.Equal(4, script.Count);
        Assert.Equal(6000.0, script.FirstMs);
        Assert.Equal(8000.0, script.LastMs);
        Assert.False(script.UsesCommands);
        // 6.4 秒之前没有跳,到点才跳一次
        script.Poll(6300.0, out _, out _, out bool jumpEarly, out _);
        Assert.False(jumpEarly);
        script.Poll(6400.0, out _, out _, out bool jump, out _);
        Assert.True(jump);
    }

    [Fact]
    public void Holdx_is_accepted_although_it_marks_the_script_as_using_commands()
    {
        // holdx(按住攻击键)会让 CombatScript.UsesCommands 为真,但机器人从不打开出招指令,所以不因此拒绝
        OnlineAutoOptions options = ParseKeys("0.5:holdx,2:none");

        Assert.Equal(2, options.KeyScriptItems);
        Assert.True(options.CreateKeyScript().UsesCommands);
    }

    [Fact]
    public void Every_call_to_create_a_script_gives_a_fresh_independent_one()
    {
        // CombatScript 读键带状态(每一项的边沿只给一次):两个机器人不能共用一份
        OnlineAutoOptions options = ParseKeys("0:jump");

        CombatScript first = options.CreateKeyScript();
        CombatScript second = options.CreateKeyScript();
        Assert.NotSame(first, second);
        first.Poll(0.0, out _, out _, out bool firstJump, out _);
        Assert.True(firstJump);
        first.Poll(0.0, out _, out _, out bool firstAgain, out _);
        Assert.False(firstAgain);      // 用过一次就没了
        second.Poll(0.0, out _, out _, out bool secondJump, out _);
        Assert.True(secondJump);       // 另一份不受影响
    }

    // ---------- 出招指令的键 ----------

    [Theory]
    [InlineData("1:z")]
    [InlineData("1:buff")]
    [InlineData("1:holdz")]
    [InlineData("1:attack+z")]
    [InlineData("1:z+attack")]
    [InlineData("1:holda+holdz")]
    [InlineData("1:jump+buff+left")]
    [InlineData("1:none,2:a,3:holdz")]
    [InlineData("1:holdx+z")]
    public void A_command_input_key_is_rejected(string schedule)
    {
        Assert.Equal("BadKeys", KeysError(schedule));
    }

    // ---------- 格式 ----------

    [Theory]
    [InlineData("abc")]
    [InlineData("1")]
    [InlineData("1:")]
    [InlineData(":jump")]
    [InlineData("x:jump")]
    [InlineData("1:jump:2")]
    [InlineData("1:fire")]
    [InlineData("1:Jump")]
    [InlineData("1:A")]
    [InlineData("1:b")]
    [InlineData("1:c")]
    [InlineData("1:e")]
    [InlineData("1:holdb")]
    [InlineData("1:holdi")]
    [InlineData("1:jump+")]
    [InlineData("1:+jump")]
    [InlineData("1:jump;2:attack")]
    [InlineData("1,2,3")]
    [InlineData("1:none 2:jump")]
    public void A_badly_formed_schedule_is_rejected(string schedule)
    {
        Assert.Equal("BadKeys", KeysError(schedule));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData(",")]
    [InlineData(",,,")]
    public void An_empty_schedule_is_rejected(string schedule)
    {
        Assert.Equal("BadKeys", KeysError(schedule));
    }

    // ---------- 长度与项数 ----------

    [Fact]
    public void A_schedule_of_exactly_512_characters_is_accepted_and_one_more_is_rejected()
    {
        string atLimit = OfLength(512);
        Assert.Equal(512, atLimit.Length);
        OnlineAutoOptions options = ParseKeys(atLimit);
        Assert.Equal(atLimit, options.KeyScriptText);
        Assert.Equal(1, options.KeyScriptItems);

        string over = OfLength(513);
        Assert.Equal(513, over.Length);
        Assert.Equal("BadKeys", KeysError(over));
        Assert.Equal("BadKeys", KeysError(OfLength(2000)));
    }

    [Fact]
    public void A_schedule_of_exactly_64_items_is_accepted_and_65_is_rejected()
    {
        string atLimit = Repeat("0:none", 64);
        Assert.True(atLimit.Length <= OnlineAutoOptions.MaxKeyScriptLength);      // 靠项数拦、不靠长度拦
        Assert.Equal(64, ParseKeys(atLimit).KeyScriptItems);

        string over = Repeat("0:none", 65);
        Assert.True(over.Length <= OnlineAutoOptions.MaxKeyScriptLength);
        Assert.Equal("BadKeys", KeysError(over));
    }

    // ---------- 时刻 ----------

    [Theory]
    [InlineData("-0.001:none")]
    [InlineData("-1:jump")]
    [InlineData("3600.001:jump")]
    [InlineData("3601:none")]
    [InlineData("99999:jump")]
    [InlineData("NaN:jump")]
    [InlineData("Infinity:jump")]
    [InlineData("-Infinity:jump")]
    [InlineData("1e400:jump")]
    [InlineData("1:none,3601:jump")]
    [InlineData("-1:none,5:jump")]
    [InlineData("1:none,NaN:jump")]
    public void A_time_outside_0_to_3600_seconds_is_rejected(string schedule)
    {
        Assert.Equal("BadKeys", KeysError(schedule));
    }

    // ---------- 缺参数 ----------

    [Fact]
    public void The_flag_without_a_value_is_an_error_even_at_the_end_of_the_line()
    {
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-keys"));
    }

    [Fact]
    public void The_flag_followed_by_another_flag_is_an_error_and_does_not_swallow_it()
    {
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-keys", "-dnfonlineauto-requireslayer"));
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto-keys", "-dnfonlineauto"));
    }

    [Fact]
    public void A_bad_value_fails_closed_even_when_online_mode_is_off_or_the_main_flag_is_missing()
    {
        Assert.Equal("BadKeys", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-keys", "1:z"));
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto-keys", "1:z"));
        Assert.Equal("BadKeys", ParseError(false, "-dnfonlineauto-keys"));
    }

    [Fact]
    public void A_bad_value_is_reported_in_order_with_the_bad_values_of_other_flags()
    {
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-keys", "1:z", "-dnfonlineauto-maxlevel", "0"));
        Assert.Equal("BadMaxLevel", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-maxlevel", "0", "-dnfonlineauto-keys", "1:z"));
    }

    [Fact]
    public void The_error_text_is_a_fixed_token_that_never_echoes_the_schedule()
    {
        const string marker = "7.31:holdz+secretmarker";

        Assert.Equal("BadKeys", KeysError(marker));
        Assert.Equal("BadKeys", KeysError(OfLength(600)));
    }

    // ---------- 主开关与联网模式 ----------

    [Fact]
    public void Without_the_main_flag_a_valid_schedule_alone_enables_nothing()
    {
        // 与别的从属开关一样:格式过了检查,但没有 -dnfonlineauto 就当没开自动驾驶(不是错误,也没有 ignored 原因)
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto-keys", Sample }, true, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Null(ignored);
        Assert.Null(error);
    }

    [Fact]
    public void Without_online_mode_a_valid_schedule_is_ignored_with_the_documented_reason()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-keys", Sample }, false, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Equal("NeedsDnfonline", ignored);
        Assert.Null(error);
    }

    // ---------- 组合 ----------

    [Fact]
    public void Town_only_with_a_schedule_is_a_bad_combination_in_either_order()
    {
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-keys", Sample));
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-keys", Sample, "-dnfonlineauto-townonly"));
    }

    [Fact]
    public void A_bad_combination_fails_closed_even_when_online_mode_is_off_and_without_the_main_flag()
    {
        Assert.Equal("BadCombo", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-keys", Sample));
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto-townonly", "-dnfonlineauto-keys", Sample));
    }

    [Fact]
    public void Town_only_with_a_bad_schedule_reports_the_schedule_first()
    {
        Assert.Equal("BadKeys", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-keys", "1:z"));
    }

    [Fact]
    public void Town_only_alone_and_a_schedule_alone_are_both_fine()
    {
        Assert.True(Parse("-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "5").TownOnly);
        Assert.True(Parse("-dnfonlineauto", "-dnfonlineauto-keys", Sample).HasKeyScript);
    }

    [Fact]
    public void The_schedule_composes_with_the_bounds_the_gate_the_dwell_and_the_clear_time()
    {
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto-keys", "5:none,5.2:a,6.4:jump", "-dnfonlineauto", "-dnfonlineauto-killlimit", "9", "-dnfonlineauto-startroomonly",
            "-dnfonlineauto-maxlevel", "30", "-dnfonlineauto-requireslayer", "-dnfonlineauto-selectsec", "3", "-dnfonlineauto-mincleartime", "60",
            "-dnfonlineauto-char", "1", "-dnfonlineauto-settle", "retry");

        Assert.Equal("5:none,5.2:a,6.4:jump", options.KeyScriptText);
        Assert.Equal(3, options.KeyScriptItems);
        Assert.Equal(9, options.KillLimit);
        Assert.True(options.StartRoomOnly);
        Assert.Equal(30, options.MaxLevel);
        Assert.True(options.RequireSlayer);
        Assert.Equal(3, options.SelectSeconds);
        Assert.Equal(60, options.MinClearTimeSeconds);
        Assert.Equal(1, options.CharacterSlot);
        Assert.Equal(SettlementChoice.Retry, Assert.Single(options.SettlementChoices));
    }

    [Fact]
    public void The_last_schedule_wins()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-keys", "1:none", "-dnfonlineauto-keys", "2:jump,3:none");

        Assert.Equal("2:jump,3:none", options.KeyScriptText);
        Assert.Equal(2, options.KeyScriptItems);
    }

    // ---------- 文本与泄漏 ----------

    [Fact]
    public void The_text_form_carries_only_the_item_count()
    {
        OnlineAutoOptions options = ParseKeys(Sample);

        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,keyItems=4)", options.ToString());
    }

    [Theory]
    [InlineData("6:none,6.4:jump,6.8:attack,8:none")]
    [InlineData("0.5:holdx,1:attack+holdx,2:none")]
    [InlineData("1:a,2:s,3:d")]
    [InlineData("12.75:left+jump")]
    public void The_text_form_never_echoes_the_schedule(string schedule)
    {
        string text = ParseKeys(schedule).ToString();

        Assert.DoesNotContain(schedule, text, StringComparison.Ordinal);
        foreach (string item in schedule.Split(','))
        {
            Assert.DoesNotContain(item, text, StringComparison.Ordinal);
            foreach (string word in item.Split(':')[1].Split('+'))
            {
                if (word.Length >= 4)      // 一两个字母的键(a、s、d、up)会碰巧出现在 "char"、"auto" 里,不拿来比
                {
                    Assert.DoesNotContain(word, text, StringComparison.Ordinal);
                }
            }
        }
        Assert.EndsWith(",keyItems=" + schedule.Split(',').Length + ")", text, StringComparison.Ordinal);
    }

    // ---------- 构造器 ----------

    [Fact]
    public void The_constructor_takes_the_schedule_as_a_trailing_optional_argument()
    {
        var options = new OnlineAutoOptions(keyScript: "0.5:jump,1:none");

        Assert.Equal("0.5:jump,1:none", options.KeyScriptText);
        Assert.Equal(2, options.KeyScriptItems);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,keyItems=2)", options.ToString());
        Assert.Null(new OnlineAutoOptions(keyScript: null).KeyScriptText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1:z")]
    [InlineData("1:holdz")]
    [InlineData("1:buff")]
    [InlineData("-1:jump")]
    [InlineData("3601:jump")]
    [InlineData("nonsense")]
    public void The_constructor_refuses_an_illegal_schedule_without_echoing_it(string schedule)
    {
        ArgumentException ex = Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(keyScript: schedule));

        Assert.Equal("keyScript", ex.ParamName);
        if (schedule.Trim().Length > 0)
        {
            Assert.DoesNotContain(schedule, ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_constructor_refuses_the_length_and_item_overflows()
    {
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(keyScript: OfLength(513)));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(keyScript: Repeat("0:none", 65)));
        Assert.Equal(1, new OnlineAutoOptions(keyScript: OfLength(512)).KeyScriptItems);
        Assert.Equal(64, new OnlineAutoOptions(keyScript: Repeat("0:none", 64)).KeyScriptItems);
    }

    [Fact]
    public void The_constructor_refuses_town_only_with_a_schedule()
    {
        ArgumentException ex = Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townOnly: true, keyScript: Sample));

        Assert.Equal("townOnly", ex.ParamName);
        Assert.False(new OnlineAutoOptions(townOnly: true).HasKeyScript);
    }
}
