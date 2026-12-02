using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using SynthItemWire = Dnf.Client.Tests.OnlineItemSyncAdapterTests.SynthItemWire;

namespace Dnf.Client.Tests;

/// <summary>
/// S-7:服务端时装槽里的"清除装扮号"(线上 u32,只有自己的详细装备记录带)在客户端这一层的走向——
/// <see cref="OnlineItemSyncAdapter.ToSlotEntry"/> 把它原样带进 <see cref="OnlineItemSlotEntry.ClearAvatarCode"/>(别的形状与非装备恒为 0),
/// 整包快照(<see cref="OnlineItemSyncAdapter.ToPlayData"/>、<see cref="OnlineItemLiveSync"/> 的初始种子)带着它,
/// 城镇里的实时增量(身上装备增量形没有这个字段):同槽同物品沿用之前记下的号,换了物品清零,删除移除。
/// 这一层只搬运这个数,不解释它(解释在 Play 层的 <c>HeroProgress.OnlineAvatarClones</c>)。号码与物品编号全是合成的小数。
/// </summary>
public sealed class OnlineClearAvatarSyncTests
{
    private const int WeaponCode = 900001;
    private const int CoatCode = 900003;
    private const int HatAvatarCode = 900004;
    private const int PotionCode = 901001;

    private const uint ClearA = 7001;
    private const uint ClearB = 7002;

    private sealed class Kinds : IItemKindResolver
    {
        public ResolvedItemKind Resolve(uint itemId)
        {
            switch ((int)itemId)
            {
                case HatAvatarCode: return ResolvedItemKind.Avatar;
                case WeaponCode:
                case CoatCode:
                case PotionCode:
                    return ResolvedItemKind.Other;
                default: return ResolvedItemKind.Unknown;
            }
        }
    }

    /// <summary>自己的详细装备记录(用户信息自身视图里的一条):槽 0 到 9 带宝珠块与扩展块(时装类的线上形状),<paramref name="clear"/> 是线上"清除装扮"那个 u32。</summary>
    private static SynthItemWire.ItemSpec Detail(int slot, long itemId, long clear = 0) =>
        new() { Slot = slot, ItemId = itemId, Data = 10, ClearAvatar = clear, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() };

    /// <summary>身上装备增量里的一条时装(增量形,没有清除装扮字段;时装类物品带两个块)。</summary>
    private static SynthItemWire.ItemSpec Increment(int slot, long itemId = HatAvatarCode) =>
        new() { Slot = slot, ItemId = itemId, Data = 10, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() };

    private static SynthItemWire.ItemSpec Delete(int slot) => new() { Slot = slot, ItemId = SynthItemWire.DeleteMarker };

    private static DecodedFrame Frame(int packetId, byte[] payload) => SynthItemWire.FrameOf(PacketClass.Noti, packetId, payload);

