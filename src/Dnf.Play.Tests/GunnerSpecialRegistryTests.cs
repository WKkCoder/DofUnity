using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 的登记表(第五类作用域登记 <see cref="JobShotEntry"/>):默认表里枪手系两个职业各登记哪些单发特殊射击技能、取消类别、职业作用域(别的职业与剑魂的查表不受影响)、
/// 规格的形状(列号、静态数据下标、收尾方式、别名、未接线项),以及 <see cref="SkillRecipes.WithJobScoped"/> 对第五类的合并规则。
/// 技能号一律从登记表里按匿名号取(<see cref="JobShotEntry.Label"/>),测试里不出现真实的 (职业, 技能号);自造登记用的技能号都是虚构的。
/// </summary>
public class GunnerSpecialRegistryTests
{
    private static readonly SkillRecipes Registry = SkillRecipes.Default;

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>登记了的匿名号与它们的取消类别(登记表的字面期望;改登记就要有意识地改这里)。</summary>
    private static readonly (string Label, GunnerShotCancelClass Cancel)[] Expected =
    {
        ("S46", GunnerShotCancelClass.Unconditional),
        ("S49", GunnerShotCancelClass.Unconditional),
        ("S48", GunnerShotCancelClass.ConditionalOnObject),
        ("S47", GunnerShotCancelClass.Unconditional),
    };

    private static JobShotEntry Entry(int job, string label)
    {
        return Registry.AllJobShots.Single(e => e.Job == job && e.Label == label);
    }

    // ------------------------------------------------------------------ 登记集合

    [Fact]
    public void TheDefaultRegistryHoldsExactlyTheExpectedShotsForEachGunnerJob()
    {
        var actual = Registry.AllJobShots.Select(e => (e.Job, e.Label)).OrderBy(x => x.Job).ThenBy(x => x.Label, StringComparer.Ordinal).ToArray();
        var expected = GunnerJobs.OrderBy(j => j).SelectMany(j => Expected.Select(x => (j, x.Label)).OrderBy(x => x.Label, StringComparer.Ordinal)).ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal(GunnerJobs.Length * Expected.Length, Registry.JobShotCount);
        Assert.Equal(Registry.JobShotCount, Registry.AllJobShots.Count);
    }

    [Fact]
    public void TheShotTableIsPinnedAsALiteralSetOfLabelsAndJobs()
    {
        // 字面集合:登记表被悄悄删去一项(或多登记一项)时,数据驱动的循环会跟着缩水,这里不会
        var set = new HashSet<(int, string)>(Registry.AllJobShots.Select(e => (e.Job, e.Label)));
        Assert.True(set.SetEquals(new HashSet<(int, string)>
        {
            (2, "S46"), (2, "S49"), (2, "S48"), (2, "S47"), (5, "S46"), (5, "S49"), (5, "S48"), (5, "S47"),
        }));
        Assert.Equal(2, JobCombatProfile.GunnerJob);
        Assert.Equal(5, JobCombatProfile.FemaleGunnerJob);
    }

    [Fact]
    public void EveryEntryCarriesItsLabelsCancelClassAndItsSkillIdFindsTheSameSpec()
    {
        foreach (int job in GunnerJobs)
        {
            foreach ((string label, GunnerShotCancelClass cancel) in Expected)
            {
                JobShotEntry e = Entry(job, label);
                Assert.Equal(cancel, e.ShotCancel);
                Assert.True(e.Spec.SkillId > 0);
                Assert.Equal(cancel, Registry.ShotCancelOf(job, e.Spec.SkillId));
                Assert.Same(e.Spec, Registry.FindShot(job, e.Spec.SkillId));
            }
        }
    }

    [Fact]
    public void BothGunnerJobsShareTheLocalSkillIdsAndTheIdsDifferAcrossLabels()
    {
        foreach ((string label, _) in Expected)
        {
            Assert.Equal(Entry(JobCombatProfile.GunnerJob, label).Spec.SkillId, Entry(JobCombatProfile.FemaleGunnerJob, label).Spec.SkillId);
        }
        int[] ids = Expected.Select(x => Entry(JobCombatProfile.GunnerJob, x.Label).Spec.SkillId).ToArray();
        Assert.Equal(Expected.Length, ids.Distinct().Count());
        // 夹具的技能列表两个职业共用一份,所以(职业 2 的号 == 职业 5 的号)必须保持
        Assert.Equal(Registry.AllJobShots.Where(e => e.Job == 2).Select(e => (e.Label, e.Spec.SkillId)).OrderBy(x => x.Label, StringComparer.Ordinal),
            Registry.AllJobShots.Where(e => e.Job == 5).Select(e => (e.Label, e.Spec.SkillId)).OrderBy(x => x.Label, StringComparer.Ordinal));
    }

