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
/// 副本技能栏(I-6)的联网整局(进程内,不起 Unity):做法同 <see cref="OnlineJobCombatLoopbackTests"/>(真实的外壳、城镇、副本、结算控制器与自动机,经回环 TCP 连向假服务端,
/// 建房走生产代码 <see cref="OnlineDungeonRoomBuilder.Build"/>,开关选择函数是 <see cref="JobCombatGate.Select"/>),区别只在联网主角:带着服务端的技能数据(41 条 PvE 树的合成字节 → 适配器 → 主角进度),
/// 所以枪手的房间会话是 A 类——技能表取视图簿,底栏画两行。
/// 钉住的事:整局(杀光起始房、按服务端编号上报击杀、结算、回城)与没有技能数据的同一局(B 类)一模一样——命令序列、上报的编号、击杀数、没有失败字眼;
/// 房间会话的技能表是视图簿排的,底栏有主行与扩展行(带技能数据的会话)/没有扩展行(不带的);多房间副本(先试多房间工厂再退回单房间)也一样。
/// 数据是合成的(<see cref="DungeonSkillRig"/>:枪手形战斗数据 + 底栏图集;<see cref="DungeonSkillWorld"/>:技能目录),没有本机游戏数据。
/// </summary>
public sealed class OnlineDungeonSkillBarLoopbackTests
{
    private const int DungeonAId = 901;
    private const int TownId = 1;
    private const int AreaId = 0;
    private const int FirstMonsterServerId = 9100;
    private const int SecondMonsterServerId = 9101;

    /// <summary>整局循环的墙钟上限(毫秒)。</summary>
    private const int RunTimeoutMs = 25_000;

    // 与 OnlineDungeonSkillBarShapeTests 同一棵 PvE 树的主行与扩展行(其余槽不影响副本底栏,这里只放要紧的 12 条)
    private static readonly (int Slot, int Id, int Level)[] Tree =
    {
        (0, 169, 1), (1, 102, 17), (2, 175, 8), (3, 104, 3), (4, 190, 22), (5, 106, 12),
        (6, 121, 1), (12, 122, 2),
        (198, 111, 5), (199, 176, 14), (200, 113, 3), (201, 180, 26), (202, 115, 9), (203, 116, 20),
    };

    private static readonly int[] MainIds = { 169, 102, 175, 104, 190, 106 };
    private static readonly int[] ExtensionIds = { 111, 176, 113, 180, 115, 116 };

