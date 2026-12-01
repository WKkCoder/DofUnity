using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式的两个新故障旋钮(统一离开副本过程要用,审计 G-9、L-25、L-26):
/// <c>EplpRejectCode</c>——1/75 专用拒绝,回真服形状的 3 字节 <c>[0, 错误码, 命令]</c>,不动状态、不推回城信号;
/// <c>WithholdReturnString</c>——回城命令(1/45、执行类 1/75)照常受理、状态照常回城镇,但不推回城通知。
/// 两个旋钮都只在严格模式生效、默认关;默认模式的字节不变(那 12 条金标摘要由 <c>NetFakeDefaultModeGoldenTests</c> 钉着)。
/// </summary>
public sealed class StrictReturnKnobTests
{
    private const byte RefusedCode = 0x85;

    /// <summary>一间房的走廊剧本,再对严格选项做一点调整。</summary>
    private static Action<FakeChannelScenario> OneRoom(Action<FakeStrictOptions> tweak)
    {
        Action<FakeChannelScenario> corridor = StrictRig.Corridor(1);
        return scenario =>
        {
            corridor(scenario);
            tweak(scenario.Strict);
        };
    }

    /// <summary>进副本、清光唯一的一间房、交结算(1/49):用户状态 5,可以发结算菜单命令。</summary>
    private static async Task<FakeProtocolClient> SettledAsync(StrictRig rig)
    {
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        return client;
    }

    private static EplpReplyNotice LastEplpReply(FakeProtocolClient client)
    {
        DecodedFrame frame = client.FramesOf(PacketClass.Cmd, 75).Last();
        Assert.True(SettlementMenuPayloads.TryParseEplpReply(frame.Payload, out EplpReplyNotice reply), "1/75 的应答宿主解析器要认");
        return reply;
    }

    // ───────────────────────────── EplpRejectCode ─────────────────────────────

    [Fact]
    public async Task The_reject_knob_answers_1_75_with_the_three_byte_failure_shape_and_nothing_else()
    {
        using var rig = new StrictRig(OneRoom(o => o.EplpRejectCode = RefusedCode));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 1);

        DecodedFrame frame = client.FramesOf(PacketClass.Cmd, 75).Single();
        Assert.Equal(new byte[] { 0, RefusedCode, 2 }, frame.Payload.Take(3).ToArray());
        EplpReplyNotice reply = LastEplpReply(client);
        Assert.False(reply.Succeeded);
        Assert.Equal(RefusedCode, reply.ErrorCode);
        Assert.Equal(EplpCommand.ReturnToTown, reply.Command);
        Assert.Equal(0, await client.ReadForAsync(150));                   // 没有回城通知
        Assert.Equal(5, rig.Server.GetUserState(0));                       // 状态没动
        Assert.Equal(1, rig.Server.StrictEventCount("eplp_rejected"));
        Assert.Equal(0, rig.Server.StrictEventCount("settle_return"));
        Assert.False(client.Session.PeerClosed);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    public async Task The_reject_knob_echoes_the_command_the_client_sent_whatever_the_flag(byte flag, byte command)
    {
        using var rig = new StrictRig(OneRoom(o => o.EplpRejectCode = 1));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new[] { flag, command }, 1);

        EplpReplyNotice reply = LastEplpReply(client);
        Assert.False(reply.Succeeded);
        Assert.Equal(1, reply.ErrorCode);
        Assert.Equal((EplpCommand)command, reply.Command);
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task After_a_rejected_1_75_the_user_can_still_leave_with_1_45_and_enter_again()
    {
        using var rig = new StrictRig(OneRoom(o => o.EplpRejectCode = RefusedCode));
        FakeProtocolClient client = await SettledAsync(rig);
        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 1);
        Assert.Equal(5, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(45, null, 5);

        Assert.Equal(3, rig.Server.GetUserState(0));
        await rig.EnterDungeonAsync(client);
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Without_the_reject_knob_a_1_75_return_still_succeeds_and_pushes_the_return_signal()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);

