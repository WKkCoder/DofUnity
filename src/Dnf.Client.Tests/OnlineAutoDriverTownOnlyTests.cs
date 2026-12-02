using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2 只进城(<see cref="OnlineAutoOptions.TownOnly"/>)在驱动器(<see cref="OnlineAutoDriver"/>)里的行为:
/// 真 <see cref="OnlineShellFlow"/> + 假后端把外壳带进游戏,真 <see cref="GameFlow"/> 落在城镇;每帧的调用顺序与宿主(<c>TownDemo.PumpOnlineShell</c> + <c>StepOnlineAutoInGame</c>)一致:
/// 游戏流程停在选角阶段 → 宿主让外壳回选角 → 推外壳 → 驱动 StepShell → 游戏在场时驱动 StepGame。
/// 驱动器的时钟全由测试传入的毫秒数决定(<c>elapsedMs</c>,不读系统时钟),停留边界与等待上限都精确到毫秒。全部是合成数据。
/// </summary>
public sealed class OnlineAutoDriverTownOnlyTests
{
    private static OnlineCharacterEntry Entry(ushort uid, byte job, byte level)
    {
        return new OnlineCharacterEntry(uid, new byte[] { (byte)'H', (byte)'1' }, 0, job, 0, level, 0, 0,
            Array.Empty<OnlineCharacterEquip>(), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private sealed class TownRig
    {
        public readonly FakeOnlineBackend Backend = new FakeOnlineBackend();
        public readonly OnlineShellFlow Shell;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();
        private readonly bool _withCharacterSelectScreen;

        public GameFlow Game;
        public long Now;
        public int ReselectPumps;

        /// <summary>false = 宿主不替游戏流程把外壳带回选角(模拟宿主那一步没做)。</summary>
        public bool HostPumpsReselect = true;

        public TownRig(OnlineAutoOptions options, bool withCharacterSelectScreen = true, OnlineCharacterEntry[] roster = null)
        {
            _withCharacterSelectScreen = withCharacterSelectScreen;
            var list = new OnlineCharacterList(0, 0, 0, 0, roster ?? new[] { Entry(901, job: 0, level: 7) }, 0);
            Backend.OnConnect = (t, ct) => Task.FromResult(OnlineConnectOutcome.Ok(list));
            Backend.OnSwitch = (t, ct) => Task.FromResult(OnlineConnectOutcome.Ok(list));
            Shell = new OnlineShellFlow(Backend, new OnlineShellOptions
            {
                Configured = true,
                AutoPassPlaceholders = true,
                CharacterSelect = new OnlineCharacterSelectOptions(),
            });
            Shell.Login.Prefill("syn_user", "syn_pass");
            Driver = new OnlineAutoDriver(options, Logs.Add);
        }

        private void StartGame()
        {
            Game = NewTownGame(_withCharacterSelectScreen);
        }

        /// <summary>在驱动器的 <paramref name="elapsedMs"/> 时刻推一帧(外壳与驱动用同一个时钟)。</summary>
        public void At(long elapsedMs)
        {
            Now = elapsedMs;
            // 宿主 PumpOnlineShell 的开头:游戏流程停在选角阶段(系统菜单"回选角"或驱动器的请求)→ 外壳回选角
            if (HostPumpsReselect && Game != null && Shell.Stage == OnlineShellStage.InGame && Game.Stage == GameStage.CharacterSelect)
            {
                ReselectPumps++;
                Shell.ReturnToCharacterSelect();
            }
            Shell.Poll(Now);
            Driver.StepShell(Shell, Now);
            if (!Driver.Finished && Shell.Stage == OnlineShellStage.InGame)
            {
                if (Game == null)
                {
                    StartGame();
                }
                Driver.StepGame(Game, null, null, 16.0, Now);
                Game.Poll();
            }
        }

        public void Tick(long stepMs = 16)
        {
            At(Now + stepMs);
        }

        /// <summary>推进到外壳进了游戏、驱动已经看到第一帧城镇;<see cref="Now"/> 就是第一帧城镇的时刻。停留 0 秒的选项在这一帧里就会收场或请求回选角,所以这里不断言游戏流程还在城镇。</summary>
        public void RunToGame()
        {
            for (int i = 0; i < 400 && Game == null && !Driver.Finished; i++)
            {
                Tick();
            }
            Assert.NotNull(Game);
        }

        /// <summary>同 <see cref="RunToGame"/>,并要求这一帧之后游戏流程还停在城镇(停留不是 0 秒的用例)。</summary>
        public void RunToTown()
        {
            RunToGame();
            Assert.Equal(GameStage.Town, Game.Stage);
        }

        public int CharacterSelectEntries => Game.History.Count(e => e.To == GameStage.CharacterSelect);
    }

    /// <summary>一个已经落在城镇的游戏流程(没有进副本的理由);<paramref name="withCharacterSelectScreen"/> 为 false 时流程没有选角界面。</summary>
    private static GameFlow NewTownGame(bool withCharacterSelectScreen)
    {
        var world = new OnlineSettlementGapAKit.RecordingTownWorld(new TownPlace(1, 0), new TownPlace(1, 0));
        var entries = new[] { new DungeonEntry("dungeon/test/d1.dgn", "D1", new DungeonCard(9101, 100, 100, 0, null, 0, 1)) };
        var game = new GameFlow(
            world,
            (p, _) => throw new InvalidOperationException("没有进副本的理由"),
            entries,
            characterSelect: withCharacterSelectScreen ? () => new CharacterSelectScreen(CharacterRoster.Local(1)) : (Func<CharacterSelectScreen>)null);
        game.EnterTown("boot");
        return game;
    }

    private static OnlineAutoOptions TownOnly(int? seconds = null, bool reselect = false, int? maxLevel = null)
    {
        return new OnlineAutoOptions(townOnly: true, townSeconds: seconds, townReselect: reselect, maxLevel: maxLevel);
    }

    private static void AssertOk(TownRig rig, long atMs)
    {
        Assert.True(rig.Driver.Finished);
        Assert.True(rig.Driver.Succeeded);
        Assert.False(rig.Driver.GateRejected);
        Assert.Equal(0, rig.Driver.ExitCode);
        Assert.Equal("done", rig.Driver.Stage);
        Assert.Equal("DNF_ONLINE result=ok stage=done elapsedMs=" + atMs, rig.Driver.ResultLine);
        Assert.Equal(new[] { rig.Driver.ResultLine }, rig.Logs);
    }

    private static void AssertFailed(TownRig rig, string stage, long atMs)
    {
        Assert.True(rig.Driver.Finished);
        Assert.False(rig.Driver.Succeeded);
        Assert.Equal(1, rig.Driver.ExitCode);
        Assert.Equal(stage, rig.Driver.Stage);
        Assert.Equal("DNF_ONLINE result=fail stage=" + stage + " elapsedMs=" + atMs, rig.Driver.ResultLine);
        Assert.Equal(new[] { rig.Driver.ResultLine }, rig.Logs);
    }

    // ---------- 只进城:停留之后成功 ----------

    [Fact]
    public void Town_only_stays_the_default_three_seconds_then_succeeds_without_ever_opening_the_dungeon_select()
    {
        var rig = new TownRig(TownOnly());
        rig.RunToTown();
        long t0 = rig.Now;
        Assert.False(rig.Driver.Finished);
        Assert.Equal("town", rig.Driver.Stage);

        rig.At(t0 + 1500);
        rig.At(t0 + 2999);
        Assert.False(rig.Driver.Finished);                       // 差一毫秒

        rig.At(t0 + 3000);

        AssertOk(rig, t0 + 3000);
        Assert.Equal(GameStage.Town, rig.Game.Stage);
        Assert.Null(rig.Game.Select);
        Assert.DoesNotContain(rig.Game.History, e => e.To == GameStage.DungeonSelect);
        Assert.Equal(1, rig.Backend.SelectCalls);                // 选角只按过一次回车
        Assert.Equal(0, rig.ReselectPumps);
    }

    [Fact]
    public void The_stay_counts_from_the_first_town_frame_and_not_from_the_process_start()
    {
        var rig = new TownRig(TownOnly(seconds: 3));
        rig.Now = 40000;                                         // 登录、选服、选角、加载花了很久:驱动的时钟已经走得很远
        rig.RunToTown();
        long t0 = rig.Now;
        Assert.True(t0 >= 40000);

        rig.At(t0 + 2999);
        Assert.False(rig.Driver.Finished);                       // 从进程起算早就过了 3 秒,但从第一帧城镇起算还差一毫秒

        rig.At(t0 + 3000);
        AssertOk(rig, t0 + 3000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(300)]
    public void The_stay_is_exactly_the_requested_seconds(int seconds)
    {
        var rig = new TownRig(TownOnly(seconds: seconds));
        rig.RunToTown();
        long t0 = rig.Now;
        long stayMs = seconds * 1000L;

        if (stayMs > 0)
        {
            rig.At(t0 + stayMs - 1);
            Assert.False(rig.Driver.Finished);
        }
        rig.At(t0 + stayMs);

        AssertOk(rig, t0 + stayMs);
    }

    [Fact]
    public void A_zero_second_stay_finishes_on_the_first_town_frame()
    {
        var rig = new TownRig(TownOnly(seconds: 0));

        rig.RunToTown();

        AssertOk(rig, rig.Now);
    }

    [Fact]
    public void A_first_town_frame_at_time_zero_still_starts_the_stay_clock_and_later_frames_do_not_push_it_back()
    {
        // 起算点靠"还没起算"(-1)判断:第一帧城镇恰好在 0 毫秒也算起算,后面的帧不能再把它往后推。
        var logs = new List<string>();
        var driver = new OnlineAutoDriver(TownOnly(seconds: 3), logs.Add);
        GameFlow game = NewTownGame(withCharacterSelectScreen: true);

        driver.StepGame(game, null, null, 16.0, 0);
        driver.StepGame(game, null, null, 16.0, 1000);
        driver.StepGame(game, null, null, 16.0, 2999);
        Assert.False(driver.Finished);                           // 差一毫秒

        driver.StepGame(game, null, null, 16.0, 3000);

        Assert.True(driver.Succeeded);
        Assert.Equal("DNF_ONLINE result=ok stage=done elapsedMs=3000", driver.ResultLine);
        Assert.Equal(new[] { driver.ResultLine }, logs);
    }

    [Fact]
    public void After_the_stay_the_driver_does_nothing_more()
    {
        var rig = new TownRig(TownOnly(seconds: 1));
        rig.RunToTown();
        long t0 = rig.Now;
        rig.At(t0 + 1000);
        AssertOk(rig, t0 + 1000);

        for (int i = 1; i <= 20; i++)
        {
            rig.At(t0 + 1000 + i * 1000);
        }

        AssertOk(rig, t0 + 1000);                                // 结果行只写一次、不变
        Assert.Equal(GameStage.Town, rig.Game.Stage);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void Town_only_without_reselect_never_asks_the_flow_for_a_character_select_screen()
    {
        var rig = new TownRig(TownOnly(seconds: 0), withCharacterSelectScreen: false);   // 流程没有选角界面也不要紧:没人去要

        rig.RunToTown();

        AssertOk(rig, rig.Now);
        Assert.Equal(GameStage.Town, rig.Game.Stage);
    }

    // ---------- 只进城:没进城镇就不计时 ----------

    [Fact]
    public void Nothing_counts_before_the_game_is_entered()
    {
        var rig = new TownRig(TownOnly(seconds: 0));

        for (int i = 0; i < 40 && rig.Game == null; i++)
        {
            Assert.False(rig.Driver.Finished);                   // 外壳阶段(登录 → 选服 → 选角 → 加载)不会因为停留 0 秒就收场
            rig.Tick();
        }

        Assert.NotNull(rig.Game);
    }

    // ---------- 掉线 ----------

    [Fact]
    public void A_drop_to_the_login_page_during_the_stay_is_a_disconnect_failure()
    {
        var rig = new TownRig(TownOnly(seconds: 3));
        rig.RunToTown();
        long t0 = rig.Now;
        rig.At(t0 + 1000);
        Assert.False(rig.Driver.Finished);

        rig.Backend.RaiseDisconnected();
        rig.At(t0 + 1100);

        AssertFailed(rig, "disconnect", t0 + 1100);
        Assert.Equal(OnlineShellStage.Login, rig.Shell.Stage);
    }

    // ---------- 角色门仍然在 ----------

    [Fact]
    public void Town_only_still_applies_the_character_gate_before_the_enter_key()
    {
        var rig = new TownRig(TownOnly(maxLevel: 10), roster: new[] { Entry(901, job: 0, level: 11) });

        for (int i = 0; i < 60 && !rig.Driver.Finished; i++)
        {
            rig.Tick();
        }

        Assert.True(rig.Driver.GateRejected);
        Assert.Equal(3, rig.Driver.ExitCode);
        Assert.Equal(0, rig.Backend.SelectCalls);
        Assert.Null(rig.Game);
    }

    // ---------- 回选角 ----------

    [Fact]
    public void Reselect_asks_the_flow_for_the_character_select_once_after_the_stay_and_succeeds_when_the_shell_is_back()
    {
        var rig = new TownRig(TownOnly(seconds: 2, reselect: true));
        rig.RunToTown();
        long t0 = rig.Now;

        rig.At(t0 + 1999);
        Assert.Equal(GameStage.Town, rig.Game.Stage);            // 停留没到:还在城镇
        Assert.Equal(0, rig.CharacterSelectEntries);

        rig.At(t0 + 2000);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage); // 经"回选角"入口请求了回选角
        Assert.False(rig.Driver.Finished);                       // 还没回到选角界面:不算成功
        Assert.Equal("reselect", rig.Driver.Stage);
        Assert.Equal("online auto", rig.Game.History[^1].Reason);

        int ticks = 0;
        while (!rig.Driver.Finished && ticks++ < 400)
        {
            rig.Tick();
        }

        AssertOk(rig, rig.Now);
        Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);   // 外壳重连当前频道、取回角色表、回到了选角界面
        Assert.Equal(1, rig.ReselectPumps);
        Assert.Equal(1, rig.CharacterSelectEntries);
        Assert.Equal(2, rig.Backend.ConnectCalls + rig.Backend.SwitchCalls);   // 一次进游戏前、一次回选角
    }

    [Fact]
    public void The_second_character_select_never_submits_a_character_again()
    {
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        rig.RunToGame();

        for (int i = 0; i < 400 && !rig.Driver.Finished; i++)
        {
            rig.Tick();
        }
        for (int i = 0; i < 50; i++)
        {
            rig.Tick();                                          // 收场之后外壳一直停在选角界面,驱动器也不再碰它
        }

        Assert.True(rig.Driver.Succeeded);
        Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);
        Assert.Equal(1, rig.Backend.SelectCalls);                // 选角命令从头到尾只发过一次(第一次进游戏那一次)
        int selectAt = rig.Backend.Calls.IndexOf("select");
        Assert.True(selectAt >= 0);
        Assert.Contains(rig.Backend.Calls.Skip(selectAt + 1), c => c == "connect" || c == "switch");   // 回选角确实重连过
        Assert.DoesNotContain("select", rig.Backend.Calls.Skip(selectAt + 1));                         // 重连之后没有第二次选角
    }

    [Fact]
    public void Reselect_waits_without_resubmitting_the_channel_step_while_the_shell_reconnects()
    {
        // 回选角期间外壳会经过选频道阶段(正在重连、没有频道界面):驱动器不能把它当成"选频道卡住"而失败,也不能再提交一遍选频道。
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        var never = new TaskCompletionSource<OnlineConnectOutcome>();
        rig.RunToGame();
        rig.Backend.OnConnect = (t, ct) => never.Task;
        rig.Backend.OnSwitch = (t, ct) => never.Task;
        long requestedAt = rig.Now;

        for (int i = 0; i < 100; i++)
        {
            rig.Tick(100);                                       // 10 秒的重连,外壳停在选频道阶段
        }

        Assert.False(rig.Driver.Finished);
        Assert.Equal(OnlineShellStage.ChannelSelect, rig.Shell.Stage);
        Assert.Equal("reselect", rig.Driver.Stage);
        Assert.Equal(1, rig.ReselectPumps);
        Assert.True(rig.Now - requestedAt < OnlineAutoDriver.ReselectWaitMs);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void Reselect_that_never_arrives_fails_exactly_at_the_wait_limit_without_retrying()
    {
        var rig = new TownRig(TownOnly(seconds: 2, reselect: true)) { HostPumpsReselect = false };
        rig.RunToTown();
        long t0 = rig.Now;
        rig.At(t0 + 2000);
        long requestedAt = t0 + 2000;
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage);

        rig.At(requestedAt + 10000);
        rig.At(requestedAt + OnlineAutoDriver.ReselectWaitMs - 1);
        Assert.False(rig.Driver.Finished);                       // 差一毫秒

        rig.At(requestedAt + OnlineAutoDriver.ReselectWaitMs);

        AssertFailed(rig, "reselect", requestedAt + OnlineAutoDriver.ReselectWaitMs);
        Assert.Equal(1, rig.CharacterSelectEntries);             // 回选角只请求过一次,不重试
        Assert.Equal(0, rig.ReselectPumps);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void Reselect_whose_reconnect_never_completes_fails_at_the_same_limit()
    {
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        var never = new TaskCompletionSource<OnlineConnectOutcome>();
        rig.RunToGame();
        rig.Backend.OnConnect = (t, ct) => never.Task;
        rig.Backend.OnSwitch = (t, ct) => never.Task;
        long requestedAt = rig.Now;

        rig.Tick(OnlineAutoDriver.ReselectWaitMs - 1);
        Assert.False(rig.Driver.Finished);
        Assert.Equal(OnlineShellStage.ChannelSelect, rig.Shell.Stage);

        rig.Tick(1);

        AssertFailed(rig, "reselect", requestedAt + OnlineAutoDriver.ReselectWaitMs);
    }

    [Fact]
    public void A_drop_while_waiting_for_the_reselect_is_a_disconnect_failure()
    {
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        var never = new TaskCompletionSource<OnlineConnectOutcome>();
        rig.RunToGame();
        rig.Backend.OnConnect = (t, ct) => never.Task;
        rig.Backend.OnSwitch = (t, ct) => never.Task;
        rig.Tick(50);
        Assert.False(rig.Driver.Finished);

        rig.Backend.RaiseDisconnected();
        rig.Tick(50);
        long failedAt = rig.Now;

        Assert.True(rig.Driver.Finished);
        Assert.False(rig.Driver.Succeeded);
        Assert.Equal(1, rig.Driver.ExitCode);
        Assert.Equal("disconnect", rig.Driver.Stage);
        Assert.Equal("DNF_ONLINE result=fail stage=disconnect elapsedMs=" + failedAt, rig.Driver.ResultLine);
    }

    [Fact]
    public void A_reselect_on_a_flow_without_a_character_select_screen_fails_instead_of_throwing()
    {
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true), withCharacterSelectScreen: false);

        rig.RunToTown();

        AssertFailed(rig, "reselect", rig.Now);
        Assert.Equal(GameStage.Town, rig.Game.Stage);
        Assert.Equal(0, rig.ReselectPumps);
    }

