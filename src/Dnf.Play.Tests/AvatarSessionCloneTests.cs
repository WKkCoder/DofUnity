using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// "克隆时装"(S-7:<see cref="AvatarSession.LookClone"/>)的外观对账。真服进城时 10 件时装里有 9 件是"克隆容器"(脚本带 [clear avatar]、没有任何 [animation job] 块,
/// 读不出变体、画不出来),服务端每个时装槽另带一个"清除装扮号"。假设 H(待真服验证):这个号是被克隆那件时装的物品编号。
/// 规矩:容器自己画得出来就画容器(号码不参与);只有容器自己<b>读不出来</b>、且号码解析成了同部位的装备(<see cref="AvatarCloneState.Resolved"/>)时,
/// 才对被指向的那件做同样三关(读取 → 副本规则 → 衣柜穿上),过了就改画它;其余一律照旧跳过、记容器自己的原因。
/// 素材是合成夹具(<see cref="CloneWorld"/>:装扮夹具 + 几件克隆容器 + 读不出的两件),编号、颜色、路径全是编的,期望值手算。
/// </summary>
public class AvatarSessionCloneTests
{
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

    private static AvatarCloneLook Look(int part, AvatarCloneState state, bool used = false, AvatarSkipReason donorReason = AvatarSkipReason.None) =>
        new AvatarCloneLook(part, state, used, donorReason);

    // 容器自己的原因:没有任何 [animation job] 块,读成"没有变体"(没有图层、没有任何职业有变体)
    private static AvatarSkip NoVariation(int part) => new AvatarSkip(part, AvatarSkipReason.NoVariation);

    private static WardrobeFixture.Equ Find(string name)
    {
        System.Reflection.FieldInfo field = typeof(CloneWorld).GetField(name) ?? typeof(WardrobeFixture).GetField(name);
        return (WardrobeFixture.Equ)field.GetValue(null);
    }

    private sealed class Rig : IDisposable
    {
        public Rig(int job = 2, IAvatarLookRule rule = null)
        {
            World = new CloneWorld();
            Progress = World.NewOnlineHero(job);
            Session = rule == null
                ? AvatarSession.ForJob(World.Assets, Progress, JobLook.For(job), () => World.BareBase)
                : AvatarSession.ForJob(World.Assets, Progress, JobLook.For(job), () => World.BareBase, rule);
            Hero = NewHero(World.Base);                                                  // 主角一开始穿的是带起手武器的那套(城镇原来的外观)
        }

        public CloneWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        public static TownHero NewHero(AvatarOutfit outfit)
        {
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            return new TownHero(outfit, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        /// <summary>服务端同步:时装槽(0 到 9)这几条,然后会话对账。</summary>
        public void Apply(params OnlineItemSlotEntry[] avatars)
        {
            Progress.ApplyOnlineItems(LookWorld.Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));
            Session.Sync(Hero);
        }

        public string[] Paths() => Hero.Outfit.Layers.Select(l => l.ImagePath).ToArray();

        public void Dispose()
        {
            World.Dispose();
        }
    }

    /// <summary>对照:什么时装也没穿时主角身上的图层。</summary>
    private static string[] BarePaths()
    {
        using var rig = new Rig();
        rig.Apply();
        return rig.Paths();
    }

    /// <summary>对照:直接把这件装备穿在它自己的部位上时主角身上的图层。</summary>
    private static string[] WornDirectly(WardrobeFixture.Equ equ)
    {
        using var rig = new Rig();
        rig.Apply(rig.World.Slot(equ));
        return rig.Paths();
    }

    // ------------------------------------------------------------------ 改画被指向的那件

