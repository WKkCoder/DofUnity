using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 第二优先的 S48(S46 的别名入口)的耗蓝口径:别名放出来耗的、放行前查的都是被别名的 S46 那一槽的耗蓝,只扣一次,自己脚本里的耗蓝(哪怕有)不是答案。
/// 缺省的合成世界里 S48 自己的脚本没有 <c>[consume MP]</c>(同真实情形),"只扣来源的"与"来源的再加自己的"、"拿自己的当门槛"在那个世界里分不出;
/// 这里用 <see cref="GunShotSpec.WithSpecialShotsAndAnAliasOwnMp"/> 的世界,给 S48 一个比 S46 小的干扰耗蓝。
/// </summary>
public class GunnerSpecialAliasOwnMpTests
{
    private const int OwnMp = 7;

    private static int S46Id => SpecialShotData.S46Id;

    private static int S48Id => SpecialShotData.S48Id;

    private static AttackRig NewRig(int job = 2)
    {
        AttackRig rig = AttackRig.Create(job, 0, null, spec: GunShotSpec.WithSpecialShotsAndAnAliasOwnMp(OwnMp), sync: SpecialShotData.Sync((S46Id, 2), (S48Id, 2)));
        rig.Idle(2);
        return rig;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void AnAliasWithItsOwnMpCostStillSpendsOnlyTheSourcesAmountExactlyOnce(int job)
    {
        using AttackRig rig = NewRig(job);
        HeroSkillSlot s46 = rig.S.Skills.SlotOfSkill(S46Id);
        HeroSkillSlot s48 = rig.S.Skills.SlotOfSkill(S48Id);
        Assert.Equal(OwnMp, s48.ConsumeMp);                                              // 自己的脚本里确实有一个耗蓝
        Assert.Equal(SpecialShotData.S46Mp, s48.EffectiveConsumeMp);                     // 但放出来耗的是来源的
        Assert.Equal(SpecialShotData.S46Mp, s46.EffectiveConsumeMp);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - SpecialShotData.S46Mp, rig.Mp);            // 不是 13 + 7,也不是 7
        rig.Idle(60);
        Assert.Equal(AttackSkillData.HeroMp - SpecialShotData.S46Mp, rig.Mp);            // 整条链走完也不再扣
        Assert.Equal((double)SpecialShotData.S48CoolMs - 600.0, s48.CooldownLeftMs);     // 冷却是自己的
        Assert.Equal(0.0, s46.CooldownLeftMs);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(14, true)]
    [InlineData(13, true)]
    [InlineData(12, false)]                                                              // 够自己的耗蓝(7)、不够来源的(13):放不出
    [InlineData(7, false)]
    [InlineData(6, false)]
    [InlineData(0, false)]
    public void AnAliasIsCastableOnlyWhenTheMpCoversTheSourcesCostNotItsOwn(int mp, bool casts)
    {
        using AttackRig rig = NewRig();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));
        Assert.Equal(mp, rig.Mp);
        rig.Tick(SkillKeys.S);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - SpecialShotData.S46Mp : mp, rig.Mp);
        Assert.Equal(casts, rig.Hero.GroundShotSpecialActive);
    }
}
