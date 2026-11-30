using Dnf.Net.Session;
using static Dnf.Net.Tests.HotkeyWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 样本里有证据的默认键位与逐项比较(<see cref="HotkeyDefaults"/>):只比 V6 逐项写明的 20 个功能号。
/// 期望的键码 id 是字面量(T-D 报告 V6)。
/// </summary>
public sealed class HotkeyDefaultsTests
{
    [Fact]
    public void Constants_match_the_report()
    {
        Assert.Equal(20, HotkeyDefaults.KnownFunctionCount);
        Assert.Equal(37, HotkeyDefaults.SampleUnboundCount);
    }

    [Fact]
    public void Known_functions_have_the_V6_key_ids()
    {
        Assert.Equal(0x50, HotkeyDefaults.KeyIdOf(6));
        Assert.Equal(0x0D, HotkeyDefaults.KeyIdOf(7));
        int[] skill = { 0x37, 0x49, 0x3a, 0x3c, 0x3d, 0x3e };
        int[] extension = { 0x47, 0x4d, 0x3b, 0x48, 0x4a, 0x4f };
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(skill[i], HotkeyDefaults.KeyIdOf(20 + i));
            Assert.Equal(extension[i], HotkeyDefaults.KeyIdOf(26 + i));
            Assert.Equal(46 + i, HotkeyDefaults.KeyIdOf(32 + i));
        }
    }

    [Fact]
    public void Functions_without_item_by_item_evidence_have_no_default()
    {
        // 移动 0..3、普通攻击 4、跳跃 5、宠物技能 8、窗口热键 10/11/14 等:报告只写了默认键、没有逐项键码 id 证据,不收
        foreach (int function in new[] { -1, 0, 1, 2, 3, 4, 5, 8, 9, 10, 11, 14, 19, 38, 93, 94, 1000 })
        {
            Assert.Equal(-1, HotkeyDefaults.KeyIdOf(function));
        }
    }

    [Fact]
    public void Exactly_twenty_functions_have_a_default()
    {
        int known = Enumerable.Range(-5, 200).Count(f => HotkeyDefaults.KeyIdOf(f) >= 0);

        Assert.Equal(20, known);
    }

    [Fact]
    public void The_sample_table_is_the_same_on_all_twenty_known_functions()
    {
        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(Bindings(SampleTable()));

        Assert.Equal(20, comparison.Compared);
        Assert.Equal(20, comparison.Same);
        Assert.Equal(0, comparison.Different);
    }

    [Fact]
    public void Differences_elsewhere_in_the_table_are_not_compared()
    {
        ushort[] table = SampleTable();
        table[0] = 0x11;      // 移动:没有证据,不比
        table[4] = 0x22;
        table[50] = 0x33;
        table[93] = Empty;

        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(Bindings(table));

        Assert.Equal(20, comparison.Compared);
        Assert.Equal(20, comparison.Same);
        Assert.Equal(0, comparison.Different);
    }

    [Fact]
    public void A_rebound_key_counts_as_one_difference()
    {
        ushort[] table = SampleTable();
        table[6] = 0x40;

        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(Bindings(table));

        Assert.Equal(20, comparison.Compared);
        Assert.Equal(19, comparison.Same);
        Assert.Equal(1, comparison.Different);
    }

    [Fact]
    public void Cleared_or_unbound_known_functions_count_as_differences()
    {
        ushort[] table = SampleTable();
        table[7] = Empty;            // 空
        table[20] = Unbound;         // 未绑定
        table[21] = 0x1234;          // 读作未绑定
        table[37] = 0xFFFE;          // 读作未绑定

        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(Bindings(table));

        Assert.Equal(16, comparison.Same);
        Assert.Equal(4, comparison.Different);
    }

    [Fact]
    public void Same_plus_Different_always_equals_Compared()
    {
        Random random = new Random(20261130);
        for (int round = 0; round < 200; round++)
        {
            ushort[] table = SampleTable();
            for (int i = 0; i < random.Next(0, 30); i++)
            {
                table[random.Next(0, 94)] = (ushort)random.Next(0, 0x10000);
            }

            HotkeyDefaultsComparison c = HotkeyDefaults.Compare(Bindings(table));

            Assert.Equal(20, c.Compared);
            Assert.Equal(c.Compared, c.Same + c.Different);
        }
    }

    [Fact]
    public void Compare_of_null_is_all_zero()
    {
        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(null);

        Assert.Equal(0, comparison.Compared);
        Assert.Equal(0, comparison.Same);
        Assert.Equal(0, comparison.Different);
    }

    [Fact]
    public void A_table_with_every_known_function_changed_is_all_different()
    {
        ushort[] table = SampleTable();
        foreach (int f in new[] { 6, 7, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37 })
        {
            table[f] = 0x01;
        }

        HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(Bindings(table));

        Assert.Equal(0, comparison.Same);
        Assert.Equal(20, comparison.Different);
    }
}
