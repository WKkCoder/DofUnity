namespace Dnf.NetFake;

/// <summary>
/// 严格模式的开关与参数。默认关闭:关闭时假游戏频道服的行为与线上字节和严格模式出现之前逐字节一致(有基线摘要测试钉着)。
/// 打开之后,假服务端在这几件事上更像真服(依据见各规则的注释与台账 E-300、E-306、E-364、E-365、E-369、E-408、E-420、E-422):
/// 用户状态机与静默忽略、放弃回城的应答序列、副本装载超时踢出、换房的拒绝码与断线、重复登录互踢、保活踢线。
/// </summary>
public sealed class FakeStrictOptions
{
    /// <summary>环境变量名:取值为 <c>1</c> 时命令行入口等同于带 <c>--strict</c>(让 <c>online-e2e-mac.sh --dry</c> 不改脚本就能开)。</summary>
    public const string EnvironmentVariableName = "DNF_NETFAKE_STRICT";

    /// <summary>总开关。</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 装载超时(默认 120 秒):副本开局与每次成功换房之后起一个定时器,到点还没收到装载完成命令(1/40)就把成员踢出副本。
    /// 依据 E-408(静态读码、没有实测被踢);"到点怎么踢"的具体回包是猜测,见 <see cref="FakeStrictRules"/> 的说明。
    /// </summary>
    public TimeSpan LoadTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>保活间隔(默认 300 秒,E-306、E-420):登录成功后每到点发一次 0/0;连续 3 次没收到 1/0 回应,下一次到点发 0/199(原因 8)并断线。</summary>
    public TimeSpan KeepaliveInterval { get; set; } = TimeSpan.FromSeconds(300);

    /// <summary>定时器来源;null 用真实时钟。测试注入 <see cref="FakeManualScheduler"/> 手动拨表。</summary>
    public IFakeScheduler Scheduler { get; set; }

    /// <summary>
    /// 脱敏单行日志的去处(只含事件名与状态编号,形如 <c>DNF_NETFAKE strict event=give_up from=5 state=3</c>;不含账号、地址、端口);
    /// null 不输出(日志行仍会记在服务端对象里,供测试读取)。
    /// </summary>
    public Action<string> Log { get; set; }

    /// <summary>迷宫宽(格);缺省取剧本里房间格坐标的包围盒(最大 X 加 1)。真服的迷宫宽高假服拿不到,这是猜测(E-408 也说联网层拿不到)。</summary>
    public int? MazeWidth { get; set; }

    /// <summary>迷宫高(格);缺省取剧本里房间格坐标的包围盒(最大 Y 加 1)。</summary>
    public int? MazeHeight { get; set; }

    /// <summary>
    /// 1/75 专用拒绝旋钮(默认 null = 不拒绝;只在严格模式生效)。设了之后,假服收到结算菜单命令 1/75 就不处理:用户状态不变、不推回城信号,
    /// 只回真服形状的 3 字节失败应答 <c>[0, 错误码, 命令]</c>(命令回显客户端发的那一个;依据 T-J 审计 G-9:真服的 1/75 失败回复是这个形状)。
    /// 通用拒绝旋钮 <see cref="FakeChannelScenario.RejectedCommands"/> 对 1/75 只回 2 字节 <c>[0, 码]</c>,宿主的 <c>TryParseEplpReply</c> 要 3 字节所以不认,触不到真正的拒绝(审计 L-25)。
    /// </summary>
    public byte? EplpRejectCode { get; set; }

    /// <summary>
    /// "扣住回城串"旋钮(默认 false;只在严格模式生效)。设了之后,假服照常受理回城类命令(1/45 放弃回城;执行类 1/75),用户状态照常回到城镇(3),
    /// 1/75 的成功应答也照常回,但<b>不推回城通知</b>(1/45 的 0/9、0/24、0/3、0/36、0/2 序列;1/75 之后的 0/2 或 0/23 加 0/24)——
    /// 模拟"服务端处理了、宿主却等不到回城串"(审计 L-26)。事件日志记 <c>return_withheld</c>。
    /// </summary>
    public bool WithholdReturnString { get; set; }

