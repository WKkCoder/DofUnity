using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(A):S21 的"跳跃射击发射数上限"这一份消费者的纯函数测试——枪种到属性号的对应、哪些 (属性号, 取值方式) 算有消费者、上限的算式(含保护上限)、
/// 方案的换上限、从增益里读加数(各枪种各读自己的列、加和后只取整一次、条件在跳射上下文里判、到期的不算、夹在 int 范围内)。
/// 全是合成数据:技能号、列值全是虚构的,S21 的形状只通过登记工厂 <see cref="SkillRecipes.GunnerBuffS21"/> 折出来。
/// </summary>
public sealed class GunnerShotCapPureTests
{
    // ------------------------------------------------------------------ 枪种 → 属性号

    [Theory]
    [InlineData(GunKinds.Revolver, BuffStatIds.InternalShotCapRevolver)]
    [InlineData(GunKinds.Auto, BuffStatIds.InternalShotCapAuto)]
    [InlineData(GunKinds.Musket, BuffStatIds.InternalShotCapMusket)]
    [InlineData(GunKinds.HandCannon, BuffStatIds.InternalShotCapHandCannon)]
    [InlineData(GunKinds.Bowgun, BuffStatIds.InternalShotCapBowgun)]
    public void EachOfTheFiveGunKindsReadsItsOwnInternalStat(int gunKind, int stat)
    {
        Assert.Equal(stat, GunnerBuffRules.ShotCapStatOf(gunKind));
    }

    [Theory]
    [InlineData(GunKinds.Unknown)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(100)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void AGunKindOutsideTheFiveHasNoShotCapStat(int gunKind)
    {
        Assert.Equal(-1, GunnerBuffRules.ShotCapStatOf(gunKind));
    }

    [Fact]
    public void TheFiveShotCapStatsAreDistinctAndAllInOneRun()
    {
        int[] stats = Enumerable.Range(0, 5).Select(GunnerBuffRules.ShotCapStatOf).ToArray();
        Assert.Equal(5, stats.Distinct().Count());
        Assert.Equal(stats[0], stats.Min());
        Assert.Equal(stats[4], stats.Max());
        Assert.Equal(4, stats[4] - stats[0]);
    }

    // ------------------------------------------------------------------ 有没有消费者

    [Theory]
    [InlineData(BuffStatIds.InternalShotCapRevolver)]
    [InlineData(BuffStatIds.InternalShotCapAuto)]
    [InlineData(BuffStatIds.InternalShotCapMusket)]
    [InlineData(BuffStatIds.InternalShotCapHandCannon)]
    [InlineData(BuffStatIds.InternalShotCapBowgun)]
    public void TheFiveShotCapStatsAreConsumedInSumModeOnly(int stat)
    {
        Assert.True(GunnerBuffRules.IsConsumed(stat, BuffValueMode.Sum));
        Assert.False(GunnerBuffRules.IsConsumed(stat, BuffValueMode.Percent));
    }

    [Theory]
    [InlineData(BuffStatIds.InternalRobotStrength)]
    [InlineData(BuffStatIds.InternalRobotIntelligence)]
    [InlineData(BuffStatIds.InternalFloatPower)]
    [InlineData(209)]
    [InlineData(215)]
    public void TheOtherInternalIdsAndTheNeighboursOfTheShotCapRunStayUnconsumed(int stat)
    {
        Assert.False(GunnerBuffRules.IsConsumed(stat, BuffValueMode.Sum));
        Assert.False(GunnerBuffRules.IsConsumed(stat, BuffValueMode.Percent));
    }

    // ------------------------------------------------------------------ 上限的算式

    [Fact]
    public void TheProtectiveCeilingIsAHugeFixedNumber()
    {
        Assert.Equal(1000, GunnerJumpShot.ShotCapCeiling);
    }

    [Theory]
    [InlineData(3, 0, 3)]
    [InlineData(3, 1, 4)]
    [InlineData(3, 2, 5)]
    [InlineData(1, 5, 6)]
    [InlineData(3, -1, 3)]
    [InlineData(3, -100, 3)]
    [InlineData(3, int.MinValue, 3)]
    [InlineData(1, 998, 999)]
    [InlineData(1, 999, 1000)]
    [InlineData(1, 1000, 1000)]
    [InlineData(1, 1001, 1000)]
    [InlineData(3, int.MaxValue, 1000)]
    [InlineData(999, 1, 1000)]
    [InlineData(1000, 0, 1000)]
    [InlineData(1000, 1, 1000)]
    [InlineData(1001, 1, 1001)]
    [InlineData(2000, 5, 2000)]
    [InlineData(2000, 0, 2000)]
    [InlineData(2000, -5, 2000)]
    [InlineData(int.MaxValue, 1, int.MaxValue)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue)]
    public void TheRaisedCapIsTheTableValueOrTheSumUpToTheCeilingWhicheverIsLarger(int table, int bonus, int expected)
    {
        Assert.Equal(expected, GunnerJumpShot.RaisedShotCap(table, bonus));
    }

