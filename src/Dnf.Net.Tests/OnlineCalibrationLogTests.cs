using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// S-3 C:战斗跑器的校准日志(<see cref="OnlineDungeonCombatOptions.CalibrationLog"/>,缺省关):另起的 <c>calib</c> 行只含序号、毫秒、布尔与计数,
/// 不含载荷内容,也不改任何既有行。毫秒一律靠测试接缝 <c>CalibrationClockMs</c> 换成假时钟,不睡眠、不看墙钟,所以期望值是手算的字面量。
/// </summary>
public class OnlineCalibrationLogTests
{
    private const string Prefix = OnlineCombatLog.Prefix;

    private static bool IsCalib(string line) => line.StartsWith(OnlineCombatLog.CalibPrefix + " ", StringComparison.Ordinal);

    // ======== C(e) 结算两段到达的序号与毫秒 ========

    [Fact]
    public void The_settlement_calibration_line_has_the_documented_shape()
    {
        Assert.Equal("DNF_NET stage=combat calib settlement seq=1 part=Result ms=120", OnlineCombatLog.CalibSettlement(1, OnlineCombatSettlementPart.Result, 120));
        Assert.Equal("DNF_NET stage=combat calib settlement seq=2 part=Reward ms=0", OnlineCombatLog.CalibSettlement(2, OnlineCombatSettlementPart.Reward, 0));
        Assert.Equal("DNF_NET stage=combat calib", OnlineCombatLog.CalibPrefix);
    }

