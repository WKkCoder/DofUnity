using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// S-9:<see cref="AvatarSession.LookCloneVersion"/>——克隆记录表(<see cref="AvatarSession.LookClone"/> 背后那张按部位的表)内容变过几次。
/// 宿主每帧都问一次"要不要重写克隆日志行",所以要有一个读起来不分配内存的变化计数,不能每帧现算 <see cref="AvatarSession.LookClone"/>(它每次调用都新建一张表)再比较。
/// 钉住:表内容真变了(多了一个部位、少了一个部位、同一个部位的状态/是否穿上/被指向那件卡在哪一关变了)才加一,每次变化恰好加一;
/// 没变不加——包括整张表一直是空的、清单变了而表没变、清单根本没变(重复同步)。<see cref="AvatarCloneLook"/> 的按值相等逐字段单测一遍
/// (真实会话里"是否穿上"变一定连带"卡在哪一关"变,单靠会话测不出只有它变的情形)。
/// 素材是合成夹具(<see cref="CloneWorld"/>),号码、编号、路径全是编的,期望值手算。
/// </summary>
public class AvatarSessionCloneVersionTests
{
    private static AvatarCloneLook Look(int part, AvatarCloneState state, bool used = false, AvatarSkipReason donorReason = AvatarSkipReason.None) =>
        new AvatarCloneLook(part, state, used, donorReason);

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            World = new CloneWorld();
            Progress = World.NewOnlineHero(2);
            Session = AvatarSession.ForJob(World.Assets, Progress, JobLook.For(2), () => World.BareBase);
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            Hero = new TownHero(World.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        public CloneWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        /// <summary>服务端同步:时装槽(0 到 9)这几条,然后会话对账。</summary>
        public void Apply(params OnlineItemSlotEntry[] avatars)
        {
            Progress.ApplyOnlineItems(LookWorld.Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));
            Session.Sync(Hero);
        }

