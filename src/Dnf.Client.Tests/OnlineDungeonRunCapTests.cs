using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2 每局上限在联网进副本控制器上的行为(探针场景台 <c>Rig4</c>,逻辑时钟;只有等回城串的窗口用真实时间,场景台把短窗口调成 150 毫秒):
/// 时限从"请求进图"起算、到点走统一离开入口(只发一次 1/45)、确认回城是预期内的结束(回城镇、记一次放弃、不记失败、没有 fail 行)、
/// 等不到回城判据按"未确认收场"关连接、时限前 60 秒的提示恰好出一次、手动游玩缺省不限时。
/// 驱动器那一侧(击杀数 / 起始房 / 成功与失败的判定)在 <c>OnlineAutoDriverBoundTests</c>,走真 TCP 的端到端在 <c>OnlineAutoBoundsE2eTests</c>。
/// </summary>
public sealed class OnlineDungeonRunCapTests
{
    /// <summary>起算点:先在城镇里轮询一次,把控制器"最近轮询时刻"定在这里(请求进图时每局时限从它起算),再进图直到战斗阶段。</summary>
    private const long Anchor = 1_000_000;

    private static int GiveUpCommands(Rig4 rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    private static Rig4 CapRig(TimeSpan? cap, TimeSpan? lead = null)
    {
        return new Rig4(o =>
        {
            o.MaxDungeonDuration = cap;
            if (lead.HasValue)
            {
                o.RunCapHintLead = lead.Value;
            }
        });
    }

    /// <summary>进图直到战斗阶段,返回起算点。</summary>
    private static long EnterFightAt(Rig4 rig, long anchor = Anchor)
    {
        rig.Start();
        rig.NowMs = anchor;
        rig.Ctrl.Poll(rig.NowMs);
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);
        return anchor;
    }

    private static void PollAt(Rig4 rig, long nowMs)
    {
        rig.NowMs = nowMs;
        rig.Ctrl.Poll(nowMs);
    }

