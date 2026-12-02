using Dnf.Game;
using Dnf.Net.Session;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineSettlementGapA2Kit;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-6:联网退出收尾协调器(S-03)在结算页的翻牌等待(<see cref="OnlineSettlementPhase.RevealingCard"/>)里的联动。
/// 场景台 <c>SettleRig</c>(真联网进副本控制器 + 真结算控制器 + 假端口与假传输,逻辑时钟,每圈 20 毫秒),结算控制器取缺省的 5000 毫秒翻牌等待
/// (场景台为保住既有测试默认取 0,这里在 <c>configureSettle</c> 里改回常量 <see cref="OnlineSettlementOptions.DefaultCardRevealWaitMs"/>)。
/// 协调器只在菜单可选(<c>IsChoiceEnabled(ReturnToTown)</c>)时才选返回城镇,翻牌等待里它只等;协调器总上限缺省 15000 毫秒,比 5000 毫秒的翻牌等待长。
/// </summary>
public sealed class SettlementCardRevealQuitTests
{
    private static SettleRig NewRevealRig()
    {
        return new SettleRig(configureSettle: o => o.CardRevealWaitMs = OnlineSettlementOptions.DefaultCardRevealWaitMs);
    }

    private static void WireStandardServer(SettleRig rig, Action<byte[]> onEplp)
    {
        WireStandardDungeonResponder(rig, monsterCount: 1);
        AutoAdvance(rig.Transport, CardRightBytes(1), onEplp);
    }

    /// <summary>进副本、杀光,轮询到结算页刚进入翻牌等待(1/72 到 1/74 已走完)。</summary>
    private static void ReachReveal(SettleRig rig)
    {
        rig.EnterTownAndDungeon();
        rig.KillAllInCurrentRun();
        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.RevealingCard);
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

    private static ushort[] SentIds(SettleRig rig)
    {
        return rig.Transport.Sent.Select(s => s.PacketId).ToArray();
    }

    [Fact]
    public void Quit_during_the_card_reveal_waits_out_the_whole_reveal_then_chooses_return_to_town_once_and_ends_in_town()
    {
        // 保护:翻牌等待里触发退出:协调器只等(菜单不可选、没有选择在途、没有 1/75);每圈 20 毫秒,等满 5000 毫秒 = 恰 250 圈的等待,
        // 然后(菜单就绪的那一圈)选一次返回城镇(来源 player,不是 queued——协调器不往队列里塞);1/75 恰一次、没有 1/45、回城确认后收尾 Done/Returned、流程在城镇。
        using SettleRig rig = NewRevealRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachReveal(rig);
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, rig.DungeonCtrl.Phase);
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep first = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Wait, first);
        Assert.Equal(SettlementChoice.None, rig.SettleCtrl.PendingChoice);
        Assert.DoesNotContain(rig.Transport.Sent, s => s.PacketId == 75);
        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.Done, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Returned, quit.Reason);
        Assert.Equal(250, steps.TakeWhile(s => s == OnlineQuitStep.Wait).Count());
        Assert.Equal(OnlineQuitStep.ChooseReturnToTown, steps[250]);
        Assert.Single(steps, s => s == OnlineQuitStep.ChooseReturnToTown);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.DungeonCtrl.Phase);
        Assert.Equal(OnlineSettlementPhase.Idle, rig.SettleCtrl.Phase);
        Assert.Equal(new ushort[] { 72, 73, 74, 75 }, SentIds(rig));   // 一次 1/75,没有放弃(1/45)与重试
        string[] logs = rig.LogSnapshot();
        Assert.Equal(1, logs.Count(l => l == ChooseReturnByPlayer));
        Assert.DoesNotContain(logs, l => l.Contains("source=queued"));
        Assert.DoesNotContain(ChooseReturnByCountdown, logs);
    }

    [Fact]
    public void Quit_during_the_card_reveal_when_the_connection_is_gone_ends_at_once_and_sends_nothing_more()
    {
        // 保护:翻牌等待里连接已断:协调器当场 Done/Disconnected;没有选择在途,只有推进的三条,没有 1/75。
        using SettleRig rig = NewRevealRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachReveal(rig);
        rig.Port.IsDisconnected = true;
        var quit = new OnlineQuitCoordinator();

        OnlineQuitStep step = quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs);

        Assert.Equal(OnlineQuitStep.Done, step);
        Assert.Equal(OnlineQuitReason.Disconnected, quit.Reason);
        Assert.Equal(SettlementChoice.None, rig.SettleCtrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
    }

    [Fact]
    public void The_quit_snapshot_does_not_offer_return_to_town_during_the_reveal_and_does_once_it_ends()
    {
        // 保护:退出快照在翻牌等待里"返回城镇不可选、没有选择在途";翻牌等待结束(菜单就绪)后可选。
        using SettleRig rig = NewRevealRig();
        WireStandardServer(rig, onEplp: null);
        ReachReveal(rig);

        OnlineQuitSnapshot reveal = OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl);
        Assert.Equal(OnlineDungeonFlowPhase.HoldingForSettlement, reveal.DungeonPhase);
        Assert.False(reveal.ReturnToTownEnabled);
        Assert.False(reveal.SettlementChoicePending);

        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.MenuReady);
        OnlineQuitSnapshot ready = OnlineQuitSnapshot.From(rig.DungeonCtrl, rig.SettleCtrl);
        Assert.True(ready.ReturnToTownEnabled);
        Assert.False(ready.SettlementChoicePending);
    }

    [Fact]
    public void A_quit_whose_cap_is_shorter_than_the_reveal_times_out_without_ever_sending_1_75()
    {
        // 保护:协调器总上限(400 毫秒)比翻牌等待短:到点 TimedOut/Timeout,期间从没选择、没发 1/75;结算控制器还在翻牌等待里(协调器只是不再等,不动控制器)。
        using SettleRig rig = NewRevealRig();
        WireStandardServer(rig, payload => ConfirmWithNoti2(rig.Transport, payload));
        ReachReveal(rig);
        var quit = new OnlineQuitCoordinator(400);
        Assert.Equal(OnlineQuitStep.Wait, quit.Request(rig.DungeonCtrl, rig.SettleCtrl, rig.NowMs));

        List<OnlineQuitStep> steps = RunUntilTerminal(rig, quit);

        Assert.Equal(OnlineQuitStep.TimedOut, steps[steps.Count - 1]);
        Assert.Equal(OnlineQuitReason.Timeout, quit.Reason);
        Assert.Equal(OnlineSettlementPhase.RevealingCard, rig.SettleCtrl.Phase);
        Assert.Equal(SettlementChoice.None, rig.SettleCtrl.PendingChoice);
        Assert.Equal(new ushort[] { 72, 73, 74 }, SentIds(rig));
        Assert.DoesNotContain(OnlineQuitStep.ChooseReturnToTown, steps);
    }
}
