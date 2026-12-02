using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dnf.Data;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client
{
    /// <summary>联网进出副本控制器的运行阶段。</summary>
    public enum OnlineDungeonFlowPhase
    {
        Idle = 0,
        Entering = 1,
        InDungeon = 2,
        GivingUp = 3,
        StoppingCombatBeforeRelease = 4,
        ReleasingExclusive = 5,
        HoldingForSettlement = 6,
        SettlingExit = 7,
    }

    /// <summary>传给 <see cref="OnlineDungeonFlowController"/> 建房工厂的上下文。</summary>
    public sealed class OnlineDungeonRoomBuildContext
    {
        public OnlineDungeonRoomBuildContext(
            int dungeonId,
            string dungeonPath,
            int difficulty,
            StartMapNotice startMap,
            OnlineDungeonCombatRunner combatRunner)
        {
            DungeonId = dungeonId;
            DungeonPath = dungeonPath ?? throw new ArgumentNullException(nameof(dungeonPath));
            Difficulty = difficulty;
            StartMap = startMap ?? throw new ArgumentNullException(nameof(startMap));
            CombatRunner = combatRunner ?? throw new ArgumentNullException(nameof(combatRunner));
        }

        public int DungeonId { get; }
        public string DungeonPath { get; }
        public int Difficulty { get; }
        public StartMapNotice StartMap { get; }
        public OnlineDungeonCombatRunner CombatRunner { get; }
    }

    /// <summary>建房工厂的返回结局。</summary>
    public sealed class OnlineDungeonRoomBuildResult
    {
        private OnlineDungeonRoomBuildResult(bool succeeded, OnlineRoomStatus status, OnlineDungeonRoom room, HostedRoomRun run)
        {
            Succeeded = succeeded;
            Status = status;
            Room = room;
            Run = run;
        }

        public bool Succeeded { get; }
        public OnlineRoomStatus Status { get; }
        public OnlineDungeonRoom Room { get; }
        public HostedRoomRun Run { get; }

        public static OnlineDungeonRoomBuildResult Success(OnlineDungeonRoom room, HostedRoomRun run)
        {
            if (room == null)
            {
                throw new ArgumentNullException(nameof(room));
            }
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }
            return new OnlineDungeonRoomBuildResult(true, room.Status, room, run);
        }

        public static OnlineDungeonRoomBuildResult Failure(OnlineRoomStatus status, OnlineDungeonRoom room = null)
        {
            return new OnlineDungeonRoomBuildResult(false, status, room, null);
        }
    }

    /// <summary><see cref="OnlineDungeonFlowController"/> 的可调配置项。</summary>
    public sealed class OnlineDungeonFlowOptions
    {
        public TimeSpan? LoadingNoticeTimeout { get; set; }
        public TimeSpan? DungeonInfoTimeout { get; set; }
        public TimeSpan? StartMapTimeout { get; set; }
        public OnlineDungeonCombatOptions CombatOptions { get; set; }
        public double ReturnDelayMs { get; set; } = DungeonSession.SettlementDelayMs;
        public long TransientNoticeDurationMs { get; set; } = 4000;
        public int QuitWaitTimeoutMs { get; set; } = 500;
        public Action<string> Log { get; set; }
        public Action<string> NetLog { get; set; }
        public Action OnDisconnected { get; set; }

        /// <summary>
        /// 离开副本发了 1/45 却没等到回城判据、而服务端很可能仍把玩家放在副本里时的收场回调(S-1:未确认收场):
        /// 宿主应关掉联网连接(靠服务端的断线清理收拾副本态)、回登录页并提示。没设置时退回 <see cref="OnDisconnected"/>(同样关连接回登录页,只是提示是通用的断线文案)。
        /// </summary>
        public Action OnLeaveUnconfirmed { get; set; }

        /// <summary>
        /// "本端自己决定离开"(进图失败、起始房造不出、房间或战斗中止)发出 1/45 之后等回城判据的上限,缺省 5 秒。
        /// 系统菜单"放弃回城"仍用 <see cref="CombatOptions"/> 的 <see cref="OnlineDungeonCombatOptions.GiveUpTimeout"/>(缺省 15 秒)。
        /// </summary>
        public TimeSpan? LeaveShortWindow { get; set; }

        public Func<TownAreaInfo> CurrentArea { get; set; }
        public Func<int> HeroLevel { get; set; }
        public TownAtlas Atlas { get; set; }
        public TownPlace? ReturnPlace { get; set; }
        public IGlyphFonts Fonts { get; set; }

        /// <summary>
        /// 每局时限(S-2):从请求进图(离开 <see cref="OnlineDungeonFlowPhase.Idle"/>)起算,到点而这一局还在战斗阶段,就走统一离开入口
        /// (<c>reason=run-cap</c>)回城。null 或不为正 = 不限(缺省,手动游玩);时钟是 <see cref="OnlineDungeonFlowController.Poll"/> 的 nowMs,可注入。
        /// </summary>
        public TimeSpan? MaxDungeonDuration { get; set; }

        /// <summary>时限前多久在在线状态行出一次提示,缺省 60 秒;时限不超过它就不出提示。</summary>
        public TimeSpan RunCapHintLead { get; set; } = TimeSpan.FromSeconds(OnlineRunBounds.RunCapHintLeadSeconds);
    }

    /// <summary>
    /// 按真实选中的 <see cref="DungeonEntry.Path"/> 装配联网多房间与懒加载单房间兜底(r18-dungeonflow):
    /// 不在 <see cref="OnlineDungeonRoom.CreateRun"/> 之前提前跑 <c>PickRoomMap</c> 预检,保证多房间能走时不因单房预检误判。
    /// </summary>
    public static class OnlineDungeonRoomBuilder
    {
        /// <param name="combatJob">
        /// 按哪个职业的档案战斗(G-1,<see cref="JobCombatGate.Select"/> 的结果):缺省 <see cref="JobCombatGate.None"/> = 以前的鬼剑士路径,一字不变;
        /// 给了职业号(宿主开着 <c>-dnfjobcombat</c> 且联网主角是枪手系)就用这个职业的角色脚本、基础形象与近战普攻造每一间房;
        /// 读不出这个职业的基础外观(或造的时候出了意外)就写一行 <c>profile=off</c> 日志并退回以前的路径,不会让进副本失败。
        /// </param>
        /// <param name="calibrationLog">
        /// 校准日志(S-3 C(a)(b)),缺省 false(关,日志与以前逐字节一样):为 true 时,在 <paramref name="roomLog"/> 里多写一行
        /// <see cref="OnlineDungeonRoom.StartCalibrationLine"/>(起始格在不在候选迷宫里、起始地图号在不在本副本的地图池里)。纯观测,不改任何判定。
        /// </param>
        public static OnlineDungeonRoomBuildResult Build(
            OnlineDungeonRoomBuildContext context,
            DnfAssets assets,
            HeroProgress progress,
            int seed,
            bool damageOn,
            double returnDelayMs = DungeonSession.SettlementDelayMs,
            Action<string> roomLog = null,
            int combatJob = JobCombatGate.None,
            bool calibrationLog = false)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }
            if (assets == null)
            {
                return OnlineDungeonRoomBuildResult.Failure(OnlineRoomStatus.NoRoom);
            }

            DungeonRoomPool pool = DungeonRoomPool.ReadFor(assets, context.DungeonPath);
            string weaponPath = progress?.WeaponPath ?? DemoHero.StarterWeapon;
            var room = new OnlineDungeonRoom(context.CombatRunner);
            OnlineMultiRoomSetup multi = BuildMultiRoom(assets, context.DungeonPath, pool, progress, seed, damageOn, weaponPath, roomLog, combatJob);

            HostedRoomRun run = room.CreateRun(
                plan => CreateSingleRoomFallback(assets, pool, context.StartMap.MapId, weaponPath, seed, damageOn, progress, plan, roomLog, combatJob),
                returnDelayMs,
                multi);

            if (calibrationLog)
            {
                ushort? startMapId = context.StartMap.MapId;
                bool? mapInPool = startMapId.HasValue ? (bool?)(pool.ById(startMapId.Value) != null) : null;
                SafeLog(roomLog, OnlineDungeonRoom.StartCalibrationLine(room.Alignment, mapInPool, multi != null ? multi.Mazes.Count : 0, pool.Rooms.Count));
            }

            if (run == null || room.Status != OnlineRoomStatus.Ready)
            {
                return OnlineDungeonRoomBuildResult.Failure(room.Status, room);
            }
            // 联网枪手进副本换装的对账结果(G-1b):每次建房(一局)至多一行、只写起始房间,多房间后面各间不再写;没有职业外观链(没开关、鬼剑士、离线)时没有这一行
            SafeLog(roomLog, run.Room?.JobLookLogLine);
            // S-4:紧接着,对账里每件没画出来的时装、武器各写一行原因(event=lookwhy,只有部位与原因的枚举词与整数);没有跳过、外观链已失败、没有外观链时一行都不写
            SafeLogLines(roomLog, run.Room?.JobLookWhyLogLines);
            // S-7:再紧接着,"克隆时装"(容器自己没画出来的部位)每个部位一行(event=lookclone,号码解析结果的枚举词,不含号码);没有这样的部位、外观链已失败、没有外观链时一行都不写
            SafeLogLines(roomLog, run.Room?.JobLookCloneLogLines);
            return OnlineDungeonRoomBuildResult.Success(room, run);
        }

        private static RoomCombatSession CreateSingleRoomFallback(
            DnfAssets assets,
            DungeonRoomPool pool,
            ushort? mapId,
            string weaponPath,
            int seed,
            bool damageOn,
            HeroProgress progress,
            Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan,
            Action<string> roomLog,
            int combatJob)
        {
            string roomMap = OnlineDungeonRoom.PickRoomMap(pool.Rooms, mapId, path => CountRoomMonsters(assets, path), out _);
            if (roomMap == null)
            {
                SafeLog(roomLog, OnlineDungeonRoom.LogPrefix + " status=NoRoomMap rooms=" + pool.Rooms.Count + " fallback=select");
                return null;
            }
            if (combatJob != JobCombatGate.None)
            {
                RoomCombatSession jobSession = TryJobSession(
                    () => DemoCombat.CreateJobSession(assets, roomMap, combatJob, seed, damageOn, progress, plan), combatJob, roomLog);
                if (jobSession != null)
                {
                    return jobSession;
                }
            }
            return DemoCombat.CreateSession(assets, roomMap, weaponPath, seed, damageOn, progress, plan);
        }

        /// <summary>
        /// 按职业档案造一间房(G-1):读不出这个职业的基础外观(<paramref name="create"/> 返回 null)或造的时候出了意外,写一行 <c>profile=off</c> 日志、返回 null,
        /// 调用方退回以前的路径。不让一个职业的数据问题把"进副本"本身弄失败;日志里只有职业号与枚举词(异常只留类型名)。
        /// </summary>
        private static RoomCombatSession TryJobSession(Func<RoomCombatSession> create, int combatJob, Action<string> roomLog)
        {
            try
            {
                RoomCombatSession session = create();
                if (session == null)
                {
                    SafeLog(roomLog, JobCombatGate.DungeonLogLine(combatJob, false, "base_unavailable"));
                }
                return session;
            }
            catch (Exception e)
            {
                SafeLog(roomLog, JobCombatGate.DungeonLogLine(combatJob, false, "problem_" + e.GetType().Name));
                return null;
            }
        }

        private static OnlineMultiRoomSetup BuildMultiRoom(
            DnfAssets assets,
            string dungeonPath,
            DungeonRoomPool pool,
            HeroProgress progress,
            int seed,
            bool damageOn,
            string weaponPath,
            Action<string> roomLog,
            int combatJob)
        {
            try
            {
                ScriptLine[] doc = assets.ReadScript(dungeonPath);
                if (doc == null)
                {
                    return null;
                }
                var mazes = new List<DungeonMaze>();
                foreach (DungeonMaze maze in DungeonMaze.ParseAll(dungeonPath, doc))
                {
                    if (maze.QuestConnection < 0)
                    {
                        mazes.Add(maze);
                    }
                }
                if (mazes.Count == 0)
                {
                    return null;
                }
                return new OnlineMultiRoomSetup(
                    mazes,
                    (entry, plan) => CreateMultiRoomSession(assets, pool, progress, seed, damageOn, weaponPath, entry, plan, roomLog, combatJob))
                {
                    MapAllowsExits = (mapId, exits) => pool.ById(mapId)?.HasDirection(exits) ?? true,
                    IsBossMap = mapId => pool.ById(mapId)?.IsBoss ?? false,
                    Log = roomLog,
                };
            }
            catch (Exception e)
            {
                SafeLog(roomLog, OnlineDungeonRoom.LogPrefix + " multi failed exception=" + e.GetType().Name + " fallback=single");
                return null;
            }
        }

        private static RoomCombatSession CreateMultiRoomSession(
            DnfAssets assets,
            DungeonRoomPool pool,
            HeroProgress progress,
            int seed,
            bool damageOn,
            string weaponPath,
            OnlineRoomEntry entry,
            Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan,
            Action<string> roomLog,
            int combatJob)
        {
            string mapPath = OnlineDungeonRoom.PickEntryMap(pool.Rooms, entry.MapId, entry.Exits, entry.Monsters > 0, path => CountRoomMonsters(assets, path), out _);
            if (mapPath == null)
            {
                return null;
            }
            RoomMap map = RoomMap.Read(assets, mapPath);
            List<RoomGate> gates = DemoRoom.BuildGates(
                assets,
                map,
                entry.Maze.GateSet,
                side => OnlineDungeonRoom.GateKindAt(entry.Maze, entry.CellX, entry.CellY, side));
            DemoRoom.DefaultSpawn(map, out double x, out double y);
            if (combatJob != JobCombatGate.None)
            {
                RoomCombatSession jobSession = TryJobSession(
                    () => HostedRoomCombat.CreateJobSession(assets, map, gates, x, y, false, seed, damageOn, progress, plan, combatJob), combatJob, roomLog);
                if (jobSession != null)
                {
                    return jobSession;
                }
            }
            RoomSession room = DemoRoom.CreateRoom(assets, map, gates, DemoRoom.DefaultOutfit(assets, weaponPath), x, y, false);
            return HostedRoomCombat.CreateSession(assets, room, seed, damageOn, progress, plan);
        }

        private static int CountRoomMonsters(DnfAssets assets, string mapPath)
        {
            try
            {
                return RoomMap.Read(assets, mapPath).Monsters.Count;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static void SafeLog(Action<string> log, string line)
        {
            if (log == null || string.IsNullOrEmpty(line))
            {
                return;
            }
            try
            {
                log(line);
            }
            catch (Exception)
            {
            }
        }

        private static void SafeLogLines(Action<string> log, IReadOnlyList<string> lines)
        {
            if (lines == null)
            {
                return;
            }
            foreach (string line in lines)
            {
                SafeLog(log, line);
            }
        }
    }

    /// <summary>
    /// 在线副本流控制器(r18-dungeonflow):把 <see cref="DungeonSelectScreen"/>、<see cref="GameFlow"/> 与
    /// <see cref="OnlineClientSession"/> 的独占收包、进副本 5 步、多/单房间战斗、系统菜单放弃回城(1/45 → 0/23+0/24)、
    /// 结算 UI 交接(<see cref="SettlementStarted"/>)串成单一状态机,支持 Retry 多次重入与中途 Quit 安全收尾。
    /// </summary>
    public sealed class OnlineDungeonFlowController : IDisposable
    {
        private enum PendingExitKind
        {
            None = 0,
            EntryFailed = 1,
            RoomBuildFailed = 2,
            Settlement = 3,
            GiveUp = 4,
            CombatAbort = 5,
            RoomAbort = 6,
            Disconnected = 7,

            /// <summary>服务端先把玩家送回了城镇(战斗里本端没发 1/45 就看到完整回城串):本端不发 1/45,直接回城镇(S-1)。</summary>
            ServerReturn = 8,

            /// <summary>本端按上限自己决定离开(S-2:时限、击杀数、起始房清完):走统一离开过程,确认回城是预期内的结束(不记失败)。</summary>
            BoundedExit = 9,
        }

        private readonly IOnlineDungeonSessionPort _port;
        private readonly GameFlow _flow;
        private readonly OnlineDungeonSelectPolicy _policy;
        private readonly Func<OnlineDungeonRoomBuildContext, OnlineDungeonRoomBuildResult> _roomBuilder;
        private readonly OnlineDungeonFlowOptions _options;
        private readonly object _sync = new object();

        private OnlineDungeonFlowPhase _phase = OnlineDungeonFlowPhase.Idle;
        private int _seenPermissionVersion = -1;
        private bool _detachedFlow;
        private bool _disposed;
        private volatile bool _disconnected;
        private bool _disconnectNotified;

        // 当前局运行态
        private CancellationTokenSource _runCts;
        private DungeonEntry _activeEntry;
        private int _activeDungeonId;
        private string _activeDungeonPath;
        private int _activeDifficulty;
        private OnlineDungeonRunner _runner;
        private OnlineDungeonCombatRunner _combatRunner;
        private OnlineDungeonRoom _activeRoom;
        private HostedRoomRun _activeRun;

        private bool _exclusiveActive;
        private volatile bool _exclusiveReleased;
        private volatile bool _holdSettlementForMenu;
        private bool _entryFailedOnCmd15Or16Timeout;

        private Task<OnlineDungeonResult> _enterTask;
        private Task<OnlineDungeonCombatResult> _combatTask;
        private Task<bool> _releaseTask;

        // S-1 统一离开过程。
        // 信念:服务端是否把本用户放在副本里(见 ServerDungeonBelief),进图任务在后台线程里改它,主线程读,所以按 int 做 volatile 读写。
        private int _belief;

        // 离开计划(DungeonLeavePlan):本局只会有一次——已经有离开在途时,后来的触发并进去,不重发 1/45。
        // 没有计划(_leavePlanned 为 false)的收场走旧路径(取消、销毁、结算交接、进图任务自己出错),日志不带新字段。
        private bool _leavePlanned;
        private DungeonLeavePlan _leavePlan;
        private PendingExitKind _leaveFollowUp;     // 离开完成之后接哪个收场分支
        private bool _leaveConfirmed;               // 等到了回城判据,或服务端先把玩家送回了城镇
        private bool _leaveFallbackUsed;            // 战斗跑器没来得及发 1/45 就收场、改由"只离开"跑器补发过一次
        private OnlineDungeonCombatResult _leaveResult;
        private string _leaveReason;                // 覆盖 CombatAbort 收场日志里的 reason(沿用旧路径的词)
        private OnlineDungeonCombatRunner _leaveRunner;
        private Task<OnlineDungeonCombatResult> _leaveTask;

        private PendingExitKind _exitKind;
        private OnlineDungeonResult _pendingEntryResult;
        private OnlineDungeonCombatResult _pendingCombatResult;
        private HostedAbort _pendingRoomAbort;

        // 给 Town / Loading / Dungeon 叠层看的瞬态提示(Select 内提示直接放 Select.Notice)
        private DungeonSelectNotice _transientNotice;
        private DungeonSelectNotice _activeRunNotice;

        // M-08:"当前阶段不能放弃回城"是对哪个阶段说的。阶段一变(握手完了、结算选完、回了城镇)这句话就不成立,ActiveNotice 不再返回它
        private OnlineDungeonFlowPhase _giveUpHintPhase;

        // 最近一次 Poll 的时刻:RequestGiveUpDungeon 没有时间参数,瞬时提示的到期时刻从它起算(宿主每帧在流程轮询之前先轮询控制器,所以不会旧)
        private long _lastPollMs;

        // S-2 每局上限:这一局的计时起点(请求进图那一刻的最近轮询时刻)、时限提示是否已出过、本局被请求的有界收场
        private long _runStartMs;
        private bool _runCapHintShown;
        private DungeonBound _boundRequested;

        /// <summary>进副本结算就绪(且已完成 <c>LeaveExclusiveReceiveAsync</c> 恢复正常收发)后触发,供 <c>r18-settleui</c> 接手。</summary>
        public event Action<OnlineDungeonSettlementReady> SettlementStarted;

        public GameFlow Flow => _flow;
        public OnlineDungeonSelectPolicy Policy => _policy;
        public OnlineDungeonFlowPhase Phase => _phase;

        /// <summary>
        /// 联网会话是否已断开:收到过断线事件,或端口报告连接已关、会话已释放、帧层出错(与各阶段自己判断"断线"用的是同一个条件)。
        /// 宿主退出时据此决定不再等回城:连接都没了,放弃与回城选择都发不出去。
        /// </summary>
        public bool IsDisconnected => _disconnected || _port.IsDisconnected;

        /// <summary>
        /// 宿主眼里服务端"本用户在不在副本里"的信念(S-1;只由宿主自己的观察推出):发 1/15 的那一刻置 <see cref="ServerDungeonBelief.Maybe"/>,
        /// 收到 0/27 及之后(含 1/16 被拒)置 <see cref="ServerDungeonBelief.In"/>,被明确拒绝或确认回城后回 <see cref="ServerDungeonBelief.None"/>;每局进图从 None 起。
        /// </summary>
        internal ServerDungeonBelief Belief => (ServerDungeonBelief)Volatile.Read(ref _belief);

        /// <summary>
        /// 本局被请求的有界收场(S-2:时限到、击杀数到、起始房清完)。<see cref="RequestBoundedLeave"/> 被受理的那一刻置位,下一次请求进图时清零;
        /// 驱动器据此知道"本端正在按上限离开副本",不再往房间里推进战斗。
        /// </summary>
        internal DungeonBound RequestedBound => _boundRequested;

        /// <summary>
        /// 最近一次**确认回到城镇**的有界收场(S-2)。只有统一离开过程确认了回城才置位(未确认收场、断线都不置),下一次请求进图时清零;
        /// 驱动器在城镇里看到它非 None,就把这一局当作"预期内的结束"成功收场。
        /// </summary>
        internal DungeonBound LandedBound { get; private set; }

        /// <summary>
        /// 本局当前的离开计划(只读观察口,给测试核对控制器实际算出来的来源与等待窗口;没有离开在途时是 default)。
        /// 只在主线程(<see cref="BeginLeave"/> 所在线程)写,读也只在那里。
        /// </summary>
        internal DungeonLeavePlan LeavePlan => _leavePlan;

        private void SetBelief(ServerDungeonBelief belief)
        {
            Volatile.Write(ref _belief, (int)belief);
        }

        public int EnterExclusiveCount { get; private set; }
        public int LeaveExclusiveCount { get; private set; }

        /// <summary>
        /// 当前需要由宿主叠层渲染的进出副本提示(如 Loading 降级时的 Entering 提示、GivingUp 提示、返城后短暂提示)。
        /// 进行中的提示压过瞬时提示;"当前阶段不能放弃回城"(<see cref="DungeonSelectNoticeKind.GiveUpUnavailable"/>)只在它出现时所处的阶段里返回。
        /// </summary>
        public DungeonSelectNotice ActiveNotice
        {
            get
            {
                if (_activeRunNotice != null && _activeRunNotice.Kind != DungeonSelectNoticeKind.None)
                {
                    return _activeRunNotice;
                }
                if (_transientNotice != null && _transientNotice.Kind != DungeonSelectNoticeKind.None)
                {
                    if (_transientNotice.Kind == DungeonSelectNoticeKind.GiveUpUnavailable && _phase != _giveUpHintPhase)
                    {
                        return null;
                    }
                    if (_transientNotice.Kind == DungeonSelectNoticeKind.RunCapSoon && _phase != OnlineDungeonFlowPhase.InDungeon)
                    {
                        return null;   // S-2:"时限快到了"只在战斗阶段里有意义,离开或回了城镇就不再挂着
                    }
                    return _transientNotice;
                }
                return null;
            }
        }

        public static OnlineDungeonFlowController Create(
            OnlineClientSession session,
            DungeonPermissionSnapshot initialPermissions,
            GameFlow flow,
            OnlineDungeonSelectPolicy policy,
            Func<OnlineDungeonRoomBuildContext, OnlineDungeonRoomBuildResult> roomBuilder,
            OnlineDungeonFlowOptions options = null)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }
            if (policy == null)
            {
                throw new ArgumentNullException(nameof(policy));
            }
            OnlineDungeonPermissionAdapter.LoadSnapshot(policy.Table, initialPermissions);
            return new OnlineDungeonFlowController(new RealOnlineDungeonSessionPort(session), flow, policy, roomBuilder, options);
        }

        internal OnlineDungeonFlowController(
            IOnlineDungeonSessionPort port,
            GameFlow flow,
            OnlineDungeonSelectPolicy policy,
            Func<OnlineDungeonRoomBuildContext, OnlineDungeonRoomBuildResult> roomBuilder,
            OnlineDungeonFlowOptions options = null)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _policy = policy ?? throw new ArgumentNullException(nameof(policy));
            _roomBuilder = roomBuilder ?? throw new ArgumentNullException(nameof(roomBuilder));
            _options = options ?? new OnlineDungeonFlowOptions();

            _seenPermissionVersion = _policy.Table.Version;

            _port.FrameReceived += OnPortFrameReceived;
            _port.Disconnected += OnPortDisconnected;

            _flow.DifficultyLimit = _policy.DifficultyLimit;
            _flow.ConfigureSelect = ConfigureSelectScreen;
            _flow.OnlineStartDungeon = RequestEnterDungeon;
            _flow.OnlineGiveUpDungeon = RequestGiveUpDungeon;
            _flow.OnlineHoldDungeonExit = false;

            if (_flow.Stage == GameStage.DungeonSelect && _flow.Select != null)
            {
                ConfigureSelectScreen(_flow.Select);
            }
        }

        /// <summary>宿主每帧(推荐在 <see cref="GameFlow.Poll"/> 之前)调用一次:推进异步进图/战斗/放权/放弃收尾并同步许可更新。</summary>
        public void Poll(long nowMs)
        {
            if (_disposed)
            {
                return;
            }

            _lastPollMs = nowMs;
            if (_transientNotice != null && _transientNotice.ExpiresAtMs > 0 && nowMs >= _transientNotice.ExpiresAtMs)
            {
                _transientNotice = null;
            }

            SyncPermissionTableToSelect();

            switch (_phase)
            {
                case OnlineDungeonFlowPhase.Idle:
                    _activeRunNotice = null;
                    break;
                case OnlineDungeonFlowPhase.Entering:
                    PumpEntering(nowMs);
                    ShowConnectingNoticeAfterSplash();
                    break;
                case OnlineDungeonFlowPhase.InDungeon:
                    PumpInDungeon(nowMs);
                    CheckRunCap(nowMs);
                    break;
                case OnlineDungeonFlowPhase.GivingUp:
                    PumpGivingUp(nowMs);
                    break;
                case OnlineDungeonFlowPhase.StoppingCombatBeforeRelease:
                    PumpStoppingCombatBeforeRelease(nowMs);
                    break;
                case OnlineDungeonFlowPhase.ReleasingExclusive:
                    PumpReleasingExclusive(nowMs);
                    break;
                case OnlineDungeonFlowPhase.SettlingExit:
                    if (_flow.Stage != GameStage.Dungeon)
                    {
                        ClearRunState();
                        _phase = OnlineDungeonFlowPhase.Idle;
                    }
                    break;
                case OnlineDungeonFlowPhase.HoldingForSettlement:
                    if (_disconnected || _port.IsDisconnected)
                    {
                        ClearRunState();
                        _phase = OnlineDungeonFlowPhase.Idle;
                        TriggerDisconnectCleanup();
                    }
                    break;
            }

            if (_phase == OnlineDungeonFlowPhase.Idle && _disconnected && !_disconnectNotified && _flow.Stage != GameStage.CharacterSelect)
            {
                TriggerDisconnectCleanup();
            }
        }

        /// <summary>
        /// 系统菜单"放弃回城"在联网副本里直接触发的入口(同 <see cref="GameFlow.OnlineGiveUpDungeon"/>)。
        /// 只有 <see cref="OnlineDungeonFlowPhase.InDungeon"/> 才真放弃;其余阶段(进图握手、放弃中、放权、等结算、结算菜单)不动流程、
        /// 不发命令、不换阶段,只挂一条"当前阶段不能放弃回城"的短提示(M-08,<see cref="DungeonSelectNoticeKind.GiveUpUnavailable"/>)。
        /// </summary>
        public void RequestGiveUpDungeon()
        {
            if (_disposed)
            {
                return;
            }
            if (_phase != OnlineDungeonFlowPhase.InDungeon || _combatRunner == null)
            {
                ShowGiveUpUnavailableHint();
                return;
            }
            _activeRunNotice = new DungeonSelectNotice(DungeonSelectNoticeKind.GivingUp);
            BeginLeave(DungeonLeaveOrigin.UserGiveUp, PendingExitKind.GiveUp, null);
        }

        /// <summary>
        /// "放弃回城"被阶段挡下时给玩家一句交代(只改提示,不碰流程)。没有联网副本在跑(空闲)时没有"阶段"可言,不提示;
        /// 进行中的提示(请求进入、放弃中)照常压在上面,这条在它们之下,阶段一变就不再出现。
        /// </summary>
        private void ShowGiveUpUnavailableHint()
        {
            if (_phase == OnlineDungeonFlowPhase.Idle)
            {
                return;
            }
            SetTransientTownNotice(DungeonSelectNoticeKind.GiveUpUnavailable, _lastPollMs);
            _giveUpHintPhase = _phase;
        }

        /// <summary>
        /// 本端按上限自己决定离开副本的入口(S-2:时限到、击杀数到、起始房清完;驱动器与时限检查调它)。
        /// 只在战斗阶段(<see cref="OnlineDungeonFlowPhase.InDungeon"/>)且这一局还没有离开在途时受理:走统一离开入口
        /// (<see cref="BeginLeave"/>,来源 <see cref="DungeonLeaveOrigin.AutoAbort"/>、收场分支 <see cref="PendingExitKind.BoundedExit"/>),
        /// 发一次 1/45、有限时间等回城判据;确认回城是预期内的结束(<see cref="LandedBound"/>),等不到按"未确认收场"(关连接回登录页)。
        /// 受理返回 true;其它阶段、已有离开在途、<see cref="DungeonBound.None"/>、已销毁一律不动流程、不发命令,返回 false。
        /// </summary>
        internal bool RequestBoundedLeave(DungeonBound bound)
        {
            if (_disposed || bound == DungeonBound.None || _leavePlanned)
            {
                return false;
            }
            if (_phase != OnlineDungeonFlowPhase.InDungeon || _combatRunner == null)
            {
                return false;
            }
            _boundRequested = bound;
            _activeRunNotice = new DungeonSelectNotice(DungeonSelectNoticeKind.BoundedLeaving);
            BeginLeave(DungeonLeaveOrigin.AutoAbort, PendingExitKind.BoundedExit, null);
            return true;
        }

        /// <summary>
        /// 每局时限检查(S-2):战斗阶段里,从请求进图起算已到 <see cref="OnlineDungeonFlowOptions.MaxDungeonDuration"/> 就走有界离开(<see cref="DungeonBound.RunCap"/>);
        /// 没到但已进入"时限前 <see cref="OnlineDungeonFlowOptions.RunCapHintLead"/>"这一段(且时限比它长),这一局出一次提示。没设时限(缺省)什么都不做。
        /// </summary>
        private void CheckRunCap(long nowMs)
        {
            TimeSpan? cap = _options.MaxDungeonDuration;
            if (!cap.HasValue || cap.Value <= TimeSpan.Zero || _phase != OnlineDungeonFlowPhase.InDungeon || _leavePlanned)
            {
                return;
            }
            long capMs = (long)cap.Value.TotalMilliseconds;
            long elapsedMs = nowMs - _runStartMs;
            if (elapsedMs >= capMs)
            {
                RequestBoundedLeave(DungeonBound.RunCap);
                return;
            }
            long leadMs = (long)_options.RunCapHintLead.TotalMilliseconds;
            if (!_runCapHintShown && capMs > leadMs && elapsedMs >= capMs - leadMs)
            {
                _runCapHintShown = true;
                SetTransientTownNotice(DungeonSelectNoticeKind.RunCapSoon, nowMs);
            }
        }

        /// <summary>退出前中止正在跑的联网异步任务并有限等待收敛,防止无主异常或退出卡死。</summary>
        public void PrepareForQuit()
        {
            if (_disposed)
            {
                return;
            }
            DetachHandlers();
            CancelAndWaitBounded(_options.QuitWaitTimeoutMs);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            DetachHandlers();
            CancelAndWaitBounded(_options.QuitWaitTimeoutMs);
            ClearRunState();
            // 释放之后 Poll 直接返回,瞬时提示的到期检查再也不会跑;不在这里清掉,ActiveNotice 会一直返回这条过期提示。
            _transientNotice = null;
            _phase = OnlineDungeonFlowPhase.Idle;
        }

        private void DetachHandlers()
        {
            if (!_detachedFlow)
            {
                _detachedFlow = true;
                _port.FrameReceived -= OnPortFrameReceived;
                _port.Disconnected -= OnPortDisconnected;
                if (_flow.OnlineStartDungeon == (Action<DungeonEntry, int>)RequestEnterDungeon)
                {
                    _flow.OnlineStartDungeon = null;
                }
                if (_flow.OnlineGiveUpDungeon == (Action)RequestGiveUpDungeon)
                {
                    _flow.OnlineGiveUpDungeon = null;
                }
                if (_flow.ConfigureSelect == (Action<DungeonSelectScreen>)ConfigureSelectScreen)
                {
                    _flow.ConfigureSelect = null;
                }
                _flow.OnlineHoldDungeonExit = false;
            }
        }

        private void ConfigureSelectScreen(DungeonSelectScreen screen)
        {
            if (screen == null)
            {
                return;
            }
            screen.EntryStatus = _policy.EntryStatus;
            screen.EntryDisplayName = _policy.EntryDisplayName;
            screen.RegionDisplayName = _policy.RegionDisplayName;
            if (_options.Fonts != null)
            {
                screen.Fonts = _options.Fonts;
            }
            screen.RefreshDifficulty();
        }

        private void SyncPermissionTableToSelect()
        {
            int version = _policy.Table.Version;
            if (version == _seenPermissionVersion)
            {
                return;
            }
            _seenPermissionVersion = version;
            if (_flow.Stage == GameStage.DungeonSelect && _flow.Select != null)
            {
                _flow.Select.RefreshDifficulty();
            }
        }

        private void RequestEnterDungeon(DungeonEntry entry, int difficulty)
        {
            if (_disposed || entry == null || _phase != OnlineDungeonFlowPhase.Idle)
            {
                return;
            }

            DungeonEntryStatus status = _policy.EntryStatus(entry);
            int maxDiff = _policy.DifficultyLimit(entry);
            int clampedDiff = Math.Max(0, Math.Min(difficulty, Math.Min(maxDiff, DungeonSelectScreen.MaxDifficultyIndex)));

            if (status.Disabled)
            {
                WriteLog(OnlineDungeonLog.Select("blocked", clampedDiff, maxDiff, status.Kind.ToString()));
                // 不分阶段一律走失败回退:重建选择屏(Outcome 清零、忙标志与提示清掉),停在原条目与夹紧后的难度上。
                // 以前在选择屏上只就地清忙标志:Select.Outcome 仍是 Enter,GameFlow.PollSelect 每帧又把同一次确认交给这里,
                // 选择屏上的上下键、难度键、Esc 都因"已经有结果"而不响应(整屏冻住),日志每帧刷一行 blocked
                _flow.FailOnlineDungeonStart(entry, clampedDiff, null, "select blocked " + status.Kind);
                return;
            }

            if (_disconnected || _port.IsDisconnected)
            {
                WriteLog(OnlineDungeonLog.Fail("Disconnected", "PreEnter"));
                TriggerDisconnectCleanup();
                return;
            }

            int dungeonId = _policy.ResolveDungeonId(entry);
            if (dungeonId < 0 || dungeonId > ushort.MaxValue)
            {
                WriteLog(OnlineDungeonLog.Fail("MissingDungeonId", "ResolveId"));
                _flow.FailOnlineDungeonStart(
                    entry,
                    clampedDiff,
                    new DungeonSelectNotice(DungeonSelectNoticeKind.Failed, null),
                    "online missing id");
                return;
            }

            TownAreaInfo area = _options.CurrentArea?.Invoke();
            int heroLevel = _options.HeroLevel?.Invoke() ?? 1;
            bool isEntranceArea = OnlineTownAreaRules.IsDungeonEntranceArea(area, heroLevel);
            string areaKindToken = area != null ? area.Kind.ToString() : "unknown";

            WriteLog(OnlineDungeonLog.Select("enter", clampedDiff, maxDiff));
            WriteLog(OnlineDungeonLog.Enter(areaKindToken, isEntranceArea, clampedDiff));

            ClearRunState();
            _activeEntry = entry;
            _activeDungeonId = dungeonId;
            _activeDungeonPath = entry.Path;
            _activeDifficulty = clampedDiff;
            _exclusiveActive = false;
            _exclusiveReleased = false;
            _holdSettlementForMenu = false;
            _entryFailedOnCmd15Or16Timeout = false;
            _transientNotice = null;
            _runStartMs = _lastPollMs;               // S-2:每局时限从请求进图这一刻起算
            _runCapHintShown = false;
            _boundRequested = DungeonBound.None;
            LandedBound = DungeonBound.None;
            _activeRunNotice = new DungeonSelectNotice(DungeonSelectNoticeKind.Entering);
            _runCts = new CancellationTokenSource();
            _phase = OnlineDungeonFlowPhase.Entering;

            _flow.BeginOnlineDungeonLoading(entry, clampedDiff, "online enter");
            if (_flow.Stage == GameStage.Loading)
            {
                _activeRunNotice = null;   // Loading 阶段自带整屏过渡画,无需重复叠提示
            }

            CancellationToken token = _runCts.Token;
            _enterTask = EnterAndStartCombatAsync(dungeonId, clampedDiff, token);
        }

        private async Task<OnlineDungeonResult> EnterAndStartCombatAsync(int dungeonId, int difficulty, CancellationToken ct)
        {
            await _port.EnterExclusiveReceiveAsync(ct).ConfigureAwait(false);
            lock (_sync)
            {
                _exclusiveActive = true;
                EnterExclusiveCount++;
            }

            OnlineDungeonRunner runner = _port.CreateDungeonRunner();
            _runner = runner;
            OnlineDungeonCombatRunner combatRunner = runner.UseCombat(CloneCombatOptions(_options.CombatOptions));
            _combatRunner = combatRunner;

            // 1/15 马上发出:从这一刻起服务端可能已把用户放进副本(超时分不出"没收到处理"与"受理了但回包丢了"),先置 Maybe;
            // 有了结果再按结果改(明确拒绝或根本没发出去回 None,收到 0/27 及之后是 In)。进图任务抛异常时停在 Maybe(保守)。
            SetBelief(ServerDungeonBelief.Maybe);
            OnlineDungeonResult entryResult = await runner.EnterAsync(
                dungeonId,
                difficulty,
                _options.NetLog,
                ct,
                _options.LoadingNoticeTimeout,
                _options.DungeonInfoTimeout,
                _options.StartMapTimeout).ConfigureAwait(false);
            SetBelief(BeliefAfterEntry(entryResult));

            if (entryResult != null && entryResult.Entered && entryResult.StartMap != null && !ct.IsCancellationRequested)
            {
                _combatTask = combatRunner.RunAsync(entryResult.StartMap, _options.NetLog, ct);
            }
            return entryResult;
        }

        /// <summary>
        /// 进副本有整屏加载画面时:加载画面停够了(<see cref="SplashScreen.Finished"/>)、握手还没出结果(这一帧仍在进入阶段),
        /// 叠一条"正在连接副本…"(M-03,慢握手时别让玩家对着静止的过场图干等;没有取消入口)。画面还在放的时候不叠——
        /// 过场本身就是过渡(<c>A_dungeon_load_screen_replaces_the_entering_notice_instead_of_stacking_on_it</c> 保护的就是这一点)。
        /// 握手有了结果之后这条提示随之作废:成功路径把 <c>_activeRunNotice</c> 清掉,失败路径用失败提示换掉它,收尾时 <see cref="ClearRunState"/> 清空。
        /// </summary>
        private void ShowConnectingNoticeAfterSplash()
        {
            if (_phase != OnlineDungeonFlowPhase.Entering || _activeRunNotice != null)
            {
                return;
            }
            SplashScreen splash = _flow.Splash;   // 只有 Loading 阶段才有(GameFlow.Switch 换到别的阶段时把它置空)
            if (splash != null && splash.Finished)
            {
                _activeRunNotice = new DungeonSelectNotice(DungeonSelectNoticeKind.Connecting);
            }
        }

        private void PumpEntering(long nowMs)
        {
            if (_enterTask == null || !_enterTask.IsCompleted)
            {
                return;
            }

            OnlineDungeonResult entryResult = null;
            bool canceled = _enterTask.IsCanceled;
            Exception fault = _enterTask.IsFaulted ? _enterTask.Exception?.GetBaseException() : null;
            if (!canceled && fault == null)
            {
                entryResult = _enterTask.Result;
            }

            if (fault != null || canceled || entryResult == null)
            {
                WriteLog(OnlineDungeonLog.Fail(canceled ? "Cancelled" : (fault != null ? fault.GetType().Name : "NullResult"), "Enter"));
                BeginReleaseOrFinish(
                    PendingExitKind.EntryFailed,
                    entryResult,
                    new DungeonSelectNotice(canceled ? DungeonSelectNoticeKind.Failed : DungeonSelectNoticeKind.Disconnected));
                return;
            }

            if (!entryResult.Entered || entryResult.StartMap == null)
            {
                HandleEntryRejectedOrFailed(entryResult);
                return;
            }

            if (_combatRunner == null || _combatRunner.Machine == null)
            {
                WriteLog(OnlineDungeonLog.Fail("CombatNotReady", "Machine"));
                _activeRunNotice = new DungeonSelectNotice(DungeonSelectNoticeKind.RoomFailed);
                BeginLeave(DungeonLeaveOrigin.AutoAbort, PendingExitKind.RoomBuildFailed, entryResult);
                return;
            }

            OnlineDungeonRoomBuildResult build;
            try
            {
                var ctx = new OnlineDungeonRoomBuildContext(
                    _activeDungeonId,
                    _activeDungeonPath,
                    _activeDifficulty,
                    entryResult.StartMap,
                    _combatRunner);
                build = _roomBuilder(ctx);
            }
            catch (Exception e)
            {
                WriteLog(OnlineDungeonLog.Fail("RoomBuildException", e.GetType().Name));
                build = OnlineDungeonRoomBuildResult.Failure(OnlineRoomStatus.NoRoom);
            }

            if (build == null || !build.Succeeded || build.Room == null || build.Run == null || build.Room.Status != OnlineRoomStatus.Ready)
            {
                OnlineRoomStatus status = build?.Status ?? OnlineRoomStatus.NoRoom;
                WriteLog(OnlineDungeonLog.Room(status.ToString(), build?.Room?.MultiRoom ?? false, build?.Room?.Spawned ?? 0, build?.Room?.Expected ?? 0));
                WriteLog(OnlineDungeonLog.Fail("RoomBuildFailed", status.ToString()));
                _activeRoom = build?.Room;
                _activeRun = build?.Run;
                _activeRunNotice = null;   // 握手已经有了结果(只是房间没建成):"正在连接副本…"不再成立,别让它在停战斗、放权期间一直挂着;选择屏重开时带 RoomFailed
                BeginLeave(DungeonLeaveOrigin.AutoAbort, PendingExitKind.RoomBuildFailed, entryResult);
                return;
            }

            _activeRoom = build.Room;
            _activeRun = build.Run;
            _activeRoom.CanFinish = () => _exclusiveReleased && !_holdSettlementForMenu;

            WriteLog(OnlineDungeonLog.Room(
                _activeRoom.Status.ToString(),
                _activeRoom.MultiRoom,
                _activeRoom.Spawned,
                _activeRoom.Expected,
                _activeRun.RoomsEntered));

            _activeRunNotice = null;
            _phase = OnlineDungeonFlowPhase.InDungeon;
            _flow.CompleteOnlineDungeonStart(_activeDungeonPath, _activeDifficulty, _activeRun, "online enter");
        }

        private void HandleEntryRejectedOrFailed(OnlineDungeonResult entryResult)
        {
            string step = entryResult.Stage.ToString();
            string reason = entryResult.Failure.ToString();
            WriteLog(OnlineDungeonLog.Fail(reason, step, entryResult.RejectionCode));

            DungeonSelectNotice notice;
            PendingExitKind kind = PendingExitKind.EntryFailed;
            if (entryResult.Failure == OnlineDungeonFailure.Rejected)
            {
                if (entryResult.RejectedPacketId == OnlineDungeonEntry.SelectDungeonPacketId)
                {
                    // CMD 16 拒绝才把该副本在本局内标成不可进入;CMD 15 拒绝绝不灰显。
                    _policy.Table.MarkServerRejected(_activeDungeonId, entryResult.RejectionCode);
                    _seenPermissionVersion = _policy.Table.Version;
                }
                notice = new DungeonSelectNotice(DungeonSelectNoticeKind.Rejected);
            }
            else if (entryResult.Failure == OnlineDungeonFailure.Timeout)
            {
                _entryFailedOnCmd15Or16Timeout = true;
                notice = new DungeonSelectNotice(DungeonSelectNoticeKind.Timeout);
            }
            else if (entryResult.Failure == OnlineDungeonFailure.ConnectionClosed || entryResult.Failure == OnlineDungeonFailure.FramingFault)
            {
                kind = PendingExitKind.Disconnected;
                notice = new DungeonSelectNotice(DungeonSelectNoticeKind.Disconnected);
            }
            else
            {
                notice = new DungeonSelectNotice(DungeonSelectNoticeKind.Failed);
            }

            _pendingEntryResult = entryResult;
            if (kind == PendingExitKind.Disconnected)
            {
                BeginReleaseOrFinish(kind, entryResult, notice);
                return;
            }

            // 进图失败(被拒、超时、通知不成形……):本端决定回选图,走统一离开过程。
            // 服务端到底有没有把用户放进副本由信念说了算(1/15 被明确拒绝或没发出去 → None,不发 1/45;超时 → Maybe;1/16 被拒 → In)。
            _activeRunNotice = notice;
            BeginLeave(DungeonLeaveOrigin.AutoAbort, kind, entryResult);
        }

        /// <summary>
        /// 进图结果对应的信念:收到过 0/27 及之后(含进图成功)是 In;1/15 被明确拒绝、命令根本没发出去是 None;
        /// 其余(超时、连接断了、帧层出错、0/27 来了却读不成形)分不清服务端有没有受理,停在 Maybe。
        /// </summary>
        private static ServerDungeonBelief BeliefAfterEntry(OnlineDungeonResult result)
        {
            if (result == null)
            {
                return ServerDungeonBelief.Maybe;
            }
            if (result.Entered || result.LoadingNoticePayload != null)
            {
                return ServerDungeonBelief.In;
            }
            switch (result.Failure)
            {
                case OnlineDungeonFailure.BadRequest:
                case OnlineDungeonFailure.SendFailed:   // 没收到 0/27 就发送失败 = 1/15 的帧编不出来,什么都没发
                case OnlineDungeonFailure.Rejected:     // 没收到 0/27 就被拒 = 服务端明确拒绝了 1/15
                    return ServerDungeonBelief.None;
                default:
                    return ServerDungeonBelief.Maybe;
            }
        }

        private void PumpInDungeon(long nowMs)
        {
            if (_combatTask != null && _combatTask.IsCompleted)
            {
                OnlineDungeonCombatResult combatResult = ExtractCombatResult(_combatTask);
                _pendingCombatResult = combatResult;
                if (combatResult != null && combatResult.Outcome == OnlineDungeonCombatOutcome.ReturnReady)
                {
                    TransitionToRelease(PendingExitKind.Settlement);
                    return;
                }
                if (combatResult != null && combatResult.Outcome == OnlineDungeonCombatOutcome.GaveUp)
                {
                    TransitionToRelease(PendingExitKind.GiveUp);
                    return;
                }
                if (IsDisconnectCombatOutcome(combatResult))
                {
                    TransitionToRelease(PendingExitKind.Disconnected);
                    return;
                }
                if (combatResult != null && combatResult.Outcome == OnlineDungeonCombatOutcome.ServerReturned)
                {
                    // 服务端先把玩家送回了城镇:本端没发过 1/45,也不用发,直接回城镇
                    TransitionToRelease(PendingExitKind.ServerReturn);
                    return;
                }
                if (IsSettlementTimeoutHandoff(combatResult))
                {
                    // 结算通知等不到:交给结算 UI 展示超时提示与"返回城镇"(离开由结算菜单里的 1/75 或兜底负责),这里不另发 1/45
                    TransitionToRelease(PendingExitKind.CombatAbort);
                    return;
                }
                BeginLeave(DungeonLeaveOrigin.AutoAbort, PendingExitKind.CombatAbort, null);
                return;
            }

            if (_activeRun != null && _activeRun.Failed)
            {
                _pendingRoomAbort = _activeRun.Aborted ? _activeRun.AbortReason : HostedAbort.None;
                if (!_activeRun.Aborted)
                {
                    _leaveReason = "Cancelled";   // 沿用旧路径写进日志的词(旧路径是先取消战斗再收场,战斗的结局就是 Cancelled)
                }
                BeginLeave(
                    DungeonLeaveOrigin.AutoAbort,
                    _activeRun.Aborted ? PendingExitKind.RoomAbort : PendingExitKind.CombatAbort,
                    null);
                return;
            }

            if (_disconnected || _port.IsDisconnected)
            {
                CancelRunCts();
                TransitionToStopCombatThenRelease(PendingExitKind.Disconnected, null);
            }
        }

        /// <summary>结算阶段的通知超时且有结算 UI 订阅、会话还活着:这类收场不是"本端决定离开",交给结算 UI(见 <see cref="PumpReleasingExclusive"/> 的 CombatAbort 分支)。</summary>
        private bool IsSettlementTimeoutHandoff(OnlineDungeonCombatResult combat)
        {
            return SettlementStarted != null
                && combat != null
                && combat.Outcome == OnlineDungeonCombatOutcome.Timeout
                && combat.Phase == OnlineCombatPhase.Settling
                && !_disconnected
                && !_port.IsDisconnected;
        }

        /// <summary>
        /// 所有"本端决定离开副本"的路径(玩家放弃、进图失败、起始房造不出、房间或战斗中止)共用的入口(S-1):
        /// 先按 <see cref="DungeonLeavePlan"/> 决定发不发 1/45、等多久、等不到怎么收场,再走同一条"发 1/45 → 有限等待回城判据 → 落点"的链
        /// (战斗跑器还活着就让它发,没起或已收场就补一个只离开的跑器)。已经有离开在途时,后来的触发并进去,不重发。
        /// </summary>
        /// <param name="origin">来源(决定等待窗口)。</param>
        /// <param name="followUp">离开完成之后接哪个收场分支(日志与落点由它决定)。</param>
        /// <param name="entryResult">进图失败时的进图结果(其余为 null)。</param>
        private void BeginLeave(DungeonLeaveOrigin origin, PendingExitKind followUp, OnlineDungeonResult entryResult)
        {
            if (_leavePlanned)
            {
                return;
            }

            CancellationTokenSource cts = _runCts;
            if (cts == null || cts.IsCancellationRequested)
            {
                // 这一局已经在收尾(取消、销毁):不是"本端决定离开",走旧的收尾路径,不发命令
                CancelRunCts();
                TransitionToStopCombatThenRelease(followUp, entryResult);
                return;
            }

            // 战斗跑器已经因连接问题(对端关闭、切帧出错、发送被拒)收了场,连接就当断了:不再往一条已经坏掉的连接上发 1/45
            bool alive = !_disconnected && !_port.IsDisconnected && !CombatEndedByDisconnect();
            TimeSpan userWindow = _options.CombatOptions != null ? _options.CombatOptions.GiveUpTimeout : DungeonLeaveWindows.DefaultUserGiveUp;
            TimeSpan shortWindow = _options.LeaveShortWindow ?? DungeonLeaveWindows.DefaultShort;
            DungeonLeavePlan plan = DungeonLeavePlan.Decide(Belief, alive, origin, new DungeonLeaveWindows(userWindow, shortWindow));

            _leavePlanned = true;
            _leavePlan = plan;
            _leaveFollowUp = followUp;
            _leaveConfirmed = false;
            _pendingEntryResult = entryResult;

            if (!plan.Sends)
            {
                // 连接已断(任何信念)或信念为 None:一条命令都不发,走既有的收尾路径(断线收场 / 直接落点)
                CancelRunCts();
                TransitionToStopCombatThenRelease(
                    plan.Action == DungeonLeaveAction.DisconnectEnding && origin == DungeonLeaveOrigin.UserGiveUp ? PendingExitKind.Disconnected : followUp,
                    entryResult);
                return;
            }

            _phase = OnlineDungeonFlowPhase.GivingUp;
            if (_combatTask != null && !_combatTask.IsCompleted && _combatRunner != null)
            {
                if (origin == DungeonLeaveOrigin.UserGiveUp)
                {
                    _combatRunner.PostGiveUp();   // 窗口就是跑器选项里的放弃上限,与 plan.Window 同值
                }
                else
                {
                    _combatRunner.PostGiveUp(plan.Window);
                }
                return;
            }
            StartLeaveOnlyRun(plan.Window);
        }

        /// <summary>
        /// 起一个只离开的战斗跑器(进图失败、或战斗跑器在发 1/45 之前就自己收场了):复用战斗跑器同一份"发一次 1/45、回心跳、等回城判据、窗口到点"的循环,不另写第二份。
        /// 调用方保证这一局此前一条 1/45 也没发过(绝不重发)。
        /// </summary>
        private void StartLeaveOnlyRun(TimeSpan window)
        {
            CancellationTokenSource cts = _runCts;
            if (cts == null || cts.IsCancellationRequested)
            {
                _leaveConfirmed = false;
                TransitionToRelease(_leaveFollowUp);
                return;
            }

            try
            {
                OnlineDungeonCombatOptions options = CloneCombatOptions(_options.CombatOptions);
                options.OverallTimeout = null;
                options.StopOnServerReturn = false;
                OnlineDungeonCombatRunner leave = _port.CreateDungeonRunner().UseCombat(options);
                _leaveRunner = leave;
                _leaveTask = leave.RunLeaveOnlyAsync(window, _options.NetLog, cts.Token);
            }
            catch (Exception e)
            {
                // 连只离开的跑器都造不出来(会话已释放之类):按断线收场
                WriteLog(OnlineDungeonLog.Fail("LeaveRunnerFault", e.GetType().Name));
                TransitionToRelease(PendingExitKind.Disconnected);
            }
        }

        private void PumpGivingUp(long nowMs)
        {
            Task<OnlineDungeonCombatResult> waiting = _leaveTask ?? _combatTask;
            if (waiting == null || !waiting.IsCompleted)
            {
                if (_disconnected || _port.IsDisconnected)
                {
                    CancelRunCts();
                    TransitionToStopCombatThenRelease(PendingExitKind.Disconnected, null);
                }
                return;
            }

            OnlineDungeonCombatResult result = ExtractCombatResult(waiting);
            if (_leaveTask == null && (!_leavePlanned || _leavePlan.Origin == DungeonLeaveOrigin.UserGiveUp))
            {
                _pendingCombatResult = result;   // 玩家放弃:沿用旧口径,战斗跑器自己的结局就是这一局的结局
            }
            _leaveResult = result;
            if (IsDisconnectCombatOutcome(result))
            {
                TransitionToRelease(PendingExitKind.Disconnected);
                return;
            }

            bool confirmed = result != null
                && (result.Outcome == OnlineDungeonCombatOutcome.GaveUp || result.Outcome == OnlineDungeonCombatOutcome.ServerReturned);
            if (!confirmed
                && _leavePlanned && _leavePlan.Sends
                && _leaveTask == null && !_leaveFallbackUsed
                && !GiveUpWasSent(result))
            {
                // 战斗跑器在发出 1/45 之前就自己收场了(自己超时、读到结算……):补一个只离开的跑器把 1/45 发出去。
                // 此前一条 1/45 也没发过(GiveUpSent 事件为证),所以不会重发。
                _leaveFallbackUsed = true;
                StartLeaveOnlyRun(_leavePlan.Window);
                return;
            }

            _leaveConfirmed = confirmed;
            TransitionToRelease(_leavePlanned ? _leaveFollowUp : PendingExitKind.GiveUp);
        }

        private bool CombatEndedByDisconnect()
        {
            return _combatTask != null
                && _combatTask.IsCompleted
                && IsDisconnectCombatOutcome(ExtractCombatResult(_combatTask));
        }

        /// <summary>这个战斗结果里是否发出过 1/45(<see cref="OnlineCombatEventKind.GiveUpSent"/> 事件)。</summary>
        private static bool GiveUpWasSent(OnlineDungeonCombatResult result)
        {
            if (result == null || result.Events == null)
            {
                return false;
            }
            for (int i = 0; i < result.Events.Count; i++)
            {
                if (result.Events[i].Kind == OnlineCombatEventKind.GiveUpSent)
                {
                    return true;
                }
            }
            return false;
        }

        private bool CombatWorkPending()
        {
            return (_combatTask != null && !_combatTask.IsCompleted)
                || (_leaveTask != null && !_leaveTask.IsCompleted);
        }

        private void PumpStoppingCombatBeforeRelease(long nowMs)
        {
            if (!CombatWorkPending())
            {
                if (_combatTask != null && _pendingCombatResult == null)
                {
                    _pendingCombatResult = ExtractCombatResult(_combatTask);
                }
                TransitionToRelease(_exitKind);
            }
        }

        private void PumpReleasingExclusive(long nowMs)
        {
            if (_releaseTask != null && !_releaseTask.IsCompleted)
            {
                return;
            }

            bool releasedOk = _releaseTask == null || (!_releaseTask.IsFaulted && !_releaseTask.IsCanceled && _releaseTask.Result);
            PendingExitKind kind = _exitKind;

            switch (kind)
            {
                case PendingExitKind.EntryFailed:
                {
                    DungeonEntry entry = _activeEntry;
                    int diff = _activeDifficulty;
                    DungeonSelectNotice notice = _activeRunNotice ?? new DungeonSelectNotice(
                        _entryFailedOnCmd15Or16Timeout ? DungeonSelectNoticeKind.Timeout : DungeonSelectNoticeKind.Failed);
                    DungeonLeaveEnding ending = LeaveEnding();
                    if (_leavePlanned && _leavePlan.Sends)
                    {
                        // 进图失败本来只有一行 fail;发过 1/45 的才补一行离开记录(没发过的——被明确拒绝、命令没发出去、连接已断——日志一字不变)
                        string failure = _pendingEntryResult != null ? _pendingEntryResult.Failure.ToString() : "EntryFailed";
                        WriteLog(OnlineDungeonLog.Leave(failure, 0, 0, 0, null, null, LeaveConfirmedField, LeaveBeliefField));
                    }
                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else if (ending == DungeonLeaveEnding.Unconfirmed)
                    {
                        TriggerLeaveUnconfirmed();
                    }
                    else
                    {
                        _flow.FailOnlineDungeonStart(entry, diff, notice, "online enter failed");
                    }
                    break;
                }

                case PendingExitKind.RoomBuildFailed:
                {
                    DungeonEntry entry = _activeEntry;
                    int diff = _activeDifficulty;
                    DungeonLeaveEnding ending = LeaveEnding();
                    if (_leavePlanned && _leavePlan.Sends)
                    {
                        WriteLog(OnlineDungeonLog.Leave("RoomBuildFailed", 0, 0, 0, null, null, LeaveConfirmedField, LeaveBeliefField));
                    }
                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else if (ending == DungeonLeaveEnding.Unconfirmed)
                    {
                        TriggerLeaveUnconfirmed();
                    }
                    else
                    {
                        _flow.FailOnlineDungeonStart(
                            entry,
                            diff,
                            new DungeonSelectNotice(DungeonSelectNoticeKind.RoomFailed),
                            "online room build failed");
                    }
                    break;
                }

                case PendingExitKind.GiveUp:
                {
                    OnlineDungeonCombatResult combat = _leaveResult ?? _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);
                    string reason = combat != null ? combat.Outcome.ToString() : "GiveUp";
                    DungeonLeaveEnding ending = LeaveEnding();
                    WriteLog(OnlineDungeonLog.Leave(reason, reported, dropped, rooms, null, null, LeaveConfirmedField, LeaveBeliefField));
                    if (ending != DungeonLeaveEnding.Unconfirmed)
                    {
                        WriteLog(OnlineDungeonLog.ReturnArea(ClassifyReturnArea(combat?.UserArea, combat?.AreaUsers)));
                    }
                    bool timedOut = combat != null && combat.Outcome == OnlineDungeonCombatOutcome.Timeout;

                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else if (ending == DungeonLeaveEnding.Unconfirmed)
                    {
                        // 发了 1/45 却没等到回城判据,而服务端很可能仍把玩家放在副本里:不在本地假装已回城,关连接、回登录页
                        TriggerLeaveUnconfirmed();
                    }
                    else
                    {
                        if (timedOut)
                        {
                            SetTransientTownNotice(DungeonSelectNoticeKind.Timeout, nowMs);
                        }
                        _flow.CompleteOnlineGiveUp("online giveup");
                    }
                    break;
                }

                case PendingExitKind.CombatAbort:
                case PendingExitKind.RoomAbort:
                {
                    OnlineDungeonCombatResult combat = _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);

                    // 结算通知超时(Settling 阶段 SettlementTimeout 到点):若有结算 UI 订阅且会话未断,交给结算 UI 展示超时提示与"返回城镇"。
                    if (kind == PendingExitKind.CombatAbort
                        && !_leavePlanned
                        && releasedOk && !_disconnected && !_port.IsDisconnected
                        && SettlementStarted != null
                        && combat != null
                        && combat.Outcome == OnlineDungeonCombatOutcome.Timeout
                        && combat.Phase == OnlineCombatPhase.Settling)
                    {
                        OnlineDungeonSettlementData timeoutData = OnlineDungeonSettlementMapper.Map(
                            _activeDungeonId,
                            _activeDungeonPath,
                            _activeDifficulty,
                            reported,
                            dropped,
                            rooms,
                            combat,
                            isTimedOut: true);

                        WriteLog(OnlineDungeonLog.Leave(
                            "SettlementTimeout",
                            reported,
                            dropped,
                            rooms,
                            timeoutData.ResultParseState.ToString(),
                            timeoutData.RewardParseState.ToString()));

                        _exclusiveReleased = true;
                        _activeRunNotice = null;

                        var timeoutReady = new OnlineDungeonSettlementReady(timeoutData, _port.RawSession, CompleteSettlementChoice);
                        try
                        {
                            SettlementStarted?.Invoke(timeoutReady);
                        }
                        catch (Exception e)
                        {
                            WriteLog(OnlineDungeonLog.Fail("SettlementHandlerFault", e.GetType().Name));
                        }

                        if (timeoutReady.HoldForMenu)
                        {
                            _holdSettlementForMenu = true;
                            _flow.OnlineHoldDungeonExit = true;
                            _phase = OnlineDungeonFlowPhase.HoldingForSettlement;
                            break;
                        }
                    }

                    string reason = kind == PendingExitKind.RoomAbort
                        ? _pendingRoomAbort.ToString()
                        : (_leaveReason ?? (combat != null ? combat.Outcome.ToString() : "Aborted"));
                    DungeonLeaveEnding ending = LeaveEnding();
                    WriteLog(OnlineDungeonLog.Leave(reason, reported, dropped, rooms, null, null, LeaveConfirmedField, LeaveBeliefField));
                    WriteLog(OnlineDungeonLog.Fail(reason, "Combat"));
                    DungeonSelectNoticeKind kindNotice = combat != null && combat.Outcome == OnlineDungeonCombatOutcome.Timeout
                        ? DungeonSelectNoticeKind.Timeout
                        : DungeonSelectNoticeKind.Aborted;

                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else if (ending == DungeonLeaveEnding.Unconfirmed)
                    {
                        TriggerLeaveUnconfirmed();
                    }
                    else
                    {
                        SetTransientTownNotice(kindNotice, nowMs);
                        _flow.CompleteOnlineDungeonAbort("online abort " + reason);
                    }
                    break;
                }

                case PendingExitKind.ServerReturn:
                {
                    // 服务端先把玩家送回了城镇(战斗里本端没发 1/45 就看到完整回城串):不发 1/45,直接回城镇。
                    // 这不是失败(没有 fail 行),也不是本端的决定,所以不走离开计划;信念记的是"服务端先前把玩家放在副本里"。
                    OnlineDungeonCombatResult combat = _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);
                    WriteLog(OnlineDungeonLog.Leave(
                        "ServerKicked",
                        reported,
                        dropped,
                        rooms,
                        null,
                        null,
                        DungeonLeaveTokens.ConfirmedTrue,
                        DungeonLeaveTokens.Belief(Belief)));
                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else
                    {
                        SetTransientTownNotice(DungeonSelectNoticeKind.Aborted, nowMs);
                        _flow.CompleteOnlineDungeonAbort("online abort ServerKicked");
                    }
                    break;
                }

                case PendingExitKind.BoundedExit:
                {
                    // S-2 有界收场(时限 / 击杀数 / 起始房清完):本端按上限自己决定离开,走统一离开过程(来源 AutoAbort)。
                    // 确认回城 = 预期内的结束:回城镇、记一次"放弃"(不记失败)、没有 fail 行、城镇里挂一条信息语气的"已达上限"提示;
                    // 等不到回城判据 = 未确认收场(关连接回登录页),与别的离开路径一样,不在本地假装已回城。
                    OnlineDungeonCombatResult combat = _leaveResult ?? _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);
                    DungeonBound bound = _boundRequested;
                    string boundToken = OnlineRunBounds.Token(bound);
                    DungeonLeaveEnding ending = LeaveEnding();
                    WriteLog(OnlineDungeonLog.Leave(boundToken, reported, dropped, rooms, null, null, LeaveConfirmedField, LeaveBeliefField));

                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        TriggerDisconnectCleanup();
                    }
                    else if (ending == DungeonLeaveEnding.Unconfirmed)
                    {
                        TriggerLeaveUnconfirmed();
                    }
                    else
                    {
                        LandedBound = bound;
                        SetTransientTownNotice(DungeonSelectNoticeKind.BoundedReturned, nowMs);
                        _flow.CompleteOnlineGiveUp("online bounded " + boundToken);
                    }
                    break;
                }

                case PendingExitKind.Disconnected:
                {
                    OnlineDungeonCombatResult combat = _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);
                    // 连接已断:没发(或发了也没法等)1/45,confirmed 一律是 na;belief 记断线那一刻宿主认为服务端的状态
                    WriteLog(OnlineDungeonLog.Leave(
                        "Disconnected",
                        reported,
                        dropped,
                        rooms,
                        null,
                        null,
                        DungeonLeaveTokens.ConfirmedNotApplicable,
                        DungeonLeaveTokens.Belief(Belief)));
                    WriteLog(OnlineDungeonLog.Fail("Disconnected", "Session"));
                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    TriggerDisconnectCleanup();
                    break;
                }

                case PendingExitKind.Settlement:
                {
                    if (!releasedOk || _disconnected || _port.IsDisconnected)
                    {
                        ClearRunState();
                        _phase = OnlineDungeonFlowPhase.Idle;
                        TriggerDisconnectCleanup();
                        return;
                    }

                    OnlineDungeonCombatResult combat = _pendingCombatResult;
                    int reported = _activeRun?.Reported ?? combat?.Sent ?? 0;
                    int dropped = _activeRun?.Dropped ?? combat?.Refused ?? 0;
                    int rooms = _activeRun?.RoomsEntered ?? (combat != null ? combat.Room + 1 : 1);
                    OnlineDungeonSettlementData data = OnlineDungeonSettlementMapper.Map(
                        _activeDungeonId,
                        _activeDungeonPath,
                        _activeDifficulty,
                        reported,
                        dropped,
                        rooms,
                        combat);

                    WriteLog(OnlineDungeonLog.Leave(
                        "ReturnReady",
                        reported,
                        dropped,
                        rooms,
                        data.ResultParseState.ToString(),
                        data.RewardParseState.ToString()));

                    // 只在 LeaveExclusiveReceiveAsync 已完成之后才放行 CanFinish 与触发 SettlementStarted。
                    _exclusiveReleased = true;
                    _activeRunNotice = null;

                    var ready = new OnlineDungeonSettlementReady(data, _port.RawSession, CompleteSettlementChoice);
                    try
                    {
                        SettlementStarted?.Invoke(ready);
                    }
                    catch (Exception e)
                    {
                        WriteLog(OnlineDungeonLog.Fail("SettlementHandlerFault", e.GetType().Name));
                    }

                    if (ready.HoldForMenu)
                    {
                        _holdSettlementForMenu = true;
                        _flow.OnlineHoldDungeonExit = true;
                        _phase = OnlineDungeonFlowPhase.HoldingForSettlement;
                    }
                    else
                    {
                        _holdSettlementForMenu = false;
                        _flow.OnlineHoldDungeonExit = false;
                        _phase = OnlineDungeonFlowPhase.SettlingExit;
                    }
                    break;
                }

                default:
                    ClearRunState();
                    _phase = OnlineDungeonFlowPhase.Idle;
                    break;
            }
        }

        private void CompleteSettlementChoice(SettlementChoice choice)
        {
            if (_disposed)
            {
                return;
            }
            if (_phase != OnlineDungeonFlowPhase.HoldingForSettlement && _phase != OnlineDungeonFlowPhase.SettlingExit)
            {
                return;
            }
            ClearRunState();
            _phase = OnlineDungeonFlowPhase.Idle;
            _flow.CompleteOnlineSettlement(choice, "online settlement " + choice);
        }

        private void BeginReleaseOrFinish(PendingExitKind exitKind, OnlineDungeonResult entryResult, DungeonSelectNotice notice)
        {
            _pendingEntryResult = entryResult;
            _activeRunNotice = notice;
            TransitionToRelease(exitKind);
        }

        private void TransitionToStopCombatThenRelease(PendingExitKind exitKind, OnlineDungeonResult entryResult)
        {
            _exitKind = exitKind;
            _pendingEntryResult = entryResult;
            if (_combatTask != null && !_combatTask.IsCompleted)
            {
                _phase = OnlineDungeonFlowPhase.StoppingCombatBeforeRelease;
            }
            else
            {
                TransitionToRelease(exitKind);
            }
        }

        private void TransitionToRelease(PendingExitKind exitKind)
        {
            _exitKind = exitKind;
            _phase = OnlineDungeonFlowPhase.ReleasingExclusive;
            bool needRelease;
            lock (_sync)
            {
                needRelease = _exclusiveActive;
            }
            _releaseTask = needRelease ? ReleaseExclusiveAsync() : Task.FromResult(true);
        }

        private async Task<bool> ReleaseExclusiveAsync()
        {
            try
            {
                await _port.LeaveExclusiveReceiveAsync(CancellationToken.None).ConfigureAwait(false);
                lock (_sync)
                {
                    _exclusiveActive = false;
                    LeaveExclusiveCount++;
                }
                return true;
            }
            catch (ObjectDisposedException)
            {
                lock (_sync)
                {
                    _exclusiveActive = false;
                }
                return false;
            }
            catch (InvalidOperationException)
            {
                lock (_sync)
                {
                    _exclusiveActive = false;
                }
                return false;
            }
            catch (Exception e)
            {
                WriteLog(OnlineDungeonLog.Fail("LeaveExclusiveFault", e.GetType().Name));
                lock (_sync)
                {
                    _exclusiveActive = false;
                }
                return false;
            }
        }

        private string ClassifyReturnArea(UserAreaNotice userArea, AreaUsersNotice areaUsers)
        {
            return ClassifyReturnArea(userArea, areaUsers, _options.ReturnPlace, _options.Atlas);
        }

        /// <summary>
        /// 放弃回城之后核对"服务端把玩家放回的区域"是不是期望的返回位置(S-3 D3;纯函数,日志只写 <c>match</c>、<c>mismatch</c>、<c>unknown</c> 三种)。
        /// "实际所在"取法:先看 0/23(用户自己的区域快照,<paramref name="userArea"/>);真服放弃之后不推 0/23(R-4、R-5 的观察:回城串是 0/9、0/24、0/3、0/36、0/2),
        /// 没有它时改用 0/24(区内用户通知,<paramref name="areaUsers"/>)头部的村/区——这样真服上这一行也能当 B7"本地城镇/区域号 = 服务端村/区号"恒等映射的免费核对。
        /// 两种信号同时在时以 0/23 为准(与此前一致,0/24 不参与)。
        /// <c>unknown</c> 只在没有可比的信息时出现:两种信号都没有(没见到、或载荷读不下来)、没有配置返回位置、返回位置映射不成服务端编号;
        /// 有信息而对不上是 <c>mismatch</c>,两者分得开。期望的服务端编号取法不变:有图册时走 <see cref="OnlineTownAreaRules.TryMapToServerArea"/>(恒等映射,要求该区域在图册里登记过),
        /// 没有图册时要求城镇号与区域号各自在 0 到 255 之间(越界不截断成 byte 去碰巧对上,一律 unknown)。
        /// </summary>
        internal static string ClassifyReturnArea(UserAreaNotice userArea, AreaUsersNotice areaUsers, TownPlace? returnPlace, TownAtlas atlas)
        {
            byte actualVillage;
            byte actualArea;
            if (userArea != null)
            {
                actualVillage = userArea.Village;
                actualArea = userArea.Area;
            }
            else if (areaUsers != null)
            {
                actualVillage = areaUsers.Village;
                actualArea = areaUsers.Area;
            }
            else
            {
                return "unknown";
            }
            if (!returnPlace.HasValue)
            {
                return "unknown";
            }
            TownPlace expected = returnPlace.Value;
            if (atlas != null)
            {
                if (!OnlineTownAreaRules.TryMapToServerArea(atlas, expected, out byte village, out byte area))
                {
                    return "unknown";
                }
                return actualVillage == village && actualArea == area ? "match" : "mismatch";
            }
            if (expected.Town < 0 || expected.Town > byte.MaxValue || expected.Area < 0 || expected.Area > byte.MaxValue)
            {
                return "unknown";
            }
            return actualVillage == (byte)expected.Town && actualArea == (byte)expected.Area ? "match" : "mismatch";
        }

        private void SetTransientTownNotice(DungeonSelectNoticeKind kind, long nowMs)
        {
            long duration = _options.TransientNoticeDurationMs > 0 ? _options.TransientNoticeDurationMs : 4000;
            _transientNotice = new DungeonSelectNotice(kind, null, nowMs + duration);
        }

        private void TriggerDisconnectCleanup()
        {
            if (_disconnectNotified)
            {
                return;
            }
            _disconnectNotified = true;
            _activeRunNotice = null;
            _flow.OnlineHoldDungeonExit = false;
            _options.OnDisconnected?.Invoke();
        }

        /// <summary>
        /// 未确认收场:发了 1/45 却没等到回城判据,服务端很可能仍把玩家放在副本里。不在本地假装已回城,通知宿主关连接、回登录页并提示
        /// (<see cref="OnlineDungeonFlowOptions.OnLeaveUnconfirmed"/>,没设置时退回 <see cref="OnlineDungeonFlowOptions.OnDisconnected"/>);
        /// 与断线收场共用"只通知一次"的标志,不会再重复通知。
        /// </summary>
        private void TriggerLeaveUnconfirmed()
        {
            if (_disconnectNotified)
            {
                return;
            }
            _disconnectNotified = true;
            _activeRunNotice = null;
            _flow.OnlineHoldDungeonExit = false;
            Action callback = _options.OnLeaveUnconfirmed ?? _options.OnDisconnected;
            callback?.Invoke();
        }

        // 离开日志行的 confirmed / belief 字段与收场判定:只有走过离开计划的收场才有(旧路径的收尾不带这两个字段)
        private string LeaveConfirmedField => _leavePlanned ? _leavePlan.ConfirmedToken(_leaveConfirmed) : null;

        private string LeaveBeliefField => _leavePlanned ? DungeonLeaveTokens.Belief(_leavePlan.Belief) : null;

        private DungeonLeaveEnding LeaveEnding()
        {
            return _leavePlanned ? _leavePlan.Resolve(_leaveConfirmed) : DungeonLeaveEnding.Land;
        }

        private void ClearRunState()
        {
            CancelRunCts();
            if (_activeRoom != null)
            {
                _activeRoom.CanFinish = null;
            }
            _flow.OnlineHoldDungeonExit = false;
            _activeEntry = null;
            _activeDungeonId = 0;
            _activeDungeonPath = null;
            _activeDifficulty = 0;
            _runner = null;
            _combatRunner = null;
            _activeRoom = null;
            _activeRun = null;
            _enterTask = null;
            _combatTask = null;
            _releaseTask = null;
            _exclusiveReleased = false;
            _holdSettlementForMenu = false;
            _entryFailedOnCmd15Or16Timeout = false;
            _exitKind = PendingExitKind.None;
            _pendingEntryResult = null;
            _pendingCombatResult = null;
            _pendingRoomAbort = HostedAbort.None;
            _activeRunNotice = null;

            // 这一局结束(回了城镇、回了选图屏或交给了结算):服务端不会再把用户放在这局的副本里;离开过程的状态一并清零
            SetBelief(ServerDungeonBelief.None);
            _leavePlanned = false;
            _leavePlan = default;
            _leaveFollowUp = PendingExitKind.None;
            _leaveConfirmed = false;
            _leaveFallbackUsed = false;
            _leaveResult = null;
            _leaveReason = null;
            _leaveRunner = null;
            _leaveTask = null;
        }

        private void CancelRunCts()
        {
            CancellationTokenSource cts = _runCts;
            _runCts = null;
            if (cts == null)
            {
                return;
            }
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        private void CancelAndWaitBounded(int timeoutMs)
        {
            CancelRunCts();
            var pending = new List<Task>(4);
            if (_enterTask != null)
            {
                ObserveFaulted(_enterTask);
                pending.Add(_enterTask);
            }
            if (_combatTask != null)
            {
                ObserveFaulted(_combatTask);
                pending.Add(_combatTask);
            }
            if (_leaveTask != null)
            {
                ObserveFaulted(_leaveTask);
                pending.Add(_leaveTask);
            }
            if (_releaseTask != null)
            {
                ObserveFaulted(_releaseTask);
                pending.Add(_releaseTask);
            }
            if (pending.Count == 0 || timeoutMs <= 0)
            {
                return;
            }
            try
            {
                Task.WhenAll(pending).Wait(timeoutMs);
            }
            catch (Exception)
            {
            }
        }

        private static void ObserveFaulted(Task task)
        {
            if (task == null)
            {
                return;
            }
            if (task.IsCompleted)
            {
                _ = task.Exception;
                return;
            }
            task.ContinueWith(
                t => { _ = t.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private void OnPortFrameReceived(PacketClass packetClass, int packetId, byte[] payload)
        {
            if (_disposed)
            {
                return;
            }
            if (packetClass != PacketClass.Noti || packetId != DungeonPermissionParser.PacketId)
            {
                return;
            }
            OnlineDungeonPermissionAdapter.TryApplyNotificationPayload(_policy.Table, payload, out bool parsed);
            WriteLog(OnlineDungeonLog.PermissionUpdate(_policy.Table.EntryCount, parsed ? 0 : 1));
        }

        private void OnPortDisconnected(OnlineDisconnectReason reason)
        {
            _disconnected = true;
            WriteLog(OnlineDungeonLog.Fail("Disconnected", reason.ToString()));
        }

        private static OnlineDungeonCombatOptions CloneCombatOptions(OnlineDungeonCombatOptions src)
        {
            if (src == null)
            {
                return new OnlineDungeonCombatOptions();
            }
            return new OnlineDungeonCombatOptions
            {
                PollInterval = src.PollInterval,
                SettlementTimeout = src.SettlementTimeout,
                OverallTimeout = src.OverallTimeout,
                KillPayload = src.KillPayload,
                SettlementPayload = src.SettlementPayload,
                MovePayload = src.MovePayload,
                LoadedPayload = src.LoadedPayload,
                AcknowledgeRoomLoaded = src.AcknowledgeRoomLoaded,
                AcknowledgeStartRoomLoaded = src.AcknowledgeStartRoomLoaded,
                MaxMoveRefusalsPerRoom = src.MaxMoveRefusalsPerRoom,
                RoomHandshakeTimeout = src.RoomHandshakeTimeout,
                GiveUpTimeout = src.GiveUpTimeout,
                StopOnServerReturn = src.StopOnServerReturn,
                OnEvent = src.OnEvent,
                CalibrationLog = src.CalibrationLog,
            };
        }

        private static OnlineDungeonCombatResult ExtractCombatResult(Task<OnlineDungeonCombatResult> task)
        {
            if (task == null || !task.IsCompleted || task.IsCanceled || task.IsFaulted)
            {
                _ = task?.Exception;
                return null;
            }
            return task.Result;
        }

        private static bool IsDisconnectCombatOutcome(OnlineDungeonCombatResult result)
        {
            if (result == null)
            {
                return false;
            }
            return result.Outcome == OnlineDungeonCombatOutcome.ConnectionClosed
                || result.Outcome == OnlineDungeonCombatOutcome.FramingFault
                || result.Outcome == OnlineDungeonCombatOutcome.SendFailed;
        }

        private void WriteLog(string line)
        {
            Action<string> log = _options.Log;
            if (log == null || string.IsNullOrEmpty(line))
            {
                return;
            }
            try
            {
                log(line);
            }
            catch (Exception)
            {
            }
        }
    }
}
