using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 技能下行包(类 0、包号 19)解析器测试(<see cref="SkillInfoParser"/> 与 <see cref="SkillInfoNotice"/>、<see cref="SkillTreeBlock"/>、<see cref="SkillInfoEntry"/>):
/// T-D 报告 §6 的合成向量 V1(样本重构)、V2(扩展行与公会)、V3(两树不同)、V4(畸形)、V5(宽容),
/// 外加字段读序、字节序、等级与指令字节不设限、整包拒绝的逐字节前缀扫描、固定种子的乱序输入(不抛、不越界)与只读性。
/// 期望值全是手算的字面量;技能号取编造的值(V1 的技能号来自报告里"不含账号数据"的重构向量)。
/// </summary>
public sealed class SkillInfoParserTests
{
    // ---------- 夹具(手工拼字节,独立于产品代码) ----------

    private static byte[] Hex(string text)
    {
        string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        byte[] bytes = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            bytes[i] = Convert.ToByte(parts[i], 16);
        }
        return bytes;
    }

    /// <summary>一个条目:u8 槽号 + u8 技能号 + u8 等级 + u8 指令字节个数 + 指令字节。</summary>
    private static byte[] E(int slot, int skill, int level, params int[] keys)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(slot).U8(skill).U8(level).U8(keys.Length);
        foreach (int key in keys)
        {
            b.U8(key);
        }
        return b.ToArray();
    }

    /// <summary>一个树块:u16 剩余技能点 + u8 个数(取条目数)+ 条目。</summary>
    private static byte[] Block(int sp, params byte[][] entries)
    {
        return BlockDeclaring(sp, entries.Length, entries);
    }

    /// <summary>个数字节写成 <paramref name="declared"/>(可以与实际条目数不符)的树块。</summary>
    private static byte[] BlockDeclaring(int sp, int declared, params byte[][] entries)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U16(sp).U8(declared);
        foreach (byte[] entry in entries)
        {
            b.Raw(entry);
        }
        return b.ToArray();
    }

    /// <summary>整包:PvE 块 + PvP 块 + 两个 u16 特殊技能点 + 尾部字节。</summary>
    private static byte[] Packet(byte[] pve, byte[] pvp, int sfp2 = 0, int sfp3 = 0, params byte[] tail)
    {
        return new NoticePayloadBuilder().Raw(pve).Raw(pvp).U16(sfp2).U16(sfp3).Raw(tail).ToArray();
    }

    private static SkillInfoNotice ParseOk(byte[] payload)
    {
        bool ok = SkillInfoParser.TryParse(payload, out SkillInfoNotice notice, out SkillInfoParseStatus status);
        Assert.True(ok);
        Assert.Equal(SkillInfoParseStatus.Ok, status);
        Assert.NotNull(notice);
        return notice;
    }

    private static void AssertMalformed(byte[] payload)
    {
        bool ok = SkillInfoParser.TryParse(payload, out SkillInfoNotice notice, out SkillInfoParseStatus status);
        Assert.False(ok);
        Assert.Null(notice);
        Assert.Equal(SkillInfoParseStatus.Malformed, status);
    }

    /// <summary>V1 的 8 个条目(样本重构,T-D §6):三个主动技能进快捷格 0..2,五个被动落第 2 页(槽 102..106)。</summary>
    private const string V1Entries =
        "00 05 01 01 04 "
        + "01 2e 01 01 04 "
        + "02 a9 01 01 06 "
        + "66 b5 02 00 "
        + "67 b6 02 00 "
        + "68 b8 01 00 "
        + "69 b3 07 00 "
        + "6a ae 01 00";

    private static byte[] V1Payload(string tail = "5a 3c 96 e1")
    {
        return Hex("3c 00 08 " + V1Entries + " 3c 00 08 " + V1Entries + " 00 00 00 00 " + tail);
    }

    // ---------- V1:样本重构 ----------

    [Fact]
    public void V1_sample_reconstruction_parses_into_eight_and_eight_entries()
    {
        byte[] payload = V1Payload();
        Assert.Equal(84, payload.Length); // 80 字节正文 + 4 字节尾

        SkillInfoNotice notice = ParseOk(payload);

        Assert.Equal(60, notice.PveRemainSp);
        Assert.Equal(60, notice.PvpRemainSp);
        Assert.Equal(0, notice.PveSpecialPoints);
        Assert.Equal(0, notice.PvpSpecialPoints);
        Assert.Equal(4, notice.TrailingByteCount);
        Assert.True(notice.TreesEqual);

        foreach (SkillTreeBlock block in new[] { notice.Pve, notice.Pvp })
        {
            Assert.Equal(8, block.DeclaredCount);
            Assert.Equal(8, block.Entries.Count);
            Assert.Equal(0, block.DuplicateSlotCount);
            Assert.Equal(0, block.GuildEntryCount);
            Assert.Equal(0, block.OutOfRangeSlotCount);
            Assert.Equal(0, block.ZeroLevelCount);
            Assert.Equal(3, block.MainRowEntryCount);
            Assert.Equal(0, block.ExtensionRowEntryCount);
            Assert.Equal(1, block.MinLevel);
            Assert.Equal(7, block.MaxLevel);
        }
    }

    [Fact]
    public void V1_entries_carry_the_exact_slot_skill_level_and_command_bytes_in_wire_order()
    {
        SkillInfoNotice notice = ParseOk(V1Payload());

        (int Slot, int Skill, int Level, byte[] Keys)[] expected =
        {
            (0, 5, 1, new byte[] { 0x04 }),
            (1, 46, 1, new byte[] { 0x04 }),
            (2, 169, 1, new byte[] { 0x06 }),
            (102, 181, 2, new byte[0]),
            (103, 182, 2, new byte[0]),
            (104, 184, 1, new byte[0]),
            (105, 179, 7, new byte[0]),
            (106, 174, 1, new byte[0]),
        };

        foreach (SkillTreeBlock block in new[] { notice.Pve, notice.Pvp })
        {
            Assert.Equal(expected.Length, block.Entries.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                SkillInfoEntry entry = block.Entries[i];
                Assert.Equal(expected[i].Slot, entry.Slot);
                Assert.Equal(expected[i].Skill, entry.SkillId);
                Assert.Equal(expected[i].Level, entry.Level);
                Assert.Equal(expected[i].Keys, entry.CommandKeys.ToArray());
            }
        }
    }

    [Fact]
    public void V1_three_actives_sit_in_quick_cells_and_five_passives_on_page_two()
    {
        SkillTreeBlock pve = ParseOk(V1Payload()).Pve;

        Assert.Equal(new[] { 0, 1, 2 }, pve.Entries.Take(3).Select(e => e.QuickCell).ToArray());
        Assert.All(pve.Entries.Skip(3), e => Assert.Equal(-1, e.QuickCell));
        Assert.All(pve.Entries.Skip(3), e => Assert.False(e.IsGuildSlot));
        Assert.Equal(new[] { 102, 103, 104, 105, 106 }, pve.Entries.Skip(3).Select(e => (int)e.Slot).ToArray());
    }

    [Fact]
    public void V1_without_any_tail_is_still_ok_with_zero_trailing_bytes()
    {
        SkillInfoNotice notice = ParseOk(V1Payload(tail: string.Empty));
        Assert.Equal(0, notice.TrailingByteCount);
    }

    // ---------- V2:扩展行与公会 ----------

    [Fact]
    public void V2_extension_row_and_guild_entries_are_classified_by_slot()
    {
        byte[] pve = Block(30, E(0, 11, 1, 4), E(5, 12, 2, 6), E(198, 13, 3, 4), E(203, 14, 4), E(138, 201, 1));
        SkillInfoNotice notice = ParseOk(Packet(pve, Block(30)));

        SkillTreeBlock block = notice.Pve;
        Assert.Equal(5, block.DeclaredCount);
        Assert.Equal(new[] { 0, 5, 198, 203, 138 }, block.Entries.Select(e => (int)e.Slot).ToArray());
        Assert.Equal(new[] { 0, 5, 6, 11, -1 }, block.Entries.Select(e => e.QuickCell).ToArray());
        Assert.Equal(new[] { false, false, false, false, true }, block.Entries.Select(e => e.IsGuildSlot).ToArray());
        Assert.Equal(1, block.GuildEntryCount);
        Assert.Equal(2, block.MainRowEntryCount);
        Assert.Equal(2, block.ExtensionRowEntryCount);
        Assert.Equal(0, block.OutOfRangeSlotCount);
        Assert.Empty(notice.Pvp.Entries);
    }

    [Fact]
    public void Guild_zone_boundaries_137_to_150_are_counted_by_slot_only()
    {
        // 137 与 150 紧贴公会区两端,不算;138 与 149 算
        byte[] pve = Block(0, E(137, 31, 1), E(138, 32, 1), E(149, 33, 1), E(150, 34, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(2, block.GuildEntryCount);
        Assert.Equal(new[] { false, true, true, false }, block.Entries.Select(e => e.IsGuildSlot).ToArray());
    }

    [Fact]
    public void Extension_row_boundaries_197_to_204_are_counted_by_slot_only()
    {
        byte[] pve = Block(0, E(197, 41, 1), E(198, 42, 1), E(203, 43, 1), E(204, 44, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(2, block.ExtensionRowEntryCount);
        Assert.Equal(1, block.OutOfRangeSlotCount);
        Assert.Equal(new[] { -1, 6, 11, -1 }, block.Entries.Select(e => e.QuickCell).ToArray());
    }

    [Fact]
    public void Main_row_boundaries_5_and_6_are_counted_by_slot_only()
    {
        byte[] pve = Block(0, E(0, 51, 1), E(5, 52, 1), E(6, 53, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(2, block.MainRowEntryCount);
    }

    // ---------- V3:两树不同 ----------

    [Fact]
    public void V3_different_trees_are_kept_apart_and_pve_is_the_first_block()
    {
        byte[] pve = Block(10, E(0, 21, 1, 4));
        byte[] pvp = Block(20, E(0, 22, 1, 4));
        SkillInfoNotice notice = ParseOk(Packet(pve, pvp, 3, 4));

        Assert.False(notice.TreesEqual);
        Assert.Equal(21, notice.Pve.Entries[0].SkillId);
        Assert.Equal(22, notice.Pvp.Entries[0].SkillId);
        Assert.Equal(10, notice.PveRemainSp);
        Assert.Equal(20, notice.PvpRemainSp);
        Assert.Equal(3, notice.PveSpecialPoints);
        Assert.Equal(4, notice.PvpSpecialPoints);
    }

    [Fact]
    public void Each_block_gets_its_own_declared_count_and_entries()
    {
        byte[] pve = Block(1, E(0, 61, 1), E(1, 62, 1));
        byte[] pvp = Block(2, E(0, 63, 1), E(1, 64, 1), E(2, 65, 1));
        SkillInfoNotice notice = ParseOk(Packet(pve, pvp));

        Assert.Equal(2, notice.Pve.DeclaredCount);
        Assert.Equal(new[] { 61, 62 }, notice.Pve.Entries.Select(e => (int)e.SkillId).ToArray());
        Assert.Equal(3, notice.Pvp.DeclaredCount);
        Assert.Equal(new[] { 63, 64, 65 }, notice.Pvp.Entries.Select(e => (int)e.SkillId).ToArray());
        Assert.False(notice.TreesEqual);
    }

    [Fact]
    public void TreesEqual_looks_at_slot_skill_level_command_bytes_count_and_order_but_not_skill_points()
    {
        byte[] baseTree = Block(5, E(0, 71, 2, 4), E(1, 72, 3, 6));

        Assert.True(ParseOk(Packet(baseTree, Block(5, E(0, 71, 2, 4), E(1, 72, 3, 6)))).TreesEqual);
        // 剩余技能点不同不影响
        Assert.True(ParseOk(Packet(baseTree, Block(99, E(0, 71, 2, 4), E(1, 72, 3, 6)))).TreesEqual);
        // 槽号、技能号、等级、指令字节各改一处
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(9, 71, 2, 4), E(1, 72, 3, 6)))).TreesEqual);
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(0, 77, 2, 4), E(1, 72, 3, 6)))).TreesEqual);
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(0, 71, 9, 4), E(1, 72, 3, 6)))).TreesEqual);
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(0, 71, 2, 5), E(1, 72, 3, 6)))).TreesEqual);
        // 指令字节个数不同、条目个数不同、次序不同
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(0, 71, 2, 4, 4), E(1, 72, 3, 6)))).TreesEqual);
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(0, 71, 2, 4)))).TreesEqual);
        Assert.False(ParseOk(Packet(baseTree, Block(5, E(1, 72, 3, 6), E(0, 71, 2, 4)))).TreesEqual);
    }

    [Fact]
    public void Two_empty_trees_are_equal()
    {
        SkillInfoNotice notice = ParseOk(Packet(Block(0), Block(0)));

        Assert.True(notice.TreesEqual);
        Assert.Empty(notice.Pve.Entries);
        Assert.Empty(notice.Pvp.Entries);
        Assert.Null(notice.Pve.MinLevel);
        Assert.Null(notice.Pve.MaxLevel);
        Assert.Equal(0, notice.TrailingByteCount);
    }

    // ---------- 字段读序与字节序 ----------

    [Fact]
    public void Four_u16_fields_are_read_little_endian_in_wire_order()
    {
        // sp0 = 0x0102、sp1 = 0x0304、sfp2 = 0x0506、sfp3 = 0x0708:每个字节都不同,读序与字节序错了都会暴露
        byte[] payload = Hex("02 01 00 04 03 00 06 05 08 07");
        SkillInfoNotice notice = ParseOk(payload);

        Assert.Equal(0x0102, notice.PveRemainSp);
        Assert.Equal(0x0304, notice.PvpRemainSp);
        Assert.Equal(0x0506, notice.PveSpecialPoints);
        Assert.Equal(0x0708, notice.PvpSpecialPoints);
    }

    [Fact]
    public void Entry_fields_are_read_as_slot_skill_level_count_keys()
    {
        byte[] payload = Packet(Block(0, E(0x11, 0x22, 0x33, 0x44, 0x55)), Block(0));
        SkillInfoEntry entry = ParseOk(payload).Pve.Entries.Single();

        Assert.Equal(0x11, entry.Slot);
        Assert.Equal(0x22, entry.SkillId);
        Assert.Equal(0x33, entry.Level);
        Assert.Equal(new byte[] { 0x44, 0x55 }, entry.CommandKeys.ToArray());
    }

    [Fact]
    public void Entry_without_command_bytes_has_an_empty_non_null_key_list_and_the_next_entry_starts_right_after()
    {
        SkillTreeBlock block = ParseOk(Packet(Block(0, E(1, 2, 3), E(4, 5, 6, 7)), Block(0))).Pve;

        Assert.Equal(2, block.Entries.Count);
        Assert.NotNull(block.Entries[0].CommandKeys);
        Assert.Empty(block.Entries[0].CommandKeys);
        Assert.Equal(4, block.Entries[1].Slot);
        Assert.Equal(new byte[] { 7 }, block.Entries[1].CommandKeys.ToArray());
    }

    [Fact]
    public void Declared_count_above_127_is_read_as_unsigned()
    {
        SkillTreeBlock block = ParseOk(Packet(Block(0, Enumerable.Range(0, 200).Select(slot => E(slot, 1, 1)).ToArray()), Block(0))).Pve;

        Assert.Equal(200, block.DeclaredCount);
        Assert.Equal(200, block.Entries.Count);
        Assert.Equal(12, block.GuildEntryCount); // 槽 138..149
        Assert.Equal(6, block.MainRowEntryCount);
        Assert.Equal(2, block.ExtensionRowEntryCount); // 槽 198、199
        Assert.Equal(0, block.OutOfRangeSlotCount);
    }

    // ---------- V4:畸形(整包拒绝,不抛) ----------

    [Fact]
    public void V4_declared_count_larger_than_the_entries_present_is_malformed()
    {
        // n0 = 3,只有 2 个条目,之后没有任何字节
        AssertMalformed(Hex("3c 00 03 00 05 01 00 01 06 01 00"));
        // n0 = 2,只有 1 个条目
        AssertMalformed(Hex("3c 00 02 00 05 01 00"));
        // n0 = 255,正文只有几个字节:不能预先按个数分配,也不越界
        AssertMalformed(Hex("3c 00 ff 00 05 01 00 01 06 01 00"));
    }

    [Fact]
    public void V4_declared_count_not_fitting_in_the_pvp_block_is_malformed_too()
    {
        byte[] pve = Block(1, E(0, 5, 1));
        byte[] pvp = BlockDeclaring(2, 2, E(0, 5, 1));
        AssertMalformed(Packet(pve, pvp));
    }

    [Fact]
    public void V4_command_count_beyond_the_remaining_bytes_is_malformed()
    {
        // 条目声明 5 个指令字节,之后只剩 2 个字节
        AssertMalformed(Hex("3c 00 01 00 05 01 05 04 06"));
        // 声明 1 个,之后一个字节也没有
        AssertMalformed(Hex("3c 00 01 00 05 01 01"));
        // 声明 255 个
        AssertMalformed(Hex("3c 00 01 00 05 01 ff 04 06 04 06"));
    }

    [Fact]
    public void V4_only_sp0_without_a_count_byte_is_malformed()
    {
        AssertMalformed(Hex("3c 00"));
        AssertMalformed(Hex("3c"));
    }

    [Fact]
    public void V4_empty_and_null_payloads_are_malformed()
    {
        AssertMalformed(new byte[0]);
        AssertMalformed(null);
    }

    [Fact]
    public void V4_missing_pvp_block_is_malformed()
    {
        // 只有 PvE 块,条目数 0
        AssertMalformed(Hex("3c 00 00"));
        // PvP 块只有 sp1,没有个数
        AssertMalformed(Hex("3c 00 00 3c 00"));
    }

    [Fact]
    public void V4_missing_or_partial_special_points_are_malformed()
    {
        byte[] full = Packet(Block(1), Block(2), 7, 8);
        Assert.Equal(10, full.Length);
        ParseOk(full);
        for (int length = 6; length < 10; length++)
        {
            AssertMalformed(full.Take(length).ToArray());
        }
    }

    [Fact]
    public void V4_every_proper_prefix_of_a_valid_body_is_malformed_and_the_whole_body_is_ok()
    {
        // 带扩展行、公会条目与多个指令字节的正文,逐字节截断:只有完整正文才成功,且完整正文之后剩余 0 字节
        byte[] pve = Block(40, E(0, 81, 1, 4, 6), E(198, 82, 2), E(138, 201, 1), E(100, 83, 3, 9, 9, 9));
        byte[] pvp = Block(41, E(1, 84, 1, 4));
        byte[] body = Packet(pve, pvp, 5, 6);

        for (int length = 0; length < body.Length; length++)
        {
            AssertMalformed(body.Take(length).ToArray());
        }
        SkillInfoNotice notice = ParseOk(body);
        Assert.Equal(0, notice.TrailingByteCount);
    }

    [Fact]
    public void Malformed_result_gives_no_partial_notice()
    {
        // PvE 块完整,PvP 块读不全:不能带出 PvE 块
        bool ok = SkillInfoParser.TryParse(Hex("3c 00 01 00 05 01 00 3c 00 05"), out SkillInfoNotice notice, out SkillInfoParseStatus status);

        Assert.False(ok);
        Assert.Null(notice);
        Assert.Equal(SkillInfoParseStatus.Malformed, status);
    }

    // ---------- V5:宽容(解析成功,分别计数) ----------

    [Fact]
    public void V5_slot_204_and_above_is_kept_and_counted_but_not_thrown()
    {
        byte[] pve = Block(0, E(203, 91, 1), E(204, 92, 1), E(255, 93, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(3, block.Entries.Count);
        Assert.Equal(2, block.OutOfRangeSlotCount);
        Assert.Equal(new[] { 203, 204, 255 }, block.Entries.Select(e => (int)e.Slot).ToArray());
        Assert.Equal(new[] { 92, 93 }, block.Entries.Skip(1).Select(e => (int)e.SkillId).ToArray());
    }

    [Fact]
    public void V5_duplicate_slot_keeps_the_later_entry_and_counts_the_earlier_one()
    {
        byte[] pve = Block(0, E(7, 101, 1, 4), E(7, 102, 2, 6));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(2, block.DeclaredCount);
        Assert.Equal(1, block.DuplicateSlotCount);
        SkillInfoEntry entry = block.Entries.Single();
        Assert.Equal(7, entry.Slot);
        Assert.Equal(102, entry.SkillId);
        Assert.Equal(2, entry.Level);
        Assert.Equal(new byte[] { 6 }, entry.CommandKeys.ToArray());
    }

    [Fact]
    public void V5_surviving_duplicate_stays_at_the_position_of_its_last_occurrence()
    {
        byte[] pve = Block(0, E(7, 111, 1), E(9, 112, 1), E(7, 113, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(3, block.DeclaredCount);
        Assert.Equal(1, block.DuplicateSlotCount);
        Assert.Equal(new[] { 9, 7 }, block.Entries.Select(e => (int)e.Slot).ToArray());
        Assert.Equal(new[] { 112, 113 }, block.Entries.Select(e => (int)e.SkillId).ToArray());
    }

    [Fact]
    public void V5_a_slot_repeated_three_times_counts_two_duplicates()
    {
        byte[] pve = Block(0, E(7, 121, 1), E(7, 122, 1), E(7, 123, 1), E(8, 124, 1));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(4, block.DeclaredCount);
        Assert.Equal(2, block.DuplicateSlotCount);
        Assert.Equal(new[] { 123, 124 }, block.Entries.Select(e => (int)e.SkillId).ToArray());
    }

    [Fact]
    public void V5_the_same_slot_in_the_two_trees_is_not_a_duplicate()
    {
        SkillInfoNotice notice = ParseOk(Packet(Block(0, E(7, 131, 1)), Block(0, E(7, 132, 1))));

        Assert.Equal(0, notice.Pve.DuplicateSlotCount);
        Assert.Equal(0, notice.Pvp.DuplicateSlotCount);
        Assert.Single(notice.Pve.Entries);
        Assert.Single(notice.Pvp.Entries);
    }

    [Fact]
    public void V5_duplicates_are_counted_in_the_pvp_block_independently()
    {
        SkillInfoNotice notice = ParseOk(Packet(Block(0, E(7, 141, 1)), Block(0, E(3, 142, 1), E(3, 143, 1))));

        Assert.Equal(0, notice.Pve.DuplicateSlotCount);
        Assert.Equal(1, notice.Pvp.DuplicateSlotCount);
        Assert.Equal(143, notice.Pvp.Entries.Single().SkillId);
    }

    [Fact]
    public void V5_level_zero_is_kept_and_counted()
    {
        byte[] pve = Block(0, E(0, 151, 0), E(1, 152, 3), E(2, 153, 0));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(3, block.Entries.Count);
        Assert.Equal(2, block.ZeroLevelCount);
        Assert.Equal(0, block.MinLevel);
        Assert.Equal(3, block.MaxLevel);
        Assert.Equal(0, block.Entries[0].Level);
    }

    [Fact]
    public void V5_extra_trailing_bytes_are_counted_not_rejected()
    {
        byte[] body = Packet(Block(5, E(0, 161, 1)), Block(5, E(0, 161, 1)));
        byte[] padded = body.Concat(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }).ToArray();

        Assert.Equal(0, ParseOk(body).TrailingByteCount);
        Assert.Equal(10, ParseOk(padded).TrailingByteCount);
    }

    [Fact]
    public void V5_all_tolerances_can_happen_together_in_one_packet()
    {
        byte[] pve = Block(9, E(204, 171, 0), E(204, 172, 0), E(5, 173, 4, 6), E(138, 201, 1));
        byte[] body = Packet(pve, Block(9), 0, 0, 1, 2, 3, 4, 5, 6);
        SkillInfoNotice notice = ParseOk(body);

        SkillTreeBlock block = notice.Pve;
        Assert.Equal(4, block.DeclaredCount);
        Assert.Equal(3, block.Entries.Count);
        Assert.Equal(1, block.DuplicateSlotCount);
        Assert.Equal(1, block.OutOfRangeSlotCount);
        Assert.Equal(1, block.ZeroLevelCount);
        Assert.Equal(1, block.GuildEntryCount);
        Assert.Equal(1, block.MainRowEntryCount);
        Assert.Equal(6, notice.TrailingByteCount);
    }

    // ---------- 不设限:等级与指令字节 ----------

    [Fact]
    public void Level_has_no_cap_and_is_stored_as_is()
    {
        byte[] pve = Block(0, E(0, 181, 255), E(1, 182, 101), E(2, 183, 100));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(new[] { 255, 101, 100 }, block.Entries.Select(e => (int)e.Level).ToArray());
        Assert.Equal(255, block.MaxLevel);
        Assert.Equal(100, block.MinLevel);
    }

    [Fact]
    public void Command_byte_count_is_not_capped_at_five_when_the_bytes_are_there()
    {
        int[] keys = Enumerable.Range(0, 200).Select(i => i + 1).ToArray();
        SkillInfoEntry entry = ParseOk(Packet(Block(0, E(0, 191, 1, keys)), Block(0))).Pve.Entries.Single();

        Assert.Equal(200, entry.CommandKeys.Count);
        Assert.Equal(keys.Select(k => (byte)k).ToArray(), entry.CommandKeys.ToArray());
    }

    [Fact]
    public void Command_bytes_are_not_interpreted_not_even_the_value_seven_or_eight()
    {
        // 服务端把指令单元的 7 改写成 8(T-D §3.1);这里只存取,7 与 8 都原样保留
        byte[] pve = Block(0, E(0, 201, 1, 7), E(1, 202, 1, 8), E(2, 203, 1, 0, 255));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        Assert.Equal(new byte[] { 7 }, block.Entries[0].CommandKeys.ToArray());
        Assert.Equal(new byte[] { 8 }, block.Entries[1].CommandKeys.ToArray());
        Assert.Equal(new byte[] { 0, 255 }, block.Entries[2].CommandKeys.ToArray());
    }

    // ---------- 查询 ----------

    [Fact]
    public void FindBySlot_returns_the_entry_of_that_slot_or_null()
    {
        SkillTreeBlock block = ParseOk(Packet(Block(0, E(3, 211, 1), E(198, 212, 2)), Block(0))).Pve;

        Assert.Equal(211, block.FindBySlot(3).SkillId);
        Assert.Equal(212, block.FindBySlot(198).SkillId);
        Assert.Null(block.FindBySlot(4));
        Assert.Null(block.FindBySlot(-1));
        Assert.Null(block.FindBySlot(256));
    }

    // ---------- 只读性与独立性 ----------

    [Fact]
    public void Notice_does_not_alias_the_input_payload()
    {
        byte[] payload = Packet(Block(5, E(0, 221, 1, 4)), Block(5, E(0, 221, 1, 4)));
        SkillInfoNotice notice = ParseOk(payload);

        Array.Clear(payload, 0, payload.Length);

        Assert.Equal(5, notice.PveRemainSp);
        Assert.Equal(221, notice.Pve.Entries[0].SkillId);
        Assert.Equal(new byte[] { 4 }, notice.Pve.Entries[0].CommandKeys.ToArray());
    }

    [Fact]
    public void Entry_lists_and_command_key_lists_are_read_only()
    {
        SkillInfoNotice notice = ParseOk(Packet(Block(0, E(0, 231, 1, 4)), Block(0)));

        Assert.Throws<NotSupportedException>(() => ((IList<SkillInfoEntry>)notice.Pve.Entries).Add(null));
        Assert.Throws<NotSupportedException>(() => ((IList<SkillInfoEntry>)notice.Pve.Entries)[0] = null);
        Assert.Throws<NotSupportedException>(() => ((IList<byte>)notice.Pve.Entries[0].CommandKeys)[0] = 9);
        Assert.Throws<NotSupportedException>(() => ((IList<byte>)notice.Pve.Entries[0].CommandKeys).Add(9));
    }

    [Fact]
    public void Parsing_twice_gives_equal_results_and_does_not_touch_the_input()
    {
        byte[] payload = V1Payload();
        byte[] before = (byte[])payload.Clone();

        SkillInfoNotice first = ParseOk(payload);
        SkillInfoNotice second = ParseOk(payload);

        Assert.Equal(before, payload);
        Assert.True(first.Pve.SameEntriesAs(second.Pve));
        Assert.True(first.Pvp.SameEntriesAs(second.Pvp));
        Assert.Equal(first.TrailingByteCount, second.TrailingByteCount);
    }

    [Fact]
    public void Block_invariants_hold_for_the_mixed_packet()
    {
        byte[] pve = Block(9, E(204, 241, 0), E(204, 242, 0), E(5, 243, 4, 6), E(138, 201, 1), E(198, 244, 255), E(139, 202, 1), E(5, 245, 9));
        SkillTreeBlock block = ParseOk(Packet(pve, Block(0))).Pve;

        AssertInvariants(block);
        Assert.Equal(7, block.DeclaredCount);
        Assert.Equal(2, block.DuplicateSlotCount);
        Assert.Equal(5, block.Entries.Count);
    }

    // ---------- 乱序输入:不抛、不越界(固定种子,可复现) ----------

    [Fact]
    public void Random_garbage_never_throws_and_always_returns_a_consistent_result()
    {
        Random random = new Random(20261127);
        for (int round = 0; round < 3000; round++)
        {
            byte[] payload = new byte[random.Next(0, 320)];
            random.NextBytes(payload);
            // 一半的轮次把第一个树块的个数与第一个条目的指令字节个数改成小值,让解析走得更深
            if (round % 2 == 0 && payload.Length > 8)
            {
                payload[2] = (byte)random.Next(0, 6);
                payload[6] = (byte)random.Next(0, 4);
            }
            AssertConsistent(payload);
        }
    }

    [Fact]
    public void Single_and_double_byte_corruptions_of_a_valid_packet_never_throw()
    {
        byte[] valid = V1Payload();
        Random random = new Random(1127);
        for (int round = 0; round < 3000; round++)
        {
            byte[] payload = (byte[])valid.Clone();
            int flips = random.Next(1, 4);
            for (int i = 0; i < flips; i++)
            {
                payload[random.Next(payload.Length)] = (byte)random.Next(256);
            }
            int cut = random.Next(0, 3) == 0 ? random.Next(payload.Length + 1) : payload.Length;
            AssertConsistent(payload.Take(cut).ToArray());
        }
    }

    [Fact]
    public void Every_declared_count_from_0_to_255_is_handled_without_throwing()
    {
        // 正文只放两个条目加一个空 PvP 块与两个 u16(共 15 字节):n0 取遍 0..255,不论成败结果都必须自洽;
        // n0 = 2 恰好吻合;n0 ≥ 3 时按顺序读条目,第 4 个条目起或之后的特殊技能点必然不够字节,一律畸形
        byte[] entries = E(0, 1, 1).Concat(E(1, 2, 1)).ToArray();
        for (int declared = 0; declared <= 255; declared++)
        {
            byte[] payload = new NoticePayloadBuilder().U16(1).U8(declared).Raw(entries).U16(1).U8(0).U16(0).U16(0).ToArray();
            AssertConsistent(payload);
            if (declared == 2)
            {
                SkillInfoNotice notice = ParseOk(payload);
                Assert.Equal(2, notice.Pve.Entries.Count);
                Assert.Empty(notice.Pvp.Entries);
                Assert.Equal(0, notice.TrailingByteCount);
            }
            else if (declared >= 3)
            {
                AssertMalformed(payload);
            }
        }
    }

    // ---------- 校验辅助(用字面量区间,不引用产品常量) ----------

    private static void AssertConsistent(byte[] payload)
    {
        bool ok = SkillInfoParser.TryParse(payload, out SkillInfoNotice notice, out SkillInfoParseStatus status);
        if (!ok)
        {
            Assert.Null(notice);
            Assert.Equal(SkillInfoParseStatus.Malformed, status);
            return;
        }
        Assert.NotNull(notice);
        Assert.Equal(SkillInfoParseStatus.Ok, status);
        Assert.InRange(notice.TrailingByteCount, 0, payload.Length);
        AssertInvariants(notice.Pve);
        AssertInvariants(notice.Pvp);
    }

    private static void AssertInvariants(SkillTreeBlock block)
    {
        Assert.Equal(block.DeclaredCount - block.DuplicateSlotCount, block.Entries.Count);
        Assert.Equal(block.Entries.Count, block.Entries.Select(e => e.Slot).Distinct().Count());
        Assert.Equal(block.Entries.Count(e => e.Slot >= 138 && e.Slot <= 149), block.GuildEntryCount);
        Assert.Equal(block.Entries.Count(e => e.Slot >= 204), block.OutOfRangeSlotCount);
        Assert.Equal(block.Entries.Count(e => e.Level == 0), block.ZeroLevelCount);
        Assert.Equal(block.Entries.Count(e => e.Slot <= 5), block.MainRowEntryCount);
        Assert.Equal(block.Entries.Count(e => e.Slot >= 198 && e.Slot <= 203), block.ExtensionRowEntryCount);
        if (block.Entries.Count == 0)
        {
            Assert.Null(block.MinLevel);
            Assert.Null(block.MaxLevel);
        }
        else
        {
            Assert.Equal(block.Entries.Min(e => (int)e.Level), block.MinLevel);
            Assert.Equal(block.Entries.Max(e => (int)e.Level), block.MaxLevel);
        }
    }
}
