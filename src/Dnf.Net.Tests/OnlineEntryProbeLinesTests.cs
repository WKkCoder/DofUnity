using System.Text;
using Dnf.Net.Session;
using static Dnf.Net.Tests.ItemWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 探针 <c>orchestrated</c> 进城成功后打印的三行(<see cref="OnlineEntryProbeLines.Format"/>):次序固定(物品、技能、外观),PROBE_ITEMS 与改动前一字不差,
/// 没进城一行也不出;经 <see cref="HostTestKit.EnterTown"/> 的端到端整行断言;以及专门的脱敏用例——往每个输入里塞醒目的合成值,断言三行里一个都不出现。
/// 全是合成脚本,不连任何东西。
/// </summary>
public sealed class OnlineEntryProbeLinesTests
{
    private const int SpaceId = 13;
    private const int HotkeyId = 452;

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

    private static OnlineEntryResult NotEntered()
    {
        return new OnlineEntryResult(
            OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1, null, null, 0, 0,
            null, null, null, null, null);
    }

    // ======== 没进城:一行也不出 ========

    [Fact]
    public void A_null_result_gives_no_lines()
    {
        Assert.Empty(OnlineEntryProbeLines.Format(null));
    }

    [Fact]
    public void A_result_that_did_not_enter_gives_no_lines_even_when_it_carries_snapshots()
    {
        // 带着快照但没进城(阶段不是 Done):不出行
        using var result = new OnlineEntryResult(
            OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1, null, null, 3, 0,
            TownEntrySnapshot.Empty, null, null, ItemSyncParser.Parse(Array.Empty<Dnf.Net.Frame.DecodedFrame>()), SkillSyncSnapshot.Empty);

        Assert.False(result.Entered);
        Assert.Empty(OnlineEntryProbeLines.Format(result));
        using OnlineEntryResult bare = NotEntered();
        Assert.Empty(OnlineEntryProbeLines.Format(bare));
    }

    // ======== 进城了但没有快照(旧构造器造的结果):三行都是同构的无值行 ========

    [Fact]
    public void An_entered_result_without_snapshots_gives_the_three_same_shaped_empty_lines()
    {
        using var legacy = new OnlineEntryResult(
            OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null);

        string[] lines = OnlineEntryProbeLines.Format(legacy);

        Assert.Equal(3, lines.Length);
        Assert.Equal(
            "PROBE_ITEMS seen=0 parsed=0 malformed=0 unresolved=0 bag=0 avatarBag=0 cargo=0 petBag=0 bodyEquip=0 accountCargo=0 selfEquip=0 gold=0 coin=0 winPoint=0 cera=0 avatarCoin=0 tailBytes=0 nonOkEntries=0",
            lines[0]);
        Assert.Equal(
            "PROBE_SKILLS seen=0 n0=- n1=- quickUsed=- extUsed=- levelMin=- levelMax=- treesEqual=- guildEntries=- malformed=0 keyByteHist=- outcome=NotReceived "
            + "dup=- outOfRange=- zeroLevel=- tailBytes=- hkType=- hkItems=0 hkSame=0 hkDiff=0 hkUnbound=-",
            lines[1]);
        Assert.Equal(
            "PROBE_LOOK selfView=0 self0to9=0 self10=0 self11=0 self12to21=0 self22to25=0 pubViews=0 pubEquips=0 avatarBag=0 listEquips=-",
            lines[2]);
    }

    // ======== 端到端:经真实的进城流程 ========

