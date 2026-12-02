namespace Dnf.Client.Tests;

/// <summary>
/// S-2:只进城(<c>-dnfonlineauto-townonly</c>、<c>-dnfonlineauto-townsec</c>、<c>-dnfonlineauto-townreselect</c>)在 <see cref="OnlineAutoOptions"/> 里的构造、解析、组合冲突与 <c>ToString</c>。
/// 冲突一律是脱敏错误 <c>BadCombo</c>(不分有没有联网、有没有 <c>-dnfonlineauto</c>),写错的安全开关不会被悄悄当没写。
/// </summary>
public sealed class OnlineAutoOptionsTownOnlyTests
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
    public void The_defaults_are_not_town_only_and_the_text_form_is_unchanged()
    {
        var options = new OnlineAutoOptions();

        Assert.False(options.TownOnly);
        Assert.Null(options.TownSeconds);
        Assert.False(options.TownReselect);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", options.ToString());
        Assert.Equal(3, OnlineAutoOptions.DefaultTownStaySeconds);
        Assert.Equal(0, OnlineAutoOptions.MinTownSeconds);
        Assert.Equal(300, OnlineAutoOptions.MaxTownSeconds);
    }

    [Fact]
    public void Town_only_alone_stays_the_default_three_seconds()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-townonly");

        Assert.True(options.TownOnly);
        Assert.Null(options.TownSeconds);
        Assert.False(options.TownReselect);
        Assert.Equal(3000L, options.TownStayMs);
        Assert.False(options.BoundsEnabled);
    }

    // ---------- townsec ----------

    [Theory]
    [InlineData("0", 0, 0L)]
    [InlineData("1", 1, 1000L)]
    [InlineData("3", 3, 3000L)]
    [InlineData("300", 300, 300000L)]
    public void The_stay_seconds_flag_parses_a_value_in_range(string text, int seconds, long expectedMs)
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", text);

        Assert.Equal(seconds, options.TownSeconds);
        Assert.Equal(expectedMs, options.TownStayMs);
    }

    [Theory]
    [InlineData("301")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("2.5")]
    [InlineData("3s")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("-dnfonlineauto-townreselect")]
    public void A_bad_stay_seconds_value_is_a_sanitized_error(string text)
    {
        string error = ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", text);

        Assert.Equal("BadTownSeconds", error);
    }

    [Fact]
    public void A_stay_seconds_flag_without_a_value_is_an_error_even_at_the_end_of_the_line()
    {
        Assert.Equal("BadTownSeconds", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec"));
    }

    [Fact]
    public void The_last_stay_seconds_wins()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "9", "-dnfonlineauto-townsec", "4");

        Assert.Equal(4, options.TownSeconds);
    }

    [Fact]
    public void A_bad_stay_seconds_fails_closed_even_when_online_mode_is_off()
    {
        Assert.Equal("BadTownSeconds", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "301"));
        Assert.Equal("BadTownSeconds", ParseError(true, "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "301"));
    }

    // ---------- townreselect ----------

    [Fact]
    public void The_reselect_flag_takes_no_value_and_does_not_swallow_the_next_flag()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-townreselect", "-dnfonlineauto-townsec", "5");

        Assert.True(options.TownReselect);
        Assert.Equal(5, options.TownSeconds);
    }

    // ---------- 组合冲突 ----------

    [Fact]
    public void Reselect_without_town_only_is_a_bad_combination()
    {
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townreselect"));
    }

    [Fact]
    public void A_stay_without_town_only_is_a_bad_combination()
    {
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townsec", "5"));
    }

    [Fact]
    public void Town_only_with_the_kill_limit_is_a_bad_combination()
    {
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-killlimit", "8"));
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-killlimit", "8", "-dnfonlineauto-townonly"));
    }

    [Fact]
    public void Town_only_with_the_start_room_flag_is_a_bad_combination()
    {
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-startroomonly"));
    }

    [Fact]
    public void A_bad_combination_fails_closed_even_when_online_mode_is_off_and_without_the_main_flag()
    {
        Assert.Equal("BadCombo", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-townreselect"));
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto-townreselect"));
        Assert.Equal("BadCombo", ParseError(true, "-dnfonlineauto-townonly", "-dnfonlineauto-startroomonly"));
    }

    [Fact]
    public void Town_only_composes_with_the_gate_and_the_character_flags()
    {
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto", "-dnfonlineauto-townonly", "-dnfonlineauto-requireslayer", "-dnfonlineauto-char", "2",
            "-dnfonlineauto-townreselect", "-dnfonlineauto-townsec", "0");

        Assert.True(options.TownOnly);
        Assert.True(options.TownReselect);
        Assert.Equal(0, options.TownSeconds);
        Assert.Equal(10, options.MaxLevel);
        Assert.True(options.RequireSlayer);
        Assert.Equal(2, options.CharacterSlot);
        Assert.True(options.GateEnabled);
    }

    [Fact]
    public void Without_the_main_flag_town_only_alone_enables_nothing()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "5" }, true, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Null(ignored);
        Assert.Null(error);
    }

    [Fact]
    public void Without_online_mode_town_only_is_ignored_with_the_documented_reason()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-townonly" }, false, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Equal("NeedsDnfonline", ignored);
        Assert.Null(error);
    }

    // ---------- 构造函数 ----------

    [Theory]
    [InlineData(-1)]
    [InlineData(301)]
    [InlineData(int.MaxValue)]
    public void A_stay_outside_the_range_is_refused_by_the_constructor(int seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineAutoOptions(townOnly: true, townSeconds: seconds));
    }

    [Fact]
    public void The_constructor_refuses_the_same_conflicts_as_the_parser()
    {
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townReselect: true));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townSeconds: 5));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townOnly: true, killLimit: 3));
        Assert.Throws<ArgumentException>(() => new OnlineAutoOptions(townOnly: true, startRoomOnly: true));
        Assert.NotNull(new OnlineAutoOptions(townOnly: true, townSeconds: 0, townReselect: true, maxLevel: 10, requireSlayer: true));
    }

    // ---------- 文字形态 ----------

    [Fact]
    public void The_text_form_shows_only_flags_and_numbers_for_town_only()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,townOnly=true)",
            Parse("-dnfonlineauto", "-dnfonlineauto-townonly").ToString());
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10,townOnly=true,townSec=5,townReselect=true)",
            Parse("-dnfonlineauto", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto-townonly", "-dnfonlineauto-townsec", "5", "-dnfonlineauto-townreselect").ToString());
    }
}
