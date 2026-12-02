using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 外观"跳过原因"的数据(S-4:<see cref="AvatarSkip"/> 与 <see cref="AvatarSkipReason"/>):日志写法、取值的归一化、相等判断。
/// 期望值全是手写的字面值:原因词、部位词与各原因追加的字段,与 <c>OnlineTownLog.LookWhy</c> 的黄金串逐字对应(见 <see cref="OnlineLookWhyLogTests"/>)。
/// </summary>
public class AvatarSkipTests
{
    private const int Weapon = AvatarSkip.WeaponPart;

    [Fact]
    public void TheWeaponPartIsTheEquipmentPartAfterTheNineAvatarPartsAndHasItsOwnWord()
    {
        Assert.Equal(10, AvatarSkip.WeaponPart);
        Assert.Equal(EquipmentParts.Weapon, AvatarSkip.WeaponPart);
        Assert.Equal("weapon", OnlineLook.WeaponPartToken);
        Assert.Equal("weapon", AvatarSkip.PartToken(10));
        Assert.Equal("0", AvatarSkip.PartToken(0));
        Assert.Equal("9", AvatarSkip.PartToken(9));
        Assert.Equal("-1", AvatarSkip.PartToken(-1));
    }

    [Theory]
    [InlineData(AvatarSkipReason.None, "none")]
    [InlineData(AvatarSkipReason.ReadFailed, "read")]
    [InlineData(AvatarSkipReason.WrongPart, "part")]
    [InlineData(AvatarSkipReason.NoVariation, "novariation")]
    [InlineData(AvatarSkipReason.NoLayers, "nolayers")]
    [InlineData(AvatarSkipReason.MissingImage, "image")]
    [InlineData(AvatarSkipReason.MissingSkinImage, "skinimage")]
    [InlineData(AvatarSkipReason.RuleRejected, "rule")]
    [InlineData(AvatarSkipReason.WearRefused, "wear")]
    public void EveryReasonHasItsOwnLowercaseWord(AvatarSkipReason reason, string word)
    {
        Assert.Equal(word, AvatarSkip.ReasonToken(reason));
    }

    [Fact]
    public void TheReasonValuesAreStableBecauseNewOnesOnlyAppend()
    {
        Assert.Equal(0, (int)AvatarSkipReason.None);
        Assert.Equal(1, (int)AvatarSkipReason.ReadFailed);
        Assert.Equal(2, (int)AvatarSkipReason.WrongPart);
        Assert.Equal(3, (int)AvatarSkipReason.NoVariation);
        Assert.Equal(4, (int)AvatarSkipReason.NoLayers);
        Assert.Equal(5, (int)AvatarSkipReason.MissingImage);
        Assert.Equal(6, (int)AvatarSkipReason.MissingSkinImage);
        Assert.Equal(7, (int)AvatarSkipReason.RuleRejected);
        Assert.Equal(8, (int)AvatarSkipReason.WearRefused);
        Assert.Equal(9, Enum.GetValues(typeof(AvatarSkipReason)).Length);
        Assert.Equal("unknown", AvatarSkip.ReasonToken((AvatarSkipReason)99));
    }

    // ------------------------------------------------------------------ 日志写法(黄金串)

