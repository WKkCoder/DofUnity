using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// S-3 D1:<c>RoomEntered</c> 日志行不再直接打"起始地图读完之后载荷里剩的字节数"(<c>trailing=</c>),改打它减去健康基线 4 的有符号差(<c>tail=</c>):
/// 0 是健康(真服的 0/29 恒剩 4 字节包尾校验),正数是多出的字节,负数是少于 4。
/// 表里的期望值都是手算的 N - 4,不调用被测的减法。
/// </summary>
public sealed class OnlineCombatLogTailTests
{
    private static OnlineCombatEvent RoomEntered(int trailingBytes)
    {
        // 与 OnlineDungeonCombat.EnterRoom 里 Raise(RoomEntered, -1, None, Accepted, None, -1, trailing) 同形:第 1 房、两只怪、累计 5 只
        return new OnlineCombatEvent(
            OnlineCombatEventKind.RoomEntered, -1, -1, OnlineCombatBlock.None, OnlineCombatFrameVerdict.Accepted,
            OnlineCombatSettlementPart.None, PacketClass.Noti, -1, 5, 3, 3, 1, 2, -1, trailingBytes);
    }

    [Theory]
    [InlineData(0, "tail=-4")]      // 一个尾巴字节都没剩(合成载荷、或真服的包尾校验没带)
    [InlineData(1, "tail=-3")]
    [InlineData(3, "tail=-1")]      // 比健康值少 1 字节
    [InlineData(4, "tail=0")]       // 健康基线:真服的 0/29 恒剩 4 字节
    [InlineData(5, "tail=1")]       // 多出 1 字节
    [InlineData(9, "tail=5")]
    [InlineData(100, "tail=96")]
    public void The_room_entered_line_prints_the_signed_difference_to_the_healthy_baseline(int remaining, string expectedField)
    {
        string line = OnlineCombatLog.Event(RoomEntered(remaining));

        Assert.Equal(
            "DNF_NET stage=combat event=RoomEntered room=1 roomMonsters=2 " + expectedField + " total=5",
            line);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(7)]
    public void The_room_entered_line_never_prints_the_old_trailing_field(int remaining)
    {
        string line = OnlineCombatLog.Event(RoomEntered(remaining));

        Assert.DoesNotContain("trailing", line);
        Assert.Contains(" tail=", line);
    }

    [Fact]
    public void The_healthy_baseline_is_the_four_byte_tail_checksum_of_the_real_start_map_notice()
    {
        // T-L 4.(c)(d):真服 11 份 0/29 读完所有字段之后各恒剩 4 字节
        Assert.Equal(4, OnlineCombatLog.HealthyTrailingBytes);
    }

    [Fact]
    public void Only_the_room_entered_line_carries_the_tail_field()
    {
        // 其余事件(例:击杀、结算到达)与剩余字节数无关,不带 tail=
        var kill = new OnlineCombatEvent(
            OnlineCombatEventKind.KillSent, 0, 9100, OnlineCombatBlock.None, OnlineCombatFrameVerdict.Accepted,
            OnlineCombatSettlementPart.None, PacketClass.Noti, -1, 3, 1, 0, 0, 3, -1, -1);

        Assert.Equal("DNF_NET stage=combat event=KillSent local=0 sent=1 confirmed=0 total=3", OnlineCombatLog.Event(kill));
    }
}