    /// <summary>"翻牌等待"的严格缺省(毫秒):真服首次完整联网跑(R-12)里,1/74 回包之后约 3.9 秒翻牌才结束,取整到 4000。</summary>
    public const int DefaultCardRevealMs = 4000;

    /// <summary>
    /// "翻牌等待"旋钮(毫秒;缺省 <see cref="DefaultCardRevealMs"/>;只在严格模式生效;0 = 不等,保持这个旋钮出现之前的行为)。
    /// 依据:真服首次完整联网跑(R-12,2026-12-02)的读数——选牌 1/74 发出后 49 毫秒到的结算菜单命令 1/75,服务端<b>完全不理</b>
    /// (不回包、不改状态、不推回城信号);1/74 回包之后约 3.9 秒,服务端才推出翻牌结束的两条 0/14 与一条 0/260 通知。
    /// "翻牌结束之后 1/75 被受理"是按 E-421 读码的 4 秒翻牌定时器推断的,真服上还没有实测。
    /// 设了(&gt;0)之后,严格假服收到 1/74 就起一个定时器,到点之前到的 1/75 被静默忽略(事件 <c>eplp_ignored_early</c>),到点之后照旧受理;
    /// 定时器挂着时再来的 1/74 不重起(先到的算);离开副本(放弃回城、结算回城、被踢)与连接收尾都会取消它。
    /// <b>没收到过 1/74 就到的 1/75</b>(无翻牌资格、客户端不发 1/74 的路径)不受影响,照旧立即受理——真服在这条路径上另有 30 秒级的计时器,假服不模拟。
    /// 假服<b>不</b>回 1/74 的应答、也不推翻牌结束的那三条通知:真服那几帧只读到帧长(1/74 应答整帧 47 字节),内容没有读通,不照形状造。
    /// </summary>
    public int CardRevealMs { get; set; } = DefaultCardRevealMs;

    /// <summary>环境变量取值是否表示"开"(只认 <c>1</c>)。</summary>
    public static bool IsEnabledByEnvironmentValue(string value)
    {
        return value == "1";
    }
}

/// <summary>
/// 用户状态编号(台账 E-364、E-420、E-422 里服务端的用户状态值)。假服只用编号:真服里 0xa、0xc、0xd 各是什么状态没读通,
/// 这里只记"它们被放弃回城接受"这一事实,不起名字。
/// </summary>
public static class FakeUserState
{
    /// <summary>刚连上、还没登录成功(假服自己加的起点;真服的连接状态机另算,E-301)。</summary>
    public const int Connected = 0;

    /// <summary>选角(登录成功之后、选角成功之前)。</summary>
    public const int CharacterSelect = 2;

    /// <summary>城镇。</summary>
    public const int Town = 3;

    /// <summary>战斗场态(开始游戏受理之后;副本里)。</summary>
    public const int BattleField = 5;

    /// <summary>0xa:放弃回城接受的状态之一。</summary>
    public const int State0A = 0x0a;

    /// <summary>0xc:放弃回城接受的状态之一。</summary>
    public const int State0C = 0x0c;

    /// <summary>0xd(13):选副本与放弃回城接受的状态之一。</summary>
    public const int State0D = 0x0d;
}

/// <summary>换房判定的结论。</summary>
public enum FakeMoveVerdict
{
    /// <summary>放行:没有 48 回包,回新房间的起始地图通知。</summary>
    Success = 0,

    /// <summary>拒绝:回类 1、包号 48,载荷 <c>[0, 错误码]</c>。</summary>
    Reject,

    /// <summary>断线:分发器读包或越界检查不过,服务端直接断开。</summary>
    Disconnect,
}

/// <summary>一次换房判定的结果。</summary>
public readonly struct FakeMoveDecision
{
    public FakeMoveDecision(FakeMoveVerdict verdict, byte code, int targetIndex)
    {
        Verdict = verdict;
        Code = code;
        TargetIndex = targetIndex;
    }

    public FakeMoveVerdict Verdict { get; }

    /// <summary>拒绝时的错误码;其余为 0。</summary>
    public byte Code { get; }

    /// <summary>放行时目标房间在剧本房间表里的下标;其余为 -1。</summary>
    public int TargetIndex { get; }
}

