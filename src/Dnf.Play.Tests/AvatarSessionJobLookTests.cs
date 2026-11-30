using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角按服务端职业显示外观(T-E)的装扮会话(<see cref="AvatarSession.ForJob"/>):衣柜的底座是这个职业的基础形象(不带武器),
/// <see cref="AvatarSession.Sync"/> 时穿上服务端下发的武器(<see cref="HeroProgress.WornWeaponPath"/>)与时装(<see cref="HeroProgress.OnlineAvatarItems"/>),
/// 画不出来的整件跳过并计数(<see cref="AvatarSession.LookReport"/>),清单没变就不重读。鬼剑士与离线的会话(没有职业)的老行为由 <see cref="AvatarSessionTests"/> 钉着。
/// 不画像素,直接断言图层序列与图片路径;物品与素材全是合成的。
/// </summary>
public class AvatarSessionJobLookTests
{
    private const string BareNames = "skin coat_a pants_a shoes_a hair_a cap_a";

    private sealed class Rig : IDisposable
    {
        public Rig(int job = 2)
        {
            World = new LookWorld();
            Progress = World.NewOnlineHero(job);
            Session = AvatarSession.ForJob(World.Assets, Progress, JobLook.For(job), () => World.BareBase);
            Hero = NewHero(World.Base);                                                  // 主角一开始穿的是带起手武器的那套(城镇原来的外观)
        }

        public LookWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        private static TownHero NewHero(AvatarOutfit outfit)
        {
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            return new TownHero(outfit, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        /// <summary>服务端同步:身上的装备栏(槽 10 起)与时装(槽 0 到 9)。</summary>
        public OnlineItemSyncReport Apply(WardrobeFixture.Equ weapon, params WardrobeFixture.Equ[] avatars)
        {
            var worn = new List<OnlineItemSlotEntry>();
            if (weapon != null)
            {
                worn.Add(World.Slot(weapon));
            }
            return Progress.ApplyOnlineItems(LookWorld.Sync(worn, avatars.Select(a => World.Slot(a)).ToList()));
        }

        public string[] Paths() => Hero.Outfit.Layers.Select(l => l.ImagePath).ToArray();

        public string Names() => string.Join(" ", Hero.Outfit.Layers.Select(l => l.Name));

        public void Dispose()
        {
            World.Dispose();
        }
    }

    // ------------------------------------------------------------------ 底座与武器

    [Fact]
    public void TheJobSessionIsMarkedAndStartsFromTheBareBaseNotTheStarterWeapon()
    {
        using var rig = new Rig();

        Assert.True(rig.Session.IsJobLook);
        Assert.True(rig.Session.Ready);
        Assert.Null(rig.Session.LookReport);                                             // 还没同步过

        Assert.True(rig.Session.Sync(rig.Hero));                                         // 主角原来穿的带起手武器,换成职业的基础形象

        Assert.Same(rig.World.BareBase, rig.Hero.Outfit);
        Assert.Equal(BareNames, rig.Names());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), rig.Session.LookReport);
        Assert.False(rig.Session.Sync(rig.Hero));                                        // 已经一致
    }

