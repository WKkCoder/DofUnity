using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 命令行外观核对工具的"整库原因直方图"(S-4:<see cref="AvatarSkipHistogram"/>)。统计与排版是纯函数,这里用合成数据手算:
/// ① 在 <see cref="LookWhyWorld"/> 里挑 22 件时装(含部位对不上的、脚本读不出的、没有本职业块的、缺图的、没图层的),整张"部位 × 原因"表、合计、"没有本职业块"的分组与整段终端输出逐行核对;
/// ② 同一批件换枪手的衣柜,结论跟着职业走;③ 分组只列前五组、同样多的按组合文字升序、其余合并;④ 表外的部位与原因只计入"喂进来的件数";
/// ⑤ 诊断与 <see cref="OnlineLook.TryReadAvatar"/> 的一致性核对(整库 0 件不一致;人为造出的分歧会被数出来);⑥ 输出里没有路径、文件名与层名。
/// 命令行本身(<c>job-look-check</c>)要读真实数据,这里不跑;它调用的就是这里测的 <c>Scan</c>(用某个职业的衣柜扫整库)与 <c>Lines</c>(终端输出),再用 <c>Mismatches</c> 记一项核对。
/// </summary>
public sealed class AvatarSkipHistogramTests
{
    private static string P(WardrobeFixture.Equ equ) => equ.FullPath;

    /// <summary>
    /// 一份"整库":(库里写的部位, 脚本路径)。多数件放在它自己的部位上;三件故意放错部位或读不出来。
    /// 迷你职业 <c>[tester]</c> 读它们的结论(与 <see cref="OnlineLookDiagnoseTests"/> 里逐件钉过的一致):
    /// 部位 0:帽子、默认帽子画得出来;只有别的职业块的帽子、只有牧师块的帽子没有本职业块(后者 varjobs=4)。
    /// 部位 1:被截断的、读不到的脚本读不出来。部位 2:损坏的脚本读不出来。
    /// 部位 3:上衣画得出来;帽子放在 3 号(部位不符,实际 0);三件缺图(1 层缺 1、3 层缺 1、3 层缺 2);多块上衣(varjobs=0,2,5,10)与本职业块没变体的上衣(varjobs=2)没有本职业块。
    /// 部位 7:腰带画得出来、腰带没有图层。部位 8:皮肤画得出来、皮肤图缺;三件没有本职业块的皮肤(没变体的 [tester] 块 varjobs=none、只有枪手有 varjobs=2、枪手块也没变体 varjobs=none)。
    /// 部位 9:灵气没有块(varjobs=none)。
    /// </summary>
    private static (int Part, string Path)[] Library()
    {
        return new[]
        {
            (0, P(WardrobeFixture.Hat)),
            (0, P(WardrobeFixture.CapDefault)),
            (0, P(WardrobeFixture.HatOtherJob)),
            (0, LookWhyWorld.PriestOnlyHat.FullPath),
            (1, LookFixture.TruncatedAvatarPath),
            (1, LookWhyWorld.MissingPath),
            (2, LookFixture.GarbageAvatarPath),
            (3, P(WardrobeFixture.CoatOne)),
            (3, P(WardrobeFixture.Hat)),
            (3, P(WardrobeFixture.CoatNoImage)),
            (3, P(WardrobeFixture.CoatHalfImage)),
            (3, LookWhyWorld.CoatThreeLayersTwoGone.FullPath),
            (3, LookWhyWorld.MultiCoat.FullPath),
            (3, LookWhyWorld.TesterNoVariationCoat.FullPath),
            (7, P(WardrobeFixture.Belt)),
            (7, P(WardrobeFixture.BeltNoLayer)),
            (8, P(WardrobeFixture.SkinWorn)),
            (8, P(WardrobeFixture.SkinNoImage)),
            (8, P(WardrobeFixture.SkinNoVariation)),
            (8, LookWhyWorld.GunnerSkin.FullPath),
            (8, LookWhyWorld.GunnerSkinNoVariation.FullPath),
            (9, P(WardrobeFixture.Aurora)),
        };
    }

    private static AvatarSkipHistogram ScanLibrary(LookWhyWorld w, AvatarWardrobe wardrobe)
    {
        return AvatarSkipHistogram.Scan(w.Assets, wardrobe, Library());
    }

    // ------------------------------------------------------------------ 迷你职业读整库

