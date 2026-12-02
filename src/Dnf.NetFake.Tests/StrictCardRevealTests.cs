using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式的"翻牌等待"旋钮 <see cref="FakeStrictOptions.CardRevealMs"/>(S-6,依据真服首次完整联网跑 R-12 的读数):
/// 选牌 1/74 之后翻牌要走约 4 秒,这期间到的结算菜单命令 1/75 服务端完全不理——不回包、不改状态、不推回城信号;
/// 严格缺省 4000 毫秒,0 = 旧行为(1/74 之后 1/75 立即受理),没开严格模式时旋钮不生效。
/// 时间用手动拨表的时钟推进,所以不等真实时间;边界按"到点那一刻回调就跑"(<see cref="FakeManualScheduler"/> 的约定)手算。
/// </summary>
public sealed class StrictCardRevealTests
{
    private static readonly byte[] ReturnToTown = { 1, 2 };

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>进副本、清光唯一的一间房、交结算(1/49):用户状态 5,1/72 到 1/75 都可以发。</summary>
    private static async Task<FakeProtocolClient> SettledAsync(StrictRig rig)
    {
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        return client;
    }

    /// <summary>发 1/74 并等服务端起好翻牌定时器(之后才能拨表,否则定时器会从拨过之后的时刻起算)。1/74 没有应答帧。</summary>
    private static async Task SelectCardAsync(StrictRig rig, FakeProtocolClient client, int armedCount)
    {
        await client.SendAsync(74, new byte[] { 0 });
        await rig.WaitEventAsync("card_reveal_armed", armedCount);
    }

    private static EplpReplyNotice LastEplpReply(FakeProtocolClient client)
    {
        DecodedFrame frame = client.FramesOf(PacketClass.Cmd, 75).Last();
        Assert.True(SettlementMenuPayloads.TryParseEplpReply(frame.Payload, out EplpReplyNotice reply), "1/75 的应答宿主解析器要认");
        return reply;
    }

    [Fact]
    public void The_strict_default_is_4000_ms_and_the_constant_says_so()
    {
        Assert.Equal(4000, FakeStrictOptions.DefaultCardRevealMs);
        Assert.Equal(4000, new FakeStrictOptions().CardRevealMs);
        Assert.Equal(4000, new FakeChannelScenario().Strict.CardRevealMs);
    }

    [Fact]
    public async Task A_1_75_after_1_74_is_silently_ignored_until_exactly_the_reveal_time_has_passed()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        Assert.Equal(0, await client.ReadForAsync(100));                       // 1/74 本身没有应答帧

        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        Assert.Equal(5, rig.Server.GetUserState(0));                            // 不改状态
        Assert.Equal(0, rig.Server.StrictEventCount("settle_return"));
        Assert.Empty(client.FramesOf(PacketClass.Cmd, 75));                     // 不回包
        Assert.Empty(client.FramesOf(PacketClass.Noti, 23));                    // 不推回城信号
        Assert.Empty(client.FramesOf(PacketClass.Noti, 24));

        rig.Clock.Advance(Ms(3999));                                            // 差 1 毫秒:翻牌还没结束
        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_done"));
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        Assert.Equal(2, rig.Server.StrictEventCount("eplp_ignored_early"));
        Assert.Equal(5, rig.Server.GetUserState(0));

        rig.Clock.Advance(Ms(1));                                               // 到 4000 毫秒:到点
        await rig.WaitEventAsync("card_reveal_done");
        await client.SendAndWaitAsync(75, ReturnToTown, 3);                     // 应答 + 0/23 + 0/24

