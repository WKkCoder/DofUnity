using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// M-07:联网城镇控制器把"被服务端踢下线(0/199)"与"掉线"分开告诉外壳,登录页因此显示"账号在别处登录"或"与服务器的连接已断开"。
/// 跑在内存假后端与真宿主(外壳阶段机)上:
/// 原因码 8 是服务端保活连续超时的踢线(台账 E-420),对玩家只是连接断了,仍按掉线提示;其它原因码(含 0、1、7、9)按被踢;
/// 服务端先推 0/199 再关连接,主线程第一次看到的常常是"连接断了"的标志与队里的 0/199 同时在,这时也要认成被踢;
/// 外壳先一步回了登录页(先挂上"连接断开")、控制器随后清收才读到 0/199 时,把提示改成被踢。
/// 日志行只看脱敏后的固定格式;文案是手写的字面值。
/// </summary>
public sealed class OnlineTownControllerKickedNoticeTests
{
    private const string KickedText = "账号在别处登录";
    private const string LostText = "与服务器的连接已断开";

    private static OnlineTownController Create(TownHostRig rig, ITownCommandTransport transport)
    {
        return OnlineTownController.Create(rig.Host, OnlineTownHostTests.BuildAtlas(), customTransport: transport, log: rig.Log);
    }

    private static TownHostRig EnteredRig()
    {
        var rig = new TownHostRig();
        rig.EnterInGame(0);
        return rig;
    }

    private static string Text(TownHostRig rig) => OnlineShellText.Notice(rig.Host.Flow.Notice, true);

    private static string[] Matching(TownHostRig rig, string needle) => rig.TownLines().Where(l => l.Contains(needle)).ToArray();

