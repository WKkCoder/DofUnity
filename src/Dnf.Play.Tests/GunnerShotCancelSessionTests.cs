using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 射击链"无条件取消"(神枪手线 M5a)在战斗会话里的整条路:联网枪手(职业 2、5)按着攻击键打出地面 5 步链,链里按 S58 的键 A、S33 的键 S 或 S30 的键 F,
/// 登记为"无条件取消"的这三个技能直接放出来(链作废、耗蓝一次、进冷却,在飞的子弹照飞),别的类别、冷却中、蓝不够、没学的一律不动链。
/// 用的是生产装配(<see cref="AttackRig"/>):闸门与方案探针是会话在装子弹数据时挂上的,技能槽的取消类别取自默认登记表,所以测的是真登记。
/// <para>
/// 链的节拍手算底稿(合成枪 0、攻速千分 1000,第 0 步按下并一直按着攻击键;与 <c>GroundShotSessionTests</c> 同一张表,这里再测量一遍):
/// 挥击 1 是第 0 到 18 步;连发第 19 到 48 步(三发放行在第 23、33、43 步);挥击 2 第 49 到 98 步;终结弹第 99 到 118 步(放行在第 103 步);换弹第 119 到 140 步;
/// 第 141 步回站立,键还按着,第 142 步从挥击 1 起新一轮。怪物站在 560 时,三发连发子弹分别在第 62、72、82 步命中,终结弹的子弹在第 135 步命中。
/// </para>
/// </summary>
public class GunnerShotCancelSessionTests
{
    private static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    /// <summary>登记为"无条件取消"的三个技能(测试参数用,公开是为了让 xUnit 能序列化)。</summary>
    public enum Member
    {
        S58,
        S33,
        S30,
    }

    private static readonly Member[] Members = { Member.S58, Member.S33, Member.S30 };

    private static HeroSkillSlot SlotOf(AttackRig rig, Member m) => m == Member.S58 ? rig.Slot58 : m == Member.S33 ? rig.Slot33 : rig.Slot30;

    private static SkillKeys KeyOf(Member m) => m == Member.S58 ? SkillKeys.A : m == Member.S33 ? SkillKeys.S : SkillKeys.F;

    private static int CostOf(Member m) => m == Member.S58 ? AttackSkillData.S58Mp : m == Member.S33 ? AttackSkillData.S33Mp : AttackSkillData.S30Mp;

    private static double CooldownOf(Member m) => m == Member.S58 ? AttackSkillData.S58CoolMs : m == Member.S33 ? AttackSkillData.S33CoolMs : AttackSkillData.S30CoolMs;

