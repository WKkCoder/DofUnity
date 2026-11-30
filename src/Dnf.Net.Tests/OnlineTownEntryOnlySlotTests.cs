using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 进城的"只选这一个槽"参数(<c>onlySlot</c>):<see cref="OnlineTownEntry.RunAsync"/> 与内存版 <see cref="OnlineTownEntry.EnterOnSessionAsync"/> 共用同一套区间规则。
/// 不给(null)时与以前逐槽试到第一个能进的完全一样;给了就只发这一个槽的选角命令,进不去就是失败,不顺延;与 MaxSlots 无关;越界(不在 0..255)在发任何网络请求之前抛异常。
/// 全是合成脚本,不连任何东西。
/// </summary>
public sealed class OnlineTownEntryOnlySlotTests
{
    private static byte[] SelectedSlots(DungeonEntryPipe pipe)
    {
        return pipe.ClientFrames.Where(f => f.Id == 4).Select(f => f.Plain[0]).ToArray();
    }

    private static Func<DungeonEntryClientFrame, IEnumerable<byte[]>> Script(Func<int, byte[][]> select)
    {
        return HostTestKit.TownScript(HostTestKit.LoginOk(), HostTestKit.Frames(HostTestKit.DirectListNotice()), select);
    }

    private static byte[][] Refused(byte code = 4)
    {
        return HostTestKit.Frames(DungeonEntryWire.Reply(4, SelectCharacterSpec.Failure(code)));
    }

