using System.Text;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// <see cref="OnlineLookLog.FormatProbeLine"/>(探针 <c>PROBE_LOOK</c> 行)整行逐字断言:无值 / 各槽位区间的归类边界 / 互不相同的计数(防串字段)/
/// 公共视图与装扮背包的计数 / 角色列表那条记录的装备条数。期望的整行都写成字面量。全是合成值,不含任何真实数据。
/// </summary>
public sealed class OnlineLookLogTests
{
    private const int SpaceId = 13;

    private const string ZeroLine =
        "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=-";

    // 把合成物品号判成"普通物品":这样本人视图的详细条目在任何槽号上都没有装扮块与宠物 u32,条目槽号完全由测试决定。
    private static readonly DictionaryKindResolver PlainItems = new DictionaryKindResolver().With(ItemA, ResolvedItemKind.Other);

    private static DecodedFrame SelfViewFrame(params int[] slots)
    {
        ItemSpec[] entries = slots.Select(slot => Item(slot)).ToArray();
        return UserInfoTestData.DecodedFrameOf(SelfViewPacket(1, 7, 1234, new byte[8], 0x55, new byte[4], entries));
    }

    private static DecodedFrame PublicViewFrame(int uid, int recordCount)
    {
        (int Slot, long ItemId, int Packed)[] records = Enumerable.Range(0, recordCount).Select(i => (Slot: i, ItemId: ItemA, Packed: 0)).ToArray();
        return UserInfoTestData.DecodedFrameOf(
            PublicViewPacket(1, uid, Encoding.ASCII.GetBytes("n" + uid), new byte[] { 1, 2, 3, 4, 5, 6 }, 1, new byte[4], records));
    }

    private static DecodedFrame AvatarBagFrame(int count)
    {
        ItemSpec[] items = Enumerable.Range(0, count).Select(slot =>
        {
            ItemSpec spec = Item(slot);
            spec.SocketBlock = Socket();
            spec.ExpansionBlock = Expansion();
            return spec;
        }).ToArray();
        return FrameOf(ClassNoti, SpaceId, DirectFramePayload(AvatarSpacePacket(items), SpaceId));
    }

    private static ItemSyncSnapshot Items(params DecodedFrame[] frames)
    {
        return ItemSyncParser.Parse(frames, PlainItems);
    }

    private static TownEntrySnapshot Town(int? equipCount)
    {
        return new TownEntrySnapshot(1, true, 62, 51, 6, 13, 45, 4, 3, 1, equipCount);
    }

    // ======== 没有值 ========

    [Fact]
    public void Nothing_at_all_gives_zeros_and_a_dash_for_the_list_count()
    {
        Assert.Equal(ZeroLine, OnlineLookLog.FormatProbeLine(null, null));
        Assert.Equal(ZeroLine, OnlineLookLog.FormatProbeLine(ItemSyncParser.Parse(Array.Empty<DecodedFrame>()), TownEntrySnapshot.Empty));
    }

    [Fact]
    public void The_prefix_constant_is_the_line_start()
    {
        Assert.Equal("PROBE_LOOK", OnlineLookLog.ProbePrefix);
        Assert.StartsWith("PROBE_LOOK ", OnlineLookLog.FormatProbeLine(null, null));
    }

    // ======== 互不相同的计数:防串字段 ========

    [Fact]
    public void Every_field_comes_from_the_right_source_with_distinct_numbers()
    {
        // 本人视图 13 条:槽 0、4、9 → 0..9 区间 3 条;槽 10 没有;槽 11 → 1 条;槽 12、13、15、20、21 → 12..21 区间 5 条;槽 22..25 → 4 条
        DecodedFrame self = SelfViewFrame(0, 4, 9, 11, 12, 13, 15, 20, 21, 22, 23, 24, 25);
        // 公共视图两帧:紧凑装备记录 3 条与 4 条 → 2 个视图、共 7 条
        // 装扮背包 6 条;角色列表里选中的那条带 8 条紧凑装备记录
        ItemSyncSnapshot items = Items(self, PublicViewFrame(901, 3), PublicViewFrame(902, 4), AvatarBagFrame(6));

        Assert.Equal(
            "PROBE_LOOK selfView=1 self0to9=3 self10=0 self11=1 self12to21=5 self22to25=4 pubViews=2 pubEquips=7 avatarBag=6 listEquips=8",
            OnlineLookLog.FormatProbeLine(items, Town(8)));
    }

    // ======== 槽位区间的边界:每个槽单独放,只在它该在的那一格里计数 ========

    [Theory]
    [InlineData(0, "self0to9=1 self10=0 self11=0 self12to21=0 self22to25=0")]
    [InlineData(9, "self0to9=1 self10=0 self11=0 self12to21=0 self22to25=0")]
    [InlineData(10, "self0to9=0 self10=1 self11=0 self12to21=0 self22to25=0")]
    [InlineData(11, "self0to9=0 self10=0 self11=1 self12to21=0 self22to25=0")]
    [InlineData(12, "self0to9=0 self10=0 self11=0 self12to21=1 self22to25=0")]
    [InlineData(21, "self0to9=0 self10=0 self11=0 self12to21=1 self22to25=0")]
    [InlineData(22, "self0to9=0 self10=0 self11=0 self12to21=0 self22to25=1")]
    [InlineData(25, "self0to9=0 self10=0 self11=0 self12to21=0 self22to25=1")]
    public void A_single_self_view_entry_is_counted_in_exactly_its_own_range(int slot, string expectedSlice)
    {
        string line = OnlineLookLog.FormatProbeLine(Items(SelfViewFrame(slot)), null);

        Assert.Equal("PROBE_LOOK selfView=1 " + expectedSlice + " pubViews=0 pubEquips=0 avatarBag=0 listEquips=-", line);
    }

