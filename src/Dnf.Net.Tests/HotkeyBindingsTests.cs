using Dnf.Net.Session;
using static Dnf.Net.Tests.HotkeyWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 0/452 的语义层 <see cref="HotkeyBindings"/>:下标 = 功能号、值 = 键码 id、0xFFFF 读作 0x5E(空)、不小于 0x86 读作 0x86(未绑定);
/// 快捷格序号 + 20 = 功能号;T-D 报告 V6。夹具是手工拼的表,经真实的 <see cref="HotkeyOptionParser"/> 解出来,期望值是字面量。
/// </summary>
public sealed class HotkeyBindingsTests
{
    // ---------- V6 ----------

    [Fact]
    public void V6_sample_table_gives_the_documented_key_ids_for_skill_extension_and_item_quick_functions()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        Assert.Equal(0x50, bindings.KeyIdOf(6));                       // 技能 = Z
        Assert.Equal(0x0D, bindings.KeyIdOf(7));                       // 技能 2 = 空格
        Assert.Equal(new[] { 0x37, 0x49, 0x3a, 0x3c, 0x3d, 0x3e },     // A S D F G H
            Enumerable.Range(20, 6).Select(bindings.KeyIdOf).ToArray());
        Assert.Equal(new[] { 0x47, 0x4d, 0x3b, 0x48, 0x4a, 0x4f },     // Q W E R T Y
            Enumerable.Range(26, 6).Select(bindings.KeyIdOf).ToArray());
        Assert.Equal(new[] { 46, 47, 48, 49, 50, 51 },                  // 1 2 3 4 5 6
            Enumerable.Range(32, 6).Select(bindings.KeyIdOf).ToArray());
    }

    [Fact]
    public void V6_labels_of_the_sample_quick_functions_read_as_the_default_keys()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        Assert.Equal("Z", bindings.LabelOf(6));
        Assert.Equal("Space", bindings.LabelOf(7));
        Assert.Equal("ASDFGH", string.Concat(Enumerable.Range(20, 6).Select(bindings.LabelOf)));
        Assert.Equal("QWERTY", string.Concat(Enumerable.Range(26, 6).Select(bindings.LabelOf)));
        Assert.Equal("123456", string.Concat(Enumerable.Range(32, 6).Select(bindings.LabelOf)));
        Assert.Null(bindings.LabelOf(0));      // 0x86 没有标签
    }

    [Fact]
    public void V6_0xFFFF_reads_as_empty_0x5E_and_has_no_label()
    {
        ushort[] table = SampleTable();
        table[6] = Empty;

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(0x5E, bindings.KeyIdOf(6));
        Assert.Null(bindings.LabelOf(6));      // 0x5E 不在已核对的键码表里
    }

    // ---------- 读作 ----------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(0x50, 0x50)]
    [InlineData(0x5E, 0x5E)]
    [InlineData(0x85, 0x85)]
    [InlineData(0x86, 0x86)]
    [InlineData(0x87, 0x86)]
    [InlineData(0x100, 0x86)]
    [InlineData(0x7FFF, 0x86)]
    [InlineData(0xFFFE, 0x86)]
    [InlineData(0xFFFF, 0x5E)]
    public void Raw_values_read_as_the_client_reads_them(int raw, int expected)
    {
        Assert.Equal(expected, HotkeyBindings.NormalizeKeyId((ushort)raw));

        ushort[] table = SampleTable();
        table[40] = (ushort)raw;
        Assert.Equal(expected, Bindings(table).KeyIdOf(40));
    }

    [Fact]
    public void Functions_outside_the_table_read_as_unbound()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        Assert.Equal(94, bindings.Count);
        Assert.Equal(0x86, bindings.KeyIdOf(-1));
        Assert.Equal(0x86, bindings.KeyIdOf(94));
        Assert.Equal(0x86, bindings.KeyIdOf(95));
        Assert.Equal(0x86, bindings.KeyIdOf(int.MinValue));
        Assert.Equal(0x86, bindings.KeyIdOf(int.MaxValue));
        Assert.Equal(51, bindings.KeyIdOf(37));      // 表内最后一个有键的功能号(物品快捷键 6 = "6")
    }

    [Fact]
    public void The_first_and_last_table_entries_are_addressable()
    {
        ushort[] table = SampleTable();
        table[0] = 0x11;
        table[93] = 0x22;

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(0x11, bindings.KeyIdOf(0));
        Assert.Equal(0x22, bindings.KeyIdOf(93));
    }

    [Fact]
    public void A_short_table_only_answers_for_the_entries_it_has()
    {
        // 解析器给的表恒为 94 项;语义层对更短的表(内部构造)也不越界
        var notice = new HotkeyOptionNotice(0, new ushort[] { 0x10, 0x11, 0xFFFF }, 0);

        HotkeyBindings bindings = HotkeyBindings.From(notice);

        Assert.Equal(3, bindings.Count);
        Assert.Equal(0x10, bindings.KeyIdOf(0));
        Assert.Equal(0x5E, bindings.KeyIdOf(2));
        Assert.Equal(0x86, bindings.KeyIdOf(3));
        Assert.Equal(0x86, bindings.KeyIdOfQuickCell(0));
    }

    [Fact]
    public void An_empty_table_answers_unbound_for_everything()
    {
        HotkeyBindings bindings = HotkeyBindings.From(new HotkeyOptionNotice(0, new ushort[0], 0));

        Assert.Equal(0, bindings.Count);
        Assert.Equal(0x86, bindings.KeyIdOf(0));
        Assert.Equal(0, bindings.UnboundCount);
        Assert.Equal(0, bindings.EmptyCount);
    }

    // ---------- 建立与类型 ----------

    [Fact]
    public void From_null_is_null()
    {
        Assert.Null(HotkeyBindings.From(null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(255)]
    public void Type_byte_is_carried_through(int type)
    {
        Assert.Equal(type, Bindings(SampleTable(), type).Type);
    }

    [Fact]
    public void The_bindings_are_a_copy_so_later_changes_to_the_notice_array_do_not_show_through()
    {
        ushort[] raw = SampleTable();
        var notice = new HotkeyOptionNotice(0, raw, 0);
        HotkeyBindings bindings = HotkeyBindings.From(notice);

        raw[6] = 0x11;

        Assert.Equal(0x50, bindings.KeyIdOf(6));
    }

    // ---------- 快捷格与功能号 ----------

    [Theory]
    [InlineData(0, 20)]
    [InlineData(5, 25)]
    [InlineData(6, 26)]
    [InlineData(11, 31)]
    [InlineData(-1, -1)]
    [InlineData(12, -1)]
    [InlineData(int.MinValue, -1)]
    [InlineData(int.MaxValue, -1)]
    public void Quick_cell_plus_20_is_the_function_number(int quickCell, int function)
    {
        Assert.Equal(function, HotkeyBindings.FunctionOfQuickCell(quickCell));
    }

    [Fact]
    public void Quick_cells_0_to_11_read_the_skill_then_extension_functions()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        Assert.Equal(
            new[] { 0x37, 0x49, 0x3a, 0x3c, 0x3d, 0x3e, 0x47, 0x4d, 0x3b, 0x48, 0x4a, 0x4f },
            Enumerable.Range(0, 12).Select(bindings.KeyIdOfQuickCell).ToArray());
        Assert.Equal(0x86, bindings.KeyIdOfQuickCell(-1));
        Assert.Equal(0x86, bindings.KeyIdOfQuickCell(12));
    }

    [Fact]
    public void Skill_slots_map_to_keys_the_way_the_original_labels_them_slot_plus_20_and_slot_minus_172()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        // 槽 0..5 取功能号 20 + 槽;槽 198..203 取 槽 − 172(26..31)
        Assert.Equal(0x37, bindings.KeyIdOfSkillSlot(0));
        Assert.Equal(0x3e, bindings.KeyIdOfSkillSlot(5));
        Assert.Equal(0x47, bindings.KeyIdOfSkillSlot(198));
        Assert.Equal(0x4f, bindings.KeyIdOfSkillSlot(203));
        // 不是快捷格的槽没有键
        Assert.Equal(0x86, bindings.KeyIdOfSkillSlot(6));
        Assert.Equal(0x86, bindings.KeyIdOfSkillSlot(138));
        Assert.Equal(0x86, bindings.KeyIdOfSkillSlot(197));
        Assert.Equal(0x86, bindings.KeyIdOfSkillSlot(204));
        Assert.Equal(0x86, bindings.KeyIdOfSkillSlot(-1));
    }

    [Fact]
    public void Item_quick_keys_0_to_5_read_functions_32_to_37()
    {
        HotkeyBindings bindings = Bindings(SampleTable());

        Assert.Equal(new[] { 46, 47, 48, 49, 50, 51 },
            Enumerable.Range(0, 6).Select(bindings.KeyIdOfItemQuick).ToArray());
        Assert.Equal(0x86, bindings.KeyIdOfItemQuick(-1));
        Assert.Equal(0x86, bindings.KeyIdOfItemQuick(6));
    }

    [Fact]
    public void A_rebound_key_is_read_from_the_function_it_was_rebound_on()
    {
        ushort[] table = SampleTable();
        table[21] = 0x40;       // 技能快捷键 2 改到别的键
        table[26] = Empty;      // 扩展技能快捷键 1 清空

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(0x40, bindings.KeyIdOfQuickCell(1));
        Assert.Equal(0x40, bindings.KeyIdOfSkillSlot(1));
        Assert.Equal(0x5E, bindings.KeyIdOfQuickCell(6));
        Assert.Equal(0x5E, bindings.KeyIdOfSkillSlot(198));
        Assert.Equal(0x37, bindings.KeyIdOfQuickCell(0));   // 邻格不受影响
    }

    [Fact]
    public void Item_quick_cell_6_is_outside_the_row_even_when_function_38_is_bound()
    {
        // 物品快捷键只有 6 个(功能号 32..37);序号 6 换算出的功能号 38 在表里,可它不是物品快捷键,不能读出它的键
        ushort[] table = SampleTable();
        table[38] = 0x20;

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(0x20, bindings.KeyIdOf(38));
        Assert.Equal(0x86, bindings.KeyIdOfItemQuick(6));
        Assert.Equal(51, bindings.KeyIdOfItemQuick(5));
    }

    // ---------- 公开常量 ----------

    [Fact]
    public void The_public_constants_are_the_report_values_and_agree_with_the_function_arithmetic()
    {
        Assert.Equal(94, HotkeyBindings.FunctionCount);
        Assert.Equal(6, HotkeyBindings.SkillFunction);
        Assert.Equal(7, HotkeyBindings.Skill2Function);
        Assert.Equal(20, HotkeyBindings.SkillQuickFunctionFirst);
        Assert.Equal(26, HotkeyBindings.ExtensionQuickFunctionFirst);
        Assert.Equal(32, HotkeyBindings.ItemQuickFunctionFirst);
        Assert.Equal(6, HotkeyBindings.QuickCellsPerRow);
        Assert.Equal(12, HotkeyBindings.SkillQuickCellCount);
        Assert.Equal(0xFFFF, (int)HotkeyBindings.RawEmpty);
        Assert.Equal(0x5E, HotkeyBindings.EmptyKeyId);
        Assert.Equal(0x86, HotkeyBindings.UnboundKeyId);

        // 与"快捷格序号 + 20 = 功能号"互相一致:主行第一格、扩展行第一格(序号 6)、最后一格(序号 11)
        Assert.Equal(HotkeyBindings.SkillQuickFunctionFirst, HotkeyBindings.FunctionOfQuickCell(0));
        Assert.Equal(HotkeyBindings.ExtensionQuickFunctionFirst, HotkeyBindings.FunctionOfQuickCell(HotkeyBindings.QuickCellsPerRow));
        Assert.Equal(HotkeyBindings.ItemQuickFunctionFirst - 1, HotkeyBindings.FunctionOfQuickCell(HotkeyBindings.SkillQuickCellCount - 1));

        // 用常量去读样本表,读到的就是报告里的键
        HotkeyBindings bindings = Bindings(SampleTable());
        Assert.Equal(0x50, bindings.KeyIdOf(HotkeyBindings.SkillFunction));
        Assert.Equal(0x0D, bindings.KeyIdOf(HotkeyBindings.Skill2Function));
        Assert.Equal(0x37, bindings.KeyIdOf(HotkeyBindings.SkillQuickFunctionFirst));
        Assert.Equal(0x47, bindings.KeyIdOf(HotkeyBindings.ExtensionQuickFunctionFirst));
        Assert.Equal(46, bindings.KeyIdOf(HotkeyBindings.ItemQuickFunctionFirst));
        Assert.Equal(HotkeyBindings.EmptyKeyId, HotkeyBindings.NormalizeKeyId(HotkeyBindings.RawEmpty));
        Assert.Equal(HotkeyBindings.UnboundKeyId, HotkeyBindings.NormalizeKeyId((ushort)HotkeyBindings.UnboundKeyId));
    }

    // ---------- 计数 ----------

    [Fact]
    public void Unbound_and_empty_counts_follow_the_reading_rules()
    {
        // 样本表:20 项有键,其余 74 项 0x86
        Assert.Equal(74, Bindings(SampleTable()).UnboundCount);
        Assert.Equal(0, Bindings(SampleTable()).EmptyCount);

        ushort[] table = SampleTable();
        table[0] = Empty;           // 空
        table[1] = Empty;           // 空
        table[2] = 0x87;            // 读作 0x86
        table[3] = 0xFFFE;          // 读作 0x86
        table[6] = 0x11;            // 有键,原来也有键
        table[20] = Unbound;        // 有键 -> 未绑定

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(2, bindings.EmptyCount);
        // 原来 74 项 0x86:下标 0、1 变成空(-2),2、3 仍读作 0x86,新增下标 20 读作 0x86(+1)
        Assert.Equal(74 - 2 + 1, bindings.UnboundCount);
    }

    [Fact]
    public void Empty_is_not_counted_as_unbound_and_unbound_is_not_counted_as_empty()
    {
        ushort[] table = new ushort[94];
        for (int i = 0; i < 94; i++)
        {
            table[i] = i < 10 ? Empty : (i < 25 ? (ushort)0x86 : (ushort)0x20);
        }

        HotkeyBindings bindings = Bindings(table);

        Assert.Equal(10, bindings.EmptyCount);
        Assert.Equal(15, bindings.UnboundCount);
    }

    // ---------- 端到端:线上字节 → 解析器 → 语义层 ----------

    [Fact]
    public void Wire_bytes_through_the_real_parser_reach_the_semantic_layer()
    {
        byte[] body = Body(1, SampleTable());
        Assert.Equal(1 + 4 + 188 + 4, body.Length);

        Assert.True(HotkeyOptionParser.TryParse(body, out HotkeyOptionNotice notice));
        HotkeyBindings bindings = HotkeyBindings.From(notice);

        Assert.Equal(1, bindings.Type);
        Assert.Equal(0x50, bindings.KeyIdOf(6));
        Assert.Equal(94, bindings.Count);
    }
}