    // ------------------------------------------------------------------ 原因码

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(1305)]
    public void A_kick_with_any_reason_other_than_the_heartbeat_timeout_shows_the_logged_in_elsewhere_notice(int reason)
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: reason));
        controller.Poll(rig.Now += 16);
        rig.Tick();

        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Host.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=" + reason }, Matching(rig, "event=disconnect"));
        Assert.Contains("DNF_ONLINE stage=ingame event=fail reason=kicked", rig.HostLines());
    }

    /// <summary>原因码 8:服务端等不到保活应答踢线。日志仍写 kicked code=8(事实),但给玩家的话是"连接已断开",不是"别处登录"。</summary>
    [Fact]
    public void A_heartbeat_timeout_kick_keeps_the_plain_disconnect_notice_but_is_still_logged_as_a_kick()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 8));
        controller.Poll(rig.Now += 16);
        rig.Tick();

        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=8" }, Matching(rig, "event=disconnect"));
        Assert.Contains("DNF_ONLINE stage=ingame event=fail reason=disconnected", rig.HostLines());
    }

    /// <summary>
    /// 队里先后有两条 0/199 时以先到的为准:通道读到第一条就停手,控制器认定"已经被踢"之后不再替它多收一次,
    /// 所以原因码与给玩家的提示都按第一条算,后一条不能把它改掉(先 8 后 1311 仍是"连接断开",先 1311 后 8 仍是"账号在别处登录")。
    /// </summary>
    [Theory]
    [InlineData(8, 1311, false)]
    [InlineData(1311, 8, true)]
    public void With_two_kicks_in_the_queue_the_first_one_decides_the_reason_and_the_notice(int first, int second, bool kickedNotice)
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: first));
        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: second));
        controller.Poll(rig.Now += 16);
        rig.Tick();

        Assert.Equal(first, controller.Coordinator.KickReasonCode);
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=" + first }, Matching(rig, "event=disconnect"));
        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(kickedNotice ? OnlineNoticeKind.Kicked : OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(kickedNotice ? KickedText : LostText, Text(rig));
    }

    // ------------------------------------------------------------------ 踢线通知与断线标志同时在

    /// <summary>
    /// 服务端推 0/199 再关连接:传输层先后收到"踢线通知"与"连接断了"(顺序不拘),主线程第一次轮询时两个都已就位。
    /// 通道先处理断线标志、踢线通知要再收一次才读到;控制器在断线时再收一次,所以仍写 kicked 与原因码、登录页提示被踢。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_kick_queued_together_with_the_connection_loss_is_recognised_as_a_kick(bool kickFirst)
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        if (kickFirst)
        {
            transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 1311));
            transport.RaiseDisconnect();
        }
        else
        {
            transport.RaiseDisconnect();
            transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 1311));
        }
        controller.Poll(rig.Now += 16);
        rig.Tick();

        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=1311" }, Matching(rig, "event=disconnect"));
        Assert.True(controller.Coordinator.IsKicked);
        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Host.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
    }

    [Fact]
    public void A_heartbeat_kick_queued_together_with_the_connection_loss_keeps_the_plain_disconnect_notice()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 8));
        transport.RaiseDisconnect();
        controller.Poll(rig.Now += 16);
        rig.Tick();

        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=8" }, Matching(rig, "event=disconnect"));
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
    }

    // ------------------------------------------------------------------ 外壳先一步回了登录页

    /// <summary>
    /// 真实顺序:每帧先轮询外壳、后轮询城镇控制器。后端的"连接断了"事件让外壳先回登录页(挂着"连接断开"),
    /// 宿主在销毁控制器之前调一次 <see cref="OnlineTownController.FlushDisconnectBeforeDispose"/>:清收时读到 0/199,把提示改成被踢。
    /// </summary>
    [Fact]
    public void A_kick_found_by_the_flush_after_the_shell_went_back_to_login_first_upgrades_the_notice()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        rig.Port(0).Inner.RaiseLost();                                       // 后端的连接事件:外壳记下"连接断了"(原因不明)
        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 1312));
        transport.RaiseDisconnect();
        rig.Tick();

        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);                // 外壳抢先一步
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.False(controller.DisconnectLogged);

        controller.FlushDisconnectBeforeDispose(rig.Now += 16);

        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Host.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=1312" }, Matching(rig, "event=disconnect"));
    }

    [Fact]
    public void A_flush_that_finds_only_a_heartbeat_kick_leaves_the_plain_disconnect_notice()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        rig.Port(0).Inner.RaiseLost();
        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 8));
        transport.RaiseDisconnect();
        rig.Tick();

        controller.FlushDisconnectBeforeDispose(rig.Now += 16);

        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=kicked code=8" }, Matching(rig, "event=disconnect"));
    }

    [Fact]
    public void A_flush_after_a_plain_loss_leaves_the_plain_disconnect_notice()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        rig.Port(0).Inner.RaiseLost();
        transport.RaiseDisconnect();
        rig.Tick();

        controller.FlushDisconnectBeforeDispose(rig.Now += 16);

        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=connection_lost" }, Matching(rig, "event=disconnect"));
    }

    /// <summary>
    /// 清收只在通道已经记下"连接断了"之后才补收一次(上面几条);通道没见到断线标志时不替它多收。
    /// 这里在途的切区请求先被"切区被拒"打断:通道的一次轮询在那一条停手,排在后面的 0/199 还留在队里,而通道没有断线标志、清收也不去多读,
    /// 所以按"连接断开"算:日志 connection_lost,登录页上挂着的"连接断开"提示不动,通道也不会被标成被踢。
    /// (钉的是当前行为:连接没断就不多收;以后若要让清收在这种边角里也读到踢线,改实现的同时改这条。)
    /// </summary>
    [Fact]
    public void A_flush_does_not_read_ahead_for_a_kick_while_the_channel_has_not_seen_the_connection_drop()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);
        TownAtlas atlas = OnlineTownHostTests.BuildAtlas();
        Assert.True(controller.Coordinator.BeginAreaChange(new TownPlace(1, 0), new TownPlace(1, 1), atlas.GetArea(1, 1), 1, 1, 200, 295, 1, 0, rig.Now));

        transport.Push(new TownInboundEvent(TownInboundKind.SetUserAreaError, errorCode: 0x5A));   // 在途的切区被拒:通道的这一次轮询到此为止
        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 1314));            // 后面跟着的 0/199 还没被读到
        rig.Port(0).Inner.RaiseLost();                                                              // 外壳先记下连接断了
        rig.Tick();
        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);

        controller.FlushDisconnectBeforeDispose(rig.Now += 16);

        Assert.False(controller.Coordinator.HasInFlight);                    // 在途请求已被"切区被拒"收掉
        Assert.False(controller.Coordinator.IsLost);
        Assert.False(controller.Coordinator.IsKicked);
        Assert.Equal(new[] { "DNF_ONLINE stage=town event=disconnect reason=connection_lost" }, Matching(rig, "event=disconnect"));
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Host.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
    }

    /// <summary>
    /// 玩家在被踢提示出来之后又去登录页敲了别的失败(比如口令错),提示已经不是"连接断开":晚到的清收不能把它盖掉。
    /// 这里用"提示已被换掉"代替:清收之前先让外壳把提示换成别的类别(登录失败),清收之后仍是那一条。
    /// </summary>
    [Fact]
    public void A_flush_never_overwrites_a_login_notice_that_is_not_the_disconnect_one()
    {
        using TownHostRig rig = EnteredRig();
        var transport = new OnlineTownHostTests.RecordingTransport();
        using OnlineTownController controller = Create(rig, transport);

        rig.Port(0).Inner.RaiseLost();
        rig.Tick();
        Assert.Equal(OnlineShellStage.Login, rig.Host.Stage);
        rig.Host.Flow.Key(OnlineShellKey.Enter);                              // 回到登录页时口令已清:再提交,登录页换成"口令不能为空"的本地检查提示
        rig.Tick();
        OnlineNoticeKind current = rig.Host.Flow.Notice.Kind;
        Assert.Equal(OnlineNoticeKind.InvalidPassword, current);

        transport.Push(new TownInboundEvent(TownInboundKind.Kicked, reasonCode: 1313));
        controller.FlushDisconnectBeforeDispose(rig.Now += 16);

        Assert.Equal(current, rig.Host.Flow.Notice.Kind);
    }
}
