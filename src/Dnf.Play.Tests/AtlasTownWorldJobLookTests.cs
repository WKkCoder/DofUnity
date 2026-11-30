using Dnf.Data;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 城镇世界的"按职业显示外观"开关(T-E 的 <see cref="AtlasTownWorld.UseJobLook"/> 与 <see cref="TownWorld.CreateSession"/> 的 <c>chrPath</c>):
/// 联网主角按服务端职业画时,造城镇会话用这个职业的角色脚本(站立、走、跑)与基础形象;基础形象读不出来就不接受、仍是老行为;不调用就一字不变。
/// 合成素材里没有可玩的地图与真实角色的动画,这里只验证"走的是哪条路":职业这条路读的是这个职业的角色脚本,老路读的是鬼剑士的演示外观。
/// 真实数据上的完整城镇会话由命令行的 <c>job-look-check</c> 逐职业核对。
/// </summary>
public class AtlasTownWorldJobLookTests
{
    private static TownAtlas OneAreaAtlas() => TownKit.Atlas((1, new[] { new KitArea(1) }));

    [Fact]
    public void UseJobLookDemandsALook()
    {
        using var world = new LookWorld();
        var town = new AtlasTownWorld(world.Assets, OneAreaAtlas(), 1, withSplashes: false);

        Assert.Throws<ArgumentNullException>(() => town.UseJobLook(null));
    }

    [Fact]
    public void ALookWhoseBaseOutfitCannotBeReadIsNotAccepted()
    {
        using var world = new LookWorld();
        var town = new AtlasTownWorld(world.Assets, OneAreaAtlas(), 1, withSplashes: false);

        Assert.False(town.UseJobLook(JobLook.For(4)));                                   // 牧师:有角色脚本,没有任何默认外观件
        Assert.False(town.UseJobLook(JobLook.For(6)));                                   // 盗贼:这份素材里连角色脚本都没有
    }

    [Fact]
    public void AReadableLookIsAcceptedAndTheTownSessionThenComesFromTheJobPath()
    {
        using var world = new LookWorld();
        var town = new AtlasTownWorld(world.Assets, OneAreaAtlas(), 1, withSplashes: false);
        var nowhere = new TownPlace(1, 99);                                              // 图册里没有的区域

        // 没调用之前走老路:造鬼剑士的演示外观,合成素材里没有它,报的是别的错
        DnfFormatException before = Assert.Throws<DnfFormatException>(() => town.Create(nowhere));
        Assert.DoesNotContain("城镇图册里没有这块区域", before.Message);

        Assert.True(town.UseJobLook(JobLook.For(2)));

        // 之后走职业这条路:直接按图册造会话,报的是区域找不到
        DnfFormatException after = Assert.Throws<DnfFormatException>(() => town.Create(nowhere));
        Assert.Contains("城镇图册里没有这块区域", after.Message);
    }

    [Fact]
    public void TheTownSessionOfAnAcceptedLookReadsTheCharacterScriptOfThatJobAndNotTheSwordmans()
    {
        using var world = new LookWorld();
        var town = new AtlasTownWorld(world.Assets, OneAreaAtlas(), 1, withSplashes: false);
        Assert.True(town.UseJobLook(JobLook.For(2)));

        // 区域在、合成素材里没有它的地图;主角先于地图读,所以报错里写的是主角读的那份角色脚本
        DnfFormatException error = Assert.Throws<DnfFormatException>(() => town.Create(new TownPlace(1, 1)));

        Assert.Contains(LookFixture.GunnerChr, error.Message);
        Assert.DoesNotContain(DemoHero.SwordmanChrPath, error.Message);
    }

    [Fact]
    public void ARejectedLookLeavesThePreviouslyAcceptedOneInPlace()
    {
        using var world = new LookWorld();
        var town = new AtlasTownWorld(world.Assets, OneAreaAtlas(), 1, withSplashes: false);
        Assert.True(town.UseJobLook(JobLook.For(2)));

        Assert.False(town.UseJobLook(JobLook.For(4)));

        DnfFormatException after = Assert.Throws<DnfFormatException>(() => town.Create(new TownPlace(1, 99)));
        Assert.Contains("城镇图册里没有这块区域", after.Message);
    }

    [Fact]
    public void TheSessionReadsTheCharacterScriptOfTheGivenJobAndNotTheSwordmans()
    {
        using var world = new LookWorld();
        TownAtlas atlas = OneAreaAtlas();
        var place = new TownPlace(1, 1);                                                 // 区域在,但合成素材里没有它的地图;主角先于地图读,角色脚本缺什么就先报什么

        DnfFormatException gunner = Assert.Throws<DnfFormatException>(() => TownWorld.CreateSession(world.Assets, atlas, place, world.BareBase, LookFixture.GunnerChr));
        DnfFormatException swordman = Assert.Throws<DnfFormatException>(() => TownWorld.CreateSession(world.Assets, atlas, place, world.BareBase));

        Assert.Contains(LookFixture.GunnerChr, gunner.Message);                           // 给了角色脚本就读它
        Assert.DoesNotContain(LookFixture.GunnerChr, swordman.Message);                   // 不给还是读鬼剑士的
        Assert.Contains(DemoHero.SwordmanChrPath, swordman.Message);
    }

    [Fact]
    public void TheSessionStillDemandsItsMandatoryArguments()
    {
        using var world = new LookWorld();
        TownAtlas atlas = OneAreaAtlas();

        Assert.Throws<ArgumentNullException>(() => TownWorld.CreateSession(null, atlas, new TownPlace(1, 1), world.BareBase, LookFixture.GunnerChr));
        Assert.Throws<ArgumentNullException>(() => TownWorld.CreateSession(world.Assets, null, new TownPlace(1, 1), world.BareBase, LookFixture.GunnerChr));
        DnfFormatException missing = Assert.Throws<DnfFormatException>(() => TownWorld.CreateSession(world.Assets, atlas, new TownPlace(1, 99), world.BareBase, LookFixture.GunnerChr));
        Assert.Contains("1/99", missing.Message);
    }
}
