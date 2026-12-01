using Dnf.NetFake;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// S-3 D4:联网多房间副本里,后面的房间"规划不出出口、又不是最后一间"(规划结论是走不通或候选迷宫各说各的,且不是首领房间)。
/// 以前这样的房间照"没有出口"建下去、不放弃,主角杀光之后无处可去,整局悄悄卡到总超时;现在写一行
/// <c>DNF_NET stage=room enter status=NoExit plan=&lt;Unreachable|Ambiguous&gt; room=&lt;n&gt;</c>,
/// 以 <see cref="HostedAbort.NoExit"/> 放弃,走 S-1 现成的房间中止离开路径(发一次 1/45、等回城串、服务端回到城镇)。
/// 内存里的整局场景在 <c>OnlineDungeonRoomMultiTests</c> 末尾(要用它的私有设备);这里是判定函数的表、日志正文、枚举值,以及严格假服上的端到端。
/// </summary>
public sealed class OnlineDungeonRoomNoExitTests
{
    private const int StateTown = 3;
    private const int StateBattleField = 5;

    // ───────────────────────── 判定函数 ─────────────────────────

    // 列:规划结论;这间房的地图是不是首领图;期望"是死路"
    [Theory]
    [InlineData(HostedMazeNext.Step, false, false)]          // 往下有出口:正常
    [InlineData(HostedMazeNext.Step, true, false)]
    [InlineData(HostedMazeNext.Last, false, false)]          // 最后一间:没有出口是对的
    [InlineData(HostedMazeNext.Last, true, false)]
    [InlineData(HostedMazeNext.Unreachable, false, true)]    // 走不通:放弃
    [InlineData(HostedMazeNext.Ambiguous, false, true)]      // 候选迷宫各说各的:放弃
    [InlineData(HostedMazeNext.Unreachable, true, false)]    // 首领房间不放弃(它本来就没有往下的出口)
    [InlineData(HostedMazeNext.Ambiguous, true, false)]
    public void A_room_is_a_dead_end_only_when_the_plan_is_neither_a_step_nor_the_last_room_and_the_map_is_not_a_boss_map(
        HostedMazeNext kind, bool bossMap, bool expected)
    {
        var step = kind == HostedMazeNext.Step
            ? new HostedMazeStep(kind, GateSide.Right, 1, 0)
            : new HostedMazeStep(kind);

        Assert.Equal(expected, OnlineDungeonRoom.IsDeadEnd(step, bossMap));
    }

    [Theory]
    [InlineData(HostedMazeNext.Unreachable, 1, "enter status=NoExit plan=Unreachable room=1")]
    [InlineData(HostedMazeNext.Ambiguous, 1, "enter status=NoExit plan=Ambiguous room=1")]
    [InlineData(HostedMazeNext.Unreachable, 12, "enter status=NoExit plan=Unreachable room=12")]
    [InlineData(HostedMazeNext.Ambiguous, 3, "enter status=NoExit plan=Ambiguous room=3")]
    public void The_no_exit_log_text_names_only_the_plan_and_the_room_number(HostedMazeNext plan, int room, string expected)
    {
        Assert.Equal(expected, OnlineDungeonRoom.NoExitText(plan, room));
    }

    [Fact]
    public void NoExit_is_appended_to_the_abort_reasons_and_the_existing_values_do_not_move()
    {
        // 字面量:枚举只许追加,既有值不动(日志里写的是名字,但别的地方可能存了数)
        Assert.Equal(0, (int)HostedAbort.None);
        Assert.Equal(1, (int)HostedAbort.MoveRefused);
        Assert.Equal(2, (int)HostedAbort.MoveTimeout);
        Assert.Equal(3, (int)HostedAbort.RoomNotCleared);
        Assert.Equal(4, (int)HostedAbort.RoomMismatch);
        Assert.Equal(5, (int)HostedAbort.RoomBuild);
        Assert.Equal(6, (int)HostedAbort.CellMismatch);
        Assert.Equal(7, (int)HostedAbort.NetEnded);
        Assert.Equal(8, (int)HostedAbort.LoadTimeout);
        Assert.Equal(9, (int)HostedAbort.NoExit);
        Assert.Equal("NoExit", HostedAbort.NoExit.ToString());
    }

