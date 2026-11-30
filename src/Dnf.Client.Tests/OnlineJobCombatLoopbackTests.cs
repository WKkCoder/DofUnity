using System.Diagnostics;
using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.NetFake;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// 神枪手线 G-1 第 9 步:按职业档案战斗的联网副本整局(进程内,不起 Unity):
/// 真实 <see cref="OnlineShellHost"/>、<see cref="OnlineTownController"/>、<see cref="OnlineDungeonFlowController"/>、<see cref="OnlineSettlementController"/> 与自动机 <see cref="OnlineAutoDriver"/>,
/// 经回环 TCP 连向 <see cref="LoopbackOnlineStack"/>(真加密、真信封、真目录服务);联网角色表里的职业号设成 2 或 5(<see cref="FakeChannelScenario.Characters"/> 的 <c>Job</c>,
/// 假服没有改动)。建房走生产代码 <see cref="OnlineDungeonRoomBuilder.Build"/>(宿主 <c>TownDemo.OnlineDungeon.cs</c> 调的那一个),开关选择函数是宿主 <c>JobCombatForRun</c> 用的
/// <see cref="JobCombatGate.Select"/>——宿主里这两句(取职业、传职业号)在 Unity 程序集里,这里照着写一遍,别的全是生产代码。
/// <para>
/// <b>数据是合成的</b>(<see cref="GunnerShapedFixture"/>:两段近身普攻的角色脚本、没有武器的基础外观、一个迷你怪物、一张房间地图;没有本机游戏数据,没有真实路径与数值):
/// 角色脚本、职业标签与装备根目录取自运行时的职业档案,所以数据放在生产代码会去读的位置上而测试源码里没有真名。怪物与攻击信息都是合成的,只验"流程接得上、用的是这个职业的东西"。
/// </para>
/// 钉住的事:开关开 + 联网主角是职业 2 / 5 → 房间会话用职业的角色脚本(连招两段)、没有武器、定住帧策略生效,杀光起始房、按服务端编号上报击杀、结算、回城,没有异常、没有 <c>event=fail</c>;
/// 开关开 + 职业 0、开关关 + 职业 2 → 与以前一样的老路径(没有档案、演示武器在手、没有策略)。
/// </summary>
public sealed class OnlineJobCombatLoopbackTests
{
    private const int DungeonAId = 901;
    private const int TownId = 1;
    private const int AreaId = 0;
    private const int FirstMonsterServerId = 9100;
    private const int SecondMonsterServerId = 9101;

    /// <summary>整局循环的墙钟上限(毫秒):模拟时钟与墙钟 1:1 推进,一局两只怪几秒内能打完。</summary>
    private const int RunTimeoutMs = 25_000;

    private sealed class JobHarness : IDisposable
    {
        public readonly LoopbackOnlineStack Stack;
        public readonly HostedGatedRoomFixture ProgressFixture;
        public readonly GunnerShapedFixture RoomData;
        public readonly OnlineShellHost Shell;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();

        /// <summary>每次建房时宿主选出的职业号(<see cref="JobCombatGate.None"/> = 老路径)。</summary>
        public readonly List<int> CombatJobs = new List<int>();

        /// <summary>每次建房成功造出来的房间会话。</summary>
        public readonly List<RoomCombatSession> Sessions = new List<RoomCombatSession>();

        public GameFlow Flow { get; private set; }
        public HeroProgress Progress { get; private set; }
        public OnlineTownController TownController { get; private set; }
        public OnlineDungeonFlowController DungeonController { get; private set; }
        public OnlineSettlementController SettlementController { get; private set; }

        private readonly bool _switchOn;
        private readonly object _lock = new object();
        private bool _gameStarted;

        /// <param name="scenario">假服剧本(角色表里的职业号在这里设)。</param>
        /// <param name="roomData">房间、角色脚本与外观的合成数据(建房的 <c>assets</c>)。</param>
        /// <param name="switchOn">宿主的 <c>-dnfjobcombat</c> 开没开。</param>
        public JobHarness(FakeChannelScenario scenario, GunnerShapedFixture roomData, bool switchOn)
        {
            _switchOn = switchOn;
            RoomData = roomData;
            Stack = new LoopbackOnlineStack(scenario);
            ProgressFixture = new HostedGatedRoomFixture();

            OnlineEntrySettings settings = Stack.CreateEntrySettings();
            var setup = new OnlineShellSetup(
                settings,
                OnlineShellConfigSource.LocalDev,
                null,
                Stack.ChannelPort,
                LoopbackOnlineStack.DefaultAccount,
                LoopbackOnlineStack.DefaultPassword);

            Shell = OnlineShellHost.Create(setup, art: null, log: AddLog, serverUi: false);
            Driver = new OnlineAutoDriver(
                new OnlineAutoOptions(
                    characterSlot: 0,
                    dungeonId: DungeonAId,
                    dungeonMode: 0,
                    settlementChoices: new[] { SettlementChoice.ReturnToTown }),
                AddLog);
        }

