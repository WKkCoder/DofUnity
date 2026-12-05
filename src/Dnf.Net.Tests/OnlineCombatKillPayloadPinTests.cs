using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 联网战斗的击杀命令不带本机算出来的伤害:没有配置载荷工厂的战斗(宿主就是这样跑的)每一条击杀命令都是缺省拼法——
/// 54 字节、没有击杀者、攻击记录 0 条(第 20 字节的条数为 0)、其余固定字段全零。
/// 这是神枪手线 M4W(射击链接上增益九条)的网络安全核对留下的一道闸:本机伤害(带上下文的公式伤害、伤害总数、飘字数)只在本机用,服务端自己结算,
/// 本机数字不得进任何命令载荷。将来有人要在击杀命令里上报攻击记录(<see cref="OnlineCombatAttack"/>),这条会先失败——
/// 请先读 M4 线接线交接里关于联网上报的那一条,想清楚服务端的校验(伤害值的合规性、反作弊计数)再改这条与这里的结论。
/// 怪编号全是合成值。
/// </summary>
public class OnlineCombatKillPayloadPinTests
{
    [Fact]
    public async Task A_run_without_a_configured_kill_payload_sends_every_kill_as_the_default_payload_with_no_attack_record()
    {
        Assert.Null(new OnlineDungeonCombatOptions().KillPayload);             // 选项的缺省:没有载荷工厂
        var rig = new CombatRig(3);

        for (int i = 0; i < 3; i++)
        {
            await rig.KillAndRead(i);
        }

        Assert.Equal(3, rig.Port.Sent.Count);
        for (int i = 0; i < 3; i++)
        {
            (PacketClass cls, ushort id, byte[] payload) = rig.Port.Sent[i];
            Assert.Equal((PacketClass.Cmd, OnlineDungeonCombat.KillPacketId), (cls, id));
            Assert.Equal(OnlineCombatPayloads.KillBaseLength, payload.Length);              // 54 字节:21 字节头 + 33 字节尾,中间没有攻击记录
            Assert.Equal(0, payload[20]);                                                   // 攻击记录条数 0
            Assert.Equal(OnlineCombatPayloads.BuildKill((ushort)rig.Ids[i]), payload);      // 与缺省拼法逐字节相同(击杀者 0xFFFF、位置 0、其余全零)
        }
    }
}
