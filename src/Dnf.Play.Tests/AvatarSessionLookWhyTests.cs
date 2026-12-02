using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 装扮会话的"跳过原因"记录(S-4:<see cref="AvatarSession.LookWhy"/>):联网主角每次对账(<see cref="AvatarSession.Sync"/>)时,服务端的武器与每件时装
/// 没穿上就记下卡在哪一关(读取层的原因见 <see cref="OnlineLook.DiagnoseAvatar"/>;副本规则不让穿、衣柜拒绝是会话自己记的两关);穿上了、清单里没有该部位就清掉。
/// 纯诊断:穿什么、跳过什么、<see cref="OnlineLookReport"/> 都与加这条记录之前逐字相同(既有的 <see cref="AvatarSessionJobLookTests"/>、
/// <see cref="AvatarSessionRuleTests"/> 原样钉着)。素材与期望值同 <see cref="AvatarSessionJobLookTests"/>(合成夹具,手算)。
/// </summary>
public class AvatarSessionLookWhyTests
{
    private const int Weapon = AvatarSkip.WeaponPart;

    /// <summary>可注入的假规则:按装备脚本路径(小写)放行或拒绝,并按被问到的先后记下;<see cref="OnAvatar"/> 在被问到时让测试对衣柜动手脚(造"衣柜拒绝")。</summary>
    private sealed class Rule : IAvatarLookRule
    {
        private readonly Func<string, bool> _allows;

        public Rule(Func<string, bool> allows = null)
        {
            _allows = allows ?? (_ => true);
        }

        public Action<AvatarItem, int> OnAvatar { get; set; }

        public List<string> Calls { get; } = new List<string>();

        public bool AllowsWeapon(AvatarItem weapon)
        {
            string path = weapon.EquPath.ToLowerInvariant();
            Calls.Add("weapon:" + path);
            return _allows(path);
        }

        public bool AllowsAvatar(AvatarItem avatar, int part)
        {
            string path = avatar.EquPath.ToLowerInvariant();
            Calls.Add("avatar:" + part + ":" + path);
            OnAvatar?.Invoke(avatar, part);
            return _allows(path);
        }
    }

    private static string P(WardrobeFixture.Equ equ) => equ.FullPath.ToLowerInvariant();

    private sealed class Rig : IDisposable
    {
        public Rig(int job = 2, IAvatarLookRule rule = null)
        {
            World = new LookWorld();
            Progress = World.NewOnlineHero(job);
            Session = rule == null
                ? AvatarSession.ForJob(World.Assets, Progress, JobLook.For(job), () => World.BareBase)
                : AvatarSession.ForJob(World.Assets, Progress, JobLook.For(job), () => World.BareBase, rule);
            Hero = NewHero(World.Base);                                                  // 主角一开始穿的是带起手武器的那套(城镇原来的外观)
        }