        private void AddLog(string line)
        {
            if (line == null)
            {
                return;
            }
            lock (_lock)
            {
                Logs.Add(line);
            }
        }

        public string[] SnapshotLogs()
        {
            lock (_lock)
            {
                return Logs.ToArray();
            }
        }

        public void RunUntilFinished(int timeoutMs = RunTimeoutMs)
        {
            var sw = Stopwatch.StartNew();
            long lastMs = 0;

            while (!Driver.Finished && sw.ElapsedMilliseconds < timeoutMs)
            {
                long nowMs = sw.ElapsedMilliseconds;
                double deltaMs = Math.Min(Math.Max(nowMs - lastMs, 1.0), 50.0);
                lastMs = nowMs;

                Shell.Tick(default(OnlineShellFrameInput), deltaMs, nowMs);
                Driver.StepShell(Shell.Flow, nowMs);
                if (Driver.Finished)
                {
                    break;
                }

                OnlineShellViewChange view = Shell.TakeViewChange();
                if (view == OnlineShellViewChange.StartGame && !_gameStarted)
                {
                    StartInGame();
                }

                if (Shell.InGame && Flow != null)
                {
                    TownController?.Poll(nowMs);
                    DungeonController?.Poll(nowMs);
                    SettlementController?.Poll(nowMs, deltaMs);
                    Driver.StepGame(Flow, DungeonController, SettlementController, deltaMs, nowMs);
                    if (Driver.Finished)
                    {
                        break;
                    }
                    Flow.Poll();
                }

                Thread.Sleep(5);
            }

            Assert.True(Driver.Finished,
                "整局没有在 " + timeoutMs + " 毫秒内结束(shell=" + Shell.Flow.Stage + ",game=" + (Flow?.Stage.ToString() ?? "null")
                + ",driver=" + Driver.Stage + ",日志=" + string.Join(" | ", SnapshotLogs()) + ")");
        }

        private void StartInGame()
        {
            _gameStarted = true;

            var baseWorld = new OnlineSettlementGapAKit.RecordingTownWorld(new TownPlace(TownId, AreaId), new TownPlace(TownId, AreaId));
            var returnWorld = new OnlineSettlementTownWorld(baseWorld);
            // 副本定义路径指向合成数据里"不存在的副本定义":房间候选靠地图目录与副本同名的约定找到(见 GunnerShapedFixture.DungeonPath)
            var entries = new[]
            {
                new DungeonEntry(GunnerShapedFixture.DungeonPath, "SYN901", new DungeonCard(DungeonAId, 100, 100, 0, null, 0, 1)),
            };
            Flow = new GameFlow(returnWorld, (p, _) => throw new InvalidOperationException("offline factory forbidden"), entries);
            Flow.EnterTown("boot");

            TownController = OnlineTownController.Create(
                Shell,
                OnlineTownHostTests.BuildAtlas(),
                titles: null,
                areaSyncEnabled: true,
                log: AddLog);

            OnlineItemSyncData initialItems = TownController.BuildInitialItemSyncData();
            Progress = HeroProgress.CreateForOnlineHero(ProgressFixture.Assets, TownController.Profile, initialItems);

            OnlineDungeonSelectPolicy policy = OnlineDungeonSelectPolicy.Create(
                new OnlineDungeonPermissionTable(),
                hasLocalData: _ => true,
                hasUltimate: _ => true);

            var combatOpts = new OnlineDungeonCombatOptions
            {
                PollInterval = TimeSpan.FromMilliseconds(10),
                SettlementTimeout = TimeSpan.FromMilliseconds(4000),
                GiveUpTimeout = TimeSpan.FromSeconds(3),
            };

            DungeonController = OnlineDungeonFlowController.Create(
                Shell.Session,
                Shell.DungeonPermissions,
                Flow,
                policy,
                BuildRoom,
                new OnlineDungeonFlowOptions
                {
                    CombatOptions = combatOpts,
                    ReturnDelayMs = 20,
                    TransientNoticeDurationMs = 200,
                    Log = AddLog,
                    OnDisconnected = () => Shell.Flow.NotifyDisconnected(),
                    CurrentArea = () => new TownAreaInfo(
                        TownId,
                        new TownArea(AreaId, "map/test/normal.map", TownAreaKind.Normal, Array.Empty<int>(), null, false),
                        "map/test/normal.map",
                        Array.Empty<WorldRect>(),
                        Array.Empty<TownExit>()),
                    HeroLevel = () => 15,
                    ReturnPlace = new TownPlace(TownId, AreaId),
                });

            SettlementController = new OnlineSettlementController(Flow, new OnlineSettlementOptions
            {
                GetProgress = () => Progress,
                GetSelfUniqueId = () => TownController.Profile?.ServerUniqueId,
                GetPartySlot = () => 0,
                GetCurrentTownPlace = () => Flow.Stage == GameStage.Town ? Flow.Place : null,
                ApplyReturnTarget = target => returnWorld.ArmReturn(target),
                Log = AddLog,
                OnDisconnected = () => Shell.Flow.NotifyDisconnected(),
                AdvanceReplyTimeoutMs = 1500,
                EplpReplyTimeoutMs = 1500,
                ReturnWaitTimeoutMs = 2500,
                TownReturnWaitTimeoutMs = 1500,
            });
            SettlementController.Attach(DungeonController);
        }