    private static OnlineSkillSyncData TreeData()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.Snapshot(SynthSkillWire.Body(
            SynthSkillWire.Block(45, Tree.Select(r => SynthSkillWire.Entry(r.Slot, r.Id, r.Level)).ToArray()),
            SynthSkillWire.Block(12),
            sfp2: 7,
            sfp3: 3));
        return OnlineSkillSyncAdapter.ToPlayData(snapshot);
    }

    private sealed class Harness : IDisposable
    {
        public readonly LoopbackOnlineStack Stack;
        public readonly OnlineShellHost Shell;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();
        public readonly List<int> CombatJobs = new List<int>();
        public readonly List<RoomCombatSession> Sessions = new List<RoomCombatSession>();

        public GameFlow Flow { get; private set; }
        public HeroProgress Progress { get; private set; }
        public OnlineTownController TownController { get; private set; }
        public OnlineDungeonFlowController DungeonController { get; private set; }
        public OnlineSettlementController SettlementController { get; private set; }

        private readonly DungeonSkillRig _rig;
        private readonly OnlineSkillSyncData _skills;
        private readonly string _dungeonPath;
        private readonly object _lock = new object();
        private bool _gameStarted;

        /// <param name="rig">战斗数据与底栏图集(建房的 <c>assets</c>)、技能目录(主角进度的资源)。</param>
        /// <param name="job">联网角色的职业号。</param>
        /// <param name="skills">联网主角落的服务端技能数据;null = 没有技能数据(B 类)。</param>
        /// <param name="dungeonPath">副本定义路径:缺省是没有迷宫的那个(只走单房间),<see cref="GunnerShapedFixture.MultiDungeonPath"/> 带迷宫(先试多房间工厂)。</param>
        public Harness(DungeonSkillRig rig, int job, OnlineSkillSyncData skills, string dungeonPath = null)
        {
            _rig = rig;
            _skills = skills;
            _dungeonPath = dungeonPath ?? GunnerShapedFixture.DungeonPath;
            var scenario = new FakeChannelScenario { Fault = FakeFaultMode.None, ReturnSignal = FakeReturnSignalMode.AreaPair };
            scenario.Characters[0].Job = (byte)job;
            Assert.Equal(new[] { FirstMonsterServerId, SecondMonsterServerId }, scenario.Rooms[0].MonsterServerIds);
            Stack = new LoopbackOnlineStack(scenario);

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
            var entries = new[]
            {
                new DungeonEntry(_dungeonPath, "SYN901", new DungeonCard(DungeonAId, 100, 100, 0, null, 0, 1)),
            };
            Flow = new GameFlow(returnWorld, (p, _) => throw new InvalidOperationException("offline factory forbidden"), entries);
            Flow.EnterTown("boot");

            TownController = OnlineTownController.Create(
                Shell,
                OnlineTownHostTests.BuildAtlas(),
                titles: null,
                areaSyncEnabled: true,
                log: AddLog);

            // 联网主角:资源是技能世界的合成 PVF(有职业 0、2、5 的技能目录),带上服务端的技能数据(_skills 为 null 就是没有)
            Progress = HeroProgress.CreateForOnlineHero(_rig.World.Assets, TownController.Profile, null, _skills);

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

        /// <summary>宿主 <c>BuildOnlineDungeonRoom</c> 的那几句(选职业号、调生产建房函数);房间用 <see cref="_rig"/> 的战斗数据与底栏图集造。</summary>
        private OnlineDungeonRoomBuildResult BuildRoom(OnlineDungeonRoomBuildContext context)
        {
            int combatJob = JobCombatGate.Select(true, Progress.OnlineJob);
            OnlineDungeonRoomBuildResult result = OnlineDungeonRoomBuilder.Build(
                context, _rig.Assets, Progress, 1, true, 20, AddLog, combatJob);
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
            Stack.Dispose();
        }
    }

    private static int[] ReportedKillIds(Harness h)
    {
        // 1/42 的载荷前两个字节是服务端怪物编号(小端)
        return h.Stack.ReceivedCommands
            .Where(c => c.PacketClass == PacketClass.Cmd && c.PacketId == 42)
            .Select(c => c.Payload[0] | (c.Payload[1] << 8))
            .ToArray();
    }

    private static ushort[] NonKeepAliveIds(Harness h)
    {
        return h.Stack.ReceivedCommands
            .Where(c => !(c.PacketClass == PacketClass.Cmd && c.PacketId == 0))
            .Select(c => c.PacketId)
            .ToArray();
    }

    /// <summary>整局成功:自动机成功、一局结算、回到城镇、没有失败日志与异常;命令序列与击杀上报同没有技能数据时一模一样。</summary>
    private static void AssertWholeRunSucceeded(Harness h)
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
        Assert.DoesNotContain(logs, l => l.Contains("profile=off", StringComparison.Ordinal));
        Assert.StartsWith("DNF_ONLINE result=ok stage=done elapsedMs=", online[online.Length - 1]);
        Assert.Contains("DNF_ONLINE stage=dungeon event=leave reason=ReturnReady reported=2 dropped=0 rooms=1 result=Succeeded reward=Succeeded", online);

        Assert.Equal(new ushort[] { 1, 8, 4, 15, 16, 42, 42, 49, 72, 73, 74, 75 }, NonKeepAliveIds(h));
        Assert.Equal(new[] { FirstMonsterServerId, SecondMonsterServerId }, ReportedKillIds(h).OrderBy(id => id).ToArray());
    }

    private static List<SceneSprite> Hud(RoomCombatSession s) => s.Build(0).Where(x => x.AnimationPath.StartsWith("hud-", StringComparison.Ordinal)).ToList();

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob, false)]
    [InlineData(DungeonSkillWorld.GunnerJob, true)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob, false)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob, true)]
    public void A_gunner_with_server_skills_plays_the_same_whole_run_as_one_without_and_gets_the_two_row_bar(int job, bool multiRoomDungeon)
    {
        string dungeon = multiRoomDungeon ? GunnerShapedFixture.MultiDungeonPath : null;
        using var rig = new DungeonSkillRig(job);

        // 带服务端技能数据的一局
        ushort[] commandsWith;
        int[] killsWith;
        using (var h = new Harness(rig, job, TreeData(), dungeon))
        {
            h.RunUntilFinished();

            Assert.Equal(job, h.Progress.OnlineJob);
            Assert.NotNull(h.Progress.OnlineSkillView);                                 // 前提:技能数据落在了视图上
            Assert.Equal(job, h.Progress.OnlineSkillView.Job);
            Assert.Equal(new[] { job }, h.CombatJobs);

            // 房间会话用职业档案(A 类):技能表是视图簿排的主行,杀光两只怪
            RoomCombatSession session = Assert.Single(h.Sessions);
            Assert.Equal(job, session.CombatJob);
            Assert.Equal(job, session.Skills.Job);
            Assert.Equal(MainIds, session.Skills.Slots.Select(x => x.SkillId).ToArray());
            Assert.Equal(new[] { 1, 17, 8, 3, 22, 12 }, session.Skills.Slots.Select(x => x.Level).ToArray());
            Assert.Equal(2, session.Kills);
            Assert.All(session.Monsters, m => Assert.False(m.IsAlive));

            // 底栏:主行六格(放不出来的灰)与扩展行六格,SP 取服务端的 45
            List<SceneSprite> hud = Hud(session);
            Assert.Equal(MainIds, DungeonSkillRig.Of(hud, "hud-skill").Select(DungeonSkillRig.Tag).ToArray());
            Assert.Equal(ExtensionIds, DungeonSkillRig.Of(hud, "hud-ext-skill").Select(DungeonSkillRig.Tag).ToArray());
            Assert.Equal(new[] { true, true, true }, DungeonSkillRig.Of(hud, "hud-skill").Where((x, n) => n == 1 || n == 3 || n == 5).Select(DungeonSkillRig.IsGrayIcon).ToArray());
            Assert.Equal(new[] { 64, 65 }, DungeonSkillRig.Of(hud, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());

            AssertWholeRunSucceeded(h);
            commandsWith = NonKeepAliveIds(h);
            killsWith = ReportedKillIds(h).OrderBy(id => id).ToArray();
        }

        // 同一局,但没有技能数据(B 类):底栏与技能表是 G-1 的样子,整局的命令序列与击杀上报一模一样
        using (var h = new Harness(rig, job, null, dungeon))
        {
            h.RunUntilFinished();

            Assert.Null(h.Progress.OnlineSkillView);
            RoomCombatSession session = Assert.Single(h.Sessions);
            Assert.Equal(job, session.CombatJob);
            Assert.Empty(session.Skills.Slots);
            Assert.Equal(2, session.Kills);
            Assert.DoesNotContain(Hud(session), x => x.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal));

            AssertWholeRunSucceeded(h);
            Assert.Equal(commandsWith, NonKeepAliveIds(h));
            Assert.Equal(killsWith, ReportedKillIds(h).OrderBy(id => id).ToArray());
        }
    }
}
