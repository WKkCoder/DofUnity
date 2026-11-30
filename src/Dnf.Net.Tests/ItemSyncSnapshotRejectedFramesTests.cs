using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// <see cref="ItemSyncSnapshot"/> 新增的被拒帧属性与构造入口:旧的 17 参数构造器照旧可用(没有被拒帧),
/// 新的 19 参数构造器保序、丢空引用、拷贝入参数组、把负的省略数当 0,对外列表只读;<see cref="ItemRejectedFrame"/> 的取值透传。
/// </summary>
public class ItemSyncSnapshotRejectedFramesTests
{
    private static ItemRejectedFrame Frame(int id, int length = 0, ItemFrameRejectReason reason = ItemFrameRejectReason.Malformed)
    {
        return new ItemRejectedFrame(PacketClass.Noti, id, length, reason, null, null, null);
    }

    private static ItemSyncSnapshot Legacy(int seen = 3, int parsed = 1, int malformed = 2, int unresolved = 1)
    {
        return new ItemSyncSnapshot(
            new Dictionary<ItemSpace, ItemSpaceState>(),
            null, null, null, null, null, null, null, null, null, null, null, null,
            seen, parsed, malformed, unresolved);
    }

    private static ItemSyncSnapshot WithRejects(ItemRejectedFrame[] frames, int omitted)
    {
        return new ItemSyncSnapshot(
            new Dictionary<ItemSpace, ItemSpaceState>(),
            null, null, null, null, null, null, null, null, null, null, null, null,
            3, 1, 2, 1,
            frames,
            omitted);
    }

    [Fact]
    public void The_legacy_constructor_gives_an_empty_rejected_list_and_keeps_the_counters()
    {
        ItemSyncSnapshot s = Legacy();

        Assert.Equal(3, s.FramesSeen);
        Assert.Equal(1, s.FramesParsed);
        Assert.Equal(2, s.FramesMalformed);
        Assert.Equal(1, s.FramesKindUnresolved);
        Assert.NotNull(s.RejectedFrames);
        Assert.Empty(s.RejectedFrames);
        Assert.Equal(0, s.RejectedFramesOmitted);
        Assert.Equal(0, s.RejectedFrameCount);
    }

    [Fact]
    public void The_new_constructor_keeps_the_order_and_the_counters_are_independent_of_the_records()
    {
        ItemSyncSnapshot s = WithRejects(new[] { Frame(53, 1), Frame(13, 2), Frame(438, 3) }, 4);

        Assert.Equal(new[] { 53, 13, 438 }, s.RejectedFrames.Select(f => f.PacketId).ToArray());
        Assert.Equal(3, s.RejectedFrames.Count);
        Assert.Equal(4, s.RejectedFramesOmitted);
        Assert.Equal(7, s.RejectedFrameCount);
        // 新增入参不碰既有计数
        Assert.Equal(3, s.FramesSeen);
        Assert.Equal(1, s.FramesParsed);
        Assert.Equal(2, s.FramesMalformed);
        Assert.Equal(1, s.FramesKindUnresolved);
    }

    [Fact]
    public void Null_records_are_dropped_and_do_not_count()
    {
        ItemSyncSnapshot s = WithRejects(new[] { null, Frame(53), null, Frame(13), null }, 0);

        Assert.Equal(new[] { 53, 13 }, s.RejectedFrames.Select(f => f.PacketId).ToArray());
        Assert.Equal(2, s.RejectedFrameCount);
    }

    [Fact]
    public void A_null_array_or_a_negative_omitted_count_is_treated_as_nothing()
    {
        ItemSyncSnapshot s = WithRejects(null, -5);

        Assert.Empty(s.RejectedFrames);
        Assert.Equal(0, s.RejectedFramesOmitted);
        Assert.Equal(0, s.RejectedFrameCount);
    }

    [Fact]
    public void Later_changes_to_the_input_array_do_not_reach_the_snapshot()
    {
        ItemRejectedFrame[] input = { Frame(53), Frame(13) };
        ItemSyncSnapshot s = WithRejects(input, 0);

        input[0] = Frame(438);
        input[1] = null;

        Assert.Equal(new[] { 53, 13 }, s.RejectedFrames.Select(f => f.PacketId).ToArray());
    }

    [Fact]
    public void The_rejected_list_is_read_only()
    {
        ItemSyncSnapshot s = WithRejects(new[] { Frame(53) }, 0);

        ICollection<ItemRejectedFrame> asCollection = Assert.IsAssignableFrom<ICollection<ItemRejectedFrame>>(s.RejectedFrames);
        Assert.True(asCollection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => asCollection.Add(Frame(13)));

        // 数组本身也是 IsReadOnly、也不许 Add,但数组允许按下标覆盖;只读壳不允许,也不是能强转回去的数组
        Assert.IsNotType<ItemRejectedFrame[]>(s.RejectedFrames);
        IList<ItemRejectedFrame> asList = Assert.IsAssignableFrom<IList<ItemRejectedFrame>>(s.RejectedFrames);
        Assert.Throws<NotSupportedException>(() => asList[0] = Frame(13));
        Assert.Equal(53, s.RejectedFrames[0].PacketId);
    }

    [Fact]
    public void The_cap_constant_is_sixty_four()
    {
        Assert.Equal(64, ItemSyncSnapshot.MaxRejectedFrames);
    }

    [Fact]
    public void A_rejected_frame_passes_every_field_through()
    {
        ItemRejectedFrame f = new ItemRejectedFrame(PacketClass.Cmd, 587, 12, ItemFrameRejectReason.KindUnresolved, 7, ItemEntryFault.InvalidBlockLength, 33);

        Assert.Equal(PacketClass.Cmd, f.PacketClass);
        Assert.Equal(587, f.PacketId);
        Assert.Equal(12, f.PayloadLength);
        Assert.Equal(ItemFrameRejectReason.KindUnresolved, f.Reason);
        Assert.Equal(7, f.SpaceId);
        Assert.Equal(ItemEntryFault.InvalidBlockLength, f.Fault);
        Assert.Equal(33, f.FailureOffset);
    }

    [Fact]
    public void A_rejected_frame_can_carry_no_optional_fields()
    {
        ItemRejectedFrame f = new ItemRejectedFrame(PacketClass.Noti, 53, 0, ItemFrameRejectReason.Malformed, null, null, null);

        Assert.Null(f.SpaceId);
        Assert.Null(f.Fault);
        Assert.Null(f.FailureOffset);
    }

    [Fact]
    public void The_reason_enum_has_exactly_the_two_documented_values()
    {
        Assert.Equal(new[] { "Malformed", "KindUnresolved" }, Enum.GetNames(typeof(ItemFrameRejectReason)));
    }
}
