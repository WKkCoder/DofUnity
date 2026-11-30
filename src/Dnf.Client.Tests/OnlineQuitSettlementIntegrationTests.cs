using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网退出收尾协调器(S-03)在结算页与结算后菜单里的联动:场景台 <c>SettleRig</c>(真联网进副本控制器 + 真结算控制器 + 假端口与假传输,逻辑时钟)。
/// 结算页(含还在推进 1/72 到 1/74 的那几帧)与菜单走"返回城镇"这一条路(<see cref="OnlineSettlementController.Choose"/>,与玩家点菜单同一条),
/// 1/75 至多发一次、不发放弃与重试;结算通知超时的降级菜单由结算控制器自己发那一次 1/45。副本与进图握手里的联动见 <see cref="OnlineQuitIntegrationTests"/>。
/// </summary>
public sealed class OnlineQuitSettlementIntegrationTests
{
    /// <summary>结算已推进完(72、73 有回复,74 发出),菜单就绪;对 1/75 的回复交给 <paramref name="onEplp"/>(null 表示静默)。</summary>
    private static void WireStandardServer(SettleRig rig, Action<byte[]> onEplp)
    {
        WireStandardDungeonResponder(rig, monsterCount: 1);
        AutoAdvance(rig.Transport, CardRightBytes(1), onEplp);
    }

    /// <summary>进副本、杀光,轮询到刚进结算页(控制器已被结算接管、还在推进 1/72)。</summary>
    private static void ReachSettlementPage(SettleRig rig)
    {
        rig.EnterTownAndDungeon();
        rig.KillAllInCurrentRun();
        rig.PumpUntil(() => rig.SettleCtrl.IsActive);
    }

