using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条(MS-1 验收 E-612 的 P002、P003、P004):技能槽建每一段命中时,"这一段没有自己的攻击信息"的两种情形用的是一份全默认的命中
/// (伤害加成 0、侧推 0、不击倒)——(1) 完全没有命中的段(姿势、施法动作):命中是全默认的占位,伤害列也没有;(2) 身体沿用别的攻击信息、但伤害列仍取 .skl 的段:
/// 全默认的身体加上技能伤害。这几个字面量原来没有测试钉过(与怪物状态无关,只是 MS-1 在这两行外包了一层 <c>WithMonsterStatuses</c>,验收的变异把它们翻了出来)。
/// 数据全是合成的(借 <see cref="SkillPoseStrikeTests"/> 用的姿势→挥击技能与它的 [level info]):第 3 段有自己的攻击信息(击倒、侧推 <see cref="AvatarFixture.ChainBPushAside"/>),
/// 是"这几个字段确实会被读到、所以默认值不是别的值也行"的对照。
/// </summary>
public class HeroSkillDefaultStrikeTests
{
    private static SkillRecipes Recipes()
    {
        return new SkillRecipes(new[]
        {
            new SkillRecipe(AvatarFixture.PoseStrikeSkill,
                new[]
                {
                    new SkillStageSpec(motionIndex: 2, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0),   // 完全没有命中
                    new SkillStageSpec(motionIndex: 3, attackInfoIndex: -1, damageRateColumn: 0, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0),    // 没有自己的攻击信息、伤害列取 .skl
                    new SkillStageSpec(motionIndex: 3, attackInfoIndex: 2, damageRateColumn: 0, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0),     // 有自己的攻击信息(对照)
                },
                slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false,
                autoChain: true),
        });
    }

    private static HeroSkillSlot LoadSlot(GameData data, int level)
    {
        CharacterDef chr = data.GetCharacter(0);
        var book = new SkillBook(SkillCatalog.Load(data, 0));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.PoseStrikeSkill, level));
        book.Restore(levels, new[] { new KeyValuePair<int, int>(0, AvatarFixture.PoseStrikeSkill) }, 0, 0);
        return HeroSkills.Create(data, chr, 0, book, Recipes()).SlotOf(SkillKeys.A);
    }

    [Fact]
    public void AStageWithoutItsOwnAttackInfoGetsAFullyDefaultBodyWithOrWithoutTheSkillDamageColumn()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkillSlot slot = LoadSlot(new GameData(new PvfScriptSource(assets.Pvf)), 2);

        Assert.Equal(3, slot.StageStrikes.Count);
        Assert.False(slot.StageHasOwnStrike(0));
        Assert.False(slot.StageHasOwnStrike(1));
        Assert.True(slot.StageHasOwnStrike(2));

        HeroStrikeInfo none = slot.StageStrikes[0];                                                   // 完全没有命中的段:全默认,也没有技能伤害
        Assert.Equal((0, 0, false), (none.DamageBonus, none.PushAside, none.KnockDown));
        Assert.Equal((false, 0, 0), (none.IsSkillDamage, none.SkillRatePercent, none.SkillFixed));

        HeroStrikeInfo bodyOnly = slot.StageStrikes[1];                                               // 身体沿用别的攻击信息、伤害列取 .skl:全默认的身体 + 技能伤害
        Assert.Equal((0, 0, false), (bodyOnly.DamageBonus, bodyOnly.PushAside, bodyOnly.KnockDown));
        Assert.Equal((true, AvatarFixture.PoseStrikeRate2, 0), (bodyOnly.IsSkillDamage, bodyOnly.SkillRatePercent, bodyOnly.SkillFixed));

        HeroStrikeInfo own = slot.StageStrikes[2];                                                    // 对照:有自己的攻击信息的段,侧推与击倒读自那份攻击信息
        Assert.Equal((AvatarFixture.ChainBPushAside, true), (own.PushAside, own.KnockDown));
        Assert.Equal((true, AvatarFixture.PoseStrikeRate2), (own.IsSkillDamage, own.SkillRatePercent));
    }
}
