using System.Diagnostics;
using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 统一离开副本过程在 Net 层的三样东西:带窗口的放弃请求 <see cref="OnlineDungeonCombatRunner.PostGiveUp(TimeSpan)"/>、
/// "只离开"的一次运行 <see cref="OnlineDungeonCombatRunner.RunLeaveOnlyAsync"/>(没进过战斗或战斗跑器已收场时仍要让服务端放人)、
/// 以及"服务端先踢人"的识别(选项 <see cref="OnlineDungeonCombatOptions.StopOnServerReturn"/> 与结局 <see cref="OnlineDungeonCombatOutcome.ServerReturned"/>)。
/// 全部用合成数据与假会话,不连真服。
/// </summary>
public class OnlineDungeonLeaveOnlyTests
{
    // 回城串的三个帧(合成载荷;0/2 的载荷是线上的压缩形态)
    private static CombatKit.ServerFrame F23() => GiveUpKit.Noti23();

    private static CombatKit.ServerFrame F24() => GiveUpKit.Noti24();

    private static CombatKit.ServerFrame F2() => GiveUpKit.Noti2();

    /// <summary>收到 1/45 就回真服实测形状的回城串(0/24 加 0/2,中间夹无关帧)。</summary>
    private static CombatFakeSession SessionReturningOnGiveUp()
    {
        return new CombatFakeSession
        {
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 45
                ? new[] { CombatKit.Unrelated(912), F24(), CombatKit.Unrelated(913), F2() }
                : null,
        };
    }

    /// <summary>同步调用 RunLeaveOnlyAsync(参数与"只能跑一次"的检查都是同步抛出,不是返回出错的任务)。</summary>
    private static void StartLeaveOnly(OnlineDungeonCombatRunner runner, TimeSpan window)
    {
        _ = runner.RunLeaveOnlyAsync(window, null);
    }

    private static OnlineDungeonCombatRunner NewRunner(CombatFakeSession session, OnlineDungeonCombatOptions options = null)
    {
        return new OnlineDungeonCombatRunner(session, null, options ?? CombatKit.Options(overallSeconds: null));
    }

    // ───────────────────────────── 枚举与缺省 ─────────────────────────────

    [Fact]
    public void The_new_outcome_is_appended_after_GaveUp_and_the_option_defaults_to_off()
    {
        Assert.Equal(7, (int)OnlineDungeonCombatOutcome.GaveUp);
        Assert.Equal(8, (int)OnlineDungeonCombatOutcome.ServerReturned);
        Assert.False(new OnlineDungeonCombatOptions().StopOnServerReturn);
    }

    // ───────────────────────────── PostGiveUp(TimeSpan) ─────────────────────────────

    [Fact]
    public void PostGiveUp_with_a_window_validates_the_window()
    {
        var runner = NewRunner(new CombatFakeSession());

        Assert.Throws<ArgumentOutOfRangeException>(() => runner.PostGiveUp(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => runner.PostGiveUp(TimeSpan.FromMilliseconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => runner.PostGiveUp(TimeSpan.FromMilliseconds(2147483648)));
        // 上界:恰好 int.MaxValue 毫秒被接受(此前三次被拒的调用不占请求)
        Assert.True(runner.PostGiveUp(TimeSpan.FromMilliseconds(2147483647)));
    }

    [Fact]
    public async Task A_windowed_give_up_times_out_at_its_own_window_not_at_GiveUpTimeout()
    {
        var session = new CombatFakeSession();                      // 不回任何回城串
        OnlineDungeonCombatOptions options = CombatKit.Options(overallSeconds: null);
        options.GiveUpTimeout = TimeSpan.FromSeconds(60);
        var runner = new OnlineDungeonCombatRunner(session, null, options);

        Assert.True(runner.PostGiveUp(TimeSpan.FromMilliseconds(200)));
        var watch = Stopwatch.StartNew();
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(2), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);
        Assert.InRange(watch.ElapsedMilliseconds, 150, 15000);
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public async Task A_windowed_give_up_still_completes_when_the_return_string_arrives_in_time()
    {
        CombatFakeSession session = SessionReturningOnGiveUp();
        var runner = NewRunner(session);

        Assert.True(runner.PostGiveUp(TimeSpan.FromSeconds(5)));
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(2), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public async Task Only_the_first_give_up_request_counts_and_a_later_window_does_not_replace_the_window()
    {
        // 先请求带窗口的,后面的无窗口与长窗口请求都返回 false、窗口不变
        var session = new CombatFakeSession();
        OnlineDungeonCombatOptions options = CombatKit.Options(overallSeconds: null);
        options.GiveUpTimeout = TimeSpan.FromSeconds(60);
        var windowed = new OnlineDungeonCombatRunner(session, null, options);
        Assert.True(windowed.PostGiveUp(TimeSpan.FromMilliseconds(150)));
        Assert.False(windowed.PostGiveUp());
        Assert.False(windowed.PostGiveUp(TimeSpan.FromSeconds(60)));
        OnlineDungeonCombatResult first = await GatewayTestSupport.Bounded(windowed.RunAsync(CombatKit.Map(2), null), 20);
        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, first.Outcome);

        // 先请求无窗口的(用选项里的 GiveUpTimeout = 200 毫秒),后面带 60 秒窗口的请求返回 false、不改窗口
        var session2 = new CombatFakeSession();
        OnlineDungeonCombatOptions options2 = CombatKit.Options(overallSeconds: null);
        options2.GiveUpTimeout = TimeSpan.FromMilliseconds(200);
        var plain = new OnlineDungeonCombatRunner(session2, null, options2);
        Assert.True(plain.PostGiveUp());
        Assert.False(plain.PostGiveUp(TimeSpan.FromSeconds(60)));
        OnlineDungeonCombatResult second = await GatewayTestSupport.Bounded(plain.RunAsync(CombatKit.Map(2), null), 20);
        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, second.Outcome);
    }

    [Fact]
    public async Task PostGiveUp_with_a_window_returns_false_once_the_run_has_ended()
    {
        CombatFakeSession session = SessionReturningOnGiveUp();
        var runner = NewRunner(session);
        runner.PostGiveUp();
        await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(1), null), 20);