    /// <summary>
    /// 起一轮链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/> 那一步为止,再多走 <paramref name="extra"/> 步;
    /// 返回时链仍在这一步里,下一步就是放技能的那一步。
    /// </summary>
    private static AttackRig InChain(int job, GroundShotStep step, int extra = 0, int[] monsterXs = null, bool learnBuff = false, bool learn = true)
    {
        AttackRig rig = AttackRig.Create(job, 0, monsterXs, learnBuff: learnBuff, learn: learn, learnS30: learn);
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

    public static IEnumerable<object[]> MemberCases()
    {
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            foreach (Member member in Members)
            {
                foreach (GroundShotStep step in ChainSteps)
                {
                    foreach (int extra in new[] { 0, 3 })
                    {
                        yield return new object[] { job, member, step, extra };
                    }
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
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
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

    // ------------------------------------------------------------------ 登记的两个技能:链的每一步里都能放

    [Theory]
    [MemberData(nameof(MemberCases))]
    public void AnUnconditionalSkillStartsFromEveryStepOfTheChainAndTheChainIsVoid(int job, Member member, GroundShotStep step, int extra)
    {
        using AttackRig rig = InChain(job, step, extra);
        HeroSkillSlot slot = SlotOf(rig, member);
        int cost = CostOf(member);
        double cooldown = CooldownOf(member);
        int fired = rig.S.HeroShotsFired;
        long releases = rig.Hero.GroundShotReleases;

        rig.Tick(cast: KeyOf(member), held: true);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(slot.SkillId, rig.Hero.SkillId);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
        Assert.Equal(AttackSkillData.HeroMp - cost, rig.Mp);                  // 耗蓝恰好一次
        Assert.Equal(cooldown, slot.CooldownLeftMs);                           // 冷却从满值起
        // 技能放着的整段里:链不动(没有新的放行、没有新的子弹),蓝不再扣
        int safety = 0;
        while (rig.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++safety < 200, "技能没有结束");
            Assert.Equal(releases, rig.Hero.GroundShotReleases);
            Assert.Equal(fired, rig.S.HeroShotsFired);
            Assert.Equal(AttackSkillData.HeroMp - cost, rig.Mp);
            rig.Tick(held: true);
        }
        Assert.Equal(AttackSkillData.HeroMp - cost, rig.Mp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterTheSkillTheAttackKeyStartsTheChainOverFromStepOneButOnlyWhileItIsHeld(bool keyHeld)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        rig.Tick(cast: SkillKeys.S, held: keyHeld);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        int safety = 0;
        while (rig.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++safety < 200);
            rig.Tick(held: keyHeld);
        }
        // 技能结束的那一步主角回站立;键按着 → 下一步从挥击 1 起新一轮(计数器 1,与全新的一轮一样);没按着 → 一直站着,链不会自己接上
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
        rig.Tick(held: keyHeld);
        if (keyHeld)
        {
            Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
            Assert.Equal(1, rig.Hero.GroundShotCount);
            Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        }
        else
        {
            rig.Idle(30);
            Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
            Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        }
    }

    [Theory]
    [InlineData(Member.S58)]
    [InlineData(Member.S33)]
    [InlineData(Member.S30)]
    public void ACancelFromTheChainWithTheDirectionKeyHeldDoesNotTurnOrMoveTheHero(Member member)
    {
        // 链里方向键无效(朝向锁定);取消放技能时按着反方向键,主角仍朝右、不挪位置(三个技能都不滑行)。
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        double x = rig.Hero.X;
        Assert.False(rig.Hero.FacingLeft);
        rig.Tick(cast: KeyOf(member), held: true, dirX: -1);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.False(rig.Hero.FacingLeft);
        Assert.Equal(x, rig.Hero.X);
        rig.Idle(30, held: true);
        Assert.Equal(x, rig.Hero.X);
        Assert.False(rig.Hero.FacingLeft);
    }

    // ------------------------------------------------------------------ 在飞的子弹照飞照打

    [Theory]
    [InlineData(GroundShotStep.Swing2, 3, 0, 3)]     // 第 49 步进挥击 2:连发三发都在飞、还没命中;取消后三发都命中(怪物在 560,S33 够不着)
    [InlineData(GroundShotStep.Reload, 4, 3, 4)]     // 第 119 步进换弹:终结弹在飞,前三发早已命中;取消后第四发也命中
    public void BulletsAlreadyInFlightKeepFlyingAndStillHitAfterTheCancel(GroundShotStep step, int fired, int hitsAtCancel, int hitsAtEnd)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, step, 0, new[] { 560 });
        Assert.Equal(fired, rig.S.HeroShotsFired);
        Assert.Equal(hitsAtCancel, rig.S.HeroShotHits);
        Assert.NotEmpty(rig.S.HeroShots);

        rig.Tick(cast: SkillKeys.S, held: false);                              // 取消的这一步起松开攻击键,以后不再开新一轮链
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.NotEmpty(rig.S.HeroShots);
        rig.Idle(120);

        Assert.Equal(fired, rig.S.HeroShotsFired);                             // 取消以后没有新子弹
        Assert.Equal(hitsAtEnd, rig.S.HeroShotHits);
        Assert.Empty(rig.S.HeroShots);
        Assert.Equal(hitsAtEnd, rig.S.Hits);                                   // 技能自己没碰到 560 的怪物:总命中全是子弹的
    }

    [Fact]
    public void TheBulletsFiredBeforeTheCancelHitOnExactlyTheSameStepsAsInAnUncancelledChain()
    {
        // 对照:同样放到第 49 步、同样松开键,一边取消一边不取消。不取消的链还会放出终结弹(第四发),取消的没有;
        // 取消之前放出的三发,两边命中的步号一模一样(取消对已经在飞的子弹零影响)。
        using AttackRig cancelled = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 0, new[] { 560 });
        using AttackRig plain = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 0, new[] { 560 });
        var cancelledHits = new List<int>();
        var plainHits = new List<int>();
        cancelled.Tick(cast: SkillKeys.S, held: false);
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
        Assert.Equal(new[] { 62, 72, 82, 135 }, plainHits);          // 不取消的链:终结弹的子弹第 135 步命中
        Assert.Equal(3, cancelled.S.HeroShotsFired);
        Assert.Equal(4, plain.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 不是"无条件取消"的:一律放不出,链一点没被动

    [Theory]
    [MemberData(nameof(NonMemberCases))]
    public void ASkillThatIsNotUnconditionalStaysBusyAndTheChainCarriesOnUntouched(int job, GunnerShotCancelClass cancelClass, GroundShotStep step)
    {
        using AttackRig rig = InChain(job, step, 3);
        using AttackRig control = InChain(job, step, 3);
        rig.Slot58.ShotCancel = cancelClass;                                   // 把 S58 改标成别的类别(测试里造"登记了但不放行"的技能)

        rig.Tick(cast: SkillKeys.A, held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);                          // 没耗蓝
        Assert.Equal(0.0, rig.Slot58.CooldownLeftMs);                          // 没进冷却
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        for (int i = 0; i < 60; i++)                                           // 链(含它后面的子弹)与没按过技能键的对照世界逐步一致
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Fact]
    public void ARegisteredButUnlearnedSkillKeyDoesNothingInTheChain()
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learn: false);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learn: false);
        rig.Tick(cast: SkillKeys.A, held: true);
        control.Tick(held: true);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    // ------------------------------------------------------------------ 登记了、但冷却中或蓝不够:不取消

    [Theory]
    [InlineData(Member.S58)]
    [InlineData(Member.S33)]
    [InlineData(Member.S30)]
    public void AMemberHeldBackByItsCooldownLeavesTheChainAlone(Member member)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        HeroSkillSlot slot = SlotOf(rig, member);
        slot.CooldownLeftMs = 2000.0;

        rig.Tick(cast: KeyOf(member), held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(1990.0, slot.CooldownLeftMs);                             // 只被这一步的计时器减了 10,没有重置成满值
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        for (int i = 0; i < 50; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData(Member.S58, 6)]       // S58 耗蓝 7:剩 6 放不出
    [InlineData(Member.S58, 0)]
    [InlineData(Member.S33, 10)]      // S33 耗蓝 11:剩 10 放不出
    [InlineData(Member.S33, 1)]
    [InlineData(Member.S30, 8)]       // S30 耗蓝 9:剩 8 放不出
    [InlineData(Member.S30, 2)]
    public void AMemberWithTooLittleMpLeavesTheChainAlone(Member member, int mpLeft)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        Assert.True(control.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        HeroSkillSlot slot = SlotOf(rig, member);

        rig.Tick(cast: KeyOf(member), held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(mpLeft, rig.Mp);
        Assert.Equal(0.0, slot.CooldownLeftMs);
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Obs(control), Obs(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData(Member.S58, 7)]       // 蓝恰好够:放得出,剩 0
    [InlineData(Member.S33, 11)]
    [InlineData(Member.S30, 9)]
    public void AMemberWithExactlyEnoughMpStillCancelsTheChain(Member member, int mpLeft)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        rig.Tick(cast: KeyOf(member), held: true);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(0, rig.Mp);
    }

    // ------------------------------------------------------------------ 只放宽了 BeginSkillMotion 这一个入口

    [Theory]
    [InlineData(Member.S33)]
    [InlineData(Member.S30)]
    public void ASkillAlreadyRunningStillCannotBeInterruptedByTheOtherOnes(Member other)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        rig.Tick(cast: SkillKeys.A, held: false);
        control.Tick(cast: SkillKeys.A, held: false);
        for (int i = 0; i < 4; i++)
        {
            rig.Tick(held: false);
            control.Tick(held: false);
        }
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        // 技能放着的时候按 S33(或 S30):腾不出手(不在链里,闸门也不问),不耗蓝、不进冷却、S58 照常走完
        rig.Tick(cast: KeyOf(other), held: false);
        control.Tick(held: false);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S58Mp, rig.Mp);
        Assert.Equal(0.0, SlotOf(rig, other).CooldownLeftMs);
        for (int i = 0; i < 60; i++)
        {
            Assert.Equal(control.Hero.Motion, rig.Hero.Motion);
            Assert.Equal(control.Hero.SkillId, rig.Hero.SkillId);
            Assert.Equal(control.S.HeroObjects.Count, rig.S.HeroObjects.Count);
            rig.Tick(held: false);
            control.Tick(held: false);
        }
    }

    [Fact]
    public void ABuffSkillMarkedUnconditionalStillCannotCastInsideTheChainButCastsOutsideIt()
    {
        // S21(M4 的限时增益)走的是 BeginBuffMotion,不是 BeginSkillMotion:就算把它强行标成"无条件取消",链里照样放不出;链外照常放。
        foreach (GroundShotStep step in ChainSteps)
        {
            using AttackRig rig = InChain(JobCombatProfile.GunnerJob, step, 3, learnBuff: true);
            using AttackRig control = InChain(JobCombatProfile.GunnerJob, step, 3, learnBuff: true);
            rig.SlotBuff.ShotCancel = GunnerShotCancelClass.Unconditional;
            rig.Tick(cast: SkillKeys.D, held: true);
            control.Tick(held: true);
            Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
            Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
            Assert.Equal(0.0, rig.SlotBuff.CooldownLeftMs);
            for (int i = 0; i < 30; i++)
            {
                Assert.Equal(Obs(control), Obs(rig));
                rig.Tick(held: true);
                control.Tick(held: true);
            }
        }

        using AttackRig outside = AttackRig.Create(JobCombatProfile.GunnerJob, 0, null, learnBuff: true);
        outside.SlotBuff.ShotCancel = GunnerShotCancelClass.Unconditional;
        outside.Idle(2);
        outside.Tick(cast: SkillKeys.D);
        Assert.Equal(SkillCastResult.Cast, outside.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S21Mp, outside.Mp);
    }

    [Fact]
    public void AnUnmarkedBuffSkillIsBusyInTheChainAsBefore()
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3, learnBuff: true);
        Assert.Equal(GunnerShotCancelClass.None, rig.SlotBuff.ShotCancel);
        rig.Tick(cast: SkillKeys.D, held: true);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        Assert.True(rig.Hero.GroundShotActive);
    }

    // ------------------------------------------------------------------ 链外:放技能与以前完全一样

    [Theory]
    [InlineData(Member.S58)]
    [InlineData(Member.S33)]
    [InlineData(Member.S30)]
    public void OutsideTheChainTheSkillsCastFromStandingExactlyAsBefore(Member member)
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true);
        rig.Idle(2);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Tick(cast: KeyOf(member));
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(AttackSkillData.HeroMp - CostOf(member), rig.Mp);
    }

    [Fact]
    public void ANormalSwingThatWasNotAChainStillBlocksSkillsAsBefore()
    {
        // 没有方案的近战普攻(这里用没穿枪的主角:方案取不到,走近战普攻)不是链:技能在挥击里照旧放不出
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, -1, new[] { 350 });
        rig.Idle(2);
        rig.Tick(press: true);
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Tick(cast: SkillKeys.S);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
    }

    // ------------------------------------------------------------------ 闸门只在枪手会话里挂

    [Fact]
    public void TheGunnerSessionAttachesTheGateAndThePlanProbe()
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, learnS30: true);
        Assert.NotNull(rig.Hero.ShotCancelGate);
        Assert.NotNull(rig.S.Skills.ShotPlanProbe);
        // 闸门按技能槽登记的类别回答:S58、S33、S30 放行,没登记的(含不在技能簿里的编号)不放行
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot58.SkillId));
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot33.SkillId));
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot30.SkillId));
        Assert.False(rig.Hero.ShotCancelGate(-12345));
        Assert.False(rig.Hero.ShotCancelGate(0));
        rig.Slot58.ShotCancel = GunnerShotCancelClass.None;
        Assert.False(rig.Hero.ShotCancelGate(rig.Slot58.SkillId));
        rig.Slot58.ShotCancel = GunnerShotCancelClass.Unconditional;
        Assert.True(rig.Hero.ShotCancelGate(rig.Slot58.SkillId));
    }

    [Fact]
    public void ASwordsmanSessionWithGunDataHasNoGateAndNoProbe()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAttackSkills, EquipRules.SwordmanJob);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), true);
        Assert.Null(s.Hero.ShotCancelGate);
        Assert.Null(s.Skills.ShotPlanProbe);
    }

    [Fact]
    public void AGunnerSessionWhoseDataHasNoGunTableHasTheGateButTheProbeFindsNoPlan()
    {
        // 没有枪表的世界(G-1b 的老合成数据):枪手档案照样挂上闸门(档案是枪手、有游戏数据就挂),但查不到开枪方案——
        // 探针返回 null,技能的挥击与收枪速度千分取中性 1000;链起不来,所以闸门也没有用武之地
        using var w = new GunnerLookWorld(JobCombatProfile.GunnerJob);
        RoomCombatSession s = w.CreateSession(w.NewHero(), true);
        Assert.NotNull(s.Hero.ShotCancelGate);
        Assert.NotNull(s.Skills.ShotPlanProbe);
        Assert.Null(s.Skills.ShotPlanProbe(s.Hero));
    }

    [Fact]
    public void AGunnerWithoutAGunHasNoPlanFromTheProbeEvenInAWorldWithAGunTable()
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, -1);
        Assert.Null(rig.S.Skills.ShotPlanProbe(rig.Hero));
    }

    [Fact]
    public void TheDefaultNoProfileSessionHasNoGateAndNoProbe()
    {
        using var w = new GunnerLookWorld(JobCombatProfile.GunnerJob, alsoSwordman: true);
        RoomCombatSession s = w.CreateDefaultSession(w.NewHero(), true);
        Assert.Null(s.Hero.ShotCancelGate);
        Assert.Null(s.Skills.ShotPlanProbe);
    }
}
