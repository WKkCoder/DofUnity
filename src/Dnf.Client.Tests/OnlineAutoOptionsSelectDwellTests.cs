namespace Dnf.Client.Tests;

/// <summary>
/// S-5 选角停留(<c>-dnfonlineauto-selectsec</c>)在 <see cref="OnlineAutoOptions"/> 里的构造、解析与 <c>ToString</c>。
/// 缺值、非整数、越界一律是脱敏错误 <c>BadSelectSeconds</c>(与 <c>BadTownSeconds</c> 同一套路:不分有没有联网、有没有主开关,写错的开关不会被悄悄当没写);
/// 这个开关与所有别的开关都能并用,不产生任何 <c>BadCombo</c>。期望值全是手写字面量。
/// </summary>
public sealed class OnlineAutoOptionsSelectDwellTests
{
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

    // ---------- 缺省 ----------

    [Fact]
    public void The_defaults_do_not_dwell_and_the_text_form_is_unchanged()
    {
        var options = new OnlineAutoOptions();

        Assert.Null(options.SelectSeconds);
        Assert.Equal(0L, options.SelectDwellMs);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", options.ToString());
        Assert.Equal(0, OnlineAutoOptions.MinSelectSeconds);
        Assert.Equal(60, OnlineAutoOptions.MaxSelectSeconds);
    }

    [Fact]
    public void Without_the_flag_the_parsed_options_do_not_dwell_and_the_text_form_is_unchanged()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto");

