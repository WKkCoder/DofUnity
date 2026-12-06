using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的 S31(枪手系状态 0x14 的另一个入口,"部分实现(缺连射)")的登记与放出:
/// <list type="number">
/// <item>登记:两个枪手职业各一条、取消类别 <see cref="GunnerShotCancelClass.Unconditional"/>、形状是 S30 的形状去掉前冲、借 S30 的表(<see cref="SkillRecipe.TableSkillId"/>)、
/// 占位数 1(未接线数据项总数因此各职业 +1,两个职业共 +2)、部分实现的字面集合;</item>
/// <item>会话:伤害百分比与固定值、动画变速、(没有)前冲用的都是 <b>S30 学到的等级对应的那一行</b>,耗蓝 13 与冷却 6000 毫秒是 S31 自己的;S30 没学会时 S31 放不出且什么也不花。</item>
/// </list>
/// 合成世界的手算底稿见 <see cref="AttackSkillData"/>:S30 动画三帧 80、60、100 毫秒(整段 240),[level info] 第 1 列 10 / 20 / 40;S31 自己的 [level info] 故意编成远离 S30 的值
/// (第 0 列 910 起、第 1 列 77 起、第 3 列 920 起),读错了表(拿了 S31 自己的)时伤害与动画倍率会差一个数量级。
/// 命中后的"保持"阶段与交接口另见 <c>GunnerAttackHoldPhaseTests</c> 一类的测试;这里测的时间轴只涉及"第一次命中的步号"与"没打到人时的离开步号",与保持阶段无关。
/// </summary>
public class GunnerAttackS31Tests
{
    private static readonly SkillRecipes Registry = SkillRecipes.Default;

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static JobRecipeEntry Entry(int job, string label)
    {
        return Registry.AllJobRecipes.Single(e => e.Job == job && e.Label == label);
    }

