using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网副本控制器公开的 <see cref="OnlineDungeonFlowController.IsDisconnected"/>(S-03:宿主退出时据此不再等回城)。
/// 与各阶段自己判断"断线"用的是同一个条件:控制器自己记下的断线事件,或端口报告的断线标志,任一为真都算断线。
/// </summary>
public sealed class OnlineDungeonFlowIsDisconnectedTests
{
    [Fact]
    public void A_fresh_controller_on_a_live_port_is_not_disconnected()
    {
        using var rig = new Rig();

        Assert.False(rig.Port.IsDisconnected);
        Assert.False(rig.Ctrl.IsDisconnected);
    }

    [Fact]
    public void The_port_flag_alone_counts_without_any_disconnect_event()
    {
        // 端口说连接已关(会话释放、对端关闭、帧层出错),但没有事件到达:照样算断线
        using var rig = new Rig();

        rig.Port.IsDisconnected = true;

        Assert.True(rig.Ctrl.IsDisconnected);
    }

    [Fact]
    public void A_disconnect_event_alone_counts_while_the_port_still_says_connected()
    {
        // 控制器自己记下的断线事件为真,而端口还说"没断":也算断线
        using var rig = new Rig();

        rig.Port.RaiseDisconnectedEventOnly();

        Assert.False(rig.Port.IsDisconnected);
        Assert.True(rig.Ctrl.IsDisconnected);
    }

    [Fact]
    public void A_full_disconnect_counts_while_the_controller_is_idle()
    {
        // 与真断线一致(置标志 + 关对端 + 事件):空闲时也是断线
        using var rig = new Rig();
        Assert.Equal(OnlineDungeonFlowPhase.Idle, rig.Ctrl.Phase);

        rig.Port.TriggerDisconnect();

        Assert.True(rig.Ctrl.IsDisconnected);
    }
}
