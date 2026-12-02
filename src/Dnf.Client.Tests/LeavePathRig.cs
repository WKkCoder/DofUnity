using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.NetFake;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>房间工厂的故障形态(用来触发"房间造不出来 / 新房间对不上"这几条离开副本的路径)。</summary>
internal enum LeaveRoomBuild
{
    /// <summary>正常造房(与 OnlineFullFlowLoopbackTests 的合成房间一致)。</summary>
    Normal,

    /// <summary>单房间工厂返回 null(<see cref="OnlineRoomStatus.NoRoom"/>)。</summary>
    SingleFactoryReturnsNull,

    /// <summary>单房间工厂造出的房间里一只怪都没有(<see cref="OnlineRoomStatus.NothingSpawned"/>)。</summary>
    SingleNothingSpawned,

    /// <summary>多房间:第二间房的工厂返回 null(<see cref="HostedAbort.RoomBuild"/>)。</summary>
    SecondRoomFactoryReturnsNull,

    /// <summary>多房间:第二间房的本地怪模板全造不出来,比服务端怪表少(<see cref="HostedAbort.RoomMismatch"/>)。</summary>
    SecondRoomFewerMonsters,
}

/// <summary>
/// <see cref="LeavePathRig"/> 的可调项:各种等待上限默认都是"测试里够快、又不会在慢机器上误触发"的取值,
/// 想触发某条超时路径的测试把对应的一项调小即可。
/// </summary>
internal sealed class LeavePathRigOptions
{
    /// <summary>用 2×1 迷宫的多房间副本(第一间右出口通向第二间);false 是单房间。</summary>
    public bool MultiRoom { get; set; }

    public LeaveRoomBuild Build { get; set; } = LeaveRoomBuild.Normal;

    /// <summary>自动驾驶按顺序在结算菜单里选的项(用完之后一律回城)。</summary>
    public SettlementChoice[] Choices { get; set; } = { SettlementChoice.ReturnToTown };

    public int SettlementTimeoutMs { get; set; } = 4000;

    public int GiveUpTimeoutMs { get; set; } = 3000;

    /// <summary>整段战斗上限;null = 不设(客户端缺省就是不设)。</summary>
    public int? OverallTimeoutMs { get; set; }

    public int RoomHandshakeTimeoutMs { get; set; } = 10_000;

    public int? LoadingNoticeTimeoutMs { get; set; }

    public int? DungeonInfoTimeoutMs { get; set; }

    public int? StartMapTimeoutMs { get; set; }

    /// <summary>多房间:换房请求等不到结果的兜底上限(宿主层)。</summary>
    public double MoveWaitLimitMs { get; set; } = 30_000;

    public long AdvanceReplyTimeoutMs { get; set; } = 1500;

    public long EplpReplyTimeoutMs { get; set; } = 1500;

    /// <summary>
    /// S-6:结算控制器的翻牌等待(<c>OnlineSettlementOptions.CardRevealWaitMs</c>,毫秒)。缺省 0 = 旧行为(这个台的既有测试测离开路径、不测翻牌时序,
    /// 真缺省 5000 毫秒会让每局结算在墙钟上多等 5 秒);null = 不碰控制器的这个选项,用它自己的缺省(真服读数)。
    /// 搭配假服的 <c>Strict.CardRevealMs</c>(<see cref="LeavePathRig.StrictScenario"/> 缺省也是 0)一起设,才是"真服的两头"。
    /// </summary>
    public int? CardRevealWaitMs { get; set; } = 0;

    public long ReturnWaitTimeoutMs { get; set; } = 2500;

    public long TownReturnWaitTimeoutMs { get; set; } = 1500;

    /// <summary>结算菜单倒计时(毫秒);null = 用控制器的缺省(50 秒)。</summary>
    public long? MenuCountdownMs { get; set; }

