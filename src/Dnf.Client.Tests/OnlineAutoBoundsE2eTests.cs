using System;
using System.Collections.Generic;
using System.Linq;
using Dnf.NetFake;
using Dnf.Play;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2:无人值守的每局上限(击杀数、只清起始房、每局时限)在严格假服上的端到端测试(真回环 TCP、真外壳、真控制器、真驱动器):
/// 到点 → 统一离开入口(只发一次 1/45)→ 服务端用户状态 5 → 3 → 驱动器按预期内的结束成功收场(退出码 0、<c>DNF_ONLINE_AUTO bound=…</c> 行在结果行之前)→ 再点一次进图被受理;
/// 发了 1/45 却等不到回城串(<c>SilentCommands.Add(45)</c>)→ 关连接回登录页、驱动器按"进游戏后掉线"失败收场(退出码 1)。
/// 另外钉住:击杀上限恰好等于整局怪数时走自然通关收场(不发 1/45)、每局时限前的提示只出一次。
/// 全部放在同一个类里:同类测试在 xUnit 里串行,避免多个完整客户端栈并发拖慢慢机器。全部是合成数据。
/// </summary>
public sealed class OnlineAutoBoundsE2eTests
{
    private const int StateTown = 3;
    private const int StateBattleField = 5;

    /// <summary>起始房有 <paramref name="monsters"/> 只怪的单房间副本(假服怪表与本地合成房间同数)。</summary>
    private static FakeChannelScenario Dungeon(int monsters, Action<FakeChannelScenario> configure = null)
    {
        return LeavePathRig.StrictScenario(s =>
        {
            s.Rooms.Clear();
            s.Rooms.Add(new FakeRoomSpec
            {
                CellX = 0,
                CellY = 0,
                MapId = 905,
                MonsterServerIds = Enumerable.Range(0, monsters).Select(i => 9100 + i).ToArray(),
            });
            configure?.Invoke(s);
        });
    }

    private static void AssertLeaveLine(LeavePathRig rig, string reason, string confirmed, string belief, int? rooms = null)
    {
        string line = rig.LogLineWithPrefix("DNF_ONLINE stage=dungeon event=leave reason=" + reason + " ");
        Assert.True(line != null, "没有离开日志行 reason=" + reason + "\n" + rig.Diagnostics());
        Assert.EndsWith(" confirmed=" + confirmed + " belief=" + belief, line, StringComparison.Ordinal);
        if (rooms.HasValue)
        {
            Assert.Contains(" rooms=" + rooms.Value + " ", line, StringComparison.Ordinal);
        }
    }

    /// <summary>有界收场成功:预期内的结束。服务端回到城镇、只发过一次 1/45、驱动器成功退出码 0、bound 行在结果行之前。</summary>
    private static void AssertEndedOkBounded(LeavePathRig rig, string token)
    {
        string why = rig.Diagnostics();
        Assert.True(rig.Driver.Finished, why);
        Assert.True(rig.Driver.Succeeded, why);
        Assert.False(rig.Driver.GateRejected, why);
        Assert.Equal(0, rig.Driver.ExitCode);

        string[] logs = rig.SnapshotLogs();
        int boundAt = Array.IndexOf(logs, "DNF_ONLINE_AUTO bound=" + token);
        int resultAt = Array.FindIndex(logs, l => l.StartsWith("DNF_ONLINE result=", StringComparison.Ordinal));
        Assert.True(boundAt >= 0, "没有 bound 行\n" + why);
        Assert.True(resultAt > boundAt, "结果行应在 bound 行之后\n" + why);
        Assert.StartsWith("DNF_ONLINE result=ok stage=done elapsedMs=", logs[resultAt], StringComparison.Ordinal);
        Assert.Single(logs, l => l.StartsWith("DNF_ONLINE_AUTO bound=", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Contains("event=fail", StringComparison.Ordinal) || l.Contains("result=fail", StringComparison.Ordinal));

        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.ServerConnectionClosed);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        AssertLeaveLine(rig, token, "true", "in");
    }

    /// <summary>再点一次进图:服务端已回到城镇,第二次 1/15 必须被受理(3 → 5),没有一次被状态门忽略。</summary>
    private static void AssertCanEnterAgain(LeavePathRig rig, int expectedStartGames)
    {
        rig.DriveGame = false;
        if (rig.Flow.Stage == GameStage.Town)
        {
            rig.Flow.EnterSelect("gate");
        }
        rig.Flow.Select.Confirm();
        rig.PumpUntil(() => rig.InDungeon, "再点一次进图成功并进入战斗阶段");

        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(expectedStartGames, rig.CommandCount(15));
        Assert.Equal(0, rig.Server.StrictEventCount("start_game_ignored"));
    }

