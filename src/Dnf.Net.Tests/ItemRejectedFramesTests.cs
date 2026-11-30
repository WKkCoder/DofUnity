using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 进城物品帧归因(<see cref="ItemSyncSnapshot.RejectedFrames"/>):每一帧被整包拒绝的物品类帧,在快照里留一条只含结构信息的记录
/// (类别、包号、解码后载荷长度、拒绝原因,以及拿得到时的空间号、条目故障类型与读取失败偏移)。
/// 每个认得的包号(类 0 的 2 / 13 / 14 / 53 / 105 / 172 / 174 / 251 / 339 / 438 / 452 与类 1 的 587)至少一个用例,
/// 载荷都是手工拼的合成字节(物品号 900001 起,不含任何真实数据),长度与偏移都是照字段布局手算出来的字面量;
/// 为了让偏移可手算,多数用例的载荷是"正文恰好到这里"的原始字节(不加包尾与补零),另有一个用例专门钉住直连帧里载荷长度含包尾与补零。
/// </summary>
public class ItemRejectedFramesTests
{
    // 包号写成字面量,不引用产品常量:产品常量被改动时,测试要能发现。
    private const int SpaceId = 13;
    private const int UpdateId = 14;
    private const int CeraId = 53;
    private const int PetTableId = 105;
    private const int CoolTimeId = 172;
    private const int EffectId = 174;
    private const int LockId = 251;
    private const int ExpandId = 339;
    private const int MaxLevelId = 438;
    private const int HotkeyId = 452;
    private const int CoinId = 587;

    private static DecodedFrame Frame(byte cls, int id, byte[] payload)
    {
        return FrameOf(cls, id, payload);
    }

    private static DecodedFrame Noti(int id, byte[] payload)
    {
        return FrameOf(ClassNoti, id, payload);
    }

    private static ItemSyncSnapshot Parse(params DecodedFrame[] frames)
    {
        return ItemSyncParser.Parse(frames);
    }

    private static ItemRejectedFrame OnlyReject(ItemSyncSnapshot snapshot)
    {
        Assert.Equal(1, snapshot.FramesMalformed);
        Assert.Equal(1, snapshot.RejectedFrameCount);
        Assert.Equal(0, snapshot.RejectedFramesOmitted);
        return Assert.Single(snapshot.RejectedFrames);
    }

    private static void AssertRejected(
        ItemRejectedFrame actual,
        PacketClass packetClass,
        int packetId,
        int length,
        ItemFrameRejectReason reason,
        int? space = null,
        ItemEntryFault? fault = null,
        int? offset = null)
    {
        Assert.Equal(packetClass, actual.PacketClass);
        Assert.Equal(packetId, actual.PacketId);
        Assert.Equal(length, actual.PayloadLength);
        Assert.Equal(reason, actual.Reason);
        Assert.Equal(space, actual.SpaceId);
        Assert.Equal(fault, actual.Fault);
        Assert.Equal(offset, actual.FailureOffset);
    }

    // 背包形条目主干(21 字节):u16 槽号 + u32 物品号 + u32 Data + u8 + u16 耐久 + u8 封装 + u32 附魔 + u8 增幅类型 + u16 增幅值。
    private static NoticePayloadBuilder BagTrunk(NoticePayloadBuilder b, int slot, long itemId = ItemA)
    {
        return b.U16(slot).U32(itemId).U32(0).U8(0).U16(0).U8(0).U32(0).U8(0).U16(0);
    }

    // 装备详细记录主干(23 字节):u8 槽号 + u32 物品号 + u32 Data + u8 + u16 耐久 + u32 清除装扮 + u32 附魔 + u8 增幅类型 + u16 增幅值。
    private static NoticePayloadBuilder DetailTrunk(NoticePayloadBuilder b, int slot, long itemId = ItemA)
    {
        return b.U8(slot).U32(itemId).U32(0).U8(0).U16(0).U32(0).U32(0).U8(0).U16(0);
    }

    // ======== 0/13 物品空间包 ========

    [Fact]
    public void Space_packet_cut_inside_an_entry_is_recorded_as_malformed_with_space_fault_and_offset()
    {
        // 背包头 5 字节(u8 空间 0 + u16 容量 8 + u16 个数 1)+ 主干 21 + C3 个数 5 却只剩 3 字节:读完 C3 个数时游标在 5 + 21 + 1 = 27
        byte[] body = BagTrunk(new NoticePayloadBuilder().U8(0).U16(8).U16(1), 5).U8(5).Raw(0, 0, 0).ToArray();
        Assert.Equal(30, body.Length);

        ItemSyncSnapshot s = Parse(Noti(SpaceId, body));

        Assert.Equal(0, s.FramesKindUnresolved);
        AssertRejected(OnlyReject(s), PacketClass.Noti, 13, 30, ItemFrameRejectReason.Malformed, space: 0, fault: ItemEntryFault.Truncated, offset: 27);
    }

    [Fact]
    public void Space_packet_with_a_count_that_lies_has_no_fault_only_the_offset()
    {
        // u8 0 + u16 容量 8 + u16 个数 500,后面一个字节也没有:个数 × 25 超过剩余字节,游标停在读完个数之后(5)
        byte[] body = new NoticePayloadBuilder().U8(0).U16(8).U16(500).ToArray();

        AssertRejected(OnlyReject(Parse(Noti(SpaceId, body))), PacketClass.Noti, 13, 5, ItemFrameRejectReason.Malformed, space: 0, offset: 5);
    }

