using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// S30(枪手系状态 0x14,身体命中;M5b-1 起另带一段帧触发的前冲,逐步曲线见 <see cref="GunnerAttackLungeSessionTests"/>)在战斗会话里的整条链:快捷键 F → 起手(耗蓝、冷却)→ 播身体动画(自带攻击框,第 1、2 帧)→ 命中一次 → 动画播完回站立。
/// 与 S33 同形(没有放出的对象、变速 = 1 + [level info] 第 1 列 × 0.01),但动作、攻击信息、伤害列(百分比第 0 列、固定值第 3 列)、第 2 列(没读通的字段,只落表)都是自己的。
/// <para>
/// 世界的手算底稿(见 <see cref="AttackSkillData"/>):动画 3 帧 80、60、100 毫秒,整段 240 毫秒,第 1、2 帧([80, 240) 动画毫秒)带攻击框;[level info] 第 1 列 10 / 20 / 40(第 1 到 3 级);
/// 耗蓝 9、冷却 4000、主角 MP 100;每步 10 毫秒,第 k 步结束时状态计时器是 (k + 1) × 10。公式:r = 1.0 × (1 + 列 × 0.01);
/// 总时长 = ⌈240 ÷ r⌉,离开技能状态的步号 = ⌈总时长 ÷ 10⌉ − 1;第 1 帧开头在计时器 ≥ 80 ÷ r 时到,第一次命中就在那一步。
/// </para>
/// </summary>
public class GunnerAttackS30Tests
{
    // ------------------------------------------------------------------ 时间轴:(等级, 第一次命中的步号, 离开技能状态的步号)

