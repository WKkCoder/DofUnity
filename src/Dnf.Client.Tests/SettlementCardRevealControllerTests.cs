using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapA5Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-6:结算控制器在选牌 1/74"发送完成"之后的翻牌等待(<see cref="OnlineSettlementPhase.RevealingCard"/>,选项 <see cref="OnlineSettlementOptions.CardRevealWaitMs"/>)。
/// 真服读数(R-12,2026-12-02):1/74 之后服务端还要走约 4 秒的翻牌计时才受理 1/75,更早到的 1/75 被静默忽略;控制器因此等满翻牌时间才放开菜单、起菜单倒计时。
/// <para>
/// 全部用 <see cref="DirectRig"/>(手动逻辑时钟,无线程、无墙钟),控制器取<b>缺省的 5000 毫秒等待</b>:场景台为保住既有测试默认取 0,这里在配置回调里改回常量
/// <see cref="OnlineSettlementOptions.DefaultCardRevealWaitMs"/>。期望值是手算的字面量。
/// 时间线(与 <see cref="OnlineSettlementGapA2Kit.ReachMenu"/> 一致):1000 空闲轮询并开始结算(发 1/72,场景台立刻回复);1016 排空 72 回复、发 1/73(立刻回复)、排空 73 回复、发 1/74;
/// 1032 读到 1/74 发送完成 → 进入翻牌等待(起点 1032);等满 5000 毫秒 → 6032 菜单就绪,菜单倒计时(场景台 5000 毫秒)此刻起算,到点 11032。
/// </para>
/// </summary>
public sealed class SettlementCardRevealControllerTests
{
    private const long RevealStartMs = 1032;
    private const long ReadyMs = RevealStartMs + OnlineSettlementOptions.DefaultCardRevealWaitMs;   // 6032

    private const string ChooseReturnQueued = P + " event=choose choice=ReturnToTown source=queued";
    private const string ChooseSelectQueued = P + " event=choose choice=SelectDungeon source=queued";

    private const int HoverX = SettlementArt.PanelX + 10;

    private static int RowY(int row) => SettlementArt.RowTop + SettlementArt.RowHeight * row + 5;

    private static DirectRig RevealRig(long waitMs = OnlineSettlementOptions.DefaultCardRevealWaitMs)
    {
        return new DirectRig(o => o.CardRevealWaitMs = waitMs);
    }

