namespace Dnf.NetFake.Tests;

/// <summary>手动拨表的定时器:严格模式的装载超时与保活测试都靠它不等真实的几百秒。</summary>
public sealed class FakeManualSchedulerTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_callback_fires_only_once_its_due_time_is_reached()
    {
        var clock = new FakeManualScheduler();
        int fired = 0;
        clock.Schedule(S(10), () => fired++);

        clock.Advance(S(9.999));
        Assert.Equal(0, fired);
        Assert.Equal(1, clock.PendingCount);
        Assert.Equal(S(0.001), clock.NextDueIn.Value);

        clock.Advance(S(0.001));
        Assert.Equal(1, fired);
        Assert.Equal(0, clock.PendingCount);
        Assert.Null(clock.NextDueIn);

        clock.Advance(S(100));
        Assert.Equal(1, fired);
        Assert.Equal(S(110), clock.Now);
    }

    [Fact]
    public void Callbacks_run_in_due_order_and_ties_run_in_registration_order()
    {
        var clock = new FakeManualScheduler();
        var order = new List<string>();
        clock.Schedule(S(20), () => order.Add("c"));
        clock.Schedule(S(10), () => order.Add("a1"));
        clock.Schedule(S(10), () => order.Add("a2"));
        clock.Schedule(S(15), () => order.Add("b"));

        clock.Advance(S(30));

        Assert.Equal(new[] { "a1", "a2", "b", "c" }, order);
    }

    [Fact]
    public void A_disposed_timer_never_fires()
    {
        var clock = new FakeManualScheduler();
        int fired = 0;
        IDisposable timer = clock.Schedule(S(5), () => fired++);
        clock.Schedule(S(6), () => fired += 10);

        timer.Dispose();
        Assert.Equal(1, clock.PendingCount);
        clock.Advance(S(10));

        Assert.Equal(10, fired);
    }

    [Fact]
    public void A_timer_registered_inside_a_callback_fires_in_the_same_advance_when_it_is_due()
    {
        var clock = new FakeManualScheduler();
        var times = new List<TimeSpan>();
        void Tick()
        {
            times.Add(clock.Now);
            if (times.Count < 5)
            {
                clock.Schedule(S(300), Tick);
            }
        }
        clock.Schedule(S(300), Tick);

        clock.Advance(S(1000));

        // 300、600、900 到点;1200 还没到
        Assert.Equal(new[] { S(300), S(600), S(900) }, times);
        Assert.Equal(1, clock.PendingCount);
        Assert.Equal(S(200), clock.NextDueIn.Value);
        Assert.Equal(S(1000), clock.Now);
    }

    [Fact]
    public void A_zero_or_negative_delay_is_due_immediately_at_the_next_advance()
    {
        var clock = new FakeManualScheduler();
        int fired = 0;
        clock.Schedule(TimeSpan.Zero, () => fired++);
        clock.Schedule(S(-5), () => fired++);

        clock.Advance(TimeSpan.Zero);

        Assert.Equal(2, fired);
    }

    [Fact]
    public void Advancing_by_a_negative_amount_is_rejected()
    {
        var clock = new FakeManualScheduler();
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(S(-1)));
    }

    [Fact]
    public async Task The_real_scheduler_fires_once_and_can_be_cancelled()
    {
        var real = new FakeRealScheduler();
        using var fired = new ManualResetEventSlim(false);
        int count = 0;
        using IDisposable timer = real.Schedule(TimeSpan.FromMilliseconds(30), () =>
        {
            Interlocked.Increment(ref count);
            fired.Set();
        });
        Assert.True(fired.Wait(TimeSpan.FromSeconds(5)));
        await Task.Delay(100);
        Assert.Equal(1, count);

        int cancelled = 0;
        IDisposable never = real.Schedule(TimeSpan.FromMilliseconds(60), () => Interlocked.Increment(ref cancelled));
        never.Dispose();
        await Task.Delay(250);
        Assert.Equal(0, cancelled);
    }
}
