using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本技能栏(I-6)新增的只读查询 <see cref="HeroSkills.IsSlotImplemented"/>:一个槽的技能在本技能表的职业下有没有放法。
/// 它与按键时 <see cref="HeroSkills.Cast"/> 的第一道检查是同一个判断(没有放法的槽按键得到 <see cref="SkillCastResult.NotImplemented"/>),
/// 底栏拿它把放不出来的格画灰。数据是 <see cref="DungeonSkillWorld"/> 的合成枪手目录:基类共享的后跳 169、倒地起身 190 与增益 175、176、180 放得出来,其余技能号放不出来。
/// </summary>
public sealed class HeroSkillsSlotImplementedTests
{
    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_table_marks_only_the_shared_base_skill_cells_as_implemented(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress progress = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        HeroSkills table = rig.ExpectedTable(progress);

        // 主行六格(键 A S D F G H):后跳 169、无放法 102、增益 175、无放法 104、倒地起身 190、无放法 106
        Assert.Equal(job, table.Job);
        Assert.Equal(new[] { 169, 102, 175, 104, 190, 106 }, table.Slots.Select(s => s.SkillId).ToArray());
        Assert.Equal(new[] { true, false, true, false, true, false }, table.Slots.Select(table.IsSlotImplemented).ToArray());
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_query_is_the_same_judgement_as_the_first_check_of_Cast(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress progress = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        HeroSkills table = rig.ExpectedTable(progress);
        TownHero hero = rig.Fixture.CreateHero();

        foreach (HeroSkillSlot slot in table.Slots)
        {
            bool implemented = table.IsSlotImplemented(slot);
            SkillCastResult result = table.Cast(slot, hero);                       // 没给生命魔法:不耗蓝;放得出来的槽结果是别的(放出、忙),放不出来的恰好是 NotImplemented
            Assert.Equal(implemented, result != SkillCastResult.NotImplemented);
        }
    }

    [Fact]
    public void A_null_slot_is_not_implemented_and_the_answer_follows_the_table_job_and_the_skill_id_only()
    {
        // 按技能号查:后跳对任何非负职业都放得出来;技能号 5(鬼剑士的手写项)只在职业 0 的表里放得出来;没有的技能号都不行
        var shared = new HeroSkillSlot(SkillKeys.A, DungeonSkillWorld.BackStep, 1, null);
        var slayerOnly = new HeroSkillSlot(SkillKeys.A, SkillIds.HardAttack, 1, null);
        var unknown = new HeroSkillSlot(SkillKeys.A, 9999, 1, null);

        var gunnerTable = new HeroSkills(new[] { shared }, null, DungeonSkillWorld.GunnerJob);
        var slayerTable = new HeroSkills(new[] { shared }, null, DungeonSkillWorld.SlayerJob);

        Assert.False(gunnerTable.IsSlotImplemented(null));
        Assert.True(gunnerTable.IsSlotImplemented(shared));
        Assert.False(gunnerTable.IsSlotImplemented(slayerOnly));
        Assert.False(gunnerTable.IsSlotImplemented(unknown));
        Assert.True(slayerTable.IsSlotImplemented(shared));
        Assert.True(slayerTable.IsSlotImplemented(slayerOnly));
        Assert.False(slayerTable.IsSlotImplemented(unknown));
    }
}
