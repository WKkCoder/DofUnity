using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 2:放弃回城(1/45)之后推给自己的应答序列,按真服观察(R-4、R-5:E-422 的更正)逐帧钉住——
/// 按序 0/9、0/24、0/3、0/36、0/2,没有 0/23;整帧总长依次 32、31、23、27、72;除 0/24 外都在 561 信封里。
/// 各帧载荷内容是全零的定长占位(真服没记下内容,只记了长度),这是猜测。
/// </summary>
public sealed class StrictGiveUpSequenceTests
{
    private const int EnvelopeId = 0x231;

    private static async Task<List<SessionEvent>> GiveUpAsync(StrictRig rig, FakeProtocolClient client)
    {
        int before = client.Session.Events.Count;
        await client.SendAndWaitAsync(45, null, 5);
        // 内层副本跟在信封之后到达:等最后一个内层副本(0/2)也进了事件表
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (StrictRig.InboundSince(client, before).Count < 9 && watch.ElapsedMilliseconds < 5000)
        {
            await client.ReadForAsync(20);
        }
        return StrictRig.InboundSince(client, before);
    }

    [Fact]
    public async Task Give_up_pushes_0_9_then_0_24_then_0_3_then_0_36_then_0_2_in_that_order()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        List<SessionEvent> events = await GiveUpAsync(rig, client);

        // 信封外层帧与它的内层副本成对出现;0/24 是直接帧
        Assert.Equal(new[] { EnvelopeId, 9, 24, EnvelopeId, 3, EnvelopeId, 36, EnvelopeId, 2 }, events.ConvertAll(e => e.PacketId));
        Assert.All(events, e => Assert.Equal(PacketClass.Noti, e.PacketClass));
    }

    [Fact]
    public async Task The_frame_totals_are_32_31_23_27_and_72()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        List<SessionEvent> events = await GiveUpAsync(rig, client);

        Assert.Equal(9, events.Count);
        Assert.Equal(32, events[1].FrameLength);   // 0/9 内层整帧
        Assert.Equal(31, events[2].FrameLength);   // 0/24 直接帧
        Assert.Equal(23, events[4].FrameLength);   // 0/3 内层整帧
        Assert.Equal(27, events[6].FrameLength);   // 0/36 内层整帧
        Assert.Equal(72, events[8].FrameLength);   // 0/2 内层整帧
        Assert.Equal("信封内层", events[1].Note);
        Assert.Equal("信封内层", events[8].Note);
    }

    /// <summary>
    /// 放弃窗口各帧的线上载荷长度 = 整帧总长 − 15 字节帧头:0/9 → 17、0/24 → 16、0/3 → 8、0/36 → 12、0/2 → 57
    /// (T-L 4.(e) 更正了 NOTES 里的 25 与 66:那是拿 6 字节头算的)。0/9 与 0/2 是压缩的内层(存储块 zlib:11 字节开销加明文 6、46 字节),
    /// 0/24 的 16 = 12 字节明文 + 4 字节包尾,0/3 与 0/36 是 8、12 字节的未压缩信封内层。总长(32、31、23、27、72)不变。
    /// </summary>
    [Fact]
    public async Task The_wire_payload_lengths_are_total_minus_15_header_17_16_8_12_and_57()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        List<SessionEvent> events = await GiveUpAsync(rig, client);

        Assert.Equal(9, events.Count);
        Assert.Equal(17, events[1].FrameLength - 15);   // 0/9
        Assert.Equal(16, events[2].FrameLength - 15);   // 0/24
        Assert.Equal(8, events[4].FrameLength - 15);    // 0/3
        Assert.Equal(12, events[6].FrameLength - 15);   // 0/36
        Assert.Equal(57, events[8].FrameLength - 15);   // 0/2
    }

    [Fact]
    public async Task The_two_compressed_inner_frames_inflate_to_6_and_46_bytes_and_the_others_are_not_compressed()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        await GiveUpAsync(rig, client);

        DecodedFrame nine = client.FramesOf(PacketClass.Noti, 9).Last();
        DecodedFrame two = client.FramesOf(PacketClass.Noti, 2).Last();
        DecodedFrame three = client.FramesOf(PacketClass.Noti, 3).Last();
        DecodedFrame thirtySix = client.FramesOf(PacketClass.Noti, 36).Last();

        Assert.True(nine.WasCompressed);
        Assert.Equal(6, nine.Payload.Length);
        Assert.True(two.WasCompressed);
        Assert.Equal(46, two.Payload.Length);
        Assert.False(three.WasCompressed);
        Assert.Equal(8, three.Payload.Length);
        Assert.False(thirtySix.WasCompressed);
        Assert.Equal(12, thirtySix.Payload.Length);
        // 占位内容全零
        Assert.All(nine.Payload, b => Assert.Equal(0, b));
        Assert.All(two.Payload, b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task There_is_no_0_23_in_the_strict_give_up_reply()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        Assert.Empty(client.FramesOf(PacketClass.Noti, 23));

        await GiveUpAsync(rig, client);

        Assert.Empty(client.FramesOf(PacketClass.Noti, 23));
        Assert.Single(client.FramesOf(PacketClass.Noti, 24));
    }

    [Fact]
    public async Task Four_of_the_five_frames_travel_inside_561_envelopes_and_only_the_0_24_is_a_direct_frame()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();

        List<SessionEvent> events = await GiveUpAsync(rig, client);

        // 外层信封 4 个;每个信封后面跟一条"信封内层"副本;0/24 不是副本
        Assert.Equal(4, events.FindAll(e => e.PacketId == EnvelopeId).Count);
        Assert.Equal(4, events.FindAll(e => e.Note == "信封内层").Count);
        Assert.Equal(new[] { 9, 3, 36, 2 }, events.FindAll(e => e.Note == "信封内层").ConvertAll(e => e.PacketId));
        SessionEvent direct = events.Single(e => e.PacketId == 24);
        Assert.NotEqual("信封内层", direct.Note);
    }

    [Fact]
    public async Task The_town_users_notice_names_the_town_village_and_area()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        await GiveUpAsync(rig, client);

        DecodedFrame areaUsers = client.FramesOf(PacketClass.Noti, 24).Single();

        Assert.True(TownAreaPayloads.TryParseAreaUsers(areaUsers.Payload, out AreaUsersNotice notice));
        Assert.Equal(rig.Scenario.TownVillage, notice.Village);
        Assert.Equal(rig.Scenario.TownArea, notice.Area);
        Assert.Single(notice.Entries);
        Assert.Equal(rig.Scenario.CharacterUniqueId, notice.Entries[0].UniqueId);
    }

    [Fact]
    public async Task Give_up_in_default_mode_still_replies_0_23_and_0_24_only()
    {
        using var rig = new StrictRig(strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();
        int before = client.Session.Events.Count;

        await client.SendAndWaitAsync(45, null, 2);

        List<SessionEvent> events = StrictRig.InboundSince(client, before);
        Assert.Equal(new[] { 23, 24 }, events.ConvertAll(e => e.PacketId));
    }

    [Fact]
    public async Task Every_give_up_pushes_the_whole_sequence_again()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        for (int round = 0; round < 3; round++)
        {
            await rig.EnterDungeonAsync(client);
            List<SessionEvent> events = await GiveUpAsync(rig, client);
            Assert.Equal(9, events.Count);
            Assert.Equal(3, rig.Server.GetUserState(0));
        }
    }
}
