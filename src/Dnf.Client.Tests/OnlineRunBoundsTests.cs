namespace Dnf.Client.Tests;

/// <summary>
/// S-2:每局上限的命名常量、日志短码与主机参数 <c>-dnfonlinemaxdungeonseconds</c> 的解析 / 缺省换算(<see cref="OnlineRunBounds"/>)。
/// 到点怎么走离开入口、提示怎么出,在 <c>OnlineDungeonRunCapTests</c>。
/// </summary>
public sealed class OnlineRunBoundsTests
{
    private const string Flag = "-dnfonlinemaxdungeonseconds";

    [Fact]
    public void The_named_constants_are_the_documented_values()
    {
        Assert.Equal(90, OnlineRunBounds.DefaultAutoMaxDungeonSeconds);
        Assert.Equal(1, OnlineRunBounds.MinMaxDungeonSeconds);
        Assert.Equal(3600, OnlineRunBounds.MaxMaxDungeonSeconds);
        Assert.Equal(60, OnlineRunBounds.RunCapHintLeadSeconds);
        Assert.Equal(Flag, OnlineRunBounds.MaxDungeonSecondsFlag);
        Assert.Equal("BadMaxDungeonSeconds", OnlineRunBounds.BadMaxDungeonSecondsError);
    }

    [Fact]
    public void The_bound_enum_values_are_fixed()
    {
        Assert.Equal(0, (int)DungeonBound.None);
        Assert.Equal(1, (int)DungeonBound.RunCap);
        Assert.Equal(2, (int)DungeonBound.KillLimit);
        Assert.Equal(3, (int)DungeonBound.StartRoomDone);
    }

    [Theory]
    [InlineData(DungeonBound.RunCap, "run-cap")]
    [InlineData(DungeonBound.KillLimit, "kill-limit")]
    [InlineData(DungeonBound.StartRoomDone, "start-room-done")]
    [InlineData(DungeonBound.None, "none")]
    public void Every_bound_has_a_log_token(DungeonBound bound, string token)
    {
        Assert.Equal(token, OnlineRunBounds.Token(bound));
    }

    [Fact]
    public void An_unknown_bound_value_maps_to_none_instead_of_leaking_a_number()
    {
        Assert.Equal("none", OnlineRunBounds.Token((DungeonBound)77));
    }

    // ---------- 解析 ----------

    [Theory]
    [InlineData("1", 1)]
    [InlineData("2", 2)]
    [InlineData("90", 90)]
    [InlineData("100", 100)]
    [InlineData("3599", 3599)]
    [InlineData("3600", 3600)]
    [InlineData("000000090", 90)]   // 恰好九个字符(前导零):在位数上限之内,按十进制 90
    public void A_value_inside_one_to_3600_is_accepted(string text, int expected)
    {
        bool ok = OnlineRunBounds.TryParseMaxDungeonSeconds(new[] { Flag, text }, out int seconds, out string error);

        Assert.True(ok);
        Assert.Equal(expected, seconds);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("3601")]
    [InlineData("99999")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("1.5")]
    [InlineData("90s")]
    [InlineData(" 90")]
    [InlineData("90 ")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("99999999999999999999")]
    [InlineData("-dnfonlineauto")]
    [InlineData("0000000090")]      // 十个字符(前导零),数值在范围里,但超过九位的位数上限:与脚本的校验一致,不交给运行时的整数解析
    public void A_value_outside_the_range_or_not_plain_digits_is_rejected_with_a_sanitized_code(string text)
    {
        bool ok = OnlineRunBounds.TryParseMaxDungeonSeconds(new[] { Flag, text }, out int seconds, out string error);

        Assert.False(ok);
        Assert.Equal(0, seconds);
        Assert.Equal("BadMaxDungeonSeconds", error);
        if (text.Length > 1)
        {
            Assert.DoesNotContain(text, error, StringComparison.Ordinal);   // 错误码是固定短码,不回显输入
        }
    }

    [Fact]
    public void A_flag_without_a_value_is_rejected()
    {
        bool ok = OnlineRunBounds.TryParseMaxDungeonSeconds(new[] { "-dnfonline", Flag }, out int seconds, out string error);

        Assert.False(ok);
        Assert.Equal(0, seconds);
        Assert.Equal("BadMaxDungeonSeconds", error);
    }

    [Fact]
    public void Without_the_flag_nothing_is_specified()
    {
        foreach (string[] args in new[]
                 {
                     new string[0],
                     new[] { "-dnfonline", "-dnfonlineauto" },
                     new[] { "-dnfonlineauto-maxlevel", "10" },
                 })
        {
            bool ok = OnlineRunBounds.TryParseMaxDungeonSeconds(args, out int seconds, out string error);

            Assert.True(ok);
            Assert.Equal(0, seconds);
            Assert.Null(error);
        }
        Assert.True(OnlineRunBounds.TryParseMaxDungeonSeconds(null, out int none, out string noError));
        Assert.Equal(0, none);
        Assert.Null(noError);
    }

    [Fact]
    public void The_value_is_found_among_other_arguments_and_does_not_swallow_the_neighbours()
    {
        string[] args = { "-dnfonline", "-dnfonlineauto", Flag, "45", "-dnfonlineauto-killlimit", "5" };

        Assert.True(OnlineRunBounds.TryParseMaxDungeonSeconds(args, out int seconds, out string error));
        Assert.Equal(45, seconds);
        Assert.Null(error);
    }

    [Fact]
    public void The_last_occurrence_wins_and_a_bad_repeat_still_fails_closed()
    {
        Assert.True(OnlineRunBounds.TryParseMaxDungeonSeconds(new[] { Flag, "30", Flag, "45" }, out int seconds, out _));
        Assert.Equal(45, seconds);

        Assert.False(OnlineRunBounds.TryParseMaxDungeonSeconds(new[] { Flag, "30", Flag, "0" }, out int afterBad, out string error));
        Assert.Equal(0, afterBad);
        Assert.Equal("BadMaxDungeonSeconds", error);
    }

    // ---------- 缺省换算 ----------

    [Theory]
    [InlineData(0, false, null)]
    [InlineData(0, true, 90)]
    [InlineData(-5, false, null)]
    [InlineData(-5, true, 90)]
    [InlineData(1, false, 1)]
    [InlineData(1, true, 1)]
    [InlineData(120, false, 120)]
    [InlineData(120, true, 120)]
    [InlineData(3600, true, 3600)]
    public void The_duration_is_the_explicit_value_else_ninety_seconds_when_driven_automatically_else_unlimited(int explicitSeconds, bool autoDriving, int? expectedSeconds)
    {
        TimeSpan? duration = OnlineRunBounds.ResolveMaxDungeonDuration(explicitSeconds, autoDriving);

        if (expectedSeconds.HasValue)
        {
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds.Value), duration);
        }
        else
        {
            Assert.Null(duration);
        }
    }
}
