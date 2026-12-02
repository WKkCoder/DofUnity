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
/// 神枪手线 G-1b 第 (h) 条:穿着服务端下发的武器与时装的联网枪手整局(进程内,不起 Unity)。
/// 整套搭法与 <see cref="OnlineJobCombatLoopbackTests"/> 的 <c>JobHarness</c> 一样(真实 <see cref="OnlineShellHost"/>、<see cref="OnlineTownController"/>、
/// <see cref="OnlineDungeonFlowController"/>、<see cref="OnlineSettlementController"/> 与自动机 <see cref="OnlineAutoDriver"/>,经回环 TCP 连向 <see cref="LoopbackOnlineStack"/>;
/// 建房走生产代码 <see cref="OnlineDungeonRoomBuilder.Build"/>),唯一的差别在联网主角的进度:这里用合成物品目录(<see cref="GunnerShapedFixture.BuildLookGameData"/>)造,
/// 再把"服务端下发的装备数据"(<see cref="OnlineItemSyncData"/>)应用上去。物品都是夹具里编的(编号、脚本、图片),与真实数据和真实账号无关。
/// <para>
/// 钉住的事:穿着武器与时装的联网枪手(职业 2、5),开关开着时进副本——主角外观就是服务端那一身(与城镇一侧 <see cref="AvatarSession.ForJob(DnfAssets, HeroProgress, JobLook, Func{AvatarOutfit})"/> 逐件相同),
/// 武器相关常量跟着枪走;可联网副本的整局与空手的一局完全一样:命令序列、击杀上报(按服务端怪物编号)、结算、回城,没有异常、没有失败字样;
/// 日志里多出且只多出一行 <c>DNF_ONLINE stage=dungeon event=joblook …</c>(多房间的副本也只写起始房间那一行);
/// 开关关着、或职业不是枪手系时与以前一样,没有这一行。
/// </para>
/// </summary>
public sealed class OnlineJobLookLoopbackTests
{
    private const int DungeonAId = 901;
    private const int TownId = 1;
    private const int AreaId = 0;
    private const int FirstMonsterServerId = 9100;
    private const int SecondMonsterServerId = 9101;

    /// <summary>整局循环的墙钟上限(毫秒):模拟时钟与墙钟 1:1 推进,一局两只怪几秒内能打完。</summary>
    private const int RunTimeoutMs = 25_000;

    private const string JobLookEvent = " event=joblook";

    private sealed class LookHarness : IDisposable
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
        private readonly string _dungeonPath;
        private readonly Func<GunnerShapedFixture, OnlineItemSyncData> _equipment;
        private readonly Func<GunnerShapedFixture, GameData> _gameData;
        private readonly object _lock = new object();
        private bool _gameStarted;