/// <summary>
/// 严格模式的纯规则(不碰网络、不碰时钟,只做"状态与输入到结论"的判定),状态机表和换房判定表都能直接单测。
/// 数字都对着台账手写成字面量,不引用产品里的常量:产品常量要是错了,假服不跟着错。
/// </summary>
public static class FakeStrictRules
{
    /// <summary>开始游戏 1/15。</summary>
    public const ushort StartGame = 15;

    /// <summary>选副本 1/16。</summary>
    public const ushort SelectDungeon = 16;

    /// <summary>换区 1/38。</summary>
    public const ushort SetUserArea = 38;

    /// <summary>放弃回城 1/45。</summary>
    public const ushort GiveUp = 45;

    /// <summary>
    /// 副本通知 0/27、0/28、0/29(含换房之后的 0/29)的载荷读完所有字段之后,真服帧里恒剩的字节数。
    /// 依据:T-L 离线核对 4.(c)(d)——11 份真服 0/29、同批的 0/27 与 0/28 解析完"各恒剩 4 字节"(直连帧的包尾校验);
    /// 换房之后的 0/29 没有真服样本,按同形处理是推测。严格模式的假服在这三类通知的载荷末尾补同样的 4 个字节(内容取全零占位,真服内容未知,是猜测),
    /// 让宿主日志 <c>RoomEntered … tail=</c>(剩余字节数减去健康基线 4)在假服上也是 0(默认模式的字节不变,剩 0 字节,日志是 <c>tail=-4</c>)。
    /// </summary>
    public const int NoticeTailBytes = 4;

    /// <summary>换房命令的载荷长度(E-408:恰好 43 字节,读不满分发器断线)。</summary>
    public const int MoveRoomPayloadLength = 43;

    /// <summary>目标格坐标的上限(E-408:必须在 0 到 0x31)。</summary>
    public const int MaxMoveCell = 0x31;

    /// <summary>拒绝码 19:队伍状态不对或副本已通关(E-408)。</summary>
    public const byte MoveRefusedPartyState = 19;

    /// <summary>拒绝码 20:当前房间还有待清的怪(E-408)。</summary>
    public const byte MoveRefusedRoomNotCleared = 20;

    /// <summary>拒绝码 1:目标格越界(E-408)。假服的读法:目标在迷宫包围盒之内、但那一格没有房间。</summary>
    public const byte MoveRefusedOutOfRange = 1;

    /// <summary>拒绝码 18:已在目标格(E-408)。</summary>
    public const byte MoveRefusedSameCell = 18;

    /// <summary>拒绝码 21:目标格不是当前格的上下左右相邻格(E-408)。</summary>
    public const byte MoveRefusedNotAdjacent = 21;

    /// <summary>保活:连续没回应的 0/0 次数上限(E-306:计数小于 3 就发一次并加 1,不小于 3 就断开)。</summary>
    public const int KeepaliveMissLimit = 3;

    /// <summary>保活踢线的 0/199 原因(E-306、E-420、E-422)。</summary>
    public const int KeepaliveKickReason = 8;

    /// <summary>重复登录时新旧两个连接各收到的 1/1 失败码(E-300)。</summary>
    public const byte DuplicateLoginCode = 0x12;

    /// <summary>重复登录:旧连接的断开原因(E-300)。</summary>
    public const int DuplicateOldReason = 0x0c;

    /// <summary>重复登录:新连接的断开原因(E-300)。</summary>
    public const int DuplicateNewReason = 2;

    /// <summary>换房读包或越界检查不过时的断开原因:取 E-365 实测 14 字节换房那次回帧里的断连信号码 10(越界这一类的原因码是猜测)。</summary>
    public const int DispatcherDisconnectReason = 10;

