using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网鬼剑士主角的技能同步(<see cref="HeroProgress.ApplyOnlineSkills"/>,I-2):服务端的已学技能与等级、主行六格、剩余点数整个换进主技能簿,
/// 对账报告里的各项计数。数据全是合成的(<see cref="OnlineSkillWorld"/>:职业 0 有主动 201 到 207、被动 211 到 213),期望值全是手算的字面量。
/// </summary>
public class OnlineSkillApplyTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    private static HeroProgress Slayer() => OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);

    /// <summary>报告里八个计数平铺:已学条数、簿内已学数、主行占用、扩展行占用、不认识、越界、等级被夹、快捷格被丢。</summary>
    private static int[] Counts(OnlineSkillSyncReport r) => new[]
    {
        r.LearnedRows, r.BookLearned, r.QuickFilled, r.ExtensionFilled, r.UnknownSkillCount, r.SlotOutOfRangeCount, r.LevelClampedCount, r.QuickDroppedCount,
    };

    // ------------------------------------------------------------------ 基本落法

    [Fact]
    public void TheServersLevelsMainRowAndPointsReplaceTheMainBookAndTheReportCountsThem()
    {
        HeroProgress hero = Slayer();
        Assert.Equal(0, hero.Skills.LearnedCount);                                            // 前提:合成角色没有白送技能
        SkillBook book = hero.Skills;
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(60, 2,
            new[] { R(201, 1, 0), R(202, 1, 1), R(203, 1, 2), R(211, 2, 102), R(212, 2, 103) },
            new[] { 201, 202, 203, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Same(book, hero.Skills);                                                       // 换的是簿子里的内容,对象不变(底栏与战斗会话按这个对象跟)
        Assert.Equal(new[] { 201, 1, 202, 1, 203, 1, 211, 2, 212, 2 }, OnlineSkillWorld.LearnedFlat(book));
        Assert.Equal(new[] { 201, 202, 203, 0, 0, 0 }, OnlineSkillWorld.QuickRow(book));
        Assert.Equal((60, 2), (book.Sp, book.Sfp));
        Assert.Equal(60, hero.SkillPoints);
        Assert.Equal(OnlineSkillApplyMode.Main, report.Mode);
        Assert.True(report.Applied);
        Assert.Equal(new[] { 5, 5, 3, 0, 0, 0, 0, 0 }, Counts(report));
        Assert.Same(report, hero.OnlineSkillReport);
        Assert.Null(hero.OnlineSkillView);                                                    // 鬼剑士没有"视图",直接落在主簿
    }

    [Fact]
    public void AnEmptyServerTreeLeavesNothingLearnedAndAnEmptyBar()
    {
        HeroProgress hero = Slayer();
        hero.Skills.SetGiven(new[] { new SkillGrant(202, 1) });                               // 先让簿子里有东西可清
        Assert.Equal(new[] { 202, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(5, 0, new OnlineSkillRow[0], new int[0]));

        Assert.Equal(new[] { 202, 1 }, OnlineSkillWorld.LearnedFlat(hero.Skills));            // 只剩白送下限
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(5, hero.SkillPoints);
        Assert.Equal(new[] { 0, 1, 0, 0, 0, 0, 0, 0 }, Counts(report));
    }

    // ------------------------------------------------------------------ 对账计数

    [Fact]
    public void SkillsMissingFromTheCatalogAreDroppedAndCounted()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(201, 2, 0), R(250, 3, 5), R(251, 1, 6) },
            new[] { 201, 0, 0, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 201, 2 }, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(2, report.UnknownSkillCount);                                            // 250 与 251
        Assert.Equal(new[] { 3, 1, 1, 0, 2, 0, 0, 0 }, Counts(report));
    }

    [Fact]
    public void LevelsOverTheSkillsCeilingAreClampedToItAndCounted()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(203, 9, 0), R(201, 12, 1), R(202, 10, 2), R(212, 4, 100) },            // 上限:203 为 5,201 与 202 为 10,212 为 3
            new[] { 203, 201, 202, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 201, 10, 202, 10, 203, 5, 212, 3 }, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(3, report.LevelClampedCount);                                            // 202 刚好等于上限,不算
        Assert.Equal(new[] { 4, 4, 3, 0, 0, 0, 3, 0 }, Counts(report));
    }

    [Fact]
    public void QuickCellsHoldingPassivesUnlearnedDuplicatesAndUnknownSkillsAreDroppedAndCounted()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(201, 3, 0), R(202, 2, 5), R(211, 2, 102) },
            new[]
            {
                211,    // 格 0:被动技能,不能上栏 → 丢
                204,    // 格 1:主动但没学会 → 丢
                201,    // 格 2:正常
                201,    // 格 3:同一个技能已经在格 2 → 丢
                250,    // 格 4:目录里没有 → 丢
                202,    // 格 5:正常
            });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 0, 0, 201, 0, 0, 202 }, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(4, report.QuickDroppedCount);
        Assert.Equal(2, report.QuickFilled);
        Assert.Equal(0, report.UnknownSkillCount);                                            // 250 只出现在主行,不在已学条目里,不算"不认识的已学技能"
        Assert.Equal(new[] { 3, 3, 2, 0, 0, 0, 0, 4 }, Counts(report));
    }

    [Fact]
    public void ALevelZeroRowIsNotLearnedAndNotCountedAsUnknownOrClampedAndAQuickCellOnItIsDropped()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(201, 0, 0), R(202, 1, 1), R(205, -3, 2) },
            new[] { 201, 202, 0, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 202, 1 }, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(0, hero.Skills.LevelOf(201));
        Assert.Equal(new[] { 0, 202, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(new[] { 3, 1, 1, 0, 0, 0, 0, 1 }, Counts(report));
    }

    [Fact]
    public void AnEntryCountedOutOfRangeByTheAdapterPassesThroughToTheReportAndTheExtensionRowIsOnlyCounted()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(201, 1, 0) },
            new[] { 201, 0, 0, 0, 0, 0 },
            extension: new[] { 202, 0, 0, 0, 0, 203 },
            slotOutOfRange: 3);

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(3, report.SlotOutOfRangeCount);
        Assert.Equal(2, report.ExtensionFilled);
        Assert.Equal(1, report.QuickFilled);                                                  // 主行只有自己那一格;扩展行不进技能栏
        Assert.Equal(new[] { 201, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(new[] { 201, 1 }, OnlineSkillWorld.LearnedFlat(hero.Skills));            // 扩展行的 202、203 没学会也不会因为在扩展行就被学上
    }

    // ------------------------------------------------------------------ 白送下限与重复条目

    [Fact]
    public void TheGivenSkillFloorStillHoldsAfterTheServersLevelsReplaceTheBook()
    {
        HeroProgress hero = Slayer();
        hero.Skills.SetGiven(new[] { new SkillGrant(211, 2), new SkillGrant(202, 1) });       // 白送:211 到 2 级、202 到 1 级(202 是主动,自动上栏第 0 格)
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(4, 0,
            new[] { R(211, 1, 102), R(201, 3, 0) },                                           // 服务端说 211 只有 1 级、没提 202
            new[] { 201, 0, 0, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 201, 3, 202, 1, 211, 2 }, OnlineSkillWorld.LearnedFlat(hero.Skills));   // 211 被白送下限抬回 2,202 被补回 1
        Assert.Equal(new[] { 201, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));          // 快捷栏整个换成服务端的;白送补回的 202 不自动上栏
        Assert.Equal(new[] { 2, 3, 1, 0, 0, 0, 0, 0 }, Counts(report));                      // 已学条数 2(服务端给的),簿内已学 3(含白送补回的)
    }

    [Fact]
    public void WhenTheSameSkillAppearsInTwoRowsTheLaterRowsLevelWinsAndTheBookCountsItOnce()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(0, 0,
            new[] { R(201, 3, 0), R(201, 5, 110) },                                           // 同一个技能:槽 0(主行)与页槽 110 各一条
            new[] { 201, 0, 0, 0, 0, 0 });

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.Equal(new[] { 201, 5 }, OnlineSkillWorld.LearnedFlat(hero.Skills));            // 等级以后一条为准
        Assert.Equal(new[] { 201, 0, 0, 0, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));   // 上栏只按主行格:放一次
        Assert.Equal(new[] { 2, 1, 1, 0, 0, 0, 0, 0 }, Counts(report));
    }

    // ------------------------------------------------------------------ 重复应用、没有数据、离线

    [Fact]
    public void ApplyingTheSameDataTwiceGivesTheSameBookAndTheSameReport()
    {
        HeroProgress hero = Slayer();
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(9, 1,
            new[] { R(201, 4, 0), R(202, 12, 1), R(250, 1, 6), R(212, 2, 120) },
            new[] { 201, 202, 202, 211, 0, 0 },
            extension: new[] { 0, 203, 0, 0, 0, 0 },
            slotOutOfRange: 1);

        OnlineSkillSyncReport first = hero.ApplyOnlineSkills(data);
        int[] learned1 = OnlineSkillWorld.LearnedFlat(hero.Skills);
        int[] quick1 = OnlineSkillWorld.QuickRow(hero.Skills);
        (int, int) points1 = (hero.Skills.Sp, hero.Skills.Sfp);

        OnlineSkillSyncReport second = hero.ApplyOnlineSkills(data);

        Assert.Equal(learned1, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(quick1, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(points1, (hero.Skills.Sp, hero.Skills.Sfp));
        Assert.Equal(Counts(first), Counts(second));
        Assert.Equal(new[] { 201, 4, 202, 10, 212, 2 }, learned1);                           // 202 的 12 级被夹到 10
        Assert.Equal(new[] { 201, 202, 0, 0, 0, 0 }, quick1);                                // 格 2 重复的 202 与格 3 的被动 211 被丢
        Assert.Equal(new[] { 4, 3, 2, 1, 1, 1, 1, 2 }, Counts(first));
    }

    [Fact]
    public void DataWithoutContentLeavesTheHeroUntouchedAndReturnsTheNotAppliedReport()
    {
        HeroProgress hero = Slayer();
        hero.Skills.SetGiven(new[] { new SkillGrant(202, 1) });
        int version = hero.Skills.Version;
        int[] learned = OnlineSkillWorld.LearnedFlat(hero.Skills);
        int[] quick = OnlineSkillWorld.QuickRow(hero.Skills);
        int sp = hero.Skills.Sp;

        OnlineSkillSyncReport notReceived = hero.ApplyOnlineSkills(OnlineSkillSyncData.NotReceived);
        OnlineSkillSyncReport failed = hero.ApplyOnlineSkills(OnlineSkillSyncData.ParseFailed);

        Assert.Same(OnlineSkillSyncReport.NotApplied, notReceived);
        Assert.Same(OnlineSkillSyncReport.NotApplied, failed);
        Assert.False(notReceived.Applied);
        Assert.Equal(version, hero.Skills.Version);
        Assert.Equal(learned, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(quick, OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(sp, hero.Skills.Sp);
        Assert.Null(hero.OnlineSkillReport);
        Assert.Null(hero.OnlineSkillView);
    }

    [Fact]
    public void AnOfflineHeroRefusesAndANullPacketIsAnArgumentError()
    {
        HeroProgress offline = ExpTests.Progress(10);
        Assert.False(offline.IsOnline);
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(1, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 });

        Assert.Throws<InvalidOperationException>(() => offline.ApplyOnlineSkills(data));
        Assert.Throws<InvalidOperationException>(() => offline.ApplyOnlineSkills(null));      // 离线的检查在前
        Assert.Throws<ArgumentNullException>(() => Slayer().ApplyOnlineSkills(null));
    }

    [Fact]
    public void WhenTheMainBookHasNoCatalogNothingIsAppliedAndTheReportOnlyCarriesTheDataShape()
    {
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, OnlineSkillWorld.Data(slayerSkills: false));
        Assert.False(hero.HasSkillData);
        int sp = hero.Skills.Sp;
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(99, 9,
            new[] { R(201, 1, 0), R(202, 1, 1), R(211, 1, 100) },
            new[] { 201, 202, 0, 0, 0, 0 },
            extension: new[] { 203, 0, 0, 0, 0, 0 },
            slotOutOfRange: 2);

        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(data);

        Assert.False(report.Applied);
        Assert.Equal(OnlineSkillApplyMode.None, report.Mode);
        Assert.Equal(new[] { 3, 0, 0, 1, 0, 2, 0, 0 }, Counts(report));
        Assert.Equal(sp, hero.Skills.Sp);                                                     // 点数没动
        Assert.Null(hero.OnlineSkillReport);
        Assert.Null(hero.OnlineSkillView);
    }
}
