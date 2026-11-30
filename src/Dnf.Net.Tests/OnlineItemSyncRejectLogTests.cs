using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 被拒帧归因行 <see cref="OnlineItemSyncLog.FormatRejectLine"/>:整行字面量(手写,不引用产品常量)、每一段(类/包号、len、原因、space、fault@偏移、at=偏移)的写法与次序、
/// 最多列出 16 帧并用 <c>more=</c> 报告其余、<c>n</c> 含被省略的、空快照的同构写法、字符白名单,以及脱敏用例:
/// 往被拒帧的载荷里塞醒目的合成值,断言整行一个都不出现。<c>PROBE_ITEMS</c> 汇总行一字不变也在这里钉住。
/// </summary>
public class OnlineItemSyncRejectLogTests
{
    private static ItemRejectedFrame F(
        PacketClass packetClass,
        int id,
        int length,
        ItemFrameRejectReason reason,
        int? space = null,
        ItemEntryFault? fault = null,
        int? offset = null)
    {
        return new ItemRejectedFrame(packetClass, id, length, reason, space, fault, offset);
    }

    private static ItemSyncSnapshot Snapshot(int omitted, params ItemRejectedFrame[] frames)
    {
        int total = frames.Length + omitted;
        return new ItemSyncSnapshot(
            new Dictionary<ItemSpace, ItemSpaceState>(),
            null, null, null, null, null, null, null, null, null, null, null, null,
            total, 0, total, 0,
            frames,
            omitted);
    }

    private static ItemRejectedFrame[] Many(int count)
    {
        ItemRejectedFrame[] frames = new ItemRejectedFrame[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = F(PacketClass.Noti, 53, i, ItemFrameRejectReason.Malformed, offset: 1);
        }
        return frames;
    }

    // Many 造的第 i 帧(i 从 0 起)在行里的写法:len = i
    private static string Listed(int i)
    {
        return "0/53:len=" + i + ":Malformed:at=1";
    }

    private static string ListOf(int from, int toExclusive)
    {
        return string.Join(",", Enumerable.Range(from, toExclusive - from).Select(Listed));
    }

    // ======== 前缀与空快照 ========

    [Fact]
    public void The_prefixes_and_the_listing_cap_are_the_documented_values()
    {
        Assert.Equal("PROBE_ITEMS_REJECT", OnlineItemSyncLog.RejectProbePrefix);
        Assert.Equal("PROBE_ITEMS", OnlineItemSyncLog.ProbePrefix);
        Assert.Equal(16, OnlineItemSyncLog.MaxListedRejectedFrames);
    }

    [Fact]
    public void A_null_snapshot_prints_the_same_shaped_empty_line()
    {
        Assert.Equal("PROBE_ITEMS_REJECT n=0 frames=-", OnlineItemSyncLog.FormatRejectLine(null));
    }

    [Fact]
    public void A_snapshot_without_rejects_prints_the_same_shaped_empty_line()
    {
        Assert.Equal("PROBE_ITEMS_REJECT n=0 frames=-", OnlineItemSyncLog.FormatRejectLine(ItemSyncParser.Parse(Array.Empty<DecodedFrame>())));
        Assert.Equal("PROBE_ITEMS_REJECT n=0 frames=-", OnlineItemSyncLog.FormatRejectLine(Snapshot(0)));
    }

    // ======== 单帧写法 ========

