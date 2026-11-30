using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 4:1/48 换房。拒绝码 19(队伍状态不对或已通关)、20(当前房没清)、1(目标格不是房间)、18(已在目标格)、21(不是上下左右相邻);
/// 载荷不足 43 字节、目标格出 0..0x31 或不小于迷宫宽高则断线(0/199);放行时没有 48 回包,只推新房间的起始地图通知。依据 E-369、E-408。
/// 房间摆法(<see cref="StrictRig.UseGridMaze"/>):A(0,0) B(1,0) D(1,1) C(2,0)(剧本顺序,C 是最后一间),迷宫 3×2;(0,1) 与 (2,1) 是空格。
/// </summary>
public sealed class StrictMoveRoomServerTests
{
    private static readonly int[] MobsA = { 9100, 9101 };
    private static readonly int[] MobsB = { 9200, 9201 };

    /// <summary>进副本并清掉 A 房(没有清图通知:A 不是最后一间)。</summary>
    private static async Task<FakeProtocolClient> InGridAAsync(StrictRig rig, bool clearRoomA = true)
    {
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);
        if (clearRoomA)
        {
            await rig.KillAllAsync(client, MobsA);
        }
        return client;
    }

    private static byte[] LastReplyPayload(FakeProtocolClient client)
    {
        return client.FramesOf(PacketClass.Cmd, 48).Last().Payload;
    }

    private static async Task AssertRefusedAsync(StrictRig rig, FakeProtocolClient client, sbyte x, sbyte y, byte expectedCode)
    {
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(x, y), 1);

        byte[] payload = LastReplyPayload(client);
        Assert.Equal(0, payload[0]);
        Assert.Equal(expectedCode, payload[1]);
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_refused_" + expectedCode));
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.False(rig.Server.IsConnectionClosed(0));
    }

    [Fact]
    public async Task Moving_to_an_adjacent_cleared_room_succeeds_with_no_48_reply_and_only_the_start_map_notice()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);
        Assert.Single(client.FramesOf(PacketClass.Noti, 29));   // 开局那一次

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        Assert.Empty(client.FramesOf(PacketClass.Cmd, 48));
        Assert.Equal(2, client.FramesOf(PacketClass.Noti, 29).Count);
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_ok"));
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task The_new_room_start_map_notice_names_the_new_room()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        DecodedFrame startMap = client.FramesOf(PacketClass.Noti, 29).Last();
        Assert.True(StartMapParser.TryParse(startMap.Payload, out StartMapNotice notice));
        Assert.Equal(1, notice.CellX);
        Assert.Equal(0, notice.CellY);
        Assert.Equal((ushort?)906, notice.MapId);
    }

    [Fact]
    public async Task A_second_move_to_the_room_after_that_works_too_and_a_room_can_be_left_through_any_open_side()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);     // A -> B
        await rig.KillAllAsync(client, MobsB);

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 1), 1);     // B -> D(向下)
        Assert.Equal(2, rig.Server.StrictEventCount("move_room_ok"));
        await client.SendAndWaitAsync(42, OnlineCombatPayloads.BuildKill(9400), 1);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);     // D -> B(向上,B 已清过)
        Assert.Equal(3, rig.Server.StrictEventCount("move_room_ok"));
    }

    [Fact]
    public async Task Leaving_a_room_that_is_not_cleared_is_refused_with_20()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig, clearRoomA: false);

        await AssertRefusedAsync(rig, client, 1, 0, 20);
    }

    [Fact]
    public async Task Moving_to_the_cell_you_are_already_in_is_refused_with_18()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        await AssertRefusedAsync(rig, client, 0, 0, 18);
    }

    [Fact]
    public async Task Moving_to_a_cell_with_no_room_inside_the_maze_is_refused_with_1()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        await AssertRefusedAsync(rig, client, 0, 1, 1);    // 迷宫内的空格
    }

    [Fact]
    public async Task Moving_to_a_room_that_is_not_up_down_left_or_right_of_the_current_one_is_refused_with_21()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        await AssertRefusedAsync(rig, client, 2, 0, 21);   // 隔一间
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 1), 1);   // 斜角
        Assert.Equal(2, client.FramesOf(PacketClass.Cmd, 48).Count);
        Assert.Equal(21, LastReplyPayload(client)[1]);
        Assert.Equal(2, rig.Server.StrictEventCount("move_room_refused_21"));
    }

    [Fact]
    public async Task The_rejection_checks_run_in_the_order_19_then_20_then_1_then_18_then_21()
    {
        // 房间没清时,空格目标报 20 而不是 1;目标是当前格也报 20 而不是 18(20 排在前面)
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig, clearRoomA: false);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 1), 1);
        Assert.Equal(20, LastReplyPayload(client)[1]);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);
        Assert.Equal(20, LastReplyPayload(client)[1]);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(2, 0), 1);
        Assert.Equal(20, LastReplyPayload(client)[1]);

        // 清掉之后:空格 → 1;当前格 → 18;隔一间 → 21
        await rig.KillAllAsync(client, MobsA);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 1), 1);
        Assert.Equal(1, LastReplyPayload(client)[1]);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);
        Assert.Equal(18, LastReplyPayload(client)[1]);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(2, 0), 1);
        Assert.Equal(21, LastReplyPayload(client)[1]);
    }

    [Fact]
    public async Task The_party_state_check_comes_before_the_room_cleared_check()
    {
        // 房间没清、队伍状态又不对:报 19 而不是 20
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig, clearRoomA: false);
        rig.Server.SetUserState(0, 10);

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        Assert.Equal(19, LastReplyPayload(client)[1]);
    }

    [Fact]
    public async Task Moving_when_not_in_a_dungeon_is_refused_with_19()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await rig.TownAsync();

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        Assert.Equal(19, LastReplyPayload(client)[1]);
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_refused_19"));
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Moving_after_the_dungeon_was_cleared_is_refused_with_19()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        await rig.KillAllAsync(client, new[] { 9200, 9201 }, clearNoticeAtEnd: true);   // 最后一间清完:清图通知已发

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);

        Assert.Equal(19, LastReplyPayload(client)[1]);
    }

    [Fact]
    public async Task A_user_in_state_13_can_still_move_but_one_in_state_10_or_12_cannot()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        rig.Server.SetUserState(0, 10);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        Assert.Equal(19, LastReplyPayload(client)[1]);
        rig.Server.SetUserState(0, 12);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        Assert.Equal(2, client.FramesOf(PacketClass.Cmd, 48).Count);

        rig.Server.SetUserState(0, 13);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        Assert.Equal(2, client.FramesOf(PacketClass.Cmd, 48).Count);   // 没有新的 48 回包
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_ok"));
    }

    [Fact]
    public async Task A_payload_shorter_than_43_bytes_gets_0_199_with_code_10_and_the_connection_closes()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridAAsync(rig);

        await client.SendAsync(48, new byte[14]);

        Assert.True(await client.WaitPeerClosedAsync());
        await AssertDisconnectedWithCodeAsync(rig, client, 10);
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_disconnect"));
    }

    [Fact]
    public async Task A_payload_that_pads_to_less_than_43_bytes_disconnects_and_one_that_pads_to_43_or_more_does_not()
    {
        // 14 槽密码按 8 字节取整:40 → 40(<43,断线);42 → 48(服务端看到的长度已够)
        using var shortRig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient shortClient = await InGridAAsync(shortRig);
        byte[] forty = new byte[40];
        await shortClient.SendAsync(48, forty);
        Assert.True(await shortClient.WaitPeerClosedAsync());
        Assert.Equal(1, shortRig.Server.StrictEventCount("move_room_disconnect"));

        using var okRig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient okClient = await InGridAAsync(okRig);
        byte[] fortyTwo = StrictRig.MovePayload(1, 0)[..42];
        await okClient.SendAndWaitAsync(48, fortyTwo, 1);
        Assert.Equal(1, okRig.Server.StrictEventCount("move_room_ok"));
        Assert.False(okRig.Server.IsConnectionClosed(0));
    }

    [Fact]
    public async Task A_negative_target_disconnects()
    {
        foreach ((sbyte x, sbyte y) in new (sbyte, sbyte)[] { (-1, 0), (0, -1), (-128, 0) })
        {
            using var rig = new StrictRig(StrictRig.UseGridMaze);
            FakeProtocolClient client = await InGridAAsync(rig);

            await client.SendAsync(48, StrictRig.MovePayload(x, y));

            Assert.True(await client.WaitPeerClosedAsync(), "目标 (" + x + "," + y + ") 应当断线");
            await AssertDisconnectedWithCodeAsync(rig, client, 10);
        }
    }

    [Fact]
    public async Task A_target_not_less_than_the_maze_width_or_height_disconnects_and_one_just_inside_does_not()
    {
        // 迷宫 3×2
        foreach ((sbyte x, sbyte y) in new (sbyte, sbyte)[] { (3, 0), (0, 2), (5, 5), (49, 0) })
        {
            using var rig = new StrictRig(StrictRig.UseGridMaze);
            FakeProtocolClient client = await InGridAAsync(rig);

            await client.SendAsync(48, StrictRig.MovePayload(x, y));

            Assert.True(await client.WaitPeerClosedAsync(), "目标 (" + x + "," + y + ") 应当断线");
            await AssertDisconnectedWithCodeAsync(rig, client, 10);
        }

        using var inside = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient insideClient = await InGridAAsync(inside);
        await AssertRefusedAsync(inside, insideClient, 2, 1, 1);    // (宽-1, 高-1) 在迷宫内:空格,拒绝码 1,不断线
    }

    [Fact]
    public async Task A_target_above_0x31_disconnects_even_when_the_maze_is_declared_wider()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.UseGridMaze(s);
            s.Strict.MazeWidth = 200;
            s.Strict.MazeHeight = 200;
        });
        FakeProtocolClient client = await InGridAAsync(rig);

        // 0x31 还在范围内(空格:拒绝码 1);0x32 起断线
        await AssertRefusedAsync(rig, client, 0x31, 0, 1);
        await client.SendAsync(48, StrictRig.MovePayload(0x32, 0));

        Assert.True(await client.WaitPeerClosedAsync());
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_disconnect"));
    }

    [Fact]
    public async Task Default_mode_keeps_the_old_move_behaviour()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze, strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();
        await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 2);

        // 没清房就换房:默认模式不看房间是否清了、目标格对不对,按顺序走到下一间,回 0/29
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(2, 1), 1);

        Assert.Equal(2, client.FramesOf(PacketClass.Noti, 29).Count);
        Assert.Empty(client.FramesOf(PacketClass.Cmd, 48));
    }

    private static async Task AssertDisconnectedWithCodeAsync(StrictRig rig, FakeProtocolClient client, int reason)
    {
        DecodedFrame frame = client.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId).Last();
        Assert.True(SessionLifecyclePayloads.TryParseDisconnectReason(frame.Payload, out DisconnectReasonNotice notice));
        Assert.Equal(reason, notice.Reason);
        await rig.WaitEventAsync("connection_closed");
        Assert.True(rig.Server.IsConnectionClosed(0));
    }
}
