using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4 的四条弹药制增益(匿名号 S04 S05 S06 S10,状态 0x0d 两段投掷 + 持有物)走会话:阶段 0 的时长是施法时间(按技能等级取、按施法速度折算)、
/// 阶段 1 的时长是 [static data] 第 0 位(0 = 马上到时)、两段姿势、进入阶段 1 的那一步装载持有物、阶段 0 被打断就没有装载、同技能再放与四条互斥、
/// 被动加成、各条的列与模式序号、耗弹接口、淡出与失效、倒下清空、换房间抄过去。
/// 技能是合成的(三级、六列,列值全是虚构数),配方走登记表的公开工厂、技能号由测试自己给;施法时间第 1 级 100、第 3 级 300 毫秒(中间线性插值),阶段 1 时长 150 毫秒。
/// 放出那一步主角也走 10 毫秒,所以第 n 步结束时阶段机里是 10n 毫秒。
/// </summary>
public sealed class GunnerAmmoTests
{
    private const int SkillId = 901;
    private const int OtherSkillId = 902;
    private const int PassiveId = 951;
    private const int Mp = 20;
    private const int Cooldown = 3000;
    private const int ShootMs = 150;

    // 三级、六列:第 0 列是弹药数,其余是各条自己的列;全是虚构的
    private static readonly int[][] Rows =
    {
        new[] { 6, 21, 31, 41, 51, 61 },
        new[] { 8, 22, 32, 42, 52, 62 },
        new[] { 10, 23, 33, 43, 53, 63 },
    };

    // 被动:两级、两列
    private static readonly int[][] PassiveRows =
    {
        new[] { 3, 7 },
        new[] { 4, 8 },
    };

    private static ThrowRecipe Recipe(string label, int skillId = SkillId)
    {
        switch (label)
        {
            case "S04": return SkillRecipes.GunnerHoldingS04(skillId, PassiveId);
            case "S05": return SkillRecipes.GunnerHoldingS05(skillId, PassiveId);
            case "S06": return SkillRecipes.GunnerHoldingS06(skillId, PassiveId);
            case "S10": return SkillRecipes.GunnerHoldingS10(skillId, PassiveId);
            default: throw new ArgumentOutOfRangeException(nameof(label));
        }
    }

    private static SkillDef Def(int skillId = SkillId, int[] castTime = null, int shootStatic = ShootMs, bool noCastTime = false)
    {
        return GunnerBuffKit.Def(skillId, 3, new[] { Cooldown, Cooldown }, new[] { Mp, Mp }, noCastTime ? null : castTime ?? new[] { 100, 300 },
            new[] { shootStatic, 0, 0, 0 }, Rows);
    }

    private static SkillDef PassiveDef()
    {
        return GunnerBuffKit.Def(PassiveId, 2, null, null, null, null, PassiveRows, passive: true);
    }

    private static HeroSkillSlot Slot(string label, int level = 2, SkillKeys key = SkillKeys.A, int skillId = SkillId, SkillDef def = null)
    {
        return new HeroSkillSlot(key, skillId, level, def ?? Def(skillId))
        {
            Throw = Recipe(label, skillId),
            ThrowPoses = new[] { AvatarFixture.ChainAAni, AvatarFixture.ChainBAni },
            PassiveResolveSkill = id => id == PassiveId ? PassiveDef() : null,
        };
    }

    private static HeroSkills Skills(int passiveLevel, params HeroSkillSlot[] slots)
    {
        return new HeroSkills(slots, null, JobCombatProfile.GunnerJob) { SkillLevelOf = id => id == PassiveId ? passiveLevel : 0 };
    }

    private static GunnerBuffKit.Arena Arena(string label, int level = 2, int passiveLevel = 2, SkillDef def = null)
    {
        return new GunnerBuffKit.Arena(Skills(passiveLevel, Slot(label, level, def: def)));
    }

    /// <summary>放出一次并走到刚进入阶段 1 的那一步为止(施法时间 <paramref name="chargeMs"/> 毫秒),并确认此刻已在阶段 1。</summary>
    private static void CastAndLoad(GunnerBuffKit.Arena arena, int chargeMs, SkillKeys key = SkillKeys.A)
    {
        arena.Run(10, key);
        arena.Run(chargeMs - 10);
        Assert.Equal(1, arena.Session.ThrowPhase);
    }

    // ------------------------------------------------------------------ 配方与槽

    [Fact]
    public void ARecipeForAHoldingPlacesNoObjectsTakesTheChargeFromTheCastTimeAndHasNoArmor()
    {
        ThrowRecipe recipe = Recipe("S04");
        Assert.True(recipe.ChargeFromCastTime);
        Assert.False(recipe.UsesZeroChargeFallback);
        Assert.Empty(recipe.Objects);
        Assert.NotNull(recipe.Holding);
        Assert.Equal("S04", recipe.Label);
        Assert.Equal((0, -1, false, 1), (recipe.ShootStaticIndex, recipe.ArmorStaticIndex, recipe.AlwaysArmorInCharge, recipe.PoseSelector));
        Assert.Equal("[throw motion 1-1]", recipe.ChargePoseTag);
        Assert.Equal("[throw motion 1-2]", recipe.ShootPoseTag);
        Assert.False(Slot("S04").ThrowArmor);

        // 旧的构造方式照旧:至少放一个对象,阶段 0 的时长走静态位或 70 毫秒兜底,也没有持有物
        Assert.Throws<ArgumentException>(() => new ThrowRecipe(SkillId, 0, 1, armorStaticIndex: -1, poseSelector: 1, objects: Array.Empty<SkillObjectSpec>()));
        ThrowRecipe legacy = ThrowRecipe.WithZeroCharge(SkillId, 1, false, 1, new[] { new SkillObjectSpec(1, 0, 0, damageRateColumn: 0, damageFixedColumn: 0) });
        Assert.Equal((false, true, null, ""), (legacy.ChargeFromCastTime, legacy.UsesZeroChargeFallback, legacy.Holding, legacy.Label));
        Assert.Equal(ThrowRun.ZeroChargeFallbackMs, new HeroSkillSlot(SkillKeys.A, SkillId, 2, Def()) { Throw = legacy }.NewThrowRun().ChargeMs);   // 既有的零蓄力配方不吃施法时间
    }

