namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角记下服务端扩展技能栏(槽 198..203)的六格技能号(<see cref="HeroProgress.OnlineExtensionCells"/>,I-5):
/// 随 <see cref="HeroProgress.ApplyOnlineSkills"/> 设置,鬼剑士(技能落主簿)与其它职业(技能落视图)都存;没有数据、没真落下时不动。
/// 数据全是合成的(<see cref="OnlineSkillWorld"/>)。
/// </summary>
public class HeroProgressExtensionCellsTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    [Fact]
    public void AnOnlineSlayerKeepsTheSixExtensionCellsAsGivenNextToItsMainBook()
    {
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);
        Assert.Null(hero.OnlineExtensionCells);                                   // 没落过数据

        int[] extension = { 204, 0, 205, 0, 0, 999 };                             // 999 在目录里没有:原样存,认不认得是画的时候的事
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(5, 0,
            new[] { R(201, 3, 0), R(204, 2, 198), R(205, 1, 200) },
            new[] { 201, 0, 0, 0, 0, 0 },
            extension));

        Assert.Equal(OnlineSkillApplyMode.Main, report.Mode);
        Assert.Null(hero.OnlineSkillView);                                        // 鬼剑士没有视图,扩展行存在进度上
        Assert.NotNull(hero.OnlineExtensionCells);
        Assert.Equal(6, hero.OnlineExtensionCells.Count);
        Assert.Equal(extension, hero.OnlineExtensionCells.ToArray());
        Assert.Equal(3, report.ExtensionFilled);                                  // 报告里的占用数与存下的非 0 格一致
    }

    [Fact]
    public void AnOnlineNonSlayerKeepsTheSameSixCellsAsItsViewDoes()
    {
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob);
        Assert.Null(hero.OnlineExtensionCells);

        int[] extension = { 231, 232, 233, 234, 235, 236 };
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0,
            new[] { R(231, 2, 0), R(232, 1, 1) },
            new[] { 231, 232, 0, 0, 0, 0 },
            extension));

        Assert.Equal(OnlineSkillApplyMode.View, report.Mode);
        Assert.Equal(extension, hero.OnlineExtensionCells.ToArray());
        Assert.Equal(extension, hero.OnlineSkillView.ExtensionCells.ToArray());   // 视图自己的那份(I-2 起就有)不变,内容相同
        Assert.Equal(6, report.ExtensionFilled);
    }

    [Fact]
    public void ShortAndEmptyExtensionDataStillGivesSixCellsPaddedWithZeros()
    {
        HeroProgress slayer = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);
        slayer.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 202 }));
        Assert.Equal(new[] { 202, 0, 0, 0, 0, 0 }, slayer.OnlineExtensionCells.ToArray());

        HeroProgress gunner = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob);
        gunner.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0, new[] { R(231, 1, 0) }, new[] { 231, 0, 0, 0, 0, 0 }));   // 没给扩展行
        Assert.NotNull(gunner.OnlineExtensionCells);                                                                   // 数据落下了,扩展行是六个空格
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, gunner.OnlineExtensionCells.ToArray());
    }

    [Fact]
    public void WithoutDataTheCellsAreUntouchedBothBeforeAndAfterARealApply()
    {
        foreach (int job in new[] { OnlineSkillWorld.SlayerJob, OnlineSkillWorld.GunnerJob })
        {
            HeroProgress hero = OnlineSkillWorld.Hero(job);
            foreach (OnlineSkillSyncData none in new[] { OnlineSkillSyncData.NotReceived, OnlineSkillSyncData.ParseFailed })
            {
                Assert.Same(OnlineSkillSyncReport.NotApplied, hero.ApplyOnlineSkills(none));
                Assert.Null(hero.OnlineExtensionCells);                           // 没数据:什么都没有
            }

            int first = job == OnlineSkillWorld.SlayerJob ? 201 : 231;
            hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0, new[] { R(first, 1, 0) }, new[] { first, 0, 0, 0, 0, 0 }, new[] { 0, first, 0, 0, 0, 0 }));
            IReadOnlyList<int> applied = hero.OnlineExtensionCells;
            Assert.Equal(new[] { 0, first, 0, 0, 0, 0 }, applied.ToArray());

            foreach (OnlineSkillSyncData none in new[] { OnlineSkillSyncData.NotReceived, OnlineSkillSyncData.ParseFailed })
            {
                hero.ApplyOnlineSkills(none);
                Assert.Same(applied, hero.OnlineExtensionCells);                  // 已有的一份原样留着
            }
        }
    }

    [Fact]
    public void NothingIsStoredWhenTheCatalogHasNothingToApplyTo()
    {
        OnlineSkillSyncData data = OnlineSkillWorld.Sync(9, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 202, 0, 0, 0, 0, 0 });

        // 鬼剑士的主簿没有目录;非鬼剑士的职业没有技能列表;数据里根本没有这个职业:都没真落下,也就不记扩展行
        foreach (HeroProgress hero in new[]
                 {
                     OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, OnlineSkillWorld.Data(slayerSkills: false)),
                     OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, OnlineSkillWorld.Data(gunnerSkills: false)),
                     OnlineSkillWorld.Hero(7),
                 })
        {
            Assert.False(hero.ApplyOnlineSkills(data).Applied);
            Assert.Null(hero.OnlineExtensionCells);
        }
    }

    [Fact]
    public void ApplyingTheSameDataTwiceGivesTheSameCellsAndNewDataReplacesThem()
    {
        foreach (int job in new[] { OnlineSkillWorld.SlayerJob, OnlineSkillWorld.GunnerJob })
        {
            int a = job == OnlineSkillWorld.SlayerJob ? 201 : 231;
            int b = a + 1;
            HeroProgress hero = OnlineSkillWorld.Hero(job);
            OnlineSkillSyncData data = OnlineSkillWorld.Sync(2, 0, new[] { R(a, 1, 0), R(b, 1, 1) }, new[] { a, b, 0, 0, 0, 0 }, new[] { b, 0, a, 0, 0, 0 });

            hero.ApplyOnlineSkills(data);
            IReadOnlyList<int> first = hero.OnlineExtensionCells;
            hero.ApplyOnlineSkills(data);
            Assert.Equal(first.ToArray(), hero.OnlineExtensionCells.ToArray());
            Assert.Equal(new[] { b, 0, a, 0, 0, 0 }, hero.OnlineExtensionCells.ToArray());

            // 内容相同的另一份数据:结果相同
            hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(2, 0, new[] { R(a, 1, 0), R(b, 1, 1) }, new[] { a, b, 0, 0, 0, 0 }, new[] { b, 0, a, 0, 0, 0 }));
            Assert.Equal(new[] { b, 0, a, 0, 0, 0 }, hero.OnlineExtensionCells.ToArray());

            // 换一份扩展行不同的数据:整行换掉
            hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(2, 0, new[] { R(a, 1, 0) }, new[] { a, 0, 0, 0, 0, 0 }, new[] { 0, 0, 0, 0, 0, a }));
            Assert.Equal(new[] { 0, 0, 0, 0, 0, a }, hero.OnlineExtensionCells.ToArray());
        }
    }

    [Fact]
    public void AnOfflineHeroHasNoCellsAndStillRefusesTheApply()
    {
        HeroProgress offline = ExpTests.Progress(10);
        Assert.Null(offline.OnlineExtensionCells);
        Assert.Throws<InvalidOperationException>(() => offline.ApplyOnlineSkills(OnlineSkillWorld.Sync(1, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 201 })));
        Assert.Null(offline.OnlineExtensionCells);
    }
}
