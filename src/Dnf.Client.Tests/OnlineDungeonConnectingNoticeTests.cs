using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// M-03:联网进副本、有整屏加载画面时,握手拖过了加载画面的时长就叠一条"正在连接副本…"(没有取消入口)。
/// 过场还在放的时候一律没有提示(<c>OnlineDungeonFlowGapR4OptionsTests</c> 里"加载画面期间不叠进入提示"的断言保持原样,这里只补"过场结束之后"的几种走向)。
/// 握手卡在"进入独占收包"上:场景台的假端口让这一步返回一个测试手里的任务,放行或让它失败的时刻由测试决定,不靠真实计时。
/// </summary>
public sealed class OnlineDungeonConnectingNoticeTests
{
    /// <summary>加载画面停留时长(毫秒);与副本加载画面的占位时长同量级,边界两侧各差 1 毫秒来测。</summary>
    private const double SplashMs = 2700.0;

    private static SplashScene DungeonSplash(string path) => new SplashScene(path, null, null, null, 0, 0, SplashMs);

    /// <summary>握手卡住:收包权迟迟不给;控制器取消进入时(释放、退出)任务一并取消,收尾不必空等。</summary>
    private static Func<CancellationToken, Task> Held(TaskCompletionSource gate)
    {
        return ct =>
        {
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        };
    }

    /// <summary>摆好:带加载画面的场景台、握手卡住、选择屏确认进副本(此刻在加载画面里、进入阶段)。</summary>
    private static Rig4 EnterAndHold(TaskCompletionSource gate)
    {
        var rig = new Rig4(dungeonSplash: DungeonSplash);
        ServeRoomDungeon(rig);
        rig.Port.EnterExclusiveBehavior = Held(gate);
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(GameStage.Loading, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        return rig;
    }

    /// <summary>把加载画面放到头(再多放 <paramref name="extraMs"/> 毫秒)并轮询一次控制器。</summary>
    private static void FinishSplashAndPoll(Rig4 rig, double extraMs = 0.0)
    {
        rig.Flow.Splash.Advance(SplashMs + extraMs - rig.Flow.Splash.AgeMs);
        rig.Ctrl.Poll(rig.NowMs);
    }

    /// <summary>
    /// 过场的最后 1 毫秒是分界线:放到 2699 毫秒时(差 1 毫秒到头)不管轮询多少次都没有提示;再走 1 毫秒、过场到头而握手仍在,
    /// 才出现"正在连接副本…",之后每帧还是同一条提示对象(不闪、不重复建);流程仍停在加载画面的进入阶段(没有取消的路)。
    /// </summary>
    [Fact]
    public void A_slow_handshake_shows_the_connecting_notice_only_after_the_load_screen_has_finished()
    {
        var gate = new TaskCompletionSource();
        using Rig4 rig = EnterAndHold(gate);
        Assert.Null(rig.Ctrl.ActiveNotice);

        rig.Flow.Splash.Advance(2699);
        for (int i = 0; i < 3; i++)
        {
            rig.NowMs += 20;
            rig.Ctrl.Poll(rig.NowMs);
        }
        Assert.False(rig.Flow.Splash.Finished);
        Assert.Null(rig.Ctrl.ActiveNotice);                       // 过场期间:没有提示

        rig.Flow.Splash.Advance(1);
        rig.NowMs += 20;
        rig.Ctrl.Poll(rig.NowMs);
        Assert.True(rig.Flow.Splash.Finished);
        DungeonSelectNotice notice = rig.Ctrl.ActiveNotice;
        Assert.NotNull(notice);
        Assert.Equal(DungeonSelectNoticeKind.Connecting, notice.Kind);
        Assert.Equal("正在连接副本…", notice.Message(hasFonts: true));
        Assert.Equal(ShellTone.Wait, notice.Tone);

        for (int i = 0; i < 3; i++)
        {
            rig.NowMs += 20;
            rig.Ctrl.Poll(rig.NowMs);
            Assert.Same(notice, rig.Ctrl.ActiveNotice);
        }
        Assert.Equal(GameStage.Loading, rig.Flow.Stage);
        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
    }

    /// <summary>握手终于成功:提示随即消失,流程切进副本。</summary>
    [Fact]
    public void The_connecting_notice_goes_away_when_the_handshake_finishes_and_the_dungeon_starts()
    {
        var gate = new TaskCompletionSource();
        using Rig4 rig = EnterAndHold(gate);
        FinishSplashAndPoll(rig);
        Assert.Equal(DungeonSelectNoticeKind.Connecting, rig.Ctrl.ActiveNotice?.Kind);

        gate.SetResult();                                          // 放行:假服务端按标准回包
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    /// <summary>
    /// 握手失败:提示立刻被失败提示换掉(异常 → 与既有行为一致的"断线"提示),收尾后选择屏上带着那条失败提示,控制器这边不再残留任何提示。
    /// </summary>
    [Fact]
    public void A_failed_handshake_replaces_the_connecting_notice_with_the_failure_notice()
    {
        var gate = new TaskCompletionSource();
        using Rig4 rig = EnterAndHold(gate);
        FinishSplashAndPoll(rig);
        Assert.Equal(DungeonSelectNoticeKind.Connecting, rig.Ctrl.ActiveNotice?.Kind);

        gate.SetException(new InvalidOperationException("synthetic"));
        rig.PumpControllerUntil(() => rig.Ctrl.Phase != OnlineDungeonFlowPhase.Entering);
        Assert.Equal(DungeonSelectNoticeKind.Disconnected, rig.Ctrl.ActiveNotice?.Kind);

        rig.PumpUntilIdle();
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);
        Assert.Equal(DungeonSelectNoticeKind.Disconnected, rig.Flow.Select.Notice?.Kind);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    /// <summary>
    /// 没有加载画面素材时(流程留在选择屏上标忙):没有"过场结束"这回事,不会出现"正在连接副本…",
    /// 选择屏上一直是原来的"正在请求进入联网副本…"。
    /// </summary>
    [Fact]
    public void Without_a_load_screen_no_connecting_notice_appears_and_the_select_screen_keeps_its_entering_notice()
    {
        var gate = new TaskCompletionSource();
        using var rig = new Rig4();
        ServeRoomDungeon(rig);
        rig.Port.EnterExclusiveBehavior = Held(gate);
        rig.Start();
        rig.ConfirmSelected();
        Assert.Equal(GameStage.DungeonSelect, rig.Flow.Stage);

        for (int i = 0; i < 200; i++)                              // 4 秒的逻辑时间
        {
            rig.NowMs += 20;
            rig.Flow.Select.Advance(20);
            rig.Ctrl.Poll(rig.NowMs);
        }

        Assert.Equal(OnlineDungeonFlowPhase.Entering, rig.Ctrl.Phase);
        Assert.Equal(DungeonSelectNoticeKind.Entering, rig.Flow.Select.Notice?.Kind);
        Assert.Equal(DungeonSelectNoticeKind.Entering, rig.Ctrl.ActiveNotice?.Kind);
    }
}
