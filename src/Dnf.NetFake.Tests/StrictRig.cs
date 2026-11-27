using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式服务端测试的脚手架:一台严格模式的假游戏频道服(默认挂手动拨表的时钟)、若干原始协议客户端,
/// 以及"走到城镇""进副本""清房""换房"这些固定步骤。等待一律事件驱动(等服务端日志里的事件或客户端收到的帧数),不靠睡眠猜时间。
/// </summary>
internal sealed class StrictRig : IDisposable
{
    public const string Account = "player_01";

    private readonly List<FakeProtocolClient> _clients = new();

    public StrictRig(Action<FakeChannelScenario> tweak = null, bool manualClock = true, bool strict = true)
    {
        Scenario = new FakeChannelScenario();
        Scenario.Strict.Enabled = strict;
        if (manualClock)
        {
            Clock = new FakeManualScheduler();
            Scenario.Strict.Scheduler = Clock;
        }
        tweak?.Invoke(Scenario);
        Server = new FakeGameChannelServer(Scenario);
    }

    public FakeManualScheduler Clock { get; }
    public FakeChannelScenario Scenario { get; }
    public FakeGameChannelServer Server { get; }

    /// <summary>
    /// 四个房间的格子:A(0,0) B(1,0) D(1,1) C(2,0),包围盒 3×2。剧本里的顺序是 A、B、D、C——最后一间(清完发清图通知)是 C,
    /// A、B、D 都不是最后一间,所以在它们之间走动时清房不会触发清图通知。怪:A 9100/9101,B 9200/9201,D 9400,C 9300。
    /// </summary>
    public static void UseGridMaze(FakeChannelScenario scenario)
    {
        scenario.Rooms.Clear();
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 0, CellY = 0, MapId = 905, MonsterServerIds = new[] { 9100, 9101 } });
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 1, CellY = 0, MapId = 906, MonsterServerIds = new[] { 9200, 9201 } });
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 1, CellY = 1, MapId = 908, MonsterServerIds = new[] { 9400 } });
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 2, CellY = 0, MapId = 907, MonsterServerIds = new[] { 9300 } });
    }

    /// <summary>一排 n 间房(第 r 间在 (r, 0),怪编号 9100+100r、9101+100r),与命令行起的假服布局一致。</summary>
    public static Action<FakeChannelScenario> Corridor(int rooms)
    {
        return scenario =>
        {
            scenario.Rooms.Clear();
            for (int r = 0; r < rooms; r++)
            {
                scenario.Rooms.Add(new FakeRoomSpec
                {
                    CellX = (byte)r,
                    CellY = 0,
                    MapId = (ushort)(905 + r),
                    MonsterServerIds = new[] { 9100 + (100 * r), 9101 + (100 * r) },
                });
            }
        };
    }

    public async Task<FakeProtocolClient> ConnectAsync()
    {
        FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(Server.Port);
        _clients.Add(client);
        return client;
    }

    /// <summary>连上并登录成功(登录应答 8 帧)。</summary>
    public async Task<FakeProtocolClient> LoginAsync(string user = Account)
    {
        FakeProtocolClient client = await ConnectAsync();
        int target = client.OuterFrames + 8;
        await client.LoginAsync(user);
        Assert.True(await client.WaitOuterFramesAsync(target), "登录之后没收到 8 个外层帧");
        return client;
    }

    /// <summary>连上、登录、拉角色列表、选角:走到城镇(用户状态 3)。</summary>
    public async Task<FakeProtocolClient> TownAsync(string user = Account)
    {
        FakeProtocolClient client = await LoginAsync(user);
        await client.SendAndWaitAsync(8, null, 12);
        await client.SendAndWaitAsync(4, null, 64);
        return client;
    }

    /// <summary>开始游戏加选副本:进副本(用户状态 5,开局装载超时已起)。</summary>
    public async Task EnterDungeonAsync(FakeProtocolClient client)
    {
        await client.SendAndWaitAsync(15, null, 1);
        await client.SendAndWaitAsync(16, SelectDungeonPayload(), 2);
    }

    public async Task<FakeProtocolClient> DungeonAsync(string user = Account)
    {
        FakeProtocolClient client = await TownAsync(user);
        await EnterDungeonAsync(client);
        return client;
    }

    /// <summary>选副本命令的载荷:u16 副本号(901)加三个字节。</summary>
    public static byte[] SelectDungeonPayload() => new byte[] { 0x85, 0x03, 0, 0, 0 };

    /// <summary>把一间房的怪全部杀光;<paramref name="clearNoticeAtEnd"/> 为真表示最后一只会带出清图通知。</summary>
    public async Task KillAllAsync(FakeProtocolClient client, int[] mobs, bool clearNoticeAtEnd = false)
    {
        for (int i = 0; i < mobs.Length; i++)
        {
            int frames = (i == mobs.Length - 1 && clearNoticeAtEnd) ? 2 : 1;
            await client.SendAndWaitAsync(42, OnlineCombatPayloads.BuildKill((ushort)mobs[i]), frames);
        }
    }

    /// <summary>换房命令的载荷(43 字节,标准字段),目标格取有符号字节。</summary>
    public static byte[] MovePayload(sbyte x, sbyte y)
    {
        byte[] payload = OnlineCombatPayloads.BuildMoveRoom(0, 0);
        payload[0] = unchecked((byte)x);
        payload[1] = unchecked((byte)y);
        return payload;
    }

    /// <summary>等服务端的严格日志里某个事件出现至少 <paramref name="count"/> 次(事件驱动的同步点)。</summary>
    public async Task WaitEventAsync(string eventName, int count = 1, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (Server.StrictEventCount(eventName) < count && watch.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(5);
        }
        Assert.True(Server.StrictEventCount(eventName) >= count,
            "等不到事件 " + eventName + " 出现 " + count + " 次(实际 " + Server.StrictEventCount(eventName) + ");日志:\n" + string.Join("\n", Server.StrictLog));
    }

    /// <summary>这条命令被服务端静默忽略:等到忽略事件,再确认没有任何新帧、连接还开着。</summary>
    public async Task AssertIgnoredAsync(FakeProtocolClient client, ushort packetId, byte[] payload, string ignoredEvent)
    {
        int before = Server.StrictEventCount(ignoredEvent);
        int frames = client.OuterFrames;
        await client.SendAsync(packetId, payload);
        await WaitEventAsync(ignoredEvent, before + 1);
        Assert.Equal(0, await client.ReadForAsync(120));
        Assert.Equal(frames, client.OuterFrames);
        Assert.False(client.Session.PeerClosed, "被静默忽略的命令不该断线");
    }

    /// <summary>发 1/40 并等 0/30。</summary>
    public Task SendRoomLoadedAsync(FakeProtocolClient client) =>
        client.SendAndWaitAsync(40, OnlineCombatPayloads.BuildRoomLoaded(), 1);

    /// <summary>从 <paramref name="fromEventIndex"/> 起,客户端收到的服务端事件(含信封内层副本)。</summary>
    public static List<SessionEvent> InboundSince(FakeProtocolClient client, int fromEventIndex)
    {
        var list = new List<SessionEvent>();
        for (int i = fromEventIndex; i < client.Session.Events.Count; i++)
        {
            SessionEvent e = client.Session.Events[i];
            if (!e.Outbound)
            {
                list.Add(e);
            }
        }
        return list;
    }

    /// <summary>读帧,直到 <paramref name="eventsBefore"/> 之后收到的服务端事件(含信封内层副本)达到 <paramref name="count"/> 条或超时;返回这些事件。</summary>
    public static async Task<List<SessionEvent>> WaitInboundEventsAsync(FakeProtocolClient client, int eventsBefore, int count, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (InboundSince(client, eventsBefore).Count < count && watch.ElapsedMilliseconds < timeoutMs)
        {
            await client.ReadForAsync(20);
        }
        return InboundSince(client, eventsBefore);
    }

    /// <summary>放弃回城的应答序列(严格模式):信封外层帧与内层副本交替,0/24 直接帧,共 9 条事件。</summary>
    public static readonly int[] ReturnSequenceIds = { 0x231, 9, 24, 0x231, 3, 0x231, 36, 0x231, 2 };

    public void Dispose()
    {
        foreach (FakeProtocolClient client in _clients)
        {
            client.Dispose();
        }
        Server.Dispose();
    }
}
