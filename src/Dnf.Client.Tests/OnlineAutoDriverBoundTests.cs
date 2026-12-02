using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2:无人值守驱动 <see cref="OnlineAutoDriver"/> 的每局上限——击杀数、只清起始房、控制器每局时限——怎么请求统一离开入口、请求之后房间冻结、
/// 确认回城按"预期内的结束"成功收场(退出码 0、<c>DNF_ONLINE_AUTO bound=…</c> 行、没有失败)、没确认就不成功。
/// 真 <see cref="GameFlow"/> + 真 <see cref="OnlineDungeonFlowController"/>(探针端口、逻辑时钟)+ 真联网房间局(<see cref="HostedRoomRun"/>)+ 真 <see cref="HostedRoomBot"/>,
/// 每帧的调用顺序与宿主(<c>TownDemo.StepFlow</c>)一致:进副本控制器 → 驱动 → 流程;没有结算控制器(这里的收场都不走结算)。全部是合成数据。
/// 判定函数的逐状态表在 <c>OnlineAutoBoundVerdictTests</c>,走真 TCP 与严格假服务端的端到端在 <c>OnlineAutoBoundsE2eTests</c>。
/// </summary>
public sealed class OnlineAutoDriverBoundTests
{
    private const long FrameMs = 20;

    private sealed class BoundRig : IDisposable
    {
        private readonly object _sync = new object();
        private readonly List<string> _lines = new List<string>();

        public Rig4 Rig { get; }
        public OnlineAutoDriver Driver { get; }

        public BoundRig(OnlineAutoOptions options, Action<OnlineDungeonFlowOptions> configure = null)
        {
            // 回城窗口按真实时间算(跑器在后台线程里计时):Rig4 缺省的 150 毫秒在满载的机器上可能还没读到回城串就到点,
            // 离开被判成"未确认"。除了"离开从未被确认"那一条(它自己传回 150 毫秒),这里的用例里服务端都立刻回城,
            // 放宽到 20 秒不改变任何断言,只去掉一个偶发的假失败。
            Rig = new Rig4(o =>
            {
                o.LeaveShortWindow = TimeSpan.FromSeconds(20);
                configure?.Invoke(o);
            });
            Driver = new OnlineAutoDriver(options, line =>
            {
                lock (_sync)
                {
                    _lines.Add(line);
                }
            });
        }

        /// <summary>驱动自己写出的日志行(按写入顺序)。</summary>
        public string[] Lines
        {
            get
            {
                lock (_sync)
                {
                    return _lines.ToArray();
                }
            }
        }

        public void Frame()
        {
            Rig.NowMs += FrameMs;
            Rig.Ctrl.Poll(Rig.NowMs);
            Driver.StepGame(Rig.Flow, Rig.Ctrl, null, FrameMs, Rig.NowMs);
            if (!Driver.Finished)
            {
                Rig.Flow.Poll();
            }
        }

        /// <summary>同 <see cref="Frame"/>,但宿主这一帧没有把进副本控制器交给驱动器(传 null):驱动器只剩自己记下的那次请求可以依据。</summary>
        public void FrameWithoutController()
        {
            Rig.NowMs += FrameMs;
            Rig.Ctrl.Poll(Rig.NowMs);
            Driver.StepGame(Rig.Flow, null, null, FrameMs, Rig.NowMs);
            if (!Driver.Finished)
            {
                Rig.Flow.Poll();
            }
        }

        public void PumpUntil(Func<bool> condition, string what, int maxFrames = 4000)
        {
            for (int i = 0; i < maxFrames; i++)
            {
                if (condition())
                {
                    return;
                }
                Frame();
                if (condition())
                {
                    return;
                }
                Thread.Sleep(2);
            }
            Assert.Fail("等待“" + what + "”超时:" + Diagnose(this));
        }

        public void Dispose()
        {
            Rig.Dispose();
        }
    }

    private static int GiveUpCommands(Rig4 rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    /// <summary>从日志行里取"离开"那一行(原因、已上报与已丢弃的击杀数、进过几间房、是否确认)。</summary>
    private static (string Reason, int Reported, int Dropped, int Rooms, string Confirmed) LeaveLine(Rig4 rig)
    {
        string line = Assert.Single(rig.Logs(), l => l.StartsWith(P + "event=leave ", StringComparison.Ordinal));
        Match m = Regex.Match(line, @"reason=(\S+) reported=(\d+) dropped=(\d+) rooms=(\d+) confirmed=(\S+) belief=(\S+)$");
        Assert.True(m.Success, line);
        return (m.Groups[1].Value, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), m.Groups[5].Value);
    }