    public static IEnumerable<object[]> Goldens()
    {
        yield return new object[] { new AvatarSkip(1, AvatarSkipReason.ReadFailed), "part=1 reason=read" };
        yield return new object[] { new AvatarSkip(2, AvatarSkipReason.WrongPart, 1, 0, 0), "part=2 reason=part actual=0" };
        yield return new object[] { new AvatarSkip(2, AvatarSkipReason.WrongPart, 0, 0, -1), "part=2 reason=part actual=-1" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.WrongPart, 1, 0, 9), "part=weapon reason=part actual=9" };
        yield return new object[] { new AvatarSkip(8, AvatarSkipReason.NoVariation), "part=8 reason=novariation varjobs=none" };
        yield return new object[] { new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 2 }), "part=3 reason=novariation varjobs=2" };
        yield return new object[] { new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 0, 2, 5, 10 }), "part=3 reason=novariation varjobs=0,2,5,10" };
        yield return new object[] { new AvatarSkip(0, AvatarSkipReason.NoLayers), "part=0 reason=nolayers layers=0 missing=0" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.NoLayers), "part=weapon reason=nolayers layers=0 missing=0" };
        yield return new object[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2), "part=3 reason=image layers=3 missing=2" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1), "part=weapon reason=image layers=1 missing=1" };
        yield return new object[] { new AvatarSkip(8, AvatarSkipReason.MissingSkinImage, 0), "part=8 reason=skinimage" };
        yield return new object[] { new AvatarSkip(5, AvatarSkipReason.RuleRejected, 2), "part=5 reason=rule" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.RuleRejected, 1), "part=weapon reason=rule" };
        yield return new object[] { new AvatarSkip(6, AvatarSkipReason.WearRefused, 2), "part=6 reason=wear" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.WearRefused), "part=weapon reason=wear" };
        yield return new object[] { new AvatarSkip(4, AvatarSkipReason.None, 1), "part=4 reason=none" };
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void TheLogTextIsEnumWordsAndIntegersInAFixedOrder(AvatarSkip skip, string text)
    {
        Assert.Equal(text, skip.ToString());
    }

    [Fact]
    public void ExtraFieldsAppearOnlyUnderTheirOwnReason()
    {
        // 同样的数值放进别的原因里,追加的字段不出现(layers/missing 只给 image 与 nolayers,actual 只给 part,varjobs 只给 novariation)
        var jobs = new[] { 2, 4 };
        Assert.Equal("part=3 reason=read", new AvatarSkip(3, AvatarSkipReason.ReadFailed, 3, 2, 5, jobs).ToString());
        Assert.Equal("part=3 reason=skinimage", new AvatarSkip(3, AvatarSkipReason.MissingSkinImage, 3, 2, 5, jobs).ToString());
        Assert.Equal("part=3 reason=part actual=5", new AvatarSkip(3, AvatarSkipReason.WrongPart, 3, 2, 5, jobs).ToString());
        Assert.Equal("part=3 reason=novariation varjobs=2,4", new AvatarSkip(3, AvatarSkipReason.NoVariation, 3, 2, 5, jobs).ToString());
        Assert.Equal("part=3 reason=image layers=3 missing=2", new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2, 5, jobs).ToString());
        Assert.Equal("part=3 reason=nolayers layers=3 missing=2", new AvatarSkip(3, AvatarSkipReason.NoLayers, 3, 2, 5, jobs).ToString());
    }

    // ------------------------------------------------------------------ 取值的归一化

    [Fact]
    public void OnlyTheWrongPartReasonCarriesTheActualPartAndOnlyNoVariationCarriesTheJobs()
    {
        var wrong = new AvatarSkip(3, AvatarSkipReason.WrongPart, 1, 0, 7, new[] { 1 });
        Assert.Equal(7, wrong.ActualPart);
        Assert.Empty(wrong.VariationJobs);

        var none = new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, 7, new[] { 4, 2 });
        Assert.Equal(AvatarSkip.NotApplicable, none.ActualPart);
        Assert.Equal(new[] { 2, 4 }, none.VariationJobs);

        var image = new AvatarSkip(3, AvatarSkipReason.MissingImage, 2, 1, 7, new[] { 4, 2 });
        Assert.Equal(-2, image.ActualPart);
        Assert.Empty(image.VariationJobs);
    }

    [Fact]
    public void TheJobListIsSortedAndDeduplicatedAndNeverNull()
    {
        var skip = new AvatarSkip(0, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 10, 2, 5, 2, 0, 10 });
        Assert.Equal(new[] { 0, 2, 5, 10 }, skip.VariationJobs);
        Assert.NotNull(new AvatarSkip(0, AvatarSkipReason.NoVariation).VariationJobs);
        Assert.Empty(new AvatarSkip(0, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, null).VariationJobs);
        Assert.Empty(new AvatarSkip(0, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, Array.Empty<int>()).VariationJobs);
    }

    [Fact]
    public void TheLayerCountsAreClampedToASaneRange()
    {
        var negative = new AvatarSkip(0, AvatarSkipReason.MissingImage, -3, -1);
        Assert.Equal(0, negative.Layers);
        Assert.Equal(0, negative.MissingLayers);

        var over = new AvatarSkip(0, AvatarSkipReason.MissingImage, 2, 5);
        Assert.Equal(2, over.Layers);
        Assert.Equal(2, over.MissingLayers);                                    // 缺的不会比总数多

        var ok = new AvatarSkip(0, AvatarSkipReason.MissingImage, 3, 2);
        Assert.Equal(3, ok.Layers);
        Assert.Equal(2, ok.MissingLayers);
    }

    [Fact]
    public void TheDefaultValueIsNoSkipWithNeutralFields()
    {
        AvatarSkip skip = default;
        Assert.Equal(AvatarSkipReason.None, skip.Reason);
        Assert.Equal(0, skip.Part);
        Assert.Equal(-2, skip.ActualPart);                                      // 不是 0:没有"实际部位"
        Assert.Empty(skip.VariationJobs);
        Assert.Equal("part=0 reason=none", skip.ToString());
        Assert.False(skip.IsWeapon);
        Assert.True(new AvatarSkip(Weapon, AvatarSkipReason.NoLayers).IsWeapon);
    }

    // ------------------------------------------------------------------ 相等

    [Fact]
    public void EqualityLooksAtEveryField()
    {
        var a = new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2);
        Assert.Equal(a, new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2));
        Assert.Equal(a.GetHashCode(), new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2).GetHashCode());
        Assert.True(a.Equals((object)new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2)));
        Assert.False(a.Equals("part=3"));

        Assert.NotEqual(a, new AvatarSkip(4, AvatarSkipReason.MissingImage, 3, 2));
        Assert.NotEqual(a, new AvatarSkip(3, AvatarSkipReason.NoLayers, 3, 2));
        Assert.NotEqual(a, new AvatarSkip(3, AvatarSkipReason.MissingImage, 4, 2));
        Assert.NotEqual(a, new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 1));

        var wrong = new AvatarSkip(3, AvatarSkipReason.WrongPart, 0, 0, 5);
        Assert.NotEqual(wrong, new AvatarSkip(3, AvatarSkipReason.WrongPart, 0, 0, 6));

        var jobs = new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 2, 4 });
        Assert.Equal(jobs, new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 4, 2 }));
        Assert.NotEqual(jobs, new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 2 }));
        Assert.NotEqual(jobs, new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 2, 5 }));
        Assert.NotEqual(jobs, new AvatarSkip(3, AvatarSkipReason.NoVariation));
    }
}
