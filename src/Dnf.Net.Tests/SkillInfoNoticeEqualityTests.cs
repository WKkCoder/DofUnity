using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 技能树条目比较的空值防护:<see cref="SkillTreeBlock.SameEntriesAs"/> 与内部的 <see cref="SkillInfoEntry.SameAs"/> 遇到 null 回"不相同",不抛异常。
/// (<see cref="SkillInfoNotice.TreesEqual"/> 自己用不到 null,这是对外可调用的两个方法的契约;变异自检里"去掉空值判断"的变异体要靠这里杀掉。)
/// 另外钉住两个内部构造器对 null 数组的兜底(解析器永远传非 null,所以只能直接用内部构造器去测)。
/// </summary>
public sealed class SkillInfoNoticeEqualityTests
{
    private static SkillInfoNotice V1()
    {
        Assert.True(SkillInfoParser.TryParse(SkillWire.WithTail(SkillWire.V1Body()), out SkillInfoNotice notice, out SkillInfoParseStatus status));
        Assert.Equal(SkillInfoParseStatus.Ok, status);
        return notice;
    }

    [Fact]
    public void A_block_is_not_the_same_as_null_and_asking_does_not_throw()
    {
        SkillInfoNotice notice = V1();

        Assert.False(notice.Pve.SameEntriesAs(null));
        Assert.False(notice.Pvp.SameEntriesAs(null));
    }

    [Fact]
    public void An_entry_is_not_the_same_as_null_and_asking_does_not_throw()
    {
        SkillInfoEntry entry = V1().Pve.Entries[0];

        Assert.False(entry.SameAs(null));
    }

    [Fact]
    public void A_block_built_without_an_entry_array_is_an_empty_block_and_does_not_crash()
    {
        // 内部构造器对 null 数组的兜底(解析器永远传非 null,这是构造器自己的契约)
        var block = new SkillTreeBlock(null, 0, 0);

        Assert.Empty(block.Entries);
        Assert.Equal(0, block.GuildEntryCount);
        Assert.Equal(0, block.OutOfRangeSlotCount);
        Assert.Equal(0, block.ZeroLevelCount);
        Assert.Equal(0, block.MainRowEntryCount);
        Assert.Equal(0, block.ExtensionRowEntryCount);
        Assert.Null(block.MinLevel);
        Assert.Null(block.MaxLevel);
        Assert.Null(block.FindBySlot(0));
    }

    [Fact]
    public void An_entry_built_without_command_keys_has_an_empty_list_not_null()
    {
        var entry = new SkillInfoEntry(3, 4, 5, null);

        Assert.NotNull(entry.CommandKeys);
        Assert.Empty(entry.CommandKeys);
        Assert.True(entry.SameAs(new SkillInfoEntry(3, 4, 5, new byte[0])));
    }

    [Fact]
    public void A_block_and_an_entry_are_the_same_as_themselves_and_as_an_identical_copy()
    {
        SkillInfoNotice first = V1();
        SkillInfoNotice second = V1();

        Assert.True(first.Pve.SameEntriesAs(first.Pve));
        Assert.True(first.Pve.SameEntriesAs(second.Pve));
        Assert.True(first.Pve.Entries[0].SameAs(first.Pve.Entries[0]));
        Assert.True(first.Pve.Entries[0].SameAs(second.Pve.Entries[0]));
        Assert.False(first.Pve.Entries[0].SameAs(first.Pve.Entries[1]));
    }
}