    [Fact]
    public void AShowableServerWeaponIsWornAndTakingItOffMakesTheHeroEmptyHandedAgain()
    {
        using var rig = new Rig();

        rig.Apply(LookFixture.WeaponTwoLayer);
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Equal(BareNames + " swordb swordc", rig.Names());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 0, 0), rig.Session.LookReport);
        Assert.False(rig.Session.Sync(rig.Hero));

        rig.Apply(null);
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Equal(BareNames, rig.Names());                                            // 没有武器就是空手,不退回起手武器
        Assert.Equal(OnlineWeaponLook.None, rig.Session.LookReport.Value.Weapon);
    }

    [Fact]
    public void AServerWeaponThatCannotBeDrawnIsSkippedCountedAndLeavesTheHeroEmptyHanded()
    {
        using var rig = new Rig();

        rig.Apply(LookFixture.WeaponNoImage);
        rig.Session.Sync(rig.Hero);

        Assert.Equal(BareNames, rig.Names());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 0, 0), rig.Session.LookReport);
        Assert.False(rig.Session.Sync(rig.Hero));                                        // 再同步仍然空手,不抖
        Assert.Equal(OnlineWeaponLook.Skipped, rig.Session.LookReport.Value.Weapon);
    }

    [Theory]
    [InlineData(nameof(LookFixture.WeaponHalfImage))]
    [InlineData(nameof(LookFixture.WeaponOtherJob))]
    [InlineData(nameof(LookFixture.WeaponNoLayers))]
    public void EveryKindOfUnshowableWeaponIsSkippedTheSameWay(string which)
    {
        using var rig = new Rig();
        WardrobeFixture.Equ weapon = (WardrobeFixture.Equ)typeof(LookFixture).GetField(which).GetValue(null);

        rig.Apply(weapon);
        rig.Session.Sync(rig.Hero);

        Assert.Equal(BareNames, rig.Names());
        Assert.Equal(OnlineWeaponLook.Skipped, rig.Session.LookReport.Value.Weapon);
    }

    [Fact]
    public void ChangingTheWeaponChangesTheLookAndAnEarlierRejectionDoesNotStickToOtherWeapons()
    {
        using var rig = new Rig();

        rig.Apply(LookFixture.WeaponNoImage);
        rig.Session.Sync(rig.Hero);
        Assert.Equal(BareNames, rig.Names());

        rig.Apply(LookFixture.WeaponTwoLayer);                                           // 换一把画得出来的:穿上
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Equal(BareNames + " swordb swordc", rig.Names());
        Assert.Equal(OnlineWeaponLook.Shown, rig.Session.LookReport.Value.Weapon);

        rig.Apply(WardrobeFixture.WeaponOther);                                          // 再换一把:图片换成另一张
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Equal(BareNames + " swordb", rig.Names());
        Assert.Contains(WardrobeFixture.BladeOtherArt.Path, rig.Paths());
        Assert.DoesNotContain(LookFixture.TwoBackArt.Path, rig.Paths());

        rig.Apply(LookFixture.WeaponNoImage);                                            // 又换回画不出来的那把:空手,仍然计数
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Equal(BareNames, rig.Names());
        Assert.Equal(OnlineWeaponLook.Skipped, rig.Session.LookReport.Value.Weapon);
    }

    // ------------------------------------------------------------------ 时装

    [Fact]
    public void ServerFashionIsWornPartByPart()
    {
        using var rig = new Rig();

        rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.CoatOne);
        Assert.True(rig.Session.Sync(rig.Hero));

        Assert.Equal("coat_b skin coat_a pants_a shoes_a hair_a cap_a", rig.Names());
        string[] paths = rig.Paths();
        Assert.Contains(WardrobeFixture.HatArt.Path, paths);
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, paths);
        Assert.DoesNotContain(WardrobeFixture.CapDefaultArt.Path, paths);                // 默认的帽子与上衣被换掉
        Assert.DoesNotContain(WardrobeFixture.CoatDefaultArt.Path, paths);
        Assert.Contains(WardrobeFixture.PantsDefaultArt.Path, paths);                    // 没给的部位保持默认
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 2), rig.Session.LookReport);
    }

    [Fact]
    public void AllNineWearablePartsCanBeWornAtOnce()
    {
        using var rig = new Rig();

        rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.Hair, WardrobeFixture.Face, WardrobeFixture.CoatOne, WardrobeFixture.Pants,
            WardrobeFixture.Shoes, WardrobeFixture.Neck, WardrobeFixture.Belt, WardrobeFixture.SkinWorn);
        rig.Session.Sync(rig.Hero);

        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 9, 9), rig.Session.LookReport);
        Assert.Equal(102, rig.Hero.Outfit.SkinNumber);
    }

    [Fact]
    public void FashionThatCannotBeDrawnIsSkippedCountedAndTheDefaultOfThatPartStays()
    {
        using var rig = new Rig();

        rig.Apply(null, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat, WardrobeFixture.Aurora);
        rig.Session.Sync(rig.Hero);

        string[] paths = rig.Paths();
        Assert.Contains(WardrobeFixture.CoatDefaultArt.Path, paths);                     // 缺图的上衣没穿
        Assert.Contains(WardrobeFixture.HatArt.Path, paths);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 3, 1), rig.Session.LookReport);
        Assert.Equal(2, rig.Session.LookReport.Value.AvatarsSkipped);                    // 上衣缺图、灵气没有图层
    }

    [Fact]
    public void ThePartListIsOnlyReReadWhenTheServerListChangesAndEveryChangeIsFollowed()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.Hat);
        Assert.True(rig.Session.Sync(rig.Hero));
        AvatarOutfit hatOnly = rig.Hero.Outfit;

        rig.Apply(null, WardrobeFixture.Hat);                                            // 同样的清单:没有变化
        Assert.False(rig.Session.Sync(rig.Hero));
        Assert.Same(hatOnly, rig.Hero.Outfit);

        rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.Pants);                     // 多一件
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Contains(WardrobeFixture.PantsArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.HatArt.Path, rig.Paths());

        rig.Apply(null, WardrobeFixture.Pants);                                          // 少一件:帽子脱下,默认帽子回来
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.CapDefaultArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.PantsArt.Path, rig.Paths());

        rig.Apply(null);                                                                 // 清单空了:全部脱下,回到基础形象本身
        Assert.True(rig.Session.Sync(rig.Hero));
        Assert.Same(rig.World.BareBase, rig.Hero.Outfit);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), rig.Session.LookReport);
    }

    [Fact]
    public void AListChangeThatLeavesThePictureAloneDoesNotReWearTheUnchangedPartsOrRebuildTheOutfit()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.Hat);
        Assert.True(rig.Session.Sync(rig.Hero));
        AvatarOutfit hatOnly = rig.Hero.Outfit;
        AvatarItem hat = rig.Session.Wardrobe.Worn(EquipmentParts.HatAvatar);
        int version = rig.Session.Wardrobe.Version;
        Assert.NotNull(hat);

        rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.CoatNoImage);               // 清单多了一件画不出来的上衣:清单变了,画面没变
        Assert.False(rig.Session.Sync(rig.Hero));
        Assert.Same(hatOnly, rig.Hero.Outfit);                                           // 帽子那一格的编号没变:不重读不重穿,衣柜的产出还是同一个对象
        Assert.Same(hat, rig.Session.Wardrobe.Worn(EquipmentParts.HatAvatar));
        Assert.Equal(version, rig.Session.Wardrobe.Version);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 1), rig.Session.LookReport);

        rig.Apply(null, WardrobeFixture.Hat);                                            // 画不出来的那件又去掉:清单又变了,画面还是没变
        Assert.False(rig.Session.Sync(rig.Hero));
        Assert.Same(hatOnly, rig.Hero.Outfit);
        Assert.Same(hat, rig.Session.Wardrobe.Worn(EquipmentParts.HatAvatar));
        Assert.Equal(version, rig.Session.Wardrobe.Version);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), rig.Session.LookReport);
    }

    [Fact]
    public void AFashionTakenOffAndLaterPutOnAgainIsWornAgain()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.Hat);
        rig.Session.Sync(rig.Hero);
        rig.Apply(null);                                                                 // 脱下
        rig.Session.Sync(rig.Hero);
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, rig.Paths());

        rig.Apply(null, WardrobeFixture.Hat);                                            // 同一件再穿上:不能因为"这件已经处理过"就不穿了
        Assert.True(rig.Session.Sync(rig.Hero));

        Assert.Contains(WardrobeFixture.HatArt.Path, rig.Paths());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), rig.Session.LookReport);
    }

    [Fact]
    public void AFashionTakenOffIsNoLongerCountedAsShownEvenWhenOtherFashionIsStillNotDrawable()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.Hat);
        rig.Session.Sync(rig.Hero);

        rig.Apply(null, WardrobeFixture.Pants, WardrobeFixture.CoatNoImage);             // 帽子脱下;换成穿得上的裤子和缺图的上衣
        rig.Session.Sync(rig.Hero);

        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, rig.Paths());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 1), rig.Session.LookReport);   // 下发 2 件,只穿上裤子:脱下的帽子不再算,不会把缺图的上衣"凑"成穿上了
    }

    [Fact]
    public void AServerFashionOfTheSamePartIsSwappedForTheNewOne()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.CoatOne);
        rig.Session.Sync(rig.Hero);
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());

        rig.Apply(null, WardrobeFixture.CoatTwo);
        Assert.True(rig.Session.Sync(rig.Hero));

        Assert.Contains(WardrobeFixture.CoatTwoArt.Path, rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatOneBackArt.Path, rig.Paths());          // 旧上衣的后层也走了
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), rig.Session.LookReport);
    }

    [Fact]
    public void ANewServerFashionThatCannotBeDrawnTakesTheOldOneOffInsteadOfKeepingIt()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.CoatOne);
        rig.Session.Sync(rig.Hero);

        rig.Apply(null, WardrobeFixture.CoatNoImage);
        Assert.True(rig.Session.Sync(rig.Hero));

        Assert.DoesNotContain(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.CoatDefaultArt.Path, rig.Paths());               // 默认上衣回来(不留着服务端已经换掉的旧上衣)
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);
    }

    [Fact]
    public void WeaponAndFashionTogetherAndEachChangeLeavesTheOtherAlone()
    {
        using var rig = new Rig();
        rig.Apply(LookFixture.WeaponTwoLayer, WardrobeFixture.Hat);
        rig.Session.Sync(rig.Hero);
        Assert.Equal(BareNames + " swordb swordc", rig.Names());
        Assert.Contains(WardrobeFixture.HatArt.Path, rig.Paths());

        rig.Apply(WardrobeFixture.WeaponOther, WardrobeFixture.Hat);                     // 只换武器:帽子不动
        rig.Session.Sync(rig.Hero);
        Assert.Contains(WardrobeFixture.HatArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.BladeOtherArt.Path, rig.Paths());

        rig.Apply(WardrobeFixture.WeaponOther);                                          // 只脱帽子:武器不动
        rig.Session.Sync(rig.Hero);
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.BladeOtherArt.Path, rig.Paths());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 0, 0), rig.Session.LookReport);
    }

    [Fact]
    public void TheReportCarriesTheJobOfTheLook()
    {
        using var rig = new Rig(job: 5);

        rig.Session.Sync(rig.Hero);

        Assert.Equal(5, rig.Session.LookReport.Value.Job);
    }

    // ------------------------------------------------------------------ 属性与边界

    [Fact]
    public void ServerFashionAddsNoStatsBecauseItIsOnlyAppearance()
    {
        using var rig = new Rig();
        rig.Apply(null, WardrobeFixture.Hat);
        rig.Session.Sync(rig.Hero);
        string hatPath = rig.World.Info(WardrobeFixture.Hat).Path;

        EquipmentStats Read(string path) => HeroLook.SameEquipPath(path, hatPath) ? new EquipmentStats(500, 300) : default;

        EquipmentStats raw = HeroPanel.WornEquipment(Read, rig.Hero, rig.Progress);
        EquipmentStats stats = rig.Session.WornStats(Read, rig.Hero);

        Assert.Equal((500, 300), (raw.PhysicalAttack, raw.MagicalAttack));               // 对照:不滤的话帽子的数值会混进来
        Assert.Equal((0, 0), (stats.PhysicalAttack, stats.MagicalAttack));
    }

    [Fact]
    public void AnOfflineHeroNeverGetsAReportAndTheOldBehaviourStaysWhenNoJobIsGiven()
    {
        using var world = new LookWorld();
        HeroProgress offline = ExpTests.Progress(level: 5);
        AvatarSession session = AvatarSession.ForJob(world.Assets, offline, JobLook.For(2), () => world.BareBase);
        AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
        var hero = new TownHero(world.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);

        session.Sync(hero);
        Assert.Null(session.LookReport);                                                 // 离线主角不记对账

        var plain = new AvatarSession(world.Assets, offline, () => world.Base, WardrobeFixture.WeaponStart.Path);
        Assert.False(plain.IsJobLook);
        Assert.Null(plain.LookReport);
        plain.Sync(hero);
        Assert.Null(plain.LookReport);
    }

    [Fact]
    public void AJobSessionDemandsALookAndAssetsAndReportsNotReadyWhenTheBaseCannotBeRead()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero(2);

        Assert.Throws<ArgumentNullException>(() => AvatarSession.ForJob(world.Assets, progress, null));
        Assert.Throws<ArgumentNullException>(() => AvatarSession.ForJob(null, progress, JobLook.For(2)));
        Assert.Throws<ArgumentNullException>(() => AvatarSession.ForJob(world.Assets, null, JobLook.For(2)));

        AvatarSession broken = AvatarSession.ForJob(world.Assets, progress, JobLook.For(4));    // 牧师没有任何默认外观件
        Assert.False(broken.Ready);
        Assert.True(broken.IsJobLook);

        AvatarSession fromScripts = AvatarSession.ForJob(world.Assets, progress, JobLook.For(2));   // 不给底座:读枪手的默认外观件
        Assert.True(fromScripts.Ready);
        Assert.Equal(new[] { "skin", "coat_a", "hair_a" }, fromScripts.Wardrobe.Current.Layers.Select(l => l.Name));
    }
}
