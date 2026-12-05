using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4 的五条限时增益(匿名号 S21 到 S25,状态 0x11)走现成的增益流水线:放出来 → 播施法动作 → 施法正常结束才挂 → 同技能再放换新并重新计时 →
/// 被打断没有增益 → 倒下清空 → 换房间抄过去;耗蓝、冷却与施法动作的时间照既有规则。技能是合成的(两级、七列,列值全是虚构数),配方走登记表的公开工厂、
/// 技能号由测试自己给;持续时间取第 0 列。
/// </summary>
public sealed class GunnerBuffCastTests
{
    private const int SkillId = 901;
    private const int Cooldown = 3000;
    private const int Mp = 20;

    // 两级、七列:第 0 列是持续时间(毫秒),其余是各增益自己的数;全是虚构的
    private static readonly int[][] Rows =
    {
        new[] { 4100, 11, 12, 13, 14, 15, 16 },
        new[] { 4200, 21, 22, 23, 24, 25, 26 },
    };

    private static BuffRecipe Recipe(string label, int skillId = SkillId)
    {
        switch (label)
        {
            case "S21": return SkillRecipes.GunnerBuffS21(skillId);
            case "S22": return SkillRecipes.GunnerBuffS22(skillId);
            case "S23": return SkillRecipes.GunnerBuffS23(skillId);
            case "S24": return SkillRecipes.GunnerBuffS24(skillId);
            case "S25": return SkillRecipes.GunnerBuffS25(skillId);
            default: throw new ArgumentOutOfRangeException(nameof(label));
        }
    }

    private static HeroSkills Skills(string label, int level = 2, int cooldown = Cooldown, int[][] rows = null, int skillId = SkillId)
    {
        SkillDef def = GunnerBuffKit.Def(skillId, 2, new[] { cooldown, cooldown }, new[] { Mp, Mp }, null, null, rows ?? Rows);
        return new HeroSkills(new[] { new HeroSkillSlot(SkillKeys.A, skillId, level, def) { Buff = Recipe(label, skillId) } }, null, JobCombatProfile.GunnerJob);
    }

