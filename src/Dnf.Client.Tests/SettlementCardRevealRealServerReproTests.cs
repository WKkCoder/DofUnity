using Dnf.NetFake;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-6 的真服复现(R-12,2026-12-02):联网结算菜单在选牌 1/74"发送完成"的那一拍就放行,自动驱动 49 毫秒后发了 1/75;
/// 真服在翻牌结束之前对 1/75 完全不理(不回包、不改状态、不推回城信号),宿主 5 秒后 <c>eplp_timeout</c> 走统一离开的回退,自动驱动因此收场失败。
/// <para>
/// 这里用严格假服(翻牌等待取严格缺省 4000 毫秒,与真服读数一致)加控制器的缺省选项,把整局从登录跑到结算后回城:
/// 控制器没有等翻牌就发 1/75 时,这条测试红(1/75 被假服"过早"忽略、<c>eplp_timeout</c>、自动驱动失败);
/// 控制器等够翻牌时间之后才放行菜单,这条测试绿(1/75 被受理,回城信号来自 1/75 之后,没有 1/45 回退)。
/// </para>
/// 真实时钟、真回环 TCP:假服 4 秒加控制器缺省 5 秒,这一条在墙钟上要多等 5 秒左右。
/// </summary>
public sealed class SettlementCardRevealRealServerReproTests
{
    private const int StateTown = 3;

    [Fact]
    public void Real_server_repro_R12_the_return_to_town_1_75_after_1_74_is_accepted_when_the_fake_reveals_in_4000_ms_and_the_controller_uses_its_defaults()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.CardRevealMs = FakeStrictOptions.DefaultCardRevealMs);
        var options = new LeavePathRigOptions { CardRevealWaitMs = null };   // 控制器用它自己的缺省选项
        using var rig = new LeavePathRig(scenario, options);

        rig.PumpUntil(() => rig.Driver.Finished, "自动驾驶走完一局并回城", timeoutMs: 60_000);

        Assert.True(rig.Driver.Succeeded, rig.Diagnostics());
        Assert.Equal(0, rig.Server.StrictEventCount("eplp_ignored_early"));   // 没有把 1/75 发进翻牌窗口
        Assert.Equal(1, rig.CommandCount(74));
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));                                  // 没走统一离开的回退
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));          // 是 1/75 把服务端从 5 拉回 3
        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.LogHasPrefix("DNF_ONLINE stage=settle event=fail reason=eplp_timeout"), rig.Diagnostics());
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=confirmed "), rig.Diagnostics());
    }
}
