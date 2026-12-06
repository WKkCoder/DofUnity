using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// S33(枪手系状态 0x17,身体命中)在战斗会话里的整条链:快捷键 S → 起手(耗蓝、冷却)→ 播身体动画(自带攻击框,第 1、2 帧)→ 命中一次 → 动画播完回站立。
/// 没有放出的对象、不滑行;动画变速 = 1 + [level info] 第 1 列 × 0.01(纯技能因子,不看枪方案);伤害取第 6 列百分比与第 0 列固定值。
/// <para>
/// 世界的手算底稿(见 <see cref="AttackSkillData"/>):动画 4 帧各 50 毫秒,整段 200 毫秒,第 1、2 帧([50, 150) 动画毫秒)带攻击框;[level info] 第 1 列 20 / 25 / 30(第 1 到 3 级);
/// 耗蓝 11、冷却 5000、主角 MP 100;每步 10 毫秒,第 k 步结束时状态计时器是 (k + 1) × 10。公式:r = 1.0 × (1 + 列 × 0.01)(主角自己的倍率 AR 照常乘上,S = 1000 时是 1);
/// 总时长 = ⌈200 ÷ r⌉,离开技能状态的步号 = ⌈总时长 ÷ 10⌉ − 1;第 1 帧开头在计时器 ≥ 50 ÷ r 时到,第一次命中就在那一步。
/// </para>
/// </summary>
public class GunnerAttackS33Tests
{
    // ------------------------------------------------------------------ 时间轴:(等级, 第一次命中的步号, 离开技能状态的步号)