    /// <summary>推进到翻牌等待刚开始(1032):1/72、1/73 有回复,1/74 已发且发送完成;对 1/75 的应答交给 <paramref name="onEplp"/>(null 表示静默)。</summary>
    private static void ReachReveal(DirectRig rig, Action<byte[]> onEplp = null)
    {
        AutoAdvance(rig.Transport, CardRightBytes(1), onEplp);
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);
        rig.PollAt(RevealStartMs);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
    }

    // ----------------------------------------------------------------------------------------------
    // 选项缺省与新编号
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void Option_defaults_are_a_5000_ms_card_reveal_wait_and_no_calibration_log()
    {
        // 保护:翻牌等待缺省 5000 毫秒(真服翻牌定时器约 4 秒,留约 1 秒余量);校准日志缺省关(日志与以前逐字节一样)。
        var options = new OnlineSettlementOptions();

        Assert.Equal(5000L, OnlineSettlementOptions.DefaultCardRevealWaitMs);
        Assert.Equal(5000L, options.CardRevealWaitMs);
        Assert.False(options.CalibrationLog);
    }

    [Fact]
    public void The_new_phase_and_notice_numbers_are_appended_after_the_existing_ones()
    {
        // 保护:新阶段与新提示种类是在枚举末尾追加的,既有数值不动。
        Assert.Equal(7, (int)OnlineSettlementPhase.WaitingServerReturn);
        Assert.Equal(8, (int)OnlineSettlementPhase.RevealingCard);
        Assert.Equal(13, (int)OnlineSettlementNoticeKind.Disconnected);
        Assert.Equal(14, (int)OnlineSettlementNoticeKind.RevealingCard);
    }

    // ----------------------------------------------------------------------------------------------
    // 1/74 发送完成之后:阶段、提示、菜单禁用、倒计时没起
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void After_the_1_74_send_completes_the_phase_is_RevealingCard_with_the_wait_notice_every_row_disabled_and_no_countdown_yet()
    {
        // 保护:1/74 发送完成的那一拍不再直接 MenuReady,而是进翻牌等待:提示种类 RevealingCard、所有选项(含"没选")全部不可选、
        // 倒计时还没起(剩余 0)、没有选择在途、没有 1/75;日志只有标准的七行(最后一行是 select_card ok),没有别的。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        Assert.True(rig.Ctrl.IsActive);
        Assert.Equal(OnlineSettlementNoticeKind.RevealingCard, rig.Ctrl.CurrentNotice?.Kind);
        foreach (SettlementChoice choice in new[] { SettlementChoice.None, SettlementChoice.Retry, SettlementChoice.QuickParty, SettlementChoice.SelectDungeon, SettlementChoice.ReturnToTown })
        {
            Assert.False(rig.Ctrl.IsChoiceEnabled(choice), choice.ToString());
        }
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.Equal(StandardPreamble, AllLogs(rig));
        Assert.Empty(rig.Completed);
    }

    [Fact]
    public void The_notice_is_a_wait_tone_notice_not_an_error_with_the_agreed_texts()
    {
        // 保护:提示条是"等待"语气(不是错误),有字体 "正在翻牌结算,请稍候…"、无字体 "REVEALING CARD..."。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        OnlineSettlementNotice notice = rig.Ctrl.CurrentNotice;

        Assert.NotNull(notice);
        Assert.Equal(ShellTone.Wait, notice.Tone);
        Assert.Equal("正在翻牌结算,请稍候…", notice.Message(true));
        Assert.Equal("REVEALING CARD...", notice.Message(false));
    }

    [Fact]
    public void The_view_during_the_reveal_has_the_notice_bar_no_countdown_bar_and_every_row_gray_then_the_menu_view_appears_when_it_ends()
    {
        // 保护:翻牌等待里菜单照常画——四行全灰(悬停也不变色)、顶部有提示条、倒计时条不画(倒计时还没起);
        // 就绪那一拍:倒计时条画出(5 秒)、提示条消失、行 0/2/3 白、行 1(快速组队)永远灰。
        using DirectRig rig = NewRig(out OverlayArt art, o => o.CardRevealWaitMs = OnlineSettlementOptions.DefaultCardRevealWaitMs);
        ReachReveal(rig);

        List<SceneSprite> hud = Hud(rig);
        AssertCountdownHidden(hud, "reveal");
        AssertRows(art, hud, Gray, Gray, Gray, Gray, "reveal");
        Assert.True(HasNoticeBar(hud));

        rig.Ctrl.SetPointer(HoverX, RowY(2));
        Assert.Equal(2, rig.Ctrl.HoverRow);
        AssertRows(art, Hud(rig), Gray, Gray, Gray, Gray, "reveal hover");
        rig.Ctrl.ClearPointer();

        rig.PollAt(ReadyMs - 1);
        hud = Hud(rig);
        AssertCountdownHidden(hud, "reveal last tick");
        AssertRows(art, hud, Gray, Gray, Gray, Gray, "reveal last tick");
        Assert.True(HasNoticeBar(hud));

        rig.PollAt(ReadyMs);
        hud = Hud(rig);
        AssertCountdownShown(art, hud, 5, "ready");
        AssertRows(art, hud, OverlayArt.White, Gray, OverlayArt.White, OverlayArt.White, "ready");
        Assert.False(HasNoticeBar(hud));
    }

    // ----------------------------------------------------------------------------------------------
    // 等待的边界与起点
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_reveal_ends_exactly_5000_ms_after_the_send_completed_and_only_then_the_menu_countdown_starts()
    {
        // 保护:起点是 1/74 发送完成的那一拍(1032);4999 毫秒后(6031)仍未就绪,恰满 5000(6032)就绪——比较含边界;
        // 就绪那一拍才起菜单倒计时(5000 毫秒:剩 5000,到点 11032),提示清空,三个可选项变可选、快速组队仍禁用;日志没有新增行。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        rig.PollAt(ReadyMs - 1);   // 6031
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(OnlineSettlementNoticeKind.RevealingCard, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);
        Assert.False(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));

        rig.PollAt(ReadyMs);   // 6032
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Null(rig.Ctrl.CurrentNotice);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.Retry));
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.SelectDungeon));
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));
        Assert.False(rig.Ctrl.IsChoiceEnabled(SettlementChoice.QuickParty));
        Assert.Equal(StandardPreamble, AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));

        // 倒计时从 6032 起算:到点前一毫秒(11031)剩 1 毫秒,到点(11032)倒计时自动选返回城镇
        rig.PollAt(11031);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(1, rig.Ctrl.RemainingCountdownMs);
        rig.PollAt(11032);
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByCountdown), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(1234L)]
    [InlineData(4000L)]
    [InlineData(9000L)]
    public void The_boundary_follows_the_configured_wait(long waitMs)
    {
        // 保护:等待时长取自选项:起点 1032 + 配置值 - 1 仍在翻牌,恰满配置值就绪;倒计时从就绪那一拍起算(剩 5000)。
        using DirectRig rig = RevealRig(waitMs);
        ReachReveal(rig);

        rig.PollAt(RevealStartMs + waitMs - 1);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);

        rig.PollAt(RevealStartMs + waitMs);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
    }

    [Fact]
    public void The_wait_runs_from_the_send_completion_not_from_the_send_start()
    {
        // 保护:起点是 1/74 发送"完成"(1032)而不是发送开始(1016)。若从发送开始起算,5000 毫秒在 6016 就满了;而真正的起点要到 6032 才满。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        rig.PollAt(6016);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(6031);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(6032);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
    }

    [Fact]
    public void A_slower_1_74_send_completion_moves_the_whole_wait_later()
    {
        // 保护:翻牌等待从轮询读到"发送完成"的那一拍起:1/74 的发送任务在 1016 发出、直到 1250 的轮询才读到完成 → 起点 1250,
        // 6249 仍在翻牌、6250 就绪(倒计时此刻起 5000)。发送在途时(1200,没到 300 毫秒的回复超时)阶段还是"发送选牌"。
        using DirectRig rig = RevealRig();
        var send74 = new TaskCompletionSource<FrameStatus>();
        rig.Transport.SetSendHandler((id, _) =>
        {
            if (id == 72)
            {
                rig.Transport.Push(PacketClass.Cmd, 72, new byte[] { 1 });
            }
            else if (id == 73)
            {
                rig.Transport.Push(PacketClass.Cmd, 73, CardRightBytes(1));
            }
            return id == 74 ? send74.Task : Task.FromResult(FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        rig.PollAt(1200);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);

        send74.SetResult(FrameStatus.Ok);
        rig.PollAt(1250);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);

        rig.PollAt(6032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(6249);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(6250);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
    }

    [Fact]
    public void Pushes_during_the_reveal_never_end_it_early_or_open_the_menu()
    {
        // 保护:翻牌等待里到的 NOTI/14、NOTI/260 只是被计数(校准),不放行菜单、不改阶段、不起倒计时;等待照样等满 5000 毫秒。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        rig.Transport.Push(PacketClass.Noti, 14, new byte[] { 1, 2, 3 });
        rig.Transport.Push(PacketClass.Noti, 14, new byte[] { 4 });
        rig.Transport.Push(PacketClass.Noti, 260, new byte[] { 5, 6 });

        rig.PollAt(2000);

        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.False(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));
        Assert.Equal(0, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(ReadyMs - 1);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        rig.PollAt(ReadyMs);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
    }

    // ----------------------------------------------------------------------------------------------
    // 不等:与 S-6 之前逐字节一致
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_non_positive_wait_is_the_pre_S6_behavior_menu_ready_on_the_tick_the_send_completes_with_the_countdown_started_then(long waitMs)
    {
        // 保护:等待 ≤ 0 = 不等:1032 读到 1/74 发送完成就直接 MenuReady(从没出现 RevealingCard)、提示清空、倒计时在 1032 起算(到点 6032)、
        // 日志序列只有标准七行——与 S-6 之前逐字节一致。
        using DirectRig rig = RevealRig(waitMs);
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);

        rig.PollAt(RevealStartMs);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Null(rig.Ctrl.CurrentNotice);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(6031);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(1, rig.Ctrl.RemainingCountdownMs);
        rig.PollAt(6032);
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByCountdown), AllLogs(rig));
    }

    [Fact]
    public void A_player_choice_with_a_non_positive_wait_is_a_plain_player_choice_there_is_nothing_to_queue()
    {
        // 保护:等待 = 0 时没有翻牌阶段,选择不排队:菜单就绪后选重试,来源 player、当即发 1/75 [1, 0]。
        using DirectRig rig = RevealRig(0);
        ReachMenuRigWithoutReveal(rig);

        Assert.True(rig.Ctrl.Choose(SettlementChoice.Retry));

        Assert.Equal(Seq(StandardPreamble, ChooseRetryByPlayer), AllLogs(rig));
        Assert.Equal(new byte[] { 1, 0 }, rig.Transport.Sent.Last().Payload);
    }

    private static void ReachMenuRigWithoutReveal(DirectRig rig)
    {
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        rig.PollAt(RevealStartMs);
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
    }

    // ----------------------------------------------------------------------------------------------
    // 翻牌期间玩家的选择:排队
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_choice_made_during_the_reveal_is_queued_and_runs_on_the_tick_the_reveal_ends_with_source_queued()
    {
        // 保护:翻牌期间按 F12(返回城镇):被记下(返回 true)但此刻什么都不发、没有选择在途、日志不变;到点那一拍(6032)同一拍执行:
        // 日志 choose … source=queued、发 1/75(载荷 [1, 2] = 执行 + 回城)、阶段等 1/75 回复、倒计时仍从 6032 起算(剩 5000);服务端确认后回城落点。
        using DirectRig rig = RevealRig();
        ReachReveal(rig, payload => ConfirmWithNoti2(rig.Transport, payload));

        rig.PollAt(2000);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(ReadyMs - 1);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));

        rig.PollAt(ReadyMs);
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.ReturnToTown, rig.Ctrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));
        Assert.Equal(new byte[] { 1, 2 }, rig.Transport.Sent.Last().Payload);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnQueued), AllLogs(rig));
        Assert.Equal(OnlineSettlementNoticeKind.WaitingReturn, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);

        rig.PollAt(ReadyMs + 16);   // 1/75 的成功回复与 0/2 一起被排空 → 回城落点
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(TownConfirmedByNoti2, AllLogs(rig).Last());
    }

    [Fact]
    public void Only_the_first_valid_choice_is_queued_disabled_items_never_take_the_slot_and_later_choices_are_ignored()
    {
        // 保护:快速组队与"没选"本来就禁用,不排队、也不占那个唯一的位置;第一次有效的选择(选其他副本)被记下,
        // 之后的任何选择(返回城镇、再次挑战、同一项再点一次)都忽略(返回 false);到点执行的是第一次有效的那个(选其他副本,载荷 [1, 1])。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        Assert.False(rig.Ctrl.Choose(SettlementChoice.QuickParty));
        Assert.False(rig.Ctrl.Choose(SettlementChoice.None));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.SelectDungeon));
        Assert.False(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        Assert.False(rig.Ctrl.Choose(SettlementChoice.Retry));
        Assert.False(rig.Ctrl.Choose(SettlementChoice.SelectDungeon));
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, ChooseSelectQueued), AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));
        Assert.Equal(new byte[] { 1, 1 }, rig.Transport.Sent.Last().Payload);
        Assert.Equal(SettlementChoice.SelectDungeon, rig.Ctrl.PendingChoice);
    }

    [Fact]
    public void Disabled_items_alone_queue_nothing_and_the_menu_is_simply_ready_afterwards()
    {
        // 保护:翻牌期间只点了禁用项(快速组队):什么也没排;到点菜单就绪、没有 choose 行、没有 1/75、没有选择在途。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        Assert.False(rig.Ctrl.Choose(SettlementChoice.QuickParty));
        rig.PollAt(ReadyMs);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.Ctrl.PendingChoice);
        Assert.Equal(StandardPreamble, AllLogs(rig));
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));
    }

    [Fact]
    public void A_mouse_click_on_a_row_during_the_reveal_queues_that_row_and_a_second_click_is_ignored()
    {
        // 保护:鼠标点选项也走排队:点快速组队行(禁用)返回 None、不排;点选择其他副本行返回该项并排队;再点别的行返回 None;到点执行排队的那一项。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);

        Assert.Equal(SettlementChoice.None, rig.Ctrl.Click(HoverX, RowY(1)));
        Assert.Equal(SettlementChoice.SelectDungeon, rig.Ctrl.Click(HoverX, RowY(2)));
        Assert.Equal(SettlementChoice.None, rig.Ctrl.Click(HoverX, RowY(3)));
        Assert.Equal(SettlementChoice.None, rig.Ctrl.Click(HoverX, RowY(0)));
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, ChooseSelectQueued), AllLogs(rig));
        Assert.Equal(new byte[] { 1, 1 }, rig.Transport.Sent.Last().Payload);
    }

    [Fact]
    public void A_choice_made_right_after_the_reveal_ended_is_a_normal_player_choice_not_a_queued_one()
    {
        // 保护:就绪之后的选择不再排队、来源词仍是 player:6032 就绪后 6040 选重试,日志 source=player、当即发 1/75 [1, 0]。
        using DirectRig rig = RevealRig();
        ReachReveal(rig);
        rig.PollAt(ReadyMs);

        rig.PollAt(ReadyMs + 8);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.Retry));

        Assert.Equal(Seq(StandardPreamble, ChooseRetryByPlayer), AllLogs(rig));
        Assert.Equal(new byte[] { 1, 0 }, rig.Transport.Sent.Last().Payload);
        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
    }

    // ----------------------------------------------------------------------------------------------
    // 没发 1/74(card_skip)与降级路径:不变
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0L)]
    [InlineData(5000L)]
    public void The_card_skip_path_never_enters_the_reveal_and_is_the_same_with_or_without_a_wait(long waitMs)
    {
        // 保护:没有有权槽位(card_skip):不发 1/74、不进翻牌等待,73 回复被读到的那一拍(1016)直接 MenuReady、提示"无翻牌资格"、倒计时在 1016 起算(到点 6016);
        // 不论翻牌等待设 0 还是 5000,日志序列、阶段、倒计时起点完全相同。(已知遗留:这条路服务端要等 30 秒加定时器,本任务不处理。)
        using DirectRig rig = RevealRig(waitMs);
        AutoAdvance(rig.Transport, CardRightBytes(-1));
        rig.PollAt(1000);
        rig.StartSettlement();

        rig.PollAt(1016);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(OnlineSettlementNoticeKind.CardSelectSkipped, rig.Ctrl.CurrentNotice?.Kind);
        Assert.True(rig.Ctrl.CardSelectSkipped);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(new ushort[] { 72, 73 }, SentIds(rig));
        Assert.Equal(Seq(Show, Sent72, Ok72, Sent73, SkipNoRight), AllLogs(rig));
        Assert.True(rig.Ctrl.IsChoiceEnabled(SettlementChoice.ReturnToTown));

        rig.PollAt(6015);
        Assert.Equal(1, rig.Ctrl.RemainingCountdownMs);
        rig.PollAt(6016);
        Assert.Equal(Seq(Show, Sent72, Ok72, Sent73, SkipNoRight, ChooseReturnByCountdown), AllLogs(rig));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(5000L)]
    public void A_failed_1_74_send_goes_to_the_degraded_menu_not_to_the_reveal_with_or_without_a_wait(long waitMs)
    {
        // 保护:1/74 发送失败走降级菜单(提示"推进未收到预期回应"、倒计时在失败那一拍起算),不进翻牌等待;翻牌等待设 0 还是 5000 一样。
        using DirectRig rig = RevealRig(waitMs);
        rig.Transport.SetSendHandler((id, _) =>
        {
            if (id == 72)
            {
                rig.Transport.Push(PacketClass.Cmd, 72, new byte[] { 1 });
            }
            else if (id == 73)
            {
                rig.Transport.Push(PacketClass.Cmd, 73, CardRightBytes(1));
            }
            return Task.FromResult(id == 74 ? FrameStatus.NoCipher : FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);

        rig.PollAt(1032);

        Assert.Equal(OnlineSettlementPhase.MenuDegraded, rig.Ctrl.Phase);
        Assert.Equal(OnlineSettlementNoticeKind.AdvanceNoReply, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(
            Seq(Show, Sent72, Ok72, Sent73, Ok73, Sent74, P + " event=fail reason=advance_send_failed step=SendingSelectCard"),
            AllLogs(rig));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(5000L)]
    public void A_1_74_send_that_never_completes_times_out_into_the_degraded_menu_not_the_reveal(long waitMs)
    {
        // 保护:1/74 的发送任务一直不完成:回复超时(场景台 300 毫秒,起点 1016)到点——1315 仍在发送,1316 降级;不进翻牌等待。
        using DirectRig rig = RevealRig(waitMs);
        rig.Transport.SetSendHandler((id, _) =>
        {
            if (id == 72)
            {
                rig.Transport.Push(PacketClass.Cmd, 72, new byte[] { 1 });
            }
            else if (id == 73)
            {
                rig.Transport.Push(PacketClass.Cmd, 73, CardRightBytes(1));
            }
            return id == 74 ? new TaskCompletionSource<FrameStatus>().Task : Task.FromResult(FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);

        rig.PollAt(1315);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);
        rig.PollAt(1316);

        Assert.Equal(OnlineSettlementPhase.MenuDegraded, rig.Ctrl.Phase);
        Assert.Equal(OnlineSettlementNoticeKind.AdvanceNoReply, rig.Ctrl.CurrentNotice?.Kind);
        Assert.Equal(5000, rig.Ctrl.RemainingCountdownMs);
        Assert.Equal(P + " event=fail reason=advance_74_timeout step=74", AllLogs(rig).Last());
    }

    // ----------------------------------------------------------------------------------------------
    // 自动驱动:翻牌期间不选、不失败,就绪后选
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_auto_driver_neither_chooses_nor_fails_during_the_reveal_and_chooses_on_the_first_ready_step()
    {
        // 保护:自动驱动在翻牌等待里每一步都不选、不收场失败(提示 RevealingCard 不在错误名单里),也不排队(没有 1/75);
        // 就绪那一拍(6032)它选返回城镇(来源 player,不是 queued),发恰一条 1/75。
        using DirectRig rig = RevealRig();
        rig.Flow.EnterSelect("test");
        rig.Flow.Select.Confirm();
        rig.Flow.Poll();
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        ReachReveal(rig);
        var driver = new OnlineAutoDriver(new OnlineAutoOptions());

        for (long t = RevealStartMs; t < ReadyMs; t += 250)
        {
            rig.PollAt(t);
            driver.StepGame(rig.Flow, null, rig.Ctrl, 16.0, t);
            Assert.False(driver.Finished, "t=" + t);
            Assert.Null(driver.ResultLine);
            Assert.Equal(0, driver.CompletedSettlements);
            Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
            Assert.DoesNotContain(rig.Transport.Sent, s => s.PacketId == 75);
        }
        rig.PollAt(ReadyMs - 1);
        driver.StepGame(rig.Flow, null, rig.Ctrl, 16.0, ReadyMs - 1);
        Assert.False(driver.Finished);
        Assert.Equal(0, driver.CompletedSettlements);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);

        rig.PollAt(ReadyMs);
        driver.StepGame(rig.Flow, null, rig.Ctrl, 16.0, ReadyMs);

        Assert.False(driver.Finished);
        Assert.Null(driver.ResultLine);
        Assert.Equal("settle", driver.Stage);
        Assert.Equal(1, driver.CompletedSettlements);
        Assert.Single(rig.Transport.Sent, s => s.PacketId == 75);
        Assert.Equal(Seq(StandardPreamble, ChooseReturnByPlayer), AllLogs(rig));
    }
}
