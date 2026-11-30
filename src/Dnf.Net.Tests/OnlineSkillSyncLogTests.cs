using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.SkillWire;

namespace Dnf.Net.Tests;

/// <summary>
/// <see cref="OnlineSkillSyncLog.FormatProbeLine"/>(探针 <c>PROBE_SKILLS</c> 行)整行逐字断言:无值 / 空 / V1 样本 / 互不相同的计数(防串字段)/ 读不通与没收到的区分 /
/// 指令字节直方图的格式 / 快捷键表的相同与不同项数。期望的整行都写成字面量,旁边注明每个数从哪来。全是合成值,不含任何真实数据。
/// </summary>
public sealed class OnlineSkillSyncLogTests
{
    private const string AbsentLine =
        "PROBE_SKILLS seen=0 n0=- n1=- quickUsed=- extUsed=- levelMin=- levelMax=- treesEqual=- guildEntries=- malformed=0 keyByteHist=- outcome=NotReceived "
        + "dup=- outOfRange=- zeroLevel=- tailBytes=- hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-";

    private static SkillSyncSnapshot Skills(params DecodedFrame[] frames)
    {
        return SkillSyncParser.Parse(frames);
    }

    private static DecodedFrame HotkeyFrame(ushort[] table, int type = 0)
    {
        return ItemWire.FrameOf(ItemWire.ClassNoti, 452, HotkeyWire.Body(type, table));
    }

    private static ItemSyncSnapshot ItemsWithHotkeys(ushort[] table, int type = 0)
    {
        return ItemSyncParser.Parse(new[] { HotkeyFrame(table, type) });
    }

    private static string Line(SkillSyncSnapshot skills, ItemSyncSnapshot items = null)
    {
        return OnlineSkillSyncLog.FormatProbeLine(skills, items);
    }

    // ======== 没有值 ========

    [Fact]
    public void Nothing_at_all_gives_the_same_shaped_line_with_dashes()
    {
        Assert.Equal(AbsentLine, Line(null));
        Assert.Equal(AbsentLine, Line(null, null));
        Assert.Equal(AbsentLine, Line(SkillSyncSnapshot.Empty, ItemSyncParser.Parse(Array.Empty<DecodedFrame>())));
    }

    [Fact]
    public void The_prefix_constant_is_the_line_start()
    {
        Assert.Equal("PROBE_SKILLS", OnlineSkillSyncLog.ProbePrefix);
        Assert.StartsWith("PROBE_SKILLS ", Line(null));
    }

    [Fact]
    public void Frames_without_a_0_19_are_NotReceived_with_seen_zero()
    {
        SkillSyncSnapshot skills = Skills(ItemWire.FrameOf(ItemWire.ClassNoti, 900, new byte[8]));

        Assert.Equal(AbsentLine, Line(skills));
    }