    /// <summary>
    /// 命令在当前用户状态下是否放行(规则 1)。只有四条命令受状态门限制,其余命令一律放行:
    /// 1/15 只在城镇(3);1/16 只在 5 或 13;1/38 只在城镇(3);1/45 只在 5、0xa、0xc、0xd。
    /// 不放行的命令由假服静默忽略(不回包、不断线)。依据 E-364、E-365、E-420、E-422。
    /// </summary>
    public static bool IsAllowed(int userState, ushort packetId)
    {
        switch (packetId)
        {
            case StartGame:
                return userState == FakeUserState.Town;
            case SelectDungeon:
                return userState == FakeUserState.BattleField || userState == FakeUserState.State0D;
            case SetUserArea:
                return userState == FakeUserState.Town;
            case GiveUp:
                return userState == FakeUserState.BattleField
                    || userState == FakeUserState.State0A
                    || userState == FakeUserState.State0C
                    || userState == FakeUserState.State0D;
            default:
                return true;
        }
    }

    /// <summary>放行之后用户状态怎么变:1/15 受理后进战斗场态(5);1/45 受理后回城镇(3);其余不变。</summary>
    public static int NextState(int userState, ushort packetId)
    {
        switch (packetId)
        {
            case StartGame:
                return FakeUserState.BattleField;
            case GiveUp:
                return FakeUserState.Town;
            default:
                return userState;
        }
    }

    /// <summary>
    /// 换房判定(规则 4,依据 E-369、E-408)。检查顺序:
    /// 载荷不足 43 字节断线;目标 X、Y(有符号字节)不在 0 到 0x31、或不小于迷宫宽高断线(分发器读包阶段);
    /// 然后按 E-408 列出的次序回拒绝码:19(队伍状态不对或副本已通关)、20(当前房间还有怪)、1(目标格没有房间)、18(已在目标格)、
    /// 21(不是上下左右相邻);都过了放行。拒绝码之间的先后次序按台账列出的次序取,台账没明说,是猜测。
    /// </summary>
    /// <param name="payloadLength">收到的载荷长度(会话加密补零之后;真服读的也是补零后的缓冲区)。</param>
    /// <param name="targetX">目标格 X(载荷偏移 0 的有符号字节)。</param>
    /// <param name="targetY">目标格 Y(载荷偏移 1 的有符号字节)。</param>
    /// <param name="partyActive">用户在副本里(状态 5 或 13 且已选副本)。</param>
    /// <param name="dungeonCleared">副本已通关(清图通知已发)。</param>
    /// <param name="currentRoomCleared">当前房间的怪已清光。</param>
    /// <param name="rooms">剧本的房间表(带格坐标)。</param>
    /// <param name="currentIndex">当前房间在表里的下标。</param>
    /// <param name="mazeWidth">迷宫宽(格)。</param>
    /// <param name="mazeHeight">迷宫高(格)。</param>
    public static FakeMoveDecision EvaluateMove(
        int payloadLength,
        sbyte targetX,
        sbyte targetY,
        bool partyActive,
        bool dungeonCleared,
        bool currentRoomCleared,
        IReadOnlyList<FakeRoomSpec> rooms,
        int currentIndex,
        int mazeWidth,
        int mazeHeight)
    {
        if (payloadLength < MoveRoomPayloadLength)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Disconnect, 0, -1);
        }
        if (targetX < 0 || targetX > MaxMoveCell || targetY < 0 || targetY > MaxMoveCell
            || targetX >= mazeWidth || targetY >= mazeHeight)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Disconnect, 0, -1);
        }
        if (!partyActive || dungeonCleared)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Reject, MoveRefusedPartyState, -1);
        }
        if (!currentRoomCleared)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Reject, MoveRefusedRoomNotCleared, -1);
        }

        int target = -1;
        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].CellX == targetX && rooms[i].CellY == targetY)
            {
                target = i;
                break;
            }
        }
        if (target < 0)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Reject, MoveRefusedOutOfRange, -1);
        }

        FakeRoomSpec current = rooms[currentIndex];
        if (current.CellX == targetX && current.CellY == targetY)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Reject, MoveRefusedSameCell, -1);
        }
        int distance = Math.Abs(current.CellX - targetX) + Math.Abs(current.CellY - targetY);
        if (distance != 1)
        {
            return new FakeMoveDecision(FakeMoveVerdict.Reject, MoveRefusedNotAdjacent, -1);
        }
        return new FakeMoveDecision(FakeMoveVerdict.Success, 0, target);
    }
}