    [Fact]
    public void TheHoldingRecipeNeedsAHoldingSpec()
    {
        Assert.Throws<ArgumentNullException>(() => ThrowRecipe.ForHolding(SkillId, 0, 1, null));
    }

    [Theory]
    [InlineData(1, 1000, 100, 150)]
    [InlineData(2, 1000, 200, 150)]
    [InlineData(3, 1000, 300, 150)]
    [InlineData(2, 2000, 100, 75)]          // 施法速度 2000‰:两段都按 1000 / 2000 折算
    [InlineData(2, 500, 400, 300)]
    [InlineData(3, 700, 428, 214)]          // 300 × 1000 / 700 = 428.57 截断;150 × 1000 / 700 = 214.28
    [InlineData(2, 0, 200, 150)]            // 速度不为正:按基准
    public void ThePhaseZeroLengthIsTheCastingTimeOfTheLevelScaledByTheCastSpeedAndPhaseOneIsTheStaticBit(int level, int castSpeed, int expectedCharge, int expectedShoot)
    {
        ThrowRun run = Slot("S06", level).NewThrowRun(castSpeed);
        Assert.Equal((expectedCharge, expectedShoot, false), (run.ChargeMs, run.ShootMs, run.ArmorInCharge));
    }

    [Fact]
    public void WithoutACastingTimeOrWithAZeroOneTheChargeFallsBackToSeventyMilliseconds()
    {
        Assert.Equal(ThrowRun.ZeroChargeFallbackMs, Slot("S04", def: Def(noCastTime: true)).NewThrowRun().ChargeMs);
        Assert.Equal(ThrowRun.ZeroChargeFallbackMs, Slot("S04", def: Def(castTime: new[] { 0, 0 })).NewThrowRun().ChargeMs);
        // 折算后不足 1 毫秒也是 0:1 毫秒 × 1000 / 2000 = 0 → 兜底
        Assert.Equal(ThrowRun.ZeroChargeFallbackMs, Slot("S04", def: Def(castTime: new[] { 1, 1 })).NewThrowRun(2000).ChargeMs);
        // 施法时间为负(数据异常)当 0,不当成"永不换阶段"
        Assert.Equal(ThrowRun.ZeroChargeFallbackMs, Slot("S04", def: Def(castTime: new[] { -50, -50 })).NewThrowRun().ChargeMs);
    }

