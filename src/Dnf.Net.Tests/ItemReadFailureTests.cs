using System.Text;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 各物品类解析器带 <see cref="ItemReadFailure"/> 的 internal 重载:和旧公开签名的结论逐一一致(整包与每个真前缀都比),
/// 读不通时偏移落在 [0, 载荷长度] 内、读通与载荷为 null 时没有故障也没有偏移;<see cref="ItemReadFailure.At"/> 本身的取值规则。
/// 具体"读到哪里放弃"的偏移字面量由 <see cref="ItemRejectedFramesTests"/> 逐包钉住。载荷全是手工拼的合成字节。
/// </summary>
public class ItemReadFailureTests
{
    private delegate bool OldSignature(byte[] payload);

    private delegate bool NewSignature(byte[] payload, out ItemReadFailure failure);

    // ======== ItemReadFailure.At ========

    [Fact]
    public void At_takes_the_reader_cursor_as_the_offset()
    {
        PacketReader reader = new PacketReader(new byte[] { 1, 2, 3, 4, 5 });
        Assert.True(reader.TryGetUShort(out _));
        Assert.True(reader.TryGetByte(out _));

        ItemReadFailure failure = ItemReadFailure.At(reader);

        Assert.Equal(3, failure.Offset);
        Assert.Null(failure.Fault);
    }

    [Fact]
    public void At_does_not_move_with_a_failed_read_so_it_reports_the_end_of_the_last_good_read()
    {
        PacketReader reader = new PacketReader(new byte[] { 1, 2, 3 });
        Assert.True(reader.TryGetByte(out _));
        Assert.False(reader.TryGetUInt(out _));

        Assert.Equal(1, ItemReadFailure.At(reader).Offset);
    }

    [Theory]
    [InlineData(ItemEntryFault.Truncated)]
    [InlineData(ItemEntryFault.InvalidBlockLength)]
    [InlineData(ItemEntryFault.InvalidRandomOption)]
    [InlineData(ItemEntryFault.KindUnresolved)]
    public void At_keeps_a_real_entry_fault(ItemEntryFault fault)
    {
        PacketReader reader = new PacketReader(new byte[] { 1, 2, 3, 4 });
        Assert.True(reader.TryGetUInt(out _));

        ItemReadFailure failure = ItemReadFailure.At(reader, fault);

        Assert.Equal(fault, failure.Fault);
        Assert.Equal(4, failure.Offset);
    }

    [Fact]
    public void At_maps_the_none_fault_to_no_value_rather_than_to_a_none_fault()
    {
        PacketReader reader = new PacketReader(new byte[] { 1 });

        ItemReadFailure failure = ItemReadFailure.At(reader, ItemEntryFault.None);

        Assert.Null(failure.Fault);
        Assert.Equal(0, failure.Offset);
    }

    [Fact]
    public void At_with_no_reader_has_no_offset()
    {
        ItemReadFailure failure = ItemReadFailure.At(null, ItemEntryFault.Truncated);

        Assert.Equal(ItemEntryFault.Truncated, failure.Fault);
        Assert.Null(failure.Offset);
    }

    [Fact]
    public void The_default_failure_has_neither_fault_nor_offset()
    {
        ItemReadFailure failure = default;

        Assert.Null(failure.Fault);
        Assert.Null(failure.Offset);
    }

    // ======== 新旧重载逐一一致 ========

    // 整包读通(failure 没有值),每个真前缀与旧签名结论一致,读不通时偏移在 [0, 前缀长度] 内;载荷为 null 读不通且没有偏移。
    private static void AssertOverloadAgreesWithTheLegacySignature(byte[] valid, OldSignature legacy, NewSignature overload)
    {
        Assert.True(legacy(valid));
        Assert.True(overload(valid, out ItemReadFailure whole));
        Assert.Null(whole.Fault);
        Assert.Null(whole.Offset);

        for (int length = 0; length < valid.Length; length++)
        {
            byte[] prefix = valid.AsSpan(0, length).ToArray();
            bool expected = legacy(prefix);
            bool actual = overload(prefix, out ItemReadFailure failure);

            Assert.Equal(expected, actual);
            if (actual)
            {
                Assert.Null(failure.Fault);
                Assert.Null(failure.Offset);
            }
            else
            {
                Assert.NotNull(failure.Offset);
                Assert.InRange(failure.Offset.Value, 0, length);
            }
        }

        Assert.False(overload(null, out ItemReadFailure forNull));
        Assert.Null(forNull.Fault);
        Assert.Null(forNull.Offset);
    }