        /// <summary>宿主 <c>BuildOnlineDungeonRoom</c> 的那几句(选职业号、调生产建房函数),房间用 <see cref="RoomData"/> 里的合成数据造。</summary>
        private OnlineDungeonRoomBuildResult BuildRoom(OnlineDungeonRoomBuildContext context)
        {
            int combatJob = JobCombatGate.Select(_switchOn, Progress.OnlineJob);
            OnlineDungeonRoomBuildResult result = OnlineDungeonRoomBuilder.Build(
                context, RoomData.Assets, Progress, 1, true, 20, AddLog, combatJob);
            lock (_lock)
            {
                CombatJobs.Add(combatJob);
                if (result.Succeeded)
                {
                    Sessions.Add(result.Run.Room);
                }
            }
            return result;
        }

        public void Dispose()
        {
            SettlementController?.Dispose();
            DungeonController?.Dispose();
            TownController?.Dispose();
            Shell.Dispose();
            ProgressFixture.Dispose();
            Stack.Dispose();
        }
    }

    /// <summary>角色表里只有一个角色,职业号由 <paramref name="job"/> 给;默认房间两只怪(服务端编号 9100、9101)。</summary>
    private static FakeChannelScenario ScenarioWithJob(int job)
    {
        var scenario = new FakeChannelScenario { Fault = FakeFaultMode.None, ReturnSignal = FakeReturnSignalMode.AreaPair };
        scenario.Characters[0].Job = (byte)job;
        Assert.Equal(new[] { FirstMonsterServerId, SecondMonsterServerId }, scenario.Rooms[0].MonsterServerIds);
        return scenario;
    }

