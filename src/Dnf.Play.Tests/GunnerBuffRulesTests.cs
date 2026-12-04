using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4 的属性消费规则(<see cref="GunnerBuffRules"/>):攻击力合计公式、取值方式、六条消费路径(0/1 的加和与倍率格、6/7 的百分点、50 的暴击加成、
/// 持有物的列 A 与列 B)、四种生效条件、"攻击力增加%"落点的单点切换。全是合成数据:技能号与列值都是虚构的,期望值逐条手算,算式写在注释里。
/// 能取 float 精确值的地方都选 25、50 这类 × 0.01 之后仍正好落在 float 上的数。
/// </summary>
public sealed class GunnerBuffRulesTests
{
    private const int SkillA = 901;
    private const int SkillB = 902;
    private const int SkillC = 903;

    private static GunnerShotContext Shot(bool jump = false, int gunKind = GunKinds.Unknown, int skillId = 0, bool usesHolding = false, bool typeMatches = false)
    {
        return new GunnerShotContext(jump, gunKind, skillId, usesHolding, typeMatches);
    }

    private static HeroBuffEntry E(int stat, BuffValueMode mode, BuffCondition condition, double value)
    {
        return new HeroBuffEntry(stat, mode, condition, value);
    }

    /// <summary>挂一个带属性项的增益(主属性取第一项的属性号;白名单与主属性的取值方式按参数)。</summary>
    private static HeroBuff Add(HeroBuffs buffs, int skillId, BuffValueMode primaryMode, double amount, int[] whitelist, params HeroBuffEntry[] entries)
    {
        HeroBuff buff = buffs.Apply(skillId, (BuffStat)(entries.Length > 0 ? entries[0].StatType : 0), amount, 60000);
        buff.SetDetail(entries, whitelist ?? Array.Empty<int>(), primaryMode);
        return buff;
    }

    private static HeroBuffs OneBuff(params HeroBuffEntry[] entries)
    {
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Percent, 0, null, entries);
        return buffs;
    }

    private static void AssertNeutral(ShotBuffEffects fx)
    {
        Assert.True(fx.IsNeutral);
        Assert.Equal((0, 0, 1.0f, 1.0f), (fx.PhysicalAttackSum, fx.MagicalAttackSum, fx.PhysicalAttackMultiplier, fx.MagicalAttackMultiplier));
        Assert.Equal((0.0f, 0.0f, 0.0f), (fx.PhysicalAdditionalPercent, fx.MagicalAdditionalPercent, fx.CriticalAdd));
        Assert.Equal((0.0f, 0.0f, 0.0f), (fx.HumanRateAdd, fx.FortRateAdd, fx.MonsterRateAdd));
    }

    // ------------------------------------------------------------------ 没有增益、没有上下文

    [Fact]
    public void WithoutBuffsHoldingOrContextEverythingIsNeutralAndThePanelPassesThroughUnchanged()
    {
        AssertNeutral(GunnerBuffRules.Evaluate(null, default));
        AssertNeutral(GunnerBuffRules.Evaluate(new HeroBuffs(), default));
        AssertNeutral(GunnerBuffRules.Evaluate(new HeroBuffs(), Shot(jump: true, gunKind: GunKinds.Revolver, skillId: SkillA, usesHolding: true, typeMatches: true)));
        ShotBuffEffects fx = GunnerBuffRules.Evaluate(null, default);
        Assert.Equal((50, 100, 0), (fx.PhysicalAttackTotal(50), fx.MagicalAttackTotal(100), fx.PhysicalAttackTotal(0)));
    }

    [Fact]
    public void TheDefaultContextSatisfiesNoCondition()
    {
        GunnerShotContext none = default;
        Assert.Equal((false, GunKinds.Unknown, 0, false, false), (none.IsJumpShot, none.GunKind, none.SkillId, none.UsesHolding, none.TargetTypeMatches));
        // 填了枪种的上下文把枪种原样读回(枪种内部按 +1 存,为的是让 default 是"枪种未知"而不是"左轮")
        Assert.Equal(GunKinds.Revolver, Shot(gunKind: GunKinds.Revolver).GunKind);
        Assert.Equal(GunKinds.Bowgun, Shot(gunKind: GunKinds.Bowgun).GunKind);
        Assert.Equal(GunKinds.Unknown, Shot().GunKind);
    }

    // ------------------------------------------------------------------ 攻击力合计公式

    [Theory]
    [InlineData(100, 0, 1.0f, 100)]         // 没有百分比项:面板 + 加和,不动
    [InlineData(100, 20, 1.0f, 120)]
    [InlineData(100, 20, 1.5f, 180)]        // (100 + 20) × 1.5:先加和、后乘倍率(反过来 100 × 1.5 + 20 = 170)
    [InlineData(100, 20, 1.25f, 150)]       // 120 × 1.25
    [InlineData(101, 0, 1.25f, 126)]        // 126.25 向零取整
    [InlineData(-101, 0, 1.25f, -126)]      // −126.25 向零取整(不是向下取整的 −127)
    [InlineData(0, 0, 3.0f, 0)]
    [InlineData(-2000, 0, 1.0f, -1500)]     // 下限 −1500 对任何倍率都生效
    [InlineData(-1500, 0, 1.0f, -1500)]     // 正好在下限上
    [InlineData(-1501, 0, 1.0f, -1500)]     // 低一点就被抬到下限
    [InlineData(-1499, 0, 1.0f, -1499)]     // 高一点不动
    [InlineData(-1000, 0, 1.4f, -1400)]     // 乘完仍在下限之上
    [InlineData(-1000, 0, 1.6f, -1500)]     // 乘完是 −1600,抬到 −1500
    [InlineData(-1200, -300, 1.0f, -1500)]  // 加和也算进来再比下限
    public void TheAttackTotalIsTheTruncatedProductOfPanelPlusSumAndTheMultiplierWithAFloor(int panel, int sum, float multiplier, int expected)
    {
        Assert.Equal(expected, GunnerBuffRules.AttackTotal(panel, sum, multiplier));
    }

    [Fact]
    public void TheClientConstantsAreTheOnesTheLedgerWillRecord()
    {
        Assert.Equal(1200, GunnerBuffRules.FadeWindowMs);
        Assert.Equal(-1500, GunnerBuffRules.AttackTotalFloor);
        Assert.Equal(0.01f, GunnerBuffRules.ValueUnit);
    }

    [Theory]
    [InlineData(12.9, 12)]
    [InlineData(-12.9, -12)]
    [InlineData(0.99, 0)]
    [InlineData(-0.99, 0)]
    [InlineData(7.0, 7)]
    [InlineData(-3.0, -3)]
    public void ValuesBecomeIntegersByTruncationTowardZero(double value, int expected)
    {
        Assert.Equal(expected, GunnerBuffRules.ToInt(value));
    }

    // ------------------------------------------------------------------ 属性号 0 / 1:加和与倍率格

    [Fact]
    public void ModeZeroAttackBuffsFeedTheSumsTheSameWayTheMagicalBuffAlwaysDidAndTruncateTowardZero()
    {
        var buffs = new HeroBuffs();
        buffs.Apply(SkillA, BuffStat.MagicalAttack, 40.9, 60000);                  // 魔法攻击力加和(E-141 的既有登记形态)
        buffs.Apply(SkillB, (BuffStat)BuffStatIds.PhysicalAttack, -7.9, 60000);    // 物理攻击力加和,负数也向零取整
        ShotBuffEffects fx = GunnerBuffRules.Evaluate(buffs, default);
        Assert.Equal((-7, 40), (fx.PhysicalAttackSum, fx.MagicalAttackSum));
        Assert.Equal((1.0f, 1.0f), (fx.PhysicalAttackMultiplier, fx.MagicalAttackMultiplier));
        Assert.Equal(43, fx.PhysicalAttackTotal(50));                                // 面板 50 + 加和 −7
        Assert.Equal(140, fx.MagicalAttackTotal(100));                               // 面板 100 + 加和 40
    }

    [Fact]
    public void ModeNonZeroAttackEntriesAddValueTimesAHundredthToTheMultiplierCellAndStayOutOfTheSums()
    {
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Percent, 0, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 25), E(BuffStatIds.MagicalAttack, BuffValueMode.Percent, BuffCondition.None, 50));
        ShotBuffEffects one = GunnerBuffRules.Evaluate(buffs, default);
        Assert.Equal((1.25f, 1.5f), (one.PhysicalAttackMultiplier, one.MagicalAttackMultiplier));      // 1 + 25 × 0.01、1 + 50 × 0.01
        Assert.Equal((0, 0), (one.PhysicalAttackSum, one.MagicalAttackSum));                              // 百分比项不进整数加和

        Add(buffs, SkillB, BuffValueMode.Percent, 0, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 50));
        ShotBuffEffects two = GunnerBuffRules.Evaluate(buffs, default);
        Assert.Equal(1.75f, two.PhysicalAttackMultiplier);                                                // 1 + 0.25 + 0.5:两个增益的百分比相加,不是相乘
        Assert.Equal(1.5f, two.MagicalAttackMultiplier);
        Assert.Equal(175, two.PhysicalAttackTotal(100));                                                  // 100 × 1.75
        Assert.Equal(150, two.MagicalAttackTotal(100));
    }

    [Fact]
    public void ASumModeEntryOfTheAttackStatsIsNotAMultiplierEntryAndHasNoConsumerHere()
    {
        // 额外属性里加和模式的攻击力项:这里没有消费者(既有增益的额外属性也一直只是记录);只有主属性的加和经 HeroBuffs.Total 进来
        ShotBuffEffects fx = GunnerBuffRules.Evaluate(OneBuff(E(BuffStatIds.PhysicalAttack, BuffValueMode.Sum, BuffCondition.None, 25), E(BuffStatIds.MagicalAttack, BuffValueMode.Sum, BuffCondition.None, 25)), default);
        AssertNeutral(fx);
    }

    [Fact]
    public void ThePercentModePrimaryStatStaysOutOfHeroBuffsTotalAndTheSumModeOneGoesIn()
    {
        var buffs = new HeroBuffs();
        HeroBuff percent = Add(buffs, SkillA, BuffValueMode.Percent, 30, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 30));
        Assert.Equal(0.0, buffs.Total((BuffStat)BuffStatIds.PhysicalAttack));        // 百分比模式的主属性不进加和
        Add(buffs, SkillB, BuffValueMode.Sum, 12, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Sum, BuffCondition.None, 12));
        Assert.Equal(12.0, buffs.Total((BuffStat)BuffStatIds.PhysicalAttack));       // 加和模式的进
        buffs.Apply(SkillC, (BuffStat)BuffStatIds.PhysicalAttack, 8, 60000);          // 没挂属性项的老式增益:缺省就是加和
        Assert.Equal(20.0, buffs.Total((BuffStat)BuffStatIds.PhysicalAttack));
        Assert.Equal(BuffValueMode.Percent, percent.Mode);
        Assert.Equal(BuffValueMode.Sum, buffs.Find(SkillC).Mode);
    }

    // ------------------------------------------------------------------ 属性号 6 / 7:百分点,只认百分比

    [Fact]
    public void TheAlternativeAttackUpIdsAddTruncatedPercentagePointsAndOnlyInPercentMode()
    {
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Percent, 0, null,
            E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 12.9),
            E(BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, -12.9));
        ShotBuffEffects one = GunnerBuffRules.Evaluate(buffs, default);
        Assert.Equal((12.0f, -12.0f), (one.PhysicalAdditionalPercent, one.MagicalAdditionalPercent));    // 每一项各自向零取整
        Assert.Equal((1.0f, 1.0f), (one.PhysicalAttackMultiplier, one.MagicalAttackMultiplier));          // 不碰倍率格

        Add(buffs, SkillB, BuffValueMode.Percent, 0, null, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 7.9));
        Assert.Equal(19.0f, GunnerBuffRules.Evaluate(buffs, default).PhysicalAdditionalPercent);          // 12 + 7:先取整再相加

        // 加和模式的 6 / 7 没有消费者
        AssertNeutral(GunnerBuffRules.Evaluate(OneBuff(E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Sum, BuffCondition.None, 30), E(BuffStatIds.MagicalAttackPercent, BuffValueMode.Sum, BuffCondition.None, 30)), default));
    }

    [Fact]
    public void TheAttackUpLandingPointIsOneSwitchAndBothCandidatesReachTheirOwnCell()
    {
        foreach (GunnerBuffRules.AttackUpMapping mapping in new[] { GunnerBuffRules.AttackUpMapping.MultiplierCell, GunnerBuffRules.AttackUpMapping.PercentSumCell })
        {
            GunnerBuffRules.AttackUpStats(mapping, out int physical, out int magical);
            ShotBuffEffects fx = GunnerBuffRules.Evaluate(OneBuff(E(physical, BuffValueMode.Percent, BuffCondition.None, 50), E(magical, BuffValueMode.Percent, BuffCondition.None, 25)), default);
            if (mapping == GunnerBuffRules.AttackUpMapping.MultiplierCell)
            {
                // 候选一:倍率格 1 + 0.5、1 + 0.25;百分点格不动
                Assert.Equal((1.5f, 1.25f, 0.0f, 0.0f), (fx.PhysicalAttackMultiplier, fx.MagicalAttackMultiplier, fx.PhysicalAdditionalPercent, fx.MagicalAdditionalPercent));
            }
            else
            {
                // 候选二:百分点 50、25;倍率格不动
                Assert.Equal((1.0f, 1.0f, 50.0f, 25.0f), (fx.PhysicalAttackMultiplier, fx.MagicalAttackMultiplier, fx.PhysicalAdditionalPercent, fx.MagicalAdditionalPercent));
            }
        }
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int chosenPhysical, out int chosenMagical);
        Assert.Equal((BuffStatIds.PhysicalAttack, BuffStatIds.MagicalAttack), (chosenPhysical, chosenMagical));      // 缺省取候选一
    }

    // ------------------------------------------------------------------ 属性号 50:暴击伤害加成

    [Fact]
    public void CriticalDamageEntriesAddAHundredthOfTheirSumModeValueAndPercentModeIsIgnored()
    {
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Sum, 25, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 25));
        Assert.Equal(0.25f, GunnerBuffRules.Evaluate(buffs, default).CriticalAdd);                        // 25 × 0.01
        Add(buffs, SkillB, BuffValueMode.Sum, 50, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 50));
        Assert.Equal(0.75f, GunnerBuffRules.Evaluate(buffs, default).CriticalAdd);                        // 0.25 + 0.5
        AssertNeutral(GunnerBuffRules.Evaluate(OneBuff(E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Percent, BuffCondition.None, 50)), default));
    }

    [Theory]
    [InlineData(BuffStatIds.MaxHpPercent)]
    [InlineData(BuffStatIds.MoveSpeedPercent)]
    [InlineData(BuffStatIds.GoodHit)]
    [InlineData(BuffStatIds.InternalRobotStrength)]
    [InlineData(BuffStatIds.InternalRobotIntelligence)]
    [InlineData(BuffStatIds.InternalFloatPower)]
    [InlineData(BuffStatIds.InternalShotCapRevolver)]
    [InlineData(BuffStatIds.InternalShotCapBowgun)]
    public void StatsWithoutAConsumerChangeNothingInEitherMode(int stat)
    {
        foreach (BuffValueMode mode in new[] { BuffValueMode.Sum, BuffValueMode.Percent })
        {
            AssertNeutral(GunnerBuffRules.Evaluate(OneBuff(E(stat, mode, BuffCondition.None, 50)), Shot(jump: true, gunKind: GunKinds.Revolver, usesHolding: true, typeMatches: true)));
            Assert.False(GunnerBuffRules.IsConsumed(stat, mode));
        }
    }

    [Fact]
    public void TheConsumerTableMatchesTheClientsPerTypeSemantics()
    {
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalAttack, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalAttack, BuffValueMode.Percent));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.MagicalAttack, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.MagicalAttack, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(BuffStatIds.MagicalAttackPercent, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent));
        Assert.True(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum));
        Assert.False(GunnerBuffRules.IsConsumed(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(BuffStatIds.JumpPower, BuffValueMode.Sum));
    }

    // ------------------------------------------------------------------ 四种生效条件

    [Fact]
    public void TheJumpShotConditionOnlyHoldsOnJumpShots()
    {
        HeroBuffs buffs = OneBuff(E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 50), E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.JumpShotOnly, 25));
        ShotBuffEffects air = GunnerBuffRules.Evaluate(buffs, Shot(jump: true));
        Assert.Equal((1.5f, 0.25f), (air.PhysicalAttackMultiplier, air.CriticalAdd));
        AssertNeutral(GunnerBuffRules.Evaluate(buffs, Shot(jump: false, gunKind: GunKinds.Revolver, skillId: SkillA)));
        AssertNeutral(GunnerBuffRules.Evaluate(buffs, default));
    }

    [Theory]
    [InlineData(GunKinds.Revolver, true)]
    [InlineData(GunKinds.Auto, false)]
    [InlineData(GunKinds.Musket, false)]
    [InlineData(GunKinds.HandCannon, false)]
    [InlineData(GunKinds.Bowgun, false)]
    [InlineData(GunKinds.Unknown, false)]
    public void TheRevolverConditionOnlyHoldsForTheRevolverKind(int gunKind, bool applies)
    {
        HeroBuffs buffs = OneBuff(E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.RevolverOnly, 25));
        Assert.Equal(applies ? 0.25f : 0.0f, GunnerBuffRules.Evaluate(buffs, Shot(gunKind: gunKind)).CriticalAdd);
        Assert.Equal(applies, GunnerBuffRules.ConditionHolds(BuffCondition.RevolverOnly, null, Shot(gunKind: gunKind)));
    }

    [Fact]
    public void TheRevolverConditionIsNotTheJumpShotCondition()
    {
        HeroBuffs buffs = OneBuff(E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.RevolverOnly, 25));
        Assert.Equal(0.25f, GunnerBuffRules.Evaluate(buffs, Shot(jump: false, gunKind: GunKinds.Revolver)).CriticalAdd);
        Assert.Equal(0.0f, GunnerBuffRules.Evaluate(buffs, Shot(jump: true, gunKind: GunKinds.Auto)).CriticalAdd);
    }

    [Fact]
    public void AnEmptySkillWhitelistNeverAppliesAndAFilledOneMatchesOnlyItsOwnNonZeroSkills()
    {
        HeroBuffEntry entry = E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 50);

        var empty = new HeroBuffs();
        Add(empty, SkillA, BuffValueMode.Percent, 0, Array.Empty<int>(), entry);
        foreach (int skill in new[] { 0, SkillA, SkillB })
        {
            AssertNeutral(GunnerBuffRules.Evaluate(empty, Shot(skillId: skill)));       // 空名单 = 永不生效(名单内容由 M5 填)
        }

        var filled = new HeroBuffs();
        Add(filled, SkillA, BuffValueMode.Percent, 0, new[] { SkillB, SkillC }, entry);
        Assert.Equal(1.5f, GunnerBuffRules.Evaluate(filled, Shot(skillId: SkillB)).PhysicalAttackMultiplier);
        Assert.Equal(1.5f, GunnerBuffRules.Evaluate(filled, Shot(skillId: SkillC)).PhysicalAttackMultiplier);
        AssertNeutral(GunnerBuffRules.Evaluate(filled, Shot(skillId: SkillA)));         // 不在名单里
        AssertNeutral(GunnerBuffRules.Evaluate(filled, Shot(skillId: 0)));              // 普攻不算技能

        var withZero = new HeroBuffs();
        Add(withZero, SkillA, BuffValueMode.Percent, 0, new[] { 0 }, entry);
        AssertNeutral(GunnerBuffRules.Evaluate(withZero, Shot(skillId: 0)));            // 名单里写了 0 也不让普攻沾光
    }

    [Fact]
    public void TheWhitelistBelongsToTheBuffThatCarriesItAndNotToOtherBuffs()
    {
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Percent, 0, new[] { SkillB }, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 50));
        Add(buffs, SkillC, BuffValueMode.Percent, 0, new[] { SkillA }, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 25));
        Assert.Equal(1.5f, GunnerBuffRules.Evaluate(buffs, Shot(skillId: SkillB)).PhysicalAttackMultiplier);          // 只有第一个增益的名单有它
        Assert.Equal(1.25f, GunnerBuffRules.Evaluate(buffs, Shot(skillId: SkillA)).PhysicalAttackMultiplier);         // 只有第二个增益的名单有它
        AssertNeutral(GunnerBuffRules.Evaluate(buffs, Shot(skillId: SkillC)));                                         // 两个名单里都没有
    }

    [Fact]
    public void AnUnknownConditionValueNeverHoldsWhileNoConditionAlwaysDoes()
    {
        // 未知的条件值一律不生效(防御性:枚举之外的值不当成"无条件")
        Assert.False(GunnerBuffRules.ConditionHolds((BuffCondition)99, null, Shot(jump: true, gunKind: GunKinds.Revolver, skillId: SkillA)));
        Assert.True(GunnerBuffRules.ConditionHolds(BuffCondition.None, null, default));
    }

    // ------------------------------------------------------------------ 持有物(列 A、列 B)

    private static readonly int[][] HoldingRows =
    {
        new[] { 6, 20, 30, 40, 50, 60 },
        new[] { 8, 21, 31, 41, 51, 61 },
    };

    private static GunnerHolding Hold(AdditionalPercentKind kindA, ConditionalRateTarget targetB, bool needsTypeMatch, int level = 2, int columnA = 1, int columnB = 2)
    {
        var spec = new GunnerHoldingSpec("X1", 0, 0, columnA, kindA, columnB, targetB, needsTypeMatch, 951, 0);
        SkillDef def = GunnerBuffKit.Def(SkillA, 2, new[] { 100, 100 }, new[] { 1, 1 }, new[] { 100, 100 }, new[] { 0 }, HoldingRows);
        return GunnerHolding.Create(spec, SkillA, level, def, 0, null);
    }

    [Fact]
    public void AHoldingOnlyCountsWhenTheShotUsesItAndItIsStillThere()
    {
        var buffs = new HeroBuffs();
        buffs.LoadHolding(Hold(AdditionalPercentKind.Physical, ConditionalRateTarget.Fort, false));
        AssertNeutral(GunnerBuffRules.Evaluate(buffs, Shot(usesHolding: false)));                 // 这一发没从持有物里扣弹药:不算
        ShotBuffEffects fx = GunnerBuffRules.Evaluate(buffs, Shot(usesHolding: true));
        Assert.Equal((21.0f, 0.0f, 31.0f), (fx.PhysicalAdditionalPercent, fx.MagicalAdditionalPercent, fx.FortRateAdd));   // 2 级:列 1 = 21、列 2 = 31
        Assert.Equal((0.0f, 0.0f), (fx.HumanRateAdd, fx.MonsterRateAdd));

        // 弹药打光、淡出走完:持有物对象还在,但已失效,不再算
        Assert.True(buffs.Holding.Active);
        for (int i = 0; i < 8; i++)
        {
            Assert.True(buffs.Holding.Consume());
        }
        buffs.Advance(1199);
        Assert.True(GunnerBuffRules.Evaluate(buffs, Shot(usesHolding: true)).PhysicalAdditionalPercent > 0.0f);          // 淡出窗口还没走完
        buffs.Advance(1);
        AssertNeutral(GunnerBuffRules.Evaluate(buffs, Shot(usesHolding: true)));
    }

    [Fact]
    public void ColumnAGoesToThePhysicalOrTheMagicalSideByTheSpec()
    {
        var physical = new HeroBuffs();
        physical.LoadHolding(Hold(AdditionalPercentKind.Physical, ConditionalRateTarget.None, false));
        ShotBuffEffects p = GunnerBuffRules.Evaluate(physical, Shot(usesHolding: true));
        Assert.Equal((21.0f, 0.0f), (p.PhysicalAdditionalPercent, p.MagicalAdditionalPercent));

        var magical = new HeroBuffs();
        magical.LoadHolding(Hold(AdditionalPercentKind.Magical, ConditionalRateTarget.None, false));
        ShotBuffEffects m = GunnerBuffRules.Evaluate(magical, Shot(usesHolding: true));
        Assert.Equal((0.0f, 21.0f), (m.PhysicalAdditionalPercent, m.MagicalAdditionalPercent));
        Assert.Equal((0.0f, 0.0f, 0.0f), (m.HumanRateAdd, m.FortRateAdd, m.MonsterRateAdd));           // 列 B 没指定落点:不进任何条件率
    }

    [Theory]
    [InlineData(ConditionalRateTarget.Human, false, true, 31f, 0f, 0f)]
    [InlineData(ConditionalRateTarget.Fort, false, true, 0f, 31f, 0f)]
    [InlineData(ConditionalRateTarget.Monster, false, true, 0f, 0f, 31f)]
    [InlineData(ConditionalRateTarget.Fort | ConditionalRateTarget.Monster, false, true, 0f, 31f, 31f)]
    [InlineData(ConditionalRateTarget.Human | ConditionalRateTarget.Fort | ConditionalRateTarget.Monster, false, true, 31f, 31f, 31f)]
    [InlineData(ConditionalRateTarget.Monster, true, true, 0f, 0f, 31f)]      // 要求类型符合、调用方说符合:落
    [InlineData(ConditionalRateTarget.Monster, true, false, 0f, 0f, 0f)]      // 要求类型符合、调用方说不符合:不落
    [InlineData(ConditionalRateTarget.Fort, false, false, 0f, 31f, 0f)]       // 不要求类型符合:类型不符也落(护甲类别由伤害结构的开关去挡)
    [InlineData(ConditionalRateTarget.None, false, true, 0f, 0f, 0f)]
    public void ColumnBGoesToTheRatesTheSpecNamesAndOnlyWhenTheTypeMatchesIfTheSpecAsksForIt(ConditionalRateTarget target, bool needsTypeMatch, bool typeMatches,
        float human, float fort, float monster)
    {
        var buffs = new HeroBuffs();
        buffs.LoadHolding(Hold(AdditionalPercentKind.Physical, target, needsTypeMatch));
        ShotBuffEffects fx = GunnerBuffRules.Evaluate(buffs, Shot(usesHolding: true, typeMatches: typeMatches));
        Assert.Equal((human, fort, monster), (fx.HumanRateAdd, fx.FortRateAdd, fx.MonsterRateAdd));
    }

    [Fact]
    public void TheHoldingAddsToWhatTheTimedBuffsAlreadyGiveAndTheOrderOfLoadingDoesNotMatter()
    {
        // 跳射 + 左轮 + 技能 B + 用持有物:S21 式(跳射限定的攻击力 50%)、S24 式(左轮限定的暴击 25)、S25 式(白名单 B 的攻击力 25%)、持有物(物理列 A = 21)全部叠上
        var buffs = new HeroBuffs();
        Add(buffs, SkillA, BuffValueMode.Percent, 0, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 50));
        Add(buffs, SkillB, BuffValueMode.Sum, 25, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.RevolverOnly, 25));
        Add(buffs, SkillC, BuffValueMode.Percent, 0, new[] { SkillB }, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 25));
        buffs.LoadHolding(Hold(AdditionalPercentKind.Physical, ConditionalRateTarget.Fort, false));

        ShotBuffEffects all = GunnerBuffRules.Evaluate(buffs, Shot(jump: true, gunKind: GunKinds.Revolver, skillId: SkillB, usesHolding: true));
        Assert.Equal(1.75f, all.PhysicalAttackMultiplier);       // 1 + 0.5 + 0.25
        Assert.Equal(0.25f, all.CriticalAdd);
        Assert.Equal((21.0f, 31.0f), (all.PhysicalAdditionalPercent, all.FortRateAdd));

        // 去掉一个条件就少一份贡献
        Assert.Equal(1.25f, GunnerBuffRules.Evaluate(buffs, Shot(jump: false, gunKind: GunKinds.Revolver, skillId: SkillB, usesHolding: true)).PhysicalAttackMultiplier);
        Assert.Equal(1.5f, GunnerBuffRules.Evaluate(buffs, Shot(jump: true, gunKind: GunKinds.Auto, skillId: 0, usesHolding: true)).PhysicalAttackMultiplier);
        Assert.Equal(0.0f, GunnerBuffRules.Evaluate(buffs, Shot(jump: true, gunKind: GunKinds.Auto, skillId: SkillB, usesHolding: true)).CriticalAdd);
        Assert.Equal(0.0f, GunnerBuffRules.Evaluate(buffs, Shot(jump: true, gunKind: GunKinds.Revolver, skillId: SkillB, usesHolding: false)).FortRateAdd);
    }
}
