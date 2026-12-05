using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网进副本控制器不会把本机算出来的伤害带进击杀命令:宿主给战斗跑器的选项是 <c>{ StopOnServerReturn, CalibrationLog }</c> 的形状(没有任何载荷工厂),
/// 控制器复制选项时只原样搬载荷工厂(没有就是没有),所以真跑一局、报一只怪的击杀,发出去的就是缺省拼法——54 字节、攻击记录 0 条。
/// 这是神枪手线 M4W 的网络安全核对留下的一道闸(与 Net 测试里的同名一条配对):本机伤害(带上下文的公式伤害、伤害总数)只在本机用,服务端自己结算;
/// 将来有人要上报攻击记录,这条会先失败——请先读 M4 线接线交接里关于联网上报的那一条,再改这条。全部用合成数据。
/// </summary>
public sealed class OnlineDungeonKillPayloadPinTests
{
    [Fact]
    public void Host_shaped_combat_options_make_the_flow_send_the_default_kill_payload_with_no_attack_record()
    {
        var host = new OnlineDungeonCombatOptions { StopOnServerReturn = true, CalibrationLog = true, PollInterval = TimeSpan.FromMilliseconds(10) };
        Assert.Null(host.KillPayload);                                          // 宿主的选项形状:没有载荷工厂(宿主源码里没有任何地方给它赋值)
        using var rig = new Rig4(o => o.CombatOptions = host);
        ServeRoomDungeon(rig, 2);
        EnterDungeon(rig);
        OnlineDungeonCombatRunner runner = rig.LastContext.CombatRunner;

        Assert.True(runner.PostKill(0, 0));
        rig.PumpControllerUntil(() => runner.Machine.Confirmed == 1, 4000);

        (PacketClass Class, int PacketId, byte[] Payload) kill = rig.Port.Commands.Single(c => c.Class == PacketClass.Cmd && c.PacketId == OnlineDungeonCombat.KillPacketId);
        Assert.Equal(OnlineCombatPayloads.KillBaseLength, kill.Payload.Length);              // 54 字节
        Assert.Equal(0, kill.Payload[20]);                                                   // 攻击记录条数 0
        ushort mobId = (ushort)(kill.Payload[0] | (kill.Payload[1] << 8));
        Assert.Equal(OnlineCombatPayloads.BuildKill(mobId), kill.Payload);                   // 与缺省拼法逐字节相同
    }
}
