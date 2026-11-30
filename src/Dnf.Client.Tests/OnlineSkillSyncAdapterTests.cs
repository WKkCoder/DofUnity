using System.Reflection;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using SynthItemWire = Dnf.Client.Tests.OnlineItemSyncAdapterTests.SynthItemWire;

namespace Dnf.Client.Tests;

/// <summary>
/// 技能下行包(类 0、包号 19)的合成字节夹具(I-2):手工拼字节,不用产品的包号常量与解析器。
/// 布局:u16 剩余技能点 + u8 个数 + 个数 × 条目(u8 槽、u8 技能号、u8 等级、u8 指令字节数、指令字节),PvE 块、PvP 块各一份,再两个 u16 特殊点。
/// 技能号全是编的(201 起),不对应任何真实角色的技能。
/// </summary>
internal static class SynthSkillWire
{
    public const int PacketId = 19;

    public static byte[] Entry(int slot, int skillId, int level, params int[] commandKeys)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(slot).U8(skillId).U8(level).U8(commandKeys.Length);
        foreach (int key in commandKeys)
        {
            b.U8(key);
        }
        return b.ToArray();
    }

    /// <summary>一个树块:u16 剩余技能点 + u8 个数(取条目数)+ 条目。</summary>
    public static byte[] Block(int sp, params byte[][] entries)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U16(sp).U8(entries.Length);
        foreach (byte[] entry in entries)
        {
            b.Raw(entry);
        }
        return b.ToArray();
    }

    /// <summary>整包正文(不含包尾):PvE 块 + PvP 块 + 两个 u16 特殊技能点。</summary>
    public static byte[] Body(byte[] pve, byte[] pvp, int sfp2 = 0, int sfp3 = 0)
    {
        return new NoticePayloadBuilder().Raw(pve).Raw(pvp).U16(sfp2).U16(sfp3).ToArray();
    }

    /// <summary>一个怎么补零都读不通的正文:PvE 块声明 255 个条目,后面一个条目也没有。</summary>
    public static byte[] BrokenBody() => new NoticePayloadBuilder().U16(5).U8(255).ToArray();

    /// <summary>类 0、包号 19 的解码帧,载荷是正文加 4 字节包尾(合成的非零值,解析器不核对)。</summary>
    public static DecodedFrame Frame(byte[] body)
    {
        byte[] payload = new NoticePayloadBuilder().Raw(body).U8(0x51).U8(0x52).U8(0x53).U8(0x54).ToArray();
        return SynthItemWire.FrameOf(PacketClass.Noti, PacketId, payload);
    }

    /// <summary>喂一批帧给产品的聚合解析器,得到快照。</summary>
    public static SkillSyncSnapshot Snapshot(params byte[][] bodies)
    {
        var frames = new List<DecodedFrame>();
        foreach (byte[] body in bodies)
        {
            frames.Add(Frame(body));
        }
        return SkillSyncParser.Parse(frames);
    }

    /// <summary>只有一棵 PvE 树的快照(PvP 树与它逐条相同、剩余点也相同)。</summary>
    public static SkillSyncSnapshot SnapshotOf(int sp, params byte[][] entries)
    {
        return Snapshot(Body(Block(sp, entries), Block(sp, entries)));
    }
}

/// <summary>
/// 联网技能同步适配器(<see cref="OnlineSkillSyncAdapter.ToPlayData"/>)测试:用合成字节夹具 <see cref="SynthSkillWire"/> + 产品的 <see cref="SkillSyncParser"/> 造快照,
/// 期望值全是手算的字面量。向量名沿用 T-D 报告 §6 的 V1、V2、V3、V5(技能号与取值是编的)。
/// </summary>
public sealed class OnlineSkillSyncAdapterTests
{
    private static int[] Rows(OnlineSkillSyncData data) => data.Learned.SelectMany(r => new[] { r.SkillId, r.Level, r.Slot }).ToArray();

    // ------------------------------------------------------------------ 没有数据的三种情形

