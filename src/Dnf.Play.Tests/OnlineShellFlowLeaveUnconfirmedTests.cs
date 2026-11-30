using System.Reflection;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// S-1:离开副本没得到服务端确认(<see cref="ShellDisconnectCause.LeaveUnconfirmed"/>)的外壳收场:
/// 关连接、回登录页、提示"服务端未确认离开副本,请重新登录"、日志短码 <c>leave_unconfirmed</c>;优先级是被踢 &gt; 离开未确认 &gt; 掉线。
/// 跑在假后端上,没有真实网络;文案与日志行都是手写的字面值。
/// </summary>
public sealed class OnlineShellFlowLeaveUnconfirmedTests
{
    private const string UnconfirmedText = "服务端未确认离开副本，请重新登录";
    private const string UnconfirmedTextAscii = "LEAVE NOT CONFIRMED BY SERVER   PLEASE LOG IN AGAIN";
    private const string KickedText = "账号在别处登录";
    private const string LostText = "与服务器的连接已断开";

    private static string Text(ShellRig rig) => OnlineShellText.Notice(rig.Flow.Notice, true);

    // ------------------------------------------------------------------ 文案与短码

    [Fact]
    public void The_leave_unconfirmed_notice_has_its_own_text_code_and_error_tone()
    {
        var notice = new OnlineNotice(OnlineNoticeKind.LeaveUnconfirmed);

        Assert.Equal(UnconfirmedText, OnlineShellText.Notice(notice, true));
        Assert.Equal(UnconfirmedTextAscii, OnlineShellText.Notice(notice, false));
        Assert.Equal("leave_unconfirmed", notice.Reason);
        Assert.True(notice.IsError);
        Assert.Equal(ShellTone.Error, OnlineShellArt.ToneOf(notice));
    }

