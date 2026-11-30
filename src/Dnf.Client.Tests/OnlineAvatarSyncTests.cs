using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using SynthItemWire = Dnf.Client.Tests.OnlineItemSyncAdapterTests.SynthItemWire;

namespace Dnf.Client.Tests;

/// <summary>
/// 服务端下发的身上时装(槽 0 到 9,T-E:只管主角外观、不进装备栏)在客户端这一层的走向:
/// 进城快照里的自己的详细装备与身上装备更新(<see cref="OnlineItemSyncAdapter.ToPlayData"/> 的 <see cref="OnlineItemSyncData.WornAvatars"/>,按槽号排序、增量覆盖详细记录),
/// 城镇里的实时增删(<see cref="OnlineItemLiveSync"/>)与"只有时装变了也要通知宿主重新同步主角外观"(<see cref="OnlineTownController"/> 的装备变化回调)。
/// 武器与其他装备栏(槽 10 到 21)的走向由 <see cref="OnlineItemSyncAdapterTests"/> 与 <see cref="OnlineItemLiveSyncTests"/> 钉着,这里只管新增的时装。
/// </summary>
public sealed class OnlineAvatarSyncTests
{
    private const int WeaponCode = 900001;
    private const int CoatCode = 900003;
    private const int HatAvatarCode = 900004;
    private const int CreatureCode = 900005;
    private const int TitleCode = 900006;
    private const int AvatarBagCode = 900007;
    private const int GearCodeBase = 900100;
    private const int MaterialCode = 901002;

    /// <summary>真服形状那一条用的物品种类:两种时装类(身上的与时装背包里的)、宠物类带宠物时间,其余(武器、称号、装备)详细记录里没有额外的块。</summary>
    private sealed class RealShapeKinds : IItemKindResolver
    {
        public ResolvedItemKind Resolve(uint itemId)
        {
            if (itemId == HatAvatarCode || itemId == AvatarBagCode)
            {
                return ResolvedItemKind.Avatar;
            }
            return itemId == CreatureCode ? ResolvedItemKind.Pet : ResolvedItemKind.Other;
        }
    }

    private sealed class Kinds : IItemKindResolver
    {
        public ResolvedItemKind Resolve(uint itemId)
        {
            switch ((int)itemId)
            {
                case HatAvatarCode: return ResolvedItemKind.Avatar;
                case CreatureCode: return ResolvedItemKind.Pet;
                case WeaponCode:
                case CoatCode:
                case MaterialCode:
                    return ResolvedItemKind.Other;
                default: return ResolvedItemKind.Unknown;
            }
        }
    }

    /// <summary>一件时装的详细记录(带宝珠块与扩展块,时装类物品的线上形状)。</summary>
    private static SynthItemWire.ItemSpec Avatar(int slot, long itemId = HatAvatarCode) =>
        new() { Slot = slot, ItemId = itemId, Data = 10, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() };

    private static DecodedFrame Frame(int packetId, byte[] payload) => SynthItemWire.FrameOf(PacketClass.Noti, packetId, payload);

    private static OnlineHeroProfile Profile() => OnlineHeroProfile.FromEntry(
        new OnlineCharacterEntry(9401, System.Text.Encoding.UTF8.GetBytes("测试"), 0, 0, 0, 20, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), 0);

    private static void Dispatch(OnlineClientSession session, int packetId, byte[] payload)
    {
        OnlineReceivedFrame frame = NetObjects.Frame(PacketClass.Noti, packetId, payload);
        foreach (Delegate d in SessionProbe.Handlers(session, "FrameReceived"))
        {
            ((Action<OnlineReceivedFrame>)d)(frame);
        }
    }

    private static byte[] BodyEquipUpdate(params SynthItemWire.ItemSpec[] items) => SynthItemWire.UpdatePacket((int)ItemSpace.BodyEquip, items);

    private static SynthItemWire.ItemSpec Delete(int slot) => new() { Slot = slot, ItemId = SynthItemWire.DeleteMarker };

    // ------------------------------------------------------------------ 进城快照 → 同步数据

