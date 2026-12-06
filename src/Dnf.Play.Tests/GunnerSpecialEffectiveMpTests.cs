using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1:别名技能(S48)放出来真正耗的魔法值(<see cref="HeroSkillSlot.EffectiveConsumeMp"/>)——有被别名的来源槽(S46)就只取来源槽的耗蓝(只扣一次,不取自己的、也不相加),
/// 没有来源槽取自己的。会话层的世界里 S48 自己的脚本没有耗蓝(0),相加与"只取来源"在那里分不出来,所以这里直接驱动两个合成的技能槽,让别名槽自己也有耗蓝。
/// 每个槽的 [consume MP] 只有一个数,按等级取值时就是这个数;数值全是编的。
/// </summary>
public class GunnerSpecialEffectiveMpTests
{
    private const int AliasId = 9301;
    private const int SourceId = 9302;

    private static ScriptLine Ints(string tag, params int[] values)
    {
        var list = new ScriptValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            list[i] = new ScriptValue(ScriptValueKind.Int, values[i], null);
        }
        return new ScriptLine(tag, list);
    }

    private static ScriptLine Str(string tag, string text) => new ScriptLine(tag, new[] { new ScriptValue(ScriptValueKind.String, 0, text) });

    private static HeroSkillSlot Slot(int skillId, int mp)
    {
        var def = new SkillDef(skillId, "synthetic/m" + skillId + ".skl", new[] { Str("[type]", "[active]"), Ints("[consume MP]", mp) });
        return new HeroSkillSlot(SkillKeys.A, skillId, 1, def);
    }

    [Theory]
    [InlineData(30, 50)]      // 别名自己 30、来源 50:取来源的 50(不是自己的 30,也不是相加的 80,也不是较小的 30)
    [InlineData(80, 20)]      // 别名自己比来源贵:仍取来源的 20(不是较大的 80)
    [InlineData(0, 50)]       // 别名自己没有耗蓝(真实形状):取来源的 50
    [InlineData(30, 0)]       // 来源免费:别名也免费(不是回落到自己的 30)
    public void AnAliasSlotCostsExactlyWhatItsSourceSlotCosts(int ownMp, int sourceMp)
    {
        HeroSkillSlot alias = Slot(AliasId, ownMp);
        HeroSkillSlot source = Slot(SourceId, sourceMp);
        alias.MpSourceSlot = source;
        Assert.Equal(ownMp, alias.ConsumeMp);
        Assert.Equal(sourceMp, alias.EffectiveConsumeMp);
        Assert.Equal(sourceMp, source.EffectiveConsumeMp);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public void ASlotWithoutASourceCostsItsOwn(int ownMp)
    {
        HeroSkillSlot slot = Slot(AliasId, ownMp);
        Assert.Null(slot.MpSourceSlot);
        Assert.Equal(ownMp, slot.EffectiveConsumeMp);
    }

    [Fact]
    public void ASlotWithoutSkillDataCostsNothing()
    {
        var slot = new HeroSkillSlot(SkillKeys.A, AliasId, 1, null);
        Assert.Equal(0, slot.EffectiveConsumeMp);
        slot.MpSourceSlot = new HeroSkillSlot(SkillKeys.S, SourceId, 1, null);
        Assert.Equal(0, slot.EffectiveConsumeMp);
    }

    // ------------------------------------------------------------------ 技能簿造好之后的别名接线与"有没有放法"(直接用公开的构造函数摆合成的槽)

    private static GunnerSpecialShotSpec Spec(int skillId, int aliasOf = 0)
    {
        return new GunnerSpecialShotSpec(skillId, 0, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, false, aliasOfSkillId: aliasOf);
    }

    private static HeroSkillSlot ShotSlot(SkillKeys key, int skillId, int mp, int aliasOf = 0)
    {
        var def = new SkillDef(skillId, "synthetic/w" + skillId + ".skl", new[] { Str("[type]", "[active]"), Ints("[consume MP]", mp) });
        var slot = new HeroSkillSlot(key, skillId, 1, def);
        slot.Shot = Spec(skillId, aliasOf);
        return slot;
    }

    [Fact]
    public void AnAliasInTheQuickSlotsIsWiredToTheSourceInTheQuickSlots()
    {
        HeroSkillSlot source = ShotSlot(SkillKeys.A, SourceId, 50);
        HeroSkillSlot alias = ShotSlot(SkillKeys.S, AliasId, 30, aliasOf: SourceId);
        var skills = new HeroSkills(new[] { source, alias }, null, JobCombatProfile.GunnerJob);
        Assert.Same(source, alias.MpSourceSlot);
        Assert.Null(source.MpSourceSlot);
        Assert.Equal(50, alias.EffectiveConsumeMp);
        Assert.Same(alias, skills.SlotOfSkill(AliasId));
    }

    [Fact]
    public void AnAliasInTheCommandOnlySlotsIsWiredToo()
    {
        // 学会了、有指令、没放进快捷栏的别名技能(指令槽)也要接上被别名技能的槽;被别名的在快捷栏里或也在指令槽里都找得到
        HeroSkillSlot quickSource = ShotSlot(SkillKeys.A, SourceId, 50);
        HeroSkillSlot commandAlias = ShotSlot(SkillKeys.None, AliasId, 30, aliasOf: SourceId);
        new HeroSkills(new[] { quickSource }, new[] { commandAlias }, JobCombatProfile.GunnerJob);
        Assert.Same(quickSource, commandAlias.MpSourceSlot);
        Assert.Equal(50, commandAlias.EffectiveConsumeMp);

        HeroSkillSlot commandSource = ShotSlot(SkillKeys.None, SourceId, 40);
        HeroSkillSlot otherAlias = ShotSlot(SkillKeys.None, AliasId, 30, aliasOf: SourceId);
        new HeroSkills(Array.Empty<HeroSkillSlot>(), new[] { commandSource, otherAlias }, JobCombatProfile.GunnerJob);
        Assert.Same(commandSource, otherAlias.MpSourceSlot);
        Assert.Equal(40, otherAlias.EffectiveConsumeMp);
    }

    [Fact]
    public void AnAliasWhoseSourceIsMissingStaysUnwired()
    {
        HeroSkillSlot alias = ShotSlot(SkillKeys.S, AliasId, 30, aliasOf: SourceId);
        new HeroSkills(new[] { alias }, null, JobCombatProfile.GunnerJob);
        Assert.Null(alias.MpSourceSlot);
        Assert.Equal(30, alias.EffectiveConsumeMp);          // 没有来源时取自己的(放的时候先被 NotBound 拦下,见 Cast)
    }

    [Fact]
    public void ASlotThatIsNotAnAliasIsNeverWiredNotEvenToASlotWithSkillIdZero()
    {
        // 非别名的单发特殊射击(别名号 0)不接线;即使有人硬塞一个技能号为 0 的槽(技能簿的快捷栏与指令槽正常都不会有),也不能把它当"被别名的槽"接上
        var zeroDef = new SkillDef(0, "synthetic/w0.skl", new[] { Str("[type]", "[active]"), Ints("[consume MP]", 99) });
        var zero = new HeroSkillSlot(SkillKeys.A, 0, 1, zeroDef);
        HeroSkillSlot plain = ShotSlot(SkillKeys.S, SourceId, 20);
        HeroSkillSlot plainInCommands = ShotSlot(SkillKeys.None, AliasId, 25);
        var skills = new HeroSkills(new[] { zero, plain }, new[] { plainInCommands }, JobCombatProfile.GunnerJob);
        Assert.Null(plain.MpSourceSlot);
        Assert.Null(plainInCommands.MpSourceSlot);
        Assert.Equal(20, plain.EffectiveConsumeMp);
        Assert.Equal(25, plainInCommands.EffectiveConsumeMp);
        Assert.NotNull(skills);
    }

    [Fact]
    public void ASlotThatCarriesAShotIsImplementedWhateverTheDefaultTableSays()
    {
        // 建槽时 Shot 来自传进来的登记表(不一定是默认表):有放法的判断要认槽上自己挂的规格,不能只回头查默认表
        HeroSkillSlot slot = ShotSlot(SkillKeys.A, SourceId, 20);
        Assert.Null(SkillRecipes.Default.FindShot(JobCombatProfile.GunnerJob, SourceId));
        var skills = new HeroSkills(new[] { slot }, null, JobCombatProfile.GunnerJob);
        Assert.True(skills.IsSlotImplemented(slot));
        var bare = new HeroSkillSlot(SkillKeys.S, SourceId + 1, 1, null);
        Assert.False(new HeroSkills(new[] { bare }, null, JobCombatProfile.GunnerJob).IsSlotImplemented(bare));
    }
}
