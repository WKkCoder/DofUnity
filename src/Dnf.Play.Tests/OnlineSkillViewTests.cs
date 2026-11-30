using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网非鬼剑士主角(合成的职业 2,枪手的位置)的"技能视图"(I-2):服务端的技能树落到按真实职业建的、只用于城镇底栏显示的技能簿;
/// 主角的主技能簿(副本战斗与退回鬼剑士的数值用,一份鬼剑士的目录)原样不动。数据全是合成的(<see cref="OnlineSkillWorld"/>),期望值手算。
/// </summary>
public class OnlineSkillViewTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    private static HeroProgress Gunner() => OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob);

    private static int[] Counts(OnlineSkillSyncReport r) => new[]
    {
        r.LearnedRows, r.BookLearned, r.QuickFilled, r.ExtensionFilled, r.UnknownSkillCount, r.SlotOutOfRangeCount, r.LevelClampedCount, r.QuickDroppedCount,
    };

    [Fact]
    public void TheViewHoldsTheServersGunnerSkillsAndTheMainBookStaysUntouched()
    {
        HeroProgress hero = Gunner();
        SkillBook main = hero.Skills;
        int mainVersion = main.Version;
        int[] mainLearned = OnlineSkillWorld.LearnedFlat(main);
        int[] mainQuick = OnlineSkillWorld.QuickRow(main);
        int mainSp = main.Sp;
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(40, 1,
            new[] { R(231, 1, 0), R(232, 1, 1), R(233, 1, 2), R(241, 2, 102), R(242, 1, 103), R(243, 1, 104), R(244, 1, 105) },
            new[] { 231, 232, 233, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        OnlineSkillView view = hero.OnlineSkillView;
        Assert.NotNull(view);
        Assert.Equal(OnlineSkillWorld.GunnerJob, view.Job);
        Assert.NotSame(main, view.Skills);
        Assert.Equal(12, view.Skills.Catalog.Count);                                          // 职业 2 自己的目录:八个主动、四个被动
        Assert.Equal(new[] { 231, 1, 232, 1, 233, 1, 241, 2, 242, 1, 243, 1, 244, 1 }, OnlineSkillWorld.LearnedFlat(view.Skills));
        Assert.Equal(new[] { 231, 232, 233, 0, 0, 0 }, OnlineSkillWorld.QuickRow(view.Skills));
        Assert.Equal((40, 1), (view.Skills.Sp, view.Skills.Sfp));
        Assert.Equal(OnlineSkillApplyMode.View, report.Mode);
        Assert.Equal(new[] { 7, 7, 3, 0, 0, 0, 0, 0 }, Counts(report));
        Assert.Same(report, view.Report);
        Assert.Same(report, hero.OnlineSkillReport);

        Assert.Same(main, hero.Skills);                                                       // 主簿:副本战斗与鬼剑士回退数值用的那本,一点没动
        Assert.Equal(mainVersion, main.Version);
        Assert.Equal(mainLearned, OnlineSkillWorld.LearnedFlat(main));
        Assert.Equal(mainQuick, OnlineSkillWorld.QuickRow(main));
        Assert.Equal(mainSp, main.Sp);
        Assert.Equal(10, main.Catalog.Count);                                                 // 仍是职业 0 的目录
        Assert.True(hero.IsJobFallback);
    }

    [Fact]
    public void SkillsOfAnotherJobsCatalogAreCountedAsUnknownInTheView()
    {
        HeroProgress hero = Gunner();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(231, 1, 0), R(201, 5, 6), R(211, 1, 100) },                             // 201 与 211 是职业 0 的技能号
            new[] { 231, 0, 0, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 231, 1 }, OnlineSkillWorld.LearnedFlat(hero.OnlineSkillView.Skills));
        Assert.Equal(0, hero.OnlineSkillView.Skills.LevelOf(201));
        Assert.Equal(new[] { 3, 1, 1, 0, 2, 0, 0, 0 }, Counts(report));
    }

    [Fact]
    public void ReconcileCountsInTheViewFollowTheSameRulesAsTheMainBook()
    {
        HeroProgress hero = Gunner();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(233, 9, 2), R(244, 3, 105), R(231, 10, 0) },                            // 上限:233 为 6,244 为 2,231 为 10
            new[] { 233, 244, 231, 231, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        SkillBook view = hero.OnlineSkillView.Skills;
        Assert.Equal(new[] { 231, 10, 233, 6, 244, 2 }, OnlineSkillWorld.LearnedFlat(view));  // 233 夹到 6、244 夹到 2、231 刚好等于上限不算
        Assert.Equal(new[] { 233, 0, 231, 0, 0, 0 }, OnlineSkillWorld.QuickRow(view));        // 格 1 的被动 244 与格 3 重复的 231 被丢
        Assert.Equal(new[] { 3, 3, 2, 0, 0, 0, 2, 2 }, Counts(report));
    }

    [Fact]
    public void TheExtensionRowIsCarriedOnTheViewAsDataAndCountedButNeverPutOnTheBarOrLearned()
    {
        HeroProgress hero = Gunner();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(231, 2, 0) },
            new[] { 231, 0, 0, 0, 0, 0 },
            extension: new[] { 231, 0, 0, 0, 0, 238 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        OnlineSkillView view = hero.OnlineSkillView;
        Assert.Equal(new[] { 231, 0, 0, 0, 0, 238 }, view.ExtensionCells.ToArray());
        Assert.Equal(2, report.ExtensionFilled);
        Assert.Equal(1, report.QuickFilled);
        Assert.Equal(new[] { 231, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(view.Skills));
        Assert.Equal(new[] { 231, 2 }, OnlineSkillWorld.LearnedFlat(view.Skills));            // 238 只在扩展行,没学会
    }

    [Fact]
    public void ApplyingAgainBuildsANewViewAndLeavesTheOldOneAloneAndNoDataLeavesTheCurrentViewInPlace()
    {
        HeroProgress hero = Gunner();
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(3, 0, new[] { R(231, 1, 0) }, new[] { 231, 0, 0, 0, 0, 0 }));
        OnlineSkillView first = hero.OnlineSkillView;

        OnlineSkillSyncReport second = hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(8, 0,
            new[] { R(232, 4, 0), R(233, 2, 1) },
            new[] { 232, 233, 0, 0, 0, 0 }));
        OnlineSkillView view = hero.OnlineSkillView;

        Assert.NotSame(first, view);
        Assert.Equal(new[] { 231, 1 }, OnlineSkillWorld.LearnedFlat(first.Skills));           // 旧视图没被改
        Assert.Equal(3, first.Skills.Sp);
        Assert.Equal(new[] { 232, 4, 233, 2 }, OnlineSkillWorld.LearnedFlat(view.Skills));
        Assert.Equal(new[] { 232, 233, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(view.Skills));
        Assert.Equal(8, view.Skills.Sp);
        Assert.Same(second, hero.OnlineSkillReport);

        Assert.Same(OnlineSkillSyncReport.NotApplied, hero.ApplyOnlineSkills(OnlineSkillSyncData.NotReceived));
        Assert.Same(view, hero.OnlineSkillView);                                              // 没数据的一次不动现有视图
        Assert.Same(second, hero.OnlineSkillReport);
    }

    [Fact]
    public void AJobWithoutASkillListGetsNoViewAndTheReportOnlyCarriesTheDataShape()
    {
        foreach (HeroProgress hero in new[]
                 {
                     OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, OnlineSkillWorld.Data(gunnerSkills: false)),   // 职业 2 在角色表里,但没有技能列表
                     OnlineSkillWorld.Hero(7),                                                                         // 数据里根本没有职业 7
                 })
        {
            Assert.True(hero.IsJobFallback);
            int[] mainLearned = OnlineSkillWorld.LearnedFlat(hero.Skills);
            OnlineSkillSyncData data = OnlineSkillWorld.Sync(5, 0,
                new[] { R(231, 1, 0), R(232, 1, 1) },
                new[] { 231, 232, 0, 0, 0, 0 },
                extension: new[] { 233, 0, 0, 0, 0, 0 },
                slotOutOfRange: 1);

            OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

            Assert.False(report.Applied);
            Assert.Equal(OnlineSkillApplyMode.None, report.Mode);
            Assert.Equal(new[] { 2, 0, 0, 1, 0, 1, 0, 0 }, Counts(report));
            Assert.Null(hero.OnlineSkillView);
            Assert.Null(hero.OnlineSkillReport);
            Assert.Equal(mainLearned, OnlineSkillWorld.LearnedFlat(hero.Skills));
        }
    }

    [Fact]
    public void ASlayerNeverGetsAViewBecauseItsSkillsLandOnTheMainBook()
    {
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);

        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(2, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }));

        Assert.False(hero.IsJobFallback);
        Assert.Null(hero.OnlineSkillView);
        Assert.Equal(new[] { 201, 1 }, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(OnlineSkillApplyMode.Main, hero.OnlineSkillReport.Mode);
    }
}