        Assert.Null(options.SelectSeconds);
        Assert.Equal(0L, options.SelectDwellMs);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", options.ToString());
    }

    // ---------- selectsec ----------

    [Theory]
    [InlineData("0", 0, 0L)]
    [InlineData("1", 1, 1000L)]
    [InlineData("8", 8, 8000L)]
    [InlineData("60", 60, 60000L)]
    public void The_flag_parses_a_value_in_range(string text, int seconds, long expectedMs)
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-selectsec", text);

        Assert.Equal(seconds, options.SelectSeconds);
        Assert.Equal(expectedMs, options.SelectDwellMs);
    }

    [Theory]
    [InlineData("61")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("2.5")]
    [InlineData("3s")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("-dnfonlineauto-townonly")]
    [InlineData("-dnfonlineauto-char")]
    public void A_bad_value_is_a_sanitized_error(string text)
    {
        string error = ParseError(true, "-dnfonlineauto", "-dnfonlineauto-selectsec", text);

        Assert.Equal("BadSelectSeconds", error);
    }

    [Fact]
    public void The_flag_without_a_value_is_an_error_even_at_the_end_of_the_line()
    {
        Assert.Equal("BadSelectSeconds", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-selectsec"));
    }

    [Fact]
    public void The_flag_followed_by_another_flag_is_an_error_and_does_not_swallow_it()
    {
        Assert.Equal("BadSelectSeconds", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-selectsec", "-dnfonlineauto-requireslayer"));
        Assert.Equal("BadSelectSeconds", ParseError(true, "-dnfonlineauto-selectsec", "-dnfonlineauto"));
    }

    [Fact]
    public void The_last_value_wins()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-selectsec", "9", "-dnfonlineauto-selectsec", "4");

        Assert.Equal(4, options.SelectSeconds);
        Assert.Equal(4000L, options.SelectDwellMs);
    }

    [Fact]
    public void A_bad_value_fails_closed_even_when_online_mode_is_off_or_the_main_flag_is_missing()
    {
        Assert.Equal("BadSelectSeconds", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-selectsec", "61"));
        Assert.Equal("BadSelectSeconds", ParseError(true, "-dnfonlineauto-selectsec", "61"));
        Assert.Equal("BadSelectSeconds", ParseError(false, "-dnfonlineauto-selectsec"));
    }

    [Fact]
    public void A_bad_value_is_reported_before_a_later_bad_value_of_another_flag()
    {
        // 解析按出现顺序走,第一个坏值先报(与别的开关一致)
        Assert.Equal("BadSelectSeconds", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-selectsec", "99", "-dnfonlineauto-maxlevel", "0"));
        Assert.Equal("BadMaxLevel", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-maxlevel", "0", "-dnfonlineauto-selectsec", "99"));
    }

    // ---------- 并用 ----------

    [Fact]
    public void The_flag_works_alone_without_town_only()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-selectsec", "5");

        Assert.Equal(5, options.SelectSeconds);
        Assert.False(options.TownOnly);
        Assert.False(options.TownReselect);
        Assert.False(options.GateEnabled);
        Assert.False(options.BoundsEnabled);
    }

    [Fact]
    public void The_flag_composes_with_town_only_the_gate_the_reselect_and_the_character_flag()
    {
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto-selectsec", "8", "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-requireslayer",
            "-dnfonlineauto-char", "2", "-dnfonlineauto-townreselect", "-dnfonlineauto-townsec", "20");

        Assert.Equal(8, options.SelectSeconds);
        Assert.True(options.TownOnly);
        Assert.True(options.TownReselect);
        Assert.Equal(20, options.TownSeconds);
        Assert.Equal(10, options.MaxLevel);
        Assert.True(options.RequireSlayer);
        Assert.Equal(2, options.CharacterSlot);
        Assert.True(options.GateEnabled);
    }

    [Fact]
    public void The_flag_composes_with_the_per_run_bounds_which_exclude_town_only()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-killlimit", "8", "-dnfonlineauto-startroomonly", "-dnfonlineauto-selectsec", "5");

        Assert.Equal(5, options.SelectSeconds);
        Assert.Equal(8, options.KillLimit);
        Assert.True(options.StartRoomOnly);
        Assert.True(options.BoundsEnabled);
    }

    [Fact]
    public void The_flag_does_not_disturb_the_neighbouring_flags_values()
    {
        // 前后的带值开关各取各的值,谁也不吞谁的词
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto", "-dnfonlineauto-char", "3", "-dnfonlineauto-selectsec", "7", "-dnfonlineauto-mincleartime", "65", "-dnfonlineauto-dungeon", "901", "2");

        Assert.Equal(3, options.CharacterSlot);
        Assert.Equal(7, options.SelectSeconds);
        Assert.Equal(65, options.MinClearTimeSeconds);
        Assert.Equal(901, options.DungeonId);
        Assert.Equal(2, options.DungeonMode);
    }

    [Fact]
    public void Without_the_main_flag_the_select_flag_alone_enables_nothing()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto-selectsec", "5" }, true, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Null(ignored);
        Assert.Null(error);
    }

    [Fact]
    public void Without_online_mode_the_flag_is_ignored_with_the_documented_reason()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-selectsec", "5" }, false, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Equal("NeedsDnfonline", ignored);
        Assert.Null(error);
    }

    // ---------- 构造函数 ----------

    [Theory]
    [InlineData(-1)]
    [InlineData(61)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void A_value_outside_the_range_is_refused_by_the_constructor_and_the_message_names_the_range(int seconds)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineAutoOptions(selectSeconds: seconds));

        Assert.Equal("selectSeconds", error.ParamName);
        Assert.Equal(seconds, error.ActualValue);
        Assert.Contains("0..60", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(59)]
    [InlineData(60)]
    public void A_value_inside_the_range_is_accepted_by_the_constructor(int seconds)
    {
        var options = new OnlineAutoOptions(selectSeconds: seconds);

        Assert.Equal(seconds, options.SelectSeconds);
        Assert.Equal(seconds * 1000L, options.SelectDwellMs);
    }

    [Fact]
    public void The_new_constructor_argument_comes_after_the_existing_ones_and_leaves_positional_callers_alone()
    {
        // 十二个位置参数(到 townReselect 为止)的老调用点照常编译、照常给出"没设停留"
        var options = new OnlineAutoOptions(3, 901, 2, null, 65, 10, true, null, false, true, 7, true);

        Assert.Equal(3, options.CharacterSlot);
        Assert.Equal(901, options.DungeonId);
        Assert.Equal(7, options.TownSeconds);
        Assert.True(options.TownReselect);
        Assert.Null(options.SelectSeconds);
        Assert.Equal(0L, options.SelectDwellMs);
    }

    [Fact]
    public void The_constructor_accepts_the_select_dwell_with_every_other_argument()
    {
        // 没有任何冲突:只进城加回选角加门、每局上限、单独一个,最大值都行
        Assert.NotNull(new OnlineAutoOptions(townOnly: true, townSeconds: 0, townReselect: true, maxLevel: 10, requireSlayer: true, selectSeconds: 60));
        Assert.NotNull(new OnlineAutoOptions(killLimit: 3, startRoomOnly: true, selectSeconds: 60));
        Assert.NotNull(new OnlineAutoOptions(selectSeconds: 5));
    }

    [Fact]
    public void The_constructor_still_refuses_the_old_conflicts_whatever_the_select_dwell_is()
    {
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townReselect: true, selectSeconds: 5));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townSeconds: 5, selectSeconds: 5));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townOnly: true, killLimit: 3, selectSeconds: 5));
    }

    // ---------- 文字形态 ----------

    [Fact]
    public void The_text_form_shows_the_value_only_when_it_was_given_and_only_flags_and_numbers()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,selectSec=8)",
            new OnlineAutoOptions(selectSeconds: 8).ToString());
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,selectSec=60)",
            Parse("-dnfonlineauto", "-dnfonlineauto-selectsec", "60").ToString());
    }

    [Fact]
    public void An_explicit_zero_is_shown_too_like_the_town_stay()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,selectSec=0)",
            Parse("-dnfonlineauto", "-dnfonlineauto-selectsec", "0").ToString());
    }

    [Fact]
    public void The_text_form_puts_the_value_last_after_the_town_flags()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=2,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10,requireSlayer=true,townOnly=true,townSec=20,townReselect=true,selectSec=8)",
            Parse(
                "-dnfonlineauto", "-dnfonlineauto-selectsec", "8", "-dnfonlineauto-townreselect", "-dnfonlineauto-townsec", "20", "-dnfonlineauto-townonly",
                "-dnfonlineauto-requireslayer", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-char", "2").ToString());
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,killLimit=8,startRoomOnly=true,selectSec=5)",
            Parse("-dnfonlineauto", "-dnfonlineauto-killlimit", "8", "-dnfonlineauto-startroomonly", "-dnfonlineauto-selectsec", "5").ToString());
    }

    [Fact]
    public void The_text_form_of_options_without_the_value_is_byte_identical_to_before_whatever_the_other_flags_are()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10,townOnly=true,townSec=5,townReselect=true)",
            Parse("-dnfonlineauto", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "5", "-dnfonlineauto-townreselect").ToString());
        Assert.Equal(
            "OnlineAutoOptions(char=3,dungeon=901,mode=2,settleCount=3,minClearSec=65)",
            Parse(
                "-dnfonlineauto", "-dnfonlineauto-char", "3", "-dnfonlineauto-dungeon", "901", "2", "-dnfonlineauto-settle", "retry,select,town",
                "-dnfonlineauto-mincleartime", "65").ToString());
    }
}
