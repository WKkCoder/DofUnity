using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角外观的起点(T-D 的降险办法):选中角色在角色列表里的紧凑装备记录(槽 0 到 9 时装、槽 10 武器)。
/// 它在进城前就有,所以进城后"自己的详细视图"解不开时外观照样对;一旦收到带装备数据的包,就以那个包为准(起点作废)。
/// 起点只管外观,不进装备栏、不影响副本战斗用的武器。夹具见 <see cref="LookWorld"/>。
/// </summary>
public class HeroProgressLookSeedTests
{
    private static OnlineCharacterEquip Equip(int slot, uint code) => new((byte)slot, code, 0, 0, 0, 0);

    private static OnlineCharacterEquip Equip(LookWorld world, WardrobeFixture.Equ equ)
    {
        ItemInfo info = world.Info(equ);
        return Equip(info.Part, (uint)info.Code);
    }

    private static OnlineHeroProfile ProfileWith(int job, params OnlineCharacterEquip[] equips)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("Hero900"), 0, (byte)job, 0, 20, 0, 0, equips, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    private static HeroProgress Hero(LookWorld world, params OnlineCharacterEquip[] equips)
    {
        return HeroProgress.CreateOnline(world.Data, null, ProfileWith(2, equips));
    }

    private static int[] Codes(HeroProgress progress) => progress.OnlineAvatarItems.Select(i => i.Code).ToArray();

    // ------------------------------------------------------------------ 档案:从紧凑记录里挑出与外观有关的

    [Fact]
    public void TheProfileKeepsOnlyTheLookSlotsOfTheCompactRecordInRecordOrder()
    {
        using var world = new LookWorld();
        OnlineHeroProfile profile = ProfileWith(2,
            Equip(10, 7000),        // 武器
            Equip(0, 1000),         // 时装
            Equip(3, 0),            // 编号 0 = 空槽
            Equip(9, 2000),         // 灵气也留(能不能画是衣柜的事)
            Equip(11, 3000),        // 称号:与外观无关
            Equip(12, 4000));       // 紧凑记录里本来没有,出现了也不要

        Assert.Equal(new[] { (10, 7000u), (0, 1000u), (9, 2000u) }, profile.AppearanceSeed.Select(e => ((int)e.Slot, e.ItemCode)).ToArray());
        Assert.Equal(6, profile.AppearanceEquipCount);   // 原来的数量字段不变:还是记录条数
    }

    [Fact]
    public void ARealShapedCompactRecordOfTwelveSlotsStartsTenFashionPartsAndTheWeaponAndNeverTheTitle()
    {
        using var world = new LookWorld();
        WardrobeFixture.Equ[] fashion =
        {
            WardrobeFixture.Hat, WardrobeFixture.Hair, WardrobeFixture.Face, WardrobeFixture.CoatOne, WardrobeFixture.Pants,
            WardrobeFixture.Shoes, WardrobeFixture.Neck, WardrobeFixture.Belt, WardrobeFixture.SkinWorn, WardrobeFixture.Aurora,
        };
        // 真服上高等级神枪手的角色列表紧凑记录的形状(指挥官只读观察,编号与物品是合成的):12 条,槽 0 到 11 一槽一条——0 到 9 时装、10 武器、11 称号
        OnlineCharacterEquip[] record = fashion.Select(f => Equip(world, f))
            .Append(Equip(world, WardrobeFixture.WeaponStart))
            .Append(Equip(11, 123456))                                                      // 称号:与外观无关,目录里也没有这个编号
            .ToArray();
        Assert.Equal(12, record.Length);

        OnlineHeroProfile profile = ProfileWith(2, record);

        Assert.Equal(Enumerable.Range(0, 11), profile.AppearanceSeed.Select(e => (int)e.Slot));   // 起点取槽 0 到 10,称号槽 11 不要
        Assert.Equal(12, profile.AppearanceEquipCount);

        HeroProgress progress = HeroProgress.CreateOnline(world.Data, null, profile);

        Assert.Equal(fashion.Select(f => world.Info(f).Code), Codes(progress));            // 十个部位一个不少,按部位从小到大(灵气也在清单里,画不画是衣柜的事)
        Assert.Equal(1, progress.OnlineAvatarVersion);
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);
        Assert.Equal(0, progress.EquippedCount);                                           // 起点不进装备栏
        Assert.Null(progress.WeaponPath);

