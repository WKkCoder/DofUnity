using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 第二优先的 S48(S46 的变体入口)在战斗会话里的行为:它是 S46 的别名,魔法值与挥击因子的列和等级借 S46 那一槽的、"学会了"也看 S46 那一槽,
/// 冷却与终结弹的伤害百分比是自己的;取消类别是条件类(M5a 不接线):站着、冲刺放得出,普通开枪链里放不出(<see cref="SkillCastResult.Busy"/>)。
/// 世界是 <see cref="GunShotSpec.WithSpecialShots"/> 的合成数据(<see cref="SpecialShotData"/>):联网枪手(职业 2 与 5)穿第 0 把合成枪,经服务端技能树学会 S46(格 0 = 键 A)与
/// S48(格 1 = 键 S);S48 自己的脚本没有耗蓝,只有冷却与一列伤害百分比;主角站在 (300, 100) 朝右,每一步 10 毫秒,开局两步空走。
/// 链的时间轴与 <see cref="GunnerSpecialSessionTests"/> 里 S46 的同一份手算底稿(S48 的链与 S46 的逐步一样:挥击因子取 S46 的列与等级)。
/// </summary>
public class GunnerSpecialAliasTests
{
    private static int S46Id => SpecialShotData.S46Id;

    private static int S48Id => SpecialShotData.S48Id;

    private static int S49Id => SpecialShotData.S49Id;

    private const int S46Cost = SpecialShotData.S46Mp;

    private const int S48CoolMs = SpecialShotData.S48CoolMs;

    private static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    /// <summary>S46 进键 A、S48 进键 S,等级各按给的;开局空走两步。</summary>
    private static AttackRig NewRig(int job = 2, int level46 = 2, int level48 = 2, int[] monsterXs = null, int gun = 0, bool withThird = false)
    {
        OnlineSkillSyncData sync = withThird
            ? SpecialShotData.Sync((S46Id, level46), (S48Id, level48), (AttackSkillData.S33Id, 2))
            : SpecialShotData.Sync((S46Id, level46), (S48Id, level48));
        AttackRig rig = AttackRig.Create(job, gun, monsterXs, spec: GunShotSpec.WithSpecialShots, sync: sync);
        rig.Idle(2);
        return rig;
    }

