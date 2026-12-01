using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-1 统一离开副本过程在联网进副本控制器上的行为(场景台 <c>Rig</c>,逻辑时钟轮询;只有"等回城串"的窗口用真实时间,场景台把短窗口调成 150 毫秒):
/// 服务端信念(<see cref="ServerDungeonBelief"/>)的置位点、进图失败按信念决定"发不发 1/45、等不等、怎么收场"、
/// 多个触发合并成一次离开且 1/45 只发一次、服务端先踢人时的识别。
/// 纯函数的全组合表在 <c>DungeonLeavePlanTests</c>,走真 TCP 的端到端在 <c>LeaveDungeonCharacterizationTests</c>。
/// </summary>
public sealed class OnlineDungeonLeaveFlowTests
{
    private static OnlineDungeonCombatOptions FightOptions(int giveUpTimeoutMs = 5000, bool stopOnServerReturn = false)
    {
        return new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            GiveUpTimeout = TimeSpan.FromMilliseconds(giveUpTimeoutMs),
            SettlementTimeout = TimeSpan.FromSeconds(30),
            StopOnServerReturn = stopOnServerReturn,
        };
    }

    private static int GiveUpCommands(Rig rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    /// <summary>逻辑时钟前进 <paramref name="rounds"/> 圈(每圈 20 毫秒),每圈轮询控制器与流程;给后台任务让出一点真实时间。</summary>
    private static void StepRig(Rig rig, int rounds)
    {
        for (int i = 0; i < rounds; i++)
        {
            rig.NowMs += 20;
            rig.Poll();
            Thread.Sleep(2);
        }
    }

    private static CombatKit.ServerFrame Rejection(int packetId, byte code)
    {
        return new CombatKit.ServerFrame(CombatKit.Cmd, (ushort)packetId, new byte[] { 0, code });
    }

    // ---------- 信念的置位点 ----------

    [Fact]
    public void The_belief_is_none_before_an_entry_maybe_at_the_moment_1_15_goes_out_and_in_once_the_entry_is_confirmed()
    {
        // 保护:每局进图从"没在副本里"(None)起;1/15 到达服务端的那一刻已是 Maybe(此刻服务端可能已受理);
        // 进图成功(收到 0/27 与其后的 0/28、0/29)之后是 In。
        var seen = new List<(int PacketId, ServerDungeonBelief Belief)>();
        using var rig = new Rig();
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
        ServeRoomDungeon(rig, onCommand: (cls, id) =>
        {
            if (cls == PacketClass.Cmd)
            {
                lock (seen)
                {
                    seen.Add((id, rig.Ctrl.Belief));
                }
            }
        });

        EnterDungeon(rig);

        lock (seen)
        {
            Assert.Equal((OnlineDungeonEntry.StartGamePacketId, ServerDungeonBelief.Maybe), seen[0]);
        }
        Assert.Equal(ServerDungeonBelief.In, rig.Ctrl.Belief);
    }

    [Fact]
    public void A_rejection_of_1_15_keeps_the_belief_at_none_so_no_1_45_is_sent_and_the_host_goes_straight_back_to_the_select_screen()
    {
        // 保护:1/15 被服务端明确拒绝(没收到 0/27):服务端没有把本用户放进副本 → 回 None → 不发 1/45、不写"离开"行,直接回选择屏并弹"被拒"提示。
        using var rig = new Rig();
        rig.Port.SetResponder((cls, id, _) => cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId
            ? new[] { Rejection(OnlineDungeonEntry.StartGamePacketId, 9) }
            : Array.Empty<CombatKit.ServerFrame>());
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(0, GiveUpCommands(rig));
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=leave", StringComparison.Ordinal));
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Rejected, rig.Flow.Select.Notice.Kind);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_rejection_of_1_16_means_the_server_already_put_us_in_the_dungeon_so_one_1_45_follows_and_the_host_waits_for_the_return_string()
    {
        // 保护:1/15 已受理(0/27 来过)、1/16 被拒:服务端用户状态仍是 5(在副本里)→ 信念 In → 发一次 1/45,等到回城串才回选择屏;
        // "离开"行(原因取进图的失败名)带 confirmed=true belief=in;回城确认后信念回 None。
        using var rig = new Rig();
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId)
            {
                return new[] { Rejection(OnlineDungeonEntry.SelectDungeonPacketId, 14) };
            }
            return cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId
                ? ReturnStringFrames()
                : Array.Empty<CombatKit.ServerFrame>();
        });
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Rejected reported=0 dropped=0 rooms=0 confirmed=true belief=in", rig.Logs());
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Rejected, rig.Flow.Select.Notice.Kind);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_host_log_callback_that_reenters_poll_on_the_entry_failure_line_cannot_make_the_controller_start_a_second_leave()
    {
        // 保护(1/45 只发一次,与结算侧 A7 重入防线同一套路):进图失败行写出之后、离开开始之前,宿主日志回调若重入轮询,
        // 内层看到的阶段还是进图中、进图任务也早已完成,会把同一个失败结果整套处理一遍并开始离开(造只离开的跑器、发 1/45);
        // 外层随后才调到统一入口——此时只有"这一局已经有离开在途"的标志能把它并进去:只造一个只离开的跑器、只发一条 1/45。
        // (没有这道标志,外层会再造一个只离开的跑器、再发一条 1/45。)
        bool reentered = false;
        Rig rig = null;
        rig = new Rig(o =>
        {
            Action<string> inner = o.Log;
            o.Log = line =>
            {
                inner(line);
                if (!reentered && line.Contains("event=fail reason=Rejected", StringComparison.Ordinal))
                {
                    reentered = true;
                    rig.Ctrl.Poll(rig.NowMs);   // 宿主日志回调里重入轮询(只在第一次写出"进图被拒"时触发一次)
                }
            };
        });
        using var owned = rig;
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId)
            {
                return new[] { Rejection(OnlineDungeonEntry.SelectDungeonPacketId, 14) };
            }
            return cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId
                ? ReturnStringFrames()
                : Array.Empty<CombatKit.ServerFrame>();
        });
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.True(reentered);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(2, rig.Port.CreateRunnerCalls);   // 进图的跑器 + 唯一一个只离开的跑器
        Assert.Equal(1, rig.Logs().Count(l => l.Contains("event=leave reason=Rejected", StringComparison.Ordinal)));
        Assert.Contains(P + "event=leave reason=Rejected reported=0 dropped=0 rooms=0 confirmed=true belief=in", rig.Logs());
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Rejected, rig.Flow.Select.Notice.Kind);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_1_15_the_frame_layer_refuses_to_send_keeps_the_belief_at_none_so_no_1_45_is_even_attempted()
    {
        // 保护:1/15 根本没发出去(帧层拒绝发送,没收到 0/27):服务端什么也没收到,与"被明确拒绝"同属 None → 一条 1/45 也不试、不写"离开"行,
        // 直接回选择屏并弹"失败"提示(不是断线收场)。端口的 Commands 连发不出去的命令也记,所以只有那条 1/15。
        using var rig = new Rig4();
        rig.Port.SendStatus = _ => FrameStatus.NoCipher;
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(new[] { 15 }, rig.Port.Commands.Select(c => c.PacketId).ToArray());
        Assert.Contains(P + "event=fail reason=SendFailed step=SendStartGame", rig.Logs());
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=leave", StringComparison.Ordinal));
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Failed, rig.Flow.Select.Notice.Kind);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_1_16_the_frame_layer_refuses_to_send_still_means_the_server_took_the_1_15_so_one_1_45_follows()
    {
        // 保护:1/15 已受理(0/27 来过)、1/16 发不出去:服务端状态已是 5,信念 In(0/27 的证据压过"发送失败"这条失败种类)→ 发一次 1/45,等到回城串才回选择屏,
        // "离开"行(原因取进图的失败名)带 confirmed=true belief=in。1/15 与 1/45 各走一个会话,发送序号各自从 0 数,所以只让进图会话的第 2 次发送(序号 1,即 1/16)失败。
        using var rig = new Rig4();
        rig.Port.SendStatus = index => index == 1 ? FrameStatus.NoCipher : FrameStatus.Ok;
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            return cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId
                ? ReturnStringFrames()
                : Array.Empty<CombatKit.ServerFrame>();
        });
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(new[] { 15, 16, 45 }, rig.Port.Commands.Select(c => c.PacketId).ToArray());
        Assert.Contains(P + "event=leave reason=SendFailed reported=0 dropped=0 rooms=0 confirmed=true belief=in", rig.Logs());
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Failed, rig.Flow.Select.Notice.Kind);
        Assert.Equal(0, rig.Disconnects);
    }

    // ---------- 信念决定的收场 ----------

    [Fact]
    public void A_silent_1_15_leaves_the_belief_at_maybe_so_one_1_45_goes_out_and_not_hearing_back_is_not_a_failure()
    {
        // 保护:1/15 发出去石沉大海(超时):服务端有没有受理不知道(Maybe)→ 发一次 1/45 把可能已受理的进图撤回,
        // 短窗口里没等到回城串就当"服务端本来就不在副本里"——不是失败:不弹"离开未确认"、不关连接,照常回选择屏(提示仍是进图超时那条),
        // "离开"行记 confirmed=false belief=maybe。
        int unconfirmed = 0;
        using var rig = new Rig(o => o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed));
        rig.Port.SetResponder((_, _, _) => Array.Empty<CombatKit.ServerFrame>());
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Timeout reported=0 dropped=0 rooms=0 confirmed=false belief=maybe", rig.Logs());
        Assert.Equal(0, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Timeout, rig.Flow.Select.Notice.Kind);
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
    }

    [Fact]
    public void A_room_abort_the_server_never_answers_ends_unconfirmed_after_the_short_window_without_landing_locally()
    {
        // 保护:进图成功(信念 In)后房间被中止,本端发 1/45,服务端不回回城串:不是用户放弃,等的是短窗口(场景台 150 毫秒)而不是 15 秒;
        // 短窗口到点 → 真异常:不在本地回城镇,通知宿主"离开未确认"(关连接、回登录页),"离开"行记 confirmed=false belief=in。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(giveUpTimeoutMs: 60000);   // 用户放弃的窗口故意拉得很长:收场快说明走的是短窗口
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);

        run.Abort(HostedAbort.MoveTimeout);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Contains(P + "event=leave reason=MoveTimeout reported=0 dropped=0 rooms=1 confirmed=false belief=in", rig.Logs());
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);   // 没有本地假装回城
        Assert.Equal(0, rig.Flow.GiveUps);
    }

    [Fact]
    public void An_entry_failure_after_the_server_took_the_1_15_whose_1_45_gets_no_return_string_ends_unconfirmed_and_does_not_land_on_the_select_screen()
    {
        // 保护:1/15 已受理(0/27 来过)、1/16 被拒:信念 In,发一次 1/45,服务端不回回城串 → 短窗口(场景台 150 毫秒)到点后未确认收场:
        // 不重建选择屏(不假装已经离开),通知宿主"离开未确认"一次(宿主关连接、回登录页),
        // "离开"行(原因取进图的失败名)记 confirmed=false belief=in。上面 1/16 被拒那条是同一个收场分支"服务端回了回城串"的落点(回选择屏)。
        int unconfirmed = 0;
        using var rig = new Rig(o => o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed));
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            return cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId
                ? new[] { Rejection(OnlineDungeonEntry.SelectDungeonPacketId, 14) }
                : Array.Empty<CombatKit.ServerFrame>();   // 1/45 一声不吭
        });
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Contains(P + "event=leave reason=Rejected reported=0 dropped=0 rooms=0 confirmed=false belief=in", rig.Logs());
        Assert.DoesNotContain("online enter failed", Reasons(rig.Flow));   // 没有走"进图失败 → 重建选择屏"的落点
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
    }

    [Fact]
    public void A_start_room_that_cannot_be_built_whose_1_45_gets_no_return_string_ends_unconfirmed_and_does_not_land_on_the_select_screen()
    {
        // 保护:进图成功(信念 In)但起始房造不出(场景台缺省的建房工厂返回"没有房间"),本端发一次 1/45,服务端不回回城串 →
        // 短窗口(场景台 150 毫秒)到点后未确认收场:不重建选择屏,通知宿主"离开未确认"一次,"离开"行记 confirmed=false belief=in。
        // 起始房失败但服务端回了回城串的落点(回选择屏)由 LeaveDungeonCharacterizationTests 的 L05 钉着。
        int unconfirmed = 0;
        using var rig = new Rig(o => o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed));
        rig.Port.SetResponder((cls, id, _) => EntryReply(cls, id) ?? Array.Empty<CombatKit.ServerFrame>());   // 入口按标准回包,1/45 一声不吭
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Contains(P + "event=leave reason=RoomBuildFailed reported=0 dropped=0 rooms=0 confirmed=false belief=in", rig.Logs());
        Assert.DoesNotContain("online room build failed", Reasons(rig.Flow));   // 没有走"起始房失败 → 重建选择屏"的落点
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
    }

    [Fact]
    public void A_leave_only_run_whose_1_45_send_blows_up_is_not_started_again_so_the_1_45_is_attempted_once_and_the_leave_ends_unconfirmed()
    {
        // 保护:1/16 被拒(信念 In,此时没有战斗跑器)→ 控制器直接起只离开的跑器;它发 1/45 时发送抛了异常,这一次以 Faulted 收场、没有 GiveUpSent 事件。
        // "战斗跑器没来得及发就收场、补发一次"只属于战斗跑器那一路;只离开的跑器本来就是那一次,不能因为它没发出去就再起第二个、再发一条 1/45
        // (1/45 整个过程只试一次,绝不重发)。没等到回城判据 → 未确认收场:通知宿主"离开未确认"一次。
        int attempts = 0;
        int unconfirmed = 0;
        using var rig = new Rig(o => o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed));
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId)
            {
                return new[] { Rejection(OnlineDungeonEntry.SelectDungeonPacketId, 14) };
            }
            if (cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId)
            {
                Interlocked.Increment(ref attempts);
                throw new InvalidOperationException("发 1/45 时发送出了意外");
            }
            return Array.Empty<CombatKit.ServerFrame>();
        });
        rig.Start();
        rig.ConfirmSelected();

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, Volatile.Read(ref attempts));
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Contains(P + "event=leave reason=Rejected reported=0 dropped=0 rooms=0 confirmed=false belief=in", rig.Logs());
        Assert.Equal(1, rig.Logs().Count(l => l.Contains("event=leave", StringComparison.Ordinal)));
    }

    [Fact]
    public void An_unconfirmed_leave_after_the_host_was_already_told_the_session_is_gone_does_not_notify_it_again()
    {
        // 保护:宿主只被通知一次"这条会话没了"——断线收场与"离开未确认"收场共用同一个"已通知"标志。
        // 同一个控制器上连着两局:第一局 1/15 被明确拒绝(信念 None,不发 1/45),收场时放回收包权失败,按断线清理通知宿主一次;
        // 第二局 1/16 被拒(信念 In),发一次 1/45,服务端不回回城串,短窗口到点按未确认收场——宿主已经知道会话没了,不再被通知"离开未确认"。
        // 缺了共用的标志,第二局会再通知宿主一次(宿主会重复关连接、重复弹提示)。
        // 只轮询控制器:放回收包权失败时选择屏没被流程复位,再轮询流程会立刻重新进一次;第二局直接触发进入钩子。
        int unconfirmed = 0;
        int run = 0;
        using var rig = new Rig(o => o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed));
        rig.Port.LeaveExclusiveThrowsDisposed = true;
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return Volatile.Read(ref run) == 0 ? new[] { Rejection(OnlineDungeonEntry.StartGamePacketId, 9) } : LoadingFrames();
            }
            return cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId
                ? new[] { Rejection(OnlineDungeonEntry.SelectDungeonPacketId, 14) }
                : Array.Empty<CombatKit.ServerFrame>();   // 1/45 一声不吭
        });
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Equal(0, unconfirmed);

        Volatile.Write(ref run, 1);
        rig.Port.LeaveExclusiveThrowsDisposed = false;
        rig.Flow.OnlineStartDungeon(rig.Entries[0], 0);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Rejected reported=0 dropped=0 rooms=0 confirmed=false belief=in", rig.Logs());
        Assert.Equal(0, unconfirmed);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
    }

    [Fact]
    public void A_settlement_timeout_abort_whose_leave_has_started_is_not_handed_to_a_subscriber_that_only_appears_while_it_runs()
    {
        // 保护:战斗在结算等待里超时、此刻没有任何订阅者 → 不是"交给结算 UI"的收场,本端决定中止,走统一离开过程(发 1/45、等回城串)。
        // 订阅者是离开途中才出现的(服务端收到 1/45 的那一刻):这一局已经决定要离开,收场不能再改成交接——
        // 否则回城串都收到了,结算 UI 还会被叫起来展示"超时"菜单。订阅者一次也不被调用,不写"离开(SettlementTimeout)"那一行,
        // 照常写"离开(Timeout,已确认)"与"失败"、记一次失败回城镇。
        int handoffs = 0;
        using var rig = new Rig(o => o.CombatOptions = CombatKit.Options(pollMilliseconds: 10, settlementSeconds: 0.08));
        ServeSettlementDungeon(rig);   // 房间夹具与建房工厂;回应下一行换掉
        var combatServer = new FakeCombatServer(CombatKit.Sequential(2));
        rig.Port.SetResponder((cls, id, payload) =>
        {
            CombatKit.ServerFrame[] entry = EntryReply(cls, id);
            if (entry != null)
            {
                return entry;
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonCombat.SettlementPacketId)
            {
                return new[] { SettlementFrames()[0] };   // 只回结算通知 A,B 一直不来:战斗在结算等待里超时
            }
            if (cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId)
            {
                rig.Ctrl.SettlementStarted += _ => Interlocked.Increment(ref handoffs);   // 离开途中才出现的订阅者
                return ReturnStringFrames();
            }
            return combatServer.Handle(cls, id, payload);
        });

        EnterDungeon(rig);
        KillAll(rig);
        rig.PumpUntilIdle();

        string[] logs = rig.Logs();
        Assert.Equal(0, Volatile.Read(ref handoffs));
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Timeout reported=2 dropped=0 rooms=1 confirmed=true belief=in", logs);
        Assert.DoesNotContain(logs, l => l.Contains("reason=SettlementTimeout", StringComparison.Ordinal));
        Assert.Contains(P + "event=fail reason=Timeout step=Combat", logs);
        Assert.Contains("online abort Timeout", Reasons(rig.Flow));
        Assert.Equal(1, rig.Flow.Failures);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_room_abort_while_the_port_or_the_controller_already_knows_the_connection_is_gone_sends_no_1_45(bool portSaysGone, bool controllerHeardTheEvent)
    {
        // 保护:离开计划问"连接还在不在"时,端口的断线状态与控制器自己收到的断线事件,任一为真都算断了(断线的连接上 1/45 发不出去、也没法等):
        // 进图成功(信念 In)后房间被中止,一条 1/45 也不发,走断线收场(通知宿主断线),"离开"行记 confirmed=na belief=in。
        // 两种断线来源各测一行:端口只置断线标志、不触发事件;只触发事件、端口还说没断。缺哪一个,断了的连接上都会多出一条 1/45。
        using var rig = new Rig();
        ServeRoomDungeon(rig);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);

        rig.Port.IsDisconnected = portSaysGone;
        if (controllerHeardTheEvent)
        {
            rig.Port.RaiseDisconnectedEventOnly();
        }
        run.Abort(HostedAbort.MoveTimeout);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=MoveTimeout reported=0 dropped=0 rooms=1 confirmed=na belief=in", rig.Logs());
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, rig.Flow.GiveUps);
    }

    [Fact]
    public void A_player_give_up_while_the_port_already_says_the_connection_is_gone_ends_as_a_disconnect_and_not_as_a_give_up()
    {
        // 保护:玩家放弃时连接已断(端口的断线标志已置,控制器还没轮询到):不发 1/45,按断线收场——"离开"行原因记 Disconnected、confirmed=na,
        // 再补一行断线失败,通知宿主断线;不记成放弃回城。只有来源是玩家放弃才走这一支(自动中止遇到断线沿用中止原因,见上一条)。
        using var rig = new Rig();
        ServeRoomDungeon(rig);
        EnterDungeon(rig);

        rig.Port.IsDisconnected = true;
        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Disconnected reported=0 dropped=0 rooms=1 confirmed=na belief=in", rig.Logs());
        Assert.Contains(P + "event=fail reason=Disconnected step=Session", rig.Logs());
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, rig.Flow.GiveUps);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_connection_that_closes_or_mis_frames_during_entry_sends_no_1_45_and_starts_no_leave_only_run(bool peerClosed)
    {
        // 保护:进图握手里对端关了(或入站字节流切帧出错)= 连接已经坏了,收场直接走断线分支:不往这条连接上发 1/45,
        // 也不再造一个只离开的跑器(它会拿到一个新会话,在已经断了的连接之上白发一条 1/45、还白等一个短窗口)。
        // 断线收场的日志与通知由 A_connection_that_closes_or_mis_frames_during_entry_ends_as_a_disconnect_not_an_ordinary_failure 钉着
        // (走了离开过程,日志是同一份,看不出多发了一条命令),这里钉"一条多余的命令也没有":端口收到的只有那条 1/15,只造过进图那一个跑器。
        using var rig = new Rig();
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                // "开始游戏"发出去之后:对端关了(或入站字节流切帧出错),等 27 时读不到任何帧
                if (peerClosed)
                {
                    rig.Port.CurrentNet.ClosePeer();
                }
                else
                {
                    rig.Port.CurrentNet.FaultFraming();
                }
            }
            return Array.Empty<CombatKit.ServerFrame>();
        });
        rig.Start();

        rig.Flow.OnlineStartDungeon(rig.Entries[0], 1);
        rig.PumpUntilIdle();

        Assert.Equal(new[] { 15 }, rig.Port.Commands.Select(c => c.PacketId).ToArray());
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Equal(1, rig.Port.CreateRunnerCalls);
        Assert.Contains(P + "event=leave reason=Disconnected reported=0 dropped=0 rooms=1 confirmed=na belief=maybe", rig.Logs());
        Assert.Equal(1, rig.Disconnects);
    }

    [Theory]
    [InlineData(true, true, 7000)]
    [InlineData(false, true, 3000)]
    [InlineData(true, false, 15000)]
    [InlineData(false, false, 5000)]
    public void The_leave_plan_takes_its_origin_from_the_trigger_and_its_window_from_the_options_or_the_defaults(bool playerGivesUp, bool configured, int expectedWindowMs)
    {
        // 保护:控制器交给离开计划的"来源"与"两个窗口"。玩家放弃 → 来源 UserGiveUp、窗口取战斗选项里的放弃上限(没配时缺省 15 秒);
        // 房间中止 → 来源 AutoAbort、窗口取流程选项里注入的短窗口(没配时缺省 5 秒)。
        // 窗口只有等到点才看得出来,缺省值要等 5 秒与 15 秒,所以直接读控制器此刻算出的计划(LeavePlan 观察口);
        // 配置值取 7 秒与 3 秒,与两个缺省值都不同,四个组合各占一行:来源取错、窗口取错或传反、缺省值取错,都会红。
        using var rig = new Rig(o =>
        {
            o.CombatOptions = configured ? FightOptions(giveUpTimeoutMs: 7000) : null;
            o.LeaveShortWindow = configured ? TimeSpan.FromMilliseconds(3000) : (TimeSpan?)null;
        });
        ServeRoomDungeon(rig);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);

        if (playerGivesUp)
        {
            rig.Ctrl.RequestGiveUpDungeon();
        }
        else
        {
            run.Abort(HostedAbort.MoveTimeout);
            rig.Poll();
        }

        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        DungeonLeavePlan plan = rig.Ctrl.LeavePlan;
        Assert.Equal(playerGivesUp ? DungeonLeaveOrigin.UserGiveUp : DungeonLeaveOrigin.AutoAbort, plan.Origin);
        Assert.Equal(DungeonLeaveAction.SendAndAwait, plan.Action);
        Assert.Equal(TimeSpan.FromMilliseconds(expectedWindowMs), plan.Window);
        rig.PumpUntilIdle();
        Assert.Equal(1, GiveUpCommands(rig));
    }

    [Fact]
    public void A_fight_that_ends_by_itself_leaves_as_an_auto_abort_and_waits_only_the_short_window()
    {
        // 保护:战斗在房间还在跑的时候自己收了场(这里是整局超时到点,结局 Timeout),本端决定离开,来源是自动中止(不是玩家放弃):
        // 战斗跑器已经收场,1/45 由补起的只离开跑器发,等回城串的窗口取短窗口,不取玩家放弃的放弃上限。
        // 窗口只有等到点才看得出来,所以读控制器此刻算出的离开计划(LeavePlan 观察口):放弃上限 7 秒、短窗口 3 秒,来源或窗口取错都会红
        // (与上面那条同一个观察法,那条覆盖的是房间中止的触发点,这条覆盖战斗自己收场的触发点)。
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(giveUpTimeoutMs: 7000);
            o.CombatOptions.OverallTimeout = TimeSpan.FromMilliseconds(150);
            o.LeaveShortWindow = TimeSpan.FromMilliseconds(3000);
        });
        ServeRoomDungeon(rig);
        EnterDungeon(rig);

        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.GivingUp);
        DungeonLeavePlan plan = rig.Ctrl.LeavePlan;
        Assert.Equal(DungeonLeaveOrigin.AutoAbort, plan.Origin);
        Assert.Equal(DungeonLeaveAction.SendAndAwait, plan.Action);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), plan.Window);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=Timeout reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.Contains(P + "event=fail reason=Timeout step=Combat", rig.Logs());
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_failed_rooms_reason_word_does_not_follow_the_controller_into_the_next_runs_abort()
    {
        // 保护:房间失败(复活倒计时走完,不是被宿主放弃)的中止收场,"离开""失败"两行的原因词沿用旧路径的 Cancelled——这个覆盖词只属于那一局。
        // 同一个控制器上的下一局如果是战斗整段超时的中止,两行的原因词必须是它自己的 Timeout;覆盖词没随上一局清掉,第二局就还写着 Cancelled。
        // 第一局收场之后才把整段超时配上(第一局不能被它抢先收场);第二局配 400 毫秒,够 EnterDungeon 在它到点之前看到"副本里"。
        using var rig = new Rig(o => o.CombatOptions = FightOptions());
        ServeRoomDungeon(rig);

        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);
        run.Room.Revive = new HeroRevive(null, new ReviveCoins(0));
        run.Room.Revive.Begin();
        run.Room.Revive.Tick(HeroRevive.CountdownMs);
        Assert.True(run.Failed);
        Assert.False(run.Aborted);
        rig.Ctrl.Poll(rig.NowMs);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        rig.PumpUntilIdle();

        Assert.Contains(P + "event=leave reason=Cancelled reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.Contains(P + "event=fail reason=Cancelled step=Combat", rig.Logs());
        Assert.Equal(GameStage.Town, rig.Flow.Stage);

        rig.Options.CombatOptions.OverallTimeout = TimeSpan.FromMilliseconds(400);
        EnterDungeon(rig);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Contains(P + "event=leave reason=Timeout reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.Contains(P + "event=fail reason=Timeout step=Combat", rig.Logs());
        Assert.Equal(2, GiveUpCommands(rig));
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void A_leave_result_does_not_follow_the_controller_into_the_next_run_whose_combat_gives_up_on_its_own()
    {
        // 保护:放弃回城收场读的是"这一局"的战斗结果。第一局 1/15 石沉大海(信念 Maybe):控制器补发 1/45,短窗口里也没等到回城串,
        // 只离开的跑器以 Timeout 收场——控制器手里留下了这一局的"离开结果",它必须随这一局清掉。
        // 第二局进了副本,宿主绕过控制器直接叫战斗跑器放弃(服务端这回回了回城串),战斗以 GaveUp 收场而控制器还停在副本里:
        // 这条路上没有"放弃中"那一步给离开结果赋值,收场读到的只能是这一局自己的战斗结果——"离开"行原因 GaveUp,不亮"超时"提示。
        // 离开结果没清掉的话,第二局会读到第一局的 Timeout,写成 reason=Timeout、还亮出"超时"提示。
        using var rig = new Rig(o => o.CombatOptions = FightOptions());
        rig.Port.SetResponder((_, _, _) => Array.Empty<CombatKit.ServerFrame>());   // 第一局:服务端一声不吭
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        Assert.Contains(P + "event=leave reason=Timeout reported=0 dropped=0 rooms=0 confirmed=false belief=maybe", rig.Logs());
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);

        ServeRoomDungeon(rig);   // 第二局:正常进图,1/45 回标准回城串
        EnterDungeon(rig);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.True(rig.LastContext.CombatRunner.PostGiveUp());
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Contains(P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1", rig.Logs());
        Assert.Equal(1, rig.Logs().Count(l => l.Contains("rooms=1", StringComparison.Ordinal) && l.Contains("event=leave", StringComparison.Ordinal)));
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Disconnects);
    }

    // ---------- 合并与只发一次 ----------

    [Fact]
    public void Triggers_that_arrive_while_a_leave_is_in_flight_merge_into_it_and_the_1_45_is_never_resent()
    {
        // 保护:玩家放弃已经在途时,再按一次放弃、房间又被中止,都并进这一次离开——1/45 整个过程只发一次。
        // 服务端不回(放弃窗口 600 毫秒到点)只是为了把这一次离开拖在途中,让后面两个触发有机会进来。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(giveUpTimeoutMs: 600);
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);

        rig.Ctrl.RequestGiveUpDungeon();
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        rig.Ctrl.RequestGiveUpDungeon();
        run.Abort(HostedAbort.MoveTimeout);
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(1, rig.Logs().Count(l => l.Contains("event=leave", StringComparison.Ordinal)));
    }

    [Fact]
    public void An_abort_that_started_the_leave_swallows_a_later_player_give_up()
    {
        // 保护:房间中止先触发了离开(阶段进入"放弃中"),之后玩家再放弃:被吞掉,不重发 1/45、不另起一次离开;
        // 收场仍按中止记(原因 MoveTimeout、记一次失败),不记成放弃回城。
        using var rig = new Rig();
        ServeRoomDungeon(rig);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);

        run.Abort(HostedAbort.MoveTimeout);
        rig.Poll();
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpUntilIdle();

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=MoveTimeout reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.Equal(0, rig.Flow.GiveUps);
        Assert.Equal(1, rig.Flow.Failures);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
    }

    // ---------- 服务端先踢人 ----------

    [Fact]
    public void A_full_return_string_while_fighting_without_a_local_1_45_is_a_server_kick_and_lands_in_town_without_sending_one()
    {
        // 保护(设计决定 6):战斗中本端没发 1/45,却收到完整回城串(0/23 + 0/24):服务端先把人踢回了城镇——
        // 不再发 1/45(服务端已在城镇,发了也被忽略)、不等放弃超时,直接回城镇;"离开"行原因 ServerKicked、confirmed=true belief=in;
        // 这不是本端的失败(没有 fail 行),提示按"中止"弹。
        using var rig = new Rig(o => o.CombatOptions = FightOptions(stopOnServerReturn: true));
        ServeRoomDungeon(rig);
        EnterDungeon(rig);

        foreach (CombatKit.ServerFrame frame in ReturnStringFrames())
        {
            rig.Port.CurrentNet.Enqueue(frame);
        }
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=ServerKicked reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=fail", StringComparison.Ordinal));
        Assert.Equal(DungeonSelectNoticeKind.Aborted, rig.Ctrl.ActiveNotice?.Kind);
        Assert.Equal("online abort ServerKicked", Reasons(rig.Flow).Last());
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void Without_the_stop_on_server_return_option_a_return_string_in_the_fight_is_not_taken_for_a_kick()
    {
        // 保护:默认(选项关)的战斗里,回城串不会被当成踢人——战斗照旧、不回城、不发 1/45(旧行为不变;只有宿主打开选项才识别)。
        using var rig = new Rig(o => o.CombatOptions = FightOptions(stopOnServerReturn: false));
        ServeRoomDungeon(rig);
        EnterDungeon(rig);

        foreach (CombatKit.ServerFrame frame in ReturnStringFrames())
        {
            rig.Port.CurrentNet.Enqueue(frame);
        }
        StepRig(rig, 30);

        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=leave", StringComparison.Ordinal));
    }
}