        Assert.True(runner.Ended);
        Assert.False(runner.PostGiveUp(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task A_run_that_ended_without_any_give_up_request_refuses_both_kinds_of_give_up_request()
    {
        // 这一局是被取消收场的,放弃请求的槽位还是空的:拒收只能靠"已经结束"这一条
        // (上一条测试里槽位早被先前的放弃请求占了,即使不看"已经结束"也返回 false,测不出这条)
        var runner = NewRunner(new CombatFakeSession());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(1), null, cts.Token), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Cancelled, r.Outcome);
        Assert.True(runner.Ended);
        Assert.False(runner.PostGiveUp(TimeSpan.FromSeconds(1)));
        Assert.False(runner.PostGiveUp());
    }

    // ───────────────────────────── RunLeaveOnlyAsync ─────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_leave_only_run_sends_one_empty_1_45_and_nothing_else_and_ends_GaveUp_on_the_return_string(bool pairIs24Then2)
    {
        var session = new CombatFakeSession
        {
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 45
                ? (pairIs24Then2 ? new[] { F24(), F2() } : new[] { F23(), F24() })
                : null,
        };
        var events = new List<OnlineCombatEvent>();
        OnlineDungeonCombatOptions options = CombatKit.Options(overallSeconds: null);
        options.OnEvent = events.Add;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(5), log.Add), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        Assert.Single(session.Sent);                                   // 只有这一条命令:没有击杀、结算、换房或装载完成
        Assert.Equal(1, session.Commands(45));
        Assert.Empty(session.Sent.Single().Payload);
        Assert.Equal(0, r.Monsters);
        Assert.Equal(OnlineCombatPhase.Fighting, r.Phase);
        Assert.Single(events, e => e.Kind == OnlineCombatEventKind.GiveUpSent);
        Assert.Single(events, e => e.Kind == OnlineCombatEventKind.ReturnedToTown);
        Assert.Contains("DNF_NET stage=combat event=GiveUpSent", log.Lines);
        Assert.Contains(log.Lines, l => l.StartsWith("DNF_NET stage=combat ended outcome=GaveUp "));
        Assert.True(runner.Ended);
    }

    [Fact]
    public async Task A_leave_only_run_times_out_at_its_window_when_no_return_string_comes()
    {
        var session = new CombatFakeSession();
        OnlineDungeonCombatOptions options = CombatKit.Options(overallSeconds: null);
        options.GiveUpTimeout = TimeSpan.FromSeconds(60);               // 窗口是传进来的,不是这个
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();

        var watch = Stopwatch.StartNew();
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromMilliseconds(250), log.Add), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);
        Assert.InRange(watch.ElapsedMilliseconds, 200, 15000);
        Assert.Equal(1, session.Commands(45));                          // 从不重发
        Assert.Single(session.Sent);
        Assert.Contains(log.Lines, l => l.StartsWith("DNF_NET stage=combat ended outcome=Timeout "));
    }

    [Fact]
    public async Task A_leave_only_run_keeps_answering_heartbeats_while_it_waits()
    {
        var session = new CombatFakeSession
        {
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 45
                ? new[] { CombatKit.Heartbeat(), CombatKit.Heartbeat(), F24(), F2() }
                : null,
        };
        var runner = NewRunner(session);

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(5), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        Assert.Equal(2, r.HeartbeatsAnswered);
        Assert.Equal(2, session.Commands(0));
    }

    [Fact]
    public async Task A_leave_only_run_reports_ConnectionClosed_when_the_peer_hangs_up_while_waiting()
    {
        var session = new CombatFakeSession();
        session.Respond = (cls, id, payload) =>
        {
            if (cls == PacketClass.Cmd && id == 45)
            {
                session.Closed = true;
            }
            return null;
        };
        var runner = NewRunner(session);

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(5), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.ConnectionClosed, r.Outcome);
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public async Task A_leave_only_run_reports_SendFailed_when_the_give_up_frame_cannot_be_built()
    {
        var session = new CombatFakeSession { StatusOfSend = index => FrameStatus.CipherFailed };
        var runner = NewRunner(session);

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(5), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.SendFailed, r.Outcome);
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public async Task A_leave_only_run_can_be_cancelled_and_returns_Cancelled_without_throwing()
    {
        var session = new CombatFakeSession();
        var runner = NewRunner(session);
        using var cts = new CancellationTokenSource();

        Task<OnlineDungeonCombatResult> run = runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(30), null, cts.Token);
        var watch = Stopwatch.StartNew();
        while (session.Commands(45) == 0 && watch.ElapsedMilliseconds < 5000)
        {
            await Task.Delay(5);
        }
        cts.Cancel();
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(run, 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Cancelled, r.Outcome);
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public async Task A_leave_only_run_validates_the_window_and_runs_only_once()
    {
        var runner = NewRunner(SessionReturningOnGiveUp());

        Assert.Throws<ArgumentOutOfRangeException>(() => StartLeaveOnly(runner, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => StartLeaveOnly(runner, TimeSpan.FromMilliseconds(-5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => StartLeaveOnly(runner, TimeSpan.FromMilliseconds(2147483648)));

        await GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(5), null), 20);

        Assert.Throws<InvalidOperationException>(() => StartLeaveOnly(runner, TimeSpan.FromSeconds(5)));

        // 参数错误先于"只能跑一次"报:已经跑过的跑器遇到零窗口或超大窗口,报的仍是参数错误
        Assert.Throws<ArgumentOutOfRangeException>(() => StartLeaveOnly(runner, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => StartLeaveOnly(runner, TimeSpan.FromMilliseconds(2147483648)));
    }

    [Fact]
    public async Task A_runner_that_already_ran_cannot_run_a_leave_only_pass()
    {
        CombatFakeSession session = SessionReturningOnGiveUp();
        var runner = NewRunner(session);
        runner.PostGiveUp();
        await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(1), null), 20);

        Assert.Throws<InvalidOperationException>(() => StartLeaveOnly(runner, TimeSpan.FromSeconds(1)));
        Assert.Equal(1, session.Commands(45));
    }

    // ───────────────────────────── 服务端先踢人 ─────────────────────────────

    private static OnlineDungeonCombatOptions ServerReturnOptions(double? overallSeconds = 15)
    {
        OnlineDungeonCombatOptions options = CombatKit.Options(overallSeconds: overallSeconds);
        options.StopOnServerReturn = true;
        return options;
    }

    [Fact]
    public async Task With_the_option_off_a_return_string_during_the_fight_is_still_just_passthrough()
    {
        var session = new CombatFakeSession();
        session.Push(F24(), F2());
        var runner = new OnlineDungeonCombatRunner(session, null, CombatKit.Options(overallSeconds: 0.5));

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(2), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);   // 整段上限到点,不是 ServerReturned
        Assert.Equal(2, r.PassthroughCount);
        Assert.Equal(0, session.Commands(45));
    }

    [Theory]
    [InlineData("24,2")]
    [InlineData("2,24")]
    [InlineData("23,24")]
    [InlineData("24,23")]
    public async Task With_the_option_on_a_full_return_pair_ends_the_run_as_ServerReturned_without_sending_anything(string order)
    {
        var session = new CombatFakeSession();
        foreach (string part in order.Split(','))
        {
            session.Push(part == "23" ? F23() : part == "24" ? F24() : F2());
        }
        var runner = new OnlineDungeonCombatRunner(session, null, ServerReturnOptions());
        var log = new HostTestKit.LogSink();

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(2), log.Add), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.ServerReturned, r.Outcome);
        Assert.Empty(session.Sent);                                    // 没发 1/45,也没有别的命令
        Assert.Equal(OnlineCombatPhase.Fighting, r.Phase);
        Assert.False(r.ReturnReady);
        Assert.Contains(log.Lines, l => l.StartsWith("DNF_NET stage=combat ended outcome=ServerReturned "));
    }

    [Theory]
    [InlineData("24")]
    [InlineData("24,24")]
    [InlineData("2,2")]
    [InlineData("23,2")]
    [InlineData("23")]
    public async Task With_the_option_on_anything_short_of_a_full_pair_does_not_stop_the_run(string order)
    {
        var session = new CombatFakeSession();
        foreach (string part in order.Split(','))
        {
            session.Push(part == "23" ? F23() : part == "24" ? F24() : F2());
        }
        var runner = new OnlineDungeonCombatRunner(session, null, ServerReturnOptions(overallSeconds: 0.5));

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(2), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);   // 靠整段上限收尾
        Assert.Empty(session.Sent);
    }

    [Fact]
    public async Task A_server_return_while_settling_wins_over_the_settlement_timeout()
    {
        int[] ids = CombatKit.Sequential(1);
        var server = new FakeCombatServer(ids);
        var session = new CombatFakeSession
        {
            // 结算命令发出后,服务端不回 0x22/0x23,而是把人推回城镇
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 49
                ? new[] { F24(), F2() }
                : server.Handle(cls, id, payload),
        };
        OnlineDungeonCombatOptions options = ServerReturnOptions();
        options.SettlementTimeout = TimeSpan.FromSeconds(10);
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        runner.PostKill(0);

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), null), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.ServerReturned, r.Outcome);
        Assert.Equal(OnlineCombatPhase.Settling, r.Phase);
        Assert.Equal(0, session.Commands(45));
    }

    [Fact]
    public async Task A_lone_0_24_seen_before_a_give_up_does_not_complete_the_give_up_or_the_server_return()
    {
        var session = new CombatFakeSession();                         // 1/45 之后只回 0/2:放弃判据还缺一个"放弃之后的 0/24"
        session.Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 45 ? new[] { F2() } : null;
        OnlineDungeonCombatOptions options = ServerReturnOptions(overallSeconds: null);
        options.GiveUpTimeout = TimeSpan.FromMilliseconds(300);
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        Task<OnlineDungeonCombatResult> run = runner.RunAsync(CombatKit.Map(2), null);
        session.Push(F24());                                           // 放弃之前的孤立 0/24
        var watch = Stopwatch.StartNew();
        while ((runner.Machine == null || runner.Machine.PassthroughCount < 1) && watch.ElapsedMilliseconds < 5000)
        {
            await Task.Delay(5);
        }
        Assert.True(runner.Machine.PassthroughCount >= 1, "孤立的 0/24 应当已被收下");

        Assert.True(runner.PostGiveUp());
        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(run, 20);

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);   // 放弃之前的 0/24 不算数
        Assert.Equal(1, session.Commands(45));
    }

    [Fact]
    public void The_machine_counts_the_return_frames_the_same_way_with_the_option_on_or_off()
    {
        var off = new CombatRig(2);
        var on = new CombatRig(CombatKit.Sequential(2), ServerReturnOptions());

        foreach (CombatRig rig in new[] { off, on })
        {
            Assert.Equal(OnlineCombatFrameVerdict.Passthrough, rig.Feed(F24()));
            Assert.Equal(OnlineCombatFrameVerdict.Passthrough, rig.Feed(F2()));
            Assert.Equal(2, rig.Machine.PassthroughCount);
        }
        Assert.False(off.Machine.ServerReturned);
        Assert.True(on.Machine.ServerReturned);
        Assert.Equal(off.Machine.Events.Count, on.Machine.Events.Count);   // 没有新事件
    }

    [Fact]
    public async Task Once_the_give_up_is_sent_the_server_return_flag_is_not_set_by_the_give_up_return_string()
    {
        var rig = new CombatRig(CombatKit.Sequential(2), ServerReturnOptions());
        await rig.Machine.RequestGiveUpAsync();

        rig.Feed(F24());
        rig.Feed(F2());

        Assert.True(rig.Machine.ReturnedToTown);
        Assert.False(rig.Machine.ServerReturned);
    }
}