    private static (int Stat, BuffValueMode Mode, BuffCondition Condition, double Value)[] Expected(string label, int level)
    {
        int[] row = Rows[level - 1];
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int physical, out int magical);
        switch (label)
        {
            case "S21":
                return new[]
                {
                    (physical, BuffValueMode.Percent, BuffCondition.JumpShotOnly, (double)row[1]),
                    (magical, BuffValueMode.Percent, BuffCondition.JumpShotOnly, (double)row[1]),
                    (BuffStatIds.InternalShotCapRevolver, BuffValueMode.Sum, BuffCondition.JumpShotOnly, (double)row[2]),
                    (BuffStatIds.InternalShotCapAuto, BuffValueMode.Sum, BuffCondition.JumpShotOnly, (double)row[3]),
                    (BuffStatIds.InternalShotCapMusket, BuffValueMode.Sum, BuffCondition.JumpShotOnly, (double)row[4]),
                    (BuffStatIds.InternalShotCapHandCannon, BuffValueMode.Sum, BuffCondition.JumpShotOnly, (double)row[5]),
                    (BuffStatIds.InternalShotCapBowgun, BuffValueMode.Sum, BuffCondition.JumpShotOnly, (double)row[6]),
                };
            case "S22":
                return new (int, BuffValueMode, BuffCondition, double)[0];
            case "S23":
                return new[]
                {
                    (BuffStatIds.MaxHpPercent, BuffValueMode.Percent, BuffCondition.None, (double)row[1]),
                    (BuffStatIds.InternalRobotStrength, BuffValueMode.Sum, BuffCondition.None, (double)row[2]),
                    (BuffStatIds.InternalRobotIntelligence, BuffValueMode.Sum, BuffCondition.None, (double)row[3]),
                    (BuffStatIds.MoveSpeedPercent, BuffValueMode.Percent, BuffCondition.None, row[4] * 0.1),
                };
            case "S24":
                return new[] { (BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.RevolverOnly, (double)row[1]) };
            default:
                return new[]
                {
                    (BuffStatIds.GoodHit, BuffValueMode.Percent, BuffCondition.None, row[1] * 0.1),
                    (physical, BuffValueMode.Percent, BuffCondition.SkillWhitelist, (double)row[2]),
                    (magical, BuffValueMode.Percent, BuffCondition.SkillWhitelist, (double)row[2]),
                };
        }
    }

    // ------------------------------------------------------------------ 槽与施放

    [Theory]
    [InlineData("S21")]
    [InlineData("S22")]
    [InlineData("S23")]
    [InlineData("S24")]
    [InlineData("S25")]
    public void TheSlotTakesTheDurationFromColumnZeroByLevel(string label)
    {
        HeroSkillSlot level2 = Skills(label, level: 2).SlotOf(SkillKeys.A);
        HeroSkillSlot level1 = Skills(label, level: 1).SlotOf(SkillKeys.A);
        Assert.Equal(4200.0, level2.BuffDurationMs);
        Assert.Equal(4100.0, level1.BuffDurationMs);
        Assert.Equal((Mp, Cooldown), (level2.ConsumeMp, level2.CooldownMs));
    }

    [Theory]
    [InlineData("S21")]
    [InlineData("S22")]
    [InlineData("S23")]
    [InlineData("S24")]
    [InlineData("S25")]
    public void ACastAttachesTheBuffWhenTheCastMotionEndsWithTheLevelColumnsRecorded(string label)
    {
        using var arena = new GunnerBuffKit.Arena(Skills(label));
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        Assert.Equal((1, 1, 0, 0), (s.SkillCasts, s.BuffCasts, s.BuffsApplied, s.Buffs.Count));
        Assert.Equal((HeroMotion.Skill, SkillId), (arena.Hero.Motion, arena.Hero.SkillId));
        Assert.Equal(AvatarFixture.BuffAni, arena.Hero.CurrentAnimationPath);          // 播的是 [buff motion]
        Assert.Equal(100 - Mp, arena.Vitals.Mp);                                        // 魔法值在放出来时就扣了
        Assert.False(s.Skills.SlotOfSkill(SkillId).Ready);                              // 冷却也是放出来时开始

        arena.Run(200);                                                                 // 施法动作播到一半:还没有增益
        Assert.Equal(0, s.Buffs.Count);

        arena.Run(200);                                                                 // 播完:这一步挂上
        HeroBuff b = Assert.Single(s.Buffs.Active);
        Assert.Equal((SkillId, 4200.0), (b.SkillId, b.DurationMs));                     // 时长是第 0 列
        Assert.Equal((1, 1, 0), (s.BuffsApplied, s.BuffCasts, s.BuffsInterrupted));

        (int Stat, BuffValueMode Mode, BuffCondition Condition, double Value)[] expected = Expected(label, 2);
        Assert.Equal(expected.Length, b.Entries.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal((expected[i].Stat, expected[i].Mode, expected[i].Condition), (b.Entries[i].StatType, b.Entries[i].Mode, b.Entries[i].Condition));
            Assert.Equal(expected[i].Value, b.Entries[i].Value, 6);
        }
        Assert.Empty(b.Whitelist);                                                      // 白名单现在是空表(S25 的名单由 M5 填)
    }

    [Fact]
    public void TheFloatPowerBuffRecordsNoValueAndNoColumnOneMultiplierEverReachesTheBuff()
    {
        int[][] rows = { new[] { 4100, 777777 }, new[] { 4200, 777777 } };
        using var arena = new GunnerBuffKit.Arena(Skills("S22", rows: rows));
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        HeroBuff b = Assert.Single(arena.Session.Buffs.Active);
        Assert.Equal(4200.0, b.DurationMs);
        Assert.Equal(0.0, b.Amount);
        Assert.Empty(b.Entries);
        Assert.Equal(0.0, arena.Session.Buffs.Total(BuffStat.MagicalAttack));
        Assert.Equal(0.0, arena.Session.Buffs.Total(BuffStat.JumpPower));
        Assert.Equal(0.0, arena.Session.Buffs.Total((BuffStat)BuffStatIds.PhysicalAttack));
        Assert.Equal(0.0, arena.Session.Buffs.Total((BuffStat)BuffStatIds.InternalFloatPower));
        HeroSkillSlot slot = arena.Session.Skills.SlotOfSkill(SkillId);
        Assert.Equal(0.0, slot.BuffAmount);
        Assert.Empty(slot.BuffExtraAmounts);
    }

    [Fact]
    public void ThePercentModeBuffsStayOutOfTheAdditiveTotalsButTheSumModeOnesGoIn()
    {
        // S21 的主属性是百分比模式,不进加和;S24 的主属性是加和模式,进加和
        using var s21 = new GunnerBuffKit.Arena(Skills("S21"));
        s21.Run(10, SkillKeys.A);
        s21.Run(400);
        Assert.Equal(1, s21.Session.Buffs.Count);
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int physical, out int magical);
        Assert.Equal(BuffValueMode.Percent, s21.Session.Buffs.Find(SkillId).Mode);
        Assert.Equal(0.0, s21.Session.Buffs.Total((BuffStat)physical));
        Assert.Equal(0.0, s21.Session.Buffs.Total((BuffStat)magical));

        using var s24 = new GunnerBuffKit.Arena(Skills("S24"));
        s24.Run(10, SkillKeys.A);
        s24.Run(400);
        Assert.Equal(BuffValueMode.Sum, s24.Session.Buffs.Find(SkillId).Mode);
        Assert.Equal(21.0, s24.Session.Buffs.Total((BuffStat)BuffStatIds.PhysicalCriticalDamage));
    }

    [Fact]
    public void RecastingReplacesTheBuffAndRestartsTheClockAndRecordsTheEntriesAgain()
    {
        using var arena = new GunnerBuffKit.Arena(Skills("S21", cooldown: 1000));
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        HeroBuff first = s.Buffs.Find(SkillId);
        Assert.NotNull(first);
        double firstRemaining = first.RemainingMs;

        arena.Run(1700);                                                               // 冷却 1000 毫秒走完之后再放
        Assert.True(s.Skills.SlotOfSkill(SkillId).Ready);
        double beforeRecast = s.Buffs.Find(SkillId).RemainingMs;
        Assert.True(beforeRecast < firstRemaining - 1500);

        arena.Run(10, SkillKeys.A);
        Assert.Equal(2, s.BuffCasts);
        Assert.Equal(100 - 2 * Mp, arena.Vitals.Mp);
        Assert.Same(first, s.Buffs.Find(SkillId));                                      // 施法期间旧增益照常倒数
        arena.Run(400);
        HeroBuff second = Assert.Single(s.Buffs.Active);
        Assert.NotSame(first, second);
        Assert.Equal((2, 2), (s.BuffsApplied, s.Buffs.Applied));
        Assert.True(second.RemainingMs > beforeRecast);
        Assert.Equal(7, second.Entries.Count);                                          // 新的一份属性项也记上了
    }

    [Fact]
    public void ACastInterruptedByAHitLeavesNoBuffButStillCostsManaAndCooldown()
    {
        using var arena = new GunnerBuffKit.Arena(Skills("S24"));
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        arena.Run(100);
        Assert.Equal(HeroMotion.Skill, arena.Hero.Motion);
        Assert.True(arena.Hero.BeginHurt(300, 0, 0, true));                              // 施法中被打:施法动作停下
        arena.Run(20);
        Assert.Equal((1, 0, 1, 0), (s.BuffCasts, s.BuffsApplied, s.BuffsInterrupted, s.Buffs.Count));
        arena.Run(1000);
        Assert.Equal(0, s.Buffs.Count);                                                  // 后面也不会补挂
        Assert.Equal(100 - Mp, arena.Vitals.Mp);
        Assert.False(s.Skills.SlotOfSkill(SkillId).Ready);
    }

    [Fact]
    public void DyingClearsTheBuff()
    {
        using var arena = new GunnerBuffKit.Arena(Skills("S25"));
        RoomCombatSession s = arena.Session;
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        Assert.Equal(1, s.Buffs.Count);
        arena.Vitals.Damage(arena.Vitals.Hp);
        Assert.True(s.HeroDead);
        arena.Run(20);
        Assert.Equal(0, s.Buffs.Count);
        Assert.Equal(1, s.BuffsApplied);
    }

    [Fact]
    public void TheBuffTravelsToTheNextRoomWithItsEntriesModeAndRemainingTime()
    {
        using var arena = new GunnerBuffKit.Arena(Skills("S21"));
        arena.Run(10, SkillKeys.A);
        arena.Run(1400);
        HeroBuff from = arena.Session.Buffs.Find(SkillId);
        Assert.NotNull(from);

        var next = new HeroBuffs();                                                      // 换房间:新房间的容器抄过来(HostedRoomRun / DungeonSession 都走这一条)
        next.CopyStateFrom(arena.Session.Buffs);
        HeroBuff copy = next.Find(SkillId);
        Assert.NotNull(copy);
        Assert.NotSame(from, copy);
        Assert.Equal((from.DurationMs, from.RemainingMs, from.Mode, from.Amount), (copy.DurationMs, copy.RemainingMs, copy.Mode, copy.Amount));
        Assert.Equal(from.Entries.Count, copy.Entries.Count);
        for (int i = 0; i < from.Entries.Count; i++)
        {
            Assert.Equal((from.Entries[i].StatType, from.Entries[i].Mode, from.Entries[i].Condition, from.Entries[i].Value),
                (copy.Entries[i].StatType, copy.Entries[i].Mode, copy.Entries[i].Condition, copy.Entries[i].Value));
        }
        Assert.Equal(from.Whitelist.ToArray(), copy.Whitelist.ToArray());

        next.Advance(1000);                                                              // 抄过去的各走各的
        Assert.Equal(from.RemainingMs - 1000, copy.RemainingMs, 6);
    }

    // ------------------------------------------------------------------ 放出来的增益到算伤输入:条件各管各的

    private static GunnerBuffKit.Arena CastAndKeep(string label)
    {
        var arena = new GunnerBuffKit.Arena(Skills(label));
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        Assert.Equal(1, arena.Session.Buffs.Count);
        return arena;
    }

    private static ShotBuffEffects Shot(HeroBuffs buffs, bool jump, int gunKind, int skillId = 0)
    {
        return GunnerBuffRules.Evaluate(buffs, new GunnerShotContext(jump, gunKind, skillId, false, false));
    }

    [Fact]
    public void TheAttackUpBuffReachesTheShotOnlyOnJumpShotsOfAnyGunKind()
    {
        using GunnerBuffKit.Arena arena = CastAndKeep("S21");
        HeroBuffs buffs = arena.Session.Buffs;
        foreach (int gun in new[] { GunKinds.Revolver, GunKinds.Auto, GunKinds.Musket, GunKinds.HandCannon, GunKinds.Bowgun, GunKinds.Unknown })
        {
            ShotBuffEffects jump = Shot(buffs, true, gun);
            // 第 1 列的 21 无论落在倍率格(每项 × 0.01)还是百分点(整数),合起来都是 21 个百分点
            Assert.Equal(21.0, (jump.PhysicalAttackMultiplier - 1.0) * 100.0 + jump.PhysicalAdditionalPercent, 4);
            Assert.Equal(21.0, (jump.MagicalAttackMultiplier - 1.0) * 100.0 + jump.MagicalAdditionalPercent, 4);
            Assert.Equal((0, 0, 0.0f), (jump.PhysicalAttackSum, jump.MagicalAttackSum, jump.CriticalAdd));   // 其余输入不动(五个发射数上限列没有消费者)
            Assert.Equal((0.0f, 0.0f, 0.0f), (jump.HumanRateAdd, jump.FortRateAdd, jump.MonsterRateAdd));
            Assert.True(Shot(buffs, false, gun).IsNeutral);                                                 // 地面上的一击完全中性
            Assert.True(Shot(buffs, false, gun, skillId: 7).IsNeutral);                                     // 技能放出来的非跳跃一击也一样
        }
        Assert.True(GunnerBuffRules.Evaluate(buffs, default).IsNeutral);
    }

    [Fact]
    public void TheCriticalBuffReachesTheShotOnlyWithTheRevolverWhetherOrNotItIsAJumpShot()
    {
        using GunnerBuffKit.Arena arena = CastAndKeep("S24");
        HeroBuffs buffs = arena.Session.Buffs;
        foreach (bool jump in new[] { false, true })
        {
            ShotBuffEffects revolver = Shot(buffs, jump, GunKinds.Revolver);
            Assert.Equal(0.21, revolver.CriticalAdd, 5);                                                    // 第 1 列(21)× 0.01
            Assert.Equal((0, 0, 1.0f, 1.0f), (revolver.PhysicalAttackSum, revolver.MagicalAttackSum, revolver.PhysicalAttackMultiplier, revolver.MagicalAttackMultiplier));
            Assert.Equal((0.0f, 0.0f), (revolver.PhysicalAdditionalPercent, revolver.MagicalAdditionalPercent));
            foreach (int gun in new[] { GunKinds.Auto, GunKinds.Musket, GunKinds.HandCannon, GunKinds.Bowgun, GunKinds.Unknown })
            {
                Assert.True(Shot(buffs, jump, gun).IsNeutral);
            }
        }
        Assert.True(GunnerBuffRules.Evaluate(buffs, default).IsNeutral);
    }

    [Theory]
    [InlineData("S22")]
    [InlineData("S23")]
    [InlineData("S25")]
    public void TheOtherCastBuffsGiveTheShotNothingYet(string label)
    {
        // S22 没有属性项;S23 的数不进任何一击的输入;S25 的攻击力提升挂在空白名单上(M5 填名单之前永不生效),命中率没有消费者
        using GunnerBuffKit.Arena arena = CastAndKeep(label);
        HeroBuffs buffs = arena.Session.Buffs;
        foreach (bool jump in new[] { false, true })
        {
            foreach (int gun in new[] { GunKinds.Revolver, GunKinds.Auto, GunKinds.Unknown })
            {
                Assert.True(Shot(buffs, jump, gun).IsNeutral);
                Assert.True(Shot(buffs, jump, gun, skillId: 7).IsNeutral);
            }
        }
    }

    // ------------------------------------------------------------------ 耗蓝与冷却

    [Fact]
    public void TheCastIsRefusedWhenTheManaIsShortOrTheSkillIsCoolingDownAndTheCostsFollowTheSkillData()
    {
        using var poor = new GunnerBuffKit.Arena(Skills("S23"), mp: Mp - 1);
        poor.Run(10, SkillKeys.A);
        Assert.Equal((0, Mp - 1), (poor.Session.BuffCasts, poor.Vitals.Mp));
        Assert.Equal(SkillCastResult.NoMp, poor.Skills.LastCastResult);

        using var arena = new GunnerBuffKit.Arena(Skills("S23"), mp: Mp);              // 刚好够
        arena.Run(10, SkillKeys.A);
        Assert.Equal((1, 0), (arena.Session.BuffCasts, arena.Vitals.Mp));
        arena.Run(400);
        arena.Run(10, SkillKeys.A);                                                      // 冷却还没走完
        Assert.Equal((1, SkillCastResult.Cooldown), (arena.Session.BuffCasts, arena.Skills.LastCastResult));
    }


    // ------------------------------------------------------------------ 变异阶段补:配方上的技能白名单、记录入口的两条防御分支

    [Fact]
    public void ASkillWhitelistOnTheRecipeReachesTheBuffAndTravelsWithItToTheNextRoom()
    {
        const int listed = 907;
        const int unlisted = 908;
        BuffRecipe recipe = Recipe("S25").WithWhitelist(listed);
        SkillDef def = GunnerBuffKit.Def(SkillId, 2, new[] { Cooldown, Cooldown }, new[] { Mp, Mp }, null, null, Rows);
        var skills = new HeroSkills(new[] { new HeroSkillSlot(SkillKeys.A, SkillId, 2, def) { Buff = recipe } }, null, JobCombatProfile.GunnerJob);
        using var arena = new GunnerBuffKit.Arena(skills);
        arena.Run(10, SkillKeys.A);
        arena.Run(400);
        HeroBuff buff = Assert.Single(arena.Session.Buffs.Active);
        Assert.Equal(new[] { listed }, buff.Whitelist.ToArray());                                       // 配方上的名单记到了增益上

        // 名单内的技能吃到攻击力项(第 2 列 = 22 个百分点,倍率格 1 + 22 × 0.01),名单外的与没有技能号的一击中性
        Assert.Equal(1.22, Shot(arena.Session.Buffs, false, GunKinds.Unknown, listed).PhysicalAttackMultiplier, 4);
        Assert.Equal(1.22, Shot(arena.Session.Buffs, false, GunKinds.Unknown, listed).MagicalAttackMultiplier, 4);
        Assert.True(Shot(arena.Session.Buffs, false, GunKinds.Unknown, unlisted).IsNeutral);
        Assert.True(Shot(arena.Session.Buffs, false, GunKinds.Unknown, 0).IsNeutral);

        // 换房间:名单跟着增益抄过去,新容器里照样只放行名单内的技能
        var next = new HeroBuffs();
        next.CopyStateFrom(arena.Session.Buffs);
        Assert.Equal(new[] { listed }, next.Find(SkillId).Whitelist.ToArray());
        Assert.Equal(1.22, Shot(next, false, GunKinds.Unknown, listed).PhysicalAttackMultiplier, 4);
        Assert.True(Shot(next, false, GunKinds.Unknown, unlisted).IsNeutral);
    }

    [Fact]
    public void RecordingTheDetailOfASlotWhoseBuffOrRecipeIsMissingDoesNothingAndNeverThrows()
    {
        // 唯一的调用点保证"增益已挂上、槽有配方",这两条防御分支从公开入口走不到;这里直接调私有入口把它们钉住
        using var arena = new GunnerBuffKit.Arena(Skills("S21"));
        RoomCombatSession s = arena.Session;
        System.Reflection.MethodInfo record = typeof(RoomCombatSession).GetMethod("RecordBuffDetail", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(record);

        HeroSkillSlot slot = s.Skills.SlotOfSkill(SkillId);
        Assert.NotNull(slot.Buff);
        record.Invoke(s, new object[] { slot });                                                         // 槽有配方、增益没挂上:不记、不抛
        Assert.Equal(0, s.Buffs.Count);

        s.Buffs.Apply(SkillId, BuffStat.MagicalAttack, 10, 5000);                                        // 增益挂上了、槽却没有配方
        var bare = new HeroSkillSlot(SkillKeys.S, SkillId, 1, slot.Def);
        Assert.Null(bare.Buff);
        record.Invoke(s, new object[] { bare });
        Assert.Empty(s.Buffs.Find(SkillId).Entries);
        Assert.Empty(s.Buffs.Find(SkillId).Whitelist);
    }
}