    [Fact]
    public void Space_packet_with_an_unsupported_space_is_malformed_and_carries_the_space_byte()
    {
        // 空间号 9 不在支持集合里(UnsupportedSpace 并入 Malformed):游标停在读完空间字节之后(1)
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[] { 9, 0, 0 }))), PacketClass.Noti, 13, 3, ItemFrameRejectReason.Malformed, space: 9, offset: 1);
    }

    [Fact]
    public void Space_packet_cut_before_the_count_is_recorded_at_the_end_of_what_was_read()
    {
        // 背包:u8 0 + u16 容量,个数读不出来
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[] { 0, 8, 0 }))), PacketClass.Noti, 13, 3, ItemFrameRejectReason.Malformed, space: 0, offset: 3);
    }

    [Fact]
    public void Space_packet_with_a_cut_account_cargo_header_is_recorded_with_the_account_space()
    {
        // 账号仓库:u8 0xC + u16,随后的 u32 读不出来
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[] { 0x0C, 1, 0 }))), PacketClass.Noti, 13, 3, ItemFrameRejectReason.Malformed, space: 12, offset: 3);
    }

    [Fact]
    public void Space_packet_with_a_currency_slot_whose_item_id_differs_is_malformed_without_a_fault()
    {
        // 背包槽 1 是货币槽,物品号必须等于槽号;这里是 77:条目本身读通了(没有条目故障),整包因货币槽对不上被拒,游标在条目之后(5 + 25 = 30)
        byte[] body = new NoticePayloadBuilder().U8(0).U16(8).U16(1).AppendBagEntry(new ItemSpec { Slot = 1, ItemId = 77 }).ToArray();

        AssertRejected(OnlyReject(Parse(Noti(SpaceId, body))), PacketClass.Noti, 13, 30, ItemFrameRejectReason.Malformed, space: 0, offset: 30);
    }

    [Fact]
    public void Avatar_bag_entry_with_a_wrong_socket_block_length_is_an_invalid_block_length_fault()
    {
        // 装扮背包:u8 1 + u16 个数 1(头 3 字节)+ 主干 21 + 镶嵌块长度 29(必须 30)+ 补零到最短条目长度 67:
        // 个数 × 67 = 67 恰好等于剩余字节(过防谎报),读完镶嵌块长度字段时游标在 3 + 21 + 4 = 28
        byte[] body = BagTrunk(new NoticePayloadBuilder().U8(1).U16(1), 3).U32(29).Raw(new byte[42]).ToArray();
        Assert.Equal(70, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(SpaceId, body))), PacketClass.Noti, 13, 70, ItemFrameRejectReason.Malformed, space: 1, fault: ItemEntryFault.InvalidBlockLength, offset: 28);
    }

    [Fact]
    public void Pet_bag_packet_without_a_resolver_is_recorded_as_kind_unresolved_not_malformed()
    {
        // 宠物栏:u8 7 + u16 个数 1 + 一条 25 字节条目;没有物品类型回调,读完主干(3 + 21 = 24)就整包拒绝
        byte[] body = PetSpacePacket(Item(1));
        Assert.Equal(28, body.Length);

        ItemSyncSnapshot s = Parse(Noti(SpaceId, body));

        Assert.Equal(1, s.FramesKindUnresolved);
        AssertRejected(
            OnlyReject(s), PacketClass.Noti, 13, 28, ItemFrameRejectReason.KindUnresolved,
            space: 7, fault: ItemEntryFault.KindUnresolved, offset: 24);
    }

    [Fact]
    public void A_resolver_that_does_not_know_the_item_still_gives_kind_unresolved()
    {
        ItemSyncSnapshot s = ItemSyncParser.Parse(new[] { Noti(SpaceId, PetSpacePacket(Item(1))) }, new DictionaryKindResolver());

        Assert.Equal(1, s.FramesKindUnresolved);
        AssertRejected(
            OnlyReject(s), PacketClass.Noti, 13, 28, ItemFrameRejectReason.KindUnresolved,
            space: 7, fault: ItemEntryFault.KindUnresolved, offset: 24);
    }

    [Fact]
    public void A_resolver_that_answers_keeps_the_same_pet_bag_packet_out_of_the_rejected_list()
    {
        // 回调回答"宠物"后条目多一个 u32(宠物剩余时长):整包读通,不是被拒帧
        DictionaryKindResolver resolver = new DictionaryKindResolver().With(ItemA, ResolvedItemKind.Pet);
        ItemSpec pet = Item(1);
        pet.PetTime = 600;

        ItemSyncSnapshot s = ItemSyncParser.Parse(new[] { Noti(SpaceId, PetSpacePacket(pet)) }, resolver);

        Assert.Equal(1, s.FramesParsed);
        Assert.Equal(0, s.FramesMalformed);
        Assert.Equal(0, s.FramesKindUnresolved);
        Assert.Empty(s.RejectedFrames);
        Assert.Equal(0, s.RejectedFrameCount);
    }

    [Fact]
    public void An_empty_pet_bag_packet_needs_no_resolver_and_is_not_rejected()
    {
        ItemSyncSnapshot s = Parse(Noti(SpaceId, PetSpacePacket()));

        Assert.Equal(1, s.FramesParsed);
        Assert.Empty(s.RejectedFrames);
    }

    [Fact]
    public void Space_packet_with_an_empty_payload_has_no_space_and_offset_zero()
    {
        // 空载荷:空间字节读不出来,没有空间号;游标在 0
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[0]))), PacketClass.Noti, 13, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    // ======== 0/14 物品增量包 ========

    [Fact]
    public void Update_packet_on_body_equip_without_a_resolver_is_kind_unresolved()
    {
        // 身上装备(空间 3):u8 3 + u16 个数 1 + 一条非删除条目;读完主干(3 + 21 = 24)没有类型回调,整包拒绝
        byte[] body = UpdatePacket(3, Item(2));
        Assert.Equal(28, body.Length);

        ItemSyncSnapshot s = Parse(Noti(UpdateId, body));

        Assert.Equal(1, s.FramesKindUnresolved);
        AssertRejected(
            OnlyReject(s), PacketClass.Noti, 14, 28, ItemFrameRejectReason.KindUnresolved,
            space: 3, fault: ItemEntryFault.KindUnresolved, offset: 24);
    }

    [Fact]
    public void Update_packet_with_a_delete_entry_then_a_real_entry_fails_at_the_second_entry()
    {
        // 第一条是删除标记(25 字节,不需要回调),第二条才缺回调:游标 = 3 + 25 + 21 = 49
        byte[] body = UpdatePacket(3, Item(2, DeleteMarker), Item(4));
        Assert.Equal(53, body.Length);

        AssertRejected(
            OnlyReject(Parse(Noti(UpdateId, body))), PacketClass.Noti, 14, 53, ItemFrameRejectReason.KindUnresolved,
            space: 3, fault: ItemEntryFault.KindUnresolved, offset: 49);
    }

    [Fact]
    public void Update_packet_with_only_delete_markers_on_body_equip_is_not_rejected()
    {
        ItemSyncSnapshot s = Parse(Noti(UpdateId, UpdatePacket(3, Item(2, DeleteMarker))));

        Assert.Equal(1, s.FramesParsed);
        Assert.Empty(s.RejectedFrames);
    }

    [Fact]
    public void Update_packet_on_the_pet_bag_without_a_resolver_is_kind_unresolved()
    {
        AssertRejected(
            OnlyReject(Parse(Noti(UpdateId, UpdatePacket(7, Item(1))))), PacketClass.Noti, 14, 28, ItemFrameRejectReason.KindUnresolved,
            space: 7, fault: ItemEntryFault.KindUnresolved, offset: 24);
    }

    [Fact]
    public void Update_packet_with_too_many_random_options_is_an_invalid_random_option_fault()
    {
        // 背包 u8 0 + u16 个数 1(头 3)+ 主干 21 + C3 个数 0 + 随机选项个数 4(只能是 0 到 3)+ 补 2 字节过防谎报(25):
        // 读完随机选项个数时游标在 3 + 21 + 1 + 1 = 26
        byte[] body = BagTrunk(new NoticePayloadBuilder().U8(0).U16(1), 6).U8(0).U8(4).Raw(0, 0).ToArray();
        Assert.Equal(28, body.Length);

        AssertRejected(
            OnlyReject(Parse(Noti(UpdateId, body))), PacketClass.Noti, 14, 28, ItemFrameRejectReason.Malformed,
            space: 0, fault: ItemEntryFault.InvalidRandomOption, offset: 26);
    }

    [Fact]
    public void Update_packet_whose_count_exceeds_the_remaining_bytes_has_no_fault()
    {
        // u8 0 + u16 个数 1 + 只有 10 字节(不到一条 25 字节):游标停在读完个数之后(3)
        byte[] body = new NoticePayloadBuilder().U8(0).U16(1).Raw(new byte[10]).ToArray();

        AssertRejected(OnlyReject(Parse(Noti(UpdateId, body))), PacketClass.Noti, 14, 13, ItemFrameRejectReason.Malformed, space: 0, offset: 3);
    }

    [Fact]
    public void Update_packet_with_a_currency_slot_whose_item_id_differs_is_malformed_without_a_fault()
    {
        // 背包槽 2 是货币槽,物品号 99 ≠ 2:条目读通,整包被拒,游标在条目之后(3 + 25 = 28)
        byte[] body = new NoticePayloadBuilder().U8(0).U16(1).AppendBagEntry(new ItemSpec { Slot = 2, ItemId = 99 }).ToArray();

        AssertRejected(OnlyReject(Parse(Noti(UpdateId, body))), PacketClass.Noti, 14, 28, ItemFrameRejectReason.Malformed, space: 0, offset: 28);
    }

    [Fact]
    public void Update_packet_with_an_unsupported_space_carries_the_space_byte()
    {
        AssertRejected(OnlyReject(Parse(Noti(UpdateId, new byte[] { 4, 0, 0 }))), PacketClass.Noti, 14, 3, ItemFrameRejectReason.Malformed, space: 4, offset: 1);
    }

    [Fact]
    public void Update_packet_with_an_empty_payload_has_no_space_and_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(UpdateId, new byte[0]))), PacketClass.Noti, 14, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Update_packet_cut_inside_the_count_is_recorded_after_the_space_byte()
    {
        // u8 0 + 只有 1 个字节的个数:u16 读不出来,游标在 1
        AssertRejected(OnlyReject(Parse(Noti(UpdateId, new byte[] { 0, 1 }))), PacketClass.Noti, 14, 2, ItemFrameRejectReason.Malformed, space: 0, offset: 1);
    }

    [Fact]
    public void Space_packet_cut_inside_the_capacity_is_recorded_after_the_space_byte()
    {
        // 背包:u8 0 + 只有 1 个字节的容量:u16 读不出来,游标在 1
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[] { 0, 8 }))), PacketClass.Noti, 13, 2, ItemFrameRejectReason.Malformed, space: 0, offset: 1);
    }

    [Fact]
    public void Space_packet_with_only_the_space_byte_still_carries_the_space()
    {
        // 载荷恰好 1 个字节是"空间号读得出来"的最短载荷:宠物栏的个数读不出来,游标在 1,空间号 7 照样记下
        AssertRejected(OnlyReject(Parse(Noti(SpaceId, new byte[] { 7 }))), PacketClass.Noti, 13, 1, ItemFrameRejectReason.Malformed, space: 7, offset: 1);
    }

    [Fact]
    public void Update_packet_with_only_the_space_byte_still_carries_the_space()
    {
        AssertRejected(OnlyReject(Parse(Noti(UpdateId, new byte[] { 3 }))), PacketClass.Noti, 14, 1, ItemFrameRejectReason.Malformed, space: 3, offset: 1);
    }

    [Fact]
    public void Direct_frame_payload_length_includes_the_tail_and_padding_the_parser_saw()
    {
        // 直连帧:正文 3 字节 + 4 字节包尾,按包号 13 的块长 16(13 % 14 = 13,块长表第 13 项为 16)补零:(3 + 4) 向上取整到 16 = 16
        byte[] payload = DirectFramePayload(new byte[] { 9, 0, 0 }, 13);
        Assert.Equal(16, payload.Length);

        ItemSyncSnapshot s = Parse(Noti(SpaceId, payload));

        AssertRejected(OnlyReject(s), PacketClass.Noti, 13, 16, ItemFrameRejectReason.Malformed, space: 9, offset: 1);
    }

    // ======== 小包:点券、宠物属性表、冷却/效果恢复表、物品锁、装备等级上限、快捷键选项、装扮币 ========

    [Fact]
    public void Cera_notice_cut_after_the_flag_is_recorded_with_the_offset_and_no_space()
    {
        // 点券 0/53:u8 标志 + 三个 u32;只有标志和 2 字节,第一个 u32 读不出来,游标在 1
        AssertRejected(OnlyReject(Parse(Noti(CeraId, new byte[] { 1, 2, 3 }))), PacketClass.Noti, 53, 3, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Pet_attribute_table_with_a_cut_name_is_recorded_with_the_offset_before_the_name()
    {
        // 宠物属性表 0/105:u8 个数 1 + u32 uid + u8 饱腹 + u8 成长标志 1(没有额外两字节)+ u32 经验 + u8 等级 + u32 名字长度 2 + 只给 1 字节名字:
        // 个数 × 16 = 16 恰好等于剩余字节(过防谎报);名字长度 2 大于剩余 1,游标停在读完名字长度之后(1 + 4 + 1 + 1 + 4 + 1 + 4 = 16)
        byte[] body = new NoticePayloadBuilder().U8(1).U32(9001).U8(80).U8(1).U32(500).U8(7).U32(2).Raw(0x41).ToArray();
        Assert.Equal(17, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(PetTableId, body))), PacketClass.Noti, 105, 17, ItemFrameRejectReason.Malformed, offset: 16);
    }

    [Fact]
    public void Pet_attribute_table_with_the_growth_flag_zero_reads_the_two_extra_bytes_before_failing()
    {
        // 个数 1 + u32 uid + u8 饱腹 + u8 成长标志 0(经验之后多两个 u8)+ u32 经验 + 6 个字节(过防谎报:个数 × 16 = 16 ≤ 剩余 16):
        // 读完经验游标在 1 + 4 + 1 + 1 + 4 = 11,两个额外 u8 读到 11、12(游标 13),等级读到 13(游标 14),名字长度 u32 只剩 3 字节读不出来:游标停在 14
        // (成长标志非 0 时没有这两个额外字节,同样长度的载荷反而读得通:名字长度和免费标志读到补零)
        byte[] body = new NoticePayloadBuilder().U8(1).U32(9001).U8(80).U8(0).U32(500).Raw(new byte[6]).ToArray();
        Assert.Equal(17, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(PetTableId, body))), PacketClass.Noti, 105, 17, ItemFrameRejectReason.Malformed, offset: 14);
    }

    [Theory]
    [InlineData(CoolTimeId)]
    [InlineData(EffectId)]
    public void Continuous_item_tables_with_a_lying_count_are_recorded_under_their_own_packet_id(int packetId)
    {
        // u8 个数 1 却只有 4 字节(要 8):游标停在读完个数之后(1)
        AssertRejected(OnlyReject(Parse(Noti(packetId, new byte[] { 1, 0, 0, 0, 0 }))), PacketClass.Noti, packetId, 5, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Continuous_item_table_with_fewer_pairs_than_counted_is_recorded_after_the_count_while_the_exact_table_is_not()
    {
        // 个数 2 要 16 字节,只给 12:过不了防谎报,游标停在读完个数之后(1);个数 1 + 恰好 8 字节的对照读通,不留记录
        Assert.Empty(Parse(Noti(CoolTimeId, new byte[] { 1, 0x11, 0, 0, 0, 0x22, 0, 0, 0 })).RejectedFrames);
        AssertRejected(
            OnlyReject(Parse(Noti(CoolTimeId, new byte[] { 2, 0x11, 0, 0, 0, 0x22, 0, 0, 0, 0x33, 0, 0, 0 }))),
            PacketClass.Noti, 172, 13, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Item_lock_table_cut_in_the_extra_word_is_recorded_after_the_lock_type()
    {
        // 物品锁 0/251:u16 个数 1(要 ≥ 4 字节,恰好给了 4)+ u8 空间 0 + u16 槽 + u8 锁类型 2(带额外 u32,但已经没有字节了):游标在 2 + 1 + 2 + 1 = 6
        byte[] body = new NoticePayloadBuilder().U16(1).U8(0).U16(234).U8(2).ToArray();
        Assert.Equal(6, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(LockId, body))), PacketClass.Noti, 251, 6, ItemFrameRejectReason.Malformed, offset: 6);
    }

    [Fact]
    public void Item_lock_table_with_a_lying_count_is_recorded_after_the_count()
    {
        AssertRejected(OnlyReject(Parse(Noti(LockId, new byte[] { 0xF4, 0x01 }))), PacketClass.Noti, 251, 2, ItemFrameRejectReason.Malformed, offset: 2);
    }

    [Fact]
    public void Item_lock_table_cut_in_the_count_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(LockId, new byte[] { 1 }))), PacketClass.Noti, 251, 1, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Item_lock_table_whose_first_entry_eats_the_second_entrys_bytes_fails_at_the_end_of_the_first()
    {
        // 个数 2(要 ≥ 8 字节,恰好给了 8):第一条 u8 空间 + u16 槽 + u8 锁类型 2 + u32 额外 = 8 字节,第二条一个字节也没有了:游标在 2 + 8 = 10
        byte[] body = new NoticePayloadBuilder().U16(2).U8(0).U16(5).U8(2).U32(0x11111111).ToArray();
        Assert.Equal(10, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(LockId, body))), PacketClass.Noti, 251, 10, ItemFrameRejectReason.Malformed, offset: 10);
    }

    [Fact]
    public void Pet_attribute_table_with_a_lying_count_is_recorded_after_the_count()
    {
        // u8 个数 5 要 80 字节,一个字节也没有:游标在 1
        AssertRejected(OnlyReject(Parse(Noti(PetTableId, new byte[] { 5 }))), PacketClass.Noti, 105, 1, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Pet_attribute_table_with_an_empty_payload_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(PetTableId, new byte[0]))), PacketClass.Noti, 105, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Continuous_item_table_with_an_empty_payload_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(EffectId, new byte[0]))), PacketClass.Noti, 174, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Max_equip_level_notice_with_one_byte_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(MaxLevelId, new byte[] { 0x34 }))), PacketClass.Noti, 438, 1, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Hotkey_option_cut_before_the_length_is_recorded_after_the_type_byte()
    {
        AssertRejected(OnlyReject(Parse(Noti(HotkeyId, new byte[] { 3, 0xBC }))), PacketClass.Noti, 452, 2, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Hotkey_option_with_a_wrong_block_length_is_recorded_after_the_length_field()
    {
        // u8 类型 + u32 块长度 0xBB(必须 0xBC)+ 188 字节:游标停在读完块长度之后(5)
        byte[] body = new NoticePayloadBuilder().U8(3).U32(0xBB).Raw(new byte[188]).ToArray();
        Assert.Equal(193, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(HotkeyId, body))), PacketClass.Noti, 452, 193, ItemFrameRejectReason.Malformed, offset: 5);
    }

    [Fact]
    public void Hotkey_option_with_too_few_binding_bytes_is_recorded_after_the_length_field()
    {
        byte[] body = new NoticePayloadBuilder().U8(3).U32(0xBC).Raw(new byte[10]).ToArray();

        AssertRejected(OnlyReject(Parse(Noti(HotkeyId, body))), PacketClass.Noti, 452, 15, ItemFrameRejectReason.Malformed, offset: 5);
    }

    [Fact]
    public void Avatar_coin_reply_cut_after_the_flag_is_a_class_one_record()
    {
        // 类 1 的 587:u8 标志 1 + u32 装扮币,只给 1 字节:游标在 1
        AssertRejected(OnlyReject(Parse(Frame(ClassCmd, CoinId, new byte[] { 1, 0x78 }))), PacketClass.Cmd, 587, 2, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Avatar_coin_failure_reply_without_the_error_code_is_recorded_after_the_flag()
    {
        AssertRejected(OnlyReject(Parse(Frame(ClassCmd, CoinId, new byte[] { 0 }))), PacketClass.Cmd, 587, 1, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void Avatar_coin_reply_with_an_empty_payload_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Frame(ClassCmd, CoinId, new byte[0]))), PacketClass.Cmd, 587, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    // ======== 0/339 备用装备组 ========

    [Fact]
    public void Expand_equip_group_whose_count_exceeds_the_remaining_bytes_has_no_fault()
    {
        // u16 uid + 第一组 u8 组号 10 + u8 个数 1 + 只有 10 字节(要 ≥ 27):游标在 2 + 1 + 1 = 4
        byte[] body = new NoticePayloadBuilder().U16(0x0101).U8(10).U8(1).Raw(new byte[10]).ToArray();
        Assert.Equal(14, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(ExpandId, body))), PacketClass.Noti, 339, 14, ItemFrameRejectReason.Malformed, offset: 4);
    }

    [Fact]
    public void Expand_equip_group_with_too_many_random_options_is_an_invalid_random_option_fault()
    {
        // u16 uid + u8 组号 10 + u8 个数 1(游标 4)+ 详细记录主干 23 + C3 个数 0 + 随机选项个数 4 + 补 2 字节过防谎报(27):游标在 4 + 23 + 1 + 1 = 29
        byte[] body = DetailTrunk(new NoticePayloadBuilder().U16(1).U8(10).U8(1), 12).U8(0).U8(4).Raw(0, 0).ToArray();
        Assert.Equal(31, body.Length);

        AssertRejected(
            OnlyReject(Parse(Noti(ExpandId, body))), PacketClass.Noti, 339, 31, ItemFrameRejectReason.Malformed,
            fault: ItemEntryFault.InvalidRandomOption, offset: 29);
    }

    [Fact]
    public void Expand_equip_group_with_a_slot_outside_the_group_range_has_no_fault()
    {
        // 备用装备组只收槽 10 到 21:槽 30 的条目本身读通(没有条目故障),整包因槽号越界被拒,游标在这条之后(4 + 27 = 31)
        byte[] body = new NoticePayloadBuilder().U16(1).U8(10).U8(1).Raw(DetailEntryBytes(Item(30))).ToArray();
        Assert.Equal(31, body.Length);

        AssertRejected(OnlyReject(Parse(Noti(ExpandId, body))), PacketClass.Noti, 339, 31, ItemFrameRejectReason.Malformed, offset: 31);
    }

    [Fact]
    public void Expand_equip_notice_cut_before_the_first_group_is_recorded_after_the_uid()
    {
        AssertRejected(OnlyReject(Parse(Noti(ExpandId, new byte[] { 1, 0 }))), PacketClass.Noti, 339, 2, ItemFrameRejectReason.Malformed, offset: 2);
    }

    [Fact]
    public void Expand_equip_notice_cut_inside_the_uid_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(Noti(ExpandId, new byte[] { 1 }))), PacketClass.Noti, 339, 1, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Expand_equip_notice_with_a_good_first_group_and_nothing_after_it_fails_at_the_second_group()
    {
        // u16 uid + 第一组 u8 组号 + u8 个数 0(游标 4)+ 第二组的组号读不出来:游标在 4
        AssertRejected(OnlyReject(Parse(Noti(ExpandId, new byte[] { 1, 0, 10, 0 }))), PacketClass.Noti, 339, 4, ItemFrameRejectReason.Malformed, offset: 4);
    }

    // ======== 0/2 用户信息视图 ========

    [Fact]
    public void Public_view_cut_after_the_count_is_recorded_at_the_end_of_what_was_read()
    {
        // 模式 0 + u16 个数 1,uid 读不出来:游标在 3
        byte[] plaintext = new NoticePayloadBuilder().U8(0).U16(1).ToArray();

        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 3, ItemFrameRejectReason.Malformed, offset: 3);
    }

    [Fact]
    public void View_with_a_count_other_than_one_is_recorded_after_the_count()
    {
        byte[] plaintext = new NoticePayloadBuilder().U8(1).U16(2).ToArray();

        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 3, ItemFrameRejectReason.Malformed, offset: 3);
    }

    [Fact]
    public void View_cut_inside_the_count_is_recorded_after_the_mode_byte()
    {
        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(new byte[] { 1, 1 }))), PacketClass.Noti, 2, 2, ItemFrameRejectReason.Malformed, offset: 1);
    }

    [Fact]
    public void View_with_an_empty_payload_is_recorded_at_offset_zero()
    {
        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(new byte[0]))), PacketClass.Noti, 2, 0, ItemFrameRejectReason.Malformed, offset: 0);
    }

    [Fact]
    public void Self_view_cut_before_the_stat_length_is_recorded_at_the_end_of_what_was_read()
    {
        // 模式 1 + u16 个数 + u16 X + u32 Y 读不全(只给 2 字节):游标在 1 + 2 + 2 = 5
        byte[] plaintext = new NoticePayloadBuilder().U8(1).U16(1).U16(7).Raw(0x11, 0x22).ToArray();

        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 7, ItemFrameRejectReason.Malformed, offset: 5);
    }

    [Fact]
    public void Self_view_with_a_stat_length_that_lies_is_recorded_after_the_stat_length_field()
    {
        // 模式 1 + u16 个数 + u16 X + u32 Y + u32 统计块长度 1000(后面没有字节):游标在 1 + 2 + 2 + 4 + 4 = 13
        byte[] plaintext = new NoticePayloadBuilder().U8(1).U16(1).U16(7).U32(1234).U32(1000).ToArray();
        Assert.Equal(13, plaintext.Length);

        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 13, ItemFrameRejectReason.Malformed, offset: 13);
    }

    [Fact]
    public void Self_view_cut_right_after_the_stat_block_is_recorded_at_the_start_of_the_second_reader()
    {
        // 统计块 8 字节之后没有 selfByte:游标在 13 + 8 = 21(统计块之后的第二个读取器的起点)
        byte[] plaintext = new NoticePayloadBuilder().U8(1).U16(1).U16(7).U32(1234).U32(8).Raw(new byte[8]).ToArray();
        Assert.Equal(21, plaintext.Length);

        AssertRejected(OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 21, ItemFrameRejectReason.Malformed, offset: 21);
    }

    [Fact]
    public void Self_view_equipment_entry_with_too_many_random_options_carries_fault_and_offset_from_the_second_reader()
    {
        // 头 13 + 统计块 8 = 21,selfByte 到 22,装备数 1 到 23,记录主干 23 到 46,C3 个数到 47,随机选项个数 4 到 48(> 3,故障);
        // 记录补 2 字节过防谎报(27):总长 23 + 27 = 50
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(1).U16(1).U16(7).U32(1234).U32(8).Raw(new byte[8]).U8(0x55).U8(1);
        byte[] plaintext = DetailTrunk(b, 12).U8(0).U8(4).Raw(0, 0).ToArray();
        Assert.Equal(50, plaintext.Length);

        AssertRejected(
            OnlyReject(Parse(UserInfoTestData.DecodedFrameOf(plaintext))), PacketClass.Noti, 2, 50, ItemFrameRejectReason.Malformed,
            fault: ItemEntryFault.InvalidRandomOption, offset: 48);
    }

    [Fact]
    public void A_role_list_style_view_is_skipped_not_recorded_and_not_counted_as_malformed()
    {
        // 模式 2 是角色列表,归 UserInfoParser:在这里算"不认得",只计入看过的帧数
        ItemSyncSnapshot s = Parse(UserInfoTestData.DecodedFrameOf(new byte[] { 2, 0, 0 }));

        Assert.Equal(1, s.FramesSeen);
        Assert.Equal(0, s.FramesMalformed);
        Assert.Empty(s.RejectedFrames);
        Assert.Equal(0, s.RejectedFrameCount);
    }

    // ======== 没有被拒的帧不留记录 ========

    [Fact]
    public void Parsed_unknown_and_non_item_frames_leave_no_record()
    {
        ItemSyncSnapshot s = Parse(
            Noti(CeraId, DirectFramePayload(new byte[] { 1, 0x10, 0, 0, 0, 0x20, 0, 0, 0, 0x30, 0, 0, 0 }, CeraId)),
            Noti(7, new byte[] { 1, 2, 3 }),
            Frame(2, 53, new byte[] { 1 }),
            Frame(ClassCmd, SpaceId, new byte[] { 9, 0, 0 }),
            Frame(ClassCmd, 588, new byte[] { 1 }));

        Assert.Equal(5, s.FramesSeen);
        Assert.Equal(1, s.FramesParsed);
        Assert.Equal(0, s.FramesMalformed);
        Assert.Empty(s.RejectedFrames);
    }

    [Fact]
    public void A_frame_with_a_null_payload_is_recorded_with_zero_length_and_no_position()
    {
        PacketHeader header = new PacketHeader { Class = PacketClass.Noti, PacketId = 13 };
        DecodedFrame frame = new DecodedFrame(header, DecodedKind.Session, null, false, false, true);

        ItemSyncSnapshot s = Parse(frame);

        AssertRejected(OnlyReject(s), PacketClass.Noti, 13, 0, ItemFrameRejectReason.Malformed);
    }

    // ======== 顺序、混合、计数口径 ========

    [Fact]
    public void Rejected_frames_keep_arrival_order_and_mix_malformed_with_kind_unresolved()
    {
        ItemSyncSnapshot s = Parse(
            Noti(CeraId, new byte[] { 1, 2, 3 }),
            Noti(SpaceId, PetSpacePacket(Item(1))),
            Noti(CeraId, DirectFramePayload(new byte[] { 1, 0x10, 0, 0, 0, 0x20, 0, 0, 0, 0x30, 0, 0, 0 }, CeraId)),
            Noti(UpdateId, UpdatePacket(3, Item(2))),
            Noti(MaxLevelId, new byte[] { 0x34 }));

        Assert.Equal(5, s.FramesSeen);
        Assert.Equal(1, s.FramesParsed);
        Assert.Equal(4, s.FramesMalformed);
        Assert.Equal(2, s.FramesKindUnresolved);
        Assert.Equal(4, s.RejectedFrames.Count);
        Assert.Equal(new[] { 53, 13, 14, 438 }, s.RejectedFrames.Select(f => f.PacketId).ToArray());
        Assert.Equal(
            new[] { ItemFrameRejectReason.Malformed, ItemFrameRejectReason.KindUnresolved, ItemFrameRejectReason.KindUnresolved, ItemFrameRejectReason.Malformed },
            s.RejectedFrames.Select(f => f.Reason).ToArray());
    }

    [Fact]
    public void Kind_unresolved_records_match_the_kind_unresolved_counter_and_all_records_match_the_malformed_counter()
    {
        ItemSyncSnapshot s = Parse(
            Noti(SpaceId, PetSpacePacket(Item(1))),
            Noti(UpdateId, UpdatePacket(3, Item(2))),
            Noti(UpdateId, UpdatePacket(7, Item(3))),
            Noti(CeraId, new byte[] { 1 }),
            Noti(LockId, new byte[] { 0xF4, 0x01 }));

        Assert.Equal(s.FramesMalformed, s.RejectedFrames.Count + s.RejectedFramesOmitted);
        Assert.Equal(s.FramesMalformed, s.RejectedFrameCount);
        Assert.Equal(s.FramesKindUnresolved, s.RejectedFrames.Count(f => f.Reason == ItemFrameRejectReason.KindUnresolved));
        Assert.Equal(5, s.FramesMalformed);
        Assert.Equal(3, s.FramesKindUnresolved);
    }

    [Fact]
    public void Recording_rejected_frames_does_not_change_the_reduced_state_or_the_other_counters()
    {
        byte[] bag = BagSpacePacket(8, 100, 200, 300, Item(5, ItemB));
        DecodedFrame good1 = Noti(SpaceId, DirectFramePayload(bag, SpaceId));
        DecodedFrame good2 = Noti(CeraId, DirectFramePayload(new byte[] { 1, 0x10, 0, 0, 0, 0x20, 0, 0, 0, 0x30, 0, 0, 0 }, CeraId));
        DecodedFrame bad1 = Noti(UpdateId, new byte[] { 0, 1, 0, 1, 2, 3 });
        DecodedFrame bad2 = Noti(SpaceId, PetSpacePacket(Item(1)));

        ItemSyncSnapshot clean = Parse(good1, good2);
        ItemSyncSnapshot mixed = Parse(good1, bad1, good2, bad2);

        Assert.Equal(clean.FramesParsed, mixed.FramesParsed);
        Assert.Equal(clean.Bag.Count, mixed.Bag.Count);
        Assert.Equal(clean.Bag.Entries.Select(e => e.ItemId).ToArray(), mixed.Bag.Entries.Select(e => e.ItemId).ToArray());
        Assert.Equal(clean.Currency.Gold, mixed.Currency.Gold);
        Assert.Equal(clean.Cera.Cera, mixed.Cera.Cera);
        Assert.Null(mixed.PetBag);
        Assert.Equal(2, mixed.FramesMalformed);
        Assert.Equal(1, mixed.FramesKindUnresolved);
        Assert.Equal(0, clean.RejectedFrameCount);
    }

    // ======== 上限 ========

    // 点券包 0/53 要 13 字节;长度 0 到 12 的载荷都读不通,游标依次是:0、1×4、5×4、9×4
    private static readonly int[] CeraCutOffsets = { 0, 1, 1, 1, 1, 5, 5, 5, 5, 9, 9, 9, 9 };

    private static byte[] CutCeraPayload(int length)
    {
        byte[] payload = new byte[length];
        for (int i = 0; i < length; i++)
        {
            payload[i] = (byte)(0x10 + i);
        }
        return payload;
    }

    [Fact]
    public void Exactly_the_cap_is_kept_in_order_and_nothing_is_omitted()
    {
        DecodedFrame[] frames = new DecodedFrame[64];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = Noti(CeraId, CutCeraPayload(i % 13));
        }

        ItemSyncSnapshot s = ItemSyncParser.Parse(frames);

        Assert.Equal(64, ItemSyncSnapshot.MaxRejectedFrames);
        Assert.Equal(64, s.FramesMalformed);
        Assert.Equal(64, s.RejectedFrames.Count);
        Assert.Equal(0, s.RejectedFramesOmitted);
        Assert.Equal(64, s.RejectedFrameCount);
    }

    [Fact]
    public void Beyond_the_cap_the_first_records_are_kept_in_arrival_order_and_the_rest_are_only_counted()
    {
        DecodedFrame[] frames = new DecodedFrame[70];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = Noti(CeraId, CutCeraPayload(i % 13));
        }

        ItemSyncSnapshot s = ItemSyncParser.Parse(frames);

        Assert.Equal(70, s.FramesSeen);
        Assert.Equal(70, s.FramesMalformed);
        Assert.Equal(64, s.RejectedFrames.Count);
        Assert.Equal(6, s.RejectedFramesOmitted);
        Assert.Equal(70, s.RejectedFrameCount);
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(i % 13, s.RejectedFrames[i].PayloadLength);
            Assert.Equal(CeraCutOffsets[i % 13], s.RejectedFrames[i].FailureOffset);
        }
    }

    [Fact]
    public void The_cap_counts_records_not_frames_so_valid_frames_in_between_do_not_use_it_up()
    {
        List<DecodedFrame> frames = new List<DecodedFrame>();
        for (int i = 0; i < 66; i++)
        {
            frames.Add(Noti(CeraId, DirectFramePayload(new byte[] { 1, 0x10, 0, 0, 0, 0x20, 0, 0, 0, 0x30, 0, 0, 0 }, CeraId)));
            frames.Add(Noti(CeraId, CutCeraPayload(1)));
        }

        ItemSyncSnapshot s = ItemSyncParser.Parse(frames);

        Assert.Equal(132, s.FramesSeen);
        Assert.Equal(66, s.FramesParsed);
        Assert.Equal(66, s.FramesMalformed);
        Assert.Equal(64, s.RejectedFrames.Count);
        Assert.Equal(2, s.RejectedFramesOmitted);
    }

    [Fact]
    public void Kind_unresolved_frames_past_the_cap_still_count_in_the_unresolved_counter()
    {
        DecodedFrame[] frames = new DecodedFrame[66];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = Noti(UpdateId, UpdatePacket(3, Item(2)));
        }

        ItemSyncSnapshot s = ItemSyncParser.Parse(frames);

        Assert.Equal(66, s.FramesMalformed);
        Assert.Equal(66, s.FramesKindUnresolved);
        Assert.Equal(64, s.RejectedFrames.Count);
        Assert.Equal(2, s.RejectedFramesOmitted);
        Assert.All(s.RejectedFrames, f => Assert.Equal(ItemFrameRejectReason.KindUnresolved, f.Reason));
    }
}
