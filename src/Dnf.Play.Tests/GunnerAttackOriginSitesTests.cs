using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 出身折进命中的"取数点"(接力二补,与 <see cref="GunnerAttackOriginTests"/> 互补):那一组只验"S31 的号在名单里就翻倍",
/// 而 S31 配方登记的出身号恰好等于主角正放的技能号,"取登记的号还是取正放的号"、"出身的第一个布尔恒为假"、"查不到配方时的缺省号是 0"这三处分不开。
/// 这里用合成的出身号(配方改登记成别的号)、跳射专属增益、摘掉配方的白盒施放把它们分开。数值全是合成的;翻倍断言同上一组的口径。
/// </summary>
public class GunnerAttackOriginSitesTests
{
    /// <summary>合成的出身号(不是任何一条技能的号)。</summary>
    private const int Registered = 900777;

    /// <summary>
    /// 公式世界里一个技能打一只站在身前的怪物一击的伤害。<paramref name="arrange"/> 在放之前往主角身上挂增益;<paramref name="rig"/> 在放之前改世界(例:换配方的登记);
    /// <paramref name="duringSwing"/> 不为空时,放出那一步之后(技能已经起手、第一击还没到)调用一次。
    /// </summary>
    private static int Damage(int job, SkillKeys key, Action<HeroBuffs> arrange = null, Action<AttackRig> rig = null, Action<AttackRig> duringSwing = null)
    {
        using var r = AttackRig.Create(job, 0, new[] { 350 }, learnS30: true, learnS31: true, damageModel: true);
        Assert.True(r.S.UsesFormulaDamage, "前提:这个世界走原版伤害公式(占位伤害里看不到增益)");
        arrange?.Invoke(r.S.Buffs);
        rig?.Invoke(r);
        r.Tick(key);                                                         // 第 0 步:放出
        duringSwing?.Invoke(r);
        r.Idle(39);
        Assert.Equal(1, r.S.Hits);                                           // 前提:只打中一次(多打一次伤害对不上)
        return r.DamageTaken();
    }

    private static Action<HeroBuffs> Whitelist(params int[] skills)
    {
        return buffs =>
        {
            Timed(buffs, TimedSkillA, BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 100, skills);
            Timed(buffs, TimedSkillB, BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 100, skills);
        };
    }

    private static Action<HeroBuffs> OnlyForJumpShots()
    {
        return buffs =>
        {
            Timed(buffs, TimedSkillA, BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 100);
            Timed(buffs, TimedSkillB, BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 100);
        };
    }

    private static void AssertDoubled(int baseline, int actual)
    {
        Assert.InRange(actual, 2 * baseline, 2 * baseline + 1);
    }

    // ------------------------------------------------------------------ 取配方登记的号,不取主角正放的号

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheOriginOfABodyHitIsTheNumberItsRecipeRegistersNotTheNumberOfTheSkillThatHappensToBeCast(int job)
    {
        // S31 的配方改登记成别的号:白名单写登记的号 → 吃;写 S31 自己的号(主角正放的就是它)→ 不吃
        Action<AttackRig> reRegister = r => r.Slot31.Recipe = r.Slot31.Recipe.WithOriginSkill(Registered);
        int baseline = Damage(job, SkillKeys.G);
        Assert.True(baseline > 0);

        AssertDoubled(baseline, Damage(job, SkillKeys.G, Whitelist(Registered), reRegister));
        Assert.Equal(baseline, Damage(job, SkillKeys.G, Whitelist(AttackSkillData.S31Id), reRegister));
        Assert.Equal(baseline, Damage(job, SkillKeys.G, Whitelist(AttackSkillData.S31Id, AttackSkillData.S30Id, AttackSkillData.S33Id, AttackSkillData.S58Id), reRegister));
    }

    [Fact]
    public void ASkillWithoutAnyRegisteredOriginStaysWithoutOneEvenIfItsOwnIdIsInTheWhitelist()
    {
        // S30 的配方不登记出身:它的命中不带"自己的号";给它登记了,名单里写那个号就吃(同一机制,两侧)
        Action<AttackRig> register = r => r.Slot30.Recipe = r.Slot30.Recipe.WithOriginSkill(Registered);
        int baseline = Damage(2, SkillKeys.F);
        Assert.Equal(baseline, Damage(2, SkillKeys.F, Whitelist(AttackSkillData.S30Id, Registered)));
        AssertDoubled(baseline, Damage(2, SkillKeys.F, Whitelist(Registered), register));
        Assert.Equal(baseline, Damage(2, SkillKeys.F, Whitelist(AttackSkillData.S30Id), register));
    }

    // ------------------------------------------------------------------ 出身的"跳射"位恒为假

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, SkillKeys.G)]
    [InlineData(JobCombatProfile.GunnerJob, SkillKeys.F)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, SkillKeys.G)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, SkillKeys.F)]
    public void ABodyHitIsNeverAJumpShotSoABuffThatOnlyCountsJumpShotsDoesNotReachIt(int job, SkillKeys key)
    {
        int baseline = Damage(job, key);
        Assert.True(baseline > 0);
        Assert.Equal(baseline, Damage(job, key, OnlyForJumpShots()));
    }

    // ------------------------------------------------------------------ 查不到出身号时的缺省

    [Fact]
    public void AHitWhoseSlotLostItsRecipeMidSwingCarriesTheDefaultOriginNotSomeSkillNumber()
    {
        // 白盒:S31 放出之后、第一击之前把槽的配方摘掉(查不到登记的出身号)。命中取缺省出身——技能号 0,谁的白名单也不认;
        // 名单里写 1(最小的真技能号)也不吃;对照:同样的施放、不摘配方、名单写 S31 自己的号 → 吃(名单本身是活的)
        Action<AttackRig> dropRecipe = r => r.Slot31.Recipe = null;
        int baseline = Damage(2, SkillKeys.G);
        Assert.Equal(baseline, Damage(2, SkillKeys.G, Whitelist(1), duringSwing: dropRecipe));
        Assert.Equal(baseline, Damage(2, SkillKeys.G, Whitelist(AttackSkillData.S31Id), duringSwing: dropRecipe));
        AssertDoubled(baseline, Damage(2, SkillKeys.G, Whitelist(AttackSkillData.S31Id)));
    }
}