    private static async Task<(OnlineEntryResult Result, DungeonEntryPipe Pipe, CountingConnection Connection, List<OnlineStage> Stages)> InMemory(
        Func<int, byte[][]> select, int maxSlots, int? onlySlot)
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        pipe.Script = Script(select);
        var connection = new CountingConnection();
        var stages = new List<OnlineStage>();
        var entry = new OnlineTownEntry(HostTestKit.Settings(maxSlots));
        OnlineEntryResult result = await GatewayTestSupport.Bounded(
            entry.EnterOnSessionAsync(session, "TOKEN900", 0, connection, stages.Add, HostTestKit.TownWindows, CancellationToken.None, onlySlot), 20);
        return (result, pipe, connection, stages);
    }

    // ======== RunAsync(完整链) ========

    [Fact]
    public async Task RunAsync_without_onlySlot_still_tries_the_slots_in_order_until_one_enters()
    {
        var rig = new OnlineFlowRig();
        rig.Settings.MaxSlots = 3;
        rig.ScriptFactory = _ => Script(slot => slot == 2 ? HostTestKit.EnterComplete() : Refused());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.True(result.Entered);
        Assert.Equal(2, result.Slot);
        Assert.Equal(new byte[] { 0, 1, 2 }, SelectedSlots(rig.Channels[0].Pipe));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task RunAsync_with_onlySlot_selects_exactly_that_slot_and_sends_no_other_select(int slot)
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => Script(_ => HostTestKit.EnterComplete());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(onlySlot: slot), 20);

        Assert.True(result.Entered);
        Assert.Equal(slot, result.Slot);
        Assert.Equal(new[] { (byte)slot }, SelectedSlots(rig.Channels[0].Pipe));
    }

    [Fact]
    public async Task RunAsync_with_onlySlot_that_is_refused_fails_instead_of_falling_through_to_the_next_slot()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => Script(slot => slot == 1 ? Refused(0x13) : HostTestKit.EnterComplete());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(onlySlot: 1), 20);

        Assert.False(result.Entered);
        Assert.Equal(OnlineStage.SelectSlot, result.Stage);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.NotNull(result.SelectCharacter);
        Assert.Equal((byte)0x13, result.SelectCharacter.FailureCode);
        Assert.Equal(new byte[] { 1 }, SelectedSlots(rig.Channels[0].Pipe));
    }

    [Fact]
    public async Task RunAsync_with_onlySlot_that_stays_silent_fails_after_one_attempt()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => Script(slot => slot == 2 ? HostTestKit.Frames() : HostTestKit.EnterComplete());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(onlySlot: 2), 20);

        Assert.False(result.Entered);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.Equal(new byte[] { 2 }, SelectedSlots(rig.Channels[0].Pipe));
    }

    [Fact]
    public async Task RunAsync_with_onlySlot_does_not_depend_on_MaxSlots()
    {
        var beyond = new OnlineFlowRig();
        beyond.Settings.MaxSlots = 3;
        beyond.ScriptFactory = _ => Script(_ => HostTestKit.EnterComplete());
        OnlineEntryResult past = await GatewayTestSupport.Bounded(beyond.CreateTownEntry().RunAsync(onlySlot: 5), 20);
        Assert.True(past.Entered);
        Assert.Equal(5, past.Slot);
        Assert.Equal(new byte[] { 5 }, SelectedSlots(beyond.Channels[0].Pipe));

        var zero = new OnlineFlowRig();
        zero.Settings.MaxSlots = 0;
        zero.ScriptFactory = _ => Script(_ => HostTestKit.EnterComplete());
        OnlineEntryResult none = await GatewayTestSupport.Bounded(zero.CreateTownEntry().RunAsync(onlySlot: 0), 20);
        Assert.True(none.Entered);
        Assert.Equal(new byte[] { 0 }, SelectedSlots(zero.Channels[0].Pipe));
    }

    [Fact]
    public async Task RunAsync_with_the_largest_slot_byte_is_accepted()
    {
        var rig = new OnlineFlowRig();
        rig.ScriptFactory = _ => Script(_ => HostTestKit.EnterComplete());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(onlySlot: 255), 20);

        Assert.True(result.Entered);
        Assert.Equal(255, result.Slot);
        Assert.Equal(new byte[] { 255 }, SelectedSlots(rig.Channels[0].Pipe));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public async Task RunAsync_with_onlySlot_out_of_range_throws_before_any_network_activity(int slot)
    {
        var rig = new OnlineFlowRig();
        var stages = new List<OnlineStage>();

        ArgumentOutOfRangeException error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => rig.CreateTownEntry().RunAsync(stages.Add, CancellationToken.None, slot));

        Assert.Equal("onlySlot", error.ParamName);
        Assert.Empty(stages);
        Assert.Empty(rig.Channels);
        Assert.Empty(rig.RequestedPorts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public async Task RunAsync_without_onlySlot_tries_exactly_MaxSlots_slots_when_every_slot_is_refused(int maxSlots)
    {
        // 缺省区间的两头:从 0 号起,到 MaxSlots 个槽为止(不看缺省常量 6,也不多试一个)
        var rig = new OnlineFlowRig();
        rig.Settings.MaxSlots = maxSlots;
        rig.ScriptFactory = _ => Script(_ => Refused());

        OnlineEntryResult result = await GatewayTestSupport.Bounded(rig.CreateTownEntry().RunAsync(), 20);

        Assert.False(result.Entered);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.Equal(Enumerable.Range(0, maxSlots).Select(i => (byte)i).ToArray(), SelectedSlots(rig.Channels[0].Pipe));
    }

    // ======== EnterOnSessionAsync(内存版,与 RunAsync 同一套区间) ========

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public async Task EnterOnSession_without_onlySlot_tries_exactly_MaxSlots_slots_when_every_slot_is_refused(int maxSlots)
    {
        (OnlineEntryResult result, DungeonEntryPipe pipe, _, _) = await InMemory(_ => Refused(), maxSlots, onlySlot: null);

        Assert.False(result.Entered);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.Equal(Enumerable.Range(0, maxSlots).Select(i => (byte)i).ToArray(), SelectedSlots(pipe));
    }

    [Fact]
    public async Task EnterOnSession_without_onlySlot_tries_the_slots_in_order_as_before()
    {
        (OnlineEntryResult result, DungeonEntryPipe pipe, _, _) = await InMemory(
            slot => slot == 1 ? HostTestKit.EnterComplete() : Refused(), maxSlots: 3, onlySlot: null);

        Assert.True(result.Entered);
        Assert.Equal(1, result.Slot);
        Assert.Equal(new byte[] { 0, 1 }, SelectedSlots(pipe));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(255)]
    public async Task EnterOnSession_with_onlySlot_selects_exactly_that_slot(int slot)
    {
        (OnlineEntryResult result, DungeonEntryPipe pipe, _, _) = await InMemory(
            _ => HostTestKit.EnterComplete(), maxSlots: 6, onlySlot: slot);

        Assert.True(result.Entered);
        Assert.Equal(slot, result.Slot);
        Assert.Equal(new[] { (byte)slot }, SelectedSlots(pipe));
    }

    [Fact]
    public async Task EnterOnSession_with_onlySlot_that_is_refused_fails_and_does_not_try_the_neighbours()
    {
        (OnlineEntryResult result, DungeonEntryPipe pipe, _, _) = await InMemory(
            slot => slot == 3 ? Refused(0x9f) : HostTestKit.EnterComplete(), maxSlots: 6, onlySlot: 3);

        Assert.False(result.Entered);
        Assert.Equal(OnlineStage.SelectSlot, result.Stage);
        Assert.Equal(OnlineFailure.NoUsableSlot, result.Failure);
        Assert.Equal((byte)0x9f, result.SelectCharacter.FailureCode);
        Assert.Equal(new byte[] { 3 }, SelectedSlots(pipe));
    }

    [Fact]
    public async Task EnterOnSession_with_onlySlot_ignores_MaxSlots()
    {
        (OnlineEntryResult result, DungeonEntryPipe pipe, _, _) = await InMemory(
            _ => HostTestKit.EnterComplete(), maxSlots: 2, onlySlot: 4);

        Assert.True(result.Entered);
        Assert.Equal(4, result.Slot);
        Assert.Equal(new byte[] { 4 }, SelectedSlots(pipe));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public async Task EnterOnSession_with_onlySlot_out_of_range_throws_before_touching_the_session_or_the_connection(int slot)
    {
        (GameClientSession session, DungeonEntryPipe pipe) = await HostTestKit.ReadySession();
        pipe.Script = Script(_ => HostTestKit.EnterComplete());
        var connection = new CountingConnection();
        var stages = new List<OnlineStage>();
        var entry = new OnlineTownEntry(HostTestKit.Settings());

        ArgumentOutOfRangeException error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => entry.EnterOnSessionAsync(session, "TOKEN900", 0, connection, stages.Add, HostTestKit.TownWindows, CancellationToken.None, slot));

        Assert.Equal("onlySlot", error.ParamName);
        Assert.Empty(stages);
        Assert.Empty(pipe.ClientFrames);
        Assert.Equal(0, connection.DisposeCount);
    }
}