    [Fact]
    public void A_failed_reconnect_is_reported_as_a_failure_and_never_as_a_success()
    {
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        rig.RunToGame();
        rig.Backend.OnConnect = (t, ct) => Task.FromResult(OnlineConnectOutcome.Fail(OnlineNoticeKind.NetworkError));
        rig.Backend.OnSwitch = (t, ct) => Task.FromResult(OnlineConnectOutcome.Fail(OnlineNoticeKind.NetworkError));

        for (int i = 0; i < 400 && !rig.Driver.Finished; i++)
        {
            rig.Tick();
        }

        // 回选角期间外壳报的错(这里是重连被拒)统一记在 stage=reselect 下,不是外壳当时所在的 channel
        AssertFailed(rig, "reselect", rig.Now);
        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Equal(1, rig.ReselectPumps);                      // 只请求、只推过一次回选角,失败之后不重试
    }

    // ---------- 回选角:边界与只请求一次(C8 变异自检补测) ----------

    [Fact]
    public void The_wait_limit_for_the_reselect_is_thirty_seconds()
    {
        // 别的用例都引用常量本身算边界,这里把常量的数值钉死在文档写的 30 秒上
        Assert.Equal(30000, OnlineAutoDriver.ReselectWaitMs);
    }

    [Fact]
    public void The_reselect_is_requested_only_once_even_if_the_flow_comes_back_to_town()
    {
        // 保护:回选角只请求一次、不重试——请求之后哪怕游戏流程又回到了城镇,驱动器也不会再请求第二次。
        var rig = new TownRig(TownOnly(seconds: 2, reselect: true)) { HostPumpsReselect = false };
        rig.RunToTown();
        long t0 = rig.Now;
        rig.At(t0 + 2000);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage);
        Assert.Equal(1, rig.CharacterSelectEntries);

