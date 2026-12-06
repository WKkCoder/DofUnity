using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 的"换伤害"一侧的边界与回归(会话级,直接用主角的 <c>BeginSpecialShot</c> 起特殊链,绕开技能簿,造出技能簿一般不会给出的组合):
/// 放行快照里的技能号在技能簿里找不到槽、槽没有射击规格、规格没有伤害列、规格只有一个伤害列——每一种都只该换对应的那几个数、或什么也不换;
/// 子弹的攻击信息取覆盖优先于模板(<see cref="HeroProjectile.Strike"/>);普通链的子弹从不带覆盖。
/// 世界与 <see cref="GunnerSpecialSessionTests"/> 同(男性枪手、第 0 把合成枪、S46 进键 A、S49 进键 S、S58 进键 D),起手后第 19 步进终结弹、第 23 步放行(因子 1.0)。
/// </summary>
public class GunnerSpecialRegressionTests
{
    private static int S46Id => SpecialShotData.S46Id;

    private static int S49Id => SpecialShotData.S49Id;

    private static AttackRig NewRig(int[] monsterXs = null)
    {
        AttackRig rig = AttackRig.Create(2, 0, monsterXs, spec: GunShotSpec.WithSpecialShots,
            sync: SpecialShotData.Sync((S46Id, 2), (S49Id, 2), (AttackSkillData.S58Id, 2)));
        rig.Idle(2);
        return rig;
    }

    /// <summary>起一条特殊链(因子 1.0,放行快照里的技能号是 <paramref name="skillId"/>),走到放出第一颗子弹为止,返回那颗子弹。</summary>
    private static HeroProjectile ReleaseOne(AttackRig rig, int skillId)
    {
        Assert.True(rig.Hero.BeginSpecialShot(new SpecialShotPlan(skillId, 1.0, null, false), 0, 0));
        for (int i = 0; i < 60; i++)
        {
            long before = rig.S.HeroShotsFired;
            rig.Tick();
            if (rig.S.HeroShotsFired > before)
            {
                Assert.Equal(skillId, rig.Hero.GroundShotReleaseSpecialSkillId);
                return rig.S.HeroShots[rig.S.HeroShots.Count - 1];
            }
        }
        Assert.Fail("特殊链 60 步里没有放出子弹");
        return null;
    }

    private static void AssertUntouched(HeroProjectile shot)
    {
        Assert.False(shot.StrikeOverride.HasValue);
        Assert.Equal(shot.Template.Strike, shot.Strike);
        Assert.False(shot.Strike.IsSkillDamage);
    }

    [Fact]
    public void ASpecialReleaseWhoseSkillHasNoSlotInTheSkillBookKeepsTheTemplateStrike()
    {
        using AttackRig rig = NewRig();
        Assert.Null(rig.S.Skills.SlotOfSkill(9999));
        AssertUntouched(ReleaseOne(rig, 9999));
    }

    [Fact]
    public void ASpecialReleaseWhoseSlotHasNoShotSpecKeepsTheTemplateStrike()
    {
        using AttackRig rig = NewRig();
        Assert.NotNull(rig.Slot58);
        Assert.Null(rig.Slot58.Shot);
        AssertUntouched(ReleaseOne(rig, AttackSkillData.S58Id));
    }

    [Fact]
    public void ASpecialReleaseWhoseSpecHasNoDamageColumnKeepsTheTemplateStrikeEvenIfTheFoldedNumbersAreSet()
    {
        using AttackRig rig = NewRig();
        HeroSkillSlot slot = rig.S.Skills.SlotOfSkill(S46Id);
        slot.Shot = new GunnerSpecialShotSpec(S46Id, -1, -1, 1, -1, false);
        Assert.False(slot.Shot.HasDamage);
        slot.ShotRatePercent = 300;                                                     // 就算槽上有折好的数,规格没有伤害列就不换
        slot.ShotFixed = 50;
        AssertUntouched(ReleaseOne(rig, S46Id));
    }

    [Theory]
    [InlineData(0, -1, 9, 0)]      // 只有伤害百分比列:换成 (9, 0)
    [InlineData(-1, 1, 0, 7)]      // 只有固定值列:换成 (0, 7)
    [InlineData(0, 1, 9, 7)]       // 两列都有
    public void ASpecWithOnlyOneDamageColumnStillOverridesWithTheFoldedNumbers(int rateColumn, int fixedColumn, int percent, int fixedPart)
    {
        using AttackRig rig = NewRig();
        HeroSkillSlot slot = rig.S.Skills.SlotOfSkill(S46Id);
        slot.Shot = new GunnerSpecialShotSpec(S46Id, rateColumn, fixedColumn, 1, -1, false);
        Assert.True(slot.Shot.HasDamage);
        slot.ShotRatePercent = percent;
        slot.ShotFixed = fixedPart;
        HeroProjectile shot = ReleaseOne(rig, S46Id);
        Assert.True(shot.StrikeOverride.HasValue);
        Assert.Equal((percent, fixedPart, true), (shot.Strike.SkillRatePercent, shot.Strike.SkillFixed, shot.Strike.IsSkillDamage));
        Assert.Equal(shot.Template.Strike, shot.Strike.WithSkillDamage(0, 0));
    }

    [Fact]
    public void TheBulletStrikeIsTheOverrideWhenThereIsOneAndTheTemplatesOtherwise()
    {
        using AttackRig rig = NewRig();
        rig.Tick(press: true, held: true);
        rig.Idle(30, held: true);
        HeroProjectile shot = rig.S.HeroShots[0];
        AssertUntouched(shot);
        HeroStrikeInfo changed = shot.Template.Strike.WithSkillDamage(11, 22);
        shot.StrikeOverride = changed;
        Assert.Equal(changed, shot.Strike);
        Assert.Equal((11, 22), (shot.Strike.SkillRatePercent, shot.Strike.SkillFixed));
        shot.StrikeOverride = null;
        AssertUntouched(shot);
    }

    [Fact]
    public void EveryBulletOfAnOrdinaryChainKeepsTheTemplateStrike()
    {
        using AttackRig rig = NewRig(new[] { 560 });
        var shots = new List<HeroProjectile>();
        long seen = 0;
        rig.Tick(press: true, held: true);
        for (int i = 0; i < 160; i++)
        {
            rig.Tick(held: true);
            if (rig.S.HeroShotsFired > seen)
            {
                seen = rig.S.HeroShotsFired;
                shots.Add(rig.S.HeroShots[rig.S.HeroShots.Count - 1]);
            }
        }
        Assert.Equal(4, shots.Count);
        Assert.All(shots, AssertUntouched);
    }

    [Fact]
    public void AfterADirectSpecialChainTheOrdinaryChainStartedByTheHeldKeyFiresOrdinaryBullets()
    {
        // 特殊链的子弹放出后,攻击键按着起的普通链:放行快照里的技能号回到 0,子弹都不带覆盖
        using AttackRig rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(new SpecialShotPlan(S46Id, 1.0, null, false), 0, 0));
        var shots = new List<HeroProjectile>();
        long seen = 0;
        for (int i = 0; i < 140; i++)
        {
            rig.Tick(held: true);
            if (rig.S.HeroShotsFired > seen)
            {
                seen = rig.S.HeroShotsFired;
                shots.Add(rig.S.HeroShots[rig.S.HeroShots.Count - 1]);
            }
        }
        Assert.True(shots.Count >= 3);
        Assert.True(shots[0].StrikeOverride.HasValue);
        Assert.All(shots.Skip(1), AssertUntouched);
        Assert.Equal(0, rig.Hero.GroundShotReleaseSpecialSkillId);
    }
}