    private static void AssertLandedInTown(Rig4 rig, string token)
    {
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        Assert.Equal(0, rig.Disconnects);
        Assert.Contains(P + "event=leave reason=" + token + " reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=fail", StringComparison.Ordinal));
        Assert.Equal(ServerDungeonBelief.None, rig.Ctrl.Belief);
    }

    // ---------- 默认值:手动游玩不限时 ----------

    [Fact]
    public void Options_default_to_no_cap_and_a_sixty_second_hint_lead()
    {
        var options = new OnlineDungeonFlowOptions();

        Assert.Null(options.MaxDungeonDuration);
        Assert.Equal(TimeSpan.FromSeconds(60), options.RunCapHintLead);
    }

    [Fact]
    public void Without_a_cap_a_manual_run_is_never_ended_by_time()
    {
        // 保护:缺省(手动游玩)没有时限——请求进图之后过多久都不会自己离开,也不出"时限将到"的提示。
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 3_600_000);
        PollAt(rig, start + 36_000_000);

        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("event=leave", StringComparison.Ordinal));
    }

    [Fact]
    public void A_zero_cap_means_no_cap_just_like_unset()
    {
        // 保护:时限 0 不是"进图即离开",而是不限时(和没设一样);只有大于 0 才有时限。
        using var rig = CapRig(TimeSpan.Zero);
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 1);
        PollAt(rig, start + 3_600_000);

        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
    }

    // ---------- 到点离开 ----------

    [Fact]
    public void At_the_cap_the_run_leaves_through_the_unified_entry_and_ends_in_town_without_a_failure()
    {
        // 保护:时限到 → 统一离开入口(来源自动中止):发一次 1/45,等回城串,确认回城 → 回城镇;
        // 记一次"放弃"(不是失败),"离开"行的原因是 run-cap、confirmed=true belief=in,没有 fail 行,没有掉线。
        using var rig = CapRig(TimeSpan.FromSeconds(2));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);

        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        AssertLandedInTown(rig, "run-cap");
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.LandedBound);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.RequestedBound);
    }

    [Fact]
    public void The_cap_is_inclusive_at_the_limit_and_idle_just_before_it()
    {
        // 保护:差 1 毫秒不动,恰好到限就走离开(比较是"已用 ≥ 时限")。
        using var rig = CapRig(TimeSpan.FromSeconds(100));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 99_999);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));

        PollAt(rig, start + 100_000);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.RequestedBound);
        Assert.Equal(DungeonSelectNoticeKind.BoundedLeaving, rig.Ctrl.ActiveNotice.Kind);

        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        AssertLandedInTown(rig, "run-cap");
    }

    [Fact]
    public void The_timer_starts_at_the_request_to_enter_not_when_the_fight_begins()
    {
        // 保护:每局时限从"请求进图"起算——握手拖了很久才进战斗,到了战斗阶段的第一次轮询就该离开,而不是再等一个整时限。
        var gate = new TaskCompletionSource();
        using var rig = CapRig(TimeSpan.FromSeconds(3));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        rig.Port.EnterExclusiveBehavior = ct =>
        {
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        };
        rig.Start();
        rig.NowMs = Anchor;
        rig.Ctrl.Poll(rig.NowMs);
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);

        PollAt(rig, Anchor + 5_000);   // 握手还挂着:不在战斗阶段,时限不动手
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));

        gate.SetResult();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);
        rig.NowMs += 20;
        rig.Ctrl.Poll(rig.NowMs);   // 进战斗之后的第一次轮询

        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.RequestedBound);
    }

    [Fact]
    public void A_second_poll_after_the_cap_does_not_send_a_second_1_45()
    {
        // 保护:离开已经在途,时限检查再被轮询到也不重复发起(1/45 只发一次)。
        using var rig = CapRig(TimeSpan.FromSeconds(2));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 2_000);
        PollAt(rig, start + 2_020);
        PollAt(rig, start + 9_000);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        AssertLandedInTown(rig, "run-cap");
        Assert.Single(rig.Logs(), l => l.Contains("event=leave", StringComparison.Ordinal));
    }

    // ---------- 回城确认 / 未确认 ----------

    [Fact]
    public void A_cap_leave_whose_return_never_arrives_is_an_unconfirmed_ending_and_closes_the_connection()
    {
        // 保护:1/45 发出去、窗口内等不到回城判据 = 未确认收场:不假装已回城(不记放弃、没有 LandedBound),
        // "离开"行 confirmed=false,关连接(掉线清理一次)。
        using var rig = CapRig(TimeSpan.FromSeconds(2));
        ServeRoomDungeon(rig, 2, SilentGiveUp);
        EnterFightAt(rig);

        rig.PumpUntil(() => rig.Disconnects == 1);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Equal(1, rig.Disconnects);
        Assert.Equal(0, rig.Flow.GiveUps);
        Assert.Equal(DungeonBound.None, rig.Ctrl.LandedBound);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.RequestedBound);
        Assert.Contains(P + "event=leave reason=run-cap reported=0 dropped=0 rooms=1 confirmed=false belief=in", rig.Logs());
        Assert.NotEqual(DungeonSelectNoticeKind.BoundedReturned, rig.Ctrl.ActiveNotice?.Kind ?? DungeonSelectNoticeKind.None);
    }

    // ---------- 回城后的提示 ----------

    [Fact]
    public void After_landing_a_short_info_notice_says_the_limit_was_reached_and_then_expires()
    {
        using var rig = CapRig(TimeSpan.FromSeconds(2));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        DungeonSelectNotice notice = rig.Ctrl.ActiveNotice;
        Assert.NotNull(notice);
        Assert.Equal(DungeonSelectNoticeKind.BoundedReturned, notice.Kind);
        Assert.Equal(ShellTone.Info, notice.Tone);

        PollAt(rig, notice.ExpiresAtMs - 1);
        Assert.NotNull(rig.Ctrl.ActiveNotice);
        PollAt(rig, notice.ExpiresAtMs);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    // ---------- 驱动器可直接请求的三种有界收场 ----------

    [Theory]
    [InlineData(DungeonBound.RunCap, "run-cap")]
    [InlineData(DungeonBound.KillLimit, "kill-limit")]
    [InlineData(DungeonBound.StartRoomDone, "start-room-done")]
    public void Each_bound_leaves_with_its_own_reason_token_and_lands_in_town(DungeonBound bound, string token)
    {
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);

        Assert.True(rig.Ctrl.RequestBoundedLeave(bound));
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(bound, rig.Ctrl.RequestedBound);
        Assert.Equal(DungeonSelectNoticeKind.BoundedLeaving, rig.Ctrl.ActiveNotice.Kind);
        Assert.Equal(ShellTone.Wait, rig.Ctrl.ActiveNotice.Tone);

        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        AssertLandedInTown(rig, token);
        Assert.Equal(bound, rig.Ctrl.LandedBound);
        Assert.Equal(DungeonSelectNoticeKind.BoundedReturned, rig.Ctrl.ActiveNotice.Kind);
    }

    [Fact]
    public void A_second_bounded_request_while_a_leave_is_in_flight_is_refused()
    {
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);

        Assert.True(rig.Ctrl.RequestBoundedLeave(DungeonBound.KillLimit));
        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.RunCap));
        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.StartRoomDone));
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        AssertLandedInTown(rig, "kill-limit");
        Assert.Equal(DungeonBound.KillLimit, rig.Ctrl.LandedBound);
    }

    [Fact]
    public void A_bounded_request_is_refused_outside_the_fight_and_for_the_none_bound()
    {
        var gate = new TaskCompletionSource();
        using var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());

        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.RunCap));   // 空闲

        rig.Port.EnterExclusiveBehavior = ct =>
        {
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        };
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.KillLimit));   // 进图握手中
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);

        gate.SetResult();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);
        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.None));        // None 不是上限
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
    }

    [Fact]
    public void A_bounded_request_after_the_run_ended_by_itself_is_refused()
    {
        // 保护:这一局自己打完、已经离开战斗阶段走向结算(战斗跑器还没清)之后,晚到的有界请求(击杀数 / 起始房)一律拒绝:
        // 不换阶段、不记下请求的上限、不发 1/45,免得把正在走的结算收场拖成一次"有界离开"。
        using var rig = new Rig4();
        ServeSettlementDungeon(rig, 2);
        rig.Ctrl.SettlementStarted += ready => ready.HoldForMenu = true;
        EnterFightAt(rig);

        KillAll(rig);
        rig.PumpUntil(() => rig.Ctrl.Phase != OnlineDungeonFlowPhase.InDungeon);
        OnlineDungeonFlowPhase phase = rig.Ctrl.Phase;

        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.KillLimit));
        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.StartRoomDone));
        Assert.Equal(phase, rig.Ctrl.Phase);
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
        Assert.Equal(0, GiveUpCommands(rig));
    }

    [Fact]
    public void A_disposed_controller_refuses_a_bounded_request()
    {
        var rig = new Rig4();
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);
        rig.Dispose();

        Assert.False(rig.Ctrl.RequestBoundedLeave(DungeonBound.RunCap));
        Assert.Equal(0, GiveUpCommands(rig));
    }

    [Fact]
    public void The_next_run_clears_the_bound_state_and_restarts_the_timer()
    {
        // 保护:再进一局时 LandedBound / RequestedBound 清零、时限从新的请求进图重新起算,第二局同样能被时限收场(1/45 共两次)。
        using var rig = CapRig(TimeSpan.FromSeconds(2));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        EnterFightAt(rig);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.LandedBound);

        rig.Flow.EnterSelect("again");
        rig.ConfirmSelected();
        Assert.Equal(DungeonBound.None, rig.Ctrl.LandedBound);
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);

        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);
        Assert.Equal(1, GiveUpCommands(rig));   // 新局还没到时限:没有第二次 1/45
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle && rig.Ctrl.LandedBound == DungeonBound.RunCap);

        Assert.Equal(2, GiveUpCommands(rig));
        Assert.Equal(2, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
    }

    [Fact]
    public void The_second_run_is_timed_and_hinted_from_its_own_request_to_enter()
    {
        // 保护:起算点与"提示已出过"都按局重置——第二局不沿用第一局的起算点(否则一进图就超时),
        // 也不沿用第一局的"提示已出过"(否则第二局不再提示)。第二局的进图请求远远晚于第一局。
        using var rig = CapRig(TimeSpan.FromSeconds(100));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long first = EnterFightAt(rig);
        PollAt(rig, first + 40_000);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);   // 第一局的提示
        PollAt(rig, first + 100_000);                                                  // 第一局到时限
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.LandedBound);

        long second = first + 1_000_000;
        PollAt(rig, second);                                                           // 城镇里轮询一次:第二局从这一刻起算
        rig.Flow.EnterSelect("again");
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);                // 刚进图,离第二局自己的起算点才几十毫秒
        Assert.Equal(1, GiveUpCommands(rig));                                          // 只有第一局那一次 1/45
        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);

        PollAt(rig, second + 39_999);
        Assert.Null(rig.Ctrl.ActiveNotice);
        PollAt(rig, second + 40_000);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);   // 第二局也出一次提示
        PollAt(rig, second + 99_999);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);                // 到时限按第二局自己的起算点算
        PollAt(rig, second + 100_000);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        Assert.Equal(DungeonBound.RunCap, rig.Ctrl.RequestedBound);
    }

    // ---------- 时限前 60 秒的提示 ----------

    [Fact]
    public void The_hint_comes_exactly_once_sixty_seconds_before_the_cap_and_expires_by_itself()
    {
        using var rig = CapRig(TimeSpan.FromSeconds(100));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 39_999);
        Assert.Null(rig.Ctrl.ActiveNotice);

        PollAt(rig, start + 40_000);
        DungeonSelectNotice hint = rig.Ctrl.ActiveNotice;
        Assert.NotNull(hint);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, hint.Kind);
        Assert.Equal(ShellTone.Info, hint.Tone);
        Assert.Equal(start + 40_000 + 4_000, hint.ExpiresAtMs);
        Assert.Equal("本局即将到达时限，将自动返回城镇", hint.Message(hasFonts: true));
        Assert.Equal("RUN TIME LIMIT SOON", hint.Message(hasFonts: false));

        PollAt(rig, start + 43_999);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);
        PollAt(rig, start + 44_000);
        Assert.Null(rig.Ctrl.ActiveNotice);

        // 过期之后不再出现(整局只一次),一直到时限前一刻
        PollAt(rig, start + 44_020);
        PollAt(rig, start + 70_000);
        PollAt(rig, start + 99_999);
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.Equal(0, GiveUpCommands(rig));
    }

    [Fact]
    public void A_cap_not_longer_than_the_lead_shows_no_hint_at_all()
    {
        // 保护:时限 ≤ 60 秒(提前量)时整局都不出提示:开局就在"时限前 60 秒"里,提示没有意义。
        using var rig = CapRig(TimeSpan.FromSeconds(60));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 1);
        Assert.Null(rig.Ctrl.ActiveNotice);
        PollAt(rig, start + 30_000);
        Assert.Null(rig.Ctrl.ActiveNotice);
        PollAt(rig, start + 59_999);
        Assert.Null(rig.Ctrl.ActiveNotice);
        Assert.Equal(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);

        PollAt(rig, start + 60_000);
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
    }

    [Fact]
    public void A_cap_one_second_longer_than_the_lead_hints_one_second_in()
    {
        using var rig = CapRig(TimeSpan.FromSeconds(61));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 999);
        Assert.Null(rig.Ctrl.ActiveNotice);
        PollAt(rig, start + 1_000);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);
    }

    [Fact]
    public void The_lead_is_configurable()
    {
        using var rig = CapRig(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10));
        ServeRoomDungeon(rig, 2, _ => TownFrames());
        long start = EnterFightAt(rig);

        PollAt(rig, start + 19_999);
        Assert.Null(rig.Ctrl.ActiveNotice);
        PollAt(rig, start + 20_000);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);
    }

    [Fact]
    public void The_hint_does_not_follow_the_run_into_the_settlement_phase()
    {
        // 保护:"时限将到"只在战斗阶段有意义:打完进了结算、提示还没过期,状态行上不再挂着它。
        using var rig = CapRig(TimeSpan.FromSeconds(100));
        ServeSettlementDungeon(rig, 2);
        OnlineDungeonSettlementReady held = null;
        rig.Ctrl.SettlementStarted += ready =>
        {
            ready.HoldForMenu = true;
            held = ready;
        };
        long start = EnterFightAt(rig);
        PollAt(rig, start + 40_000);
        Assert.Equal(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice.Kind);

        KillAll(rig);
        rig.PumpUntil(() => held != null && rig.Ctrl.Phase != OnlineDungeonFlowPhase.InDungeon);

        Assert.NotEqual(OnlineDungeonFlowPhase.InDungeon, rig.Ctrl.Phase);
        Assert.NotEqual(DungeonSelectNoticeKind.RunCapSoon, rig.Ctrl.ActiveNotice?.Kind ?? DungeonSelectNoticeKind.None);
    }

    [Fact]
    public void A_natural_end_before_the_cap_never_triggers_a_bounded_leave()
    {
        // 保护:时限没到、本局自己打完走结算:不被当作有界收场(没有 run-cap 的离开行)。
        using var rig = CapRig(TimeSpan.FromSeconds(100));
        ServeSettlementDungeon(rig, 2);
        rig.Ctrl.SettlementStarted += ready => ready.HoldForMenu = true;
        EnterFightAt(rig);

        KillAll(rig);
        rig.PumpUntil(() => rig.Ctrl.Phase != OnlineDungeonFlowPhase.InDungeon);

        Assert.Equal(DungeonBound.None, rig.Ctrl.RequestedBound);
        Assert.Equal(DungeonBound.None, rig.Ctrl.LandedBound);
        Assert.DoesNotContain(rig.Logs(), l => l.Contains("reason=run-cap", StringComparison.Ordinal));
    }
}
