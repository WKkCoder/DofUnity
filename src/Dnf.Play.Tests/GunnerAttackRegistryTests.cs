using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a 的登记表:默认表里枪手系两个职业各登记哪些主动技能第一批配方、取消类别、职业作用域(别的职业与剑魂的查表不受影响)、
/// 配方的形状(动作与攻击信息下标、列号、帧号、像素立即数、保持规则、未接线项),以及 <see cref="SkillRecipes.WithJobScoped"/> 对普通配方的合并规则。
/// 技能号一律从登记表里按匿名号取(<see cref="JobRecipeEntry.Label"/>),测试里不出现真实的 (职业, 技能号);自造登记用的技能号都是虚构的。
/// </summary>
public class GunnerAttackRegistryTests
{
    private static readonly SkillRecipes Registry = SkillRecipes.Default;

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static JobRecipeEntry Entry(int job, string label)
    {
        return Registry.AllJobRecipes.Single(e => e.Job == job && e.Label == label);
    }

    // ------------------------------------------------------------------ 登记集合

    [Fact]
    public void TheDefaultRegistryHoldsExactlyS30S31S33AndS58ForEachGunnerJob()
    {
        // M5b-1 起每个枪手职业多登记一条 S31(旧值:三条、共 6 条;新值:四条、共 8 条——字面集合,多一条或少一条都红)
        var actual = Registry.AllJobRecipes.Select(e => (e.Job, e.Label)).OrderBy(x => x.Job).ThenBy(x => x.Label, StringComparer.Ordinal).ToArray();
        var expected = new[]
        {
            (JobCombatProfile.GunnerJob, "S30"), (JobCombatProfile.GunnerJob, "S31"), (JobCombatProfile.GunnerJob, "S33"), (JobCombatProfile.GunnerJob, "S58"),
            (JobCombatProfile.FemaleGunnerJob, "S30"), (JobCombatProfile.FemaleGunnerJob, "S31"), (JobCombatProfile.FemaleGunnerJob, "S33"), (JobCombatProfile.FemaleGunnerJob, "S58"),
        };
        Assert.Equal(expected, actual);
        Assert.Equal(8, Registry.JobRecipeCount);
    }

    [Fact]
    public void TheGunnerJobNumbersAreTheEngineConstants()
    {
        Assert.Equal(2, JobCombatProfile.GunnerJob);
        Assert.Equal(5, JobCombatProfile.FemaleGunnerJob);
    }