        EplpReplyNotice reply = LastEplpReply(client);
        Assert.True(reply.Succeeded);
        Assert.Equal(1, reply.Flag);
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_rejected"));
    }

    [Fact]
    public async Task The_reject_knob_does_nothing_when_strict_mode_is_off()
    {
        using var rig = new StrictRig(s => s.Strict.EplpRejectCode = RefusedCode, strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);   // 默认模式:成功应答 + 0/23 + 0/24

        EplpReplyNotice reply = LastEplpReply(client);
        Assert.True(reply.Succeeded);
        Assert.Equal(1, reply.Flag);
        Assert.Single(client.FramesOf(PacketClass.Noti, 23));
        Assert.Single(client.FramesOf(PacketClass.Noti, 24));
    }

    // ───────────────────────────── WithholdReturnString ─────────────────────────────

    [Fact]
    public async Task The_withhold_knob_accepts_1_45_returns_the_state_to_town_and_pushes_nothing()
    {
        using var rig = new StrictRig(s => s.Strict.WithholdReturnString = true);
        FakeProtocolClient client = await rig.DungeonAsync();
        int events = client.Session.Events.Count;

        await client.SendAsync(45);
        await rig.WaitEventAsync("return_withheld");

        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(0, await client.ReadForAsync(150));
        Assert.Empty(StrictRig.InboundSince(client, events));
        Assert.Empty(client.FramesOf(PacketClass.Noti, 24));
        Assert.Empty(client.FramesOf(PacketClass.Noti, 23));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.False(client.Session.PeerClosed);
    }

    [Fact]
    public async Task After_a_withheld_return_the_user_can_enter_again_from_town()
    {
        using var rig = new StrictRig(s => s.Strict.WithholdReturnString = true);
        FakeProtocolClient client = await rig.DungeonAsync();
        await client.SendAsync(45);
        await rig.WaitEventAsync("return_withheld");
        Assert.Equal(3, rig.Server.GetUserState(0));

        await rig.EnterDungeonAsync(client);

        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task The_withhold_knob_on_an_executing_1_75_replies_success_but_pushes_no_return_signal()
    {
        using var rig = new StrictRig(OneRoom(o => o.WithholdReturnString = true));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 1);

        EplpReplyNotice reply = LastEplpReply(client);
        Assert.True(reply.Succeeded);
        Assert.Equal(1, reply.Flag);
        Assert.Equal(EplpCommand.ReturnToTown, reply.Command);
        Assert.Equal(0, await client.ReadForAsync(150));
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(1, rig.Server.StrictEventCount("return_withheld"));
        Assert.Empty(client.FramesOf(PacketClass.Noti, 24));
    }

    [Fact]
    public async Task The_withhold_knob_leaves_the_non_executing_1_75_variants_alone()
    {
        using var rig = new StrictRig(OneRoom(o => o.WithholdReturnString = true));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new byte[] { 2, 2 }, 1);        // 仅界面同步
        await client.SendAndWaitAsync(75, new byte[] { 1, 3 }, 3);        // 神秘商店:照旧回应与推送(默认派发路径)

        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("return_withheld"));
    }

    [Fact]
    public async Task When_both_knobs_are_set_the_rejection_wins_for_1_75()
    {
        using var rig = new StrictRig(OneRoom(o =>
        {
            o.EplpRejectCode = RefusedCode;
            o.WithholdReturnString = true;
        }));
        FakeProtocolClient client = await SettledAsync(rig);

        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 1);

        Assert.False(LastEplpReply(client).Succeeded);
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("return_withheld"));
    }

    [Fact]
    public async Task The_withhold_knob_does_nothing_when_strict_mode_is_off()
    {
        using var rig = new StrictRig(s => s.Strict.WithholdReturnString = true, strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();
        int before = client.Session.Events.Count;

        await client.SendAndWaitAsync(45, null, 2);                       // 默认模式:0/23 + 0/24

        Assert.Equal(new[] { 23, 24 }, StrictRig.InboundSince(client, before).ConvertAll(e => e.PacketId));
    }

    [Fact]
    public async Task Without_the_withhold_knob_the_full_return_sequence_is_still_pushed()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        await client.SendAndWaitAsync(45, null, 5);

        Assert.Single(client.FramesOf(PacketClass.Noti, 24));
        Assert.Equal(0, rig.Server.StrictEventCount("return_withheld"));
    }

    [Fact]
    public void Both_knobs_are_off_by_default()
    {
        var options = new FakeStrictOptions();

        Assert.Null(options.EplpRejectCode);
        Assert.False(options.WithholdReturnString);
    }
}