    [Theory]
    [InlineData(1, 7, 21)]       // r = 1.10:总时长 ⌈218.2⌉ = 219 → 离开 ⌈21.9⌉ − 1 = 21;第 1 帧开头 80 ÷ 1.1 = 72.7 → 计时器 80 即第 7 步
    [InlineData(2, 6, 19)]       // r = 1.20:总时长 200 → 离开 19;80 ÷ 1.2 = 66.7 → 计时器 70 即第 6 步
    [InlineData(3, 5, 17)]       // r = 1.40:总时长 ⌈171.4⌉ = 172 → 离开 ⌈17.2⌉ − 1 = 17;80 ÷ 1.4 = 57.1 → 计时器 60 即第 5 步
    public void TheAnimationRateIsOnePlusTheLevelColumnTimesOneHundredthSoTheHitAndTheEndMoveWithTheLevel(int level, int firstHit, int endStep)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, level30: level);
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 60);
        Assert.Equal(firstHit, t.FirstHitStep);
        Assert.Equal(endStep, t.EndStep);
        Assert.Equal(-1.0, t.EndMs);                      // 没有设结束时刻:状态跟着动画走
        Assert.Equal(0, t.Spawned);                       // 不放对象
        Assert.Equal(1, t.Hits);
    }

    [Fact]
    public void TheHeroOwnAttackRateStillMultipliesOnTopOfTheSkillFactor()
    {
        // 快枪:主角动画倍率 0.82;等级 2 的技能因子 1.2 → 有效 0.984:总时长 ⌈240 ÷ 0.984⌉ = ⌈243.9⌉ = 244 → 离开 ⌈24.4⌉ − 1 = 24;
        // 第 1 帧开头 80 ÷ 0.984 = 81.3 → 计时器 90,第 8 步。(不乘主角倍率会是 6 / 19;乘了枪方案再乘一遍会更慢。)
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(733), quickGun: true, learnS30: true);
        rig.Idle(2);
        Assert.Equal(0.82, rig.Hero.AttackAnimationRate, 9);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 60);
        Assert.Equal((8, 24), (t.FirstHitStep, t.EndStep));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheGunPlanDoesNotTouchTheRateOfABodyHitSkill(int gun)
    {
        // 五把合成枪的挥击速度各不相同(1000 / 500 / 800 / 2000 / 1250),S30 的时间轴全都一样:没打到人时的离开步号都是 19,
        // 打到人时第一次命中的步号都是 6(计时器 70 ms 时第 1 帧开头,与枪无关)。
        using var far = AttackRig.Create(2, gun, new[] { 900 }, learnS30: true);
        far.Idle(2);
        SkillTimeline none = far.Cast(SkillKeys.F, steps: 60);
        Assert.Equal((-1, 19, 0), (none.FirstHitStep, none.EndStep, none.Hits));

        using var near = AttackRig.Create(2, gun, new[] { 350 }, learnS30: true);
        near.Idle(2);
        SkillTimeline t = near.Cast(SkillKeys.F, steps: 60);
        Assert.Equal(6, t.FirstHitStep);
        Assert.Equal(1, t.Hits);
    }

    [Theory]
    [InlineData(0, 19)]
    [InlineData(1, 24)]     // 合成角色脚本的"武器命中表"第 1 项的命中停顿 44 ms(GunnerShapedFixture.GunStunMs);S30 的攻击信息没写 [hit info],取武器那一项 → 主角定住 44 ms:
                            // 总时长 200 + 44 = 244 → 离开 ⌈24.4⌉ − 1 = 24(原有的命中停顿机制,与 S30 的变速无关;其余四把枪的武器项停顿是 0)
    [InlineData(2, 19)]
    [InlineData(3, 19)]
    [InlineData(4, 19)]
    public void AnExistingWeaponHitStopStillFreezesTheHeroDuringABodyHit(int gun, int endStep)
    {
        using var rig = AttackRig.Create(2, gun, new[] { 350 }, learnS30: true);
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 60);
        Assert.Equal((6, endStep), (t.FirstHitStep, t.EndStep));
    }

    [Fact]
    public void TheFemaleGunnerHasTheSameTimeline()
    {
        using var rig = AttackRig.Create(5, 0, new[] { 350 }, learnS30: true);
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 60);
        Assert.Equal((6, 19, 0), (t.FirstHitStep, t.EndStep, t.Spawned));
    }

    // ------------------------------------------------------------------ 起手:耗蓝、冷却

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingSpendsTheMpExactlyOnceAndStartsTheFullCooldown(int job)
    {
        using var rig = AttackRig.Create(job, 0, learnS30: true);
        rig.Tick(SkillKeys.F);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(AttackSkillData.S30Id, rig.Hero.SkillId);
        Assert.Equal(91, rig.Mp);                                          // 100 − 9
        Assert.Equal(4000.0, rig.Slot30.CooldownLeftMs);
        rig.Idle(40);
        Assert.Equal(91, rig.Mp);
        Assert.Equal(3600.0, rig.Slot30.CooldownLeftMs);
    }

    [Fact]
    public void TheCooldownEndsExactlyFourThousandMillisecondsAfterTheCast()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true);
        rig.Tick(SkillKeys.F);
        rig.Idle(398);
        rig.Tick(SkillKeys.F);                                              // 第 399 步开头还剩 10
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(91, rig.Mp);
        rig.Tick(SkillKeys.F);                                              // 第 400 步开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(82, rig.Mp);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, true)]
    [InlineData(8, false)]
    [InlineData(0, false)]
    public void TheMpGateIsExactlyTheCost(int mp, bool casts)
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true);
        Assert.True(rig.S.Vitals.TrySpendMp(100 - mp));
        rig.Tick(SkillKeys.F);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - 9 : mp, rig.Mp);
        Assert.Equal(casts ? 4000.0 : 0.0, rig.Slot30.CooldownLeftMs);
    }

    [Fact]
    public void TheThreeSkillsHaveIndependentCooldownsAndMp()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true);
        rig.Tick(SkillKeys.F);                                              // S30
        rig.Idle(40);
        rig.Tick(SkillKeys.S);                                              // S33 照样放得出
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        rig.Idle(40);
        rig.Tick(SkillKeys.A);                                              // S58 也是
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(100 - 9 - 11 - 7, rig.Mp);
        Assert.Equal(3000.0, rig.Slot58.CooldownLeftMs);
        Assert.Equal(5000.0 - 410, rig.Slot33.CooldownLeftMs);
        Assert.Equal(4000.0 - 820, rig.Slot30.CooldownLeftMs);
    }

    // ------------------------------------------------------------------ 命中:谁挨、挨几次、不放对象

    [Fact]
    public void OnlyTheMonstersInTheBodyBoxAheadOfTheHeroAreHitAndEachOnlyOnce()
    {
        // 攻击框在主角身前约 [320, 380],怪物受击框两侧各约 20:340 / 380 在内;200 在背后,560 在前方更远处。两帧都有框,每个目标仍只打一次。
        using var rig = AttackRig.Create(2, 0, new[] { 200, 340, 380, 560 }, learnS30: true);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 40);
        Assert.Equal(new[] { 340, 380 }, rig.HitMonsterXs());
        Assert.Equal((2, 0, 0), (t.Hits, t.ObjectHits, t.Spawned));
    }

    [Fact]
    public void FacingLeftTheBoxMirrorsToTheOtherSideOfTheHero()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 20, 100, 240, 260, 340, 400, 560 }, learnS30: true);
        rig.Tick(dirX: -1);
        rig.Idle(5);
        rig.Cast(SkillKeys.F, steps: 40);
        Assert.Equal(new[] { 240, 260 }, rig.HitMonsterXs());
    }

    [Fact]
    public void AMonsterInsideBothBoxFramesIsStillHitExactlyOnce()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true);
        SkillTimeline t = rig.Cast(SkillKeys.F, steps: 40);
        Assert.Equal(1, t.Hits);
        Assert.True(rig.DamageTaken() > 0);
    }

    // 神枪手线 M5b-1 改写(旧值 → 新值 → 为什么):旧测试名 TheHeroDoesNotSlideDuringTheSkillEvenWithTheDirectionKeyHeld,
    // 旧断言"按着朝向方向键放 S30 也原地不动"(那时前冲还没读通、没做)→ 新断言"放技能那一步按着朝向一侧的方向键就往前冲 22.5 像素(朝左镜像),没按 / 反着按原地不动"
    // → 因为原版 S30 的状态代码在动画帧号走到 1 的第一步发一次前冲(E-593,E-598)。
    // 另:旧测试跑在默认合成空房里,那张图的通行表只有 6 行、主角站的 y = 100 在表外,一步也走不动,所以旧断言在那个世界里是空转;
    // 新测试改用可走的合成房(GunnerLookWorld.WalkableMap),前冲的逐步曲线与边缘夹住见 GunnerAttackLungeSessionTests。
    [Theory]
    [InlineData(false, 0, 0.0)]         // 朝右、没按:原地
    [InlineData(true, 0, 0.0)]          // 朝左、没按:原地
    [InlineData(false, 1, 22.5)]        // 朝右、按右:前冲 22.5(朝右为 +)
    [InlineData(true, -1, -22.5)]       // 朝左、按左:前冲 22.5(朝左为 -)
    [InlineData(false, -1, 0.0)]        // 朝右、按左(反着按):原地
    [InlineData(true, 1, 0.0)]          // 朝左、按右(反着按):原地
    public void TheHeroLungesOnlyWhenTheDirectionKeyOfTheFacingIsHeldAtTheCast(bool facingLeft, int heldDirection, double displacement)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, map: GunnerLookWorld.WalkableMap());
        if (facingLeft)
        {
            rig.Tick(dirX: -1);
            rig.Idle(5);
        }
        double x = rig.Hero.X;
        double y = rig.Hero.Y;
        for (int i = 0; i < 20; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None, dirX: i == 0 ? heldDirection : 0);
            Assert.Equal(y, rig.Hero.Y);                                   // 纵向从不动
        }
        Assert.Equal(x + displacement, rig.Hero.X, 9);
    }

    [Fact]
    public void ACastDuringTheSameStepAsAnAttackPressVoidsTheAttackAndNoChainRuns()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true);
        rig.Tick(SkillKeys.F, press: true);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Idle(30);
        Assert.Equal(0, rig.S.HeroShotsFired);
    }

    [Fact]
    public void PressingTheKeyAgainWhileTheSkillRunsDoesNotChainOrRecast()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true);
        for (int i = 0; i < 12; i++)
        {
            rig.Tick(SkillKeys.F);
        }
        rig.Idle(40);
        Assert.Equal(91, rig.Mp);
        Assert.Equal(1, rig.S.Hits);
    }

    // ------------------------------------------------------------------ 伤害取数

    [Theory]
    [InlineData(1, 110, 40)]
    [InlineData(2, 130, 50)]
    [InlineData(3, 150, 60)]
    public void TheDamagePercentIsColumnZeroAndTheFixedPartColumnThreeOfTheCurrentLevel(int level, int percent, int fixedPart)
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, level30: level);
        HeroStrikeInfo strike = rig.Slot30.StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);
        Assert.Equal(fixedPart, strike.SkillFixed);
        Assert.Equal(AttackSkillData.S30Bonus, strike.DamageBonus);        // 攻击信息取角色脚本 [etc attack info] 第 1 项
        Assert.Equal(AttackSkillData.S30PushAside, strike.PushAside);
    }

    [Fact]
    public void ADeeperLevelDealsMoreDamage()
    {
        var damage = new int[3];
        for (int level = 1; level <= 3; level++)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, level30: level);
            rig.Cast(SkillKeys.F, steps: 40);
            damage[level - 1] = rig.DamageTaken();
        }
        Assert.True(damage[0] > 0);
        Assert.True(damage[1] > damage[0]);
        Assert.True(damage[2] > damage[1]);
    }

    // ------------------------------------------------------------------ 只落表的数据位不影响任何行为;命中后走普通受击硬直

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public void ChangingTheReservedColumnChangesNothingThatHappensStepByStep(int factor)
    {
        string Run(GunShotSpec spec, out HeroSkillSlot slot)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 340, 360 }, spec: spec, learnS30: true);
            slot = rig.Slot30;
            var log = new List<string>();
            for (int i = 0; i < 80; i++)
            {
                rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None);
                log.Add(rig.Signature());
            }
            return string.Join("\n", log);
        }

        string baseline = Run(GunShotSpec.WithAttackSkills, out _);
        string changed = Run(GunShotSpec.WithAttackSkillsUnwired(factor), out HeroSkillSlot slot);
        Assert.Equal(baseline, changed);
        Assert.Equal(1, GunnerAttackRules.PlaceholderCount(slot.Recipe, slot.Def));      // 第 2 列(没读通的字段):一项占位
    }

    [Fact]
    public void AHitMonsterGoesThroughTheOrdinaryHurtStiffnessAndNothingElse()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true);
        var phases = new List<MonsterPhase>();
        for (int i = 0; i < 60; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None);
            phases.Add(rig.S.Monsters[0].Phase);
        }
        Assert.Equal(MonsterPhase.Hurt, phases[6]);                          // 命中那一步进入受击硬直
        Assert.NotEqual(MonsterPhase.Hurt, phases[5]);
        int hurtSteps = phases.Count(p => p == MonsterPhase.Hurt);
        Assert.True(hurtSteps > 1);
        Assert.NotEqual(MonsterPhase.Hurt, phases[59]);
        Assert.DoesNotContain(MonsterPhase.Dying, phases);
    }

    // ------------------------------------------------------------------ 槽

    [Fact]
    public void TheSkillBarSlotCarriesTheRegisteredRecipeAndTheUnconditionalCancelClass()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true);
        Assert.Same(SkillRecipes.Default.Find(JobCombatProfile.GunnerJob, AttackSkillData.S30Id), rig.Slot30.Recipe);
        Assert.Equal(GunnerShotCancelClass.Unconditional, rig.Slot30.ShotCancel);
        Assert.Equal(SkillKeys.F, rig.Slot30.Key);
        Assert.Equal(9, rig.Slot30.ConsumeMp);
        Assert.Equal(4000, rig.Slot30.CooldownMs);
    }

    [Fact]
    public void WithoutLearningItTheKeyIsUnboundAndTheOtherTwoStillWork()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: false);
        rig.Tick(SkillKeys.F);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.Equal(100, rig.Mp);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
    }
}
