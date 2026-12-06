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
        // 鬼剑士手写的那个号不会漏给枪手:枪手表里"放得出来"当且仅当枪手这个职业自己登记过同一个号(神枪手线 M5c-1 起,枪手系在第五张表里登记的号可能与它同号)
        bool gunnerRegisteredItself = SkillRecipes.Default.AllJobRecipes.Any(e => e.Job == DungeonSkillWorld.GunnerJob && e.Recipe.SkillId == SkillIds.HardAttack)
            || SkillRecipes.Default.AllJobBuffs.Any(e => e.Job == DungeonSkillWorld.GunnerJob && e.Recipe.SkillId == SkillIds.HardAttack)
            || SkillRecipes.Default.AllJobGuards.Any(e => e.Job == DungeonSkillWorld.GunnerJob && e.Recipe.SkillId == SkillIds.HardAttack)
            || SkillRecipes.Default.AllJobThrows.Any(e => e.Job == DungeonSkillWorld.GunnerJob && e.Recipe.SkillId == SkillIds.HardAttack)
            || SkillRecipes.Default.AllJobShots.Any(e => e.Job == DungeonSkillWorld.GunnerJob && e.Spec.SkillId == SkillIds.HardAttack);
        Assert.Equal(gunnerRegisteredItself, gunnerTable.IsSlotImplemented(slayerOnly));
        Assert.False(gunnerTable.IsSlotImplemented(unknown));
        Assert.True(slayerTable.IsSlotImplemented(shared));
        Assert.True(slayerTable.IsSlotImplemented(slayerOnly));
        Assert.False(slayerTable.IsSlotImplemented(unknown));
    }

    [Fact]
    public void A_slot_that_carries_its_own_recipe_buff_guard_or_throw_counts_as_implemented_even_when_the_id_lookup_says_no()
    {
        // 技能号 9999 按默认配方表查是放不出来的;但槽上自己挂了哪一种放法(配方表可以是别的一份,造槽时挂上去),这一槽就放得出来——与 Cast 第一道检查同一个判断
        const int Orphan = 9999;
        const int Job = DungeonSkillWorld.GunnerJob;
        Assert.False(HeroSkills.IsImplemented(Job, Orphan));
        var table = new HeroSkills(new HeroSkillSlot[0], null, Job);

        var bare = new HeroSkillSlot(SkillKeys.A, Orphan, 1, null);
        var withRecipe = new HeroSkillSlot(SkillKeys.A, Orphan, 1, null)
        {
            Recipe = new SkillRecipe(Orphan, new[] { new SkillStageSpec(0, 0, 0, 0, -1, 0) }, 0, 0, 0, 0, 0),
        };
        var withBuff = new HeroSkillSlot(SkillKeys.A, Orphan, 1, null) { Buff = new BuffRecipe(Orphan, BuffStat.JumpPower, 0, 0, -1) };
        var withGuard = new HeroSkillSlot(SkillKeys.A, Orphan, 1, null) { Guard = new GuardRecipe(Orphan, 0, 0, 0, 1, 2, 3) };
        var withThrow = new HeroSkillSlot(SkillKeys.A, Orphan, 1, null) { Throw = new ThrowRecipe(Orphan, 0, 1, 2, 1, new[] { new SkillObjectSpec(1, 0, 0, 0, 0) }) };

        Assert.False(table.IsSlotImplemented(bare));
        Assert.True(table.IsSlotImplemented(withRecipe));
        Assert.True(table.IsSlotImplemented(withBuff));
        Assert.True(table.IsSlotImplemented(withGuard));
        Assert.True(table.IsSlotImplemented(withThrow));
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_table_laid_out_with_another_recipe_set_counts_the_cell_whose_recipe_comes_from_that_set(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress progress = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        OnlineSkillView view = progress.OnlineSkillView;
        CharacterDef chr = rig.Data.GetCharacter(job);

        // 主行第二格是技能 102:默认配方表里没有它的放法,换一份给它配一个基类通用增益的配方表,这一格就有放法了;其余格不变
        var recipes = new SkillRecipes(new SkillRecipe[0], new[] { new BuffRecipe(102, BuffStat.JumpPower, 0, 0, -1) });
        HeroSkills plain = HeroSkills.Create(rig.Data, chr, job, view.Skills);
        HeroSkills own = HeroSkills.Create(rig.Data, chr, job, view.Skills, recipes);

        Assert.Equal(new[] { 169, 102, 175, 104, 190, 106 }, own.Slots.Select(s => s.SkillId).ToArray());
        Assert.NotNull(own.Slots[1].Buff);
        Assert.Null(plain.Slots[1].Buff);
        Assert.Equal(new[] { true, false, true, false, true, false }, plain.Slots.Select(plain.IsSlotImplemented).ToArray());
        Assert.Equal(new[] { true, true, true, false, true, false }, own.Slots.Select(own.IsSlotImplemented).ToArray());
    }
}
