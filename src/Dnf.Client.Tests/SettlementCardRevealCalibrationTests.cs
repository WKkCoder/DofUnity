using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-6:结算控制器的两行"校准行"(<see cref="OnlineSettlementOptions.CalibrationLog"/>,宿主打开才写):把真服读数留下来,供下一次真服验证(R-13)对账。
/// 翻牌结束那一拍写 <c>calib reveal wait_ms=… noti14=… noti260=… first_push_ms=…</c>(自 1/74 发送完成起收到的 NOTI/14、NOTI/260 个数与第一条的毫秒);
/// 1/75 有结果(成功回复、失败回复、超时)时写 <c>calib eplp reply=ok|rejected|timeout since_menu_ms=… since_send_ms=…</c>。
/// 校准行纯观测:不改阶段、不放行菜单、不影响既有日志行;关闭时一行也不写。
/// <para>
/// 全部用 <see cref="DirectRig"/>(手动逻辑时钟),控制器取缺省的 5000 毫秒翻牌等待,时间线同 <see cref="SettlementCardRevealControllerTests"/>:
/// 翻牌起点 1032、到点 6032。毫秒数全部手算(推导写在各用例的注释里),期望整行是手写的字面量。
/// </para>
/// </summary>
public sealed class SettlementCardRevealCalibrationTests
{
    private const long RevealStartMs = 1032;
    private const long ReadyMs = 6032;

    private const string CalibRevealNone = "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=0 noti260=0 first_push_ms=none";
    private const string ChooseReturnQueued = P + " event=choose choice=ReturnToTown source=queued";

    private static readonly Regex CalibShape = new Regex(
        @"^DNF_ONLINE stage=settle calib (reveal wait_ms=\d+ noti14=\d+ noti260=\d+ first_push_ms=(\d+|none)|eplp reply=(ok|rejected|timeout) since_menu_ms=\d+ since_send_ms=\d+)$",
        RegexOptions.CultureInvariant);

    private static DirectRig CalibRig(bool calibration = true, long waitMs = OnlineSettlementOptions.DefaultCardRevealWaitMs)
    {
        return new DirectRig(o =>
        {
            o.CardRevealWaitMs = waitMs;
            o.CalibrationLog = calibration;
        });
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

    private static void PushNoti(DirectRig rig, int packetId, params byte[] payload)
    {
        rig.Transport.Push(PacketClass.Noti, packetId, payload);
    }

    /// <summary>服务端对 1/75 回成功的执行确认 <c>[1, 1, 命令]</c>(不推回城信号)。</summary>
    private static Action<byte[]> OkReply(DirectRig rig)
    {
        return payload => rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(payload[1]));
    }

    private static string[] CalibLines(string[] logs)
    {
        return logs.Where(l => l.Contains(" calib ")).ToArray();
    }

    // ----------------------------------------------------------------------------------------------
    // 翻牌行
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_reveal_line_counts_both_pushes_and_times_the_first_one_from_the_send_completion()
    {
        // 保护:翻牌起点 1032;两条 NOTI/14 与一条 NOTI/260(载荷内容随便)在 4982 那一拍被读到 → 距起点 4982 - 1032 = 3950 毫秒;
        // 翻牌结束前(4982、6031)不写校准行;6032 结束时写一行:noti14=2 noti260=1 first_push_ms=3950;之后再轮询不重复写。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        PushNoti(rig, 14, 0xAB, 0xCD, 0xEF);
        PushNoti(rig, 14, 0x01);
        PushNoti(rig, 260, 0x02, 0x03);

        rig.PollAt(4982);
        Assert.Equal(2, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(3950, rig.Ctrl.CardRevealFirstPushMs);
        Assert.Equal(StandardPreamble, AllLogs(rig));
        rig.PollAt(ReadyMs - 1);
        Assert.Equal(StandardPreamble, AllLogs(rig));

        rig.PollAt(ReadyMs);
        string[] expected = Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950");
        Assert.Equal(expected, AllLogs(rig));
        rig.PollAt(ReadyMs + 16);
        rig.PollAt(ReadyMs + 100);
        Assert.Equal(expected, AllLogs(rig));
    }

    [Fact]
    public void The_reveal_line_without_any_push_reports_zero_counts_and_none()
    {
        // 保护:真服一直没推翻牌完成的包(或假服不推):noti14=0 noti260=0 first_push_ms=none。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, CalibRevealNone), AllLogs(rig));
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);
    }

