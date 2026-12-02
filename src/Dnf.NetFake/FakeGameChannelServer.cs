using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake;

/// <summary>可配置的故障剧本。</summary>
public enum FakeFaultMode
{
    None = 0,
    AuthFail,
    SelectRefused,
    MidDisconnect,
    SettleIncomplete,
    MalformedReply,
}

/// <summary>结算回城信号形态。</summary>
public enum FakeReturnSignalMode
{
    Noti2 = 0,
    AreaPair = 1,
}

/// <summary>单个合成房间定义。</summary>
public sealed class FakeRoomSpec
{
    public byte CellX { get; set; } = 0;
    public byte CellY { get; set; } = 0;
    public ushort MapId { get; set; } = 905;
    public int[] MonsterServerIds { get; set; } = new[] { 9100, 9101 };
}

/// <summary>假游戏频道服剧本配置。</summary>
public sealed class FakeChannelScenario
{
    public FakeFaultMode Fault { get; set; } = FakeFaultMode.None;
    public FakeReturnSignalMode ReturnSignal { get; set; } = FakeReturnSignalMode.AreaPair;
    public string ChannelName { get; set; } = "syn01";
    public byte TownVillage { get; set; } = 1;
    public byte TownArea { get; set; } = 0;
    public ushort CharacterUniqueId { get; set; } = 901;
    public uint InitialGold { get; set; } = 12345;
    public List<FakeCharacterDef> Characters { get; } = new()
    {
        new FakeCharacterDef { Uid = 901, Name = "Hero901", Job = 0, GrowTypeByte = 0, Level = 15, Status = 0 },
    };
    public List<(ushort DungeonId, byte Tier)> Permissions { get; } = new()
    {
        (1, 3),
        (2, 3),
        (3, 3),
        (901, 3),
    };
    public List<FakeRoomSpec> Rooms { get; } = new()
    {
        new FakeRoomSpec { CellX = 0, CellY = 0, MapId = 905, MonsterServerIds = new[] { 9100, 9101 } },
    };
    public short[] CardSelectRights { get; set; } = new short[] { 1, 0, -1, -1 };
    public int SettlementBaseExp { get; set; } = 1200;
    public int SettlementRankBonusExp { get; set; } = 300;
    public int SettlementGoldReward { get; set; } = 5500;

    /// <summary>严格模式的开关与参数(默认关;关着时行为与线上字节和严格模式出现之前完全一致)。</summary>
    public FakeStrictOptions Strict { get; set; } = new FakeStrictOptions();

    /// <summary>
    /// 通用故障旋钮(默认空,空的时候对行为没有任何影响):这些命令号收到后假服什么都不做、也不回(像被服务端静默丢弃或卡住不应答)。
    /// 用来触发"进副本命令没有回应"这类客户端的失败路径,不属于严格模式的规则。
    /// </summary>
    public HashSet<ushort> SilentCommands { get; } = new();

    /// <summary>
    /// 通用故障旋钮(默认空):这些命令号收到后假服不处理,只回一条类 1、同号、载荷 <c>[0, 错误码]</c> 的拒绝(进副本两步命令被拒时的回包形状)。
    /// </summary>
    public Dictionary<ushort, byte> RejectedCommands { get; } = new();
}

/// <summary>
/// 真实 TCP 协议栈的合成游戏频道假服:
/// 走真 BootstrapTransform + 真 14 槽 SessionCipher + 真 zlib + 真 561 信封(AntibotCipher),
/// 覆盖 登录 -> 角色列表 -> 选角 -> 进城 -> 切区 -> 进副本五步 -> 击杀 -> 多房间换房 -> 清图 -> 结算 -> 1/72..1/75 -> 回城与重试。
/// <para>
/// 默认模式没有用户状态机,收到什么命令都照剧本回。<b>严格模式</b>(<see cref="FakeChannelScenario.Strict"/> 打开)让它更像真服:
/// 用户状态机与静默忽略、放弃回城的真服应答序列、副本装载超时踢出、换房拒绝码与断线、重复登录互踢、保活踢线;
/// 当前用户状态可经 <see cref="GetUserState"/> 查,脱敏日志可经 <see cref="StrictLog"/> 读。
/// </para>
/// </summary>
public sealed class FakeGameChannelServer : IDisposable
{
    private readonly FakeChannelScenario _scenario;
    private readonly byte[] _keyBlock;
    private readonly byte[] _bootstrapFrame;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;
    private readonly List<TcpClient> _clients = new();
    private readonly object _clientLock = new();
    private readonly ConcurrentQueue<FakeReceivedCommand> _commands = new();
    private int _acceptedConnections;
    private int _activeConnections;
    private int _envelopeSeq = 3932378;

    // 严格模式(_strict 为 null 即没开)
    private readonly FakeStrictOptions _strict;
    private readonly IFakeScheduler _scheduler;
    private readonly List<Conn> _conns = new();
    private readonly object _connsLock = new();
    private readonly ConcurrentQueue<string> _strictLog = new();
    private readonly ConcurrentDictionary<Task, byte> _background = new();

    public FakeGameChannelServer(FakeChannelScenario scenario = null)
    {
        _scenario = scenario ?? new FakeChannelScenario();
        if (_scenario.Strict != null && _scenario.Strict.Enabled)
        {
            _strict = _scenario.Strict;
            _scheduler = _strict.Scheduler ?? new FakeRealScheduler();
        }
        _keyBlock = FakeWireCodec.MakeSyntheticKeyBlock();
        _bootstrapFrame = FakeWireCodec.BuildBootstrapFrame(_keyBlock, _scenario.ChannelName);
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }
    public int AcceptedConnections => Volatile.Read(ref _acceptedConnections);
    public int ActiveConnections => Volatile.Read(ref _activeConnections);
    public IReadOnlyList<FakeReceivedCommand> ReceivedCommands => _commands.ToArray();

    /// <summary>严格模式是否打开。</summary>
    public bool StrictEnabled => _strict != null;

    /// <summary>
    /// 严格模式的脱敏日志行,按发生顺序。每行形如 <c>DNF_NETFAKE strict event=give_up from=5 state=3</c>:
    /// 只有事件名与状态编号,不含账号、地址、端口。没开严格模式时恒为空。
    /// </summary>
    public IReadOnlyList<string> StrictLog => _strictLog.ToArray();

    /// <summary>某个事件名在严格日志里出现的次数(事件名对着 <c>event=</c> 后面整词比)。</summary>
    public int StrictEventCount(string eventName)
    {
        string needle = " event=" + eventName + " ";
        int n = 0;
        foreach (string line in _strictLog)
        {
            if (line.Contains(needle, StringComparison.Ordinal))
            {
                n++;
            }
        }
        return n;
    }

    /// <summary>最近一条被接受的连接(不论是否已关闭)当前的用户状态;没开严格模式或还没有连接返回 -1。</summary>
    public int LastUserState
    {
        get
        {
            lock (_connsLock)
            {
                return _conns.Count == 0 ? -1 : _conns[_conns.Count - 1].UserState;
            }
        }
    }

