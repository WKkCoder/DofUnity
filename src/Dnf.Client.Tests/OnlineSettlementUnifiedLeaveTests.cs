using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// 结算控制器的"统一离开过程"(S-1,选项 <see cref="OnlineSettlementOptions.UnifiedLeaveFallback"/>)测试:
/// 选"返回城镇"的 1/75 没回应(<c>eplp_timeout</c>)、发不出去(<c>eplp_send_failed</c>)或被拒(<c>eplp_rejected</c>)时,不再"不发 1/45、不等回城串就本地回城",
/// 而是发一次 1/45、在短窗口内等回城判据:等到才落点(日志 <c>leave … confirmed=true belief=in</c> 后接 <c>town reason=confirmed</c>),
/// 等不到按"未确认"收场(不落本地、不调选定回调、关连接回登录页,日志 <c>leave … confirmed=false belief=in</c>);
/// 已经受理的 1/75 或结算通知超时路径的 1/45 等不到回城串(<c>return_wait_timeout</c>、<c>return_send_failed</c>)同样按未确认收场;
/// 选项关闭时旧行为不变;已经合规的路径(回城串到齐)不写任何 <c>leave</c> 行。
/// 全部用 <see cref="DirectRig"/>(手动逻辑时钟,无线程、无墙钟),期望值是手算的字面量。
/// 时间线:空闲轮询 1000、开始结算 1000;1016 排空 72/73 回复并发 74;1032 菜单就绪(<see cref="ReachMenu"/> 已断言);
/// 夹具里 EPLP 回复超时与回城等待都是 300 毫秒,统一离开的短窗口这里设成 200 毫秒。
/// </summary>
public sealed class OnlineSettlementUnifiedLeaveTests
{
    private const string FailEplpTimeout = P + " event=fail reason=eplp_timeout step=ReturnToTown";
    private const string FailEplpRejected8 = P + " event=fail reason=eplp_rejected step=ReturnToTown code=8";
    private const string FailEplpSendFailed = P + " event=fail reason=eplp_send_failed step=ReturnToTown";
    private const string FailReturnWaitTimeout = P + " event=fail reason=return_wait_timeout step=ReturnToTown";
    private const string FailReturnSendFailed = P + " event=fail reason=return_send_failed step=ReturnToTown";

    private const long ShortWindowMs = 200;

    /// <summary>一次统一离开场景:打开选项、短窗口 200 毫秒、挂上"未确认"回调并计数;走到菜单就绪(1032)。</summary>
    private sealed class Scene : IDisposable
    {
        public Scene(
            Action<byte[]> onEplp,
            bool unified = true,
            long shortWindowMs = ShortWindowMs,
            bool wireUnconfirmed = true,
            Func<FakeSettlementTransport, IOnlineSettlementTransport> wrapTransport = null)
        {
            IOnlineSettlementTransport wrapped = null;
            Rig = new DirectRig(o =>
            {
                o.UnifiedLeaveFallback = unified;
                o.LeaveShortWindowMs = shortWindowMs;
                if (wireUnconfirmed)
                {
                    o.OnLeaveUnconfirmed = () => Unconfirmed++;
                }
                if (wrapTransport != null)
                {
                    o.TransportFactory = _ => wrapped ??= wrapTransport(Rig.Transport);
                }
            });
            ReachMenu(Rig, onEplp);
        }

        public DirectRig Rig { get; }

        /// <summary>"未确认"回调被调用的次数。</summary>
        public int Unconfirmed { get; private set; }

        public string[] Logs => AllLogs(Rig);

        public ushort[] Sent => SentIds(Rig);

        public void Dispose() => Rig.Dispose();
    }

    private static string LeaveLine(string reason, string confirmed) => P + " event=leave reason=" + reason + " confirmed=" + confirmed + " belief=in";

    /// <summary>让 1/75 的发送得到服务端的指定回复(被拒或受理);回复在下一次轮询时被控制器读到。</summary>
    private static void ReplyTo75(DirectRig rig, Func<byte[], byte[]> reply)
    {
        rig.Transport.SetSendHandler((id, payload) =>
        {
            if (id == 75)
            {
                rig.Transport.Push(PacketClass.Cmd, 75, reply(payload));
            }
            return Task.FromResult(FrameStatus.Ok);
        });
    }

