using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 6:保活(E-306、E-420)。登录成功后挂定时器,每到点发一次 0/0;连续 3 次没收到 1/0 回应,
/// 下一次到点发 0/199(原因 8)并断线——完全不回应时,第 4 次到点断开(间隔 300 秒即 1200 秒)。客户端回 1/0 让计数清零。
/// </summary>
public sealed class StrictKeepaliveServerTests
{
    private static TimeSpan S(int seconds) => TimeSpan.FromSeconds(seconds);

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>1/0 心跳回应:8 字节载荷。</summary>
    private static readonly byte[] HeartbeatReply = new byte[8];

    /// <summary>推进一个保活间隔(300 秒),并等这次到点要发的 0/0 到达客户端。</summary>
    private static async Task TickAndExpectPingAsync(StrictRig rig, FakeProtocolClient client)
    {
        int pings = client.FramesOf(PacketClass.Noti, 0).Count;
        int target = client.OuterFrames + 1;
        rig.Clock.Advance(S(300));
        Assert.True(await client.WaitOuterFramesAsync(target), "到点之后没收到 0/0");
        Assert.Equal(pings + 1, client.FramesOf(PacketClass.Noti, 0).Count);
    }

    [Fact]
    public async Task No_keepalive_timer_exists_before_login()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.ConnectAsync();
        Assert.Equal(0, rig.Clock.PendingCount);