    /// <summary>第 <paramref name="connectionIndex"/> 条被接受的连接(从 0 数)的用户状态(已关闭的保留关闭时的最后状态);没有这条连接返回 -1。</summary>
    public int GetUserState(int connectionIndex)
    {
        lock (_connsLock)
        {
            return connectionIndex >= 0 && connectionIndex < _conns.Count ? _conns[connectionIndex].UserState : -1;
        }
    }

    /// <summary>这条连接是否已经关闭(服务端这边的读循环已结束)。没有这条连接返回 false。</summary>
    public bool IsConnectionClosed(int connectionIndex)
    {
        lock (_connsLock)
        {
            return connectionIndex >= 0 && connectionIndex < _conns.Count && _conns[connectionIndex].Closed;
        }
    }

    /// <summary>测试钩子:把某条连接的用户状态直接改成指定编号(用来构造流程走不到的状态,例如 0xa、0xc、0xd)。</summary>
    public void SetUserState(int connectionIndex, int state)
    {
        lock (_connsLock)
        {
            if (connectionIndex >= 0 && connectionIndex < _conns.Count)
            {
                _conns[connectionIndex].UserState = state;
            }
        }
    }

    public void CloseAllClients()
    {
        lock (_clientLock)
        {
            foreach (TcpClient client in _clients)
            {
                try { client.Dispose(); } catch { }
            }
            _clients.Clear();
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch
            {
                return;
            }
            lock (_clientLock)
            {
                _clients.Add(client);
            }
            int index = Interlocked.Increment(ref _acceptedConnections) - 1;
            Interlocked.Increment(ref _activeConnections);
            _ = Task.Run(() => HandleConnectionAsync(client, index));
        }
    }

    private enum Verdict
    {
        /// <summary>照默认流程继续处理(走下面的命令分发)。</summary>
        Process = 0,

        /// <summary>静默忽略:不回包、不断线。</summary>
        Ignore,

        /// <summary>严格模式已经自己处理完了,不再走默认分发。</summary>
        Handled,

        /// <summary>连接已被断开,读循环收尾。</summary>
        Close,
    }

    private async Task HandleConnectionAsync(TcpClient client, int index)
    {
        Conn conn = null;
        try
        {
            conn = new Conn(this, index, client, _keyBlock);
            if (_strict != null)
            {
                lock (_connsLock)
                {
                    _conns.Add(conn);
                }
                LogEvent(conn, "connection_accepted");
            }

            // 0) 引导帧 0/1
            await conn.WriteRawAsync(_bootstrapFrame).ConfigureAwait(false);

            ConnState state = conn.Dungeon;
            while (!_stop.IsCancellationRequested)
            {
                FakeReceivedCommand cmd = await FakeWireCodec.ReadClientFrameAsync(conn.Stream, conn.ReadCipher, conn.Cts.Token).ConfigureAwait(false);
                if (cmd == null)
                {
                    return;
                }
                _commands.Enqueue(cmd);

                if (cmd.PacketClass != PacketClass.Cmd)
                {
                    continue;
                }

                // 通用故障旋钮(默认空)
                if (_scenario.SilentCommands.Count > 0 && _scenario.SilentCommands.Contains(cmd.PacketId))
                {
                    if (_strict != null)
                    {
                        LogEvent(conn, "fault_silenced");
                    }
                    continue;
                }
                if (_scenario.RejectedCommands.Count > 0 && _scenario.RejectedCommands.TryGetValue(cmd.PacketId, out byte rejectCode))
                {
                    if (_strict != null)
                    {
                        LogEvent(conn, "fault_rejected");
                    }
                    await conn.SendEncAsync(1, cmd.PacketId, new byte[] { 0, rejectCode }).ConfigureAwait(false);
                    continue;
                }

                if (_strict != null)
                {
                    Verdict verdict = await StrictPreAsync(conn, cmd).ConfigureAwait(false);
                    if (verdict == Verdict.Close)
                    {
                        return;
                    }
                    if (verdict != Verdict.Process)
                    {
                        continue;
                    }
                }

                switch (cmd.PacketId)
                {
                    case 0: // Heartbeat reply from client
                        break;

                    case 1: // Game Login
                        await conn.SendEncAsync(1, 1, FakeWireCodec.BuildLoginOk("n900", 905)).ConfigureAwait(false);
                        // Login window cap = 8 frames: pad 7 so OnlineTownEntry finishes immediately
                        await conn.SendPaddingAsync(7).ConfigureAwait(false);
                        break;

                    case 8: // Character list request (CMD 1/8)
                        await conn.SendEncAsync(0, 2, FakeWireCodec.BuildUserInfoMode2(_scenario.Characters)).ConfigureAwait(false);
                        // CharacterList window cap = 12 frames -> pad 11 so OnlineTownEntry finishes immediately
                        await conn.SendPaddingAsync(11).ConfigureAwait(false);
                        break;

                    case 4: // Select character (1/4)
                        if (_scenario.Fault == FakeFaultMode.SelectRefused)
                        {
                            await conn.SendEncAsync(1, 4, FakeWireCodec.BuildSelectCharacterFailure(2)).ConfigureAwait(false);
                            await conn.SendPaddingAsync(63).ConfigureAwait(false);
                            break;
                        }
                        await conn.SendEncAsync(1, 4, FakeWireCodec.BuildSelectCharacterOk(_scenario.CharacterUniqueId, _scenario.TownVillage)).ConfigureAwait(false);
                        await conn.SendEncAsync(0, 2, FakeWireCodec.BuildUserInfoMode2(_scenario.Characters)).ConfigureAwait(false);
                        await conn.SendEncAsync(0, (ushort)DungeonPermissionParser.PacketId, FakeWireCodec.BuildDungeonPermissions(_scenario.Permissions)).ConfigureAwait(false);
                        await conn.SendEncAsync(0, (ushort)ItemListParser.PacketId, FakeWireCodec.BuildBagSpaceWithCurrency(_scenario.InitialGold)).ConfigureAwait(false);
                        // 第一个角色的夹具帧(没给夹具选项时一帧也没有):技能包 0/19、自己的详细视图 0/2 模式 1,
                        // 排在 0/124 之前(真服的先后:背包、技能、自己的视图、…、以空体 0/124 收尾);它们顶替填充帧,窗口总数仍是 64
                        IReadOnlyList<(ushort PacketId, byte[] Payload)> fixtureFrames =
                            FakeFixtureWire.BuildEntryFrames(_scenario.Characters.Count > 0 ? _scenario.Characters[0] : null);
                        foreach ((ushort fixtureId, byte[] fixturePayload) in fixtureFrames)
                        {
                            await conn.SendEncAsync(0, fixtureId, fixturePayload).ConfigureAwait(false);
                        }
                        await conn.SendEncAsync(0, (ushort)SlotJudge.EnterCompletePacketId, Array.Empty<byte>()).ConfigureAwait(false);
                        // Pad slot window to hit stopAfterFrames:64 immediately (5 frames already sent -> 59 pads; each fixture frame replaces one pad)
                        await conn.SendPaddingAsync(59 - fixtureFrames.Count).ConfigureAwait(false);
                        break;

                    case 38: // SetUserArea (1/38)
                        {
                            byte village = cmd.Payload.Length >= 2 ? cmd.Payload[0] : _scenario.TownVillage;
                            byte area = cmd.Payload.Length >= 2 ? cmd.Payload[1] : _scenario.TownArea;
                            ushort x = cmd.Payload.Length >= 4 ? (ushort)(cmd.Payload[2] | (cmd.Payload[3] << 8)) : (ushort)400;
                            ushort y = cmd.Payload.Length >= 6 ? (ushort)(cmd.Payload[4] | (cmd.Payload[5] << 8)) : (ushort)300;
                            await conn.SendEncAsync(0, TownAreaPayloads.UserAreaPacketId, FakeWireCodec.BuildUserArea23(_scenario.CharacterUniqueId, village, area, x, y)).ConfigureAwait(false);
                            await conn.SendEncAsync(0, TownAreaPayloads.AreaUsersPacketId, FakeWireCodec.BuildAreaUsers24(village, area, _scenario.CharacterUniqueId, x, y)).ConfigureAwait(false);
                        }
                        break;

                    case 15: // StartGame (1/15) -> 0/27 inside 561 envelope
                        await conn.SendEnvelopeAsync(0, DungeonStartParser.PacketId, StrictTail(FakeWireCodec.BuildDungeonStart27())).ConfigureAwait(false);
                        break;

                    case 16: // SelectDungeon (1/16) -> 0/28 + 0/29 inside 561 envelopes
                        {
                            ushort dungeonId = cmd.Payload.Length >= 2
                                ? (ushort)(cmd.Payload[0] | (cmd.Payload[1] << 8))
                                : (ushort)901;
                            state.ResetDungeon(_scenario.Rooms);
                            FakeRoomSpec first = state.CurrentRoom;
                            await conn.SendEnvelopeAsync(0, DungeonInfoParser.PacketId, StrictTail(FakeWireCodec.BuildDungeonInfo28(dungeonId))).ConfigureAwait(false);
                            await conn.SendEnvelopeAsync(0, StartMapParser.PacketId, StrictTail(FakeWireCodec.BuildStartMap29(first.CellX, first.CellY, first.MapId, first.MonsterServerIds))).ConfigureAwait(false);
                        }
                        break;

                    case 42: // DieMonster (1/42)
                        {
                            ushort mobId = cmd.Payload.Length >= 2 ? (ushort)(cmd.Payload[0] | (cmd.Payload[1] << 8)) : (ushort)0;
                            if (_scenario.Fault == FakeFaultMode.MidDisconnect)
                            {
                                // 收到第一条击杀后立刻断连
                                return;
                            }
                            await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.KillConfirmNoticeId, FakeWireCodec.BuildKillConfirm(mobId)).ConfigureAwait(false);
                            state.MarkKilled(mobId);
                            if (state.IsCurrentRoomCleared && state.IsLastRoom && !state.ClearNoticeSent)
                            {
                                state.ClearNoticeSent = true;
                                await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.ClearNoticeId, Array.Empty<byte>()).ConfigureAwait(false);
                            }
                        }
                        break;

                    case 48: // MoveMap (1/48)
                        {
                            if (state.TryAdvanceRoom(out FakeRoomSpec next))
                            {
                                await conn.SendEnvelopeAsync(0, StartMapParser.PacketId, FakeWireCodec.BuildStartMap29(next.CellX, next.CellY, next.MapId, next.MonsterServerIds)).ConfigureAwait(false);
                            }
                            else
                            {
                                await conn.SendEncAsync(1, OnlineDungeonCombat.MoveRoomPacketId, new byte[] { 0, 19 }).ConfigureAwait(false);
                            }
                        }
                        break;

                    case 40: // RoomLoaded (1/40) -> 0/30
                        await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.RoomLoadedNoticeId, new byte[4]).ConfigureAwait(false);
                        if (state.IsCurrentRoomCleared && state.IsLastRoom && !state.ClearNoticeSent)
                        {
                            state.ClearNoticeSent = true;
                            await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.ClearNoticeId, Array.Empty<byte>()).ConfigureAwait(false);
                        }
                        break;