    [Fact]
    public void EveryEntryIsRegisteredAsUnconditionalAndTheRecipeCarriesItsOwnSkillId()
    {
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            Assert.Equal(GunnerShotCancelClass.Unconditional, e.ShotCancel);
            Assert.False(string.IsNullOrEmpty(e.Label));
            Assert.True(e.Recipe.SkillId > 0);
            Assert.Equal(GunnerShotCancelClass.Unconditional, Registry.ShotCancelOf(e.Job, e.Recipe.SkillId));
            Assert.Same(e.Recipe, Registry.Find(e.Job, e.Recipe.SkillId));
        }
    }

    [Fact]
    public void BothGunnerJobsShareTheLocalSkillIdsAndTheIdsDifferAcrossLabels()
    {
        foreach (string label in new[] { "S58", "S33", "S30", "S31" })
        {
            Assert.Equal(Entry(JobCombatProfile.GunnerJob, label).Recipe.SkillId, Entry(JobCombatProfile.FemaleGunnerJob, label).Recipe.SkillId);
        }
        int[] ids =
        {
            Entry(JobCombatProfile.GunnerJob, "S58").Recipe.SkillId, Entry(JobCombatProfile.GunnerJob, "S33").Recipe.SkillId,
            Entry(JobCombatProfile.GunnerJob, "S30").Recipe.SkillId, Entry(JobCombatProfile.GunnerJob, "S31").Recipe.SkillId,
        };
        Assert.Equal(4, ids.Distinct().Count());
    }

    [Fact]
    public void TheFourSkillsOfAJobCannotBeMistakenForEachOther()
    {
        foreach (int job in GunnerJobs)
        {
            var recipes = new List<SkillRecipe>();
            foreach (string label in new[] { "S58", "S33", "S30", "S31" })
            {
                SkillRecipe own = Entry(job, label).Recipe;
                Assert.Same(own, Registry.Find(job, own.SkillId));
                recipes.Add(Registry.Find(job, own.SkillId));
            }
            Assert.Equal(4, recipes.Distinct().Count());
        }
    }

    // ------------------------------------------------------------------ 职业作用域

    [Fact]
    public void OtherJobsAndTheSwordsmanSeeNoneOfTheNewRegistrations()
    {
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            int id = e.Recipe.SkillId;
            foreach (int other in new[] { -1, 0, 1, 3, 4, 6, 7, 8, 9, 10 })
            {
                Assert.NotSame(e.Recipe, Registry.Find(other, id));
                Assert.Equal(GunnerShotCancelClass.None, Registry.ShotCancelOf(other, id));
            }
        }
    }

    [Fact]
    public void TheNonScopedAndSwordsmanLookupsStayTheBaseTable()
    {
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            int id = e.Recipe.SkillId;
            Assert.NotSame(e.Recipe, Registry.Find(id));                  // 无职业的旧入口不会拿到枪手的配方
            Assert.Same(Registry.Find(id), Registry.Find(0, id));         // 剑魂按旧规则回退到基础表(有就是同一个对象,没有两边都是 null)
        }
    }

    [Fact]
    public void AGunnerJobStillHasNoRecipeForAnIdNobodyRegistered()
    {
        foreach (int job in GunnerJobs)
        {
            Assert.Null(Registry.Find(job, 987654));
            Assert.Equal(GunnerShotCancelClass.None, Registry.ShotCancelOf(job, 987654));
        }
    }

    [Fact]
    public void TheRegistrationsAreVisibleThroughTheJobScopedLookupOfTheirOwnJobOnly()
    {
        int s58 = Entry(JobCombatProfile.GunnerJob, "S58").Recipe.SkillId;
        Assert.NotNull(Registry.Find(JobCombatProfile.GunnerJob, s58));
        Assert.NotNull(Registry.Find(JobCombatProfile.FemaleGunnerJob, s58));
        Assert.NotSame(Registry.Find(JobCombatProfile.GunnerJob, s58), Registry.Find(JobCombatProfile.FemaleGunnerJob, s58));    // 两个职业各一份对象(S58 的高度不同)
    }

    // ------------------------------------------------------------------ 配方形状

    [Fact]
    public void S58IsOneStageThatAimsNothingAtTheBodyAndDropsOneObjectAtFrameThree()
    {
        foreach (int job in GunnerJobs)
        {
            SkillRecipe r = Entry(job, "S58").Recipe;
            SkillStageSpec stage = Assert.Single(r.Stages);
            Assert.Equal(35, stage.MotionIndex);
            Assert.Equal(-1, stage.AttackInfoIndex);                // 身体不打人
            Assert.Equal(-1, stage.DamageRateColumn);
            Assert.Equal(-1, stage.DamageFixedColumn);
            Assert.Equal(-1, stage.EffectIndex);                    // 特效这一版不做
            Assert.Equal(0, stage.EffectFrame);                     // 没有特效,帧号也是缺省的 0(只落在登记形状里,行为上看不出,这里钉的是登记值)
            Assert.Equal(-1, r.SlideSpeedIndex);                    // 不滑行
            Assert.Equal(-1, r.SlideAccelIndex);
            Assert.Equal(-1, r.ForwardSpeedIndex);
            Assert.Equal(-1, r.ForwardAccelIndex);
            Assert.False(r.SlideFollowsHeldDirection);              // 起滑不读按住的方向键(没有滑行数据,行为上无差别,这里钉的是登记值)
            Assert.Null(r.Hop);
            Assert.Null(r.Dive);
            Assert.Null(r.JumpAttack);
            Assert.False(r.AutoChain);
            Assert.Equal(1, r.ChainFromFrame);                      // 单段没有下一段,接段起点不起行为作用(HeroSkills 先判有没有下一段);这里钉的是登记值

            SkillObjectSpec o = Assert.Single(r.Objects);
            Assert.Equal(0, o.Stage);
            Assert.Equal(3, o.Frame);
            Assert.Equal(65, o.ForwardX);
            Assert.Equal(0, o.OffsetY);
            Assert.Equal(0, o.DamageRateColumn);
            Assert.Equal(SkillObjectSpec.NoColumn, o.DamageFixedColumn);
            Assert.False(o.OnLanding);
        }
    }

    [Fact]
    public void S58HoldsFromTheStartOfFrameThreeByTheRecoveryStaticItemAndTakesItsRateFromTheGunPlan()
    {
        foreach (int job in GunnerJobs)
        {
            SkillRecipe r = Entry(job, "S58").Recipe;
            SkillStageHold hold = Assert.Single(r.BodyHit.Holds);
            Assert.Equal(0, hold.Stage);
            Assert.Equal(SkillHoldKind.FromFrameStart, hold.Kind);
            Assert.Equal(0, hold.StaticIndex);
            Assert.Equal(3, hold.Frame);
            Assert.Equal(SkillRateKind.SwingPermille, r.RateSource.Kind);
        }
    }

    [Fact]
    public void S58ObjectHeightFollowsTheGenderAndTheTwoRegistrationsDifferInNothingElse()
    {
        SkillRecipe male = Entry(JobCombatProfile.GunnerJob, "S58").Recipe;
        SkillRecipe female = Entry(JobCombatProfile.FemaleGunnerJob, "S58").Recipe;
        Assert.Equal(115, male.Objects[0].OffsetZ);
        Assert.Equal(94, female.Objects[0].OffsetZ);
        Assert.Equal(male.Objects[0].ObjectId, female.Objects[0].ObjectId);                      // 同一个被动对象
        Assert.Equal(Shape(male, includeHeight: false), Shape(female, includeHeight: false));
        Assert.NotEqual(Shape(male, includeHeight: true), Shape(female, includeHeight: true));
    }

    [Fact]
    public void S58FactoryPassesTheIdsThroughAndPicksTheHeightByTheGenderFlag()
    {
        SkillRecipe male = SkillRecipes.GunnerAttackS58(900201, 900202, false);
        SkillRecipe female = SkillRecipes.GunnerAttackS58(900201, 900202, true);
        Assert.Equal(900201, male.SkillId);
        Assert.Equal(900202, male.Objects[0].ObjectId);
        Assert.Equal(900202, female.Objects[0].ObjectId);
        Assert.Equal(GunnerAttackRules.S58HeightMale, male.Objects[0].OffsetZ);
        Assert.Equal(GunnerAttackRules.S58HeightFemale, female.Objects[0].OffsetZ);
    }

    [Fact]
    public void S58ListsExactlyTheFourUnwiredItems()
    {
        foreach (int job in GunnerJobs)
        {
            var items = Entry(job, "S58").Recipe.UnwiredColumns;
            Assert.Equal(4, items.Count);
            Assert.Equal((false, 1, UnwiredCategory.StiffnessRatio), (items[0].IsStatic, items[0].Index, items[0].Category));
            Assert.Equal((true, 1, UnwiredCategory.ObjectParam), (items[1].IsStatic, items[1].Index, items[1].Category));
            Assert.Equal((true, 2, UnwiredCategory.ObjectParam), (items[2].IsStatic, items[2].Index, items[2].Category));
            Assert.Equal((true, 3, UnwiredCategory.ObjectHitCap), (items[3].IsStatic, items[3].Index, items[3].Category));
        }
    }

    [Fact]
    public void S33IsOneBodyHitStageWithItsOwnAttackInfoTwoDamageColumnsAndNoObject()
    {
        foreach (int job in GunnerJobs)
        {
            SkillRecipe r = Entry(job, "S33").Recipe;
            SkillStageSpec stage = Assert.Single(r.Stages);
            Assert.Equal(14, stage.MotionIndex);
            Assert.Equal(3, stage.AttackInfoIndex);
            Assert.Equal(6, stage.DamageRateColumn);
            Assert.Equal(0, stage.DamageFixedColumn);
            Assert.False(stage.Slides);
            Assert.Equal(-1, stage.EffectIndex);
            Assert.Equal(0, stage.EffectFrame);
            Assert.Empty(r.Objects);
            Assert.Equal(int.MaxValue, r.ChainFromFrame);           // 再按自己的键不接段
            Assert.Equal(-1, r.SlideSpeedIndex);
            Assert.Equal(-1, r.SlideAccelIndex);                    // 四个滑行下标都钉(S58、S30 的形状测试早就四个都钉,这里原先只钉了两个速度下标)
            Assert.Equal(-1, r.ForwardSpeedIndex);
            Assert.Equal(-1, r.ForwardAccelIndex);
            Assert.False(r.SlideFollowsHeldDirection);
            Assert.Equal(SkillRateKind.LevelColumn, r.RateSource.Kind);
            Assert.Equal(1, r.RateSource.Column);
            Assert.True(r.BodyHit == null || r.BodyHit.Holds.Count == 0);
        }
    }

    [Fact]
    public void S33ListsExactlyTheFourUnwiredItemsAndBothJobsGetTheSameRecipeShape()
    {
        foreach (int job in GunnerJobs)
        {
            var items = Entry(job, "S33").Recipe.UnwiredColumns;
            Assert.Equal(4, items.Count);
            Assert.Equal((false, 2, UnwiredCategory.StunChance), (items[0].IsStatic, items[0].Index, items[0].Category));
            Assert.Equal((false, 3, UnwiredCategory.StunLevel), (items[1].IsStatic, items[1].Index, items[1].Category));
            Assert.Equal((false, 4, UnwiredCategory.StunDuration), (items[2].IsStatic, items[2].Index, items[2].Category));
            Assert.Equal((false, 5, UnwiredCategory.KnockbackRatio), (items[3].IsStatic, items[3].Index, items[3].Category));
        }
        Assert.Equal(Shape(Entry(JobCombatProfile.GunnerJob, "S33").Recipe, true), Shape(Entry(JobCombatProfile.FemaleGunnerJob, "S33").Recipe, true));
    }

    [Fact]
    public void S30IsOneBodyHitStageLikeS33ButWithItsOwnIndicesAndColumns()
    {
        foreach (int job in GunnerJobs)
        {
            SkillRecipe r = Entry(job, "S30").Recipe;
            SkillStageSpec stage = Assert.Single(r.Stages);
            Assert.Equal(11, stage.MotionIndex);
            Assert.Equal(1, stage.AttackInfoIndex);
            Assert.Equal(0, stage.DamageRateColumn);
            Assert.Equal(3, stage.DamageFixedColumn);
            Assert.False(stage.Slides);                             // 前冲不走通用起滑:它是配方上的帧触发前冲(BodyHit.FrameLunges,字面值在 GunnerAttackLungeRulesTests 里钉),不是这一段的起滑
            Assert.Equal(-1, stage.EffectIndex);
            Assert.Equal(0, stage.EffectFrame);
            Assert.Empty(r.Objects);                                // 不放对象
            Assert.Equal(int.MaxValue, r.ChainFromFrame);           // 再按自己的键不接段
            Assert.Equal(-1, r.SlideSpeedIndex);
            Assert.Equal(-1, r.SlideAccelIndex);
            Assert.Equal(-1, r.ForwardSpeedIndex);
            Assert.Equal(-1, r.ForwardAccelIndex);
            Assert.False(r.SlideFollowsHeldDirection);
            Assert.Equal(SkillRateKind.LevelColumn, r.RateSource.Kind);
            Assert.Equal(1, r.RateSource.Column);
            Assert.True(r.BodyHit == null || r.BodyHit.Holds.Count == 0);
        }
    }

    [Fact]
    public void S30ListsExactlyTheOneReservedColumnAndBothJobsGetTheSameRecipeShape()
    {
        foreach (int job in GunnerJobs)
        {
            var items = Entry(job, "S30").Recipe.UnwiredColumns;
            var only = Assert.Single(items);
            Assert.Equal((false, 2, UnwiredCategory.ReservedColumn), (only.IsStatic, only.Index, only.Category));
        }
        Assert.Equal(Shape(Entry(JobCombatProfile.GunnerJob, "S30").Recipe, true), Shape(Entry(JobCombatProfile.FemaleGunnerJob, "S30").Recipe, true));
    }

    [Fact]
    public void S30AndS33AreTwinsByConstructionButNeverTheSameRecipe()
    {
        // 同形(单段、身体命中、变速取第 1 列、无对象、不滑行),下标与列各自独立:换掉任何一个常量都会让这条红
        foreach (int job in GunnerJobs)
        {
            SkillStageSpec a = Entry(job, "S30").Recipe.Stages[0];
            SkillStageSpec b = Entry(job, "S33").Recipe.Stages[0];
            Assert.NotEqual(a.MotionIndex, b.MotionIndex);
            Assert.NotEqual(a.AttackInfoIndex, b.AttackInfoIndex);
            Assert.NotEqual(a.DamageRateColumn, b.DamageRateColumn);
            Assert.NotEqual(a.DamageFixedColumn, b.DamageFixedColumn);
            Assert.Equal(Entry(job, "S33").Recipe.RateSource.Column, Entry(job, "S30").Recipe.RateSource.Column);
            Assert.NotEqual(Entry(job, "S33").Recipe.SkillId, Entry(job, "S30").Recipe.SkillId);
        }
    }

    [Fact]
    public void S30FactoryPassesTheIdThroughAndUsesTheEngineConstants()
    {
        SkillRecipe r = SkillRecipes.GunnerAttackS30(900501);
        Assert.Equal(900501, r.SkillId);
        SkillStageSpec stage = Assert.Single(r.Stages);
        Assert.Equal((GunnerAttackRules.S30MotionIndex, GunnerAttackRules.S30AttackInfoIndex, GunnerAttackRules.S30DamageRateColumn, GunnerAttackRules.S30DamageFixedColumn),
            (stage.MotionIndex, stage.AttackInfoIndex, stage.DamageRateColumn, stage.DamageFixedColumn));
        Assert.Equal(GunnerAttackRules.S30RateColumn, r.RateSource.Column);
        Assert.Equal(GunnerAttackRules.S30ReservedColumn, r.UnwiredColumns[0].Index);
    }

    [Fact]
    public void NeitherRecipeIsMarkedForTheMultiHitPassiveOrChainRulesOfOtherFamilies()
    {
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            Assert.Equal(0, e.Recipe.MultiHitPassiveSkillId);
            Assert.False(e.Recipe.ForwardReplacesBase);
            Assert.Empty(e.Recipe.PassivePowerLinks);
            Assert.True(e.Recipe.BodyHit == null || (e.Recipe.BodyHit.Chains.Count == 0 && e.Recipe.BodyHit.Rearms.Count == 0));
        }
    }

    // ------------------------------------------------------------------ 合并规则(WithJobScoped 对普通配方)

    private static JobRecipeEntry Fake(int job, int id, string label, GunnerShotCancelClass cancel = GunnerShotCancelClass.None)
    {
        return new JobRecipeEntry(job, SkillRecipes.GunnerAttackS33(id), label, cancel);
    }

    [Fact]
    public void AddingEntriesDoesNotTouchTheOriginalRegistry()
    {
        int before = Registry.JobRecipeCount;
        SkillRecipes grown = Registry.WithJobScoped(jobRecipes: new[] { Fake(2, 900301, "X1") });
        Assert.Equal(before + 1, grown.JobRecipeCount);
        Assert.Equal(before, Registry.JobRecipeCount);
        Assert.Null(Registry.Find(2, 900301));
        Assert.NotNull(grown.Find(2, 900301));
    }

    [Fact]
    public void ALaterEntryForTheSameJobAndSkillReplacesTheEarlierOneAndMovesToTheEnd()
    {
        JobRecipeEntry first = Fake(2, 900301, "X1", GunnerShotCancelClass.Unconditional);
        JobRecipeEntry second = Fake(2, 900301, "X2", GunnerShotCancelClass.None);
        JobRecipeEntry other = Fake(2, 900302, "X3");
        SkillRecipes grown = Registry.WithJobScoped(jobRecipes: new[] { first, other, second });

        Assert.Equal(Registry.JobRecipeCount + 2, grown.JobRecipeCount);
        Assert.Same(second.Recipe, grown.Find(2, 900301));
        Assert.Equal(GunnerShotCancelClass.None, grown.ShotCancelOf(2, 900301));          // 后一条的类别生效
        Assert.DoesNotContain(grown.AllJobRecipes, e => e.Label == "X1");
        string[] tail = grown.AllJobRecipes.Skip(Registry.JobRecipeCount).Select(e => e.Label).ToArray();
        Assert.Equal(new[] { "X3", "X2" }, tail);                                        // 被顶掉的那条先移除,新的追加在末尾
        Assert.Equal(Registry.AllJobRecipes.Select(e => e.Label), grown.AllJobRecipes.Take(Registry.JobRecipeCount).Select(e => e.Label));   // 原有条目的顺序不变
    }

    [Fact]
    public void TheSameSkillIdUnderAnotherJobIsAnIndependentRegistration()
    {
        SkillRecipes grown = Registry.WithJobScoped(jobRecipes: new[]
        {
            Fake(2, 900301, "X1", GunnerShotCancelClass.Unconditional),
            Fake(5, 900301, "X2", GunnerShotCancelClass.Dedicated),
        });
        Assert.Equal(Registry.JobRecipeCount + 2, grown.JobRecipeCount);
        Assert.Equal(GunnerShotCancelClass.Unconditional, grown.ShotCancelOf(2, 900301));
        Assert.Equal(GunnerShotCancelClass.Dedicated, grown.ShotCancelOf(5, 900301));
        Assert.Equal(GunnerShotCancelClass.None, grown.ShotCancelOf(0, 900301));
        Assert.Null(grown.Find(0, 900301));
        Assert.Null(grown.Find(3, 900301));
    }

    [Fact]
    public void AJobScopedRegistrationOfTheFirstJobWinsOverTheBaseTableEntryOfTheSameSkill()
    {
        SkillRecipe baseRecipe = Registry.All.First();
        JobRecipeEntry scoped = Fake(0, baseRecipe.SkillId, "X1", GunnerShotCancelClass.Unconditional);
        SkillRecipes grown = Registry.WithJobScoped(jobRecipes: new[] { scoped });

        Assert.Same(scoped.Recipe, grown.Find(0, baseRecipe.SkillId));      // 职业作用域的登记先于"首职业回退到基础表"的旧规则
        Assert.Same(baseRecipe, grown.Find(baseRecipe.SkillId));            // 无职业的旧入口还是基础表
        Assert.Same(baseRecipe, Registry.Find(0, baseRecipe.SkillId));      // 原表没动:首职业照旧回退到基础表
        Assert.Null(grown.Find(2, baseRecipe.SkillId));                     // 别的职业只看自己的作用域登记
    }

    [Fact]
    public void ARegistryBuiltWithoutJobScopedRecipesCountsNoneListsNoneAndOnlyFallsBackToTheBaseTable()
    {
        SkillRecipe plain = SkillRecipes.GunnerAttackS33(900501);
        var bare = new SkillRecipes(new[] { plain });
        Assert.Equal(0, bare.JobRecipeCount);
        Assert.Empty(bare.AllJobRecipes);
        Assert.Same(plain, bare.Find(0, 900501));                            // 首职业回退到基础表
        Assert.Null(bare.Find(2, 900501));                                   // 别的职业没有作用域登记就什么也查不到
        Assert.Equal(GunnerShotCancelClass.None, bare.ShotCancelOf(2, 900501));
    }

    [Fact]
    public void EntriesRegisteredEarlierStayRegisteredAfterALaterRegistrationAddsMore()
    {
        JobRecipeEntry first = Fake(2, 900301, "X1", GunnerShotCancelClass.Unconditional);
        JobRecipeEntry second = Fake(5, 900302, "X2", GunnerShotCancelClass.Dedicated);
        SkillRecipes once = Registry.WithJobScoped(jobRecipes: new[] { first });
        SkillRecipes twice = once.WithJobScoped(jobRecipes: new[] { second });

        Assert.Equal(Registry.JobRecipeCount + 2, twice.JobRecipeCount);
        Assert.Same(first.Recipe, twice.Find(2, 900301));
        Assert.Same(second.Recipe, twice.Find(5, 900302));
        Assert.Equal(GunnerShotCancelClass.Unconditional, twice.ShotCancelOf(2, 900301));
        Assert.Equal(GunnerShotCancelClass.Dedicated, twice.ShotCancelOf(5, 900302));
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)                 // 默认表里的条目也都还在
        {
            Assert.Same(e.Recipe, twice.Find(e.Job, e.Recipe.SkillId));
            Assert.Equal(GunnerShotCancelClass.Unconditional, twice.ShotCancelOf(e.Job, e.Recipe.SkillId));
        }
        Assert.Equal(Registry.JobRecipeCount + 1, once.JobRecipeCount);      // 第一次登记的结果没被第二次改动
        Assert.Null(once.Find(5, 900302));
    }

    [Fact]
    public void ANullEntryIsRejectedAndNullInputsAreIgnored()
    {
        Assert.Throws<ArgumentException>(() => Registry.WithJobScoped(jobRecipes: new JobRecipeEntry[] { null }));
        SkillRecipes same = Registry.WithJobScoped();
        Assert.Equal(Registry.JobRecipeCount, same.JobRecipeCount);
        Assert.Equal(Registry.JobBuffCount, same.JobBuffCount);
        Assert.Equal(Registry.JobThrowCount, same.JobThrowCount);
        Assert.Equal(Registry.JobGuardCount, same.JobGuardCount);
    }

    [Fact]
    public void AddingRecipesLeavesTheOtherScopedTablesAlone()
    {
        SkillRecipes grown = Registry.WithJobScoped(jobRecipes: new[] { Fake(2, 900301, "X1") });
        Assert.Equal(Registry.JobBuffCount, grown.JobBuffCount);
        Assert.Equal(Registry.JobThrowCount, grown.JobThrowCount);
        Assert.Equal(Registry.JobGuardCount, grown.JobGuardCount);
    }

    [Fact]
    public void AnEntryNeedsAJobAtLeastZeroARecipeAndALabel()
    {
        SkillRecipe recipe = SkillRecipes.GunnerAttackS33(900401);
        Assert.Throws<ArgumentOutOfRangeException>(() => new JobRecipeEntry(-1, recipe, "X"));
        Assert.Throws<ArgumentNullException>(() => new JobRecipeEntry(2, null, "X"));
        Assert.Throws<ArgumentNullException>(() => new JobRecipeEntry(2, recipe, null));
        Assert.Equal(GunnerShotCancelClass.None, new JobRecipeEntry(0, recipe, "X").ShotCancel);       // 职业 0 合法,类别缺省 None
    }

    // ------------------------------------------------------------------ 工具

    /// <summary>把配方里与"形状"有关的字段拼成一个字符串,用来比两条登记是否只差指定的字段。</summary>
    private static string Shape(SkillRecipe r, bool includeHeight)
    {
        var parts = new List<string>
        {
            "id=" + r.SkillId,
            "stages=" + string.Join("|", r.Stages.Select(s => $"{s.MotionIndex},{s.AttackInfoIndex},{s.DamageRateColumn},{s.DamageFixedColumn},{s.EffectIndex},{s.Slides}")),
            "objects=" + string.Join("|", r.Objects.Select(o => $"{o.ObjectId},{o.Stage},{o.Frame},{o.DamageRateColumn},{o.DamageFixedColumn},{o.ForwardX},{o.OffsetY}" + (includeHeight ? "," + o.OffsetZ : ""))),
            "slide=" + r.SlideSpeedIndex + "," + r.SlideAccelIndex + "," + r.ForwardSpeedIndex + "," + r.ForwardAccelIndex,
            "chain=" + r.ChainFromFrame,
            "rate=" + r.RateSource.Kind + "," + r.RateSource.Column,
            "holds=" + (r.BodyHit == null ? "-" : string.Join("|", r.BodyHit.Holds.Select(h => $"{h.Stage},{h.Kind},{h.StaticIndex},{h.Frame}"))),
            "unwired=" + string.Join("|", r.UnwiredColumns.Select(u => $"{u.IsStatic},{u.Index},{u.Category}")),
        };
        return string.Join(";", parts);
    }
}
