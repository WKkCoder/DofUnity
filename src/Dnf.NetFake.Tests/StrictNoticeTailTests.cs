using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式的保真补充:副本通知 0/27、0/28、0/29(含换房之后的 0/29)读完所有字段之后各剩 4 字节——
/// T-L 离线核对 4.(c)(d) 对 11 份真服抓帧的观察(直连帧的包尾校验),宿主日志 <c>RoomEntered … tail=</c>(剩余字节数减去健康基线 4)的健康值是 0 而不是 -4。
/// 假服在严格模式下补 4 个全零字节(内容真服没记下,是猜测);默认模式的字节一个都不变(仍是 0,另有基线摘要测试钉着)。
/// </summary>
public sealed class StrictNoticeTailTests
{
    private static async Task<FakeProtocolClient> InGridRoomAAsync(StrictRig rig)
    {
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        return client;
    }

    [Fact]
    public async Task Strict_0_27_0_28_0_29_each_leave_4_trailing_bytes_after_the_parser_reads_every_field()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        Assert.True(DungeonStartParser.TryParse(client.FramesOf(PacketClass.Noti, 27).Last().Payload, out DungeonStartNotice start));
        Assert.True(DungeonInfoParser.TryParse(client.FramesOf(PacketClass.Noti, 28).Last().Payload, out DungeonInfoNotice info));
        Assert.True(StartMapParser.TryParse(client.FramesOf(PacketClass.Noti, 29).Last().Payload, out StartMapNotice map));

        Assert.Equal(4, start.TrailingByteCount);
        Assert.Equal(4, info.TrailingByteCount);
        Assert.Equal(4, map.TrailingByteCount);
    }

    [Fact]
    public async Task Strict_payload_lengths_are_the_default_ones_plus_4()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        // 手算:0/27 = 11 + 4;0/28 = 13 + 4;0/29(默认剧本两只怪)= 17 + 16×2 + 4
        Assert.Equal(15, client.FramesOf(PacketClass.Noti, 27).Last().Payload.Length);
        Assert.Equal(17, client.FramesOf(PacketClass.Noti, 28).Last().Payload.Length);
        Assert.Equal(53, client.FramesOf(PacketClass.Noti, 29).Last().Payload.Length);
    }

    [Fact]
    public async Task Strict_0_29_after_a_successful_move_also_leaves_4_trailing_bytes()
    {
        using var rig = new StrictRig(StrictRig.UseGridMaze);
        FakeProtocolClient client = await InGridRoomAAsync(rig);

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);

        List<DecodedFrame> maps = client.FramesOf(PacketClass.Noti, 29);
        Assert.Equal(2, maps.Count);
        Assert.True(StartMapParser.TryParse(maps[1].Payload, out StartMapNotice second));
        Assert.Equal(4, second.TrailingByteCount);
        Assert.Equal(2, second.Monsters.Count);   // 新房间 B 的两只怪照常读出
        Assert.Equal(53, maps[1].Payload.Length);
    }

    [Fact]
    public async Task Default_mode_notices_keep_no_trailing_bytes()
    {
        using var rig = new StrictRig(strict: false);
        FakeProtocolClient client = await rig.DungeonAsync();

        Assert.True(DungeonStartParser.TryParse(client.FramesOf(PacketClass.Noti, 27).Last().Payload, out DungeonStartNotice start));
        Assert.True(DungeonInfoParser.TryParse(client.FramesOf(PacketClass.Noti, 28).Last().Payload, out DungeonInfoNotice info));
        Assert.True(StartMapParser.TryParse(client.FramesOf(PacketClass.Noti, 29).Last().Payload, out StartMapNotice map));

        Assert.Equal(0, start.TrailingByteCount);
        Assert.Equal(0, info.TrailingByteCount);
        Assert.Equal(0, map.TrailingByteCount);
        Assert.Equal(11, client.FramesOf(PacketClass.Noti, 27).Last().Payload.Length);
        Assert.Equal(13, client.FramesOf(PacketClass.Noti, 28).Last().Payload.Length);
        Assert.Equal(49, client.FramesOf(PacketClass.Noti, 29).Last().Payload.Length);
    }
}
