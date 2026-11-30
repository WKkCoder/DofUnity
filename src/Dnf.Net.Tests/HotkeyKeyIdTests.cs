using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 键码 id → 文本标签(<see cref="HotkeyKeyId.LabelOf"/>):T-D 报告 §4.5 的键码 id 表,逐项与边界。
/// 期望值全是字面量(或由与产品无关的字符串序列逐位推出),不引产品里的常量。
/// </summary>
public sealed class HotkeyKeyIdTests
{
    [Theory]
    [InlineData(0, "Left")]
    [InlineData(1, "Right")]
    [InlineData(2, "Up")]
    [InlineData(3, "Down")]
    [InlineData(8, "Shift")]
    [InlineData(13, "Space")]
    [InlineData(26, "Esc")]
    [InlineData(27, ";")]
    [InlineData(28, ".")]
    [InlineData(31, "Tab")]
    [InlineData(104, "[")]
    [InlineData(105, "]")]
    [InlineData(106, "'")]
    public void Named_keys_have_the_label_from_the_report_table(int keyId, string label)
    {
        Assert.Equal(label, HotkeyKeyId.LabelOf(keyId));
    }

    [Fact]
    public void V6_label_of_0x50_is_Z_and_of_0x86_is_null()
    {
        Assert.Equal("Z", HotkeyKeyId.LabelOf(0x50));
        Assert.Null(HotkeyKeyId.LabelOf(0x86));
    }

    [Fact]
    public void V6_Scroll_Lock_0x6C_is_a_legal_key_id_but_has_no_label_frame_so_it_is_null()
    {
        Assert.Null(HotkeyKeyId.LabelOf(0x6C));
        Assert.Null(HotkeyKeyId.LabelOf(108));
    }

    [Fact]
    public void Ids_from_0x6B_up_have_no_label_and_the_last_labelled_id_is_0x6A()
    {
        Assert.Equal("'", HotkeyKeyId.LabelOf(0x6A));
        Assert.Null(HotkeyKeyId.LabelOf(0x6B));
        Assert.Null(HotkeyKeyId.LabelOf(0x6C));
        Assert.Null(HotkeyKeyId.LabelOf(0xFF));
        Assert.Null(HotkeyKeyId.LabelOf(int.MaxValue));
    }

    [Fact]
    public void Negative_ids_have_no_label()
    {
        Assert.Null(HotkeyKeyId.LabelOf(-1));
        Assert.Null(HotkeyKeyId.LabelOf(int.MinValue));
    }

    [Fact]
    public void Digits_are_45_to_54_with_0_first()
    {
        string digits = "0123456789";
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(digits[i].ToString(), HotkeyKeyId.LabelOf(45 + i));
        }
        Assert.Null(HotkeyKeyId.LabelOf(44));
        Assert.Equal("A", HotkeyKeyId.LabelOf(55));
    }

    [Fact]
    public void Letters_are_55_to_80_in_alphabet_order()
    {
        string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        for (int i = 0; i < 26; i++)
        {
            Assert.Equal(letters[i].ToString(), HotkeyKeyId.LabelOf(55 + i));
        }
        Assert.Equal("A", HotkeyKeyId.LabelOf(0x37));
        Assert.Equal("Z", HotkeyKeyId.LabelOf(80));
    }

    [Fact]
    public void Function_keys_F1_to_F12_are_81_to_92()
    {
        for (int i = 0; i < 12; i++)
        {
            Assert.Equal("F" + (i + 1), HotkeyKeyId.LabelOf(81 + i));
        }
        Assert.Null(HotkeyKeyId.LabelOf(93));
    }

    [Fact]
    public void Letter_and_function_key_ids_follow_the_virtual_key_offsets_from_the_report()
    {
        // 字母 id = VK − 10(A 的 VK 是 65);F 键 id = VK − 31(F1 的 VK 是 112);数字 id = VK − 3(1 的 VK 是 49)
        for (int vk = 65; vk <= 90; vk++)
        {
            Assert.Equal(((char)vk).ToString(), HotkeyKeyId.LabelOf(vk - 10));
        }
        for (int vk = 112; vk <= 123; vk++)
        {
            Assert.Equal("F" + (vk - 111), HotkeyKeyId.LabelOf(vk - 31));
        }
        for (int vk = 48; vk <= 57; vk++)
        {
            Assert.Equal(((char)vk).ToString(), HotkeyKeyId.LabelOf(vk - 3));
        }
    }

    [Fact]
    public void Ids_the_report_did_not_verify_have_no_label()
    {
        // 表里没核到的 id 一律 null,不猜:4..7、9..12、14..25、29、30、32..44、93..103、107、109 以上
        int[] unknown = { 4, 5, 6, 7, 9, 10, 11, 12, 14, 20, 25, 29, 30, 32, 40, 44, 93, 94, 100, 103, 107, 109, 134, 135 };
        foreach (int id in unknown)
        {
            Assert.Null(HotkeyKeyId.LabelOf(id));
        }
    }

    [Fact]
    public void The_key_id_constants_are_the_values_from_the_report()
    {
        // 这些常量在产品里只做 LabelOf 的分支与文档;Scroll Lock 没有标签,只有这里能钉住它的值(报告:Scroll Lock 是 108 = 0x6C)
        Assert.Equal(0, HotkeyKeyId.Left);
        Assert.Equal(1, HotkeyKeyId.Right);
        Assert.Equal(2, HotkeyKeyId.Up);
        Assert.Equal(3, HotkeyKeyId.Down);
        Assert.Equal(8, HotkeyKeyId.Shift);
        Assert.Equal(13, HotkeyKeyId.Space);
        Assert.Equal(26, HotkeyKeyId.Escape);
        Assert.Equal(27, HotkeyKeyId.Semicolon);
        Assert.Equal(28, HotkeyKeyId.Period);
        Assert.Equal(31, HotkeyKeyId.Tab);
        Assert.Equal(45, HotkeyKeyId.Digit0);
        Assert.Equal(55, HotkeyKeyId.LetterA);
        Assert.Equal(81, HotkeyKeyId.F1);
        Assert.Equal(104, HotkeyKeyId.LeftBracket);
        Assert.Equal(105, HotkeyKeyId.RightBracket);
        Assert.Equal(106, HotkeyKeyId.Apostrophe);
        Assert.Equal(0x6C, HotkeyKeyId.ScrollLock);
        Assert.Equal(0x6B, HotkeyKeyId.LabelFrameLimit);
    }

    [Fact]
    public void Full_sweep_labels_exactly_the_documented_ids_and_nothing_else()
    {
        var expected = new Dictionary<int, string>
        {
            [0] = "Left", [1] = "Right", [2] = "Up", [3] = "Down", [8] = "Shift", [13] = "Space", [26] = "Esc",
            [27] = ";", [28] = ".", [31] = "Tab", [104] = "[", [105] = "]", [106] = "'",
        };
        for (int i = 0; i < 10; i++)
        {
            expected[45 + i] = i.ToString();
        }
        for (int i = 0; i < 26; i++)
        {
            expected[55 + i] = ((char)('A' + i)).ToString();
        }
        for (int i = 0; i < 12; i++)
        {
            expected[81 + i] = "F" + (i + 1);
        }

        for (int id = -5; id < 600; id++)
        {
            Assert.Equal(expected.TryGetValue(id, out string label) ? label : null, HotkeyKeyId.LabelOf(id));
        }
    }
}