    /// <summary>离开未确认:关连接回登录页,驱动器按"进游戏后掉线"失败收场(退出码 1),不写 bound 行。</summary>
    private static void AssertEndedUnconfirmed(LeavePathRig rig, string token)
    {
        string why = rig.Diagnostics();
        Assert.True(rig.Driver.Finished, why);
        Assert.False(rig.Driver.Succeeded, why);
        Assert.Equal(1, rig.Driver.ExitCode);
        Assert.StartsWith("DNF_ONLINE result=fail stage=disconnect elapsedMs=", rig.Driver.ResultLine, StringComparison.Ordinal);
        Assert.False(rig.LogHasPrefix("DNF_ONLINE_AUTO bound="), why);
        Assert.DoesNotContain(rig.SnapshotLogs(), l => l.StartsWith("DNF_ONLINE result=ok", StringComparison.Ordinal));

        Assert.True(rig.WaitServerConnectionClosed(), why);
        Assert.Equal(OnlineShellStage.Login, rig.Shell.Flow.Stage);
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Shell.Flow.Notice.Kind);
        Assert.Equal(StateBattleField, rig.ServerState);   // 连接已销毁;真服靠断线清理,假服只留最后状态
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("fault_silenced"));
        Assert.Equal(0, rig.Flow.GiveUps);                 // 放弃回城没有被记成"已完成"
        AssertLeaveLine(rig, token, "false", "in");
    }

    // ───────────────────────── 击杀上限 ─────────────────────────

    [Fact]
    public void Kill_limit_leaves_through_the_unified_entry_and_the_run_ends_ok_and_entry_works_again()
    {
        using var rig = new LeavePathRig(Dungeon(8), new LeavePathRigOptions { KillLimit = 2 });

        rig.PumpUntil(() => rig.Driver.Finished, "到击杀上限后离开副本、回城镇、驱动器收场");

        AssertEndedOkBounded(rig, "kill-limit");
        string leave = rig.LogLineWithPrefix("DNF_ONLINE stage=dungeon event=leave reason=kill-limit ");
        Assert.Contains(" rooms=1 ", leave, StringComparison.Ordinal);
        AssertCanEnterAgain(rig, 2);
    }

    [Fact]
    public void A_kill_limit_equal_to_the_whole_dungeon_is_left_to_the_natural_clear_and_sends_no_1_45()
    {
        // 击杀上限恰好等于整局怪数:最后一只怪死去那一刻本局的通关结算随后就到,驱动器不抢在它前面发有界离开——
        // 本局按普通通关收场(结算选"返回城镇" 1/75),没有 1/45、没有 bound 行。
        using var rig = new LeavePathRig(Dungeon(2), new LeavePathRigOptions { KillLimit = 2 });

        rig.PumpUntil(() => rig.Driver.Finished, "整局打完走通关结算、回城镇、驱动器收场");

        string why = rig.Diagnostics();
        Assert.True(rig.Driver.Succeeded, why);
        Assert.Equal(0, rig.Driver.ExitCode);
        Assert.StartsWith("DNF_ONLINE result=ok stage=done elapsedMs=", rig.Driver.ResultLine, StringComparison.Ordinal);
        Assert.False(rig.LogHasPrefix("DNF_ONLINE_AUTO bound="), why);
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(0, rig.Server.StrictEventCount("give_up"));
        Assert.Equal(1, rig.CommandCount(75));            // 结算菜单里选了"返回城镇"
        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=kill-limit "), why);
    }

    [Fact]
    public void Kill_limit_whose_leave_is_never_confirmed_fails_the_driver_and_closes_the_connection()
    {
        FakeChannelScenario scenario = Dungeon(8, s => s.SilentCommands.Add(45));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { KillLimit = 2, LeaveShortWindowMs = 500 });

        rig.PumpUntil(() => rig.Driver.Finished, "1/45 无回应、等满短窗口后关连接回登录页、驱动器失败收场");

        AssertEndedUnconfirmed(rig, "kill-limit");
    }

    // ───────────────────────── 只清起始房 ─────────────────────────

    [Fact]
    public void Start_room_only_leaves_when_the_first_room_is_cleared_before_any_room_change()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, StartRoomOnly = true });

        rig.PumpUntil(() => rig.Driver.Finished, "起始房清完后离开副本、回城镇、驱动器收场");

        AssertEndedOkBounded(rig, "start-room-done");
        Assert.Equal(0, rig.CommandCount(48));             // 没有请求过换房:第二间房没进过
        AssertLeaveLine(rig, "start-room-done", "true", "in", rooms: 1);
        AssertCanEnterAgain(rig, 2);
    }

    [Fact]
    public void Start_room_only_in_a_single_room_dungeon_is_the_whole_dungeon_and_ends_naturally()
    {
        using var rig = new LeavePathRig(Dungeon(2), new LeavePathRigOptions { StartRoomOnly = true });

        rig.PumpUntil(() => rig.Driver.Finished, "单房间副本杀光走通关结算、回城镇、驱动器收场");

        string why = rig.Diagnostics();
        Assert.True(rig.Driver.Succeeded, why);
        Assert.False(rig.LogHasPrefix("DNF_ONLINE_AUTO bound="), why);
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(StateTown, rig.ServerState);
    }

    [Fact]
    public void Start_room_only_whose_leave_is_never_confirmed_fails_the_driver()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(45);
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, StartRoomOnly = true, LeaveShortWindowMs = 500 });

        rig.PumpUntil(() => rig.Driver.Finished, "1/45 无回应后驱动器失败收场");

        AssertEndedUnconfirmed(rig, "start-room-done");
    }

    // ───────────────────────── 每局时限 ─────────────────────────

    [Fact]
    public void Run_cap_leaves_through_the_unified_entry_and_the_run_ends_ok_and_entry_works_again()
    {
        // 房间里怪很多、打不完;时限(从请求进图起算)先到,控制器走统一离开入口,驱动器看到请求后冻结房间并等回城。
        using var rig = new LeavePathRig(Dungeon(20), new LeavePathRigOptions { MaxDungeonDuration = TimeSpan.FromMilliseconds(1500) });

        rig.PumpUntil(() => rig.Driver.Finished, "到每局时限后离开副本、回城镇、驱动器收场");

        AssertEndedOkBounded(rig, "run-cap");
        AssertCanEnterAgain(rig, 2);
    }

    [Fact]
    public void Run_cap_whose_leave_is_never_confirmed_fails_the_driver()
    {
        FakeChannelScenario scenario = Dungeon(20, s => s.SilentCommands.Add(45));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MaxDungeonDuration = TimeSpan.FromMilliseconds(1500), LeaveShortWindowMs = 500 });

        rig.PumpUntil(() => rig.Driver.Finished, "1/45 无回应后驱动器失败收场");

        AssertEndedUnconfirmed(rig, "run-cap");
    }

    [Fact]
    public void The_hint_before_the_run_cap_shows_exactly_once_and_the_cap_still_brings_the_hero_home()
    {
        // 时限 2.5 秒、提前量 2 秒:进图 0.5 秒后出一次"即将到点"提示(提示本身只挂 200 毫秒,之后不再重出);到点离开回城。
        // 不开自动驾驶打怪(进了战斗阶段就关掉),房间里什么都不会发生,只看控制器的时限。
        using var rig = new LeavePathRig(Dungeon(4), new LeavePathRigOptions
        {
            MaxDungeonDuration = TimeSpan.FromMilliseconds(2500),
            RunCapHintLead = TimeSpan.FromMilliseconds(2000),
        });
        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        int shown = 0;
        bool visible = false;
        var kinds = new List<DungeonSelectNoticeKind>();
        rig.PumpUntil(
            () =>
            {
                DungeonSelectNotice notice = rig.DungeonController.ActiveNotice;
                bool now = notice != null && notice.Kind == DungeonSelectNoticeKind.RunCapSoon;
                if (now && !visible)
                {
                    shown++;
                }
                visible = now;
                if (notice != null && (kinds.Count == 0 || kinds[kinds.Count - 1] != notice.Kind))
                {
                    kinds.Add(notice.Kind);
                }
                return rig.InTown && rig.Flow.GiveUps >= 1;
            },
            "到每局时限后离开副本并回到城镇");

        Assert.Equal(1, shown);
        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        AssertLeaveLine(rig, "run-cap", "true", "in");
        Assert.Equal(DungeonBound.RunCap, rig.DungeonController.LandedBound);
        Assert.Contains(DungeonSelectNoticeKind.RunCapSoon, kinds);
    }
}
