using System.Globalization;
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

    // 某一类校准行:settlement(C(e))、return(C(f))、startmap(C(c))
    private static bool IsCalibOf(string line, string kind) => line.StartsWith(OnlineCombatLog.CalibPrefix + " " + kind + " ", StringComparison.Ordinal);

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
            long reading = Interlocked.Read(ref now);      // 先读数、再记"已被问过":测试线程看到计数时,读数一定已经取走
            Interlocked.Increment(ref clockCalls);
            return reading;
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
    /// 时钟倒退(测试接缝造得出来,生产里秒表单调,不会):起算点读到 5000、两段到达时分别读到 100 与 50,毫秒夹成 0,不写 -4900 与 -4950。
    /// </summary>
    [Fact]
    public async Task A_clock_that_runs_backwards_never_logs_a_negative_millisecond_count()
    {
        int[] ids = CombatKit.Sequential(1);
        var server = new FakeCombatServer(ids);
        var session = new CombatFakeSession
        {
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 49 ? new List<CombatKit.ServerFrame>() : server.Handle(cls, id, payload),
        };
        long now = 5000;
        int clockCalls = 0;
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.CalibrationClockMs = () =>
        {
            long reading = Interlocked.Read(ref now);      // 先读数、再记"已被问过"(同上)
            Interlocked.Increment(ref clockCalls);
            return reading;
        };
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        runner.PostKill(0);

        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(49) == 1 && Volatile.Read(ref clockCalls) >= 1, "结算命令发出且起算点已读");
        Interlocked.Exchange(ref now, 100);
        session.Push(CombatKit.Result());
        await CombatKit.WaitUntil(() => log.Lines.Any(l => IsCalibOf(l, "settlement")), "结果段的校准行");
        Interlocked.Exchange(ref now, 50);
        session.Push(CombatKit.Reward());
        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        string[] lines = log.Lines;
        Assert.Contains("DNF_NET stage=combat calib settlement seq=1 part=Result ms=0", lines);
        Assert.Contains("DNF_NET stage=combat calib settlement seq=2 part=Reward ms=0", lines);
    }

    /// <summary>
    /// 不换假时钟时,缺省读数是跑器自己的秒表、单位是毫秒:结算命令发出之后隔 300 毫秒再放出结果段,
    /// 第一条校准行的毫秒数不小于 250(按秒取整只会得到 0)、也不离谱地大。只断言下限与一个宽松的上限,不靠机器快慢。
    /// </summary>
    [Fact]
    public async Task Without_the_test_clock_the_default_stopwatch_counts_real_milliseconds()
    {
        int[] ids = CombatKit.Sequential(1);
        var server = new FakeCombatServer(ids);
        var session = new CombatFakeSession
        {
            Respond = (cls, id, payload) => cls == PacketClass.Cmd && id == 49 ? new List<CombatKit.ServerFrame>() : server.Handle(cls, id, payload),
        };
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;              // 不设 CalibrationClockMs
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        runner.PostKill(0);

        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(ids), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(49) == 1, "结算命令发出");
        await Task.Delay(300);
        session.Push(CombatKit.Result());
        await CombatKit.WaitUntil(() => log.Lines.Any(l => IsCalibOf(l, "settlement")), "结果段的校准行");
        session.Push(CombatKit.Reward());
        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        string first = log.Lines.Single(l => l.StartsWith(OnlineCombatLog.CalibPrefix + " settlement seq=1 part=Result ms=", StringComparison.Ordinal));
        long ms = long.Parse(first.Substring(first.LastIndexOf('=') + 1), CultureInfo.InvariantCulture);
        Assert.InRange(ms, 250L, 20000L);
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
        Assert.Equal(2, on.Count(l => IsCalibOf(l, "settlement")));
        Assert.Single(on, l => IsCalibOf(l, "startmap"));              // 起始房间那一条(C(c))
        Assert.Equal(3, on.Count(IsCalib));                            // 没有别的校准行(没放弃,所以没有回城串)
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
        // 只差最后一个(四个):不算收齐——"差一个"正是回城串不完整时要看到的样子
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=4 complete=false inorder=true order=9>24>3>36 ms9=1 ms24=2 ms3=3 ms36=4 ms2=-",
            OnlineCombatLog.CalibReturn(Trace((9, 1), (24, 2), (3, 3), (36, 4))));
        // 0 毫秒是合法读数(与起算点同一刻到达):写 0,不写成"没见到"的 -
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=2 complete=false inorder=true order=9>24 ms9=0 ms24=0 ms3=- ms36=- ms2=-",
            OnlineCombatLog.CalibReturn(Trace((9, 0), (24, 0))));
    }

    /// <summary>
    /// 第一次到达的毫秒数恰好是 0(与起算点同一刻)也算"见到了":之后同一个包号再到,毫秒、个数与次序都不变
    /// (若把 0 当成"还没见过",重复到达会把毫秒盖掉、个数多记一个)。
    /// </summary>
    [Fact]
    public void A_first_arrival_at_zero_milliseconds_is_still_the_first_and_a_repeat_changes_nothing()
    {
        ReturnStringTrace trace = Trace((9, 0), (24, 3), (9, 8), (24, 9), (9, 0));

        Assert.Equal(2, trace.Seen);
        Assert.False(trace.Complete);
        Assert.True(trace.InOrder);
        Assert.Equal(0, trace.MsAt(0));
        Assert.Equal(3, trace.MsAt(1));
        Assert.Equal(9, trace.ArrivedIdAt(0));
        Assert.Equal(24, trace.ArrivedIdAt(1));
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
        Assert.Equal(1, lines.Count(l => IsCalibOf(l, "return")));
        Assert.Equal(2, lines.Count(IsCalib));                        // 回城串一行加起始房间一行,没有结算(没清图)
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

    /// <summary>
    /// 回城串的毫秒从"本端发出 1/45 的那一刻"算起,不是从时钟的零点、也不是从战斗开始算:假时钟第一次被问(= 发出 1/45)读到 5000,
    /// 之后每次读到 5120;只放一个 0/24,回城判据不成立,等放弃窗口到点收尾为 Timeout,那一行写 ms24=120。
    /// (用"第几次被问"定读数而不是看墙钟或挪动共享变量:读数与线程调度无关;缺省的 10 毫秒步进假时钟从 0 起,起算点正好被抵消,看不出这件事。)
    /// </summary>
    [Fact]
    public async Task The_return_string_milliseconds_count_from_the_moment_the_give_up_command_went_out()
    {
        var session = new CombatFakeSession();
        int clockCalls = 0;
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.GiveUpTimeout = TimeSpan.FromMilliseconds(300);
        options.CalibrationClockMs = () => Interlocked.Increment(ref clockCalls) == 1 ? 5000 : 5120;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        Assert.True(runner.PostGiveUp());
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        session.Push(GiveUpKit.Noti24());

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=1 complete=false inorder=true order=24 ms9=- ms24=120 ms3=- ms36=- ms2=-",
            lines[lines.Length - 2]);
    }

    /// <summary>
    /// 只认类 0 的通知:命令类(类 1)的帧即使包号恰好是回城串里的 24、3,也不算回城串,不问时钟、不占次序。
    /// 放弃之后先来两个命令类帧(包号 24、3),再来一个真的 0/36:只见到 1 个,毫秒是 10(第一次问是 1/45 的起算点,第二次才是 0/36)。
    /// </summary>
    [Fact]
    public async Task Command_class_frames_with_return_string_ids_are_not_part_of_the_return_string()
    {
        var session = new CombatFakeSession();
        var runner = new OnlineDungeonCombatRunner(session, null, TickingOptions(true, TimeSpan.FromMilliseconds(300)));
        var log = new HostTestKit.LogSink();
        Assert.True(runner.PostGiveUp());
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add), 20);
        await CombatKit.WaitUntil(() => session.Commands(45) == 1, "等待 1/45 发出");
        session.Push(
            new CombatKit.ServerFrame(CombatKit.Cmd, 24, new byte[] { 1, 2, 3 }),
            new CombatKit.ServerFrame(CombatKit.Cmd, 3, new byte[] { 1, 2, 3 }),
            Plain(36));

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.Timeout, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(
            "DNF_NET stage=combat calib return seen=1 complete=false inorder=true order=36 ms9=- ms24=- ms3=- ms36=10 ms2=-",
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
        Assert.DoesNotContain(lines, l => IsCalibOf(l, "startmap"));  // 离开用的空地图没有载荷长度,不对账
    }

    /// <summary>缺省关:同一串帧一行 calib 也没有;打开之后去掉校准行的日志与关着时逐行相同、结局与计数不变。</summary>
    [Fact]
    public async Task The_return_calibration_is_off_by_default_and_never_changes_the_other_lines_or_the_result()
    {
        (OnlineDungeonCombatResult offResult, string[] off) = await RunRealReturnString(calibration: false);
        (OnlineDungeonCombatResult onResult, string[] on) = await RunRealReturnString(calibration: true);

        Assert.DoesNotContain(off, IsCalib);
        Assert.Single(on, l => IsCalibOf(l, "return"));
        Assert.Equal(2, on.Count(IsCalib));                           // 回城串一行加起始房间一行
        Assert.Equal(off, on.Where(l => !IsCalib(l)).ToArray());
        Assert.Equal(offResult.Outcome, onResult.Outcome);
        Assert.Equal(offResult.PassthroughCount, onResult.PassthroughCount);
        Assert.Equal(offResult.EnvelopesUnopened, onResult.EnvelopesUnopened);
    }

    // ======== C(c) 起始地图(0/29)的怪记录步长对账 ========

    // 真服形态的 0/29 载荷:合成的起始地图(地图类型 1、无物品、无四元组)后面接 4 字节包尾——17 + 16×N + 4 字节
    private static byte[] RealShapedMap29(int monsters, int baseId = CombatKit.BaseId, int cellX = 3, int cellY = 4)
    {
        return CombatKit.Map29Payload(CombatKit.Sequential(monsters, baseId), cellX, cellY).Concat(new byte[4]).ToArray();
    }

    // 假设服务端按 17 字节写怪记录:21 + 17×N 字节,记录区全零(用 16 字节步长去读也能读成功:个数全是 0,多出的字节算尾巴)
    private static byte[] SeventeenByteStepMap29(int monsters)
    {
        return new NoticePayloadBuilder()
            .U8(3).U8(4).U8(0).I32(90001).U8(1).U8(2).U8(1)        // 头 10 字节,地图类型 1
            .U16(905).U8(monsters).Raw(new byte[17 * monsters])
            .U8(0).U8(0x63).U8(0).U8(0).Raw(new byte[4])
            .ToArray();
    }

    [Fact]
    public void The_stride_check_divides_the_record_region_by_sixteen()
    {
        // 真服形态:4 只怪 85 字节(17 + 64 + 4)、8 只怪 149 字节;记录区 64、128,整除,余 0
        Assert.True(StartMapStride.TryFrom(RealShapedMap29(4), out StartMapStride four));
        Assert.Equal((17, 64, true, 0), (four.FixedBytes, four.Body, four.Divisible, four.Rest));
        Assert.Equal((4, 0, 0), (four.Monsters, four.Items, four.Quads));
        Assert.True(StartMapStride.TryFrom(RealShapedMap29(8), out StartMapStride eight));
        Assert.Equal((128, true, 0), (eight.Body, eight.Divisible, eight.Rest));
        Assert.Equal(85, RealShapedMap29(4).Length);
        Assert.Equal(149, RealShapedMap29(8).Length);

        // 假设怪记录是 17 字节:4 只怪 89 字节,记录区 68,不整除,余数 4(正好等于怪数——17 字节步长的特征)
        Assert.True(StartMapStride.TryFrom(SeventeenByteStepMap29(4), out StartMapStride seventeen));
        Assert.Equal(89, SeventeenByteStepMap29(4).Length);
        Assert.Equal((68, false, 4), (seventeen.Body, seventeen.Divisible, seventeen.Rest));
        Assert.Equal((4, 0, 0), (seventeen.Monsters, seventeen.Items, seventeen.Quads));
        Assert.True(StartMapStride.TryFrom(SeventeenByteStepMap29(9), out StartMapStride nine));
        Assert.Equal((21 + 17 * 9 - 21, false, 9), (nine.Body, nine.Divisible, nine.Rest));

        // 合成载荷没有包尾:少 4 字节,记录区 = 16×N − 4,余 12(与 tail=-4 同一个事实)
        Assert.True(StartMapStride.TryFrom(CombatKit.Map29Payload(CombatKit.Sequential(3)), out StartMapStride noFooter));
        Assert.Equal((44, false, 12, 3), (noFooter.Body, noFooter.Divisible, noFooter.Rest, noFooter.Monsters));
    }

    // 1 只怪 + 2 条物品 + 3 组四元组,全是 16 字节一条:记录区 16×6 = 96;地图类型 2(也带地图体)、包尾 4 字节,共 117 字节
    private static byte[] RichMap29()
    {
        return new NoticePayloadBuilder()
            .U8(3).U8(4).U8(0).I32(90001).U8(1).U8(2).U8(2)                    // 地图类型 2 也带地图体
            .U16(905)
            .U8(1).Raw(new byte[16])
            .U8(2).Raw(new byte[32])
            .U8(0x63)
            .U8(3).Raw(new byte[48])
            .U8(0)
            .Raw(new byte[4])
            .ToArray();
    }

    [Fact]
    public void The_stride_check_counts_items_and_quads_and_handles_the_short_map_type()
    {
        // 2 条物品 + 3 组四元组 + 1 只怪,全是 16 字节一条:记录区 16×6 = 96
        byte[] payload = RichMap29();
        Assert.True(StartMapStride.TryFrom(payload, out StartMapStride rich));
        Assert.Equal((96, true, 0), (rich.Body, rich.Divisible, rich.Rest));
        Assert.Equal((1, 2, 3), (rich.Monsters, rich.Items, rich.Quads));

        // 地图类型 0:没有地图体,固定字段 12 字节,K=0、playerIndex 之后只剩包尾:记录区 0
        byte[] shortMap = new NoticePayloadBuilder().U8(3).U8(4).U8(0).I32(90001).U8(1).U8(2).U8(0).U8(0).U8(0).Raw(new byte[4]).ToArray();
        Assert.Equal(16, shortMap.Length);
        Assert.True(StartMapStride.TryFrom(shortMap, out StartMapStride bare));
        Assert.Equal((12, 0, true, 0), (bare.FixedBytes, bare.Body, bare.Divisible, bare.Rest));
        Assert.Equal((0, 0, 0), (bare.Monsters, bare.Items, bare.Quads));
    }

    [Fact]
    public void The_stride_check_survives_a_payload_that_does_not_parse_and_refuses_one_with_no_map_type()
    {
        // 声明 200 只怪却没有数据:解析失败,个数记 -1,长度与记录区照样算:13 − 17 − 4 = -8,不算整除,余数没有意义(-1)
        byte[] broken = new NoticePayloadBuilder().U8(3).U8(4).U8(0).I32(90001).U8(1).U8(2).U8(1).U16(905).U8(200).ToArray();
        Assert.Equal(13, broken.Length);
        Assert.True(StartMapStride.TryFrom(broken, out StartMapStride stride));
        Assert.Equal((-8, false, -1), (stride.Body, stride.Divisible, stride.Rest));
        Assert.Equal((-1, -1, -1), (stride.Monsters, stride.Items, stride.Quads));

        // 恰好 10 字节(读得出 mapType):12 + 4 = 16 字节的固定部分都不够,记录区 -6
        Assert.True(StartMapStride.TryFrom(new byte[10], out StartMapStride ten));
        Assert.Equal(-6, ten.Body);

        // 读不出 mapType、null:没有结果
        Assert.False(StartMapStride.TryFrom(new byte[9], out _));
        Assert.False(StartMapStride.TryFrom(new byte[0], out _));
        Assert.False(StartMapStride.TryFrom((byte[])null, out _));
        Assert.False(StartMapStride.TryFrom((StartMapNotice)null, out _));
    }

    [Fact]
    public void A_parsed_notice_remembers_the_payload_length_and_a_synthetic_one_does_not()
    {
        byte[] payload = RealShapedMap29(4);
        Assert.True(StartMapParser.TryParse(payload, out StartMapNotice notice));
        Assert.Equal(85, notice.PayloadLength);
        Assert.Equal(4, notice.TrailingByteCount);
        Assert.True(StartMapStride.TryFrom(notice, out StartMapStride stride));
        Assert.Equal((64, true, 0, 4), (stride.Body, stride.Divisible, stride.Rest, stride.Monsters));
    }

    /// <summary>从解析出的通知算,怪、物品、四元组的个数各归各的字段(1 只怪、2 条物品、3 组四元组:不能串位)。</summary>
    [Fact]
    public void The_stride_of_a_parsed_notice_keeps_monsters_items_and_quads_in_their_own_fields()
    {
        byte[] payload = RichMap29();
        Assert.Equal(117, payload.Length);
        Assert.True(StartMapParser.TryParse(payload, out StartMapNotice notice));
        Assert.Equal((1, 2, 3), (notice.Monsters.Count, notice.Items.Count, notice.Quads.Count));

        Assert.True(StartMapStride.TryFrom(notice, out StartMapStride stride));

        Assert.Equal((1, 2, 3), (stride.Monsters, stride.Items, stride.Quads));
        Assert.Equal((17, 96, true, 0), (stride.FixedBytes, stride.Body, stride.Divisible, stride.Rest));
    }

    /// <summary>
    /// 载荷长度是 0(读到了一个空载荷,不同于 -1 的"没有长度")也照样对账:地图类型 0 的固定部分 12 + 包尾 4,记录区是 -16——负的,不算整除、余数写 -1。
    /// 只有"没有长度"(合成的空地图,-1)才不对账。
    /// </summary>
    [Fact]
    public void A_notice_with_a_zero_length_is_still_reconciled_and_only_a_missing_length_is_refused()
    {
        StartMapNotice Make(int payloadLength) => new StartMapNotice(
            3, 4, 0, 90001, 1, 2, 0, null, Array.Empty<StartMapMonsterRecord>(), Array.Empty<StartMapItemRecord>(), null,
            Array.Empty<StartMapQuadRecord>(), 0, 0, payloadLength);

        Assert.True(StartMapStride.TryFrom(Make(0), out StartMapStride zero));
        Assert.Equal((12, -16, false, -1), (zero.FixedBytes, zero.Body, zero.Divisible, zero.Rest));
        Assert.True(StartMapStride.TryFrom(Make(16), out StartMapStride bare));
        Assert.Equal((0, true, 0), (bare.Body, bare.Divisible, bare.Rest));
        Assert.False(StartMapStride.TryFrom(Make(-1), out _));
    }

    /// <summary>记录区为负(载荷比固定部分还短)时不是 16 的整数倍,即使它对 16 取余恰好是 0:-16 的余数是 0,但没有那么多字节可切。</summary>
    [Theory]
    [InlineData(0, 0, -16)]       // 地图类型 0:固定 12 + 包尾 4 = 16,总长 0 → -16
    [InlineData(5, 1, -16)]       // 地图类型 1:固定 17 + 包尾 4 = 21,总长 5 → -16
    [InlineData(5, 2, -16)]
    [InlineData(-11, 1, -32)]
    public void A_record_region_below_zero_is_never_divisible_even_when_its_remainder_is_zero(int payloadLength, int mapType, int body)
    {
        var stride = new StartMapStride(payloadLength, mapType, 0, 0, 0);

        Assert.Equal(body, stride.Body);
        Assert.Equal(0, stride.Body % StartMapStride.RecordBytes);
        Assert.False(stride.Divisible);
        Assert.Equal(-1, stride.Rest);
    }

    [Fact]
    public void The_start_map_calibration_line_has_the_documented_shape()
    {
        Assert.Equal(
            "DNF_NET stage=combat calib startmap seq=1 div16=true rest=0 body=64 monsters=4 items=0 quads=0",
            OnlineCombatLog.CalibStartMap(1, new StartMapStride(85, 1, 4, 0, 0)));
        Assert.Equal(
            "DNF_NET stage=combat calib startmap seq=2 div16=false rest=4 body=68 monsters=4 items=0 quads=0",
            OnlineCombatLog.CalibStartMap(2, new StartMapStride(89, 1, 4, 0, 0)));
        Assert.Equal(
            "DNF_NET stage=combat calib startmap seq=3 div16=false rest=- body=-8 monsters=- items=- quads=-",
            OnlineCombatLog.CalibStartMap(3, new StartMapStride(13, 1, -1, -1, -1)));
        Assert.Equal(
            "DNF_NET stage=combat calib startmap seq=4 div16=true rest=0 body=96 monsters=1 items=2 quads=3",
            OnlineCombatLog.CalibStartMap(4, new StartMapStride(117, 2, 1, 2, 3)));
    }

    /// <summary>进副本拿到的起始房间是第 1 条,紧挨在 begin 行之后;真服形态(4 只怪 85 字节)整除、余 0、记录区 64。</summary>
    [Fact]
    public async Task The_entry_room_is_reconciled_right_after_the_begin_line()
    {
        int[] ids = CombatKit.Sequential(4);
        Assert.True(StartMapParser.TryParse(RealShapedMap29(4), out StartMapNotice map));
        var server = new FakeCombatServer(ids);
        var session = CombatFakeSession.ForServer(server);
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.CalibrationClockMs = () => 0;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.True(runner.PostKill(i));
        }

        OnlineDungeonCombatResult r = await GatewayTestSupport.Bounded(runner.RunAsync(map, log.Add), 20);

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        string[] lines = log.Lines;
        Assert.Equal(Prefix + " begin monsters=4 duplicateNumbers=0", lines[0]);
        Assert.Equal(Prefix + " calib startmap seq=1 div16=true rest=0 body=64 monsters=4 items=0 quads=0", lines[1]);
        Assert.Single(lines, l => IsCalibOf(l, "startmap"));
    }

    private static List<CombatKit.ServerFrame> WithRealFooter(List<CombatKit.ServerFrame> frames)
    {
        return frames
            .Select(f => f.Class == CombatKit.Noti && f.Id == 29 ? new CombatKit.ServerFrame(f.Class, f.Id, f.Payload.Concat(new byte[4]).ToArray()) : f)
            .ToList();
    }

    // 两间房:第一间 2 只、第二间 3 只;服务端回的第二间起始地图补上真服形态的 4 字节包尾
    private static async Task<string[]> RunTwoRoomWalk(bool calibration)
    {
        var plans = new[]
        {
            new FakeMultiRoomServer.RoomPlan(0, 0, CombatKit.Sequential(2)),
            new FakeMultiRoomServer.RoomPlan(1, 0, CombatKit.Sequential(3, RoomKit.SecondBaseId)),
        };
        var server = new FakeMultiRoomServer(plans);
        server.AllowGatePosition(901, 902);
        var session = new CombatFakeSession { Respond = (cls, id, payload) => WithRealFooter(server.Handle(cls, id, payload)) };
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = calibration;
        options.CalibrationClockMs = () => 0;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        Assert.True(StartMapParser.TryParse(CombatKit.Map29Payload(plans[0].Ids, 0, 0, 905).Concat(new byte[4]).ToArray(), out StartMapNotice map));
        Assert.True(runner.PostKill(0, 0));
        Assert.True(runner.PostKill(0, 1));
        Assert.True(runner.PostMoveRoom(0, RoomKit.Move(1, 0, 901, 902)));

        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(map, log.Add), 20);
        await CombatKit.WaitUntil(
            () => runner.Machine != null && runner.Machine.Room == 1 && runner.Machine.LoadState == OnlineRoomLoadState.None,
            "进了第二间且装载握手完成");
        for (int i = 0; i < plans[1].Ids.Length; i++)
        {
            Assert.True(runner.PostKill(1, i));
        }
        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.ReturnReady, r.Outcome);
        return log.Lines;
    }

    /// <summary>
    /// 换房换来的起始地图是第 2 条,排在这一帧引出的 RoomEntered 事件行之后(那一行的 <c>tail=0</c> 与这里的整除、余 0 是同一个事实);
    /// 第二间 3 只怪:17 + 48 + 4 = 69 字节,记录区 48。
    /// </summary>
    [Fact]
    public async Task A_room_change_adds_its_own_reconciliation_line_after_the_room_entered_event()
    {
        string[] lines = await RunTwoRoomWalk(calibration: true);

        int entered = Array.IndexOf(lines, Prefix + " event=RoomEntered room=1 roomMonsters=3 tail=0 total=5");
        Assert.True(entered >= 0, "应当有 RoomEntered 行");
        Assert.Equal(Prefix + " calib startmap seq=2 div16=true rest=0 body=48 monsters=3 items=0 quads=0", lines[entered + 1]);
        Assert.Equal(Prefix + " calib startmap seq=1 div16=true rest=0 body=32 monsters=2 items=0 quads=0", lines[1]);
        Assert.Equal(2, lines.Count(l => IsCalibOf(l, "startmap")));
    }

    /// <summary>缺省关:换房整局一行 calib 也没有;打开之后去掉 calib 行与关着逐行相同(RoomEntered 的 <c>tail=</c> 等既有行不变)。</summary>
    [Fact]
    public async Task The_start_map_calibration_is_off_by_default_and_never_changes_the_other_lines()
    {
        string[] off = await RunTwoRoomWalk(calibration: false);
        string[] on = await RunTwoRoomWalk(calibration: true);

        Assert.DoesNotContain(off, IsCalib);
        Assert.Equal(off, on.Where(l => !IsCalib(l)).ToArray());
    }

    /// <summary>
    /// 不是换房换来的(没有在途的换房请求)和解析不了的 0/29 同样对账:个数写 <c>-</c>,长度与记录区照样算;写满 <see cref="OnlineDungeonCombatRunner.MaxCalibStartMapLines"/> 条之后不再写。
    /// </summary>
    [Fact]
    public async Task Unsolicited_and_unparseable_start_maps_are_reconciled_too_and_the_lines_are_capped()
    {
        var session = new CombatFakeSession();
        using var cts = new CancellationTokenSource();
        OnlineDungeonCombatOptions options = CombatKit.Options();
        options.CalibrationLog = true;
        options.CalibrationClockMs = () => 0;
        var runner = new OnlineDungeonCombatRunner(session, null, options);
        var log = new HostTestKit.LogSink();
        Task<OnlineDungeonCombatResult> run = GatewayTestSupport.Bounded(runner.RunAsync(CombatKit.Map(CombatKit.Sequential(1)), log.Add, cts.Token), 20);
        byte[] broken = new NoticePayloadBuilder().U8(3).U8(4).U8(0).I32(90001).U8(1).U8(2).U8(1).U16(905).U8(200).ToArray();
        int frames = OnlineDungeonCombatRunner.MaxCalibStartMapLines + 6;
        for (int i = 0; i < frames; i++)
        {
            session.Push(new CombatKit.ServerFrame(CombatKit.Noti, 29, broken));
        }
        await CombatKit.WaitUntil(() => runner.Machine != null && runner.Machine.PassthroughCount >= frames, "解析不了的起始地图都被当作透传消费");
        cts.Cancel();

        OnlineDungeonCombatResult r = await run;

        Assert.Equal(OnlineDungeonCombatOutcome.Cancelled, r.Outcome);
        string[] startMaps = log.Lines.Where(l => IsCalibOf(l, "startmap")).ToArray();
        Assert.Equal(64, OnlineDungeonCombatRunner.MaxCalibStartMapLines);
        Assert.Equal(64, startMaps.Length);
        Assert.Equal(Prefix + " calib startmap seq=1 div16=false rest=12 body=12 monsters=1 items=0 quads=0", startMaps[0]);      // 合成的起始房间没有包尾
        Assert.Equal(Prefix + " calib startmap seq=2 div16=false rest=- body=-8 monsters=- items=- quads=-", startMaps[1]);
        Assert.Equal(Prefix + " calib startmap seq=64 div16=false rest=- body=-8 monsters=- items=- quads=-", startMaps[63]);
    }
}
