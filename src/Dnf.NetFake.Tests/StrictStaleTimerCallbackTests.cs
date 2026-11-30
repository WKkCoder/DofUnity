using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 装载超时定时器的竞态护栏。真实定时器(<see cref="System.Threading.Timer"/>)到点后,回调先交给线程池、再去抢连接锁;
/// 在它抢到锁之前,服务端可能已经把这个定时器作废并重起了新的(例如刚好成功换房)。这时迟到的旧回调看到的是
/// "连接没关、副本还在、定时器句柄非空",只有"代号对不上就忽略"这一条能拦住它,拦不住就会在新定时器的期限之前误踢人。
/// 手动拨表的时钟在 Dispose 之后回调确实不会再跑,碰不到这条路径,所以这里用一个"Dispose 只作记号、回调留给测试补发"的调度器来模拟。
/// </summary>
public sealed class StrictStaleTimerCallbackTests
{
    [Fact]
    public async Task A_load_timer_callback_that_was_already_dispatched_when_the_timer_was_replaced_does_not_kick_the_user()
    {
        var scheduler = new FakeDispatchedCallbackScheduler();
        using var rig = new StrictRig(scenario =>
        {
            StrictRig.Corridor(2)(scenario);
            scenario.Strict.Scheduler = scheduler;
        }, manualClock: false);
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);   // 成功换房:开局那个装载定时器被作废,新的起来

        List<FakeDispatchedCallbackScheduler.Entry> loadTimers = scheduler.EntriesWithDelay(rig.Scenario.Strict.LoadTimeout);
        Assert.Equal(2, loadTimers.Count);
        Assert.True(loadTimers[0].Disposed);
        Assert.False(loadTimers[1].Disposed);

        loadTimers[0].Callback();                                              // 旧回调"迟到":已经在线程池里排着,Dispose 撤不回来

        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_start_room"));
        Assert.Equal(0, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
        Assert.Equal(0, await client.ReadForAsync(150));

        // 对照:现行定时器的回调走同一条路确实踢人——上面没踢是"代号对不上"拦的,不是回调本身不起作用
        int before = client.Session.Events.Count;
        loadTimers[1].Callback();
        List<SessionEvent> events = await StrictRig.WaitInboundEventsAsync(client, before, 9);
        Assert.Equal(StrictRig.ReturnSequenceIds, events.ConvertAll(e => e.PacketId));
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_after_move"));
    }
}

/// <summary>
/// 测试用调度器:记下每次 <see cref="Schedule"/> 的延时与回调,从不自己触发;<see cref="Entry.Dispose"/> 只打"已作废"的记号,
/// 回调仍可由测试直接调用(模拟"回调已经交给线程池、Dispose 来得太晚")。
/// </summary>
internal sealed class FakeDispatchedCallbackScheduler : IFakeScheduler
{
    private readonly object _gate = new();
    private readonly List<Entry> _entries = new();

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        var entry = new Entry(delay, callback);
        lock (_gate)
        {
            _entries.Add(entry);
        }
        return entry;
    }

    /// <summary>延时恰为 <paramref name="delay"/> 的所有登记项,按登记先后。</summary>
    public List<Entry> EntriesWithDelay(TimeSpan delay)
    {
        lock (_gate)
        {
            return _entries.FindAll(e => e.Delay == delay);
        }
    }

    internal sealed class Entry : IDisposable
    {
        public Entry(TimeSpan delay, Action callback)
        {
            Delay = delay;
            Callback = callback;
        }

        public TimeSpan Delay { get; }

        public Action Callback { get; }

        /// <summary>被服务端 Dispose 过(作废)。</summary>
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }
    }
}