    [Fact]
    public void The_first_push_time_is_the_first_of_either_class_and_the_counts_are_kept_apart()
    {
        // 保护:第一条是 NOTI/260(3000 那一拍读到 → 3000 - 1032 = 1968 毫秒),稍后 4000 那一拍才到一条 NOTI/14(只计数,不改第一条的毫秒):
        // noti14=1 noti260=1 first_push_ms=1968。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        PushNoti(rig, 260, 1);
        rig.PollAt(3000);
        PushNoti(rig, 14, 2);
        rig.PollAt(4000);

        rig.PollAt(ReadyMs);

        Assert.Equal(
            Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=1 noti260=1 first_push_ms=1968"),
            AllLogs(rig));
    }

    [Fact]
    public void A_push_read_on_the_very_poll_that_starts_the_reveal_is_at_zero_ms()
    {
        // 保护:1/74 发送完成与一条 NOTI/14 在同一次轮询(1032)里读到——先记起点、再排空推送 → first_push_ms=0(是数字 0,不是 none);
        // 第一条留在 0 毫秒:3000 那一拍又读到一条 NOTI/260(只计数),不会把第一条毫秒改成 3000 - 1032 = 1968 → noti14=1 noti260=1 first_push_ms=0。
        using DirectRig rig = CalibRig();
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        PushNoti(rig, 14, 7);

        rig.PollAt(RevealStartMs);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealFirstPushMs);
        PushNoti(rig, 260, 8);
        rig.PollAt(3000);
        Assert.Equal(0, rig.Ctrl.CardRevealFirstPushMs);
        rig.PollAt(ReadyMs);