        /// <param name="scenario">假服剧本(角色表里的职业号在这里设)。</param>
        /// <param name="roomData">房间、角色脚本、外观与合成物品目录的合成数据(建房的 <c>assets</c>)。</param>
        /// <param name="switchOn">宿主的 <c>-dnfjobcombat</c> 开没开。</param>
        /// <param name="equipment">服务端下发的装备数据(进城后应用到联网主角);为 null 时主角什么也没穿。</param>
        /// <param name="dungeonPath">副本定义路径:默认是没有迷宫的那个(只走单房间),<see cref="GunnerShapedFixture.MultiDungeonPath"/> 带迷宫(先试多房间工厂)。</param>
        /// <param name="gameData">
        /// 合成物品目录(S-7 追加的可选参数):为 null(缺省)时用 <see cref="GunnerShapedFixture.BuildLookGameData"/>,与追加之前一字不变;
        /// 带克隆容器的整局给自己的目录(<see cref="GunnerCloneKit.BuildGameData"/>:夹具原有的物品加上容器)。
        /// </param>
        public LookHarness(
            FakeChannelScenario scenario,
            GunnerShapedFixture roomData,
            bool switchOn,
            Func<GunnerShapedFixture, OnlineItemSyncData> equipment,
            string dungeonPath = null,
            Func<GunnerShapedFixture, GameData> gameData = null)
        {
            _switchOn = switchOn;
            _equipment = equipment;
            _gameData = gameData;
            _dungeonPath = dungeonPath ?? GunnerShapedFixture.DungeonPath;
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

        /// <summary>
        /// 联网主角的进度:用合成物品目录(服务端穿着的武器与时装按编号从目录里查),先应用进城时的物品同步,再装生产路径那样的战斗用武器筛子
        /// (宿主对非鬼剑士装的筛子:枪手的枪在鬼剑士外观上画不出来,筛子拒收;这里一律拒收),最后应用服务端的装备数据。
        /// </summary>
        private HeroProgress CreateProgress(OnlineItemSyncData initialItems)
        {
            HeroProgress progress = HeroProgress.CreateOnline(_gameData != null ? _gameData(RoomData) : RoomData.BuildLookGameData(), null, TownController.Profile);
            Assert.NotNull(progress);
            if (initialItems != null)
            {
                progress.ApplyOnlineItems(initialItems);
            }
            if (progress.OnlineJob != EquipRules.SwordmanJob)
            {
                progress.RestrictCombatWeapon(_ => false);
            }
            OnlineItemSyncData worn = _equipment?.Invoke(RoomData);
            if (worn != null)
            {
                progress.ApplyOnlineItems(worn);
            }
            return progress;
        }

        private void StartInGame()
        {
            _gameStarted = true;

            var baseWorld = new OnlineSettlementGapAKit.RecordingTownWorld(new TownPlace(TownId, AreaId), new TownPlace(TownId, AreaId));
            var returnWorld = new OnlineSettlementTownWorld(baseWorld);
            // 副本定义路径指向合成数据里"不存在的副本定义":房间候选靠地图目录与副本同名的约定找到(见 GunnerShapedFixture.DungeonPath)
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

            OnlineItemSyncData initialItems = TownController.BuildInitialItemSyncData();
            Progress = CreateProgress(initialItems);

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

    // ------------------------------------------------------------------ 造数据的小工具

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

    /// <summary>老路径(没有档案)的合成数据:鬼剑士的生产路径(<see cref="DemoHero"/> 的常量)上放同一套合成数据,职业 0,演示武器也在生产代码会去找的位置上。</summary>
    private static GunnerShapedFixture DefaultRoomData()
    {
        return new GunnerShapedFixture(
            DemoHero.SwordmanChrPath, DemoHero.SwordmanJobTag, DemoHero.SwordmanEquipRoot, false,
            DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, EquipRules.SwordmanJob);
    }

    /// <summary>服务端的一份装备数据:部位 10 起的(武器)进身上装备栏(槽号就是部位),部位 0 到 9 的进时装(槽 0 到 9)。</summary>
    private static OnlineItemSyncData Sync(params GunnerShapedFixture.LookItem[] items)
    {
        var worn = new List<OnlineItemSlotEntry>();
        var avatars = new List<OnlineItemSlotEntry>();
        foreach (GunnerShapedFixture.LookItem item in items)
        {
            (item.Part >= EquipmentParts.Weapon ? worn : avatars).Add(new OnlineItemSlotEntry((ushort)item.Part, (uint)item.Code));
        }
        return new OnlineItemSyncData(
            hasGold: false,
            gold: 0,
            bagEntries: null,
            quickEntries: null,
            wornEquips: worn,
            hasBagData: false,
            hasEquipData: true,
            wornAvatars: avatars);
    }

    /// <summary>这一身:枪(两个图层、有武器命中与声音项)、帽子(两个图层)、上衣(两个图层,原位换掉默认上衣)。全都画得全。</summary>
    private static OnlineItemSyncData Dressed(GunnerShapedFixture fx) => Sync(fx.GunA, fx.CapA, fx.CoatA);

    // ------------------------------------------------------------------ 整局的断言(与 OnlineJobCombatLoopbackTests 一致)

    private static int[] ReportedKillIds(LookHarness h)
    {
        // 1/42 的载荷前两个字节是服务端怪物编号(小端)
        return h.Stack.ReceivedCommands
            .Where(c => c.PacketClass == PacketClass.Cmd && c.PacketId == 42)
            .Select(c => c.Payload[0] | (c.Payload[1] << 8))
            .ToArray();
    }

    private static ushort[] NonKeepAliveIds(LookHarness h)
    {
        return h.Stack.ReceivedCommands
            .Where(c => !(c.PacketClass == PacketClass.Cmd && c.PacketId == 0))
            .Select(c => c.PacketId)
            .ToArray();
    }

    /// <summary>整局成功:自动机成功、一局结算、回到城镇、没有失败日志与异常。</summary>
    private static void AssertSucceeded(LookHarness h)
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
    private static void AssertKillsReportedByServerId(LookHarness h)
    {
        Assert.Equal(new ushort[] { 1, 8, 4, 15, 16, 42, 42, 49, 72, 73, 74, 75 }, NonKeepAliveIds(h));
        Assert.Equal(new[] { FirstMonsterServerId, SecondMonsterServerId }, ReportedKillIds(h).OrderBy(id => id).ToArray());
    }

    private static string[] JobLookLines(LookHarness h)
    {
        return h.SnapshotLogs().Where(l => l.Contains(JobLookEvent, StringComparison.Ordinal)).ToArray();
    }

    private static string[] ItemPaths(AvatarOutfit outfit) => outfit.Items.Select(i => i.EquPath.ToLowerInvariant()).ToArray();

    private static string[] LayerPrints(AvatarOutfit outfit) => outfit.Layers.Select(l => l.Key + ":" + l.Name + ":" + l.ImagePath).ToArray();

    /// <summary>副本里主角的外观与城镇一侧给同一份进度配出来的逐件相同(皮肤、装备序列、图层序列),对账结果的内容也一样。</summary>
    private static void AssertSameLookAsTown(LookHarness h, GunnerShapedFixture data, int job, RoomCombatSession session)
    {
        AvatarSession town = AvatarSession.ForJob(data.Assets, h.Progress, JobLook.For(job));
        Assert.True(town.Ready);
        TownHero townHero = data.CreateHero();
        town.Sync(townHero);
        Assert.Equal(townHero.Outfit.SkinNumber, session.Hero.Outfit.SkinNumber);
        Assert.Equal(ItemPaths(townHero.Outfit), ItemPaths(session.Hero.Outfit));
        Assert.Equal(LayerPrints(townHero.Outfit), LayerPrints(session.Hero.Outfit));
        Assert.Equal(town.LookReport, session.JobLookReport);
    }

    /// <summary>没有穿任何服务端装备的一局:基础外观、空手(没有武器)、没有武器相关常量、日志里的那一行写"什么也没有"。</summary>
    private static void AssertBareLook(LookHarness h, int job)
    {
        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.Equal(job, session.CombatJob);
        Assert.True(session.JobLookActive);
        Assert.Null(HeroLook.WeaponPathOf(session.Hero.Outfit));
        Assert.Equal((0, -1f, true), (session.WeaponStunMs, session.WeaponDelayRate, session.HeroWeaponSound.IsEmpty));
        Assert.Equal(new[] { "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=none avatars=0 shown=0 skipped=0" }, JobLookLines(h));
    }

    /// <summary>穿着 <see cref="Dressed"/> 的一局:枪在手、帽子与上衣在身,常量跟着枪走,对账结果与日志行写"枪画出来了,两件时装都画出来了"。</summary>
    private static void AssertDressedLook(LookHarness h, GunnerShapedFixture data, int job)
    {
        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.Equal(job, session.CombatJob);
        Assert.True(session.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(data.GunA.EquPath, HeroLook.WeaponPathOf(session.Hero.Outfit)));
        string[] items = ItemPaths(session.Hero.Outfit);
        Assert.Contains(data.CapA.EquPath.ToLowerInvariant(), items);
        Assert.Contains(data.CoatA.EquPath.ToLowerInvariant(), items);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (session.WeaponStunMs, session.WeaponDelayRate));
        Assert.Equal("sw_a", session.HeroWeaponSound.SwingA);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 2, 2), session.JobLookReport);
        Assert.Equal(new[] { "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=shown avatars=2 shown=2 skipped=0" }, JobLookLines(h));
        AssertSameLookAsTown(h, data, job, session);
    }

    // ------------------------------------------------------------------ 穿着服务端装备的枪手整局,与空手的一局完全一样

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gunner_in_server_equipment_runs_the_start_room_exactly_like_the_bare_run(int job)
    {
        using GunnerShapedFixture bareData = RoomDataFor(job);
        using var bare = new LookHarness(ScenarioWithJob(job), bareData, switchOn: true, equipment: null);
        bare.RunUntilFinished();

        using GunnerShapedFixture dressedData = RoomDataFor(job);
        using var dressed = new LookHarness(ScenarioWithJob(job), dressedData, switchOn: true, equipment: Dressed);
        dressed.RunUntilFinished();

        // 两局各自:成功、按服务端编号上报击杀、命令序列一致,外观分别是"基础外观"与"服务端那一身"
        Assert.Equal(new[] { job }, bare.CombatJobs);
        Assert.Equal(new[] { job }, dressed.CombatJobs);
        AssertSucceeded(bare);
        AssertSucceeded(dressed);
        AssertKillsReportedByServerId(bare);
        AssertKillsReportedByServerId(dressed);
        AssertBareLook(bare, job);
        AssertDressedLook(dressed, dressedData, job);

        // 战斗结果:同样杀光起始房间的两只怪,每次击杀各上报一次
        RoomCombatSession bareSession = Assert.Single(bare.Sessions);
        RoomCombatSession dressedSession = Assert.Single(dressed.Sessions);
        Assert.Equal(2, bareSession.Kills);
        Assert.Equal(2, dressedSession.Kills);
        Assert.True(dressedSession.Hits >= 2);
        Assert.All(dressedSession.Monsters, m => Assert.False(m.IsAlive));
        Assert.Equal(2, dressedSession.Monsters.Count);

        // 整局的对外效果相同:同一串命令、同一批击杀编号、同一条"离开副本"日志
        Assert.Equal(NonKeepAliveIds(bare), NonKeepAliveIds(dressed));
        Assert.Equal(ReportedKillIds(bare).OrderBy(id => id), ReportedKillIds(dressed).OrderBy(id => id));
        Assert.Equal(
            bare.SnapshotLogs().Single(l => l.StartsWith("DNF_ONLINE stage=dungeon event=leave ", StringComparison.Ordinal)),
            dressed.SnapshotLogs().Single(l => l.StartsWith("DNF_ONLINE stage=dungeon event=leave ", StringComparison.Ordinal)));
        Assert.Equal(bare.Driver.CompletedSettlements, dressed.Driver.CompletedSettlements);
        Assert.Equal(bare.Flow.Stage, dressed.Flow.Stage);

        // 这一整局日志里没有失败字样(AssertSucceeded 已查过 event=fail、result=fail、Exception:),新增的那一行也不带
        Assert.DoesNotContain(dressed.SnapshotLogs(), l => l.Contains("profile=off", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gunner_in_server_equipment_gets_one_joblook_line_in_a_multi_room_dungeon_too(int job)
    {
        using GunnerShapedFixture data = RoomDataFor(job);
        using var h = new LookHarness(ScenarioWithJob(job), data, switchOn: true, equipment: Dressed, dungeonPath: GunnerShapedFixture.MultiDungeonPath);

        h.RunUntilFinished();

        // 多房间工厂先造起始房间(按档案、也穿服务端那一身),合成数据里没有出口物件的美术,退回单房间再造一次:一次建房,日志里仍然只有一行
        string[] logs = h.SnapshotLogs();
        Assert.Contains("DNF_NET stage=room align status=NoExitGate exit=Right fallback=single", logs);
        Assert.Equal(new[] { job }, h.CombatJobs);
        AssertDressedLook(h, data, job);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
    }

    // ------------------------------------------------------------------ 没有职业外观链时与以前一样:没有这一行

    [Fact]
    public void Switch_off_with_a_gunner_in_server_equipment_takes_the_old_path_without_a_joblook_line()
    {
        // 开关默认关:联网主角穿着枪也与以前一字不变(鬼剑士外观与战斗、演示武器在手),日志里没有 joblook,也没有 jobcombat 的退路行
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: false, equipment: Dressed);

        h.RunUntilFinished();

        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
    }

    [Fact]
    public void Switch_on_with_a_character_of_another_job_in_server_equipment_takes_the_old_path_without_a_joblook_line()
    {
        // 开关开着、职业是 3(不是枪手系):没有这个职业的档案,仍走老路径,也没有 joblook 行
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new LookHarness(ScenarioWithJob(3), data, switchOn: true, equipment: Dressed);

        h.RunUntilFinished();

        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
    }

    /// <summary>老路径的样子:没有职业号、会话没有档案(没有外观链)、演示武器在手,杀光两只怪,日志里没有 joblook 与 jobcombat 两种行。</summary>
    private static void AssertOldPath(LookHarness h)
    {
        Assert.Equal(new[] { JobCombatGate.None }, h.CombatJobs);
        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.Equal(JobCombatGate.None, session.CombatJob);
        Assert.False(session.JobLookActive);
        Assert.Null(session.JobLookReport);
        Assert.Null(session.JobLookLogLine);
        Assert.True(HeroLook.SameEquipPath(
            DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, HeroLook.WeaponPathOf(session.Hero.Outfit)));
        Assert.Equal(2, session.Kills);
        Assert.Empty(JobLookLines(h));
        Assert.DoesNotContain(h.SnapshotLogs(), l => l.Contains(" event=jobcombat", StringComparison.Ordinal));
        Assert.DoesNotContain(h.SnapshotLogs(), l => l.Contains("profile=off", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ S-4:没画出来的件各写一行原因(event=lookwhy),紧接在那一行 joblook 之后

    private const string LookWhyEvent = " event=lookwhy";

    private static string[] LookWhyLines(LookHarness h)
    {
        return h.SnapshotLogs().Where(l => l.Contains(LookWhyEvent, StringComparison.Ordinal)).ToArray();
    }

    /// <summary>
    /// 这一身:枪(第二层只有一帧,副本放不全)、帽子、上衣(两件都画得出来)、腰饰(只有一帧,副本放不全)、胸饰(图片不在图包里)。
    /// 时装四件(部位 0、3、6、7)里画出来两件,武器没画出来。
    /// </summary>
    private static OnlineItemSyncData PartlySkipped(GunnerShapedFixture fx) => Sync(fx.GunHalf, fx.CapA, fx.CoatA, fx.BreastNoImage, fx.WaistShort);

    private static string[] ExpectedWhyLines()
    {
        return new[]
        {
            "DNF_ONLINE stage=dungeon event=lookwhy part=6 reason=image layers=1 missing=1",
            "DNF_ONLINE stage=dungeon event=lookwhy part=7 reason=rule",
            "DNF_ONLINE stage=dungeon event=lookwhy part=weapon reason=rule",
        };
    }

    /// <summary>
    /// 一局里:joblook 那一行照旧只有一行、内容不变,紧挨着它的下面按"部位升序、武器最后"各写一行没画出来的原因,整局日志里没有别的 lookwhy 行;
    /// 整局的结果与没跳过的一局一样(成功、两次击杀按服务端编号上报、命令序列相同)。
    /// </summary>
    private static void AssertPartlySkippedLook(LookHarness h, int job)
    {
        string[] logs = h.SnapshotLogs();
        string joblook = "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=skipped avatars=4 shown=2 skipped=2";
        Assert.Equal(new[] { joblook }, JobLookLines(h));
        int at = Array.IndexOf(logs, joblook);
        Assert.True(at >= 0, string.Join(" | ", logs));
        Assert.Equal(ExpectedWhyLines(), logs.Skip(at + 1).Take(3).ToArray());
        Assert.Equal(ExpectedWhyLines(), LookWhyLines(h));

        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.True(session.JobLookActive);
        Assert.Equal(joblook, "DNF_ONLINE stage=dungeon event=joblook " + session.JobLookReport);
        Assert.Equal(ExpectedWhyLines(), session.JobLookWhyLogLines);
        Assert.Null(HeroLook.WeaponPathOf(session.Hero.Outfit));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Skipped_parts_and_the_weapon_get_one_lookwhy_line_each_right_after_the_single_joblook_line(int job)
    {
        using GunnerShapedFixture data = RoomDataFor(job);
        using var h = new LookHarness(ScenarioWithJob(job), data, switchOn: true, equipment: PartlySkipped);

        h.RunUntilFinished();

        Assert.Equal(new[] { job }, h.CombatJobs);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        AssertPartlySkippedLook(h, job);
        Assert.Equal(2, Assert.Single(h.Sessions).Kills);
    }

    [Fact]
    public void A_multi_room_dungeon_writes_the_lookwhy_lines_once_too()
    {
        using GunnerShapedFixture data = RoomDataFor(JobCombatProfile.GunnerJob);
        using var h = new LookHarness(
            ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: true, equipment: PartlySkipped, dungeonPath: GunnerShapedFixture.MultiDungeonPath);

        h.RunUntilFinished();

        // 多房间工厂先造起始房间、没有出口物件的美术退回单房间再造一次:一次建房,joblook 一行、lookwhy 三行,不重复
        Assert.Contains("DNF_NET stage=room align status=NoExitGate exit=Right fallback=single", h.SnapshotLogs());
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        AssertPartlySkippedLook(h, JobCombatProfile.GunnerJob);
    }

    [Fact]
    public void A_look_without_skips_writes_no_lookwhy_line()
    {
        using GunnerShapedFixture dressedData = RoomDataFor(JobCombatProfile.GunnerJob);
        using var dressed = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), dressedData, switchOn: true, equipment: Dressed);
        dressed.RunUntilFinished();

        using GunnerShapedFixture bareData = RoomDataFor(JobCombatProfile.GunnerJob);
        using var bare = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), bareData, switchOn: true, equipment: null);
        bare.RunUntilFinished();

        AssertSucceeded(dressed);
        AssertDressedLook(dressed, dressedData, JobCombatProfile.GunnerJob);
        Assert.Empty(LookWhyLines(dressed));
        AssertSucceeded(bare);
        AssertBareLook(bare, JobCombatProfile.GunnerJob);
        Assert.Empty(LookWhyLines(bare));
    }

    [Fact]
    public void The_old_path_writes_no_lookwhy_line_even_when_the_server_dressed_a_part_the_look_would_skip()
    {
        // 开关关着:没有外观链,没有 joblook,也没有 lookwhy,与以前一字不变
        using GunnerShapedFixture data = DefaultRoomData();
        using var h = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: false, equipment: PartlySkipped);

        h.RunUntilFinished();

        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        Assert.Empty(LookWhyLines(h));
        Assert.Empty(Assert.Single(h.Sessions).JobLookWhyLogLines);
    }

    // ------------------------------------------------------------------ S-7:克隆时装的 lookclone 行(假设 H 待真服验证),紧接在 joblook 与 lookwhy 之后

    private const string LookCloneEvent = " event=lookclone";

    private static string[] LookCloneLines(LookHarness h)
    {
        return h.SnapshotLogs().Where(l => l.Contains(LookCloneEvent, StringComparison.Ordinal)).ToArray();
    }

    /// <summary>带克隆容器的合成数据:职业档案的装备根目录下多放四个容器(只有装备类型、没有动画职业块的透明底座,见 <see cref="GunnerCloneKit"/>)。</summary>
    private static GunnerShapedFixture CloneRoomDataFor(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);
        return new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, GunnerCloneKit.Gear(profile.EquipRoot), false, job);
    }

    /// <summary>
    /// 服务端这一身(三件时装,槽号是部位):上衣容器指向上衣 <see cref="GunnerShapedFixture.CoatA"/>(副本画得出来)、
    /// 胸饰容器带一个目录里没有的号、腰饰容器指向腰饰 <see cref="GunnerShapedFixture.WaistShort"/>(只有一帧:城镇画得出来,副本动作覆盖规则放不全)。
    /// </summary>
    private static OnlineItemSyncData Cloned(GunnerShapedFixture fx)
    {
        return GunnerCloneKit.Sync(
            Array.Empty<OnlineItemSlotEntry>(),
            new[]
            {
                GunnerCloneKit.Entry(GunnerCloneKit.Coat, GunnerCloneKit.Points(fx.CoatA)),
                GunnerCloneKit.Entry(GunnerCloneKit.Breast, GunnerCloneKit.UnknownCode),
                GunnerCloneKit.Entry(GunnerCloneKit.Waist, GunnerCloneKit.Points(fx.WaistShort)),
            });
    }

    private static string[] ExpectedCloneWhyLines()
    {
        // 上衣画上了,没有它的原因;胸饰、腰饰容器自己是"没有变体"
        return new[]
        {
            "DNF_ONLINE stage=dungeon event=lookwhy part=6 reason=novariation varjobs=none",
            "DNF_ONLINE stage=dungeon event=lookwhy part=7 reason=novariation varjobs=none",
        };
    }

    private static string[] ExpectedCloneLines()
    {
        return new[]
        {
            "DNF_ONLINE stage=dungeon event=lookclone part=3 clear=used",
            "DNF_ONLINE stage=dungeon event=lookclone part=6 clear=unknown",
            "DNF_ONLINE stage=dungeon event=lookclone part=7 clear=skipped why=rule",
        };
    }

    /// <summary>
    /// 一局里:joblook 照旧只有一行(三个容器、画上一个:avatars=3 shown=1),紧挨着它的下面是 lookwhy 两行、再紧挨着 lookclone 三行(部位升序),
    /// 整局日志里没有别的 lookclone 行;画上的是上衣容器指向的那件,容器自己不在外观里。
    /// </summary>
    private static void AssertClonedLook(LookHarness h, GunnerShapedFixture data, int job)
    {
        string[] logs = h.SnapshotLogs();
        string joblook = "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=none avatars=3 shown=1 skipped=2";
        Assert.Equal(new[] { joblook }, JobLookLines(h));
        int at = Array.IndexOf(logs, joblook);
        Assert.True(at >= 0, string.Join(" | ", logs));
        Assert.Equal(ExpectedCloneWhyLines().Concat(ExpectedCloneLines()).ToArray(), logs.Skip(at + 1).Take(5).ToArray());
        Assert.Equal(ExpectedCloneLines(), LookCloneLines(h));
        Assert.Equal(ExpectedCloneWhyLines(), LookWhyLines(h));

        RoomCombatSession session = Assert.Single(h.Sessions);
        Assert.True(session.JobLookActive);
        Assert.Equal(joblook, "DNF_ONLINE stage=dungeon event=joblook " + session.JobLookReport);
        Assert.Equal(ExpectedCloneWhyLines(), session.JobLookWhyLogLines);
        Assert.Equal(ExpectedCloneLines(), session.JobLookCloneLogLines);
        string[] items = ItemPaths(session.Hero.Outfit);
        Assert.Contains(data.CoatA.EquPath.ToLowerInvariant(), items);
        Assert.DoesNotContain(items, p => p.Contains("clone", StringComparison.Ordinal));
        Assert.DoesNotContain(items, p => p.Contains(data.WaistShort.EquPath.ToLowerInvariant(), StringComparison.Ordinal));   // 腰饰在副本里被规则挡下
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_cloned_look_writes_its_lookclone_lines_right_after_the_joblook_and_lookwhy_lines(int job)
    {
        using GunnerShapedFixture data = CloneRoomDataFor(job);
        using var h = new LookHarness(ScenarioWithJob(job), data, switchOn: true, equipment: Cloned, gameData: GunnerCloneKit.BuildGameData);

        h.RunUntilFinished();

        Assert.Equal(new[] { job }, h.CombatJobs);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        AssertClonedLook(h, data, job);
        Assert.Equal(2, Assert.Single(h.Sessions).Kills);
    }

    [Fact]
    public void A_multi_room_dungeon_writes_the_lookclone_lines_once_too()
    {
        using GunnerShapedFixture data = CloneRoomDataFor(JobCombatProfile.GunnerJob);
        using var h = new LookHarness(
            ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: true, equipment: Cloned,
            dungeonPath: GunnerShapedFixture.MultiDungeonPath, gameData: GunnerCloneKit.BuildGameData);

        h.RunUntilFinished();

        // 多房间工厂先造起始房间、没有出口物件的美术退回单房间再造一次:一次建房,joblook 一行、lookwhy 两行、lookclone 三行,不重复
        Assert.Contains("DNF_NET stage=room align status=NoExitGate exit=Right fallback=single", h.SnapshotLogs());
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        AssertClonedLook(h, data, JobCombatProfile.GunnerJob);
    }

    [Fact]
    public void A_look_without_unreadable_parts_writes_no_lookclone_line()
    {
        using GunnerShapedFixture data = RoomDataFor(JobCombatProfile.GunnerJob);
        using var h = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: true, equipment: Dressed);

        h.RunUntilFinished();

        AssertSucceeded(h);
        AssertDressedLook(h, data, JobCombatProfile.GunnerJob);
        Assert.Empty(LookCloneLines(h));
        Assert.Empty(Assert.Single(h.Sessions).JobLookCloneLogLines);
    }

    [Fact]
    public void A_part_the_look_could_not_read_says_zero_without_a_number_and_a_rule_rejected_part_is_not_listed()
    {
        // PartlySkipped:胸饰的图片不在图包里(读不出来,没有清除装扮号 → zero);腰饰与枪是副本规则挡下的(读得出来,不在 lookclone 里)
        using GunnerShapedFixture data = RoomDataFor(JobCombatProfile.GunnerJob);
        using var h = new LookHarness(ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: true, equipment: PartlySkipped);

        h.RunUntilFinished();

        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        AssertPartlySkippedLook(h, JobCombatProfile.GunnerJob);        // joblook 与 lookwhy 照旧(紧接着的三行还是那三条)
        Assert.Equal(new[] { "DNF_ONLINE stage=dungeon event=lookclone part=6 clear=zero" }, LookCloneLines(h));
        Assert.Equal(LookCloneLines(h), Assert.Single(h.Sessions).JobLookCloneLogLines);
    }

    [Fact]
    public void The_old_path_writes_no_lookclone_line_even_when_the_server_sent_clone_containers()
    {
        // 开关关着:没有外观链,没有 joblook、lookwhy,也没有 lookclone,与以前一字不变(容器照样在联网主角的进度里)
        using var data = new GunnerShapedFixture(
            DemoHero.SwordmanChrPath, DemoHero.SwordmanJobTag, DemoHero.SwordmanEquipRoot, false,
            DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, GunnerCloneKit.Gear(DemoHero.SwordmanEquipRoot), false, EquipRules.SwordmanJob);
        using var h = new LookHarness(
            ScenarioWithJob(JobCombatProfile.GunnerJob), data, switchOn: false, equipment: Cloned, gameData: GunnerCloneKit.BuildGameData);

        h.RunUntilFinished();

        AssertOldPath(h);
        AssertSucceeded(h);
        AssertKillsReportedByServerId(h);
        Assert.Empty(LookWhyLines(h));
        Assert.Empty(LookCloneLines(h));
        Assert.Empty(Assert.Single(h.Sessions).JobLookCloneLogLines);
    }
}
