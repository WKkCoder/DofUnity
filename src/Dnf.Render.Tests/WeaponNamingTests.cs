using Dnf.Data;

namespace Dnf.Render.Tests;

/// <summary>
/// 武器图文件名的找法(T-E):原名(<c>&lt;种类&gt;&lt;B,四位&gt;&lt;字母&gt;.img</c>)优先;原名不在时再试带部件文件名前缀的名字
/// (法师、牧师与各 AT 职业的武器图是 <c>mg_staff0003c.img</c> 这样的);AT 职业的武器层名开头多一个 at_,找图时取掉。
/// 鬼剑士一类"原名就在"的职业与换装部件的路径规则不能受影响。夹具是合成的([ptester]、前缀 pt_),见 <see cref="WeaponNamingFixture"/>。
/// </summary>
public class WeaponNamingTests
{
    private static string Staff(string file) => WeaponNamingFixture.Staff(file);

    private static AvatarClass Class(DnfAssets assets, string prefix = "pt_")
    {
        return new AvatarClass(assets, WeaponNamingFixture.JobTag, WeaponNamingFixture.AvatarImageRoot, prefix);
    }

    private static string[] Paths(DnfAssets assets, AvatarClass cls, WeaponNamingFixture.Equ equ)
    {
        AvatarItem item = AvatarItem.Read(assets, cls, equ.FullPath);
        Assert.NotNull(item);
        return item.Layers.Select(l => l.ImagePath).ToArray();
    }

    [Fact]
    public void ThePlainNameIsFoundExactlyAsBefore()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new[] { Staff("staff0003b.img"), Staff("staff0003c.img") }, Paths(assets, Class(assets), WeaponNamingFixture.PlainWeapon));
    }

    [Fact]
    public void AFileNameWithTheClassPrefixIsUsedWhenThePlainNameIsMissing()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new[] { Staff("pt_staff0004b.img"), Staff("pt_staff0004c.img") }, Paths(assets, Class(assets), WeaponNamingFixture.PrefixedWeapon));
    }

    [Fact]
    public void ThePlainNameWinsWhenBothNamesExist()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new[] { Staff("staff0005c.img") }, Paths(assets, Class(assets), WeaponNamingFixture.BothWeapon));
    }

    [Fact]
    public void TheAtPrefixOfAWeaponLayerNameIsDroppedBeforeLookingForTheImage()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        AvatarClass cls = Class(assets);

        // at_staffb → staff,B = 6:图包里只有 pt_staff0006b.img
        Assert.Equal(new[] { Staff("pt_staff0006b.img"), Staff("pt_staff0006c.img") }, Paths(assets, cls, WeaponNamingFixture.AtPrefixedWeapon));
        // 取掉 at_ 之后原名就在
        Assert.Equal(new[] { Staff("staff0007c.img") }, Paths(assets, cls, WeaponNamingFixture.AtPlainWeapon));

        // 层名本身没有被改写(武器的动画路径按层名找子目录)
        AvatarItem item = AvatarItem.Read(assets, cls, WeaponNamingFixture.AtPrefixedWeapon.FullPath);
        Assert.Equal(new[] { "at_staffb", "at_staffc" }, item.Layers.Select(l => l.Name).ToArray());
    }

    [Fact]
    public void ATrailingDigitStaysAfterTheLetterInThePrefixedName()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new[] { Staff("pt_staff0009b1.img") }, Paths(assets, Class(assets), WeaponNamingFixture.DigitWeapon));
    }

    [Fact]
    public void AWeaponImageThatExistsUnderNeitherNameStaysMissing()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new string[] { null }, Paths(assets, Class(assets), WeaponNamingFixture.MissingWeapon));
    }

    [Fact]
    public void AClassWithAnotherPrefixOrNoPrefixDoesNotFindThePrefixedFile()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        Assert.Equal(new string[] { null, null }, Paths(assets, Class(assets, "zz_"), WeaponNamingFixture.PrefixedWeapon));
        Assert.Equal(new string[] { null, null }, Paths(assets, Class(assets, string.Empty), WeaponNamingFixture.PrefixedWeapon));
        // 原名在的照样找得到(与前缀无关)
        Assert.Equal(new[] { Staff("staff0003b.img"), Staff("staff0003c.img") }, Paths(assets, Class(assets, "zz_"), WeaponNamingFixture.PlainWeapon));
    }

    [Fact]
    public void AvatarPartLayersKeepTheirPartPath()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        // coat_a 的下划线是"部件_字母":换装目录/部件/前缀+部件+(A×100+B)+字母
        Assert.Equal(new[] { WeaponNamingFixture.AvatarImageRoot + "/coat/pt_coat0105a.img" }, Paths(assets, Class(assets), WeaponNamingFixture.Coat));
    }

    [Fact]
    public void AnAvatarPartLayerThatStartsWithAtIsStillAPartPathAndNotAWeaponLayer()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        // at_ 只对武器层名取掉;换装部件的层名 at_coat_a 是"部件 at、后缀 coat_a",照旧按换装部件的路径规则算(A×100+B = 105)
        Assert.Equal(new[] { WeaponNamingFixture.AvatarImageRoot + "/at/pt_at0105coat_a.img" }, Paths(assets, Class(assets), WeaponNamingFixture.AtNamedPart));
    }

    [Fact]
    public void AWeaponLayerThatStartsWithAtButHasNoUnderscoreKeepsItsWholeName()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        // 只有"at_"才是 AT 职业的前缀;"atstaff"整个都是种类名
        Assert.Equal(new[] { Staff("atstaff0010b.img") }, Paths(assets, Class(assets), WeaponNamingFixture.AtWithoutUnderscoreWeapon));
    }

    [Fact]
    public void AnUnderscoreInANonAtWeaponLayerNameStillMeansAnAvatarPartPath()
    {
        using var fx = new WeaponNamingFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        // 只有 at_ 开头的武器层名按武器处理;别的带下划线的层名维持旧行为(按换装部件的路径规则算,A×100+B = 3)
        Assert.Equal(new[] { WeaponNamingFixture.AvatarImageRoot + "/odd/pt_odd0003c.img" }, Paths(assets, Class(assets), WeaponNamingFixture.OddWeapon));
    }
}