    /// <summary>
    /// 清图后跑器发 1/49;测试把假时钟拨到 5000 让起算点读到 5000,再在 5250 放出结果段、5900 放出奖励段:
    /// 两行的序号是 1、2,段名是 Result、Reward,毫秒是 250 与 900(都从 1/49 发出那一刻算起,不是从战斗开始算起)。
    /// </summary>
    [Fact]
    public async Task The_two_settlement_parts_log_their_order_and_the_milliseconds_counted_from_the_settlement_command()
    {
        int[] ids = CombatKit.Sequential(1);
        var server = new FakeCombatServer(ids);
        var session = new CombatFakeSession
        {
            // 结算命令交给测试手动回:结果段与奖励段什么时候到,由测试和假时钟定
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 49 ? new List<CombatKit.ServerFrame>() : server.Handle(cls, id, payload),
        };
        long now = 5000;
        int clockCalls = 0;
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.CalibrationClockMs = () =>
        {
            Interlocked.Increment(ref clockCalls);
            return Interlocked.Read(ref now);
        };
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        runner.PostKill(0);

        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(49) == 1 && Volatile.Read(ref clockCalls) >= 1, "结算命令发出且起算点已读");
        Interlocked.Exchange(ref now, 5250);
        session.Push(CombatKit.Result());
        await CombatKit.WaitUntil(() => log.Lines.Any(l => l.StartsWith(OnlineCombatLog.CalibPrefix + " settlement seq=1 ", StringComparison.Ordinal)), "结果段的校准行");
        Interlocked.Exchange(ref now, 5900);
        session.Push(CombatKit.Reward());
        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        string[] lines = log.Lines;
        int sent = Array.IndexOf(lines, Prefix + " event=SettlementSent");
        Assert.True(sent >= 0, "应当有 SettlementSent 行");
        Assert.Equal(
            new[]
            {
                Prefix + " event=SettlementSent",
                Prefix + " event=SettlementArrived part=Result",
                Prefix + " calib settlement seq=1 part=Result ms=250",
                Prefix + " event=SettlementArrived part=Reward",
                Prefix + " calib settlement seq=2 part=Reward ms=900",
                Prefix + " event=ReadyToReturnToTown",
            },
            lines.Skip(sent).Take(6).ToArray());
    }

    /// <summary>
    /// 事件行有 128 行的上限,校准行不受它管:150 只怪把事件行配额用完之后,结算两段的事件行已被省掉(只剩"省了几行"的一行),两条校准行仍然在。
    /// </summary>
    [Fact]
    public async Task The_settlement_calibration_lines_survive_the_event_line_cap()
    {
        int[] ids = CombatKit.Sequential(150);
        var server = new FakeCombatServer(ids);
        var session = CombatFakeSession.ForServer(server);
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.CalibrationClockMs = () => 7;       // 恒定的假时钟:起算点与到达点相同,两段都是 0 毫秒
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        for (int i = 0; i < ids.Length; i++)
        {
            runner.PostKill(i);
        }

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), log.Add), 30);

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        string[] lines = log.Lines;
        Assert.DoesNotContain(Prefix + " event=SettlementArrived part=Result", lines);        // 配额用完了:这一行被省
        Assert.Contains(lines, l => l.StartsWith(Prefix + " events omitted=", StringComparison.Ordinal));
        Assert.Contains("DNF_NET stage=combat calib settlement seq=1 part=Result ms=0", lines);
        Assert.Contains("DNF_NET stage=combat calib settlement seq=2 part=Reward ms=0", lines);
    }

    /// <summary>
    /// 缺省关:一行 <c>calib</c> 也没有;打开之后去掉校准行的日志与关着时逐字节相同(纯观测,不改既有行)。
    /// </summary>
    [Fact]
    public async Task The_calibration_lines_are_off_by_default_and_never_change_the_other_lines()
    {
        string[] off = await RunOneMonsterFight(calibration: false);
        string[] on = await RunOneMonsterFight(calibration: true);

        Assert.DoesNotContain(off, IsCalib);
        Assert.Equal(2, on.Count(IsCalib));
        Assert.Equal(off, on.Where(l => !IsCalib(l)).ToArray());
    }

    private static async Task<string[]> RunOneMonsterFight(bool calibration)
    {
        int[] ids = CombatKit.Sequential(1);
        var server = new FakeCombatServer(ids);
        var session = CombatFakeSession.ForServer(server);
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = calibration;
        options.CalibrationClockMs = () => 0;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        runner.PostKill(0);

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), log.Add), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        return log.Lines;
    }

    // ======== C(f) 放弃回城之后回城串的到达情况 ========

    private static ReturnStringTrace Trace(params (int Id, long Ms)[] arrivals)
    {
        var trace = new ReturnStringTrace();
        foreach ((int id, long ms) in arrivals)
        {
            trace.Observe(id, ms);
        }
        return trace;
    }

    [Fact]
    public void The_return_calibration_line_has_the_documented_shape()
    {
        // 五个都在、按串的次序
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=5 complete=true inorder=true order=9>24>3>36>2 ms9=12 ms24=15 ms3=17 ms36=18 ms2=40",
            OnlineCombatLog.CalibReturn(Trace((9, 12), (24, 15), (3, 17), (36, 18), (2, 40))));
        // 一个也没到
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=0 complete=false inorder=true order=- ms9=- ms24=- ms3=- ms36=- ms2=-",
            OnlineCombatLog.CalibReturn(Trace()));
        // 只到几个且次序颠倒:先 24、再 9、最后 2
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=3 complete=false inorder=false order=24>9>2 ms9=7 ms24=5 ms3=- ms36=- ms2=11",
            OnlineCombatLog.CalibReturn(Trace((24, 5), (9, 7), (2, 11))));
        // 只到几个但相对次序对:没到的不算乱序
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=2 complete=false inorder=true order=9>3 ms9=4 ms24=- ms3=6 ms36=- ms2=-",
            OnlineCombatLog.CalibReturn(Trace((9, 4), (3, 6))));
        // 五个都到了但中间两个颠倒:收齐不等于按次序
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=5 complete=true inorder=false order=9>3>24>36>2 ms9=1 ms24=3 ms3=2 ms36=4 ms2=5",
            OnlineCombatLog.CalibReturn(Trace((9, 1), (3, 2), (24, 3), (36, 4), (2, 5))));
    }

    [Fact]
    public void The_return_trace_keeps_the_first_arrival_of_each_id_and_ignores_every_other_id()
    {
        // 重复到达只认第一次;不属于回城串的包号(0/23、心跳 0/0、信封 561、负数)一概忽略;负的毫秒按 0 记
        ReturnStringTrace trace = Trace((9, 5), (9, 99), (23, 7), (0, 1), (561, 2), (-1, 3), (36, -4));

        Assert.Equal(2, trace.Seen);
        Assert.False(trace.Complete);
        Assert.True(trace.InOrder);
        Assert.Equal(5, trace.MsAt(0));         // 规范下标 0 = 0/9
        Assert.Equal(-1, trace.MsAt(1));        // 0/24 没到
        Assert.Equal(-1, trace.MsAt(2));        // 0/3 没到
        Assert.Equal(0, trace.MsAt(3));         // 0/36 的 -4 记成 0
        Assert.Equal(-1, trace.MsAt(4));        // 0/2 没到
        Assert.Equal(9, trace.ArrivedIdAt(0));
        Assert.Equal(36, trace.ArrivedIdAt(1));
        Assert.Equal(new[] { 9, 24, 3, 36, 2 }, Enumerable.Range(0, ReturnStringTrace.Length).Select(ReturnStringTrace.IdAt).ToArray());
    }

    // 合成的回城串帧(载荷是无意义的三个字节;0/9 属于压缩包号集合,解码要求载荷是合法的 zlib 流,所以单独压一下)
    private static CombatKit.ServerFrame Plain(int id)
    {
        byte[] body = { 1, 2, 3 };
        return new CombatKit.ServerFrame(CombatKit.Noti, (ushort)id, id == 9 ? GiveUpKit.ZlibCompress(body) : body);
    }

    // 每被问一次走 10 毫秒的假时钟:第 1 次(放弃命令发出那一刻)是 10,之后每个类 0 的帧各问一次——第 k 个帧的毫秒就是 10×k
    private static OnlineDungeonCombatOptions TickingOptions(bool calibration, TimeSpan? giveUpTimeout = null)
    {
        long ticks = 0;
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = calibration;
        options.CalibrationClockMs = () => Interlocked.Add(ref ticks, 10);
        if (giveUpTimeout.HasValue)
        {
            options.GiveUpTimeout = giveUpTimeout.Value;
        }
        return options;
    }

    // 真服的回城串形态:0/9 与 0/2 是信封加明文副本,0/24、0/3、0/36 是明文帧;0/2 是压缩载荷
    private static void PushRealReturnString(CombatFakeSession session)
    {
        GiveUpKit.PushEnveloped(Plain(9), session);
        session.Push(GiveUpKit.Noti24(), Plain(3), Plain(36));
        GiveUpKit.PushEnveloped(GiveUpKit.Noti2(), session);
    }

    private static async Task<(OnlineDungeonCombatResult Result, string[] Lines)> RunRealReturnString(bool calibration)
    {
        var session = new CombatFakeSession();
        var runner = new OnlineDungeonCombatRunner(session, null, TickingOptions(calibration));
        var log = new HostTestKit.LogSink();
        Assert.True(runner.PostGiveUp());
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        PushRealReturnString(session);
        OnlineDungeonCombatResult r = await run;
        return (r, log.Lines);
    }

    /// <summary>
    /// 真服形态的回城串:发 1/45 之后依次来 0/9(信封+副本)、0/24、0/3、0/36、0/2(信封+副本)。假时钟每问一次走 10 毫秒,
    /// 所以五个包的毫秒依次是 10、20、30、40、50(信封帧本身不问时钟,每个逻辑帧只问一次);那一行紧挨在 ended 行之前。
    /// </summary>
    [Fact]
    public async Task A_complete_return_string_after_the_give_up_command_logs_all_five_parts_in_order()
    {
        (OnlineDungeonCombatResult r, string[] lines) = await RunRealReturnString(calibration: true);

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=5 complete=true inorder=true order=9>24>3>36>2 ms9=10 ms24=20 ms3=30 ms36=40 ms2=50",
            lines[lines.Length - 2]);
        Assert.StartsWith("DNF_NET stage=combat ended outcome=GaveUp ", lines[lines.Length - 1], StringComparison.Ordinal);
        Assert.Equal(1, lines.Count(IsCalib));
    }

    /// <summary>
    /// 只来了 0/24 与 0/9(次序颠倒),回城判据不成立,等到放弃窗口到点收尾为 Timeout;校准行如实写出"见到两个、没收齐、次序不对"。
    /// </summary>
    [Fact]
    public async Task A_partial_and_swapped_return_string_is_reported_as_it_arrived_when_the_wait_times_out()
    {
        var session = new CombatFakeSession();
        var runner = new OnlineDungeonCombatRunner(session, null, TickingOptions(true, TimeSpan.FromMilliseconds(300)));
        var log = new HostTestKit.LogSink();
        Assert.True(runner.PostGiveUp());
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        session.Push(GiveUpKit.Noti24(), Plain(9));

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=2 complete=false inorder=false order=24>9 ms9=20 ms24=10 ms3=- ms36=- ms2=-",
            lines[lines.Length - 2]);
    }

    /// <summary>1/45 发出之前到的同形帧(服务端自己踢人、旧帧)不算回城串:起算点与计数都从本端放弃命令发出之后才有。</summary>
    [Fact]
    public async Task Return_shaped_frames_before_our_own_give_up_command_are_not_counted()
    {
        var session = new CombatFakeSession();
        var runner = new OnlineDungeonCombatRunner(session, null, TickingOptions(true));
        var log = new HostTestKit.LogSink();
        session.Push(Plain(9), GiveUpKit.Noti24(), Plain(3));          // 放弃之前:三个同形帧
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add), 20);
        await CombatKit.WaitUntil(() => runner.Machine != null && runner.Machine.PassthroughCount >= 3, "放弃前的三个帧已被当作透传消费");
        Assert.Equal(0, session.Commands(45));

        Assert.True(runner.PostGiveUp());
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        session.Push(GiveUpKit.Noti24(), GiveUpKit.Noti2());           // 放弃之后:只来 0/24 与 0/2(够判回城)

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=2 complete=false inorder=true order=24>2 ms9=- ms24=10 ms3=- ms36=- ms2=20",
            lines[lines.Length - 2]);
    }

    /// <summary>从 <c>RunLeaveOnlyAsync</c>(统一离开副本用的"只放弃"入口)进来也写同样的行。</summary>
    [Fact]
    public async Task The_leave_only_entry_logs_the_return_string_too()
    {
        var session = new CombatFakeSession();
        var runner = new OnlineDungeonCombatRunner(session, null, TickingOptions(true));
        var log = new HostTestKit.LogSink();
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunLeaveOnlyAsync(TimeSpan.FromSeconds(10), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        PushRealReturnString(session);

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.GaveUp, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=5 complete=true inorder=true order=9>24>3>36>2 ms9=10 ms24=20 ms3=30 ms36=40 ms2=50",
            lines[lines.Length - 2]);
    }

    /// <summary>缺省关:同一串帧一行 calib 也没有;打开之后去掉校准行的日志与关着时逐行相同、结局与计数不变。</summary>
    [Fact]
    public async Task The_return_calibration_is_off_by_default_and_never_changes_the_other_lines_or_the_result()
    {
        (OnlineDungeonCombatResult offResult, string[] off) = await RunRealReturnString(calibration: false);
        (OnlineDungeonCombatResult onResult, string[] on) = await RunRealReturnString(calibration: true);

        Assert.DoesNotContain(off, IsCalib);
        Assert.Equal(1, on.Count(IsCalib));
        Assert.Equal(off, on.Where(l => !IsCalib(l)).ToArray());
        Assert.Equal(offResult.Outcome, onResult.Outcome);
        Assert.Equal(offResult.PassthroughCount, onResult.PassthroughCount);
        Assert.Equal(offResult.EnvelopesUnopened, onResult.EnvelopesUnopened);
    }
}