    [Fact]
    public void TheAvatarSlotsOfTheSnapshotBecomeWornAvatarsInSlotOrderAndTheBodyEquipUpdateOverridesTheDetailedRecord()
    {
        byte[] selfView = SynthItemWire.SelfViewPacket(1, 1, 2, new byte[4], 0, Array.Empty<byte>(),
            Avatar(9), Avatar(0), Avatar(3),
            new SynthItemWire.ItemSpec { Slot = 10, ItemId = WeaponCode, Data = 50, Ext1 = 5 },
            new SynthItemWire.ItemSpec { Slot = 22, ItemId = CreatureCode, PetTime = 999 });
        byte[] bodyUpdate = BodyEquipUpdate(new SynthItemWire.ItemSpec { Slot = 3, ItemId = CoatCode, Data = 44, Ext1 = 9 });
        ItemSyncSnapshot snapshot = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, selfView),
            Frame(ItemUpdateParser.PacketId, bodyUpdate),
        }, new Kinds());
        Assert.Equal(0, snapshot.FramesMalformed);

        OnlineItemSyncData data = OnlineItemSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasEquipData);
        Assert.Equal(new ushort[] { 0, 3, 9 }, data.WornAvatars.Select(e => e.Slot));
        Assert.Equal((uint)HatAvatarCode, data.WornAvatars[0].ItemCode);
        Assert.Equal((uint)CoatCode, data.WornAvatars[1].ItemCode);                      // 槽 3:身上装备更新盖过详细记录
        Assert.Equal((uint)HatAvatarCode, data.WornAvatars[2].ItemCode);
        Assert.Equal(new ushort[] { 10 }, data.WornEquips.Select(e => e.Slot));          // 时装与宠物都不进装备栏
    }

    [Fact]
    public void ARealShapedSelfViewOfTwentySixEntriesWithAnAvatarBagOnlyFeedsFashionFromSlotsZeroToNine()
    {
        // 真服上高等级神枪手进城时的形状(指挥官只读观察,编号与数值全是合成的):自己的详细视图 26 条——
        // 槽 0 到 9 十件时装、槽 10 一把武器、槽 11 称号、槽 12 到 21 十件装备、槽 22 到 25 四件宠物类;另有 34 件的时装背包
        var entries = new List<SynthItemWire.ItemSpec>();
        for (int slot = 0; slot <= 9; slot++)
        {
            entries.Add(Avatar(slot));
        }
        entries.Add(new SynthItemWire.ItemSpec { Slot = 10, ItemId = WeaponCode, Data = 50, Ext1 = 5 });
        entries.Add(new SynthItemWire.ItemSpec { Slot = 11, ItemId = TitleCode, Data = 1 });
        for (int slot = 12; slot <= 21; slot++)
        {
            entries.Add(new SynthItemWire.ItemSpec { Slot = slot, ItemId = GearCodeBase + slot, Data = 30, Ext1 = 1 });
        }
        for (int slot = 22; slot <= 25; slot++)
        {
            entries.Add(new SynthItemWire.ItemSpec { Slot = slot, ItemId = CreatureCode, PetTime = 100 + slot });
        }
        Assert.Equal(26, entries.Count);
        // 时装背包的槽号也从 0 起,与身上时装的槽号 0 到 9 在数值上重叠:背包里的件绝不能被当成身上穿的
        SynthItemWire.ItemSpec[] avatarBag = Enumerable.Range(0, 34).Select(i => Avatar(i, AvatarBagCode)).ToArray();

        ItemSyncSnapshot snapshot = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, SynthItemWire.SelfViewPacket(1, 1, 2, new byte[4], 0, Array.Empty<byte>(), entries.ToArray())),
            Frame(ItemListParser.PacketId, SynthItemWire.AvatarSpacePacket(avatarBag)),
        }, new RealShapeKinds());
        Assert.Equal(0, snapshot.FramesMalformed);

        OnlineItemSyncData data = OnlineItemSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasEquipData);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => (ushort)i), data.WornAvatars.Select(e => e.Slot));      // 时装:只有槽 0 到 9
        Assert.All(data.WornAvatars, e => Assert.Equal((uint)HatAvatarCode, e.ItemCode));                       // 十件都来自详细视图,没有一件来自时装背包
        Assert.Equal(Enumerable.Range(10, 12).Select(i => (ushort)i), data.WornEquips.Select(e => e.Slot));    // 装备栏:槽 10 到 21 十二条,宠物类的槽 22 到 25 不进
        Assert.Equal((uint)WeaponCode, data.WornEquips[0].ItemCode);                                            // 槽 10 是武器:外观只认它
        Assert.Equal((uint)TitleCode, data.WornEquips[1].ItemCode);                                             // 槽 11 称号在装备栏里,但不是外观(外观只读 WornAvatars 与槽 10)
        Assert.Equal(Enumerable.Range(12, 10).Select(i => (uint)(GearCodeBase + i)), data.WornEquips.Skip(2).Select(e => e.ItemCode));
        Assert.Equal(34, data.UnmodeledAvatarBagCount);                                                         // 时装背包只计数
    }

    [Fact]
    public void WithoutEquipmentDataThereIsNoFashionAndAnEmptyEquipmentViewHasNoneEither()
    {
        ItemSyncSnapshot bagOnly = ItemSyncParser.Parse(new[]
        {
            Frame(ItemListParser.PacketId, SynthItemWire.BagSpacePacket(40, 100, 0, 0)),
        }, new Kinds());
        ItemSyncSnapshot emptyView = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>())),
        }, new Kinds());

        OnlineItemSyncData noEquip = OnlineItemSyncAdapter.ToPlayData(bagOnly);
        OnlineItemSyncData emptyEquip = OnlineItemSyncAdapter.ToPlayData(emptyView);

        Assert.False(noEquip.HasEquipData);
        Assert.Empty(noEquip.WornAvatars);
        Assert.True(emptyEquip.HasEquipData);
        Assert.Empty(emptyEquip.WornAvatars);                                            // 有装备数据而一件时装也没穿:空表,会把外观上的时装全部脱掉
    }

    [Fact]
    public void TheAvatarSlotRangeIsZeroToNineAndDoesNotOverlapTheWornEquipmentRange()
    {
        Assert.Equal((ushort)0, OnlineItemSyncAdapter.AvatarSlotFirst);
        Assert.Equal((ushort)9, OnlineItemSyncAdapter.AvatarSlotLast);
        for (ushort slot = 0; slot <= 9; slot++)
        {
            Assert.True(OnlineItemSyncAdapter.IsAvatarEquipSlot(slot));
            Assert.False(OnlineItemSyncAdapter.IsWornEquipSlot(slot));
        }
        for (ushort slot = 10; slot <= 21; slot++)
        {
            Assert.False(OnlineItemSyncAdapter.IsAvatarEquipSlot(slot));
            Assert.True(OnlineItemSyncAdapter.IsWornEquipSlot(slot));
        }
        Assert.False(OnlineItemSyncAdapter.IsAvatarEquipSlot(22));
        Assert.False(OnlineItemSyncAdapter.IsAvatarEquipSlot(ushort.MaxValue));
    }

    // ------------------------------------------------------------------ 城镇里的实时同步

    [Fact]
    public void LiveUpdatesAddReplaceAndRemoveFashionWithoutTouchingTheEquipment()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, null, null, assets.Assets);
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Avatar(0), new SynthItemWire.ItemSpec { Slot = 10, ItemId = WeaponCode, Data = 90, Ext1 = 10 }));
        OnlineItemSyncReport added = live.DrainAndApply(progress, profile);

        Assert.NotNull(added);
        Assert.Equal(1, added.AvatarsApplied);
        Assert.Equal(new[] { HatAvatarCode }, progress.OnlineAvatarItems.Select(i => i.Code));
        Assert.Equal(1, progress.OnlineAvatarVersion);
        Assert.Equal(WeaponCode, progress.Worn.Get(EquipmentParts.Weapon)?.Code);
        Assert.Equal(1, progress.EquippedCount);                                         // 时装不算身上的装备

        int equipVersion = progress.EquipVersion;
        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Delete(0)));
        OnlineItemSyncReport removed = live.DrainAndApply(progress, profile);

        Assert.Equal(0, removed.AvatarsApplied);
        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(2, progress.OnlineAvatarVersion);
        Assert.Equal(equipVersion, progress.EquipVersion);                               // 只有时装变:装备栏的版本不动
        Assert.Equal(WeaponCode, progress.Worn.Get(EquipmentParts.Weapon)?.Code);
    }

    [Fact]
    public void LiveFashionAtASlotOutsideZeroToNineIsLeftToTheOtherRules()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, null, null, assets.Assets);
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        // 槽 22 是宠物,槽 40 不是身上装备的槽:都不进时装,也不进装备栏
        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(
            new SynthItemWire.ItemSpec { Slot = 22, ItemId = CreatureCode, PetTime = 1 },
            new SynthItemWire.ItemSpec { Slot = 40, ItemId = HatAvatarCode, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() }));
        OnlineItemSyncReport report = live.DrainAndApply(progress, profile);

        Assert.NotNull(report);
        Assert.Equal(0, report.AvatarsApplied);
        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(0, progress.OnlineAvatarVersion);
    }

    [Fact]
    public void TheEntrySnapshotSeedsTheFashionAndLaterUpdatesBuildOnIt()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(), Avatar(0))),
        }, new Kinds());
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Assert.Equal(new ushort[] { 0 }, live.ProjectData().WornAvatars.Select(e => e.Slot));
        OnlineItemSyncReport seeded = live.ApplyCurrent(progress, profile);
        Assert.Equal(1, seeded.AvatarsApplied);
        Assert.Equal(new[] { HatAvatarCode }, progress.OnlineAvatarItems.Select(i => i.Code));

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Delete(0)));         // 脱掉进城时穿着的那件
        live.DrainAndApply(progress, profile);

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Empty(live.ProjectData().WornAvatars);
    }

    [Fact]
    public void TheEntrySnapshotAlsoSeedsFashionThatOnlyTheBodyEquipUpdateCarries()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(), Avatar(0))),
            Frame(ItemUpdateParser.PacketId, BodyEquipUpdate(Avatar(3))),                // 槽 3 的时装只出现在身上装备更新里
        }, new Kinds());
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());

        OnlineItemSyncData data = live.ProjectData();

        Assert.True(data.HasEquipData);
        Assert.Equal(new ushort[] { 0, 3 }, data.WornAvatars.Select(e => e.Slot));
    }

    // ------------------------------------------------------------------ 控制器:只有时装变也要通知宿主

    [Fact]
    public async Task AFashionOnlyChangeFiresTheEquipmentChangedCallbackAndAnUnrelatedUpdateDoesNot()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = ItemSyncParser.Parse(new[]
        {
            Frame(ItemListParser.PacketId, SynthItemWire.BagSpacePacket(40, 1000, 0, 0)),
        }, new Kinds());
        using var rig = new TownHostRig(_ =>
            new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, initial),
            realSession: true);
        rig.EnterInGame(0);
        OnlineClientSession session = rig.Host.Session;
        Assert.NotNull(session);
        using OnlineTownController controller = OnlineTownController.Create(rig.Host, OnlineTownHostTests.BuildAtlas(), log: rig.Log);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        int equipChanges = 0;
        controller.BindOnlineItems(progress, assets.Assets, () => equipChanges++, applyInitial: true);
        Assert.Equal(0, equipChanges);                                                   // 进城快照里没有装备数据:没有变化

        // 后台线程推来只含一件时装的身上装备更新
        await Task.Run(() => Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Avatar(0)))).WaitAsync(TimeSpan.FromSeconds(10));
        controller.Poll(rig.Now += 16);

        Assert.Equal(new[] { HatAvatarCode }, progress.OnlineAvatarItems.Select(i => i.Code));
        Assert.Equal(1, equipChanges);                                                   // 装备栏没变,但主角外观要重新同步

        // 同样的时装再来一遍:外观没有变化,不通知
        await Task.Run(() => Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Avatar(0)))).WaitAsync(TimeSpan.FromSeconds(10));
        controller.Poll(rig.Now += 16);
        Assert.Equal(1, equipChanges);

        // 只改背包与金币:不通知
        await Task.Run(() => Dispatch(session, ItemUpdateParser.PacketId, SynthItemWire.UpdatePacket((int)ItemSpace.Bag, SynthItemWire.Pseudo(0, 4321)))).WaitAsync(TimeSpan.FromSeconds(10));
        controller.Poll(rig.Now += 16);
        Assert.Equal(1, equipChanges);
        Assert.Equal(4321L, progress.Gold);

        // 脱掉时装:通知
        await Task.Run(() => Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Delete(0)))).WaitAsync(TimeSpan.FromSeconds(10));
        controller.Poll(rig.Now += 16);
        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Equal(2, equipChanges);
    }

    [Fact]
    public void TheInitialBindAlsoNotifiesWhenOnlyFashionWasWornAtEntry()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = ItemSyncParser.Parse(new[]
        {
            Frame(UserInfoViewParser.PacketId, SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(), Avatar(0))),
        }, new Kinds());
        using var rig = new TownHostRig(_ =>
            new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, initial));
        rig.EnterInGame(0);
        using OnlineTownController controller = OnlineTownController.Create(rig.Host, OnlineTownHostTests.BuildAtlas(), log: rig.Log);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        int equipChanges = 0;

        OnlineItemSyncReport report = controller.BindOnlineItems(progress, assets.Assets, () => equipChanges++, applyInitial: true);

        Assert.Equal(0, report.EquipsApplied);                                           // 没有一件装备栏里的装备
        Assert.Equal(1, report.AvatarsApplied);
        Assert.Equal(1, equipChanges);
        Assert.Equal(new[] { HatAvatarCode }, progress.OnlineAvatarItems.Select(i => i.Code));
    }
}
