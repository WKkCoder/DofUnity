using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// M-08:联网副本里系统菜单选了"放弃回城",可控制器不在 <see cref="OnlineDungeonFlowPhase.InDungeon"/>(进图握手、放弃中、放权、等结算、结算菜单)——
/// 以前菜单一关什么也没发生;现在多一条"当前阶段不能放弃回城"的短提示,流程一点不变(阶段、命令、放弃/结算计数都不动)。
/// 真实路径:<c>GameFlow.ToggleMenu → Menu.Move/Choose → GameFlow.Poll → ApplyMenuAction → OnlineGiveUpDungeon(= 控制器的 RequestGiveUpDungeon)</c>。
/// 提示的存活期是"同一阶段内、瞬时提示的时长以内";阶段一变(握手完成、结算选完、回了城镇)它就不再出现。
/// 全部用探针场景台(逻辑时钟轮询);时间点手算:提示到期时刻 = 最近一次控制器轮询的时刻 + 瞬时提示时长(缺省 4000 毫秒)。
/// </summary>
public sealed class OnlineDungeonGiveUpHintTests
{
    private const string HintText = "当前阶段不能放弃回城";
    private const long HintMs = 4000;

    private static int GiveUpCommands(Rig4 rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    /// <summary>玩家的操作:Esc 打开系统菜单、向下一行到"放弃回城"、确定,然后流程轮询一次(不动控制器的时钟)。</summary>
    private static void PickGiveUpFromMenu(GameFlow flow)
    {
        Assert.True(flow.ToggleMenu());
        Assert.True(flow.Menu.Open);
        flow.Menu.Move(1);
        Assert.Equal(SystemMenuAction.ReturnToTown, flow.Menu.Items[flow.Menu.Selected]);
        flow.Menu.Choose();
        flow.Poll();
        Assert.False(flow.Menu.Open);                              // 菜单照常关上
    }

    /// <summary>流程与控制器的外部可见状态,选择前后对比"一点没动"用。</summary>
    private static (GameStage Stage, int Serial, OnlineDungeonFlowPhase Phase, int GiveUps, int Failures, int Settlements, int Runs, int History) Snapshot(Rig4 rig)
    {
        return (rig.Flow.Stage, rig.Flow.StageSerial, rig.Ctrl.Phase, rig.Flow.GiveUps, rig.Flow.Failures, rig.Flow.Settlements, rig.Flow.Runs, rig.Flow.History.Count);
    }

    private static void AssertHint(DungeonSelectNotice notice, long expiresAtMs)
    {
        Assert.NotNull(notice);
        Assert.Equal(DungeonSelectNoticeKind.GiveUpUnavailable, notice.Kind);
        Assert.Equal(HintText, notice.Message(hasFonts: true));
        Assert.Equal(ShellTone.Info, notice.Tone);
        Assert.Equal(expiresAtMs, notice.ExpiresAtMs);
    }

    /// <summary>进了副本、杀光、结算处理器接手:停在 <paramref name="hold"/> 指定的结算阶段(挂起等菜单 / 结算退出)。</summary>
    private static OnlineDungeonSettlementReady ReachSettlement(Rig4 rig, bool hold)
    {
        OnlineDungeonSettlementReady ready = null;
        rig.Ctrl.SettlementStarted += r =>
        {
            r.HoldForMenu = hold;
            ready = r;
        };
        EnterDungeon(rig);
        KillAll(rig);
        rig.PumpUntil(() => ready != null);
        return ready;
    }

    // ------------------------------------------------------------------ 能放弃的阶段:照旧放弃,没有提示

    [Fact]
    public void In_the_dungeon_the_menu_pick_still_gives_up_and_no_hint_appears_at_any_point()
    {
        // 保护:InDungeon 里菜单"放弃回城"原样生效——发一次放弃命令(1/45)、阶段变放弃中、提示是"正在放弃…"(不是新提示),
        // 服务端回城镇区域通知后回城镇、放弃记一次、没有结算;全程没有"不能放弃"的提示,回到城镇后控制器也没有任何提示。
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);

        PickGiveUpFromMenu(rig.Flow);

        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonSelectNoticeKind.GivingUp, rig.Ctrl.ActiveNotice?.Kind);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal((1, 0, 0), (rig.Flow.GiveUps, rig.Flow.Settlements, rig.Flow.Failures));
        Assert.Equal("online giveup", Reasons(rig.Flow).Last());
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    // ------------------------------------------------------------------ 不能放弃的阶段:一条提示,流程不动

    [Fact]
    public void While_releasing_the_exclusive_receive_the_menu_pick_only_shows_the_hint_and_it_dies_with_its_time()
    {
        // 保护:战斗收场、放权卡住(ReleasingExclusive)时选"放弃回城":阶段、舞台、各计数一点没动,没有发放弃命令;
        // 提示是"当前阶段不能放弃回城"(信息语气),到期时刻 = 最近一次控制器轮询的时刻 + 4000;差 1 毫秒还在、到点消失(放权仍卡着,阶段没变)。
        var releaseGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig4();
        ServeSettlementDungeon(rig, 2, returnDelayMs: 0.0);
        EnterDungeon(rig);
        rig.Port.LeaveExclusiveBehavior = _ => releaseGate.Task;
        KillAll(rig);
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.ReleasingExclusive);
        Assert.Null(rig.Ctrl.ActiveNotice);                        // 选之前没有任何提示
        var before = Snapshot(rig);
        long polledAt = rig.NowMs;

