using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 通用故障旋钮 <c>SilentCommands</c>(这些命令假服不回也不处理)与 <c>RejectedCommands</c>(只回 <c>[0, 码]</c> 的拒绝):
/// 默认空、对行为没有影响;不属于严格模式的规则,但两种模式下都生效,用来触发"进副本命令没有回应/被拒"这类客户端失败路径。
/// </summary>
public sealed class FakeFaultKnobTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_silenced_command_gets_no_reply_and_other_commands_still_work(bool strict)
    {
        using var rig = new StrictRig(s => s.SilentCommands.Add(15), strict: strict);
        FakeProtocolClient client = strict ? await rig.TownAsync() : await rig.ConnectAsync();

        await client.SendAsync(15);

        Assert.Equal(0, await client.ReadForAsync(150));
        await client.SendAndWaitAsync(38, TownAreaPayloads.BuildSetUserArea(1, 0, 400, 300), 2);
        if (strict)
        {
            Assert.Equal(3, rig.Server.GetUserState(0));   // 命令在严格规则之前就被吞了:状态没动
            Assert.Equal(1, rig.Server.StrictEventCount("fault_silenced"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_rejected_command_gets_a_class_1_reply_with_the_code_and_nothing_else(bool strict)
    {
        using var rig = new StrictRig(s => s.RejectedCommands[16] = 5, strict: strict);
        FakeProtocolClient client = strict ? await rig.TownAsync() : await rig.ConnectAsync();
        if (strict)
        {
            await client.SendAndWaitAsync(15, null, 1);   // 开始游戏没被拒
        }

        await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 1);

        DecodedFrame reply = client.FramesOf(PacketClass.Cmd, 16).Single();
        Assert.Equal(0, reply.Payload[0]);
        Assert.Equal(5, reply.Payload[1]);
        Assert.Empty(client.FramesOf(PacketClass.Noti, 28));
        Assert.Empty(client.FramesOf(PacketClass.Noti, 29));
        if (strict)
        {
            Assert.Equal(5, rig.Server.GetUserState(0));
            Assert.Equal(1, rig.Server.StrictEventCount("fault_rejected"));
            Assert.Equal(1, rig.Clock.PendingCount);                       // 只有保活:选副本没走严格逻辑,没起装载超时
            Assert.Equal(0, rig.Server.StrictEventCount("load_timer_armed_start_room"));
        }
    }

    [Fact]
    public async Task Rejecting_start_game_in_strict_mode_leaves_the_user_in_town()
    {
        using var rig = new StrictRig(s => s.RejectedCommands[15] = 0x13);
        FakeProtocolClient client = await rig.TownAsync();

        await client.SendAndWaitAsync(15, null, 1);

        Assert.Equal(3, rig.Server.GetUserState(0));
        DecodedFrame reply = client.FramesOf(PacketClass.Cmd, 15).Single();
        Assert.Equal(0x13, reply.Payload[1]);
    }

    [Fact]
    public async Task Silencing_select_dungeon_in_strict_mode_leaves_the_user_in_the_battle_field_state()
    {
        using var rig = new StrictRig(s => s.SilentCommands.Add(16));
        FakeProtocolClient client = await rig.TownAsync();
        await client.SendAndWaitAsync(15, null, 1);

        await client.SendAsync(16, StrictRig.SelectDungeonPayload());

        Assert.Equal(0, await client.ReadForAsync(150));
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timer_armed_start_room"));
    }

    [Fact]
    public void The_knobs_are_empty_by_default()
    {
        var scenario = new FakeChannelScenario();

        Assert.Empty(scenario.SilentCommands);
        Assert.Empty(scenario.RejectedCommands);
        Assert.False(scenario.Strict.Enabled);
    }
}
