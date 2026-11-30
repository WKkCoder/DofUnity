using static Dnf.Client.OnlineDungeonFlowPhase;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网退出收尾协调器(S-03)的纯逻辑测试:手写阶段快照 + 毫秒时钟,逐阶段验证"先放弃/选回城再断开"。
/// 与真控制器联动的测试见 OnlineQuitIntegrationTests。
/// </summary>
public sealed class OnlineQuitCoordinatorTests
{
    private const OnlineQuitStep None = OnlineQuitStep.None;
    private const OnlineQuitStep Wait = OnlineQuitStep.Wait;
    private const OnlineQuitStep GiveUp = OnlineQuitStep.GiveUp;
    private const OnlineQuitStep Choose = OnlineQuitStep.ChooseReturnToTown;
    private const OnlineQuitStep Done = OnlineQuitStep.Done;
    private const OnlineQuitStep TimedOut = OnlineQuitStep.TimedOut;

    /// <summary>手写快照:默认连接正常、没有在途选择、结算菜单可选"返回城镇"。</summary>
    private static OnlineQuitSnapshot Snap(
        OnlineDungeonFlowPhase? phase,
        bool disconnected = false,
        bool pending = false,
        bool enabled = true)
    {
        return new OnlineQuitSnapshot(disconnected, phase, pending, enabled);
    }

    // ---------- 各阶段的目标行为 ----------

    [Theory]
    [InlineData(Entering, Wait)]
    [InlineData(InDungeon, GiveUp)]
    [InlineData(GivingUp, Wait)]
    [InlineData(StoppingCombatBeforeRelease, Wait)]
    [InlineData(ReleasingExclusive, Wait)]
    [InlineData(HoldingForSettlement, Choose)]
    [InlineData(SettlingExit, Choose)]
    public void Request_in_each_busy_phase_gives_the_first_step_for_that_phase(OnlineDungeonFlowPhase phase, OnlineQuitStep expected)
    {
        var coordinator = new OnlineQuitCoordinator();

        OnlineQuitStep step = coordinator.Request(Snap(phase), 1000);

        Assert.Equal(expected, step);
        Assert.True(coordinator.Active);
        Assert.False(coordinator.Finished);
        Assert.Equal(1000, coordinator.StartedAtMs);
    }

    [Fact]
    public void Request_in_the_dungeon_marks_giveup_issued_and_nothing_else()
    {
        var coordinator = new OnlineQuitCoordinator();

        coordinator.Request(Snap(InDungeon), 0);

        Assert.True(coordinator.GiveUpIssued);
        Assert.False(coordinator.ChooseIssued);
    }

    [Fact]
    public void Request_on_the_settlement_page_marks_choose_issued_and_not_giveup()
    {
        var coordinator = new OnlineQuitCoordinator();

        coordinator.Request(Snap(HoldingForSettlement), 0);

        Assert.True(coordinator.ChooseIssued);
        Assert.False(coordinator.GiveUpIssued);
    }

    [Theory]
    [InlineData(Entering)]
    [InlineData(GivingUp)]
    [InlineData(StoppingCombatBeforeRelease)]
    [InlineData(ReleasingExclusive)]
    public void Waiting_phases_never_give_up_and_never_choose(OnlineDungeonFlowPhase phase)
    {
        var coordinator = new OnlineQuitCoordinator();

        coordinator.Request(Snap(phase), 0);
        for (int i = 1; i <= 5; i++)
        {
            Assert.Equal(Wait, coordinator.Advance(Snap(phase), i * 100));
        }

        Assert.False(coordinator.GiveUpIssued);
        Assert.False(coordinator.ChooseIssued);
    }

    // ---------- 本来就不需要收尾 ----------

