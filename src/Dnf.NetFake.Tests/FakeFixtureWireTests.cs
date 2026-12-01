using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 夹具字节构造(<see cref="FakeFixtureWire"/>)的往返与字面量测试:每个构造器都用 Net 层解析器读回来,并与手算的十六进制字节逐字节对照。
/// 号码全是编的(物品 970001 起 = 小端 <c>11 CD 0E 00</c> 起,技能号 91 = <c>5B</c>)。名字带 <c>Assumed</c> 的测试钉的是没有真包印证的字节(占位取值与最小形态)。
/// </summary>
public sealed class FakeFixtureWireTests
{
    // 物品号的小端字节:970001 = 0x000ECD11,依次加 1
    private const uint ItemA = 970001;
    private const uint ItemB = 970002;
    private const uint ItemC = 970003;
    private const uint ItemD = 970004;
    private const uint ItemE = 970005;
    private const string ItemABytes = "11 CD 0E 00";
    private const string ItemBBytes = "12 CD 0E 00";
    private const string ItemCBytes = "13 CD 0E 00";

    private static byte[] Hex(string text)
    {
        return Convert.FromHexString(text.Replace(" ", string.Empty));
    }

    private static string Z(int count)
    {
        return string.Concat(Enumerable.Repeat(" 00", count));
    }

    private static FakeCharacterDef Def(params (int Slot, uint Item)[] equips)
    {
        var def = new FakeCharacterDef();
        foreach ((int slot, uint item) in equips)
        {
            def.Equips.Add(new FakeEquipEntry((byte)slot, item));
        }
        return def;
    }

    private static FakeCharacterDef SkillDef(ushort sp, params (int Slot, int Skill, int Level)[] skills)
    {
        var def = new FakeCharacterDef { PveRemainSp = sp };
        foreach ((int slot, int skill, int level) in skills)
        {
            def.Skills.Add(new FakeSkillEntry((byte)slot, (byte)skill, (byte)level));
        }
        return def;
    }

    private static UserInfoViewNotice ParseSelfView(byte[] payload)
    {
        Assert.True(UserInfoViewParser.TryParse(payload, out UserInfoViewNotice notice, out UserInfoViewStatus status), "自己的视图应当读得通: " + status);
        Assert.Equal(UserInfoViewStatus.Ok, status);
        Assert.NotNull(notice);
        return notice;
    }

    private static SkillInfoNotice ParseSkills(byte[] payload)
    {
        Assert.True(SkillInfoParser.TryParse(payload, out SkillInfoNotice notice, out SkillInfoParseStatus status), "技能包应当读得通: " + status);
        Assert.Equal(SkillInfoParseStatus.Ok, status);
        return notice;
    }

    // ---------------------------------------------------------------- 角色列表里的紧凑装备表

    [Fact]
    public void The_character_list_without_any_fixture_is_the_old_byte_layout()
    {
        byte[] expected = Hex(
            "02 18 06 0B 0D 0C 0B 0A 01 00" +
            " 85 03 07 00 00 00 48 65 72 6F 39 30 31" +
            " 00 00 00 0F 44 00" +
            " 00" +
            " 57 68 44 33 22 11 01 02 88 77 66 55 7A 7B 7C 00 00 00 00");

        Assert.Equal(expected, FakeWireCodec.BuildUserInfoMode2(new[] { new FakeCharacterDef() }));
    }

    [Fact]
    public void The_character_list_carries_job_level_and_the_compact_equips_of_the_first_character()
    {
        FakeCharacterDef first = Def((10, ItemA));
        first.Job = 2;
        first.Level = 70;

        byte[] expected = Hex(
            "02 18 06 0B 0D 0C 0B 0A 01 00" +
            " 85 03 07 00 00 00 48 65 72 6F 39 30 31" +
            " 00 02 00 46 44 00" +
            " 01 0A " + ItemABytes + " 04 00 00 00" + Z(13) +
            " 57 68 44 33 22 11 01 02 88 77 66 55 7A 7B 7C 00 00 00 00");

        Assert.Equal(expected, FakeWireCodec.BuildUserInfoMode2(new[] { first }));
    }

    [Fact]
    public void Assumed_a_compact_record_is_22_bytes_with_the_item_little_endian_and_every_other_field_zero()
    {
        // u8 个数 1;记录 = u8 槽 10, u32 物品号, u32 4 + 4 个 0, u8 packed 0, u32 清除装扮 0, u32 附魔索引 0
        byte[] expected = Hex("01 0A " + ItemABytes + " 04 00 00 00" + Z(13));

        byte[] actual = FakeFixtureWire.BuildCompactEquipList(Def((10, ItemA)));

        Assert.Equal(expected, actual);
        Assert.Equal(1 + 22, actual.Length);
    }