    [Theory]
    [InlineData(26)]
    [InlineData(255)]
    public void A_self_view_with_a_slot_beyond_25_is_not_read_so_the_ranges_never_see_it(int slot)
    {
        // 格式化器把"大于 21"的槽都算进 22..25,前提是读取器不放行 25 以上的槽号:这条用例钉住这个前提(读取器放宽了就该给格式化器加上界)。
        ItemSyncSnapshot items = Items(SelfViewFrame(12, slot));

        Assert.Null(items.SelfView);
        Assert.Equal(1, items.FramesMalformed);
        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=-",
            OnlineLookLog.FormatProbeLine(items, null));
    }

    [Fact]
    public void A_self_view_without_entries_is_present_with_all_ranges_zero()
    {
        Assert.Equal(
            "PROBE_LOOK selfView=1 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=-",
            OnlineLookLog.FormatProbeLine(Items(SelfViewFrame()), null));
    }

    [Fact]
    public void Repeated_slots_are_counted_per_entry_not_per_distinct_slot()
    {
        // 同一个槽号出现三次就是三条(只数条目,不去重)
        Assert.Contains(" self12to21=3 ", OnlineLookLog.FormatProbeLine(Items(SelfViewFrame(14, 14, 14)), null));
    }

    // ======== 公共视图 ========

    [Fact]
    public void A_public_view_without_equips_still_counts_as_a_view()
    {
        string line = OnlineLookLog.FormatProbeLine(Items(PublicViewFrame(901, 0), PublicViewFrame(902, 2)), null);

        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=2 pubEquips=2 avatarBag=0 listEquips=-",
            line);
    }

    [Fact]
    public void A_self_view_is_not_a_public_view_and_a_public_view_is_not_a_self_view()
    {
        string onlySelf = OnlineLookLog.FormatProbeLine(Items(SelfViewFrame(12)), null);
        string onlyPublic = OnlineLookLog.FormatProbeLine(Items(PublicViewFrame(901, 5)), null);

        Assert.Contains(" selfView=1 ", onlySelf);
        Assert.Contains(" pubViews=0 pubEquips=0 ", onlySelf);
        Assert.Contains(" selfView=0 ", onlyPublic);
        Assert.Contains(" self12to21=0 ", onlyPublic);
        Assert.Contains(" pubViews=1 pubEquips=5 ", onlyPublic);
    }

    // ======== 装扮背包 ========

    [Fact]
    public void The_avatar_bag_count_is_its_entry_count_and_an_empty_one_is_zero()
    {
        Assert.Contains(" avatarBag=6 ", OnlineLookLog.FormatProbeLine(Items(AvatarBagFrame(6)), null));
        Assert.Contains(" avatarBag=0 ", OnlineLookLog.FormatProbeLine(Items(AvatarBagFrame(0)), null));
    }

    // ======== 角色列表里选中的那条记录 ========

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    [InlineData(12, "12")]
    public void The_list_count_is_a_plain_decimal_and_zero_is_a_value(int count, string expected)
    {
        Assert.EndsWith(" listEquips=" + expected, OnlineLookLog.FormatProbeLine(null, Town(count)));
    }

    [Fact]
    public void A_town_snapshot_without_the_record_leaves_a_dash()
    {
        Assert.EndsWith(" listEquips=-", OnlineLookLog.FormatProbeLine(null, Town(null)));
        Assert.EndsWith(" listEquips=-", OnlineLookLog.FormatProbeLine(null, TownEntrySnapshot.Empty));
    }

    [Fact]
    public void The_town_part_and_the_item_part_do_not_depend_on_each_other()
    {
        ItemSyncSnapshot items = Items(AvatarBagFrame(2));

        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=2 listEquips=-",
            OnlineLookLog.FormatProbeLine(items, null));
        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=4",
            OnlineLookLog.FormatProbeLine(null, Town(4)));
    }

    [Fact]
    public void The_line_is_a_single_line_of_space_separated_key_value_tokens()
    {
        string line = OnlineLookLog.FormatProbeLine(Items(SelfViewFrame(0, 12), PublicViewFrame(901, 1), AvatarBagFrame(1)), Town(3));

        Assert.DoesNotContain("\n", line);
        Assert.DoesNotContain("\r", line);
        string[] tokens = line.Split(' ');
        Assert.Equal("PROBE_LOOK", tokens[0]);
        Assert.Equal(10, tokens.Length - 1);
        foreach (string token in tokens.Skip(1))
        {
            Assert.Matches("^[A-Za-z0-9]+=[0-9\\-]+$", token);
        }
    }
}