    private static void ReachMenuReady(SettleRig rig)
    {
        ReachSettlementPage(rig);
        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.MenuReady);
    }

    private static List<OnlineQuitStep> RunUntilTerminal(SettleRig rig, OnlineQuitCoordinator quit, int maxIterations = 1500)
    {
        var steps = new List<OnlineQuitStep>();
        for (int i = 0; i < maxIterations; i++)
        {
            OnlineQuitStep step = quit.Advance(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);
            steps.Add(step);
            if (OnlineQuitCoordinator.IsTerminal(step))
            {
                return steps;
            }
            rig.Step(20);
            Thread.Sleep(2);
        }
        Assert.Fail("退出收尾没在 " + maxIterations + " 圈内走完;dungeon=" + rig.DungeonCtrl.Phase + " settle=" + rig.SettleCtrl.Phase);
        return steps;
    }

    private static int Sent(SettleRig rig, ushort packetId)
    {
        return rig.Transport.Sent.Count(s => s.PacketId == packetId);
    }

    private static ushort[] SentIds(SettleRig rig)
    {
        return rig.Transport.Sent.Select(s => s.PacketId).ToArray();
    }

    // ---------- 结算菜单 ----------

    [Fact]
    public void Quit_on_the_settlement_menu_chooses_return_to_town_once_and_ends_in_town()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachMenuReady(rig);
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, rig.DungeonCtrl.Phase);
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep first = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, first);
        Assert.Equal(SettlementChoice.ReturnToTown, rig.SettleCtrl.PendingChoice);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.DungeonCtrl.Phase);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.SettleCtrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));   // 一次 1/75,没有放弃(1/45)与重试
        Assert.DoesNotContain(OnlineQuitStep.ChooseReturnToTown, steps);
        Assert.Equal(1, rig.LogSnapshot().Count(l => l == ChooseReturnByPlayer));
        Assert.DoesNotContain(ChooseReturnByCountdown, rig.LogSnapshot());
    }

    [Fact]
    public void Quit_while_the_settlement_page_is_still_advancing_waits_for_the_menu_then_chooses_once()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachSettlementPage(rig);
        Assert.NotEqual(OnlineSettlementPhase.MenuReady, rig.SettleCtrl.Phase);   // 菜单还没就绪:1/72 到 1/74 在推进
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, rig.DungeonCtrl.Phase);
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep first = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Wait, first);
        Assert.Equal(SettlementChoice.None, rig.SettleCtrl.PendingChoice);
        Assert.Equal(0, Sent(rig, 75));
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Single(steps, s => s == OnlineQuitStep.ChooseReturnToTown);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));
        Assert.Equal(1, rig.LogSnapshot().Count(l => l == ChooseReturnByPlayer));
    }

    [Fact]
    public void Quit_on_the_timed_out_settlement_menu_returns_to_town_with_a_single_giveup_command()
    {
        // 结算通知超时的降级菜单只开放"返回城镇":结算控制器自己发那一次 1/45,服务端回 0/23 + 0/24 后回城
        using var rig = new SettleRig(
            configureSettle: o => o.TownReturnWaitTimeoutMs = 100,
            configureDungeon: d => d.CombatOptions = new OnlineDungeonCombatOptions
            {
                PollInterval = TimeSpan.FromMilliseconds(10),
                SettlementTimeout = TimeSpan.FromMilliseconds(80),
            });
        WireStandardDungeonResponder(rig, monsterCount: 1, omitSettlementB: true);   // 只回 0x22,不回 0x23
        rig.Transport.SetSendHandler((id, _) =>
        {
            if (id == SessionLifecyclePayloads.GiveUpGamePacketId)
            {
                rig.Transport.Push(PacketClass.Noti, TownAreaPayloads.UserAreaPacketId, UserAreaBytes(SelfUid, 1, 2, 150, 200));
                rig.Transport.Push(PacketClass.Noti, TownAreaPayloads.AreaUsersPacketId, AreaUsersBytes(1, 2));
            }
            return Task.FromResult(FrameStatus.Ok);
        });
        rig.EnterTownAndDungeon();
        rig.KillAllInCurrentRun();
        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.MenuDegraded);
        Assert.Empty(rig.Transport.Sent);
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep first = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, first);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);
        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(new ushort[] { 45 }, SentIds(rig));
    }

    [Fact]
    public void Quit_on_the_menu_when_the_server_never_confirms_ends_by_the_controllers_own_fallback_with_one_command()
    {
        // 服务端不回 1/75:结算控制器等满回复超时后自己安全回城;协调器只等、不重发
        using var rig = new SettleRig();
        WireStandardServer(rig, onEplp: null);
        ReachMenuReady(rig);
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));
        Assert.DoesNotContain(OnlineQuitStep.ChooseReturnToTown, steps);
    }

    [Fact]
    public void The_cap_stops_the_wait_when_the_server_never_confirms_and_the_controllers_own_timeout_is_longer()
    {
        using var rig = new SettleRig(configureSettle: o => o.EplpReplyTimeoutMs = 60000);
        WireStandardServer(rig, onEplp: null);
        ReachMenuReady(rig);
        var quit = new OnlineQuitCoordinator(400);
        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.TimedOut, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Timeout, quit.Reason);
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.SettleCtrl.Phase);   // 控制器还在等
        Assert.Equal(1, Sent(rig, 75));
        Assert.DoesNotContain(OnlineQuitStep.ChooseReturnToTown, steps);
    }

    [Fact]
    public void Quit_on_the_settlement_menu_when_the_connection_is_gone_ends_at_once_and_sends_nothing_more()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachMenuReady(rig);
        rig.Port.IsDisconnected = true;
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep step = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, quit.Reason);
        Assert.Equal(SettlementChoice.None, rig.SettleCtrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));   // 推进的三条,没有 1/75
    }

    [Fact]
    public void A_second_quit_on_the_settlement_menu_forces_done_and_the_choice_was_sent_only_once()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, onEplp: null);
        ReachMenuReady(rig);
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs));

        OnlineQuitStep second = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs + 50);

        Assert.Equal(OnlineQuitStep.Done, second);
        Assert.Equal(OnlineQuitReason.Forced, quit.Reason);
        rig.Step();
        rig.Step();
        Assert.Equal(1, Sent(rig, 75));
        Assert.Equal(1, rig.LogSnapshot().Count(l => l == ChooseReturnByPlayer));
    }

    // ---------- 快照与执行 ----------

    [Fact]
    public void Snapshot_on_the_menu_offers_return_to_town_and_reports_the_choice_as_pending_after_choosing()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, onEplp: null);
        ReachSettlementPage(rig);

        OnlineQuitSnapshot advancing = OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl);
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, advancing.DungeonPhase);
        Assert.False(advancing.ReturnToTownEnabled);   // 推进期间菜单不可选
        Assert.False(advancing.SettlementChoicePending);

        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.MenuReady);
        OnlineQuitSnapshot ready = OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl);
        Assert.True(ready.ReturnToTownEnabled);
        Assert.False(ready.SettlementChoicePending);

        OnlineQuitCoordinator.Execute(OnlineQuitStep.ChooseReturnToTown, rig.DungeonCtrl, rig.SettleCtrl);
        OnlineQuitCoordinator.Execute(OnlineQuitStep.ChooseReturnToTown, rig.DungeonCtrl, rig.SettleCtrl);   // 重复执行:被控制器拒绝,不重发
        OnlineQuitSnapshot chosen = OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl);
        Assert.True(chosen.SettlementChoicePending);
        Assert.False(chosen.ReturnToTownEnabled);
        Assert.Equal(1, Sent(rig, 75));
    }

    [Fact]
    public void Snapshot_without_a_settlement_controller_never_offers_the_choice()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, onEplp: null);
        ReachMenuReady(rig);

        OnlineQuitSnapshot snapshot = OnlineQuitSnapshot.From(rig.DungeonCtrl, null);

        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, snapshot.DungeonPhase);
        Assert.False(snapshot.ReturnToTownEnabled);
        Assert.False(snapshot.SettlementChoicePending);
    }

    // ---------- 宿主粘合 OnlineQuitDriver 与真结算控制器 ----------

    [Fact]
    public void The_driver_menu_quit_on_the_settlement_menu_chooses_return_to_town_once_and_reports_the_end()
    {
        using var rig = new SettleRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachMenuReady(rig);
        var lines = new List<string>();
        var driver = new OnlineQuitDriver(
            () => OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl),
            step => OnlineQuitCoordinator.Execute(step, rig.DungeonCtrl, rig.SettleCtrl),
            () => rig.NowMs,
            lines.Add);

        Assert.True(driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));
        Assert.Equal(SettlementChoice.ReturnToTown, rig.SettleCtrl.PendingChoice);
        bool ended = false;
        for (int i = 0; i < 1500 && !ended; i++)
        {
            ended = driver.Pump();
            if (!ended)
            {
                rig.Step(20);
                Thread.Sleep(2);
            }
        }

        Assert.True(ended);
        Assert.Equal(OnlineQuitReason.Returned, driver.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));   // 一次 1/75,没有放弃(1/45)与重试
        Assert.Equal(3, lines.Count);
        Assert.Equal("DNF_ONLINE stage=quit event=begin source=menu phase=HoldingForSettlement", lines[0]);
        Assert.Equal("DNF_ONLINE stage=quit event=choose choice=ReturnToTown", lines[1]);
        Assert.StartsWith("DNF_ONLINE stage=quit event=done reason=returned elapsedMs=", lines[2]);
        Assert.Equal(1, rig.LogSnapshot().Count(l => l == ChooseReturnByPlayer));
    }
}
