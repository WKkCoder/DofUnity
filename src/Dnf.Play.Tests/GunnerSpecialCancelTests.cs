using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 单发特殊射击(神枪手线 M5c-1:S46、S49)与射击链取消闸门的整条路(会话级,生产装配):
/// 登记为"无条件取消"的两个技能在普通链的五步里都放得出(普通链作废、耗蓝一次、进冷却、特殊链从挥击 2 的第 2 帧起手,在飞的子弹照飞);
/// 特殊链一旦起手,取消闸门整条关闭(任何技能键都放不出:自己的键是冷却中、别的键是忙,不耗蓝、不进冷却,链一步不动);
/// 别的取消类别在链里放不出、链一点没被动,但从站立起手时取消类别不起作用。
/// <para>
/// 世界是 <see cref="GunShotSpec.WithSpecialShots"/>,五个技能:S46 进键 A、S49 进键 S、M5a 的 S58 进键 D、S33 进键 F、S30 进键 G(等级都是 2);主角站在 (300, 100) 朝右,第 0 把合成枪(男性方案 5、40、60、1000、1000)。
/// 普通链手算底稿同 <see cref="GunnerShotCancelSessionTests"/>(第 0 步按下并一直按着攻击键):挥击 1 第 0 到 18 步,连发第 19 到 48 步(放行第 23、33、43 步),挥击 2 第 49 到 98 步,
/// 终结弹第 99 到 118 步(放行第 103 步),换弹第 119 到 140 步,第 141 步回站立;怪物在 560 时三发连发在第 62、72、82 步命中、终结弹第 135 步命中。
/// 特殊链(按下技能键那一步记作第 0 步):S46 二级因子 1.5,男性第 13 步进终结弹、第 17 步放行、第 33 步进换弹、第 55 步回站立,女性(挥击速度 1.25)第 10、13、28、50 步;
/// S49 男性第 19 步进终结弹、第 23 步放行、第 44 步回站立,女性第 15、18、38 步。
/// </para>
/// </summary>
public class GunnerSpecialCancelTests
{
    private static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    private static readonly string[] Labels = { "S46", "S49" };

    private static readonly GunnerShotCancelClass[] OtherClasses =
    {
        GunnerShotCancelClass.None, GunnerShotCancelClass.ConditionalOnObject, GunnerShotCancelClass.ClassChange,
        GunnerShotCancelClass.AuxiliaryCommand, GunnerShotCancelClass.Dedicated,
    };

    private static SkillKeys KeyOf(string label) => label == "S46" ? SkillKeys.A : SkillKeys.S;

    private static HeroSkillSlot SlotOf(AttackRig rig, string label) => rig.S.Skills.SlotOfSkill(SpecialShotData.IdOf(label));

    private static int CostOf(string label) => label == "S46" ? 13 : 17;

    private static double CooldownOf(string label) => label == "S46" ? 6000.0 : 7000.0;

    /// <summary>特殊链各时刻(相对按下技能键那一步):进终结弹、放行、回站立。</summary>
    private static (int Finisher, int Release, int Stand) Expected(int job, string label)
    {
        if (job == JobCombatProfile.GunnerJob)
        {
            return label == "S46" ? (13, 17, 55) : (19, 23, 44);
        }
        return label == "S46" ? (10, 13, 50) : (15, 18, 38);
    }

    private static AttackRig NewRig(int job, int[] monsterXs = null, bool learn = true)
    {
        return AttackRig.Create(job, 0, monsterXs, spec: GunShotSpec.WithSpecialShots, learn: learn,
            sync: SpecialShotData.Sync((SpecialShotData.S46Id, 2), (SpecialShotData.S49Id, 2), (AttackSkillData.S58Id, 2), (AttackSkillData.S33Id, 2), (AttackSkillData.S30Id, 2)));
    }

    /// <summary>起一轮普通链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/> 那一步为止,再多走 <paramref name="extra"/> 步;返回时下一步就是放技能的那一步。</summary>
    private static AttackRig InChain(int job, GroundShotStep step, int extra = 0, int[] monsterXs = null, bool learn = true)
    {
        AttackRig rig = NewRig(job, monsterXs, learn);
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

    /// <summary>链、子弹、技能槽的观测签名(两个世界逐步比对"一点没被动"用):含五个技能的冷却。</summary>
    private static string Sig(AttackRig r)
    {
        TownHero h = r.Hero;
        string cooldowns = string.Join(",", r.S.Skills.Slots.Select(s => s.CooldownLeftMs));
        return string.Join("|", h.Motion, h.GroundShotStep, h.GroundShotSpecialActive, h.GroundShotCount, h.GroundShotReleases, h.GroundShotBuffered, h.CurrentFrame,
            r.S.HeroShotsFired, r.S.HeroShots.Count, r.S.HeroShotHits, r.S.Hits, r.Mp, cooldowns);
    }

    public static IEnumerable<object[]> StartCases()
    {
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            foreach (string label in Labels)
            {
                foreach (GroundShotStep step in ChainSteps)
                {
                    foreach (int extra in new[] { 0, 3 })
                    {
                        yield return new object[] { job, label, step, extra };
                    }
                }
            }
        }
    }