    private static AirShotPlan SomePlan(int maxShots = 3)
    {
        return new AirShotPlan(maxShots, 41, 62, 1.25, 0.8, 55.5);
    }

    [Fact]
    public void ARaisedPlanKeepsEveryOtherFieldAndLeavesTheOriginalAlone()
    {
        AirShotPlan plan = SomePlan();
        AirShotPlan raised = GunnerJumpShot.WithBonusShots(plan, 4);
        Assert.NotSame(plan, raised);
        Assert.Equal(7, raised.MaxShots);
        Assert.Equal((41, 62, 1.25, 0.8, 55.5), (raised.DelayMs, raised.GapMs, raised.OpeningSpeed, raised.HolsterSpeed, raised.Impulse));
        Assert.Equal(3, plan.MaxShots);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void AnEmptyOrNegativeBonusReturnsTheSamePlanObject(int bonus)
    {
        AirShotPlan plan = SomePlan();
        Assert.Same(plan, GunnerJumpShot.WithBonusShots(plan, bonus));
    }

    [Fact]
    public void ATableCapAtOrAboveTheCeilingReturnsTheSamePlanObject()
    {
        AirShotPlan atCeiling = SomePlan(GunnerJumpShot.ShotCapCeiling);
        Assert.Same(atCeiling, GunnerJumpShot.WithBonusShots(atCeiling, 5));
        AirShotPlan above = SomePlan(GunnerJumpShot.ShotCapCeiling + 7);
        Assert.Same(above, GunnerJumpShot.WithBonusShots(above, 5));
        Assert.Equal(GunnerJumpShot.ShotCapCeiling + 7, above.MaxShots);
    }

    [Fact]
    public void AHugeBonusStopsAtTheCeilingAndANullPlanStaysNull()
    {
        Assert.Equal(GunnerJumpShot.ShotCapCeiling, GunnerJumpShot.WithBonusShots(SomePlan(), int.MaxValue).MaxShots);
        Assert.Null(GunnerJumpShot.WithBonusShots(null, 5));
        Assert.Null(GunnerJumpShot.WithBonusShots(null, 0));
    }

    // ------------------------------------------------------------------ 从增益里读加数

    private static readonly int[] Distinct = { 2, 3, 5, 7, 11 };

    /// <summary>挂一个只带给定属性项的增益(不走登记),用来构造登记折不出来的形状(小数值、别的取值方式、别的条件、别的属性号)。</summary>
    private static void Custom(HeroBuffs buffs, int skillId, params HeroBuffEntry[] entries)
    {
        HeroBuff buff = buffs.Apply(skillId, BuffStat.JumpPower, 0.0, 600000.0);
        Assert.NotNull(buff);
        buff.SetDetail(entries, null, BuffValueMode.Sum);
    }

    private static HeroBuffEntry Cap(int gunKind, double value, BuffValueMode mode = BuffValueMode.Sum, BuffCondition condition = BuffCondition.JumpShotOnly)
    {
        return new HeroBuffEntry(GunnerBuffRules.ShotCapStatOf(gunKind), mode, condition, value);
    }

    [Fact]
    public void NoBuffsAndANullContainerGiveNothing()
    {
        for (int kind = 0; kind < 5; kind++)
        {
            Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(null, kind));
            Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(new HeroBuffs(), kind));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EachGunKindReadsItsOwnColumnOfTheRegisteredBuff(int gunKind)
    {
        var buffs = new HeroBuffs();
        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, Distinct);
        Assert.Equal(Distinct[gunKind], GunnerBuffRules.JumpShotCapBonus(buffs, gunKind));
    }

