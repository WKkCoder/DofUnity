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

    /// <summary>宿主每帧一次的写法:先让协调器出一步,是终止步骤就停,否则前进一圈。返回每一圈出的步骤。</summary>
    private static List<OnlineQuitStep> RunUntilTerminal(Rig rig, OnlineQuitCoordinator quit, bool pollFlow = true, int maxIterations = 4000)
    {
        var steps = new List<OnlineQuitStep>();
        for (int i = 0; i < maxIterations; i++)
        {
            OnlineQuitStep step = quit.Advance(rig.Ctrl, null, rig.NowMs);
            steps.Add(step);
            if (OnlineQuitCoordinator.IsTerminal(step))
            {
                return steps;
            }
            StepRig(rig, pollFlow);
        }
        Assert.Fail("退出收尾没在 " + maxIterations + " 圈内走完;phase=" + rig.Ctrl.Phase + " stage=" + rig.Flow.Stage);
        return steps;
    }

    private static Rig NewRig(int giveUpTimeoutMs = 5000)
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
        var quit = new OnlineQuitCoordinator();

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
        // 服务端不回放弃:控制器自己等满放弃超时后回城,协调器随之完成(不是总上限超时)
        using Rig rig = NewRig(giveUpTimeoutMs: 80);
        ServeRoomDungeon(rig);
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, GiveUpCommands(rig));
    }

    [Fact]
    public void The_cap_stops_the_wait_while_the_giveup_is_still_unanswered_and_nothing_is_resent()
    {
        // 控制器自己的放弃超时很长,协调器的总上限先到:不再等,放弃只发过一次
        using Rig rig = NewRig(giveUpTimeoutMs: 60000);
        ServeRoomDungeon(rig);
        EnterDungeon(rig);
        var quit = new OnlineQuitCoordinator(400);
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.TimedOut, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Timeout, quit.Reason);
        Assert.Equal(400, quit.ElapsedMs);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);   // 控制器还在等服务端
        Assert.True(SpinWait.SpinUntil(() => GiveUpCommands(rig) >= 1, TimeSpan.FromSeconds(5)));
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
        var quit = new OnlineQuitCoordinator();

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
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        for (int i = 0; i < 4000 && rig.Ctrl.Phase != OnlineDungeonFlowPhase.ReleasingExclusive; i++)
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
        var quit = new OnlineQuitCoordinator();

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
    public void Quit_during_an_enter_handshake_that_fails_ends_without_any_giveup()
    {
        using Rig rig = NewRig();
        rig.Port.SetResponder((cls, id, payload) => Array.Empty<CombatKit.ServerFrame>());   // 什么都不回:装载通知等不到,握手超时
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.Wait, quit.Request(rig.Ctrl, null, rig.NowMs));

        // 只轮询控制器:选择屏没被流程复位,再轮询流程会立刻重新进一次(场景台的已知特性,见放权失败那组测试)
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit, pollFlow: false);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.False(quit.GiveUpIssued);
        Assert.Equal(0, GiveUpCommands(rig));
    }

    // ---------- 断线、空闲 ----------

    [Fact]
    public void Quit_when_the_connection_is_already_gone_ends_at_once_and_sends_nothing()
    {
        using Rig rig = NewRig();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        rig.Port.IsDisconnected = true;
        var quit = new OnlineQuitCoordinator();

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
        var quit = new OnlineQuitCoordinator();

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
        var quit = new OnlineQuitCoordinator();
        Assert.Equal(OnlineQuitStep.GiveUp, quit.Request(rig.Ctrl, null, rig.NowMs));

        OnlineQuitStep second = quit.Request(rig.Ctrl, null, rig.NowMs + 100);

        Assert.Equal(OnlineQuitStep.Done, second);
        Assert.Equal(OnlineQuitReason.Forced, quit.Reason);
        Assert.False(quit.Active);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.True(SpinWait.SpinUntil(() => GiveUpCommands(rig) >= 1, TimeSpan.FromSeconds(5)));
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
}
