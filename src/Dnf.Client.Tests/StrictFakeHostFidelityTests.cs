using System.Linq;
using Dnf.NetFake;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// 严格假服与真服抓帧的保真度,从宿主日志这一侧验证(假服自己的载荷布局由 Dnf.NetFake.Tests 的 StrictNoticeTailTests 钉住)。
/// </summary>
public sealed class StrictFakeHostFidelityTests
{
    /// <summary>
    /// T-L 离线核对:真服的新房间起始地图通知(0/29)读完所有字段之后恒剩 4 字节,宿主日志 <c>RoomEntered … tail=</c> 打的是剩余字节数减去健康基线 4,健康值是 0。
    /// 严格假服的 0/29(换房之后的那一条)同样带这 4 个字节;默认模式的合成载荷是 0(日志 <c>tail=-4</c>),另有既有测试钉着,这里不碰。
    /// </summary>
    [Fact]
    public void Strict_fake_new_room_notice_shows_tail_0_in_the_host_net_log_and_the_run_still_succeeds()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true });

        rig.PumpUntil(() => rig.Driver.Finished, "多房间一局跑完并回城");
        Assert.True(rig.Driver.Succeeded, rig.Diagnostics());

        string[] entered = rig.SnapshotLogs()
            .Where(l => l.StartsWith("DNF_NET stage=combat", System.StringComparison.Ordinal) && l.Contains("RoomEntered"))
            .ToArray();
        Assert.Single(entered);
        Assert.Contains(" tail=0 ", entered[0] + " ");
        Assert.DoesNotContain("trailing=", entered[0]);
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_ok"));
    }
}