    /// <summary>这位职业的合成数据:角色脚本、职业标签与装备根目录是职业档案给的名字(数据放在生产代码会去读的位置上)。</summary>
    private static GunnerShapedFixture RoomDataFor(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);
        return new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, job);
    }

    /// <summary>
    /// 老路径(没有档案)的合成数据:鬼剑士的生产路径(<see cref="DemoHero"/> 的常量)上放同一套合成数据,职业 0,演示武器也在生产代码会去找的位置上
    /// (这样老路径的"没穿武器就换演示武器"能走通,与枪手路径的"没有武器"对照)。
    /// </summary>
    private static GunnerShapedFixture DefaultRoomData()
    {
        return new GunnerShapedFixture(
            DemoHero.SwordmanChrPath, DemoHero.SwordmanJobTag, DemoHero.SwordmanEquipRoot, false,
            DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, EquipRules.SwordmanJob);
    }

    private static int[] ReportedKillIds(JobHarness h)
    {
        // 1/42 的载荷前两个字节是服务端怪物编号(小端)
        return h.Stack.ReceivedCommands
            .Where(c => c.PacketClass == PacketClass.Cmd && c.PacketId == 42)
            .Select(c => c.Payload[0] | (c.Payload[1] << 8))
            .ToArray();
    }

    private static ushort[] NonKeepAliveIds(JobHarness h)
    {
        return h.Stack.ReceivedCommands
            .Where(c => !(c.PacketClass == PacketClass.Cmd && c.PacketId == 0))
            .Select(c => c.PacketId)
            .ToArray();
    }

    /// <summary>整局成功:自动机成功、一局结算、回到城镇、没有失败日志与异常。</summary>
    private static void AssertSucceeded(JobHarness h)
    {
        string[] logs = h.SnapshotLogs();
        Assert.True(h.Driver.Succeeded, "日志:" + string.Join(" | ", logs));
        Assert.Equal(0, h.Driver.ExitCode);
        Assert.Equal("done", h.Driver.Stage);
        Assert.Equal(1, h.Driver.CompletedSettlements);
        Assert.Equal(GameStage.Town, h.Flow.Stage);

        string[] online = logs.Where(l => l.StartsWith("DNF_ONLINE ", StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(online, l => l.Contains(" event=fail", StringComparison.Ordinal));
        Assert.DoesNotContain(online, l => l.Contains(" result=fail ", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Contains("Exception:", StringComparison.Ordinal));
        Assert.StartsWith("DNF_ONLINE result=ok stage=done elapsedMs=", online[online.Length - 1]);
        Assert.Contains("DNF_ONLINE stage=dungeon event=leave reason=ReturnReady reported=2 dropped=0 rooms=1 result=Succeeded reward=Succeeded", online);
    }

    /// <summary>整局的命令序列(过滤心跳):登录、选角、进图五步中的两条、两条击杀、结算四条;每条击杀的载荷是服务端怪物编号,各一次。</summary>
    private static void AssertKillsReportedByServerId(JobHarness h)
    {
        Assert.Equal(new ushort[] { 1, 8, 4, 15, 16, 42, 42, 49, 72, 73, 74, 75 }, NonKeepAliveIds(h));
        Assert.Equal(new[] { FirstMonsterServerId, SecondMonsterServerId }, ReportedKillIds(h).OrderBy(id => id).ToArray());
    }

    // ------------------------------------------------------------------ 新路径:开关开 + 联网职业 2 / 5

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Switch_on_with_a_gunner_character_clears_the_start_room_with_the_job_script_and_returns_to_town(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);
        using GunnerShapedFixture data = RoomDataFor(job);
        using var h = new JobHarness(ScenarioWithJob(job), data, switchOn: true);

        h.RunUntilFinished();

        // 联网主角的真实职业号进了等级进度;成长曲线仍是鬼剑士的(这一步不接真实成长),所以 Job 还是 0
        Assert.Equal(job, h.Progress.OnlineJob);
        Assert.Equal(0, h.Progress.Job);
        Assert.Equal(new[] { job }, h.CombatJobs);

        // 房间会话用的是这个职业的角色脚本:两段连招、定住帧策略生效、没有武器、技能表按这个职业排
        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.Equal(job, session.CombatJob);
        Assert.Equal(job, session.Character.Job);
        Assert.Equal(job, session.Skills.Job);
        Assert.Equal(2, session.Hero.AttackCount);
        Assert.Same(profile.HoldFramePolicy, session.Hero.HoldFramePolicy);
        Assert.Null(HeroLook.WeaponPathOf(session.Hero.Outfit));

        // 杀光起始房:两只怪都被打死、各上报一次(按服务端编号)
        Assert.Equal(2, session.Monsters.Count);
        Assert.Equal(2, session.Kills);
        Assert.All(session.Monsters, m => Assert.False(m.IsAlive));
        Assert.True(session.Hits >= 2);

        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);

        // 新路径没有退回老路径(退回时建房函数会写 profile=off)
        Assert.DoesNotContain(h.SnapshotLogs(), l => l.Contains("profile=off", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ 老路径:没开开关、或职业不是枪手系

    [Fact]
    public void Switch_on_with_a_swordman_character_takes_the_old_path()
    {
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new JobHarness(ScenarioWithJob(EquipRules.SwordmanJob), data, switchOn: true);

        h.RunUntilFinished();

        Assert.Equal(EquipRules.SwordmanJob, h.Progress.OnlineJob);
        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
    }

    [Fact]
    public void Switch_off_with_a_gunner_character_takes_the_old_path()
    {
        // 开关默认关:联网主角即使是枪手,宿主也与以前一字不变(鬼剑士外观与战斗);数据放在老路径会去读的位置上
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new JobHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: false);

        h.RunUntilFinished();

        Assert.Equal(JobCombatProfile.GunnerJob, h.Progress.OnlineJob);
        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
    }

    [Fact]
    public void Switch_on_with_a_character_of_another_job_takes_the_old_path()
    {
        // 开关开着、职业是 3(不是枪手系):没有这个职业的档案,仍走老路径
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new JobHarness(ScenarioWithJob(3), data, switchOn: true);

        h.RunUntilFinished();

        Assert.Equal(3, h.Progress.OnlineJob);
        AssertOldPath(h);
        AssertSucceeded(h);
    }

    /// <summary>老路径的样子:没有职业号、会话没有档案、没有定住帧策略、演示武器在手,杀光两只怪。</summary>
    private static void AssertOldPath(JobHarness h)
    {
        Assert.Equal(new[] { JobCombatGate.None }, h.CombatJobs);
        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.Equal(JobCombatGate.None, session.CombatJob);
        Assert.Null(session.Hero.HoldFramePolicy);
        Assert.True(HeroLook.SameEquipPath(
            DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, HeroLook.WeaponPathOf(session.Hero.Outfit)));
        Assert.Equal(2, session.Kills);
        Assert.DoesNotContain(h.SnapshotLogs(), l => l.Contains("profile=off", StringComparison.Ordinal));
        Assert.DoesNotContain(h.SnapshotLogs(), l => l.Contains(" event=jobcombat", StringComparison.Ordinal));
    }
}