        rig.Clock.Advance(S(10_000));

        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.Equal(0, await client.ReadForAsync(100));
        Assert.False(rig.Server.IsConnectionClosed(0));
    }

    [Fact]
    public async Task Login_arms_one_timer_and_the_first_ping_comes_at_exactly_the_interval()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();
        Assert.Equal(1, rig.Clock.PendingCount);
        Assert.Equal(S(300), rig.Clock.NextDueIn.Value);

        rig.Clock.Advance(Ms(299_999));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_ping"));
        int target = client.OuterFrames + 1;
        rig.Clock.Advance(Ms(1));

        Assert.Equal(1, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.True(await client.WaitOuterFramesAsync(target));
        DecodedFrame ping = client.FramesOf(PacketClass.Noti, 0).Single();
        Assert.Equal(PacketClass.Noti, ping.Header.Class);
        Assert.Equal(0, ping.Header.PacketId);
        Assert.All(ping.Payload, b => Assert.Equal(0, b));   // 空载荷(只有补零)
    }

    [Fact]
    public async Task A_repeated_login_on_the_same_connection_keeps_the_one_timer_and_its_original_schedule()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();
        rig.Clock.Advance(S(100));

        int target = client.OuterFrames + 8;
        await client.LoginAsync(StrictRig.Account);   // 同一连接上再登一次(协议之外的行为):假服不重挂保活,不另起第二个定时器
        Assert.True(await client.WaitOuterFramesAsync(target), "第二次登录之后没收到 8 个外层帧");

        Assert.Equal(1, rig.Clock.PendingCount);
        Assert.Equal(S(200), rig.Clock.NextDueIn.Value);   // 仍按第一次登录起算的 300 秒:再过 200 秒到点
    }

    [Fact]
    public async Task Three_unanswered_pings_are_followed_on_the_fourth_tick_by_0_199_with_reason_8_and_a_disconnect()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();

        await TickAndExpectPingAsync(rig, client);
        await TickAndExpectPingAsync(rig, client);
        await TickAndExpectPingAsync(rig, client);
        Assert.Equal(3, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.Equal(1, rig.Clock.PendingCount);   // 第四个到点已挂上

        rig.Clock.Advance(S(300));

        Assert.Equal(3, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.Equal(1, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.True(await client.WaitPeerClosedAsync(), "第四次到点之后连接没被断开");
        DecodedFrame frame = client.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId).Single();
        Assert.True(SessionLifecyclePayloads.TryParseDisconnectReason(frame.Payload, out DisconnectReasonNotice notice));
        Assert.Equal(8, notice.Reason);
        Assert.True(notice.IsHeartbeatTimeout);
        await rig.WaitEventAsync("connection_closed");
        Assert.Equal(0, rig.Clock.PendingCount);
        Assert.Equal(3, client.FramesOf(PacketClass.Noti, 0).Count);
    }

    [Fact]
    public async Task A_1_0_reply_resets_the_missed_count()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();

        await TickAndExpectPingAsync(rig, client);   // 未回应 1
        await TickAndExpectPingAsync(rig, client);   // 未回应 2
        await client.SendAsync(0, HeartbeatReply);
        await rig.WaitEventAsync("keepalive_reply");
        await TickAndExpectPingAsync(rig, client);   // 清零后:1
        await TickAndExpectPingAsync(rig, client);   // 2(不清零的话这一次已经是踢线)
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.Equal(4, rig.Server.StrictEventCount("keepalive_ping"));
        await TickAndExpectPingAsync(rig, client);   // 3
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_kick"));

        rig.Clock.Advance(S(300));                   // 第六次到点:清零之后的第四次

        Assert.Equal(1, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.True(await client.WaitPeerClosedAsync());
    }

    [Fact]
    public async Task A_client_that_always_replies_is_never_kicked()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();

        for (int i = 1; i <= 10; i++)
        {
            await TickAndExpectPingAsync(rig, client);
            await client.SendAsync(0, HeartbeatReply);
            await rig.WaitEventAsync("keepalive_reply", i);
        }

        Assert.Equal(10, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_kick"));
        Assert.False(rig.Server.IsConnectionClosed(0));
    }

    [Fact]
    public async Task The_interval_is_the_configured_one()
    {
        using var rig = new StrictRig(s => s.Strict.KeepaliveInterval = S(5));
        FakeProtocolClient client = await rig.LoginAsync();

        rig.Clock.Advance(Ms(4_999));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_ping"));
        rig.Clock.Advance(Ms(1));

        Assert.Equal(1, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.True(await client.WaitOuterFramesAsync(client.OuterFrames + 1));
    }

    [Fact]
    public void The_default_interval_is_300_seconds_and_the_miss_limit_is_3()
    {
        Assert.Equal(S(300), new FakeStrictOptions().KeepaliveInterval);
        Assert.Equal(3, FakeStrictRules.KeepaliveMissLimit);
        Assert.Equal(8, FakeStrictRules.KeepaliveKickReason);
    }

    [Fact]
    public async Task Closing_the_connection_cancels_the_keepalive_timer()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();
        Assert.Equal(1, rig.Clock.PendingCount);

        client.Dispose();
        await rig.WaitEventAsync("connection_closed");

        Assert.Equal(0, rig.Clock.PendingCount);
        rig.Clock.Advance(S(10_000));
        Assert.Equal(0, rig.Server.StrictEventCount("keepalive_ping"));
    }

    [Fact]
    public async Task Each_connection_has_its_own_keepalive_clock()
    {
        using var rig = new StrictRig();
        FakeProtocolClient a = await rig.LoginAsync("player_01");
        rig.Clock.Advance(S(200));
        FakeProtocolClient b = await rig.LoginAsync("player_02");   // b 的第一个到点在 500 秒

        int targetA = a.OuterFrames + 1;
        rig.Clock.Advance(S(100));                                  // 300 秒:a 到点,b 没到
        Assert.True(await a.WaitOuterFramesAsync(targetA));
        Assert.Equal(1, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.Equal(0, await b.ReadForAsync(100));

        int targetB = b.OuterFrames + 1;
        rig.Clock.Advance(S(200));                                  // 500 秒:b 到点
        Assert.True(await b.WaitOuterFramesAsync(targetB));
        Assert.Equal(2, rig.Server.StrictEventCount("keepalive_ping"));
    }

    [Fact]
    public async Task With_the_real_clock_a_short_interval_pings_three_times_then_kicks()
    {
        using var rig = new StrictRig(s => s.Strict.KeepaliveInterval = Ms(150), manualClock: false);
        FakeProtocolClient client = await rig.LoginAsync();

        await rig.WaitEventAsync("keepalive_kick", 1, 10_000);

        Assert.Equal(3, rig.Server.StrictEventCount("keepalive_ping"));
        Assert.True(await client.WaitPeerClosedAsync());
        Assert.Equal(3, client.FramesOf(PacketClass.Noti, 0).Count);
        Assert.Single(client.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId));
    }

    [Fact]
    public async Task Default_mode_never_pings()
    {
        using var rig = new StrictRig(strict: false);
        FakeProtocolClient client = await rig.LoginAsync();

        Assert.Equal(0, rig.Clock.PendingCount);
        rig.Clock.Advance(S(10_000));
        Assert.Equal(0, await client.ReadForAsync(100));
        Assert.Empty(client.FramesOf(PacketClass.Noti, 0));
    }
}
