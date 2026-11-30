using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 选角界面里联网角色的外观(T-E 的 <see cref="OnlineSlotLook"/>):服务端角色列表里每个角色带着槽 0 到 11 的装备记录(槽号等于部位号:0 到 9 是时装,10 是武器),
/// 这里把它们穿到该职业的基础形象上。物品按编号取;槽号与物品部位对不上、编号查不到、不是装备、脚本读不出、图画不出来的整件跳过并计数,永不抛异常;
/// 没有装备记录的角色原样用基础形象;同一个角色只穿一次。素材与物品全是合成的。
/// </summary>
public class OnlineSlotLookTests
{
    private static OnlineCharacterEquip Raw(int slot, uint itemId) => new((byte)slot, itemId, 0, 0, 0, 0);

    private static OnlineCharacterEquip Of(LookWorld world, WardrobeFixture.Equ equ, int slot = -1) =>
        Raw(slot < 0 ? world.Info(equ).Part : slot, (uint)world.CodeOf(equ));

    private static CharacterSlot Online(int job, params OnlineCharacterEquip[] equips) =>
        OnlineCharacterRoster.SlotOf(RosterKit.Entry("名", job: (byte)job, equips: equips), 0);

    private static string Names(AvatarOutfit outfit) => string.Join(" ", outfit.Layers.Select(l => l.Name));

    private const string BareNames = "skin coat_a pants_a shoes_a hair_a cap_a";

    // ------------------------------------------------------------------ 不穿的情形