        EplpReplyNotice reply = LastEplpReply(client);
        Assert.True(reply.Succeeded);
        Assert.Equal(EplpCommand.ReturnToTown, reply.Command);
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(2, rig.Server.StrictEventCount("eplp_ignored_early"));     // 到点之后不再有"过早"事件
    }

    [Fact]
    public async Task The_new_events_are_one_line_with_the_state_and_name_nothing_else()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        rig.Clock.Advance(Ms(4000));
        await rig.WaitEventAsync("card_reveal_done");

        IReadOnlyList<string> log = rig.Server.StrictLog;
        Assert.Contains("DNF_NETFAKE strict event=card_reveal_armed state=5", log);
        Assert.Contains("DNF_NETFAKE strict event=eplp_ignored_early state=5", log);
        Assert.Contains("DNF_NETFAKE strict event=card_reveal_done state=5", log);
    }

    [Fact]
    public async Task Zero_milliseconds_is_the_old_behaviour_where_1_75_is_accepted_right_after_1_74()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.CardRevealMs = 0;
        });
        FakeProtocolClient client = await SettledAsync(rig);
        int pendingBefore = rig.Clock.PendingCount;

        await client.SendAsync(74, new byte[] { 0 });
        await client.SendAndWaitAsync(72, null, 1);                             // 同一条连接的命令按序处理:1/72 有应答,说明 1/74 已经处理完
        Assert.Equal(pendingBefore, rig.Clock.PendingCount);                    // 没有起翻牌定时器
        await client.SendAndWaitAsync(75, ReturnToTown, 3);

        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_armed"));
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task A_1_75_without_a_prior_1_74_is_accepted_at_once_like_before_the_knob_existed()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, ReturnToTown, 3);                     // 无翻牌资格的路径:客户端不发 1/74

        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_armed"));
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task The_reveal_time_follows_the_knob_value()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.CardRevealMs = 1500;
        });
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);

        rig.Clock.Advance(Ms(1499));
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        rig.Clock.Advance(Ms(1));
        await rig.WaitEventAsync("card_reveal_done");

        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task A_second_1_74_while_the_reveal_is_pending_does_not_restart_the_timer()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        rig.Clock.Advance(Ms(2000));

        await client.SendAsync(74, new byte[] { 0 });
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");   // 用这条 1/75 当"第二个 1/74 已经处理完"的同步点
        Assert.Equal(1, rig.Server.StrictEventCount("card_reveal_armed"));             // 没有再起

        rig.Clock.Advance(Ms(2000));                                                    // 距第一个 1/74 满 4000 毫秒
        await rig.WaitEventAsync("card_reveal_done");
        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task After_the_reveal_has_ended_another_1_74_starts_a_new_reveal()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        rig.Clock.Advance(Ms(4000));
        await rig.WaitEventAsync("card_reveal_done");

        await SelectCardAsync(rig, client, 2);
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        Assert.Equal(5, rig.Server.GetUserState(0));
        rig.Clock.Advance(Ms(4000));
        await rig.WaitEventAsync("card_reveal_done", 2);

        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(2, rig.Server.StrictEventCount("card_reveal_armed"));
    }

    [Fact]
    public async Task Another_command_is_not_held_back_by_the_pending_reveal()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);

        await client.SendAndWaitAsync(72, null, 1);                             // 推进命令照常回应
        await client.SendAndWaitAsync(73, null, 1);

        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task The_early_check_comes_before_the_reject_knob_so_an_early_1_75_gets_no_reply_at_all()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.EplpRejectCode = 8;
        });
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);

        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_rejected"));
        Assert.Empty(client.FramesOf(PacketClass.Cmd, 75));

        rig.Clock.Advance(Ms(4000));
        await rig.WaitEventAsync("card_reveal_done");
        await client.SendAndWaitAsync(75, ReturnToTown, 1);                     // 翻牌结束之后拒绝旋钮照常生效

        Assert.False(LastEplpReply(client).Succeeded);
        Assert.Equal(1, rig.Server.StrictEventCount("eplp_rejected"));
    }

    [Fact]
    public async Task The_early_check_comes_before_the_withhold_knob_too()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.WithholdReturnString = true;
        });
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);

        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        Assert.Equal(0, rig.Server.StrictEventCount("return_withheld"));
        Assert.Equal(0, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Giving_up_the_dungeon_drops_the_pending_reveal_and_leaves_no_dead_callback_behind()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        Assert.Equal(3, rig.Clock.PendingCount);                                // 装载超时 + 保活 + 翻牌

        await client.SendAndWaitAsync(45, null, 5);                             // 放弃回城:离开副本

        Assert.Equal(1, rig.Clock.PendingCount);                                // 只剩保活
        rig.Clock.Advance(Ms(10_000));
        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_done"));       // 被撤掉的定时器不会再报"到点"

        await rig.EnterDungeonAsync(client);                                    // 再进副本:没有挂着的翻牌,1/75 不被当成"过早"
        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
    }

    [Fact]
    public async Task Returning_to_town_by_1_75_after_the_reveal_leaves_nothing_pending_but_the_keepalive()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        rig.Clock.Advance(Ms(4000));
        await rig.WaitEventAsync("card_reveal_done");

        await client.SendAndWaitAsync(75, ReturnToTown, 3);

        Assert.Equal(1, rig.Clock.PendingCount);                                // 只剩保活
    }

    [Fact]
    public async Task Closing_the_connection_cancels_the_reveal_timer_with_the_others()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);
        await SelectCardAsync(rig, client, 1);
        Assert.Equal(3, rig.Clock.PendingCount);                                // 装载超时 + 保活 + 翻牌

        client.Dispose();
        await rig.WaitEventAsync("connection_closed");

        Assert.Equal(0, rig.Clock.PendingCount);
        rig.Clock.Advance(Ms(10_000));
        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_done"));
    }

    [Fact]
    public async Task A_load_timeout_kick_cancels_a_reveal_that_is_still_pending()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.LoadTimeout = TimeSpan.FromSeconds(10);
            s.Strict.CardRevealMs = 60_000;                                     // 比装载超时长:被踢的时候翻牌还在挂着
        });
        FakeProtocolClient client = await rig.DungeonAsync();
        await SelectCardAsync(rig, client, 1);
        Assert.Equal(3, rig.Clock.PendingCount);                                // 装载超时 + 保活 + 翻牌

        int before = client.Session.Events.Count;
        rig.Clock.Advance(TimeSpan.FromSeconds(10));                            // 开局房间没报装载完成:被踢回城镇
        await StrictRig.WaitInboundEventsAsync(client, before, 9);

        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Clock.PendingCount);                                // 只剩保活:翻牌定时器随离开副本撤掉
        await client.SendAndWaitAsync(75, ReturnToTown, 3);                     // 此刻的 1/75 不被当成"过早"
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));
    }

    [Fact]
    public async Task A_late_callback_of_a_cancelled_reveal_timer_does_not_end_the_newer_reveal()
    {
        var scheduler = new FakeDispatchedCallbackScheduler();
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.Scheduler = scheduler;
        }, manualClock: false);
        FakeProtocolClient client = await rig.DungeonAsync();
        await SelectCardAsync(rig, client, 1);                                  // 第一个翻牌定时器
        await client.SendAndWaitAsync(45, null, 5);                             // 放弃回城:它被作废
        await rig.EnterDungeonAsync(client);
        await SelectCardAsync(rig, client, 2);                                  // 第二个翻牌定时器

        List<FakeDispatchedCallbackScheduler.Entry> reveals = scheduler.EntriesWithDelay(Ms(FakeStrictOptions.DefaultCardRevealMs));
        Assert.Equal(2, reveals.Count);
        Assert.True(reveals[0].Disposed);
        Assert.False(reveals[1].Disposed);

        reveals[0].Callback();                                                  // 旧回调"迟到":Dispose 撤不回来
        Assert.Equal(0, rig.Server.StrictEventCount("card_reveal_done"));
        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");   // 新的翻牌还没结束

        reveals[1].Callback();                                                  // 对照:现行定时器的回调确实结束翻牌
        await rig.WaitEventAsync("card_reveal_done");
        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Without_strict_mode_the_knob_does_nothing_and_1_75_is_accepted_right_after_1_74()
    {
        using var rig = new StrictRig(s => s.Strict.CardRevealMs = 4000, strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();

        await client.SendAsync(74, new byte[] { 0 });
        await client.SendAndWaitAsync(75, ReturnToTown, 3);                     // 默认模式:成功应答 + 0/23 + 0/24

        Assert.True(LastEplpReply(client).Succeeded);
        Assert.Single(client.FramesOf(PacketClass.Noti, 23));
        Assert.Single(client.FramesOf(PacketClass.Noti, 24));
        Assert.Empty(rig.Server.StrictLog);
    }

    [Fact]
    public async Task With_the_real_clock_the_early_1_75_is_ignored_and_a_later_one_is_accepted()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(1)(s);
            s.Strict.CardRevealMs = 600;
        }, manualClock: false);
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        await client.SendAsync(74, new byte[] { 0 });

        await rig.AssertIgnoredAsync(client, 75, ReturnToTown, "eplp_ignored_early");
        await rig.WaitEventAsync("card_reveal_done");                           // 真实定时器,约 600 毫秒后到点

        await client.SendAndWaitAsync(75, ReturnToTown, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
    }
}