    [Fact]
    public void TheTableCountsEveryPartAndReasonOfTheLibraryByHand()
    {
        using var w = new LookWhyWorld();

        AvatarSkipHistogram h = ScanLibrary(w, w.Wardrobe);

        // 手算的全部非零格(部位, 原因, 件数);其余格子必须是 0
        var expected = new Dictionary<(int, AvatarSkipReason), int>
        {
            [(0, AvatarSkipReason.None)] = 2,
            [(0, AvatarSkipReason.NoVariation)] = 2,
            [(1, AvatarSkipReason.ReadFailed)] = 2,
            [(2, AvatarSkipReason.ReadFailed)] = 1,
            [(3, AvatarSkipReason.None)] = 1,
            [(3, AvatarSkipReason.WrongPart)] = 1,
            [(3, AvatarSkipReason.MissingImage)] = 3,
            [(3, AvatarSkipReason.NoVariation)] = 2,
            [(7, AvatarSkipReason.None)] = 1,
            [(7, AvatarSkipReason.NoLayers)] = 1,
            [(8, AvatarSkipReason.None)] = 1,
            [(8, AvatarSkipReason.MissingSkinImage)] = 1,
            [(8, AvatarSkipReason.NoVariation)] = 3,
            [(9, AvatarSkipReason.NoVariation)] = 1,
        };
        foreach (AvatarSkipReason reason in Enum.GetValues(typeof(AvatarSkipReason)))
        {
            for (int part = 0; part < AvatarWardrobe.PartCount; part++)
            {
                expected.TryGetValue((part, reason), out int want);
                Assert.True(want == h.Count(part, reason), "部位 " + part + " 原因 " + reason + ":应有 " + want + " 实有 " + h.Count(part, reason));
            }
        }
        Assert.Equal(22, h.Offered);
        Assert.Equal(22, h.Counted);
        Assert.Equal(0, h.Mismatches);
    }

