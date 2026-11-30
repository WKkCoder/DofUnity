using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角外观对账(T-E)的纯逻辑:对账结果 <see cref="OnlineLookReport"/>(只有计数,写法固定),
/// 读一把服务端武器 / 一件服务端时装并判断画不画得出来(<see cref="OnlineLook.TryReadWeapon"/>、<see cref="OnlineLook.TryReadAvatar"/>:画不出来返回 false、永不抛异常),
/// 以及给一套基础形象一次性穿上一组服务端装备(<see cref="OnlineLook.Dress"/>)。素材与物品全是合成的(<see cref="LookWorld"/>)。
/// </summary>
public class OnlineLookTests
{
    private const string BareNames = "skin coat_a pants_a shoes_a hair_a cap_a";

    private static string Names(AvatarOutfit outfit) => string.Join(" ", outfit.Layers.Select(l => l.Name));

    private static ItemInfo Stackable(int code)
    {
        return new ItemInfo(code, "stackable/test/p" + code + ".stk", ItemKind.Stackable) { StackLimit = 99 };
    }

    // ------------------------------------------------------------------ 对账结果

    [Fact]
    public void AReportWritesOnlyEnumWordsAndCounts()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 3);

        Assert.Equal("job=2 weapon=shown avatars=5 shown=3 skipped=2", report.ToString());
        Assert.Equal((2, OnlineWeaponLook.Shown, 5, 3, 2), (report.Job, report.Weapon, report.AvatarsWanted, report.AvatarsShown, report.AvatarsSkipped));
    }

    [Theory]
    [InlineData(OnlineWeaponLook.None, "none")]
    [InlineData(OnlineWeaponLook.Shown, "shown")]
    [InlineData(OnlineWeaponLook.Skipped, "skipped")]
    [InlineData((OnlineWeaponLook)99, "none")]
    public void TheWeaponTokenIsOneOfThreeWords(OnlineWeaponLook weapon, string expected)
    {
        Assert.Equal(expected, OnlineLookReport.WeaponToken(weapon));
        Assert.Equal("job=7 weapon=" + expected + " avatars=0 shown=0 skipped=0", new OnlineLookReport(7, weapon, 0, 0).ToString());
    }

    [Fact]
    public void ACountThatDoesNotAddUpIsClampedSoSkippedIsNeverNegative()
    {
        var negative = new OnlineLookReport(0, OnlineWeaponLook.None, -3, -1);
        Assert.Equal((0, 0, 0), (negative.AvatarsWanted, negative.AvatarsShown, negative.AvatarsSkipped));

        var tooManyShown = new OnlineLookReport(0, OnlineWeaponLook.None, 2, 9);
        Assert.Equal((2, 2, 0), (tooManyShown.AvatarsWanted, tooManyShown.AvatarsShown, tooManyShown.AvatarsSkipped));

        var negativeShown = new OnlineLookReport(0, OnlineWeaponLook.None, 4, -2);
        Assert.Equal((4, 0, 4), (negativeShown.AvatarsWanted, negativeShown.AvatarsShown, negativeShown.AvatarsSkipped));
    }

    [Fact]
    public void ReportsAreEqualWhenAllFourFieldsAreEqual()
    {
        var a = new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 3);

        Assert.True(a.Equals(new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 3)));
        Assert.True(a.Equals((object)new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 3)));
        Assert.Equal(a.GetHashCode(), new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 3).GetHashCode());
        Assert.False(a.Equals(new OnlineLookReport(3, OnlineWeaponLook.Shown, 5, 3)));
        Assert.False(a.Equals(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 5, 3)));
        Assert.False(a.Equals(new OnlineLookReport(2, OnlineWeaponLook.Shown, 6, 3)));
        Assert.False(a.Equals(new OnlineLookReport(2, OnlineWeaponLook.Shown, 5, 4)));
        Assert.False(a.Equals("job=2"));
        Assert.False(a.Equals(null));
    }

    // ------------------------------------------------------------------ 读一把武器

    [Fact]
    public void AWeaponWithItsLayersAndPicturesIsShowable()
    {
        using var world = new LookWorld();

        Assert.True(OnlineLook.TryReadWeapon(world.Assets, world.Class, WardrobeFixture.WeaponStart.FullPath, out AvatarItem start));
        Assert.Equal("[weapon]", start.EquipmentType);
        Assert.Single(start.Layers);

        Assert.True(OnlineLook.TryReadWeapon(world.Assets, world.Class, LookFixture.WeaponTwoLayer.FullPath, out AvatarItem two));
        Assert.Equal(new[] { "swordb", "swordc" }, two.Layers.Select(l => l.Name));
    }

    [Fact]
    public void ABackslashPathIsReadTheSameAsASlashPath()
    {
        using var world = new LookWorld();

        Assert.True(OnlineLook.TryReadWeapon(world.Assets, world.Class, WardrobeFixture.WeaponOther.FullPath.Replace('/', '\\'), out AvatarItem weapon));
        Assert.NotNull(weapon);
    }

    public static IEnumerable<object[]> UnshowableWeapons()
    {
        yield return new object[] { "a picture of one layer is missing", LookFixture.WeaponHalfImage.FullPath };
        yield return new object[] { "the only picture is missing", LookFixture.WeaponNoImage.FullPath };
        yield return new object[] { "the picture is in the pack but is not a readable image", LookFixture.WeaponBrokenImage.FullPath };
        yield return new object[] { "only another job has a block", LookFixture.WeaponOtherJob.FullPath };
        yield return new object[] { "no layer variation", LookFixture.WeaponNoLayers.FullPath };
        yield return new object[] { "it is not a weapon", WardrobeFixture.CoatOne.FullPath };
        yield return new object[] { "the script is not there", WardrobeFixture.EquipRoot + "/weapon/sword/nothing.equ" };
        yield return new object[] { "the script is damaged", LookFixture.GarbageWeaponPath };
        yield return new object[] { "the script is a truncated token stream and the parser throws", LookFixture.TruncatedWeaponPath };
    }

    [Theory]
    [MemberData(nameof(UnshowableWeapons))]
    public void AWeaponThatCannotBeDrawnIsRejectedWithoutAnException(string why, string path)
    {
        using var world = new LookWorld();

        Assert.False(OnlineLook.TryReadWeapon(world.Assets, world.Class, path, out AvatarItem weapon), why);
        Assert.Null(weapon);
    }

    [Fact]
    public void WeaponReadingDemandsAnAssetsAndTreatsAMissingClassOrPathAsNotShowable()
    {
        using var world = new LookWorld();

        Assert.Throws<ArgumentNullException>(() => OnlineLook.TryReadWeapon(null, world.Class, WardrobeFixture.WeaponStart.FullPath, out _));
        Assert.False(OnlineLook.TryReadWeapon(world.Assets, null, WardrobeFixture.WeaponStart.FullPath, out AvatarItem noClass));
        Assert.Null(noClass);
        Assert.False(OnlineLook.TryReadWeapon(world.Assets, world.Class, null, out AvatarItem noPath));
        Assert.Null(noPath);
        Assert.False(OnlineLook.TryReadWeapon(world.Assets, world.Class, string.Empty, out _));
    }

    // ------------------------------------------------------------------ 读一件时装

    [Fact]
    public void AnAvatarOfTheAskedPartWithPicturesIsShowable()
    {
        using var world = new LookWorld();
        var wardrobe = new AvatarWardrobe(world.Assets, world.BareBase);

        Assert.True(OnlineLook.TryReadAvatar(world.Assets, wardrobe, WardrobeFixture.Hat.FullPath, 0, out AvatarItem hat));
        Assert.Equal(new[] { "cap_a" }, hat.Layers.Select(l => l.Name));
        Assert.True(OnlineLook.TryReadAvatar(world.Assets, wardrobe, WardrobeFixture.CoatOne.FullPath, 3, out AvatarItem coat));
        Assert.Equal(2, coat.Layers.Count);
        Assert.True(OnlineLook.TryReadAvatar(world.Assets, wardrobe, WardrobeFixture.SkinWorn.FullPath, 8, out AvatarItem skin));
        Assert.NotNull(skin);
        Assert.True(OnlineLook.TryReadAvatar(world.Assets, wardrobe, WardrobeFixture.CoatOne.FullPath.Replace('/', '\\'), 3, out _));
    }

    public static IEnumerable<object[]> UnshowableAvatars()
    {
        yield return new object[] { "the picture is missing", WardrobeFixture.CoatNoImage.FullPath, 3 };
        yield return new object[] { "one of three pictures is missing", WardrobeFixture.CoatHalfImage.FullPath, 3 };
        yield return new object[] { "only another job has a block", WardrobeFixture.HatOtherJob.FullPath, 0 };
        yield return new object[] { "the aurora has no block", WardrobeFixture.Aurora.FullPath, 9 };
        yield return new object[] { "a skin without a variation", WardrobeFixture.SkinNoVariation.FullPath, 8 };
        yield return new object[] { "a skin whose picture is missing", WardrobeFixture.SkinNoImage.FullPath, 8 };
        yield return new object[] { "the belt has no layers", WardrobeFixture.BeltNoLayer.FullPath, 7 };
        yield return new object[] { "the script is not there", WardrobeFixture.EquipRoot + "/avatar/cap/nothing.equ", 0 };
        yield return new object[] { "the script is damaged", LookFixture.GarbageAvatarPath, 0 };
        yield return new object[] { "the script is a truncated token stream and the parser throws", LookFixture.TruncatedAvatarPath, 0 };
        yield return new object[] { "a hat asked for as a hair", WardrobeFixture.Hat.FullPath, 1 };
        yield return new object[] { "a weapon asked for as a hat", WardrobeFixture.WeaponStart.FullPath, 0 };
    }

    [Theory]
    [MemberData(nameof(UnshowableAvatars))]
    public void AnAvatarThatCannotBeDrawnIsRejectedWithoutAnException(string why, string path, int part)
    {
        using var world = new LookWorld();
        var wardrobe = new AvatarWardrobe(world.Assets, world.BareBase);

        Assert.False(OnlineLook.TryReadAvatar(world.Assets, wardrobe, path, part, out AvatarItem item), why);
        Assert.Null(item);
    }

    [Fact]
    public void AvatarReadingDemandsAnAssetsAndTreatsAMissingWardrobeOrPathAsNotShowable()
    {
        using var world = new LookWorld();
        var wardrobe = new AvatarWardrobe(world.Assets, world.BareBase);

        Assert.Throws<ArgumentNullException>(() => OnlineLook.TryReadAvatar(null, wardrobe, WardrobeFixture.Hat.FullPath, 0, out _));
        Assert.False(OnlineLook.TryReadAvatar(world.Assets, null, WardrobeFixture.Hat.FullPath, 0, out AvatarItem noWardrobe));
        Assert.Null(noWardrobe);
        Assert.False(OnlineLook.TryReadAvatar(world.Assets, wardrobe, null, 0, out _));
        Assert.False(OnlineLook.TryReadAvatar(world.Assets, wardrobe, string.Empty, 0, out _));
    }

    // ------------------------------------------------------------------ 穿一组服务端装备

    [Fact]
    public void DressingWithNothingReturnsTheBaseItselfAndReportsNothing()
    {
        using var world = new LookWorld();

        AvatarOutfit none = OnlineLook.Dress(world.Assets, world.BareBase, 2, null, out OnlineLookReport report);
        Assert.Same(world.BareBase, none);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), report);

        AvatarOutfit empty = OnlineLook.Dress(world.Assets, world.Base, 0, Array.Empty<ItemInfo>(), out OnlineLookReport emptyReport);
        Assert.Same(world.Base, empty);                                                  // 起手武器原样(没给武器就不动底座上的)
        Assert.Equal(new OnlineLookReport(0, OnlineWeaponLook.None, 0, 0), emptyReport);
    }

    [Fact]
    public void AShowableWeaponReplacesTheOneOnTheBase()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.Base, 2, new[] { world.Info(LookFixture.WeaponTwoLayer) }, out OnlineLookReport report);

        Assert.Equal(BareNames + " swordb swordc", Names(dressed));
        Assert.Equal(new[] { WardrobeFixture.EquipRoot + "/weapon/sword/sw_two.equ" }, new[] { HeroLook.WeaponPathOf(dressed) });
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 0, 0), report);
    }

    [Fact]
    public void AWeaponThatCannotBeDrawnLeavesTheHeroEmptyHandedNotHoldingTheBasesWeapon()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.Base, 2, new[] { world.Info(LookFixture.WeaponNoImage) }, out OnlineLookReport report);

        Assert.Equal(BareNames, Names(dressed));
        Assert.Null(HeroLook.WeaponPathOf(dressed));
        Assert.Equal(OnlineWeaponLook.Skipped, report.Weapon);
    }

    [Fact]
    public void ShowableAvatarsReplaceTheDefaultsOfTheirPartsAndAreCounted()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2,
            new[] { world.Info(WardrobeFixture.CoatOne), world.Info(WardrobeFixture.Hat) }, out OnlineLookReport report);

        Assert.Equal("coat_b skin coat_a pants_a shoes_a hair_a cap_a", Names(dressed));
        Assert.Equal(WardrobeFixture.CoatOneBackArt.Path, dressed.Layers[0].ImagePath);
        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.HatArt.Path);
        Assert.DoesNotContain(dressed.Layers, l => l.ImagePath == WardrobeFixture.CapDefaultArt.Path);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 2), report);
    }

    [Fact]
    public void AnAvatarThatCannotBeDrawnIsSkippedWholeAndCountedAndTheDefaultStays()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2,
            new[] { world.Info(WardrobeFixture.CoatNoImage), world.Info(WardrobeFixture.Hat), world.Info(WardrobeFixture.CoatHalfImage) }, out OnlineLookReport report);

        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.CoatDefaultArt.Path);   // 上衣还是默认的:缺图的两件都没穿
        Assert.DoesNotContain(dressed.Layers, l => l.ImagePath == WardrobeFixture.CoatOneFrontArt.Path);
        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.HatArt.Path);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 1), report);                // 帽子与上衣两个部位要穿,只穿上帽子
        Assert.Equal(1, report.AvatarsSkipped);
    }

    [Fact]
    public void WhenAPartIsGivenTwiceTheLastOneWins()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2,
            new[] { world.Info(WardrobeFixture.CoatOne), world.Info(WardrobeFixture.CoatTwo) }, out OnlineLookReport report);

        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.CoatTwoArt.Path);
        Assert.DoesNotContain(dressed.Layers, l => l.ImagePath == WardrobeFixture.CoatOneFrontArt.Path);
        Assert.Equal(1, report.AvatarsWanted);                                           // 同一个部位只算一件
        Assert.Equal(1, report.AvatarsShown);
    }

    [Fact]
    public void WhenAWeaponIsGivenTwiceTheLastOneWins()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.Base, 2,
            new[] { world.Info(WardrobeFixture.WeaponStart), world.Info(LookFixture.WeaponTwoLayer) }, out OnlineLookReport report);

        Assert.Equal(new[] { WardrobeFixture.EquipRoot + "/weapon/sword/sw_two.equ" }, new[] { HeroLook.WeaponPathOf(dressed) });
        Assert.Equal(OnlineWeaponLook.Shown, report.Weapon);
    }

    [Fact]
    public void AnAuroraIsWantedButNeverShownBecauseItHasNoLayersAndTheRestIsWornAsUsual()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2,
            new[] { world.Info(WardrobeFixture.Aurora), world.Info(WardrobeFixture.Hat) }, out OnlineLookReport report);

        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.HatArt.Path);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 1), report);       // 灵气(部位 9)也在穿戴的循环里:下发 2 件、穿上 1 件
        Assert.Equal(1, report.AvatarsSkipped);
    }

    [Fact]
    public void AStackableThatSomehowCarriesAPartNumberIsStillNotWorn()
    {
        using var world = new LookWorld();
        var asWeapon = new ItemInfo(960903, "stackable/test/odd_weapon.stk", ItemKind.Stackable) { Part = EquipmentParts.Weapon };
        var asHat = new ItemInfo(960904, "stackable/test/odd_hat.stk", ItemKind.Stackable) { Part = 0 };

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.Base, 2, new[] { asWeapon, asHat }, out OnlineLookReport report);

        Assert.Same(world.Base, dressed);                                                // 底座上的起手武器也没被"没读出来的武器"脱掉
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), report);
    }

    [Fact]
    public void ASkinChangesTheBodyPicture()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2, new[] { world.Info(WardrobeFixture.SkinWorn) }, out OnlineLookReport report);

        Assert.Equal(102, dressed.SkinNumber);                                           // 皮肤件的变体 (1, 2)
        Assert.Equal(WardrobeFixture.Skin1.Path, dressed.Layers.Single(l => l.Name == "skin").ImagePath);
        Assert.Equal(1, report.AvatarsShown);
    }

    [Fact]
    public void ThingsThatAreNeitherAFashionPartNorAWeaponAreIgnored()
    {
        using var world = new LookWorld();
        var gear = new ItemInfo(960900, "equipment/test/ring.equ", ItemKind.Equipment) { Part = EquipmentParts.Ring };
        var title = new ItemInfo(960901, "equipment/test/title.equ", ItemKind.Equipment) { Part = EquipmentParts.TitleName };

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 2, new ItemInfo[] { gear, title, Stackable(960902), null }, out OnlineLookReport report);

        Assert.Same(world.BareBase, dressed);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), report);
    }

    [Fact]
    public void WeaponAndFashionTogetherAreAllWornAndTheJobIsOnlyWrittenIntoTheReport()
    {
        using var world = new LookWorld();

        AvatarOutfit dressed = OnlineLook.Dress(world.Assets, world.BareBase, 9,
            new[] { world.Info(LookFixture.WeaponTwoLayer), world.Info(WardrobeFixture.Pants), world.Info(WardrobeFixture.Shoes) }, out OnlineLookReport report);

        Assert.Equal(new OnlineLookReport(9, OnlineWeaponLook.Shown, 2, 2), report);
        Assert.Equal("skin coat_a pants_a shoes_a hair_a cap_a swordb swordc", Names(dressed));
        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.PantsArt.Path);
        Assert.Contains(dressed.Layers, l => l.ImagePath == WardrobeFixture.ShoesArt.Path);
    }

    [Fact]
    public void DressingDemandsAnAssetsAndABase()
    {
        using var world = new LookWorld();

        Assert.Throws<ArgumentNullException>(() => OnlineLook.Dress(null, world.BareBase, 2, null, out _));
        Assert.Throws<ArgumentNullException>(() => OnlineLook.Dress(world.Assets, null, 2, null, out _));
    }
}