    [Fact]
    public void AContainerThatCannotBeReadIsDrawnAsTheItemItPointsTo()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));

        Assert.Empty(rig.Session.LookWhy);                                               // 画上了:这个部位没有"为什么没画"
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), rig.Session.LookReport);   // 下发 1 件,画上 1 件(画的是被指向的那件)
        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());               // 与直接穿被指向的那件逐层相同
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.CoatOneBackArt.Path, rig.Paths());
    }

    [Fact]
    public void DonorsDrawnDonorsSkippedAndDrawableFashionsInOneSyncAreEachRecordedOnTheirOwn()
    {
        using var rig = new Rig();

        rig.Apply(
            rig.World.Slot(CloneWorld.ContainerHat, rig.World.Points(WardrobeFixture.HatOtherJob)),       // 部位 0:被指向的读不出
            rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)),          // 部位 3:改画
            rig.World.Slot(WardrobeFixture.Pants),                                                         // 部位 4:自己画得出来,没有号码
            rig.World.Slot(CloneWorld.ContainerShoes, CloneWorld.UnknownCode));                           // 部位 5:号码查不到

        Assert.Equal(new[] { NoVariation(0), NoVariation(5) }, rig.Session.LookWhy);                     // 只有没画上的部位有原因,都是容器自己的
        Assert.Equal(
            new[]
            {
                Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.NoVariation),
                Look(3, AvatarCloneState.Resolved, used: true),
                Look(5, AvatarCloneState.Absent),
            },
            rig.Session.LookClone);                                                       // 自己画得出来的裤子(部位 4)不在表里;按部位升序
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 4, 2), rig.Session.LookReport);      // 下发 4 件,画上 2 件(被指向的上衣与自己的裤子)
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
        Assert.Contains(WardrobeFixture.PantsArt.Path, rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.HatArt.Path, rig.Paths());
    }

    [Fact]
    public void TheNonJobSessionDrawsTheItemItPointsToToo()
    {
        using var world = new CloneWorld();
        HeroProgress progress = world.NewOnlineHero(0);
        var session = new AvatarSession(world.Assets, progress, () => world.Base, WardrobeFixture.WeaponStart.Path);
        TownHero hero = Rig.NewHero(world.Base);
        Assert.False(session.IsJobLook);

        progress.ApplyOnlineItems(LookWorld.Sync(
            Array.Empty<OnlineItemSlotEntry>(),
            new[] { world.Slot(CloneWorld.ContainerCoat, world.Points(WardrobeFixture.CoatOne)) }));
        session.Sync(hero);

        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, session.LookClone);
        Assert.Empty(session.LookWhy);
        Assert.Equal(1, session.LookReport.Value.AvatarsShown);
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, hero.Outfit.Layers.Select(l => l.ImagePath));
    }

    // ------------------------------------------------------------------ 容器优先:自己画得出来就不看号码

    [Fact]
    public void ADrawableContainerIsDrawnAndTheNumberIsIgnoredEvenWhenItPointsAtAnotherDrawableItem()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne, rig.World.Points(WardrobeFixture.CoatTwo)));

        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatTwoArt.Path, rig.Paths());
        Assert.Empty(rig.Session.LookClone);                                             // 容器画得出来:这个部位不在克隆表里
        Assert.Empty(rig.Session.LookWhy);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 1), rig.Session.LookReport);
    }

    [Fact]
    public void ARuleRejectedContainerIsNotReplacedByTheItemItPointsToBecauseItWasReadable()
    {
        string coatOne = P(WardrobeFixture.CoatOne);
        var rule = new Rule(path => path != coatOne);                                    // 容器(上衣一)能读出来,但副本规则不让穿
        using var rig = new Rig(rule: rule);

        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne, rig.World.Points(WardrobeFixture.CoatTwo)));

        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.RuleRejected, 2) }, rig.Session.LookWhy);
        Assert.Empty(rig.Session.LookClone);                                             // 读得出来的容器不是"克隆容器"的症状:不去改画别的
        Assert.Equal(new[] { "avatar:3:" + coatOne }, rule.Calls);
        Assert.DoesNotContain(WardrobeFixture.CoatTwoArt.Path, rig.Paths());
    }

    [Fact]
    public void AReadableContainerTheWardrobeRefusesIsNotReplacedByTheItemItPointsToAndIsNotListed()
    {
        // 衣柜拒绝只出现在"读取时穿得出、真穿的时候穿不出"之间的空档里,生产里没有人会在这个空档里动衣柜(见 AvatarSessionLookWhyTests 里同类的 S-4 场景)。
        // 这里用假规则造出空档:规则被问到容器时把容器自己的图层清空(AvatarItem.Layers 背后是个 List),随后的 Wear 就拒绝了;
        // 被指向的那件是另一个对象,图层不受影响——所以只有"衣柜拒绝的容器也去试被指向的那件"这个错,才会让被指向的那件画上
        string container = P(WardrobeFixture.CoatOne);
        var rule = new Rule();
        rule.OnAvatar = (item, part) =>
        {
            if (string.Equals(item.EquPath, WardrobeFixture.CoatOne.FullPath, StringComparison.OrdinalIgnoreCase))
            {
                ((IList<AvatarLayer>)item.Layers).Clear();
            }
        };
        using var rig = new Rig(rule: rule);

        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne, rig.World.Points(WardrobeFixture.CoatTwo)));

        Assert.Equal(new[] { new AvatarSkip(3, AvatarSkipReason.WearRefused, 0) }, rig.Session.LookWhy);       // 层数是图层清空之后记的:0
        Assert.Empty(rig.Session.LookClone);                                             // 读得出来的容器不是"克隆容器"的症状:不在表里
        Assert.Equal(new[] { "avatar:3:" + container }, rule.Calls);                     // 规则只被问到容器,没有再去试被指向的那件
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);
        Assert.Equal(BarePaths(), rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatTwoArt.Path, rig.Paths());
    }

    // ------------------------------------------------------------------ 号码不是"同部位的装备":照旧跳过

    [Fact]
    public void ANumberThatIsNotAUsableFashionLeavesTheContainerSkippedWithItsOwnReasonAndShowsTheState()
    {
        using var rig = new Rig();

        rig.Apply(
            rig.World.Slot(CloneWorld.ContainerHat, 0),                                                       // 部位 0:号码是 0
            rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.Shoes)),                // 部位 3:指向的是鞋(部位 5)
            rig.World.Slot(CloneWorld.ContainerPants, uint.MaxValue),                                         // 部位 4:全 1
            rig.World.Slot(CloneWorld.ContainerBelt, CloneWorld.UnknownCode),                                 // 部位 7:目录里没有
            rig.World.Slot(CloneWorld.ContainerSkin, LookWorld.PotionCode));                                  // 部位 8:查得到,但是一瓶药水

        Assert.Equal(new[] { NoVariation(0), NoVariation(3), NoVariation(4), NoVariation(7), NoVariation(8) }, rig.Session.LookWhy);
        Assert.Equal(
            new[]
            {
                Look(0, AvatarCloneState.NotCloned),
                Look(3, AvatarCloneState.WrongPart),
                Look(4, AvatarCloneState.NotCloned),
                Look(7, AvatarCloneState.Absent),
                Look(8, AvatarCloneState.NotEquipment),
            },
            rig.Session.LookClone);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 5, 0), rig.Session.LookReport);
        Assert.Equal(BarePaths(), rig.Paths());                                          // 一件也没改画
    }

    // ------------------------------------------------------------------ 被指向的那件也要过三关

    [Theory]
    [InlineData(nameof(CloneWorld.ContainerCoat), nameof(WardrobeFixture.CoatNoImage), AvatarSkipReason.MissingImage, 3)]
    [InlineData(nameof(CloneWorld.ContainerHat), nameof(WardrobeFixture.HatOtherJob), AvatarSkipReason.NoVariation, 0)]
    [InlineData(nameof(CloneWorld.ContainerBelt), nameof(WardrobeFixture.BeltNoLayer), AvatarSkipReason.NoLayers, 7)]
    [InlineData(nameof(CloneWorld.ContainerSkin), nameof(WardrobeFixture.SkinNoImage), AvatarSkipReason.MissingSkinImage, 8)]
    [InlineData(nameof(CloneWorld.ContainerHat), nameof(CloneWorld.DonorGarbage), AvatarSkipReason.ReadFailed, 0)]
    [InlineData(nameof(CloneWorld.ContainerHat), nameof(CloneWorld.DonorTruncated), AvatarSkipReason.ReadFailed, 0)]
    public void ADonorThatCannotBeDrawnEitherIsNotUsedAndTheReasonIsRecordedBesideTheContainersOwn(string container, string donor, AvatarSkipReason reason, int part)
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(Find(container), rig.World.Points(Find(donor))));

        Assert.Equal(new[] { NoVariation(part) }, rig.Session.LookWhy);                  // 容器自己的原因不变
        Assert.Equal(new[] { Look(part, AvatarCloneState.Resolved, used: false, donorReason: reason) }, rig.Session.LookClone);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);
        Assert.Equal(BarePaths(), rig.Paths());
    }

    [Fact]
    public void TheRuleIsAskedOnlyAboutTheDonorAndWhenItSaysNoTheReasonIsRuleRejected()
    {
        string donor = P(WardrobeFixture.CoatOne);
        var rule = new Rule(path => path != donor);
        using var rig = new Rig(rule: rule);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));

        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(3) }, rig.Session.LookWhy);
        Assert.Equal(new[] { "avatar:3:" + donor }, rule.Calls);                         // 容器在城镇那一关就没过,规则只被问到被指向的那件
        Assert.Equal(BarePaths(), rig.Paths());
    }

    [Fact]
    public void TheRuleSayingYesLetsTheDonorBeDrawnAndItIsAskedExactlyOnce()
    {
        string donor = P(WardrobeFixture.CoatOne);
        var rule = new Rule();
        using var rig = new Rig(rule: rule);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));

        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Empty(rig.Session.LookWhy);
        Assert.Equal(new[] { "avatar:3:" + donor }, rule.Calls);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());
    }

    [Fact]
    public void WearRefusedIsRecordedForTheDonorWhenEveryGatePassedButTheWardrobeStillRefuses()
    {
        // 与 S-4 同一个造法:规则被问到时把衣柜换成枪手的底座(枪手没有皮肤图),随后的 Wear 就拒绝了
        var rule = new Rule();
        using var rig = new Rig(rule: rule);
        AvatarOutfit gunnerBase = rig.World.GunnerBase();
        rule.OnAvatar = (item, part) => rig.Session.Wardrobe.Rebase(gunnerBase);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerSkin, rig.World.Points(WardrobeFixture.SkinWorn)));

        Assert.Equal(new[] { Look(8, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.WearRefused) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(8) }, rig.Session.LookWhy);
        Assert.Equal(new[] { "avatar:8:" + P(WardrobeFixture.SkinWorn) }, rule.Calls);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);
    }

    [Fact]
    public void AnExceptionWhileJudgingTheDonorIsSwallowedAndNeverAffectsTheOtherPartsOrTheContainersOwnRecord()
    {
        string donor = P(WardrobeFixture.CoatOne);
        var rule = new Rule(path => path == donor ? throw new InvalidOperationException("规则出错") : true);
        using var rig = new Rig(rule: rule);

        rig.Apply(
            rig.World.Slot(WardrobeFixture.Hat),                                                              // 部位 0:自己画得出来
            rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));            // 部位 3:判被指向的那件时规则抛异常

        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.ReadFailed) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(3) }, rig.Session.LookWhy);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 2, 1), rig.Session.LookReport);
        Assert.Contains(WardrobeFixture.HatArt.Path, rig.Paths());                       // 帽子照穿
        Assert.DoesNotContain(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
    }

    // ------------------------------------------------------------------ 什么时候重判、什么时候清

    [Fact]
    public void ChangingOnlyTheNumberOfAPartReJudgesItBothWays()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, 0));
        Assert.Equal(new[] { Look(3, AvatarCloneState.NotCloned) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(3) }, rig.Session.LookWhy);

        // 物品没变、号码变成指向穿得出来的上衣:重判,改画被指向的那件,"为什么没画"清掉
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Empty(rig.Session.LookWhy);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());

        // 号码改成查不到的:重判,被指向的那件脱掉,记容器自己的原因
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(3) }, rig.Session.LookWhy);
        Assert.Equal(BarePaths(), rig.Paths());
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 1, 0), rig.Session.LookReport);

        // 号码改成另一件穿得出来的上衣:换画它,原来那件的图层不在了
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatTwo)));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatTwo), rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
    }

    [Fact]
    public void ChangingOnlyTheItemOfAPartReJudgesItAndADrawableContainerLeavesNoCloneRecord()
    {
        using var rig = new Rig();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Absent) }, rig.Session.LookClone);

        // 号码没变(同样是 UnknownCode),物品换成画得出来的上衣:重判,画容器自己,克隆记录清掉
        rig.Apply(rig.World.Slot(WardrobeFixture.CoatOne, CloneWorld.UnknownCode));
        Assert.Empty(rig.Session.LookClone);
        Assert.Empty(rig.Session.LookWhy);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());

        // 先改画被指向的那件,再换成画得出来的容器(号码仍指向那件上衣一):容器优先,被指向的那件脱掉、换画容器自己
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        rig.Apply(rig.World.Slot(WardrobeFixture.CoatTwo, rig.World.Points(WardrobeFixture.CoatOne)));
        Assert.Empty(rig.Session.LookClone);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatTwo), rig.Paths());
        Assert.DoesNotContain(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());
    }

    [Fact]
    public void AnUnchangedPartIsNotJudgedAgainWhenAnotherPartChangesAndItsDonorAndRecordsStay()
    {
        string donor = P(WardrobeFixture.CoatOne);
        string blocked = P(WardrobeFixture.Hat);
        var rule = new Rule(path => path != blocked);                                    // 上衣的被指向的那件放行,帽子被拒
        using var rig = new Rig(rule: rule);
        OnlineItemSlotEntry coat = rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne));
        OnlineItemSlotEntry hat = rig.World.Slot(CloneWorld.ContainerHat, rig.World.Points(WardrobeFixture.Hat));

        rig.Apply(coat, hat);
        Assert.Equal(new[] { "avatar:0:" + blocked, "avatar:3:" + donor }, rule.Calls);

        // 清单变了(多一条脸),上衣与帽子的(物品, 号码)没变:不重判,规则只被问到新来的脸;各自的记录原样保留
        rig.Apply(coat, hat, rig.World.Slot(WardrobeFixture.Face));

        Assert.Equal(new[] { "avatar:0:" + blocked, "avatar:3:" + donor, "avatar:2:" + P(WardrobeFixture.Face) }, rule.Calls);
        Assert.Equal(
            new[]
            {
                Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected),
                Look(3, AvatarCloneState.Resolved, used: true),
            },
            rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(0) }, rig.Session.LookWhy);
        Assert.Contains(WardrobeFixture.CoatOneFrontArt.Path, rig.Paths());              // 被指向的上衣还穿着
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 3, 2), rig.Session.LookReport);
    }

    [Fact]
    public void APartThatLeavesTheListTakesItsDonorOffAndClearsEverythingAndIsJudgedAgainWhenItComesBack()
    {
        using var rig = new Rig();
        OnlineItemSlotEntry coat = rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne));
        OnlineItemSlotEntry hat = rig.World.Slot(CloneWorld.ContainerHat, 0);

        rig.Apply(coat, hat);
        Assert.Equal(new[] { Look(0, AvatarCloneState.NotCloned), Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);

        // 上衣不在清单里了:被指向的那件脱掉,上衣没有任何记录;帽子的记录不动
        rig.Apply(hat);
        Assert.Equal(new[] { Look(0, AvatarCloneState.NotCloned) }, rig.Session.LookClone);
        Assert.Equal(new[] { NoVariation(0) }, rig.Session.LookWhy);
        Assert.Equal(BarePaths(), rig.Paths());

        // 清单空了:全清
        rig.Apply();
        Assert.Empty(rig.Session.LookClone);
        Assert.Empty(rig.Session.LookWhy);
        Assert.Equal(new OnlineLookReport(2, OnlineWeaponLook.None, 0, 0), rig.Session.LookReport);

        // 又回来:重新判、重新记
        rig.Apply(coat);
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        Assert.Equal(WornDirectly(WardrobeFixture.CoatOne), rig.Paths());
    }

    // ------------------------------------------------------------------ 属性、只读、边界

    [Fact]
    public void TheItemDrawnInPlaceOfTheContainerIsAFashionSoItsStatsAreNotCounted()
    {
        using var rig = new Rig();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)));
        string donorPath = rig.World.Info(WardrobeFixture.CoatOne).Path;

        EquipmentStats Read(string path) => HeroLook.SameEquipPath(path, donorPath) ? new EquipmentStats(500, 300) : default;

        EquipmentStats raw = HeroPanel.WornEquipment(Read, rig.Hero, rig.Progress);
        EquipmentStats stats = rig.Session.WornStats(Read, rig.Hero);

        Assert.Equal((500, 300), (raw.PhysicalAttack, raw.MagicalAttack));               // 对照:不滤的话被指向的那件的数值会混进来
        Assert.Equal((0, 0), (stats.PhysicalAttack, stats.MagicalAttack));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnceTheDonorIsNoLongerDrawnItsPathCountsAsAnOrdinaryOutfitItemAgain(bool partLeavesTheList)
    {
        // 被指向的那件恰好就是基础外观里的默认上衣:画着它时它是时装(属性不算);不再画它之后,默认上衣作为基础外观件回到外观里,属性照旧算。
        // 钉住"改画了哪一件"的记录在两种情况下都被清掉:号码变了(重判)、部位退出了清单——没清的话,默认上衣的属性会一直被当成时装滤掉
        using var rig = new Rig();
        string defaultCoat = rig.World.Info(WardrobeFixture.CoatDefault).Path;

        EquipmentStats Read(string path) => HeroLook.SameEquipPath(path, defaultCoat) ? new EquipmentStats(500, 300) : default;

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatDefault)));
        Assert.Equal(new[] { Look(3, AvatarCloneState.Resolved, used: true) }, rig.Session.LookClone);
        EquipmentStats drawn = rig.Session.WornStats(Read, rig.Hero);
        Assert.Equal((0, 0), (drawn.PhysicalAttack, drawn.MagicalAttack));               // 画着它:是时装

        if (partLeavesTheList)
        {
            rig.Apply();                                                                 // 部位退出清单
            Assert.Empty(rig.Session.LookClone);
        }
        else
        {
            rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, 0));                      // 号码清零:容器画不出来,被指向的那件脱下
            Assert.Equal(new[] { Look(3, AvatarCloneState.NotCloned) }, rig.Session.LookClone);
        }

        EquipmentStats after = rig.Session.WornStats(Read, rig.Hero);
        Assert.Equal((500, 300), (after.PhysicalAttack, after.MagicalAttack));           // 默认上衣回来了:普通外观件,属性照旧算
    }

    [Fact]
    public void ReadingTheCloneTableGivesAFreshTableEveryTimeAndNeverChangesWhatIsWorn()
    {
        using var rig = new Rig();
        rig.Apply(
            rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)),
            rig.World.Slot(CloneWorld.ContainerHat, 0));
        string[] before = rig.Paths();
        OnlineLookReport? report = rig.Session.LookReport;

        IReadOnlyList<AvatarCloneLook> first = rig.Session.LookClone;
        IReadOnlyList<AvatarCloneLook> second = rig.Session.LookClone;

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(2, first.Count);
        Assert.Equal(before, rig.Paths());
        Assert.Equal(report, rig.Session.LookReport);
        Assert.False(rig.Session.Sync(rig.Hero));                                        // 画面本来就是一致的,读表不会让它再动
    }

    [Fact]
    public void NothingIsRecordedBeforeTheFirstSyncAndAnOfflineSessionNeverRecordsAnything()
    {
        using var rig = new Rig();
        Assert.Empty(rig.Session.LookClone);                                             // 还没同步过

        using var world = new CloneWorld();
        HeroProgress offline = ExpTests.Progress(level: 5);
        AvatarSession session = AvatarSession.ForJob(world.Assets, offline, JobLook.For(2), () => world.BareBase);
        session.Sync(Rig.NewHero(world.Base));

        Assert.Empty(session.LookClone);
        Assert.Null(session.LookReport);
    }

    [Fact]
    public void AnEmptyListAndAListOfDrawableFashionsHaveNoCloneRecords()
    {
        using var rig = new Rig();

        rig.Apply();
        Assert.Empty(rig.Session.LookClone);

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat), rig.World.Slot(WardrobeFixture.CoatOne));
        Assert.Empty(rig.Session.LookClone);
        Assert.Empty(rig.Session.LookWhy);
    }

    [Fact]
    public void ADonorReasonIsOnlyMeaningfulForAResolvedPartThatWasNotUsed()
    {
        Assert.Equal(AvatarSkipReason.MissingImage, Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage).DonorReason);
        Assert.Equal(AvatarSkipReason.None, Look(3, AvatarCloneState.Resolved, used: true, donorReason: AvatarSkipReason.MissingImage).DonorReason);
        foreach (AvatarCloneState state in new[] { AvatarCloneState.NotCloned, AvatarCloneState.Absent, AvatarCloneState.NotEquipment, AvatarCloneState.WrongPart })
        {
            Assert.Equal(AvatarSkipReason.None, Look(3, state, used: false, donorReason: AvatarSkipReason.MissingImage).DonorReason);
        }
    }
}
