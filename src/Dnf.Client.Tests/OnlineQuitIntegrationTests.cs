using System.Diagnostics;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网退出收尾协调器(S-03)与真的联网进副本控制器联动:副本里、放弃回城中、放独占收包卡住、进图握手(成功与失败)、已断线、控制器空闲(城镇)。
/// 用场景台 <c>Rig</c>(真 <see cref="OnlineDungeonFlowController"/> + 假端口 + 逻辑时钟):协调器每圈调一次 Advance(宿主每帧一次的写法),
/// 数假端口收到的 1/45 命令条数。结算页与结算后菜单的联动见 <see cref="OnlineQuitSettlementIntegrationTests"/>。
/// </summary>
public sealed class OnlineQuitIntegrationTests
{
    /// <summary>
    /// 协调器总上限(逻辑毫秒):不是在测上限的用例都取最大值,等于不设上限。总上限数的是逻辑时钟,而逻辑时钟每圈只前进 20 毫秒、前台每圈真睡约 2 毫秒:
    /// 缺省的 15000 毫秒 = 750 圈 ≈ 1.5 秒真实时间;可控制器的后台链路(线程池上的停战斗任务、放独占收包、进图握手与回城串的真实窗口)只认真实时间,
    /// 机器一忙就比 1.5 秒慢,协调器先报 TimedOut——那是用例自己"逻辑时钟对真实时间"的耦合,不是产品行为。
    /// 缺省值本身与"上限先到就超时"的判法由 OnlineQuitCoordinatorTests 钉(缺省 15000、恰在上限那一刻回到空闲算完成);
    /// 总上限先到的这种联动,由下面 The_cap_stops_the_wait_… 用小上限单独测。
    /// </summary>
    private const long UnreachableCapMs = long.MaxValue;

    /// <summary>等后台链路走完的有界轮询都用这个真实时间上限(秒级,不是圈数):条件成立立刻返回,只有真走不完才会等满它再失败。</summary>
    private static readonly TimeSpan RealLimit = TimeSpan.FromSeconds(30);