    /// <summary>
    /// 统一离开过程里"自动中止与结算回退发出 1/45 之后等回城判据"的短窗口(毫秒;客户端缺省 5 秒)。
    /// 缺省 1500:确认路径里回城串几毫秒就到、等到就结束,窗口取大只是给慢机器留余量;
    /// 要走"等不到"的测试(信念 Maybe 的超时、回城串被扣住)自己调小。
    /// </summary>
    public int LeaveShortWindowMs { get; set; } = 1500;

    /// <summary>
    /// 多房间:候选迷宫的工厂;缺省 null = 一个 2×1 迷宫(起点格右出口通向首领格)。
    /// 每次造房时现取,所以测试可以在第一局之后改回 null 让下一局走缺省迷宫(S-3 D4 用它造"候选迷宫在第二步上意见不一"的场景)。
    /// </summary>
    public Func<DungeonMaze[]> Mazes { get; set; }

    /// <summary>多房间:把房间接线的 <c>DNF_NET stage=room</c> 日志行也写进测试台的日志;缺省关,免得既有测试的日志多出行。</summary>
    public bool LogRoomLines { get; set; }

    /// <summary>打开逐帧诊断日志(B12,宿主的 <c>-dnfframelog</c>):外壳的联网会话把 <c>DNF_FRAME …</c> 行写进测试台的日志;缺省关,免得既有测试的日志多出行。</summary>
    public bool FrameLog { get; set; }

    /// <summary>S-2:自动驾驶的击杀上限(1..9999);null = 不限(缺省,与以前一字不变)。</summary>
    public int? KillLimit { get; set; }

    /// <summary>S-2:自动驾驶只清起始房(起始房怪全灭、没换过房就走有界离开回城);缺省 false。</summary>
    public bool StartRoomOnly { get; set; }

    /// <summary>S-2:进副本控制器的每局时限(从请求进图起算);null = 不设(缺省,与以前一字不变)。</summary>
    public TimeSpan? MaxDungeonDuration { get; set; }

    /// <summary>S-2:每局时限前多久出一次"即将到点"的提示;null = 用控制器的缺省(60 秒)。</summary>
    public TimeSpan? RunCapHintLead { get; set; }
}

/// <summary>
/// 严格假服上的"离开副本路径"特征化测试台(照 <c>OnlineFullFlowLoopbackTests</c> 的 E2eHarness 搭):
/// 真外壳 + 真城镇/副本/结算控制器 + 真回环 TCP(端口 0)连向开着严格模式的 <see cref="LoopbackOnlineStack"/>,
/// 但不像 E2eHarness 那样一路跑到底:测试自己决定什么时候停止自动驾驶(<see cref="DriveGame"/>)、什么时候触发某条离开路径,
/// 然后查服务端的用户状态(<see cref="ServerState"/>)与严格日志。
/// <para>不含任何真实账号、地址、端口或原版数据;端口由系统分配、不进断言消息。</para>
/// </summary>
internal sealed class LeavePathRig : IDisposable
{
    /// <summary>合成副本编号(与假服剧本、选图策略一致)。</summary>
    public const int DungeonAId = 901;

    private const int TownId = 1;
    private const int AreaId = 0;
    private const int StateTimeoutMs = 30_000;

    public readonly LoopbackOnlineStack Stack;
    public readonly HostedGatedRoomFixture Fixture;
    public readonly OnlineShellHost Shell;
    public readonly OnlineAutoDriver Driver;
    public readonly List<string> Logs = new List<string>();
    public readonly LeavePathRigOptions Options;

    private readonly object _logLock = new object();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _lastMs;
    private bool _gameStarted;

    /// <summary>每帧是否让自动驾驶推进游戏阶段(进城后点进副本、打怪、选结算项);测试要手动触发离开路径时关掉。</summary>
    public bool DriveGame = true;

    /// <summary>
    /// 结算控制器在场时不让自动驾驶替玩家选菜单项(打怪、进图照旧由自动驾驶推进):
    /// 测试要自己选"返回城镇"、等倒计时到点或在菜单上触发断线时打开。
    /// </summary>
    public bool HoldSettlementMenu { get; set; }