    // ----------------------------------------------------------------------------------------------
    // eplp_timeout:1/75 没回应
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void Eplp_timeout_sends_one_1_45_waits_for_the_return_string_and_lands_only_after_it_arrives()
    {
        // 保护:1/75 没回应(EPLP 超时,夹具里 300 毫秒)后不再本地回城:发一条且只发一条 1/45(空载荷),
        // 在短窗口(200 毫秒)里等回城判据;窗口内不落点;0/2 到了才落点,日志是"回退原因行 → 已确认的离开行 → 已确认的回城行",
        // 回城行写 reason=confirmed(不是旧的 eplp_timeout)、signal=noti2。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1331);   // 1032 + 299:还没到 EPLP 超时
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);

        rig.PollAt(1332);   // 1032 + 300:EPLP 超时 → 统一离开,发 1/45
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.ReturnToTown, rig.Ctrl.PendingChoice);
        Assert.Equal(OnlineSettlementNoticeKind.EplpTimeout, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Empty(rig.Transport.Sent[^1].Payload);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpTimeout), s.Logs);

        rig.PollAt(1531);   // 1332 + 199:窗口还没到,仍在等,1/45 不重发
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Empty(rig.Completed);
        Assert.Equal(0, s.Unconfirmed);

        PushNoti2(rig.Transport);
        rig.PollAt(1540);
        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpTimeout, LeaveLine("eplp_timeout", "true"), TownConfirmedByNoti2),
            s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Single(rig.Targets);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void Eplp_timeout_without_a_return_string_ends_unconfirmed_and_never_lands_locally()
    {
        // 保护:发了 1/45 却在短窗口内等不到回城判据(信念 In):不落本地(选定回调没调、没有回城落点)、释放结算出口持有、
        // 通知"未确认"回调一次(不走掉线回调);日志写原因行与"未确认"的离开行(confirmed=false belief=in),不写任何 town 行;之后再轮询什么都不再发生。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        rig.Flow.OnlineHoldDungeonExit = true;   // 假装进副本控制器正为结算菜单持有出口
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        rig.PollAt(1531);   // 1332 + 199
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);

        rig.PollAt(1532);   // 1332 + 200:窗口到点
        string[] expected = Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpTimeout, FailReturnWaitTimeout, LeaveLine("eplp_timeout", "false"));
        Assert.Equal(expected, s.Logs);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.False(rig.Flow.OnlineHoldDungeonExit);
        Assert.False(rig.Ctrl.IsActive);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Transport.FrameSubscribers);
        Assert.Equal(0, rig.Transport.DisconnectSubscribers);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        rig.PollAt(5000);
        rig.PollAt(9000);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Equal(expected, s.Logs);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    [Fact]
    public void Unconfirmed_ending_falls_back_to_the_disconnect_hook_when_no_unconfirmed_hook_is_wired()
    {
        // 保护:没配 OnLeaveUnconfirmed 时退回 OnDisconnected(外壳按掉线处理),且仍只通知一次、仍不落本地。
        using var s = new Scene(onEplp: null, wireUnconfirmed: false);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);
        rig.PollAt(1532);

        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Equal(LeaveLine("eplp_timeout", "false"), s.Logs[^1]);
        rig.PollAt(3000);
        Assert.Equal(1, rig.Disconnects);
    }

    // ----------------------------------------------------------------------------------------------
    // eplp_rejected:1/75 被拒(3 字节失败回复)
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_rejected_return_to_town_1_75_uses_the_unified_process_and_lands_after_the_return_string()
    {
        // 保护:选回城的 1/75 被拒(错误码 8)后不再"收到拒绝就本地回城"(旧的 town reason=eplp_rejected_fallback),
        // 而是发一条 1/45、等回城判据,等到才落点;离开行的原因写 eplp_rejected,回城行是 confirmed。提示种类仍按错误码(非队长)。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        ReplyTo75(rig, payload => EplpRejected(8, payload[1]));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1048);   // 读到被拒的回复 → 统一离开
        Assert.Equal(OnlineSettlementNoticeKind.EplpRejectedNotLeader, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Empty(rig.Completed);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpRejected8), s.Logs);

        PushNoti2(rig.Transport);
        rig.PollAt(1100);
        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpRejected8, LeaveLine("eplp_rejected", "true"), TownConfirmedByNoti2),
            s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    [Fact]
    public void A_rejected_return_to_town_1_75_without_a_return_string_ends_unconfirmed()
    {
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        ReplyTo75(rig, payload => EplpRejected(8, payload[1]));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1048);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        rig.PollAt(1247);   // 1048 + 199
        Assert.Equal(0, s.Unconfirmed);
        rig.PollAt(1248);   // 1048 + 200
        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpRejected8, FailReturnWaitTimeout, LeaveLine("eplp_rejected", "false")),
            s.Logs);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    [Theory]
    [InlineData(SettlementChoice.Retry)]
    [InlineData(SettlementChoice.SelectDungeon)]
    public void A_rejected_retry_or_select_dungeon_still_degrades_the_menu_and_sends_no_1_45(SettlementChoice choice)
    {
        // 保护:统一离开只管"回城"的回退;被拒的是再来一次或选其他副本时仍是降级菜单(旧行为),不发 1/45、不通知未确认、不落点。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        ReplyTo75(rig, payload => EplpRejected(8, payload[1]));
        Assert.True(rig.Ctrl.Choose(choice));
        rig.PollAt(1048);

        Assert.Equal(OnlineSettlementPhase.MenuDegraded, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.Empty(rig.Completed);
        Assert.Equal(0, s.Unconfirmed);
        Assert.DoesNotContain(s.Logs, l => l.Contains("event=leave"));
    }

    // ----------------------------------------------------------------------------------------------
    // eplp_send_failed / return_send_failed:发不出去
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_failed_1_75_send_uses_the_unified_process_and_lands_after_the_return_string()
    {
        // 保护:1/75 发送失败(连接没断)后发 1/45 并等回城判据,等到才落点(旧行为:不发 1/45、直接本地回城,reason=eplp_send_failed)。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        rig.Transport.SetSendHandler((id, _) => id == 75 ? FailedSend("status") : Task.FromResult(FrameStatus.Ok));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1048);   // 读到 1/75 发送失败 → 统一离开,发 1/45
        Assert.Equal(OnlineSettlementNoticeKind.SendFailed, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Empty(rig.Completed);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpSendFailed), s.Logs);

        PushNoti2(rig.Transport);
        rig.PollAt(1064);
        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpSendFailed, LeaveLine("eplp_send_failed", "true"), TownConfirmedByNoti2),
            s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(0, s.Unconfirmed);
    }

    [Fact]
    public void When_the_1_45_cannot_be_sent_either_the_leave_ends_unconfirmed_with_the_fallback_reason()
    {
        // 保护:回退的 1/45 也发不出去(连接没断):不再有办法确认服务端状态 → 未确认收场;离开行的原因仍是触发回退的 eplp_send_failed,
        // 另有一行 return_send_failed 的失败记录;不落本地、不重发 1/45。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        rig.Transport.SetSendHandler((id, _) => id == 75 || id == 45 ? FailedSend("status") : Task.FromResult(FrameStatus.Ok));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1048);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        rig.PollAt(1064);   // 读到 1/45 发送失败

        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpSendFailed, FailReturnSendFailed, LeaveLine("eplp_send_failed", "false")),
            s.Logs);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    [Theory]
    [InlineData(SettlementChoice.Retry, false, "eplp_timeout")]
    [InlineData(SettlementChoice.SelectDungeon, false, "eplp_timeout")]
    [InlineData(SettlementChoice.Retry, true, "eplp_send_failed")]
    [InlineData(SettlementChoice.SelectDungeon, true, "eplp_send_failed")]
    public void A_retry_or_select_dungeon_whose_1_75_gets_no_answer_or_cannot_be_sent_still_falls_back_to_the_town(
        SettlementChoice choice, bool sendFails, string cause)
    {
        // 保护:统一离开的回退落点恒为城镇,与玩家点的是什么无关:再来一次/选其他副本的 1/75 没回应(EPLP 超时)或发不出去时,
        // 回退发一条 1/45、等回城判据,待选择被改成"回城镇"——等到回城串按回城落点(选定回调只收到回城镇,不重新进图、不回选图),
        // 离开行的原因仍是触发回退的那个。待选择没改的话,等到回城串后会按玩家原来点的选择落点。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        if (sendFails)
        {
            rig.Transport.SetSendHandler((id, _) => id == 75 ? FailedSend("status") : Task.FromResult(FrameStatus.Ok));
        }
        Assert.True(rig.Ctrl.Choose(choice));
        Assert.Equal(choice, rig.Ctrl.PendingChoice);

        rig.PollAt(sendFails ? 1048 : 1332);   // 读到发送失败 / EPLP 超时(1032 + 300) → 统一离开,发 1/45
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.ReturnToTown, rig.Ctrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Empty(rig.Completed);

        PushNoti2(rig.Transport);
        rig.PollAt(sendFails ? 1064 : 1340);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(LeaveLine(cause, "true"), s.Logs[^2]);
        Assert.Equal(TownConfirmedByNoti2, s.Logs[^1]);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    // ----------------------------------------------------------------------------------------------
    // 宿主日志回调重入轮询(与 OnlineSettlementGapA7ReentrantPollTests 同一类防线:"绝不重发"与"只通知一次"在重入下也成立)
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_host_log_callback_that_reenters_poll_on_the_eplp_timeout_line_cannot_make_the_fallback_send_a_second_1_45()
    {
        // 保护:1/75 超时的失败行写出之后、统一离开开始之前,宿主日志回调若重入轮询,内层看到的阶段还是等 EPLP 回复、同样到点,
        // 会整套走完统一离开并发出 1/45;外层随后才调到统一离开的入口——此时只有"这次结算里 1/45 已经发过"的标志能拦住第二条:
        // 外层按未确认收场(离开行 confirmed=false、未确认回调一次),命令只发了一条。
        // (没有这道标志——不拦,或内层发完没置位——外层会再发一条 1/45,发送序列变成 …,45,45。)
        int reentries = 0;
        int unconfirmed = 0;
        DirectRig rig = null;
        rig = new DirectRig(o =>
        {
            o.UnifiedLeaveFallback = true;
            o.LeaveShortWindowMs = ShortWindowMs;
            o.OnLeaveUnconfirmed = () => unconfirmed++;
            o.Log = line =>
            {
                rig.Logs.Add(line);
                if (line == FailEplpTimeout && reentries == 0)
                {
                    reentries++;
                    rig.Ctrl.Poll(rig.NowMs, 0);   // 宿主日志回调里重入轮询(只在第一次写出"EPLP 超时"时触发一次)
                }
            };
        });
        using var owned = rig;
        ReachMenu(rig);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1332);   // 1032 + 300:EPLP 超时

        Assert.Equal(1, reentries);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, SentIds(rig));   // 1/45 只有一条
        Assert.Equal(
            Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpTimeout, FailEplpTimeout, LeaveLine("eplp_timeout", "false")),
            AllLogs(rig));
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.False(rig.Ctrl.IsActive);
    }

    [Fact]
    public void A_host_log_callback_that_reenters_poll_on_the_unconfirmed_leave_line_notifies_the_host_only_once()
    {
        // 保护:"未确认"收场写出离开行之后、结算状态还没复位之前,宿主日志回调若重入轮询,内层看到的阶段还是等回城串、同样到点,
        // 会整套走完未确认收场并通知宿主;外层随后才算"要不要通知"——只有"已通知过"的标志能拦住第二次:未确认回调恰一次、断线回调 0 次。
        // (没有这道标志——外层不看它,或内层收场时没记它——外层会再通知一次,未确认回调变成两次。)
        int reentries = 0;
        int unconfirmed = 0;
        DirectRig rig = null;
        rig = new DirectRig(o =>
        {
            o.UnifiedLeaveFallback = true;
            o.LeaveShortWindowMs = ShortWindowMs;
            o.OnLeaveUnconfirmed = () => unconfirmed++;
            o.Log = line =>
            {
                rig.Logs.Add(line);
                if (line == LeaveLine("eplp_timeout", "false") && reentries == 0)
                {
                    reentries++;
                    rig.Ctrl.Poll(rig.NowMs, 0);   // 宿主日志回调里重入轮询(只在第一次写出"未确认的离开行"时触发一次)
                }
            };
        });
        using var owned = rig;
        ReachMenu(rig);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);   // EPLP 超时 → 统一离开,发 1/45
        Assert.Equal(0, unconfirmed);

        rig.PollAt(1532);   // 1332 + 200:窗口到点 → 未确认收场(离开行的回调里重入)

        Assert.Equal(1, reentries);
        Assert.Equal(1, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Equal(
            Seq(
                StandardPreamble,
                ChooseReturnByPlayer,
                FailEplpTimeout,
                FailReturnWaitTimeout,
                LeaveLine("eplp_timeout", "false"),
                FailReturnWaitTimeout,
                LeaveLine("eplp_timeout", "false")),
            AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, SentIds(rig));
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.False(rig.Ctrl.IsActive);
    }

    // ----------------------------------------------------------------------------------------------
    // return_wait_timeout:已经发出离开命令(1/75 已受理、或结算通知超时路径的 1/45),回城串等不到
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(SettlementChoice.ReturnToTown, ChooseReturnByPlayer, "ReturnToTown")]
    [InlineData(SettlementChoice.Retry, ChooseRetryByPlayer, "Retry")]
    [InlineData(SettlementChoice.SelectDungeon, ChooseSelectDungeonByPlayer, "SelectDungeon")]
    public void An_accepted_1_75_whose_return_string_never_comes_ends_unconfirmed_without_a_second_command(SettlementChoice choice, string chooseLine, string step)
    {
        // 保护(审计 L-26 的结算分支):1/75 已受理(成功回复 [1,1,命令])却等不到回城串(回城等待 300 毫秒):
        // 统一离开把"等不到"也按未确认收场(三个选择一样),不再本地落点;不额外发 1/45(离开命令已经发过一次)。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        ReplyTo75(rig, payload => EplpOk(payload[1]));
        Assert.True(rig.Ctrl.Choose(choice));

        rig.PollAt(1048);   // 读到受理 → 等回城串(300 毫秒,从 1048 起算)
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        rig.PollAt(1347);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);

        rig.PollAt(1348);
        string fail = P + " event=fail reason=return_wait_timeout step=" + step;
        Assert.Equal(Seq(StandardPreamble, chooseLine, fail, LeaveLine("return_wait_timeout", "false")), s.Logs);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.False(rig.Flow.OnlineHoldDungeonExit);
    }

    [Fact]
    public void A_timed_out_settlement_whose_1_45_gets_no_return_string_ends_unconfirmed()
    {
        // 保护(审计 L-10 的超时分支):结算通知超时的菜单上选回城发的那条 1/45 等不到回城串(300 毫秒,从 1000 起算):按未确认收场,不再本地回城;
        // 1/45 仍只发一条。回城串到了的合规路径不受影响(见下一条测试)。
        int unconfirmed = 0;
        using var rig = new DirectRig(o =>
        {
            o.UnifiedLeaveFallback = true;
            o.LeaveShortWindowMs = ShortWindowMs;
            o.OnLeaveUnconfirmed = () => unconfirmed++;
        });
        rig.PollAt(1000);
        rig.StartSettlement(timedOut: true);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        Assert.Equal(new ushort[] { 45 }, SentIds(rig));

        rig.PollAt(1299);
        Assert.Equal(0, unconfirmed);
        rig.PollAt(1300);

        Assert.Equal(1, unconfirmed);
        Assert.Equal(
            new[] { ShowTimedOut, TimeoutNotice, ChooseReturnByPlayer, FailReturnWaitTimeout, LeaveLine("return_wait_timeout", "false") },
            AllLogs(rig));
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(new ushort[] { 45 }, SentIds(rig));
    }

    [Fact]
    public void A_timed_out_settlement_whose_1_45_is_answered_in_time_lands_without_any_leave_line()
    {
        using var rig = new DirectRig(o =>
        {
            o.UnifiedLeaveFallback = true;
            o.LeaveShortWindowMs = ShortWindowMs;
        });
        rig.Transport.SetSendHandler((id, _) =>
        {
            if (id == 45)
            {
                PushNoti2(rig.Transport);
            }
            return Task.FromResult(FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement(timedOut: true);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1016);

        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(new[] { ShowTimedOut, TimeoutNotice, ChooseReturnByPlayer, TownConfirmedByNoti2 }, AllLogs(rig));
        Assert.Equal(new ushort[] { 45 }, SentIds(rig));
    }

    // ----------------------------------------------------------------------------------------------
    // 连接已断、合规路径、选项关闭、窗口取值、状态复位
    // ----------------------------------------------------------------------------------------------

    /// <summary>可以"再读几次还没断、之后就断"的传输包装:模拟连接恰好死在"控制器查过连接"与"决定怎么离开"之间。</summary>
    private sealed class DiesAfterReads : IOnlineSettlementTransport
    {
        private readonly FakeSettlementTransport _inner;
        private int _aliveReads = int.MaxValue;

        public DiesAfterReads(FakeSettlementTransport inner) => _inner = inner;

        public void Arm(int aliveReads) => _aliveReads = aliveReads;

        public bool IsDisconnected
        {
            get
            {
                if (_aliveReads > 0)
                {
                    _aliveReads--;
                    return _inner.IsDisconnected;
                }
                return true;
            }
        }

        public event Action<PacketClass, int, byte[]> FrameReceived
        {
            add => _inner.FrameReceived += value;
            remove => _inner.FrameReceived -= value;
        }

        public event Action<OnlineDisconnectReason> Disconnected
        {
            add => _inner.Disconnected += value;
            remove => _inner.Disconnected -= value;
        }

        public Task<FrameStatus> SendCommandAsync(ushort packetId, byte[] payload, CancellationToken cancellationToken)
            => _inner.SendCommandAsync(packetId, payload, cancellationToken);

        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public void A_connection_that_dies_before_the_decision_sends_no_1_45_and_takes_the_disconnect_ending()
    {
        // 保护:决策时连接已断(任何信念)→ 不发任何命令,走既有的断线收场(OnDisconnected 一次,不是"未确认"回调),离开行 confirmed=na。
        DiesAfterReads flip = null;
        using var s = new Scene(onEplp: null, wrapTransport: t => flip = new DiesAfterReads(t));
        DirectRig rig = s.Rig;
        Assert.NotNull(flip);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1331);

        flip.Arm(1);        // 轮询开头查连接读一次(没断),决策时再读一次(已断)
        rig.PollAt(1332);

        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.Equal(
            Seq(
                StandardPreamble,
                ChooseReturnByPlayer,
                FailEplpTimeout,
                P + " event=leave reason=eplp_timeout confirmed=na belief=in",
                P + " event=fail reason=disconnected step=WaitingEplpReply"),
            s.Logs);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.False(rig.Flow.OnlineHoldDungeonExit);
    }

    [Theory]
    [InlineData(false, "eplp_timeout")]
    [InlineData(true, "eplp_send_failed")]
    public void A_connection_that_dies_after_the_1_45_went_out_still_ends_unconfirmed_by_the_decision_made_when_it_was_sent(
        bool the1_45SendFails, string cause)
    {
        // 保护:回退的计划(信念 In、连接活着、发 1/45)在发命令那一刻定下,"未确认"收场用的就是这份计划,不重新决策:
        // 之后连接恰好死在"这一轮已经查过连接"与"收场"之间(模拟:轮询开头查过一次、发送结果检查再查一次都没断,收场时再读就是已断),
        // 离开行仍写 confirmed=false(命令发过、没等到——这是事实),不是重新决策出的 na("没发任何命令",与事实不符);
        // 仍走"未确认"收场(未确认回调一次,不是断线回调);已断的连接留给下一轮的断线检查。
        DiesAfterReads flip = null;
        using var s = new Scene(onEplp: null, wrapTransport: t => flip = new DiesAfterReads(t));
        DirectRig rig = s.Rig;
        Assert.NotNull(flip);
        if (the1_45SendFails)
        {
            rig.Transport.SetSendHandler((id, _) => id == 75 || id == 45 ? FailedSend("status") : Task.FromResult(FrameStatus.Ok));
        }
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(the1_45SendFails ? 1048 : 1332);   // 统一离开:发出 1/45
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
        Assert.Equal(0, s.Unconfirmed);

        flip.Arm(the1_45SendFails ? 2 : 1);
        rig.PollAt(the1_45SendFails ? 1064 : 1532);   // 1/45 发送失败被读到 / 回城等待的窗口(200 毫秒)到点 → 未确认收场

        Assert.Equal(LeaveLine(cause, "false"), s.Logs[^1]);
        Assert.Equal(1, s.Unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);
    }

    [Fact]
    public void Without_a_fallback_plan_in_hand_a_connection_that_dies_right_before_the_unconfirmed_ending_takes_the_disconnect_ending()
    {
        // 保护:没有回退计划在手时(这里是已受理的 1/75 等不到回城串,不是统一离开的回退),"未确认"收场先重新决策:
        // 连接恰好死在"轮询开头查过连接"与"收场"之间 → 决策是"不发命令、断线收场":写 confirmed=na 的离开行,
        // 按既有断线收场(失败行 reason=disconnected、断线回调一次),不走"未确认"回调,不落本地。
        DiesAfterReads flip = null;
        using var s = new Scene(onEplp: null, wrapTransport: t => flip = new DiesAfterReads(t));
        DirectRig rig = s.Rig;
        Assert.NotNull(flip);
        ReplyTo75(rig, payload => EplpOk(payload[1]));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1048);   // 读到受理 → 等回城串(300 毫秒,从 1048 起算)
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);

        flip.Arm(1);        // 轮询开头查连接读一次(没断),收场时再读一次(已断)
        rig.PollAt(1348);

        Assert.Equal(
            Seq(
                StandardPreamble,
                ChooseReturnByPlayer,
                FailReturnWaitTimeout,
                P + " event=leave reason=return_wait_timeout confirmed=na belief=in",
                P + " event=fail reason=disconnected step=WaitingServerReturn"),
            s.Logs);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Empty(rig.Completed);
        Assert.Empty(rig.Targets);
        Assert.False(rig.Ctrl.IsActive);
    }

    [Fact]
    public void A_1_75_answered_in_time_with_the_return_string_writes_no_leave_line_and_sends_no_1_45()
    {
        // 保护:合规路径(1/75 受理 + 回城串)不受统一离开影响:日志与旧行为逐行相同,不发 1/45,不写 leave 行。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        rig.Transport.SetSendHandler((id, payload) =>
        {
            if (id == 75)
            {
                ConfirmWithNoti2(rig.Transport, payload);
            }
            return Task.FromResult(FrameStatus.Ok);
        });
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1048);

        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, TownConfirmedByNoti2), s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.Equal(0, s.Unconfirmed);
    }

    [Fact]
    public void A_return_string_that_arrives_in_the_same_tick_as_the_eplp_timeout_wins_and_no_1_45_is_sent()
    {
        // 保护:回城判据先于超时检查:同一轮里既有回城串又到了 EPLP 超时点,按"已确认"落点,不发 1/45、不写 leave 行。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1331);
        PushNoti2(rig.Transport);
        rig.PollAt(1332);

        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, TownConfirmedByNoti2), s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.Equal(0, s.Unconfirmed);
    }

    [Fact]
    public void With_the_option_off_an_eplp_timeout_still_lands_locally_without_a_1_45()
    {
        // 保护(默认行为不变):选项缺省关,1/75 没回应仍是旧行为:不发 1/45、直接本地回城(reason=eplp_timeout、signal=timeout_fallback),不触发未确认回调。
        using var s = new Scene(onEplp: null, unified: false);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);

        Assert.Equal(
            Seq(
                StandardPreamble,
                ChooseReturnByPlayer,
                FailEplpTimeout,
                P + " event=town reason=eplp_timeout area=pre_dungeon signal=timeout_fallback"),
            s.Logs);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, s.Sent);
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(0, rig.Disconnects);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_non_positive_short_window_means_the_5_second_default(long configured)
    {
        // 保护:LeaveShortWindowMs 非正数取缺省 5000 毫秒:到点前一毫秒仍在等,到点才按未确认收场。
        using var s = new Scene(onEplp: null, shortWindowMs: configured);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        rig.PollAt(6331);   // 1332 + 4999
        Assert.Equal(0, s.Unconfirmed);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        rig.PollAt(6332);   // 1332 + 5000
        Assert.Equal(1, s.Unconfirmed);
        Assert.Equal(LeaveLine("eplp_timeout", "false"), s.Logs[^1]);
    }

    [Fact]
    public void Option_defaults_are_off_with_a_5_second_window_and_no_unconfirmed_hook()
    {
        var options = new OnlineSettlementOptions();
        Assert.False(options.UnifiedLeaveFallback);
        Assert.Equal(5000L, OnlineSettlementOptions.DefaultLeaveShortWindowMs);
        Assert.Equal(5000L, options.LeaveShortWindowMs);
        Assert.Null(options.OnLeaveUnconfirmed);
    }

    [Fact]
    public void Late_1_75_replies_during_the_unified_wait_change_nothing()
    {
        // 保护:统一离开等回城串期间,迟到的 1/75 成功或被拒回复(控制器已不在等 EPLP 回复)被忽略:不重复写被拒行、不再发命令、不改阶段;之后回城串到了照常落点。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        rig.Transport.Push(PacketClass.Cmd, 75, EplpRejected(8, 2));
        rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(2));
        rig.PollAt(1340);
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer, FailEplpTimeout), s.Logs);
        Assert.Equal(new ushort[] { 72, 73, 74, 75, 45 }, s.Sent);

        PushNoti2(rig.Transport);
        rig.PollAt(1350);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(LeaveLine("eplp_timeout", "true"), s.Logs[^2]);
    }

    [Fact]
    public void The_unified_leave_state_is_cleared_when_the_settlement_ends_so_the_next_settlement_starts_clean()
    {
        // 保护:一次结算以统一离开收场后,控制器复位:下一次结算里正常的回城确认不会误写离开行,回退里的 1/45 也能再发一次(不被上一次的"已发过"挡住)。
        using var s = new Scene(onEplp: null);
        DirectRig rig = s.Rig;
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(1332);
        PushNoti2(rig.Transport);
        rig.PollAt(1340);
        Assert.Single(rig.Completed);
        int logsAfterFirst = s.Logs.Length;
        rig.Transport.ClearSent();

        // 第二次结算:1/75 正常受理 + 0/2 → 合规路径,不写离开行,不发 1/45
        AutoAdvance(rig.Transport, CardRightBytes(1), payload => ConfirmWithNoti2(rig.Transport, payload));
        rig.PollAt(2000);
        rig.StartSettlement();
        rig.PollUntil(() => rig.Ctrl.Phase == OnlineSettlementPhase.MenuReady);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.Poll();
        Assert.Equal(2, rig.Completed.Count);
        Assert.DoesNotContain(s.Logs.Skip(logsAfterFirst), l => l.Contains("event=leave"));
        Assert.DoesNotContain(45, SentIds(rig).Select(id => (int)id));

        // 第三次结算:1/75 没回应 → 回退里的 1/45 再发一次(第一次结算发过的不挡它)
        rig.Transport.ClearSent();
        AutoAdvance(rig.Transport, CardRightBytes(1), onEplp: null);
        rig.PollAt(4000);
        rig.StartSettlement();
        rig.PollUntil(() => rig.Ctrl.Phase == OnlineSettlementPhase.MenuReady);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        long chosenAt = rig.NowMs;
        rig.PollAt(chosenAt + 300);
        Assert.Equal(1, SentIds(rig).Count(id => id == 45));
        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
    }
}