    [Fact]
    public void Without_any_equip_the_compact_list_is_exactly_the_old_single_zero_byte()
    {
        Assert.Equal(new byte[] { 0 }, FakeFixtureWire.BuildCompactEquipList(new FakeCharacterDef()));
    }

    [Fact]
    public void The_compact_list_keeps_only_slots_up_to_11_in_ascending_order_whatever_order_they_were_given()
    {
        // 给的顺序 11、12、0、21、10:12 与 21 只出现在自己的视图里,紧凑表按升序写 0、10、11
        FakeCharacterDef def = Def((11, ItemC), (12, ItemD), (0, ItemB), (21, ItemE), (10, ItemA));

        byte[] expected = Hex(
            "03" +
            " 00 " + ItemBBytes + " 04 00 00 00" + Z(13) +
            " 0A " + ItemABytes + " 04 00 00 00" + Z(13) +
            " 0B " + ItemCBytes + " 04 00 00 00" + Z(13));

        Assert.Equal(expected, FakeFixtureWire.BuildCompactEquipList(def));
    }

    [Fact]
    public void The_compact_list_round_trips_through_the_character_list_parser()
    {
        FakeCharacterDef first = Def((11, ItemC), (0, ItemB), (10, ItemA), (15, ItemD));
        first.Job = 5;
        first.Level = 99;

        Assert.True(UserInfoParser.TryParse(FakeWireCodec.BuildUserInfoMode2(new[] { first }), out UserInfoNotice notice, out UserInfoParseStatus status));
        Assert.Equal(UserInfoParseStatus.Ok, status);
        UserInfoEntry entry = Assert.Single(notice.Entries);
        Assert.Equal((byte)5, entry.Job);
        Assert.Equal((byte)99, entry.Level);
        Assert.Equal(new (byte, uint)[] { (0, ItemB), (10, ItemA), (11, ItemC) }, entry.Equips.Select(e => (e.Slot, e.ItemId)));
        // 记录里除槽号与物品号外全是 0(扩展 blob、packed、清除装扮、附魔索引)
        Assert.All(entry.Equips, e =>
        {
            Assert.Equal(0u, e.Blob);
            Assert.Equal((byte)0, e.Packed);
            Assert.Equal(0u, e.ClearAvatar);
            Assert.Equal(0u, e.Extra);
        });
        Assert.Equal(0, notice.TrailingByteCount);
    }

    [Fact]
    public void Only_the_character_that_carries_the_fixture_gets_equips_in_the_list()
    {
        FakeCharacterDef first = Def((10, ItemA));
        var second = new FakeCharacterDef { Uid = 902, Name = "Hero902", Job = 1 };

        Assert.True(UserInfoParser.TryParse(FakeWireCodec.BuildUserInfoMode2(new[] { first, second }), out UserInfoNotice notice));
        Assert.Equal(2, notice.Entries.Count);
        Assert.Single(notice.Entries[0].Equips);
        Assert.Empty(notice.Entries[1].Equips);
        Assert.Equal((byte)1, notice.Entries[1].Job);
    }

    // ---------------------------------------------------------------- 自己的详细视图(0/2 模式 1)

    [Fact]
    public void Assumed_the_self_view_with_one_weapon_is_the_hand_computed_42_bytes()
    {
        // 头:u8 模式 1, u16 个数 1, u16 X = uid 901, u32 Y = 0, u32 统计块长度 0, u8 统计块后字节 0, u8 个数 1(15 字节)
        // 记录(27 字节):槽 10, 物品号, data 0, ext1 0, 耐久 0, 清除装扮 0, 附魔 0, 增幅类型 0, 增幅值 0, C3 0, 随机选项 0, 分离升级 0, 交易限制 0
        byte[] expected = Hex(
            "01 01 00 85 03 00 00 00 00 00 00 00 00 00 01" +
            " 0A " + ItemABytes + Z(22));

        byte[] actual = FakeFixtureWire.BuildSelfView(Def((10, ItemA)));

        Assert.Equal(expected, actual);
        Assert.Equal(42, actual.Length);
    }