    public GameFlow Flow { get; private set; }

    public HeroProgress Progress { get; private set; }

    public OnlineTownController TownController { get; private set; }

    public OnlineDungeonFlowController DungeonController { get; private set; }

    public OnlineSettlementController SettlementController { get; private set; }

    /// <summary>选择屏用的副本权限表:1/16 被服务端拒绝过的副本会在这里被标成"本局内不可进入"(选择屏灰显),测试要再点一次进图时先清掉标记。</summary>
    public OnlineDungeonPermissionTable PermissionTable { get; private set; }

    /// <summary>
    /// 开着严格模式的剧本;<paramref name="configure"/> 里再调整假服旋钮(静默、拒绝、房间表)。
    /// S-6:假服的翻牌等待(<see cref="FakeStrictOptions.CardRevealMs"/>,严格缺省 4000 毫秒)在这里<b>缺省置 0(旧行为)</b>——
    /// 这个台的既有测试测的是离开路径,不是翻牌时序,真缺省会让每一局结算在墙钟上多等好几秒;
    /// 要测翻牌时序的测试在 <paramref name="configure"/> 里自己设(例如 <c>s.Strict.CardRevealMs = FakeStrictOptions.DefaultCardRevealMs</c>)。
    /// </summary>
    public static FakeChannelScenario StrictScenario(Action<FakeChannelScenario> configure = null)
    {
        var scenario = new FakeChannelScenario
        {
            Fault = FakeFaultMode.None,
            ReturnSignal = FakeReturnSignalMode.AreaPair,
        };
        scenario.Strict.Enabled = true;
        scenario.Strict.CardRevealMs = 0;
        configure?.Invoke(scenario);
        return scenario;
    }

