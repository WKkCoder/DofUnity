using System.Text.RegularExpressions;

namespace Dnf.Play.Tests;

/// <summary>
/// 进城后技能同步的日志行(I-2):格式、取值词、字段次序,只有计数没有任何标识;联网端到端验证脚本能接受这一行。
/// 报告里各计数用互不相同的数,字段取错会直接看出来。
/// </summary>
public class OnlineSkillTownLogTests
{
    // 已学条数 41、簿内已学 43、主行 5、扩展行 4、不认识 2、越界 9、夹等级 3、丢格 1
    private static OnlineSkillSyncReport Report(OnlineSkillApplyMode mode) => new OnlineSkillSyncReport(mode, 41, 43, 5, 4, 2, 9, 3, 1);

    [Fact]
    public void AnAppliedMainBookReportIsWrittenWithEachCountInItsOwnField()
    {
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=applied mode=main learned=41 quick=5 ext=4 unknown=2 clamped=3 dropped=1",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.Parsed, Report(OnlineSkillApplyMode.Main)));
    }

    [Fact]
    public void AnAppliedViewReportSaysViewInTheModeField()
    {
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=41 quick=5 ext=4 unknown=2 clamped=3 dropped=1",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.Parsed, Report(OnlineSkillApplyMode.View)));
    }

    [Fact]
    public void ParsedDataThatCouldNotBeAppliedIsNotAppliedWithModeNoneAndTheDataCountsOnly()
    {
        var dataOnly = new OnlineSkillSyncReport(OnlineSkillApplyMode.None, 7, 0, 0, 2, 0, 1, 0, 0);

        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=notapplied mode=none learned=7 quick=0 ext=2 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.Parsed, dataOnly));
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=notapplied mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.Parsed, null));
    }

    [Fact]
    public void NotReceivedAndParseFailedWriteZerosAndIgnoreWhateverReportIsPassed()
    {
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=notreceived mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.NotReceived, OnlineSkillSyncReport.NotApplied));
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=parsefailed mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.ParseFailed, OnlineSkillSyncReport.NotApplied));

        // 传进来的报告与结局对不上时,以结局为准:没数据就是没数据
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=notreceived mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.NotReceived, Report(OnlineSkillApplyMode.Main)));
        Assert.Equal(
            "DNF_ONLINE stage=town event=skills outcome=parsefailed mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0",
            OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.ParseFailed, Report(OnlineSkillApplyMode.View)));
    }

    [Theory]
    [InlineData(OnlineSkillSyncOutcome.Parsed, OnlineSkillApplyMode.Main)]
    [InlineData(OnlineSkillSyncOutcome.Parsed, OnlineSkillApplyMode.View)]
    [InlineData(OnlineSkillSyncOutcome.Parsed, OnlineSkillApplyMode.None)]
    [InlineData(OnlineSkillSyncOutcome.NotReceived, OnlineSkillApplyMode.None)]
    [InlineData(OnlineSkillSyncOutcome.ParseFailed, OnlineSkillApplyMode.None)]
    public void EveryLineHasTheShapeTheEndToEndValidatorAcceptsAndNeverTheFailureMarkers(OnlineSkillSyncOutcome outcome, OnlineSkillApplyMode mode)
    {
        string line = OnlineSkillTownLog.Line(outcome, Report(mode));

        Assert.Matches(new Regex(@"^DNF_ONLINE stage=([a-z]+) event=([a-z]+)\b"), line);     // tools/online-e2e-mac.sh 的阶段行形状
        Assert.DoesNotContain(" event=fail", line);
        Assert.DoesNotContain(" result=fail ", line);
        Assert.DoesNotContain("Exception:", line);
        Assert.DoesNotMatch(new Regex(@"\b[A-Za-z0-9_.]+Exception:"), line);
        Assert.DoesNotContain("\n", line);
        Assert.Matches(new Regex(@"^DNF_ONLINE stage=town event=skills outcome=[a-z]+ mode=[a-z]+( [a-z]+=\d+){6}$"), line);   // 只有小写词与数字
    }

    [Fact]
    public void TheNumbersAreWrittenWithoutCultureDependentFormatting()
    {
        var big = new OnlineSkillSyncReport(OnlineSkillApplyMode.Main, 1234567, 0, 1000, 0, 0, 0, 0, 0);

        string line = OnlineSkillTownLog.Line(OnlineSkillSyncOutcome.Parsed, big);

        Assert.Contains(" learned=1234567 quick=1000 ", line);
    }
}
