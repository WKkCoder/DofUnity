namespace Dnf.NetFake.Tests;

/// <summary>严格模式纯规则:用户状态门与迁移表、换房判定表。期望值都是对着台账手写的字面量。</summary>
public sealed class FakeStrictRulesTests
{
    private static readonly ushort[] GatedCommands = { 15, 16, 38, 45 };
    private static readonly ushort[] UngatedCommands = { 0, 1, 4, 8, 40, 42, 48, 49, 72, 73, 74, 75, 99 };

    // —— 规则 1:状态门(E-364:1/15 只认 3;E-364、E-365:1/16 只认 5 与 13;E-420:1/38 只认 3;E-422:1/45 只认 5、0xa、0xc、0xd)——

    private static int[] AllowedStates(ushort packetId)
    {
        switch (packetId)
        {
            case 15: return new[] { 3 };
            case 16: return new[] { 5, 13 };
            case 38: return new[] { 3 };
            case 45: return new[] { 5, 10, 12, 13 };
            default: throw new ArgumentOutOfRangeException(nameof(packetId));
        }
    }

    [Fact]
    public void Gate_table_matches_the_ledger_for_every_state_from_0_to_20()
    {
        foreach (ushort packetId in GatedCommands)
        {
            int[] allowed = AllowedStates(packetId);
            for (int state = 0; state <= 20; state++)
            {
                bool expected = Array.IndexOf(allowed, state) >= 0;
                Assert.True(expected == FakeStrictRules.IsAllowed(state, packetId),
                    "命令 1/" + packetId + " 在状态 " + state + " 应当" + (expected ? "放行" : "被忽略"));
            }
        }
    }

    [Fact]
    public void Commands_outside_the_gate_table_are_allowed_in_every_state()
    {
        foreach (ushort packetId in UngatedCommands)
        {
            for (int state = 0; state <= 20; state++)
            {
                Assert.True(FakeStrictRules.IsAllowed(state, packetId), "命令 1/" + packetId + " 在状态 " + state + " 不该受门限制");
            }
        }
    }

    [Fact]
    public void Start_game_moves_town_to_battle_field_and_give_up_moves_back_to_town()
    {
        Assert.Equal(5, FakeStrictRules.NextState(3, 15));
        foreach (int state in new[] { 5, 10, 12, 13 })
        {
            Assert.Equal(3, FakeStrictRules.NextState(state, 45));
        }
    }

    [Fact]
    public void Other_commands_do_not_change_the_state()
    {
        foreach (ushort packetId in new ushort[] { 16, 38, 40, 42, 48, 49, 75, 1, 4, 8, 0 })
        {
            foreach (int state in new[] { 0, 2, 3, 5, 13 })
            {
                Assert.Equal(state, FakeStrictRules.NextState(state, packetId));
            }
        }
    }

    [Fact]
    public void Literal_constants_match_the_ledger()
    {
        Assert.Equal(43, FakeStrictRules.MoveRoomPayloadLength);
        Assert.Equal(0x31, FakeStrictRules.MaxMoveCell);
        Assert.Equal(19, FakeStrictRules.MoveRefusedPartyState);
        Assert.Equal(20, FakeStrictRules.MoveRefusedRoomNotCleared);
        Assert.Equal(1, FakeStrictRules.MoveRefusedOutOfRange);
        Assert.Equal(18, FakeStrictRules.MoveRefusedSameCell);
        Assert.Equal(21, FakeStrictRules.MoveRefusedNotAdjacent);
        Assert.Equal(3, FakeStrictRules.KeepaliveMissLimit);
        Assert.Equal(8, FakeStrictRules.KeepaliveKickReason);
        Assert.Equal(0x12, FakeStrictRules.DuplicateLoginCode);
        Assert.Equal(0x0c, FakeStrictRules.DuplicateOldReason);
        Assert.Equal(2, FakeStrictRules.DuplicateNewReason);
    }

    // —— 规则 4:换房判定(E-369、E-408)——

    // 迷宫:A(0,0) B(1,0) C(2,0) D(1,1),包围盒 3×2
    private static readonly FakeRoomSpec[] Maze =
    {
        new FakeRoomSpec { CellX = 0, CellY = 0 },
        new FakeRoomSpec { CellX = 1, CellY = 0 },
        new FakeRoomSpec { CellX = 2, CellY = 0 },
        new FakeRoomSpec { CellX = 1, CellY = 1 },
    };

    private static FakeMoveDecision Decide(
        sbyte x, sbyte y, int current = 0, int payloadLength = 48,
        bool partyActive = true, bool dungeonCleared = false, bool roomCleared = true, int width = 3, int height = 2)
    {
        return FakeStrictRules.EvaluateMove(payloadLength, x, y, partyActive, dungeonCleared, roomCleared, Maze, current, width, height);
    }

