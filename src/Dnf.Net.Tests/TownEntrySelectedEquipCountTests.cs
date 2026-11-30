using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.UserInfoTestData;

namespace Dnf.Net.Tests;

/// <summary>
/// <see cref="TownEntrySnapshot.SelectedEquipCount"/>:角色选择列表里选中槽位那一条记录带的紧凑装备记录条数(只是个数)。
/// 与等级、职业、成长类型同一条记录、同一次读通;没有选中槽位、槽位不在列表里、读不通、没有列表帧时保持 null;后到的读通的列表覆盖先到的,读不通的不冲掉。
/// 旧的 10 参数构造与 <see cref="TownEntrySnapshot.Empty"/> 没有这一项(null);<see cref="OnlineNetLog.Snapshot"/> 的输出不受它影响。全是合成值。
/// </summary>
public sealed class TownEntrySelectedEquipCountTests
{
    private static DecodedFrame ListFrame(params EntrySpec[] entries)
    {
        return DecodedFrameOf(Packet(entries));
    }

    private static DecodedFrame ListFrame(int equipsOfFirst, int equipsOfSecond, int equipsOfThird)
    {
        return ListFrame(Standard(0, equipCount: equipsOfFirst), Standard(1, equipCount: equipsOfSecond), Standard(2, equipCount: equipsOfThird));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 0)]       // 0 条也是有值:读通了,只是没有装备记录
    [InlineData(2, 5)]
    public void The_count_is_taken_from_the_selected_entry_only(int slot, int expected)
    {
        TownEntrySnapshot snapshot = TownEntryParser.Parse(new[] { ListFrame(2, 0, 5) }, slot);

        Assert.Equal(expected, snapshot.SelectedEquipCount);
        Assert.Equal(slot, snapshot.Slot);
        Assert.NotNull(snapshot.Level);                      // 同一次读通:等级、职业、成长类型一起有
        Assert.NotNull(snapshot.Job);
        Assert.NotNull(snapshot.GrowType);
    }

    [Fact]
    public void The_count_is_the_number_of_compact_records_not_a_slot_or_an_item()
    {
        TownEntrySnapshot snapshot = TownEntryParser.Parse(new[] { ListFrame(Standard(0, equipCount: 11)) }, 0);

        Assert.Equal(11, snapshot.SelectedEquipCount);
    }

    [Fact]
    public void Without_a_selected_slot_the_count_stays_null()
    {
        TownEntrySnapshot noSlot = TownEntryParser.Parse(new[] { ListFrame(2, 0, 5) });
        TownEntrySnapshot negative = TownEntryParser.Parse(new[] { ListFrame(2, 0, 5) }, -1);

        Assert.Null(noSlot.SelectedEquipCount);
        Assert.Null(negative.SelectedEquipCount);
        Assert.Null(noSlot.Level);
    }

    [Fact]
    public void A_slot_beyond_the_list_leaves_the_count_null_and_counts_the_frame_as_malformed()
    {
        TownEntrySnapshot snapshot = TownEntryParser.Parse(new[] { ListFrame(2, 0, 5) }, 3);

        Assert.Null(snapshot.SelectedEquipCount);
        Assert.Null(snapshot.Level);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void Without_any_list_frame_the_count_stays_null()
    {
        Assert.Null(TownEntryParser.Parse(Array.Empty<DecodedFrame>(), 0).SelectedEquipCount);
        Assert.Null(TownEntryParser.Parse(null, 0).SelectedEquipCount);
    }

    [Fact]
    public void A_list_that_cannot_be_read_leaves_the_count_null()
    {
        byte[] broken = Packet(Standard(0, equipCount: 3));
        byte[] truncated = broken.Take(broken.Length - 5).ToArray();

        TownEntrySnapshot snapshot = TownEntryParser.Parse(new[] { DecodedFrameOf(truncated) }, 0);

        Assert.Null(snapshot.SelectedEquipCount);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void A_later_readable_list_replaces_the_count_and_a_later_broken_one_does_not_wipe_it()
    {
        byte[] broken = Packet(Standard(0, equipCount: 3)).Take(10).ToArray();

        TownEntrySnapshot replaced = TownEntryParser.Parse(new[] { ListFrame(1, 0, 0), ListFrame(4, 0, 0) }, 0);
        TownEntrySnapshot kept = TownEntryParser.Parse(new[] { ListFrame(1, 0, 0), DecodedFrameOf(broken) }, 0);

        Assert.Equal(4, replaced.SelectedEquipCount);
        Assert.Equal(1, kept.SelectedEquipCount);
        Assert.Equal(1, kept.FramesMalformed);
        Assert.NotNull(kept.Level);
    }

    [Fact]
    public void The_ten_argument_constructor_and_Empty_carry_no_count()
    {
        Assert.Null(TownEntrySnapshot.Empty.SelectedEquipCount);
        Assert.Null(new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1).SelectedEquipCount);
        Assert.Equal(7, new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1, 7).SelectedEquipCount);
        Assert.Equal(0, new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1, 0).SelectedEquipCount);
    }

    [Fact]
    public void The_extra_constructor_argument_changes_nothing_else()
    {
        var plain = new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1);
        var counted = new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1, 9);

        Assert.Equal(plain.Slot, counted.Slot);
        Assert.Equal(plain.EnterComplete, counted.EnterComplete);
        Assert.Equal(plain.Level, counted.Level);
        Assert.Equal(plain.Job, counted.Job);
        Assert.Equal(plain.GrowType, counted.GrowType);
        Assert.Equal(plain.ServerHour, counted.ServerHour);
        Assert.Equal(plain.ServerMinute, counted.ServerMinute);
        Assert.Equal(plain.FramesSeen, counted.FramesSeen);
        Assert.Equal(plain.FramesParsed, counted.FramesParsed);
        Assert.Equal(plain.FramesMalformed, counted.FramesMalformed);
    }

    [Fact]
    public void The_net_log_line_does_not_mention_the_count()
    {
        var plain = new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1);
        var counted = new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1, 9);

        Assert.Equal(OnlineNetLog.Snapshot(plain), OnlineNetLog.Snapshot(counted));
    }
}
