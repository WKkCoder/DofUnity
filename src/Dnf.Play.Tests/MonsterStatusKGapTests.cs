using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条:MS-1 验收(E-612)留下的、产品代码一侧没人钉的取值。只加测试,不改产品行为;技能号、列值全是编的。
/// (1) P046:配方载荷(S33 一类身体命中的眩晕三列)取的是普通模式的 [level info],不是决斗场那一份——技能同时带了决斗场的表、两份的每一列都不同,取错表一列也对不上;
/// (2) P061:<see cref="HeroStrikeInfo"/> 不给"无视霸体"参数时是假(怪物载荷与技能伤害的各个构造点都靠这个缺省,没写的攻击信息不该凭空无视霸体)。
/// </summary>
public class MonsterStatusKGapTests
{
    private const int Skill = 910001;

    private static UnwiredColumn C(UnwiredCategory category, int index) => new UnwiredColumn(false, index, category);

    private static SkillRecipe StunRecipe(int chanceAt, int levelAt, int durationAt)
    {
        SkillRecipe plain = new SkillRecipe(Skill, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        return plain.WithUnwired(new[]
        {
            C(UnwiredCategory.StunChance, chanceAt), C(UnwiredCategory.StunLevel, levelAt), C(UnwiredCategory.StunDuration, durationAt),
        });
    }

    // ------------------------------------------------------------------ P046:取普通模式的表

    [Fact]
    public void ARecipePayloadReadsTheNormalModeLevelTableNotTheDuelOneEvenWhenTheSkillHasBoth()
    {
        // 普通模式 2 级各一行 (几率列、等级列、持续列) = (400, 3, 700)、(600, 5, 900);决斗场的表每一格都不同:(910, 8, 1234)、(920, 9, 2345)
        SkillDef def = GunnerBuffKit.Def(Skill, 2, null, null, null, null, new[] { new[] { 400, 3, 700 }, new[] { 600, 5, 900 } },
            duelLevelRows: new[] { new[] { 910, 8, 1234 }, new[] { 920, 9, 2345 } });
        for (int level = 1; level <= 2; level++)
        {
            for (int column = 0; column < 3; column++)
            {
                Assert.NotEqual(def.GetLevel(level, column, false), def.GetLevel(level, column, true));          // 前提:两份表每一格都不同,取错表一定看得出来
            }
        }

        ActiveStatusEntry first = Assert.Single(MonsterStatusRules.FromRecipe(StunRecipe(0, 1, 2), def, 1));
        Assert.Equal(MonsterStatusRules.ChanceFromColumn(400), first.Probability);                               // 列值 400(千分数)= 40%
        Assert.Equal((3, 700), (first.Level, first.Duration));
        ActiveStatusEntry second = Assert.Single(MonsterStatusRules.FromRecipe(StunRecipe(0, 1, 2), def, 2));
        Assert.Equal(MonsterStatusRules.ChanceFromColumn(600), second.Probability);
        Assert.Equal((5, 900), (second.Level, second.Duration));
    }

    [Fact]
    public void ARecipePayloadFromASkillWithoutADuelTableReadsTheSameNormalModeRows()
    {
        // 对照:没有决斗场的表时结果完全一样(决斗场的表只是"有就不该被读到")
        SkillDef withDuel = GunnerBuffKit.Def(Skill, 1, null, null, null, null, new[] { new[] { 400, 3, 700 } }, duelLevelRows: new[] { new[] { 910, 8, 1234 } });
        SkillDef without = GunnerBuffKit.Def(Skill, 1, null, null, null, null, new[] { new[] { 400, 3, 700 } });
        ActiveStatusEntry a = Assert.Single(MonsterStatusRules.FromRecipe(StunRecipe(0, 1, 2), withDuel, 1));
        ActiveStatusEntry b = Assert.Single(MonsterStatusRules.FromRecipe(StunRecipe(0, 1, 2), without, 1));
        Assert.Equal((a.Kind, a.Probability, a.Level, a.Duration), (b.Kind, b.Probability, b.Level, b.Duration));
    }

    // ------------------------------------------------------------------ P061:无视霸体的缺省

    [Fact]
    public void AStrikeBuiltWithoutTheIgnoreSuperArmorArgumentDoesNotIgnoreSuperArmorAndTheArgumentTurnsItOn()
    {
        Assert.False(new HeroStrikeInfo(0, 0, false).IgnoreSuperArmor);                                         // 缺省:不无视
        Assert.False(new HeroStrikeInfo(0, 0, false, ignoreSuperArmor: false).IgnoreSuperArmor);
        Assert.True(new HeroStrikeInfo(0, 0, false, ignoreSuperArmor: true).IgnoreSuperArmor);                  // 给了才无视:缺省值不是写死的假
    }
}