    [Fact]
    public void Assumed_a_time_slot_record_in_the_self_view_carries_the_two_avatar_blocks_and_is_69_bytes()
    {
        // 槽 3(时装):27 字节主干 + u32 30 + 30 个 0 + u32 4 + 4 个 0 = 69 字节;两个块夹在增幅值与 C3 个数之间
        byte[] expected = Hex(
            "01 01 00 85 03 00 00 00 00 00 00 00 00 00 01" +
            " 03 " + ItemBBytes + Z(18) +
            " 1E 00 00 00" + Z(30) +
            " 04 00 00 00" + Z(4) +
            Z(4));

        byte[] actual = FakeFixtureWire.BuildSelfView(Def((3, ItemB)));

        Assert.Equal(expected, actual);
        Assert.Equal(15 + 69, actual.Length);
    }

    [Fact]
    public void The_self_view_writes_every_slot_ascending_and_puts_the_avatar_blocks_on_slots_up_to_9_only()
    {
        // 给的顺序 10、3、21:升序写 3、10、21;只有槽 3 带装扮块
        byte[] expected = Hex(
            "01 01 00 85 03 00 00 00 00 00 00 00 00 00 03" +
            " 03 " + ItemBBytes + Z(18) + " 1E 00 00 00" + Z(30) + " 04 00 00 00" + Z(4) + Z(4) +
            " 0A " + ItemABytes + Z(22) +
            " 15 " + ItemCBytes + Z(22));

        Assert.Equal(expected, FakeFixtureWire.BuildSelfView(Def((10, ItemA), (3, ItemB), (21, ItemC))));
    }

    [Fact]
    public void The_self_view_round_trips_through_the_view_parser_for_every_host_slot()
    {
        var equips = new List<(int Slot, uint Item)>();
        for (int slot = 21; slot >= 0; slot--)
        {
            equips.Add((slot, 970100u + (uint)slot));
        }
        FakeCharacterDef def = Def(equips.ToArray());
        byte[] payload = FakeFixtureWire.BuildSelfView(def);

        UserInfoViewNotice notice = ParseSelfView(payload);

        Assert.True(notice.IsSelfView);
        Assert.Equal(22, notice.DetailedEquips.Count);
        for (int slot = 0; slot <= 21; slot++)
        {
            ItemEntry e = notice.DetailedEquips[slot];
            Assert.Equal(slot, e.Slot);
            Assert.Equal(970100u + (uint)slot, e.ItemId);
            Assert.Equal(slot <= 9, e.HasAvatarBlocks);
            Assert.Equal(slot <= 9 ? 69 : 27, e.WireLength);
            Assert.False(e.HasPetRemainTime);
        }
        // 读完装备表恰好是整个载荷,没有多余字节
        Assert.Equal(payload.Length, notice.ConsumedByteCount);
        Assert.Equal(0, notice.TrailingByteCount);
    }

    [Fact]
    public void Assumed_the_self_view_header_placeholders_parse_back_as_uid_zero_zero_zero()
    {
        FakeCharacterDef def = Def((10, ItemA));
        def.Uid = 4321;

        UserInfoViewNotice notice = ParseSelfView(FakeFixtureWire.BuildSelfView(def));

        Assert.Equal((ushort)4321, notice.X);
        Assert.Equal(0u, notice.Y);
        Assert.Equal(0, notice.StatBlockLength);
        Assert.Equal((byte)0, notice.SelfByte);
        // 装备表(先是一个个数字节)从偏移 14 起:模式 1 + 个数 2 + X 2 + Y 4 + 统计块长度 4 + 统计块 0 + 统计块后字节 1
        Assert.Equal(14, notice.EquipListOffset);
    }

    [Fact]
    public void Assumed_every_other_detail_field_of_a_record_parses_back_as_zero()
    {
        UserInfoViewNotice notice = ParseSelfView(FakeFixtureWire.BuildSelfView(Def((10, ItemA), (3, ItemB))));

        Assert.All(notice.DetailedEquips, e =>
        {
            Assert.Equal(0u, e.Data);
            Assert.Equal((byte)0, e.Ext1);
            Assert.Equal((ushort)0, e.Durability);
            Assert.Equal(0u, e.ClearAvatar);
            Assert.Equal(0u, e.EnchantIndex);
            Assert.Equal((byte)0, e.AmplifyType);
            Assert.Equal((ushort)0, e.AmplifyValue);
            Assert.Empty(e.C3Records);
            Assert.Empty(e.RandomOptionFields);
            Assert.Equal((byte)0, e.SeparateUpgrade);
            Assert.Equal((byte)0, e.TradeRestriction);
        });
        // 时装槽的两个装扮块全是 0
        ItemEntry avatar = notice.DetailedEquips.Single(e => e.Slot == 3);
        Assert.Equal(new byte[30], avatar.SocketBlock);
        Assert.Equal(new byte[4], avatar.ExpansionBlock);
    }