        Assert.Equal(
            Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=1 noti260=1 first_push_ms=0"),
            AllLogs(rig));
    }

    [Fact]
    public void A_clock_that_steps_back_reports_the_first_push_as_zero_ms_not_as_a_negative_one()
    {
        // 保护:逻辑时钟回退(只有测试里会)时,第一条推送的毫秒取 0 而不是负数——负数会被翻牌行写成 none,与"没有推送"混为一谈:
        // 起点 1032 之后在时钟 1000 读到一条 NOTI/14 → first_push_ms=0;翻牌行(6032)写 noti14=1 noti260=0 first_push_ms=0。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        PushNoti(rig, 14, 1);

        rig.PollAt(1000);

        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealFirstPushMs);
        rig.PollAt(ReadyMs);
        Assert.Equal(
            Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=1 noti260=0 first_push_ms=0"),
            AllLogs(rig));
    }

    [Fact]
    public void Pushes_read_before_the_1_74_send_completed_are_not_counted()
    {
        // 保护:只数"自 1/74 发送完成起"到的推送:开始结算之后、1016 的推进阶段里排空的 NOTI/14 与 NOTI/260 不算 → 翻牌行全零、none;
        // 公开属性在翻牌开始之前就一直是零与 -1(控制器刚建好的第一局也一样,翻牌起点还没记)。
        using DirectRig rig = CalibRig();
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        PushNoti(rig, 14, 1);
        PushNoti(rig, 260, 2);
        rig.PollAt(1016);
        Assert.Equal(OnlineSettlementPhase.SendingSelectCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);
        rig.PollAt(RevealStartMs);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, CalibRevealNone), AllLogs(rig));
    }

    [Fact]
    public void Other_packets_and_command_class_frames_with_the_same_numbers_are_not_counted()
    {
        // 保护:只数通知类的 14 与 260;邻近的 13、15、259、261 和命令类的 14、260 都不数。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        PushNoti(rig, 13, 1);
        PushNoti(rig, 15, 1);
        PushNoti(rig, 259, 1);
        PushNoti(rig, 261, 1);
        rig.Transport.Push(PacketClass.Cmd, 14, new byte[] { 1 });
        rig.Transport.Push(PacketClass.Cmd, 260, new byte[] { 1 });
        rig.PollAt(3000);

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, CalibRevealNone), AllLogs(rig));
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
    }

    [Fact]
    public void Pushes_after_the_reveal_ended_are_counted_until_the_1_75_result_but_only_the_properties_show_them()
    {
        // 保护:翻牌行在 6032 写下就不再变;但计数一直数到 1/75 有结果为止,只能从公开属性读到:
        // 6100 读到一条 NOTI/260 → 数 1、第一条毫秒 6100 - 1032 = 5068;6100 选回城、6150 读到成功回复(此后不再数);之后到的 NOTI/14 数不进去。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, OkReply(rig));
        rig.PollAt(ReadyMs);
        PushNoti(rig, 260, 9);
        rig.PollAt(6100);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(5068, rig.Ctrl.CardRevealFirstPushMs);

        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(6150);
        PushNoti(rig, 14, 9);
        rig.PollAt(6200);

        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(1, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50"),
            AllLogs(rig));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void With_a_non_positive_wait_the_reveal_line_is_written_on_the_send_completion_tick_with_wait_zero(long waitMs)
    {
        // 保护:等待 ≤ 0 时没有翻牌阶段,翻牌行在 1/74 发送完成的那一拍(1032)就写:wait_ms=0(负数也记 0)、全零、none;紧跟在 select_card ok 之后。
        using DirectRig rig = CalibRig(waitMs: waitMs);
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);

        rig.PollAt(RevealStartMs);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(
            Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none"),
            AllLogs(rig));
    }

    [Fact]
    public void With_a_zero_wait_a_push_read_on_the_completion_tick_misses_the_reveal_line_but_the_properties_count_it()
    {
        // 保护:等待 0 沿用旧路径(没有翻牌阶段),翻牌行在 1/74 发送完成的那一步里就写,那时这一拍的入站帧还没排空:
        // 同一拍(1032)读到的 NOTI/14 不在行里(noti14=0、none),起点却已记,所以公开属性数得到它(1 条、0 毫秒)。
        // (等待大于 0 时同一拍的推送在行里、记 0 毫秒,见上一条;这是等待 0 逐拍沿用旧路径的代价。)
        using DirectRig rig = CalibRig(waitMs: 0);
        AutoAdvance(rig.Transport, CardRightBytes(1));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        PushNoti(rig, 14, 7);

        rig.PollAt(RevealStartMs);

        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.Equal(
            Seq(StandardPreamble, "DNF_ONLINE stage=settle calib reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none"),
            AllLogs(rig));
        Assert.Equal(1, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealFirstPushMs);
    }

    [Fact]
    public void A_menu_that_became_ready_at_clock_zero_is_still_a_known_start_for_the_eplp_line()
    {
        // 保护:时钟 0 也是合法的起点(0 不等于"未知"):等待 0、整条推进都在时钟 0 的几次轮询里走完,菜单就绪在 0;
        // 菜单就绪后直接选返回城镇(不经排队),1/75 发出于 0,40 那一拍读到成功回复 → since_menu_ms=40 since_send_ms=40(起点按未知算会都是 0)。
        using DirectRig rig = CalibRig(waitMs: 0);
        AutoAdvance(rig.Transport, CardRightBytes(1), OkReply(rig));
        rig.PollAt(0);
        rig.StartSettlement();
        for (int i = 0; i < 8 && rig.Ctrl.Phase != OnlineSettlementPhase.MenuReady; i++)
        {
            rig.PollAt(0);
        }
        Assert.Equal(OnlineSettlementPhase.MenuReady, rig.Ctrl.Phase);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(40);

        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(
            Seq(
                StandardPreamble,
                "DNF_ONLINE stage=settle calib reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none",
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=40 since_send_ms=40"),
            AllLogs(rig));
    }

    [Fact]
    public void The_reveal_line_comes_before_the_queued_choice_on_the_same_tick()
    {
        // 保护:翻牌结束那一拍先写翻牌行、再执行排队的选择(choose … source=queued)。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, OkReply(rig));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(ReadyMs);

        Assert.Equal(Seq(StandardPreamble, CalibRevealNone, ChooseReturnQueued), AllLogs(rig));
    }

    [Fact]
    public void The_counters_start_from_zero_for_every_settlement()
    {
        // 保护:第一局有推送(NOTI/14 与 NOTI/260 在 3000 读到 → 第一条 3000 - 1032 = 1968 毫秒),6032 排队的回城执行、6048 读到回复与回城信号 → 回城落点;
        // 第二局(7000 开始,翻牌起点 7032,到点 12032)没有推送:计数与第一条毫秒从零开始,翻牌行全零、none。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        PushNoti(rig, 14, 1);
        PushNoti(rig, 260, 1);
        rig.PollAt(3000);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(ReadyMs);
        rig.PollAt(ReadyMs + 16);
        Assert.Equal(new[] { SettlementChoice.ReturnToTown }, rig.Completed);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.Ctrl.Phase);
        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=1 noti260=1 first_push_ms=1968",
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=16 since_send_ms=16",
            },
            CalibLines(AllLogs(rig)));
        int logsAfterFirst = AllLogs(rig).Length;

        rig.PollAt(7000);
        rig.StartSettlement();
        rig.PollAt(7016);
        rig.PollAt(7032);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.Ctrl.Phase);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti14Count);
        Assert.Equal(0, rig.Ctrl.CardRevealNoti260Count);
        Assert.Equal(-1, rig.Ctrl.CardRevealFirstPushMs);
        rig.PollAt(12032);

        Assert.Equal(Seq(StandardPreamble, CalibRevealNone), AllLogs(rig).Skip(logsAfterFirst).ToArray());
    }

    // ----------------------------------------------------------------------------------------------
    // 1/75 行
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_eplp_line_for_a_success_reply_measures_from_the_menu_ready_and_from_the_send()
    {
        // 保护:菜单就绪 6032;6100 选返回城镇(1/75 发出);6150 读到成功回复 → since_menu_ms = 6150 - 6032 = 118,since_send_ms = 6150 - 6100 = 50;
        // 日志顺序:翻牌行(6032)→ 选择行 → 1/75 行;阶段进"等回城"。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, OkReply(rig));
        rig.PollAt(ReadyMs);
        rig.PollAt(6100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(6150);

        Assert.Equal(OnlineSettlementPhase.WaitingServerReturn, rig.Ctrl.Phase);
        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50"),
            AllLogs(rig));
    }

    [Fact]
    public void The_eplp_line_for_a_rejected_reply_follows_the_failure_line_and_precedes_the_degraded_menu()
    {
        // 保护:6100 选再次挑战,6132 读到被拒回复 [0, 8, 0] → 先写既有的 fail 行(eplp_rejected、命令 Retry、错误码 8),再写 1/75 行:
        // reply=rejected since_menu_ms = 6132 - 6032 = 100、since_send_ms = 6132 - 6100 = 32;随后菜单降级,没有回城行。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, payload => rig.Transport.Push(PacketClass.Cmd, 75, EplpRejected(8, payload[1])));
        rig.PollAt(ReadyMs);
        rig.PollAt(6100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.Retry));

        rig.PollAt(6132);

        Assert.Equal(OnlineSettlementPhase.MenuDegraded, rig.Ctrl.Phase);
        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseRetryByPlayer,
                P + " event=fail reason=eplp_rejected step=Retry code=8",
                "DNF_ONLINE stage=settle calib eplp reply=rejected since_menu_ms=100 since_send_ms=32"),
            AllLogs(rig));
    }

    [Fact]
    public void The_eplp_line_for_a_timeout_sits_between_the_failure_line_and_the_fallback_town_line()
    {
        // 保护:6100 选返回城镇,1/75 没有回复:回复超时 300 毫秒 → 6399 还在等(没有 1/75 行),6400 到点:
        // 既有的超时失败行 → 1/75 行(reply=timeout since_menu_ms = 6400 - 6032 = 368、since_send_ms = 6400 - 6100 = 300)→ 既有的回退回城行。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        rig.PollAt(ReadyMs);
        rig.PollAt(6100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(6399);
        Assert.Equal(Seq(StandardPreamble, CalibRevealNone, ChooseReturnByPlayer), AllLogs(rig));

        rig.PollAt(6400);

        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnByPlayer,
                P + " event=fail reason=eplp_timeout step=ReturnToTown",
                "DNF_ONLINE stage=settle calib eplp reply=timeout since_menu_ms=368 since_send_ms=300",
                P + " event=town reason=eplp_timeout area=pre_dungeon signal=timeout_fallback"),
            AllLogs(rig));
    }

    [Fact]
    public void The_eplp_line_is_written_once_when_a_queued_choice_ran_on_the_reveal_tick()
    {
        // 保护:排队的选择在 6032 当拍执行(1/75 发出于 6032,菜单就绪也是 6032),6064 读到成功回复 → since_menu_ms = 6064 - 6032 = 32、since_send_ms = 32;再轮询不重复写。
        using DirectRig rig = CalibRig();
        ReachReveal(rig, OkReply(rig));
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(ReadyMs);

        rig.PollAt(6064);
        rig.PollAt(6100);

        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnQueued,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=32 since_send_ms=32"),
            AllLogs(rig));
    }

    [Fact]
    public void A_flag_2_echo_a_mismatched_command_and_a_malformed_reply_write_no_eplp_line_until_the_real_confirmation()
    {
        // 保护:等 1/75 回复期间,这三种回复都被忽略、不写 1/75 行:成功但标志是 2(界面光标同步回显)、回显的命令不是刚发出的那条、畸形(不足 3 字节);
        // 只有 6150 到的真正执行确认 [1, 1, 2] 才写一行(118 / 50)。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        rig.PollAt(ReadyMs);
        rig.PollAt(6100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.Transport.Push(PacketClass.Cmd, 75, new byte[] { 1, 2, 2 });
        rig.Transport.Push(PacketClass.Cmd, 75, new byte[] { 1, 1, 0 });
        rig.Transport.Push(PacketClass.Cmd, 75, new byte[] { 1 });

        rig.PollAt(6120);

        Assert.Equal(OnlineSettlementPhase.WaitingEplpReply, rig.Ctrl.Phase);
        Assert.Equal(Seq(StandardPreamble, CalibRevealNone, ChooseReturnByPlayer), AllLogs(rig));

        rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(2));
        rig.PollAt(6150);

        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50"),
            AllLogs(rig));
    }

    [Fact]
    public void The_eplp_line_on_the_card_skip_route_measures_from_the_menu_that_card_skip_opened()
    {
        // 保护:没有有权槽位(card_skip)时没有翻牌阶段也没有翻牌行,菜单在 1016 就绪;1100 选返回城镇,1150 读到成功回复 →
        // since_menu_ms = 1150 - 1016 = 134,since_send_ms = 1150 - 1100 = 50。
        using DirectRig rig = CalibRig();
        AutoAdvance(rig.Transport, CardRightBytes(-1), payload => rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(payload[1])));
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        rig.PollAt(1100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1150);

        Assert.Equal(
            Seq(
                Show,
                Sent72,
                Ok72,
                Sent73,
                SkipNoRight,
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=134 since_send_ms=50"),
            AllLogs(rig));
    }

    [Fact]
    public void The_eplp_line_on_the_degraded_route_measures_from_the_degraded_menu()
    {
        // 保护:1/74 发送失败 → 降级菜单在 1032 起;1100 选返回城镇,1150 读到成功回复 → since_menu_ms = 1150 - 1032 = 118,since_send_ms = 50。
        // 降级路径没有翻牌行。
        using DirectRig rig = CalibRig();
        rig.Transport.SetSendHandler((id, payload) =>
        {
            if (id == 72)
            {
                rig.Transport.Push(PacketClass.Cmd, 72, new byte[] { 1 });
            }
            else if (id == 73)
            {
                rig.Transport.Push(PacketClass.Cmd, 73, CardRightBytes(1));
            }
            else if (id == 75)
            {
                rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(payload[1]));
            }
            return Task.FromResult(id == 74 ? FrameStatus.NoCipher : FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        rig.PollAt(1032);
        Assert.Equal(OnlineSettlementPhase.MenuDegraded, rig.Ctrl.Phase);
        rig.PollAt(1100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(1150);

        Assert.Equal(
            Seq(
                Show,
                Sent72,
                Ok72,
                Sent73,
                Ok73,
                Sent74,
                P + " event=fail reason=advance_send_failed step=SendingSelectCard",
                ChooseReturnByPlayer,
                "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50"),
            AllLogs(rig));
    }

    [Fact]
    public void A_failed_1_75_send_writes_no_eplp_line()
    {
        // 保护:1/75 发不出去(发送状态非 Ok)不是"1/75 有结果":不写 1/75 行;既有的失败行与回退回城行照旧。
        using DirectRig rig = CalibRig();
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
            return Task.FromResult(id == 75 ? FrameStatus.NoCipher : FrameStatus.Ok);
        });
        rig.PollAt(1000);
        rig.StartSettlement();
        rig.PollAt(1016);
        rig.PollAt(RevealStartMs);
        rig.PollAt(ReadyMs);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));

        rig.PollAt(6048);

        Assert.Equal(
            Seq(
                StandardPreamble,
                CalibRevealNone,
                ChooseReturnByPlayer,
                P + " event=fail reason=eplp_send_failed step=ReturnToTown",
                P + " event=town reason=eplp_send_failed area=pre_dungeon signal=fallback"),
            AllLogs(rig));
    }

    [Fact]
    public void A_disconnect_while_waiting_for_the_1_75_reply_writes_no_eplp_line()
    {
        // 保护:等 1/75 回复时断线不是"1/75 有结果":不写 1/75 行,只有既有的断线失败行。
        using DirectRig rig = CalibRig();
        ReachReveal(rig);
        rig.PollAt(ReadyMs);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.Transport.TriggerDisconnect();

        rig.PollAt(6100);

        Assert.Equal(
            Seq(StandardPreamble, CalibRevealNone, ChooseReturnByPlayer, P + " event=fail reason=disconnected step=WaitingEplpReply"),
            AllLogs(rig));
    }

    // ----------------------------------------------------------------------------------------------
    // 关闭时一行不写;纯观测;不含敏感内容
    // ----------------------------------------------------------------------------------------------

    /// <summary>
    /// 一局完整时间线:翻牌期间(可选)到三个推送(载荷是 DE AD、BE、EF 12 34 这类字节,绝不该出现在日志里),6032 就绪,6100 选返回城镇,
    /// 1/75 按 <paramref name="outcome"/>(ok 成功、rejected 被拒错误码 8、timeout 静默)处理,最后推到 6500。
    /// </summary>
    private static string[] RunScenario(bool calibration, string outcome, bool withPushes)
    {
        using DirectRig rig = CalibRig(calibration);
        Action<byte[]> onEplp = null;
        if (outcome == "ok")
        {
            onEplp = payload => rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(payload[1]));
        }
        else if (outcome == "rejected")
        {
            onEplp = payload => rig.Transport.Push(PacketClass.Cmd, 75, EplpRejected(8, payload[1]));
        }
        ReachReveal(rig, onEplp);
        if (withPushes)
        {
            PushNoti(rig, 14, 0xDE, 0xAD);
            PushNoti(rig, 14, 0xBE);
            PushNoti(rig, 260, 0xEF, 0x12, 0x34);
            rig.PollAt(4982);
        }
        rig.PollAt(ReadyMs);
        rig.PollAt(6100);
        Assert.True(rig.Ctrl.Choose(SettlementChoice.ReturnToTown));
        rig.PollAt(6150);
        rig.PollAt(6500);
        return AllLogs(rig);
    }

    [Theory]
    [InlineData("ok", false)]
    [InlineData("ok", true)]
    [InlineData("rejected", false)]
    [InlineData("rejected", true)]
    [InlineData("timeout", false)]
    [InlineData("timeout", true)]
    public void With_the_calibration_off_no_calib_line_is_written_and_with_it_on_only_calib_lines_are_added(string outcome, bool withPushes)
    {
        // 保护:校准纯观测、缺省关闭:关闭时(三种 1/75 结果 × 有无推送)整份日志没有一条校准行;
        // 打开时恰好多出两条校准行(翻牌行、1/75 行),去掉它们之后与关闭时的日志逐行一致——既有日志行一字不动。
        string[] off = RunScenario(false, outcome, withPushes);
        string[] on = RunScenario(true, outcome, withPushes);

        Assert.Empty(CalibLines(off));
        string[] calib = CalibLines(on);
        Assert.Equal(2, calib.Length);
        Assert.StartsWith("DNF_ONLINE stage=settle calib reveal ", calib[0], StringComparison.Ordinal);
        Assert.StartsWith("DNF_ONLINE stage=settle calib eplp reply=" + outcome + " ", calib[1], StringComparison.Ordinal);
        Assert.Equal(off, on.Where(l => !l.Contains(" calib ")).ToArray());
    }

    [Theory]
    [InlineData("ok", "DNF_ONLINE stage=settle calib eplp reply=ok since_menu_ms=118 since_send_ms=50")]
    [InlineData("rejected", "DNF_ONLINE stage=settle calib eplp reply=rejected since_menu_ms=118 since_send_ms=50")]
    [InlineData("timeout", "DNF_ONLINE stage=settle calib eplp reply=timeout since_menu_ms=468 since_send_ms=400")]
    public void The_calibration_lines_are_exactly_the_closed_shape_whatever_the_push_payloads_were(string outcome, string expectedEplpLine)
    {
        // 保护:校准行整行只由前缀、固定字段名、数字与枚举词组成:两行逐字等于手写的字面量(推送载荷里的字节 DE AD BE EF 12 34 不以任何形式出现),
        // 且符合封闭形状的正则;没有 event= 字段,不含 e2e 校验器当失败的字样(" event=fail"、" result=fail "、"Exception:"、"Exception at")。
        // 手算:翻牌 1032,三个推送在 4982 读到(第一条 3950 毫秒);6100 选回城;ok/rejected 的回复 6150 读到(118 / 50),
        // timeout 在 6500 才被轮询发现(6500 - 6032 = 468,6500 - 6100 = 400)。
        string[] calib = CalibLines(RunScenario(true, outcome, withPushes: true));

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=settle calib reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950",
                expectedEplpLine,
            },
            calib);
        foreach (string line in calib)
        {
            Assert.Matches(CalibShape, line);
            Assert.DoesNotContain(" event=", line, StringComparison.Ordinal);
            Assert.DoesNotContain(" result=fail ", line, StringComparison.Ordinal);
            Assert.DoesNotContain("Exception:", line, StringComparison.Ordinal);
            Assert.DoesNotContain("Exception at", line, StringComparison.Ordinal);
        }
    }
}