    [Fact]
    public void NullAndEmptySnapshotsAdaptToNotReceived()
    {
        OnlineSkillSyncData fromNull = OnlineSkillSyncAdapter.ToPlayData(null);
        OnlineSkillSyncData fromEmpty = OnlineSkillSyncAdapter.ToPlayData(SkillSyncSnapshot.Empty);
        OnlineSkillSyncData fromNoFrames = OnlineSkillSyncAdapter.ToPlayData(SkillSyncParser.Parse(null));

        foreach (OnlineSkillSyncData data in new[] { fromNull, fromEmpty, fromNoFrames })
        {
            Assert.False(data.HasData);
            Assert.Equal(OnlineSkillSyncOutcome.NotReceived, data.Outcome);
            Assert.Empty(data.Learned);
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.QuickCells);
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.ExtensionCells);
        }
    }

    [Fact]
    public void ASnapshotWhoseOnlyFramesWereMalformedAdaptsToParseFailedNotToNotReceived()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.Snapshot(SynthSkillWire.BrokenBody(), SynthSkillWire.BrokenBody());
        Assert.Equal(SkillSyncOutcome.ParseFailed, snapshot.Outcome);                    // 前提:联网层确实是"收到了但读不通"

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.False(data.HasData);
        Assert.Equal(OnlineSkillSyncOutcome.ParseFailed, data.Outcome);
        Assert.Empty(data.Learned);
    }

    [Fact]
    public void ANoticeWithoutAPveBlockIsTreatedAsUnreadableNotAsEmptyData()
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object notice = Activator.CreateInstance(typeof(SkillInfoNotice), Any, null,
            new object[] { (ushort)5, (ushort)0, (ushort)0, (ushort)0, null, null, 0 }, null);
        object snapshot = Activator.CreateInstance(typeof(SkillSyncSnapshot), Any, null, new object[] { notice, 1, 1, 0 }, null);
        Assert.Equal(SkillSyncOutcome.Parsed, ((SkillSyncSnapshot)snapshot).Outcome);    // 前提:联网层认为读通了,只是没有 PvE 块

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData((SkillSyncSnapshot)snapshot);

        Assert.False(data.HasData);
        Assert.Equal(OnlineSkillSyncOutcome.ParseFailed, data.Outcome);
    }

    // ------------------------------------------------------------------ V1:主行三个主动技能 + 第二页五个被动

    [Fact]
    public void V1_ThreeActivesOnTheMainRowAndFivePassivesOnPageTwoBecomeEightLearnedRowsAndThreeQuickCells()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.SnapshotOf(60,
            SynthSkillWire.Entry(0, 211, 1, 4), SynthSkillWire.Entry(1, 212, 1, 4), SynthSkillWire.Entry(2, 213, 1, 6),
            SynthSkillWire.Entry(102, 221, 2), SynthSkillWire.Entry(103, 222, 2), SynthSkillWire.Entry(104, 223, 1),
            SynthSkillWire.Entry(105, 224, 7), SynthSkillWire.Entry(106, 225, 1));

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasData);
        Assert.Equal(60, data.Sp);
        Assert.Equal(0, data.Sfp);
        Assert.Equal(8, data.Learned.Count);
        Assert.Equal(new[]
        {
            211, 1, 0, 212, 1, 1, 213, 1, 2,
            221, 2, 102, 222, 2, 103, 223, 1, 104, 224, 7, 105, 225, 1, 106,
        }, Rows(data));
        Assert.Equal(new[] { 211, 212, 213, 0, 0, 0 }, data.QuickCells);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.ExtensionCells);
        Assert.Equal(0, data.SlotOutOfRangeCount);
    }

    // ------------------------------------------------------------------ V2:两行的头尾格 + 公会区

    [Fact]
    public void V2_TheCornersOfBothRowsLandInTheirOwnCellsAndAGuildSlotIsLearnedButOnNeitherRow()
    {
        SkillSyncSnapshot snapshot = Snapshot2();

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.Equal(9, data.Sp);
        Assert.Equal(2, data.Sfp);
        Assert.Equal(new[] { 231, 0, 0, 0, 0, 232 }, data.QuickCells);                    // 槽 0 → 第 0 格,槽 5 → 第 5 格
        Assert.Equal(new[] { 233, 0, 0, 0, 0, 234 }, data.ExtensionCells);                // 槽 198 → 第 0 格,槽 203 → 第 5 格
        Assert.Equal(new[]
        {
            231, 3, 0, 232, 4, 5, 233, 5, 198, 234, 6, 203, 235, 2, 138,
        }, Rows(data));                                                                    // 槽 138(公会区)只进已学
        Assert.Equal(0, data.SlotOutOfRangeCount);
    }

    private static SkillSyncSnapshot Snapshot2()
    {
        byte[][] entries =
        {
            SynthSkillWire.Entry(0, 231, 3), SynthSkillWire.Entry(5, 232, 4), SynthSkillWire.Entry(198, 233, 5),
            SynthSkillWire.Entry(203, 234, 6), SynthSkillWire.Entry(138, 235, 2),
        };
        return SynthSkillWire.Snapshot(SynthSkillWire.Body(SynthSkillWire.Block(9, entries), SynthSkillWire.Block(9, entries), sfp2: 2, sfp3: 2));
    }

    // ------------------------------------------------------------------ V3:PvE 与 PvP 两棵树不同

    [Fact]
    public void V3_WhenThePveAndPvpTreesDifferOnlyThePveTreeAndItsPointsAreUsed()
    {
        byte[] pve = SynthSkillWire.Block(7, SynthSkillWire.Entry(0, 241, 3));
        byte[] pvp = SynthSkillWire.Block(99, SynthSkillWire.Entry(0, 242, 1), SynthSkillWire.Entry(1, 243, 1));
        SkillSyncSnapshot snapshot = SynthSkillWire.Snapshot(SynthSkillWire.Body(pve, pvp, sfp2: 4, sfp3: 8));

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.Equal(7, data.Sp);                                                          // 不是 PvP 块的 99
        Assert.Equal(4, data.Sfp);                                                         // 不是最后一个 u16 的 8
        Assert.Equal(new[] { 241, 3, 0 }, Rows(data));
        Assert.Equal(new[] { 241, 0, 0, 0, 0, 0 }, data.QuickCells);
    }

    // ------------------------------------------------------------------ V5:宽容项

    [Fact]
    public void V5_OutOfRangeSlotsDuplicateSlotsAndLevelZeroEntriesAreHandledWithoutFailing()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.SnapshotOf(3,
            SynthSkillWire.Entry(3, 251, 1),        // 槽 3 先出现一次(会被后面同槽的顶掉)
            SynthSkillWire.Entry(204, 252, 2),      // 第一个无效槽号
            SynthSkillWire.Entry(255, 253, 1),      // 最大的无效槽号
            SynthSkillWire.Entry(3, 254, 5),        // 槽 3 再出现:以后者为准
            SynthSkillWire.Entry(4, 201, 0),        // 主行格里放了等级 0 的技能
            SynthSkillWire.Entry(120, 202, 0),      // 页槽里等级 0 的条目
            SynthSkillWire.Entry(6, 203, 1),        // 页槽的第一个
            SynthSkillWire.Entry(197, 204, 2),      // 页槽的最后一个
            SynthSkillWire.Entry(203, 205, 1));     // 扩展行最后一格
        Assert.Equal(1, snapshot.Notice.Pve.DuplicateSlotCount);                           // 前提:联网层确实按"后者为准"丢了第一条

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasData);
        Assert.Equal(2, data.SlotOutOfRangeCount);                                         // 槽 204 与 255
        Assert.Equal(new[] { 0, 0, 0, 254, 201, 0 }, data.QuickCells);                     // 槽 3 是后到的 254;槽 4 的 201 等级 0 也占着这个格(落技能簿时再被丢)
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 205 }, data.ExtensionCells);
        Assert.Equal(new[]
        {
            254, 5, 3,          // 槽 3
            203, 1, 6,          // 页槽第一个
            204, 2, 197,        // 页槽最后一个
            205, 1, 203,        // 扩展行最后一格
        }, Rows(data));                                                                    // 越界的两条、等级 0 的两条都不在已学里
    }

    // ------------------------------------------------------------------ V6:扩展行里等级 0 的条目

    [Fact]
    public void V6_ALevelZeroEntryOnTheExtensionRowStillOccupiesItsCellButIsNotLearned()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.SnapshotOf(2,
            SynthSkillWire.Entry(199, 206, 0),      // 扩展行第二格里放了等级 0 的技能
            SynthSkillWire.Entry(200, 207, 2));     // 第三格是正常的

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.Equal(new[] { 0, 206, 207, 0, 0, 0 }, data.ExtensionCells);                 // 摆放只认槽号:等级 0 的 206 也占第二格(与主行同一规则,V5)
        Assert.Equal(new[] { 207, 2, 200 }, Rows(data));                                   // 已学只认等级:206 不在已学里
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.QuickCells);
    }

    // ------------------------------------------------------------------ 多个 0/19

    [Fact]
    public void WhenTwoNoticesArriveTheLastParsedOneIsAdaptedAndALaterMalformedOneDoesNotWipeIt()
    {
        byte[] first = SynthSkillWire.Body(SynthSkillWire.Block(1, SynthSkillWire.Entry(0, 206, 1)), SynthSkillWire.Block(1));
        byte[] second = SynthSkillWire.Body(
            SynthSkillWire.Block(8, SynthSkillWire.Entry(0, 207, 2), SynthSkillWire.Entry(1, 208, 3)), SynthSkillWire.Block(8));

        OnlineSkillSyncData both = OnlineSkillSyncAdapter.ToPlayData(SynthSkillWire.Snapshot(first, second));
        Assert.Equal(8, both.Sp);
        Assert.Equal(new[] { 207, 208, 0, 0, 0, 0 }, both.QuickCells);
        Assert.Equal(new[] { 207, 2, 0, 208, 3, 1 }, Rows(both));

        OnlineSkillSyncData thenBroken = OnlineSkillSyncAdapter.ToPlayData(SynthSkillWire.Snapshot(first, SynthSkillWire.BrokenBody()));
        Assert.True(thenBroken.HasData);
        Assert.Equal(1, thenBroken.Sp);
        Assert.Equal(new[] { 206, 1, 0 }, Rows(thenBroken));
    }

    // ------------------------------------------------------------------ 空树

    [Fact]
    public void AnEmptyPveTreeIsRealDataWithNothingLearned()
    {
        SkillSyncSnapshot snapshot = SynthSkillWire.Snapshot(SynthSkillWire.Body(SynthSkillWire.Block(15), SynthSkillWire.Block(0), sfp2: 1));

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasData);
        Assert.Equal(15, data.Sp);
        Assert.Equal(1, data.Sfp);
        Assert.Empty(data.Learned);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.QuickCells);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, data.ExtensionCells);
    }
}
