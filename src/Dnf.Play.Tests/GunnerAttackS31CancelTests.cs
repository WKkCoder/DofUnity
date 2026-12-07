using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的使能与取消语义(沿用 M5a 的取消接口,<b>不另造</b>;<c>CanBeginSkillFor</c>、<c>ShotCancelGate</c>、<c>GunnerShotCancel.Allows</c> 的代码与既有测试一字未改):
/// S31 登记为 <see cref="GunnerShotCancelClass.Unconditional"/>,所以和 S58、S33、S30 一样——
/// <list type="number">
/// <item>站立与奔跑里放得出;按着攻击键的开枪链里每一步都放得出(链作废、耗蓝一次、进冷却,已飞出的子弹继续飞、照样命中);</item>
/// <item>S30 或 S31 进行中(含 S31 的保持阶段)再按 S30 或 S31 的键:<c>Busy</c>,不耗蓝、不进冷却、什么都不变;S31 的保持阶段按任何技能键同样 <c>Busy</c>;</item>
/// <item>不是"无条件取消"的类别在链里仍 <c>Busy</c>、链一点没被动(把 S31 改标成别的类别造出来);腾空、受伤、倒地、已在放别的技能时不因取消接口放宽;
/// 冷却中、蓝不够、没学、借的表(S30)缺失时链不被打断。</item>
/// </list>
/// 世界与链的节拍手算底稿同 <see cref="GunnerShotCancelSessionTests"/>(挥击 1 第 0 到 18 步;连发 19 到 48;挥击 2 49 到 98;终结弹 99 到 118;换弹 119 到 140;怪物站 560 时连发三发在第 62、72、82 步命中,终结弹第 135 步命中),
/// S31 没打到人时 200 毫秒(第 19 步)离开技能,打到了在保持阶段多停 200 毫秒(见 <see cref="GunnerAttackHoldPhaseTests"/>)。数值全是合成的。
/// </summary>
public class GunnerAttackS31CancelTests
{
    private static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>
    /// 起一轮链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/> 那一步为止,再多走 <paramref name="extra"/> 步;返回时链仍在这一步里,下一步就是放技能的那一步。
    /// S58、S33 总是学了;S30、S31 按参数。
    /// </summary>
    private static AttackRig InChain(int job, GroundShotStep step, int extra = 0, int[] monsterXs = null, bool learnS30 = true, bool learnS31 = true, bool learnBuff = false, RoomMap map = null)
    {
        AttackRig rig = AttackRig.Create(job, 0, monsterXs, learnBuff: learnBuff, learnS30: learnS30, learnS31: learnS31, map: map);
        try
        {
            rig.Tick(press: true, held: true);
            int guard = 0;
            while (rig.Hero.GroundShotStep != step)
            {
                Assert.True(++guard < 400, "链没有走到 " + step);
                rig.Tick(held: true);
            }
            for (int i = 0; i < extra; i++)
            {
                rig.Tick(held: true);
            }
            Assert.Equal(step, rig.Hero.GroundShotStep);
            return rig;
        }
        catch
        {
            rig.Dispose();
            throw;
        }
    }

    /// <summary>链与子弹的观测签名(两个世界逐步比对"链一点没被动"用)。</summary>
    private static string Obs(AttackRig r)
    {
        TownHero h = r.Hero;
        return string.Join("|", h.Motion, h.GroundShotStep, h.GroundShotCount, h.GroundShotReleases, h.GroundShotBuffered, h.CurrentFrame,
            r.S.HeroShotsFired, r.S.HeroShots.Count, r.S.HeroShotHits, r.S.Hits, r.Mp);
    }

    /// <summary>主角动作、技能槽冷却与耗蓝的观测签名(技能互相占用的测试用)。</summary>
    private static string SkillObs(AttackRig r)
    {
        return string.Join("|", r.Signature(), r.Hero.SkillId, r.S.SkillCasts, r.Mp, r.Slot30.CooldownLeftMs, r.Slot31.CooldownLeftMs, r.Slot58.CooldownLeftMs, r.Slot33.CooldownLeftMs);
    }

