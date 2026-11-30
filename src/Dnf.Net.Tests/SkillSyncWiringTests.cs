using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.SkillWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 进城快照的接线:<see cref="OnlineEntryResult.SkillSync"/> 在 <c>SelectOnSessionAsync</c> 里由进城那一批帧归约出来,
/// 经 <see cref="OnlineClientSession.Detach"/> 与 <see cref="OnlineSelectCharacterResult.SkillSync"/> 保留;失败路径与旧构造器为 null。
/// 帧经会话加密的内存管道进来(<see cref="HostTestKit.TownScript"/>),窗口的划分与产品一致:登录回包窗口、角色列表窗口、进城那一槽的选角窗口(≤64 帧)、尾窗口。
/// 全是合成值。
/// </summary>
public sealed class SkillSyncWiringTests
{
    /// <summary>读不通的 0/19(线上形态:包尾加补零之后仍读不通,见 <see cref="SkillWire.BrokenBody"/>)。</summary>
    private static byte[] BrokenWire()
    {
        return Noti19Wire(BrokenBody());
    }

    private static byte[] GoodWire(int sp, int skill)
    {
        return Noti19Wire(Body(Block(sp, Entry(0, skill, 1, 4)), Block(sp, Entry(0, skill, 1, 4))));
    }

    private static async Task<OnlineEntryResult> Enter(byte[][] afterLogin, byte[][] afterList, Func<int, byte[][]> afterSelect, int maxSlots = 6)
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        pipe.Script = HostTestKit.TownScript(afterLogin, afterList, afterSelect);
        return await HostTestKit.EnterTown(session, maxSlots: maxSlots);
    }

    private static byte[][] Concat(byte[][] head, params byte[][] more)
    {
        return head.Concat(more).ToArray();
    }

    // ======== 构造器向后兼容 ========

    [Fact]
    public void Legacy_eleven_and_twelve_argument_constructors_default_SkillSync_to_null()
    {
        var eleven = new OnlineEntryResult(OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null);
        var twelve = new OnlineEntryResult(OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null,
            ItemSyncParser.Parse(Array.Empty<DecodedFrame>()));

        Assert.Null(eleven.SkillSync);
        Assert.Null(twelve.SkillSync);
        Assert.NotNull(twelve.ItemSync);
        Assert.True(twelve.Entered);
    }

    [Fact]
    public void The_thirteen_argument_constructor_carries_the_snapshot_through()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Noti19(V1Body()) });

        var result = new OnlineEntryResult(OnlineStage.Done, OnlineFailure.None, null, 2, null, null, 15, 1, TownEntrySnapshot.Empty, null, null,
            null, snapshot);

        Assert.Same(snapshot, result.SkillSync);
        Assert.Null(result.ItemSync);
    }

    // ======== 进城后半段(HostTestKit.EnterTown) ========

    [Fact]
    public async Task EnterTown_without_a_0_19_gives_an_empty_NotReceived_snapshot_not_null()
    {
        OnlineEntryResult result = await Enter(HostTestKit.LoginOk(), HostTestKit.Frames(), slot => HostTestKit.EnterComplete());

        Assert.True(result.Entered);
        Assert.NotNull(result.SkillSync);
        Assert.Equal(SkillSyncOutcome.NotReceived, result.SkillSync.Outcome);
        Assert.Null(result.SkillSync.Notice);
        Assert.Equal(0, result.SkillSync.FramesSeen);
    }

    [Fact]
    public async Task EnterTown_only_other_packets_is_NotReceived()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice()),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), DungeonEntryWire.Notice(910, new byte[] { 1 })));

        Assert.True(result.Entered);
        Assert.Equal(SkillSyncOutcome.NotReceived, result.SkillSync.Outcome);
        Assert.Equal(0, result.SkillSync.FramesSeen);
    }

    [Fact]
    public async Task EnterTown_parses_a_0_19_from_the_slot_window()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice()),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), Noti19Wire(V1Body())));

        Assert.True(result.Entered);
        SkillSyncSnapshot skills = result.SkillSync;
        Assert.Equal(SkillSyncOutcome.Parsed, skills.Outcome);
        Assert.Equal(1, skills.FramesSeen);
        Assert.Equal(1, skills.FramesParsed);
        Assert.Equal(0, skills.FramesMalformed);
        Assert.Equal(60, skills.Notice.PveRemainSp);
        Assert.Equal(8, skills.Notice.Pve.Entries.Count);
        Assert.Equal(5, skills.Notice.Pve.Entries[0].SkillId);
        Assert.Equal(174, skills.Notice.Pve.FindBySlot(106).SkillId);
        Assert.True(skills.Notice.TreesEqual);
    }

    [Fact]
    public async Task EnterTown_collects_a_0_19_that_arrives_in_the_login_window()
    {
        OnlineEntryResult result = await Enter(
            Concat(HostTestKit.LoginOk(), GoodWire(11, 31)),
            HostTestKit.Frames(),
            slot => HostTestKit.EnterComplete());

        Assert.Equal(SkillSyncOutcome.Parsed, result.SkillSync.Outcome);
        Assert.Equal(11, result.SkillSync.Notice.PveRemainSp);
    }

    [Fact]
    public async Task EnterTown_collects_a_0_19_that_arrives_in_the_character_list_window()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice(), GoodWire(12, 32)),
            slot => HostTestKit.EnterComplete());

        Assert.Equal(SkillSyncOutcome.Parsed, result.SkillSync.Outcome);
        Assert.Equal(12, result.SkillSync.Notice.PveRemainSp);
    }

    [Fact]
    public async Task EnterTown_collects_a_0_19_that_arrives_in_the_tail_window_after_the_slot_window_cap()
    {
        // 选角窗口上限 64 帧:1 帧 124 + 63 帧无关帧填满,第 65 帧(0/19)落进尾窗口
        var burst = new List<byte[]> { DungeonEntryWire.Notice(124, new byte[] { 0 }) };
        for (int i = 0; i < 63; i++)
        {
            burst.Add(DungeonEntryWire.Notice(910, new byte[] { 1 }));
        }
        burst.Add(GoodWire(13, 33));

        OnlineEntryResult result = await Enter(HostTestKit.LoginOk(), HostTestKit.Frames(), slot => burst.ToArray());

        Assert.True(result.Entered);
        Assert.Equal(SkillSyncOutcome.Parsed, result.SkillSync.Outcome);
        Assert.Equal(13, result.SkillSync.Notice.PveRemainSp);
    }

    [Fact]
    public async Task EnterTown_with_several_0_19_across_windows_keeps_the_last_one()
    {
        OnlineEntryResult result = await Enter(
            Concat(HostTestKit.LoginOk(), GoodWire(10, 41)),
            HostTestKit.Frames(HostTestKit.DirectListNotice(), GoodWire(20, 42)),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), GoodWire(30, 43)));

        SkillSyncSnapshot skills = result.SkillSync;
        Assert.Equal(3, skills.FramesSeen);
        Assert.Equal(3, skills.FramesParsed);
        Assert.Equal(30, skills.Notice.PveRemainSp);
        Assert.Equal(43, skills.Notice.Pve.Entries.Single().SkillId);
    }

    [Fact]
    public async Task EnterTown_parsed_then_malformed_does_not_wipe_the_good_state()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice(), GoodWire(10, 51)),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), BrokenWire()));

        SkillSyncSnapshot skills = result.SkillSync;
        Assert.Equal(SkillSyncOutcome.Parsed, skills.Outcome);
        Assert.Equal(10, skills.Notice.PveRemainSp);
        Assert.Equal(2, skills.FramesSeen);
        Assert.Equal(1, skills.FramesParsed);
        Assert.Equal(1, skills.FramesMalformed);
    }

    [Fact]
    public async Task EnterTown_only_malformed_0_19_is_ParseFailed_and_not_NotReceived()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), BrokenWire()));

        Assert.True(result.Entered);
        Assert.Equal(SkillSyncOutcome.ParseFailed, result.SkillSync.Outcome);
        Assert.Null(result.SkillSync.Notice);
        Assert.Equal(1, result.SkillSync.FramesSeen);
        Assert.Equal(1, result.SkillSync.FramesMalformed);
    }

    [Fact]
    public async Task EnterTown_class_one_packet_19_is_not_recognized_as_skill_info()
    {
        // 类 1 的 19 号载荷恰好是读得通的 0/19 正文:类不对,不认
        byte[] cmd19 = DungeonEntryWire.Reply(19, ItemWire.DirectFramePayload(V1Body(), 19));

        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), cmd19));

        Assert.True(result.Entered);
        Assert.Equal(SkillSyncOutcome.NotReceived, result.SkillSync.Outcome);
        Assert.Equal(0, result.SkillSync.FramesSeen);
    }

    [Fact]
    public async Task EnterTown_does_not_see_the_0_19_in_the_window_of_a_slot_that_was_refused()
    {
        // 槽 0 被拒(回包 4 失败),它的窗口里有一个 0/19;槽 1 进城,窗口里没有。快照只看进城那一槽的窗口,所以是 NotReceived
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(),
            slot => slot == 0
                ? HostTestKit.Frames(DungeonEntryWire.Reply(4, new byte[] { 0, 4 }), GoodWire(10, 61))
                : HostTestKit.EnterComplete());

        Assert.True(result.Entered);
        Assert.Equal(1, result.Slot);
        Assert.Equal(SkillSyncOutcome.NotReceived, result.SkillSync.Outcome);
        Assert.Equal(0, result.SkillSync.FramesSeen);
    }

    [Fact]
    public async Task EnterTown_failure_leaves_SkillSync_null()
    {
        OnlineEntryResult result = await Enter(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(GoodWire(10, 71)),
            slot => HostTestKit.Frames(),
            maxSlots: 2);

        Assert.False(result.Entered);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.Null(result.SkillSync);
    }

    [Fact]
    public async Task EnterTown_skill_info_does_not_change_the_other_snapshots_fields()
    {
        // 同一批帧里夹一个 0/19:ItemSync 的帧数多 1(它数喂进去的全部帧),但读通数、各空间都不受影响
        OnlineEntryResult without = await Enter(HostTestKit.LoginOk(), HostTestKit.Frames(), slot => HostTestKit.EnterComplete());
        OnlineEntryResult with = await Enter(HostTestKit.LoginOk(), HostTestKit.Frames(),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), GoodWire(10, 81)));

        Assert.Equal(without.ItemSync.FramesSeen + 1, with.ItemSync.FramesSeen);
        Assert.Equal(without.ItemSync.FramesParsed, with.ItemSync.FramesParsed);
        Assert.Equal(without.ItemSync.FramesMalformed, with.ItemSync.FramesMalformed);
        Assert.Equal(without.Snapshot.FramesParsed, with.Snapshot.FramesParsed);
        Assert.Equal(without.Snapshot.EnterComplete, with.Snapshot.EnterComplete);
    }

    // ======== Detach 与分阶段会话 ========

    [Fact]
    public async Task RunAsync_preserves_SkillSync_across_OnlineClientSession_Detach()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => HostTestKit.TownScript(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice(), GoodWire(10, 91)),
            slot => HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), GoodWire(20, 92)));

        using OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.True(result.Entered);
        Assert.NotNull(result.SkillSync);
        Assert.Equal(SkillSyncOutcome.Parsed, result.SkillSync.Outcome);
        Assert.Equal(2, result.SkillSync.FramesParsed);
        Assert.Equal(20, result.SkillSync.Notice.PveRemainSp);
    }

    [Fact]
    public async Task RunAsync_without_a_0_19_still_hands_back_a_NotReceived_snapshot()
    {
        var rig = new OnlineFlowRig();

        using OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.True(result.Entered);
        Assert.NotNull(result.SkillSync);
        Assert.Equal(SkillSyncOutcome.NotReceived, result.SkillSync.Outcome);
    }

    [Fact]
    public async Task Staged_SelectCharacterAsync_exposes_SkillSync_on_success_and_null_on_failure()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => HostTestKit.TownScript(
            HostTestKit.LoginOk(),
            HostTestKit.Frames(HostTestKit.DirectListNotice()),
            slot => slot == 1
                ? HostTestKit.Frames(DungeonEntryWire.Notice(124, new byte[] { 0 }), GoodWire(40, 95))
                : HostTestKit.Frames(DungeonEntryWire.Reply(4, new byte[] { 0, 4 })));

        using OnlineClientSession client = await rig.LoggedIn();
        OnlineConnectResult connected = await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 20);
        Assert.True(connected.IsSuccess);

        OnlineSelectCharacterResult failed = await GatewayTestSupport.Bounded(client.SelectCharacterAsync(0), 20);
        Assert.False(failed.Entered);
        Assert.Null(failed.SkillSync);

        OnlineSelectCharacterResult ok = await GatewayTestSupport.Bounded(client.SelectCharacterAsync(1), 20);
        Assert.True(ok.Entered);
        Assert.NotNull(ok.SkillSync);
        Assert.Equal(SkillSyncOutcome.Parsed, ok.SkillSync.Outcome);
        Assert.Equal(40, ok.SkillSync.Notice.PveRemainSp);
        Assert.Equal(95, ok.SkillSync.Notice.Pve.Entries.Single().SkillId);

        // Detach 把分阶段结果也原样带出去(失败结果仍为 null)
        using OnlineEntryResult detachedOk = client.Detach(ok.EntryResult);
        Assert.Equal(40, detachedOk.SkillSync.Notice.PveRemainSp);
    }
}
