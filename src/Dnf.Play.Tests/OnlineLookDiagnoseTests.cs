using Dnf.Data;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 读一件服务端时装、一把服务端武器"为什么画不出来"的诊断函数(S-4:<see cref="OnlineLook.DiagnoseAvatar"/>、<see cref="OnlineLook.DiagnoseWeapon"/>):
/// 每个原因一组、各关的先后、与 <see cref="OnlineLook.TryReadAvatar"/>、<see cref="OnlineLook.TryReadWeapon"/> 的逐项一致、永不抛异常。
/// 素材是 <see cref="LookWhyWorld"/>(装扮夹具的迷你职业加多块脚本、枪手的衣柜);图层数、缺图数、有变体的职业都是对着夹具手算出来的字面值。
/// </summary>
public class OnlineLookDiagnoseTests
{
    private const int Weapon = AvatarSkip.WeaponPart;
    private const int NA = AvatarSkip.NotApplicable;

    private static string P(WardrobeFixture.Equ equ) => equ.FullPath;

    private static AvatarSkip Avatar(LookWhyWorld w, string path, int part) => OnlineLook.DiagnoseAvatar(w.Assets, w.Wardrobe, path, part);

    private static AvatarSkip GunnerAvatar(LookWhyWorld w, string path, int part) => OnlineLook.DiagnoseAvatar(w.Assets, w.GunnerWardrobe, path, part);

    private static AvatarSkip WeaponOf(LookWhyWorld w, string path) => OnlineLook.DiagnoseWeapon(w.Assets, w.Class, path);

    // ------------------------------------------------------------------ 时装:每个原因

    [Theory]
    [InlineData(nameof(WardrobeFixture.Hat), 0, 1)]
    [InlineData(nameof(WardrobeFixture.Hair), 1, 2)]
    [InlineData(nameof(WardrobeFixture.Face), 2, 1)]
    [InlineData(nameof(WardrobeFixture.CoatOne), 3, 2)]
    [InlineData(nameof(WardrobeFixture.Pants), 4, 1)]
    [InlineData(nameof(WardrobeFixture.Shoes), 5, 1)]
    [InlineData(nameof(WardrobeFixture.Neck), 6, 2)]
    [InlineData(nameof(WardrobeFixture.Belt), 7, 2)]
    [InlineData(nameof(WardrobeFixture.SkinWorn), 8, 0)]
    public void AnItemThatCanBeDrawnIsNoSkipAndReportsItsLayerCount(string which, int part, int layers)
    {
        using var w = new LookWhyWorld();
        var equ = (WardrobeFixture.Equ)typeof(WardrobeFixture).GetField(which).GetValue(null);

        Assert.Equal(new AvatarSkip(part, AvatarSkipReason.None, layers), Avatar(w, P(equ), part));
    }

    [Fact]
    public void ReadFailedCoversEmptyPathsMissingScriptsBrokenScriptsAndNoWardrobe()
    {
        using var w = new LookWhyWorld();
        var failed = new AvatarSkip(0, AvatarSkipReason.ReadFailed);

        Assert.Equal(failed, Avatar(w, null, 0));
        Assert.Equal(failed, Avatar(w, "", 0));
        Assert.Equal(failed, Avatar(w, LookWhyWorld.MissingPath, 0));                         // 脚本不在:AvatarItem.Read 返回 null
        Assert.Equal(failed, Avatar(w, LookFixture.GarbageAvatarPath, 0));                    // 不是合法标记流
        Assert.Equal(failed, Avatar(w, LookFixture.TruncatedAvatarPath, 0));                  // 读脚本时抛格式错误
        Assert.Equal(failed, OnlineLook.DiagnoseAvatar(w.Assets, null, P(WardrobeFixture.Hat), 0));   // 没有衣柜
        Assert.Equal(failed, OnlineLook.DiagnoseAvatar(null, w.Wardrobe, P(WardrobeFixture.Hat), 0)); // 没有资源:诊断不抛,穿戴那一支(TryReadAvatar)仍抛
        Assert.Equal(new AvatarSkip(7, AvatarSkipReason.ReadFailed), Avatar(w, LookWhyWorld.MissingPath, 7));   // 部位号原样带在结果里
    }

