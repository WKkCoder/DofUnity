using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 3:装载超时踢出。定时器在副本开局与每次成功换房之后各起一个(默认 120 秒),
/// 到点还没收到装载完成命令(1/40)就把成员踢出副本:推与放弃回城同一串回城通知,状态回城镇(3)——"推什么"是猜测。
/// 时间用手动拨表的时钟推进,所以不等真实时间;开局房间"不发 1/40"的现状靠 <c>load_timeout_kick_start_room</c> 与
/// <c>load_timeout_kick_after_move</c> 两个事件名区分。
/// </summary>
public sealed class StrictLoadTimeoutTests
{
    private static TimeSpan S(int seconds) => TimeSpan.FromSeconds(seconds);

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    [Fact]
    public async Task A_start_room_that_never_reports_loaded_is_kicked_exactly_at_the_timeout()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_armed_start_room"));

        rig.Clock.Advance(Ms(119_900));
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));

        int target = client.OuterFrames + 5;
        rig.Clock.Advance(Ms(100));

        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
        Assert.True(await client.WaitOuterFramesAsync(target), "被踢之后没收到回城通知串的 5 个外层帧");
    }

    [Fact]
    public async Task The_kick_is_logged_with_the_state_it_came_from_and_the_state_after()
    {
        using var rig = new StrictRig();
        await rig.DungeonAsync();

        rig.Clock.Advance(S(120));

        Assert.Contains("DNF_NETFAKE strict event=load_timeout_kick_start_room from=5 state=3", rig.Server.StrictLog);
    }

    [Fact]
    public async Task A_1_40_before_the_deadline_cancels_the_kick()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        rig.Clock.Advance(S(100));

        await rig.SendRoomLoadedAsync(client);
        Assert.Equal(1, rig.Server.StrictEventCount("load_confirmed_start_room"));
        rig.Clock.Advance(S(190));   // 距开局共 290 秒,保活的第一次到点(300 秒)还没到

        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, await client.ReadForAsync(100));
    }

    [Fact]
    public async Task A_1_40_that_comes_after_the_deadline_finds_the_user_already_back_in_town_and_is_ignored()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        rig.Clock.Advance(S(121));
        Assert.Equal(3, rig.Server.GetUserState(0));
        await client.WaitOuterFramesAsync(client.OuterFrames + 5);

        await rig.AssertIgnoredAsync(client, 40, OnlineCombatPayloads.BuildRoomLoaded(), "room_loaded_ignored");

        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task The_timeout_is_the_configured_one()
    {
        using var rig = new StrictRig(s => s.Strict.LoadTimeout = S(30));
        await rig.DungeonAsync();

        rig.Clock.Advance(Ms(29_999));
        Assert.Equal(5, rig.Server.GetUserState(0));
        rig.Clock.Advance(Ms(1));

        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public void The_default_timeout_is_120_seconds()
    {
        Assert.Equal(S(120), new FakeStrictOptions().LoadTimeout);
    }

    [Fact]
    public async Task Moving_to_another_room_arms_a_new_timer_and_its_kick_is_labelled_after_move()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);                          // 开局房间报了装载完成
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        Assert.Equal(0, rig.Server.StrictEventCount("load_timer_armed_after_move"));

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        Assert.Equal(1, rig.Server.StrictEventCount("move_room_ok"));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_armed_after_move"));
        rig.Clock.Advance(Ms(119_900));
        Assert.Equal(5, rig.Server.GetUserState(0));
        rig.Clock.Advance(Ms(100));
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
    }

    [Fact]
    public async Task A_1_40_in_the_new_room_cancels_the_after_move_timer()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        rig.Clock.Advance(S(100));

        await rig.SendRoomLoadedAsync(client);
        rig.Clock.Advance(S(190));

        Assert.Equal(1, rig.Server.StrictEventCount("load_confirmed_after_move"));
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
    }

    [Fact]
    public async Task Each_successful_move_restarts_the_timer_from_that_move()
    {
        using var rig = new StrictRig(StrictRig.Corridor(3));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);       // 第一次换房,定时器 A 起
        rig.Clock.Advance(S(100));
        await rig.KillAllAsync(client, new[] { 9200, 9201 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(2, 0), 1);       // 第二次换房,重起(取消 A)
        Assert.Equal(2, rig.Server.StrictEventCount("load_timer_armed_after_move"));

        // 距第一次换房 200 秒、距第二次换房 100 秒:A 若没被取消早已到点
        rig.Clock.Advance(S(100));
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_after_move"));

        rig.Clock.Advance(S(20));                                                 // 距第二次换房 120 秒
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
    }

    [Fact]
    public async Task A_refused_move_does_not_arm_a_timer()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);     // 房间还没清:拒绝码 20

        Assert.Equal(1, rig.Server.StrictEventCount("move_room_refused_20"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timer_armed_after_move"));
        rig.Clock.Advance(S(250));
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Giving_up_drops_the_pending_timer()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        rig.Clock.Advance(S(60));

        await client.SendAndWaitAsync(45, null, 5);

        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_dropped_start_room"));
        rig.Clock.Advance(S(200));   // 开局起 260 秒:没取消的话早已踢过
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, await client.ReadForAsync(100));
    }

    [Fact]
    public async Task Returning_to_town_from_the_settlement_menu_drops_the_pending_timer()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);

        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_dropped_start_room"));
        rig.Clock.Advance(S(200));
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
    }

    [Fact]
    public async Task Giving_up_cancels_the_timer_itself_and_leaves_no_dead_callback_behind()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        Assert.Equal(2, rig.Clock.PendingCount);   // 装载超时 + 保活

        await client.SendAndWaitAsync(45, null, 5);

        Assert.Equal(1, rig.Clock.PendingCount);   // 只剩保活:装载超时被撤掉了,不是留着一个到点才发现"副本已不在"的空回调
    }

    [Fact]
    public async Task Returning_to_town_from_the_settlement_menu_cancels_the_timer_itself()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        Assert.Equal(2, rig.Clock.PendingCount);   // 装载超时 + 保活

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);

        Assert.Equal(1, rig.Clock.PendingCount);   // 只剩保活
    }

    [Fact]
    public async Task A_kicked_user_can_enter_the_dungeon_again_and_gets_a_fresh_timer()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        rig.Clock.Advance(S(120));
        await client.WaitOuterFramesAsync(client.OuterFrames + 5);
        Assert.Equal(3, rig.Server.GetUserState(0));

        await rig.EnterDungeonAsync(client);
        Assert.Equal(2, rig.Server.StrictEventCount("load_timer_armed_start_room"));
        Assert.Equal(5, rig.Server.GetUserState(0));
        rig.Clock.Advance(Ms(119_900));                                           // 距第二次开局 119.9 秒(总计 239.9 秒)
        Assert.Equal(5, rig.Server.GetUserState(0));
        rig.Clock.Advance(Ms(100));

        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(2, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
    }

    [Fact]
    public async Task The_kick_pushes_the_same_return_sequence_as_a_give_up_and_keeps_the_connection_open()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        int before = client.Session.Events.Count;

        rig.Clock.Advance(S(120));
        List<SessionEvent> events = await StrictRig.WaitInboundEventsAsync(client, before, 9);

        Assert.Equal(StrictRig.ReturnSequenceIds, events.ConvertAll(e => e.PacketId));
        Assert.Equal(32, events[1].FrameLength);
        Assert.Equal(31, events[2].FrameLength);
        Assert.Equal(23, events[4].FrameLength);
        Assert.Equal(27, events[6].FrameLength);
        Assert.Equal(72, events[8].FrameLength);
        Assert.False(rig.Server.IsConnectionClosed(0));
        // 连接还能用:城镇里换区照常有回应
        await client.SendAndWaitAsync(38, TownAreaPayloads.BuildSetUserArea(1, 0, 400, 300), 2);
    }

    [Fact]
    public async Task Closing_the_connection_cancels_both_the_load_timer_and_the_keepalive()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        Assert.Equal(2, rig.Clock.PendingCount);   // 装载超时 + 保活

        client.Dispose();
        await rig.WaitEventAsync("connection_closed");

        Assert.Equal(0, rig.Clock.PendingCount);
        rig.Clock.Advance(S(1000));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_ping"));
    }

    [Fact]
    public async Task The_start_rooms_missing_1_40_is_visible_in_the_log_as_a_start_room_kick_and_never_as_a_confirmation()
    {
        using var rig = new StrictRig();
        await rig.DungeonAsync();   // 这个客户端像现在的游戏一样:开局房间不发 1/40

        rig.Clock.Advance(S(120));

        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_armed_start_room"));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_confirmed_start_room"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
    }

    [Fact]
    public async Task With_the_real_clock_a_short_timeout_kicks_the_user_back_to_town()
    {
        using var rig = new StrictRig(s => s.Strict.LoadTimeout = Ms(300), manualClock: false);
        FakeProtocolClient client = await rig.DungeonAsync();

        await rig.WaitEventAsync("load_timeout_kick_start_room");

        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.True(await client.WaitOuterFramesAsync(client.OuterFrames + 5), "真实时钟的踢出没把回城通知串推过来");
    }
}
