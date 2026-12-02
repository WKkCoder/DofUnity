using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-6:翻牌等待(<see cref="OnlineSettlementPhase.RevealingCard"/>)被打断时的收尾——断线、释放控制器、外部在翻牌中途重开一局、服务端在翻牌期间直接回城——
/// 每条路都要回到干净状态:阶段回空闲、传输订阅摘掉、排队的选择与校准计数/起点不漏到下一局、不多发任何命令、不多写日志。
/// 用 <see cref="DirectRig"/>(手动逻辑时钟),控制器取缺省的 5000 毫秒翻牌等待;时间线同 <see cref="SettlementCardRevealControllerTests"/>(翻牌起点 1032,到点 6032)。
/// 退出收尾协调器在翻牌期间的联动见 <see cref="SettlementCardRevealQuitTests"/>。
/// </summary>
public sealed class SettlementCardRevealResetTests
{
    private const long RevealStartMs = 1032;
    private const long ReadyMs = 6032;

    private const string DisconnectedInReveal = P + " event=fail reason=disconnected step=RevealingCard";
    private const string TownServerReturn = P + " event=town reason=server_return area=pre_dungeon signal=noti2";
    private const string CalibRevealNone = "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=0 noti260=0 first_push_ms=none";

    private static DirectRig RevealRig(Action<OnlineSettlementOptions> more = null)
    {
        return new DirectRig(o =>
        {
            o.CardRevealWaitMs = OnlineSettlementOptions.DefaultCardRevealWaitMs;
            more?.Invoke(o);
        });
    }