        // 穿上身:灵气画不出来(跳过并计数),其余九件与武器都穿上
        AvatarSession session = AvatarSession.ForJob(world.Assets, progress, JobLook.For(2), () => world.BareBase);
        TownHero hero = NewHero(world);
        session.Sync(hero);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 10, 9), session.LookReport);
        Assert.Equal(102, hero.Outfit.SkinNumber);
        Assert.Contains(WardrobeFixture.BladeStartArt.Path, hero.Outfit.Layers.Select(l => l.ImagePath));

        // 进城后自己的详细视图到了:槽 0 到 10 与紧凑记录逐槽相同,另带称号与槽 12 到 21 的十件装备(这里的编号目录里都没有,只验证它们不动外观)
        var worn = new List<OnlineItemSlotEntry> { world.Slot(WardrobeFixture.WeaponStart), new OnlineItemSlotEntry(11, 123456) };
        for (int slot = 12; slot <= 21; slot++)
        {
            worn.Add(new OnlineItemSlotEntry((ushort)slot, (uint)(700100 + slot)));
        }
        progress.ApplyOnlineItems(LookWorld.Sync(worn, fashion.Select(f => world.Slot(f)).ToList()));

        Assert.Equal(1, progress.OnlineAvatarVersion);                                     // 清单与起点一致:版本不变
        Assert.False(session.Sync(hero));                                                  // 外观不重换
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 10, 9), session.LookReport);
        Assert.Equal(fashion.Select(f => world.Info(f).Code), Codes(progress));
    }

    [Fact]
    public void AMissingEntryInTheCompactRecordIsIgnoredWithoutAnException()
    {
        OnlineHeroProfile profile = ProfileWith(2, null, Equip(10, 7000), null);

        Assert.Equal(new[] { (10, 7000u) }, profile.AppearanceSeed.Select(e => ((int)e.Slot, e.ItemCode)).ToArray());
    }

    [Fact]
    public void AProfileWithoutARecordHasAnEmptySeed()
    {
        Assert.Empty(LookWorld.Profile(2).AppearanceSeed);
    }

    // ------------------------------------------------------------------ 起点只管外观

    [Fact]
    public void TheCompactRecordIsTheStartOfTheLookAndOnlyOfTheLook()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.CoatOne), Equip(world, WardrobeFixture.Hat), Equip(world, WardrobeFixture.WeaponStart));

        Assert.Equal(new[] { world.Info(WardrobeFixture.Hat).Code, world.Info(WardrobeFixture.CoatOne).Code }, Codes(progress));   // 按部位从小到大
        Assert.Equal(1, progress.OnlineAvatarVersion);
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);

        // 不进装备栏、不影响副本战斗用的武器与装备数
        Assert.Equal(0, progress.EquippedCount);
        Assert.Null(progress.WeaponPath);
    }

    [Fact]
    public void ARecordWithoutLookItemsLeavesTheHeroAsItWas()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world);

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(0, progress.OnlineAvatarVersion);
        Assert.Null(progress.WornWeaponPath);
    }

    [Fact]
    public void UnknownItemsWrongPartsAndNonWeaponsInTheWeaponSlotAreIgnored()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world,
            Equip(0, 999999999),                                              // 查不到的编号
            Equip(1, (uint)world.Info(WardrobeFixture.Hat).Code),             // 帽子放在头发槽:部位对不上
            Equip(3, (uint)world.Info(WardrobeFixture.CoatOne).Code),         // 这一件是对的
            Equip(10, (uint)world.Info(WardrobeFixture.Hat).Code),            // 武器槽里是帽子:不是武器
            Equip(11, 123456));                                                // 称号

        Assert.Equal(new[] { world.Info(WardrobeFixture.CoatOne).Code }, Codes(progress));
        Assert.Null(progress.WornWeaponPath);
    }

    [Fact]
    public void AnUnknownCodeInTheWeaponSlotIsIgnoredWithoutAnException()
    {
        using var world = new LookWorld();

        HeroProgress progress = Hero(world, Equip(10, 424242));

        Assert.Null(progress.WornWeaponPath);
        Assert.Empty(progress.OnlineAvatarItems);
    }

    [Fact]
    public void AStackableWhoseScriptCarriesAWeaponPartIsStillNotAWeapon()
    {
        using var world = new LookWorld();

        HeroProgress progress = Hero(world, Equip(10, (uint)LookWorld.OddStackableCode));

        Assert.Null(progress.WornWeaponPath);                                            // 种类是可叠加物品:部位号读成武器也不当武器穿
    }

    [Fact]
    public void TheLastEntryOfASlotWins()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        int shown = progress.SeedOnlineLook(new[]
        {
            world.Slot(WardrobeFixture.Hat), world.Slot(WardrobeFixture.HatOtherJob),
            world.Slot(WardrobeFixture.WeaponStart), world.Slot(WardrobeFixture.WeaponOther),
        });

        Assert.Equal(2, shown);
        Assert.Equal(new[] { world.Info(WardrobeFixture.HatOtherJob).Code }, Codes(progress));
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WornWeaponPath);
    }

    [Fact]
    public void SeedingReturnsTheNumberOfItemsKept()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        Assert.Equal(0, progress.SeedOnlineLook(null));
        Assert.Equal(0, progress.SeedOnlineLook(new OnlineItemSlotEntry[] { null }));
        Assert.Equal(3, progress.SeedOnlineLook(new[] { world.Slot(WardrobeFixture.Hat), world.Slot(WardrobeFixture.CoatOne), world.Slot(WardrobeFixture.WeaponStart) }));
    }

    // ------------------------------------------------------------------ 装备数据一到就以它为准

    [Fact]
    public void ASnapshotWithEquipmentDataReplacesTheSeedAsAWhole()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.Hat), Equip(world, WardrobeFixture.CoatOne), Equip(world, WardrobeFixture.WeaponStart));

        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponOther) }, new[] { world.Slot(WardrobeFixture.Hair) }));

        Assert.Equal(new[] { world.Info(WardrobeFixture.Hair).Code }, Codes(progress));                  // 帽子与上衣不在新清单里:脱下
        Assert.Equal(2, progress.OnlineAvatarVersion);
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WornWeaponPath);
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WeaponPath);                 // 现在装备栏里有了
    }

    [Fact]
    public void AGenuineButEmptyEquipmentSnapshotClearsTheSeedToo()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.Hat), Equip(world, WardrobeFixture.WeaponStart));

        progress.ApplyOnlineItems(LookWorld.Sync(null, null));

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Null(progress.WornWeaponPath);                       // 武器也不能靠起点冒出来:装备数据说了没穿
    }

    [Fact]
    public void ASnapshotWithTheSameLookKeepsTheVersion()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.Hat), Equip(world, WardrobeFixture.WeaponStart));

        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, new[] { world.Slot(WardrobeFixture.Hat) }));

        Assert.Equal(1, progress.OnlineAvatarVersion);               // 进城的视图与角色列表一致:清单没变,外观不用重换
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);
    }

    [Fact]
    public void DataWithoutEquipmentDataKeepsTheSeed()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.Hat), Equip(world, WardrobeFixture.WeaponStart));
        var goldOnly = new OnlineItemSyncData(hasGold: true, gold: 7, bagEntries: null, quickEntries: null, wornEquips: null, hasBagData: false, hasEquipData: false);

        progress.ApplyOnlineItems(goldOnly);

        Assert.Equal(7L, progress.Gold);
        Assert.Equal(new[] { world.Info(WardrobeFixture.Hat).Code }, Codes(progress));
        Assert.Equal(1, progress.OnlineAvatarVersion);
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);
    }

    [Fact]
    public void SeedingAfterEquipmentDataArrivedDoesNothing()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.Hair) }));

        int shown = progress.SeedOnlineLook(new[] { world.Slot(WardrobeFixture.Hat), world.Slot(WardrobeFixture.WeaponStart) });

        Assert.Equal(0, shown);
        Assert.Equal(new[] { world.Info(WardrobeFixture.Hair).Code }, Codes(progress));
        Assert.Null(progress.WornWeaponPath);
    }

    // ------------------------------------------------------------------ 离线主角没有

    [Fact]
    public void AnOfflineHeroCannotBeSeeded()
    {
        using var world = new LookWorld();
        HeroProgress offline = ExpTests.Progress(level: 5);

        Assert.Throws<InvalidOperationException>(() => offline.SeedOnlineLook(new[] { world.Slot(WardrobeFixture.Hat) }));
        Assert.Empty(offline.OnlineAvatarItems);
        Assert.Null(offline.WornWeaponPath);
    }

    // ------------------------------------------------------------------ 外观上身(装扮会话)

    private static TownHero NewHero(LookWorld world)
    {
        AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
        return new TownHero(world.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
    }

    [Fact]
    public void TheSeedDressesTheJobLookBeforeAnyEquipmentDataArrives()
    {
        using var world = new LookWorld();
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.CoatOne), Equip(world, WardrobeFixture.WeaponStart));
        AvatarSession session = AvatarSession.ForJob(world.Assets, progress, JobLook.For(2), () => world.BareBase);
        TownHero hero = NewHero(world);

        session.Sync(hero);

        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 1, 1), session.LookReport);
        string[] paths = hero.Outfit.Layers.Select(l => l.ImagePath).ToArray();
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, paths);
        Assert.Contains(WardrobeFixture.BladeStartArt.Path, paths);
    }

    [Fact]
    public void TheSeedLeavesTheSwordmanSessionsWeaponRuleAndItsReportAlone()
    {
        using var world = new LookWorld();
        // 紧凑记录里有一把武器与一件上衣;装备栏里什么也没有
        HeroProgress progress = Hero(world, Equip(world, WardrobeFixture.WeaponOther), Equip(world, WardrobeFixture.CoatOne));
        var session = new AvatarSession(world.Assets, progress, () => world.Base, WardrobeFixture.WeaponStart.Path);   // 鬼剑士的老外观会话
        TownHero hero = NewHero(world);

        session.Sync(hero);

        Assert.False(session.IsJobLook);
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WornWeaponPath);                 // 起点里有这把
        Assert.Null(progress.WeaponPath);                                                                     // 战斗用的那一侧没有
        string[] paths = hero.Outfit.Layers.Select(l => l.ImagePath).ToArray();
        Assert.Contains(WardrobeFixture.BladeStartArt.Path, paths);                                           // 老路径照旧:穿着起手武器
        Assert.DoesNotContain(WardrobeFixture.BladeOtherArt.Path, paths);                                     // 起点里的那把没有被它画出来
        Assert.Equal(new OnlineLookReport(0, OnlineWeaponLook.None, 1, 1), session.LookReport);              // 没去画那一把,不记成"跳过";时装照穿
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, paths);
    }
}
