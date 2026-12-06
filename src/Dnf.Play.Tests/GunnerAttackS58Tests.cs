using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// S58(枪手系状态 0x1f,定点放对象)在战斗会话里的整条链:服务端技能树学会 → 快捷键 A → 起手(耗蓝、冷却)→ 播施放动画 → 动画播到第 3 帧开头放一个被动对象
/// → 对象自己的攻击框打怪 → 状态在"第 3 帧开头的墙钟 + 恢复毫秒 × 1000 ÷ 收枪千分"结束。登记表与会话装配都是生产路径(<see cref="AttackRig"/>),数据是合成的。
/// <para>
/// 世界的手算底稿(见 <see cref="AttackSkillData"/>):S58 动画 5 帧 40 / 60 / 50 / 70 / 80 毫秒,第 3 帧从 150 毫秒起,整段 300 毫秒;恢复毫秒 100;耗蓝 7、冷却 3000、主角 MP 100;
/// 对象动画 3 帧各 100 毫秒、攻击框 x 从 −40 起宽 140(朝右时在对象前后各一截)、怪物生命 1 000 000(打不死);主角站在 (300, 100)。每步 10 毫秒,第 k 步结束时状态计时器是 (k + 1) × 10。
/// 合成枪表(第 g 把):挥击基数 1000 / 500 / 800 / 2000 / 1250、收枪基数 1000 / 500 / 800 / 400 / 1000;女性挥击再乘 1.25(取整),收枪不乘。
/// 公式:有效倍率 r = 挥击千分 ÷ 1000(攻速 S = 1000,主角自己的倍率 1);第 3 帧开头的墙钟 = ⌊150 × 100 ÷ (r × 100)⌋;状态结束 = 墙钟 + 100 × 1000 ÷ 收枪千分(整数除);
/// 对象出现的步号 = 第一个让 (k + 1) × 10 × r ≥ 150 的 k;离开技能状态的步号 = ⌈结束 ÷ 10⌉ − 1。
/// </para>
/// </summary>
public class GunnerAttackS58Tests
{
    // ------------------------------------------------------------------ 时间轴:(职业, 枪, 挥击千分, 收枪千分, 第 3 帧开头墙钟, 状态结束毫秒, 对象出现步号, 离开技能步号)

    public static readonly TheoryData<int, int, int, int, int, int, int, int> Timeline = new TheoryData<int, int, int, int, int, int, int, int>
    {
        // 男:挥击千分 = 枪基数
        { 2, 0, 1000, 1000, 150, 250, 14, 24 },     // r = 1:墙钟 150,结束 150 + 100;出现 k = 14((14+1)×10 = 150);离开 ⌈25⌉ − 1 = 24
        { 2, 1, 500, 500, 300, 500, 29, 49 },       // r = 0.5:墙钟 300,结束 300 + 100000 ÷ 500 = 500;出现 k = 29(300 × 0.5 = 150);离开 49
        { 2, 2, 800, 800, 187, 312, 18, 31 },       // r = 0.8:墙钟 ⌊15000 ÷ 80⌋ = 187,结束 187 + 125 = 312;出现 k = 18(190 × 0.8 = 152 ≥ 150,180 × 0.8 = 144);离开 ⌈31.2⌉ − 1 = 31
        { 2, 3, 2000, 400, 75, 325, 7, 32 },        // r = 2:墙钟 75,结束 75 + 250 = 325(比动画总长 150 晚:定在最后一帧);出现 k = 7(80 × 2 = 160);离开 ⌈32.5⌉ − 1 = 32
        { 2, 4, 1250, 1000, 120, 220, 11, 21 },     // r = 1.25:墙钟 120,结束 220;出现 k = 11(120 × 1.25 = 150);离开 21
        // 女:挥击千分 = ⌊枪基数 × 1.25⌋,收枪千分 = 枪基数
        { 5, 0, 1250, 1000, 120, 220, 11, 21 },
        { 5, 1, 625, 500, 240, 440, 23, 43 },       // r = 0.625:墙钟 ⌊15000 ÷ 62.5⌋ = 240,结束 240 + 200 = 440;出现 k = 23(240 × 0.625 = 150);离开 43
        { 5, 2, 1000, 800, 150, 275, 14, 27 },      // 挥击 1000(r = 1)与收枪 800 分开:墙钟 150,结束 150 + 125 = 275;出现 14;离开 ⌈27.5⌉ − 1 = 27
        { 5, 3, 2500, 400, 60, 310, 5, 30 },        // r = 2.5:墙钟 60,结束 60 + 250;出现 k = 5(60 × 2.5 = 150);离开 30
        { 5, 4, 1562, 1000, 96, 196, 9, 19 },       // 2000 × … 的 1250 × 1.25 = 1562.5 取整 1562:r = 1.562,墙钟 ⌊15000 ÷ 156.2⌋ = 96,结束 196;出现 k = 9(100 × 1.562 = 156);离开 19
    };

