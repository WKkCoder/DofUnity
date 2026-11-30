using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// <see cref="OnlineEntrySettings.ItemKindResolver"/>:可选的物品类型判定回调,缺省 null、行为与没有它时一致;
/// 设了之后进城解析(<c>SelectOnSessionAsync</c> 里的 <see cref="ItemSyncParser.Parse"/>)真的会用它;<see cref="OnlineEntrySettings.CloneWithoutCredentials"/> 带上它。
/// 用"宠物栏非空条目"和"身上装备非删除增量"两条路径验证:没有回调时它们整包拒绝并计入 FramesKindUnresolved,回调说"普通物品"时才解得通。
/// 全是合成值。
/// </summary>
public sealed class OnlineEntrySettingsItemKindResolverTests
{
    private static byte[] NotiDirect(int id, byte[] body)
    {
        return DungeonEntryWire.Notice((ushort)id, DirectFramePayload(body, id));
    }

    /// <summary>选角窗口:进城完成 + 宠物栏一个条目(要问类型)+ 身上装备一个非删除增量(要问类型)。</summary>
    private static byte[][] SlotWindow()
    {
        return HostTestKit.Frames(
            DungeonEntryWire.Notice(124, new byte[] { 0 }),
            NotiDirect(13, PetSpacePacket(Item(1, ItemB))),
            NotiDirect(14, UpdatePacket(3, Item(11, ItemA))));
    }

    private static DictionaryKindResolver OrdinaryItems()
    {
        return new DictionaryKindResolver()
            .With(ItemA, ResolvedItemKind.Other)
            .With(ItemB, ResolvedItemKind.Other);
    }

    private static async Task<OnlineEntryResult> EnterOnSession(OnlineEntrySettings settings)
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        pipe.Script = HostTestKit.TownScript(HostTestKit.LoginOk(), HostTestKit.Frames(), slot => SlotWindow());
        var entry = new OnlineTownEntry(settings);
        return await GatewayTestSupport.Bounded(
            entry.EnterOnSessionAsync(session, "TOKEN900", 0, new CountingConnection(), null, HostTestKit.TownWindows, CancellationToken.None), 20);
    }

    // ======== 设置项本身 ========

    [Fact]
    public void The_resolver_defaults_to_null()
    {
        Assert.Null(new OnlineEntrySettings().ItemKindResolver);
        Assert.Null(HostTestKit.Settings().ItemKindResolver);
    }

    [Fact]
    public void CloneWithoutCredentials_carries_the_same_resolver_object_over()
    {
        DictionaryKindResolver resolver = OrdinaryItems();
        var source = new OnlineEntrySettings { Account = "someone", Password = "secret", ItemKindResolver = resolver };

        OnlineEntrySettings copy = source.CloneWithoutCredentials();

        Assert.Same(resolver, copy.ItemKindResolver);
        Assert.Equal(string.Empty, copy.Account);
        Assert.Same(resolver, source.ItemKindResolver);
    }

    [Fact]
    public void CloneWithoutCredentials_of_a_default_source_keeps_the_resolver_null()
    {
        Assert.Null(new OnlineEntrySettings().CloneWithoutCredentials().ItemKindResolver);
    }

    // ======== 不设:行为不变 ========

    [Fact]
    public async Task Without_a_resolver_the_kind_dependent_entries_stay_unresolved_as_before()
    {
        OnlineEntryResult result = await EnterOnSession(HostTestKit.Settings());

        Assert.True(result.Entered);
        ItemSyncSnapshot items = result.ItemSync;
        Assert.Equal(2, items.FramesKindUnresolved);
        Assert.Equal(2, items.FramesMalformed);
        Assert.Equal(0, items.FramesParsed);
        Assert.Null(items.PetBag);
        Assert.Null(items.BodyEquip);
    }

    [Fact]
    public async Task A_resolver_that_answers_Unknown_behaves_like_no_resolver_but_is_asked()
    {
        var resolver = new DictionaryKindResolver();
        OnlineEntrySettings settings = HostTestKit.Settings();
        settings.ItemKindResolver = resolver;

        OnlineEntryResult result = await EnterOnSession(settings);

        Assert.Equal(2, result.ItemSync.FramesKindUnresolved);
        Assert.Null(result.ItemSync.PetBag);
        Assert.True(resolver.CallCount >= 2, "回调被问过的次数:" + resolver.CallCount);
    }

    // ======== 设了:真的用上 ========

    [Fact]
    public async Task With_a_resolver_in_the_settings_the_entries_resolve_and_the_spaces_are_filled()
    {
        DictionaryKindResolver resolver = OrdinaryItems();
        OnlineEntrySettings settings = HostTestKit.Settings();
        settings.ItemKindResolver = resolver;

        OnlineEntryResult result = await EnterOnSession(settings);

        Assert.True(result.Entered);
        ItemSyncSnapshot items = result.ItemSync;
        Assert.Equal(0, items.FramesKindUnresolved);
        Assert.Equal(0, items.FramesMalformed);
        Assert.Equal(2, items.FramesParsed);
        Assert.NotNull(items.PetBag);
        Assert.Equal(1, items.PetBag.Count);
        Assert.NotNull(items.BodyEquip);
        Assert.Equal(1, items.BodyEquip.Count);
        Assert.True(resolver.CallCount >= 2, "回调被问过的次数:" + resolver.CallCount);
    }

    [Fact]
    public async Task The_resolver_in_the_settings_also_reaches_the_full_RunAsync_path()
    {
        var rig = new OnlineFlowRig();
        rig.Settings.ItemKindResolver = OrdinaryItems();
        rig.ScriptFactory = _ => HostTestKit.TownScript(
            HostTestKit.LoginOk(), HostTestKit.Frames(HostTestKit.DirectListNotice()), slot => SlotWindow());

        using OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.True(result.Entered);
        Assert.Equal(0, result.ItemSync.FramesKindUnresolved);
        Assert.Equal(1, result.ItemSync.PetBag.Count);
        Assert.Equal(1, result.ItemSync.BodyEquip.Count);
    }

    [Fact]
    public async Task RunAsync_without_a_resolver_leaves_the_same_entries_unresolved()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => HostTestKit.TownScript(
            HostTestKit.LoginOk(), HostTestKit.Frames(HostTestKit.DirectListNotice()), slot => SlotWindow());

        using OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.True(result.Entered);
        Assert.Equal(2, result.ItemSync.FramesKindUnresolved);
        Assert.Null(result.ItemSync.PetBag);
    }

    [Fact]
    public async Task The_resolver_in_the_settings_also_reaches_the_staged_session()
    {
        var rig = new OnlineFlowRig();
        rig.Settings.ItemKindResolver = OrdinaryItems();
        rig.ScriptFactory = _ => HostTestKit.TownScript(
            HostTestKit.LoginOk(), HostTestKit.Frames(HostTestKit.DirectListNotice()), slot => SlotWindow());

        using OnlineClientSession client = await rig.LoggedIn();
        OnlineConnectResult connected = await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 20);
        Assert.True(connected.IsSuccess);
        OnlineSelectCharacterResult selected = await GatewayTestSupport.Bounded(client.SelectCharacterAsync(0), 20);

        Assert.True(selected.Entered);
        Assert.Equal(0, selected.ItemSync.FramesKindUnresolved);
        Assert.Equal(1, selected.ItemSync.PetBag.Count);
    }
}