    [Theory]
    [InlineData(GunKinds.Unknown)]
    [InlineData(5)]
    [InlineData(99)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void AGunKindWithoutAColumnGetsNothingEvenWhenEveryColumnIsPositive(int gunKind)
    {
        var buffs = new HeroBuffs();
        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(9));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, gunKind));
    }

    [Fact]
    public void AnUnknownGunKindReadsNothingEvenFromAnEntryCarryingTheNoStatSentinel()
    {
        // 枪种读不出属性号时 ShotCapStatOf 给 -1;消费者不能拿 -1 去匹配条目——哪怕有一条(登记里不会有、手工造的)条目的属性号恰好是 -1
        Assert.Equal(-1, GunnerBuffRules.ShotCapStatOf(GunKinds.Unknown));
        var buffs = new HeroBuffs();
        Custom(buffs, 931, Cap(GunKinds.Unknown, 7.0, condition: BuffCondition.None));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Unknown));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, 99));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Auto));            // 别的枪种当然也不读它
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-9)]
    public void AColumnThatIsZeroOrNegativeGivesNothingWhileTheOthersStayPositive(int value)
    {
        for (int kind = 0; kind < 5; kind++)
        {
            int[] caps = GunnerShotCapKit.All(9);
            caps[kind] = value;
            var buffs = new HeroBuffs();
            GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, caps);
            Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, kind));
            Assert.Equal(9, GunnerBuffRules.JumpShotCapBonus(buffs, (kind + 1) % 5));
        }
    }

    [Fact]
    public void RecastingTheSameSkillReplacesTheColumnsAndDifferentSkillsAddUp()
    {
        var buffs = new HeroBuffs();
        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(5));
        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, Distinct);                  // 同一个技能再放:旧的被换掉
        Assert.Equal(1, buffs.Count);
        Assert.Equal(Distinct[2], GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Musket));

        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.OtherSkill, GunnerShotCapKit.All(100));    // 另一个技能的:两份相加
        Assert.Equal(2, buffs.Count);
        Assert.Equal(Distinct[2] + 100, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Musket));
        Assert.Equal(Distinct[0] + 100, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Revolver));
    }

    [Fact]
    public void TheSumOfSeveralEntriesIsTruncatedOnceTowardZero()
    {
        var buffs = new HeroBuffs();
        Custom(buffs, 931, Cap(GunKinds.Auto, 0.6));
        Custom(buffs, 932, Cap(GunKinds.Auto, 0.6));
        Assert.Equal(1, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Auto));            // 0.6 + 0.6 = 1.2 → 1(各自取整再加会得 0)

        var single = new HeroBuffs();
        Custom(single, 931, Cap(GunKinds.Auto, 2.9));
        Assert.Equal(2, GunnerBuffRules.JumpShotCapBonus(single, GunKinds.Auto));

        var small = new HeroBuffs();
        Custom(small, 931, Cap(GunKinds.Auto, 0.99));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(small, GunKinds.Auto));

        var negative = new HeroBuffs();
        Custom(negative, 931, Cap(GunKinds.Auto, -0.5));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(negative, GunKinds.Auto));
    }

    [Fact]
    public void ANegativeEntryCancelsAPositiveOneAndTheTotalNeverGoesBelowZero()
    {
        var net = new HeroBuffs();
        Custom(net, 931, Cap(GunKinds.Bowgun, 5.0));
        Custom(net, 932, Cap(GunKinds.Bowgun, -3.0));
        Assert.Equal(2, GunnerBuffRules.JumpShotCapBonus(net, GunKinds.Bowgun));

        var below = new HeroBuffs();
        Custom(below, 931, Cap(GunKinds.Bowgun, 3.0));
        Custom(below, 932, Cap(GunKinds.Bowgun, -5.0));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(below, GunKinds.Bowgun));
    }

    [Fact]
    public void OnlySumModeEntriesOfTheGunKindsOwnStatCount()
    {
        var buffs = new HeroBuffs();
        Custom(buffs, 931,
            Cap(GunKinds.Musket, 40.0, BuffValueMode.Percent),                                      // 取值方式不对:不算
            Cap(GunKinds.Auto, 30.0),                                                               // 别的枪种的属性号:不算
            new HeroBuffEntry(BuffStatIds.PhysicalAttack, BuffValueMode.Sum, BuffCondition.JumpShotOnly, 20.0),   // 别的属性:不算
            new HeroBuffEntry(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 10.0),
            Cap(GunKinds.Musket, 4.0));                                                             // 唯一该算的
        Assert.Equal(4, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Musket));
        Assert.Equal(30, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Auto));
    }

    [Fact]
    public void TheEntryConditionIsJudgedInAJumpShotContextOfThatGunKind()
    {
        var buffs = new HeroBuffs();
        Custom(buffs, 931,
            Cap(GunKinds.Revolver, 3.0, condition: BuffCondition.None),
            Cap(GunKinds.Auto, 5.0, condition: BuffCondition.JumpShotOnly),
            Cap(GunKinds.Musket, 7.0, condition: BuffCondition.SkillWhitelist),                     // 普攻上下文没有技能号:永不成立
            Cap(GunKinds.HandCannon, 11.0, condition: BuffCondition.RevolverOnly),                  // 枪种是手炮,不是左轮:不成立
            Cap(GunKinds.Bowgun, 13.0, condition: BuffCondition.RevolverOnly));
        Assert.Equal(3, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Revolver));
        Assert.Equal(5, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Auto));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Musket));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.HandCannon));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Bowgun));

        var revolver = new HeroBuffs();
        Custom(revolver, 931, Cap(GunKinds.Revolver, 6.0, condition: BuffCondition.RevolverOnly));
        Assert.Equal(6, GunnerBuffRules.JumpShotCapBonus(revolver, GunKinds.Revolver));         // 条件里的枪种与读的枪种一致时成立
    }

    [Fact]
    public void ABuffIsCountedUntilTheStepItExpiresAndNotAfter()
    {
        var buffs = new HeroBuffs();
        GunnerShotCapKit.Aim(buffs, GunnerShotCapKit.AimSkill, Distinct, durationMs: 100.0);
        buffs.Advance(99.0);
        Assert.Equal(Distinct[3], GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.HandCannon));
        buffs.Advance(1.0);                                                                         // 正好走完:这一步失效
        Assert.Equal(0, buffs.Count);
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.HandCannon));
    }

    [Fact]
    public void AHugeColumnOrASumPastIntRangeIsClampedToIntMax()
    {
        var one = new HeroBuffs();
        GunnerShotCapKit.Aim(one, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(int.MaxValue));
        Assert.Equal(int.MaxValue, GunnerBuffRules.JumpShotCapBonus(one, GunKinds.Revolver));

        var two = new HeroBuffs();
        GunnerShotCapKit.Aim(two, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(int.MaxValue));
        GunnerShotCapKit.Aim(two, GunnerShotCapKit.OtherSkill, GunnerShotCapKit.All(int.MaxValue));
        Assert.Equal(int.MaxValue, GunnerBuffRules.JumpShotCapBonus(two, GunKinds.Bowgun));

        var justBelow = new HeroBuffs();
        Custom(justBelow, 931, Cap(GunKinds.Auto, int.MaxValue - 1.0));
        Assert.Equal(int.MaxValue - 1, GunnerBuffRules.JumpShotCapBonus(justBelow, GunKinds.Auto));
    }

    [Fact]
    public void ANonFiniteSumGivesNothingInsteadOfAnException()
    {
        var buffs = new HeroBuffs();
        Custom(buffs, 931, Cap(GunKinds.Auto, double.NaN));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(buffs, GunKinds.Auto));

        var negativeInfinity = new HeroBuffs();
        Custom(negativeInfinity, 931, Cap(GunKinds.Auto, double.NegativeInfinity));
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(negativeInfinity, GunKinds.Auto));

        var positiveInfinity = new HeroBuffs();
        Custom(positiveInfinity, 931, Cap(GunKinds.Auto, double.PositiveInfinity));
        Assert.Equal(int.MaxValue, GunnerBuffRules.JumpShotCapBonus(positiveInfinity, GunKinds.Auto));
    }
}