    private static OnlineDungeonCombatOptions GiveUpOptions(int giveUpTimeoutMs)
    {
        return new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            GiveUpTimeout = TimeSpan.FromMilliseconds(giveUpTimeoutMs),
            SettlementTimeout = TimeSpan.FromSeconds(30),
        };
    }

    /// <summary>假端口收到的放弃命令(1/45)条数。</summary>
    private static int GiveUpCommands(Rig rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    /// <summary>放弃命令(1/45)是后台任务写进假端口的:有界等到至少 <paramref name="count"/> 条(真实时间上限 <see cref="RealLimit"/>),并断言它真的到了。</summary>
    private static void WaitForGiveUpCommands(Rig rig, int count)
    {
        Assert.True(
            SpinWait.SpinUntil(() => GiveUpCommands(rig) >= count, RealLimit),
            "放弃命令没在 " + (int)RealLimit.TotalSeconds + " 秒内送到假端口:" + GiveUpCommands(rig) + " 条");
    }

    /// <summary>逻辑时钟前进 20 毫秒,轮询流程与控制器一圈(<paramref name="pollFlow"/> 为假时只轮询控制器)。</summary>
    private static void StepRig(Rig rig, bool pollFlow = true)
    {
        rig.NowMs += 20;
        if (pollFlow)
        {
            rig.Flow.Session?.Update(20, 0, 0);
            rig.Flow.Splash?.Advance(20);
            rig.Flow.Select?.Advance(20);
        }
        rig.Ctrl.Poll(rig.NowMs);
        if (pollFlow)
        {
            rig.Flow.Poll();
        }
        Thread.Sleep(2);
    }

    /// <summary>
    /// 宿主每帧一次的写法:先让协调器出一步,是终止步骤就停,否则前进一圈。返回每一圈出的步骤。
    /// 有界等待按真实时间(<see cref="RealLimit"/>)而不是圈数:后台链路走的是真实时间,圈数换算不成秒数。
    /// </summary>
    private static List<OnlineQuitStep> RunUntilTerminal(Rig rig, OnlineQuitCoordinator quit, bool pollFlow = true)
    {
        var steps = new List<OnlineQuitStep>();
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < RealLimit)
        {
            OnlineQuitStep step = quit.Advance(rig.Ctrl, null, rig.NowMs);
            steps.Add(step);
            if (OnlineQuitCoordinator.IsTerminal(step))
            {
                return steps;
            }
            StepRig(rig, pollFlow);
        }
        Assert.Fail("退出收尾没在 " + (int)RealLimit.TotalSeconds + " 秒内走完;phase=" + rig.Ctrl.Phase + " stage=" + rig.Flow.Stage);
        return steps;
    }

    /// <summary>放弃回城的真实窗口缺省取 30 秒:假服务端会回,窗口只是"等不到才收尾"的兜底;要测窗口到点的用例自己给小值。</summary>
    private static Rig NewRig(int giveUpTimeoutMs = 30_000)
    {
        return new Rig(o =>
        {
            o.ReturnPlace = new TownPlace(ReturnTownId, ReturnAreaId);
            o.CombatOptions = GiveUpOptions(giveUpTimeoutMs);
        });
    }

    // ---------- 副本里 ----------

    [Fact]
    public void Quit_in_the_dungeon_posts_exactly_one_giveup_and_ends_back_in_town()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);

        OnlineQuitStep first = quit.Request(rig.Ctrl, null, rig.NowMs);

        Assert.Equal(OnlineQuitStep.GiveUp, first);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(1, rig.Port.LeaveExclusiveCalls);
        Assert.DoesNotContain(OnlineQuitStep.GiveUp, steps);   // 之后的每一帧都没有再出放弃
        Assert.Equal(0, rig.Disconnects);
    }

    [Fact]
    public void Quit_in_the_dungeon_ends_when_the_unanswered_giveup_times_out_inside_the_controller()
    {
        // 服务端不回放弃:控制器自己等满放弃超时后收尾,协调器随之完成(不是总上限超时)。
        // S-1 改写:原先是"等满超时后本地回城镇";现在放弃发出而回城串没等到、服务端很可能仍把玩家放在副本里(信念 In),
        // 控制器走"离开未确认"收尾:不在本地落城镇、不记放弃回城,通知宿主关连接(场景台里没配 OnLeaveUnconfirmed,按约定退回 OnDisconnected 回调)。
        // 退出本来就要关连接,协调器照常以 Returned 完成。
        using Rig rig = NewRig(giveUpTimeoutMs: 80);
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp);
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);   // 没有本地假装回城
        Assert.Equal(0, rig.Flow.GiveUps);
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(1, GiveUpCommands(rig));
    }

    [Fact]
    public void The_cap_stops_the_wait_while_the_giveup_is_still_unanswered_and_nothing_is_resent()
    {
        // 控制器自己的放弃超时很长,协调器的总上限先到:不再等,放弃只发过一次
        using Rig rig = NewRig(giveUpTimeoutMs: 60000);
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp);   // 服务端不回放弃(场景台默认会回回城串,这里要"一直没回")
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator(400);
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.TimedOut, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Timeout, quit.Reason);
        Assert.Equal(400, quit.ElapsedMs);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);   // 控制器还在等服务端
        WaitForGiveUpCommands(rig, 1);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.DoesNotContain(OnlineQuitStep.GiveUp, steps);
    }

    [Fact]
    public void Quit_while_the_players_own_giveup_is_already_in_flight_only_waits()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        rig.Ctrl.RequestGiveUpDungeon();   // 玩家自己先放弃了
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);

        OnlineQuitStep first = quit.Request(rig.Ctrl, null, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Wait, first);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);
        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.False(quit.GiveUpIssued);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
    }

    [Fact]
    public void Quit_waits_while_the_exclusive_receive_is_still_being_handed_back_and_finishes_once_it_is()
    {
        // 放弃已经生效、控制器卡在"放独占收包":协调器只等(不重发、不提前断开),放开之后才完成
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        rig.Port.LeaveExclusiveBehavior = _ =>
        {
            rig.Port.CountLeaveExclusive();
            return release.Task;
        };
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        var watch = Stopwatch.StartNew();
        while (rig.Ctrl.Phase != OnlineDungeonFlowPhase.ReleasingExclusive && watch.Elapsed < RealLimit)
        {
            quit.Advance(rig.Ctrl, null, rig.NowMs);
            StepRig(rig);
        }
        Assert.Equal(OnlineDungeonFlowPhase.ReleasingExclusive, rig.Ctrl.Phase);
        for (int i = 0; i < 25; i++)
        {
            Assert.Equal(OnlineQuitStep.Wait, quit.Advance(rig.Ctrl, null, rig.NowMs));
            StepRig(rig);
        }
        Assert.True(quit.Active);
        Assert.Equal(OnlineDungeonFlowPhase.ReleasingExclusive, rig.Ctrl.Phase);

        release.SetResult(true);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, GiveUpCommands(rig));
    }

    // ---------- 进图握手 ----------

    [Fact]
    public void Quit_during_the_enter_handshake_waits_then_gives_up_once_inside_the_dungeon()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);

        OnlineQuitStep first = quit.Request(rig.Ctrl, null, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Wait, first);
        Assert.Equal(0, GiveUpCommands(rig));   // 握手还没完,不发放弃
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Single(steps, s => s == OnlineQuitStep.GiveUp);   // 进了副本之后放弃,且只一次
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
    }

    [Fact]
    public void Quit_during_an_enter_handshake_that_fails_ends_with_one_leave_from_the_controller_and_none_from_the_coordinator()
    {
        // S-1 改写(原名 ..._ends_without_any_giveup):进图握手超时(1/15 发出而 0/27 没来)时,服务端有没有受理不知道(信念 Maybe),
        // 控制器自己收尾:发一次 1/45 把可能已受理的进图撤回,短窗口内没等到回城串就当"服务端本来就不在副本里",照常结束。
        // 退出协调器自己仍一条放弃都不出(GiveUpIssued 为假):那一条 1/45 是控制器发的,不是协调器发的。
        using Rig rig = NewRig();
        rig.Port.SetResponder((cls, id, payload) => Array.Empty<CombatKit.ServerFrame>());   // 什么都不回:装载通知等不到,握手超时
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);
        Assert.Equal(OnlineQuitStep.Wait, quit.Request(rig.Ctrl, null, rig.NowMs));

        // 只轮询控制器:选择屏没被流程复位,再轮询流程会立刻重新进一次(场景台的已知特性,见放权失败那组测试)
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit, pollFlow: false);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.False(quit.GiveUpIssued);
        Assert.Equal(1, GiveUpCommands(rig));   // 控制器发的那一条,只一次
    }

    // ---------- 断线、空闲 ----------

    [Fact]
    public void Quit_when_the_connection_is_already_gone_ends_at_once_and_sends_nothing()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        rig.Port.IsDisconnected = true;
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);

        OnlineQuitStep step = quit.Request(rig.Ctrl, null, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, quit.Reason);
        Assert.False(quit.Active);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));
    }

    [Fact]
    public void Quit_with_an_idle_controller_is_not_needed_and_sends_nothing()
    {
        // 联网城镇里:控制器空闲,没有任何要先放弃的东西
        using Rig rig = NewRig();
        rig.Start();
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);

        OnlineQuitStep step = quit.Request(rig.Ctrl, null, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Done, step);
        Assert.Equal(OnlineQuitReason.NotNeeded, quit.Reason);
        Assert.False(quit.Active);
        Assert.Empty(rig.Port.Commands);
    }

    // ---------- 强制 ----------

    [Fact]
    public void A_second_quit_during_the_giveup_forces_done_and_sends_no_second_giveup()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator(UnreachableCapMs);
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        OnlineQuitStep second = quit.Request(rig.Ctrl, null, rig.NowMs + 100);

        Assert.Equal(OnlineQuitStep.Done, second);
        Assert.Equal(OnlineQuitReason.Forced, quit.Reason);
        Assert.False(quit.Active);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        WaitForGiveUpCommands(rig, 1);
        Assert.Equal(1, GiveUpCommands(rig));
    }

    // ---------- 快照与执行 ----------

    [Fact]
    public void Snapshot_follows_the_controller_phase_and_the_port_disconnect_flag()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());

        OnlineQuitSnapshot idle = OnlineQuitSnapshot.From(rig.Ctrl, null);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, idle.DungeonPhase);
        Assert.False(idle.Disconnected);
        Assert.False(idle.SettlementChoicePending);
        Assert.False(idle.ReturnToTownEnabled);

        EnterDungeon(rig);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, OnlineQuitSnapshot.From(rig.Ctrl, null).DungeonPhase);

        rig.Port.IsDisconnected = true;
        Assert.True(OnlineQuitSnapshot.From(rig.Ctrl, null).Disconnected);
    }

    [Fact]
    public void Executing_the_giveup_step_reaches_the_controller_once_however_often_it_is_repeated()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);

        OnlineQuitCoordinator.Execute(OnlineQuitStep.Wait, rig.Ctrl, null);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);   // 只有放弃这一步才动控制器
        OnlineQuitCoordinator.Execute(OnlineQuitStep.GiveUp, rig.Ctrl, null);
        OnlineQuitCoordinator.Execute(OnlineQuitStep.GiveUp, rig.Ctrl, null);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
    }

    [Fact]
    public void Executing_steps_with_no_controllers_is_harmless()
    {
        OnlineQuitCoordinator.Execute(OnlineQuitStep.GiveUp, null, null);
        OnlineQuitCoordinator.Execute(OnlineQuitStep.ChooseReturnToTown, null, null);
        OnlineQuitCoordinator.Execute(OnlineQuitStep.Done, null, null);
    }

    // ---------- 宿主粘合 OnlineQuitDriver 与真控制器 ----------

    /// <summary>宿主的接法:快照读真控制器,放弃这一步交给真控制器,时钟用场景台的逻辑时钟;总上限同协调器的用例,取够不着的值(见 <see cref="UnreachableCapMs"/>)。</summary>
    private static OnlineQuitDriver NewDriver(Rig rig, List<string> lines)
    {
        return new OnlineQuitDriver(
            () => OnlineQuitSnapshot.From(rig.Ctrl, null),
            step => OnlineQuitCoordinator.Execute(step, rig.Ctrl, null),
            () => rig.NowMs,
            lines.Add,
            UnreachableCapMs);
    }

    [Fact]
    public void The_driver_menu_quit_in_the_dungeon_gives_up_once_and_reports_the_end_back_in_town()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        var lines = new List<string>();
        OnlineQuitDriver driver = NewDriver(rig, lines);

        Assert.True(driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        bool ended = false;
        var watch = Stopwatch.StartNew();
        while (!ended && watch.Elapsed < RealLimit)
        {
            ended = driver.Pump();
            if (!ended)
            {
                StepRig(rig);
            }
        }

        Assert.True(ended);
        Assert.True(driver.Finished);
        Assert.Equal(OnlineQuitReason.Returned, driver.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(3, lines.Count);
        Assert.Equal("DNF_ONLINE stage=quit event=begin source=menu phase=InDungeon", lines[0]);
        Assert.Equal("DNF_ONLINE stage=quit event=giveup", lines[1]);
        Assert.StartsWith("DNF_ONLINE stage=quit event=done reason=returned elapsedMs=", lines[2]);
        Assert.False(driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));   // 菜单的退出标志是粘性的:收尾走完之后不再接管
        Assert.Equal(1, GiveUpCommands(rig));
    }

    [Fact]
    public void The_driver_window_quit_is_cancelled_first_and_a_second_one_forces_with_a_single_giveup()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        var lines = new List<string>();
        OnlineQuitDriver driver = NewDriver(rig, lines);

        Assert.False(driver.AllowWindowQuit());   // 取消这次退出,先放弃
        Assert.True(driver.Active);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        for (int i = 0; i < 3; i++)
        {
            StepRig(rig);
        }
        Assert.True(driver.AllowWindowQuit());    // 再来一次:强制放行

        Assert.Equal(OnlineQuitReason.Forced, driver.Reason);
        Assert.False(driver.Active);
        Assert.True(driver.Finished);
        WaitForGiveUpCommands(rig, 1);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal("DNF_ONLINE stage=quit event=begin source=window phase=InDungeon", lines[0]);
        Assert.StartsWith("DNF_ONLINE stage=quit event=done reason=forced elapsedMs=", lines[lines.Count - 1]);
    }

    [Fact]
    public void The_driver_lets_a_window_quit_straight_through_when_the_connection_is_gone_or_the_hero_is_in_town()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        var lines = new List<string>();
        OnlineQuitDriver driver = NewDriver(rig, lines);

        Assert.True(driver.AllowWindowQuit());   // 联网城镇里(控制器空闲):不收尾
        EnterDungeon(rig);
        rig.Port.IsDisconnected = true;
        Assert.True(driver.AllowWindowQuit());   // 副本里但连接已断:放弃发不出去,不等

        Assert.Empty(lines);
        Assert.Equal(0, GiveUpCommands(rig));
    }
}