    public static IEnumerable<object[]> ChainCases()
    {
        foreach (int job in GunnerJobs)
        {
            foreach (GroundShotStep step in ChainSteps)
            {
                foreach (int extra in new[] { 0, 3 })
                {
                    yield return new object[] { job, step, extra };
                }
            }
        }
    }

    public static IEnumerable<object[]> NonMemberCases()
    {
        var classes = new[]
        {
            GunnerShotCancelClass.None, GunnerShotCancelClass.ConditionalOnObject, GunnerShotCancelClass.ClassChange,
            GunnerShotCancelClass.AuxiliaryCommand, GunnerShotCancelClass.Dedicated,
        };
        foreach (int job in GunnerJobs)
        {
            foreach (GunnerShotCancelClass cls in classes)
            {
                foreach (GroundShotStep step in ChainSteps)
                {
                    yield return new object[] { job, cls, step };
                }
            }
        }
    }

    // ------------------------------------------------------------------ 开枪链的每一步里都能放

    [Theory]
    [MemberData(nameof(ChainCases))]
    public void S31StartsFromEveryStepOfTheChainAndTheChainIsVoid(int job, GroundShotStep step, int extra)
    {
        using AttackRig rig = InChain(job, step, extra);
        int fired = rig.S.HeroShotsFired;
        long releases = rig.Hero.GroundShotReleases;

        rig.Tick(cast: SkillKeys.G, held: true);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal((HeroMotion.Skill, rig.Slot31.SkillId), (rig.Hero.Motion, rig.Hero.SkillId));
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S31Mp, rig.Mp);           // 耗蓝恰好一次(S31 自己的 13,不是借来的 S30 的 9)
        Assert.Equal(AttackSkillData.S31CoolMs, rig.Slot31.CooldownLeftMs);             // 冷却从满值起(S31 自己的 6000)
        Assert.Equal(0.0, rig.Slot30.CooldownLeftMs);                                   // 被借表的 S30 不受影响
        int safety = 0;
        while (rig.Hero.Motion == HeroMotion.Skill)                                     // 技能放着的整段里:链不动(没有新放行、没有新子弹),蓝不再扣
        {
            Assert.True(++safety < 200, "技能没有结束");
            Assert.Equal(releases, rig.Hero.GroundShotReleases);
            Assert.Equal(fired, rig.S.HeroShotsFired);
            Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S31Mp, rig.Mp);
            rig.Tick(held: true);
        }
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S31Mp, rig.Mp);
    }

    [Theory]
    [InlineData(GroundShotStep.Swing2, 3, 0, 3)]     // 第 49 步进挥击 2:连发三发都在飞、还没命中;取消后三发都命中(怪物在 560,S31 的框够不着)
    [InlineData(GroundShotStep.Reload, 4, 3, 4)]     // 第 119 步进换弹:终结弹在飞,前三发早已命中;取消后第四发也命中
    public void BulletsAlreadyInFlightKeepFlyingAndStillHitAfterAnS31Cancel(GroundShotStep step, int fired, int hitsAtCancel, int hitsAtEnd)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, step, 0, new[] { 560 });
        Assert.Equal(fired, rig.S.HeroShotsFired);
        Assert.Equal(hitsAtCancel, rig.S.HeroShotHits);
        Assert.NotEmpty(rig.S.HeroShots);

        rig.Tick(cast: SkillKeys.G, held: false);                              // 取消的这一步起松开攻击键,以后不再开新一轮链
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.NotEmpty(rig.S.HeroShots);
        rig.Idle(120);

        Assert.Equal(fired, rig.S.HeroShotsFired);                             // 取消以后没有新子弹
        Assert.Equal(hitsAtEnd, rig.S.HeroShotHits);
        Assert.Empty(rig.S.HeroShots);
        Assert.Equal(hitsAtEnd, rig.S.Hits);                                   // 技能自己没碰到 560 的怪物:总命中全是子弹的
    }

    [Fact]
    public void TheBulletsFiredBeforeAnS31CancelHitOnExactlyTheSameStepsAsInAnUncancelledChain()
    {
        // 对照:同样放到第 49 步、同样松开键,一边取消一边不取消。取消之前放出的三发,两边命中的步号一模一样(取消对已经在飞的子弹零影响);不取消的链还会放出终结弹
        using AttackRig cancelled = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 0, new[] { 560 });
        using AttackRig plain = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 0, new[] { 560 });
        var cancelledHits = new List<int>();
        var plainHits = new List<int>();
        cancelled.Tick(cast: SkillKeys.G, held: false);
        plain.Tick(held: false);
        for (int i = 0; i < 100; i++)
        {
            int c = cancelled.S.HeroShotHits;
            int p = plain.S.HeroShotHits;
            cancelled.Tick(held: false);
            plain.Tick(held: false);
            if (cancelled.S.HeroShotHits > c)
            {
                cancelledHits.Add(cancelled.Steps - 1);
            }
            if (plain.S.HeroShotHits > p)
            {
                plainHits.Add(plain.Steps - 1);
            }
        }
        Assert.Equal(new[] { 62, 72, 82 }, cancelledHits);
        Assert.Equal(new[] { 62, 72, 82, 135 }, plainHits);
        Assert.Equal((3, 4), (cancelled.S.HeroShotsFired, plain.S.HeroShotsFired));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterTheS31CastTheAttackKeyStartsTheChainOverFromStepOneButOnlyWhileItIsHeld(bool keyHeld)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        rig.Tick(cast: SkillKeys.G, held: keyHeld);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        int safety = 0;
        while (rig.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++safety < 200);
            rig.Tick(held: keyHeld);
        }
        Assert.Equal((HeroMotion.Rest, GroundShotStep.None), (rig.Hero.Motion, rig.Hero.GroundShotStep));
        rig.Tick(held: keyHeld);
        if (keyHeld)
        {
            Assert.Equal((GroundShotStep.Swing1, 1, HeroMotion.Attack), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.Motion));        // 键按着:下一步从挥击 1 起新一轮
        }
        else
        {
            rig.Idle(30);
            Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Hero.GroundShotStep, rig.Hero.Motion));
        }
    }

    [Fact]
    public void AfterAnS31HoldEndsTheHeldAttackKeyAlsoStartsTheChainOver()
    {
        // 打中怪:S31 停在末帧 200 毫秒再被会话放下(不是动画自己播完),放下之后的下一步键还按着就起新一轮链
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, new[] { 350 }, learnS30: true, learnS31: true);
        rig.Idle(2);
        rig.Tick(cast: SkillKeys.G, held: true);
        rig.RunUntil(() => rig.S.AuxHoldState == AuxHoldPhase.Holding);
        rig.RunUntil(() => rig.Hero.Motion != HeroMotion.Skill);
        Assert.Equal((HeroMotion.Rest, AuxHoldPhase.None), (rig.Hero.Motion, rig.S.AuxHoldState));

        rig.Tick(held: true);
        Assert.Equal((GroundShotStep.Swing1, HeroMotion.Attack), (rig.Hero.GroundShotStep, rig.Hero.Motion));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void AnS31CancelFromTheChainNeverMovesOrTurnsTheHeroWhateverDirectionKeyIsHeld(int dirX)
    {
        // 可走的房间里(S30 顺着按会前冲):S31 从来不位移,链里方向键无效(朝向锁定)
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3, map: GunnerLookWorld.WalkableMap());
        double x = rig.Hero.X;
        Assert.False(rig.Hero.FacingLeft);

        rig.Tick(cast: SkillKeys.G, held: true, dirX: dirX);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        rig.Idle(30, held: true);

        Assert.Equal((x, false), (rig.Hero.X, rig.Hero.FacingLeft));
    }

    // ------------------------------------------------------------------ 站立与奔跑

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void S31CastsFromStandingExactlyLikeS30(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, learnS30: true, learnS31: true);
        rig.Idle(2);
        Assert.True(rig.Hero.CanBeginSkill);
        rig.Tick(cast: SkillKeys.G);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal((HeroMotion.Skill, AttackSkillData.HeroMp - AttackSkillData.S31Mp), (rig.Hero.Motion, rig.Mp));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void S31CastsFromAWalkAndFromARunWithoutAnyForwardLunge(int job, bool dash)
    {
        using AttackRig rig = AttackRig.Create(job, 0, learnS30: true, learnS31: true, map: GunnerLookWorld.WalkableMap());
        rig.Idle(2);
        if (dash)
        {
            rig.Tick(dirX: 1);                                                 // 双击方向键进入奔跑:按、松、再按
            rig.Tick();
            rig.Tick(dirX: 1);
        }
        for (int i = 0; i < 10; i++)
        {
            rig.Tick(dirX: 1);
        }
        Assert.Equal(dash ? HeroMotion.Dash : HeroMotion.Move, rig.Hero.Motion);        // 前提:确实在走 / 在跑
        Assert.True(rig.Hero.CanBeginSkill);
        double x = rig.Hero.X;

        rig.Tick(cast: SkillKeys.G, dirX: 1);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal((HeroMotion.Skill, rig.Slot31.SkillId), (rig.Hero.Motion, rig.Hero.SkillId));
        double xAtCast = rig.Hero.X;
        rig.Idle(30, held: false);
        Assert.Equal(xAtCast, rig.Hero.X, 6);                                  // 出招之后不再位移(S31 没有前冲规格);出招那一步前的惯性不算
        Assert.True(xAtCast - x < 5.0);                                        // 出招那一步本身最多走一个小步(10 毫秒的走路位移)
    }

    // ------------------------------------------------------------------ S30 / S31 进行中:互相 Busy

    public static IEnumerable<object[]> BusyPairs()
    {
        foreach (int job in GunnerJobs)
        {
            foreach (SkillKeys first in new[] { SkillKeys.F, SkillKeys.G })
            {
                foreach (SkillKeys second in new[] { SkillKeys.F, SkillKeys.G })
                {
                    yield return new object[] { job, first, second };
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(BusyPairs))]
    public void WhileS30OrS31IsRunningPressingS30OrS31IsBusyAndNothingChanges(int job, SkillKeys first, SkillKeys second)
    {
        using AttackRig rig = AttackRig.Create(job, 0, learnS30: true, learnS31: true);
        using AttackRig control = AttackRig.Create(job, 0, learnS30: true, learnS31: true);
        foreach (AttackRig r in new[] { rig, control })
        {
            r.Idle(2);
            r.Tick(cast: first);
            Assert.Equal(SkillCastResult.Cast, r.S.Skills.LastCastResult);
            r.Idle(3);
            Assert.Equal(HeroMotion.Skill, r.Hero.Motion);
        }
        int casts = rig.S.SkillCasts;

        rig.Tick(cast: second);
        control.Tick();

        // 状态 0x14 里没有这两个技能的使能点:同一个键、另一个键都放不出,且什么都不动。
        // 结果码:另一个键是 Busy(检查顺序最后才问"此刻能不能开始");同一个键的槽在放出时已经进了冷却,冷却先于忙碌被问到,所以是 Cooldown
        Assert.Equal(first == second ? SkillCastResult.Cooldown : SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(casts, rig.S.SkillCasts);
        Assert.Equal(SkillObs(control), SkillObs(rig));                        // 不耗蓝、不进冷却(第二个的冷却仍是 0)、第一个的冷却照常走
        for (int i = 0; i < 40; i++)
        {
            rig.Tick();
            control.Tick();
            Assert.Equal(SkillObs(control), SkillObs(rig));                    // 之后整段与"从没按过第二次"的对照世界逐步一致
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AfterS30EndsS31IsCastableAndTheCooldownsAreIndependent(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, learnS30: true, learnS31: true);
        rig.Idle(2);
        rig.Tick(cast: SkillKeys.F);
        rig.RunUntil(() => rig.Hero.Motion != HeroMotion.Skill);
        Assert.Equal(0.0, rig.Slot31.CooldownLeftMs);                          // S30 的冷却不借给 S31

        rig.Tick(cast: SkillKeys.G);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S30Mp - AttackSkillData.S31Mp, rig.Mp);
        Assert.True(rig.Slot30.CooldownLeftMs > 0.0);                          // 两条冷却各走各的
        Assert.Equal(AttackSkillData.S31CoolMs, rig.Slot31.CooldownLeftMs);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void DuringTheS31HoldEverySkillKeyIsBusyAndTheHoldRunsOnUntouched(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, new[] { 350 }, learnS30: true, learnS31: true, learnBuff: true);
        using AttackRig control = AttackRig.Create(job, 0, new[] { 350 }, learnS30: true, learnS31: true, learnBuff: true);
        foreach (AttackRig r in new[] { rig, control })
        {
            r.Idle(2);
            r.Tick(cast: SkillKeys.G);
            r.RunUntil(() => r.S.AuxHoldState == AuxHoldPhase.Holding);
            r.Idle(2);
        }
        Assert.Equal(AuxHoldPhase.Holding, rig.S.AuxHoldState);
        Assert.Equal(SkillObs(control), SkillObs(rig));
        int casts = rig.S.SkillCasts;

        foreach (SkillKeys key in new[] { SkillKeys.A, SkillKeys.S, SkillKeys.F, SkillKeys.G, SkillKeys.D })        // 四个技能键与增益键:一个都放不出
        {
            rig.Tick(cast: key);
            control.Tick();
            Assert.Equal(key == SkillKeys.G ? SkillCastResult.Cooldown : SkillCastResult.Busy, rig.S.Skills.LastCastResult);       // G 是正在放的 S31 自己:冷却先于忙碌;别的键 Busy
            Assert.Equal(casts, rig.S.SkillCasts);
            Assert.Equal(SkillObs(control), SkillObs(rig));
        }
        for (int i = 0; i < 60; i++)                                           // 保持照常走完、之后主角站定,与对照世界逐步一致
        {
            rig.Tick();
            control.Tick();
            Assert.Equal(SkillObs(control), SkillObs(rig));
        }
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
    }

    [Fact]
    public void AnS31CastWhileAnotherSkillIsRunningStaysBusy()
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true, learnS31: true);
        using AttackRig control = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true, learnS31: true);
        foreach (AttackRig r in new[] { rig, control })
        {
            r.Idle(2);
            r.Tick(cast: SkillKeys.A);
            r.Idle(4);
            Assert.Equal(HeroMotion.Skill, r.Hero.Motion);
        }

        rig.Tick(cast: SkillKeys.G);
        control.Tick();

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(0.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(SkillObs(control), SkillObs(rig));
    }

    // ------------------------------------------------------------------ 不是"无条件取消"的:一律放不出,链一点没被动

    [Theory]
    [MemberData(nameof(NonMemberCases))]
    public void AnS31LabelledWithAnotherCancelClassStaysBusyAndTheChainCarriesOnUntouched(int job, GunnerShotCancelClass cancelClass, GroundShotStep step)
    {
        using AttackRig rig = InChain(job, step, 3);
        using AttackRig control = InChain(job, step, 3);
        rig.Slot31.ShotCancel = cancelClass;                                   // 把 S31 改标成别的类别(造出"登记了但不放行"的技能)

        rig.Tick(cast: SkillKeys.G, held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);                          // 没耗蓝
        Assert.Equal(0.0, rig.Slot31.CooldownLeftMs);                          // 没进冷却
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        for (int i = 0; i < 60; i++)                                           // 链(含它后面的子弹)与没按过技能键的对照世界逐步一致
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Fact]
    public void TheGateAnswersForS31OnTheClassOfItsSlot()
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true, learnS31: true);
        Assert.Equal(GunnerShotCancelClass.Unconditional, rig.Slot31.ShotCancel);
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot31.SkillId));              // 登记的类别是"无条件取消":闸门放行
        rig.Slot31.ShotCancel = GunnerShotCancelClass.None;
        Assert.False(rig.Hero.ShotCancelGate(rig.Slot31.SkillId));             // 改标之后不放行(闸门每次现问技能槽的类别)
        rig.Slot31.ShotCancel = GunnerShotCancelClass.Unconditional;
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot31.SkillId));
    }

    [Fact]
    public void AnUnlearnedS31KeyDoesNothingInTheChain()
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learnS31: false);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learnS31: false);
        rig.Tick(cast: SkillKeys.G, held: true);
        control.Tick(held: true);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Fact]
    public void AnS31WhoseBorrowedS30IsMissingLeavesTheChainAlone()
    {
        // S31 学了、被它借表的 S30 没学:S31 放不出(NotBound,位置在"冷却"之前),链一点没被动、蓝与冷却不动
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learnS30: false);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learnS30: false);
        Assert.NotNull(rig.Slot31);
        rig.Tick(cast: SkillKeys.G, held: true);
        control.Tick(held: true);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.Equal((AttackSkillData.HeroMp, 0.0), (rig.Mp, rig.Slot31.CooldownLeftMs));
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    // ------------------------------------------------------------------ 冷却中或蓝不够:不取消

    [Fact]
    public void AnS31HeldBackByItsCooldownLeavesTheChainAlone()
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        rig.Slot31.CooldownLeftMs = 2000.0;

        rig.Tick(cast: SkillKeys.G, held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(1990.0, rig.Slot31.CooldownLeftMs);                       // 只被这一步的计时器减了 10,没有重置成满值
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        for (int i = 0; i < 50; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData(12)]       // S31 耗蓝 13:剩 12 放不出
    [InlineData(8)]        // 剩 8:连 S30 的 9 也不够
    [InlineData(0)]
    public void AnS31WithTooLittleMpLeavesTheChainAlone(int mpLeft)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        Assert.True(control.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));

        rig.Tick(cast: SkillKeys.G, held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal((mpLeft, 0.0), (rig.Mp, rig.Slot31.CooldownLeftMs));
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Fact]
    public void AnS31WithExactlyEnoughMpStillCancelsTheChainButTheBorrowedS30CostIsNotTheGate()
    {
        using AttackRig exact = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(exact.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - AttackSkillData.S31Mp));       // 蓝恰好 13:放得出,剩 0
        exact.Tick(cast: SkillKeys.G, held: true);
        Assert.Equal(SkillCastResult.Cast, exact.S.Skills.LastCastResult);
        Assert.Equal((HeroMotion.Skill, 0), (exact.Hero.Motion, exact.Mp));

        // 蓝 12:够 S30 的 9 但不够 S31 的 13(耗蓝是 S31 自己的,不借 S30 的数)——S30 此刻放得出,S31 放不出
        using AttackRig twelve = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(twelve.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - 12));
        twelve.Tick(cast: SkillKeys.G, held: true);
        Assert.Equal(SkillCastResult.NoMp, twelve.S.Skills.LastCastResult);
        twelve.Tick(cast: SkillKeys.F, held: true);
        Assert.Equal(SkillCastResult.Cast, twelve.S.Skills.LastCastResult);
        Assert.Equal(12 - AttackSkillData.S30Mp, twelve.Mp);
    }

    // ------------------------------------------------------------------ 腾空、受伤、倒地:不因取消接口放宽

    [Theory]
    [InlineData("airborne")]
    [InlineData("hurt")]
    [InlineData("down")]
    public void AirborneHurtOrDownKeepsS31BusyAndRecoveringLetsItCast(string state)
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true, learnS31: true);
        rig.Idle(2);
        switch (state)
        {
            case "airborne":
                rig.Tick(jump: true);
                rig.RunUntil(() => rig.Hero.IsAirborne);
                break;
            case "hurt":
                Assert.True(rig.Hero.BeginHurt(300, 0, 0, true));
                rig.Tick();
                break;
            default:
                Assert.True(rig.Hero.BeginDown());
                rig.Tick();
                break;
        }
        Assert.False(rig.Hero.CanBeginSkill);                                  // 前提:这个状态里主角本来就不能放技能

        rig.Tick(cast: SkillKeys.G);

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);       // 取消接口只放宽"开枪链里"这一个入口,这些状态不放宽
        Assert.Equal((AttackSkillData.HeroMp, 0.0), (rig.Mp, rig.Slot31.CooldownLeftMs));
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);

        if (state == "down")
        {
            rig.Hero.EndDown();                                                // 倒地的运动由外面的倒地状态机推进,这里直接起身
        }
        rig.RunUntil(() => rig.Hero.CanBeginSkill, 400);                        // 对照:恢复到能放技能的状态之后放得出
        rig.Tick(cast: SkillKeys.G);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S31Mp, rig.Mp);
    }
}