    /// <summary>只学 S48(S46 没学,没有槽):S48 进格 0 = 键 A。</summary>
    private static AttackRig NewRigWithoutS46(int job = 2, int level48 = 2)
    {
        AttackRig rig = AttackRig.Create(job, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S48Id, level48)));
        rig.Idle(2);
        return rig;
    }

    private static HeroSkillSlot Slot46(AttackRig rig) => rig.S.Skills.SlotOfSkill(S46Id);

    private static HeroSkillSlot Slot48(AttackRig rig) => rig.S.Skills.SlotOfSkill(S48Id);

    /// <summary>按下 <paramref name="key"/>(第 0 步)后逐步走,记特殊链进终结弹、放行(累计子弹数变 1)、进换弹、回站立的步号(没有为 -1)。</summary>
    private static (int Finisher, int Release, int Reload, int Stand) RunChain(AttackRig rig, SkillKeys key, int steps = 120)
    {
        int finisher = -1;
        int release = -1;
        int reload = -1;
        int stand = -1;
        for (int i = 0; i < steps; i++)
        {
            rig.Tick(i == 0 ? key : SkillKeys.None);
            TownHero h = rig.Hero;
            if (i == 0)
            {
                Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
                Assert.True(h.GroundShotSpecialActive);
                Assert.Equal(GroundShotStep.Swing2, h.GroundShotStep);
            }
            if (finisher < 0 && h.GroundShotStep == GroundShotStep.Finisher)
            {
                finisher = i;
            }
            if (release < 0 && rig.S.HeroShotsFired >= 1)
            {
                release = i;
            }
            if (reload < 0 && h.GroundShotStep == GroundShotStep.Reload)
            {
                reload = i;
            }
            if (stand < 0 && i > 0 && !h.GroundShotActive)
            {
                stand = i;
                break;
            }
        }
        return (finisher, release, reload, stand);
    }

    /// <summary>起一轮普通链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/> 那一步为止;返回时下一步就是放技能的那一步。</summary>
    private static void IntoChainStep(AttackRig rig, GroundShotStep step)
    {
        rig.Tick(press: true, held: true);
        int guard = 0;
        while (rig.Hero.GroundShotStep != step)
        {
            Assert.True(++guard < 400, "链没有走到 " + step);
            rig.Tick(held: true);
        }
    }

    // ------------------------------------------------------------------ 槽

    [Theory]
    [InlineData(2, 1, 410)]
    [InlineData(2, 2, 440)]
    [InlineData(2, 3, 470)]
    [InlineData(5, 1, 410)]
    [InlineData(5, 2, 440)]
    [InlineData(5, 3, 470)]
    public void TheSlotOfS48CarriesItsOwnRateTheAliasSourceAndNoOwnMp(int job, int level, int percent)
    {
        using AttackRig rig = NewRig(job, 2, level);
        HeroSkillSlot s48 = Slot48(rig);
        HeroSkillSlot s46 = Slot46(rig);
        Assert.NotNull(s48);
        Assert.NotNull(s46);
        Assert.Same(SkillRecipes.Default.FindShot(job, S48Id), s48.Shot);
        Assert.True(s48.Shot.IsAlias);
        Assert.Equal(S46Id, s48.Shot.AliasOfSkillId);
        Assert.Same(s46, s48.MpSourceSlot);                                              // 别名接线:指向 S46 那一槽(同一个对象)
        Assert.Null(s46.MpSourceSlot);                                                   // S46 自己不是别名
        Assert.Equal(level, s48.Level);
        Assert.Equal((percent, 0), (s48.ShotRatePercent, s48.ShotFixed));                // 率取自己的第 0 列,没有固定值
        Assert.Equal(0, s48.ConsumeMp);                                                  // 自己的脚本没有耗蓝
        Assert.Equal(S46Cost, s48.EffectiveConsumeMp);                                   // 放出来耗的是 S46 的
        Assert.Equal(S46Cost, s46.EffectiveConsumeMp);
        Assert.Equal(S48CoolMs, s48.CooldownMs);                                         // 冷却是自己的
        Assert.Equal(SpecialShotData.S46CoolMs, s46.CooldownMs);
        Assert.Equal(GunnerShotCancelClass.ConditionalOnObject, s48.ShotCancel);
        Assert.Equal(SkillKeys.S, s48.Key);
        Assert.Null(s48.Recipe);
        Assert.Null(s48.Buff);
        Assert.True(HeroSkills.IsImplemented(job, S48Id));
        Assert.True(rig.S.Skills.IsSlotImplemented(s48));
    }

    // ------------------------------------------------------------------ 施放:耗蓝一次(S46 的)、冷却只启自己的

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingS48SpendsTheMpOfS46ExactlyOnceAndStartsOnlyItsOwnCooldown(int job)
    {
        using AttackRig rig = NewRig(job);
        HeroSkillSlot s48 = Slot48(rig);
        HeroSkillSlot s46 = Slot46(rig);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);                          // 扣的是 S46 的耗蓝:不是 S48 自己的 0,也不是两倍
        Assert.Equal((double)S48CoolMs, s48.CooldownLeftMs);
        Assert.Equal(0.0, s46.CooldownLeftMs);                                           // S46 自己的冷却不动
        rig.Idle(60);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);                          // 整条链走完也不再扣
        Assert.Equal(S48CoolMs - 600.0, s48.CooldownLeftMs);
        Assert.Equal(0.0, s46.CooldownLeftMs);
        Assert.Equal(1L, rig.S.HeroShotsFired);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void S48AndS46HaveIndependentCooldownsWhicheverIsCastFirst(int job)
    {
        // S46 先放:冷却中的 S46 不拦 S48;S48 放出时 S46 的冷却照常往下走(没被重置、没被重新启动)
        using (AttackRig rig = NewRig(job))
        {
            rig.Tick(SkillKeys.A);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            rig.Idle(60);
            double before = Slot46(rig).CooldownLeftMs;
            Assert.Equal(SpecialShotData.S46CoolMs - 600.0, before);
            rig.Tick(SkillKeys.S);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.True(rig.Hero.GroundShotSpecialActive);
            Assert.Equal(before - 10, Slot46(rig).CooldownLeftMs);                       // 只过了这一步的 10 毫秒
            Assert.Equal((double)S48CoolMs, Slot48(rig).CooldownLeftMs);
            Assert.Equal(AttackSkillData.HeroMp - 2 * S46Cost, rig.Mp);                  // 两次各扣 S46 的耗蓝一次
        }
        // S48 先放:冷却中的 S48 不拦 S46,S46 的冷却从 S46 自己的值起
        using (AttackRig rig = NewRig(job))
        {
            rig.Tick(SkillKeys.S);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            rig.Idle(60);
            Assert.Equal(0.0, Slot46(rig).CooldownLeftMs);
            rig.Tick(SkillKeys.A);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.True(rig.Hero.GroundShotSpecialActive);
            Assert.Equal((double)SpecialShotData.S46CoolMs, Slot46(rig).CooldownLeftMs);
            Assert.Equal(S48CoolMs - 610.0, Slot48(rig).CooldownLeftMs);
            Assert.Equal(AttackSkillData.HeroMp - 2 * S46Cost, rig.Mp);
        }
    }

    [Fact]
    public void TheCooldownOfS48EndsExactlyAfterItsOwnCooldownTime()
    {
        using AttackRig rig = NewRig();
        rig.Tick(SkillKeys.S);
        rig.Idle(S48CoolMs / 10 - 2);
        Assert.False(rig.Hero.GroundShotActive);                                         // 链早就走完了,拦着的只有冷却
        rig.Tick(SkillKeys.S);                                                           // 倒数第二步:开头还剩 10 毫秒
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Tick(SkillKeys.S);                                                           // 开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 2 * S46Cost, rig.Mp);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(13, true)]
    [InlineData(12, false)]
    [InlineData(1, false)]
    [InlineData(0, false)]
    public void TheMpGateOfS48IsExactlyTheCostOfS46NotItsOwnZero(int mp, bool casts)
    {
        using AttackRig rig = NewRig();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));                // 数据行里的 13 / 12 / 14 是按 S46 的耗蓝(13)摆的
        rig.Tick(SkillKeys.S);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - S46Cost : mp, rig.Mp);
        Assert.Equal(casts, rig.Hero.GroundShotSpecialActive);
        Assert.Equal(casts ? (double)S48CoolMs : 0.0, Slot48(rig).CooldownLeftMs);       // 放不出就不启动冷却
        Assert.Equal(0.0, Slot46(rig).CooldownLeftMs);
    }

    // ------------------------------------------------------------------ 前置:S46 学会了(没有槽就是没绑定)

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void WithoutS46LearnedTheKeyOfS48DoesNothingAtAll(int job)
    {
        using AttackRig rig = NewRigWithoutS46(job);
        HeroSkillSlot s48 = Slot48(rig);
        Assert.NotNull(s48);
        Assert.Null(Slot46(rig));
        Assert.True(s48.Shot.IsAlias);
        Assert.Null(s48.MpSourceSlot);                                                   // 被别名的 S46 没有槽:没接上
        Assert.Equal(0, s48.EffectiveConsumeMp);                                         // 没有来源槽时回到自己的(0):放不出由 NotBound 拦,不靠耗蓝
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        Assert.Equal(0.0, s48.CooldownLeftMs);
        rig.Idle(80);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(0L, rig.S.HeroShotsFired);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        Assert.Equal(0.0, s48.CooldownLeftMs);
    }

    [Fact]
    public void TheMissingSourceIsCheckedBeforeTheCooldownAndBeforeTheMp()
    {
        using AttackRig rig = NewRigWithoutS46();
        HeroSkillSlot s48 = Slot48(rig);
        s48.CooldownLeftMs = 5000;                                                       // 冷却中:仍是"没绑定",不是"冷却"
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        s48.CooldownLeftMs = 0;
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp));                    // 没蓝:仍是"没绑定",不是"没魔法"
        Assert.Equal(0, rig.Mp);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
    }

    [Fact]
    public void WithS46LearnedS48WorksAndTheNonAliasSkillsNeverNeedAnySource()
    {
        // 反过来:没学 S48 时 S46 照常放(S46 不依赖任何别的槽)
        using AttackRig rig = AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S46Id, 2)));
        rig.Idle(2);
        Assert.Null(Slot48(rig));
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);
    }

    // ------------------------------------------------------------------ 链:与 S46 逐步一样,挥击因子取 S46 的列与等级

    [Theory]
    [InlineData(2, 1, 1, 15, 19, 35, 57)]
    [InlineData(2, 2, 1, 13, 17, 33, 55)]
    [InlineData(2, 3, 1, 9, 13, 29, 51)]
    [InlineData(2, 1, 3, 15, 19, 35, 57)]
    [InlineData(2, 2, 3, 13, 17, 33, 55)]
    [InlineData(2, 3, 3, 9, 13, 29, 51)]
    [InlineData(5, 1, 1, 12, 15, 30, 52)]
    [InlineData(5, 2, 1, 10, 13, 28, 50)]
    [InlineData(5, 3, 1, 7, 10, 25, 47)]
    [InlineData(5, 1, 3, 12, 15, 30, 52)]
    [InlineData(5, 2, 3, 10, 13, 28, 50)]
    [InlineData(5, 3, 3, 7, 10, 25, 47)]
    public void S48RunsTheChainOfS46AtTheSwingFactorOfTheLevelOfS46NotOfItsOwnLevel(int job, int level46, int level48, int finisher, int release, int reload, int stand)
    {
        using AttackRig rig = NewRig(job, level46, level48);
        Assert.Equal((finisher, release, reload, stand), RunChain(rig, SkillKeys.S));
        Assert.Equal(1L, rig.S.HeroShotsFired);                                          // 整条链只放一颗子弹
        Assert.Equal(0, rig.S.HeroObjectsSpawned);
        Assert.Equal(0, rig.S.Buffs.Count);                                              // 不是限时增益
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(5, 1)]
    [InlineData(5, 2)]
    [InlineData(5, 3)]
    public void TheChainOfS48IsStepForStepTheChainOfS46AtTheSameLevel(int job, int level)
    {
        (int, int, int, int) viaS48;
        using (AttackRig rig = NewRig(job, level, level))
        {
            viaS48 = RunChain(rig, SkillKeys.S);
        }
        (int, int, int, int) viaS46;
        using (AttackRig rig = NewRig(job, level, level))
        {
            viaS46 = RunChain(rig, SkillKeys.A);
        }
        Assert.Equal(viaS46, viaS48);
    }

    [Theory]
    [InlineData(2, 1, 410)]
    [InlineData(2, 2, 440)]
    [InlineData(2, 3, 470)]
    [InlineData(5, 1, 410)]
    [InlineData(5, 2, 440)]
    [InlineData(5, 3, 470)]
    public void TheFinisherBulletOfS48CarriesItsOwnRateAndNoFixedDamage(int job, int level48, int percent)
    {
        using AttackRig rig = NewRig(job, 2, level48);
        rig.Tick(SkillKeys.S);
        int guard = 0;
        while (rig.S.HeroShotsFired < 1)
        {
            Assert.True(++guard < 100);
            rig.Tick();
        }
        HeroProjectile shot = rig.S.HeroShots[rig.S.HeroShots.Count - 1];
        Assert.True(shot.StrikeOverride.HasValue);
        Assert.True(shot.Strike.IsSkillDamage);
        Assert.Equal((percent, 0), (shot.Strike.SkillRatePercent, shot.Strike.SkillFixed));
        rig.Idle(60);
        Assert.Equal(1L, rig.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 取消:条件类,站着与冲刺放得出,普通链里 Busy

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void S48WorksFromStandingAndFromWalking(int job)
    {
        using AttackRig rig = NewRig(job);
        for (int i = 0; i < 4; i++)
        {
            rig.Tick(dirX: 1);
        }
        Assert.Equal(HeroMotion.Move, rig.Hero.Motion);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void S48WorksFromADash(int job)
    {
        using AttackRig rig = NewRig(job);
        rig.S.Update(50, 1, 0, false, false, SkillKeys.None);                            // 与主角层的状态测试同一个冲刺手势:50 毫秒一步,按—松—按
        rig.S.Update(50, 0, 0, false, false, SkillKeys.None);
        rig.S.Update(50, 1, 0, false, false, SkillKeys.None);
        Assert.Equal(HeroMotion.Dash, rig.Hero.Motion);
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);
        Assert.Equal(AttackSkillData.HeroMp - S46Cost, rig.Mp);
    }

    public static IEnumerable<object[]> NormalChainCases()
    {
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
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

    [Theory]
    [MemberData(nameof(NormalChainCases))]
    public void InTheNormalChainTheKeyOfS48IsBusyAndTheChainCarriesOnUntouchedWhileS46StillCancels(int job, GroundShotStep step, int extra)
    {
        string untouched;
        using (AttackRig rig = NewRig(job))
        {
            IntoChainStep(rig, step);
            for (int i = 0; i < extra; i++)
            {
                rig.Tick(held: true);
            }
            int mp = rig.Mp;
            long fired = rig.S.HeroShotsFired;
            long releases = rig.Hero.GroundShotReleases;
            rig.Tick(cast: SkillKeys.S, held: true);
            Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
            Assert.Equal(mp, rig.Mp);                                                    // 不耗蓝
            Assert.Equal(0.0, Slot48(rig).CooldownLeftMs);                               // 不进冷却
            Assert.Equal(0.0, Slot46(rig).CooldownLeftMs);
            Assert.True(rig.Hero.GroundShotActive);                                      // 普通链继续,没变成特殊链
            Assert.False(rig.Hero.GroundShotSpecialActive);
            Assert.True(rig.Hero.GroundShotStep >= step);
            Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
            Assert.True(rig.S.HeroShotsFired >= fired && rig.Hero.GroundShotReleases >= releases);
            rig.Idle(20, held: true);
            Assert.False(rig.Hero.GroundShotSpecialActive);
            untouched = string.Join("|", rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Mp);
        }
        // 对照:同一个状态下,什么键都不按,链走到的地方一样(被拒的那一下没有动链)
        using (AttackRig rig = NewRig(job))
        {
            IntoChainStep(rig, step);
            for (int i = 0; i < extra; i++)
            {
                rig.Tick(held: true);
            }
            rig.Tick(held: true);
            rig.Idle(20, held: true);
            Assert.Equal(untouched, string.Join("|", rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Mp));
        }
        // 同一个状态下 S46(无条件类)照样取消出来
        using (AttackRig rig = NewRig(job))
        {
            IntoChainStep(rig, step);
            for (int i = 0; i < extra; i++)
            {
                rig.Tick(held: true);
            }
            rig.Tick(cast: SkillKeys.A, held: true);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.True(rig.Hero.GroundShotSpecialActive);
        }
    }

    // ------------------------------------------------------------------ 腾不出手 / 特殊链里

    [Theory]
    [InlineData("airborne")]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("otherSkill")]
    [InlineData("noGun")]
    [InlineData("noPlan")]
    public void ABusyHeroRefusesS48WithoutSpendingMpOrStartingTheCooldown(string scenario)
    {
        using AttackRig rig = scenario == "noGun" ? AttackRig.Create(2, -1, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S46Id, 2), (S48Id, 2)))
            : NewRig(withThird: scenario == "otherSkill");
        rig.Idle(2);
        switch (scenario)
        {
            case "airborne":
                rig.Tick(jump: true);
                rig.Idle(1);
                Assert.True(rig.Hero.IsAirborne);
                break;
            case "hurt":
                rig.Hero.BeginHurt(100, 0, 100, false);
                Assert.True(rig.Hero.IsHurt);
                break;
            case "down":
                rig.Hero.BeginDown();
                Assert.True(rig.Hero.IsDown);
                break;
            case "otherSkill":
                rig.Tick(SkillKeys.D);
                Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
                break;
            case "noPlan":
                rig.S.UseHeroShots(null);
                break;
        }
        int mp = rig.Mp;
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, Slot48(rig).CooldownLeftMs);
        Assert.Equal(0.0, Slot46(rig).CooldownLeftMs);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        rig.Idle(80);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(0L, rig.S.HeroShotsFired);
        Assert.Equal(mp, rig.Mp);
    }

    [Theory]
    [InlineData(5, SkillKeys.S, SkillCastResult.Cooldown)]                              // S48 自己的键:冷却在忙之前
    [InlineData(5, SkillKeys.A, SkillCastResult.Busy)]                                  // S46 的键:特殊链里什么技能都 Busy(S46 没在冷却,过了冷却与蓝量检查才被忙拦下)
    [InlineData(25, SkillKeys.S, SkillCastResult.Cooldown)]
    [InlineData(25, SkillKeys.A, SkillCastResult.Busy)]
    [InlineData(45, SkillKeys.S, SkillCastResult.Cooldown)]
    [InlineData(45, SkillKeys.A, SkillCastResult.Busy)]
    public void TheChainOfS48IsClosedToEverySkillKeyAndCarriesOnUntouched(int offset, SkillKeys key, SkillCastResult expected)
    {
        using AttackRig rig = NewRig();
        rig.Tick(SkillKeys.S);
        for (int i = 1; i < offset; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.Hero.GroundShotSpecialActive);
        int mp = rig.Mp;
        double cool46 = Slot46(rig).CooldownLeftMs;
        double cool48 = Slot48(rig).CooldownLeftMs;
        rig.Tick(key);
        Assert.Equal(expected, rig.S.Skills.LastCastResult);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(cool46, Slot46(rig).CooldownLeftMs);                               // 被挡的那一下没动 S46 的冷却(它本来是 0)
        Assert.Equal(cool48 - 10, Slot48(rig).CooldownLeftMs);                          // S48 的冷却照常走了一步
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void TheChainOfS46IsClosedToTheKeyOfS48()
    {
        using AttackRig rig = NewRig();
        rig.Tick(SkillKeys.A);
        for (int i = 1; i < 20; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.Hero.GroundShotSpecialActive);
        int mp = rig.Mp;
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);                // S48 过了"学会、冷却、魔法"三关,被特殊链的忙拦下
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, Slot48(rig).CooldownLeftMs);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    // ------------------------------------------------------------------ 技能栏:灰态按 S46 的耗蓝判

    [Theory]
    [InlineData(14, true)]
    [InlineData(13, true)]
    [InlineData(12, false)]
    [InlineData(0, false)]
    public void TheHudGraysTheSlotOfS48ByTheCostOfS46(int mp, bool usable)
    {
        using AttackRig rig = NewRig();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));
        IReadOnlyList<HudSkillState> states = rig.S.SkillSlotStates();
        HudSkillState s48 = states.Single(s => s.Slot == 1);
        Assert.Equal(usable, s48.Usable);
        Assert.Equal(!usable, s48.LabelGray);
        HudSkillState s46 = states.Single(s => s.Slot == 0);
        Assert.Equal(usable, s46.Usable);                                               // S46 本来就按自己的耗蓝(同一个数)
    }

    [Fact]
    public void TheHudStateOfTheNonAliasSlotsIsUnchangedByTheAliasRule()
    {
        // S49(非别名)的灰态仍按自己的耗蓝(17):魔法值 16 灰、17 亮
        using AttackRig rig = AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S49Id, 2)));
        rig.Idle(2);
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - 16));
        Assert.False(rig.S.SkillSlotStates().Single().Usable);
        rig.S.Vitals.Restore();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - 17));
        Assert.True(rig.S.SkillSlotStates().Single().Usable);
    }
}