    // ------------------------------------------------------------------ 阶段机与装载时机

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 200)]
    [InlineData(3, 300)]
    public void TheHoldingIsLoadedExactlyAtTheStepThatEntersPhaseOneAndNeverTwice(int level, int chargeMs)
    {
        using GunnerBuffKit.Arena arena = Arena("S04", level);
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        Assert.Equal((1, 1, 0), (s.SkillCasts, s.ThrowCasts, s.ThrowPhase));
        Assert.Equal(AvatarFixture.ChainAAni, arena.Hero.CurrentAnimationPath);
        Assert.Equal(0, s.Buffs.HoldingLoads);

        for (int t = 20; t < chargeMs; t += 10)
        {
            arena.Run(10);
            Assert.Equal((0, 0, null), (s.ThrowPhase, s.Buffs.HoldingLoads, s.Buffs.Holding));       // 施法时间没到:阶段 0,没有持有物
        }
        arena.Run(10);                                                                                // 这一步满施法时间,换阶段 1
        Assert.Equal((1, 1), (s.ThrowPhase, s.Buffs.HoldingLoads));
        Assert.NotNull(s.Buffs.Holding);
        Assert.True(s.Buffs.Holding.Active);
        Assert.Equal(AvatarFixture.ChainBAni, arena.Hero.CurrentAnimationPath);                       // 姿势换成第二个

        arena.Run(ShootMs - 10);                                                                      // 阶段 1 走到最后一步之前:还在,没有重复装载
        Assert.Equal((true, 1, 1), (s.ThrowActive, s.ThrowPhase, s.Buffs.HoldingLoads));
        arena.Run(10);                                                                                // 阶段 1 到点:结束回站立
        Assert.Equal((false, -1, HeroMotion.Rest), (s.ThrowActive, s.ThrowPhase, arena.Hero.Motion));
        Assert.Equal((1, 0), (s.Buffs.HoldingLoads, s.ThrowCancels));
        Assert.True(s.Buffs.Holding.Active);                                                          // 结束之后持有物还在
    }

    [Fact]
    public void AZeroStaticBitMeansPhaseOneEndsOnItsFirstStepAndTheHoldingIsStillLoaded()
    {
        using GunnerBuffKit.Arena arena = Arena("S04", def: Def(shootStatic: 0));
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        Assert.Equal((true, 1, 1), (s.ThrowActive, s.ThrowPhase, s.Buffs.HoldingLoads));
        arena.Run(10);                                                                                // 阶段 1 的第一步就到点
        Assert.Equal((false, HeroMotion.Rest), (s.ThrowActive, arena.Hero.Motion));
        Assert.True(s.Buffs.Holding.Active);
    }

    [Fact]
    public void ACastWithNoCastingTimeDataEntersPhaseOneAfterSeventyMilliseconds()
    {
        using GunnerBuffKit.Arena arena = Arena("S10", def: Def(noCastTime: true));
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        arena.Run(50);                                                                                // 60 毫秒
        Assert.Equal((0, 0), (s.ThrowPhase, s.Buffs.HoldingLoads));
        arena.Run(10);                                                                                // 70 毫秒
        Assert.Equal((1, 1), (s.ThrowPhase, s.Buffs.HoldingLoads));
    }

    [Fact]
    public void TheCastCostsManaAndStartsTheCooldownAndMakesNoTimedBuffNorObjects()
    {
        using GunnerBuffKit.Arena arena = Arena("S05");
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        Assert.Equal(100 - Mp, arena.Vitals.Mp);
        Assert.False(s.Skills.SlotOfSkill(SkillId).Ready);
        arena.Run(400);
        Assert.Equal((0, 0, 0, 0), (s.BuffCasts, s.BuffsApplied, s.Buffs.Count, s.HeroObjectsSpawned));
        Assert.Equal(1, s.Buffs.HoldingLoads);
    }

    [Fact]
    public void AnInterruptionInPhaseZeroLoadsNothingButStillCostsManaAndCooldown()
    {
        using GunnerBuffKit.Arena arena = Arena("S04");
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        arena.Run(90);                                                                                // 100 毫秒,施法时间 200
        Assert.Equal((0, true), (s.ThrowPhase, s.ThrowActive));
        Assert.True(arena.Hero.BeginHurt(300, 0, 0, true));
        arena.Run(20);                                                                                // 阶段机发现被打断
        Assert.Equal((false, 1), (s.ThrowActive, s.ThrowCancels));
        arena.Run(1000);
        Assert.Equal((0, null), (s.Buffs.HoldingLoads, s.Buffs.Holding));                              // 之后也不会补装
        Assert.Equal(100 - Mp, arena.Vitals.Mp);
        Assert.False(s.Skills.SlotOfSkill(SkillId).Ready);
    }

    [Fact]
    public void AnInterruptionInPhaseOneKeepsTheHoldingThatWasLoadedOnEntry()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        Assert.Equal(1, s.Buffs.HoldingLoads);
        Assert.True(arena.Hero.BeginHurt(300, 0, 0, true));
        arena.Run(20);
        Assert.Equal((false, 1), (s.ThrowActive, s.ThrowCancels));
        Assert.True(s.Buffs.Holding.Active);                                                          // 进入阶段 1 时已经装上,不因后来被打断而摘
        Assert.Equal(1, s.Buffs.HoldingLoads);
    }

    // ------------------------------------------------------------------ 取值:各条的列、被动加成、模式序号

    [Theory]
    //          label  passiveLevel  ammo  colA  colB  mode        (等级 2 的一行 {8, 22, 32, 42, 52, 62};被动 2 级一行 {4, 8})
    [InlineData("S04", 2, 12, 22, 32, 0)]      // 弹药 8 + 被动第 0 列 4;列 A = 列 1、列 B = 列 2
    [InlineData("S05", 2, 12, 42, 62, 1)]      // 列 A = 列 3、列 B = 列 5
    [InlineData("S06", 2, 12, 22, 32, 3)]
    [InlineData("S10", 2, 16, 22, 32, 4)]      // 被动取第 1 列 8:弹药 8 + 8
    [InlineData("S04", 1, 11, 22, 32, 0)]      // 被动 1 级一行 {3, 7}:第 0 列 3
    [InlineData("S10", 1, 15, 22, 32, 4)]      // 第 1 列 7
    [InlineData("S04", 0, 8, 22, 32, 0)]       // 被动没学:加成 0
    [InlineData("S10", 0, 8, 22, 32, 4)]
    public void TheHoldingTakesItsColumnsTheModeIndexAndThePassiveBonusFromTheRegistry(string label, int passiveLevel, int ammo, int columnA, int columnB, int mode)
    {
        using var arena = new GunnerBuffKit.Arena(Skills(passiveLevel, Slot(label)));
        CastAndLoad(arena, 200);
        GunnerHolding h = arena.Session.Buffs.Holding;
        Assert.Equal((SkillId, 2, ammo, columnA, columnB, mode), (h.SkillId, h.SkillLevel, h.Ammo, h.ColumnA, h.ColumnB, h.ModeIndex));
        Assert.Equal(passiveLevel >= 1 ? (label == "S10" ? PassiveRows[passiveLevel - 1][1] : PassiveRows[passiveLevel - 1][0]) : 0, h.PassiveBonus);
        Assert.Equal(label, h.Spec.Label);
        Assert.True(h.Active);
        Assert.False(h.Fading);
    }

    [Fact]
    public void TheListOnlyExistsForTheFreezeSkillAndIsPushedInRegistryOrderTruncatedToIntegers()
    {
        using var s05 = new GunnerBuffKit.Arena(Skills(2, Slot("S05")));
        CastAndLoad(s05, 200);
        Assert.Equal(new[] { 22, 32, 52 }, s05.Session.Buffs.Holding.List.ToArray());                     // 列 1、2、4 依次压入
        Assert.Equal(new[] { UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeDuration }, s05.Session.Buffs.Holding.Spec.List.Select(c => c.Category).ToArray());
        Assert.Equal(new[] { 1, 2, 4 }, s05.Session.Buffs.Holding.Spec.List.Select(c => c.Index).ToArray());

        foreach (string label in new[] { "S04", "S06", "S10" })
        {
            using var arena = new GunnerBuffKit.Arena(Skills(2, Slot(label)));
            CastAndLoad(arena, 200);
            Assert.Empty(arena.Session.Buffs.Holding.List);
        }
    }

    [Fact]
    public void ThePassiveLevelComesFromTheSkillLevelSourceAndNoSourceMeansNotLearned()
    {
        // 没接技能等级来源(SkillLevelOf 为空):按没学,加成 0
        var skills = new HeroSkills(new[] { Slot("S04") }, null, JobCombatProfile.GunnerJob);
        using var arena = new GunnerBuffKit.Arena(skills);
        CastAndLoad(arena, 200);
        Assert.Equal((8, 0), (arena.Session.Buffs.Holding.Ammo, arena.Session.Buffs.Holding.PassiveBonus));

        // 来源说学了、但被动的技能数据读不到:加成也是 0(不抛异常)
        var noData = new HeroSkills(new[] { new HeroSkillSlot(SkillKeys.A, SkillId, 2, Def())
        {
            Throw = Recipe("S04"),
            ThrowPoses = new[] { AvatarFixture.ChainAAni, AvatarFixture.ChainBAni },
            PassiveResolveSkill = id => null,
        } }, null, JobCombatProfile.GunnerJob) { SkillLevelOf = id => 2 };
        using var arena2 = new GunnerBuffKit.Arena(noData);
        CastAndLoad(arena2, 200);
        Assert.Equal((8, 0), (arena2.Session.Buffs.Holding.Ammo, arena2.Session.Buffs.Holding.PassiveBonus));
    }

    [Fact]
    public void TheModeIndicesAreDistinctPerSkill()
    {
        int[] modes = new[] { "S04", "S05", "S06", "S10" }.Select(l => Recipe(l).Holding.ModeIndex).ToArray();
        Assert.Equal(new[] { 0, 1, 3, 4 }, modes);
    }

    [Fact]
    public void TheColumnBTargetsFollowTheRegistryAndOnlyTheLastOneNeedsNoTypeMatch()
    {
        Assert.Equal((ConditionalRateTarget.Monster, true, AdditionalPercentKind.Magical), (Recipe("S04").Holding.TargetB, Recipe("S04").Holding.TargetBNeedsTypeMatch, Recipe("S04").Holding.KindA));
        Assert.Equal((ConditionalRateTarget.Monster, true, AdditionalPercentKind.Magical), (Recipe("S05").Holding.TargetB, Recipe("S05").Holding.TargetBNeedsTypeMatch, Recipe("S05").Holding.KindA));
        Assert.Equal((ConditionalRateTarget.Monster, true, AdditionalPercentKind.Magical), (Recipe("S06").Holding.TargetB, Recipe("S06").Holding.TargetBNeedsTypeMatch, Recipe("S06").Holding.KindA));
        Assert.Equal((ConditionalRateTarget.Fort, false, AdditionalPercentKind.Physical), (Recipe("S10").Holding.TargetB, Recipe("S10").Holding.TargetBNeedsTypeMatch, Recipe("S10").Holding.KindA));
    }

    // ------------------------------------------------------------------ 单槽、互斥与刷新

    [Fact]
    public void ALaterSkillReplacesTheEarlierOneInTheSingleSlot()
    {
        var skills = Skills(2, Slot("S04", key: SkillKeys.A), Slot("S10", key: SkillKeys.S, skillId: OtherSkillId));
        using var arena = new GunnerBuffKit.Arena(skills);
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        GunnerHolding first = s.Buffs.Holding;
        Assert.Equal(SkillId, first.SkillId);
        arena.Run(ShootMs);                                                                           // 第一条的阶段 1 走完,主角腾出手
        Assert.False(s.ThrowActive);

        CastAndLoad(arena, 200, SkillKeys.S);
        GunnerHolding second = s.Buffs.Holding;
        Assert.NotSame(first, second);
        Assert.Equal((OtherSkillId, 4, 16), (second.SkillId, second.ModeIndex, second.Ammo));
        Assert.False(first.Active);                                                                   // 先放的被摘掉
        Assert.True(second.Active);
        Assert.Equal((2, 1), (s.Buffs.HoldingLoads, s.Buffs.HoldingReplaced));
    }

    [Fact]
    public void RecastingTheSameSkillRefillsTheAmmoAndRemovesTheOldHolding()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        GunnerHolding first = s.Buffs.Holding;
        arena.Run(ShootMs);
        Assert.True(s.HeroFiredOneShot());
        Assert.True(s.HeroFiredOneShot());
        Assert.Equal(10, first.Ammo);                                                                 // 12 − 2

        arena.Run(Cooldown);                                                                          // 冷却走完
        CastAndLoad(arena, 200);
        GunnerHolding second = s.Buffs.Holding;
        Assert.NotSame(first, second);
        Assert.Equal(12, second.Ammo);                                                                // 刷新 = 弹药重新装满
        Assert.False(first.Active);
        Assert.Equal((2, 1), (s.Buffs.HoldingLoads, s.Buffs.HoldingReplaced));
    }

    [Fact]
    public void ReplacingAnExpiredHoldingIsNotCountedAsReplacingAnActiveOne()
    {
        using GunnerBuffKit.Arena arena = Arena("S04");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        arena.Run(ShootMs);
        int fired = 0;
        while (fired < 100 && s.HeroFiredOneShot())                                                   // 带上限:消耗接口写坏成永远返回真时由下面的断言杀掉,不靠超时
        {
            fired++;
        }
        Assert.Equal(12, fired);
        arena.Run(GunnerBuffRules.FadeWindowMs);                                                      // 打光之后淡出走完,失效
        Assert.False(s.Buffs.Holding.Active);
        Assert.Equal(1, s.Buffs.HoldingExpired);

        arena.Run(Cooldown);
        CastAndLoad(arena, 200);
        Assert.Equal((2, 0), (s.Buffs.HoldingLoads, s.Buffs.HoldingReplaced));
        Assert.True(s.Buffs.Holding.Active);
    }

    // ------------------------------------------------------------------ 耗弹、淡出与失效

    [Fact]
    public void WithoutAHoldingNothingIsConsumed()
    {
        using GunnerBuffKit.Arena arena = Arena("S04");
        Assert.False(arena.Session.HeroFiredOneShot());
        Assert.Equal(0, arena.Session.HoldingShotsConsumed);
    }

    [Fact]
    public void EachShotTakesOneRoundAndThereIsNoTimeLimitBeforeTheAmmoRunsOut()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        arena.Run(ShootMs);
        arena.Run(60000);                                                                             // 一分钟没人开枪:持有物照样在、弹药不变
        GunnerHolding h = s.Buffs.Holding;
        Assert.Equal((true, 12, false, -1.0), (h.Active, h.Ammo, h.Fading, h.FadeLeftMs));

        for (int shot = 1; shot <= 11; shot++)
        {
            Assert.True(s.HeroFiredOneShot());
            Assert.Equal((12 - shot, shot, false), (h.Ammo, s.HoldingShotsConsumed, h.Fading));       // 还剩 ≥ 1 发:没有淡出
        }
        Assert.Equal(1, h.Ammo);
    }

    [Fact]
    public void TheLastRoundStartsTheFadeWindowAndTheHoldingExpiresWhenItEnds()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        arena.Run(ShootMs);
        GunnerHolding h = s.Buffs.Holding;
        for (int shot = 1; shot <= 11; shot++)
        {
            Assert.True(s.HeroFiredOneShot());
        }
        Assert.True(s.HeroFiredOneShot());                                                            // 第 12 发:弹药减到 0,不足 1 发
        Assert.Equal((0, true, 1200.0, true), (h.Ammo, h.Fading, h.FadeLeftMs, h.Active));

        arena.Run(1190);                                                                              // 淡出窗口走了 1190 毫秒:还没失效
        Assert.True(h.Active);
        Assert.False(s.HeroFiredOneShot());                                                           // 淡出期间没有弹药可扣
        Assert.Equal((0, 12), (h.Ammo, s.HoldingShotsConsumed));
        arena.Run(10);                                                                                // 走满 1200:失效
        Assert.False(h.Active);
        Assert.Equal(1, s.Buffs.HoldingExpired);
        Assert.False(s.HeroFiredOneShot());
        Assert.Equal(12, s.HoldingShotsConsumed);
    }

    [Fact]
    public void ConsumingNeverGoesBelowZeroEvenIfCalledManyTimes()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        arena.Run(ShootMs);
        int accepted = 0;
        for (int i = 0; i < 100; i++)
        {
            accepted += s.HeroFiredOneShot() ? 1 : 0;
        }
        Assert.Equal((12, 12, 0), (accepted, s.HoldingShotsConsumed, s.Buffs.Holding.Ammo));
    }

    // ------------------------------------------------------------------ 倒下与换房间

    [Fact]
    public void DyingClearsTheHolding()
    {
        using GunnerBuffKit.Arena arena = Arena("S10");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        GunnerHolding h = s.Buffs.Holding;
        arena.Run(ShootMs);
        arena.Vitals.Damage(arena.Vitals.Hp);
        Assert.True(s.HeroDead);
        arena.Run(20);
        Assert.Equal((null, false), (s.Buffs.Holding, h.Active));
        Assert.False(s.HeroFiredOneShot());
        Assert.Equal(1, s.Buffs.HoldingLoads);
    }

    [Fact]
    public void TheHoldingTravelsToTheNextRoomWithItsAmmoAndFadeStateAndEachCopyRunsOnItsOwn()
    {
        using GunnerBuffKit.Arena arena = Arena("S06");
        RoomCombatSession s = arena.Session;
        CastAndLoad(arena, 200);
        arena.Run(ShootMs);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(s.HeroFiredOneShot());
        }
        GunnerHolding from = s.Buffs.Holding;

        var next = new HeroBuffs();                                                                   // 换房间:新房间的容器抄过来(HostedRoomRun / DungeonSession 都走这一条)
        next.CopyStateFrom(s.Buffs);
        GunnerHolding copy = next.Holding;
        Assert.NotNull(copy);
        Assert.NotSame(from, copy);
        Assert.Equal((from.SkillId, from.SkillLevel, from.Ammo, from.ColumnA, from.ColumnB, from.PassiveBonus, from.Consumed, from.Active),
            (copy.SkillId, copy.SkillLevel, copy.Ammo, copy.ColumnA, copy.ColumnB, copy.PassiveBonus, copy.Consumed, copy.Active));
        Assert.Same(from.Spec, copy.Spec);

        Assert.True(copy.Consume());                                                                   // 各走各的:抄过去的扣弹药不影响原来的
        Assert.Equal((7, 6), (from.Ammo, copy.Ammo));

        // 淡出状态也抄:原来的把弹药打光、淡出走了一半,再抄一份,抄的那份接着从剩下的时间走
        int rest = 0;
        while (rest < 100 && from.Consume())                                                           // 带上限,理由同上
        {
            rest++;
        }
        Assert.Equal(7, rest);
        s.Buffs.Advance(500);
        var later = new HeroBuffs();
        later.CopyStateFrom(s.Buffs);
        Assert.Equal((0, true, 700.0), (later.Holding.Ammo, later.Holding.Fading, later.Holding.FadeLeftMs));
        later.Advance(700);
        Assert.False(later.Holding.Active);
        Assert.True(from.Active);                                                                      // 原来的不受影响
    }

    [Fact]
    public void CopyingAContainerWithoutAHoldingClearsTheTargetsHolding()
    {
        var source = new HeroBuffs();
        var target = new HeroBuffs();
        using GunnerBuffKit.Arena arena = Arena("S04");
        CastAndLoad(arena, 200);
        target.CopyStateFrom(arena.Session.Buffs);
        Assert.NotNull(target.Holding);
        target.CopyStateFrom(source);                                                                  // 抄一个没有持有物的容器:目标的持有物也没了
        Assert.Null(target.Holding);
    }


    // ------------------------------------------------------------------ 变异阶段补:持有物的取值边界、摘除后不再耗弹、淡出钉零、复制保留失效、规格校验

    /// <summary>直接按登记的规格建一个持有物(不经会话):技能等级 <paramref name="level"/>、被动等级 <paramref name="passiveLevel"/>(≥ 1 时给被动的技能数据)。</summary>
    private static GunnerHolding Hold(string label, int level = 2, int passiveLevel = 2)
    {
        return GunnerHolding.Create(Recipe(label).Holding, SkillId, level, Def(), passiveLevel, passiveLevel >= 1 ? PassiveDef() : null);
    }

    private static GunnerHoldingSpec Spec(string label = "X1", int ammoColumn = 0, int columnA = 1, int columnB = 2, int passiveSkillId = PassiveId, int passiveColumn = 0)
    {
        return new GunnerHoldingSpec(label, 0, ammoColumn, columnA, AdditionalPercentKind.Physical, columnB, ConditionalRateTarget.Monster, true, passiveSkillId, passiveColumn);
    }

    [Fact]
    public void ThePassiveBonusNeedsBothALearnedLevelAndTheSkillDataAndOneLevelIsEnough()
    {
        GunnerHoldingSpec spec = Recipe("S04").Holding;
        SkillDef passive = PassiveDef();
        GunnerHolding learned = GunnerHolding.Create(spec, SkillId, 2, Def(), 2, passive);
        Assert.Equal((4, 12), (learned.PassiveBonus, learned.Ammo));                                  // 弹药 8 + 被动 2 级第 0 列 4
        GunnerHolding levelOne = GunnerHolding.Create(spec, SkillId, 2, Def(), 1, passive);
        Assert.Equal((3, 11), (levelOne.PassiveBonus, levelOne.Ammo));                                // 1 级正好算学会:第 0 列 3
        foreach (int level in new[] { 0, -1 })
        {
            // 没学会、被动的技能数据却在手:加成仍是 0(数据表读 0 级会落到第一行的 3,不能因此凭空多出一笔加成)
            GunnerHolding unlearned = GunnerHolding.Create(spec, SkillId, 2, Def(), level, passive);
            Assert.Equal((0, 8), (unlearned.PassiveBonus, unlearned.Ammo));
        }
        GunnerHolding noData = GunnerHolding.Create(spec, SkillId, 2, Def(), 2, null);                // 学会了、被动的技能数据读不到:加成 0
        Assert.Equal((0, 8), (noData.PassiveBonus, noData.Ammo));
    }

    [Fact]
    public void WithoutSkillDataEveryColumnReadsAsZeroAndASpecIsRequired()
    {
        GunnerHoldingSpec s05 = Recipe("S05").Holding;
        GunnerHolding bare = GunnerHolding.Create(s05, SkillId, 2, null, 0, null);
        Assert.Equal((0, 0, 0, 0, 0), (bare.Ammo, bare.ColumnA, bare.ColumnB, bare.PassiveBonus, bare.Consumed));
        Assert.Equal(new[] { 0, 0, 0 }, bare.List.ToArray());                                          // 列表有三项,每项都读 0
        GunnerHolding bonusOnly = GunnerHolding.Create(s05, SkillId, 2, null, 2, PassiveDef());         // 技能数据读不到、被动读得到:弹药就是被动加成
        Assert.Equal((4, 4, 0, 0), (bonusOnly.Ammo, bonusOnly.PassiveBonus, bonusOnly.ColumnA, bonusOnly.ColumnB));
        Assert.Throws<ArgumentNullException>(() => GunnerHolding.Create(null, SkillId, 2, Def(), 2, PassiveDef()));
    }

    [Fact]
    public void ARemovedHoldingCanNoLongerBeConsumedAndKeepsItsAmmoAndStaysOutOfTheFade()
    {
        var buffs = new HeroBuffs();
        GunnerHolding first = Hold("S04");
        GunnerHolding second = Hold("S06");
        buffs.LoadHolding(first);
        Assert.True(first.Consume());
        buffs.LoadHolding(second);                                                                     // 先放的被后放的顶掉
        Assert.False(first.Active);
        Assert.False(first.Consume());
        Assert.Equal((11, 1, false), (first.Ammo, first.Consumed, first.Fading));                      // 摘掉之后一发也没再扣
        buffs.Clear();                                                                                 // 倒下清空:同样摘掉
        Assert.False(second.Active);
        Assert.False(second.Consume());
        Assert.Equal((12, 0, false), (second.Ammo, second.Consumed, second.Fading));
    }

    [Fact]
    public void TheConsumedCountGrowsByExactlyOnePerAcceptedShotAndNotAtAllForRefusedOnes()
    {
        GunnerHolding h = Hold("S06", level: 1, passiveLevel: 0);                                      // 弹药 6
        for (int shot = 1; shot <= 6; shot++)
        {
            Assert.True(h.Consume());
            Assert.Equal((6 - shot, shot), (h.Ammo, h.Consumed));
        }
        Assert.False(h.Consume());                                                                     // 淡出期间不收
        Assert.False(h.Consume());
        Assert.Equal((0, 6), (h.Ammo, h.Consumed));
    }

    [Fact]
    public void WhenTheFadeWindowEndsTheCountdownIsPinnedAtZeroAndStillCountsAsFading()
    {
        GunnerHolding h = Hold("S06", level: 1, passiveLevel: 0);                                      // 弹药 6
        for (int shot = 0; shot < 6; shot++)
        {
            Assert.True(h.Consume());
        }
        Assert.Equal((true, 1200.0), (h.Fading, h.FadeLeftMs));                                        // 打光:淡出窗口 1200 毫秒
        Assert.False(h.Advance(1199.5));                                                               // 还差 0.5 毫秒
        Assert.Equal((true, true, 0.5), (h.Active, h.Fading, h.FadeLeftMs));
        Assert.True(h.Advance(100));                                                                   // 走过头 99.5 毫秒:这一步刚好失效
        Assert.Equal((false, true, 0.0), (h.Active, h.Fading, h.FadeLeftMs));                          // 倒计时钉在 0(不是 −99.5),仍算已启动的淡出
        Assert.False(h.Advance(100));                                                                  // 失效之后再走也不变
        Assert.Equal((false, true, 0.0), (h.Active, h.Fading, h.FadeLeftMs));
        Assert.False(h.Consume());                                                                     // 失效且淡出:不收
    }

    [Fact]
    public void AnExpiredHoldingStaysExpiredWhenTheContainerIsCopied()
    {
        var source = new HeroBuffs();
        source.LoadHolding(Hold("S06", level: 1, passiveLevel: 0));                                    // 弹药 6
        for (int shot = 0; shot < 6; shot++)
        {
            Assert.True(source.Holding.Consume());
        }
        source.Advance(1200);                                                                          // 淡出走满:失效(失效的持有物仍留在槽里,直到被顶掉)
        Assert.False(source.Holding.Active);

        var target = new HeroBuffs();
        target.CopyStateFrom(source);
        GunnerHolding copy = target.Holding;
        Assert.NotNull(copy);
        Assert.NotSame(source.Holding, copy);
        Assert.Equal((false, 0, true, 0.0, 6), (copy.Active, copy.Ammo, copy.Fading, copy.FadeLeftMs, copy.Consumed));
        Assert.False(copy.Consume());                                                                  // 抄过去的也不会"复活"
        Assert.Equal(6, copy.Consumed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void EachColumnNumberOfAHoldingSpecAcceptsZeroAndRejectsNegatives(int which)
    {
        // 0 弹药列、1 列 A、2 列 B、3 被动列:四个都只拒绝负数,0 是合法的列号
        GunnerHoldingSpec Make(int value)
        {
            return Spec(ammoColumn: which == 0 ? value : 0, columnA: which == 1 ? value : 1, columnB: which == 2 ? value : 2, passiveColumn: which == 3 ? value : 0);
        }
        GunnerHoldingSpec zero = Make(0);
        Assert.Equal((0, which == 1 ? 0 : 1, which == 2 ? 0 : 2, 0), (zero.AmmoColumn, zero.ColumnA, zero.ColumnB, zero.PassiveColumn));
        Assert.Throws<ArgumentOutOfRangeException>(() => Make(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Make(-7));
    }

    [Fact]
    public void AHoldingSpecNeedsAPositivePassiveSkillIdAndALabelButTheLabelMayBeEmpty()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Spec(passiveSkillId: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spec(passiveSkillId: -5));
        Assert.Equal(1, Spec(passiveSkillId: 1).PassiveSkillId);
        Assert.Throws<ArgumentNullException>(() => Spec(label: null));
        Assert.Equal("", Spec(label: "").Label);
    }

    // ------------------------------------------------------------------ 建槽:弹药制增益的槽带着"按技能号找技能"的函数(TH07、TH08)

    [Fact]
    public void TheSlotBuiltForAHoldingRecipeCarriesTheSkillLookupSoThePassiveCanBeReadWhenTheHoldingLoads()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        CharacterDef baseChr = data.GetCharacter(0);
        var chr = new CharacterDef(JobCombatProfile.GunnerJob, baseChr.Path, baseChr.Tags.Lines);
        var book = new SkillBook(SkillCatalog.Load(data, 0));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.Where(kv => kv.Key != AvatarFixture.WaveSkill).ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.WaveSkill, 1));
        book.Restore(levels, new List<KeyValuePair<int, int>> { new KeyValuePair<int, int>(0, AvatarFixture.WaveSkill) }, 0, 0);
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.None, false, AvatarFixture.MagicBuffSkill, 0);
        SkillRecipes recipes = new SkillRecipes(Array.Empty<SkillRecipe>()).WithJobScoped(
            jobThrows: new[] { new JobThrowEntry(JobCombatProfile.GunnerJob, ThrowRecipe.ForHolding(AvatarFixture.WaveSkill, 0, 1, spec)) });

        HeroSkills skills = HeroSkills.Create(data, chr, JobCombatProfile.GunnerJob, book, recipes);

        HeroSkillSlot slot = skills.SlotOfSkill(AvatarFixture.WaveSkill);
        Assert.NotNull(slot.Throw?.Holding);                                          // 这个槽确实是弹药制增益的槽
        Assert.NotNull(slot.PassiveResolveSkill);                                     // 带着找技能的函数:装载持有物时靠它读被动的数据
        SkillDef passive = slot.PassiveResolveSkill(AvatarFixture.MagicBuffSkill);
        Assert.NotNull(passive);
        Assert.Equal(AvatarFixture.MagicBuffSkill, passive.Id);
        Assert.Null(slot.PassiveResolveSkill(987654));                                // 目录里没有的技能号:读不到就是 null,不抛
    }


    // ------------------------------------------------------------------ 变异扫描补:取数只走普通模式的表、被动没有技能查找函数时不崩

    [Fact]
    public void TheHoldingReadsEveryNumberFromTheNormalLevelTablesAndNeverFromTheDuelTables()
    {
        // 技能与被动都另带一张决斗场([pvp] 段)的表,数全不同:弹药、列 A、列 B、压入列表与被动加成一律读普通模式的表
        int[][] duelRows = { new[] { 96, 91, 92, 93, 94, 95 }, new[] { 86, 81, 82, 83, 84, 85 }, new[] { 76, 71, 72, 73, 74, 75 } };
        int[][] duelPassive = { new[] { 97, 98 }, new[] { 87, 88 } };
        SkillDef def = GunnerBuffKit.Def(SkillId, 3, new[] { Cooldown, Cooldown }, new[] { Mp, Mp }, new[] { 100, 300 }, new[] { ShootMs, 0, 0, 0 }, Rows, duelLevelRows: duelRows);
        SkillDef passive = GunnerBuffKit.Def(PassiveId, 2, null, null, null, null, PassiveRows, passive: true, duelLevelRows: duelPassive);
        Assert.Equal((86, 8), (def.GetLevel(2, 0, true), def.GetLevel(2, 0, false)));                // 两张表确实都在、数不同
        Assert.Equal((88, 8), (passive.GetLevel(2, 1, true), passive.GetLevel(2, 1, false)));

        GunnerHolding s05 = GunnerHolding.Create(Recipe("S05").Holding, SkillId, 2, def, 2, passive);
        Assert.Equal((12, 42, 62, 4), (s05.Ammo, s05.ColumnA, s05.ColumnB, s05.PassiveBonus));          // 与不带决斗表时同一组数:8 + 4、列 3、列 5、被动第 0 列
        Assert.Equal(new[] { 22, 32, 52 }, s05.List.ToArray());
        GunnerHolding s10 = GunnerHolding.Create(Recipe("S10").Holding, SkillId, 2, def, 2, passive);
        Assert.Equal((16, 22, 32, 8), (s10.Ammo, s10.ColumnA, s10.ColumnB, s10.PassiveBonus));          // 被动取第 1 列:8 + 8
    }

    [Fact]
    public void ALearnedPassiveWhoseSlotHasNoSkillLookupGivesNoBonusAndDoesNotCrash()
    {
        // 被动学会了(技能等级来源说 2 级),但槽上没有挂技能查找函数:读不到被动的数据,加成 0,装载照常(不能因为"学会了"就去调一个不存在的函数)
        var slot = new HeroSkillSlot(SkillKeys.A, SkillId, 2, Def())
        {
            Throw = Recipe("S04"),
            ThrowPoses = new[] { AvatarFixture.ChainAAni, AvatarFixture.ChainBAni },
        };
        Assert.Null(slot.PassiveResolveSkill);
        var skills = new HeroSkills(new[] { slot }, null, JobCombatProfile.GunnerJob) { SkillLevelOf = id => 2 };
        using var arena = new GunnerBuffKit.Arena(skills);
        CastAndLoad(arena, 200);
        GunnerHolding h = arena.Session.Buffs.Holding;
        Assert.NotNull(h);
        Assert.Equal((8, 0), (h.Ammo, h.PassiveBonus));
    }


    // ------------------------------------------------------------------ 变异验收补(HO05、HO30、HB04):规格的列表项不取静态位、淡出推进不收负时间步、装空持有物要抛

    /// <summary>按给定的列表项建一个持有物规格(其余参数是另一个辅助函数那一套虚构值),只为往 list 里传项。</summary>
    private static GunnerHoldingSpec SpecWithList(params UnwiredColumn[] list)
    {
        return new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Monster, true, PassiveId, 0, list);
    }

    [Fact]
    public void AHoldingSpecListTakesOnlyLevelInfoColumnsAndRejectsAStaticSlotNamingTheListParameter()
    {
        var first = new UnwiredColumn(false, 3, UnwiredCategory.FreezeLevel);
        var zero = new UnwiredColumn(false, 0, UnwiredCategory.FreezeChance);                          // 列号 0 也是合法的 [level info] 列
        var last = new UnwiredColumn(false, 5, UnwiredCategory.FreezeDuration);
        var staticSlot = new UnwiredColumn(true, 2, UnwiredCategory.ExplosionCap);                      // [static data] 的下标:不能进列表(登记里它们只放在 Unwired)

        // 对照:全是 [level info] 的列,照常构造;列表里的内容与顺序和传入的一致
        GunnerHoldingSpec ok = SpecWithList(first, zero, last);
        Assert.Equal(new[] { (false, 3, UnwiredCategory.FreezeLevel), (false, 0, UnwiredCategory.FreezeChance), (false, 5, UnwiredCategory.FreezeDuration) },
            ok.List.Select(c => (c.IsStatic, c.Index, c.Category)).ToArray());
        Assert.Empty(SpecWithList().List);                                                              // 空列表也照常

        // 含静态项就拒绝:不论它单独一项、在头、在中间还是在末尾;抛的就是 ArgumentException 本身,参数名是 list
        foreach (UnwiredColumn[] bad in new[] { new[] { staticSlot }, new[] { staticSlot, first, zero }, new[] { first, staticSlot, last }, new[] { first, zero, staticSlot } })
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => SpecWithList(bad));
            Assert.Equal("list", e.ParamName);
        }
    }

    [Fact]
    public void ANegativeOrZeroTimeStepNeverMovesTheFadeCountdownOfAHolding()
    {
        GunnerHolding h = Hold("S06", level: 1, passiveLevel: 0);                                      // 弹药 6
        for (int shot = 0; shot < 6; shot++)
        {
            Assert.True(h.Consume());
        }
        double left = h.FadeLeftMs;
        Assert.True(h.Fading);                                                                         // 打光:淡出已启动,窗口一毫秒也还没走
        Assert.True(left > 0.0);

        // 负的时间步,直接调持有物这一层(容器的 HeroBuffs.Advance 自己也挡负数,所以这条守卫在这一层没有别的保护):
        // 返回假,倒计时不往回加,仍在场、仍在淡出
        Assert.False(h.Advance(-100.0));
        Assert.Equal((true, true, left), (h.Active, h.Fading, h.FadeLeftMs));
        // 零步同样什么都不变(这一条原来就成立)
        Assert.False(h.Advance(0.0));
        Assert.Equal((true, true, left), (h.Active, h.Fading, h.FadeLeftMs));

        // 之后照常走:负步没把倒计时拉长,走满原来剩下的时间正好失效,倒计时钉在 0
        Assert.True(h.Advance(left));
        Assert.Equal((false, true, 0.0), (h.Active, h.Fading, h.FadeLeftMs));
    }

    [Fact]
    public void LoadingANullHoldingThrowsNamingTheParameterAndLeavesTheContainerUntouched()
    {
        // 空容器:抛 ArgumentNullException,参数名 holding;没有任何副作用(没记装载、没有持有物、没有被顶掉的)
        var empty = new HeroBuffs();
        Assert.Equal("holding", Assert.Throws<ArgumentNullException>(() => empty.LoadHolding(null)).ParamName);
        Assert.Equal((0, 0), (empty.HoldingLoads, empty.HoldingReplaced));
        Assert.Null(empty.Holding);

        // 槽里已经有一个在场的持有物:传 null 照样抛;原来的那个还在槽里、仍在场,没被当成"顶掉",装载计数不动
        var loaded = new HeroBuffs();
        GunnerHolding current = Hold("S04");
        loaded.LoadHolding(current);
        Assert.Equal("holding", Assert.Throws<ArgumentNullException>(() => loaded.LoadHolding(null)).ParamName);
        Assert.Same(current, loaded.Holding);
        Assert.Equal((true, 1, 0), (current.Active, loaded.HoldingLoads, loaded.HoldingReplaced));
    }
}
