using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网技能同步测试的合成世界(<see cref="OnlineSkillWorld"/>)的自检:技能目录、最高级、类型、图标都按设计出来,
/// 并且合成的技能号不与任何已登记的放法配方撞号(撞号的话底栏上的槽会带出别的技能的放法,测试就不干净了)。
/// </summary>
public class OnlineSkillFixtureTests
{
    [Fact]
    public void BothJobsHaveTheirOwnCatalogWithTheDesignedTypesAndMaxLevels()
    {
        GameData data = OnlineSkillWorld.Data();
        SkillCatalog slayer = SkillCatalog.Load(data, OnlineSkillWorld.SlayerJob);
        SkillCatalog gunner = SkillCatalog.Load(data, OnlineSkillWorld.GunnerJob);

        Assert.Equal(10, slayer.Count);
        Assert.Equal(12, gunner.Count);
        foreach (int id in OnlineSkillWorld.SlayerActives)
        {
            Assert.True(slayer.Find(id).IsActive);
            Assert.Equal(OnlineSkillWorld.MaxLevelOf(id), slayer.Find(id).SaveCeilingLevel);
            Assert.Null(gunner.Find(id));
        }
        foreach (int id in OnlineSkillWorld.SlayerPassives)
        {
            Assert.False(slayer.Find(id).IsActive);
            Assert.Equal(OnlineSkillWorld.MaxLevelOf(id), slayer.Find(id).SaveCeilingLevel);
        }
        foreach (int id in OnlineSkillWorld.GunnerActives)
        {
            Assert.True(gunner.Find(id).IsActive);
            Assert.Equal(OnlineSkillWorld.MaxLevelOf(id), gunner.Find(id).SaveCeilingLevel);
            Assert.Null(slayer.Find(id));
        }
        foreach (int id in OnlineSkillWorld.GunnerPassives)
        {
            Assert.False(gunner.Find(id).IsActive);
            Assert.Equal(OnlineSkillWorld.MaxLevelOf(id), gunner.Find(id).SaveCeilingLevel);
        }
        Assert.Equal(OnlineSkillWorld.IconImage(231), gunner.Find(231).IconImage);
        Assert.Equal(0, gunner.Find(231).IconFrame);
        Assert.Equal(1, gunner.Find(231).IconDisabledFrame);
    }

    [Fact]
    public void OptionsRemoveTheCatalogsAndTheGunnerCharacter()
    {
        GameData noSlayerSkills = OnlineSkillWorld.Data(slayerSkills: false);
        Assert.Equal(0, SkillCatalog.Load(noSlayerSkills, OnlineSkillWorld.SlayerJob).Count);
        Assert.Equal(12, SkillCatalog.Load(noSlayerSkills, OnlineSkillWorld.GunnerJob).Count);

        GameData noGunnerSkills = OnlineSkillWorld.Data(gunnerSkills: false);
        Assert.Equal(10, SkillCatalog.Load(noGunnerSkills, OnlineSkillWorld.SlayerJob).Count);
        Assert.Equal(0, SkillCatalog.Load(noGunnerSkills, OnlineSkillWorld.GunnerJob).Count);

        GameData noGunnerChr = OnlineSkillWorld.Data(gunnerCharacter: false);
        Assert.NotNull(noGunnerChr.GetCharacter(OnlineSkillWorld.SlayerJob));
        Assert.Null(noGunnerChr.GetCharacter(OnlineSkillWorld.GunnerJob));
        Assert.NotNull(OnlineSkillWorld.Data().GetCharacter(OnlineSkillWorld.GunnerJob));
    }

    [Fact]
    public void NoSyntheticSkillIdCollidesWithARegisteredRecipeInEitherJob()
    {
        SkillRecipes table = SkillRecipes.Default;
        foreach (int job in new[] { OnlineSkillWorld.SlayerJob, OnlineSkillWorld.GunnerJob })
        {
            foreach (int id in OnlineSkillWorld.SlayerActives.Concat(OnlineSkillWorld.SlayerPassives)
                         .Concat(OnlineSkillWorld.GunnerActives).Concat(OnlineSkillWorld.GunnerPassives))
            {
                Assert.Null(table.Find(job, id));
                Assert.Null(table.FindBuff(job, id));
                Assert.Null(table.FindGuard(job, id));
                Assert.Null(table.FindThrow(job, id));
                Assert.False(HeroSkills.IsImplemented(job, id));
            }
        }
    }

    [Fact]
    public void AnOnlineHeroOfEitherJobHasTheSlayerCatalogOnItsMainBookAndTheRightFallbackFlag()
    {
        HeroProgress slayer = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);
        HeroProgress gunner = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob);

        Assert.False(slayer.IsJobFallback);
        Assert.True(gunner.IsJobFallback);
        Assert.Equal(10, slayer.Skills.Catalog.Count);
        Assert.Equal(10, gunner.Skills.Catalog.Count);                                       // 非鬼剑士的主簿仍是职业 0 的目录(副本战斗用)
        Assert.Null(slayer.OnlineSkillView);
        Assert.Null(gunner.OnlineSkillView);
        Assert.Null(slayer.OnlineSkillReport);
        Assert.Null(gunner.OnlineSkillReport);
    }
}