    private static void ReachReveal(DirectRig rig, long startAtMs = 1000)
    {
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(startAtMs);
        rig.StartSettlement();
        rig.PollAt(startAtMs + 16);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);
        rig.PollAt(startAtMs + 32);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
    }

    // ----------------------------------------------------------------------------------------------
    // 断线
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_disconnect_during_the_reveal_cleans_up_once_drops_the_queued_choice_and_the_next_settlement_starts_clean()
    {
        // 保护:翻牌等待里断线(事件与"已断线"标志同时到):下一次轮询收尾——阶段回空闲、传输订阅摘掉、通知宿主恰好一次、写一行断线失败行(所处阶段 RevealingCard)、
        // 不交还选择、不撤销别的东西;排队的选择(选其他副本)随之丢弃:原来的到点时刻(6032)什么也不发生,不再通知、不写日志、不发 1/75。
        // 连接恢复后的下一局从干净状态开始:翻牌等待重新计时(新起点 8032,到点 13032)、倒计时到那时才起算、上一局排队的选择不会漏过来。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.SelectDungeon));
        Assert.Equal(1, rig.Transport.FrameSubscribers);
        Assert.Equal(1, rig.Transport.DisconnectSubscribers);

        rig.Transport.TriggerDisconnect();
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);   // 信号要到下一次轮询才处理
        Assert.Equal(0, rig.Disconnects);

        rig.PollAt(2000);

        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.False(rig.Ctrl.IsActive);
        Assert.Equal(1, rig.Disconnects);
        Assert.Empty(rig.Completed);
        Assert.Equal(0, rig.Transport.FrameSubscribers);
        Assert.Equal(0, rig.Transport.DisconnectSubscribers);
        Assert.False(rig.Flow.OnlineHoldDungeonExit);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(Seq(StandardPreamble, DisconnectedInReveal), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));

        // 原来的就绪时刻与之后:什么也不发生
        rig.PollAt(ReadyMs);
        rig.PollAt(ReadyMs + 100);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(Seq(StandardPreamble, DisconnectedInReveal), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.Empty(rig.Completed);

        // 下一局:连接恢复后重新开结算
        rig.Transport.IsDisconnected = false;
        rig.PollAt(8000);
        rig.StartSettlement();
        rig.PollAt(8016);
        rig.PollAt(8032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);

        rig.PollAt(13031);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(13032);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(Seq(StandardPreamble, DisconnectedInReveal, StandardPreamble), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74, 72, 73, 74 }, SentIds(rig));
        Assert.Equal(1, rig.Disconnects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Either_disconnect_signal_alone_ends_the_reveal_too(bool flagOnly)
    {
        // 保护:翻牌等待也只靠两个断线信号里的任何一个就收尾(只触发事件 / 只置"已断线"标志),各通知宿主一次、写一行断线失败行。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        if (flagOnly)
        {
            rig.Transport.IsDisconnected = true;
        }
        else
        {
            rig.Transport.RaiseDisconnectedEventOnly();
        }
        rig.PollAt(2000);

        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(Seq(StandardPreamble, DisconnectedInReveal), AllLogs(rig));
        Assert.Equal(0, rig.Transport.FrameSubscribers);
        rig.PollAt(2016);
        rig.PollAt(ReadyMs);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(Seq(StandardPreamble, DisconnectedInReveal), AllLogs(rig));
    }

    // ----------------------------------------------------------------------------------------------
    // 释放控制器
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void Disposing_the_controller_during_the_reveal_cleans_up_and_nothing_runs_at_the_old_ready_time()
    {
        // 保护:翻牌等待里释放控制器:回空闲、提示清空、传输订阅摘掉、没有选择在途;排队的选择(重试)被丢弃;之后轮询(含原来的就绪时刻)没有任何动作:
        // 不写日志、不发 1/75、不交还选择;释放后的选择请求被拒绝。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.Retry));

        rig.Ctrl.Dispose();

        Assert.False(rig.Ctrl.IsActive);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Null(rig.Ctrl.CurrentNotice);
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(0, rig.Transport.FrameSubscribers);
        Assert.Equal(0, rig.Transport.DisconnectSubscribers);

        rig.PollAt(ReadyMs - 1);
        rig.PollAt(ReadyMs);
        rig.PollAt(ReadyMs + 100);

        Assert.False(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        Assert.Equal(StandardPreamble, AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.Empty(rig.Completed);
        Assert.Equal(0, rig.Disconnects);
    }

    // ----------------------------------------------------------------------------------------------
    // 外部在翻牌中途重开一局
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void Starting_a_new_settlement_in_the_middle_of_the_reveal_drops_the_queue_and_the_counters_and_times_the_new_reveal_afresh()
    {
        // 保护:翻牌等待里宿主又交来一次结算(控制器先收尾上一局再开新的):上一局排队的选择(返回城镇)被丢弃、翻牌推送计数清零(两类推送都清)、
        // 新一局从推进 1/72 重新走,翻牌起点 3032(不是旧起点 1032),到点 8032;到点时没有 queued 的 choose、没有 1/75,倒计时此刻起算。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        rig.Transport.Push(PacketClass.Noti, 14, new byte[] { 1 });
        rig.Transport.Push(PacketClass.Noti, 260, new byte[] { 2 });
        rig.PollAt(2000);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        Assert.Equal(1, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti260Count);

        rig.PollAt(3000);
        rig.StartSettlement();

        Assert.Equal(OnlineSettlementPhase.AdvancingScoreScroll, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);
        Assert.Equal(1, rig.Transport.FrameSubscribers);
        rig.PollAt(3016);
        rig.PollAt(3032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);

        rig.PollAt(ReadyMs);   // 旧的就绪时刻 6032:新一局还在翻牌
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(8031);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(8032);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(Seq(StandardPreamble, StandardPreamble), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74, 72, 73, 74 }, SentIds(rig));
        Assert.Empty(rig.Completed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_settlement_cut_short_in_the_reveal_leaves_no_counting_state_for_the_pushes_of_the_next_one(bool byServerReturn)
    {
        // 保护:翻牌等待里被打断(断线 / 服务端回城信号)的一局把翻牌计数与起点收干净:
        // 收尾时公开属性回到零(NOTI/14 个数、NOTI/260 个数、第一条毫秒 -1,打断前是 1、1、2000 - 1032 = 968);
        // 下一局(8000 开始)推进阶段里读到的 NOTI/14 与 NOTI/260 不再被当作翻牌推送数(翻牌起点还没记),它的翻牌行(到点 13032)全零、none。
        using DirectRig rig = RevealRig(o => o.CalibrationLog = true);
        ReachReveal(rig);
        rig.Transport.Push(PacketClass.Noti, 14, new byte[] { 1 });
        rig.Transport.Push(PacketClass.Noti, 260, new byte[] { 2 });
        rig.PollAt(2000);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(968, rig.Ctrl.CardRevealFirstPushMs);

        string cutLine;
        if (byServerReturn)
        {
            PushNoti2(rig.Transport);
            cutLine = TownServerReturn;
        }
        else
        {
            rig.Transport.TriggerDisconnect();
            cutLine = DisconnectedInReveal;
        }
        rig.PollAt(2016);

        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);

        rig.Transport.IsDisconnected = false;
        rig.PollAt(8000);
        rig.StartSettlement();
        rig.Transport.Push(PacketClass.Noti, 14, new byte[] { 3 });
        rig.Transport.Push(PacketClass.Noti, 260, new byte[] { 4 });
        rig.PollAt(8016);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);

        rig.PollAt(8032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(13032);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(Seq(StandardPreamble, cutLine, StandardPreamble, CalibRevealNone), AllLogs(rig));
    }

    // ----------------------------------------------------------------------------------------------
    // 服务端在翻牌期间直接回城
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_server_return_signal_during_the_reveal_ends_the_settlement_as_a_server_return_and_the_queued_choice_never_runs()
    {
        // 保护:翻牌等待里收到服务端回城信号(0/2,用户并没有选择):按"服务端已回城"收尾——回城落点、提示"服务端已将角色送回城镇"、宿主收到返回城镇;
        // 排队的选择(选其他副本)作废:原来的就绪时刻什么也不发生,不写 choose 行、不发 1/75。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.SelectDungeon));
        PushNoti2(rig.Transport);

        rig.PollAt(2000);

        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(OnlineSettlementNoticeKind.ServerReturnedToTown, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(Seq(StandardPreamble, TownServerReturn), AllLogs(rig));

        rig.PollAt(ReadyMs);
        rig.PollAt(ReadyMs + 100);
        Assert.Equal(Seq(StandardPreamble, TownServerReturn), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.Single(rig.Completed);
        Assert.Equal(0, rig.Transport.FrameSubscribers);
    }

    // ----------------------------------------------------------------------------------------------
    // 翻牌期间的包不影响后续
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_next_settlement_after_a_normal_one_starts_with_an_empty_queue_and_fresh_timing()
    {
        // 保护:一局正常走完(排队的选择在 6032 执行、回城确认)之后,下一局(7000 起)的翻牌等待重新计时(起点 7032,到点 12032),
        // 且没有残留的排队选择:到点菜单就绪、没有任何 choose 行。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        AutoAdvance(rig.Transport, CardRightBytes(1), payload => ConfirmWithNoti2(rig.Transport, payload));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(ReadyMs);
        rig.PollAt(ReadyMs + 16);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        int logsAfterFirst = AllLogs(rig).Length;

        rig.PollAt(7000);
        rig.StartSettlement();
        rig.PollAt(7016);
        rig.PollAt(7032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(12031);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(12032);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(StandardPreamble, AllLogs(rig).Skip(logsAfterFirst).ToArray());
        Assert.Single(rig.Completed);
    }
}