    /// <summary>两间房的剧本:(0,0) 起始房一只怪,第二间在 (<paramref name="secondCellX"/>,0)。</summary>
    public static void UseTwoRooms(FakeChannelScenario scenario, byte secondCellX = 1, int[] secondMonsters = null)
    {
        scenario.Rooms.Clear();
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 0, CellY = 0, MapId = 905, MonsterServerIds = new[] { 9100 } });
        scenario.Rooms.Add(new FakeRoomSpec
        {
            CellX = secondCellX,
            CellY = 0,
            MapId = 906,
            MonsterServerIds = secondMonsters ?? new[] { 9200 },
        });
    }

    public LeavePathRig(FakeChannelScenario scenario, LeavePathRigOptions options = null)
    {
        if (scenario == null || !scenario.Strict.Enabled)
        {
            throw new ArgumentException("特征化测试台只在严格假服上跑", nameof(scenario));
        }
        Options = options ?? new LeavePathRigOptions();
        Stack = new LoopbackOnlineStack(scenario);
        Fixture = new HostedGatedRoomFixture();

        OnlineEntrySettings settings = Stack.CreateEntrySettings();
        var setup = new OnlineShellSetup(
            settings,
            OnlineShellConfigSource.LocalDev,
            null,
            Stack.ChannelPort,
            LoopbackOnlineStack.DefaultAccount,
            LoopbackOnlineStack.DefaultPassword);

        Shell = OnlineShellHost.Create(setup, art: null, log: AddLog, serverUi: false,
            frameLog: Options.FrameLog ? (Action<string>)AddLog : null);
        Driver = new OnlineAutoDriver(
            new OnlineAutoOptions(
                characterSlot: 0,
                dungeonId: DungeonAId,
                dungeonMode: 0,
                settlementChoices: Options.Choices,
                killLimit: Options.KillLimit,
                startRoomOnly: Options.StartRoomOnly),
            AddLog);
    }

    /// <summary>假服本体(查用户状态、严格日志、关连接)。</summary>
    public FakeGameChannelServer Server => Stack.Channel;

    /// <summary>第 0 条连接(外壳登录进游戏用的那一条)在服务端的用户状态。</summary>
    public int ServerState => Server.GetUserState(0);

    public bool ServerConnectionClosed => Server.IsConnectionClosed(0);

    /// <summary>服务端收到过多少条某号命令(类 1)。</summary>
    public int CommandCount(ushort packetId)
    {
        return Stack.ReceivedCommands.Count(c => c.PacketClass == PacketClass.Cmd && c.PacketId == packetId);
    }

    /// <summary>等服务端看到第 0 条连接已关闭(不推帧:走退出路径之后宿主的控制器都已释放,不该再被轮询)。</summary>
    public bool WaitServerConnectionClosed(int timeoutMs = 5000)
    {
        return SpinWait.SpinUntil(() => ServerConnectionClosed, timeoutMs);
    }

    /// <summary>
    /// 照 TownDemo 的"系统菜单 → 退出游戏"收尾(<c>TownDemo.OnlineQuit</c> 同一条调用链):先让 <see cref="OnlineQuitDriver"/> 接管
    /// (T-I2 协调器按阶段发放弃 1/45 或选"返回城镇" 1/75,连接已断就一步完成;城镇里不需要收尾),
    /// 每帧推进各控制器直到收尾走完;然后 <see cref="OnlineDungeonFlowController.PrepareForQuit"/>(中止在跑的联网异步任务)
    /// 与 <see cref="OnlineTownController.QuitGameAsync"/>(外壳关闭到频道的连接,带 800 毫秒取消、最多等 900 毫秒,出错吞掉)。
    /// </summary>
    public void QuitLikeTheHost()
    {
        if (DungeonController != null)
        {
            var driver = new OnlineQuitDriver(
                () => OnlineQuitSnapshot.From(DungeonController, SettlementController),
                step => OnlineQuitCoordinator.Execute(step, DungeonController, SettlementController),
                () => _clock.ElapsedMilliseconds,
                AddLog);
            if (driver.TryBegin(OnlineQuitDriver.SourceMenu, 0))
            {
                PumpUntil(() => driver.Pump(), "退出收尾(放弃或选返回城镇)走完");
            }
        }
        DungeonController?.PrepareForQuit();
        if (TownController == null)
        {
            return;
        }
        try
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800)))
            {
                TownController.QuitGameAsync(cts.Token).Wait(900);
            }
        }
        catch (Exception)
        {
            // 宿主同样吞掉退出过程里的异常
        }
    }

    /// <summary>客户端是不是已经进了联网副本并处在战斗阶段。</summary>
    public bool InDungeon =>
        Flow != null
        && Flow.Stage == GameStage.Dungeon
        && DungeonController != null
        && DungeonController.Phase == OnlineDungeonFlowPhase.InDungeon;

    public bool InTown => Flow != null && Flow.Stage == GameStage.Town;

    private void AddLog(string line)
    {
        if (line == null)
        {
            return;
        }
        lock (_logLock)
        {
            Logs.Add(line);
        }
    }

    public string[] SnapshotLogs()
    {
        lock (_logLock)
        {
            return Logs.ToArray();
        }
    }

    public bool LogContains(string exactLine)
    {
        lock (_logLock)
        {
            return Logs.Contains(exactLine);
        }
    }

    /// <summary>某条日志里有没有以 <paramref name="prefix"/> 开头的行。</summary>
    public bool LogHasPrefix(string prefix)
    {
        lock (_logLock)
        {
            return Logs.Any(l => l.StartsWith(prefix, StringComparison.Ordinal));
        }
    }

    /// <summary>第一条以 <paramref name="prefix"/> 开头的日志行;没有就是 null。</summary>
    public string LogLineWithPrefix(string prefix)
    {
        lock (_logLock)
        {
            return Logs.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// 一帧一帧推进,直到 <paramref name="done"/> 成立;超时就失败并附上现场(阶段、控制器相位、客户端日志、严格日志)。
    /// 时钟是跨调用单调的墙钟(一帧最多按 50 毫秒算,与 Unity 每帧 unscaledDeltaTime 的封顶一致)。
    /// </summary>
    public void PumpUntil(Func<bool> done, string what, int timeoutMs = StateTimeoutMs)
    {
        long startMs = _clock.ElapsedMilliseconds;
        while (_clock.ElapsedMilliseconds - startMs < timeoutMs)
        {
            if (done())
            {
                return;
            }
            Frame();
            Thread.Sleep(5);
        }
        if (done())
        {
            return;
        }
        Assert.Fail("等待超时(" + timeoutMs + "ms): " + what + "\n" + Diagnostics());
    }

    /// <summary>再推进 <paramref name="ms"/> 毫秒(用来确认"之后什么都没发生")。</summary>
    public void PumpFor(int ms)
    {
        long startMs = _clock.ElapsedMilliseconds;
        while (_clock.ElapsedMilliseconds - startMs < ms)
        {
            Frame();
            Thread.Sleep(5);
        }
    }

    private void Frame()
    {
        long nowMs = _clock.ElapsedMilliseconds;
        double deltaMs = Math.Min(Math.Max(nowMs - _lastMs, 1.0), 50.0);
        _lastMs = nowMs;

        Shell.Tick(default(OnlineShellFrameInput), deltaMs, nowMs);
        Driver.StepShell(Shell.Flow, nowMs);

        OnlineShellViewChange view = Shell.TakeViewChange();
        if (view == OnlineShellViewChange.StartGame && !_gameStarted)
        {
            StartInGame();
        }

        if (Shell.InGame && Flow != null)
        {
            TownController?.Poll(nowMs);
            DungeonController?.Poll(nowMs);
            SettlementController?.Poll(nowMs, deltaMs);
            bool settlementHeld = HoldSettlementMenu && SettlementController != null && SettlementController.IsActive;
            if (DriveGame && !settlementHeld)
            {
                Driver.StepGame(Flow, DungeonController, SettlementController, deltaMs, nowMs);
            }
            Flow.Poll();
        }
    }

    /// <summary>失败消息里的现场:阶段、相位、服务端状态、日志(只含阶段名与计数,不含账号或端口)。</summary>
    public string Diagnostics()
    {
        string cmds = string.Join(",", Stack.ReceivedCommands
            .Where(c => !(c.PacketClass == PacketClass.Cmd && c.PacketId == 0))
            .Select(c => c.PacketClass == PacketClass.Cmd ? "1/" + c.PacketId : "0/" + c.PacketId));
        return "shell=" + Shell.Flow.Stage
            + " game=" + (Flow?.Stage.ToString() ?? "null")
            + " dungeon=" + (DungeonController?.Phase.ToString() ?? "null")
            + " settle=" + (SettlementController == null ? "null" : (SettlementController.IsActive ? SettlementController.Phase.ToString() : "inactive"))
            + " driver=" + Driver.Stage + "/" + (Driver.Finished ? "finished" : "running")
            + " serverState=" + ServerState + " serverClosed=" + ServerConnectionClosed
            + "\ncmds=" + cmds
            + "\nstrict=" + string.Join(" | ", Server.StrictLog)
            + "\nlogs=" + string.Join(" | ", SnapshotLogs());
    }

    private void StartInGame()
    {
        _gameStarted = true;

        var baseWorld = new OnlineSettlementGapAKit.RecordingTownWorld(new TownPlace(TownId, AreaId), new TownPlace(TownId, AreaId));
        var returnWorld = new OnlineSettlementTownWorld(baseWorld);
        var entries = new[]
        {
            new DungeonEntry("dungeon/test/syn901.dgn", "SYN901", new DungeonCard(DungeonAId, 100, 100, 0, null, 0, 1)),
        };
        Flow = new GameFlow(returnWorld, (p, _) => throw new InvalidOperationException("offline factory forbidden"), entries);
        Flow.EnterTown("boot");

        TownController = OnlineTownController.Create(
            Shell,
            OnlineTownHostTests.BuildAtlas(),
            titles: null,
            areaSyncEnabled: true,
            log: AddLog);

        OnlineItemSyncData initialItems = TownController.BuildInitialItemSyncData();
        Progress = HeroProgress.CreateForOnlineHero(Fixture.Assets, TownController.Profile, initialItems);

        PermissionTable = new OnlineDungeonPermissionTable();
        OnlineDungeonSelectPolicy policy = OnlineDungeonSelectPolicy.Create(
            PermissionTable,
            hasLocalData: _ => true,
            hasUltimate: _ => true);

        var combatOpts = new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            SettlementTimeout = TimeSpan.FromMilliseconds(Options.SettlementTimeoutMs),
            GiveUpTimeout = TimeSpan.FromMilliseconds(Options.GiveUpTimeoutMs),
            RoomHandshakeTimeout = TimeSpan.FromMilliseconds(Options.RoomHandshakeTimeoutMs),
            StopOnServerReturn = true,   // 与 TownDemo 一致:战斗里本端没发 1/45 就看到完整回城串 = 服务端先踢回城镇
        };
        if (Options.OverallTimeoutMs.HasValue)
        {
            combatOpts.OverallTimeout = TimeSpan.FromMilliseconds(Options.OverallTimeoutMs.Value);
        }

        DungeonController = OnlineDungeonFlowController.Create(
            Shell.Session,
            Shell.DungeonPermissions,
            Flow,
            policy,
            ctx => BuildSyntheticRoom(ctx),
            new OnlineDungeonFlowOptions
            {
                CombatOptions = combatOpts,
                ReturnDelayMs = 20,
                TransientNoticeDurationMs = 200,
                Log = AddLog,
                NetLog = AddLog,
                OnDisconnected = () => Shell.Flow.NotifyDisconnected(),
                OnLeaveUnconfirmed = () => Shell.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed),
                LeaveShortWindow = TimeSpan.FromMilliseconds(Options.LeaveShortWindowMs),
                MaxDungeonDuration = Options.MaxDungeonDuration,
                RunCapHintLead = Options.RunCapHintLead ?? TimeSpan.FromSeconds(OnlineRunBounds.RunCapHintLeadSeconds),
                LoadingNoticeTimeout = Options.LoadingNoticeTimeoutMs.HasValue ? TimeSpan.FromMilliseconds(Options.LoadingNoticeTimeoutMs.Value) : (TimeSpan?)null,
                DungeonInfoTimeout = Options.DungeonInfoTimeoutMs.HasValue ? TimeSpan.FromMilliseconds(Options.DungeonInfoTimeoutMs.Value) : (TimeSpan?)null,
                StartMapTimeout = Options.StartMapTimeoutMs.HasValue ? TimeSpan.FromMilliseconds(Options.StartMapTimeoutMs.Value) : (TimeSpan?)null,
                CurrentArea = () => new TownAreaInfo(
                    TownId,
                    new TownArea(AreaId, "map/test/normal.map", TownAreaKind.Normal, Array.Empty<int>(), null, false),
                    "map/test/normal.map",
                    Array.Empty<WorldRect>(),
                    Array.Empty<TownExit>()),
                HeroLevel = () => 15,
                ReturnPlace = new TownPlace(TownId, AreaId),
            });

        var settlementOptions = new OnlineSettlementOptions
        {
            GetProgress = () => Progress,
            GetSelfUniqueId = () => TownController.Profile?.ServerUniqueId,
            GetPartySlot = () => 0,
            GetCurrentTownPlace = () => Flow.Stage == GameStage.Town ? Flow.Place : null,
            ApplyReturnTarget = target => returnWorld.ArmReturn(target),
            Log = AddLog,
            OnDisconnected = () => Shell.Flow.NotifyDisconnected(),
            UnifiedLeaveFallback = true,
            OnLeaveUnconfirmed = () => Shell.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed),
            LeaveShortWindowMs = Options.LeaveShortWindowMs,
            AdvanceReplyTimeoutMs = Options.AdvanceReplyTimeoutMs,
            EplpReplyTimeoutMs = Options.EplpReplyTimeoutMs,
            ReturnWaitTimeoutMs = Options.ReturnWaitTimeoutMs,
            TownReturnWaitTimeoutMs = Options.TownReturnWaitTimeoutMs,
        };
        if (Options.MenuCountdownMs.HasValue)
        {
            settlementOptions.MenuCountdownMs = Options.MenuCountdownMs.Value;
        }
        if (Options.CardRevealWaitMs.HasValue)
        {
            settlementOptions.CardRevealWaitMs = Options.CardRevealWaitMs.Value;
        }
        SettlementController = new OnlineSettlementController(Flow, settlementOptions);
        SettlementController.Attach(DungeonController);
    }

    private OnlineDungeonRoomBuildResult BuildSyntheticRoom(OnlineDungeonRoomBuildContext ctx)
    {
        var room = new OnlineDungeonRoom(ctx.CombatRunner);
        int mobCount = Math.Max(1, ctx.StartMap.Monsters.Count);
        RoomMonsterSpawn[] Templates(int n, int code = HostedRoomFixture.Buildable) => Enumerable.Range(0, n)
            .Select(i => HostedRoomFixture.Spawn(code, 320 + 35 * i))
            .ToArray();

        OnlineMultiRoomSetup multi = null;
        if (Options.MultiRoom)
        {
            // 2x1 迷宫:(0,0) 右出口 -> (1,0) Boss 房(左出口)
            var maze = new DungeonMaze(
                "dungeon/test/syn2.dgn",
                cols: 2,
                rows: 1,
                exits: new[] { ExitBits.Right, ExitBits.Left },
                second: null,
                startCells: new[] { new CellRect(0, 0, 0, 0) },
                bossCells: new[] { new CellRect(1, 0, 1, 0) },
                gateSet: null);
            multi = new OnlineMultiRoomSetup(
                Options.Mazes != null ? Options.Mazes() : new[] { maze },
                (entry, plan) =>
                {
                    if (entry.Room > 0 && Options.Build == LeaveRoomBuild.SecondRoomFactoryReturnsNull)
                    {
                        return null;
                    }
                    var gates = new List<GateSide>();
                    if (entry.Entry.HasValue) gates.Add(entry.Entry.Value);
                    if (entry.Exit.HasValue) gates.Add(entry.Exit.Value);
                    int count = Math.Max(1, entry.Monsters);
                    if (entry.Room > 0 && Options.Build == LeaveRoomBuild.SecondRoomFewerMonsters)
                    {
                        // 第二间的模板全是"造不出来"的:本地一只怪都起不来,比服务端怪表少(RoomMismatch)
                        return Fixture.Create(Templates(count, HostedRoomFixture.Unbuildable), plan, gates);
                    }
                    return Fixture.Create(Templates(count), plan, gates);
                });
            multi.MoveWaitLimitMs = Options.MoveWaitLimitMs;
            if (Options.LogRoomLines)
            {
                multi.Log = AddLog;
            }
        }

        HostedRoomRun run = room.CreateRun(
            plan =>
            {
                switch (Options.Build)
                {
                    case LeaveRoomBuild.SingleFactoryReturnsNull:
                        return null;
                    case LeaveRoomBuild.SingleNothingSpawned:
                        return Fixture.Create(Array.Empty<RoomMonsterSpawn>(), plan, Array.Empty<GateSide>());
                    default:
                        return Fixture.Create(Templates(mobCount), plan, Array.Empty<GateSide>());
                }
            },
            returnDelayMs: 20,
            multi);
        return room.Status == OnlineRoomStatus.Ready && run != null
            ? OnlineDungeonRoomBuildResult.Success(room, run)
            : OnlineDungeonRoomBuildResult.Failure(room.Status, room);
    }

    public void Dispose()
    {
        SettlementController?.Dispose();
        DungeonController?.Dispose();
        TownController?.Dispose();
        Shell.Dispose();
        Fixture.Dispose();
        Stack.Dispose();
    }
}