    [Fact]
    public void TheShotsOfAJobCannotBeMistakenForEachOther()
    {
        foreach (int job in GunnerJobs)
        {
            var specs = new List<GunnerSpecialShotSpec>();
            foreach ((string label, _) in Expected)
            {
                GunnerSpecialShotSpec own = Entry(job, label).Spec;
                Assert.Same(own, Registry.FindShot(job, own.SkillId));
                specs.Add(Registry.FindShot(job, own.SkillId));
            }
            Assert.Equal(Expected.Length, specs.Distinct().Count());
        }
    }

    [Fact]
    public void TheTwoJobsHoldTheirOwnSpecObjectsWithTheSameShape()
    {
        foreach ((string label, _) in Expected)
        {
            GunnerSpecialShotSpec male = Entry(JobCombatProfile.GunnerJob, label).Spec;
            GunnerSpecialShotSpec female = Entry(JobCombatProfile.FemaleGunnerJob, label).Spec;
            Assert.NotSame(male, female);
            Assert.Equal(ShapeOf(male), ShapeOf(female));
        }
    }

    // ------------------------------------------------------------------ 职业作用域与别的表

    [Fact]
    public void OtherJobsAndTheSwordsmanSeeNoneOfTheShotRegistrations()
    {
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            int id = e.Spec.SkillId;
            foreach (int other in new[] { -1, 0, 1, 3, 4, 6, 7, 8, 9, 10 })
            {
                Assert.Null(Registry.FindShot(other, id));
                Assert.Equal(GunnerShotCancelClass.None, Registry.ShotCancelOf(other, id));
            }
        }
    }

    [Fact]
    public void AGunnerJobStillHasNoShotForAnIdNobodyRegistered()
    {
        foreach (int job in GunnerJobs)
        {
            foreach (int id in new[] { 987654, 0, -1, int.MaxValue })
            {
                Assert.Null(Registry.FindShot(job, id));
                Assert.Equal(GunnerShotCancelClass.None, Registry.ShotCancelOf(job, id));
            }
        }
    }

    [Fact]
    public void TheShotIdsAreNotRegisteredInAnyOtherScopedTable()
    {
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            int job = e.Job;
            int id = e.Spec.SkillId;
            Assert.Null(Registry.Find(job, id));
            Assert.Null(Registry.FindGuard(job, id));
            Assert.Null(Registry.FindThrow(job, id));
            Assert.Null(Registry.FindClassBuff(job, id));
            Assert.DoesNotContain(Registry.AllJobRecipes, r => r.Job == job && r.Recipe.SkillId == id);
            Assert.DoesNotContain(Registry.AllJobBuffs, r => r.Job == job && r.Recipe.SkillId == id);
            Assert.DoesNotContain(Registry.AllJobGuards, r => r.Job == job && r.Recipe.SkillId == id);
            Assert.DoesNotContain(Registry.AllJobThrows, r => r.Job == job && r.Recipe.SkillId == id);
        }
    }

    [Fact]
    public void NoScopedTableLeaksItsEntriesIntoTheShotLookup()
    {
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            Assert.Null(Registry.FindShot(e.Job, e.Recipe.SkillId));
        }
        foreach (JobBuffEntry e in Registry.AllJobBuffs)
        {
            Assert.Null(Registry.FindShot(e.Job, e.Recipe.SkillId));
        }
        foreach (JobGuardEntry e in Registry.AllJobGuards)
        {
            Assert.Null(Registry.FindShot(e.Job, e.Recipe.SkillId));
        }
        foreach (JobThrowEntry e in Registry.AllJobThrows)
        {
            Assert.Null(Registry.FindShot(e.Job, e.Recipe.SkillId));
        }
    }

    [Fact]
    public void EveryRegisteredShotIsImplementedForItsOwnJobAndForNoSuchJobElsewhere()
    {
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            Assert.True(HeroSkills.IsImplemented(e.Job, e.Spec.SkillId));
            Assert.False(HeroSkills.IsImplemented(-1, e.Spec.SkillId));
        }
        // 另一个没有登记任何东西的职业号:按这个技能号查,单发特殊射击这一类不会漏给它
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            Assert.Null(Registry.FindShot(11, e.Spec.SkillId));
        }
    }

    // ------------------------------------------------------------------ 规格的形状

    private static (int, int, int, int, bool, int, string, int) ShapeOf(GunnerSpecialShotSpec s)
    {
        return (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding, s.AliasOfSkillId, string.Join(",", s.Unwired), s.SwingAddColumn);
    }

    [Fact]
    public void S46TakesItsRateFromColumnZeroItsSwingFactorFromColumnOneAndEndsWithAReload()
    {
        foreach (int job in GunnerJobs)
        {
            GunnerSpecialShotSpec s = Entry(job, "S46").Spec;
            Assert.Equal((0, -1, 1, -1, false, 0), (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding, s.AliasOfSkillId));
            Assert.True(s.HasDamage);
            Assert.False(s.HasFinisherBase);
            Assert.False(s.IsAlias);
            Assert.Equal(new[]
            {
                GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound,
                GunnerSpecialUnwired.VariantSound, GunnerSpecialUnwired.SlotMarker,
            }, s.Unwired.ToArray());
            Assert.Equal(5, GunnerSpecialRules.PlaceholderCount(s));
        }
    }

    [Fact]
    public void S49TakesRateAndFixedFromColumnsTwoAndThreeTheFinisherBaseFromStaticItemZeroAndEndsStanding()
    {
        foreach (int job in GunnerJobs)
        {
            GunnerSpecialShotSpec s = Entry(job, "S49").Spec;
            Assert.Equal((2, 3, -1, 0, true, 0), (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding, s.AliasOfSkillId));
            Assert.True(s.HasDamage);
            Assert.True(s.HasFinisherBase);
            Assert.False(s.IsAlias);
            Assert.Equal(new[] { GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound }, s.Unwired.ToArray());
            Assert.Equal(3, GunnerSpecialRules.PlaceholderCount(s));
        }
    }

    [Fact]
    public void S48IsAnAliasOfTheSameJobsS46TakesItsOwnRateColumnZeroAndTheSwingFactorColumnOfS46()
    {
        foreach (int job in GunnerJobs)
        {
            GunnerSpecialShotSpec s = Entry(job, "S48").Spec;
            GunnerSpecialShotSpec s46 = Entry(job, "S46").Spec;
            Assert.Equal((0, -1, 1, -1, false), (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding));
            Assert.True(s.IsAlias);
            Assert.Equal(s46.SkillId, s.AliasOfSkillId);                              // 别名的是各自职业里的 S46
            Assert.NotEqual(s.SkillId, s.AliasOfSkillId);
            Assert.Same(s46, Registry.FindShot(job, s.AliasOfSkillId));               // 被别名的那一条在同一职业的第五张表里
            Assert.False(s46.IsAlias);                                                // 不成链:被别名的不是别名
            Assert.Equal(s46.SwingFactorColumn, s.SwingFactorColumn);                 // 挥击因子的列与 S46 一致(读的是 S46 那一槽)
            Assert.True(s.HasDamage);
            Assert.False(s.HasFinisherBase);
            Assert.Equal(new[]
            {
                GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound,
                GunnerSpecialUnwired.VariantSound, GunnerSpecialUnwired.SlotMarker,
            }, s.Unwired.ToArray());
            Assert.Equal(5, GunnerSpecialRules.PlaceholderCount(s));
        }
    }

    [Fact]
    public void S47IsAChainBoostThatTakesOnlyTheSwingAddFromColumnZeroAndHasNoDamageFactorBaseOrAlias()
    {
        foreach (int job in GunnerJobs)
        {
            GunnerSpecialShotSpec s = Entry(job, "S47").Spec;
            Assert.Equal((-1, -1, -1, -1, false, 0, 0), (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding, s.AliasOfSkillId, s.SwingAddColumn));
            Assert.True(s.IsChainBoost);
            Assert.False(s.HasDamage);
            Assert.False(s.HasFinisherBase);
            Assert.False(s.IsAlias);
            Assert.Equal(new[] { GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound }, s.Unwired.ToArray());
            Assert.Equal(2, GunnerSpecialRules.PlaceholderCount(s));
        }
    }

    [Fact]
    public void OnlyS47IsAChainBoostAmongTheRegisteredShots()
    {
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            Assert.Equal(e.Label == "S47", e.Spec.IsChainBoost);
            Assert.Equal(e.Label == "S47" ? 0 : -1, e.Spec.SwingAddColumn);
        }
    }

    [Fact]
    public void TheUnwiredItemsOfTheWholeTableAddUpToTheCountThePlaceholderLineReports()
    {
        // 每个职业五 + 二 + 三 + 五;两个职业共三十(检查命令的"未接线项"行用同一个数)
        Assert.Equal(30, Registry.AllJobShots.Sum(e => GunnerSpecialRules.PlaceholderCount(e.Spec)));
        foreach (int job in GunnerJobs)
        {
            Assert.Equal(15, Registry.AllJobShots.Where(e => e.Job == job).Sum(e => GunnerSpecialRules.PlaceholderCount(e.Spec)));
        }
    }

    [Fact]
    public void OnlyS48IsAnAliasAmongTheRegisteredShots()
    {
        foreach (JobShotEntry e in Registry.AllJobShots)
        {
            Assert.Equal(e.Label == "S48", e.Spec.IsAlias);
        }
    }

    [Fact]
    public void TheEngineConstantsAreTheLiteralColumnsAndIndices()
    {
        Assert.Equal(0, GunnerSpecialRules.S46RateColumn);
        Assert.Equal(1, GunnerSpecialRules.S46SwingFactorColumn);
        Assert.Equal(0, GunnerSpecialRules.S48RateColumn);
        Assert.Equal(0, GunnerSpecialRules.S47SwingAddColumn);
        Assert.Equal(2, GunnerSpecialRules.S49RateColumn);
        Assert.Equal(3, GunnerSpecialRules.S49FixedColumn);
        Assert.Equal(0, GunnerSpecialRules.S49FinisherBaseStaticIndex);
        Assert.Equal(-1, GunnerSpecialShotSpec.NoColumn);
        Assert.Equal(2, SpecialShotPlan.StartFrame);
    }

    [Fact]
    public void TheFactoriesPassTheSkillIdThroughAndNothingElse()
    {
        GunnerSpecialShotSpec a = SkillRecipes.GunnerSpecialS46(900301);
        GunnerSpecialShotSpec b = SkillRecipes.GunnerSpecialS49(900302);
        GunnerSpecialShotSpec c = SkillRecipes.GunnerSpecialS48(900303, 900301);
        GunnerSpecialShotSpec d = SkillRecipes.GunnerSpecialS47(900304);
        Assert.Equal((900301, 900302, 900303, 900301, 900304), (a.SkillId, b.SkillId, c.SkillId, c.AliasOfSkillId, d.SkillId));
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S47").Spec), ShapeOf(d));
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S46").Spec), ShapeOf(a));
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S49").Spec), ShapeOf(b));
        // S48 的形状里只有别名号随传入的号变(登记里的别名号是该职业 S46 的号),其余同登记
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S48").Spec).Item1, ShapeOf(c).Item1);
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S48").Spec).Item3, ShapeOf(c).Item3);
        Assert.Equal(ShapeOf(Entry(JobCombatProfile.GunnerJob, "S48").Spec).Item7, ShapeOf(c).Item7);
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerSpecialS48(900303, 900303));      // 别名自己:规格构造拒绝
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerSpecialS48(900303, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerSpecialS48(900303, 0));            // 别名号 0 = 不是别名:S48 不许登记成这样
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRecipes.GunnerSpecialS48(0, 900301));
    }

    /// <summary>S48 工厂的别名号下界:只要为正就收。最小的正数 1 是合法的被别名技能号,不被当成"不是别名"拒绝(0 与负数在上一个用例里被拒)。</summary>
    [Fact]
    public void TheSmallestPositiveAliasNumberIsAcceptedByTheS48Factory()
    {
        GunnerSpecialShotSpec spec = SkillRecipes.GunnerSpecialS48(900303, 1);

        Assert.Equal((900303, 1, true), (spec.SkillId, spec.AliasOfSkillId, spec.IsAlias));
    }

    [Fact]
    public void PlaceholderCountOfNothingIsZeroAndOtherwiseTheLengthOfTheUnwiredList()
    {
        Assert.Equal(0, GunnerSpecialRules.PlaceholderCount(null));
        Assert.Equal(0, GunnerSpecialRules.PlaceholderCount(new GunnerSpecialShotSpec(1, 0, -1, -1, -1, false)));
        Assert.Equal(1, GunnerSpecialRules.PlaceholderCount(new GunnerSpecialShotSpec(1, 0, -1, -1, -1, false, 0, new[] { GunnerSpecialUnwired.SlotMarker })));
        Assert.Equal(2, GunnerSpecialRules.PlaceholderCount(new GunnerSpecialShotSpec(1, 0, -1, -1, -1, false, 0, new[] { GunnerSpecialUnwired.SlotMarker, GunnerSpecialUnwired.SlotMarker })));
    }

    // ------------------------------------------------------------------ WithJobScoped 对第五类的合并规则

    private static JobShotEntry Shot(int job, int id, string label, GunnerShotCancelClass cancel = GunnerShotCancelClass.Unconditional, int rateColumn = 0)
    {
        return new JobShotEntry(job, new GunnerSpecialShotSpec(id, rateColumn, -1, -1, -1, false), label, cancel);
    }

    [Fact]
    public void WithJobScopedAddsShotsWithoutTouchingTheOriginalAndKeepsTheOrder()
    {
        var empty = new SkillRecipes(new SkillRecipe[0]);
        Assert.Equal(0, empty.JobShotCount);
        Assert.Empty(empty.AllJobShots);

        SkillRecipes one = empty.WithJobScoped(jobShots: new[] { Shot(2, 900401, "A"), Shot(5, 900401, "B") });

        Assert.Equal(0, empty.JobShotCount);                                          // 原实例不变
        Assert.Equal(new[] { "A", "B" }, one.AllJobShots.Select(e => e.Label).ToArray());
        Assert.Equal(2, one.JobShotCount);
        Assert.NotNull(one.FindShot(2, 900401));
        Assert.NotNull(one.FindShot(5, 900401));
        Assert.Null(one.FindShot(3, 900401));                                         // 别的职业没有
        Assert.Null(one.FindShot(2, 900402));

        SkillRecipes two = one.WithJobScoped(jobShots: new[] { Shot(2, 900402, "C") });
        Assert.Equal(2, one.JobShotCount);
        Assert.Equal(new[] { "A", "B", "C" }, two.AllJobShots.Select(e => e.Label).ToArray());
    }

    [Fact]
    public void ALaterRegistrationOfTheSameJobAndIdReplacesTheEarlierOneAndMovesToTheEnd()
    {
        var empty = new SkillRecipes(new SkillRecipe[0]);
        SkillRecipes a = empty.WithJobScoped(jobShots: new[] { Shot(2, 900401, "first", GunnerShotCancelClass.Unconditional, 0), Shot(2, 900402, "other") });

        SkillRecipes b = a.WithJobScoped(jobShots: new[] { Shot(2, 900401, "second", GunnerShotCancelClass.ConditionalOnObject, 7) });

        Assert.Equal(new[] { "other", "second" }, b.AllJobShots.Select(e => e.Label).ToArray());
        Assert.Equal(2, b.JobShotCount);
        Assert.Equal(7, b.FindShot(2, 900401).RateColumn);
        Assert.Equal(GunnerShotCancelClass.ConditionalOnObject, b.ShotCancelOf(2, 900401));
        // 原实例仍是旧的
        Assert.Equal(new[] { "first", "other" }, a.AllJobShots.Select(e => e.Label).ToArray());
        Assert.Equal(0, a.FindShot(2, 900401).RateColumn);
        Assert.Equal(GunnerShotCancelClass.Unconditional, a.ShotCancelOf(2, 900401));
    }

    [Fact]
    public void TheSameIdUnderTwoJobsCoexistsAndRepeatedInOneBatchTheLastWins()
    {
        var empty = new SkillRecipes(new SkillRecipe[0]);
        SkillRecipes r = empty.WithJobScoped(jobShots: new[]
        {
            Shot(2, 900401, "m1", rateColumn: 1), Shot(5, 900401, "f1", rateColumn: 2), Shot(2, 900401, "m2", rateColumn: 3),
        });

        Assert.Equal(new[] { "f1", "m2" }, r.AllJobShots.Select(e => e.Label).ToArray());
        Assert.Equal(3, r.FindShot(2, 900401).RateColumn);
        Assert.Equal(2, r.FindShot(5, 900401).RateColumn);
    }

    [Fact]
    public void ANullEntryOrNullEntryListIsHandledLikeTheOtherTables()
    {
        var empty = new SkillRecipes(new SkillRecipe[0]);
        Assert.Equal(0, empty.WithJobScoped(jobShots: null).JobShotCount);
        Assert.Equal(0, empty.WithJobScoped(jobShots: new JobShotEntry[0]).JobShotCount);
        ArgumentException ex = Assert.Throws<ArgumentException>(() => empty.WithJobScoped(jobShots: new JobShotEntry[] { Shot(2, 900401, "A"), null }));
        Assert.Equal("jobShots", ex.ParamName);
    }

    [Fact]
    public void AShotEntryRejectsANegativeJobAndNullSpecOrLabelAndTheRegistryDefaultsToNoCancel()
    {
        var spec = new GunnerSpecialShotSpec(900401, 0, -1, -1, -1, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => new JobShotEntry(-1, spec, "A"));
        Assert.Throws<ArgumentNullException>(() => new JobShotEntry(2, null, "A"));
        Assert.Throws<ArgumentNullException>(() => new JobShotEntry(2, spec, null));
        Assert.Equal(GunnerShotCancelClass.None, new JobShotEntry(0, spec, "A").ShotCancel);       // 职业 0 合法(剑魂),缺省取消类别 None
        var r = new SkillRecipes(new SkillRecipe[0]).WithJobScoped(jobShots: new[] { new JobShotEntry(0, spec, "A") });
        Assert.Equal(GunnerShotCancelClass.None, r.ShotCancelOf(0, 900401));
        Assert.NotNull(r.FindShot(0, 900401));
        Assert.Null(r.FindShot(-1, 900401));
    }

    [Fact]
    public void TheCancelClassLookupConsultsTheOrdinaryRecipeTableFirstThenTheShotTable()
    {
        var recipe = new SkillRecipe(900401, new[] { new SkillStageSpec(0, 0, 0, 0, -1, 0) }, 0, 0, 0, 0, 0);
        var empty = new SkillRecipes(new SkillRecipe[0]);
        SkillRecipes both = empty.WithJobScoped(
            jobRecipes: new[] { new JobRecipeEntry(2, recipe, "R", GunnerShotCancelClass.Unconditional) },
            jobShots: new[] { Shot(2, 900401, "S", GunnerShotCancelClass.ConditionalOnObject), Shot(2, 900402, "T", GunnerShotCancelClass.ConditionalOnObject), Shot(5, 900401, "U", GunnerShotCancelClass.None) });

        Assert.Equal(GunnerShotCancelClass.Unconditional, both.ShotCancelOf(2, 900401));              // 同一 (职业, 号) 两张表都登记了:先配方表
        Assert.Equal(GunnerShotCancelClass.ConditionalOnObject, both.ShotCancelOf(2, 900402));        // 只在第五张表:取第五张表的
        Assert.Equal(GunnerShotCancelClass.None, both.ShotCancelOf(5, 900401));                       // 另一个职业只在第五张表登记了 None
        Assert.Equal(GunnerShotCancelClass.None, both.ShotCancelOf(3, 900401));                       // 都没有:None
        Assert.Equal(GunnerShotCancelClass.None, both.ShotCancelOf(2, 900403));
    }

    [Fact]
    public void TheDefaultRegistryAfterAFurtherWithJobScopedStillHoldsTheShotsAndTheOtherTablesToo()
    {
        // WithJobScoped 只传别的表时,第五张表原样保留(反过来也一样)
        var recipe = new SkillRecipe(900401, new[] { new SkillStageSpec(0, 0, 0, 0, -1, 0) }, 0, 0, 0, 0, 0);
        SkillRecipes withRecipe = Registry.WithJobScoped(jobRecipes: new[] { new JobRecipeEntry(7, recipe, "R") });
        Assert.Equal(Registry.JobShotCount, withRecipe.JobShotCount);
        Assert.Equal(Registry.AllJobShots.Select(e => (e.Job, e.Label)), withRecipe.AllJobShots.Select(e => (e.Job, e.Label)));
        Assert.Equal(Registry.JobRecipeCount + 1, withRecipe.JobRecipeCount);

        SkillRecipes withShot = Registry.WithJobScoped(jobShots: new[] { Shot(7, 900401, "S") });
        Assert.Equal(Registry.JobShotCount + 1, withShot.JobShotCount);
        Assert.Equal(Registry.JobRecipeCount, withShot.JobRecipeCount);
        Assert.Equal(Registry.JobBuffCount, withShot.JobBuffCount);
        Assert.Equal(Registry.JobGuardCount, withShot.JobGuardCount);
        Assert.Equal(Registry.JobThrowCount, withShot.JobThrowCount);
    }
}
