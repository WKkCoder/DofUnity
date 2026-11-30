using Dnf.Net.Frame;
using Dnf.Net.Session;
using static Dnf.Net.Tests.SkillWire;

namespace Dnf.Net.Tests;

/// <summary>
/// 进城快照的归约器(<see cref="SkillSyncParser"/> 与 <see cref="SkillSyncSnapshot"/>):
/// 空帧、只有别的包、一个读通、多个读通取最后一个、先读通后读不通不冲掉、全读不通、空引用项、类 1 的 19 号不认、"没收到"与"收到但读不通"的区分。
/// 帧一律走真实的 <see cref="ServerFrameDecoder"/> 解出来(<see cref="ItemWire.FrameOf"/>),期望值是手算的字面量。
/// </summary>
public sealed class SkillSyncParserTests
{
    /// <summary>读不通的 0/19:只有一个字节(载荷原样进帧,不补零,所以确实读不通)。</summary>
    private static DecodedFrame Broken()
    {
        return Noti19Raw(new byte[] { 0x3c });
    }

    /// <summary>一个剩余技能点为 <paramref name="sp"/>、PvE 与 PvP 各一个条目的好包(技能号取 <paramref name="skill"/>)。</summary>
    private static DecodedFrame Good(int sp, int skill)
    {
        return Noti19(Body(Block(sp, Entry(0, skill, 1, 4)), Block(sp, Entry(0, skill, 1, 4))));
    }

    // ---------- 没收到 ----------

    [Fact]
    public void Null_frames_give_an_empty_NotReceived_snapshot()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(null);

        Assert.NotNull(snapshot);
        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.False(snapshot.HasNotice);
        Assert.Null(snapshot.Notice);
        Assert.Equal(0, snapshot.FramesSeen);
        Assert.Equal(0, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
    }