    [Theory]
    [InlineData(1, 4, 16)]       // r = 1.20:总时长 ⌈166.7⌉ = 167 → 离开 ⌈16.7⌉ − 1 = 16;第 1 帧开头 50 ÷ 1.2 = 41.7 → 计时器 50 即第 4 步
    [InlineData(2, 3, 15)]       // r = 1.25:总时长 160 → 离开 15;50 ÷ 1.25 = 40 → 计时器 40 即第 3 步(40 × 1.25 恰好 50)
    [InlineData(3, 3, 15)]       // r = 1.30:总时长 ⌈153.8⌉ = 154 → 离开 ⌈15.4⌉ − 1 = 15;50 ÷ 1.3 = 38.5 → 第 3 步
    public void TheAnimationRateIsOnePlusTheLevelColumnTimesOneHundredthSoTheHitAndTheEndMoveWithTheLevel(int level, int firstHit, int endStep)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, level33: level);
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 60);
        Assert.Equal(firstHit, t.FirstHitStep);
        Assert.Equal(endStep, t.EndStep);
        Assert.Equal(-1.0, t.EndMs);                      // 没有设结束时刻:状态跟着动画走
        Assert.Equal(0, t.Spawned);                       // 不放对象
        Assert.Equal(1, t.Hits);
    }

    [Fact]
    public void TheHeroOwnAttackRateStillMultipliesOnTopOfTheSkillFactor()
    {
        // 快枪:主角动画倍率 0.82;等级 2 的技能因子 1.25 → 有效 1.025:总时长 ⌈200 ÷ 1.025⌉ = ⌈195.1⌉ = 196 → 离开 ⌈19.6⌉ − 1 = 19;
        // 第 1 帧开头 50 ÷ 1.025 = 48.8 → 计时器 50,第 4 步。(不乘主角倍率会是 15 / 3;乘了枪方案再乘一遍会更慢。)
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(733), quickGun: true);
        rig.Idle(2);
        Assert.Equal(0.82, rig.Hero.AttackAnimationRate, 9);
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 60);
        Assert.Equal((4, 19), (t.FirstHitStep, t.EndStep));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheGunPlanDoesNotTouchTheRateOfABodyHitSkill(int gun)
    {
        // 五把合成枪的挥击速度各不相同(1000 / 500 / 800 / 2000 / 1250),S33 的时间轴全都一样:没打到人时的离开步号都是 15,
        // 打到人时第一次命中的步号都是 3(计时器 40 ms 时第 1 帧开头,与枪无关)。
        using var far = AttackRig.Create(2, gun, new[] { 900 });
        far.Idle(2);
        SkillTimeline none = far.Cast(SkillKeys.S, steps: 60);
        Assert.Equal((-1, 15, 0), (none.FirstHitStep, none.EndStep, none.Hits));

        using var near = AttackRig.Create(2, gun, new[] { 350 });
        near.Idle(2);
        SkillTimeline t = near.Cast(SkillKeys.S, steps: 60);
        Assert.Equal(3, t.FirstHitStep);
        Assert.Equal(1, t.Hits);
    }

    [Theory]
    [InlineData(0, 15)]
    [InlineData(1, 20)]     // 合成角色脚本的"武器命中表"里第 1 项的命中停顿是 44 ms(GunnerShapedFixture.GunStunMs);S33 的攻击信息没写 [hit info],取武器那一项 → 主角定住 44 ms:
                            // 总时长 160 + 44 = 204 → 离开 ⌈20.4⌉ − 1 = 20(原有的命中停顿机制,与 S33 的变速无关;其余四把枪的武器项停顿是 0)
    [InlineData(2, 15)]
    [InlineData(3, 15)]
    [InlineData(4, 15)]
    public void AnExistingWeaponHitStopStillFreezesTheHeroDuringABodyHit(int gun, int endStep)
    {
        using var rig = AttackRig.Create(2, gun, new[] { 350 });
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 60);
        Assert.Equal((3, endStep), (t.FirstHitStep, t.EndStep));
    }

    [Fact]
    public void TheFemaleGunnerHasTheSameTimeline()
    {
        using var rig = AttackRig.Create(5, 0, new[] { 350 });
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 60);
        Assert.Equal((3, 15, 0), (t.FirstHitStep, t.EndStep, t.Spawned));
    }

    // ------------------------------------------------------------------ 起手:耗蓝、冷却

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingSpendsTheMpExactlyOnceAndStartsTheFullCooldown(int job)
    {
        using var rig = AttackRig.Create(job, 0);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(AttackSkillData.S33Id, rig.Hero.SkillId);
        Assert.Equal(89, rig.Mp);                                          // 100 − 11
        Assert.Equal(5000.0, rig.Slot33.CooldownLeftMs);
        rig.Idle(40);
        Assert.Equal(89, rig.Mp);
        Assert.Equal(4600.0, rig.Slot33.CooldownLeftMs);
    }

    [Fact]
    public void TheCooldownEndsExactlyFiveThousandMillisecondsAfterTheCast()
    {
        using var rig = AttackRig.Create(2, 0);
        rig.Tick(SkillKeys.S);
        rig.Idle(498);
        rig.Tick(SkillKeys.S);                                              // 第 499 步开头还剩 10
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(89, rig.Mp);
        rig.Tick(SkillKeys.S);                                              // 第 500 步开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(78, rig.Mp);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(12, true)]
    [InlineData(10, false)]
    [InlineData(0, false)]
    public void TheMpGateIsExactlyTheCost(int mp, bool casts)
    {
        using var rig = AttackRig.Create(2, 0);
        Assert.True(rig.S.Vitals.TrySpendMp(100 - mp));
        rig.Tick(SkillKeys.S);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - 11 : mp, rig.Mp);
        Assert.Equal(casts ? 5000.0 : 0.0, rig.Slot33.CooldownLeftMs);
    }

    [Fact]
    public void TheTwoSkillsHaveIndependentCooldownsAndMp()
    {
        using var rig = AttackRig.Create(2, 0);
        rig.Tick(SkillKeys.S);                                              // S33
        rig.Idle(40);
        rig.Tick(SkillKeys.A);                                              // S58 照样放得出
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(100 - 11 - 7, rig.Mp);
        Assert.Equal(3000.0, rig.Slot58.CooldownLeftMs);
        Assert.Equal(5000.0 - 410, rig.Slot33.CooldownLeftMs);
    }

    // ------------------------------------------------------------------ 命中:谁挨、挨几次、不放对象、不滑行

    [Fact]
    public void OnlyTheMonstersInTheBodyBoxAheadOfTheHeroAreHitAndEachOnlyOnce()
    {
        // 攻击框在主角身前约 [320, 380],怪物受击框两侧各约 20:340 / 380 在内;200 在背后,560 在前方更远处。两帧都有框,每个目标仍只打一次。
        using var rig = AttackRig.Create(2, 0, new[] { 200, 340, 380, 560 });
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 40);
        Assert.Equal(new[] { 340, 380 }, rig.HitMonsterXs());
        Assert.Equal((2, 0, 0), (t.Hits, t.ObjectHits, t.Spawned));
    }

    [Fact]
    public void FacingLeftTheBoxMirrorsToTheOtherSideOfTheHero()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 20, 100, 240, 260, 340, 400, 560 });
        rig.Tick(dirX: -1);
        rig.Idle(5);
        rig.Cast(SkillKeys.S, steps: 40);
        Assert.Equal(new[] { 240, 260 }, rig.HitMonsterXs());
    }

    [Fact]
    public void AMonsterInsideBothBoxFramesIsStillHitExactlyOnce()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 });
        SkillTimeline t = rig.Cast(SkillKeys.S, steps: 40);
        Assert.Equal(1, t.Hits);
        Assert.True(rig.DamageTaken() > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHeroDoesNotSlideDuringTheSkill(bool facingLeft)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 });
        if (facingLeft)
        {
            rig.Tick(dirX: -1);
            rig.Idle(5);
        }
        double x = rig.Hero.X;
        double y = rig.Hero.Y;
        for (int i = 0; i < 20; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.S : SkillKeys.None);
            Assert.Equal(x, rig.Hero.X);
            Assert.Equal(y, rig.Hero.Y);
        }
    }

    [Fact]
    public void ACastDuringTheSameStepAsAnAttackPressVoidsTheAttackAndNoChainRuns()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 });
        rig.Tick(SkillKeys.S, press: true);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Idle(30);
        Assert.Equal(0, rig.S.HeroShotsFired);
    }

    [Fact]
    public void PressingTheKeyAgainWhileTheSkillRunsDoesNotChainOrRecast()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 });
        for (int i = 0; i < 12; i++)
        {
            rig.Tick(SkillKeys.S);
        }
        rig.Idle(40);
        Assert.Equal(89, rig.Mp);
        Assert.Equal(1, rig.S.Hits);
    }

    // ------------------------------------------------------------------ 伤害取数

    [Theory]
    [InlineData(1, 300, 50)]
    [InlineData(2, 350, 60)]
    [InlineData(3, 400, 70)]
    public void TheDamagePercentIsColumnSixAndTheFixedPartColumnZeroOfTheCurrentLevel(int level, int percent, int fixedPart)
    {
        using var rig = AttackRig.Create(2, 0, level33: level);
        HeroStrikeInfo strike = rig.Slot33.StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);
        Assert.Equal(fixedPart, strike.SkillFixed);
        Assert.Equal(AttackSkillData.S33Bonus, strike.DamageBonus);        // 攻击信息取角色脚本 [etc attack info] 第 3 项
        Assert.Equal(AttackSkillData.S33PushAside, strike.PushAside);
    }

    [Fact]
    public void ADeeperLevelDealsMoreDamage()
    {
        var damage = new int[3];
        for (int level = 1; level <= 3; level++)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 350 }, level33: level);
            rig.Cast(SkillKeys.S, steps: 40);
            damage[level - 1] = rig.DamageTaken();
        }
        Assert.True(damage[0] > 0);
        Assert.True(damage[1] > damage[0]);
        Assert.True(damage[2] > damage[1]);
    }

    // ------------------------------------------------------------------ 只落表的数据位不影响任何行为;命中后走普通受击硬直

    // 神枪手线 MS-1 改写:原来这条测"眩晕几率、等级、持续、击退比率四列一起改,逐步行为不变、四项都算占位"。眩晕三列从 MS-1 起有了消费者
    // (怪物侧受控状态,见 GunnerMonsterStatusS33Tests),改它们会改变行为,所以这条只留仍然只落表的击退比率一列:改它逐步行为不变、只剩它这一项算占位。
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public void ChangingTheKnockbackColumnChangesNothingThatHappensStepByStep(int factor)
    {
        string Run(GunShotSpec spec, out HeroSkillSlot slot)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 340, 360 }, spec: spec);
            slot = rig.Slot33;
            var log = new List<string>();
            for (int i = 0; i < 80; i++)
            {
                rig.Tick(i == 0 ? SkillKeys.S : SkillKeys.None);
                log.Add(rig.Signature());
            }
            return string.Join("\n", log);
        }

        string baseline = Run(GunShotSpec.WithAttackSkills, out _);
        string changed = Run(GunShotSpec.WithAttackSkillsKnockback(factor), out HeroSkillSlot slot);
        Assert.Equal(baseline, changed);
        Assert.Equal(1, GunnerAttackRules.PlaceholderCount(slot.Recipe, slot.Def));     // 只剩击退时间比率一项算占位(眩晕几率、等级、持续三项 MS-1 起有消费者,此前是四项)
    }

    [Fact]
    public void AHitMonsterGoesThroughTheOrdinaryHurtStiffnessAndNothingElse()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 });
        var phases = new List<MonsterPhase>();
        for (int i = 0; i < 60; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.S : SkillKeys.None);
            phases.Add(rig.S.Monsters[0].Phase);
        }
        Assert.Equal(MonsterPhase.Hurt, phases[3]);                          // 命中那一步进入受击硬直
        Assert.NotEqual(MonsterPhase.Hurt, phases[2]);
        int hurtSteps = phases.Count(p => p == MonsterPhase.Hurt);
        Assert.True(hurtSteps > 1);                                          // 硬直持续若干步,之后恢复(没有眩晕、冰冻一类的阶段)
        Assert.NotEqual(MonsterPhase.Hurt, phases[59]);
        Assert.DoesNotContain(MonsterPhase.Dying, phases);
    }

    // ------------------------------------------------------------------ 槽

    [Fact]
    public void TheSkillBarSlotCarriesTheRegisteredRecipeAndTheUnconditionalCancelClass()
    {
        using var rig = AttackRig.Create(2, 0);
        Assert.Same(SkillRecipes.Default.Find(JobCombatProfile.GunnerJob, AttackSkillData.S33Id), rig.Slot33.Recipe);
        Assert.Equal(GunnerShotCancelClass.Unconditional, rig.Slot33.ShotCancel);
        Assert.Equal(SkillKeys.S, rig.Slot33.Key);
        Assert.Equal(11, rig.Slot33.ConsumeMp);
        Assert.Equal(5000, rig.Slot33.CooldownMs);
    }
}
