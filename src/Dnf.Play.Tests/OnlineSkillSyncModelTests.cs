namespace Dnf.Play.Tests;

/// <summary>
/// 联网技能同步的中立数据类型(I-2):没数据的两种结果、六格行的规整、对账报告的下限。纯数据,技能号都是编的。
/// </summary>
public class OnlineSkillSyncModelTests
{
    [Fact]
    public void NotReceivedAndParseFailedCarryNoDataAndSixEmptyCellsOnBothRows()
    {
        foreach ((OnlineSkillSyncData data, OnlineSkillSyncOutcome outcome) in new[]
                 {
                     (OnlineSkillSyncData.NotReceived, OnlineSkillSyncOutcome.NotReceived),
                     (OnlineSkillSyncData.ParseFailed, OnlineSkillSyncOutcome.ParseFailed),
                 })
        {
            Assert.Equal(outcome, data.Outcome);
            Assert.False(data.HasData);
            Assert.Equal(0, data.Sp);
            Assert.Equal(0, data.Sfp);
            Assert.Empty(data.Learned);
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.QuickCells);
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.ExtensionCells);
            Assert.Equal(0, data.SlotOutOfRangeCount);
        }
    }

    [Fact]
    public void ParsedDataKeepsWhatItWasGivenAndHasData()
    {
        var data = new OnlineSkillSyncData(
            sp: 12,
            sfp: 3,
            learned: new[] { new OnlineSkillRow(201, 4, 0), new OnlineSkillRow(202, 1, 105) },
            quickCells: new[] { 201, 0, 202, 0, 0, 0 },
            extensionCells: new[] { 0, 0, 0, 0, 0, 203 },
            slotOutOfRangeCount: 2);

        Assert.True(data.HasData);
        Assert.Equal(OnlineSkillSyncOutcome.Parsed, data.Outcome);
        Assert.Equal(12, data.Sp);
        Assert.Equal(3, data.Sfp);
        Assert.Equal(2, data.Learned.Count);
        Assert.Equal((201, 4, 0), (data.Learned[0].SkillId, data.Learned[0].Level, data.Learned[0].Slot));
        Assert.Equal((202, 1, 105), (data.Learned[1].SkillId, data.Learned[1].Level, data.Learned[1].Slot));
        Assert.Equal(new[] { 201, 0, 202, 0, 0, 0 }, data.QuickCells);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 203 }, data.ExtensionCells);
        Assert.Equal(2, data.SlotOutOfRangeCount);
    }

    [Fact]
    public void CellRowsAreAlwaysExactlySixLongShortOnesPaddedWithEmptyLongOnesTruncatedNegativesEmpty()
    {
        var shortRows = new OnlineSkillSyncData(0, 0, null, new[] { 201, 202 }, new[] { 203 });
        Assert.Equal(new[] { 201, 202, 0, 0, 0, 0 }, shortRows.QuickCells);
        Assert.Equal(new[] { 203, 0, 0, 0, 0, 0 }, shortRows.ExtensionCells);

        var longRows = new OnlineSkillSyncData(0, 0, null, new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, new[] { 11, 12, 13, 14, 15, 16, 17 });
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, longRows.QuickCells);
        Assert.Equal(new[] { 11, 12, 13, 14, 15, 16 }, longRows.ExtensionCells);

        var negatives = new OnlineSkillSyncData(0, 0, null, new[] { -5, 7 }, new[] { 8, -1 });
        Assert.Equal(new[] { 0, 7, 0, 0, 0, 0 }, negatives.QuickCells);
        Assert.Equal(new[] { 8, 0, 0, 0, 0, 0 }, negatives.ExtensionCells);

        var missing = new OnlineSkillSyncData(0, 0, null, null, null);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, missing.QuickCells);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, missing.ExtensionCells);
    }

    [Fact]
    public void NegativePointsAndCountsBecomeZeroAndNullRowsAreDropped()
    {
        var data = new OnlineSkillSyncData(-1, -2, new OnlineSkillRow[] { null!, new OnlineSkillRow(210, 2, 7), null! }, null, null, slotOutOfRangeCount: -3);

        Assert.Equal(0, data.Sp);
        Assert.Equal(0, data.Sfp);
        Assert.Single(data.Learned);
        Assert.Equal(210, data.Learned[0].SkillId);
        Assert.Equal(0, data.SlotOutOfRangeCount);
    }

    [Fact]
    public void TheDataDoesNotChangeWhenTheCallerLaterEditsItsOwnArrays()
    {
        int[] quick = { 201, 202, 0, 0, 0, 0 };
        OnlineSkillRow[] rows = { new OnlineSkillRow(201, 1, 0) };
        var data = new OnlineSkillSyncData(1, 0, rows, quick, null);

        quick[0] = 99;
        rows[0] = new OnlineSkillRow(99, 9, 9);

        Assert.Equal(201, data.QuickCells[0]);
        Assert.Equal(201, data.Learned[0].SkillId);
    }

    [Fact]
    public void ReportAppliedFollowsTheModeAndNegativeCountsBecomeZero()
    {
        Assert.False(OnlineSkillSyncReport.NotApplied.Applied);
        Assert.Equal(OnlineSkillApplyMode.None, OnlineSkillSyncReport.NotApplied.Mode);
        Assert.Equal(0, OnlineSkillSyncReport.NotApplied.LearnedRows);

        var main = new OnlineSkillSyncReport(OnlineSkillApplyMode.Main, 8, 7, 3, 2, 1, 4, 5, 6);
        Assert.True(main.Applied);
        Assert.Equal((8, 7, 3, 2), (main.LearnedRows, main.BookLearned, main.QuickFilled, main.ExtensionFilled));
        Assert.Equal((1, 4, 5, 6), (main.UnknownSkillCount, main.SlotOutOfRangeCount, main.LevelClampedCount, main.QuickDroppedCount));

        var view = new OnlineSkillSyncReport(OnlineSkillApplyMode.View, -1, -1, -1, -1, -1, -1, -1, -1);
        Assert.True(view.Applied);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 0 },
            new[] { view.LearnedRows, view.BookLearned, view.QuickFilled, view.ExtensionFilled, view.UnknownSkillCount, view.SlotOutOfRangeCount, view.LevelClampedCount, view.QuickDroppedCount });
    }
}