    private static async Task<OnlineEntryResult> EnterWithEverything(string account = "test900", string loginName = "n900")
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        // 角色列表:选中的槽 0 那条带 5 条紧凑装备记录
        byte[] list = UserInfoTestData.Packet(UserInfoTestData.Standard(0, equipCount: 5), UserInfoTestData.Standard(1, equipCount: 2));
        byte[] selfView = SelfViewPacket(1, 7, 1234, new byte[8], 0x55, new byte[10], Item(12, ItemA), Item(14, ItemB));
        byte[] publicView = PublicViewPacket(1, 901, Encoding.ASCII.GetBytes("n901"), new byte[] { 1, 2, 3, 4, 5, 6 }, 1, new byte[4], (10, ItemA, 0), (11, ItemB, 0));
        pipe.Script = HostTestKit.TownScript(
            new[] { DungeonEntryWire.Reply(1, HostTestKit.LoginSuccess(loginName)) },
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(list),
                NotiDirect(SpaceId, AvatarSpacePacket(AvatarItem(0, ItemA), AvatarItem(1, ItemB)))),
            slot => HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                SkillWire.Noti19Wire(SkillWire.V1Body()),
                NotiDirect(HotkeyId, HotkeyWire.Body(0, HotkeyWire.SampleTable())),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(selfView)),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(publicView))));
        return await HostTestKit.EnterTown(session, account: account);
    }

    [Fact]
    public async Task A_full_entry_prints_items_then_skills_then_look_and_items_is_the_unchanged_formatter()
    {
        using OnlineEntryResult result = await EnterWithEverything();
        Assert.True(result.Entered);

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("PROBE_ITEMS ", lines[0]);
        Assert.Equal(OnlineItemSyncLog.FormatProbeLine(result.ItemSync), lines[0]);        // 与既有格式化器逐字相同
        // 0/19 在线上是直连帧:V1 正文 80 字节 + 4 字节包尾 + 补零到块长;包尾字节数 = 载荷长度 - 80
        int tailBytes = DirectFramePayload(SkillWire.V1Body(), SkillWire.PacketId).Length - SkillWire.V1Body().Length;
        Assert.True(tailBytes > 4);
        Assert.Equal(
            "PROBE_SKILLS seen=1 n0=8 n1=8 quickUsed=3 extUsed=0 levelMin=1 levelMax=7 treesEqual=1 guildEntries=0 malformed=0 keyByteHist=04:2,06:1 outcome=Parsed "
            + "dup=0 outOfRange=0 zeroLevel=0 tailBytes=" + tailBytes + " hkType=0 hkItems=94 hkSame=20 hkDiff=0 hkUnbound=74",
            lines[1]);
        Assert.Equal(
            "PROBE_LOOK selfView=1 self0to9=0 self10=0 self11=0 self12to21=2 self22to25=0 pubViews=1 pubEquips=2 avatarBag=2 listEquips=5",
            lines[2]);
    }

    [Fact]
    public async Task The_three_lines_come_from_the_same_result_the_formatters_would_print_directly()
    {
        using OnlineEntryResult result = await EnterWithEverything();

        string[] lines = OnlineEntryProbeLines.Format(result);

        Assert.Equal(OnlineItemSyncLog.FormatProbeLine(result.ItemSync), lines[0]);
        Assert.Equal(OnlineSkillSyncLog.FormatProbeLine(result.SkillSync, result.ItemSync), lines[1]);
        Assert.Equal(OnlineLookLog.FormatProbeLine(result.ItemSync, result.Snapshot), lines[2]);
    }

    // ======== 脱敏:往每个输入里塞醒目的合成值,三行里一个都不出现 ========

    [Fact]
    public async Task No_line_leaks_skill_ids_item_ids_names_uids_coordinates_accounts_or_key_codes()
    {
        const string account = "markeracct77";
        const string loginName = "SECRET_LOGIN_NAME";
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();

        // 技能:技能号 241..245 与 251..255、槽 177 与 178、剩余技能点 4242、特殊点 3131 / 3232,指令字节只有 04 与 06
        byte[] skillPve = SkillWire.Block(4242,
            SkillWire.Entry(0, 241, 5, 4), SkillWire.Entry(1, 242, 6, 6), SkillWire.Entry(2, 243, 7), SkillWire.Entry(177, 244, 8), SkillWire.Entry(178, 245, 9));
        byte[] skillPvp = SkillWire.Block(4343,
            SkillWire.Entry(0, 251, 1, 4), SkillWire.Entry(188, 252, 2), SkillWire.Entry(189, 253, 3), SkillWire.Entry(190, 254, 4), SkillWire.Entry(191, 255, 5));
        byte[] skillBody = SkillWire.Body(skillPve, skillPvp, 3131, 3232);

        // 快捷键表:全部 94 项填成三位数的键码(100..129,都读作已绑定),与默认键位全都不同
        ushort[] hotkeys = new ushort[94];
        for (int i = 0; i < hotkeys.Length; i++)
        {
            hotkeys[i] = (ushort)(100 + (i % 30));
        }

        // 角色列表:名字、uid 都是醒目的值,选中的槽 0 带 4 条紧凑装备记录
        UserInfoTestData.EntrySpec listEntry = UserInfoTestData.Standard(0, equipCount: 4);
        listEntry.Name = Encoding.ASCII.GetBytes("SECRET_LIST_NAME");
        listEntry.Uid = 30303;
        byte[] list = UserInfoTestData.Packet(listEntry, UserInfoTestData.Standard(1));

        var secretEquip = new ItemSpec { Slot = 12, ItemId = 912345, Data = 881122, Ext1 = 29, Durability = 4455, ClearAvatar = 773355, Enchant = 4321098, AmpType = 42, AmpValue = 177 };
        byte[] selfView = SelfViewPacket(1, 4711, 987654, new byte[8], 0x55, new byte[10], secretEquip, Item(14, 912346));
        byte[] publicView = PublicViewPacket(1, 9988, Encoding.ASCII.GetBytes("SECRET_CHAR_909"), new byte[] { 1, 2, 3, 4, 5, 6 }, 1, new byte[4], (10, 912347, 0x3A), (11, 912348, 0x3B));
        byte[] bag = BagSpacePacket(8, 9876543, 7654321, 6543210, Item(300, 912349));

        pipe.Script = HostTestKit.TownScript(
            new[] { DungeonEntryWire.Reply(1, HostTestKit.LoginSuccess(loginName)) },
            HostTestKit.Frames(
                HostTestKit.DirectListNotice(list),
                NotiDirect(SpaceId, bag),
                NotiDirect(SpaceId, AvatarSpacePacket(AvatarItem(301, 912350), AvatarItem(302, 912351)))),
            slot => HostTestKit.Frames(
                DungeonEntryWire.Notice(124, new byte[] { 0 }),
                SkillWire.Noti19Wire(skillBody),
                NotiDirect(HotkeyId, HotkeyWire.Body(2, hotkeys)),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(selfView)),
                DungeonEntryWire.Notice(2, UserInfoTestData.Zlib(publicView))));

        using OnlineEntryResult result = await HostTestKit.EnterTown(session, account: account);
        Assert.True(result.Entered);

        // 先确认这些醒目的值确实进了快照(格式化器要是把它们打出来,就是泄漏),再检查输出
        Assert.Equal((byte)241, result.SkillSync.Notice.Pve.Entries[0].SkillId);
        Assert.Equal(177, result.SkillSync.Notice.Pve.Entries[3].Slot);
        Assert.Equal(4242, result.SkillSync.Notice.PveRemainSp);
        Assert.Equal(3131, result.SkillSync.Notice.PveSpecialPoints);
        Assert.Equal(912345u, result.ItemSync.SelfView.DetailedEquips[0].ItemId);
        Assert.Equal(4, result.Snapshot.SelectedEquipCount);
        Assert.Equal(2, result.ItemSync.AvatarBag.Count);
        Assert.Equal(100, HotkeyBindings.From(result.ItemSync.HotkeyOption).KeyIdOf(0));

        string[] lines = OnlineEntryProbeLines.Format(result);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("PROBE_ITEMS ", lines[0]);
        Assert.StartsWith("PROBE_SKILLS ", lines[1]);
        Assert.StartsWith("PROBE_LOOK ", lines[2]);
        // 输出是有内容的(不是三行空壳):计数都对得上
        Assert.Contains(" n0=5 n1=5 quickUsed=3 ", lines[1]);
        Assert.Contains(" keyByteHist=04:1,06:1 ", lines[1]);         // 十六进制只可能来自指令字节(04、06),技能号与槽号的十六进制不在其中
        Assert.Contains(" hkType=2 hkItems=94 hkSame=0 hkDiff=20 hkUnbound=0", lines[1]);
        Assert.Contains(" selfView=1 ", lines[2]);
        Assert.EndsWith(" avatarBag=2 listEquips=4", lines[2]);

        string[] forbidden =
        {
            // 技能号、槽号、技能点、特殊点(十进制;十六进制的技能号只可能出现在指令字节直方图里,上面单独断言那一项恰好是 04:1,06:1)
            "241", "242", "243", "244", "245", "251", "252", "253", "254", "255", "177", "178", "188", "189", "190", "191",
            "4242", "4343", "3131", "3232",
            // 快捷键码(100..129)
            "100", "101", "105", "110", "115", "120", "125", "129",
            // 物品号、金额、强化、增幅、槽号
            "912345", "912346", "912347", "912348", "912349", "912350", "912351", "881122", "4455", "773355", "4321098",
            "9876543", "7654321", "6543210", "300", "301", "302",
            // 名字、uid、坐标、账号、登录名
            "SECRET", "30303", "9988", "4711", "987654", account, loginName,
        };
        foreach (string line in lines)
        {
            Assert.Matches("^[\\x20-\\x7e]+$", line);        // 只有可见 ASCII
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, line, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