    [Fact]
    public void Slots_above_21_are_refused_by_the_builders_because_the_host_does_not_know_them()
    {
        FakeCharacterDef def = Def((22, ItemA));

        Assert.Throws<ArgumentOutOfRangeException>(() => FakeFixtureWire.BuildSelfView(def));
        Assert.Throws<ArgumentOutOfRangeException>(() => FakeFixtureWire.BuildCompactEquipList(def));
        // 槽 21 是上限,放得下
        Assert.Equal(21, ParseSelfView(FakeFixtureWire.BuildSelfView(Def((21, ItemA)))).DetailedEquips[0].Slot);
    }

    // ---------------------------------------------------------------- 技能包(0/19)

    [Fact]
    public void Assumed_the_skill_packet_for_one_main_row_skill_is_the_hand_computed_26_bytes_with_the_pvp_decoy()
    {
        // PvE:剩余点 12、1 条(槽 0、技能号 91 = 0x5B、等级 5、指令字节数 0)
        // PvP 干扰树:剩余点 13(= 12 + 1)、3 条,技能号取 PvE 没用过的最大三个(255、254、253),槽 0、6、198(0xC6),等级 7、8、9
        // 尾:PvE 特殊点 0、PvP 特殊点 3
        byte[] expected = Hex(
            "0C 00 01 00 5B 05 00" +
            " 0D 00 03 00 FF 07 00 06 FE 08 00 C6 FD 09 00" +
            " 00 00 03 00");

        byte[] actual = FakeFixtureWire.BuildSkillInfo(SkillDef(12, (0, 91, 5)));

        Assert.Equal(expected, actual);
        Assert.Equal(26, actual.Length);
    }

    [Fact]
    public void The_skill_packet_round_trips_with_the_pve_tree_the_pvp_decoy_and_the_point_fields()
    {
        FakeCharacterDef def = SkillDef(12, (0, 91, 5), (198, 92, 1), (6, 93, 0));

        SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(def));