        rig.Game.EnterTown("back");                              // 流程又回到了城镇
        rig.At(t0 + 5000);

        Assert.Equal(GameStage.Town, rig.Game.Stage);            // 停留早已过了,但没有第二次请求
        Assert.Equal(1, rig.CharacterSelectEntries);
        Assert.False(rig.Driver.Finished);
    }

    [Fact]
    public void The_stage_code_is_reselect_on_every_frame_the_flow_sits_in_the_character_select_after_the_request()
    {
        // 保护:回选角请求之后,游戏流程每次停在选角阶段的那一帧,阶段码都是 reselect——不只请求的那一帧(StepTownOnly 里写的那一次)。
        // 流程中途绕回过城镇(阶段码被城镇那一帧改成 town)再回到选角,阶段码要跟着回到 reselect;失败收场的阶段码(result=fail stage=…)读的就是它。
        var rig = new TownRig(TownOnly(seconds: 2, reselect: true)) { HostPumpsReselect = false };
        rig.RunToTown();
        long t0 = rig.Now;
        rig.At(t0 + 2000);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage);
        Assert.Equal("reselect", rig.Driver.Stage);

        rig.Game.EnterTown("back");
        rig.At(t0 + 3000);
        Assert.Equal(GameStage.Town, rig.Game.Stage);
        Assert.Equal("town", rig.Driver.Stage);

        rig.Game.EnterCharacterSelect("again");
        rig.At(t0 + 4000);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage);
        Assert.Equal("reselect", rig.Driver.Stage);
        Assert.False(rig.Driver.Finished);
    }

    [Fact]
    public void The_wait_limit_is_also_enforced_from_the_game_step_when_only_the_game_side_is_driven()
    {
        // 保护:StepShell 与 StepGame 每次进来都先查等待上限,哪一边还在被宿主调用都能到点。
        // 这里只调 StepGame(游戏流程停在选角阶段、外壳那边没人推),到点照样按失败收场。
        var rig = new TownRig(TownOnly(seconds: 2, reselect: true)) { HostPumpsReselect = false };
        rig.RunToTown();
        long requestedAt = rig.Now + 2000;
        rig.At(requestedAt);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage);

        rig.Driver.StepGame(rig.Game, null, null, 16.0, requestedAt + OnlineAutoDriver.ReselectWaitMs - 1);
        Assert.False(rig.Driver.Finished);                       // 差一毫秒
        Assert.Equal("reselect", rig.Driver.Stage);

        rig.Driver.StepGame(rig.Game, null, null, 16.0, requestedAt + OnlineAutoDriver.ReselectWaitMs);

        AssertFailed(rig, "reselect", requestedAt + OnlineAutoDriver.ReselectWaitMs);
    }

    [Fact]
    public void When_the_shell_arrives_in_the_very_step_that_hits_the_wait_limit_the_timeout_stands()
    {
        // 保护:等待上限到点的那一步,哪怕外壳恰好也回到了选角界面,收场仍是失败(结果行 fail、退出码 1)——
        // 失败收场之后不能在同一步里又被改成成功(成功收场不看"是否已收场",结果行只写一次,会留下"结果行 fail 但退出码 0"的矛盾)。
        var rig = new TownRig(TownOnly(seconds: 0, reselect: true));
        var gate = new TaskCompletionSource<OnlineConnectOutcome>();
        rig.RunToGame();
        rig.Backend.OnConnect = (t, ct) => gate.Task;
        rig.Backend.OnSwitch = (t, ct) => gate.Task;
        long requestedAt = rig.Now;

        rig.Tick(OnlineAutoDriver.ReselectWaitMs - 5000);       // 重连一直挂着,离上限还有 5 秒
        Assert.False(rig.Driver.Finished);
        Assert.Equal(OnlineShellStage.ChannelSelect, rig.Shell.Stage);

        gate.SetResult(OnlineConnectOutcome.Ok(new OnlineCharacterList(0, 0, 0, 0, new[] { Entry(901, job: 0, level: 7) }, 0)));
        long shellNow = rig.Now;
        for (int i = 0; i < 250 && rig.Shell.Stage != OnlineShellStage.CharacterSelect; i++)
        {
            shellNow += 16;
            rig.Shell.Poll(shellNow);                            // 只推外壳、不推驱动器:外壳先回到选角界面
            Thread.Sleep(2);
        }
        Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);
        Assert.True(shellNow < requestedAt + OnlineAutoDriver.ReselectWaitMs);
        Assert.False(rig.Driver.Finished);                       // 驱动器还没看到它

        rig.At(requestedAt + OnlineAutoDriver.ReselectWaitMs);   // 正好到上限的这一步,外壳已经在选角界面

        AssertFailed(rig, "reselect", requestedAt + OnlineAutoDriver.ReselectWaitMs);
    }
}
