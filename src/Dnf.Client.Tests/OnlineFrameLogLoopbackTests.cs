using System;
using System.Linq;
using System.Text.RegularExpressions;
using Dnf.Net.Session;
using Dnf.NetFake;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// B12 逐帧诊断日志(宿主 <c>-dnfframelog</c>)的端到端测试,跑在严格假服的回环上:真外壳 + 真城镇/副本/结算控制器 + 真 TCP。
/// 三段收发都要看到——城镇主循环(保活泵)、副本战斗里的收包、结算与结算之后的独占收包——
/// 它们共用 <c>GameClientSession</c> 里的同一个写点,所以每一段各有一条测试钉着"这一段的帧真的写出来了"。
/// <para>
/// 关于 <c>env=</c>:严格假服并不是每一帧都按真服的第二层校验字节算(验证与排序不在这里),所以假服推的一部分帧会得到 <c>bad2</c>(第二层不符);
/// 真服的帧应是 <c>ok</c>。本文件对这些帧两种取值都接受,只钉与信封无关的字段(方向、类号、包号,以及空载荷帧的整帧长度)。
/// </para>
/// <para>不含任何真实账号、地址、端口或原版数据;合成的账号、口令、频道名只用来断言"没出现在帧日志里"。</para>
/// </summary>
public sealed class OnlineFrameLogLoopbackTests
{
    /// <summary>帧日志每一行的固定形状:方向、类号、包号、整帧长度、信封结果、毫秒数,别无其他。</summary>
    private static readonly Regex LineShape = new Regex(
        @"^DNF_FRAME dir=(in|out) cls=-?[0-9]+ id=-?[0-9]+ len=[0-9]+ env=[a-z0-9]+ t=[0-9]+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ElapsedField = new Regex(@"elapsedMs=[0-9]+", RegexOptions.CultureInvariant);

    private static readonly Lazy<string[]> WithFrameLog = new Lazy<string[]>(() => RunFullFlow(frameLog: true));

    private static readonly Lazy<string[]> WithoutFrameLog = new Lazy<string[]>(() => RunFullFlow(frameLog: false));

    /// <summary>单房间的一整局(进副本 → 打怪 → 结算 → 回城),返回测试台收到的全部宿主日志(含帧日志行)。</summary>
    private static string[] RunFullFlow(bool frameLog)
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario();
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { FrameLog = frameLog });
        rig.PumpUntil(() => rig.Driver.Finished, "一局跑完并回城");
        Assert.True(rig.Driver.Succeeded, rig.Diagnostics());
        return rig.SnapshotLogs();
    }

    private static string[] FrameLines(string[] logs)
    {
        return logs.Where(l => l.StartsWith("DNF_FRAME ", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>
    /// 在 <paramref name="frames"/> 里按顺序依次找每个前缀(每个前缀都从上一个命中的下一行起找),返回每个命中的行号;
    /// 找不到就让测试失败并说清是哪一个前缀、整份帧日志长什么样。
    /// </summary>
    private static int[] FindInOrder(string[] frames, params string[] prefixes)
    {
        var hits = new int[prefixes.Length];
        int from = 0;
        for (int i = 0; i < prefixes.Length; i++)
        {
            int at = -1;
            for (int j = from; j < frames.Length; j++)
            {
                if (frames[j].StartsWith(prefixes[i], StringComparison.Ordinal))
                {
                    at = j;
                    break;
                }
            }
            if (at < 0)
            {
                Assert.Fail("帧日志里按顺序找不到第 " + i + " 项 \"" + prefixes[i] + "\"(从第 " + from + " 行起找)\n" + string.Join("\n", frames));
            }
            hits[i] = at;
            from = at + 1;
        }
        return hits;
    }

    /// <summary>城镇主循环(保活泵):服务端的保活 0/0 与宿主回的 1/0 都写进帧日志,且都在"进城"之后。</summary>
    [Fact]
    public void Town_main_loop_logs_the_keepalive_ping_and_the_reply()
    {
        var clock = new FakeManualScheduler();
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.Scheduler = clock);
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { FrameLog = true });
        rig.DriveGame = false;      // 停在城镇里,不让自动驾驶进副本:此时收包的只有城镇的保活泵
        rig.PumpUntil(
            () => rig.InTown && rig.Shell.Session != null && rig.Shell.Session.HeartbeatState == OnlineHeartbeatState.Running,
            "进了城镇、保活泵在跑");

        clock.Advance(TimeSpan.FromSeconds(301));      // 保活定时器(缺省 300 秒)到点:服务端推一条 0/0
        rig.PumpUntil(
            () => rig.SnapshotLogs().Any(l => l.StartsWith("DNF_FRAME dir=out cls=1 id=0 ", StringComparison.Ordinal)),
            "城镇保活泵回了 1/0");

        string[] logs = rig.SnapshotLogs();
        int town = Array.FindIndex(logs, l => l.StartsWith("DNF_ONLINE stage=town event=enter ", StringComparison.Ordinal));
        Assert.True(town >= 0, "没有进城的日志行");
        string[] afterTown = FrameLines(logs.Skip(town + 1).ToArray());

        // 进城之后的帧日志里:先是推来的 0/0(空载荷:15 字节服务端帧头),然后是宿主回的 1/0(13 字节客户端帧头 + 8 字节保活应答载荷)
        int[] hits = FindInOrder(afterTown, "DNF_FRAME dir=in cls=0 id=0 len=15 env=ok t=", "DNF_FRAME dir=out cls=1 id=0 len=21 env=ok t=");
        Assert.True(hits[0] < hits[1]);
    }

    /// <summary>副本战斗里的收包:击杀确认、通关通知、结算通知的接收,与击杀命令、结算命令的发出,都写进帧日志,顺序与收发顺序一致。</summary>
    [Fact]
    public void Dungeon_combat_receive_logs_the_kill_confirms_the_clear_notice_and_the_settlement_notices()
    {
        string[] frames = FrameLines(WithFrameLog.Value);

        // 收到的:两只怪各一条 0/38(击杀确认),然后 0/31(通关,空载荷 = 15 字节),然后结算的 0/34 与 0/35
        FindInOrder(
            frames.Where(l => l.StartsWith("DNF_FRAME dir=in ", StringComparison.Ordinal)).ToArray(),
            "DNF_FRAME dir=in cls=0 id=38 len=23 env=",
            "DNF_FRAME dir=in cls=0 id=38 len=23 env=",
            "DNF_FRAME dir=in cls=0 id=31 len=15 env=",
            "DNF_FRAME dir=in cls=0 id=34 len=",
            "DNF_FRAME dir=in cls=0 id=35 len=");

        // 发出的:开局的 1/15、1/16,每只怪一条 1/42(击杀),通关之后一条 1/49(要结算)
        FindInOrder(
            frames.Where(l => l.StartsWith("DNF_FRAME dir=out ", StringComparison.Ordinal)).ToArray(),
            "DNF_FRAME dir=out cls=1 id=15 len=13 env=ok t=",
            "DNF_FRAME dir=out cls=1 id=16 len=",
            "DNF_FRAME dir=out cls=1 id=42 len=",
            "DNF_FRAME dir=out cls=1 id=42 len=",
            "DNF_FRAME dir=out cls=1 id=49 len=");
    }

    /// <summary>结算与结算之后(独占收包):菜单命令、它们的应答、回城命令与回城串(0/23、0/24)都写进帧日志,顺序与收发顺序一致。</summary>
    [Fact]
    public void Settlement_and_after_settle_exclusive_receive_log_the_menu_replies_and_the_return_pair()
    {
        string[] frames = FrameLines(WithFrameLog.Value);

        FindInOrder(
            frames.Where(l => l.StartsWith("DNF_FRAME dir=in ", StringComparison.Ordinal)).ToArray(),
            "DNF_FRAME dir=in cls=1 id=72 len=",
            "DNF_FRAME dir=in cls=1 id=73 len=",
            "DNF_FRAME dir=in cls=1 id=75 len=",
            "DNF_FRAME dir=in cls=0 id=23 len=",
            "DNF_FRAME dir=in cls=0 id=24 len=");

        FindInOrder(
            frames.Where(l => l.StartsWith("DNF_FRAME dir=out ", StringComparison.Ordinal)).ToArray(),
            "DNF_FRAME dir=out cls=1 id=49 len=",
            "DNF_FRAME dir=out cls=1 id=72 len=13 env=ok t=",
            "DNF_FRAME dir=out cls=1 id=73 len=13 env=ok t=",
            "DNF_FRAME dir=out cls=1 id=74 len=",
            "DNF_FRAME dir=out cls=1 id=75 len=");
    }

    /// <summary>一整局下来,帧日志每一行都是固定形状(没有载荷内容、账号、口令、频道名),毫秒数不倒退,也没有上限摘要行。</summary>
    [Fact]
    public void Every_frame_line_has_the_fixed_shape_and_carries_no_account_data()
    {
        string[] frames = FrameLines(WithFrameLog.Value);
        Assert.True(frames.Length > 20, "一整局应该收发了不少帧,实际 " + frames.Length + " 行");

        long previous = -1;
        foreach (string line in frames)
        {
            Assert.Matches(LineShape, line);
            Assert.DoesNotContain(LoopbackOnlineStack.DefaultAccount, line);
            Assert.DoesNotContain(LoopbackOnlineStack.DefaultPassword, line);
            Assert.DoesNotContain("syn01", line);
            Assert.DoesNotContain(" event=fail", line);
            Assert.DoesNotContain(" result=fail ", line);
            Assert.DoesNotContain("Exception:", line);
            Assert.DoesNotContain("Exception at", line);

            long t = long.Parse(line.Substring(line.LastIndexOf("t=", StringComparison.Ordinal) + 2), System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(t >= previous, "毫秒数倒退了:" + line);
            previous = t;
        }

        Assert.DoesNotContain(frames, l => l.StartsWith("DNF_FRAME summary", StringComparison.Ordinal));
    }

    /// <summary>
    /// 缺省关(不开 <c>-dnfframelog</c>)时一行帧日志都没有,其余日志与打开时逐字相同(只差耗时字段 <c>elapsedMs</c>):
    /// 即"关着时与以前一字不变"。
    /// </summary>
    [Fact]
    public void Without_the_flag_there_is_no_frame_line_and_the_other_logs_are_the_same_as_with_it()
    {
        string[] off = WithoutFrameLog.Value;
        string[] on = WithFrameLog.Value;

        Assert.DoesNotContain(off, l => l.Contains("DNF_FRAME"));
        Assert.NotEmpty(FrameLines(on));

        string[] offLines = off.Select(l => ElapsedField.Replace(l, "elapsedMs=_")).ToArray();
        string[] onLines = on.Where(l => !l.StartsWith("DNF_FRAME ", StringComparison.Ordinal))
            .Select(l => ElapsedField.Replace(l, "elapsedMs=_")).ToArray();
        Assert.Equal(offLines, onLines);
    }
}