        Assert.Equal((ushort)12, notice.PveRemainSp);
        Assert.Equal((ushort)13, notice.PvpRemainSp);
        Assert.Equal((ushort)0, notice.PveSpecialPoints);
        Assert.Equal((ushort)3, notice.PvpSpecialPoints);
        Assert.Equal(0, notice.TrailingByteCount);
        // PvE 按槽号升序:0、6、198
        Assert.Equal(new (int, int, int)[] { (0, 91, 5), (6, 93, 0), (198, 92, 1) }, notice.Pve.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));
        Assert.All(notice.Pve.Entries, e => Assert.Empty(e.CommandKeys));
        // PvP 干扰树:槽 0、6、198,技能号 255、254、253,等级 7、8、9
        Assert.Equal(new (int, int, int)[] { (0, 255, 7), (6, 254, 8), (198, 253, 9) }, notice.Pvp.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));
        Assert.False(notice.TreesEqual);
    }

    [Fact]
    public void The_pve_tree_keeps_every_slot_partition_so_the_host_sees_main_row_extension_row_learned_only_and_counted_only()
    {
        // 主行 0、5;页槽 6、197;扩展行 198、203;204 与 255 只被计数;其中槽 5 与槽 203 等级 0(占格不算已学)
        FakeCharacterDef def = SkillDef(0,
            (255, 17, 4), (0, 11, 3), (204, 16, 2), (5, 12, 0), (6, 13, 1), (197, 14, 9), (198, 15, 5), (203, 18, 0));

        SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(def));
        SkillTreeBlock pve = notice.Pve;

        Assert.Equal(8, pve.DeclaredCount);
        Assert.Equal(0, pve.DuplicateSlotCount);
        Assert.Equal(2, pve.MainRowEntryCount);
        Assert.Equal(2, pve.ExtensionRowEntryCount);
        Assert.Equal(2, pve.OutOfRangeSlotCount);
        Assert.Equal(2, pve.ZeroLevelCount);
        Assert.Equal(new[] { 0, 5, 6, 197, 198, 203, 204, 255 }, pve.Entries.Select(e => (int)e.Slot));
        Assert.Equal(new[] { 11, 12, 13, 14, 15, 18, 16, 17 }, pve.Entries.Select(e => (int)e.SkillId));
        Assert.Equal(new[] { 3, 0, 1, 9, 5, 0, 2, 4 }, pve.Entries.Select(e => (int)e.Level));
    }

    [Fact]
    public void The_pvp_decoy_never_uses_a_skill_id_the_pve_tree_uses()
    {
        // PvE 用了 255 与 253:干扰树从 255 往下跳过它们,拿 254、252、251,依次给槽 0、6、198
        SkillInfoNotice skipping = ParseSkills(FakeFixtureWire.BuildSkillInfo(SkillDef(0, (0, 255, 1), (1, 253, 1))));
        Assert.Equal(new (int, int, int)[] { (0, 254, 7), (6, 252, 8), (198, 251, 9) }, skipping.Pvp.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));

        // 一批确定性伪随机的 PvE 技能号集合:干扰树的号与 PvE 的号恒不相交,且恒是三条(只要空号够)
        var random = new Random(20261201);
        for (int round = 0; round < 40; round++)
        {
            var def = new FakeCharacterDef();
            int count = random.Next(1, 120);
            for (int i = 0; i < count; i++)
            {
                def.Skills.Add(new FakeSkillEntry((byte)i, (byte)random.Next(1, 256), (byte)random.Next(0, 5)));
            }
            SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(def));
            HashSet<int> pveIds = notice.Pve.Entries.Select(e => (int)e.SkillId).ToHashSet();
            Assert.Equal(3, notice.Pvp.Entries.Count);
            Assert.DoesNotContain(notice.Pvp.Entries, e => pveIds.Contains(e.SkillId));
            Assert.False(notice.TreesEqual);
        }
    }

    [Fact]
    public void The_pvp_decoy_has_fewer_entries_when_fewer_than_three_ids_are_free_and_none_when_all_255_are_taken()
    {
        // PvE 用了 1..253:只剩 254、255 两个空号 -> 干扰树 2 条(槽 0、6)
        FakeCharacterDef most = new FakeCharacterDef();
        for (int id = 1; id <= 253; id++)
        {
            most.Skills.Add(new FakeSkillEntry((byte)(id - 1), (byte)id, 1));
        }
        SkillInfoNotice two = ParseSkills(FakeFixtureWire.BuildSkillInfo(most));
        Assert.Equal(new (int, int, int)[] { (0, 255, 7), (6, 254, 8) }, two.Pvp.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));

        // PvE 用满 1..255(255 条,槽 0..254):没有空号 -> 干扰树为空,但剩余点与特殊点仍然不同
        FakeCharacterDef all = new FakeCharacterDef { PveRemainSp = 40 };
        for (int id = 1; id <= 255; id++)
        {
            all.Skills.Add(new FakeSkillEntry((byte)(id - 1), (byte)id, 1));
        }
        SkillInfoNotice none = ParseSkills(FakeFixtureWire.BuildSkillInfo(all));
        Assert.Equal(255, none.Pve.Entries.Count);
        Assert.Empty(none.Pvp.Entries);
        Assert.Equal((ushort)41, none.PvpRemainSp);
        Assert.Equal((ushort)3, none.PvpSpecialPoints);
    }

    [Fact]
    public void The_pvp_decoy_may_take_skill_id_1_when_it_is_one_of_the_last_three_free_ids()
    {
        // PvE 用了 2..253(252 条,槽 0..251):空号是 1、254、255 -> 干扰树 3 条,从大到小取,最后一条落在技能号 1
        // (1 是合法技能号,0 才表示空槽;这条钉的是下限边界:搜索下限写成"大于 1"时只剩两条)
        FakeCharacterDef def = new FakeCharacterDef();
        for (int id = 2; id <= 253; id++)
        {
            def.Skills.Add(new FakeSkillEntry((byte)(id - 2), (byte)id, 1));
        }
        SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(def));

        Assert.Equal(252, notice.Pve.Entries.Count);
        Assert.Equal(new (int, int, int)[] { (0, 255, 7), (6, 254, 8), (198, 1, 9) }, notice.Pvp.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(12, 13)]
    [InlineData(65534, 65535)]
    [InlineData(65535, 0)]
    public void The_pvp_remaining_points_are_the_pve_ones_plus_one_wrapping_at_16_bits(int pveSp, int expectedPvpSp)
    {
        SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(SkillDef((ushort)pveSp, (0, 91, 1))));

        Assert.Equal((ushort)pveSp, notice.PveRemainSp);
        Assert.Equal((ushort)expectedPvpSp, notice.PvpRemainSp);
        Assert.NotEqual(notice.PveRemainSp, notice.PvpRemainSp);
    }

    [Fact]
    public void The_pve_entries_are_written_in_ascending_slot_order_whatever_order_they_were_given()
    {
        SkillInfoNotice notice = ParseSkills(FakeFixtureWire.BuildSkillInfo(SkillDef(0, (198, 1, 1), (0, 2, 1), (6, 3, 1), (3, 4, 1))));

        Assert.Equal(new[] { 0, 3, 6, 198 }, notice.Pve.Entries.Select(e => (int)e.Slot));
        Assert.Equal(new[] { 2, 4, 3, 1 }, notice.Pve.Entries.Select(e => (int)e.SkillId));
    }

    [Fact]
    public void A_full_255_entry_tree_fits_the_one_byte_count_and_a_256th_is_refused()
    {
        FakeCharacterDef full = new FakeCharacterDef();
        for (int slot = 0; slot < 255; slot++)
        {
            full.Skills.Add(new FakeSkillEntry((byte)slot, (byte)(1 + (slot % 255)), 1));
        }
        Assert.Equal(255, ParseSkills(FakeFixtureWire.BuildSkillInfo(full)).Pve.DeclaredCount);

        full.Skills.Add(new FakeSkillEntry(255, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FakeFixtureWire.BuildSkillInfo(full));
    }

    [Fact]
    public void Asking_for_a_skill_packet_without_any_skill_is_a_programming_error()
    {
        Assert.Throws<InvalidOperationException>(() => FakeFixtureWire.BuildSkillInfo(new FakeCharacterDef()));
    }

    // ---------------------------------------------------------------- 进城窗口要多发哪些帧

    [Fact]
    public void Without_any_fixture_no_extra_frame_is_produced()
    {
        Assert.Empty(FakeFixtureWire.BuildEntryFrames(new FakeCharacterDef()));
        Assert.Empty(FakeFixtureWire.BuildEntryFrames(null));
        // 只改职业与等级不产生任何额外帧
        Assert.Empty(FakeFixtureWire.BuildEntryFrames(new FakeCharacterDef { Job = 2, Level = 70 }));
    }

    [Fact]
    public void Only_equips_give_exactly_the_self_view_and_only_skills_give_exactly_the_skill_packet()
    {
        FakeCharacterDef equipsOnly = Def((10, ItemA));
        (ushort id, byte[] payload) = Assert.Single(FakeFixtureWire.BuildEntryFrames(equipsOnly));
        Assert.Equal((ushort)2, id);
        Assert.Equal(FakeFixtureWire.BuildSelfView(equipsOnly), payload);

        FakeCharacterDef skillsOnly = SkillDef(5, (0, 91, 1));
        (ushort id2, byte[] payload2) = Assert.Single(FakeFixtureWire.BuildEntryFrames(skillsOnly));
        Assert.Equal((ushort)19, id2);
        Assert.Equal(FakeFixtureWire.BuildSkillInfo(skillsOnly), payload2);
    }

    [Fact]
    public void Both_fixtures_give_the_skill_packet_first_and_the_self_view_second_like_the_real_order()
    {
        FakeCharacterDef def = SkillDef(5, (0, 91, 1));
        def.Equips.Add(new FakeEquipEntry(10, ItemA));

        IReadOnlyList<(ushort PacketId, byte[] Payload)> frames = FakeFixtureWire.BuildEntryFrames(def);

        Assert.Equal(2, frames.Count);
        Assert.Equal((ushort)19, frames[0].PacketId);
        Assert.Equal((ushort)2, frames[1].PacketId);
        Assert.Equal(FakeFixtureWire.BuildSkillInfo(def), frames[0].Payload);
        Assert.Equal(FakeFixtureWire.BuildSelfView(def), frames[1].Payload);
    }

    [Fact]
    public void The_builders_are_pure_so_the_same_fixture_gives_the_same_bytes_every_time()
    {
        FakeCharacterDef def = SkillDef(7, (0, 91, 5), (198, 92, 1));
        def.Equips.Add(new FakeEquipEntry(10, ItemA));
        def.Equips.Add(new FakeEquipEntry(3, ItemB));

        Assert.Equal(FakeFixtureWire.BuildSkillInfo(def), FakeFixtureWire.BuildSkillInfo(def));
        Assert.Equal(FakeFixtureWire.BuildSelfView(def), FakeFixtureWire.BuildSelfView(def));
        Assert.Equal(FakeFixtureWire.BuildCompactEquipList(def), FakeFixtureWire.BuildCompactEquipList(def));
    }
}