    [Fact]
    public void A_cleared_adjacent_room_is_accepted_and_names_its_index()
    {
        FakeMoveDecision d = Decide(1, 0);
        Assert.Equal(FakeMoveVerdict.Success, d.Verdict);
        Assert.Equal(1, d.TargetIndex);
        Assert.Equal(0, d.Code);

        Assert.Equal(3, Decide(1, 1, current: 1).TargetIndex);   // B 到 D(向下)
        Assert.Equal(0, Decide(0, 0, current: 1).TargetIndex);   // B 回 A(向左)
        Assert.Equal(2, Decide(2, 0, current: 1).TargetIndex);   // B 到 C(向右)
        Assert.Equal(1, Decide(1, 0, current: 3).TargetIndex);   // D 到 B(向上)
    }

    [Fact]
    public void A_payload_shorter_than_43_bytes_disconnects_and_43_is_enough()
    {
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(1, 0, payloadLength: 42).Verdict);
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(1, 0, payloadLength: 16).Verdict);
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(1, 0, payloadLength: 0).Verdict);
        Assert.Equal(FakeMoveVerdict.Success, Decide(1, 0, payloadLength: 43).Verdict);
        Assert.Equal(FakeMoveVerdict.Success, Decide(1, 0, payloadLength: 48).Verdict);
    }

    [Fact]
    public void A_target_outside_zero_to_0x31_or_not_below_the_maze_size_disconnects()
    {
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(-1, 0).Verdict);         // X 为负
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(0, -1).Verdict);         // Y 为负
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(3, 0).Verdict);          // X 等于迷宫宽
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(0, 2).Verdict);          // Y 等于迷宫高
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(100, 0).Verdict);        // 远超
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(0x32, 0, width: 100, height: 100).Verdict);   // 迷宫够大,但超过 0x31
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(0, 0x32, width: 100, height: 100).Verdict);
        // 0x31 本身在范围内:迷宫够大时越过断线检查,落在没有房间的格子上回 1
        FakeMoveDecision edge = Decide(0x31, 0, width: 100, height: 100);
        Assert.Equal(FakeMoveVerdict.Reject, edge.Verdict);
        Assert.Equal(1, edge.Code);
    }

    [Fact]
    public void Disconnect_checks_come_before_the_party_state_check()
    {
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(5, 5, partyActive: false).Verdict);
        Assert.Equal(FakeMoveVerdict.Disconnect, Decide(1, 0, payloadLength: 14, partyActive: false).Verdict);
    }

    [Fact]
    public void A_party_that_is_not_in_a_dungeon_or_a_cleared_dungeon_is_refused_with_19()
    {
        FakeMoveDecision notActive = Decide(1, 0, partyActive: false);
        Assert.Equal(FakeMoveVerdict.Reject, notActive.Verdict);
        Assert.Equal(19, notActive.Code);

        FakeMoveDecision cleared = Decide(1, 0, dungeonCleared: true);
        Assert.Equal(FakeMoveVerdict.Reject, cleared.Verdict);
        Assert.Equal(19, cleared.Code);
    }

    [Fact]
    public void A_room_that_still_has_monsters_is_refused_with_20_before_anything_else_about_the_target()
    {
        FakeMoveDecision d = Decide(1, 0, roomCleared: false);
        Assert.Equal(FakeMoveVerdict.Reject, d.Verdict);
        Assert.Equal(20, d.Code);

        // 目标是本格(18)、没有房间的格(1)、不相邻的格(21)时,也先回 20
        Assert.Equal(20, Decide(0, 0, roomCleared: false).Code);
        Assert.Equal(20, Decide(0, 1, roomCleared: false).Code);
        Assert.Equal(20, Decide(2, 0, roomCleared: false).Code);
        // 19 排在 20 之前
        Assert.Equal(19, Decide(1, 0, roomCleared: false, partyActive: false).Code);
    }

    [Fact]
    public void A_cell_without_a_room_is_refused_with_1_before_the_same_cell_and_adjacency_checks()
    {
        FakeMoveDecision hole = Decide(0, 1);   // A 的正下方,包围盒之内但没有房间
        Assert.Equal(FakeMoveVerdict.Reject, hole.Verdict);
        Assert.Equal(1, hole.Code);
        Assert.Equal(1, Decide(2, 1).Code);     // 离 A 很远的空格:先认"没有房间"
    }

    [Fact]
    public void The_current_cell_is_refused_with_18()
    {
        FakeMoveDecision d = Decide(0, 0);
        Assert.Equal(FakeMoveVerdict.Reject, d.Verdict);
        Assert.Equal(18, d.Code);
        Assert.Equal(18, Decide(1, 1, current: 3).Code);
    }

    [Fact]
    public void A_room_that_is_not_up_down_left_or_right_of_the_current_one_is_refused_with_21()
    {
        FakeMoveDecision far = Decide(2, 0);   // A 到 C:隔了一格
        Assert.Equal(FakeMoveVerdict.Reject, far.Verdict);
        Assert.Equal(21, far.Code);
        Assert.Equal(21, Decide(1, 1).Code);   // A 到 D:斜对角
        Assert.Equal(21, Decide(0, 0, current: 2).Code);
    }
}