    private static ItemSpec AvatarItem(int slot, long itemId)
    {
        ItemSpec spec = Item(slot, itemId);
        spec.SocketBlock = Socket();
        spec.ExpansionBlock = Expansion();
        return spec;
    }

    [Fact]
    public void Cera_overload_agrees()
    {
        byte[] valid = { 1, 0x10, 0, 0, 0, 0x20, 0, 0, 0, 0x30, 0, 0, 0 };

        AssertOverloadAgreesWithTheLegacySignature(
            valid,
            p => CeraParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => CeraParser.TryParse(p, out _, out f));
    }

    [Fact]
    public void Avatar_coin_overload_agrees_for_success_and_failure_replies()
    {
        foreach (byte[] valid in new[] { new byte[] { 1, 0x78, 0x56, 0x34, 0x12 }, new byte[] { 0, 5 } })
        {
            AssertOverloadAgreesWithTheLegacySignature(
                valid,
                p => AvatarCoinParser.TryParse(p, out _),
                (byte[] p, out ItemReadFailure f) => AvatarCoinParser.TryParse(p, out _, out f));
        }
    }

    [Fact]
    public void Max_equip_level_overload_agrees()
    {
        AssertOverloadAgreesWithTheLegacySignature(
            new byte[] { 0x34, 0x12 },
            p => MaxEquipLevelParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => MaxEquipLevelParser.TryParse(p, out _, out f));
    }

    [Fact]
    public void Hotkey_overload_agrees()
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(3).U32(0xBC);
        for (int i = 0; i < 94; i++)
        {
            b.U16(i + 1);
        }

