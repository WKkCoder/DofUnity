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
}
