using System.Text;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 探针 <c>orchestrated</c> 进城成功后的三行(<see cref="OnlineEntryProbeLines.Format"/>)在"没有被拒帧"时的金样:整行字面量(含 PROBE_ITEMS),恰好三行、次序不变。
/// 这个文件只用"被拒帧归因"之前就有的接口,所以把它原样放进改动前的树里同样通过——字面量就是改动前的输出(再用手算的计数逐项核对过),
/// 在改动后的树里通过则说明 n=0 时三行与以前逐字节一致。全是合成脚本,不连任何东西。
/// </summary>
public sealed class OnlineEntryProbeLinesGoldenTests
{
    private const int SpaceId = 13;
    private const int HotkeyId = 452;
    private const int CeraId = 53;

    private static byte[] NotiDirect(int id, byte[] body)
    {
        return DungeonEntryWire.Notice((ushort)id, DirectFramePayload(body, id));
    }

    private static ItemSpec AvatarItem(int slot, long itemId)
    {
        ItemSpec spec = Item(slot, itemId);
        spec.SocketBlock = Socket();
        spec.ExpansionBlock = Expansion();
        return spec;
    }

    // ======== 合成结果:解析成功的帧 + 一个不认识的帧,没有任何被拒帧 ========

    [Fact]
    public void A_synthetic_result_with_only_parsed_frames_prints_exactly_the_three_historical_lines()
    {
        // 背包包(1 件物品,货币三项都在)+ 0/53 货币包 + 一个包号不认识的帧:parsed=2、seen=3、没有被拒的
        byte[] cera = new NoticePayloadBuilder().U8(1).U32(10).U32(20).U32(30).ToArray();   // 13 字节正文:标志 + 点券 + 里程 + 点券点
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[]
        {
            FrameOf(ClassNoti, 13, DirectFramePayload(BagSpacePacket(8, 100, 200, 300, Item(5, ItemB)), 13)),
            FrameOf(ClassNoti, CeraId, DirectFramePayload(cera, CeraId)),
            FrameOf(ClassNoti, 7, new byte[] { 1, 2, 3 }),
        });
        Assert.Equal(0, itemSync.FramesMalformed);

        using var result = new OnlineEntryResult(
            OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null, itemSync, SkillSyncSnapshot.Empty);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(3, lines.Length);
        Assert.Equal(
            "PROBE_ITEMS seen=3 parsed=2 malformed=0 unresolved=0 bag=1 avatarBag=0 cargo=0 petBag=0 bodyEquip=0 accountCargo=0 selfEquip=0 gold=1 coin=1 winPoint=1 cera=1 avatarCoin=0 tailBytes=11 nonOkEntries=0",
            lines[0]);
        Assert.Equal(
            "PROBE_SKILLS seen=0 n0=- n1=- quickUsed=- extUsed=- levelMin=- levelMax=- treesEqual=- guildEntries=- malformed=0 keyByteHist=- outcome=NotReceived "
            + "dup=- outOfRange=- zeroLevel=- tailBytes=- hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            lines[1]);
        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=-",
            lines[2]);
    }

    // ======== 端到端:经真实的进城流程(与既有的整行断言同一份脚本) ========

    [Fact]
    public async Task A_full_entry_without_rejected_frames_prints_exactly_the_three_historical_lines()
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        byte[] list = UserInfoTestData.Packet(UserInfoTestData.Standard(0, equipCount: 5), UserInfoTestData.Standard(1, equipCount: 2));
        byte[] selfView = SelfViewPacket(1, 7, 1234, new byte[8], 0x55, new byte[10], Item(12, ItemA), Item(14, ItemB));
        byte[] publicView = PublicViewPacket(1, 901, Encoding.ASCII.GetBytes("n901"), new byte[] { 1, 2, 3, 4, 5, 6 }, 1, new byte[4], (10, ItemA, 0), (11, ItemB, 0));
        pipe.Script = HostTestKit.TownScript(
            new[] { DungeonEntryWire.Reply(1, HostTestKit.LoginSuccess("n900")) },
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(list),
                NotiDirect(SpaceId, AvatarSpacePacket(AvatarItem(0, ItemA), AvatarItem(1, ItemB)))),
            slot => HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                SkillWire.Noti19Wire(SkillWire.V1Body()),
                NotiDirect(HotkeyId, HotkeyWire.Body(0, HotkeyWire.SampleTable())),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(selfView)),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(publicView))));
        using OnlineEntryResult result = await HostTestKit.EnterTown(session, account: "test900");
        Assert.True(result.Entered);
        Assert.Equal(0, result.ItemSync.FramesMalformed);

        string[] lines = OnlineEntryProbeLines.Format(result);

        int tailBytes = DirectFramePayload(SkillWire.V1Body(), SkillWire.PacketId).Length - SkillWire.V1Body().Length;
        Assert.Equal(3, lines.Length);
        Assert.Equal(
            "PROBE_ITEMS seen=8 parsed=4 malformed=0 unresolved=0 bag=0 avatarBag=2 cargo=0 petBag=0 bodyEquip=0 accountCargo=0 selfEquip=2 gold=0 coin=0 winPoint=0 cera=0 avatarCoin=0 tailBytes=29 nonOkEntries=0",
            lines[0]);
        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=8 n1=8 quickUsed=3 extUsed=0 levelMin=1 levelMax=7 treesEqual=1 guildEntries=0 malformed=0 keyByteHist=04:2,06:1 outcome=Parsed "
            + "dup=0 outOfRange=0 zeroLevel=0 tailBytes=" + tailBytes + " hkType=0 hkItems=94 hkSame=20 hkDiff=0 hkUnbound=74",
            lines[1]);
        Assert.Equal(
            "PROBE_LOOK selfView=1 self0to9=0 self10=0 self11=0 self12to21=2 self22to25=0 pubViews=1 pubEquips=2 avatarBag=2 listEquips=5",
            lines[2]);
    }
}
