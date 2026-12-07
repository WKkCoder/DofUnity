using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的"出身":S31 的身体命中把"技能号 = S31 自己的号"折进命中出身(<see cref="SkillRecipe.OriginSkillId"/> → <see cref="HeroShotOrigin.SkillId"/>),
/// M4 的技能白名单条件(<see cref="BuffCondition.SkillWhitelist"/>,S25 的白名单里有 S31、没有 S30)因此第一次对一条真技能的命中生效。
/// <list type="number">
/// <item>配方层:字段缺省 0、<see cref="SkillRecipe.WithOriginSkill"/> 的复制与边界、登记里只有 S31 填(填它自己的号)、建槽后仍在;</item>
/// <item>会话层(原版伤害公式的世界——占位伤害里看不到增益):挂一条白名单增益(限时、附加攻击力百分点 +100,物理与魔法各一条,总有一条对得上这一击的类型),
/// 名单里放 S31 的键 → S31 的一击伤害翻倍、S30 不变;放 S30 的键 → 谁也不变;空名单、放别的技能 → 谁也不变;无条件增益两条技能都翻倍(对照:公式路径确实在生效)。</item>
/// </list>
/// 数值全是合成的;翻倍断言写成"落在 [2 × 基线, 2 × 基线 + 1]"(附加攻击力 +100 个百分点 = × 2,向零取整,与 <c>GunnerHeroObjectWiringTests</c> 同口径)。
/// </summary>
public class GunnerAttackOriginTests
{
    private static JobRecipeEntry Entry(int job, string label)
    {
        return SkillRecipes.Default.AllJobRecipes.Single(e => e.Job == job && e.Label == label);
    }

    // ------------------------------------------------------------------ 配方层

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void OnlyS31CarriesAnOriginSkillAndItIsItsOwnId(int job)
    {
        Assert.Equal(Entry(job, "S31").Recipe.SkillId, Entry(job, "S31").Recipe.OriginSkillId);
        Assert.NotEqual(0, Entry(job, "S31").Recipe.OriginSkillId);
        foreach (string label in new[] { "S58", "S33", "S30" })
        {
            Assert.Equal(0, Entry(job, label).Recipe.OriginSkillId);         // 其余三条保持缺省出身(技能号 0)
        }
    }

    [Fact]
    public void NoRecipeOfTheRegistryOtherThanS31CarriesAnOriginSkill()
    {
        Assert.All(SkillRecipes.Default.AllJobRecipes.Where(e => e.Label != "S31"), e => Assert.Equal(0, e.Recipe.OriginSkillId));
        Assert.Equal(2, SkillRecipes.Default.AllJobRecipes.Count(e => e.Recipe.OriginSkillId != 0));
    }

