using System.Reflection;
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

    /// <summary>
    /// 两个后台线程同时报"掉线"与"被踢"(<see cref="OnlineShellFlow.NotifyDisconnected(ShellDisconnectCause)"/> 约定可以在任何线程上调):
    /// 不论交错成什么样,两边都调完之后标志只能是"被踢"——掉线先到不能把被踢挡掉,一次比较交换失败也不能让被踢丢掉。
    /// 依赖私有字段名 <c>_disconnectFlag</c>(只用来每轮清零与读回)。正确的实现在任何交错下都通过;所以这条只可能因为实现写错而失败:
    /// 每一轮由主线程清零、同时放行两个线程(掉线那边按轮次错开几十纳秒)、等两边都调完再读回,跑十万轮,让"被踢那边读到 0、
    /// 掉线那边在它比较交换之前抢先写了 1"这种几纳秒的窗口被撞上很多次。
    /// </summary>
    [Fact]
    public void Concurrent_loss_and_kick_notifications_always_settle_on_the_kicked_state()
    {
        const int Rounds = 100_000;
        var rig = new ShellRig();
        FieldInfo flag = typeof(OnlineShellFlow).GetField("_disconnectFlag", BindingFlags.Instance | BindingFlags.NonPublic)!;
        int go = 0;
        int lostDone = 0;
        int kickDone = 0;
        Exception failure = null;

        void Worker(ShellDisconnectCause cause, bool stagger)
        {
            try
            {
                for (int round = 1; round <= Rounds; round++)
                {
                    var wait = new SpinWait();
                    while (Volatile.Read(ref go) < round)
                    {
                        wait.SpinOnce(-1);
                    }
                    if (stagger)
                    {
                        Thread.SpinWait(round & 31);
                    }
                    rig.Flow.NotifyDisconnected(cause);
                    if (cause == ShellDisconnectCause.Lost)
                    {
                        Volatile.Write(ref lostDone, round);
                    }
                    else
                    {
                        Volatile.Write(ref kickDone, round);
                    }
                }
            }
            catch (Exception e)
            {
                failure = e;
                Volatile.Write(ref lostDone, int.MaxValue);
                Volatile.Write(ref kickDone, int.MaxValue);
            }
        }

        var lost = new Thread(() => Worker(ShellDisconnectCause.Lost, true)) { IsBackground = true };
        var kick = new Thread(() => Worker(ShellDisconnectCause.Kicked, false)) { IsBackground = true };
        int wrong = 0;
        lost.Start();
        kick.Start();
        try
        {
            for (int round = 1; round <= Rounds && failure == null; round++)
            {
                flag.SetValue(rig.Flow, 0);
                Volatile.Write(ref go, round);
                var wait = new SpinWait();
                while (Volatile.Read(ref lostDone) < round || Volatile.Read(ref kickDone) < round)
                {
                    wait.SpinOnce(-1);
                }
                if ((int)flag.GetValue(rig.Flow)! != 2)
                {
                    wrong++;
                }
            }
        }
        finally
        {
            Volatile.Write(ref go, int.MaxValue);        // 万一提前退出,放开还在等的工作线程
            lost.Join();
            kick.Join();
        }

        Assert.Null(failure);
        Assert.Equal(0, wrong);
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

    /// <summary>
    /// 补改只在登录阶段做。上一条里不在登录阶段时本来就没有提示,看不出阶段这道守卫;而正常流程里"连接断开"只会挂在登录页上
    /// (每次换阶段都先清提示),所以要看到这道守卫,得手动摆出"不在登录阶段、却挂着连接断开提示"的状态:这里用反射调外壳自己的设提示方法摆出来。
    /// </summary>
    [Fact]
    public void Refining_outside_the_login_stage_leaves_even_a_disconnect_notice_alone()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        var stray = new OnlineNotice(OnlineNoticeKind.Disconnected);
        typeof(OnlineShellFlow).GetMethod("SetNotice", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(rig.Flow, new object[] { stray });
        Assert.Equal(OnlineShellStage.InGame, rig.Flow.Stage);
        Assert.Same(stray, rig.Flow.Notice);

        rig.Flow.RefineDisconnectNotice(ShellDisconnectCause.Kicked);

        Assert.Equal(OnlineShellStage.InGame, rig.Flow.Stage);
        Assert.Same(stray, rig.Flow.Notice);
    }

    /// <summary>
    /// 已经在登录页、"连接断开"的提示还挂着,又来一次掉线通知(无原因或原因是掉线):只是把标志取走,提示仍是原来那一条对象,也没有重新走一遍回登录;
    /// 只有"被踢"的通知才会去补改提示(上面几条)。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_second_loss_notification_at_the_login_page_leaves_the_disconnect_notice_as_it_is(bool spellOutTheCause)
    {
        ShellRig rig = LoginPageAfterALoss();
        OnlineNotice before = rig.Flow.Notice;
        int serial = rig.Flow.StageSerial;
        int lines = rig.Lines.Count;

        if (spellOutTheCause)
        {
            rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
        }
        else
        {
            rig.Flow.NotifyDisconnected();
        }
        rig.Poll();

        Assert.Same(before, rig.Flow.Notice);
        Assert.Equal(LostText, Text(rig));
        Assert.Equal(serial, rig.Flow.StageSerial);
        Assert.Equal(lines, rig.Lines.Count);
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