/// <summary>严格模式用的定时器来源:真实时钟,或测试手动拨表。</summary>
public interface IFakeScheduler
{
    /// <summary>一次性定时器:<paramref name="delay"/> 之后调一次 <paramref name="callback"/>;Dispose 取消。回调可以在任意线程上跑。</summary>
    IDisposable Schedule(TimeSpan delay, Action callback);
}

/// <summary>真实时钟的定时器(<see cref="System.Threading.Timer"/>)。</summary>
public sealed class FakeRealScheduler : IFakeScheduler
{
    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        if (callback == null)
        {
            throw new ArgumentNullException(nameof(callback));
        }
        return new OneShot(delay, callback);
    }

    private sealed class OneShot : IDisposable
    {
        private readonly Timer _timer;

        public OneShot(TimeSpan delay, Action callback)
        {
            _timer = new Timer(_ => callback(), null, delay, Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            _timer.Dispose();
        }
    }
}

/// <summary>
/// 手动拨表的定时器:<see cref="Advance"/> 把"现在"往前拨,期间到点的回调按到点先后在调用线程上依次执行
/// (回调里再登记的定时器,只要到点也在同一次拨表里执行)。测试靠它不等真实的 120 秒、300 秒。
/// </summary>
public sealed class FakeManualScheduler : IFakeScheduler
{
    private readonly object _gate = new();
    private readonly List<Entry> _entries = new();
    private TimeSpan _now = TimeSpan.Zero;
    private long _sequence;

    /// <summary>现在的手动时间(从 0 起)。</summary>
    public TimeSpan Now
    {
        get
        {
            lock (_gate)
            {
                return _now;
            }
        }
    }

    /// <summary>还没到点也没取消的定时器个数。</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>最近一个还没到点的定时器离现在多久;没有返回 null。</summary>
    public TimeSpan? NextDueIn
    {
        get
        {
            lock (_gate)
            {
                Entry first = PeekLocked();
                return first == null ? null : first.Due - _now;
            }
        }
    }

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        if (callback == null)
        {
            throw new ArgumentNullException(nameof(callback));
        }
        var entry = new Entry(this, callback);
        lock (_gate)
        {
            entry.Due = _now + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay);
            entry.Sequence = ++_sequence;
            _entries.Add(entry);
        }
        return entry;
    }

    /// <summary>把时间往前拨 <paramref name="delta"/>,到点的回调依次执行。</summary>
    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta));
        }
        TimeSpan target;
        lock (_gate)
        {
            target = _now + delta;
        }
        while (true)
        {
            Entry due;
            lock (_gate)
            {
                due = PeekLocked();
                if (due == null || due.Due > target)
                {
                    _now = target;
                    return;
                }
                _entries.Remove(due);
                due.Fired = true;
                if (due.Due > _now)
                {
                    _now = due.Due;
                }
            }
            due.Callback();
        }
    }

    private Entry PeekLocked()
    {
        Entry best = null;
        foreach (Entry e in _entries)
        {
            if (best == null || e.Due < best.Due || (e.Due == best.Due && e.Sequence < best.Sequence))
            {
                best = e;
            }
        }
        return best;
    }

    private sealed class Entry : IDisposable
    {
        private readonly FakeManualScheduler _owner;

        public Entry(FakeManualScheduler owner, Action callback)
        {
            _owner = owner;
            Callback = callback;
        }

        public Action Callback { get; }
        public TimeSpan Due { get; set; }
        public long Sequence { get; set; }
        public bool Fired { get; set; }

        public void Dispose()
        {
            lock (_owner._gate)
            {
                _owner._entries.Remove(this);
            }
        }
    }
}
