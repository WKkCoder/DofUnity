namespace Dnf.Client.Tests;

/// <summary>
/// S-2:驱动器自己的每局上限(<c>-dnfonlineauto-killlimit</c>、<c>-dnfonlineauto-startroomonly</c>)在 <see cref="OnlineAutoOptions"/> 里的构造、解析与 <c>ToString</c>。
/// 门的参数在 <c>OnlineAutoGateTests</c>;每局时长(<c>-dnfonlinemaxdungeonseconds</c>)是宿主级参数,在 <c>OnlineRunBoundsTests</c>。
/// </summary>
public sealed class OnlineAutoOptionsBoundsTests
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

    [Fact]
    public void The_defaults_have_no_bounds_and_the_text_form_is_unchanged()
    {
        var options = new OnlineAutoOptions();

        Assert.Null(options.KillLimit);
        Assert.False(options.StartRoomOnly);
        Assert.False(options.BoundsEnabled);
        Assert.Equal("OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0)", options.ToString());
        Assert.Equal(1, OnlineAutoOptions.MinKillLimit);
        Assert.Equal(9999, OnlineAutoOptions.MaxKillLimit);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9999)]
    public void A_kill_limit_inside_the_range_is_accepted(int limit)
    {
        var options = new OnlineAutoOptions(killLimit: limit);

        Assert.Equal(limit, options.KillLimit);
        Assert.True(options.BoundsEnabled);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000)]
    [InlineData(int.MaxValue)]
    public void A_kill_limit_outside_the_range_is_refused_by_the_constructor(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineAutoOptions(killLimit: limit));
    }

    [Fact]
    public void Either_bound_alone_enables_the_bounds()
    {
        Assert.True(new OnlineAutoOptions(startRoomOnly: true).BoundsEnabled);
        Assert.True(new OnlineAutoOptions(killLimit: 3).BoundsEnabled);
        Assert.False(new OnlineAutoOptions(maxLevel: 10, requireSlayer: true).BoundsEnabled);   // 门不是每局上限
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("8", 8)]
    [InlineData("30", 30)]
    [InlineData("9999", 9999)]
    public void The_kill_limit_flag_parses_a_value_in_range(string text, int expected)
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-killlimit", text);

        Assert.Equal(expected, options.KillLimit);
        Assert.False(options.StartRoomOnly);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10000")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("1.5")]
    [InlineData("8x")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("-dnfonlineauto-startroomonly")]
    public void A_bad_kill_limit_value_is_a_sanitized_error(string text)
    {
        string error = ParseError(true, "-dnfonlineauto", "-dnfonlineauto-killlimit", text);

        Assert.Equal("BadKillLimit", error);
    }

    [Fact]
    public void A_kill_limit_flag_without_a_value_is_an_error_even_at_the_end_of_the_line()
    {
        Assert.Equal("BadKillLimit", ParseError(true, "-dnfonlineauto", "-dnfonlineauto-killlimit"));
    }

    [Fact]
    public void A_bad_kill_limit_fails_closed_even_when_online_mode_is_off()
    {
        // 与其它写错的参数同一个规矩:写错的上限不会因为别的开关没带就被悄悄当没写
        Assert.Equal("BadKillLimit", ParseError(false, "-dnfonlineauto", "-dnfonlineauto-killlimit", "0"));
        Assert.Equal("BadKillLimit", ParseError(true, "-dnfonlineauto-killlimit", "0"));
    }

    [Fact]
    public void The_start_room_flag_takes_no_value_and_does_not_swallow_the_next_flag()
    {
        OnlineAutoOptions options = Parse("-dnfonlineauto", "-dnfonlineauto-startroomonly", "-dnfonlineauto-killlimit", "5");

        Assert.True(options.StartRoomOnly);
        Assert.Equal(5, options.KillLimit);
    }

    [Fact]
    public void The_two_bounds_and_the_gate_flags_compose_in_any_order()
    {
        OnlineAutoOptions options = Parse(
            "-dnfonlineauto-killlimit", "12", "-dnfonlineauto-maxlevel", "10", "-dnfonlineauto", "-dnfonlineauto-requireslayer", "-dnfonlineauto-startroomonly",
            "-dnfonlineauto-char", "2");

        Assert.Equal(12, options.KillLimit);
        Assert.True(options.StartRoomOnly);
        Assert.Equal(10, options.MaxLevel);
        Assert.True(options.RequireSlayer);
        Assert.Equal(2, options.CharacterSlot);
    }

    [Fact]
    public void The_last_kill_limit_wins()
    {
        Assert.Equal(7, Parse("-dnfonlineauto", "-dnfonlineauto-killlimit", "3", "-dnfonlineauto-killlimit", "7").KillLimit);
    }

    [Fact]
    public void Without_the_main_flag_the_bound_flags_alone_enable_nothing()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto-killlimit", "5", "-dnfonlineauto-startroomonly" }, true, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Null(ignored);
        Assert.Null(error);
    }

    [Fact]
    public void Without_online_mode_the_bounds_are_ignored_with_the_documented_reason()
    {
        Assert.True(OnlineAutoOptions.TryParse(new[] { "-dnfonlineauto", "-dnfonlineauto-killlimit", "5" }, false, out OnlineAutoOptions options, out string ignored, out string error));
        Assert.Null(options);
        Assert.Equal("NeedsDnfonline", ignored);
        Assert.Null(error);
    }

    [Fact]
    public void The_text_form_shows_only_numbers_and_flags_for_the_bounds()
    {
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,killLimit=8,startRoomOnly=true)",
            Parse("-dnfonlineauto", "-dnfonlineauto-killlimit", "8", "-dnfonlineauto-startroomonly").ToString());
        Assert.Equal(
            "OnlineAutoOptions(char=0,dungeon=auto,mode=0,settleCount=1,minClearSec=0,maxLevel=10,requireSlayer=true,killLimit=1)",
            new OnlineAutoOptions(maxLevel: 10, requireSlayer: true, killLimit: 1).ToString());
    }
}