                    case 49: // SetPlayResult (1/49) -> 0x22 + 0x23
                        {
                            byte rank = cmd.Payload.Length >= 1 ? cmd.Payload[0] : (byte)1;
                            await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.ResultNoticeId, FakeWireCodec.BuildSettlementA22(15200, rank, _scenario.CharacterUniqueId)).ConfigureAwait(false);
                            if (_scenario.Fault != FakeFaultMode.SettleIncomplete)
                            {
                                await conn.SendEncAsync(0, (ushort)OnlineDungeonCombat.RewardNoticeId, FakeWireCodec.BuildSettlementB23(
                                    _scenario.SettlementBaseExp, _scenario.SettlementRankBonusExp, _scenario.SettlementGoldReward)).ConfigureAwait(false);
                            }
                        }
                        break;

                    case 45: // GiveUp (1/45) -> 0/23 + 0/24
                        await conn.SendEncAsync(0, TownAreaPayloads.UserAreaPacketId, FakeWireCodec.BuildUserArea23(_scenario.CharacterUniqueId, _scenario.TownVillage, _scenario.TownArea)).ConfigureAwait(false);
                        await conn.SendEncAsync(0, TownAreaPayloads.AreaUsersPacketId, FakeWireCodec.BuildAreaUsers24(_scenario.TownVillage, _scenario.TownArea, _scenario.CharacterUniqueId)).ConfigureAwait(false);
                        break;

                    case 72: // ScoreScrollState (1/72)
                        if (_scenario.Fault == FakeFaultMode.MalformedReply)
                        {
                            // 写坏载荷(空包),触发畸形分支
                            await conn.SendEncAsync(1, SettlementMenuPayloads.ScoreScrollStatePacketId, Array.Empty<byte>()).ConfigureAwait(false);
                        }
                        else
                        {
                            await conn.SendEncAsync(1, SettlementMenuPayloads.ScoreScrollStatePacketId, FakeWireCodec.BuildScoreScrollReply72()).ConfigureAwait(false);
                        }
                        break;

                    case 73: // CardSelectRightState (1/73)
                        await conn.SendEncAsync(1, SettlementMenuPayloads.CardSelectRightStatePacketId, FakeWireCodec.BuildCardSelectRightReply73(_scenario.CardSelectRights)).ConfigureAwait(false);
                        break;

                    case 74: // SelectCard (1/74) — no reply required by OnlineSettlementController
                        break;

                    case 75: // EplpCommand (1/75)
                        {
                            byte flag = cmd.Payload.Length >= 1 ? cmd.Payload[0] : SettlementMenuPayloads.EplpFlagExecute;
                            byte rawCmd = cmd.Payload.Length >= 2 ? cmd.Payload[1] : (byte)EplpCommand.ReturnToTown;
                            EplpCommand eplp = rawCmd <= SettlementMenuPayloads.MaxEplpCommand ? (EplpCommand)rawCmd : EplpCommand.ReturnToTown;
                            await conn.SendEncAsync(1, SettlementMenuPayloads.EplpCommandPacketId, FakeWireCodec.BuildEplpReply75(true, flag, eplp)).ConfigureAwait(false);
                            if (flag == SettlementMenuPayloads.EplpFlagExecute)
                            {
                                if (_scenario.ReturnSignal == FakeReturnSignalMode.Noti2)
                                {
                                    await conn.SendEncAsync(0, UserInfoParser.PacketId, FakeWireCodec.BuildUserInfoMode2(_scenario.Characters)).ConfigureAwait(false);
                                }
                                else
                                {
                                    await conn.SendEncAsync(0, TownAreaPayloads.UserAreaPacketId, FakeWireCodec.BuildUserArea23(_scenario.CharacterUniqueId, _scenario.TownVillage, _scenario.TownArea)).ConfigureAwait(false);
                                    await conn.SendEncAsync(0, TownAreaPayloads.AreaUsersPacketId, FakeWireCodec.BuildAreaUsers24(_scenario.TownVillage, _scenario.TownArea, _scenario.CharacterUniqueId)).ConfigureAwait(false);
                                }
                            }
                        }
                        break;
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (conn != null)
            {
                if (_strict != null)
                {
                    await FinishStrictConnectionAsync(conn).ConfigureAwait(false);
                }
                conn.Dispose();
            }
            else
            {
                try { client.Dispose(); } catch { }
            }
            Interlocked.Decrement(ref _activeConnections);
        }
    }

    // ───────────────────────────── 严格模式 ─────────────────────────────

    /// <summary>
    /// 严格模式对一条命令的前置处理:状态门(静默忽略)、状态迁移、定时器的起停,以及换房、放弃回城、登录这几条要自己出回包的命令。
    /// 状态迁移先于回包做,这样客户端收到回包时服务端状态已经是新的。
    /// </summary>
    private async Task<Verdict> StrictPreAsync(Conn conn, FakeReceivedCommand cmd)
    {
        ushort id = cmd.PacketId;
        switch (id)
        {
            case 0: // 心跳回应:连续未回应计数清零(E-306)
                lock (conn.Gate)
                {
                    conn.MissedPings = 0;
                }
                LogEvent(conn, "keepalive_reply");
                return Verdict.Process;

            case 1:
                return await StrictLoginAsync(conn, cmd).ConfigureAwait(false);

            case 4: // 选角:成功才进城镇(3);选角被拒(故障剧本)状态不变
                if (_scenario.Fault != FakeFaultMode.SelectRefused)
                {
                    int from;
                    lock (conn.Gate)
                    {
                        from = conn.UserState;
                        conn.UserState = FakeUserState.Town;
                    }
                    LogEvent(conn, "select_character", from);
                }
                return Verdict.Process;

            case FakeStrictRules.StartGame:
                {
                    int from;
                    bool allowed;
                    lock (conn.Gate)
                    {
                        from = conn.UserState;
                        allowed = FakeStrictRules.IsAllowed(from, id);
                        if (allowed)
                        {
                            conn.UserState = FakeStrictRules.NextState(from, id);
                        }
                    }
                    if (!allowed)
                    {
                        LogEvent(conn, "start_game_ignored");
                        return Verdict.Ignore;
                    }
                    LogEvent(conn, "start_game", from);
                    return Verdict.Process;
                }

            case FakeStrictRules.SelectDungeon:
                {
                    bool allowed;
                    lock (conn.Gate)
                    {
                        allowed = FakeStrictRules.IsAllowed(conn.UserState, id);
                        if (allowed)
                        {
                            conn.DungeonActive = true;
                        }
                    }
                    if (!allowed)
                    {
                        LogEvent(conn, "select_dungeon_ignored");
                        return Verdict.Ignore;
                    }
                    LogEvent(conn, "select_dungeon");
                    ArmLoadTimer(conn, atStart: true);
                    return Verdict.Process;
                }

            case FakeStrictRules.SetUserArea:
                if (!FakeStrictRules.IsAllowed(conn.ReadUserState(), id))
                {
                    LogEvent(conn, "set_area_ignored");
                    return Verdict.Ignore;
                }
                return Verdict.Process;

            case FakeStrictRules.GiveUp:
                {
                    int from;
                    bool allowed;
                    string dropped = null;
                    lock (conn.Gate)
                    {
                        from = conn.UserState;
                        allowed = FakeStrictRules.IsAllowed(from, id);
                        if (allowed)
                        {
                            conn.UserState = FakeStrictRules.NextState(from, id);
                            dropped = LeaveDungeonLocked(conn);
                        }
                    }
                    if (!allowed)
                    {
                        LogEvent(conn, "give_up_ignored");
                        return Verdict.Ignore;
                    }
                    if (dropped != null)
                    {
                        LogEvent(conn, dropped);
                    }
                    LogEvent(conn, "give_up", from);
                    if (_strict.WithholdReturnString)
                    {
                        // 扣住回城串旋钮:状态已回城镇,但不推 0/9 0/24 0/3 0/36 0/2(审计 L-26)
                        LogEvent(conn, "return_withheld");
                        return Verdict.Handled;
                    }
                    await conn.SendReturnSequenceAsync().ConfigureAwait(false);
                    return Verdict.Handled;
                }

            case 48:
                return await StrictMoveAsync(conn, cmd).ConfigureAwait(false);

            case 40: // 装载完成:取消装载超时
                {
                    bool active;
                    string confirmed = null;
                    lock (conn.Gate)
                    {
                        active = conn.DungeonActive;
                        if (active && conn.LoadTimer != null)
                        {
                            confirmed = conn.LoadTimerAtStart ? "load_confirmed_start_room" : "load_confirmed_after_move";
                            CancelLoadTimerLocked(conn);
                        }
                    }
                    if (!active)
                    {
                        LogEvent(conn, "room_loaded_ignored");
                        return Verdict.Ignore;
                    }
                    if (confirmed != null)
                    {
                        LogEvent(conn, confirmed);
                    }
                    return Verdict.Process;
                }

            case 42:
                if (!conn.ReadDungeonActive())
                {
                    LogEvent(conn, "kill_ignored");
                    return Verdict.Ignore;
                }
                return Verdict.Process;

            case 49:
                if (!conn.ReadDungeonActive())
                {
                    LogEvent(conn, "settle_ignored");
                    return Verdict.Ignore;
                }
                return Verdict.Process;

            case 74: // 选牌:翻牌等待旋钮打开(缺省 4000 毫秒)时起翻牌定时器,到点之前到的 1/75 被静默忽略(R-12 读数,见 FakeStrictOptions.CardRevealMs)
                {
                    int generation = 0;
                    bool armed = false;
                    lock (conn.Gate)
                    {
                        if (_strict.CardRevealMs > 0 && !conn.Closed && conn.RevealTimer == null)
                        {
                            generation = ++conn.RevealGeneration;
                            conn.RevealTimer = _scheduler.Schedule(TimeSpan.FromMilliseconds(_strict.CardRevealMs), () => OnRevealDone(conn, generation));
                            armed = true;
                        }
                    }
                    if (armed)
                    {
                        LogEvent(conn, "card_reveal_armed");
                    }
                    return Verdict.Process;      // 照旧走默认分发:没有应答(真服 1/74 的应答内容没读通,不照形状造)
                }

            case 75: // 结算菜单命令:执行回城、重来或选其他副本(不含神秘商店)时,服务端把人放回城镇(E-421)
                {
                    bool early;
                    lock (conn.Gate)
                    {
                        early = conn.RevealTimer != null;
                    }
                    if (early)
                    {
                        // 翻牌还没结束:不回包、不改状态、不推回城信号(真服的读数,R-12);这条检查在拒绝旋钮之前
                        LogEvent(conn, "eplp_ignored_early");
                        return Verdict.Ignore;
                    }
                    byte flag = cmd.Payload.Length >= 1 ? cmd.Payload[0] : SettlementMenuPayloads.EplpFlagExecute;
                    byte rawCmd = cmd.Payload.Length >= 2 ? cmd.Payload[1] : (byte)EplpCommand.ReturnToTown;
                    EplpCommand eplp = rawCmd <= SettlementMenuPayloads.MaxEplpCommand ? (EplpCommand)rawCmd : EplpCommand.ReturnToTown;
                    if (_strict.EplpRejectCode.HasValue)
                    {
                        // 1/75 专用拒绝旋钮:不动状态、不推回城信号,回 3 字节失败应答 [0, 错误码, 命令](审计 G-9、L-25)
                        LogEvent(conn, "eplp_rejected");
                        await conn.SendEncAsync(1, SettlementMenuPayloads.EplpCommandPacketId, FakeWireCodec.BuildEplpReply75(false, _strict.EplpRejectCode.Value, eplp)).ConfigureAwait(false);
                        return Verdict.Handled;
                    }
                    if (flag == SettlementMenuPayloads.EplpFlagExecute && eplp != EplpCommand.OpenSecretShop)
                    {
                        int from;
                        string dropped;
                        lock (conn.Gate)
                        {
                            from = conn.UserState;
                            conn.UserState = FakeUserState.Town;
                            dropped = LeaveDungeonLocked(conn);
                        }
                        if (dropped != null)
                        {
                            LogEvent(conn, dropped);
                        }
                        LogEvent(conn, "settle_return", from);
                        if (_strict.WithholdReturnString)
                        {
                            // 扣住回城串旋钮:成功应答照回,回城通知(0/2 或 0/23 加 0/24)不推(审计 L-26)
                            LogEvent(conn, "return_withheld");
                            await conn.SendEncAsync(1, SettlementMenuPayloads.EplpCommandPacketId, FakeWireCodec.BuildEplpReply75(true, flag, eplp)).ConfigureAwait(false);
                            return Verdict.Handled;
                        }
                    }
                    return Verdict.Process;
                }

            default:
                return Verdict.Process;
        }
    }

    /// <summary>登录:同一账号已有存活的已登录连接时,新旧两个连接都被踢(E-300);否则放行,进入选角态并挂保活定时器。</summary>
    private async Task<Verdict> StrictLoginAsync(Conn conn, FakeReceivedCommand cmd)
    {
        string identity = ParseLoginIdentity(cmd.Payload);
        Conn old = null;
        if (identity != null)
        {
            lock (_connsLock)
            {
                foreach (Conn other in _conns)
                {
                    if (!ReferenceEquals(other, conn) && other.IsLiveLoginOf(identity) && !other.PeerClosed())
                    {
                        old = other;
                        break;
                    }
                }
            }
        }
        if (old != null)
        {
            LogEvent(conn, "duplicate_login_kick");
            await SendDuplicateRefusalAsync(old, FakeStrictRules.DuplicateOldReason).ConfigureAwait(false);
            await SendDuplicateRefusalAsync(conn, FakeStrictRules.DuplicateNewReason).ConfigureAwait(false);
            return Verdict.Close;
        }

        int from;
        lock (conn.Gate)
        {
            from = conn.UserState;
            conn.Identity = identity;
            conn.LoggedIn = true;
            if (conn.UserState == FakeUserState.Connected)
            {
                conn.UserState = FakeUserState.CharacterSelect;
            }
        }
        LogEvent(conn, "login", from);
        ArmKeepalive(conn);
        return Verdict.Process;
    }

    private async Task SendDuplicateRefusalAsync(Conn target, int reason)
    {
        try
        {
            await target.SendEncAsync(1, 1, FakeWireCodec.BuildLoginRefused(FakeStrictRules.DuplicateLoginCode)).ConfigureAwait(false);
        }
        catch
        {
        }
        await KickAsync(target, reason, "kicked_duplicate_login").ConfigureAwait(false);
    }

    /// <summary>
    /// 严格模式的换房:载荷太短或目标越界断线;不满足条件回拒绝码;放行时没有 48 回包,只推新房间的起始地图通知,并重起装载超时。
    /// </summary>
    private async Task<Verdict> StrictMoveAsync(Conn conn, FakeReceivedCommand cmd)
    {
        sbyte x = cmd.Payload.Length > 0 ? unchecked((sbyte)cmd.Payload[0]) : (sbyte)0;
        sbyte y = cmd.Payload.Length > 1 ? unchecked((sbyte)cmd.Payload[1]) : (sbyte)0;
        ComputeMaze(out int width, out int height);

        FakeMoveDecision decision;
        FakeRoomSpec next = null;
        lock (conn.Gate)
        {
            bool partyActive = conn.DungeonActive
                && (conn.UserState == FakeUserState.BattleField || conn.UserState == FakeUserState.State0D);
            ConnState dungeon = conn.Dungeon;
            decision = FakeStrictRules.EvaluateMove(
                cmd.PayloadLength,
                x,
                y,
                partyActive,
                dungeon.ClearNoticeSent,
                dungeon.IsCurrentRoomCleared,
                partyActive ? dungeon.Rooms : Array.Empty<FakeRoomSpec>(),
                dungeon.RoomIndex,
                width,
                height);
            if (decision.Verdict == FakeMoveVerdict.Success)
            {
                dungeon.MoveToRoom(decision.TargetIndex);
                next = dungeon.CurrentRoom;
            }
        }

        switch (decision.Verdict)
        {
            case FakeMoveVerdict.Disconnect:
                LogEvent(conn, "move_room_disconnect");
                await KickAsync(conn, FakeStrictRules.DispatcherDisconnectReason, null).ConfigureAwait(false);
                return Verdict.Close;

            case FakeMoveVerdict.Reject:
                LogEvent(conn, "move_room_refused_" + decision.Code);
                await conn.SendEncAsync(1, OnlineDungeonCombat.MoveRoomPacketId, new byte[] { 0, decision.Code }).ConfigureAwait(false);
                return Verdict.Handled;

            default:
                LogEvent(conn, "move_room_ok");
                ArmLoadTimer(conn, atStart: false);
                await conn.SendEnvelopeAsync(0, StartMapParser.PacketId, StrictTail(FakeWireCodec.BuildStartMap29(next.CellX, next.CellY, next.MapId, next.MonsterServerIds))).ConfigureAwait(false);
                return Verdict.Handled;
        }
    }

    /// <summary>
    /// 严格模式下,副本通知 0/27、0/28、0/29 的载荷末尾补 <see cref="FakeStrictRules.NoticeTailBytes"/> 个全零字节
    /// (真服帧里这三类通知读完字段总剩 4 字节,T-L 4.(c)(d));默认模式原样返回,线上字节不变。
    /// </summary>
    private byte[] StrictTail(byte[] payload)
    {
        if (_strict == null)
        {
            return payload;
        }
        var padded = new byte[payload.Length + FakeStrictRules.NoticeTailBytes];
        Buffer.BlockCopy(payload, 0, padded, 0, payload.Length);
        return padded;
    }

    /// <summary>迷宫宽高:选项里给了就用,没给取剧本房间格坐标的包围盒。</summary>
    private void ComputeMaze(out int width, out int height)
    {
        int w = 0;
        int h = 0;
        foreach (FakeRoomSpec room in _scenario.Rooms)
        {
            w = Math.Max(w, room.CellX + 1);
            h = Math.Max(h, room.CellY + 1);
        }
        width = _strict.MazeWidth ?? Math.Max(w, 1);
        height = _strict.MazeHeight ?? Math.Max(h, 1);
    }

    /// <summary>
    /// 用户离开副本(放弃、结算回城、被踢):副本不再有效,装载超时与翻牌定时器取消。返回要记的"装载定时器被丢弃"事件名(没有挂着的定时器返回 null;
    /// 翻牌定时器被丢弃不另记事件)。
    /// </summary>
    private static string LeaveDungeonLocked(Conn conn)
    {
        conn.DungeonActive = false;
        CancelRevealLocked(conn);
        string dropped = null;
        if (conn.LoadTimer != null)
        {
            dropped = conn.LoadTimerAtStart ? "load_timer_dropped_start_room" : "load_timer_dropped_after_move";
            CancelLoadTimerLocked(conn);
        }
        return dropped;
    }

    private static void CancelRevealLocked(Conn conn)
    {
        conn.RevealGeneration++;
        IDisposable timer = conn.RevealTimer;
        conn.RevealTimer = null;
        if (timer != null)
        {
            try { timer.Dispose(); } catch { }
        }
    }

    /// <summary>翻牌等待到点:此后到的 1/75 照常受理(翻牌结束时真服推的 0/14 与 0/260 假服不推,见 <see cref="FakeStrictOptions.CardRevealMs"/>)。</summary>
    private void OnRevealDone(Conn conn, int generation)
    {
        try
        {
            lock (conn.Gate)
            {
                if (conn.Closed || generation != conn.RevealGeneration || conn.RevealTimer == null)
                {
                    return;
                }
                CancelRevealLocked(conn);
            }
            LogEvent(conn, "card_reveal_done");
        }
        catch
        {
        }
    }

    private static void CancelLoadTimerLocked(Conn conn)
    {
        conn.LoadGeneration++;
        IDisposable timer = conn.LoadTimer;
        conn.LoadTimer = null;
        if (timer != null)
        {
            try { timer.Dispose(); } catch { }
        }
    }

    /// <summary>起装载超时(副本开局或每次成功换房之后各一个;重起会取消还挂着的上一个)。</summary>
    private void ArmLoadTimer(Conn conn, bool atStart)
    {
        int generation;
        lock (conn.Gate)
        {
            if (conn.Closed)
            {
                return;
            }
            CancelLoadTimerLocked(conn);
            generation = conn.LoadGeneration;
            conn.LoadTimerAtStart = atStart;
            conn.LoadTimer = _scheduler.Schedule(_strict.LoadTimeout, () => OnLoadTimeout(conn, generation));
        }
        LogEvent(conn, atStart ? "load_timer_armed_start_room" : "load_timer_armed_after_move");
    }

    /// <summary>
    /// 装载超时到点:成员还没报装载完成,被踢出副本。推送与放弃回城同一串回城通知,状态回城镇(3)。
    /// "踢出副本"推什么是猜测(E-408 只说"被踢出副本",没有读到回包):取与放弃回城同形最保守。
    /// </summary>
    private void OnLoadTimeout(Conn conn, int generation)
    {
        try
        {
            bool atStart;
            int from;
            lock (conn.Gate)
            {
                if (conn.Closed || generation != conn.LoadGeneration || !conn.DungeonActive || conn.LoadTimer == null)
                {
                    return;
                }
                atStart = conn.LoadTimerAtStart;
                from = conn.UserState;
                conn.UserState = FakeUserState.Town;
                conn.DungeonActive = false;
                CancelLoadTimerLocked(conn);
                CancelRevealLocked(conn);
            }
            LogEvent(conn, atStart ? "load_timeout_kick_start_room" : "load_timeout_kick_after_move", from);
            RunBackground(() => conn.SendReturnSequenceAsync());
        }
        catch
        {
        }
    }

    /// <summary>登录成功时挂第一个保活定时器(E-306:登录成功包发出时注册)。</summary>
    private void ArmKeepalive(Conn conn)
    {
        int generation;
        lock (conn.Gate)
        {
            if (conn.Closed || conn.KeepaliveTimer != null)
            {
                return;
            }
            generation = ++conn.KeepaliveGeneration;
            conn.KeepaliveTimer = _scheduler.Schedule(_strict.KeepaliveInterval, () => OnKeepaliveTick(conn, generation));
        }
    }

    /// <summary>保活到点:未回应计数小于 3 就发一次 0/0 并加 1、再挂下一个;不小于 3 就发 0/199(原因 8)并断线(E-306:完全不回应时第 4 次到点断开)。</summary>
    private void OnKeepaliveTick(Conn conn, int generation)
    {
        try
        {
            bool ping;
            lock (conn.Gate)
            {
                if (conn.Closed || generation != conn.KeepaliveGeneration)
                {
                    return;
                }
                if (conn.MissedPings < FakeStrictRules.KeepaliveMissLimit)
                {
                    conn.MissedPings++;
                    ping = true;
                    int next = ++conn.KeepaliveGeneration;
                    conn.KeepaliveTimer = _scheduler.Schedule(_strict.KeepaliveInterval, () => OnKeepaliveTick(conn, next));
                }
                else
                {
                    ping = false;
                    conn.KeepaliveGeneration++;
                    conn.KeepaliveTimer = null;
                }
            }
            if (ping)
            {
                LogEvent(conn, "keepalive_ping");
                RunBackground(() => conn.SendEncAsync(0, 0, Array.Empty<byte>()));
            }
            else
            {
                LogEvent(conn, "keepalive_kick");
                RunBackground(() => KickAsync(conn, FakeStrictRules.KeepaliveKickReason, null));
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 踢线:先推 0/199(i32 原因,E-306、E-422),再关发送方向(对端读完已发的帧才见到流结束),读循环随即收尾。
    /// 本方法可以从读循环里、定时器线程里、另一条连接的处理里调用。
    /// </summary>
    private async Task KickAsync(Conn conn, int reason, string eventName)
    {
        try
        {
            await conn.SendEncAsync(0, SessionLifecyclePayloads.DisconnectReasonPacketId, BitConverter.GetBytes(reason)).ConfigureAwait(false);
        }
        catch
        {
        }
        if (eventName != null)
        {
            LogEvent(conn, eventName);
        }
        conn.BeginClose();
    }

    /// <summary>读循环结束后的收尾(严格模式):标记已关、取消定时器、留一行日志,并把对端还在途的数据读掉再关,免得对端被重置而丢了刚推的帧。</summary>
    private async Task FinishStrictConnectionAsync(Conn conn)
    {
        lock (conn.Gate)
        {
            conn.Closed = true;
            CancelLoadTimerLocked(conn);
            CancelRevealLocked(conn);
            conn.KeepaliveGeneration++;
            IDisposable keepalive = conn.KeepaliveTimer;
            conn.KeepaliveTimer = null;
            if (keepalive != null)
            {
                try { keepalive.Dispose(); } catch { }
            }
        }
        LogEvent(conn, "connection_closed");
        await conn.DrainAsync().ConfigureAwait(false);
    }

    private void LogEvent(Conn conn, string name, int? from = null)
    {
        if (_strict == null)
        {
            return;
        }
        string line = "DNF_NETFAKE strict event=" + name
            + (from.HasValue ? " from=" + from.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)
            + " state=" + conn.UserState.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _strictLog.Enqueue(line);
        Action<string> sink = _strict.Log;
        if (sink != null)
        {
            try
            {
                sink(line);
            }
            catch
            {
            }
        }
    }

    private void RunBackground(Func<Task> work)
    {
        Task task = Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
            catch
            {
            }
        });
        _background[task] = 0;
        _ = task.ContinueWith(t => _background.TryRemove(t, out _), TaskScheduler.Default);
    }

    /// <summary>
    /// 从登录载荷里取"同一账号"的判据:用户名非空取用户名,否则取令牌;只留 SHA-256 摘要,不存原文、不进日志。
    /// 真服只按令牌认账号(E-298:用户名只做长度检查并写日志),但回环网关每次登录发一个新随机令牌,令牌认不出"同一个人",
    /// 所以假服取用户名(猜测);解不出来返回 null(不做重复登录判定)。
    /// </summary>
    public static string ParseLoginIdentity(byte[] payload)
    {
        if (payload == null || payload.Length < 12)
        {
            return null;
        }
        int offset = 4; // 补丁时间
        if (!TryReadBlock(payload, ref offset, out byte[] token) || !TryReadBlock(payload, ref offset, out byte[] name))
        {
            return null;
        }
        byte[] basis = name.Length > 0 ? name : token;
        if (basis.Length == 0)
        {
            return null;
        }
        return Convert.ToHexString(SHA256.HashData(basis));
    }

    private static bool TryReadBlock(byte[] payload, ref int offset, out byte[] block)
    {
        block = null;
        if (offset + 4 > payload.Length)
        {
            return false;
        }
        uint length = (uint)(payload[offset] | (payload[offset + 1] << 8) | (payload[offset + 2] << 16) | (payload[offset + 3] << 24));
        offset += 4;
        if (length > 0x800 || offset + (int)length > payload.Length)
        {
            return false;
        }
        block = new byte[length];
        Buffer.BlockCopy(payload, offset, block, 0, (int)length);
        offset += (int)length;
        return true;
    }

    // ───────────────────────────── 连接与房间状态 ─────────────────────────────

    /// <summary>一条连接的全部状态:流、两把加解密实例(读写各一把,写用一把锁串起来,定时器线程也能安全推帧)、副本房间状态与严格模式状态。</summary>
    private sealed class Conn : IDisposable
    {
        private readonly FakeGameChannelServer _server;
        private readonly SessionCipher _writeCipher;
        private readonly object _encryptLock = new();
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public Conn(FakeGameChannelServer server, int index, TcpClient client, byte[] keyBlock)
        {
            _server = server;
            Index = index;
            Client = client;
            Stream = client.GetStream();
            ReadCipher = new SessionCipher(keyBlock);
            _writeCipher = new SessionCipher(keyBlock);
            Cts = CancellationTokenSource.CreateLinkedTokenSource(server._stop.Token);
        }

        public int Index { get; }
        public TcpClient Client { get; }
        public NetworkStream Stream { get; }
        public SessionCipher ReadCipher { get; }
        public CancellationTokenSource Cts { get; }
        public ConnState Dungeon { get; } = new ConnState();

        // 严格模式的连接状态(都在 Gate 里读写)
        public readonly object Gate = new();
        public int UserState;
        public bool DungeonActive;
        public bool LoggedIn;
        public bool Closed;
        public string Identity;
        public IDisposable LoadTimer;
        public bool LoadTimerAtStart;
        public int LoadGeneration;
        public IDisposable RevealTimer;      // 翻牌等待定时器:挂着 = 1/74 之后翻牌还没结束,此时的 1/75 被静默忽略
        public int RevealGeneration;
        public IDisposable KeepaliveTimer;
        public int KeepaliveGeneration;
        public int MissedPings;

        public async Task WriteRawAsync(byte[] frame)
        {
            await _writeLock.WaitAsync(Cts.Token).ConfigureAwait(false);
            try
            {
                await Stream.WriteAsync(frame, 0, frame.Length, Cts.Token).ConfigureAwait(false);
                await Stream.FlushAsync(Cts.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        /// <summary>一次拿一次写锁、把几帧连着写完(中间不会插进别的帧)。</summary>
        public async Task WriteAllAsync(IReadOnlyList<byte[]> frames)
        {
            await _writeLock.WaitAsync(Cts.Token).ConfigureAwait(false);
            try
            {
                foreach (byte[] frame in frames)
                {
                    await Stream.WriteAsync(frame, 0, frame.Length, Cts.Token).ConfigureAwait(false);
                }
                await Stream.FlushAsync(Cts.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private byte[] BuildEncrypted(byte cls, ushort id, byte[] payload)
        {
            lock (_encryptLock)
            {
                return FakeWireCodec.BuildEncryptedServerFrame(_writeCipher, cls, id, payload);
            }
        }

        private byte[] BuildEnvelope(byte innerCls, ushort innerId, byte[] innerPlain)
        {
            uint seq = unchecked((uint)Interlocked.Increment(ref _server._envelopeSeq));
            lock (_encryptLock)
            {
                return FakeWireCodec.BuildEnvelope561Frame(innerCls, innerId, innerPlain, seq);
            }
        }

        private byte[] BuildEnvelopeFromBody(byte innerCls, ushort innerId, byte[] innerBody)
        {
            uint seq = unchecked((uint)Interlocked.Increment(ref _server._envelopeSeq));
            lock (_encryptLock)
            {
                return FakeWireCodec.BuildEnvelope561FrameFromBody(innerCls, innerId, innerBody, seq);
            }
        }

        public Task SendEncAsync(byte cls, ushort id, byte[] payload)
        {
            return WriteRawAsync(BuildEncrypted(cls, id, payload));
        }

        public Task SendEnvelopeAsync(byte innerCls, ushort innerId, byte[] innerPlain)
        {
            return WriteRawAsync(BuildEnvelope(innerCls, innerId, innerPlain));
        }

        public async Task SendPaddingAsync(int count)
        {
            byte[] pad = BuildEncrypted(0, 900, Array.Empty<byte>());
            await _writeLock.WaitAsync(Cts.Token).ConfigureAwait(false);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    await Stream.WriteAsync(pad, 0, pad.Length, Cts.Token).ConfigureAwait(false);
                }
                await Stream.FlushAsync(Cts.Token).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        /// <summary>
        /// 严格模式下"放弃回城"的应答序列(R-4、R-5 的真服观察:按序 0/9、0/24、0/3、0/36、0/2,没有 0/23;
        /// 帧总长依次 32、31、23、27、72;除 0/24 外都装在 561 信封里,0/9 与 0/2 的内层是压缩的)。
        /// 各帧载荷的内容真服没记下来,只钉了长度:这里取全零的定长占位(0/9 原长 6、0/3 长 8、0/36 长 12、0/2 原长 46),
        /// 压缩的两帧用存储块 zlib,使内层帧体长度精确等于 17 与 57。0/24 是镇上区内用户通知。五帧连着写,同属一次写锁。
        /// </summary>
        public Task SendReturnSequenceAsync()
        {
            FakeChannelScenario s = _server._scenario;
            var frames = new List<byte[]>(5)
            {
                BuildEnvelopeFromBody(0, 9, FakeWireCodec.ZlibStored(new byte[6])),
                BuildEncrypted(0, (ushort)TownAreaPayloads.AreaUsersPacketId, FakeWireCodec.BuildAreaUsers24(s.TownVillage, s.TownArea, s.CharacterUniqueId)),
                BuildEnvelope(0, 3, new byte[8]),
                BuildEnvelope(0, 36, new byte[12]),
                BuildEnvelopeFromBody(0, 2, FakeWireCodec.ZlibStored(new byte[46])),
            };
            return WriteAllAsync(frames);
        }

        public int ReadUserState()
        {
            lock (Gate)
            {
                return UserState;
            }
        }

        public bool ReadDungeonActive()
        {
            lock (Gate)
            {
                return DungeonActive;
            }
        }

        /// <summary>这条连接是否是该账号已登录、还没关闭的连接。</summary>
        public bool IsLiveLoginOf(string identity)
        {
            lock (Gate)
            {
                return LoggedIn && !Closed && Identity == identity;
            }
        }

        /// <summary>对端是否已经关了连接(读方向到了流结束且没有待读数据);出错按已关处理。</summary>
        public bool PeerClosed()
        {
            try
            {
                Socket socket = Client.Client;
                return socket == null || (socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0);
            }
            catch
            {
                return true;
            }
        }

        /// <summary>开始关闭:关发送方向(对端读完已推的帧再见流结束),并让读循环收尾。可重复调用。</summary>
        public void BeginClose()
        {
            try
            {
                Client.Client.Shutdown(SocketShutdown.Send);
            }
            catch
            {
            }
            try
            {
                Cts.Cancel();
            }
            catch
            {
            }
        }

        /// <summary>把对端还在途的数据读掉直到流结束(最多 500 毫秒),再关。</summary>
        public async Task DrainAsync()
        {
            try
            {
                using var drain = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                byte[] sink = new byte[256];
                while (await Stream.ReadAsync(sink, 0, sink.Length, drain.Token).ConfigureAwait(false) > 0)
                {
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            try { Client.Dispose(); } catch { }
            try { Cts.Dispose(); } catch { }
        }
    }

    private sealed class ConnState
    {
        private List<FakeRoomSpec> _rooms = new();
        private int _roomIndex;
        private readonly HashSet<int> _alive = new();
        private readonly HashSet<int> _clearedRooms = new();
        public bool ClearNoticeSent;

        public FakeRoomSpec CurrentRoom => _rooms[_roomIndex];
        public int RoomIndex => _roomIndex;
        public IReadOnlyList<FakeRoomSpec> Rooms => _rooms;
        public bool IsLastRoom => _roomIndex >= _rooms.Count - 1;
        public bool IsCurrentRoomCleared => _alive.Count == 0;

        public void ResetDungeon(List<FakeRoomSpec> rooms)
        {
            _rooms = rooms != null && rooms.Count > 0
                ? rooms
                : new List<FakeRoomSpec> { new FakeRoomSpec() };
            _roomIndex = 0;
            ClearNoticeSent = false;
            _clearedRooms.Clear();
            LoadAlive();
        }

        public void MarkKilled(ushort mobId)
        {
            _alive.Remove(mobId);
            if (_alive.Count == 0 && _rooms.Count > 0)
            {
                _clearedRooms.Add(_roomIndex);
            }
        }

        public bool TryAdvanceRoom(out FakeRoomSpec next)
        {
            if (_roomIndex + 1 < _rooms.Count)
            {
                _roomIndex++;
                LoadAlive();
                next = _rooms[_roomIndex];
                return true;
            }
            next = null;
            return false;
        }

        /// <summary>严格模式的换房:直接去指定下标的房间;已清过的房间不再刷怪。</summary>
        public void MoveToRoom(int index)
        {
            _roomIndex = index;
            if (_clearedRooms.Contains(index))
            {
                _alive.Clear();
            }
            else
            {
                LoadAlive();
            }
        }

        private void LoadAlive()
        {
            _alive.Clear();
            foreach (int id in _rooms[_roomIndex].MonsterServerIds)
            {
                _alive.Add(id);
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        CloseAllClients();
        try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        try
        {
            Task[] pending = _background.Keys.ToArray();
            if (pending.Length > 0)
            {
                Task.WaitAll(pending, TimeSpan.FromSeconds(2));
            }
        }
        catch
        {
        }
        _stop.Dispose();
    }
}