        public LookWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        public static TownHero NewHero(AvatarOutfit outfit)
        {
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            return new TownHero(outfit, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        /// <summary>服务端同步:身上的装备栏(槽 10 起)与时装(槽 0 到 9),然后会话对账。返回会话此时的跳过原因表。</summary>
        public IReadOnlyList<AvatarSkip> Apply(WardrobeFixture.Equ weapon, params WardrobeFixture.Equ[] avatars)
        {
            var worn = new List<OnlineItemSlotEntry>();
            if (weapon != null)
            {
                worn.Add(World.Slot(weapon));
            }
            Progress.ApplyOnlineItems(LookWorld.Sync(worn, avatars.Select(a => World.Slot(a)).ToList()));
            Session.Sync(Hero);
            return Session.LookWhy;
        }

        public string[] Paths() => Hero.Outfit.Layers.Select(l => l.ImagePath).ToArray();

        public void Dispose()
        {
            World.Dispose();
        }
    }

    // LookReport 与 LookWhy 的内在一致:时装的跳过数 = 表里非武器的项数;武器去向是 Skipped 当且仅当表里有武器项;表里没有"没跳过"的项;部位号升序、武器最后
    private static void AssertConsistent(AvatarSession session)
    {
        OnlineLookReport report = session.LookReport.Value;
        IReadOnlyList<AvatarSkip> why = session.LookWhy;
        Assert.Equal(report.AvatarsSkipped, why.Count(s => !s.IsWeapon));
        Assert.Equal(report.Weapon == OnlineWeaponLook.Skipped, why.Any(s => s.IsWeapon));
        Assert.DoesNotContain(why, s => s.Reason == AvatarSkipReason.None);
        int last = -1;
        foreach (AvatarSkip skip in why)
        {
            Assert.True(skip.Part > last, "按部位号升序、武器最后");
            last = skip.Part;
        }
    }

    // ------------------------------------------------------------------ 记什么

    [Fact]
    public void NothingIsRecordedBeforeTheFirstSyncOrWhenEverythingIsWorn()
    {
        using var rig = new Rig();
        Assert.Empty(rig.Session.LookWhy);                                               // 还没同步过

        rig.Apply(WardrobeFixture.WeaponOther, WardrobeFixture.Hat, WardrobeFixture.CoatOne);

        Assert.Empty(rig.Session.LookWhy);                                               // 全穿上了
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Shown, 2, 2), rig.Session.LookReport);
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void EverySkippedPartIsRecordedWithItsOwnReasonInPartOrderAndTheWeaponComesLast()
    {
        using var rig = new Rig();

        IReadOnlyList<AvatarSkip> why = rig.Apply(
            LookFixture.WeaponNoImage,
            WardrobeFixture.HatOtherJob, WardrobeFixture.Face, WardrobeFixture.CoatNoImage, WardrobeFixture.BeltNoLayer, WardrobeFixture.SkinNoImage, WardrobeFixture.Aurora);

        Assert.Equal(
            new[]
            {
                new AvatarSkip(0, AvatarSkipReason.NoVariation),                         // 帽子:只有别的职业的块,没有哪个职业读得到变体
                new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1),                  // 上衣:一个图层,缺
                new AvatarSkip(7, AvatarSkipReason.NoLayers, 0, 0),                      // 腰饰:有变体、没有图层
                new AvatarSkip(8, AvatarSkipReason.MissingSkinImage, 0),                 // 皮肤:皮肤图不在图包里
                new AvatarSkip(9, AvatarSkipReason.NoVariation),                         // 灵气:没有任何块
                new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1),             // 武器:一个图层,缺
            },
            why);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 6, 1), rig.Session.LookReport);   // 下发 6 件时装,只穿上脸
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void ThePartsAndTheWeaponThatWereWornAreNotInTheList()
    {
        using var rig = new Rig();

        IReadOnlyList<AvatarSkip> why = rig.Apply(LookFixture.WeaponTwoLayer, WardrobeFixture.Hat, WardrobeFixture.CoatNoImage);

        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, why);
        AssertConsistent(rig.Session);
    }

    [Theory]
    [InlineData(nameof(LookFixture.WeaponNoImage), AvatarSkipReason.MissingImage, 1, 1)]
    [InlineData(nameof(LookFixture.WeaponHalfImage), AvatarSkipReason.MissingImage, 2, 1)]
    [InlineData(nameof(LookFixture.WeaponBrokenImage), AvatarSkipReason.MissingImage, 1, 1)]
    [InlineData(nameof(LookFixture.WeaponOtherJob), AvatarSkipReason.NoVariation, 0, 0)]
    [InlineData(nameof(LookFixture.WeaponNoLayers), AvatarSkipReason.NoLayers, 0, 0)]
    public void EveryKindOfUnshowableWeaponIsRecordedWithItsReason(string which, AvatarSkipReason reason, int layers, int missing)
    {
        using var rig = new Rig();
        var weapon = (WardrobeFixture.Equ)typeof(LookFixture).GetField(which).GetValue(null);

        IReadOnlyList<AvatarSkip> why = rig.Apply(weapon);

        Assert.Equal(new[] { new AvatarSkip(Weapon, reason, layers, missing) }, why);
        Assert.Equal(OnlineWeaponLook.Skipped, rig.Session.LookReport.Value.Weapon);
        AssertConsistent(rig.Session);
    }

    // ------------------------------------------------------------------ 什么时候清、什么时候重判

    [Fact]
    public void TheRecordIsReJudgedWhenTheItemOfAPartChangesAndClearedWhenItIsWornOrTheServerDropsTheItem()
    {
        using var rig = new Rig();

        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(null, WardrobeFixture.CoatNoImage));
        // 同一个部位换了一件(三个图层缺一个):重判,记录换成新的
        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 1) }, rig.Apply(null, WardrobeFixture.CoatHalfImage));
        // 再换一件穿得上的:穿上,记录清掉
        Assert.Empty(rig.Apply(null, WardrobeFixture.CoatOne));
        AssertConsistent(rig.Session);
        // 换成另一个部位的、穿不上的:上衣不在清单里了,上衣没有记录;新部位的记录在
        Assert.Equal(new[] { new AvatarSkip(0, AvatarSkipReason.NoVariation) }, rig.Apply(null, WardrobeFixture.HatOtherJob));
        AssertConsistent(rig.Session);
        // 清单空了:全部清掉
        Assert.Empty(rig.Apply(null));
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void ARecordedPartIsClearedWhenTheServerListNoLongerHasThatPartAndJudgedAgainWhenItComesBack()
    {
        using var rig = new Rig();

        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(null, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat));
        Assert.Empty(rig.Apply(null, WardrobeFixture.Hat));                              // 上衣不在清单了
        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(null, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat));   // 又回来:重新判、重新记
    }

    [Fact]
    public void AnUnchangedPartKeepsItsRecordWhileOtherPartsChange()
    {
        using var rig = new Rig();

        rig.Apply(null, WardrobeFixture.CoatNoImage);
        // 清单变了(多一件帽子),上衣那一格的物品没变:不重判,记录原样保留;帽子穿上不进表
        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(null, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat));
        // 又多一件穿不上的腰饰:表里按部位号升序两项
        Assert.Equal(
            new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1), new AvatarSkip(7, AvatarSkipReason.NoLayers, 0, 0) },
            rig.Apply(null, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat, WardrobeFixture.BeltNoLayer));
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void TheWeaponRecordStaysForTheSameRejectedWeaponIsReJudgedOnAChangeAndClearedWhenItIsWornOrTakenOff()
    {
        using var rig = new Rig();

        Assert.Equal(new[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(LookFixture.WeaponNoImage));
        // 同样的武器再同步:不重判,记录仍在
        Assert.Equal(new[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1) }, rig.Apply(LookFixture.WeaponNoImage));
        // 换一把别的原因的:重判
        Assert.Equal(new[] { new AvatarSkip(Weapon, AvatarSkipReason.NoLayers, 0, 0) }, rig.Apply(LookFixture.WeaponNoLayers));
        // 换一把穿得上的:穿上,记录清掉
        Assert.Empty(rig.Apply(LookFixture.WeaponTwoLayer));
        AssertConsistent(rig.Session);
        // 又换成穿不上的、再脱掉:服务端没有武器,记录清掉
        Assert.Equal(new[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 2, 1) }, rig.Apply(LookFixture.WeaponHalfImage));
        Assert.Empty(rig.Apply(null));
        AssertConsistent(rig.Session);
        // 同一把穿不上的武器,脱掉之后再穿上:不能因为"之前判过"而不记
        Assert.Equal(new[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 2, 1) }, rig.Apply(LookFixture.WeaponHalfImage));
    }

    [Fact]
    public void AChangeOfAFashionLeavesTheWeaponRecordAloneAndTheOtherWayAround()
    {
        using var rig = new Rig();

        Assert.Equal(
            new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1), new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1) },
            rig.Apply(LookFixture.WeaponNoImage, WardrobeFixture.CoatNoImage));
        // 只换时装:武器记录不动
        Assert.Equal(
            new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 1), new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1) },
            rig.Apply(LookFixture.WeaponNoImage, WardrobeFixture.CoatHalfImage));
        // 只换武器:时装记录不动
        Assert.Equal(
            new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 1), new AvatarSkip(Weapon, AvatarSkipReason.NoLayers, 0, 0) },
            rig.Apply(LookFixture.WeaponNoLayers, WardrobeFixture.CoatHalfImage));
        AssertConsistent(rig.Session);
    }

    // ------------------------------------------------------------------ 副本规则与衣柜拒绝

    [Fact]
    public void ARuleThatSaysNoIsRecordedAsRuleRejectedForTheAvatarAndTheWeaponWithTheirLayerCounts()
    {
        string hat = P(WardrobeFixture.Hat);
        string weapon = P(LookFixture.WeaponTwoLayer);
        var rule = new Rule(path => path != hat && path != weapon);
        using var rig = new Rig(rule: rule);

        IReadOnlyList<AvatarSkip> why = rig.Apply(LookFixture.WeaponTwoLayer, WardrobeFixture.Hat, WardrobeFixture.CoatOne);

        // 帽子(一个图层)与武器(两个图层)被规则拒绝:记下原因与图层数;上衣照穿
        Assert.Equal(
            new[] { new AvatarSkip(0, AvatarSkipReason.RuleRejected, 1), new AvatarSkip(Weapon, AvatarSkipReason.RuleRejected, 2) },
            why);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.Skipped, 2, 1), rig.Session.LookReport);
        AssertConsistent(rig.Session);

        // 版本没变再同步:规则不再被问,记录仍在
        int asked = rule.Calls.Count;
        rig.Session.Sync(rig.Hero);
        Assert.Equal(asked, rule.Calls.Count);
        Assert.Equal(why, rig.Session.LookWhy);
    }

    [Fact]
    public void TheRuleOnlySeesItemsThatPassedTheTownGatesSoTheTownReasonWinsAndTheRuleIsNotAsked()
    {
        var rule = new Rule(_ => false);                                                 // 规则什么都不让穿
        using var rig = new Rig(rule: rule);

        IReadOnlyList<AvatarSkip> why = rig.Apply(LookFixture.WeaponNoImage, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat);

        // 缺图的上衣、缺图的武器在城镇那一关就没过:记的是城镇的原因,规则没被问到;帽子过了城镇那一关,被规则拒绝
        Assert.Equal(
            new[]
            {
                new AvatarSkip(0, AvatarSkipReason.RuleRejected, 1),
                new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1),
                new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1),
            },
            why);
        Assert.Equal(new[] { "avatar:0:" + P(WardrobeFixture.Hat) }, rule.Calls);
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void ARuleRejectionIsClearedWhenALaterItemOfThatPartIsAllowedAndWorn()
    {
        string hat = P(WardrobeFixture.Hat);
        using var rig = new Rig(rule: new Rule(path => path != hat));

        Assert.Equal(new[] { new AvatarSkip(0, AvatarSkipReason.RuleRejected, 1) }, rig.Apply(null, WardrobeFixture.Hat));
        // 换成规则放行、画得出来的另一件帽子:穿上,记录清掉
        Assert.Empty(rig.Apply(null, WardrobeFixture.CapDefault));
        Assert.Contains(WardrobeFixture.CapDefaultArt.Path, rig.Paths());
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void AnUnchangedPartIsNotJudgedAgainWhenAnotherPartChangesSoTheRuleIsNotAskedAboutItAgain()
    {
        string hat = P(WardrobeFixture.Hat);
        string coat = P(WardrobeFixture.CoatOne);
        var rule = new Rule(path => path != hat);                                        // 帽子被规则拒绝,上衣放行
        using var rig = new Rig(rule: rule);

        Assert.Equal(new[] { new AvatarSkip(0, AvatarSkipReason.RuleRejected, 1) }, rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.CoatOne));
        Assert.Equal(new[] { "avatar:0:" + hat, "avatar:3:" + coat }, rule.Calls);

        // 清单变了(多一件脸),帽子(被拒)与上衣(穿着)的物品没变:规则只被问到新来的脸;帽子的记录原样保留,上衣还穿着
        IReadOnlyList<AvatarSkip> why = rig.Apply(null, WardrobeFixture.Hat, WardrobeFixture.CoatOne, WardrobeFixture.Face);

        Assert.Equal(new[] { new AvatarSkip(0, AvatarSkipReason.RuleRejected, 1) }, why);
        Assert.Equal(new[] { "avatar:0:" + hat, "avatar:3:" + coat, "avatar:2:" + P(WardrobeFixture.Face) }, rule.Calls);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 3, 2), rig.Session.LookReport);
        AssertConsistent(rig.Session);
    }

    [Fact]
    public void WearRefusedIsRecordedWhenEveryGatePassedButTheWardrobeStillRefuses()
    {
        // 衣柜拒绝只出现在"读取时穿得出、真穿的时候穿不出"之间的空档里,正常路径上这个空档里没有人动衣柜(DnfAssets 还缓存了读到的脚本与图),
        // 生产里不会出现。这里用假规则造出这个空档:规则被问到时把衣柜换成枪手的底座(枪手没有皮肤图),随后的 Wear 就拒绝了,钉住"会话照实记下"
        var rule = new Rule();
        using var rig = new Rig(rule: rule);
        AvatarOutfit gunnerBase = JobOutfits.CreateBase(rig.World.Assets, 2);
        rule.OnAvatar = (item, part) => rig.Session.Wardrobe.Rebase(gunnerBase);

        IReadOnlyList<AvatarSkip> why = rig.Apply(null, WardrobeFixture.SkinWorn);

        Assert.Equal(new[] { new AvatarSkip(8, AvatarSkipReason.WearRefused, 0) }, why);
        Assert.Equal(new[] { "avatar:8:" + P(WardrobeFixture.SkinWorn) }, rule.Calls);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);
        AssertConsistent(rig.Session);
    }

    // ------------------------------------------------------------------ 只读与别的会话

    [Fact]
    public void ReadingTheListGivesAFreshTableEveryTimeAndNeverChangesWhatIsWornOrReported()
    {
        using var rig = new Rig();
        rig.Apply(LookFixture.WeaponNoImage, WardrobeFixture.CoatNoImage, WardrobeFixture.Hat);
        string[] before = rig.Paths();
        OnlineLookReport? report = rig.Session.LookReport;

        IReadOnlyList<AvatarSkip> first = rig.Session.LookWhy;
        IReadOnlyList<AvatarSkip> second = rig.Session.LookWhy;

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(2, first.Count);
        Assert.Equal(before, rig.Paths());
        Assert.Equal(report, rig.Session.LookReport);
        Assert.False(rig.Session.Sync(rig.Hero));                                        // 画面本来就是一致的,读记录不会让它再动
    }

    [Fact]
    public void TheNonJobSessionRecordsAvatarReasonsToo_ButNeverAWeaponRecord()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero(0);
        var session = new AvatarSession(world.Assets, progress, () => world.Base, WardrobeFixture.WeaponStart.Path);
        TownHero hero = Rig.NewHero(world.Base);
        Assert.False(session.IsJobLook);
        Assert.Empty(session.LookWhy);

        progress.ApplyOnlineItems(LookWorld.Sync(
            new[] { world.Slot(LookFixture.WeaponNoImage) },
            new[] { world.Slot(WardrobeFixture.CoatNoImage), world.Slot(WardrobeFixture.Hat) }));
        session.Sync(hero);

        // 鬼剑士老路:时装走同一套对账,记录原因;武器按老办法"读得出脚本就换上、读不出就保持原样"(AlignWeapon),不记原因,所以表里没有武器项
        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) }, session.LookWhy);
        Assert.Equal(1, session.LookReport.Value.AvatarsSkipped);
    }

    [Fact]
    public void AnOfflineSessionNeverRecordsAnything()
    {
        using var world = new LookWorld();
        HeroProgress offline = ExpTests.Progress(level: 5);
        AvatarSession session = AvatarSession.ForJob(world.Assets, offline, JobLook.For(2), () => world.BareBase);

        session.Sync(Rig.NewHero(world.Base));

        Assert.Null(session.LookReport);
        Assert.Empty(session.LookWhy);
    }
}
