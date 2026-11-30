using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角进度里与外观相关的两块(T-E):服务端下发的武器的两个出口(<see cref="HeroProgress.WornWeaponPath"/> 给城镇外观、
/// <see cref="HeroProgress.WeaponPath"/> 给副本战斗并可被 <see cref="HeroProgress.RestrictCombatWeapon"/> 限定),以及服务端下发的时装清单
/// (<see cref="HeroProgress.OnlineAvatarItems"/> 与它的变化次数)。装备栏同步本身与鬼剑士的老行为由 <see cref="OnlineHeroItemSyncTests"/> 一类的旧测试钉着。
/// </summary>
public class HeroProgressOnlineLookTests
{
    // ------------------------------------------------------------------ 武器的两个出口

    [Fact]
    public void ThereAreNoWeaponPathsWithoutAServerWeapon()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        Assert.Null(progress.WornWeaponPath);
        Assert.Null(progress.WeaponPath);
    }

    [Fact]
    public void TheServerWeaponIsTheTownLookAndTheCombatWeaponWhenNothingRestrictsIt()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        string expected = world.Info(WardrobeFixture.WeaponStart).Path;
        Assert.Equal(expected, progress.WornWeaponPath);
        Assert.Equal(expected, progress.WeaponPath);
    }

    [Fact]
    public void ARestrictionHidesTheWeaponFromCombatButNotFromTheTownLook()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        progress.RestrictCombatWeapon(_ => false);

        Assert.Null(progress.WeaponPath);                                                // 战斗这一侧退回起手武器
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);   // 城镇外观不受限
    }

    [Fact]
    public void ARestrictionThatAllowsTheWeaponChangesNothing()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        progress.RestrictCombatWeapon(_ => true);

        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WeaponPath);
    }

    [Fact]
    public void TheRestrictionIsAskedOncePerWeaponAndTheWeaponItWasAskedAbout()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        var asked = new List<string>();
        progress.RestrictCombatWeapon(item =>
        {
            asked.Add(item.Path);
            return item.Path == world.Info(WardrobeFixture.WeaponOther).Path;
        });
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        Assert.Null(progress.WeaponPath);
        Assert.Null(progress.WeaponPath);
        Assert.Single(asked);                                                            // 同一把只问一次
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, asked[0]);

        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponOther) }, null));   // 换一把:重新问,这把能打
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WeaponPath);
        Assert.Equal(world.Info(WardrobeFixture.WeaponOther).Path, progress.WeaponPath);
        Assert.Equal(2, asked.Count);

        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));   // 换回第一把:又是一把"新穿上的",重新问
        Assert.Null(progress.WeaponPath);
        Assert.Equal(3, asked.Count);
    }

    [Fact]
    public void ARestrictionThatThrowsMeansTheWeaponIsNotUsedInCombat()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        progress.RestrictCombatWeapon(_ => throw new InvalidOperationException("筛子自己出错"));

        Assert.Null(progress.WeaponPath);                                                // 不抛、按"不让用"处理
        Assert.NotNull(progress.WornWeaponPath);
    }

    [Fact]
    public void RemovingTheRestrictionAndInstallingAnotherOneStartsFromScratch()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));
        progress.RestrictCombatWeapon(_ => false);
        Assert.Null(progress.WeaponPath);

        progress.RestrictCombatWeapon(null);                                             // 摘掉筛子:和没装过一样
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WeaponPath);

        int asked = 0;
        progress.RestrictCombatWeapon(_ => { asked++; return true; });                   // 重新装:上一次的答案不沿用,同一把武器重新问
        Assert.NotNull(progress.WeaponPath);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void ARestrictionDoesNotTouchAHeroWithoutAWeapon()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        int asked = 0;

        progress.RestrictCombatWeapon(_ => { asked++; return false; });

        Assert.Null(progress.WeaponPath);
        Assert.Equal(0, asked);                                                          // 没武器不用问
    }

    [Fact]
    public void TheSwordmanRestrictionDeniesAWeaponTheSwordmanCannotShowAndDemandsItsArguments()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        progress.ApplyOnlineItems(LookWorld.Sync(new[] { world.Slot(WardrobeFixture.WeaponStart) }, null));

        Assert.Throws<ArgumentNullException>(() => HeroLook.RestrictCombatToSwordman(null, progress));
        Assert.Throws<ArgumentNullException>(() => HeroLook.RestrictCombatToSwordman(world.Assets, null));
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WeaponPath);   // 没装之前不受限

        HeroLook.RestrictCombatToSwordman(world.Assets, progress);

        Assert.Null(progress.WeaponPath);                                                // 合成素材里没有剑魂的角色脚本:任何武器鬼剑士都穿不出来
        Assert.Equal(world.Info(WardrobeFixture.WeaponStart).Path, progress.WornWeaponPath);
    }

    [Theory]
    [InlineData(nameof(WardrobeFixture.WeaponStart), true)]
    [InlineData(nameof(LookFixture.WeaponTwoLayer), true)]
    [InlineData(nameof(LookFixture.WeaponHalfImage), false)]
    [InlineData(nameof(LookFixture.WeaponNoImage), false)]
    [InlineData(nameof(LookFixture.WeaponBrokenImage), false)]
    [InlineData(nameof(LookFixture.WeaponNoLayers), false)]
    [InlineData(nameof(WardrobeFixture.CoatOne), false)]
    public void AWeaponHasShowableLayersOnlyWhenItIsAWeaponWithEveryLayerImageReadable(string which, bool expected)
    {
        using var world = new LookWorld();
        WardrobeFixture.Equ equ = which switch
        {
            nameof(WardrobeFixture.WeaponStart) => WardrobeFixture.WeaponStart,
            nameof(LookFixture.WeaponTwoLayer) => LookFixture.WeaponTwoLayer,
            nameof(LookFixture.WeaponHalfImage) => LookFixture.WeaponHalfImage,
            nameof(LookFixture.WeaponNoImage) => LookFixture.WeaponNoImage,
            nameof(LookFixture.WeaponBrokenImage) => LookFixture.WeaponBrokenImage,
            nameof(LookFixture.WeaponNoLayers) => LookFixture.WeaponNoLayers,
            _ => WardrobeFixture.CoatOne,
        };
        AvatarItem read = AvatarItem.Read(world.Assets, world.Class, equ.FullPath);

        Assert.Equal(expected, HeroLook.HasShowableLayers(world.Assets, read));
    }

    [Fact]
    public void ShowableLayersNeedAnItemAndAssets()
    {
        using var world = new LookWorld();

        Assert.False(HeroLook.HasShowableLayers(world.Assets, null));
        Assert.Throws<ArgumentNullException>(() => HeroLook.HasShowableLayers(null, null));
    }

    // ------------------------------------------------------------------ 时装清单

    [Fact]
    public void ServerFashionIsRecordedByPartAndKeptOutOfTheEquipmentTab()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        OnlineItemSyncReport report = progress.ApplyOnlineItems(LookWorld.Sync(
            new[] { world.Slot(WardrobeFixture.WeaponStart) },
            new[] { world.Slot(WardrobeFixture.CoatOne), world.Slot(WardrobeFixture.Hat) }));      // 故意倒着给,清单要按部位排

        Assert.Equal(new[] { 0, 3 }, progress.OnlineAvatarItems.Select(i => i.Part));
        Assert.Equal(new[] { world.CodeOf(WardrobeFixture.Hat), world.CodeOf(WardrobeFixture.CoatOne) }, progress.OnlineAvatarItems.Select(i => i.Code));
        Assert.Equal(2, report.AvatarsApplied);
        Assert.Equal(1, report.EquipsApplied);                                           // 装备栏只有武器那一件
        Assert.Equal(1, progress.EquippedCount);
        Assert.Null(progress.Worn.Get(EquipmentParts.Coat));
    }

    [Fact]
    public void TheFashionVersionOnlyMovesWhenTheListOfWornPartsChanges()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        Assert.Equal(0, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.Hat) }));
        Assert.Equal(1, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.Hat) }));   // 一模一样
        Assert.Equal(1, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.Hat), world.Slot(WardrobeFixture.Pants) }));   // 多一件
        Assert.Equal(2, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.Hat), world.Slot(WardrobeFixture.Shoes) }));   // 换一件(裤子→鞋)
        Assert.Equal(3, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.CoatOne), world.Slot(WardrobeFixture.Shoes) }));   // 同时换与去
        Assert.Equal(4, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.CoatTwo), world.Slot(WardrobeFixture.Shoes) }));   // 同一部位换了另一件
        Assert.Equal(5, progress.OnlineAvatarVersion);

        progress.ApplyOnlineItems(LookWorld.Sync(null, null));                           // 全脱
        Assert.Equal(6, progress.OnlineAvatarVersion);
        Assert.Empty(progress.OnlineAvatarItems);

        progress.ApplyOnlineItems(LookWorld.Sync(null, null));                           // 本来就空
        Assert.Equal(6, progress.OnlineAvatarVersion);
    }

    [Fact]
    public void ANewEnhancementLevelOfTheSameFashionIsNotAChangeOfLook()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint code = (uint)world.CodeOf(WardrobeFixture.Hat);

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { new OnlineItemSlotEntry(0, code) }));
        int version = progress.OnlineAvatarVersion;
        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { new OnlineItemSlotEntry(0, code, upgradeLevel: 7, isIdentified: false) }));

        Assert.Equal(version, progress.OnlineAvatarVersion);
    }

    [Fact]
    public void AFashionSlotOutOfRangeOrOfAnotherPartIsInvalidAndAnUnknownCodeIsUnknownAndNoneOfThemIsKept()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint hat = (uint)world.CodeOf(WardrobeFixture.Hat);
        uint coat = (uint)world.CodeOf(WardrobeFixture.CoatOne);

        OnlineItemSyncReport report = progress.ApplyOnlineItems(LookWorld.Sync(null, new[]
        {
            new OnlineItemSlotEntry(10, hat),                                            // 槽号越界(10 是武器槽)
            new OnlineItemSlotEntry(65535, hat),
            new OnlineItemSlotEntry(1, hat),                                             // 帽子放在头发的槽里:部位对不上
            new OnlineItemSlotEntry(3, 424242),                                          // 查不到的编号
            new OnlineItemSlotEntry(4, uint.MaxValue),                                   // 超出 int 的编号
        }));

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(0, report.AvatarsApplied);
        Assert.Equal(3, report.InvalidEquipSlotCount);
        Assert.Equal(2, report.UnknownItemCount);
        Assert.Equal(0, progress.OnlineAvatarVersion);

        // 好的与坏的混着给:坏的不拖累好的
        report = progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { new OnlineItemSlotEntry(1, hat), new OnlineItemSlotEntry(3, coat) }));
        Assert.Equal(new[] { 3 }, progress.OnlineAvatarItems.Select(i => i.Part));
        Assert.Equal(1, report.AvatarsApplied);
        Assert.Equal(1, report.InvalidEquipSlotCount);
    }

    [Fact]
    public void AStackableCodeInAFashionSlotIsUnknownAndNotAnInvalidSlot()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        OnlineItemSyncReport report = progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { new OnlineItemSlotEntry(0, (uint)LookWorld.PotionCode) }));

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(1, report.UnknownItemCount);                                        // 不是装备:按"不认识的物品"计,不算槽位不对
        Assert.Equal(0, report.InvalidEquipSlotCount);
    }

    [Fact]
    public void AWeaponInTheFirstSlotPastTheFashionRangeIsAnInvalidSlotAndNeverIndexesPastTheFashionTable()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint weapon = (uint)world.CodeOf(WardrobeFixture.WeaponStart);

        // 槽 10 是武器槽、不是时装槽;这把武器的部位号恰好也是 10,所以只有槽号上界卡得住它
        OnlineItemSyncReport report = progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { new OnlineItemSlotEntry(10, weapon) }));

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(1, report.InvalidEquipSlotCount);
        Assert.Equal(0, report.UnknownItemCount);
    }

    [Fact]
    public void TheLastEntryOfAFashionSlotWins()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        progress.ApplyOnlineItems(LookWorld.Sync(null, new[] { world.Slot(WardrobeFixture.CoatOne), world.Slot(WardrobeFixture.CoatTwo) }));

        Assert.Equal(new[] { world.CodeOf(WardrobeFixture.CoatTwo) }, progress.OnlineAvatarItems.Select(i => i.Code));
    }

    [Fact]
    public void FashionIsIgnoredWhenTheSyncCarriesNoEquipmentData()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        var data = new OnlineItemSyncData(
            hasGold: true,
            gold: 100,
            bagEntries: null,
            quickEntries: null,
            wornEquips: null,
            hasBagData: false,
            hasEquipData: false,                                                         // 这一包里没有装备数据(例如只更新了金币)
            wornAvatars: new[] { world.Slot(WardrobeFixture.Hat) });

        OnlineItemSyncReport report = progress.ApplyOnlineItems(data);

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(0, progress.OnlineAvatarVersion);
        Assert.Equal(0, report.AvatarsApplied);
        Assert.False(report.EquipsSynced);
    }

    [Fact]
    public void AHeroThatWasNeverSyncedAndAnOfflineHeroHaveNoFashion()
    {
        using var world = new LookWorld();
        HeroProgress online = world.NewOnlineHero();
        HeroProgress offline = ExpTests.Progress(level: 5);

        Assert.Empty(online.OnlineAvatarItems);
        Assert.Equal(0, online.OnlineAvatarVersion);
        Assert.Empty(offline.OnlineAvatarItems);
        Assert.Equal(0, offline.OnlineAvatarVersion);
        Assert.Null(offline.WornWeaponPath);
    }

    [Fact]
    public void SyncDataBuiltTheOldWayCarriesNoFashion()
    {
        var old = new OnlineItemSyncData(false, 0, null, null, null, false, true);

        Assert.NotNull(old.WornAvatars);
        Assert.Empty(old.WornAvatars);
        Assert.Equal(0, new OnlineItemSyncReport(false, false, true, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0).AvatarsApplied);
        Assert.Equal(0, new OnlineItemSyncReport(false, false, true, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, avatarsApplied: -5).AvatarsApplied);
        Assert.Equal(3, new OnlineItemSyncReport(false, false, true, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, avatarsApplied: 3).AvatarsApplied);
    }

    [Fact]
    public void TheFashionListInTheSyncDataIsACopyThatLaterChangesCannotReach()
    {
        using var world = new LookWorld();
        var source = new List<OnlineItemSlotEntry> { world.Slot(WardrobeFixture.Hat), null };

        var data = new OnlineItemSyncData(false, 0, null, null, null, false, true, wornAvatars: source);
        source.Add(world.Slot(WardrobeFixture.Pants));

        Assert.Single(data.WornAvatars);                                                 // 空条目被丢掉,之后加的不会混进来
    }
}