/// <summary>
/// 神枪手线 M4X(A)的会话级测试:合成枪手世界里走生产路径(职业档案造会话、主角穿一把标准枪、起跳按住攻击键),
/// 钉"S21 生效时这一轮跳射的发数上限 = 枪表值 + 这把枪的枪种那一列"——男女两个枪手、五个枪种、各种列值;增益到期、同技能重放、倒下、换房间之后回到(或带着)表值。
/// 标准枪的枪表发数上限是夹具里的虚构数(左轮 3、自动 2、火枪 3、手炮 1、弩 4)。
/// </summary>
public sealed class GunnerShotCapSessionTests : IDisposable
{
    private static readonly int[] TableCaps = { 3, 2, 3, 1, 4 };

    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    public static IEnumerable<object[]> JobsAndGuns()
    {
        foreach (int job in new[] { GunnerAimKit.MaleJob, GunnerAimKit.FemaleJob })
        {
            for (int gun = 0; gun < 5; gun++)
            {
                yield return new object[] { job, gun };
            }
        }
    }

    private RoomCombatSession Session(int job, int gun, bool vitals = false)
    {
        GunnerLookWorld w = _worlds.World(job);
        return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), vitals, 450, 500);
    }

    /// <summary>主角此刻要是起跳开枪,方案的发数上限是多少(走挂在主角上的那个委托,即会话的 PlanAirShot)。</summary>
    private static int PlannedCap(RoomCombatSession s)
    {
        Assert.NotNull(s.Hero.AirShotPlanSource);
        AirShotPlan plan = s.Hero.AirShotPlanSource(s.Hero);
        Assert.NotNull(plan);
        return plan.MaxShots;
    }

    private static void Tick(RoomCombatSession s, bool jump, bool press, bool held)
    {
        s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
        s.Update(10, 0, 0, press, jump);
    }

    /// <summary>原地起跳、第 12 步按下攻击键并一直按住,共 <paramref name="steps"/> 步;返回空中放行的总次数。</summary>
    private static long JumpAndHold(RoomCombatSession s, int steps = 360)
    {
        for (int i = 0; i < steps; i++)
        {
            Tick(s, i == 0, i == 12, i >= 12);
        }
        return s.Hero.AirShotReleases;
    }

    /// <summary>
    /// 起跳 → 第 12 步按下攻击键并一直按住,直到这一轮开枪序列结束(阶段回到"无")才松开,再空走 60 步让主角站稳(不留地面连击);返回这一跳里空中放行的次数。
    /// 按住到序列自己结束,所以放得多或放得少都看得出来。
    /// </summary>
    private static long OneJump(RoomCombatSession s)
    {
        long before = s.Hero.AirShotReleases;
        bool started = false;
        for (int k = 0; k < 400 && !(started && s.Hero.AirShotStage == AirShotStage.None); k++)
        {
            Tick(s, k == 0, k == 12, k >= 12);
            started |= s.Hero.AirShotStage != AirShotStage.None;
        }
        Assert.True(started && s.Hero.AirShotStage == AirShotStage.None, "开枪序列没有在 400 步内开始并结束");
        for (int k = 0; k < 60; k++)
        {
            Tick(s, false, false, false);
        }
        return s.Hero.AirShotReleases - before;
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void WithoutS21TheCapIsTheTableValueAndEveryReleaseHappens(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun);
        Assert.Equal(TableCaps[gun], PlannedCap(s));
        Assert.Equal(TableCaps[gun], JumpAndHold(s));
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void S21AddsExactlyTheColumnOfTheGunKindToTheCapAndTheSequenceReleasesThatManyShots(int job, int gun)
    {
        foreach (int bonus in new[] { 1, 2, 5 })
        {
            int[] caps = GunnerShotCapKit.All(9);            // 别的枪种的列都是 9(与任何一个测的加数都不同):读错列就对不上
            caps[gun] = bonus;
            RoomCombatSession s = Session(job, gun);
            GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, caps);
            Assert.Equal(TableCaps[gun] + bonus, PlannedCap(s));
            Assert.Equal(TableCaps[gun] + bonus, JumpAndHold(s));
        }
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void TheSameBuffGivesEveryGunKindItsOwnDistinctColumn(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, new[] { 2, 3, 5, 7, 6 });
        int[] columns = { 2, 3, 5, 7, 6 };
        Assert.Equal(TableCaps[gun] + columns[gun], PlannedCap(s));
        Assert.Equal(TableCaps[gun] + columns[gun], JumpAndHold(s));
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void ZeroOrNegativeColumnsLeaveTheTableCapAlone(int job, int gun)
    {
        foreach (int value in new[] { 0, -3 })
        {
            RoomCombatSession s = Session(job, gun);
            GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(value));
            Assert.Equal(TableCaps[gun], PlannedCap(s));
        }
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 0)]
    [InlineData(GunnerAimKit.MaleJob, 3)]
    [InlineData(GunnerAimKit.FemaleJob, 1)]
    [InlineData(GunnerAimKit.FemaleJob, 4)]
    public void AHugeColumnStopsAtTheProtectiveCeilingInThePlanAndTheRunStaysFinite(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(int.MaxValue));
        Assert.Equal(GunnerJumpShot.ShotCapCeiling, PlannedCap(s));
        long releases = JumpAndHold(s);
        Assert.InRange(releases, TableCaps[gun] + 12, GunnerJumpShot.ShotCapCeiling);       // 一次跳跃里放得出的发数受滞空时间限制,不会到保护上限
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 0)]
    [InlineData(GunnerAimKit.MaleJob, 4)]
    [InlineData(GunnerAimKit.FemaleJob, 2)]
    public void TheBonusIsFixedWhenTheSequenceBeginsSoAnExpiryInsideItDoesNotShortenIt(int job, int gun)
    {
        // 增益 500 毫秒:第 12 步(挂上后 130 毫秒)开始序列时还在,序列进行到一半(约第 50 步)到期
        RoomCombatSession s = Session(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 2), durationMs: 500.0);
        Assert.Equal(TableCaps[gun] + 2, JumpAndHold(s, 150));
        Assert.Equal(1, s.Buffs.Expired);
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 0)]
    [InlineData(GunnerAimKit.FemaleJob, 4)]
    public void AnS21ThatIsAliveAtThePlanMomentCountsEvenIfItExpiresRightAfterAndOneThatExpiredAStepEarlierDoesNot(int job, int gun)
    {
        // 第 12 步的更新前增益已走过 13 步(130 毫秒):135 毫秒的此刻还剩 5 毫秒,130 毫秒的此刻刚好走完
        RoomCombatSession alive = Session(job, gun);
        GunnerShotCapKit.Aim(alive.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 2), durationMs: 135.0);
        Assert.Equal(TableCaps[gun] + 2, JumpAndHold(alive, 150));

        RoomCombatSession gone = Session(job, gun);
        GunnerShotCapKit.Aim(gone.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 2), durationMs: 130.0);
        Assert.Equal(TableCaps[gun], JumpAndHold(gone, 150));
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 1)]
    [InlineData(GunnerAimKit.FemaleJob, 3)]
    public void TheNextJumpAfterTheBuffExpiredIsBackToTheTableCap(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 3), durationMs: 500.0);
        Assert.Equal(TableCaps[gun] + 3, OneJump(s));            // 第一跳:序列开始时增益还在(序列进行到一半到期,不缩短)
        Assert.Equal(1, s.Buffs.Expired);
        Assert.Equal(0, s.Buffs.Count);
        Assert.Equal(TableCaps[gun], PlannedCap(s));             // 现在问方案:回到表值
        Assert.Equal(TableCaps[gun], OneJump(s));                // 第二跳:增益早已到期,正好表值那么多发
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 2)]
    [InlineData(GunnerAimKit.FemaleJob, 0)]
    public void RecastingBeforeTheJumpReplacesTheColumnsAndTwoDifferentBuffsAddUp(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(6));
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 1));
        Assert.Equal(1, s.Buffs.Count);
        Assert.Equal(TableCaps[gun] + 1, PlannedCap(s));

        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.OtherSkill, GunnerShotCapKit.Only(gun, 2));
        Assert.Equal(2, s.Buffs.Count);
        Assert.Equal(TableCaps[gun] + 3, PlannedCap(s));
        Assert.Equal(TableCaps[gun] + 3, JumpAndHold(s));
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 4)]
    [InlineData(GunnerAimKit.FemaleJob, 2)]
    public void DyingTakesTheBuffOffAndTheCapIsTheTableValueAgain(int job, int gun)
    {
        RoomCombatSession s = Session(job, gun, vitals: true);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 2));
        Assert.Equal(TableCaps[gun] + 2, PlannedCap(s));
        s.Vitals.Damage(s.Vitals.Hp);
        Assert.True(s.HeroDead);
        Tick(s, false, false, false);
        Assert.Equal(0, s.Buffs.Count);
        Assert.Equal(TableCaps[gun], PlannedCap(s));
    }

    [Theory]
    [InlineData(GunnerAimKit.MaleJob, 3)]
    [InlineData(GunnerAimKit.FemaleJob, 1)]
    public void TheBuffFollowsTheHeroToTheNextRoomWithItsColumnsButAnExpiredOneDoesNot(int job, int gun)
    {
        RoomCombatSession first = Session(job, gun);
        GunnerShotCapKit.Aim(first.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.Only(gun, 4), durationMs: 200.0);

        RoomCombatSession carried = Session(job, gun);
        carried.Buffs.CopyStateFrom(first.Buffs);                      // 换房间:新房间的容器抄过来(宿主与副本会话都走这一条)
        Assert.Equal(TableCaps[gun] + 4, PlannedCap(carried));
        Assert.Equal(TableCaps[gun] + 4, OneJump(carried));            // 序列开始时(130 毫秒)还没到期,所以这一跳多 4 发

        for (int i = 0; i < 25; i++)
        {
            first.Update(10, 0, 0, false, false);                      // 旧房间里等它到期
        }
        Assert.Equal(0, first.Buffs.Count);
        RoomCombatSession late = Session(job, gun);
        late.Buffs.CopyStateFrom(first.Buffs);
        Assert.Equal(TableCaps[gun], PlannedCap(late));
    }

    [Fact]
    public void AnS21CastThroughTheRealCastChainGivesTheColumnsOfTheSlotsLevelToTheConsumer()
    {
        const int skillId = 941;
        SkillDef def = GunnerBuffKit.Def(skillId, 2, new[] { 1000, 1000 }, new[] { 10, 10 }, null, null,
            new[] { GunnerShotCapKit.Row(GunnerShotCapKit.All(1), 4100), GunnerShotCapKit.Row(new[] { 2, 3, 5, 7, 11 }, 4200) });
        var skills = new HeroSkills(new[] { new HeroSkillSlot(SkillKeys.A, skillId, 2, def) { Buff = SkillRecipes.GunnerBuffS21(skillId) } }, null, JobCombatProfile.GunnerJob);
        using var arena = new GunnerBuffKit.Arena(skills);
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        HeroBuff buff = Assert.Single(arena.Session.Buffs.Active);
        Assert.Equal(4200.0, buff.DurationMs);
        int[] expected = { 2, 3, 5, 7, 11 };
        for (int kind = 0; kind < 5; kind++)
        {
            Assert.Equal(expected[kind], GunnerBuffRules.JumpShotCapBonus(arena.Session.Buffs, kind));
        }
        Assert.Equal(0, GunnerBuffRules.JumpShotCapBonus(arena.Session.Buffs, GunKinds.Unknown));
    }
}