    // ------------------------------------------------------------------ 登记

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void S31IsRegisteredForBothGunnerJobsAsAnUnconditionalImplementedSkillOfItsOwn(int job)
    {
        JobRecipeEntry e = Entry(job, "S31");
        int id = e.Recipe.SkillId;
        Assert.Equal(GunnerShotCancelClass.Unconditional, e.ShotCancel);
        Assert.Equal(GunnerShotCancelClass.Unconditional, Registry.ShotCancelOf(job, id));
        Assert.Same(e.Recipe, Registry.Find(job, id));
        Assert.True(HeroSkills.IsImplemented(job, id));
        Assert.True(id > 0);
        Assert.NotEqual(Entry(job, "S30").Recipe.SkillId, id);              // 自己的技能号,不是 S30 的
        Assert.NotSame(Entry(job, "S30").Recipe, e.Recipe);
        Assert.Equal(Entry(JobCombatProfile.GunnerJob, "S31").Recipe.SkillId, Entry(JobCombatProfile.FemaleGunnerJob, "S31").Recipe.SkillId);       // 两个职业共用本地技能号
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void S31HasTheShapeOfS30WithoutTheLungeAndNothingElseIsAdded(int job)
    {
        SkillRecipe s31 = Entry(job, "S31").Recipe;
        SkillRecipe s30 = Entry(job, "S30").Recipe;
        SkillStageSpec a = Assert.Single(s31.Stages);
        SkillStageSpec b = Assert.Single(s30.Stages);
        Assert.Equal((b.MotionIndex, b.AttackInfoIndex, b.DamageRateColumn, b.DamageFixedColumn), (a.MotionIndex, a.AttackInfoIndex, a.DamageRateColumn, a.DamageFixedColumn));
        Assert.Equal((11, 1, 0, 3), (a.MotionIndex, a.AttackInfoIndex, a.DamageRateColumn, a.DamageFixedColumn));           // 字面钉住:动作 11、攻击信息 1、百分比第 0 列、固定值第 3 列
        Assert.False(a.Slides);
        Assert.Equal(-1, a.EffectIndex);
        Assert.Equal(0, a.EffectFrame);
        Assert.Empty(s31.Objects);
        Assert.Equal(int.MaxValue, s31.ChainFromFrame);                      // 再按自己的键不接段
        Assert.Equal(-1, s31.SlideSpeedIndex);
        Assert.Equal(-1, s31.SlideAccelIndex);
        Assert.Equal(-1, s31.ForwardSpeedIndex);
        Assert.Equal(-1, s31.ForwardAccelIndex);
        Assert.False(s31.SlideFollowsHeldDirection);
        Assert.Equal(SkillRateKind.LevelColumn, s31.RateSource.Kind);
        Assert.Equal(1, s31.RateSource.Column);                              // 动画变速:等级列第 1 列(从 S30 的表里取)
        Assert.Null(s31.Hop);
        Assert.Null(s31.Dive);
        Assert.Null(s31.JumpAttack);
        Assert.False(s31.AutoChain);
        Assert.Empty(s31.PassivePowerLinks);
        Assert.Equal(0, s31.MultiHitPassiveSkillId);
        Assert.True(s31.BodyHit == null || s31.BodyHit.FrameLunges.Count == 0, "S31 从不位移:配方上不带任何前冲");
        Assert.True(s31.BodyHit == null || s31.BodyHit.Holds.Count == 0);
        // 对照:S30 带一段前冲(这条判据两侧都有样本,不会因为"谁都没有前冲"而空转)
        Assert.NotNull(s30.BodyHit);
        Assert.Single(s30.BodyHit.FrameLunges);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void OnlyS31BorrowsATableAndItBorrowsTheOneOfS30(int job)
    {
        Assert.Equal(Entry(job, "S30").Recipe.SkillId, Entry(job, "S31").Recipe.TableSkillId);
        Assert.NotEqual(0, Entry(job, "S31").Recipe.TableSkillId);
        foreach (string label in new[] { "S58", "S33", "S30" })
        {
            Assert.Equal(0, Entry(job, label).Recipe.TableSkillId);          // 其余三条用自己的表
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void S31ListsExactlyTheOneReservedColumnLikeS30(int job)
    {
        var only = Assert.Single(Entry(job, "S31").Recipe.UnwiredColumns);
        Assert.Equal((false, 2, UnwiredCategory.ReservedColumn), (only.IsStatic, only.Index, only.Category));
    }

    [Fact]
    public void TheFactoryPassesBothIdsThroughAndUsesTheEngineConstants()
    {
        SkillRecipe r = SkillRecipes.GunnerAttackS31(900701, 900501);
        Assert.Equal(900701, r.SkillId);
        Assert.Equal(900501, r.TableSkillId);
        SkillStageSpec stage = Assert.Single(r.Stages);
        Assert.Equal((GunnerAttackRules.S30MotionIndex, GunnerAttackRules.S30AttackInfoIndex, GunnerAttackRules.S30DamageRateColumn, GunnerAttackRules.S30DamageFixedColumn),
            (stage.MotionIndex, stage.AttackInfoIndex, stage.DamageRateColumn, stage.DamageFixedColumn));
        Assert.Equal(GunnerAttackRules.S30RateColumn, r.RateSource.Column);
        Assert.Equal(GunnerAttackRules.S30ReservedColumn, r.UnwiredColumns[0].Index);
        Assert.Throws<ArgumentException>(() => SkillRecipes.GunnerAttackS31(900701, 900701));           // 借自己的表没有意义
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerAttackS31(900701, 0));       // 借表的技能号要是正数
    }

    [Fact]
    public void ThePartiallyImplementedLabelsAreTheLiteralSetS31AndEveryOneOfThemIsRegistered()
    {
        Assert.Equal(new[] { "S31" }, GunnerAttackRules.PartialSkillLabels.ToArray());
        foreach (string label in GunnerAttackRules.PartialSkillLabels)
        {
            foreach (int job in GunnerJobs)
            {
                Assert.Contains(Registry.AllJobRecipes, e => e.Job == job && e.Label == label);
            }
        }
        foreach (string full in new[] { "S58", "S33", "S30" })
        {
            Assert.DoesNotContain(full, GunnerAttackRules.PartialSkillLabels);
        }
    }

    /// <summary>合成技能定义:S58 带 [static data](第 3 位 = 次数上限 1),别的技能只有一行没用的 [level info]。</summary>
    private static SkillDef Def(int id)
    {
        return id == AttackSkillData.S58Id
            ? GunnerBuffKit.Def(id, 1, null, null, null, new[] { 5, 6, 7, 1 }, new[] { new[] { 1, 1, 1 } })
            : GunnerBuffKit.Def(id, 1, null, null, null, null, new[] { new[] { 1, 1, 1, 1, 1, 1, 1 } });
    }

    [Fact]
    public void S31CountsOnePlaceholderPerJobSoTheUnwiredTotalGrowsByTwoOverTheRegistryWithoutIt()
    {
        var withoutS31 = Registry.AllJobRecipes.Where(e => e.Label != "S31").ToList();
        Assert.Equal(Registry.AllJobRecipes.Count - 2, withoutS31.Count);

        int totalWith = 0;
        int totalWithout = 0;
        foreach (int job in GunnerJobs)
        {
            int with = GunnerAttackCheck.PlaceholdersOf(Registry.AllJobRecipes, job, Def);
            int without = GunnerAttackCheck.PlaceholdersOf(withoutS31, job, Def);
            Assert.Equal(6, with);                                           // 登记 S31 之后每个职业 6 项(S58 3 + S33 1 + S30 1 + S31 1)
            Assert.Equal(5, without);                                        // 没有它是 5(M5a 与 MS-1 之后的老值)
            Assert.Equal(1, GunnerAttackRules.PlaceholderCount(Entry(job, "S31").Recipe, Def(Entry(job, "S31").Recipe.SkillId)));
            totalWith += with;
            totalWithout += without;
        }
        Assert.Equal(12, totalWith);
        Assert.Equal(10, totalWithout);
        Assert.Equal(2, totalWith - totalWithout);
    }

    [Fact]
    public void NoOtherJobSeesS31AndItsIdIsNotAnImplementedSkillOfAnyOtherJob()
    {
        foreach (int job in GunnerJobs)
        {
            int id = Entry(job, "S31").Recipe.SkillId;
            foreach (int other in new[] { -1, 0, 1, 3, 4, 6, 7, 8, 9, 10 })
            {
                Assert.NotSame(Entry(job, "S31").Recipe, Registry.Find(other, id));
                Assert.Equal(GunnerShotCancelClass.None, Registry.ShotCancelOf(other, id));
                Assert.False(HeroSkills.IsImplemented(other, id));
            }
            Assert.NotSame(Entry(job, "S31").Recipe, Registry.Find(id));       // 无职业的旧入口也查不到
        }
    }

    // ------------------------------------------------------------------ 会话:槽与取数

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheSkillBarSlotCarriesTheRegisteredRecipeTheOwnCostsAndTheBorrowedTable(int job)
    {
        using var rig = AttackRig.Create(job, 0, learnS30: true, level30: 3, learnS31: true, level31: 1);
        HeroSkillSlot s31 = rig.Slot31;
        Assert.Same(Registry.Find(job, AttackSkillData.S31Id), s31.Recipe);
        Assert.Equal(GunnerShotCancelClass.Unconditional, s31.ShotCancel);
        Assert.Equal(SkillKeys.G, s31.Key);
        Assert.Equal(AttackSkillData.S31Mp, s31.ConsumeMp);                  // 13:自己的耗蓝
        Assert.Equal(AttackSkillData.S31CoolMs, s31.CooldownMs);             // 6000:自己的冷却
        Assert.Equal(1, s31.Level);                                          // 自己的等级(只决定"学没学会")
        Assert.Equal(3, s31.TableLevel);                                     // 取数的等级是 S30 的
        Assert.NotNull(s31.TableDef);
        Assert.Equal(AttackSkillData.S30Id, s31.TableDef.Id);
        Assert.False(s31.TableMissing);
        Assert.Null(rig.Slot30.TableDef);                                    // S30 自己用自己的表
        Assert.False(rig.Slot30.TableMissing);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    [InlineData(3, 3)]
    public void TheDamageColumnsComeFromTheTableOfS30AtTheLevelOfS30NotFromS31(int level30, int level31)
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, level30: level30, learnS31: true, level31: level31);
        HeroStrikeInfo strike = rig.Slot31.StrikeAt(0).Value;
        int[] row = AttackSkillData.S30Levels[level30 - 1];
        Assert.Equal(row[0], strike.SkillRatePercent);                       // 第 0 列:伤害百分比(S30 的)
        Assert.Equal(row[3], strike.SkillFixed);                             // 第 3 列:固定值(S30 的)
        Assert.Equal(AttackSkillData.S30Bonus, strike.DamageBonus);          // 攻击信息 1(与 S30 同一个)
        Assert.Equal(AttackSkillData.S30PushAside, strike.PushAside);
        int[] own = AttackSkillData.S31Levels[level31 - 1];
        Assert.NotEqual(own[0], strike.SkillRatePercent);                    // 前提:S31 自己的数故意与 S30 的不同,读错了表才看得出
        Assert.NotEqual(own[3], strike.SkillFixed);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    [InlineData(3, 3)]
    public void TheHitAndTheEndFollowTheAnimationRateOfS30SoTheTimelineMovesWithTheLevelOfS30Only(int level30, int level31)
    {
        // 手算(与 S30 同一条时间轴,见 GunnerAttackS30Tests):r = 1 + S30 第 1 列 × 0.01 = 1.10 / 1.20 / 1.40;
        //   等级 1:第 1 帧开头 80 ÷ 1.1 = 72.7 → 计时器 80 即第 7 步;没打到人时总时长 ⌈218.2⌉ = 219 → 离开 ⌈21.9⌉ − 1 = 21
        //   等级 2:第 6 步;离开 19    等级 3:第 5 步;离开 17
        // 若读的是 S31 自己的第 1 列(77 / 78 / 79 → r ≈ 1.8):第一次命中会在第 4 步、离开在第 13 步,与下面的预期相差很大。
        (int firstHit, int endStep) = level30 switch { 1 => (7, 21), 2 => (6, 19), _ => (5, 17) };

        using var near = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, level30: level30, learnS31: true, level31: level31);
        near.Idle(2);
        SkillTimeline hit = near.Cast(SkillKeys.G, steps: 60);
        Assert.Equal(firstHit, hit.FirstHitStep);
        Assert.Equal(1, hit.Hits);
        Assert.Equal(0, hit.Spawned);                                        // 不放对象
        Assert.Equal(-1.0, hit.EndMs);                                       // 没有设结束时刻:状态跟着动画走

        using var far = AttackRig.Create(2, 0, new[] { 900 }, learnS30: true, level30: level30, learnS31: true, level31: level31);
        far.Idle(2);
        SkillTimeline miss = far.Cast(SkillKeys.G, steps: 60);
        Assert.Equal((-1, endStep, 0), (miss.FirstHitStep, miss.EndStep, miss.Hits));
    }

    [Fact]
    public void TheFemaleGunnerHasTheSameTimeline()
    {
        using var far = AttackRig.Create(5, 0, new[] { 900 }, learnS30: true, learnS31: true);
        far.Idle(2);
        SkillTimeline miss = far.Cast(SkillKeys.G, steps: 60);
        Assert.Equal((-1, 19, 0), (miss.FirstHitStep, miss.EndStep, miss.Hits));

        using var near = AttackRig.Create(5, 0, new[] { 350 }, learnS30: true, learnS31: true);
        near.Idle(2);
        SkillTimeline hit = near.Cast(SkillKeys.G, steps: 60);
        Assert.Equal((6, 0), (hit.FirstHitStep, hit.Spawned));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheActualDamageEqualsWhatS30DealsAtTheSameLevelAndDiffersFromOtherLevelsOfS30(int level30)
    {
        int ViaS30(int level)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, level30: level);
            rig.Cast(SkillKeys.F, steps: 40);
            return rig.DamageTaken();
        }

        int ViaS31(int levelOfS30, int levelOfS31)
        {
            using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, level30: levelOfS30, learnS31: true, level31: levelOfS31);
            rig.Cast(SkillKeys.G, steps: 40);
            return rig.DamageTaken();
        }

        int s30 = ViaS30(level30);
        Assert.True(s30 > 0);
        Assert.Equal(s30, ViaS31(level30, 1));                               // S31 自己的等级不起作用:1 与 3 都一样
        Assert.Equal(s30, ViaS31(level30, 3));
        int other = level30 == 3 ? 1 : level30 + 1;
        Assert.NotEqual(s30, ViaS31(other, 2));                              // 换 S30 的等级就变(不是恒等)
    }