    [Theory]
    [MemberData(nameof(Timeline))]
    public void TheStateEndsAtTheFrameThreeStartPlusTheScaledRecoveryAndTheObjectAppearsAtFrameThree(int job, int gun, int swing, int reload, int wall, int end, int spawnStep, int endStep)
    {
        using var rig = AttackRig.Create(job, gun, new[] { 400 });
        rig.Idle(2);
        GroundShotPlan plan = rig.S.Skills.ShotPlanProbe(rig.Hero);
        Assert.Equal((swing, reload), (plan.SwingPermille, plan.ReloadPermille));
        Assert.Equal(end, wall + AttackSkillData.S58RecoveryMs * 1000 / reload);       // 表内自洽:墙钟 + 恢复毫秒 × 1000 ÷ 收枪千分

        SkillTimeline t = rig.Cast(SkillKeys.A);

        Assert.Equal((double)end, t.EndMs);
        Assert.Equal(spawnStep, t.SpawnStep);
        Assert.Equal(endStep, t.EndStep);
        Assert.Equal(1, t.Spawned);
    }

    [Fact]
    public void WhenTheStateEndsBeforeTheAnimationDoesTheAnimationIsCutOffAtTheStateEnd()
    {
        // 男枪 0:结束 250 毫秒,动画整段 300 毫秒(r = 1)。第 23 步(计时器 240)仍在放、动画在最后一帧(220 起);第 24 步(250)离开。
        // 若错按"动画播完再加恢复"(AfterAnimation)算,会到 300 + 100 = 400。
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        rig.Idle(2);
        for (int i = 0; i < 24; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(4, rig.Hero.CurrentFrame);
        Assert.Equal(240.0, rig.Hero.MotionMs, 6);
        rig.Tick();
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
    }

    [Fact]
    public void WhenTheStateEndsAfterTheAnimationDoesTheLastFrameIsHeldUntilTheStateEnd()
    {
        // 男枪 3:r = 2,动画整段折成墙钟 150 毫秒;状态结束 325。第 15 步(计时器 160)起动画已播完,仍在技能状态并定在最后一帧,第 32 步(330)离开。
        using var rig = AttackRig.Create(2, 3, new[] { 400 });
        rig.Idle(2);
        for (int i = 0; i < 32; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
            if (i >= 15)
            {
                Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
                Assert.Equal(4, rig.Hero.CurrentFrame);
            }
        }
        rig.Tick();
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
    }

    // ------------------------------------------------------------------ 速度来源

    [Fact]
    public void WithoutAGunBothPermillesAreNeutral()
    {
        using var rig = AttackRig.Create(2, -1, new[] { 400 });
        rig.Idle(2);
        Assert.Null(rig.S.Skills.ShotPlanProbe(rig.Hero));
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal((250.0, 14, 24), (t.EndMs, t.SpawnStep, t.EndStep));       // 与男枪 0 一样:r = 1、收枪 1000 → 150 + 100
    }

    [Fact]
    public void AProbeThatAnswersNothingGivesTheSameNeutralTimelineAsNoGun()
    {
        using var rig = AttackRig.Create(2, 2, new[] { 400 });        // 男枪 2 本来是 800 / 800(结束 312)
        rig.S.Skills.ShotPlanProbe = _ => null;
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal((250.0, 14, 24), (t.EndMs, t.SpawnStep, t.EndStep));
    }

    [Fact]
    public void TheProbeAnswersNothingOnceTheSessionLostItsShotDataAndTheTimelineGoesNeutralWithoutThrowing()
    {
        using var rig = AttackRig.Create(2, 2, new[] { 400 });        // 男枪 2 本来是 800 / 800(结束 312)
        rig.Idle(2);
        Assert.NotNull(rig.S.Skills.ShotPlanProbe(rig.Hero));
        rig.S.UseHeroShots(null);                                     // 数据被撤掉,探针还挂着:回答"没有方案",不抛
        Assert.Null(rig.S.Skills.ShotPlanProbe(rig.Hero));
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal((250.0, 14, 24), (t.EndMs, t.SpawnStep, t.EndStep));
    }

    [Fact]
    public void TheProbeAnswersNothingOnceTheSessionIsGivenANonGunnerProfileAndTheTimelineGoesNeutral()
    {
        using var rig = AttackRig.Create(2, 2, new[] { 400 });
        rig.Idle(2);
        Assert.NotNull(rig.S.Skills.ShotPlanProbe(rig.Hero));
        rig.S.UseJobProfile(JobCombatProfile.For(0));                 // 档案换成非枪手(探针还挂着):不再有枪方案
        Assert.Null(rig.S.Skills.ShotPlanProbe(rig.Hero));
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal((250.0, 14, 24), (t.EndMs, t.SpawnStep, t.EndStep));
    }

    [Fact]
    public void TheAttackSpeedAlreadyInsideTheSwingPermilleIsNotCountedTwice()
    {
        // 快枪:攻速 S = 820、主角动画倍率 0.82、方案的挥击与收枪千分都是 820。系数 = (820 ÷ 1000) ÷ 0.82 = 1.0,有效倍率仍是 0.82:
        // 墙钟 ⌊15000 ÷ 82⌋ = 182,结束 182 + 100000 ÷ 820 = 182 + 121 = 303,出现 k = 18(190 × 0.82 = 155.8 ≥ 150,180 × 0.82 = 147.6),离开 ⌈30.3⌉ − 1 = 30。
        // 若系数直接取 0.82 再乘主角倍率(算两遍)会是 r = 0.6724:墙钟 223、结束 344、出现 22、离开 34。
        using var rig = AttackRig.Create(2, 0, new[] { 400 }, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(733), quickGun: true);
        rig.Idle(2);
        Assert.Equal(0.82, rig.Hero.AttackAnimationRate, 9);
        GroundShotPlan plan = rig.S.Skills.ShotPlanProbe(rig.Hero);
        Assert.Equal((820, 820), (plan.SwingPermille, plan.ReloadPermille));
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal((303.0, 18, 30), (t.EndMs, t.SpawnStep, t.EndStep));
    }

    // ------------------------------------------------------------------ 恢复毫秒的边界([static data] 第 0 项)

    public static readonly TheoryData<int, int, int, int, int> RecoveryCases = new TheoryData<int, int, int, int, int>
    {
        // 恢复毫秒, 结束毫秒, 对象出现步号(-1 = 没放出), 离开步号, 放出对象数
        { 1, 151, 14, 15, 1 },                       // 150 + 1:状态比第 3 帧晚 1 毫秒结束,对象照放;离开 ⌈15.1⌉ − 1 = 15
        { 9, 159, 14, 15, 1 },
        { 10, 160, 14, 15, 1 },                      // 结束恰在第 15 步的计时器 160 毫秒:该步离开
        { 11, 161, 14, 16, 1 },                      // 161 > 160:第 16 步才离开
        { 100, 250, 14, 24, 1 },
        { 1000, 1150, 14, 114, 1 },                  // 比动画总长晚得多:定在最后一帧等到 1150;离开 ⌈115⌉ − 1 = 114
        { 0, 150, -1, 14, 0 },                       // 恢复 0:状态在第 3 帧开头的同一步结束(计时器 150),这一步里对象还没来得及放就已不在技能状态——不放(【推】)
        { -5, 150, -1, 14, 0 },                      // 负数当 0
        { int.MinValue, 150, -1, 14, 0 },
    };

    [Theory]
    [MemberData(nameof(RecoveryCases))]
    public void TheRecoveryMillisecondsDecideWhenTheStateEndsAndWhetherTheObjectIsStillDropped(int recovery, int end, int spawnStep, int endStep, int spawned)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 }, spec: GunShotSpec.WithAttackSkillsRecovery(recovery));
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.A, steps: 130);
        Assert.Equal((double)end, t.EndMs);
        Assert.Equal(spawnStep, t.SpawnStep);
        Assert.Equal(endStep, t.EndStep);
        Assert.Equal(spawned, t.Spawned);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S58Mp, rig.Mp);        // 不管对象放没放,技能照样放出、耗蓝
        Assert.Equal(spawned, rig.S.Hits);                                           // 放出的那一个对象打到站在前方的怪物
    }

    [Fact]
    public void AHugeRecoveryDoesNotOverflowTheEndTime()
    {
        // 恢复毫秒取最大整数:150 + 2147483647 × 1000 ÷ 1000 = 2147483797,超过 32 位整数的上限,要用 64 位算;主角一直在放。
        using var rig = AttackRig.Create(2, 0, new[] { 400 }, spec: GunShotSpec.WithAttackSkillsRecovery(int.MaxValue));
        rig.Idle(2);
        rig.Tick(SkillKeys.A);
        Assert.Equal(2147483797.0, rig.Hero.SkillStateEndMs);
        rig.Idle(60);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
    }

    // ------------------------------------------------------------------ 起手:耗蓝、冷却、没学会

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingSpendsTheMpExactlyOnceAndStartsTheFullCooldown(int job)
    {
        using var rig = AttackRig.Create(job, 0);
        Assert.Equal(100, rig.Mp);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(AttackSkillData.S58Id, rig.Hero.SkillId);
        Assert.Equal(93, rig.Mp);                                           // 100 − 7
        Assert.Equal(3000.0, rig.Slot58.CooldownLeftMs);
        rig.Idle(40);                                                       // 技能早已结束:不再扣
        Assert.Equal(93, rig.Mp);
        Assert.Equal(2600.0, rig.Slot58.CooldownLeftMs);                    // 每步 10 毫秒倒数
    }

    [Fact]
    public void TheCooldownEndsExactlyThreeThousandMillisecondsAfterTheCast()
    {
        using var rig = AttackRig.Create(2, 0);
        rig.Tick(SkillKeys.A);                                              // 第 0 步:冷却 3000
        rig.Idle(298);                                                      // 第 1 到 298 步
        rig.Tick(SkillKeys.A);                                              // 第 299 步开头冷却还剩 10:放不出
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(93, rig.Mp);
        Assert.Equal(1, rig.S.HeroObjectsSpawned);
        rig.Tick(SkillKeys.A);                                              // 第 300 步开头冷却倒到 0:放得出
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(86, rig.Mp);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(8, true)]
    [InlineData(7, true)]            // 恰好够:放得出,放完 0
    [InlineData(6, false)]           // 差 1 点:放不出
    [InlineData(0, false)]
    public void TheMpGateIsExactlyTheCostAndATooLowMpLeavesTheCooldownAndTheHeroAlone(int mp, bool casts)
    {
        using var rig = AttackRig.Create(2, 0);
        Assert.True(rig.S.Vitals.TrySpendMp(100 - mp));
        rig.Tick(SkillKeys.A);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - 7 : mp, rig.Mp);
        Assert.Equal(casts ? 3000.0 : 0.0, rig.Slot58.CooldownLeftMs);
        Assert.Equal(casts ? HeroMotion.Skill : HeroMotion.Rest, rig.Hero.Motion);
    }

    [Fact]
    public void AnUnlearnedSkillIsNotBoundToTheKey()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 }, learn: false);
        Assert.Null(rig.Slot58);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(100, rig.Mp);
    }

    [Fact]
    public void HoldingTheKeyForSeveralStepsCastsOnceAndDropsOneObject()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        for (int i = 0; i < 6; i++)
        {
            rig.Tick(SkillKeys.A);
        }
        rig.Idle(60);
        Assert.Equal(1, rig.S.HeroObjectsSpawned);
        Assert.Equal(93, rig.Mp);
    }

    [Fact]
    public void ACastInTheSameStepAsAnAttackPressVoidsTheAttack()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        rig.Tick(SkillKeys.A, press: true);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Idle(30);
        Assert.Equal(0, rig.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 对象:数量、位置、朝向、高度

    [Theory]
    [InlineData(2, false, 365.0, 115.0, 14)]       // 男朝右:300 + 65,离地 115;男枪 0 在第 14 步出现
    [InlineData(5, false, 365.0, 94.0, 11)]        // 女朝右:离地 94;女枪 0 的挥击千分 1250,第 11 步出现
    [InlineData(2, true, 235.0, 115.0, 14)]        // 男朝左:300 − 65
    [InlineData(5, true, 235.0, 94.0, 11)]
    public void TheObjectIsDroppedSixtyFivePixelsAheadAtTheGenderHeightAndFacesTheHeroFacing(int job, bool facingLeft, double x, double z, int spawnStep)
    {
        using var rig = AttackRig.Create(job, 0);
        if (facingLeft)
        {
            rig.Tick(dirX: -1);
            rig.Idle(5);
        }
        Assert.Equal(facingLeft, rig.Hero.FacingLeft);
        Assert.Equal(300.0, rig.Hero.X);
        double heroY = rig.Hero.Y;
        for (int i = 0; i <= spawnStep; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
            if (i < spawnStep)
            {
                Assert.Empty(rig.S.HeroObjects);                      // 第 3 帧之前没有对象
            }
        }
        HeroObject o = Assert.Single(rig.S.HeroObjects);
        Assert.Equal(x, o.X);
        Assert.Equal(heroY, o.Y);                                      // 纵深偏移 0
        Assert.Equal(z, o.Z);
        Assert.Equal(facingLeft, o.FacingLeft);
        Assert.Equal(AttackSkillData.S58Id, o.SkillId);
        Assert.Equal(300.0, rig.Hero.X);                               // 主角不滑行
        Assert.Equal(heroY, rig.Hero.Y);
    }

    [Fact]
    public void TheObjectOutlivesTheSkillStateAndPlaysItsOwnThreeFrames()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        HeroObject seen = null;
        int removedAt = -1;
        for (int i = 0; i < 70; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
            if (seen == null && rig.S.HeroObjects.Count > 0)
            {
                seen = rig.S.HeroObjects[0];
                Assert.Equal(14, i);
            }
            if (seen != null && rig.S.HeroObjects.Count > 0)
            {
                int age = (i - 14) * 10;                               // 出现那一步算第 0 毫秒
                Assert.Equal((double)age, seen.AgeMs);
                Assert.Equal(Math.Min(2, age / 100), seen.CurrentFrame);          // 每帧 100 毫秒
            }
            if (seen != null && removedAt < 0 && rig.S.HeroObjects.Count == 0)
            {
                removedAt = i;
            }
            if (i == 24)
            {
                Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);                // 主角已离开技能状态……
                Assert.Single(rig.S.HeroObjects);                                  // ……对象还在
            }
        }
        Assert.Equal(44, removedAt);                                   // 三帧共 300 毫秒:出现后第 30 步起不在
        Assert.True(seen.Finished);
    }

    [Fact]
    public void TheBodyOfTheHeroHitsNothingAndTheFirstHitComesTheStepAfterTheObjectAppears()
    {
        // 怪物 340 站在主角身前普攻够得着的地方,也在对象框里:对象出现之前(含出现那一步)没有任何命中;出现的下一步第一次命中。
        using var rig = AttackRig.Create(2, 0, new[] { 340 });
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.A);
        Assert.Equal(14, t.SpawnStep);
        Assert.Equal(15, t.FirstHitStep);
    }

    // ------------------------------------------------------------------ 命中:谁挨、挨几次

    [Fact]
    public void EveryMonsterInsideTheObjectBoxIsHitExactlyOnceAndNoOneElse()
    {
        // 对象在 x = 365,攻击框从 −40 起宽 140:[325, 465],怪物受击框两侧各约 20。340 / 400 / 440 在内;200、280 在主角背后或框外,560、700 在前方更远处。
        using var rig = AttackRig.Create(2, 0, new[] { 200, 280, 340, 400, 440, 560, 700 });
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.A, steps: 80);
        Assert.Equal(new[] { 340, 400, 440 }, rig.HitMonsterXs());
        Assert.Equal(3, t.Hits);
        Assert.Equal(3, t.ObjectHits);
    }

    [Fact]
    public void FacingLeftTheMonstersBehindTheHeroAreTheOnesHitAndTheOnesInFrontOfItAreNot()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 20, 100, 150, 200, 235, 340, 400, 560 });
        rig.Tick(dirX: -1);
        rig.Idle(5);
        rig.Cast(SkillKeys.A, steps: 80);
        Assert.Equal(new[] { 150, 200, 235 }, rig.HitMonsterXs());        // 对象在 235,框镜像成 [135, 275]
    }

    [Fact]
    public void AMonsterThatStaysInsideTheBoxForThreeFramesIsStillHitOnlyOnce()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        rig.Idle(2);
        SkillTimeline t = rig.Cast(SkillKeys.A, steps: 80);         // 对象存在 300 毫秒、三帧都有攻击框
        Assert.Equal(1, t.Hits);
        Assert.Equal(1, t.ObjectHits);
        Assert.True(rig.DamageTaken() > 0);
    }

    [Fact]
    public void TheObjectDoesNotLoseItsHitListWhenTheSkillStateEnds()
    {
        // 状态在第 24 步结束,对象到第 44 步才没;这段时间里怪物仍在框里,命中数不涨。
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        rig.Idle(2);
        for (int i = 0; i < 40; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
            if (i >= 15)
            {
                Assert.Equal(1, rig.S.Hits);
            }
        }
    }

    // ------------------------------------------------------------------ 伤害取数

    [Theory]
    [InlineData(1, 120)]
    [InlineData(2, 140)]
    [InlineData(3, 160)]
    public void TheObjectTakesItsDamagePercentFromColumnZeroOfTheCurrentLevelAndHasNoFixedPart(int level, int percent)
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 }, level58: level);
        HeroStrikeInfo strike = rig.Slot58.ObjectStrikes[0];
        Assert.Equal(percent, strike.SkillRatePercent);
        Assert.Equal(0, strike.SkillFixed);                             // 没有固定值列
        Assert.Equal(AttackSkillData.ObjectBonus, strike.DamageBonus);  // 攻击信息取对象 .obj 自己的
        Assert.Equal(AttackSkillData.ObjectPushAside, strike.PushAside);
        rig.Idle(2);
        rig.Cast(SkillKeys.A, steps: 20);
        HeroObject o = Assert.Single(rig.S.HeroObjects);
        Assert.Equal(percent, o.Strike.SkillRatePercent);
        Assert.Equal(0, o.Strike.SkillFixed);
    }

    [Fact]
    public void ADeeperLevelDealsMoreDamageThroughTheSameRandomDraws()
    {
        var damage = new int[3];
        for (int level = 1; level <= 3; level++)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 400 }, level58: level);
            rig.Cast(SkillKeys.A, steps: 30);
            damage[level - 1] = rig.DamageTaken();
        }
        Assert.True(damage[0] > 0);
        Assert.True(damage[1] > damage[0]);
        Assert.True(damage[2] > damage[1]);
    }

    [Fact]
    public void TheBodyStrikeCarriesNoSkillDamageBecauseTheHeroBodyDealsNone()
    {
        using var rig = AttackRig.Create(2, 0);
        HeroStrikeInfo? body = rig.Slot58.StrikeAt(0);
        Assert.False(body.HasValue && body.Value.IsSkillDamage);
        Assert.Equal(0, body?.SkillRatePercent ?? 0);
        Assert.Equal(0, body?.SkillFixed ?? 0);
    }

    // ------------------------------------------------------------------ 只落表的数据位不影响任何行为

    [Theory]
    [InlineData(0, 3)]       // 次数上限 0:不大于 1,与"每个目标只打一次"等价,不算占位
    [InlineData(1, 3)]
    [InlineData(7, 4)]       // 次数上限 7:算占位(项目没做多次命中)
    public void ChangingTheUnwiredColumnsChangesNothingThatHappensStepByStep(int factor, int placeholders)
    {
        string Run(GunShotSpec spec, out HeroSkillSlot slot, out SkillDef def)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 340, 400 }, spec: spec);
            slot = rig.Slot58;
            def = slot.Def;
            var log = new List<string>();
            for (int i = 0; i < 70; i++)
            {
                rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
                log.Add(rig.Signature());
            }
            return string.Join("\n", log);
        }

        string baseline = Run(GunShotSpec.WithAttackSkills, out _, out _);
        string changed = Run(GunShotSpec.WithAttackSkillsUnwired(factor), out HeroSkillSlot s, out SkillDef d);
        Assert.Equal(baseline, changed);
        Assert.Equal(placeholders, GunnerAttackRules.PlaceholderCount(s.Recipe, d));
    }

    // ------------------------------------------------------------------ 与其他路径的关系

    [Fact]
    public void NoGroundChainRunsWhileTheSkillStateLastsAndTheKeyHeldChainRestartsAfterwards()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 400 });
        rig.Tick(SkillKeys.A, held: true);
        for (int i = 1; i < 24; i++)
        {
            rig.Tick(held: true);
            Assert.False(rig.Hero.GroundShotActive);                    // 技能状态里没有开枪链
        }
        Assert.Equal(0, rig.S.HeroShotsFired);
        rig.Tick(held: true);                                           // 第 24 步:离开技能状态
        rig.Tick(held: true);
        Assert.True(rig.Hero.GroundShotActive);                         // 攻击键还按着:新一轮从挥击 1 起
        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
    }

    [Fact]
    public void TheSkillBarSlotCarriesTheRegisteredRecipeAndTheUnconditionalCancelClass()
    {
        using var rig = AttackRig.Create(2, 0);
        Assert.Same(SkillRecipes.Default.Find(JobCombatProfile.GunnerJob, AttackSkillData.S58Id), rig.Slot58.Recipe);
        Assert.Equal(GunnerShotCancelClass.Unconditional, rig.Slot58.ShotCancel);
        Assert.Equal(SkillKeys.A, rig.Slot58.Key);
        Assert.Equal(7, rig.Slot58.ConsumeMp);
        Assert.Equal(3000, rig.Slot58.CooldownMs);
    }
}