    [Fact]
    public void A_kind_unresolved_frame_with_space_fault_and_offset_is_written_in_full()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(
            Snapshot(0, F(PacketClass.Noti, 13, 28, ItemFrameRejectReason.KindUnresolved, 7, ItemEntryFault.KindUnresolved, 24)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/13:len=28:KindUnresolved:space=7:fault=KindUnresolved@24", line);
    }

    [Fact]
    public void A_malformed_frame_with_only_an_offset_uses_the_at_form()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 105, 17, ItemFrameRejectReason.Malformed, offset: 16)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/105:len=17:Malformed:at=16", line);
    }

    [Fact]
    public void A_frame_with_no_position_has_only_the_class_id_length_and_reason()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 53, 0, ItemFrameRejectReason.Malformed)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/53:len=0:Malformed", line);
    }

    [Fact]
    public void The_class_is_written_as_its_number()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Cmd, 587, 2, ItemFrameRejectReason.Malformed, offset: 1)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=1/587:len=2:Malformed:at=1", line);
    }

    [Fact]
    public void Numbers_of_four_or_more_digits_are_written_without_group_separators()
    {
        // 大仓库的空间包,载荷长度与读取偏移都可能上千;逗号既是帧分隔符又在白名单里,
        // 千分位逗号会让整行有歧义却不会被白名单挡住,只有字面量能发现
        string line = OnlineItemSyncLog.FormatRejectLine(
            Snapshot(
                1500,
                F(PacketClass.Noti, 13, 1234, ItemFrameRejectReason.Malformed, 2, ItemEntryFault.Truncated, 1203),
                F(PacketClass.Noti, 105, 20000, ItemFrameRejectReason.Malformed, offset: 1000)));

        Assert.Equal(
            "PROBE_ITEMS_REJECT n=1502 frames=0/13:len=1234:Malformed:space=2:fault=Truncated@1203,0/105:len=20000:Malformed:at=1000 more=1500",
            line);
    }

    [Fact]
    public void A_space_without_a_position_comes_right_after_the_reason()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 14, 3, ItemFrameRejectReason.Malformed, space: 4)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/14:len=3:Malformed:space=4", line);
    }

    [Fact]
    public void A_fault_without_an_offset_has_no_at_sign()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(
            Snapshot(0, F(PacketClass.Noti, 14, 5, ItemFrameRejectReason.Malformed, 0, ItemEntryFault.Truncated)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/14:len=5:Malformed:space=0:fault=Truncated", line);
    }

    [Fact]
    public void An_offset_of_zero_is_printed_not_dropped()
    {
        Assert.Equal(
            "PROBE_ITEMS_REJECT n=1 frames=0/438:len=1:Malformed:at=0",
            OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 438, 1, ItemFrameRejectReason.Malformed, offset: 0))));
        Assert.Equal(
            "PROBE_ITEMS_REJECT n=1 frames=0/13:len=0:Malformed:space=0:fault=Truncated@0",
            OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 13, 0, ItemFrameRejectReason.Malformed, 0, ItemEntryFault.Truncated, 0))));
    }

    [Theory]
    [InlineData(ItemEntryFault.Truncated, "Truncated")]
    [InlineData(ItemEntryFault.InvalidBlockLength, "InvalidBlockLength")]
    [InlineData(ItemEntryFault.InvalidRandomOption, "InvalidRandomOption")]
    [InlineData(ItemEntryFault.KindUnresolved, "KindUnresolved")]
    public void Every_entry_fault_is_written_by_its_enum_name(ItemEntryFault fault, string name)
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, F(PacketClass.Noti, 13, 9, ItemFrameRejectReason.Malformed, 1, fault, 3)));

        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/13:len=9:Malformed:space=1:fault=" + name + "@3", line);
    }

    // ======== 多帧:次序与分隔 ========

    [Fact]
    public void Several_frames_are_comma_separated_in_arrival_order()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(
            0,
            F(PacketClass.Noti, 105, 17, ItemFrameRejectReason.Malformed, offset: 16),
            F(PacketClass.Noti, 13, 30, ItemFrameRejectReason.Malformed, 0, ItemEntryFault.Truncated, 27),
            F(PacketClass.Cmd, 587, 2, ItemFrameRejectReason.Malformed, offset: 1),
            F(PacketClass.Noti, 14, 28, ItemFrameRejectReason.KindUnresolved, 3, ItemEntryFault.KindUnresolved, 24)));

        Assert.Equal(
            "PROBE_ITEMS_REJECT n=4 frames="
            + "0/105:len=17:Malformed:at=16,"
            + "0/13:len=30:Malformed:space=0:fault=Truncated@27,"
            + "1/587:len=2:Malformed:at=1,"
            + "0/14:len=28:KindUnresolved:space=3:fault=KindUnresolved@24",
            line);
    }

    // ======== 上限与 more ========

    [Fact]
    public void Exactly_sixteen_frames_are_all_listed_without_more()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, Many(16)));

        Assert.Equal("PROBE_ITEMS_REJECT n=16 frames=" + ListOf(0, 16), line);
        Assert.DoesNotContain("more=", line);
    }

    [Fact]
    public void Seventeen_frames_list_sixteen_and_report_one_more()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, Many(17)));

        Assert.Equal("PROBE_ITEMS_REJECT n=17 frames=" + ListOf(0, 16) + " more=1", line);
    }

    [Fact]
    public void Twenty_frames_list_the_first_sixteen_in_order_and_report_four_more()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, Many(20)));

        Assert.Equal("PROBE_ITEMS_REJECT n=20 frames=" + ListOf(0, 16) + " more=4", line);
        Assert.DoesNotContain("len=16:", line);
    }

    [Fact]
    public void Fifteen_frames_are_all_listed_without_more()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(0, Many(15)));

        Assert.Equal("PROBE_ITEMS_REJECT n=15 frames=" + ListOf(0, 15), line);
    }

    [Fact]
    public void A_full_snapshot_with_omitted_records_reports_the_total_and_everything_not_listed()
    {
        // 快照留了 64 条、另有 6 条只计数:总数 70,列出 16,more = 54
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(6, Many(64)));

        Assert.Equal("PROBE_ITEMS_REJECT n=70 frames=" + ListOf(0, 16) + " more=54", line);
    }

    [Fact]
    public void Omitted_records_count_in_n_and_in_more_even_when_every_kept_record_is_listed()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(5, Many(2)));

        Assert.Equal("PROBE_ITEMS_REJECT n=7 frames=" + ListOf(0, 2) + " more=5", line);
    }

    [Fact]
    public void A_snapshot_with_only_omitted_records_still_reports_them()
    {
        string line = OnlineItemSyncLog.FormatRejectLine(Snapshot(3));

        Assert.Equal("PROBE_ITEMS_REJECT n=3 frames=- more=3", line);
    }

    // ======== 汇总行不受影响 ========

    [Fact]
    public void The_summary_line_does_not_depend_on_the_rejected_records()
    {
        ItemSyncSnapshot withRecords = Snapshot(0, Many(3));
        ItemSyncSnapshot withoutRecords = new ItemSyncSnapshot(
            new Dictionary<ItemSpace, ItemSpaceState>(),
            null, null, null, null, null, null, null, null, null, null, null, null,
            3, 0, 3, 0);

        Assert.Equal(OnlineItemSyncLog.FormatProbeLine(withoutRecords), OnlineItemSyncLog.FormatProbeLine(withRecords));
        Assert.Equal(
            "PROBE_ITEMS seen=3 parsed=0 malformed=3 unresolved=0 bag=0 avatarBag=0 cargo=0 petBag=0 bodyEquip=0 accountCargo=0 selfEquip=0 gold=0 coin=0 winPoint=0 cera=0 avatarCoin=0 tailBytes=0 nonOkEntries=0",
            OnlineItemSyncLog.FormatProbeLine(withRecords));
    }

    // ======== 字符白名单与脱敏 ========

    private static readonly Regex Whitelist = new Regex("^[A-Za-z0-9_/:=,@ -]+$");

    [Fact]
    public void The_line_only_uses_the_whitelisted_characters_for_every_shape_of_frame()
    {
        ItemRejectedFrame[] frames =
        {
            F(PacketClass.Noti, 13, 28, ItemFrameRejectReason.KindUnresolved, 7, ItemEntryFault.KindUnresolved, 24),
            F(PacketClass.Noti, 13, 30, ItemFrameRejectReason.Malformed, 0, ItemEntryFault.Truncated, 27),
            F(PacketClass.Noti, 13, 70, ItemFrameRejectReason.Malformed, 1, ItemEntryFault.InvalidBlockLength, 28),
            F(PacketClass.Noti, 14, 28, ItemFrameRejectReason.Malformed, 0, ItemEntryFault.InvalidRandomOption, 26),
            F(PacketClass.Noti, 105, 17, ItemFrameRejectReason.Malformed, offset: 16),
            F(PacketClass.Cmd, 587, 0, ItemFrameRejectReason.Malformed),
            F(PacketClass.Noti, 14, 3, ItemFrameRejectReason.Malformed, space: 4),
        };

        foreach (ItemSyncSnapshot snapshot in new[] { Snapshot(0, frames), Snapshot(9, frames), Snapshot(0), Snapshot(4) })
        {
            string line = OnlineItemSyncLog.FormatRejectLine(snapshot);
            Assert.Matches(Whitelist, line);
            Assert.DoesNotContain('\n', line);
            Assert.DoesNotContain('\r', line);
        }
        Assert.Matches(Whitelist, OnlineItemSyncLog.FormatRejectLine(null));
        Assert.Matches(Whitelist, OnlineItemSyncLog.FormatRejectLine(Snapshot(0, Many(40))));
    }

    [Fact]
    public void Payload_content_item_ids_slots_and_names_never_reach_the_line()
    {
        // 被拒帧的载荷里塞醒目的合成值:物品号 2053725261 与 2147001111、槽号 4321 与 4322、Data 8811220 与 5566778、附魔 7733551、增幅值 9191、名字字节 "SECRET"
        ItemSpec secret = new ItemSpec { Slot = 4321, ItemId = 2053725261, Data = 8811220, Enchant = 7733551, AmpValue = 9191 };
        ItemSpec secret2 = new ItemSpec { Slot = 4322, ItemId = 2147001111, Data = 5566778 };
        byte[] name = System.Text.Encoding.ASCII.GetBytes("SECRET");
        byte[] petBag = PetSpacePacket(secret, secret2);   // 缺回调:KindUnresolved,载荷里有上面的取值
        byte[] updateBodyEquip = UpdatePacket(3, secret2); // 同上
        byte[] truncatedBag = new NoticePayloadBuilder().U8(0).U16(8).U16(9).U16(4321).U32(2053725261).U32(8811220).U8(5).Raw(name).ToArray(); // 个数 9 但剩余不够九条:谎报个数
        byte[] petTable = new NoticePayloadBuilder().U8(3).U32(2147001111).U8(80).U8(1).U32(8811220).U8(7).U32(name.Length).Raw(name).U8(0).ToArray(); // 个数 3 但剩余不够三条:谎报个数

        ItemSyncSnapshot snapshot = ItemSyncParser.Parse(new[]
        {
            FrameOf(ClassNoti, 13, petBag),
            FrameOf(ClassNoti, 14, updateBodyEquip),
            FrameOf(ClassNoti, 13, truncatedBag),
            FrameOf(ClassNoti, 105, petTable),
        });
        Assert.Equal(4, snapshot.RejectedFrames.Count);   // 确认这些载荷真的都被拒了(否则下面的"不出现"没有意义)

        string line = OnlineItemSyncLog.FormatRejectLine(snapshot);

        Assert.StartsWith("PROBE_ITEMS_REJECT n=4 frames=", line);
        foreach (string forbidden in new[] { "2053725261", "2147001111", "4321", "4322", "8811220", "5566778", "7733551", "9191", "SECRET" })
        {
            Assert.DoesNotContain(forbidden, line, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Matches(Whitelist, line);
    }
}
