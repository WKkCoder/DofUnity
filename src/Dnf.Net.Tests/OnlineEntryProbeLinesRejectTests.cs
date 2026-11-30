using System.Text;
using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 探针 <c>orchestrated</c> 进城成功后的第四行 <c>PROBE_ITEMS_REJECT</c>(<see cref="OnlineEntryProbeLines.Format"/>):
/// 物品快照里有被拒帧(含只计数没留记录的)时追加在最后,前三行与没有被拒帧时一字不差;没进城一行也不出;
/// 经 <see cref="HostTestKit.EnterTown"/> 的端到端整行断言(被拒帧按到达次序跨窗口排列),以及脱敏用例:被拒帧的载荷里塞醒目的合成值,四行里一个都不出现。
/// 没有被拒帧时恰好三行的金样在 <see cref="OnlineEntryProbeLinesGoldenTests"/>。全是合成脚本,不连任何东西。
/// </summary>
public sealed class OnlineEntryProbeLinesRejectTests
{
    private const int SpaceId = 13;
    private const int UpdateId = 14;
    private const int CeraId = 53;

    private static byte[] NotiDirect(int id, byte[] body)
    {
        return DungeonEntryWire.Notice((ushort)id, DirectFramePayload(body, id));
    }

    private static OnlineEntryResult EnteredWith(ItemSyncSnapshot itemSync)
    {
        return new OnlineEntryResult(
            OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null, itemSync, SkillSyncSnapshot.Empty);
    }

    private static byte[] CeraBody()
    {
        return new NoticePayloadBuilder().U8(1).U32(10).U32(20).U32(30).ToArray();   // 13 字节正文:标志 + 点券 + 里程 + 点券点
    }

    // ======== 合成结果 ========