    [Fact]
    public void Request_without_a_dungeon_controller_is_done_not_needed_and_does_not_start_a_wind_down()
    {
        // 城镇、选角、外壳:联网副本控制器不存在
        var coordinator = new OnlineQuitCoordinator();

        OnlineQuitStep step = coordinator.Request(Snap(null), 500);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.NotNeeded, coordinator.Reason);
        Assert.False(coordinator.Active);
        Assert.False(coordinator.GiveUpIssued);
        Assert.False(coordinator.ChooseIssued);
    }

    [Fact]
    public void Request_with_an_idle_dungeon_controller_is_done_not_needed()
    {
        // 联网城镇里联网副本控制器存在但空闲
        var coordinator = new OnlineQuitCoordinator();

        OnlineQuitStep step = coordinator.Request(Snap(Idle), 500);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.NotNeeded, coordinator.Reason);
        Assert.False(coordinator.Active);
        Assert.False(coordinator.GiveUpIssued);
    }

    [Theory]
    [InlineData(Idle, false, OnlineQuitReason.NotNeeded)]
    [InlineData(InDungeon, true, OnlineQuitReason.Disconnected)]
    public void A_wind_down_started_after_an_unneeded_request_reports_no_reason_until_it_ends(
        OnlineDungeonFlowPhase firstPhase, bool firstDisconnected, OnlineQuitReason firstReason)
    {
        // 第一次触发时没什么可收尾(在城镇、或连接已断):不锁存,留下"不需要/已断线"的原因;
        // 之后进了副本再触发:这一次收尾进行中,原因应是"还没有",不能把上一次的原因当成这一次的
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(firstPhase, disconnected: firstDisconnected), 500);
        Assert.False(coordinator.Active);
        Assert.Equal(firstReason, coordinator.Reason);

        OnlineQuitStep step = coordinator.Request(Snap(InDungeon), 900);

        Assert.Equal(GiveUp, step);
        Assert.True(coordinator.Active);
        Assert.Equal(OnlineQuitReason.None, coordinator.Reason);
        Assert.Equal(900, coordinator.StartedAtMs);
    }

    [Fact]
    public void Advance_before_any_request_does_nothing()
    {
        var coordinator = new OnlineQuitCoordinator();

        Assert.Equal(None, coordinator.Advance(Snap(InDungeon), 0));
        Assert.False(coordinator.Active);
        Assert.False(coordinator.GiveUpIssued);
    }

    // ---------- 已断线:立刻完成 ----------

    [Theory]
    [InlineData(Entering)]
    [InlineData(InDungeon)]
    [InlineData(GivingUp)]
    [InlineData(StoppingCombatBeforeRelease)]
    [InlineData(ReleasingExclusive)]
    [InlineData(HoldingForSettlement)]
    [InlineData(SettlingExit)]
    public void Request_when_already_disconnected_finishes_at_once_without_sending_anything(OnlineDungeonFlowPhase phase)
    {
        var coordinator = new OnlineQuitCoordinator();

        OnlineQuitStep step = coordinator.Request(Snap(phase, disconnected: true), 0);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, coordinator.Reason);
        Assert.False(coordinator.Active);
        Assert.False(coordinator.GiveUpIssued);
        Assert.False(coordinator.ChooseIssued);
    }

    [Fact]
    public void Disconnect_during_the_wind_down_finishes_at_once()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 100));

        OnlineQuitStep step = coordinator.Advance(Snap(GivingUp, disconnected: true), 200);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, coordinator.Reason);
        Assert.True(coordinator.Finished);
        Assert.False(coordinator.Active);
        Assert.Equal(200, coordinator.ElapsedMs);
    }

    [Fact]
    public void Disconnect_that_also_idled_the_controller_is_reported_as_disconnected_not_returned()
    {
        // 断线会让控制器走 Disconnected 退出而回到空闲:这时不能算"放弃已生效"
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(Idle, disconnected: true), 50);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, coordinator.Reason);
    }

    // ---------- 收尾完成 ----------

    [Fact]
    public void Controller_back_to_idle_after_the_giveup_completes_the_wind_down()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 100));
        Assert.Equal(Wait, coordinator.Advance(Snap(StoppingCombatBeforeRelease), 200));
        Assert.Equal(Wait, coordinator.Advance(Snap(ReleasingExclusive), 300));
        Assert.True(coordinator.Active);

        OnlineQuitStep step = coordinator.Advance(Snap(Idle), 400);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
        Assert.True(coordinator.Finished);
        Assert.False(coordinator.Active);
        Assert.Equal(400, coordinator.ElapsedMs);
    }

    [Fact]
    public void Controller_gone_entirely_also_completes_the_wind_down()
    {
        // 宿主在回城途中把联网副本控制器整个释放了(快照里阶段为 null)
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(null), 100);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
    }

    [Fact]
    public void Settlement_return_to_town_completes_when_the_controller_goes_idle()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Choose, coordinator.Request(Snap(HoldingForSettlement), 0));
        // 选择在途(1/75 已发,等服务端回城):等
        Assert.Equal(Wait, coordinator.Advance(Snap(HoldingForSettlement, pending: true, enabled: false), 100));
        Assert.Equal(Wait, coordinator.Advance(Snap(SettlingExit, pending: true, enabled: false), 200));

        OnlineQuitStep step = coordinator.Advance(Snap(Idle), 300);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
    }

    [Fact]
    public void After_finishing_advance_gives_none_and_request_stays_done()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);
        Assert.Equal(Done, coordinator.Advance(Snap(Idle), 10));

        Assert.Equal(None, coordinator.Advance(Snap(InDungeon), 20));
        Assert.Equal(Done, coordinator.Request(Snap(InDungeon), 30));
        Assert.Equal(Done, coordinator.Request(Snap(null), 40));
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
        Assert.Equal(10, coordinator.ElapsedMs);
    }

    // ---------- 放弃只发一次 ----------

    [Fact]
    public void Giveup_is_issued_only_once_while_the_phase_stays_in_dungeon()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 0));

        for (int i = 1; i <= 6; i++)
        {
            Assert.Equal(Wait, coordinator.Advance(Snap(InDungeon), i * 50));
        }
    }

    [Fact]
    public void Giveup_is_not_issued_again_when_the_phase_comes_back_to_in_dungeon()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 50));

        Assert.Equal(Wait, coordinator.Advance(Snap(InDungeon), 100));
        Assert.Equal(Wait, coordinator.Advance(Snap(InDungeon), 150));
    }

    // ---------- 结算页的回城选择 ----------

    [Fact]
    public void Return_to_town_is_chosen_only_once_even_if_the_snapshot_still_offers_it()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Choose, coordinator.Request(Snap(HoldingForSettlement), 0));

        for (int i = 1; i <= 6; i++)
        {
            Assert.Equal(Wait, coordinator.Advance(Snap(HoldingForSettlement), i * 50));
            Assert.Equal(Wait, coordinator.Advance(Snap(SettlingExit), i * 50 + 25));
        }
    }

    [Fact]
    public void Return_to_town_waits_while_the_settlement_is_still_advancing_then_chooses_once_the_menu_is_ready()
    {
        // 结算页还在推进 1/72 到 1/74:菜单不可选,不抢发;菜单就绪后再选
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(HoldingForSettlement, enabled: false), 0));
        Assert.False(coordinator.ChooseIssued);
        Assert.Equal(Wait, coordinator.Advance(Snap(HoldingForSettlement, enabled: false), 100));
        Assert.False(coordinator.ChooseIssued);

        Assert.Equal(Choose, coordinator.Advance(Snap(HoldingForSettlement, enabled: true), 200));
        Assert.True(coordinator.ChooseIssued);
        Assert.Equal(Wait, coordinator.Advance(Snap(HoldingForSettlement, enabled: true), 300));
    }

    [Fact]
    public void Return_to_town_waits_while_another_choice_is_pending_and_does_not_burn_the_one_shot()
    {
        // 玩家刚点了重试,选择在途:不重复选;那个选择若被服务端拒绝、在途清掉后,仍可以选返回城镇
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(HoldingForSettlement, pending: true, enabled: true), 0));
        Assert.False(coordinator.ChooseIssued);
        Assert.Equal(Wait, coordinator.Advance(Snap(HoldingForSettlement, pending: true, enabled: true), 100));

        Assert.Equal(Choose, coordinator.Advance(Snap(HoldingForSettlement, pending: false, enabled: true), 200));
    }

    [Fact]
    public void Return_to_town_waits_when_the_menu_does_not_offer_it()
    {
        // 菜单没有开放返回城镇(被服务端拒绝过等):不选,等到超时
        var coordinator = new OnlineQuitCoordinator();

        Assert.Equal(Wait, coordinator.Request(Snap(SettlingExit, enabled: false), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(SettlingExit, enabled: false), 14999));
        Assert.Equal(TimedOut, coordinator.Advance(Snap(SettlingExit, enabled: false), 15000));
        Assert.False(coordinator.ChooseIssued);
    }

    // ---------- 进图握手 ----------

    [Fact]
    public void Entering_waits_for_the_handshake_then_gives_up_once_inside_the_dungeon()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(Entering), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(Entering), 100));
        Assert.False(coordinator.GiveUpIssued);

        Assert.Equal(GiveUp, coordinator.Advance(Snap(InDungeon), 200));
        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 300));
        Assert.Equal(Done, coordinator.Advance(Snap(Idle), 400));
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
    }

    [Fact]
    public void Entering_that_fails_or_is_cancelled_just_completes_without_any_giveup()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(Entering), 0));

        OnlineQuitStep step = coordinator.Advance(Snap(Idle), 100);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
        Assert.False(coordinator.GiveUpIssued);
        Assert.False(coordinator.ChooseIssued);
    }

    [Fact]
    public void Entering_that_never_finishes_times_out_without_giving_up()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(Entering), 0));

        Assert.Equal(Wait, coordinator.Advance(Snap(Entering), 14999));
        Assert.Equal(TimedOut, coordinator.Advance(Snap(Entering), 15000));
        Assert.False(coordinator.GiveUpIssued);
    }

    [Fact]
    public void A_retry_in_flight_from_the_settlement_menu_is_given_up_once_it_reaches_the_dungeon()
    {
        // 结算页选回城 → (玩家先前选的重试已在途)进图握手 → 进副本 → 放弃:放弃与回城选择各自只出一次
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Choose, coordinator.Request(Snap(HoldingForSettlement), 0));
        Assert.Equal(Wait, coordinator.Advance(Snap(Entering), 100));

        Assert.Equal(GiveUp, coordinator.Advance(Snap(InDungeon), 200));
        Assert.Equal(Wait, coordinator.Advance(Snap(InDungeon), 250));
        Assert.True(coordinator.ChooseIssued);
        Assert.True(coordinator.GiveUpIssued);
        Assert.Equal(Done, coordinator.Advance(Snap(Idle), 300));
    }

    // ---------- 总上限 ----------

    [Fact]
    public void Default_cap_is_fifteen_seconds()
    {
        Assert.Equal(15000, OnlineQuitCoordinator.DefaultTimeoutMs);
        Assert.Equal(15000, new OnlineQuitCoordinator().TimeoutMs);
    }

    [Fact]
    public void Times_out_exactly_at_the_cap_counted_from_the_request()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 1000));

        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 15999));
        Assert.True(coordinator.Active);
        Assert.Equal(14999, coordinator.ElapsedMs);

        OnlineQuitStep step = coordinator.Advance(Snap(GivingUp), 16000);

        Assert.Equal(TimedOut, step);
        Assert.Equal(OnlineQuitReason.Timeout, coordinator.Reason);
        Assert.True(coordinator.Finished);
        Assert.False(coordinator.Active);
        Assert.Equal(15000, coordinator.ElapsedMs);
    }

    [Fact]
    public void Idle_exactly_at_the_cap_counts_as_done_not_timeout()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(Idle), 15000);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Returned, coordinator.Reason);
    }

    [Fact]
    public void Disconnected_exactly_at_the_cap_counts_as_disconnected_not_timeout()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(GivingUp, disconnected: true), 15000);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, coordinator.Reason);
    }

    [Fact]
    public void No_new_action_is_issued_at_or_after_the_cap()
    {
        // 握手拖到上限那一刻才进副本:不再发放弃,直接超时
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(Entering), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(InDungeon), 15000);

        Assert.Equal(TimedOut, step);
        Assert.False(coordinator.GiveUpIssued);
    }

    [Fact]
    public void A_slow_frame_far_past_the_cap_still_times_out()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);

        OnlineQuitStep step = coordinator.Advance(Snap(GivingUp), 60000);

        Assert.Equal(TimedOut, step);
        Assert.Equal(60000, coordinator.ElapsedMs);
    }

    [Fact]
    public void A_custom_cap_is_honoured()
    {
        var coordinator = new OnlineQuitCoordinator(500);
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 10));

        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 509));
        Assert.Equal(TimedOut, coordinator.Advance(Snap(GivingUp), 510));
        Assert.Equal(500, coordinator.TimeoutMs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_non_positive_cap_is_rejected(long timeoutMs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineQuitCoordinator(timeoutMs));
    }

    [Fact]
    public void A_clock_that_runs_backwards_never_times_out_and_reports_zero_elapsed()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 5000);

        Assert.Equal(Wait, coordinator.Advance(Snap(GivingUp), 4000));
        Assert.Equal(0, coordinator.ElapsedMs);
        Assert.True(coordinator.Active);
    }

    [Fact]
    public void After_a_timeout_advance_gives_none_and_request_stays_done()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);
        Assert.Equal(TimedOut, coordinator.Advance(Snap(GivingUp), 15000));

        Assert.Equal(None, coordinator.Advance(Snap(GivingUp), 15100));
        // 超时之后宿主自己去退出,Unity 又会因 Application.Quit 再问一次 wantsToQuit:放行
        Assert.Equal(Done, coordinator.Request(Snap(GivingUp), 15200));
        Assert.Equal(OnlineQuitReason.Timeout, coordinator.Reason);
    }

    // ---------- 强制:收尾期间再触发一次 ----------

    [Theory]
    [InlineData(Entering)]
    [InlineData(InDungeon)]
    [InlineData(GivingUp)]
    [InlineData(HoldingForSettlement)]
    public void A_second_request_during_the_wind_down_forces_an_immediate_done(OnlineDungeonFlowPhase phase)
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(phase), 1000);

        OnlineQuitStep step = coordinator.Request(Snap(phase), 1300);

        Assert.Equal(Done, step);
        Assert.Equal(OnlineQuitReason.Forced, coordinator.Reason);
        Assert.True(coordinator.Finished);
        Assert.False(coordinator.Active);
        Assert.Equal(300, coordinator.ElapsedMs);
    }

    [Fact]
    public void A_forced_finish_issues_no_second_giveup_and_afterwards_advance_gives_none()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(GiveUp, coordinator.Request(Snap(InDungeon), 0));

        // 第二次触发时快照仍是 InDungeon(放弃命令还没让控制器离开该阶段):也不再发放弃
        Assert.Equal(Done, coordinator.Request(Snap(InDungeon), 10));

        Assert.Equal(None, coordinator.Advance(Snap(InDungeon), 20));
    }

    [Fact]
    public void A_second_request_forces_even_when_the_first_one_only_waited()
    {
        var coordinator = new OnlineQuitCoordinator();
        Assert.Equal(Wait, coordinator.Request(Snap(Entering), 0));

        Assert.Equal(Done, coordinator.Request(Snap(Entering), 10));
        Assert.Equal(OnlineQuitReason.Forced, coordinator.Reason);
    }

    [Fact]
    public void A_third_request_after_a_forced_finish_stays_done()
    {
        var coordinator = new OnlineQuitCoordinator();
        coordinator.Request(Snap(InDungeon), 0);
        coordinator.Request(Snap(InDungeon), 10);

        Assert.Equal(Done, coordinator.Request(Snap(InDungeon), 20));
        Assert.Equal(OnlineQuitReason.Forced, coordinator.Reason);
        Assert.Equal(10, coordinator.ElapsedMs);
    }

    // ---------- 终止判定 ----------

    [Theory]
    [InlineData(OnlineQuitStep.None, false)]
    [InlineData(OnlineQuitStep.Wait, false)]
    [InlineData(OnlineQuitStep.GiveUp, false)]
    [InlineData(OnlineQuitStep.ChooseReturnToTown, false)]
    [InlineData(OnlineQuitStep.Done, true)]
    [InlineData(OnlineQuitStep.TimedOut, true)]
    public void IsTerminal_is_true_only_for_done_and_timed_out(OnlineQuitStep step, bool expected)
    {
        Assert.Equal(expected, OnlineQuitCoordinator.IsTerminal(step));
    }

    // ---------- 快照 ----------

    [Fact]
    public void Snapshot_from_no_controllers_is_empty()
    {
        OnlineQuitSnapshot snapshot = OnlineQuitSnapshot.From(null, null);

        Assert.False(snapshot.Disconnected);
        Assert.Null(snapshot.DungeonPhase);
        Assert.False(snapshot.SettlementChoicePending);
        Assert.False(snapshot.ReturnToTownEnabled);
    }

    // ---------- 日志行 ----------

    [Fact]
    public void Begin_line_names_the_source_and_the_phase()
    {
        Assert.Equal(
            "DNF_ONLINE stage=quit event=begin source=menu phase=InDungeon",
            OnlineQuitLog.Begin("menu", InDungeon));
        Assert.Equal(
            "DNF_ONLINE stage=quit event=begin source=signal phase=HoldingForSettlement",
            OnlineQuitLog.Begin("signal", HoldingForSettlement));
        Assert.Equal(
            "DNF_ONLINE stage=quit event=begin source=unknown phase=None",
            OnlineQuitLog.Begin("", null));
    }

    [Fact]
    public void Step_lines_exist_only_for_giveup_and_return_to_town()
    {
        Assert.Equal("DNF_ONLINE stage=quit event=giveup", OnlineQuitLog.ForStep(GiveUp));
        Assert.Equal("DNF_ONLINE stage=quit event=choose choice=ReturnToTown", OnlineQuitLog.ForStep(Choose));
        Assert.Null(OnlineQuitLog.ForStep(None));
        Assert.Null(OnlineQuitLog.ForStep(Wait));
        Assert.Null(OnlineQuitLog.ForStep(Done));
        Assert.Null(OnlineQuitLog.ForStep(TimedOut));
    }

    [Theory]
    [InlineData(OnlineQuitReason.NotNeeded, "not_needed")]
    [InlineData(OnlineQuitReason.Returned, "returned")]
    [InlineData(OnlineQuitReason.Disconnected, "disconnected")]
    [InlineData(OnlineQuitReason.Forced, "forced")]
    [InlineData(OnlineQuitReason.Timeout, "timeout")]
    [InlineData(OnlineQuitReason.None, "none")]
    public void Done_line_carries_the_reason_token_and_elapsed_milliseconds(OnlineQuitReason reason, string token)
    {
        Assert.Equal(
            "DNF_ONLINE stage=quit event=done reason=" + token + " elapsedMs=1234",
            OnlineQuitLog.Done(reason, 1234));
    }

    [Fact]
    public void No_quit_line_can_trip_the_end_to_end_log_validation()
    {
        // 端到端脚本把 " event=fail" 与 "result=" 当失败/结论行:退出收尾的行一条也不能带
        var lines = new List<string>
        {
            OnlineQuitLog.Begin("menu", InDungeon),
            OnlineQuitLog.GiveUp(),
            OnlineQuitLog.ChooseReturnToTown(),
        };
        foreach (OnlineQuitReason reason in Enum.GetValues<OnlineQuitReason>())
        {
            lines.Add(OnlineQuitLog.Done(reason, 15000));
        }

        foreach (string line in lines)
        {
            Assert.StartsWith("DNF_ONLINE stage=quit event=", line);
            Assert.DoesNotContain(" event=fail", line);
            Assert.DoesNotContain("result=", line);
        }
    }

    // ---------- 输入冻结、解除暂停、吃掉输入事件 ----------

    [Fact]
    public void Gate_freezes_input_only_while_quitting()
    {
        Assert.True(OnlineQuitGate.FreezesInput(true));
        Assert.False(OnlineQuitGate.FreezesInput(false));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Gate_releases_the_pause_only_when_quitting_and_paused(bool quitActive, bool paused, bool expected)
    {
        Assert.Equal(expected, OnlineQuitGate.ShouldReleasePause(quitActive, paused));
    }

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, false)]
    public void Gate_consumes_key_mouse_and_scroll_events_only_while_quitting(bool quitActive, bool isKey, bool isMouse, bool isScroll, bool expected)
    {
        Assert.Equal(expected, OnlineQuitGate.ShouldConsumeEvent(quitActive, isKey, isMouse, isScroll));
    }
}