        AssertOverloadAgreesWithTheLegacySignature(
            b.ToArray(),
            p => HotkeyOptionParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => HotkeyOptionParser.TryParse(p, out _, out f));
    }

    [Fact]
    public void Item_lock_overload_agrees_with_and_without_extra_words()
    {
        byte[] valid = new NoticePayloadBuilder().U16(2).U8(0).U16(5).U8(2).U32(0x11111111).U8(1).U16(6).U8(0).ToArray();

        AssertOverloadAgreesWithTheLegacySignature(
            valid,
            p => ItemLockParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => ItemLockParser.TryParse(p, out _, out f));
    }

    [Fact]
    public void Continuous_item_list_overload_agrees()
    {
        byte[] valid = { 2, 0x11, 0, 0, 0, 0x22, 0, 0, 0, 0x33, 0, 0, 0, 0x44, 0, 0, 0 };

        AssertOverloadAgreesWithTheLegacySignature(
            valid,
            p => ContinuousItemListParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => ContinuousItemListParser.TryParse(p, out _, out f));
    }

    [Fact]
    public void Creature_attribute_overload_agrees_for_both_growth_flags()
    {
        byte[] withoutGrowth = new NoticePayloadBuilder().U8(1).U32(9001).U8(80).U8(1).U32(500).U8(7).U32(2).Raw(0x41, 0x42).U8(0).ToArray();
        byte[] withGrowth = new NoticePayloadBuilder().U8(2)
            .U32(9001).U8(80).U8(0).U32(500).U8(3).U8(4).U8(7).U32(1).Raw(0x41).U8(0)
            .U32(9002).U8(81).U8(1).U32(501).U8(8).U32(0).U8(1).ToArray();

        foreach (byte[] valid in new[] { withoutGrowth, withGrowth })
        {
            AssertOverloadAgreesWithTheLegacySignature(
                valid,
                p => CreatureAttributeParser.TryParse(p, out _),
                (byte[] p, out ItemReadFailure f) => CreatureAttributeParser.TryParse(p, out _, out f));
        }
    }

    [Fact]
    public void Expand_equip_overload_agrees_with_the_legacy_signatures_with_and_without_a_resolver()
    {
        byte[] valid = new NoticePayloadBuilder().U16(9001).U8(10).AppendDetailList(Item(12, ItemA), Item(13, ItemB)).U8(11).AppendDetailList().U8(12).AppendDetailList(Item(21, ItemC)).ToArray();

        AssertOverloadAgreesWithTheLegacySignature(
            valid,
            p => ExpandEquipParser.TryParse(p, out _),
            (byte[] p, out ItemReadFailure f) => ExpandEquipParser.TryParse(p, null, out _, out f));
        AssertOverloadAgreesWithTheLegacySignature(
            valid,
            p => ExpandEquipParser.TryParse(p, new DictionaryKindResolver(), out _),
            (byte[] p, out ItemReadFailure f) => ExpandEquipParser.TryParse(p, new DictionaryKindResolver(), out _, out f));
    }

    [Fact]
    public void User_info_view_overload_agrees_for_public_and_self_views_and_for_unsupported_modes()
    {
        byte[] publicView = PublicViewPacket(1, 901, Encoding.ASCII.GetBytes("n901"), new byte[] { 1, 2, 3, 4, 5, 6 }, 1, new byte[0], (10, ItemA, 0), (11, ItemB, 0));
        byte[] selfView = SelfViewPacket(1, 7, 1234, new byte[8], 0x55, new byte[0], Item(12, ItemA), Item(14, ItemB));

        foreach (byte[] valid in new[] { publicView, selfView })
        {
            AssertOverloadAgreesWithTheLegacySignature(
                valid,
                p => UserInfoViewParser.TryParse(p, null, out _, out _),
                (byte[] p, out ItemReadFailure f) => UserInfoViewParser.TryParse(p, null, out _, out _, out f));
        }

        // 状态也一致:每个前缀上新旧重载给出同一个 UserInfoViewStatus;模式 2 是 UnsupportedMode,不留故障与偏移
        foreach (byte[] valid in new[] { publicView, selfView })
        {
            for (int length = 0; length <= valid.Length; length++)
            {
                byte[] prefix = valid.AsSpan(0, length).ToArray();
                UserInfoViewParser.TryParse(prefix, null, out _, out UserInfoViewStatus legacyStatus);
                UserInfoViewParser.TryParse(prefix, null, out _, out UserInfoViewStatus status, out _);
                Assert.Equal(legacyStatus, status);
            }
        }
        Assert.False(UserInfoViewParser.TryParse(new byte[] { 2, 0, 0 }, null, out _, out UserInfoViewStatus unsupported, out ItemReadFailure unsupportedFailure));
        Assert.Equal(UserInfoViewStatus.UnsupportedMode, unsupported);
        Assert.Null(unsupportedFailure.Fault);
        Assert.Null(unsupportedFailure.Offset);
    }

    private static void AssertListOverloadAgrees(byte[] valid, IItemKindResolver resolver)
    {
        // 状态与成败逐前缀一致
        for (int length = 0; length <= valid.Length; length++)
        {
            byte[] prefix = valid.AsSpan(0, length).ToArray();
            bool legacy = ItemListParser.TryParse(prefix, resolver, out _, out ItemParseStatus legacyStatus);
            bool actual = ItemListParser.TryParse(prefix, resolver, out _, out ItemParseStatus status, out ItemReadFailure failure);

            Assert.Equal(legacy, actual);
            Assert.Equal(legacyStatus, status);
            if (actual)
            {
                Assert.Null(failure.Fault);
                Assert.Null(failure.Offset);
            }
            else
            {
                Assert.NotNull(failure.Offset);
                Assert.InRange(failure.Offset.Value, 0, length);
                // 需要类型却没有答案 ⇔ 条目故障是 KindUnresolved ⇔ 状态是 KindUnresolved
                Assert.Equal(status == ItemParseStatus.KindUnresolved, failure.Fault == ItemEntryFault.KindUnresolved);
            }
        }

        Assert.False(ItemListParser.TryParse(null, resolver, out _, out _, out ItemReadFailure forNull));
        Assert.Null(forNull.Offset);
        Assert.Null(forNull.Fault);
    }

    private static void AssertUpdateOverloadAgrees(byte[] valid, IItemKindResolver resolver)
    {
        for (int length = 0; length <= valid.Length; length++)
        {
            byte[] prefix = valid.AsSpan(0, length).ToArray();
            bool legacy = ItemUpdateParser.TryParse(prefix, resolver, out _, out ItemParseStatus legacyStatus);
            bool actual = ItemUpdateParser.TryParse(prefix, resolver, out _, out ItemParseStatus status, out ItemReadFailure failure);

            Assert.Equal(legacy, actual);
            Assert.Equal(legacyStatus, status);
            if (actual)
            {
                Assert.Null(failure.Fault);
                Assert.Null(failure.Offset);
            }
            else
            {
                Assert.NotNull(failure.Offset);
                Assert.InRange(failure.Offset.Value, 0, length);
                Assert.Equal(status == ItemParseStatus.KindUnresolved, failure.Fault == ItemEntryFault.KindUnresolved);
            }
        }

        Assert.False(ItemUpdateParser.TryParse(null, resolver, out _, out _, out ItemReadFailure forNull));
        Assert.Null(forNull.Offset);
        Assert.Null(forNull.Fault);
    }

    [Fact]
    public void Item_list_overload_agrees_for_every_space_shape()
    {
        ItemSpec pet = Item(1, ItemA);
        pet.PetTime = 600;
        DictionaryKindResolver resolver = new DictionaryKindResolver().With(ItemA, ResolvedItemKind.Pet);

        AssertListOverloadAgrees(BagSpacePacket(8, 100, 200, 300, Item(5, ItemB), Item(6, ItemC)), null);
        AssertListOverloadAgrees(CargoSpacePacket(8, Item(5, ItemB)), null);
        AssertListOverloadAgrees(AvatarSpacePacket(AvatarItem(5, ItemB)), null);
        AssertListOverloadAgrees(AccountCargoSpacePacket(1, 2, Item(5, ItemB)), null);
        AssertListOverloadAgrees(PetSpacePacket(pet), resolver);
        // 没有回调的宠物栏包:整包读不通,每个前缀都不通过(含整包本身)
        AssertListOverloadAgrees(PetSpacePacket(pet), null);
        AssertListOverloadAgrees(new byte[] { 9, 0, 0 }, null);
    }

    [Fact]
    public void Item_update_overload_agrees_for_every_space_shape()
    {
        ItemSpec pet = Item(1, ItemA);
        pet.PetTime = 600;
        DictionaryKindResolver resolver = new DictionaryKindResolver().With(ItemA, ResolvedItemKind.Pet);

        AssertUpdateOverloadAgrees(UpdatePacket(0, Pseudo(0, 100), Item(5, ItemB)), null);
        AssertUpdateOverloadAgrees(UpdatePacket(1, AvatarItem(5, ItemB)), null);
        AssertUpdateOverloadAgrees(UpdatePacket(3, Item(2, DeleteMarker)), null);
        AssertUpdateOverloadAgrees(UpdatePacket(3, Item(2, ItemA)), resolver);
        AssertUpdateOverloadAgrees(UpdatePacket(7, pet), resolver);
        AssertUpdateOverloadAgrees(UpdatePacket(3, Item(2, ItemA)), null);
        AssertUpdateOverloadAgrees(new byte[] { 4, 0, 0 }, null);
    }

    [Fact]
    public void Equip_list_reader_detailed_overload_reports_the_entry_fault_and_stays_silent_otherwise()
    {
        // 记录:槽 12、随机选项个数 4(故障)
        byte[] bad = new NoticePayloadBuilder().U8(1).U8(12).U32(ItemA).U32(0).U8(0).U16(0).U32(0).U32(0).U8(0).U16(0).U8(0).U8(4).Raw(0, 0).ToArray();
        byte[] good = new NoticePayloadBuilder().AppendDetailList(Item(12, ItemA)).ToArray();
        byte[] outOfRange = new NoticePayloadBuilder().AppendDetailList(Item(30, ItemA)).ToArray();
        byte[] lying = new NoticePayloadBuilder().U8(3).Raw(new byte[10]).ToArray();

        Assert.False(EquipListReader.TryReadDetailed(new PacketReader(bad), null, 10, 21, out _, out ItemEntryFault badFault));
        Assert.Equal(ItemEntryFault.InvalidRandomOption, badFault);

        Assert.True(EquipListReader.TryReadDetailed(new PacketReader(good), null, 10, 21, out ItemEntry[] entries, out ItemEntryFault goodFault));
        Assert.Single(entries);
        Assert.Equal(ItemEntryFault.None, goodFault);

        // 槽号越界:条目本身读通,不是条目故障
        Assert.False(EquipListReader.TryReadDetailed(new PacketReader(outOfRange), null, 10, 21, out _, out ItemEntryFault rangeFault));
        Assert.Equal(ItemEntryFault.None, rangeFault);

        // 个数对不上:没有条目被读,也不是条目故障
        Assert.False(EquipListReader.TryReadDetailed(new PacketReader(lying), null, 10, 21, out _, out ItemEntryFault lyingFault));
        Assert.Equal(ItemEntryFault.None, lyingFault);

        // 没有读取器
        Assert.False(EquipListReader.TryReadDetailed(null, null, 10, 21, out _, out ItemEntryFault nullFault));
        Assert.Equal(ItemEntryFault.None, nullFault);
    }

    [Fact]
    public void Equip_list_reader_detailed_legacy_signature_still_agrees()
    {
        byte[] good = new NoticePayloadBuilder().AppendDetailList(Item(12, ItemA)).ToArray();
        byte[] bad = new NoticePayloadBuilder().U8(1).Raw(new byte[10]).ToArray();

        Assert.True(EquipListReader.TryReadDetailed(new PacketReader(good), null, 10, 21, out ItemEntry[] a));
        Assert.True(EquipListReader.TryReadDetailed(new PacketReader(good), null, 10, 21, out ItemEntry[] b, out _));
        Assert.Equal(a.Length, b.Length);
        Assert.False(EquipListReader.TryReadDetailed(new PacketReader(bad), null, 10, 21, out ItemEntry[] c));
        Assert.Null(c);
    }

    // ======== 不可达的失败点(变异自检里判"等价"的证据) ========

    // 冷却/效果恢复表(0/172、174):循环前的守卫 count * 8 > 剩余 已保证循环里的读取不会失败,
    // 所以读不通时偏移只可能是 1(个数字节之后),不会落在循环里;循环里那一处记录偏移的代码没有输入能走到。
    [Fact]
    public void Continuous_item_table_can_only_fail_at_the_count_guard_never_inside_the_loop()
    {
        for (int count = 0; count <= 40; count++)
        {
            for (int length = 1; length <= count * 8 + 12; length++)
            {
                byte[] payload = new byte[length];
                payload[0] = (byte)count;

                bool ok = ContinuousItemListParser.TryParse(payload, out _, out ItemReadFailure failure);

                Assert.Equal(length - 1 >= count * 8, ok);
                if (!ok)
                {
                    Assert.Equal(1, failure.Offset);
                    Assert.Null(failure.Fault);
                }
            }
        }
    }

    // 快捷键选项(0/452):头部守卫 94 * 2 > 剩余 已保证循环里的读取不会失败,读不通时偏移只可能是 5(类型字节加长度前缀之后)。
    [Fact]
    public void Hotkey_option_can_only_fail_at_the_header_guard_never_inside_the_loop()
    {
        for (int bodyLength = 0; bodyLength <= 94 * 2 + 8; bodyLength++)
        {
            byte[] payload = new NoticePayloadBuilder().U8(3).U32(0xBC).Raw(new byte[bodyLength]).ToArray();

            bool ok = HotkeyOptionParser.TryParse(payload, out _, out ItemReadFailure failure);

            Assert.Equal(bodyLength >= 94 * 2, ok);
            if (!ok)
            {
                Assert.Equal(5, failure.Offset);
                Assert.Null(failure.Fault);
            }
        }
    }
}