    // ------------------------------------------------------------------ 会话:耗蓝、冷却、没学会

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingSpendsItsOwnMpExactlyOnceAndStartsItsOwnFullCooldownLeavingS30Alone(int job)
    {
        using var rig = AttackRig.Create(job, 0, learnS30: true, learnS31: true);
        rig.Tick(SkillKeys.G);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
        Assert.Equal(AttackSkillData.S31Id, rig.Hero.SkillId);
        Assert.Equal(87, rig.Mp);                                            // 100 − 13(S30 的是 9:取自己的)
        Assert.Equal(6000.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(0.0, rig.Slot30.CooldownLeftMs);                        // S30 的冷却不动
        rig.Idle(40);
        Assert.Equal(87, rig.Mp);
        Assert.Equal(5600.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(0.0, rig.Slot30.CooldownLeftMs);
    }

    [Fact]
    public void TheCooldownEndsExactlySixThousandMillisecondsAfterTheCast()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, learnS31: true);
        rig.Tick(SkillKeys.G);
        rig.Idle(598);
        rig.Tick(SkillKeys.G);                                               // 第 600 步开头还剩 10
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(87, rig.Mp);
        rig.Tick(SkillKeys.G);                                               // 第 601 步开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(74, rig.Mp);
    }

    [Theory]
    [InlineData(13, true)]
    [InlineData(14, true)]
    [InlineData(12, false)]
    [InlineData(9, false)]       // S30 的耗蓝 9 放得起 S30、放不起 S31:耗蓝取 S31 自己的
    [InlineData(0, false)]
    public void TheMpGateIsExactlyTheOwnCost(int mp, bool casts)
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, learnS31: true);
        Assert.True(rig.S.Vitals.TrySpendMp(100 - mp));
        rig.Tick(SkillKeys.G);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - 13 : mp, rig.Mp);
        Assert.Equal(casts ? 6000.0 : 0.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(casts ? HeroMotion.Skill : HeroMotion.Rest, rig.Hero.Motion);
    }

    [Fact]
    public void S30AndS31HaveIndependentCooldownsAndMp()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: true, learnS31: true);
        rig.Tick(SkillKeys.F);                                               // S30
        rig.Idle(40);
        rig.Tick(SkillKeys.G);                                               // S31 照样放得出
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(100 - 9 - 13, rig.Mp);
        Assert.Equal(6000.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(4000.0 - 410, rig.Slot30.CooldownLeftMs);               // S30 的冷却从自己放的那一步起已经走了 41 步
    }

    [Fact]
    public void WithoutLearningS30TheKeyOfS31IsUnboundAndNothingIsSpentEvenThoughS31ItselfIsLearned()
    {
        using var rig = AttackRig.Create(2, 0, learnS30: false, learnS31: true);
        Assert.NotNull(rig.Slot31);                                          // S31 在技能栏上、有槽
        Assert.True(rig.Slot31.TableMissing);
        rig.Tick(SkillKeys.G);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.Equal(100, rig.Mp);
        Assert.Equal(0.0, rig.Slot31.CooldownLeftMs);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        rig.Idle(20);
        Assert.Equal(0, rig.S.Hits);
        rig.Tick(SkillKeys.S);                                               // 别的键不受影响
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
    }

    [Fact]
    public void ItBorrowsTheLevelFromTheSkillBookEvenWhenS30IsNotOnTheQuickBar()
    {
        // 服务端技能树:S30 学了 3 级但没放进快捷格(格里是 S58、S33、空、空、S31),S31 学了 1 级放在格 4(键 G)。
        // 借表的等级读技能簿(学会的等级),不看快捷格:这里 S30 没有快捷槽,S31 照样放得出,取 S30 的 3 级。
        var rows = new List<OnlineSkillRow>
        {
            new OnlineSkillRow(AttackSkillData.S58Id, 2, 0), new OnlineSkillRow(AttackSkillData.S33Id, 2, 1),
            new OnlineSkillRow(AttackSkillData.S30Id, 3, 3), new OnlineSkillRow(AttackSkillData.S31Id, 1, 4),
        };
        var sync = new OnlineSkillSyncData(0, 0, rows, new[] { AttackSkillData.S58Id, AttackSkillData.S33Id, 0, 0, AttackSkillData.S31Id }, null);
        using var rig = AttackRig.Create(2, 0, new[] { 900 }, sync: sync);
        Assert.DoesNotContain(rig.S.Skills.Slots, slot => slot.SkillId == AttackSkillData.S30Id);          // S30 不在快捷栏上
        Assert.Equal(3, rig.Slot31.TableLevel);
        Assert.False(rig.Slot31.TableMissing);
        SkillTimeline t = rig.Cast(SkillKeys.G, steps: 60);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(17, t.EndStep);                                         // S30 第 3 级的变速 1.40:离开步号 17
    }

    // ------------------------------------------------------------------ 会话:命中几何、不位移

    [Fact]
    public void OnlyTheMonstersInTheBodyBoxAheadOfTheHeroAreHitAndEachOnlyOnceAndNoObjectIsSpawned()
    {
        // 与 S30 同一个攻击框(攻击信息 1):身前约 [320, 380],怪物受击框两侧各约 20:340 / 380 在内;200 在背后,560 在更远处
        using var rig = AttackRig.Create(2, 0, new[] { 200, 340, 380, 560 }, learnS30: true, learnS31: true);
        SkillTimeline t = rig.Cast(SkillKeys.G, steps: 40);
        Assert.Equal(new[] { 340, 380 }, rig.HitMonsterXs());
        Assert.Equal((2, 0, 0), (t.Hits, t.ObjectHits, t.Spawned));
    }

    [Theory]
    [InlineData(false, 0, false)]       // 朝右、没按、没人可打
    [InlineData(false, 1, false)]       // 朝右、按右(S30 在这种按法下会前冲)
    [InlineData(false, -1, false)]      // 朝右、按左(反着按)
    [InlineData(true, 0, false)]
    [InlineData(true, -1, false)]       // 朝左、按左
    [InlineData(true, 1, false)]        // 朝左、按右(反着按)
    [InlineData(false, 1, true)]        // 打得到人时同样不位移(命中后的保持阶段也不动位置)
    [InlineData(true, -1, true)]
    public void TheHeroNeverMovesDuringS31EvenWithTheForwardKeyHeldWhileS30InTheSameWorldDoesLunge(bool facingLeft, int heldDirection, bool monsterInRange)
    {
        int monsterX = monsterInRange ? (facingLeft ? 260 : 350) : (facingLeft ? 20 : 900);
        using var rig = AttackRig.Create(2, 0, new[] { monsterX }, learnS30: true, learnS31: true, map: GunnerLookWorld.WalkableMap());
        if (facingLeft)
        {
            rig.Tick(dirX: -1);
            rig.Idle(5);
        }
        double x = rig.Hero.X;
        double y = rig.Hero.Y;
        for (int i = 0; i < 25; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.G : SkillKeys.None, dirX: i == 0 ? heldDirection : 0);
            Assert.Equal(x, rig.Hero.X, 9);                                  // 水平从不动
            Assert.Equal(y, rig.Hero.Y);
        }
        rig.RunUntil(() => rig.Hero.Motion != HeroMotion.Skill, 200);
        Assert.Equal(x, rig.Hero.X, 9);

        // 对照:同一个世界里 S30 在同样的按法下(按着朝向一侧的方向键)往前冲 22.5 像素,反着按或没按则不动
        // (没有对照的话,"不动"也可能只是这张图走不动、或者这条输入压根没生效)
        rig.Idle(5);
        double before = rig.Hero.X;
        rig.Tick(SkillKeys.F, dirX: heldDirection);
        rig.Idle(25);
        bool forwardHeld = heldDirection == (facingLeft ? -1 : 1);
        Assert.Equal(before + (forwardHeld ? 22.5 * heldDirection : 0.0), rig.Hero.X, 9);
    }
}