    public static IEnumerable<object[]> ClosedGateCases()
    {
        foreach (string label in Labels)
        {
            foreach (int offset in new[] { 3, 10, 25, 40 })
            {
                foreach (SkillKeys key in new[] { SkillKeys.A, SkillKeys.S, SkillKeys.D, SkillKeys.F, SkillKeys.G })
                {
                    yield return new object[] { label, offset, key };
                }
            }
        }
    }

    public static IEnumerable<object[]> NonUnconditionalCases()
    {
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            foreach (string label in Labels)
            {
                foreach (GunnerShotCancelClass cls in OtherClasses)
                {
                    foreach (GroundShotStep step in ChainSteps)
                    {
                        yield return new object[] { job, label, cls, step };
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ 普通链的每一步里都能放;普通链作废

    [Theory]
    [MemberData(nameof(StartCases))]
    public void AnUnconditionalSpecialShotStartsFromEveryStepOfTheNormalChainAndTheNormalChainIsVoid(int job, string label, GroundShotStep step, int extra)
    {
        using AttackRig rig = InChain(job, step, extra);
        HeroSkillSlot slot = SlotOf(rig, label);
        int fired0 = rig.S.HeroShotsFired;

        rig.Tick(cast: KeyOf(label), held: true);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);                             // 特殊射击不进"技能"动作,仍是开枪链的攻击动作
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);                // 起手就在挥击 2(普通链原来在哪一步都一样)
        Assert.Equal(AttackSkillData.HeroMp - CostOf(label), rig.Mp);                 // 耗蓝恰好一次
        Assert.Equal(CooldownOf(label), slot.CooldownLeftMs);                        // 冷却从满值起

        // 之后松开攻击键:特殊链按自己的时间轴走完,只放出一颗新子弹(普通链没放的子弹都作废),放行与回站立都在预期的步
        (int finisher, int release, int stand) = Expected(job, label);
        var newShots = new List<int>();
        int standAt = -1;
        int finisherAt = -1;
        for (int i = 1; i <= 90; i++)
        {
            int before = rig.S.HeroShotsFired;
            rig.Tick(held: false);
            if (rig.S.HeroShotsFired > before)
            {
                newShots.Add(i);
            }
            if (finisherAt < 0 && rig.Hero.GroundShotStep == GroundShotStep.Finisher)
            {
                finisherAt = i;
            }
            if (standAt < 0 && !rig.Hero.GroundShotActive)
            {
                standAt = i;
            }
        }
        Assert.Equal(new[] { release }, newShots.ToArray());
        Assert.Equal((finisher, stand), (finisherAt, standAt));
        Assert.Equal(fired0 + 1, rig.S.HeroShotsFired);
        Assert.Equal(AttackSkillData.HeroMp - CostOf(label), rig.Mp);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
    }

    [Theory]
    [InlineData("S46", 17)]
    [InlineData("S49", 23)]
    public void BulletsAlreadyInFlightKeepFlyingAndStillHitOnTheSameStepsAfterTheCancel(string label, int release)
    {
        // 第 49 步进挥击 2,第 50 步按技能键(松开攻击键):连发三发都已放出,命中的步号与不取消的链一模一样(第 62、72、82 步);
        // 特殊链的终结弹第 50 + 放行偏移 步放行、再 32 步命中(同一怪物 x = 560 的普通终结弹也是放行后 32 步)
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 0, new[] { 560 });
        Assert.Equal(3, rig.S.HeroShotsFired);
        Assert.Equal(0, rig.S.HeroShotHits);
        rig.Tick(cast: KeyOf(label), held: false);
        var hits = new List<int>();
        for (int i = 0; i < 120; i++)
        {
            int before = rig.S.HeroShotHits;
            rig.Tick(held: false);
            if (rig.S.HeroShotHits > before)
            {
                hits.Add(rig.Steps - 1);
            }
        }
        Assert.Equal(new[] { 62, 72, 82, 50 + release + 32 }, hits.ToArray());
        Assert.Equal(4, rig.S.HeroShotsFired);
        Assert.Empty(rig.S.HeroShots);
        Assert.Equal(4, rig.S.Hits);
    }

    // ------------------------------------------------------------------ 特殊链里:取消闸门整条关闭

    [Theory]
    [MemberData(nameof(ClosedGateCases))]
    public void TheSpecialChainRefusesEverySkillKeyAndCarriesOnUntouched(string label, int offset, SkillKeys key)
    {
        using AttackRig rig = NewRig(JobCombatProfile.GunnerJob);
        using AttackRig control = NewRig(JobCombatProfile.GunnerJob);
        rig.Idle(2);
        control.Idle(2);
        rig.Tick(cast: KeyOf(label));
        control.Tick(cast: KeyOf(label));
        for (int i = 1; i < offset; i++)
        {
            rig.Tick();
            control.Tick();
        }
        int mp = rig.Mp;

        rig.Tick(cast: key);                                                          // 特殊链的第 3、10、25、40 步:挥击 2、终结弹、换弹三步各有
        control.Tick();

        // 自己的键:冷却中(冷却的检查在"此刻能不能开始"之前);别的键:忙(闸门在特殊链里一律不认)
        Assert.Equal(key == KeyOf(label) ? SkillCastResult.Cooldown : SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(mp, rig.Mp);
        for (int i = 0; i < 70; i++)
        {
            Assert.Equal(Sig(control), Sig(rig));
            rig.Tick();
            control.Tick();
        }
    }

    [Theory]
    [InlineData("S46")]
    [InlineData("S49")]
    public void ARefusedKeyPressedEveryStepOfTheSpecialChainNeverSpendsAnythingOrRestartsIt(string label)
    {
        using AttackRig rig = NewRig(JobCombatProfile.GunnerJob);
        using AttackRig control = NewRig(JobCombatProfile.GunnerJob);
        rig.Idle(2);
        control.Idle(2);
        rig.Tick(cast: KeyOf(label));
        control.Tick(cast: KeyOf(label));
        int lastInChain = Expected(JobCombatProfile.GunnerJob, label).Stand - 1;
        for (int i = 1; i <= lastInChain; i++)
        {
            // 连按全部五个键(含自己的):整条链里每一步(第 1 步起,到回站立前的最后一步)都按
            rig.Tick(cast: SkillKeys.A | SkillKeys.S | SkillKeys.D | SkillKeys.F | SkillKeys.G);
            control.Tick();
            Assert.Equal(Sig(control), Sig(rig));
        }
        Assert.Equal(AttackSkillData.HeroMp - CostOf(label), rig.Mp);
        Assert.Equal(1, rig.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 别的取消类别:链里放不出,链一点没被动;从站立起手不看类别

    [Theory]
    [MemberData(nameof(NonUnconditionalCases))]
    public void ASpecialShotThatIsNotUnconditionalStaysBusyInTheChainAndTheChainCarriesOnUntouched(int job, string label, GunnerShotCancelClass cancelClass, GroundShotStep step)
    {
        using AttackRig rig = InChain(job, step, 3);
        using AttackRig control = InChain(job, step, 3);
        SlotOf(rig, label).ShotCancel = cancelClass;                                   // 把这个技能改标成别的类别(测试里造"登记了但不放行"的技能)

        rig.Tick(cast: KeyOf(label), held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);                                  // 没耗蓝
        Assert.Equal(0.0, SlotOf(rig, label).CooldownLeftMs);                          // 没进冷却
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        for (int i = 0; i < 60; i++)
        {
            Assert.Equal(Sig(control), Sig(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData("S46", GunnerShotCancelClass.None)]
    [InlineData("S46", GunnerShotCancelClass.ConditionalOnObject)]
    [InlineData("S46", GunnerShotCancelClass.ClassChange)]
    [InlineData("S46", GunnerShotCancelClass.AuxiliaryCommand)]
    [InlineData("S46", GunnerShotCancelClass.Dedicated)]
    [InlineData("S49", GunnerShotCancelClass.None)]
    [InlineData("S49", GunnerShotCancelClass.ConditionalOnObject)]
    [InlineData("S49", GunnerShotCancelClass.ClassChange)]
    [InlineData("S49", GunnerShotCancelClass.AuxiliaryCommand)]
    [InlineData("S49", GunnerShotCancelClass.Dedicated)]
    public void TheCancelClassOnlyMattersInsideAChainAndAStandingHeroCastsWhateverItIs(string label, GunnerShotCancelClass cancelClass)
    {
        using AttackRig rig = NewRig(JobCombatProfile.GunnerJob);
        rig.Idle(2);
        SlotOf(rig, label).ShotCancel = cancelClass;
        rig.Tick(cast: KeyOf(label));
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - CostOf(label), rig.Mp);
    }

    // ------------------------------------------------------------------ 冷却中与蓝不够:不取消

    [Theory]
    [InlineData("S46")]
    [InlineData("S49")]
    public void AMemberHeldBackByItsCooldownLeavesTheChainAlone(string label)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        HeroSkillSlot slot = SlotOf(rig, label);
        slot.CooldownLeftMs = 2000.0;
        SlotOf(control, label).CooldownLeftMs = 2000.0;                                // 对照世界同样剩 2000,只是不按键

        rig.Tick(cast: KeyOf(label), held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(1990.0, slot.CooldownLeftMs);                                     // 只被这一步的计时器减了 10,没有重置成满值
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        for (int i = 0; i < 50; i++)
        {
            Assert.Equal(Sig(control), Sig(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData("S46", 12)]
    [InlineData("S46", 0)]
    [InlineData("S49", 16)]
    [InlineData("S49", 1)]
    public void AMemberWithTooLittleMpLeavesTheChainAlone(string label, int mpLeft)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        using AttackRig control = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        Assert.True(control.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));

        rig.Tick(cast: KeyOf(label), held: true);
        control.Tick(held: true);

        Assert.Equal(SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(mpLeft, rig.Mp);
        Assert.Equal(0.0, SlotOf(rig, label).CooldownLeftMs);
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(Sig(control), Sig(rig));
            rig.Tick(held: true);
            control.Tick(held: true);
        }
    }

    [Theory]
    [InlineData("S46", 13)]
    [InlineData("S49", 17)]
    public void AMemberWithExactlyEnoughMpStillCancelsTheChain(string label, int mpLeft)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mpLeft));
        rig.Tick(cast: KeyOf(label), held: true);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(0, rig.Mp);
    }

    // ------------------------------------------------------------------ 起手时的方向键;放完之后的攻击键

    [Theory]
    [InlineData("S46")]
    [InlineData("S49")]
    public void ACancelFromTheChainWithTheDirectionKeyHeldDoesNotTurnOrMoveTheHero(string label)
    {
        // 链里方向键无效(朝向锁定),特殊射击从链里取消起手时也不转身:按着反方向键,主角仍朝右、不挪位置
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        double x = rig.Hero.X;
        Assert.False(rig.Hero.FacingLeft);
        rig.Tick(cast: KeyOf(label), held: true, dirX: -1);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.False(rig.Hero.FacingLeft);
        Assert.Equal(x, rig.Hero.X);
        for (int i = 0; i < 60; i++)
        {
            rig.Tick(held: true, dirX: -1);
            Assert.False(rig.Hero.FacingLeft && rig.Hero.GroundShotSpecialActive);
            Assert.Equal(x, rig.Hero.X);
        }
    }

    [Theory]
    [InlineData("S46", 55)]
    [InlineData("S49", 44)]
    public void AfterTheSpecialChainTheChainDoesNotRestartUnlessTheAttackKeyIsHeld(string label, int stand)
    {
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Swing2, 3);
        rig.Tick(cast: KeyOf(label), held: false);
        for (int i = 1; i < stand; i++)
        {
            rig.Tick(held: false);
            Assert.True(rig.Hero.GroundShotActive);
        }
        rig.Tick(held: false);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        long fired = rig.S.HeroShotsFired;
        rig.Idle(40);
        Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        Assert.Equal(fired, rig.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 首批技能在这个世界里照常取消普通链,特殊射击放不进它们

    [Theory]
    [InlineData(AttackSkillData.S58Mp, 0)]
    [InlineData(AttackSkillData.S33Mp, 1)]
    [InlineData(AttackSkillData.S30Mp, 2)]
    public void TheFirstBatchSkillsStillCancelTheNormalChainInAWorldThatAlsoHasTheSpecialShots(int cost, int which)
    {
        SkillKeys key = which == 0 ? SkillKeys.D : which == 1 ? SkillKeys.F : SkillKeys.G;
        using AttackRig rig = InChain(JobCombatProfile.GunnerJob, GroundShotStep.Burst, 3);
        rig.Tick(cast: key, held: true);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - cost, rig.Mp);
    }

    [Theory]
    [InlineData("S46", AttackSkillData.S33Mp)]
    [InlineData("S49", AttackSkillData.S33Mp)]
    public void ASpecialShotCannotInterruptARunningFirstBatchSkill(string label, int firstBatchCost)
    {
        using AttackRig rig = NewRig(JobCombatProfile.GunnerJob);
        rig.Idle(2);
        rig.Tick(cast: SkillKeys.F);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        rig.Tick(cast: KeyOf(label));
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - firstBatchCost, rig.Mp);
        Assert.Equal(0.0, SlotOf(rig, label).CooldownLeftMs);
        Assert.False(rig.Hero.GroundShotActive);
    }
}