    [Fact]
    public void TheNoVariationItemsAreGroupedByTheJobsThatDoHaveAVariation()
    {
        using var w = new LookWhyWorld();

        AvatarSkipHistogram h = ScanLibrary(w, w.Wardrobe);

        // 8 件没有本职业块:没有任何职业有的 4 件(别的职业帽子、没变体的皮肤、枪手块也没变体的皮肤、灵气),只有枪手有的 2 件,只有牧师有的 1 件,四个职业有的 1 件。
        // 同样 1 件的两组按组合文字升序:"0,2,5,10" 在 "4" 之前
        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, int>("none", 4),
                new KeyValuePair<string, int>("2", 2),
                new KeyValuePair<string, int>("0,2,5,10", 1),
                new KeyValuePair<string, int>("4", 1),
            },
            h.Combos());
    }

    [Fact]
    public void TheWholeTerminalBlockIsExactlyTheHandWrittenLines()
    {
        using var w = new LookWhyWorld();

        AvatarSkipHistogram h = ScanLibrary(w, w.Wardrobe);

        Assert.Equal(
            new[]
            {
                "  整库原因直方图(时装部位 0 到 9 的全部装备 22 件,不限本职业能穿;原因词与联网日志 lookwhy 的 reason 一致,none 是画得出来):",
                "    部位 0:共 4,none 2,read 0,part 0,novariation 2,nolayers 0,image 0,skinimage 0",
                "    部位 1:共 2,none 0,read 2,part 0,novariation 0,nolayers 0,image 0,skinimage 0",
                "    部位 2:共 1,none 0,read 1,part 0,novariation 0,nolayers 0,image 0,skinimage 0",
                "    部位 3:共 7,none 1,read 0,part 1,novariation 2,nolayers 0,image 3,skinimage 0",
                "    部位 4:共 0,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0",
                "    部位 5:共 0,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0",
                "    部位 6:共 0,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0",
                "    部位 7:共 2,none 1,read 0,part 0,novariation 0,nolayers 1,image 0,skinimage 0",
                "    部位 8:共 5,none 1,read 0,part 0,novariation 3,nolayers 0,image 0,skinimage 1",
                "    部位 9:共 1,none 0,read 0,part 0,novariation 1,nolayers 0,image 0,skinimage 0",
                "    合计:共 22,none 5,read 3,part 1,novariation 8,nolayers 1,image 3,skinimage 1",
                "    没有本职业块(novariation)的 8 件,按“有 [variation] 的职业”分组(共 4 组):varjobs=none:4 件;varjobs=2:2 件;varjobs=0,2,5,10:1 件;varjobs=4:1 件",
                "    诊断与 TryReadAvatar 的一致性:核对 22 件,不一致 0 件",
            },
            h.Lines());
    }

    // ------------------------------------------------------------------ 换职业的衣柜,结论跟着职业走

    [Fact]
    public void TheSameItemsReadByTheGunnerWardrobeGiveTheGunnersReasons()
    {
        using var w = new LookWhyWorld();
        var items = new[]
        {
            (3, LookWhyWorld.MultiCoat.FullPath),              // 枪手块有变体、两个图层,枪手没有图片:缺图 2 层
            (3, LookWhyWorld.TesterNoVariationCoat.FullPath),  // 枪手块有变体、没有图层
            (8, LookWhyWorld.GunnerSkin.FullPath),             // 皮肤:有变体,皮肤图读不出
            (8, LookWhyWorld.GunnerSkinNoVariation.FullPath),  // 皮肤:枪手块也没变体
            (0, LookWhyWorld.PriestOnlyHat.FullPath),          // 只有牧师有
            (0, P(WardrobeFixture.Hat)),                       // 只有迷你职业的块:枪手没有变体
        };

        AvatarSkipHistogram h = AvatarSkipHistogram.Scan(w.Assets, w.GunnerWardrobe, items);

        Assert.Equal(1, h.Count(3, AvatarSkipReason.MissingImage));
        Assert.Equal(1, h.Count(3, AvatarSkipReason.NoLayers));
        Assert.Equal(1, h.Count(8, AvatarSkipReason.MissingSkinImage));
        Assert.Equal(1, h.Count(8, AvatarSkipReason.NoVariation));
        Assert.Equal(2, h.Count(0, AvatarSkipReason.NoVariation));
        Assert.Equal(6, h.Counted);
        Assert.Equal(0, h.Mismatches);
        // 没有枪手块的两件:牧师有的帽子(4),只有迷你职业有块的帽子(没有任何职业有);枪手块也没变体的皮肤同样没有任何职业有
        Assert.Equal(
            new[] { new KeyValuePair<string, int>("none", 2), new KeyValuePair<string, int>("4", 1) },
            h.Combos());
    }

    // ------------------------------------------------------------------ 分组只列前五组

    private static void AddNoVariation(AvatarSkipHistogram h, int times, params int[] jobs)
    {
        for (int i = 0; i < times; i++)
        {
            h.Add(new AvatarSkip(i % AvatarWardrobe.PartCount, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, jobs));
        }
    }

    [Fact]
    public void OnlyTheFiveBiggestGroupsAreListedTiesByKeyAndTheRestIsMerged()
    {
        var h = new AvatarSkipHistogram();
        AddNoVariation(h, 3);                  // none
        AddNoVariation(h, 3, 2);               // 2
        AddNoVariation(h, 2, 0, 2);            // 0,2
        AddNoVariation(h, 2, 5);               // 5
        AddNoVariation(h, 1, 4);               // 4
        AddNoVariation(h, 1, 10);              // 10
        AddNoVariation(h, 1, 1, 3);            // 1,3

        // 同样 3 件的 "2" 排在 "none" 前(组合文字升序),同样 2 件的 "0,2" 在 "5" 前;1 件的三组按文字升序 "1,3"、"10"、"4",前五组只收到 "1,3"
        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, int>("2", 3),
                new KeyValuePair<string, int>("none", 3),
                new KeyValuePair<string, int>("0,2", 2),
                new KeyValuePair<string, int>("5", 2),
                new KeyValuePair<string, int>("1,3", 1),
                new KeyValuePair<string, int>("10", 1),
                new KeyValuePair<string, int>("4", 1),
            },
            h.Combos());
        Assert.Contains(
            "    没有本职业块(novariation)的 13 件,按“有 [variation] 的职业”分组(共 7 组,列前 5 组):"
            + "varjobs=2:3 件;varjobs=none:3 件;varjobs=0,2:2 件;varjobs=5:2 件;varjobs=1,3:1 件;其余 2 组 2 件",
            h.Lines());
    }

    [Fact]
    public void ExactlyFiveGroupsAreAllListedWithoutTheMergedTail()
    {
        var h = new AvatarSkipHistogram();
        AddNoVariation(h, 5);
        AddNoVariation(h, 4, 0);
        AddNoVariation(h, 3, 2);
        AddNoVariation(h, 2, 4);
        AddNoVariation(h, 1, 0, 1);

        Assert.Contains(
            "    没有本职业块(novariation)的 15 件,按“有 [variation] 的职业”分组(共 5 组):"
            + "varjobs=none:5 件;varjobs=0:4 件;varjobs=2:3 件;varjobs=4:2 件;varjobs=0,1:1 件",
            h.Lines());
    }

    [Fact]
    public void WithoutAnyNoVariationItemTheGroupLineSaysZero()
    {
        var h = new AvatarSkipHistogram();
        h.Add(new AvatarSkip(0, AvatarSkipReason.None, 1));
        h.Add(new AvatarSkip(3, AvatarSkipReason.MissingImage, 2, 1));

        Assert.Empty(h.Combos());
        Assert.Contains("    没有本职业块(novariation)的件:0", h.Lines());
        Assert.Equal(2, h.Counted);
    }

    // ------------------------------------------------------------------ 表外的部位与原因

    [Fact]
    public void PartsAndReasonsOutsideTheTableAreOfferedButNotCounted()
    {
        var h = new AvatarSkipHistogram();
        h.Add(new AvatarSkip(AvatarSkip.WeaponPart, AvatarSkipReason.MissingImage, 1, 1));     // 武器不属于时装表
        h.Add(new AvatarSkip(-1, AvatarSkipReason.ReadFailed));
        h.Add(new AvatarSkip(AvatarWardrobe.PartCount, AvatarSkipReason.None));                // 10 号部位也是表外
        h.Add(new AvatarSkip(3, (AvatarSkipReason)99));                                         // 不认识的原因
        h.Add(new AvatarSkip(3, (AvatarSkipReason)9));                                          // 刚好比最后一个已知原因(wear = 8)大 1:表宽之外的第一个值
        h.Add(new AvatarSkip(3, (AvatarSkipReason)(-1)));                                       // 负的原因值
        h.Add(new AvatarSkip(3, AvatarSkipReason.None, 2));

        Assert.Equal(7, h.Offered);
        Assert.Equal(1, h.Counted);
        Assert.Equal(1, h.Count(3, AvatarSkipReason.None));
        Assert.Equal(0, h.Count(AvatarSkip.WeaponPart, AvatarSkipReason.MissingImage));
        Assert.Equal(0, h.Count(-1, AvatarSkipReason.ReadFailed));
        Assert.Equal(0, h.Count(AvatarWardrobe.PartCount, AvatarSkipReason.None));
        Assert.Equal(0, h.Count(3, (AvatarSkipReason)99));
        Assert.Equal(0, h.Count(3, (AvatarSkipReason)9));
        Assert.Equal(0, h.Count(3, (AvatarSkipReason)(-1)));
        Assert.Contains("    另有 6 件部位或原因不认识,没有计入上表", h.Lines());
        Assert.Contains("    诊断与 TryReadAvatar 的一致性:核对 7 件,不一致 0 件", h.Lines());
        Assert.StartsWith("  整库原因直方图(时装部位 0 到 9 的全部装备 1 件,", h.Lines()[0]);
    }

    [Fact]
    public void NothingOutsideTheTableMeansNoExtraLine()
    {
        var h = new AvatarSkipHistogram();
        h.Add(new AvatarSkip(3, AvatarSkipReason.None, 2));

        Assert.DoesNotContain(h.Lines(), line => line.Contains("不认识", StringComparison.Ordinal));
    }

    [Fact]
    public void ReasonsTheDiagnosisNeverGivesAreAppendedAtTheEndOfTheRowWhenPresent()
    {
        var h = new AvatarSkipHistogram();
        h.Add(new AvatarSkip(2, AvatarSkipReason.RuleRejected, 1));
        h.Add(new AvatarSkip(2, AvatarSkipReason.RuleRejected, 2));
        h.Add(new AvatarSkip(2, AvatarSkipReason.WearRefused, 1));
        h.Add(new AvatarSkip(5, AvatarSkipReason.WearRefused, 1));

        IReadOnlyList<string> lines = h.Lines();

        Assert.Contains("    部位 2:共 3,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0,rule 2,wear 1", lines);
        Assert.Contains("    部位 5:共 1,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0,wear 1", lines);
        Assert.Contains("    合计:共 4,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0,rule 2,wear 2", lines);
        Assert.Contains("    部位 3:共 0,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0", lines);   // 没有这两种的部位行末尾什么也不加
    }

    // ------------------------------------------------------------------ 与 TryReadAvatar 的一致性

    [Fact]
    public void DisagreementsBetweenTheDiagnosisAndTheReaderAreCounted()
    {
        var items = new[] { (0, "a"), (1, "b"), (2, "c"), (3, "d") };
        // 诊断:a 画得出来、b 画得出来、c 读不出来、d 读不出来;读取:a 读得出(一致)、b 读不出(不一致)、c 读得出(不一致)、d 读不出(一致)
        var diagnosed = new Dictionary<string, AvatarSkipReason>
        {
            ["a"] = AvatarSkipReason.None,
            ["b"] = AvatarSkipReason.None,
            ["c"] = AvatarSkipReason.ReadFailed,
            ["d"] = AvatarSkipReason.NoVariation,
        };
        var reads = new Dictionary<string, bool> { ["a"] = true, ["b"] = false, ["c"] = true, ["d"] = false };

        AvatarSkipHistogram h = AvatarSkipHistogram.Scan(
            items,
            (path, part) => new AvatarSkip(part, diagnosed[path]),
            (path, part) => reads[path]);

        Assert.Equal(2, h.Mismatches);
        Assert.Equal(4, h.Offered);
        Assert.Contains("    诊断与 TryReadAvatar 的一致性:核对 4 件,不一致 2 件", h.Lines());
    }

    [Fact]
    public void AnAllAgreeingLibraryHasNoMismatch()
    {
        var items = new[] { (0, "a"), (1, "b") };

        AvatarSkipHistogram h = AvatarSkipHistogram.Scan(
            items,
            (path, part) => new AvatarSkip(part, path == "a" ? AvatarSkipReason.None : AvatarSkipReason.MissingImage, 1, 1),
            (path, part) => path == "a");

        Assert.Equal(0, h.Mismatches);
        Assert.Equal(1, h.Count(0, AvatarSkipReason.None));
        Assert.Equal(1, h.Count(1, AvatarSkipReason.MissingImage));
    }

    [Fact]
    public void AnEmptyLibraryIsAllZeros()
    {
        AvatarSkipHistogram h = AvatarSkipHistogram.Scan(Array.Empty<(int, string)>(), (path, part) => new AvatarSkip(part, AvatarSkipReason.None), (path, part) => true);

        Assert.Equal(0, h.Offered);
        Assert.Equal(0, h.Counted);
        Assert.Equal(0, h.Mismatches);
        Assert.Equal("    合计:共 0,none 0,read 0,part 0,novariation 0,nolayers 0,image 0,skinimage 0", h.Lines()[11]);
        Assert.Equal(14, h.Lines().Count);
    }

    // ------------------------------------------------------------------ 输出里只有部位、原因词与件数

    [Fact]
    public void TheOutputHasNoPathsFileNamesOrLayerNames()
    {
        using var w = new LookWhyWorld();

        IReadOnlyList<string> lines = ScanLibrary(w, w.Wardrobe).Lines();

        foreach (string line in lines)
        {
            Assert.DoesNotContain("/", line);
            Assert.DoesNotContain("\\", line);
            Assert.DoesNotContain(".equ", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".img", line, StringComparison.OrdinalIgnoreCase);
            foreach ((int _, string path) in Library())
            {
                Assert.DoesNotContain(System.IO.Path.GetFileNameWithoutExtension(path), line, StringComparison.OrdinalIgnoreCase);
            }
            foreach (string name in new[] { "coat_a", "coat_b", "cap_a", "hair_a", "swordb", "wd_", "gu_", "equipment" })
            {
                Assert.DoesNotContain(name, line, StringComparison.OrdinalIgnoreCase);
            }
        }
        // 每一行都是中文说明加枚举词与整数:表行、合计行的数据部分只有词、空格、逗号与数字
        foreach (string line in lines.Skip(1).Take(11))
        {
            Assert.Matches(new Regex(@"^    (?:部位 [0-9]|合计):共 [0-9]+(?:,[a-z]+ [0-9]+)+$"), line);
        }
    }
}