    [Fact]
    public void A_result_with_rejected_frames_gets_a_fourth_line_after_the_three_unchanged_ones()
    {
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[]
        {
            FrameOf(ClassNoti, SpaceId, DirectFramePayload(PetSpacePacket(Item(1, ItemA)), SpaceId)),   // 宠物栏、缺回调:KindUnresolved,直连载荷 32 字节
            FrameOf(ClassNoti, CeraId, DirectFramePayload(CeraBody(), CeraId)),                          // 解析成功
            FrameOf(ClassNoti, CeraId, new byte[] { 1, 2, 3 }),                                          // 读完标志字节后不够 u32:Malformed,偏移 1
        });
        using OnlineEntryResult result = EnteredWith(itemSync);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("PROBE_ITEMS seen=3 parsed=1 malformed=2 unresolved=1 ", lines[0]);
        Assert.Equal(OnlineItemSyncLog.FormatProbeLine(itemSync), lines[0]);
        Assert.Equal(OnlineSkillSyncLog.FormatProbeLine(result.SkillSync, itemSync), lines[1]);
        Assert.Equal(OnlineLookLog.FormatProbeLine(itemSync, result.Snapshot), lines[2]);
        Assert.Equal(
            "PROBE_ITEMS_REJECT n=2 frames=0/13:len=32:KindUnresolved:space=7:fault=KindUnresolved@24,0/53:len=3:Malformed:at=1",
            lines[3]);
        Assert.Equal(OnlineItemSyncLog.FormatRejectLine(itemSync), lines[3]);
    }

    [Fact]
    public void The_fourth_line_is_not_matched_by_the_summary_line_prefix()
    {
        // 下游若按 "PROBE_ITEMS " 取汇总行,第四行(前缀后面是下划线)不会被误取
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[] { FrameOf(ClassNoti, CeraId, new byte[] { 1 }) });
        using OnlineEntryResult result = EnteredWith(itemSync);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.Single(lines, l => l.StartsWith("PROBE_ITEMS ", StringComparison.Ordinal));
        Assert.StartsWith("PROBE_ITEMS_REJECT ", lines[3], StringComparison.Ordinal);
        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/53:len=1:Malformed:at=1", lines[3]);
    }

    [Fact]
    public void Records_that_were_only_counted_still_add_the_fourth_line()
    {
        // 快照一条记录也没留、只有被省略的计数:n 照样 > 0,第四行照样出(条件看总数,不看留下的记录条数)
        ItemSyncSnapshot itemSync = new ItemSyncSnapshot(
            new Dictionary<ItemSpace, ItemSpaceState>(),
            null, null, null, null, null, null, null, null, null, null, null, null,
            3, 0, 3, 0,
            Array.Empty<ItemRejectedFrame>(),
            3);
        Assert.Empty(itemSync.RejectedFrames);
        using OnlineEntryResult result = EnteredWith(itemSync);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.Equal("PROBE_ITEMS_REJECT n=3 frames=- more=3", lines[3]);
    }

    [Fact]
    public void A_snapshot_with_a_single_rejected_frame_is_enough_for_the_fourth_line()
    {
        // 边界:恰好 1 个被拒帧(n=1)就出第四行
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[] { FrameOf(ClassNoti, 438, Array.Empty<byte>()) });
        using OnlineEntryResult result = EnteredWith(itemSync);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.Equal("PROBE_ITEMS_REJECT n=1 frames=0/438:len=0:Malformed:at=0", lines[3]);
    }

    [Fact]
    public void A_result_that_did_not_enter_gives_no_lines_even_when_frames_were_rejected()
    {
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[] { FrameOf(ClassNoti, CeraId, new byte[] { 1 }) });
        Assert.True(itemSync.RejectedFrameCount > 0);
        using var result = new OnlineEntryResult(
            OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1, null, null, 3, 0,
            TownEntrySnapshot.Empty, null, null, itemSync, SkillSyncSnapshot.Empty);

        Assert.False(result.Entered);
        Assert.Empty(OnlineEntryProbeLines.Format(result));
    }

    [Fact]
    public void An_entered_result_with_an_item_snapshot_without_rejects_still_has_exactly_three_lines()
    {
        ItemSyncSnapshot itemSync = ItemSyncParser.Parse(new[] { FrameOf(ClassNoti, CeraId, DirectFramePayload(CeraBody(), CeraId)) });
        Assert.Equal(0, itemSync.RejectedFrameCount);
        using OnlineEntryResult result = EnteredWith(itemSync);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("PROBE_ITEMS ", lines[0]);
        Assert.StartsWith("PROBE_SKILLS ", lines[1]);
        Assert.StartsWith("PROBE_LOOK ", lines[2]);
    }

    // ======== 端到端:经真实的进城流程 ========

    private static async Task<OnlineEntryResult> EnterWith(byte[][] afterList, byte[][] afterSelect, string account = "test900", string loginName = "n900")
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        pipe.Script = HostTestKit.TownScript(
            new[] { DungeonEntryWire.Reply(1, HostTestKit.LoginSuccess(loginName)) },
            afterList,
            slot => afterSelect);
        return await HostTestKit.EnterTown(session, account: account);
    }

    [Fact]
    public async Task An_entry_with_rejected_item_frames_prints_the_fourth_line_with_the_frames_in_arrival_order()
    {
        // 角色列表窗口里一个被拒帧(宠物栏、缺回调),选角窗口里两个(未知空间 9、身上装备增量带非删除条目)
        using OnlineEntryResult result = await EnterWith(
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(),
                NotiDirect(SpaceId, PetSpacePacket(Item(1, ItemA)))),
            HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                NotiDirect(SpaceId, new byte[] { 9, 0, 0 }),
                NotiDirect(UpdateId, UpdatePacket(3, Item(7, ItemB)))));
        Assert.True(result.Entered);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("PROBE_ITEMS ", lines[0]);
        Assert.Contains(" malformed=3 unresolved=2 ", lines[0]);
        Assert.StartsWith("PROBE_SKILLS ", lines[1]);
        Assert.StartsWith("PROBE_LOOK ", lines[2]);
        Assert.Equal(
            "PROBE_ITEMS_REJECT n=3 frames="
            + "0/13:len=32:KindUnresolved:space=7:fault=KindUnresolved@24,"   // 角色列表窗口(先到)
            + "0/13:len=16:Malformed:space=9:at=1,"                           // 选角窗口
            + "0/14:len=32:KindUnresolved:space=3:fault=KindUnresolved@24",
            lines[3]);
        // 第四行与快照里的记录一致
        Assert.Equal(OnlineItemSyncLog.FormatRejectLine(result.ItemSync), lines[3]);
        Assert.Equal(3, result.ItemSync.RejectedFrames.Count);
    }

    [Fact]
    public async Task An_entry_without_rejected_item_frames_prints_exactly_three_lines()
    {
        using OnlineEntryResult result = await EnterWith(
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(),
                NotiDirect(SpaceId, BagSpacePacket(8, 100, 200, 300, Item(5, ItemB)))),
            HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                NotiDirect(CeraId, CeraBody())));
        Assert.True(result.Entered);
        Assert.Equal(0, result.ItemSync.RejectedFrameCount);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(3, lines.Length);
        Assert.DoesNotContain(lines, l => l.StartsWith("PROBE_ITEMS_REJECT", StringComparison.Ordinal));
    }

    // ======== 脱敏:被拒帧的载荷里塞醒目的合成值,四行里一个都不出现 ========

    [Fact]
    public async Task No_line_leaks_the_content_of_the_rejected_frames()
    {
        const string account = "markeracct78";
        const string loginName = "SECRET_LOGIN_NAME";
        ItemSpec secret = new ItemSpec { Slot = 4321, ItemId = 2053725261, Data = 8811220, Enchant = 7733551, AmpValue = 9191 };
        ItemSpec secret2 = new ItemSpec { Slot = 4322, ItemId = 2147001111, Data = 5566778 };
        byte[] name = Encoding.ASCII.GetBytes("SECRET_PET_NAME");
        byte[] truncatedBag = new NoticePayloadBuilder().U8(0).U16(8).U16(9).U16(4321).U32(2053725261).U32(8811220).U8(5).Raw(name).ToArray();   // 个数 9:直连载荷补零之后也装不下九条,稳稳被拒
        byte[] petTable = new NoticePayloadBuilder().U8(3).U32(2147001111).U8(80).U8(1).U32(8811220).U8(7).U32(name.Length).Raw(name).U8(0).ToArray();

        using OnlineEntryResult result = await EnterWith(
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(),
                NotiDirect(SpaceId, PetSpacePacket(secret, secret2)),
                NotiDirect(105, petTable)),
            HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                NotiDirect(UpdateId, UpdatePacket(3, secret2)),
                NotiDirect(SpaceId, truncatedBag)),
            account,
            loginName);
        Assert.True(result.Entered);
        Assert.Equal(4, result.ItemSync.RejectedFrames.Count);   // 确认这些载荷真的都被拒了(否则下面的"不出现"没有意义)

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("PROBE_ITEMS_REJECT n=4 frames=", lines[3]);
        Assert.Matches(new Regex("^[A-Za-z0-9_/:=,@ -]+$"), lines[3]);
        string[] forbidden = { "2053725261", "2147001111", "4321", "4322", "8811220", "5566778", "7733551", "9191", "SECRET", account, loginName };
        foreach (string line in lines)
        {
            Assert.Matches("^[\\x20-\\x7e]+$", line);
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, line, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