    [Fact]
    public void A_0_19_that_cannot_be_read_is_ParseFailed_not_NotReceived()
    {
        SkillSyncSnapshot skills = Skills(Noti19Raw(BrokenBody()), Noti19Raw(BrokenBody()));

        Assert.Equal(
            "PROBE_SKILLS seen=2 n0=- n1=- quickUsed=- extUsed=- levelMin=- levelMax=- treesEqual=- guildEntries=- malformed=2 keyByteHist=- outcome=ParseFailed "
            + "dup=- outOfRange=- zeroLevel=- tailBytes=- hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    // ======== V1 样本 ========

    [Fact]
    public void V1_sample_gives_eight_and_eight_three_quick_cells_and_the_two_command_bytes()
    {
        SkillSyncSnapshot skills = Skills(Noti19(V1Body()));

        // n0 = n1 = 8;快捷格 0..2 有技能 → quickUsed = 3;扩展行没有;等级 1..7;两棵树相同;指令字节:槽 0、1 各一个 04,槽 2 一个 06;包尾 4 字节
        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=8 n1=8 quickUsed=3 extUsed=0 levelMin=1 levelMax=7 treesEqual=1 guildEntries=0 malformed=0 keyByteHist=04:2,06:1 outcome=Parsed "
            + "dup=0 outOfRange=0 zeroLevel=0 tailBytes=4 hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    // ======== 互不相同的计数:防串字段 ========

    private static byte[] DistinctBody(int tailExtra)
    {
        byte[][] pve =
        {
            Entry(0, 101, 3, 4, 4, 6), Entry(1, 102, 4, 6), Entry(2, 103, 5, 0x0a), Entry(3, 104, 6), Entry(4, 105, 9),        // 主行 5 个
            Entry(198, 106, 2), Entry(199, 107, 7),                                                                              // 扩展行 2 个
            Entry(138, 108, 8), Entry(139, 109, 8), Entry(140, 110, 8),                                                          // 公会区 3 个
            Entry(10, 111, 0), Entry(11, 112, 0), Entry(12, 113, 0),                                                             // 等级 0 三个
            Entry(204, 114, 1), Entry(250, 115, 1),                                                                              // 槽号越界两个
            Entry(30, 116, 200, 7, 7, 7),                                                                                        // 槽 30 先出现的(被顶掉,等级 200 不该出现)
            Entry(30, 117, 13, 0xff, 0x0a, 0x0a),                                                                                // 槽 30 后出现的(留下)
        };
        byte[][] pvp =
        {
            Entry(60, 120, 1, 9, 9, 9, 9), Entry(60, 121, 1, 9), Entry(60, 122, 1, 9), Entry(60, 123, 1, 9),                       // 槽 60 四次:顶掉 3 个
            Entry(204, 124, 1), Entry(205, 125, 1), Entry(206, 126, 1), Entry(207, 127, 1),                                       // 越界 4 个
            Entry(70, 128, 0), Entry(71, 129, 0), Entry(72, 130, 0), Entry(73, 131, 0),                                           // 等级 0 四个
            Entry(80, 132, 2), Entry(81, 133, 2),
        };
        byte[] body = Body(Block(60, pve), Block(61, pvp));
        return tailExtra == 0 ? body : body.Concat(new byte[tailExtra]).ToArray();
    }

    [Fact]
    public void Every_field_comes_from_the_right_source_with_distinct_numbers()
    {
        // PvE:留下 16 条(声明 17,槽 30 重复 1 次),主行占用 5,扩展行 2,公会区 3,等级最小 0 最大 13(后出现的槽 30 等级 13 顶掉了等级 200),越界 2,等级 0 共 3,重复 1
        // PvP:留下 11 条(声明 14,槽 60 重复 3 次),越界 4,等级 0 共 4;合计:重复 1+3=4,越界 2+4=6,等级 0 共 3+4=7;
        // 指令字节只数 PvE 留下的条目:04:2(槽 0)、06:2(槽 0、1)、0a:3(槽 2 与后出现的槽 30 的两个)、ff:1;被顶掉的槽 30 的 07 与 PvP 的 09 都不该出现;包尾 9 字节
        SkillSyncSnapshot skills = Skills(Noti19Raw(DistinctBody(tailExtra: 9)));

        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=16 n1=11 quickUsed=5 extUsed=2 levelMin=0 levelMax=13 treesEqual=0 guildEntries=3 malformed=0 keyByteHist=04:2,06:2,0a:3,ff:1 outcome=Parsed "
            + "dup=4 outOfRange=6 zeroLevel=7 tailBytes=9 hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    [Fact]
    public void The_last_parsed_0_19_wins_and_a_malformed_one_only_adds_to_the_counters()
    {
        SkillSyncSnapshot skills = Skills(Noti19(V1Body()), Noti19Raw(BrokenBody()), Noti19Raw(DistinctBody(tailExtra: 9)), Noti19Raw(BrokenBody()));

        // 4 个 0/19:2 个读通、2 个读不通;留下的是最后一个读通的(互不相同的那一份)
        Assert.Equal(
            "PROBE_SKILLS seen=4 n0=16 n1=11 quickUsed=5 extUsed=2 levelMin=0 levelMax=13 treesEqual=0 guildEntries=3 malformed=2 keyByteHist=04:2,06:2,0a:3,ff:1 outcome=Parsed "
            + "dup=4 outOfRange=6 zeroLevel=7 tailBytes=9 hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    // ======== 小处 ========

    [Fact]
    public void An_empty_pve_block_prints_zeros_but_dashes_for_the_levels_and_the_histogram()
    {
        SkillSyncSnapshot skills = Skills(Noti19(Body(Block(0), Block(0))));

        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=0 n1=0 quickUsed=0 extUsed=0 levelMin=- levelMax=- treesEqual=1 guildEntries=0 malformed=0 keyByteHist=- outcome=Parsed "
            + "dup=0 outOfRange=0 zeroLevel=0 tailBytes=4 hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    [Fact]
    public void A_single_entry_gives_equal_level_bounds_and_a_dash_histogram_when_it_has_no_command_bytes()
    {
        SkillSyncSnapshot skills = Skills(Noti19(Body(Block(0, Entry(3, 101, 42)), Block(0))));

        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=1 n1=0 quickUsed=1 extUsed=0 levelMin=42 levelMax=42 treesEqual=0 guildEntries=0 malformed=0 keyByteHist=- outcome=Parsed "
            + "dup=0 outOfRange=0 zeroLevel=0 tailBytes=4 hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            Line(skills));
    }

    [Fact]
    public void The_histogram_has_the_documented_shape_two_hex_digits_ascending_and_decimal_counts()
    {
        // T-D 报告里的例子:04 出现 12 次、06 出现 3 次 → "04:12,06:3"
        var entries = new List<byte[]>();
        for (int i = 0; i < 12; i++)
        {
            entries.Add(Entry(i, 100 + i, 1, 4));
        }
        for (int i = 12; i < 15; i++)
        {
            entries.Add(Entry(i, 100 + i, 1, 6));
        }
        SkillSyncSnapshot skills = Skills(Noti19(Body(Block(0, entries.ToArray()), Block(0))));

        Assert.Contains(" keyByteHist=04:12,06:3 ", Line(skills));
        Assert.Contains(" quickUsed=6 ", Line(skills));            // 槽 0..14 里主行只有 0..5
    }

    [Fact]
    public void The_histogram_pads_small_values_lowercases_hex_and_sorts_by_value()
    {
        // 取值 0x00、0x0f、0x10、0xab、0xff 各一次,线上顺序故意乱
        SkillSyncSnapshot skills = Skills(Noti19(Body(Block(0, Entry(0, 101, 1, 0xff, 0x10), Entry(1, 102, 1, 0x00, 0xab, 0x0f)), Block(0))));

        Assert.Contains(" keyByteHist=00:1,0f:1,10:1,ab:1,ff:1 ", Line(skills));
    }

    [Fact]
    public void A_count_of_ten_or_more_is_written_in_decimal_not_hex()
    {
        var entries = new List<byte[]>();
        for (int i = 0; i < 26; i++)
        {
            entries.Add(Entry(i, 100 + i, 1, 0x20));
        }
        SkillSyncSnapshot skills = Skills(Noti19(Body(Block(0, entries.ToArray()), Block(0))));

        Assert.Contains(" keyByteHist=20:26 ", Line(skills));
    }

    [Fact]
    public void Only_the_pve_block_feeds_the_per_block_fields()
    {
        // PvE 只有一个槽 5 的技能(等级 3,指令字节 04);PvP 有扩展行、公会区与别的指令字节:不该进 PvE 的字段
        byte[] pve = Block(0, Entry(5, 101, 3, 4));
        byte[] pvp = Block(0, Entry(198, 102, 9, 0x77), Entry(138, 103, 8));
        SkillSyncSnapshot skills = Skills(Noti19(Body(pve, pvp)));

        string line = Line(skills);
        Assert.Contains(" n0=1 n1=2 quickUsed=1 extUsed=0 levelMin=3 levelMax=3 treesEqual=0 guildEntries=0 ", line);
        Assert.Contains(" keyByteHist=04:1 ", line);
    }

    // ======== 快捷键表(0/452) ========

    [Fact]
    public void The_untouched_sample_table_is_twenty_same_zero_different_with_seventy_four_unbound()
    {
        // V6 的样本表只含 20 个有逐项证据的功能号,其余 74 项读作未绑定
        string line = Line(null, ItemsWithHotkeys(HotkeyWire.SampleTable()));

        Assert.Equal(
            "PROBE_SKILLS seen=0 n0=- n1=- quickUsed=- extUsed=- levelMin=- levelMax=- treesEqual=- guildEntries=- malformed=0 keyByteHist=- outcome=NotReceived "
            + "dup=- outOfRange=- zeroLevel=- tailBytes=- hkType=0 hkItems=94 hkSame=20 hkDiff=0 hkUnbound=74",
            line);
    }

    [Fact]
    public void A_changed_table_reports_the_same_and_different_counts_the_type_and_the_unbound_count_separately()
    {
        ushort[] table = HotkeyWire.SampleTable();
        table[21] = 0x20;          // 功能 21 改成别的键:不同
        table[30] = 0xFFFF;        // 功能 30 清成空:不同(读作空,不算未绑定)
        table[50] = 0x10;          // 一个原本未绑定的功能绑上了键:未绑定少一个
        SkillSyncSnapshot skills = Skills(Noti19(V1Body()));

        string line = Line(skills, ItemsWithHotkeys(table, type: 1));

        Assert.EndsWith(" hkType=1 hkItems=94 hkSame=18 hkDiff=2 hkUnbound=73", line);
        Assert.Contains(" n0=8 n1=8 ", line);            // 技能字段不受快捷键表影响
    }

    [Fact]
    public void A_table_changed_outside_the_twenty_known_functions_does_not_count_as_different()
    {
        ushort[] table = HotkeyWire.SampleTable();
        table[60] = 0x31;

        Assert.EndsWith(" hkType=0 hkItems=94 hkSame=20 hkDiff=0 hkUnbound=73", Line(null, ItemsWithHotkeys(table)));
    }

    [Fact]
    public void Items_without_a_0_452_leave_the_hotkey_fields_absent()
    {
        ItemSyncSnapshot noHotkeys = ItemSyncParser.Parse(new[] { ItemWire.FrameOf(ItemWire.ClassNoti, 900, new byte[8]) });

        Assert.Equal(AbsentLine, Line(null, noHotkeys));
    }

    [Fact]
    public void The_line_is_a_single_line_of_space_separated_key_value_tokens()
    {
        string line = Line(Skills(Noti19Raw(DistinctBody(tailExtra: 9))), ItemsWithHotkeys(HotkeyWire.SampleTable()));

        Assert.DoesNotContain("\n", line);
        Assert.DoesNotContain("\r", line);
        string[] tokens = line.Split(' ');
        Assert.Equal("PROBE_SKILLS", tokens[0]);
        Assert.Equal(21, tokens.Length - 1);
        foreach (string token in tokens.Skip(1))
        {
            Assert.Matches("^[A-Za-z0-9]+=[A-Za-z0-9:,\\-]+$", token);
        }
    }
}