    /// <summary>
    /// 服务端对清图"按住不发"的联网房间局:<paramref name="monsters"/> 只怪、可选的右侧出口(多房间的起始房),击杀交给 <paramref name="reportKill"/>(缺省交给联网跑器、服务端照收);
    /// 服务端表里的怪都打光了也不发清图通知——本局永远不会走到通关结算,与真实的多房间副本一样(服务端要等所有房间的怪都打完)。1/45 回标准回城串。
    /// </summary>
    private static void UseHeldClearRun(BoundRig h, int monsters, bool withExit, Func<int, bool> reportKill = null,
        Func<byte[], IEnumerable<CombatKit.ServerFrame>> onGiveUp = null)
    {
        var combatServer = new FakeCombatServer(CombatKit.Sequential(monsters)) { WithholdClear = true };
        h.Rig.Port.SetResponder((cls, id, payload) =>
        {
            CombatKit.ServerFrame[] entry = EntryReply(cls, id, DungeonAId, monsters);
            if (entry != null)
            {
                return entry;
            }
            if (cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId)
            {
                return onGiveUp != null ? onGiveUp(payload) : TownFrames();
            }
            return combatServer.Handle(cls, id, payload);
        });
        h.Rig.RoomBuilder = ctx =>
        {
            var room = new OnlineDungeonRoom(ctx.CombatRunner);
            h.Rig.LastRoom = room;
            GateSide[] gates = withExit ? new[] { GateSide.Right } : Array.Empty<GateSide>();
            HostedRoomRun made = room.CreateRun(plan => h.Rig.Fixture.Create(Templates(monsters), plan, gates));
            HostedRoomRun run = reportKill == null ? made : new HostedRoomRun(made.Room, reportKill, () => false);
            if (withExit)
            {
                run.SetExit(GateSide.Right);
            }
            return OnlineDungeonRoomBuildResult.Success(room, run);
        };
    }

    private static string Diagnose(BoundRig h)
    {
        return "flow=" + h.Rig.Flow.Stage + " phase=" + h.Rig.Ctrl.Phase + " driverStage=" + h.Driver.Stage + " finished=" + h.Driver.Finished
            + " succeeded=" + h.Driver.Succeeded + " result=" + h.Driver.ResultLine + " lines=[" + string.Join(" | ", h.Lines) + "] ctrl=[" + string.Join(" | ", h.Rig.Logs()) + "]";
    }

    private static void AssertEndedOkBounded(BoundRig h, string token)
    {
        Assert.True(h.Driver.Finished, Diagnose(h));
        Assert.True(h.Driver.Succeeded, Diagnose(h));
        Assert.False(h.Driver.GateRejected);
        Assert.Equal(0, h.Driver.ExitCode);
        Assert.StartsWith("DNF_ONLINE result=ok stage=done elapsedMs=", h.Driver.ResultLine, StringComparison.Ordinal);

        // 驱动自己只写两行,先"预期内的结束"、后结果行
        Assert.Equal(new[] { "DNF_ONLINE_AUTO bound=" + token, h.Driver.ResultLine }, h.Lines);
        Assert.DoesNotContain(h.Lines, l => l.Contains("fail", StringComparison.Ordinal));

        // 统一离开过程:一次 1/45,服务端放人,回城镇,记一次放弃、没有失败
        Assert.Equal(1, GiveUpCommands(h.Rig));
        Assert.Equal(GameStage.Town, h.Rig.Flow.Stage);
        Assert.Equal(1, h.Rig.Flow.GiveUps);
        Assert.Equal(0, h.Rig.Flow.Failures);
        Assert.Equal(0, h.Rig.Disconnects);
        Assert.Equal(OnlineDungeonFlowPhase.Idle, h.Rig.Ctrl.Phase);
        (string reason, _, _, _, string confirmed) = LeaveLine(h.Rig);
        Assert.Equal(token, reason);
        Assert.Equal("true", confirmed);
        Assert.DoesNotContain(h.Rig.Logs(), l => l.Contains("event=fail", StringComparison.Ordinal));
    }

    // ---------- 击杀上限 ----------