    [Fact]
    public void WithOriginSkillCopiesTheRecipeAndSetsOnlyTheOriginLeavingTheOriginalUntouched()
    {
        SkillRecipe plain = SkillRecipes.GunnerAttackS30(900501);
        Assert.Equal(0, plain.OriginSkillId);                                // 缺省 0
        SkillRecipe marked = plain.WithOriginSkill(900777);
        Assert.NotSame(plain, marked);
        Assert.Equal(900777, marked.OriginSkillId);
        Assert.Equal(0, plain.OriginSkillId);                                // 原件不动
        Assert.Equal(plain.SkillId, marked.SkillId);                         // 其余成员原样
        Assert.Equal(plain.TableSkillId, marked.TableSkillId);
        Assert.Same(plain.Stages[0], marked.Stages[0]);
        Assert.Same(plain.BodyHit, marked.BodyHit);
        Assert.Equal(plain.UnwiredColumns.Count, marked.UnwiredColumns.Count);
        SkillRecipe both = marked.WithTableSkill(900502);                    // 两个"可选字段"互不覆盖
        Assert.Equal((900777, 900502), (both.OriginSkillId, both.TableSkillId));
        SkillRecipe both2 = SkillRecipes.GunnerAttackS30(900501).WithTableSkill(900502).WithOriginSkill(900777);
        Assert.Equal((900777, 900502), (both2.OriginSkillId, both2.TableSkillId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void AnOriginSkillIdThatIsNotPositiveIsRejected(int bad)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerAttackS30(900501).WithOriginSkill(bad));
    }

    [Fact]
    public void AnOriginSkillIdOfOneIsAccepted()
    {
        Assert.Equal(1, SkillRecipes.GunnerAttackS30(900501).WithOriginSkill(1).OriginSkillId);       // 边界:最小的正数
    }

    [Fact]
    public void TheS31FactoryWritesItsOwnIdAsTheOriginNotTheBorrowedOne()
    {
        SkillRecipe r = SkillRecipes.GunnerAttackS31(900701, 900501);
        Assert.Equal(900701, r.OriginSkillId);
        Assert.Equal(900501, r.TableSkillId);
        Assert.NotEqual(r.TableSkillId, r.OriginSkillId);
    }

    [Fact]
    public void TheBuiltSlotsKeepTheOriginOfTheirRecipe()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, learnS31: true);
        Assert.Equal(AttackSkillData.S31Id, rig.Slot31.Recipe.OriginSkillId);       // 建槽时配方被 ExpandFor 复制过一次,字段还在
        Assert.Equal(0, rig.Slot30.Recipe.OriginSkillId);
        Assert.Equal(0, rig.Slot33.Recipe.OriginSkillId);
        Assert.Equal(0, rig.Slot58.Recipe.OriginSkillId);
    }

    // ------------------------------------------------------------------ 会话层:白名单增益

    /// <summary>公式世界里一个技能打一只站在身前的怪物一击的伤害:<paramref name="arrange"/> 在放之前往主角身上挂增益。</summary>
    private static int Damage(int job, SkillKeys key, Action<HeroBuffs> arrange = null)
    {
        using var rig = AttackRig.Create(job, 0, new[] { 350 }, learnS30: true, learnS31: true, damageModel: true);
        Assert.True(rig.S.UsesFormulaDamage, "前提:这个世界走原版伤害公式(占位伤害里看不到增益)");
        arrange?.Invoke(rig.S.Buffs);
        rig.Cast(key, steps: 40);
        Assert.Equal(1, rig.S.Hits);                                         // 前提:只打中一次(多打一次伤害对不上)
        return rig.DamageTaken();
    }

    /// <summary>挂两条白名单增益(物理、魔法的附加攻击力 +100 个百分点;限时 60 万毫秒):名单是 <paramref name="skills"/>。总有一条对得上这一击的攻击类型。</summary>
    private static Action<HeroBuffs> Whitelist(params int[] skills)
    {
        return buffs =>
        {
            Timed(buffs, TimedSkillA, BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 100, skills);
            Timed(buffs, TimedSkillB, BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 100, skills);
        };
    }

    private static Action<HeroBuffs> Unconditional()
    {
        return buffs =>
        {
            Timed(buffs, TimedSkillA, BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 100);
            Timed(buffs, TimedSkillB, BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 100);
        };
    }

    private static void AssertDoubled(int baseline, int actual)
    {
        Assert.InRange(actual, 2 * baseline, 2 * baseline + 1);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASkillWhitelistWithS31InItDoublesTheS31HitButNotTheS30Hit(int job)
    {
        int s31Base = Damage(job, SkillKeys.G);
        int s30Base = Damage(job, SkillKeys.F);
        Assert.True(s31Base > 0 && s30Base > 0);
        Assert.Equal(s30Base, s31Base);                                      // 前提:S31 借 S30 的表、同一个攻击信息,不加增益时两条一样大(差出来的只能是增益)

        AssertDoubled(s31Base, Damage(job, SkillKeys.G, Whitelist(AttackSkillData.S31Id)));      // 名单里有 S31:S31 的身体命中带着 S31 的号,吃
        Assert.Equal(s30Base, Damage(job, SkillKeys.F, Whitelist(AttackSkillData.S31Id)));       // 同一份名单:S30 的命中是缺省出身(技能号 0),不吃
    }

    [Fact]
    public void ASkillWhitelistWithOnlyS30InItAffectsNeitherS31NorS30()
    {
        int baseline = Damage(2, SkillKeys.G);
        Assert.Equal(baseline, Damage(2, SkillKeys.G, Whitelist(AttackSkillData.S30Id)));        // 名单里写的是 S30:S31 的出身是自己的号,不在名单里
        Assert.Equal(baseline, Damage(2, SkillKeys.F, Whitelist(AttackSkillData.S30Id)));        // S30 的命中没有出身号(0),名单里写了它自己也不吃
    }

    [Fact]
    public void ABiggerWhitelistStillOnlyReachesTheSkillsThatCarryAnOrigin()
    {
        int baseline = Damage(2, SkillKeys.G);
        int[] everyone = { AttackSkillData.S58Id, AttackSkillData.S33Id, AttackSkillData.S30Id, AttackSkillData.S31Id };
        AssertDoubled(baseline, Damage(2, SkillKeys.G, Whitelist(everyone)));                    // 名单里有 S31(和别人):S31 吃
        Assert.Equal(baseline, Damage(2, SkillKeys.F, Whitelist(everyone)));                     // S30 仍然不吃
    }

    [Theory]
    [InlineData(new int[0])]                              // 空名单永不生效
    [InlineData(new[] { 910 })]                           // 名单里是别的(虚构)技能号
    public void AnEmptyOrUnrelatedWhitelistAffectsNothing(int[] names)
    {
        int baseline = Damage(2, SkillKeys.G);
        Assert.Equal(baseline, Damage(2, SkillKeys.G, Whitelist(names)));
        Assert.Equal(baseline, Damage(2, SkillKeys.F, Whitelist(names)));
    }

    [Fact]
    public void AWhitelistWithTheOtherTwoGunnerSkillsInItDoesNotReachS31()
    {
        int baseline = Damage(2, SkillKeys.G);
        Assert.Equal(baseline, Damage(2, SkillKeys.G, Whitelist(AttackSkillData.S58Id, AttackSkillData.S33Id)));
    }

    [Fact]
    public void AnUnconditionalBuffDoublesBothSkillsWhichProvesTheFormulaPathIsLiveAndTheWhitelistChecksAboveAreNotVacuous()
    {
        int s31Base = Damage(2, SkillKeys.G);
        int s30Base = Damage(2, SkillKeys.F);
        AssertDoubled(s31Base, Damage(2, SkillKeys.G, Unconditional()));
        AssertDoubled(s30Base, Damage(2, SkillKeys.F, Unconditional()));
    }

    [Fact]
    public void TheOriginDoesNotChangeAnythingButTheFormulaInputSoTheHitStepAndTheEndStepAreTheSameAsForS30()
    {
        // 带出身(S31)与不带出身(S30)的两次施放:第一次命中的步号、命中次数、对象数、没打到人时的离开步号逐项一致——出身只进伤害公式的输入,不碰命中与时间轴
        (int FirstHit, int Hits, int Spawned) Near(SkillKeys key)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, learnS31: true, damageModel: true);
            rig.Idle(2);
            SkillTimeline t = rig.Cast(key, steps: 60);
            return (t.FirstHitStep, t.Hits, t.Spawned);
        }

        int FarEnd(SkillKeys key)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 900 }, learnS30: true, learnS31: true, damageModel: true);
            rig.Idle(2);
            return rig.Cast(key, steps: 60).EndStep;
        }

        Assert.Equal(Near(SkillKeys.F), Near(SkillKeys.G));
        Assert.Equal((6, 1, 0), Near(SkillKeys.G));                          // 手算:S30 第 2 级变速 1.20 → 第 6 步命中,一次,不放对象
        Assert.Equal(FarEnd(SkillKeys.F), FarEnd(SkillKeys.G));
        Assert.Equal(19, FarEnd(SkillKeys.G));
    }
}
