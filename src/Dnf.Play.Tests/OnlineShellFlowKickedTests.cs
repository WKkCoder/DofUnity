using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// M-07:断线通知带原因。被服务端踢下线(0/199)时登录页提示"账号在别处登录",掉线仍是"与服务器的连接已断开";
/// 外壳先发现 TCP 断了、踢线通知晚到一步时,把登录页上已经挂着的"连接断开"改成"账号在别处登录"(只改这一种情形)。
/// 跑在假后端上,没有真实网络;文案与日志行都是手写的字面值。
/// </summary>
public sealed class OnlineShellFlowKickedTests
{
    private const string KickedText = "账号在别处登录";
    private const string KickedTextAscii = "ACCOUNT LOGGED IN ELSEWHERE";
    private const string LostText = "与服务器的连接已断开";

    private static string Text(ShellRig rig) => OnlineShellText.Notice(rig.Flow.Notice, true);

    /// <summary>进了游戏之后掉线一次,停在挂着"连接断开"提示的登录页。</summary>
    private static ShellRig LoginPageAfterALoss()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
        rig.Poll();
        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
        return rig;
    }

    // ------------------------------------------------------------------ 文案与短码

    [Fact]
    public void The_kicked_notice_has_its_own_text_code_and_error_tone()
    {
        var notice = new OnlineNotice(OnlineNoticeKind.Kicked);

        Assert.Equal(KickedText, OnlineShellText.Notice(notice, true));
        Assert.Equal(KickedTextAscii, OnlineShellText.Notice(notice, false));
        Assert.Equal("kicked", notice.Reason);
        Assert.True(notice.IsError);
        Assert.Equal(ShellTone.Error, OnlineShellArt.ToneOf(notice));
    }

    [Fact]
    public void The_plain_disconnect_text_is_unchanged()
    {
        var notice = new OnlineNotice(OnlineNoticeKind.Disconnected);

        Assert.Equal(LostText, OnlineShellText.Notice(notice, true));
        Assert.Equal("DISCONNECTED FROM SERVER", OnlineShellText.Notice(notice, false));
        Assert.Equal("disconnected", notice.Reason);
    }

    // ------------------------------------------------------------------ 通知带原因

    [Fact]
    public void A_kick_notification_in_the_game_goes_back_to_login_with_the_kicked_notice()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        int serial = rig.Flow.StageSerial;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(serial + 1, rig.Flow.StageSerial);
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(1, rig.Backend.DisconnectCalls);
        Assert.Equal(new[]
        {
            "DNF_ONLINE stage=ingame event=fail reason=kicked",
            "DNF_ONLINE stage=login event=enter reason=disconnected",
        }, rig.Lines.TakeLast(2));
    }

    [Fact]
    public void A_loss_notification_still_shows_the_plain_disconnect_notice_whether_or_not_the_cause_is_spelled_out()
    {
        foreach (bool spelledOut in new[] { false, true })
        {
            var rig = new ShellRig();
            rig.ReachInGame();

            if (spelledOut)
            {
                rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
            }
            else
            {
                rig.Flow.NotifyDisconnected();
            }
            rig.Poll();

            Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
            Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
            Assert.Equal(LostText, Text(rig));
            Assert.Equal(new[]
            {
                "DNF_ONLINE stage=ingame event=fail reason=disconnected",
                "DNF_ONLINE stage=login event=enter reason=disconnected",
            }, rig.Lines.TakeLast(2));
        }
    }

    /// <summary>连接事件(后端的 Disconnected)订阅的是无参的那个:原因不明,按掉线算。</summary>
    [Fact]
    public void The_backends_own_disconnect_event_counts_as_a_loss()
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        rig.Backend.RaiseDisconnected();
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
    }

    /// <summary>同一帧里两种通知都来过:以"被踢"为准,不管谁先谁后(后端的掉线事件与城镇通道的踢线通知是两个来源)。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_kick_and_a_loss_in_the_same_frame_show_the_kicked_notice_in_either_order(bool kickFirst)
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        if (kickFirst)
        {
            rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
            rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
        }
        else
        {
            rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
            rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        }
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(1, rig.Backend.DisconnectCalls);
    }

    /// <summary>通知被处理一次就清掉:下一次轮询不会再来一遍,下一轮连接的掉线也不会带着上一轮的"被踢"。</summary>
    [Fact]
    public void A_handled_kick_does_not_colour_the_next_disconnect()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);

        rig.Flow.Login.Prefill("player_01", "pw-two");      // 回到登录之后口令已清,重新输入
        rig.Submit();
        rig.Pump(3);
        rig.Flow.Key(OnlineShellKey.Enter);
        rig.Pump(3);
        Assert.Equal(OnlineShellStage.InGame, rig.Flow.Stage);

        rig.Backend.RaiseDisconnected();
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
    }

    [Fact]
    public void A_kick_while_connecting_goes_back_to_login_with_the_kicked_notice_and_cancels_the_connect()
    {
        var rig = new ShellRig();
        var gate = new TaskCompletionSource<OnlineConnectOutcome>();
        rig.Backend.OnConnect = (t, ct) => gate.Task;
        rig.Fill();
        rig.Submit();
        CancellationToken token = rig.Backend.LastToken;
        Assert.NotEqual(OnlineShellStage.Login, rig.Flow.Stage);

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);
        Assert.True(token.IsCancellationRequested);
        Assert.False(rig.Flow.Busy);
    }

    /// <summary>已经在登录页、也没有"连接断开"的提示:没有连接可言,踢线通知照旧被忽略(与掉线通知一样)。</summary>
    [Fact]
    public void A_kick_notification_at_a_login_without_a_disconnect_notice_is_ignored()
    {
        var rig = new ShellRig();

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(1, rig.Flow.StageSerial);
        Assert.Null(rig.Flow.Notice);
        Assert.Equal(0, rig.Backend.DisconnectCalls);
    }

    // ------------------------------------------------------------------ 晚到的踢线通知

    /// <summary>外壳先发现 TCP 断了(登录页挂着"连接断开"),踢线通知晚一帧到:提示改成被踢,不重新走一遍回登录。</summary>
    [Fact]
    public void A_kick_notification_arriving_after_the_loss_upgrades_the_notice_without_re_entering_login()
    {
        ShellRig rig = LoginPageAfterALoss();
        int serial = rig.Flow.StageSerial;
        int lines = rig.Lines.Count;
        int disconnects = rig.Backend.DisconnectCalls;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(serial, rig.Flow.StageSerial);
        Assert.Equal(lines, rig.Lines.Count);
        Assert.Equal(disconnects, rig.Backend.DisconnectCalls);
    }

    [Fact]
    public void Refining_a_disconnect_notice_with_a_kick_gives_the_kicked_notice()
    {
        ShellRig rig = LoginPageAfterALoss();

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Kicked);

        Assert.Equal(OnlineNoticeKind.Kicked, rig.Flow.Notice.Kind);
        Assert.Equal(KickedText, Text(rig));
        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
    }

    [Fact]
    public void Refining_with_a_loss_changes_nothing()
    {
        ShellRig rig = LoginPageAfterALoss();
        OnlineNotice before = rig.Flow.Notice;

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Lost);

        Assert.Same(before, rig.Flow.Notice);
    }

    [Fact]
    public void Refining_never_replaces_a_login_notice_that_is_not_a_disconnect()
    {
        var rig = new ShellRig();
        rig.Backend.OnLogin = (u, p, ct) => Task.FromResult(OnlineAuthOutcome.Fail(OnlineNoticeKind.WrongCredentials));
        rig.Fill();
        rig.Submit();
        Assert.Equal(OnlineNoticeKind.WrongCredentials, rig.Flow.Notice.Kind);
        OnlineNotice before = rig.Flow.Notice;

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Kicked);

        Assert.Same(before, rig.Flow.Notice);
    }

    [Fact]
    public void Refining_a_login_without_any_notice_leaves_it_without_one()
    {
        var rig = new ShellRig();

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Kicked);

        Assert.Null(rig.Flow.Notice);
    }

    [Fact]
    public void Refining_outside_the_login_stage_changes_nothing()
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Kicked);

        Assert.Equal(OnlineShellStage.InGame, rig.Flow.Stage);
        Assert.Null(rig.Flow.Notice);
    }

    // ------------------------------------------------------------------ 画面

    /// <summary>登录页上真的画出了被踢的那句话(没有字体时是位图字的英文占位,语气是错误色)。</summary>
    [Fact]
    public void The_login_screen_draws_the_kicked_notice_in_the_error_tone()
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        SceneSprite notice = Assert.Single(rig.Flow.Scene.Build(0), s => s.AnimationPath == "login-notice");
        SpriteFrame expected = new OverlayArt().Text(KickedTextAscii, 1, OnlineShellArt.ToneTextColor(ShellTone.Error), ShellPaint.Navy);
        Assert.True(
            notice.Frame.Width == expected.Width && notice.Frame.Height == expected.Height && notice.Frame.Rgba.AsSpan().SequenceEqual(expected.Rgba));
    }
}