    [Fact]
    public void Reaching_the_kill_limit_leaves_through_the_unified_entry_and_the_run_ends_ok()
    {
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2));
        ServeRoomDungeon(h.Rig, 6, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "kill-limit");
        Assert.Equal(DungeonBound.KillLimit, h.Rig.Ctrl.LandedBound);
        (_, int reported, int dropped, int rooms, _) = LeaveLine(h.Rig);
        Assert.True(reported + dropped >= 2, "离开时的击杀数不该少于上限:" + (reported + dropped));
        Assert.True(reported + dropped < 6, "上限到了就该走,不该把整局打完:" + (reported + dropped));
        Assert.Equal(1, rooms);
    }

    [Fact]
    public void A_kill_limit_of_one_leaves_after_the_first_kill()
    {
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 1));
        ServeRoomDungeon(h.Rig, 4, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "kill-limit");
        (_, int reported, int dropped, _, _) = LeaveLine(h.Rig);
        Assert.True(reported + dropped >= 1 && reported + dropped < 4, "击杀数:" + (reported + dropped));
    }

    [Fact]
    public void The_count_is_reported_plus_dropped_so_refused_kills_still_count()
    {
        // 保护:击杀数 = 已上报 + 已丢弃(房间把击杀交出去但没被收下的也算打死了一只)。
        // 这一局的上报回调一拒一收轮着来:到上限 4 时已上报 2、已丢弃 2——只数已上报的要打到 8 只才会走,而本局一共只有 6 只。
        int calls = 0;
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 4));
        UseHeldClearRun(h, monsters: 6, withExit: false, reportKill: _ => Interlocked.Increment(ref calls) % 2 == 0);
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "kill-limit");
        (_, int reported, int dropped, _, _) = LeaveLine(h.Rig);
        Assert.True(reported >= 1 && dropped >= 1, "一拒一收:reported=" + reported + " dropped=" + dropped);
        Assert.True(reported + dropped >= 4 && reported + dropped < 6, "击杀数:" + (reported + dropped));
    }

    [Fact]
    public void The_leave_line_keeps_the_reported_and_the_dropped_kills_in_their_own_fields()
    {
        // 保护:离开行里 reported 与 dropped 各写各的(不能写反):上报回调一律拒绝时,所有击杀都算"已丢弃",已上报恒为 0。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2));
        UseHeldClearRun(h, monsters: 6, withExit: false, reportKill: _ => false);
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "kill-limit");
        (_, int reported, int dropped, _, _) = LeaveLine(h.Rig);
        Assert.Equal(0, reported);
        Assert.True(dropped >= 2 && dropped < 6, "击杀数:" + dropped);
    }

    [Fact]
    public void The_room_is_frozen_once_the_leave_is_requested()
    {
        // 保护:离开请求之后驱动器不再推进房间自动机、也不再让房间走时间——再打下去可能打完最后一间走通关、或主角倒下走失败,和在途的离开抢收场。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2));
        ServeRoomDungeon(h.Rig, 6, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");
        h.PumpUntil(() => h.Rig.Ctrl.RequestedBound != DungeonBound.None, "leave requested");
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(h.Rig.Flow.Run);
        double clock = run.ClockMs;
        int kills = run.Reported + run.Dropped;
        int steps = h.Driver.ActiveRoomBot.Steps;

        int frozenFrames = 0;
        for (int i = 0; i < 4000 && !h.Driver.Finished; i++)   // 与 PumpUntil 同一个上限:满载的机器上回城要走的几跳后台线程可能慢得多,不该由一个偏紧的圈数判失败
        {
            h.Frame();
            if (!h.Driver.Finished)
            {
                Assert.Equal(clock, run.ClockMs);
                Assert.Equal(kills, run.Reported + run.Dropped);
                Assert.Equal(steps, h.Driver.ActiveRoomBot.Steps);
                frozenFrames++;
            }
            Thread.Sleep(2);
        }

        Assert.True(h.Driver.Finished, "冻结之后应当在确认回城时成功收场");
        Assert.True(frozenFrames > 0, "请求之后到回城之间至少该有一帧被观察到");
        AssertEndedOkBounded(h, "kill-limit");
    }

    [Fact]
    public void The_drivers_own_request_keeps_the_room_frozen_even_when_the_host_passes_no_controller()
    {
        // 保护:冻结房间有两条依据——控制器说"已请求有界离开",和驱动器自己记下的那次请求。后一条不靠宿主这一帧还肯不肯把控制器交进来:
        // 驱动器自己(击杀数)请求之后,哪怕接下来的帧里控制器传 null,房间也照样冻结。
        // 服务端对 1/45 一声不吭、回城窗口是测试台缺省的 20 秒:这一段里流程一直停在副本阶段、离开一直在途,每一帧都真的走进了冻结判断。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2));
        ServeRoomDungeon(h.Rig, 6, SilentGiveUp);
        h.Rig.Flow.EnterTown("boot");
        h.PumpUntil(() => h.Rig.Ctrl.RequestedBound != DungeonBound.None, "leave requested");
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(h.Rig.Flow.Run);
        double clock = run.ClockMs;
        int kills = run.Reported + run.Dropped;
        int steps = h.Driver.ActiveRoomBot.Steps;

        for (int i = 0; i < 25; i++)
        {
            h.FrameWithoutController();
            Assert.Equal(GameStage.Dungeon, h.Rig.Flow.Stage);
            Assert.Equal(clock, run.ClockMs);
            Assert.Equal(kills, run.Reported + run.Dropped);
            Assert.Equal(steps, h.Driver.ActiveRoomBot.Steps);
        }

        Assert.False(h.Driver.Finished);
    }

    [Fact]
    public void A_limit_that_equals_the_whole_final_room_is_left_to_the_natural_ending()
    {
        // 保护:最后一间(没有下一间出口)的怪全死时,通关结算随后就到——不抢在它前面发离开。
        // 击杀上限恰好等于本局的怪数:杀光那一刻不请求有界离开(没有 1/45、没有 bound 行)。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 3));
        ServeRoomDungeon(h.Rig, 3, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");

        for (int i = 0; i < 600 && !h.Driver.Finished; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }

        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.RequestedBound);
        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.LandedBound);
        Assert.Equal(0, GiveUpCommands(h.Rig));
        Assert.DoesNotContain(h.Lines, l => l.StartsWith("DNF_ONLINE_AUTO bound=", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Rig.Logs(), l => l.Contains("reason=kill-limit", StringComparison.Ordinal));
    }

    // ---------- 只清起始房 ----------

    [Fact]
    public void Clearing_the_start_room_that_has_a_next_room_leaves_with_start_room_done()
    {
        using var h = new BoundRig(new OnlineAutoOptions(startRoomOnly: true));
        UseHeldClearRun(h, monsters: 3, withExit: true);
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "start-room-done");
        Assert.Equal(DungeonBound.StartRoomDone, h.Rig.Ctrl.LandedBound);
        (_, int reported, int dropped, int rooms, _) = LeaveLine(h.Rig);
        Assert.Equal(3, reported + dropped);   // 起始房的三只都打完才走
        Assert.Equal(1, rooms);
    }

    [Fact]
    public void Without_the_start_room_flag_a_cleared_start_room_does_not_leave()
    {
        // 保护:只清起始房是显式开关,没带就不会在起始房清完时离开(这里用一个够大的击杀上限让驱动器的上限启用但不触发)。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 9999));
        UseHeldClearRun(h, monsters: 2, withExit: true);
        h.Rig.Flow.EnterTown("boot");
        HostedRoomRun run = null;
        h.PumpUntil(() => (run = h.Rig.Flow.Run as HostedRoomRun) != null && run.RoomCleared, "start room cleared");

        for (int i = 0; i < 50 && !h.Driver.Finished; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }

        Assert.True(run.RoomCleared);
        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.RequestedBound);
        Assert.Equal(0, GiveUpCommands(h.Rig));
    }

    [Fact]
    public void A_start_room_without_a_next_room_is_the_whole_dungeon_and_ends_naturally()
    {
        // 保护:单房间副本的"起始房"就是最后一间,杀光走通关结算,不抢在前面请求有界离开。
        using var h = new BoundRig(new OnlineAutoOptions(startRoomOnly: true));
        ServeRoomDungeon(h.Rig, 2, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");

        for (int i = 0; i < 600 && !h.Driver.Finished; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }

        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.RequestedBound);
        Assert.Equal(0, GiveUpCommands(h.Rig));
        Assert.DoesNotContain(h.Lines, l => l.StartsWith("DNF_ONLINE_AUTO bound=", StringComparison.Ordinal));
    }

    [Fact]
    public void Whichever_limit_comes_first_wins()
    {
        // 保护:起始房有 6 只怪、击杀上限 2:击杀上限先到,在起始房清完之前就走(房间里还剩活怪,离开原因是 kill-limit 而不是 start-room-done)。
        // (怪挨得近,主角一下可能同时打死几只——所以起始房取 6 只,留够余量;同一帧的越界最多一帧,见报告里的已知缺口。)
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2, startRoomOnly: true));
        UseHeldClearRun(h, monsters: 6, withExit: true);
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Driver.Finished, "driver finished");

        AssertEndedOkBounded(h, "kill-limit");
        (_, int reported, int dropped, _, _) = LeaveLine(h.Rig);
        Assert.True(reported + dropped >= 2 && reported + dropped < 6, "起始房还没清完就该走:" + (reported + dropped));
    }

    // ---------- 控制器的每局时限 ----------

    [Fact]
    public void A_cap_from_the_controller_ends_the_run_ok_too_and_freezes_the_room()
    {
        // 驱动器自己没有任何上限,每局时限由控制器到点触发:驱动器看到控制器已请求有界离开就冻结房间,回城确认后按预期内的结束成功收场。
        using var h = new BoundRig(new OnlineAutoOptions(), o => o.MaxDungeonDuration = TimeSpan.FromMilliseconds(1000));
        ServeRoomDungeon(h.Rig, 12, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");
        h.PumpUntil(() => h.Rig.Ctrl.RequestedBound != DungeonBound.None || h.Driver.Finished, "cap requested");
        HostedRoomRun run = h.Rig.Flow.Run as HostedRoomRun;
        double clock = run?.ClockMs ?? 0.0;

        for (int i = 0; i < 4000 && !h.Driver.Finished; i++)   // 同上:与 PumpUntil 同一个上限
        {
            h.Frame();
            if (!h.Driver.Finished && run != null)
            {
                Assert.Equal(clock, run.ClockMs);
            }
            Thread.Sleep(2);
        }

        Assert.Equal(DungeonBound.RunCap, h.Rig.Ctrl.LandedBound);
        AssertEndedOkBounded(h, "run-cap");
    }

    // ---------- 没确认回城就不算成功 ----------

    [Fact]
    public void A_bounded_leave_that_is_never_confirmed_is_not_a_success()
    {
        // 1/45 发出去了、服务端一声不吭:控制器按"离开未确认"收场(宿主被通知会话没了,外壳回登录页,驱动器那边按"进游戏后掉线"失败收场)。
        // 这里没有外壳:驱动器不能自己报成功——没有 bound 行、没有结果行、没有 LandedBound,流程也没被记成"放弃"。
        using var h = new BoundRig(new OnlineAutoOptions(killLimit: 2), o => o.LeaveShortWindow = TimeSpan.FromMilliseconds(150));
        ServeRoomDungeon(h.Rig, 6, SilentGiveUp);
        h.Rig.Flow.EnterTown("boot");

        h.PumpUntil(() => h.Rig.Disconnects == 1, "leave unconfirmed");
        for (int i = 0; i < 50; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }

        Assert.Equal(1, GiveUpCommands(h.Rig));
        Assert.Equal(1, h.Rig.Disconnects);
        Assert.False(h.Driver.Succeeded);
        Assert.Equal(0, h.Rig.Flow.GiveUps);
        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.LandedBound);
        Assert.Equal(DungeonBound.KillLimit, h.Rig.Ctrl.RequestedBound);
        Assert.DoesNotContain(h.Lines, l => l.StartsWith("DNF_ONLINE_AUTO bound=", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Lines, l => l.Contains("result=ok", StringComparison.Ordinal));
        (_, _, _, _, string confirmed) = LeaveLine(h.Rig);
        Assert.Equal("false", confirmed);
    }

    // ---------- 默认行为 ----------

    [Fact]
    public void Without_any_bound_the_driver_never_asks_the_controller_to_leave()
    {
        using var h = new BoundRig(new OnlineAutoOptions());
        ServeRoomDungeon(h.Rig, 6, _ => TownFrames());
        h.Rig.Flow.EnterTown("boot");

        for (int i = 0; i < 300 && !h.Driver.Finished; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }

        Assert.Equal(DungeonBound.None, h.Rig.Ctrl.RequestedBound);
        Assert.Equal(0, GiveUpCommands(h.Rig));
        Assert.DoesNotContain(h.Rig.Logs(), l => l.Contains("reason=kill-limit", StringComparison.Ordinal) || l.Contains("reason=start-room-done", StringComparison.Ordinal));
    }
}