    [Fact]
    public void ReadFailedAcceptsBackslashPathsLikeTheWearPathDoes()
    {
        using var w = new LookWhyWorld();
        string backslashed = P(WardrobeFixture.Hat).Replace('/', '\\');

        Assert.Equal(new AvatarSkip(0, AvatarSkipReason.None, 1), Avatar(w, backslashed, 0));
        Assert.True(OnlineLook.TryReadAvatar(w.Assets, w.Wardrobe, backslashed, 0, out _));
    }

    [Fact]
    public void WrongPartSaysWhichPartTheScriptReallyIs()
    {
        using var w = new LookWhyWorld();

        // 帽子(部位 0)当成头发(部位 1)交上来:脚本的实际部位是 0;帽子有一个图层
        Assert.Equal(new AvatarSkip(1, AvatarSkipReason.WrongPart, 1, 0, 0), Avatar(w, P(WardrobeFixture.Hat), 1));
        // 上衣(3)当成裤子(4):实际 3;上衣缺图的那件也先报部位不符(部位比图片先查)
        Assert.Equal(new AvatarSkip(4, AvatarSkipReason.WrongPart, 2, 0, 3), Avatar(w, P(WardrobeFixture.CoatOne), 4));
        Assert.Equal(new AvatarSkip(4, AvatarSkipReason.WrongPart, 1, 0, 3), Avatar(w, P(WardrobeFixture.CoatNoImage), 4));
        // 武器脚本不是装扮部位:实际部位是 -1;武器有一个图层
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.WrongPart, 1, 0, -1), Avatar(w, P(WardrobeFixture.WeaponStart), 3));
        // 灵气(部位 9)没有 [animation job] 块,当成上衣交上来:部位不符排在"没有变体"前面
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.WrongPart, 0, 0, 9), Avatar(w, P(WardrobeFixture.Aurora), 3));
        // 只有别的职业的块的帽子(本职业没有变体)当成上衣:同样先报部位
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.WrongPart, 0, 0, 0), Avatar(w, P(WardrobeFixture.HatOtherJob), 3));
    }

    [Fact]
    public void WrongPartAlsoCoversPartNumbersOutsideTheNineAvatarParts()
    {
        using var w = new LookWhyWorld();

        // 部位 10(武器槽)、11、-1 都不是时装部位:脚本的实际部位照实报
        Assert.Equal(new AvatarSkip(10, AvatarSkipReason.WrongPart, 1, 0, 0), Avatar(w, P(WardrobeFixture.Hat), 10));
        Assert.Equal(new AvatarSkip(11, AvatarSkipReason.WrongPart, 1, 0, 0), Avatar(w, P(WardrobeFixture.Hat), 11));
        Assert.Equal(new AvatarSkip(-1, AvatarSkipReason.WrongPart, 1, 0, 0), Avatar(w, P(WardrobeFixture.Hat), -1));
        // 武器脚本的"部位"也是 -1:与部位号 -1 相等,仍然画不出来(衣柜只认 0 到 9),所以是部位不符、实际 -1,不是 None
        Assert.Equal(new AvatarSkip(-1, AvatarSkipReason.WrongPart, 1, 0, -1), Avatar(w, P(WardrobeFixture.WeaponStart), -1));
        Assert.False(OnlineLook.TryReadAvatar(w.Assets, w.Wardrobe, P(WardrobeFixture.WeaponStart), -1, out _));
    }

    [Fact]
    public void NoVariationListsTheJobsThatDoHaveOne()
    {
        using var w = new LookWhyWorld();

        // 只有别的职业([other],不是任何一个职业)的块、没有任何块(灵气)、本职业的块没有变体(皮肤):一个职业都没有
        Assert.Equal(new AvatarSkip(0, AvatarSkipReason.NoVariation), Avatar(w, P(WardrobeFixture.HatOtherJob), 0));
        Assert.Equal(new AvatarSkip(9, AvatarSkipReason.NoVariation), Avatar(w, P(WardrobeFixture.Aurora), 9));
        Assert.Equal(new AvatarSkip(8, AvatarSkipReason.NoVariation), Avatar(w, P(WardrobeFixture.SkinNoVariation), 8));

        // 多块脚本:职业 0(下界)、2、5(职业名带空格)、10(上界)有变体;3 没有角色脚本读不出外观类、不算;4 有块没变体、不算
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, NA, new[] { 0, 2, 5, 10 }), Avatar(w, LookWhyWorld.MultiCoat.FullPath, 3));
        // 只有牧师(4)有
        Assert.Equal(new AvatarSkip(0, AvatarSkipReason.NoVariation, 0, 0, NA, new[] { 4 }), Avatar(w, LookWhyWorld.PriestOnlyHat.FullPath, 0));
        // 本职业的块有图层没有变体(图层不算数,Layers 是 0),别的职业(枪手 2)有变体
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, NA, new[] { 2 }), Avatar(w, LookWhyWorld.TesterNoVariationCoat.FullPath, 3));
        // 皮肤:只有枪手有
        Assert.Equal(new AvatarSkip(8, AvatarSkipReason.NoVariation, 0, 0, NA, new[] { 2 }), Avatar(w, LookWhyWorld.GunnerSkin.FullPath, 8));
    }

    [Fact]
    public void NoLayersMeansTheVariationIsThereButTheLayerListIsEmpty()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(new AvatarSkip(7, AvatarSkipReason.NoLayers, 0, 0), Avatar(w, P(WardrobeFixture.BeltNoLayer), 7));
    }

    [Fact]
    public void MissingImageCountsEveryMissingLayerNotJustTheFirst()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1), Avatar(w, P(WardrobeFixture.CoatNoImage), 3));            // 一个图层,缺
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 1), Avatar(w, P(WardrobeFixture.CoatHalfImage), 3));          // 三个图层,缺最后一个
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2), Avatar(w, LookWhyWorld.CoatThreeLayersTwoGone.FullPath, 3)); // 三个图层,缺后两个
    }

    [Fact]
    public void MissingSkinImageIsTheSkinsOwnLastGateAndSkinsHaveNoLayers()
    {
        using var w = new LookWhyWorld();

        // 皮肤有变体 (5, 5),指向的皮肤图不在图包里;皮肤没有图层,所以不是"没有图层"也不是"缺图层图"
        Assert.Equal(new AvatarSkip(8, AvatarSkipReason.MissingSkinImage, 0), Avatar(w, P(WardrobeFixture.SkinNoImage), 8));
    }

    // ------------------------------------------------------------------ 时装:各关的先后

    [Fact]
    public void TheGatesAreCheckedInTheDocumentedOrderWhenAnItemFailsSeveralAtOnce()
    {
        using var w = new LookWhyWorld();

        // 读失败 > 部位不符:读不出来就谈不上部位
        Assert.Equal(AvatarSkipReason.ReadFailed, Avatar(w, LookWhyWorld.MissingPath, 3).Reason);
        // 部位不符 > 没有变体 > 没有图层:迷你职业读 HatOtherJob 没有变体,同时图层也是 0,报的是"没有变体"
        Assert.Equal(AvatarSkipReason.WrongPart, Avatar(w, P(WardrobeFixture.HatOtherJob), 5).Reason);
        Assert.Equal(AvatarSkipReason.NoVariation, Avatar(w, P(WardrobeFixture.HatOtherJob), 0).Reason);
        // 皮肤:没有变体 > 皮肤图读不出。枪手没有任何图片,枪手的 0 号皮肤图也读不出,两关都不过,先报没有变体
        Assert.Equal(new AvatarSkip(8, AvatarSkipReason.NoVariation), GunnerAvatar(w, LookWhyWorld.GunnerSkinNoVariation.FullPath, 8));
        // 同一件有变体的皮肤,枪手衣柜读它就只剩皮肤图这一关(脚本里那一行图层读到 1 个:皮肤过关不看图层,但 Layers 照实记下读到的个数)
        Assert.Equal(new AvatarSkip(8, AvatarSkipReason.MissingSkinImage, 1), GunnerAvatar(w, LookWhyWorld.GunnerSkin.FullPath, 8));
        // 皮肤:皮肤图读不出 > 没有图层(皮肤的图层数本来就是 0)
        Assert.Equal(AvatarSkipReason.MissingSkinImage, Avatar(w, P(WardrobeFixture.SkinNoImage), 8).Reason);
        // 没有图层 > 缺图:没有图层时没有图可缺
        Assert.Equal(AvatarSkipReason.NoLayers, Avatar(w, P(WardrobeFixture.BeltNoLayer), 7).Reason);
    }

    [Fact]
    public void TheSameScriptGetsADifferentAnswerFromADifferentJobsWardrobe()
    {
        using var w = new LookWhyWorld();
        string path = LookWhyWorld.MultiCoat.FullPath;

        // 迷你职业没有这件的块;枪手有块有变体、两个图层,但枪手没有图片:两个图层都读不出
        Assert.Equal(AvatarSkipReason.NoVariation, Avatar(w, path, 3).Reason);
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.MissingImage, 2, 2), GunnerAvatar(w, path, 3));
    }

    // ------------------------------------------------------------------ 武器

    [Theory]
    [InlineData(nameof(WardrobeFixture.WeaponStart), 1)]
    [InlineData(nameof(WardrobeFixture.WeaponOther), 1)]
    [InlineData(nameof(LookFixture.WeaponTwoLayer), 2)]
    public void AWeaponThatCanBeDrawnIsNoSkipAndReportsItsLayerCount(string which, int layers)
    {
        using var w = new LookWhyWorld();
        var equ = (WardrobeFixture.Equ)(typeof(WardrobeFixture).GetField(which) ?? typeof(LookFixture).GetField(which)).GetValue(null);

        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.None, layers), WeaponOf(w, P(equ)));
    }

    [Fact]
    public void WeaponReadFailedCoversEmptyPathsMissingScriptsBrokenScriptsAndNoClass()
    {
        using var w = new LookWhyWorld();
        var failed = new AvatarSkip(Weapon, AvatarSkipReason.ReadFailed);

        Assert.Equal(failed, WeaponOf(w, null));
        Assert.Equal(failed, WeaponOf(w, ""));
        Assert.Equal(failed, WeaponOf(w, LookWhyWorld.MissingPath));
        Assert.Equal(failed, WeaponOf(w, LookFixture.GarbageWeaponPath));
        Assert.Equal(failed, WeaponOf(w, LookFixture.TruncatedWeaponPath));
        Assert.Equal(failed, OnlineLook.DiagnoseWeapon(w.Assets, null, P(WardrobeFixture.WeaponStart)));
        Assert.Equal(failed, OnlineLook.DiagnoseWeapon(null, w.Class, P(WardrobeFixture.WeaponStart)));
    }

    [Fact]
    public void AScriptThatIsNotAWeaponIsWrongPartWithItsRealPart()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.WrongPart, 1, 0, 0), WeaponOf(w, P(WardrobeFixture.Hat)));              // 帽子:实际部位 0
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.WrongPart, 0, 0, 9), WeaponOf(w, P(WardrobeFixture.Aurora)));            // 灵气:实际部位 9,没有图层
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.WrongPart, 0, 0, 8), WeaponOf(w, P(WardrobeFixture.SkinWorn)));          // 皮肤:实际部位 8,皮肤没有图层
    }

    [Fact]
    public void WeaponNoVariationListsTheJobsThatDoHaveOne()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.NoVariation), WeaponOf(w, P(LookFixture.WeaponOtherJob)));
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.NoVariation, 0, 0, NA, new[] { 2 }), WeaponOf(w, LookWhyWorld.GunnerWeapon.FullPath));
    }

    [Fact]
    public void WeaponNoLayersAndMissingImagesAreToldApart()
    {
        using var w = new LookWhyWorld();

        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.NoLayers, 0, 0), WeaponOf(w, P(LookFixture.WeaponNoLayers)));
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1), WeaponOf(w, P(LookFixture.WeaponNoImage)));                       // 一个图层,图文件名在图包里查不到
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 2, 1), WeaponOf(w, P(LookFixture.WeaponHalfImage)));                     // 两个图层缺第二个
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1), WeaponOf(w, P(LookFixture.WeaponBrokenImage)));                   // 名字在图包里、内容不是 IMG:也算读不出
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 3, 2), WeaponOf(w, LookWhyWorld.WeaponThreeLayersTwoGone.FullPath));      // 三个图层缺两个:数全部
    }

    [Fact]
    public void AWeaponWhoseTypeIsWrittenInOtherCaseIsStillAWeaponForTheClassification()
    {
        using var w = new LookWhyWorld();
        string path = LookWhyWorld.WeaponThreeLayersTwoGone.FullPath;

        // 前提:脚本里写的是 [Weapon](大写 W);过关判据不分大小写,它在本职业下三个图层缺两个,所以画不出来
        Assert.Equal("[Weapon]", AvatarItem.Read(w.Assets, w.Class, path).EquipmentType);
        Assert.False(OnlineLook.TryReadWeapon(w.Assets, w.Class, path, out _));
        // 分类也必须认它是武器:卡在"缺图"这一关,不是"部位不符"
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 3, 2), WeaponOf(w, path));
    }

    [Fact]
    public void TheWeaponDiagnosisNeverReportsSkinOrRuleOrWearReasons()
    {
        using var w = new LookWhyWorld();
        var allowed = new HashSet<AvatarSkipReason>
        {
            AvatarSkipReason.None, AvatarSkipReason.ReadFailed, AvatarSkipReason.WrongPart, AvatarSkipReason.NoVariation,
            AvatarSkipReason.NoLayers, AvatarSkipReason.MissingImage,
        };
        foreach (string path in w.AllPaths())
        {
            Assert.Contains(WeaponOf(w, path).Reason, allowed);
        }
    }

    // ------------------------------------------------------------------ 与穿戴路径逐项一致(表驱动)

    private static IEnumerable<string> PathsWithEmpties(LookWhyWorld w)
    {
        yield return null;
        yield return "";
        foreach (string path in w.AllPaths())
        {
            yield return path;
        }
    }

    [Fact]
    public void AvatarDiagnosisSaysNoSkipExactlyWhenTheItemCanBeWorn()
    {
        using var w = new LookWhyWorld();
        var seen = new HashSet<AvatarSkipReason>();
        int cases = 0;
        int shown = 0;

        foreach ((string label, AvatarWardrobe wardrobe) in new[] { ("tester", w.Wardrobe), ("gunner", w.GunnerWardrobe) })
        {
            foreach (string path in PathsWithEmpties(w))
            {
                for (int part = -1; part <= 11; part++)                                  // 含越界的部位号
                {
                    bool worn = OnlineLook.TryReadAvatar(w.Assets, wardrobe, path, part, out AvatarItem item);
                    AvatarSkip why = OnlineLook.DiagnoseAvatar(w.Assets, wardrobe, path, part);
                    string at = label + " " + (path ?? "<null>") + " part " + part;

                    Assert.True(worn == (why.Reason == AvatarSkipReason.None), at + ": " + why);
                    Assert.Equal(part, why.Part);
                    Assert.Equal(worn, item != null);
                    Assert.NotEqual(AvatarSkipReason.RuleRejected, why.Reason);          // 这两关是会话在规则与穿戴时记的,读取这一层不会出
                    Assert.NotEqual(AvatarSkipReason.WearRefused, why.Reason);
                    AssertPostcondition(w, wardrobe, path, part, why, at);
                    seen.Add(why.Reason);
                    cases++;
                    shown += worn ? 1 : 0;
                }
            }
        }

        // 表不是空转:每种读取层的原因都出现过,画得出来的也有
        Assert.Equal(2 * (w.AllPaths().Count + 2) * 13, cases);
        Assert.Equal(17, shown);                        // 迷你职业下 17 件装扮各只在自己的部位画得出来(六件默认外观 + 十一件可穿的);枪手没有图片,一件也画不出来
        foreach (AvatarSkipReason reason in new[]
        {
            AvatarSkipReason.None, AvatarSkipReason.ReadFailed, AvatarSkipReason.WrongPart, AvatarSkipReason.NoVariation,
            AvatarSkipReason.NoLayers, AvatarSkipReason.MissingImage, AvatarSkipReason.MissingSkinImage,
        })
        {
            Assert.Contains(reason, seen);
        }
    }

    // 独立的"有变体的职业"算法(只给表驱动的核对用;有手算期望值的用例在上面):每个职业 0 到 10,能造出外观类并读出变体的
    private static int[] JobsWithVariation(LookWhyWorld w, string path)
    {
        var jobs = new List<int>();
        for (int job = 0; job < 11; job++)
        {
            try
            {
                AvatarItem other = AvatarItem.Read(w.Assets, JobOutfits.ClassOf(w.Assets, job), path.Replace('\\', '/'));
                if (other != null && other.HasVariation)
                {
                    jobs.Add(job);
                }
            }
            catch (DnfFormatException)
            {
                // 这个职业没有角色脚本,不算
            }
        }
        return jobs.ToArray();
    }

    // 每个原因各自的事后条件:用直接读脚本、直接查图的办法,独立地确认"这个原因说的事确实成立"
    private static void AssertPostcondition(LookWhyWorld w, AvatarWardrobe wardrobe, string path, int part, AvatarSkip why, string at)
    {
        AvatarItem read = null;
        bool threw = false;
        try
        {
            read = string.IsNullOrEmpty(path) ? null : AvatarItem.Read(w.Assets, wardrobe.Base.Class, path.Replace('\\', '/'));
        }
        catch (DnfFormatException)
        {
            threw = true;
        }

        switch (why.Reason)
        {
            case AvatarSkipReason.ReadFailed:
                Assert.True(read == null || threw, at);
                Assert.Equal(0, why.Layers);
                break;
            case AvatarSkipReason.None:
                Assert.NotNull(read);
                Assert.Equal(read.Layers.Count, why.Layers);
                break;
            case AvatarSkipReason.WrongPart:
                Assert.NotNull(read);
                Assert.True(part < 0 || AvatarWardrobe.PartOf(read) != part, at);
                Assert.Equal(AvatarWardrobe.PartOf(read), why.ActualPart);
                break;
            case AvatarSkipReason.NoVariation:
                Assert.NotNull(read);
                Assert.False(read.HasVariation, at);
                Assert.Equal(part, AvatarWardrobe.PartOf(read));
                Assert.Equal(0, why.Layers);
                Assert.Equal(JobsWithVariation(w, path), why.VariationJobs.ToArray());
                break;
            case AvatarSkipReason.NoLayers:
                Assert.NotNull(read);
                Assert.True(read.HasVariation && read.Layers.Count == 0 && part != AvatarWardrobe.SkinPart, at);
                break;
            case AvatarSkipReason.MissingImage:
                Assert.NotNull(read);
                Assert.True(read.HasVariation && part != AvatarWardrobe.SkinPart, at);
                int missing = read.Layers.Count(l => l.ImagePath == null || !w.Assets.TryGetFrame(l.ImagePath, 0, out _));
                Assert.True(missing >= 1, at);
                Assert.Equal(read.Layers.Count, why.Layers);
                Assert.Equal(missing, why.MissingLayers);
                break;
            case AvatarSkipReason.MissingSkinImage:
                Assert.NotNull(read);
                Assert.True(read.HasVariation && part == AvatarWardrobe.SkinPart, at);
                Assert.False(w.Assets.TryGetFrame(wardrobe.Base.Class.BodyImage(read.AvatarNumber), 0, out _), at);
                break;
        }
    }

    [Fact]
    public void WeaponDiagnosisSaysNoSkipExactlyWhenTheWeaponCanBeWorn()
    {
        using var w = new LookWhyWorld();
        var seen = new HashSet<AvatarSkipReason>();
        int cases = 0;
        int shown = 0;
        AvatarClass gunnerClass = w.GunnerWardrobe.Base.Class;

        foreach (AvatarClass cls in new[] { w.Class, gunnerClass, null })
        {
            foreach (string path in PathsWithEmpties(w))
            {
                bool worn = OnlineLook.TryReadWeapon(w.Assets, cls, path, out AvatarItem weapon);
                AvatarSkip why = OnlineLook.DiagnoseWeapon(w.Assets, cls, path);
                string at = (cls == null ? "no class" : cls.JobTag) + " " + (path ?? "<null>");

                Assert.True(worn == (why.Reason == AvatarSkipReason.None), at + ": " + why);
                Assert.Equal(Weapon, why.Part);
                Assert.Equal(worn, weapon != null);
                seen.Add(why.Reason);
                cases++;
                shown += worn ? 1 : 0;
            }
        }

        Assert.Equal(3 * (w.AllPaths().Count + 2), cases);
        Assert.Equal(3, shown);                         // 只有迷你职业下的起手武器、另一把武器与两层武器画得出来(枪手没有图片,空类什么也读不到)
        foreach (AvatarSkipReason reason in new[]
        {
            AvatarSkipReason.None, AvatarSkipReason.ReadFailed, AvatarSkipReason.WrongPart, AvatarSkipReason.NoVariation,
            AvatarSkipReason.NoLayers, AvatarSkipReason.MissingImage,
        })
        {
            Assert.Contains(reason, seen);
        }
    }

    // ------------------------------------------------------------------ 穿戴路径的老行为不变

    [Fact]
    public void TheWearPathsKeepTheirOldContractIncludingTheNullResourcesThrow()
    {
        using var w = new LookWhyWorld();

        Assert.Throws<ArgumentNullException>(() => OnlineLook.TryReadAvatar(null, w.Wardrobe, P(WardrobeFixture.Hat), 0, out _));
        Assert.Throws<ArgumentNullException>(() => OnlineLook.TryReadWeapon(null, w.Class, P(WardrobeFixture.WeaponStart), out _));

        // 画不出来:out 一律为 null;画得出来:out 是读出来的那一件,路径与读取一致
        Assert.False(OnlineLook.TryReadAvatar(w.Assets, w.Wardrobe, P(WardrobeFixture.CoatNoImage), 3, out AvatarItem none));
        Assert.Null(none);
        Assert.True(OnlineLook.TryReadAvatar(w.Assets, w.Wardrobe, P(WardrobeFixture.CoatOne), 3, out AvatarItem coat));
        Assert.Equal(P(WardrobeFixture.CoatOne), coat.EquPath);
        Assert.Equal(2, coat.Layers.Count);
        Assert.False(OnlineLook.TryReadWeapon(w.Assets, w.Class, P(LookFixture.WeaponNoImage), out AvatarItem noWeapon));
        Assert.Null(noWeapon);
        Assert.True(OnlineLook.TryReadWeapon(w.Assets, w.Class, P(LookFixture.WeaponTwoLayer), out AvatarItem weapon));
        Assert.Equal(P(LookFixture.WeaponTwoLayer), weapon.EquPath);
    }

    [Fact]
    public void DiagnosingDoesNotChangeWhatTheWardrobeWears()
    {
        using var w = new LookWhyWorld();
        AvatarOutfit before = w.Wardrobe.Current;
        string[] layersBefore = before.Layers.Select(l => l.ImagePath).ToArray();

        foreach (string path in w.AllPaths())
        {
            for (int part = 0; part < AvatarWardrobe.PartCount; part++)
            {
                OnlineLook.DiagnoseAvatar(w.Assets, w.Wardrobe, path, part);
            }
            OnlineLook.DiagnoseWeapon(w.Assets, w.Class, path);
        }

        Assert.Same(before, w.Wardrobe.Current);
        Assert.Equal(layersBefore, w.Wardrobe.Current.Layers.Select(l => l.ImagePath).ToArray());
    }

    // ------------------------------------------------------------------ 永不抛异常、路径写法

    [Fact]
    public void DiagnosingNeverThrowsEvenWhenTheDataSourceIsGone()
    {
        var w = new LookWhyWorld();
        string coat = P(WardrobeFixture.CoatNoImage);                                     // 这两件在世界造好时没读过,脚本没有进缓存
        string weapon = P(LookFixture.WeaponNoImage);
        w.Dispose();                                                                      // 关掉数据文件:之后再读没缓存过的脚本抛的是 ObjectDisposedException,不是格式错误

        // 前提:这里确实抛了异常,并且不是穿戴那一支 catch (DnfFormatException) 接得住的那种
        Exception thrown = Assert.ThrowsAny<Exception>(() => AvatarItem.Read(w.Assets, w.Class, coat));
        Assert.False(thrown is DnfFormatException);

        // 诊断不抛,记成读失败(部位号照实带上)
        Assert.Equal(new AvatarSkip(3, AvatarSkipReason.ReadFailed), OnlineLook.DiagnoseAvatar(w.Assets, w.Wardrobe, coat, 3));
        Assert.Equal(new AvatarSkip(Weapon, AvatarSkipReason.ReadFailed), OnlineLook.DiagnoseWeapon(w.Assets, w.Class, weapon));
    }

    [Fact]
    public void BackslashPathsGiveTheSameAnswerAsSlashPathsForEveryItemPartAndWardrobe()
    {
        using var w = new LookWhyWorld();

        foreach (string path in w.AllPaths())
        {
            string backslashed = path.Replace('/', '\\');
            for (int part = 0; part < AvatarWardrobe.PartCount; part++)
            {
                Assert.Equal(Avatar(w, path, part), Avatar(w, backslashed, part));
                Assert.Equal(GunnerAvatar(w, path, part), GunnerAvatar(w, backslashed, part));
            }
            Assert.Equal(WeaponOf(w, path), WeaponOf(w, backslashed));
        }
        // 不是空转:带职业列表的"没有变体"在反斜杠写法下列出的职业与斜杠写法一样
        Assert.Equal(new[] { 0, 2, 5, 10 }, Avatar(w, LookWhyWorld.MultiCoat.FullPath.Replace('/', '\\'), 3).VariationJobs.ToArray());
        Assert.Equal(new[] { 2 }, WeaponOf(w, LookWhyWorld.GunnerWeapon.FullPath.Replace('/', '\\')).VariationJobs.ToArray());
    }
}
