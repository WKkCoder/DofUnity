using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 5:同一账号再次登录,新旧两条连接都被踢(E-300):两边各收一条登录失败应答 <c>[0, 0x12]</c>,
/// 旧连接随后收 0/199 原因 0xc,新连接收 0/199 原因 2,然后都被断开。
/// "同一账号"的判据在假服里取用户名(猜测:真服按令牌认账号,但回环网关每次发新随机令牌)。
/// </summary>
public sealed class StrictDuplicateLoginServerTests
{
    private static byte? RefusalCode(FakeProtocolClient client)
    {
        // 登录应答是类 1、包号 1;失败形状是 [0, 码]
        foreach (DecodedFrame frame in client.FramesOf(PacketClass.Cmd, 1))
        {
            byte? code = LoginReplyParse.FailureCode(frame.Payload);
            if (code.HasValue)
            {
                return code;
            }
        }
        return null;
    }

    private static int DisconnectReason(FakeProtocolClient client)
    {
        DecodedFrame frame = client.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId).Single();
        Assert.True(SessionLifecyclePayloads.TryParseDisconnectReason(frame.Payload, out DisconnectReasonNotice notice));
        return notice.Reason;
    }

    [Fact]
    public async Task A_second_login_with_the_same_account_kicks_both_connections()
    {
        using var rig = new StrictRig();
        FakeProtocolClient first = await rig.TownAsync("player_01");
        FakeProtocolClient second = await rig.ConnectAsync();

        await second.LoginAsync("player_01");

        Assert.True(await second.WaitPeerClosedAsync(), "新连接没被断开");
        Assert.True(await first.WaitPeerClosedAsync(), "旧连接没被断开");
        Assert.Equal((byte?)0x12, RefusalCode(first));
        Assert.Equal((byte?)0x12, RefusalCode(second));
        Assert.Equal(0x0c, DisconnectReason(first));
        Assert.Equal(2, DisconnectReason(second));
        await rig.WaitEventAsync("connection_closed", 2);
        Assert.True(rig.Server.IsConnectionClosed(0));
        Assert.True(rig.Server.IsConnectionClosed(1));
        Assert.Equal(1, rig.Server.StrictEventCount("duplicate_login_kick"));
        Assert.Equal(2, rig.Server.StrictEventCount("kicked_duplicate_login"));
    }

    [Fact]
    public async Task The_kicked_old_connection_in_a_dungeon_ends_up_closed_with_its_timers_gone()
    {
        using var rig = new StrictRig();
        FakeProtocolClient first = await rig.DungeonAsync("player_01");
        FakeProtocolClient second = await rig.ConnectAsync();

        await second.LoginAsync("player_01");
        Assert.True(await first.WaitPeerClosedAsync());
        Assert.True(await second.WaitPeerClosedAsync());
        await rig.WaitEventAsync("connection_closed", 2);

        Assert.Equal(0, rig.Clock.PendingCount);   // 装载超时与保活都撤了
    }

    [Fact]
    public async Task Different_accounts_can_be_logged_in_at_the_same_time()
    {
        using var rig = new StrictRig();
        FakeProtocolClient a = await rig.LoginAsync("player_01");
        FakeProtocolClient b = await rig.LoginAsync("player_02");

        Assert.Null(RefusalCode(a));
        Assert.Null(RefusalCode(b));
        Assert.Equal(0, rig.Server.StrictEventCount("duplicate_login_kick"));
        Assert.False(rig.Server.IsConnectionClosed(0));
        Assert.False(rig.Server.IsConnectionClosed(1));
        Assert.Equal(2, rig.Server.GetUserState(0));
        Assert.Equal(2, rig.Server.GetUserState(1));
    }

    [Fact]
    public async Task The_same_account_may_log_in_again_once_the_old_connection_is_gone()
    {
        using var rig = new StrictRig();
        FakeProtocolClient first = await rig.LoginAsync("player_01");
        first.Dispose();
        await rig.WaitEventAsync("connection_closed");

        FakeProtocolClient second = await rig.LoginAsync("player_01");

        Assert.Null(RefusalCode(second));
        Assert.Equal(0, rig.Server.StrictEventCount("duplicate_login_kick"));
        Assert.False(rig.Server.IsConnectionClosed(1));
        Assert.Equal(2, rig.Server.GetUserState(1));
    }

    [Fact]
    public async Task After_a_duplicate_kick_the_account_can_log_in_again_normally()
    {
        using var rig = new StrictRig();
        FakeProtocolClient first = await rig.TownAsync("player_01");
        FakeProtocolClient second = await rig.ConnectAsync();
        await second.LoginAsync("player_01");
        Assert.True(await first.WaitPeerClosedAsync());
        Assert.True(await second.WaitPeerClosedAsync());
        await rig.WaitEventAsync("connection_closed", 2);

        FakeProtocolClient third = await rig.LoginAsync("player_01");

        Assert.Null(RefusalCode(third));
        Assert.Equal(1, rig.Server.StrictEventCount("duplicate_login_kick"));
        Assert.Equal(2, rig.Server.GetUserState(2));
    }

    [Fact]
    public async Task A_login_before_any_character_choice_also_counts_as_a_logged_in_connection()
    {
        // 旧连接只登录、没选角(状态 2)也算"已登录的连接"
        using var rig = new StrictRig();
        FakeProtocolClient first = await rig.LoginAsync("player_01");
        FakeProtocolClient second = await rig.ConnectAsync();

        await second.LoginAsync("player_01");

        Assert.True(await first.WaitPeerClosedAsync());
        Assert.True(await second.WaitPeerClosedAsync());
        Assert.Equal(1, rig.Server.StrictEventCount("duplicate_login_kick"));
    }

    [Fact]
    public async Task A_connection_that_never_logged_in_is_not_a_duplicate_of_anything()
    {
        using var rig = new StrictRig();
        FakeProtocolClient idle = await rig.ConnectAsync();
        FakeProtocolClient real = await rig.LoginAsync("player_01");

        Assert.Null(RefusalCode(real));
        Assert.False(rig.Server.IsConnectionClosed(0));
        Assert.Equal(0, rig.Server.GetUserState(0));
        Assert.Equal(2, rig.Server.GetUserState(1));
        GC.KeepAlive(idle);
    }

    [Fact]
    public async Task Default_mode_does_not_detect_duplicate_logins()
    {
        using var rig = new StrictRig(strict: false);
        FakeProtocolClient first = await rig.LoginAsync("player_01");
        FakeProtocolClient second = await rig.LoginAsync("player_01");

        Assert.Null(RefusalCode(first));
        Assert.Null(RefusalCode(second));
        Assert.Empty(first.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId));
        Assert.Empty(second.FramesOf(PacketClass.Noti, SessionLifecyclePayloads.DisconnectReasonPacketId));
    }

    [Fact]
    public void The_duplicate_login_codes_and_reasons_are_the_ledger_values()
    {
        Assert.Equal(0x12, FakeStrictRules.DuplicateLoginCode);
        Assert.Equal(0x0c, FakeStrictRules.DuplicateOldReason);
        Assert.Equal(2, FakeStrictRules.DuplicateNewReason);
    }

    [Fact]
    public void The_login_identity_is_the_user_name_digest_and_falls_back_to_the_token()
    {
        byte[] payload = LoginPayload("alice", "tok");
        byte[] sameName = LoginPayload("alice", "other-token");
        byte[] otherName = LoginPayload("bob", "tok");
        byte[] noName = LoginPayload(string.Empty, "tok");
        byte[] noNameSameToken = LoginPayload(string.Empty, "tok");
        byte[] noNameOtherToken = LoginPayload(string.Empty, "tok2");

        Assert.Equal(FakeGameChannelServer.ParseLoginIdentity(payload), FakeGameChannelServer.ParseLoginIdentity(sameName));
        Assert.NotEqual(FakeGameChannelServer.ParseLoginIdentity(payload), FakeGameChannelServer.ParseLoginIdentity(otherName));
        Assert.Equal(FakeGameChannelServer.ParseLoginIdentity(noName), FakeGameChannelServer.ParseLoginIdentity(noNameSameToken));
        Assert.NotEqual(FakeGameChannelServer.ParseLoginIdentity(noName), FakeGameChannelServer.ParseLoginIdentity(noNameOtherToken));
        // 摘要是 SHA-256 的 64 位十六进制,不含明文
        string identity = FakeGameChannelServer.ParseLoginIdentity(payload);
        Assert.Equal(64, identity.Length);
        Assert.DoesNotContain("alice", identity, StringComparison.OrdinalIgnoreCase);
        Assert.Null(FakeGameChannelServer.ParseLoginIdentity(null));
        Assert.Null(FakeGameChannelServer.ParseLoginIdentity(new byte[5]));
        Assert.Null(FakeGameChannelServer.ParseLoginIdentity(LoginPayload(string.Empty, string.Empty)));
    }

    /// <summary>登录载荷的开头:u32 补丁时间、u32 令牌长度加令牌、u32 用户名长度加用户名,后面补零(身份解析只读这三段)。</summary>
    private static byte[] LoginPayload(string userName, string token)
    {
        byte[] tokenBytes = System.Text.Encoding.ASCII.GetBytes(token);
        byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(userName);
        var bytes = new List<byte>();
        bytes.AddRange(new byte[4]);
        bytes.AddRange(BitConverter.GetBytes(tokenBytes.Length));
        bytes.AddRange(tokenBytes);
        bytes.AddRange(BitConverter.GetBytes(nameBytes.Length));
        bytes.AddRange(nameBytes);
        bytes.AddRange(new byte[16]);
        return bytes.ToArray();
    }
}
