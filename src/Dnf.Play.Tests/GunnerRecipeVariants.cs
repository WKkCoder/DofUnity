namespace Dnf.Play.Tests;

/// <summary>
/// 测试用的"故意做错的"神枪手配方(神枪手线 M5b-1):与登记的 S30、S31 同形(同一个动作、攻击信息、伤害列、动画变速列、未接线的保留列),
/// 前冲(起始帧与速度)、借表、出身、保持规格四样东西逐项可关、可改。
/// 用途:<c>gunner-check attack</c> 的整条核对在合成世界里跑的时候,往会话的技能槽里换进一条这样的配方(<c>slot.Recipe = ...</c>),看对应那一组判据变红、别的组不变红——
/// 采样器真的把错误带到了判据面前。与登记的配方等价的那两个样子(<see cref="RegisteredS30"/>、<see cref="RegisteredS31"/>)由
/// <c>GunnerAttackCheckM5b1WorldTests</c> 里的对照测试钉住(配方字段逐项与登记的相同、整条核对的判据数与用登记配方时一致),所以"只关掉一项"的变体与登记的差别就恰是那一项。
/// 全是合成的:技能号由调用方给,常量是引擎常量(动作与攻击信息下标、列号、起始帧、前冲速度与减速度、200 毫秒)。
/// </summary>
internal static class GunnerRecipeVariants
{
    /// <summary>前冲起始帧的"没有前冲"取值:不挂帧触发前冲的规格。</summary>
    public const int NoLunge = -1;

    /// <summary>
    /// S30 / S31 同形的配方,四样东西各自可选:
    /// <paramref name="lungeStartFrame"/> 不是 <see cref="NoLunge"/> 时挂一个帧触发前冲(速度 <paramref name="lungeSpeed"/>,减速度取登记的常量);
    /// <paramref name="tableSkillId"/> 大于 0 时借这个技能的表;<paramref name="originSkillId"/> 大于 0 时记这个出身;<paramref name="holdMs"/> 大于 0 时配这么长的最短保持;
    /// <paramref name="rateColumn"/> 是动画变速读的"等级列"(缺省是登记的那一列;换一列就是动画时长变快或变慢,借表对照的时长项抓它);
    /// <paramref name="motionIndex"/> 是那一段的动作下标(缺省是 S30 的动作;换成没有攻击框的动作——例如 S58 的——这条技能就哪里都打不到,够得着距离的探测抓它)。
    /// </summary>
    public static SkillRecipe Shape(int skillId, int lungeStartFrame = NoLunge, int lungeSpeed = GunnerAttackRules.S30LungeSpeed, int tableSkillId = 0, int originSkillId = 0, int holdMs = 0,
        int rateColumn = GunnerAttackRules.S30RateColumn, int motionIndex = GunnerAttackRules.S30MotionIndex)
    {
        SkillBodyHitSpec bodyHit = lungeStartFrame == NoLunge
            ? null
            : new SkillBodyHitSpec(frameLunges: new[]
            {
                new SkillFrameLunge(stage: GunnerAttackRules.S30LungeStage, startFrame: lungeStartFrame, speed: lungeSpeed, decel: GunnerAttackRules.S30LungeDecel),
            });
        SkillRecipe recipe = new SkillRecipe(skillId,
                new[]
                {
                    new SkillStageSpec(motionIndex: motionIndex, attackInfoIndex: GunnerAttackRules.S30AttackInfoIndex,
                        damageRateColumn: GunnerAttackRules.S30DamageRateColumn, damageFixedColumn: GunnerAttackRules.S30DamageFixedColumn,
                        effectIndex: -1, effectFrame: 0, slides: false),
                },
                slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false,
                bodyHit: bodyHit)
            .WithRateSource(SkillRateSource.FromLevelColumn(rateColumn))
            .WithUnwired(new UnwiredColumn(false, GunnerAttackRules.S30ReservedColumn, UnwiredCategory.ReservedColumn));
        if (tableSkillId > 0)
        {
            recipe = recipe.WithTableSkill(tableSkillId);
        }
        if (originSkillId > 0)
        {
            recipe = recipe.WithOriginSkill(originSkillId);
        }
        if (holdMs > 0)
        {
            recipe = recipe.WithHold(new SkillHoldSpec(holdMs));
        }
        return recipe;
    }

    /// <summary>登记的 S30 的同形配方:帧触发前冲(登记的起始帧与速度)、不借表、没有出身、不保持。</summary>
    public static SkillRecipe RegisteredS30(int skillId)
    {
        return Shape(skillId, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame);
    }

    /// <summary>登记的 S31 的同形配方:没有前冲、借 <paramref name="lenderSkillId"/> 的表、出身是自己、保持最短 <see cref="GunnerAttackRules.S31MinHoldMs"/> 毫秒。</summary>
    public static SkillRecipe RegisteredS31(int skillId, int lenderSkillId)
    {
        return Shape(skillId, tableSkillId: lenderSkillId, originSkillId: skillId, holdMs: GunnerAttackRules.S31MinHoldMs);
    }
}
