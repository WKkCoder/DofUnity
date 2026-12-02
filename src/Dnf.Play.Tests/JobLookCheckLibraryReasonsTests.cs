using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 命令行外观核对工具(<c>job-look-check</c>)里"整库原因直方图"的取数与对账说明(S-4:<see cref="JobLookCheck.LibraryReasons"/>、<see cref="JobLookCheck.MismatchFailure"/>)。
/// 这两个函数是从读真实数据的 <c>ScanItems</c> 里拆出来的纯函数,这里用 <see cref="LookWhyWorld"/> 的合成装备清单手算:
/// 只收时装部位 0 到 9 的装备(武器、别的部位的装备、不是装备部位的不收,不看脚本是什么)、结论跟着传进去的衣柜走、整库一致时不报失败、不一致时只说职业号与件数。
/// </summary>
public sealed class JobLookCheckLibraryReasonsTests
{
    private static ItemInfo Gear(int code, int part, string path) => new ItemInfo(code, path, ItemKind.Equipment) { Part = part };

    /// <summary>
    /// 一份"整库装备清单"(装备部位, 脚本路径):五件时装部位的(含两端:部位 0 与部位 9)、三件不该收的(武器 10、别的装备部位 12、不是装备部位 -1;
    /// 脚本路径故意都用时装脚本,证明是按部位筛的)。
    /// </summary>
    private static List<ItemInfo> Library()
    {
        return new List<ItemInfo>
        {
            Gear(1, 3, WardrobeFixture.CoatOne.FullPath),               // 部位 3 上衣:迷你职业画得出来
            Gear(2, 3, WardrobeFixture.CoatNoImage.FullPath),           // 部位 3 上衣:缺图
            Gear(3, 8, LookWhyWorld.GunnerSkin.FullPath),               // 部位 8 皮肤:迷你职业没有块(只有枪手有)
            Gear(4, 9, WardrobeFixture.Aurora.FullPath),                // 部位 9 灵气:没有任何块
            Gear(8, 0, WardrobeFixture.Hat.FullPath),                   // 部位 0 帽子:迷你职业画得出来
            Gear(5, 10, WardrobeFixture.WeaponStart.FullPath),          // 武器:不收
            Gear(6, 12, WardrobeFixture.Hat.FullPath),                  // 别的装备部位(12):不收
            Gear(7, -1, WardrobeFixture.CoatOne.FullPath),              // 不是装备部位:不收
        };
    }

    [Fact]
    public void OnlyTheAvatarPartsOfTheLibraryAreAskedAndEveryPartKeepsItsOwnCount()
    {
        using var w = new LookWhyWorld();

        AvatarSkipHistogram h = JobLookCheck.LibraryReasons(w.Assets, w.Wardrobe, Library());

        Assert.Equal(5, h.Offered);
        Assert.Equal(5, h.Counted);
        Assert.Equal(1, h.Count(0, AvatarSkipReason.None));
        Assert.Equal(1, h.Count(3, AvatarSkipReason.None));
        Assert.Equal(1, h.Count(3, AvatarSkipReason.MissingImage));
        Assert.Equal(1, h.Count(8, AvatarSkipReason.NoVariation));
        Assert.Equal(1, h.Count(9, AvatarSkipReason.NoVariation));
        Assert.Equal(0, h.Mismatches);
        // 没有本职业块的两件:皮肤只有枪手(2)有块,灵气没有任何职业有
        Assert.Equal(
            new[] { new KeyValuePair<string, int>("2", 1), new KeyValuePair<string, int>("none", 1) },
            h.Combos());
    }

    [Fact]
    public void TheVerdictsFollowTheWardrobeThatWasHandedIn()
    {
        using var w = new LookWhyWorld();

        AvatarSkipHistogram tester = JobLookCheck.LibraryReasons(w.Assets, w.Wardrobe, Library());
        AvatarSkipHistogram gunner = JobLookCheck.LibraryReasons(w.Assets, w.GunnerWardrobe, Library());

        // 枪手衣柜:皮肤有枪手块、有变体,只是皮肤图读不出;两件上衣与那顶帽子只有迷你职业的块,枪手没有变体
        Assert.Equal(1, gunner.Count(8, AvatarSkipReason.MissingSkinImage));
        Assert.Equal(0, gunner.Count(8, AvatarSkipReason.NoVariation));
        Assert.Equal(2, gunner.Count(3, AvatarSkipReason.NoVariation));
        Assert.Equal(0, gunner.Count(3, AvatarSkipReason.None));
        Assert.Equal(1, gunner.Count(0, AvatarSkipReason.NoVariation));
        Assert.Equal(1, gunner.Count(9, AvatarSkipReason.NoVariation));
        Assert.Equal(5, gunner.Counted);
        Assert.Equal(0, gunner.Mismatches);
        // 同一份清单,迷你职业衣柜的结论不同
        Assert.Equal(0, tester.Count(8, AvatarSkipReason.MissingSkinImage));
        Assert.Equal(1, tester.Count(8, AvatarSkipReason.NoVariation));
    }

    [Fact]
    public void AnEmptyOrAvatarFreeLibraryGivesAnEmptyHistogram()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(0, JobLookCheck.LibraryReasons(w.Assets, w.Wardrobe, new List<ItemInfo>()).Offered);
        Assert.Equal(0, JobLookCheck.LibraryReasons(w.Assets, w.Wardrobe, new[] { Gear(1, 10, WardrobeFixture.WeaponStart.FullPath), Gear(2, 12, WardrobeFixture.Hat.FullPath) }).Offered);
    }

    [Fact]
    public void TheFailureTextIsNullWhenEverythingAgreesAndOtherwiseHasOnlyTheJobAndTheCounts()
    {
        var agreeing = AvatarSkipHistogram.Scan(
            new[] { (0, "a"), (1, "b") },
            (path, part) => new AvatarSkip(part, AvatarSkipReason.None, 1),
            (path, part) => true);
        Assert.Null(JobLookCheck.MismatchFailure(2, agreeing));

        // 三件里两件对不上(诊断:a 画得出来、b 与 c 读不出来;读取:只有 b 读得出,所以 a、b 对不上,c 对得上):只写职业号、核对件数与不一致件数
        var disagreeing = AvatarSkipHistogram.Scan(
            new[] { (0, "a"), (1, "b"), (2, "c") },
            (path, part) => new AvatarSkip(part, path == "a" ? AvatarSkipReason.None : AvatarSkipReason.ReadFailed),
            (path, part) => path == "b");
        Assert.Equal("职业 5 的时装诊断(DiagnoseAvatar)与 TryReadAvatar 在 3 件里有 2 件结论不一致", JobLookCheck.MismatchFailure(5, disagreeing));
    }
}
