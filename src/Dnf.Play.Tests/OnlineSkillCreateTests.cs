using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 宿主入口 <see cref="HeroProgress.CreateForOnlineHero"/> 带技能同步数据时的行为(I-2):用一份合成的 PVF(<see cref="HostedRoomFixture"/> 里的职业 0 技能目录:
/// 主动技能 5 与 46(最高 10 级)、后跳 169(最高 1 级),被动 181 与 174(脚本没写最高级,存档上限按 1 算);角色脚本的开局白送:181 到 2 级、5 到 1 级、46 到 3 级、169 与 174 到 1 级,
/// 白送的主动技能按次序放进快捷栏 0、1、2 格)走完整的"打开资源 → 读数据 → 建主角 → 落技能"路径。数字手算,不含原版数据。
/// </summary>
public class OnlineSkillCreateTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    private static OnlineSkillSyncData ServerData() => OnlineSkillWorld.Sync(7, 1,
        new[] { R(5, 4, 0), R(46, 2, 1), R(169, 1, 2), R(174, 1, 110) },
        new[] { 5, 0, 46, 169, 0, 0 });

    [Fact]
    public void TheBaselineSlayerHasTheGivenSkillsAndTheyAreOnTheBarInOrder()
    {
        using var fx = new HostedRoomFixture();

        HeroProgress baseline = HeroProgress.CreateForOnlineHero(fx.Assets, OnlineSkillWorld.Profile(OnlineSkillWorld.SlayerJob));

        Assert.Equal(new[] { 5, 1, 46, 3, 169, 1, 174, 1, 181, 2 }, OnlineSkillWorld.LearnedFlat(baseline.Skills));
        Assert.Equal(new[] { 5, 46, 169, 0, 0, 0 }, OnlineSkillWorld.QuickRow(baseline.Skills));
        Assert.Null(baseline.OnlineSkillReport);
        Assert.Null(baseline.OnlineSkillView);
    }

    [Fact]
    public void ASlayerCreatedWithServerSkillsHasThemOnTheMainBookWithTheGivenFloorKept()
    {
        using var fx = new HostedRoomFixture();

        HeroProgress hero = HeroProgress.CreateForOnlineHero(fx.Assets, OnlineSkillWorld.Profile(OnlineSkillWorld.SlayerJob), null, ServerData());

        // 服务端给 5 为 4 级、46 为 2 级、169 与 174 各 1 级;白送补上:46 到 3 级(下限 3 高过服务端的 2)、181 到 2 级(服务端没提它)
        Assert.Equal(new[] { 5, 4, 46, 3, 169, 1, 174, 1, 181, 2 }, OnlineSkillWorld.LearnedFlat(hero.Skills));
        Assert.Equal(new[] { 5, 0, 46, 169, 0, 0 }, OnlineSkillWorld.QuickRow(hero.Skills));  // 快捷栏按服务端的格位(格 1 是空的),不是白送的 5、46、169
        Assert.Equal((7, 1), (hero.Skills.Sp, hero.Skills.Sfp));
        Assert.Equal(7, hero.SkillPoints);
        OnlineSkillSyncReport report = hero.OnlineSkillReport;
        Assert.NotNull(report);
        Assert.Equal(OnlineSkillApplyMode.Main, report.Mode);
        Assert.Equal(new[] { 4, 5, 3, 0, 0, 0, 0, 0 }, new[]
        {
            report.LearnedRows, report.BookLearned, report.QuickFilled, report.ExtensionFilled,
            report.UnknownSkillCount, report.SlotOutOfRangeCount, report.LevelClampedCount, report.QuickDroppedCount,
        });
    }

    [Fact]
    public void WithoutUsableSkillDataTheCreatedSlayerIsIdenticalToTheBaseline()
    {
        using var fx = new HostedRoomFixture();
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(OnlineSkillWorld.SlayerJob);
        HeroProgress baseline = HeroProgress.CreateForOnlineHero(fx.Assets, profile);

        foreach (OnlineSkillSyncData none in new[] { null, OnlineSkillSyncData.NotReceived, OnlineSkillSyncData.ParseFailed })
        {
            HeroProgress hero = HeroProgress.CreateForOnlineHero(fx.Assets, profile, null, none);

            Assert.Equal(OnlineSkillWorld.LearnedFlat(baseline.Skills), OnlineSkillWorld.LearnedFlat(hero.Skills));
            Assert.Equal(OnlineSkillWorld.QuickRow(baseline.Skills), OnlineSkillWorld.QuickRow(hero.Skills));
            Assert.Equal((baseline.Skills.Sp, baseline.Skills.Sfp), (hero.Skills.Sp, hero.Skills.Sfp));
            Assert.Null(hero.OnlineSkillReport);
            Assert.Null(hero.OnlineSkillView);
        }
    }

    [Fact]
    public void AGunnerWhoseJobHasNoSkillCatalogInTheDataKeepsTheFallbackBookAndGetsNoView()
    {
        using var fx = new HostedRoomFixture();
        OnlineHeroProfile gunner = OnlineSkillWorld.Profile(OnlineSkillWorld.GunnerJob);
        HeroProgress baseline = HeroProgress.CreateForOnlineHero(fx.Assets, gunner);

        HeroProgress hero = HeroProgress.CreateForOnlineHero(fx.Assets, gunner, null, ServerData());

        Assert.True(hero.IsJobFallback);
        Assert.Equal(OnlineSkillWorld.LearnedFlat(baseline.Skills), OnlineSkillWorld.LearnedFlat(hero.Skills));   // 主簿(副本战斗用)原样
        Assert.Equal(OnlineSkillWorld.QuickRow(baseline.Skills), OnlineSkillWorld.QuickRow(hero.Skills));
        Assert.Equal(baseline.Skills.Sp, hero.Skills.Sp);
        Assert.Null(hero.OnlineSkillView);                                                    // 数据里没有职业 2 的技能目录:落不下,保持 T-E 的"留空"
        Assert.Null(hero.OnlineSkillReport);
    }
}
