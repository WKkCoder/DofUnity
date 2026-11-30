using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 技能槽号分区(<see cref="SkillSlotLayout"/>)的边界测试:每个区间的两端与端外一格都写成字面量,
/// 区间数值来自 T-D 报告 §3.1.1(0..5 主行、6..197 页槽、138..149 公会区、198..203 扩展行、204 及以上无效),不引用产品常量。
/// </summary>
public sealed class SkillSlotLayoutTests
{
    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    [InlineData(6, -1)]
    [InlineData(100, -1)]
    [InlineData(197, -1)]
    [InlineData(198, 6)]
    [InlineData(199, 7)]
    [InlineData(203, 11)]
    [InlineData(204, -1)]
    [InlineData(255, -1)]
    [InlineData(256, -1)]
    [InlineData(int.MinValue, -1)]
    [InlineData(int.MaxValue, -1)]
    public void QuickCellOf_maps_main_row_to_0_to_5_and_extension_row_to_6_to_11(int slot, int expected)
    {
        Assert.Equal(expected, SkillSlotLayout.QuickCellOf(slot));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(197, false)]
    [InlineData(198, false)]
    public void IsMainRowSlot_covers_exactly_0_to_5(int slot, bool expected)
    {
        Assert.Equal(expected, SkillSlotLayout.IsMainRowSlot(slot));
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(197, false)]
    [InlineData(198, true)]
    [InlineData(203, true)]
    [InlineData(204, false)]
    [InlineData(255, false)]
    public void IsExtensionRowSlot_covers_exactly_198_to_203(int slot, bool expected)
    {
        Assert.Equal(expected, SkillSlotLayout.IsExtensionRowSlot(slot));
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(101, true)]
    [InlineData(138, true)]
    [InlineData(149, true)]
    [InlineData(197, true)]
    [InlineData(198, false)]
    [InlineData(204, false)]
    public void IsPageSlot_covers_6_to_197_including_the_guild_zone(int slot, bool expected)
    {
        Assert.Equal(expected, SkillSlotLayout.IsPageSlot(slot));
    }

    [Theory]
    [InlineData(137, false)]
    [InlineData(138, true)]
    [InlineData(143, true)]
    [InlineData(149, true)]
    [InlineData(150, false)]
    [InlineData(0, false)]
    [InlineData(198, false)]
    public void IsGuildSlot_covers_exactly_138_to_149(int slot, bool expected)
    {
        Assert.Equal(expected, SkillSlotLayout.IsGuildSlot(slot));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(203, true)]
    [InlineData(204, false)]
    [InlineData(255, false)]
    public void IsValidSlot_covers_exactly_0_to_203(int slot, bool expected)
    {
        Assert.Equal(expected, SkillSlotLayout.IsValidSlot(slot));
    }

    [Fact]
    public void Guild_zone_starts_at_the_wire_value_0x8A()
    {
        // 公会条目线上写成 0x8A + k,0x8A 就是 138
        Assert.Equal(138, 0x8A);
        Assert.True(SkillSlotLayout.IsGuildSlot(0x8A));
        Assert.True(SkillSlotLayout.IsGuildSlot(0x8A + 11));
        Assert.False(SkillSlotLayout.IsGuildSlot(0x8A + 12));
    }

    [Fact]
    public void Quick_cell_index_plus_20_is_the_hotkey_function_number_of_that_cell()
    {
        // 主行槽 0..5 ↔ 功能 20..25;扩展行槽 198..203 ↔ 功能 26..31 = 槽 − 172(T-D §3.3)
        for (int slot = 0; slot <= 5; slot++)
        {
            Assert.Equal(20 + slot, 20 + SkillSlotLayout.QuickCellOf(slot));
        }
        for (int slot = 198; slot <= 203; slot++)
        {
            Assert.Equal(slot - 172, 20 + SkillSlotLayout.QuickCellOf(slot));
        }
    }
}