    // ───────────────────────── 严格假服端到端 ─────────────────────────

    private const int R = ExitBits.Right;
    private const int L = ExitBits.Left;
    private const int D = ExitBits.Down;
    private const int U = ExitBits.Up;

    /// <summary>
    /// 两个候选迷宫(3×2):都从 (0,0) 向右走到 (1,0);第二步一个向右到首领格 (2,0),一个向下到首领格 (1,1)——
    /// 起始房两边意见一致(第一步都是右出口),到了第二间房两边就各说各的(Ambiguous)。
    /// </summary>
    private static DungeonMaze[] Ambiguous()
    {
        var east = new DungeonMaze(
            "dungeon/test/east.dgn",
            cols: 3,
            rows: 2,
            exits: new[] { R, L | R, L, 0, 0, 0 },
            second: null,
            startCells: new[] { new CellRect(0, 0, 0, 0) },
            bossCells: new[] { new CellRect(2, 0, 2, 0) },
            gateSet: null);
        var south = new DungeonMaze(
            "dungeon/test/south.dgn",
            cols: 3,
            rows: 2,
            exits: new[] { R, L | D, 0, 0, U, 0 },
            second: null,
            startCells: new[] { new CellRect(0, 0, 0, 0) },
            bossCells: new[] { new CellRect(1, 1, 1, 1) },
            gateSet: null);
        return new[] { east, south };
    }

    /// <summary>离开日志行(<c>DNF_ONLINE stage=dungeon event=leave reason=… </c>)以 <c> confirmed=… belief=…</c> 收尾。</summary>
    private static void AssertLeaveLine(LeavePathRig rig, string reason, string confirmed, string belief)
    {
        string line = rig.LogLineWithPrefix("DNF_ONLINE stage=dungeon event=leave reason=" + reason + " ");
        Assert.True(line != null, "没有离开日志行(reason=" + reason + ")\n" + rig.Diagnostics());
        Assert.EndsWith(" confirmed=" + confirmed + " belief=" + belief, line, StringComparison.Ordinal);
    }

    [Fact]
    public void On_the_strict_fake_server_a_second_room_with_no_agreed_exit_ends_the_run_through_the_unified_leave_and_the_server_goes_back_to_town()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s));
        var options = new LeavePathRigOptions { MultiRoom = true, Mazes = Ambiguous, LogRoomLines = true };
        using var rig = new LeavePathRig(scenario, options);

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "第二间房没有一致的出口、中止整局并回到城镇");

        // 服务端:换房成功(5)之后,控制器发了一次 1/45,回城串到了,5 → 3
        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.False(rig.ServerConnectionClosed);

        // 宿主的日志:房间接线的 NoExit 行、统一离开的 leave 行与 fail 行
        Assert.True(rig.LogContains("DNF_NET stage=room enter status=NoExit plan=Ambiguous room=1"), rig.Diagnostics());
        Assert.True(rig.LogHasPrefix("DNF_NET stage=room abort reason=NoExit room=0 rooms=1 "), rig.Diagnostics());
        AssertLeaveLine(rig, "NoExit", "true", "in");
        Assert.True(rig.LogContains("DNF_ONLINE stage=dungeon event=fail reason=NoExit step=Combat"), rig.Diagnostics());
        Assert.False(rig.LogHasPrefix("DNF_NET stage=room enter status=Ready room=1 "), rig.Diagnostics());   // 第二间房没有建

        // 撤掉歧义的迷宫(下一局用缺省的 2×1 迷宫),再点一次进图:服务端已在城镇,1/15 被受理(3 → 5),不被状态门忽略
        options.Mazes = null;
        rig.DriveGame = false;
        if (rig.Flow.Stage == GameStage.Town)
        {
            rig.Flow.EnterSelect("gate");
        }
        rig.Flow.Select.Confirm();
        rig.PumpUntil(() => rig.InDungeon, "再点一次进图成功并进入战斗阶段");
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(2, rig.CommandCount(15));
        Assert.Equal(0, rig.Server.StrictEventCount("start_game_ignored"));
    }
}