    [Fact]
    public void An_empty_frame_list_gives_an_empty_NotReceived_snapshot()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new DecodedFrame[0]);

        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.Null(snapshot.Notice);
        Assert.Equal(0, snapshot.FramesSeen);
    }

    [Fact]
    public void The_shared_Empty_snapshot_is_NotReceived_with_zero_counts()
    {
        Assert.Equal(SkillSyncOutcome.NotReceived, SkillSyncSnapshot.Empty.Outcome);
        Assert.Null(SkillSyncSnapshot.Empty.Notice);
        Assert.False(SkillSyncSnapshot.Empty.HasNotice);
        Assert.Equal(0, SkillSyncSnapshot.Empty.FramesSeen);
        Assert.Equal(0, SkillSyncSnapshot.Empty.FramesParsed);
        Assert.Equal(0, SkillSyncSnapshot.Empty.FramesMalformed);
    }

    [Fact]
    public void Frames_of_other_packets_are_skipped_and_not_counted()
    {
        // 别的类 0 通知(物品空间包 13、增量包 14、快捷键 452、进城完成 124)与别的类 1 回包:一个都不算 0/19,也不进计数
        DecodedFrame[] frames =
        {
            ItemWire.FrameOf(ItemWire.ClassNoti, 13, new byte[] { 1, 2, 3, 4 }),
            ItemWire.FrameOf(ItemWire.ClassNoti, 14, new byte[] { 1, 2, 3, 4 }),
            ItemWire.FrameOf(ItemWire.ClassNoti, 452, new byte[] { 1, 2, 3, 4 }),
            ItemWire.FrameOf(ItemWire.ClassNoti, 124, new byte[] { 0 }),
            ItemWire.FrameOf(ItemWire.ClassCmd, 4, new byte[] { 0, 4 }),
        };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.Equal(0, snapshot.FramesSeen);
        Assert.Equal(0, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
    }

    [Fact]
    public void Packet_numbers_next_to_19_are_not_skill_info()
    {
        // 18 与 20 的载荷恰好是个读得通的 0/19 正文:包号不对就不能当技能包
        byte[] payload = WithTail(V1Body());
        DecodedFrame[] frames =
        {
            ItemWire.FrameOf(ItemWire.ClassNoti, 18, payload),
            ItemWire.FrameOf(ItemWire.ClassNoti, 20, payload),
        };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.Equal(0, snapshot.FramesSeen);
    }

    [Fact]
    public void Class_one_packet_19_is_a_different_command_space_and_is_not_recognized()
    {
        // 类 1(命令回包)的 19 号载荷恰好是个读得通的 0/19 正文:类不对就不认,既不解析也不计数
        DecodedFrame cmd19 = ItemWire.FrameOf(ItemWire.ClassCmd, 19, WithTail(V1Body()));

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { cmd19 });

        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.Null(snapshot.Notice);
        Assert.Equal(0, snapshot.FramesSeen);
        Assert.Equal(0, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
    }

    // ---------- 读通 ----------

    [Fact]
    public void One_good_0_19_is_parsed_and_counted()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Noti19(V1Body()) });

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.True(snapshot.HasNotice);
        Assert.Equal(1, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
        Assert.Equal(60, snapshot.Notice.PveRemainSp);
        Assert.Equal(8, snapshot.Notice.Pve.Entries.Count);
        Assert.Equal(8, snapshot.Notice.Pvp.Entries.Count);
        Assert.Equal(4, snapshot.Notice.TrailingByteCount);
        Assert.True(snapshot.Notice.TreesEqual);
    }

    [Fact]
    public void The_notice_in_the_snapshot_is_the_first_block_for_pve_and_the_second_for_pvp()
    {
        DecodedFrame frame = Noti19(Body(Block(11, Entry(0, 21, 1, 4)), Block(22, Entry(0, 22, 1, 4))));

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { frame });

        Assert.Equal(21, snapshot.Notice.Pve.Entries.Single().SkillId);
        Assert.Equal(22, snapshot.Notice.Pvp.Entries.Single().SkillId);
        Assert.Equal(11, snapshot.Notice.PveRemainSp);
        Assert.Equal(22, snapshot.Notice.PvpRemainSp);
    }

    [Fact]
    public void A_good_0_19_between_other_packets_is_found_and_the_others_are_not_counted()
    {
        DecodedFrame[] frames =
        {
            ItemWire.FrameOf(ItemWire.ClassNoti, 13, new byte[] { 1, 2, 3, 4 }),
            Noti19(V1Body()),
            ItemWire.FrameOf(ItemWire.ClassNoti, 14, new byte[] { 1, 2, 3, 4 }),
            ItemWire.FrameOf(ItemWire.ClassCmd, 19, WithTail(V1Body())),
        };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(1, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesParsed);
    }

    // ---------- 多个:最后一个读通的为准 ----------

    [Fact]
    public void With_several_good_ones_the_last_one_wins_whole()
    {
        DecodedFrame[] frames = { Good(10, 31), Good(20, 32), Good(30, 33) };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(3, snapshot.FramesSeen);
        Assert.Equal(3, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
        Assert.Equal(30, snapshot.Notice.PveRemainSp);
        Assert.Equal(33, snapshot.Notice.Pve.Entries.Single().SkillId);
    }

    [Fact]
    public void A_later_good_one_replaces_an_earlier_one_as_a_whole_not_merged()
    {
        // 前一份有槽 0 与槽 1,后一份只有槽 2:结果只能是后一份,不能把前一份的槽并进来
        DecodedFrame first = Noti19(Body(Block(5, Entry(0, 41, 1), Entry(1, 42, 1)), Block(5)));
        DecodedFrame second = Noti19(Body(Block(6, Entry(2, 43, 1)), Block(6)));

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { first, second });

        Assert.Equal(6, snapshot.Notice.PveRemainSp);
        Assert.Equal(new[] { 2 }, snapshot.Notice.Pve.Entries.Select(e => (int)e.Slot).ToArray());
        Assert.Null(snapshot.Notice.Pve.FindBySlot(0));
    }

    [Fact]
    public void The_last_good_one_wins_even_with_other_packets_in_between()
    {
        DecodedFrame[] frames =
        {
            Good(10, 51),
            ItemWire.FrameOf(ItemWire.ClassNoti, 13, new byte[] { 1, 2, 3, 4 }),
            Good(20, 52),
            ItemWire.FrameOf(ItemWire.ClassNoti, 452, new byte[] { 1, 2, 3, 4 }),
        };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(20, snapshot.Notice.PveRemainSp);
        Assert.Equal(2, snapshot.FramesSeen);
    }

    // ---------- 读不通的不冲掉读通的 ----------

    [Fact]
    public void A_malformed_one_after_a_good_one_does_not_wipe_the_good_state()
    {
        DecodedFrame[] frames = { Good(10, 61), Broken() };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(10, snapshot.Notice.PveRemainSp);
        Assert.Equal(61, snapshot.Notice.Pve.Entries.Single().SkillId);
        Assert.Equal(2, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesParsed);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void A_malformed_one_before_a_good_one_is_counted_and_the_good_one_is_kept()
    {
        DecodedFrame[] frames = { Broken(), Good(10, 71) };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(10, snapshot.Notice.PveRemainSp);
        Assert.Equal(2, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesParsed);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void Good_then_broken_then_good_keeps_the_last_good_one()
    {
        DecodedFrame[] frames = { Good(10, 81), Broken(), Good(30, 82), Broken() };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(30, snapshot.Notice.PveRemainSp);
        Assert.Equal(82, snapshot.Notice.Pve.Entries.Single().SkillId);
        Assert.Equal(4, snapshot.FramesSeen);
        Assert.Equal(2, snapshot.FramesParsed);
        Assert.Equal(2, snapshot.FramesMalformed);
    }

    // ---------- 全读不通:与"没收到"区分 ----------

    [Fact]
    public void Only_malformed_ones_is_ParseFailed_which_differs_from_NotReceived()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Broken(), Broken() });

        Assert.Equal(SkillSyncOutcome.ParseFailed, snapshot.Outcome);
        Assert.NotEqual(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.False(snapshot.HasNotice);
        Assert.Null(snapshot.Notice);
        Assert.Equal(2, snapshot.FramesSeen);
        Assert.Equal(0, snapshot.FramesParsed);
        Assert.Equal(2, snapshot.FramesMalformed);
    }

    [Fact]
    public void A_single_malformed_one_is_ParseFailed()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Broken() });

        Assert.Equal(SkillSyncOutcome.ParseFailed, snapshot.Outcome);
        Assert.Equal(1, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void An_empty_payload_0_19_counts_as_seen_and_malformed()
    {
        // 载荷为空是读不通的 0/19(收到了),不是"没收到"
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Noti19Raw(new byte[0]) });

        Assert.Equal(SkillSyncOutcome.ParseFailed, snapshot.Outcome);
        Assert.Equal(1, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesMalformed);
    }

    [Fact]
    public void A_declared_count_that_does_not_fit_makes_the_frame_malformed()
    {
        // n0 声明 3 个、只有 1 个:整包拒绝,不给部分结果
        byte[] body = new NoticePayloadBuilder().U16(5).U8(3).Raw(Entry(0, 91, 1)).ToArray();

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new[] { Noti19Raw(body) });

        Assert.Equal(SkillSyncOutcome.ParseFailed, snapshot.Outcome);
        Assert.Null(snapshot.Notice);
    }

    // ---------- 空引用项 ----------

    [Fact]
    public void Null_list_items_are_ignored_and_not_counted()
    {
        DecodedFrame[] frames = { null, Good(10, 101), null, null };

        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(1, snapshot.FramesSeen);
        Assert.Equal(1, snapshot.FramesParsed);
        Assert.Equal(0, snapshot.FramesMalformed);
    }

    [Fact]
    public void A_list_of_only_nulls_is_NotReceived()
    {
        SkillSyncSnapshot snapshot = SkillSyncParser.Parse(new DecodedFrame[] { null, null });

        Assert.Equal(SkillSyncOutcome.NotReceived, snapshot.Outcome);
        Assert.Equal(0, snapshot.FramesSeen);
    }

    // ---------- 不抛、计数自洽 ----------

    [Fact]
    public void Random_payloads_never_throw_and_the_counters_stay_consistent()
    {
        Random random = new Random(20261130);
        for (int round = 0; round < 400; round++)
        {
            var frames = new List<DecodedFrame>();
            int count = random.Next(0, 6);
            for (int i = 0; i < count; i++)
            {
                byte[] payload = new byte[random.Next(1, 120)];
                random.NextBytes(payload);
                frames.Add(random.Next(0, 4) == 0
                    ? ItemWire.FrameOf(ItemWire.ClassNoti, 13, payload)
                    : Noti19Raw(payload));
            }

            SkillSyncSnapshot snapshot = SkillSyncParser.Parse(frames);

            Assert.Equal(snapshot.FramesSeen, snapshot.FramesParsed + snapshot.FramesMalformed);
            Assert.Equal(snapshot.FramesParsed > 0, snapshot.HasNotice);
            Assert.Equal(snapshot.FramesSeen == 0, snapshot.Outcome == SkillSyncOutcome.NotReceived);
            Assert.Equal(snapshot.FramesSeen > 0 && snapshot.FramesParsed == 0, snapshot.Outcome == SkillSyncOutcome.ParseFailed);
        }
    }

    [Fact]
    public void Parsing_does_not_modify_the_frame_list_or_the_payloads()
    {
        DecodedFrame good = Noti19(V1Body());
        byte[] before = (byte[])good.Payload.Clone();
        DecodedFrame[] frames = { good };

        SkillSyncParser.Parse(frames);
        SkillSyncParser.Parse(frames);

        Assert.Equal(before, good.Payload);
        Assert.Single(frames);
    }
}