    private static byte[] SelfView(params SynthItemWire.ItemSpec[] entries) =>
        SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(), entries);

    private static byte[] BodyEquipUpdate(params SynthItemWire.ItemSpec[] items) => SynthItemWire.UpdatePacket((int)ItemSpace.BodyEquip, items);

    private static ItemSyncSnapshot Snapshot(params DecodedFrame[] frames) => ItemSyncParser.Parse(frames, new Kinds());

    private static void Dispatch(OnlineClientSession session, int packetId, byte[] payload)
    {
        OnlineReceivedFrame frame = NetObjects.Frame(PacketClass.Noti, packetId, payload);
        foreach (Delegate d in SessionProbe.Handlers(session, "FrameReceived"))
        {
            ((Action<OnlineReceivedFrame>)d)(frame);
        }
    }

    private static OnlineHeroProfile Profile() => OnlineHeroProfile.FromEntry(
        new OnlineCharacterEntry(9401, System.Text.Encoding.UTF8.GetBytes("测试"), 0, 0, 0, 20, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), 0);

    private static uint[] ClearCodes(OnlineItemSyncData data) => data.WornAvatars.Select(e => e.ClearAvatarCode).ToArray();

    // ------------------------------------------------------------------ 适配器:ToSlotEntry / ToPlayData

    [Fact]
    public void TheClearAvatarNumberOfASelfViewRecordComesThroughVerbatimAndTheOtherShapesHaveNone()
    {
        // 自身视图的详细记录:槽 0 号码 ClearA、槽 3 号码 ClearB、槽 5 没有号(0)、槽 9 号码是全 1(原样带过去,不在这一层解释);
        // 身上装备增量只带槽 7(增量形没有这个字段);背包里一瓶药水(非装备)
        ItemSyncSnapshot snapshot = Snapshot(
            Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA), Detail(3, HatAvatarCode, ClearB), Detail(5, HatAvatarCode), Detail(9, HatAvatarCode, 0xFFFFFFFFL))),
            Frame(ItemUpdateParser.PacketId, BodyEquipUpdate(Increment(7))),
            Frame(ItemListParser.PacketId, SynthItemWire.BagSpacePacket(40, 100, 0, 0, new SynthItemWire.ItemSpec { Slot = 9, ItemId = PotionCode, Data = 5 })));
        Assert.Equal(0, snapshot.FramesMalformed);

        OnlineItemSyncData data = OnlineItemSyncAdapter.ToPlayData(snapshot);

        Assert.Equal(new ushort[] { 0, 3, 5, 7, 9 }, data.WornAvatars.Select(e => e.Slot));
        Assert.Equal(new[] { ClearA, ClearB, 0u, 0u, uint.MaxValue }, ClearCodes(data));
        Assert.Equal(0u, Assert.Single(data.BagEntries).ClearAvatarCode);
    }

    [Fact]
    public void ANonEquipmentConversionNeverCarriesTheNumberEvenForADetailShapedEntry()
    {
        ItemSyncSnapshot snapshot = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA))));
        ItemEntry detail = snapshot.SelfView.DetailedEquips[0];
        Assert.True(detail.HasClearAvatar);
        Assert.Equal(ClearA, detail.ClearAvatar);

        Assert.Equal(ClearA, OnlineItemSyncAdapter.ToSlotEntry(detail, isEquip: true).ClearAvatarCode);
        Assert.Equal(0u, OnlineItemSyncAdapter.ToSlotEntry(detail, isEquip: false).ClearAvatarCode);
    }

    [Fact]
    public void ABodyEquipShapedEntryHasNoNumberOfItsOwn()
    {
        ItemSyncSnapshot snapshot = Snapshot(Frame(ItemUpdateParser.PacketId, BodyEquipUpdate(Increment(0))));
        ItemEntry body = snapshot.BodyEquip.Entries[0];
        Assert.False(body.HasClearAvatar);

        Assert.Equal(0u, OnlineItemSyncAdapter.ToSlotEntry(body, isEquip: true).ClearAvatarCode);
    }

    [Fact]
    public void ADataLineThatDoesNotKnowTheNumberKeepsEveryOtherFieldOfTheEntryAsBefore()
    {
        ItemSyncSnapshot snapshot = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA))));

        OnlineItemSlotEntry entry = OnlineItemSyncAdapter.ToPlayData(snapshot).WornAvatars.Single();

        Assert.Equal((ushort)0, entry.Slot);
        Assert.Equal((uint)HatAvatarCode, entry.ItemCode);
        Assert.Equal(1, entry.Count);
        Assert.Equal(0, entry.UpgradeLevel);
        Assert.Equal(ClearA, entry.ClearAvatarCode);
    }

    [Fact]
    public void TheDefaultOfTheNewConstructorParameterIsNoNumberSoEveryOldCallStillMeansNone()
    {
        Assert.Equal(0u, new OnlineItemSlotEntry(3, 12345).ClearAvatarCode);
        Assert.Equal(0u, new OnlineItemSlotEntry(3, 12345, 1, 2, true, false, 9, 4).ClearAvatarCode);
        Assert.Equal(ClearB, new OnlineItemSlotEntry(3, 12345, clearAvatarCode: ClearB).ClearAvatarCode);
    }

    [Fact]
    public void ABodyEquipUpdateInTheSnapshotKeepsTheDetailedRecordsNumberForTheSameItemAndDropsItForAnotherItem()
    {
        // 进城快照里既有自身视图的详细记录,也有进城期间收到的身上装备增量:增量盖过同槽详细记录时,
        // 同物品(槽 0)沿用详细记录里的号,换物品(槽 3 换成外套)清零,只有增量的槽(槽 7)本来就没有号
        ItemSyncSnapshot snapshot = Snapshot(
            Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA), Detail(3, HatAvatarCode, ClearB))),
            Frame(ItemUpdateParser.PacketId, BodyEquipUpdate(
                Increment(0),
                new SynthItemWire.ItemSpec { Slot = 3, ItemId = CoatCode, Data = 44 },
                Increment(7))));
        Assert.Equal(0, snapshot.FramesMalformed);

        OnlineItemSyncData data = OnlineItemSyncAdapter.ToPlayData(snapshot);

        Assert.Equal(new ushort[] { 0, 3, 7 }, data.WornAvatars.Select(e => e.Slot));
        Assert.Equal(new[] { HatAvatarCode, CoatCode, HatAvatarCode }, data.WornAvatars.Select(e => (int)e.ItemCode));
        Assert.Equal(new[] { ClearA, 0u, 0u }, ClearCodes(data));
    }

    [Fact]
    public void TheSeedFollowsTheSameOverlayRuleAsTheStatelessProjection()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(
            Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA), Detail(3, HatAvatarCode, ClearB))),
            Frame(ItemUpdateParser.PacketId, BodyEquipUpdate(
                Increment(0),
                new SynthItemWire.ItemSpec { Slot = 3, ItemId = CoatCode, Data = 44 },
                Increment(7))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());

        OnlineItemSyncData seeded = live.ProjectData();

        Assert.Equal(new ushort[] { 0, 3, 7 }, seeded.WornAvatars.Select(e => e.Slot));
        Assert.Equal(new[] { ClearA, 0u, 0u }, ClearCodes(seeded));
        Assert.Equal(ClearCodes(OnlineItemSyncAdapter.ToPlayData(initial)), ClearCodes(seeded));
    }

    // ------------------------------------------------------------------ CarryClearAvatar(同槽同物品沿用)

    [Fact]
    public void CarryTakesThePreviousNumberOnlyForTheSameItemAndKeepsTheOtherFieldsOfTheNewEntry()
    {
        var previous = new OnlineItemSlotEntry(3, 111, 2, 0, false, true, 0, 0, ClearA);          // 前一条的数量故意与新记录不同(2 对 1),其余字段也都不同
        var sameItem = new OnlineItemSlotEntry(3, 111, 1, 5, true, false, 8, 6);
        var otherItem = new OnlineItemSlotEntry(3, 222, 1, 5, true, false, 8, 6);

        OnlineItemSlotEntry carried = OnlineItemSyncAdapter.CarryClearAvatar(sameItem, previous);

        Assert.Equal(ClearA, carried.ClearAvatarCode);
        Assert.Equal((ushort)3, carried.Slot);
        Assert.Equal(1, carried.Count);                                                  // 新记录的其余字段原样
        Assert.Equal(5, carried.UpgradeLevel);
        Assert.True(carried.IsAmplified);
        Assert.False(carried.IsIdentified);
        Assert.Equal(8u, carried.EnchantCode);
        Assert.Equal(6, carried.GradeValue);

        Assert.Same(otherItem, OnlineItemSyncAdapter.CarryClearAvatar(otherItem, previous));    // 换了物品:旧号属于旧物品,不沿用
        Assert.Same(sameItem, OnlineItemSyncAdapter.CarryClearAvatar(sameItem, null));          // 前面没有记录
    }

    [Fact]
    public void CarryNeverOverridesANumberTheNewEntryBroughtItself()
    {
        var previous = new OnlineItemSlotEntry(3, 111, clearAvatarCode: ClearA);
        var own = new OnlineItemSlotEntry(3, 111, clearAvatarCode: ClearB);

        Assert.Same(own, OnlineItemSyncAdapter.CarryClearAvatar(own, previous));
    }

    [Fact]
    public void CarryOfAPreviousEntryWithoutANumberStaysWithoutOne()
    {
        var previous = new OnlineItemSlotEntry(3, 111);
        var entry = new OnlineItemSlotEntry(3, 111, 1, 2);

        Assert.Equal(0u, OnlineItemSyncAdapter.CarryClearAvatar(entry, previous).ClearAvatarCode);
    }

    // ------------------------------------------------------------------ 城镇里的实时同步

    [Fact]
    public void TheEntrySnapshotSeedCarriesTheNumbersAndANumberlessIncrementOfTheSameItemKeepsIt()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA), Detail(3, HatAvatarCode))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Assert.Equal(new[] { ClearA, 0u }, ClearCodes(live.ProjectData()));              // 种子:整包快照里的号带进来

        // 服务端又刷了一遍槽 0 的同一件时装(增量形,没有号):号沿用;槽 3 原来没有号,仍没有
        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Increment(0), Increment(3)));
        live.DrainAndApply(progress, profile);

        Assert.Equal(new[] { ClearA, 0u }, ClearCodes(live.ProjectData()));
    }

    [Fact]
    public void AnIncrementOfADifferentItemDropsTheNumberAndItDoesNotComeBackWhenTheOldItemReturns()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        // 槽 0 换成另一件(身上装备增量形,物品类型不是时装,没有两个块):号清零
        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(new SynthItemWire.ItemSpec { Slot = 0, ItemId = CoatCode, Data = 44 }));
        live.DrainAndApply(progress, profile);
        OnlineItemSlotEntry swapped = live.ProjectData().WornAvatars.Single();
        Assert.Equal((uint)CoatCode, swapped.ItemCode);
        Assert.Equal(0u, swapped.ClearAvatarCode);

        // 旧物品又回来:前面那条记录(外套)没有号,旧号不会"复活"
        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Increment(0)));
        live.DrainAndApply(progress, profile);
        OnlineItemSlotEntry back = live.ProjectData().WornAvatars.Single();
        Assert.Equal((uint)HatAvatarCode, back.ItemCode);
        Assert.Equal(0u, back.ClearAvatarCode);
    }

    [Fact]
    public void ADeleteRemovesTheRecordAndANumberlessAddAfterwardsStartsWithoutANumber()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA), Detail(3, HatAvatarCode, ClearB))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Delete(0)));
        live.DrainAndApply(progress, profile);
        Assert.Equal(new ushort[] { 3 }, live.ProjectData().WornAvatars.Select(e => e.Slot));
        Assert.Equal(new[] { ClearB }, ClearCodes(live.ProjectData()));                  // 别的槽不受影响

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Increment(0)));
        live.DrainAndApply(progress, profile);
        Assert.Equal(new ushort[] { 0, 3 }, live.ProjectData().WornAvatars.Select(e => e.Slot));
        Assert.Equal(new[] { 0u, ClearB }, ClearCodes(live.ProjectData()));              // 删过之后重新放:前一条记录没了,号不沿用
    }

    [Fact]
    public void ADeleteAndAnAddForTheSameSlotInOnePacketAlsoStartsWithoutANumber()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(Delete(0), Increment(0)));
        live.DrainAndApply(progress, profile);

        Assert.Equal(new[] { 0u }, ClearCodes(live.ProjectData()));
    }

    [Fact]
    public void IncrementsAloneNeverInventANumberAndTheEquipmentSlotsAreNotTouchedByTheCarry()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, null, null, assets.Assets, new Kinds());
        OnlineHeroProfile profile = Profile();
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, profile);

        Dispatch(session, ItemUpdateParser.PacketId, BodyEquipUpdate(
            Increment(0),
            new SynthItemWire.ItemSpec { Slot = 10, ItemId = WeaponCode, Data = 90, Ext1 = 10 }));
        live.DrainAndApply(progress, profile);

        OnlineItemSyncData data = live.ProjectData();
        Assert.Equal(new[] { 0u }, ClearCodes(data));
        Assert.Equal(new ushort[] { 10 }, data.WornEquips.Select(e => e.Slot));
        Assert.Equal(0u, data.WornEquips[0].ClearAvatarCode);
    }

    [Fact]
    public void TheNumberReachesTheHeroProgressApplicationAsPartOfTheProjectedData()
    {
        using var assets = new OnlineItemSyncAdapterTests.SyntheticBindAssets();
        ItemSyncSnapshot initial = Snapshot(Frame(UserInfoViewParser.PacketId, SelfView(Detail(0, HatAvatarCode, ClearA))));
        using OnlineClientSession session = SessionProbe.NewUnconnected();
        using var live = new OnlineItemLiveSync(session, initial, null, assets.Assets, new Kinds());

        OnlineItemSyncData data = live.ProjectData();

        Assert.True(data.HasEquipData);
        Assert.Equal(ClearA, data.WornAvatars.Single().ClearAvatarCode);
        Assert.Equal(ClearA, OnlineItemSyncAdapter.ToPlayData(initial).WornAvatars.Single().ClearAvatarCode);   // 与无状态的投影一致
    }
}