        public void Dispose()
        {
            World.Dispose();
        }
    }

    // ------------------------------------------------------------------ 没有克隆记录就一直是 0

    [Fact]
    public void ASessionThatNeverMeetsACloneContainerStaysAtZeroThroughEveryRealignment()
    {
        using var rig = new Rig();
        Assert.Equal(0, rig.Session.LookCloneVersion);                                   // 还没同步过

        rig.Session.Sync(rig.Hero);
        Assert.Equal(0, rig.Session.LookCloneVersion);                                   // 清单版本是 0、没有对账过

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat));                                  // 对账了:一件自己画得出来的帽子
        Assert.Equal(1, rig.Progress.OnlineAvatarVersion);
        Assert.Equal(0, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat), rig.World.Slot(WardrobeFixture.CoatOne));   // 清单变了,又对账了一遍,表仍是空的
        Assert.Equal(2, rig.Progress.OnlineAvatarVersion);
        Assert.Equal(0, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat), rig.World.Slot(WardrobeFixture.CoatOne));   // 一模一样再来一遍:清单没变,不对账
        Assert.Equal(2, rig.Progress.OnlineAvatarVersion);
        Assert.Equal(0, rig.Session.LookCloneVersion);

        Assert.Empty(rig.Session.LookClone);                                             // 表确实一直是空的
    }

    // ------------------------------------------------------------------ 一步一步:变了恰好加一,没变不加

    [Fact]
    public void TheCounterGoesUpByExactlyOneForEveryRealChangeOfTheTableAndNeverOtherwise()
    {
        using var rig = new Rig();
        WardrobeFixture.Equ coat = CloneWorld.ContainerCoat;

        rig.Apply(rig.World.Slot(coat));                                                                           // 上衣容器,没有号:表里出现部位 3(NotCloned)
        Assert.Equal(new[] { Look(3, AvatarCloneState.NotCloned) }, rig.Session.LookClone);
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat));                                                                           // 同一份再来:清单没变,不对账
        rig.Session.Sync(rig.Hero);                                                                                // 再多同步两次
        rig.Session.Sync(rig.Hero);
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat, CloneWorld.UnknownCode));                                                   // 号码出现、目录里没有:NotCloned → Absent
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);

        int before = rig.Progress.OnlineAvatarVersion;
        rig.Apply(rig.World.Slot(coat, CloneWorld.UnknownCode + 1));                                               // 换一个同样查不到的号:清单版本变了、重判了一遍,表没变
        Assert.Equal(before + 1, rig.Progress.OnlineAvatarVersion);
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat, (uint)LookWorld.PotionCode));                                               // 只有状态变:Absent → NotEquipment(没穿上、没有原因,都与之前一样)
        Assert.Equal(new[] { Look(3, AvatarCloneState.NotEquipment) }, rig.Session.LookClone);
        Assert.Equal(3, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat, rig.World.Points(WardrobeFixture.CoatOne)));                                // 指向一件穿得出来的上衣:穿上了
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(4, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat, rig.World.Points(WardrobeFixture.CoatTwo)));                                // 改指向另一件也穿得出来的上衣:穿的东西变了,记录一字不变
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(4, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(coat, rig.World.Points(WardrobeFixture.Shoes)));                                  // 指向的是鞋(部位 5):WrongPart
        Assert.Equal(new[] { Look(3, AvatarCloneState.WrongPart) }, rig.Session.LookClone);
        Assert.Equal(5, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne));                                                        // 部位 3 换成自己画得出来的上衣:克隆记录被清掉
        Assert.Empty(rig.Session.LookClone);
        Assert.Equal(6, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne), rig.World.Slot(WardrobeFixture.Hat));                   // 表本来就是空的,清单变了
        Assert.Equal(6, rig.Session.LookCloneVersion);

        rig.Apply();                                                                                               // 清单空了,表仍是空的
        Assert.Equal(6, rig.Session.LookCloneVersion);
    }

    // ------------------------------------------------------------------ 逐个字段

    [Fact]
    public void AChangeOfOnlyTheReasonTheDonorWasSkippedForCounts()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat, rig.World.Points(WardrobeFixture.HatOtherJob)));        // 被指向的帽子本职业没有变体:没穿上,原因 novariation
        Assert.Equal(new[] { Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.NoVariation) }, rig.Session.LookClone);
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat, rig.World.Points(CloneWorld.DonorGarbage)));            // 换成脚本读不出的那件:状态、是否穿上都不变,只有原因变成 read
        Assert.Equal(new[] { Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.ReadFailed) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat, rig.World.Points(CloneWorld.DonorTruncated)));          // 又换成另一件同样读不出的:原因同样是 read,表没变
        Assert.Equal(new[] { Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.ReadFailed) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);
    }

    [Fact]
    public void AChangeFromDrawnToNotDrawnCounts()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));          // 穿上了
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatNoImage)));      // 换成图片缺的上衣:没穿上,卡在 image(是否穿上与原因一起变)
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);
    }

    [Fact]
    public void ARecordAppearingOrVanishingForAPartCountsEvenWhenEveryOtherPartIsUnchanged()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));                              // 部位 3
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(CloneWorld.ContainerShoes, CloneWorld.UnknownCode));   // 部位 5 也出现了;部位 3 的记录一字不变
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent), Look(5, AvatarCloneState.Absent) }, rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(WardrobeFixture.Shoes));                                // 部位 5 换成自己画得出来的鞋:它的记录没了
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent) }, rig.Session.LookClone);
        Assert.Equal(3, rig.Session.LookCloneVersion);

        rig.Apply(rig.World.Slot(WardrobeFixture.Shoes));                                                          // 部位 3 从清单里整个没了:它的记录也没了
        Assert.Empty(rig.Session.LookClone);
        Assert.Equal(4, rig.Session.LookCloneVersion);
    }

    [Fact]
    public void SeveralPartsChangingInOneRealignmentCountOnce()
    {
        using var rig = new Rig();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(CloneWorld.ContainerShoes, CloneWorld.UnknownCode));
        Assert.Equal(1, rig.Session.LookCloneVersion);

        rig.Apply(
            rig.World.Slot(CloneWorld.ContainerCoat, (uint)LookWorld.PotionCode),                                  // 部位 3:Absent → NotEquipment
            rig.World.Slot(CloneWorld.ContainerShoes),                                                             // 部位 5:Absent → NotCloned
            rig.World.Slot(CloneWorld.ContainerHat));                                                              // 部位 0:新出现

        Assert.Equal(
            new[] { Look(0, AvatarCloneState.NotCloned), Look(3, AvatarCloneState.NotEquipment), Look(5, AvatarCloneState.NotCloned) },
            rig.Session.LookClone);
        Assert.Equal(2, rig.Session.LookCloneVersion);                                                             // 一遍对账算一次变化,不是三次
    }

    // ------------------------------------------------------------------ 按值相等(逐字段)

    public static IEnumerable<object[]> DifferingPairs()
    {
        // 每一对只有一个字段不同(AvatarCloneLook 的构造会把非 Resolved 状态的 DonorReason 与"已穿上"的 DonorReason 归零,所以 Used 与 DonorReason 各用能单独变的状态)
        yield return new object[] { Look(3, AvatarCloneState.Absent), Look(4, AvatarCloneState.Absent), "Part" };
        yield return new object[] { Look(3, AvatarCloneState.Absent), Look(3, AvatarCloneState.NotEquipment), "State" };
        yield return new object[] { Look(3, AvatarCloneState.NotCloned), Look(3, AvatarCloneState.WrongPart), "State" };
        yield return new object[] { Look(3, AvatarCloneState.Absent, used: false), Look(3, AvatarCloneState.Absent, used: true), "Used" };
        yield return new object[]
        {
            Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage),
            Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected),
            "DonorReason",
        };
    }

    [Theory]
    [MemberData(nameof(DifferingPairs))]
    public void TwoRecordsThatDifferInOnlyOneFieldAreNotEqualEitherWay(AvatarCloneLook a, AvatarCloneLook b, string field)
    {
        Assert.False(a.Equals(b), field);
        Assert.False(b.Equals(a), field);
        Assert.False(a.Equals((object)b), field);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void TwoRecordsWithEveryFieldTheSameAreEqualAndHashAlike()
    {
        AvatarCloneLook a = Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage);
        AvatarCloneLook b = Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage);

        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a, b);
        Assert.Single(new HashSet<AvatarCloneLook> { a, b });
    }

    [Fact]
    public void ARecordIsNeverEqualToSomethingThatIsNotARecord()
    {
        AvatarCloneLook a = Look(3, AvatarCloneState.Absent);

        Assert.False(a.Equals(null));
        Assert.False(a.Equals("part=3"));
        Assert.False(a.Equals(3));
        Assert.False(a.Equals(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0)));
    }

    [Fact]
    public void AHashSetKeepsEveryDistinctRecordAndMergesTheEqualOnes()
    {
        var set = new HashSet<AvatarCloneLook>
        {
            Look(3, AvatarCloneState.Absent),
            Look(3, AvatarCloneState.Absent),
            Look(4, AvatarCloneState.Absent),
            Look(3, AvatarCloneState.NotEquipment),
            Look(3, AvatarCloneState.Absent, used: true),
            Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage),
            Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage),
            Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected),
        };

        Assert.Equal(6, set.Count);
    }

    // ------------------------------------------------------------------ 两张表的逐部位比较(直接验,每个部位号都走一遍)

    private static AvatarCloneLook?[] Table(params AvatarCloneLook[] looks)
    {
        var table = new AvatarCloneLook?[AvatarWardrobe.PartCount];
        foreach (AvatarCloneLook look in looks)
        {
            table[look.Part] = look;
        }
        return table;
    }

    [Fact]
    public void TheTableComparisonSeesARecordAppearingOrVanishingAtEveryPartNumber()
    {
        for (int part = 0; part < AvatarWardrobe.PartCount; part++)
        {
            AvatarCloneLook?[] with = Table(Look(part, AvatarCloneState.Absent));

            Assert.True(AvatarSession.CloneTableChanged(Table(), with), "出现:part=" + part);
            Assert.True(AvatarSession.CloneTableChanged(with, Table()), "消失:part=" + part);
        }
    }

    [Fact]
    public void TheTableComparisonSeesAChangedRecordAtEveryPartNumberWhateverTheOtherPartsHold()
    {
        for (int part = 0; part < AvatarWardrobe.PartCount; part++)
        {
            int other = (part + 5) % AvatarWardrobe.PartCount;            // 另一个部位,两边都一样
            AvatarCloneLook?[] a = Table(Look(other, AvatarCloneState.WrongPart), Look(part, AvatarCloneState.Absent));
            AvatarCloneLook?[] b = Table(Look(other, AvatarCloneState.WrongPart), Look(part, AvatarCloneState.NotEquipment));

            Assert.True(AvatarSession.CloneTableChanged(a, b), "变了:part=" + part);
            Assert.True(AvatarSession.CloneTableChanged(b, a), "变回:part=" + part);
        }
    }

    [Fact]
    public void TheTableComparisonSeesNothingWhenEveryPartHoldsTheSameRecordEvenInSeparatelyBuiltTables()
    {
        Assert.False(AvatarSession.CloneTableChanged(Table(), Table()));

        // 两张各自新建的表(不是同一个对象),逐部位内容相同,首尾部位(0 与 9)都有
        AvatarCloneLook?[] a = Table(
            Look(0, AvatarCloneState.NotCloned),
            Look(3, AvatarCloneState.Resolved, used: true),
            Look(5, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage),
            Look(9, AvatarCloneState.WrongPart));
        AvatarCloneLook?[] b = Table(
            Look(0, AvatarCloneState.NotCloned),
            Look(3, AvatarCloneState.Resolved, used: true),
            Look(5, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage),
            Look(9, AvatarCloneState.WrongPart));

        Assert.False(AvatarSession.CloneTableChanged(a, b));
        Assert.False(AvatarSession.CloneTableChanged(b, a));
        Assert.False(AvatarSession.CloneTableChanged(a, a));
    }

    [Fact]
    public void TheTableComparisonTellsTheUsedAndTheDonorReasonFieldsApartToo()
    {
        // 会话里"是否穿上"变一定连带"卡在哪一关"变;这里直接给表,让只有其中一个字段变
        AvatarCloneLook?[] notUsed = Table(Look(3, AvatarCloneState.Absent, used: false));
        AvatarCloneLook?[] used = Table(Look(3, AvatarCloneState.Absent, used: true));
        Assert.True(AvatarSession.CloneTableChanged(notUsed, used));

        AvatarCloneLook?[] image = Table(Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage));
        AvatarCloneLook?[] rule = Table(Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected));
        Assert.True(AvatarSession.CloneTableChanged(image, rule));
    }
}