        PickGiveUpFromMenu(rig.Flow);

        Assert.Equal(before, Snapshot(rig));
        Assert.Equal(OnlineDungeonFlowPhase.ReleasingExclusive, rig.Ctrl.Phase);
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        Assert.Equal(0, GiveUpCommands(rig));
        AssertHint(rig.Ctrl.ActiveNotice, polledAt + HintMs);

        rig.Ctrl.Poll(polledAt + HintMs - 1);
        Assert.Equal(DungeonSelectNoticeKind.GiveUpUnavailable, rig.Ctrl.ActiveNotice?.Kind);
        Assert.Equal(OnlineDungeonFlowPhase.ReleasingExclusive, rig.Ctrl.Phase);
        rig.Ctrl.Poll(polledAt + HintMs);
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(OnlineDungeonFlowPhase.ReleasingExclusive, rig.Ctrl.Phase);
        releaseGate.SetResult(true);
    }

    [Fact]
    public void The_hint_does_not_follow_the_run_into_the_next_phase()
    {
        // 保护:提示只属于它出现时的阶段。放权卡住时选了放弃回城,随后放权完成、结算交接、控制器进入"挂起等结算"阶段:
        // 虽然提示的时长还没到(时钟只走了几十毫秒),这条话在新阶段里不再成立,不能挂着。
        var releaseGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig4();
        ServeSettlementDungeon(rig, 2, returnDelayMs: 0.0);
        OnlineDungeonSettlementReady ready = null;
        rig.Ctrl.SettlementStarted += r =>
        {
            r.HoldForMenu = true;
            ready = r;
        };
        EnterDungeon(rig);
        rig.Port.LeaveExclusiveBehavior = _ => releaseGate.Task;
        KillAll(rig);
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.ReleasingExclusive);
        long pickedAt = rig.NowMs;
        PickGiveUpFromMenu(rig.Flow);
        Assert.Equal(DungeonSelectNoticeKind.GiveUpUnavailable, rig.Ctrl.ActiveNotice?.Kind);

        releaseGate.SetResult(true);
        rig.PumpUntil(() => ready != null);

        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, rig.Ctrl.Phase);
        Assert.True(rig.NowMs < pickedAt + HintMs);                // 提示的时长远没到:消失靠的是阶段不同,不是到期
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Fact]
    public void In_the_settlement_menu_the_pick_shows_the_hint_keeps_the_hold_and_the_hint_is_gone_after_the_choice()
    {
        // 保护:结算菜单(挂起等结算)里选"放弃回城":提示出现;流程仍停在副本阶段、仍被拦着不退出、没有放弃计数、没有放弃命令;
        // 再选一次提示续期(到期时刻跟着最近一次轮询);之后在结算菜单里选"返回城镇":回城镇、记一次结算、不记放弃,城镇里不挂这条提示。
        using var rig = new Rig4();
        ServeSettlementDungeon(rig, 2, returnDelayMs: 0.0);
        OnlineDungeonSettlementReady ready = ReachSettlement(rig, hold: true);
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, rig.Ctrl.Phase);
        Assert.True(rig.Flow.OnlineHoldDungeonExit);
        var before = Snapshot(rig);
        long firstPoll = rig.NowMs;

        PickGiveUpFromMenu(rig.Flow);

        Assert.Equal(before, Snapshot(rig));
        Assert.True(rig.Flow.OnlineHoldDungeonExit);
        Assert.Equal(0, GiveUpCommands(rig));
        AssertHint(rig.Ctrl.ActiveNotice, firstPoll + HintMs);

        rig.NowMs += 1000;
        rig.Ctrl.Poll(rig.NowMs);
        Assert.Equal(DungeonSelectNoticeKind.GiveUpUnavailable, rig.Ctrl.ActiveNotice?.Kind);   // 还没到期
        PickGiveUpFromMenu(rig.Flow);
        AssertHint(rig.Ctrl.ActiveNotice, firstPoll + 1000 + HintMs);                           // 续期:从新的轮询时刻算
        Assert.Equal(before, Snapshot(rig));

        ready.CompleteChoice(SettlementChoice.ReturnToTown);

        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal((0, 1), (rig.Flow.GiveUps, rig.Flow.Settlements));
        Assert.Equal("online settlement ReturnToTown", Reasons(rig.Flow).Last());
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Fact]
    public void In_the_settling_exit_phase_the_pick_shows_the_hint_and_the_flow_waits_as_before()
    {
        // 保护:处理器不挂起、房间返回延迟还远(结算退出阶段)时选"放弃回城":同样只出提示,阶段仍是结算退出、仍在副本;
        // 随后这个阶段里的结算选择照常生效(回城、记一次结算、不记放弃),城镇里没有提示。
        using var rig = new Rig4();
        ServeSettlementDungeon(rig, 2, returnDelayMs: 600000.0);
        OnlineDungeonSettlementReady ready = ReachSettlement(rig, hold: false);
        Assert.Equal(OnlineDungeonFlowPhase.SettlingExit, rig.Ctrl.Phase);
        var before = Snapshot(rig);
        long polledAt = rig.NowMs;

        PickGiveUpFromMenu(rig.Flow);

        Assert.Equal(before, Snapshot(rig));
        Assert.Equal(0, GiveUpCommands(rig));
        AssertHint(rig.Ctrl.ActiveNotice, polledAt + HintMs);

        ready.CompleteChoice(SettlementChoice.ReturnToTown);

        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal((0, 1), (rig.Flow.GiveUps, rig.Flow.Settlements));
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Fact]
    public void While_already_giving_up_a_second_pick_keeps_the_giving_up_notice_sends_nothing_more_and_leaves_no_hint_behind()
    {
        // 保护:放弃中(等服务端回城)又选一次:提示仍是"正在放弃…"(进行中的提示压过瞬时提示)、不再发第二条放弃命令、阶段不变;
        // 放弃走完回城镇后,放弃只记一次,城镇里控制器没有任何提示(那句"不能放弃"不会跟到城镇里)。
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterDungeon(rig);
        PickGiveUpFromMenu(rig.Flow);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

        PickGiveUpFromMenu(rig.Flow);

        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonSelectNoticeKind.GivingUp, rig.Ctrl.ActiveNotice?.Kind);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal((1, 0, 0), (rig.Flow.GiveUps, rig.Flow.Settlements, rig.Flow.Failures));
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    // ------------------------------------------------------------------ 进图握手

    /// <summary>加载画面的占位时长(毫秒);握手卡在"进入独占收包"上,放行的时刻由测试决定。</summary>
    private static SplashScene DungeonSplash(string path) => new SplashScene(path, null, null, null, 0, 0, 2700.0);

    [Fact]
    public void During_the_handshake_the_request_is_ignored_with_a_hint_which_is_gone_once_the_dungeon_starts_and_then_giving_up_works()
    {
        // 保护:握手期间(Entering,带加载画面、没有进行中的提示)直接发放弃请求:阶段、舞台、命令一点没动(同 OnlineRetryInFlightIntegrationTests
        // 对握手期间被忽略的断言),只多一条提示;握手完成进了副本(InDungeon)后,提示随阶段消失,这时的放弃请求照常生效。
        var gate = new TaskCompletionSource();
        using var rig = new Rig4(dungeonSplash: DungeonSplash);
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        rig.Port.EnterExclusiveBehavior = ct =>
        {
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        };
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(GameStage.Loading, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        Assert.Null(rig.Ctrl.ActiveNotice);
        var before = Snapshot(rig);

        rig.Ctrl.RequestGiveUpDungeon();

        Assert.Equal(before, Snapshot(rig));
        Assert.Equal(0, GiveUpCommands(rig));
        AssertHint(rig.Ctrl.ActiveNotice, rig.NowMs + HintMs);

        gate.SetResult();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);
        Assert.Null(rig.Ctrl.ActiveNotice);                        // 阶段变了:提示不跟进副本

        rig.Ctrl.RequestGiveUpDungeon();
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonSelectNoticeKind.GivingUp, rig.Ctrl.ActiveNotice?.Kind);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Fact]
    public void During_the_handshake_without_a_load_screen_the_entering_notice_stays_on_top_of_the_hint()
    {
        // 保护:没有加载画面时握手期间已经有"正在请求进入联网副本…"(进行中的提示):玩家看到的还是它,请求被忽略、流程不动。
        var gate = new TaskCompletionSource();
        using var rig = new Rig4();
        ServeRoomDungeon(rig);
        rig.Port.EnterExclusiveBehavior = ct =>
        {
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        };
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        Assert.Equal(DungeonSelectNoticeKind.Entering, rig.Ctrl.ActiveNotice?.Kind);
        var before = Snapshot(rig);

        rig.Ctrl.RequestGiveUpDungeon();

        Assert.Equal(before, Snapshot(rig));
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Equal(DungeonSelectNoticeKind.Entering, rig.Ctrl.ActiveNotice?.Kind);
    }

    // ------------------------------------------------------------------ 没有联网副本在跑

    [Fact]
    public void With_no_online_dungeon_running_the_request_shows_nothing()
    {
        // 保护:控制器空闲(没有进行中的联网副本)时没有"阶段"可言,放弃请求既不生效也不出提示——城镇里不会冒出这句话。
        using var rig = new Rig4();
        rig.Flow.EnterTown("boot");
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);

        rig.Ctrl.RequestGiveUpDungeon();

        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(0, rig.Flow.GiveUps);
        Assert.Equal(0, GiveUpCommands(rig));
    }
}