    /// <summary>新类别追加在 Kicked 之后,既有类别与断线原因的数值一个都不挪。</summary>
    [Fact]
    public void The_new_values_are_appended_after_the_existing_ones()
    {
        Assert.Equal((int)OnlineNoticeKind.Kicked + 1, (int)OnlineNoticeKind.LeaveUnconfirmed);
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, Enum.GetValues<OnlineNoticeKind>().Max());
        Assert.Equal(new[] { 0, 1, 2 }, new[]
        {
            (int)ShellDisconnectCause.Lost, (int)ShellDisconnectCause.Kicked, (int)ShellDisconnectCause.LeaveUnconfirmed,
        });
    }

    // ------------------------------------------------------------------ 通知带原因

    [Fact]
    public void A_leave_unconfirmed_notification_in_the_game_closes_the_connection_and_shows_the_notice_on_the_login_page()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        int serial = rig.Flow.StageSerial;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(serial + 1, rig.Flow.StageSerial);
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);
        Assert.Equal(UnconfirmedText, Text(rig));
        Assert.Equal(1, rig.Backend.DisconnectCalls);              // 关连接的是外壳回登录时那一下
        Assert.Equal(new[]
        {
            "DNF_ONLINE stage=ingame event=fail reason=leave_unconfirmed",
            "DNF_ONLINE stage=login event=enter reason=disconnected",
        }, rig.Lines.TakeLast(2));
    }

    [Fact]
    public void A_leave_unconfirmed_notification_is_handled_once()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();
        int lines = rig.Lines.Count;
        int serial = rig.Flow.StageSerial;

        rig.Pump(3);

        Assert.Equal(lines, rig.Lines.Count);
        Assert.Equal(serial, rig.Flow.StageSerial);
        Assert.Equal(1, rig.Backend.DisconnectCalls);
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);
    }

    /// <summary>它走自己的标志,不动既有的断线标志(那个标志的数值被别的测试按字面量断言:掉线 1、被踢 2)。</summary>
    [Fact]
    public void The_notification_uses_its_own_flag_and_leaves_the_disconnect_flag_alone()
    {
        var rig = new ShellRig();
        FieldInfo disconnect = typeof(OnlineShellFlow).GetField("_disconnectFlag", BindingFlags.Instance | BindingFlags.NonPublic)!;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);

        Assert.Equal(0, (int)disconnect.GetValue(rig.Flow)!);
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        Assert.Equal(2, (int)disconnect.GetValue(rig.Flow)!);
    }

    /// <summary>同一帧里几种原因都来过:被踢 &gt; 离开未确认 &gt; 掉线,不论到达顺序。</summary>
    [Theory]
    [InlineData("LK", OnlineNoticeKind.Kicked)]
    [InlineData("KL", OnlineNoticeKind.Kicked)]
    [InlineData("LU", OnlineNoticeKind.LeaveUnconfirmed)]
    [InlineData("UL", OnlineNoticeKind.LeaveUnconfirmed)]
    [InlineData("KU", OnlineNoticeKind.Kicked)]
    [InlineData("UK", OnlineNoticeKind.Kicked)]
    [InlineData("LKU", OnlineNoticeKind.Kicked)]
    [InlineData("ULK", OnlineNoticeKind.Kicked)]
    [InlineData("KUL", OnlineNoticeKind.Kicked)]
    [InlineData("L", OnlineNoticeKind.Disconnected)]
    [InlineData("U", OnlineNoticeKind.LeaveUnconfirmed)]
    [InlineData("K", OnlineNoticeKind.Kicked)]
    public void When_several_causes_arrive_in_one_frame_kicked_beats_leave_unconfirmed_beats_loss(string order, OnlineNoticeKind expected)
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        foreach (char letter in order)
        {
            rig.Flow.NotifyDisconnected(letter == 'K' ? ShellDisconnectCause.Kicked : letter == 'U' ? ShellDisconnectCause.LeaveUnconfirmed : ShellDisconnectCause.Lost);
        }
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(expected, rig.Flow.Notice.Kind);
        Assert.Equal(1, rig.Backend.DisconnectCalls);
    }

    /// <summary>后端自己的断线事件(TCP 断了)与"离开未确认"同一帧到:更具体的原因压过掉线。</summary>
    [Fact]
    public void The_backends_own_disconnect_event_does_not_hide_a_leave_unconfirmed_notification()
    {
        var rig = new ShellRig();
        rig.ReachInGame();

        rig.Backend.RaiseDisconnected();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);
    }

    /// <summary>处理过一次就清掉:下一轮连接的掉线不带着上一轮的"离开未确认"。</summary>
    [Fact]
    public void A_handled_leave_unconfirmed_does_not_colour_the_next_disconnect()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);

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

    /// <summary>选角界面上也一样:离开副本的通知来时外壳不在游戏里(例如已被别的原因带回选角),照旧回登录页。</summary>
    [Fact]
    public void A_leave_unconfirmed_notification_at_character_select_goes_back_to_login_too()
    {
        var rig = new ShellRig();
        rig.ReachCharacterSelect();

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);
        Assert.Equal("DNF_ONLINE stage=charselect event=fail reason=leave_unconfirmed", rig.Lines.TakeLast(2).First());
    }

    // ------------------------------------------------------------------ 已经在登录页

    /// <summary>已经在登录页(连接早已断开,服务端按断线收尾):不改提示、不重走登录、不再关一次连接。</summary>
    [Fact]
    public void A_leave_unconfirmed_notification_on_the_login_page_changes_nothing()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Lost);
        rig.Poll();
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
        int serial = rig.Flow.StageSerial;
        int lines = rig.Lines.Count;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(serial, rig.Flow.StageSerial);
        Assert.Equal(OnlineNoticeKind.Disconnected, rig.Flow.Notice.Kind);
        Assert.Equal(LostText, Text(rig));
        Assert.Equal(lines, rig.Lines.Count);
        Assert.Equal(1, rig.Backend.DisconnectCalls);
    }

    [Fact]
    public void A_leave_unconfirmed_notification_at_a_fresh_login_without_a_notice_is_ignored()
    {
        var rig = new ShellRig();

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineShellStage.Login, rig.Flow.Stage);
        Assert.Equal(1, rig.Flow.StageSerial);
        Assert.Null(rig.Flow.Notice);
        Assert.Equal(0, rig.Backend.DisconnectCalls);
    }

    /// <summary>被踢的通知晚一帧到登录页上挂着的"离开未确认"提示:不改它(只有"连接断开"才会被改成被踢)。</summary>
    [Fact]
    public void A_late_kick_does_not_overwrite_the_leave_unconfirmed_notice()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.Kicked);
        rig.Poll();

        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Flow.Notice.Kind);
        Assert.Equal(UnconfirmedText, Text(rig));
    }

    // ------------------------------------------------------------------ 关闭之后

    [Fact]
    public void After_shutdown_a_leave_unconfirmed_notification_is_ignored()
    {
        var rig = new ShellRig();
        rig.ReachInGame();
        rig.Flow.Shutdown();
        int disconnects = rig.Backend.DisconnectCalls;

        rig.Flow.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed);
        rig.Poll();

        Assert.Equal(OnlineShellStage.InGame, rig.Flow.Stage);
        Assert.Equal(disconnects, rig.Backend.DisconnectCalls);
    }

    // ------------------------------------------------------------------ 与既有提示并存

    [Fact]
    public void The_three_disconnect_notices_are_all_different()
    {
        string[] zh =
        {
            OnlineShellText.Notice(new OnlineNotice(OnlineNoticeKind.Disconnected), true),
            OnlineShellText.Notice(new OnlineNotice(OnlineNoticeKind.Kicked), true),
            OnlineShellText.Notice(new OnlineNotice(OnlineNoticeKind.LeaveUnconfirmed), true),
        };
        Assert.Equal(new[] { LostText, KickedText, UnconfirmedText }, zh);
        Assert.Equal(3, zh.Distinct().Count());
    }
}