    [Fact]
    public void ACharacterWithoutServerEquipmentKeepsTheBaseOutfitItself()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);

        Assert.Same(world.BareBase, look.Dress(new CharacterSlot("名", "职", 1), world.BareBase));   // 离线名册的角色
        Assert.Same(world.BareBase, look.Dress(Online(2), world.BareBase));              // 联网角色但没有装备记录
        Assert.Same(world.BareBase, look.Dress(null, world.BareBase));
        Assert.Null(look.Dress(Online(2, Of(world, WardrobeFixture.Hat)), null));

        Assert.Null(look.ReportOf(new CharacterSlot("名", "职", 1)));
        Assert.Null(look.ReportOf(Online(2)));
        Assert.Null(look.ReportOf(null));
    }

    [Fact]
    public void ACharacterDressedWithoutAnyEquipmentRecordHasNoReportAfterwards()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot noRecord = Online(2);

        AvatarOutfit dressed = look.Dress(noRecord, world.BareBase);

        Assert.Same(world.BareBase, dressed);
        Assert.Null(look.ReportOf(noRecord));                                            // 没有装备记录就算没穿过:不留对账(同一个角色条目)
    }

    [Fact]
    public void ItNeedsGameData()
    {
        Assert.Throws<ArgumentNullException>(() => new OnlineSlotLook(null));
        Assert.Throws<ArgumentNullException>(() => new OnlineSlotLook(null, _ => null));
    }

    // ------------------------------------------------------------------ 穿

    [Fact]
    public void TheServerWeaponAndFashionAreWornOnTheBase()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot slot = Online(2, Of(world, WardrobeFixture.Hat), Of(world, WardrobeFixture.CoatOne), Of(world, LookFixture.WeaponTwoLayer));

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.NotSame(world.BareBase, dressed);
        Assert.Equal("coat_b skin coat_a pants_a shoes_a hair_a cap_a swordb swordc", Names(dressed));
        string[] paths = dressed.Layers.Select(l => l.ImagePath).ToArray();
        Assert.Contains(WardrobeFixture.HatArt.Path, paths);
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, paths);
        Assert.Contains(LookFixture.TwoBackArt.Path, paths);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 2, 2), look.ReportOf(slot));
    }

    [Fact]
    public void OnlyTheWeaponCanBeWornAndOnlyFashionCanBeWorn()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);

        AvatarOutfit weaponOnly = look.Dress(Online(2, Of(world, LookFixture.WeaponTwoLayer)), world.BareBase);
        Assert.Equal(BareNames + " swordb swordc", Names(weaponOnly));

        AvatarOutfit fashionOnly = look.Dress(Online(2, Of(world, WardrobeFixture.Pants)), world.BareBase);
        Assert.Equal(BareNames, Names(fashionOnly));
        Assert.Contains(WardrobeFixture.PantsArt.Path, fashionOnly.Layers.Select(l => l.ImagePath));
    }

    [Fact]
    public void ItemsThatCannotBeDrawnAreSkippedAndCountedWithoutTouchingTheRest()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot slot = Online(2,
            Of(world, WardrobeFixture.CoatNoImage),                                      // 缺图的上衣
            Of(world, WardrobeFixture.Hat),
            Of(world, LookFixture.WeaponNoImage));                                       // 缺图的武器

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(BareNames, Names(dressed));
        Assert.Contains(WardrobeFixture.HatArt.Path, dressed.Layers.Select(l => l.ImagePath));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 2, 1), look.ReportOf(slot));
    }

    [Fact]
    public void AnItemWhoseSlotIsNotItsPartAZeroOrHugeIdAnUnknownCodeAndANonEquipmentAreLeftOut()
    {
        using var world = new LookWorld();
        const int stackableCode = 777;
        ItemInfo Lookup(int code) => code == stackableCode ? new ItemInfo(stackableCode, "stackable/test/x.stk", ItemKind.Stackable) : world.Lookup(code);
        var look = new OnlineSlotLook(world.Assets, Lookup);
        CharacterSlot slot = Online(2,
            Raw(1, (uint)world.CodeOf(WardrobeFixture.Hat)),                             // 帽子放在头发的槽里
            Raw(3, 0),                                                                   // 空槽
            Raw(4, uint.MaxValue),                                                       // 超出 int 的编号
            Raw(5, 424242),                                                              // 查不到
            Raw(6, stackableCode),                                                       // 查得到但不是装备
            Of(world, WardrobeFixture.Shoes));                                           // 唯一合格的

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), look.ReportOf(slot));
        Assert.Contains(WardrobeFixture.ShoesArt.Path, dressed.Layers.Select(l => l.ImagePath));
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, dressed.Layers.Select(l => l.ImagePath));
    }

    [Fact]
    public void AnEmptySlotAndAnIdBeyondIntAreNeverAskedOfTheCatalogAndNeverWorn()
    {
        using var world = new LookWorld();
        var asked = new List<int>();
        ItemInfo hat = world.Info(WardrobeFixture.Hat);
        var look = new OnlineSlotLook(world.Assets, code =>
        {
            asked.Add(code);
            return hat;                                                                  // 问哪个编号都"查得到"一顶帽子(部位 0):谁被放进清单,帽子就会穿到身上
        });
        CharacterSlot slot = Online(2,
            Raw(0, 0),                                                                   // 空槽:编号 0
            Raw(0, uint.MaxValue),                                                       // 强转成 int 是 -1
            Raw(0, (uint)int.MaxValue + 1));                                             // 强转成 int 是 int.MinValue

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Empty(asked);                                                             // 这三条根本没去问物品目录
        Assert.Equal(BareNames, Names(dressed));
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, dressed.Layers.Select(l => l.ImagePath));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), look.ReportOf(slot));
    }

    [Fact]
    public void TheLargestIdThatFitsAnIntIsStillAskedOfTheCatalog()
    {
        using var world = new LookWorld();
        var asked = new List<int>();
        ItemInfo hat = world.Info(WardrobeFixture.Hat);
        var look = new OnlineSlotLook(world.Assets, code =>
        {
            asked.Add(code);
            return hat;
        });
        CharacterSlot slot = Online(2, Raw(0, int.MaxValue));

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(new[] { int.MaxValue }, asked);                                     // 上界是"超过 int 才不问",2147483647 本身照问
        Assert.Contains(WardrobeFixture.HatArt.Path, dressed.Layers.Select(l => l.ImagePath));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), look.ReportOf(slot));
    }

    [Fact]
    public void AStackableWhoseScriptCarriesAWeaponPartIsNotAWeaponOnTheSelectScreenEither()
    {
        using var world = new LookWorld();
        ItemInfo odd = world.Lookup(LookWorld.OddStackableCode);
        Assert.False(odd.IsEquipment);                                                   // 前提:种类是可叠加物品,部位号却读成了武器
        Assert.Equal(EquipmentParts.Weapon, odd.Part);
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot slot = Online(2, Raw(EquipmentParts.Weapon, (uint)LookWorld.OddStackableCode));

        AvatarOutfit dressed = look.Dress(slot, world.Base);

        Assert.Same(world.Base, dressed);                                                // 没当武器去读:底座上的起手武器还在
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), look.ReportOf(slot));   // 也没记成"武器画不出来被跳过"
    }

    [Fact]
    public void WhenNothingCanBeWornTheBaseOutfitComesBackAndTheReportSaysSo()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot slot = Online(2, Raw(0, 424242), Of(world, LookFixture.WeaponNoImage));

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(BareNames, Names(dressed));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 0, 0), look.ReportOf(slot));
    }

    [Theory]
    [InlineData(typeof(DnfFormatException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(KeyNotFoundException))]
    [InlineData(typeof(InvalidOperationException))]
    public void ALookupThatFailsInTheKnownWaysMeansTheItemIsUnknown(Type failure)
    {
        using var world = new LookWorld();
        int hat = world.CodeOf(WardrobeFixture.Hat);
        ItemInfo Lookup(int code)
        {
            if (code == hat)
            {
                throw (Exception)Activator.CreateInstance(failure, "测试用的读取失败");
            }
            return world.Lookup(code);
        }

        var look = new OnlineSlotLook(world.Assets, Lookup);
        CharacterSlot slot = Online(2, Of(world, WardrobeFixture.Hat), Of(world, WardrobeFixture.Pants));

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), look.ReportOf(slot));   // 帽子读不到,裤子照穿
        Assert.Contains(WardrobeFixture.PantsArt.Path, dressed.Layers.Select(l => l.ImagePath));
    }

    [Fact]
    public void AMissingEntryInTheEquipmentListIsSkippedWithoutAnException()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot slot = Online(2, null, Of(world, WardrobeFixture.Hat), null);

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Contains(WardrobeFixture.HatArt.Path, dressed.Layers.Select(l => l.ImagePath));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), look.ReportOf(slot));
    }

    [Fact]
    public void ADressingThatFailsInTheKnownWaysFallsBackToTheBaseAndStillWritesTheJobIntoTheReport()
    {
        var world = new LookWorld();
        try
        {
            var look = new OnlineSlotLook(world.Assets, world.Lookup);
            CharacterSlot slot = Online(7, Of(world, WardrobeFixture.Hat), Of(world, LookFixture.WeaponTwoLayer));
            world.Assets.Dispose();                                                      // 素材释放之后再读脚本与图都会失败

            AvatarOutfit dressed = look.Dress(slot, world.BareBase);

            Assert.Same(world.BareBase, dressed);
            Assert.Equal(new OnlineLookReport(7, OnlineWeaponLook.None, 0, 0), look.ReportOf(slot));   // 职业号照实写,不是 0
        }
        finally
        {
            world.Dispose();
        }
    }

    // ------------------------------------------------------------------ 缓存

    [Fact]
    public void EachServerEntryIsDressedOnceAndTheAnswerIsKept()
    {
        using var world = new LookWorld();
        int asked = 0;
        var look = new OnlineSlotLook(world.Assets, code =>
        {
            asked++;
            return world.Lookup(code);
        });
        CharacterSlot slot = Online(2, Of(world, WardrobeFixture.Hat), Of(world, LookFixture.WeaponTwoLayer));

        AvatarOutfit first = look.Dress(slot, world.BareBase);
        Assert.Equal(2, asked);
        AvatarOutfit second = look.Dress(slot, world.BareBase);
        Assert.Same(first, second);                                                      // 同一个角色:拿回上次穿好的,不再读物品
        Assert.Equal(2, asked);

        CharacterSlot other = Online(2, Of(world, WardrobeFixture.Hat), Of(world, LookFixture.WeaponTwoLayer));   // 另一个角色条目(哪怕装备一样)各穿各的
        AvatarOutfit third = look.Dress(other, world.BareBase);
        Assert.NotSame(first, third);
        Assert.Equal(4, asked);
        Assert.Equal(Names(first), Names(third));
        Assert.Equal(look.ReportOf(slot), look.ReportOf(other));
    }

    [Fact]
    public void TwoDifferentCharactersDoNotShareALook()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets, world.Lookup);
        CharacterSlot hat = Online(2, Of(world, WardrobeFixture.Hat));
        CharacterSlot pants = Online(2, Of(world, WardrobeFixture.Pants));

        AvatarOutfit a = look.Dress(hat, world.BareBase);
        AvatarOutfit b = look.Dress(pants, world.BareBase);

        Assert.Contains(WardrobeFixture.HatArt.Path, a.Layers.Select(l => l.ImagePath));
        Assert.DoesNotContain(WardrobeFixture.PantsArt.Path, a.Layers.Select(l => l.ImagePath));
        Assert.Contains(WardrobeFixture.PantsArt.Path, b.Layers.Select(l => l.ImagePath));
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, b.Layers.Select(l => l.ImagePath));
    }

    // ------------------------------------------------------------------ 默认的物品目录

    [Fact]
    public void WithoutALookupTheItemsAreReadFromTheGameDataOfTheAssets()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets);
        CharacterSlot slot = Online(2, Of(world, WardrobeFixture.Hat), Of(world, LookFixture.WeaponTwoLayer));

        AvatarOutfit dressed = look.Dress(slot, world.BareBase);

        Assert.Equal(BareNames + " swordb swordc", Names(dressed));
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 1, 1), look.ReportOf(slot));
    }

    [Fact]
    public void WithoutALookupAnUnknownItemIsSimplyNotWorn()
    {
        using var world = new LookWorld();
        var look = new OnlineSlotLook(world.Assets);

        AvatarOutfit dressed = look.Dress(Online(2, Raw(10, 999999)), world.BareBase);

        Assert.Same(world.BareBase, dressed);
    }
}
