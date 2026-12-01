using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网城镇切区校准日志(S-3 C(d))的格式与词表:<see cref="OnlineTownLog.AreaChangeCalibration"/> 与 <see cref="OnlineTownLog.AreaChangeOutcome"/>。
/// 行一律整行对手写字面量;词表要与既有的 <c>areachange outcome=</c> 一致(<c>ok / forbidden / rejected / send_failed / timeout</c>)。
/// 数据全是合成的(城镇号、区号只用来验证"不进日志")。
/// </summary>
public sealed class OnlineTownCalibrationLogTests
{
    private static AreaChangeResult Result(AreaChangeStatus status, int fromTown, int fromArea, int toTown, int toArea, byte code = 0, int minutes = 0)
    {
        return new AreaChangeResult(status, new TownPlace(fromTown, fromArea), new TownPlace(toTown, toArea), code, minutes);
    }

    [Theory]
    [InlineData(AreaChangeStatus.Confirmed, "ok")]
    [InlineData(AreaChangeStatus.Forbidden, "forbidden")]
    [InlineData(AreaChangeStatus.RolledBack, "rejected")]
    [InlineData(AreaChangeStatus.SendFailed, "send_failed")]
    [InlineData(AreaChangeStatus.Timeout, "timeout")]
    public void Every_finished_status_has_the_same_outcome_word_as_the_areachange_line(AreaChangeStatus status, string word)
    {
        Assert.Equal(word, OnlineTownLog.AreaChangeOutcome(status));
        // 与既有 areachange 行用同一个词:整行对字面量(这一行是 OnlineTownWorld.Poll 对该状态写出来的那一行的形状)
        Assert.Equal("DNF_ONLINE stage=town event=areachange outcome=" + word, OnlineTownLog.AreaChange(OnlineTownLog.AreaChangeOutcome(status)));
    }

    [Theory]
    [InlineData(AreaChangeStatus.None)]
    [InlineData(AreaChangeStatus.Pending)]
    [InlineData(AreaChangeStatus.IgnoredDisabled)]
    [InlineData(AreaChangeStatus.Unmapped)]
    public void A_status_that_is_not_an_outcome_has_no_word_and_no_calibration_line(AreaChangeStatus status)
    {
        Assert.Null(OnlineTownLog.AreaChangeOutcome(status));
        Assert.Null(OnlineTownLog.AreaChangeCalibration(1, Result(status, 1, 0, 1, 1), true, false));
    }

    [Fact]
    public void A_default_result_which_is_what_an_idle_poll_returns_has_no_calibration_line()
    {
        Assert.Null(OnlineTownLog.AreaChangeCalibration(1, default, false, false));
    }

    [Theory]
    // 退回的起始城镇、第一次切区被确认(同城):前后值 true → false
    [InlineData(AreaChangeStatus.Confirmed, 1, 0, 1, 1, 1, true, false,
        "DNF_ONLINE stage=town calib areachange seq=1 outcome=ok townfallback=true townfallbackafter=false crosstown=false")]
    // 没退回、被确认、跨城:前后都 false,crosstown=true
    [InlineData(AreaChangeStatus.Confirmed, 1, 0, 5, 0, 2, false, false,
        "DNF_ONLINE stage=town calib areachange seq=2 outcome=ok townfallback=false townfallbackafter=false crosstown=true")]
    // 退回的起始城镇、超时:不确认,前后值都 true
    [InlineData(AreaChangeStatus.Timeout, 1, 0, 1, 1, 3, true, true,
        "DNF_ONLINE stage=town calib areachange seq=3 outcome=timeout townfallback=true townfallbackafter=true crosstown=false")]
    [InlineData(AreaChangeStatus.Forbidden, 5, 1, 5, 0, 4, false, false,
        "DNF_ONLINE stage=town calib areachange seq=4 outcome=forbidden townfallback=false townfallbackafter=false crosstown=false")]
    [InlineData(AreaChangeStatus.RolledBack, 5, 1, 1, 0, 10, true, true,
        "DNF_ONLINE stage=town calib areachange seq=10 outcome=rejected townfallback=true townfallbackafter=true crosstown=true")]
    [InlineData(AreaChangeStatus.SendFailed, 1, 0, 1, 1, 11, false, false,
        "DNF_ONLINE stage=town calib areachange seq=11 outcome=send_failed townfallback=false townfallbackafter=false crosstown=false")]
    public void The_calibration_line_is_the_exact_literal_for_every_outcome(
        AreaChangeStatus status, int fromTown, int fromArea, int toTown, int toArea, int seq, bool before, bool after, string expected)
    {
        Assert.Equal(expected, OnlineTownLog.AreaChangeCalibration(seq, Result(status, fromTown, fromArea, toTown, toArea), before, after));
    }

    [Fact]
    public void Same_town_different_area_is_not_a_cross_town_move_and_same_area_number_in_another_town_is()
    {
        // crosstown 只看城镇号(村号)是否变了,区号相同不算同城
        Assert.EndsWith(" crosstown=false", OnlineTownLog.AreaChangeCalibration(1, Result(AreaChangeStatus.Confirmed, 3, 0, 3, 7), false, false));
        Assert.EndsWith(" crosstown=true", OnlineTownLog.AreaChangeCalibration(1, Result(AreaChangeStatus.Confirmed, 3, 2, 4, 2), false, false));
    }

    [Fact]
    public void The_calibration_line_carries_no_ids_codes_minutes_or_failure_words()
    {
        // 城镇号、区号、错误码、剩余分钟都用一眼认得出的数,一个也不能出现在行里;行里没有 event=fail / result=fail / Exception
        string line = OnlineTownLog.AreaChangeCalibration(
            7, Result(AreaChangeStatus.Forbidden, 4711, 4712, 4713, 4714, code: 0x44, minutes: 4715), true, true);

        Assert.Equal(
            "DNF_ONLINE stage=town calib areachange seq=7 outcome=forbidden townfallback=true townfallbackafter=true crosstown=true",
            line);
        foreach (string leaked in new[] { "4711", "4712", "4713", "4714", "4715", "code=", "minutes=", " event=fail", " result=fail ", "Exception" })
        {
            Assert.DoesNotContain(leaked, line);
        }
    }
}
