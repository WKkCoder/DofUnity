namespace Dnf.Client.Tests;

/// <summary>
/// 窗口内截图的核心逻辑:配额(总数 300、自动 100、序号)、自动截图的"新阶段"判定与频控(等 500 毫秒、同标签 2000 毫秒窗口、来回抖动)、
/// 手动截图用最新阶段、超限只报一次、自动与手动互不抑制。时间全由测试给(毫秒数与 <see cref="DateTime"/>),不碰真时钟。
/// </summary>
public sealed class DevShotCoreTests
{
    private static readonly DateTime T0 = new DateTime(2026, 11, 27, 9, 5, 3);

    private static string Line(string stage)
    {
        return "DNF_ONLINE stage=" + stage + " event=enter reason=ok";
    }

    // ------------------------------------------------------------------ DevShotBudget

    [Fact]
    public void Budget_hands_out_serials_from_one_and_stops_at_300_total()
    {
        Assert.Equal(300, DevShotBudget.MaxTotal);
        var b = new DevShotBudget();
        for (int i = 1; i <= 300; i++)
        {
            Assert.True(b.TryReserve(false, out int serial));
            Assert.Equal(i, serial);
            Assert.Equal(i, b.Total);
        }

        Assert.False(b.TryReserve(false, out int none));
        Assert.Equal(0, none);
        Assert.Equal(300, b.Total);
        Assert.False(b.TryReserve(true, out int none2));
        Assert.Equal(0, none2);
        Assert.Equal(300, b.Total);
        Assert.Equal(0, b.AutoCount);
    }

    [Fact]
    public void Budget_stops_auto_at_100_while_manual_goes_on()
    {
        Assert.Equal(100, DevShotBudget.MaxAuto);
        var b = new DevShotBudget();
        for (int i = 1; i <= 100; i++)
        {
            Assert.True(b.TryReserve(true, out int serial));
            Assert.Equal(i, serial);
            Assert.Equal(i, b.AutoCount);
        }

        Assert.False(b.TryReserve(true, out int none));
        Assert.Equal(0, none);
        Assert.Equal(100, b.Total);
        Assert.Equal(100, b.AutoCount);

        Assert.True(b.TryReserve(false, out int manual));
        Assert.Equal(101, manual);
        Assert.Equal(100, b.AutoCount);
        Assert.False(b.TryReserve(true, out _));
    }

    [Fact]
    public void Budget_shares_the_total_between_manual_and_auto()
    {
        var b = new DevShotBudget();
        for (int i = 0; i < 250; i++)
        {
            Assert.True(b.TryReserve(false, out _));
        }
        for (int i = 0; i < 50; i++)
        {
            Assert.True(b.TryReserve(true, out int serial));
            Assert.Equal(251 + i, serial);
        }
        Assert.Equal(300, b.Total);
        Assert.Equal(50, b.AutoCount);
        Assert.False(b.TryReserve(true, out _));
        Assert.False(b.TryReserve(false, out _));

        var c = new DevShotBudget();
        for (int i = 0; i < 299; i++)
        {
            Assert.True(c.TryReserve(false, out _));
        }
        Assert.True(c.TryReserve(true, out int last));
        Assert.Equal(300, last);
        Assert.False(c.TryReserve(true, out _));
    }

    // ------------------------------------------------------------------ DevShotAutoPlanner

    [Fact]
    public void Planner_waits_500_ms_after_first_seeing_a_new_stage()
    {
        Assert.Equal(500, DevShotAutoPlanner.SettleDelayMs);
        Assert.Equal(2000, DevShotAutoPlanner.SameLabelWindowMs);
        var p = new DevShotAutoPlanner();

        Assert.False(p.Poll("login", 1000));
        Assert.False(p.Poll("login", 1001));
        Assert.False(p.Poll("login", 1499));
        Assert.True(p.Poll("login", 1500));
        Assert.True(p.Poll("login", 1501));          // 没 Commit 之前一直是"到点"

        p.Commit("login", 1501);
        Assert.False(p.Poll("login", 1502));          // 与上一张自动截图同阶段:不再拍
        Assert.False(p.Poll("login", 9000));
    }

    [Fact]
    public void Planner_never_fires_for_an_unknown_stage_even_after_a_commit()
    {
        var p = new DevShotAutoPlanner();
        Assert.False(p.Poll(null, 0));
        Assert.False(p.Poll(null, 100000));

        p.Commit("a", 100);
        Assert.False(p.Poll(null, 200000));
        Assert.False(p.Poll(null, 300000));
    }

    [Fact]
    public void Planner_ignores_a_commit_without_a_stage()
    {
        var p = new DevShotAutoPlanner();
        p.Commit(null, 5);

        Assert.False(p.Poll("a", 10));
        Assert.False(p.Poll("a", 509));
        Assert.True(p.Poll("a", 510));
    }

    [Fact]
    public void Planner_restarts_the_wait_when_the_stage_changes_while_waiting()
    {
        var p = new DevShotAutoPlanner();

        Assert.False(p.Poll("a", 0));
        Assert.False(p.Poll("b", 400));               // 变了:从 400 重新计
        Assert.False(p.Poll("b", 899));
        Assert.True(p.Poll("b", 900));
    }

    [Fact]
    public void Planner_returning_to_the_last_shot_stage_cancels_the_pending_wait()
    {
        var p = new DevShotAutoPlanner();
        Assert.False(p.Poll("a", 0));
        Assert.True(p.Poll("a", 500));
        p.Commit("a", 500);

        Assert.False(p.Poll("b", 1000));              // b 开始等
        Assert.False(p.Poll("a", 1200));              // 回到已拍过的 a:取消
        Assert.False(p.Poll("b", 1300));              // b 重新开始等(从 1300)
        Assert.False(p.Poll("b", 1500));              // 不取消的话这里本来就到点了
        Assert.False(p.Poll("b", 1799));
        Assert.True(p.Poll("b", 1800));
    }

    [Fact]
    public void Planner_holds_a_same_label_shot_until_two_seconds_after_the_previous_one()
    {
        var p = new DevShotAutoPlanner();
        Assert.False(p.Poll("a", 0));
        Assert.True(p.Poll("a", 500));
        p.Commit("a", 500);
        Assert.False(p.Poll("b", 600));
        Assert.True(p.Poll("b", 1100));
        p.Commit("b", 1100);

        Assert.False(p.Poll("a", 1200));              // 回到 a,从 1200 起等
        Assert.False(p.Poll("a", 1700));              // 等够 500,但距上一张 a(500)才 1200:压住
        Assert.False(p.Poll("a", 2000));
        Assert.False(p.Poll("a", 2499));              // 1999 毫秒
        Assert.True(p.Poll("a", 2500));               // 刚好 2000 毫秒:放行
    }

    [Fact]
    public void Planner_does_not_hold_a_same_label_shot_once_the_window_has_passed()
    {
        var p = new DevShotAutoPlanner();
        Assert.False(p.Poll("a", 0));
        Assert.True(p.Poll("a", 500));
        p.Commit("a", 500);
        Assert.False(p.Poll("b", 600));
        Assert.True(p.Poll("b", 1100));
        p.Commit("b", 1100);

        Assert.False(p.Poll("a", 3000));
        Assert.False(p.Poll("a", 3499));
        Assert.True(p.Poll("a", 3500));               // 窗口早过了,只等 500 毫秒
    }

    [Fact]
    public void Planner_measures_the_window_from_the_latest_shot_of_that_label()
    {
        var p = new DevShotAutoPlanner();
        Assert.False(p.Poll("a", 0));
        Assert.True(p.Poll("a", 500));
        p.Commit("a", 500);
        Assert.False(p.Poll("b", 600));
        Assert.True(p.Poll("b", 1100));
        p.Commit("b", 1100);
        Assert.False(p.Poll("a", 2000));
        Assert.True(p.Poll("a", 2500));
        p.Commit("a", 2500);                           // a 的最近一张换成 2500
        Assert.False(p.Poll("b", 2600));
        Assert.True(p.Poll("b", 3100));
        p.Commit("b", 3100);

        Assert.False(p.Poll("a", 3200));
        Assert.False(p.Poll("a", 3700));              // 距 a 的最近一张(2500)才 1200:压住;若还按第一张(500)算就会放行
        Assert.False(p.Poll("a", 4499));
        Assert.True(p.Poll("a", 4500));
    }

    // ------------------------------------------------------------------ DevShotCore:手动

    [Fact]
    public void Core_decision_default_is_do_nothing()
    {
        DevShotDecision d = default;

        Assert.Equal(DevShotAction.None, d.Action);
        Assert.Equal(0, (int)DevShotAction.None);
        Assert.Null(d.FileName);
        Assert.Null(d.StageLabel);
        Assert.False(d.IsAuto);
    }

    [Fact]
    public void Core_manual_shot_uses_the_latest_stage_or_app_and_counts_serials()
    {
        var core = new DevShotCore(false);
        Assert.Equal("app", core.StageLabel);
        Assert.Equal(0, core.Taken);

        DevShotDecision first = core.RequestManual(T0);
        Assert.Equal(DevShotAction.Capture, first.Action);
        Assert.Equal("shot-0001-app-090503.png", first.FileName);
        Assert.Equal("app", first.StageLabel);
        Assert.False(first.IsAuto);

        core.ObserveLogLine(Line("login"));
        Assert.Equal("login", core.StageLabel);
        DevShotDecision second = core.RequestManual(T0.AddSeconds(7));
        Assert.Equal("shot-0002-login-090510.png", second.FileName);
        Assert.Equal("login", second.StageLabel);

        core.ObserveLogLine(Line("Town/../x"));
        DevShotDecision third = core.RequestManual(T0.AddSeconds(60));
        Assert.Equal("shot-0003-townx-090603.png", third.FileName);
        Assert.Equal(3, core.Taken);
        Assert.Equal(0, core.AutoTaken);
    }

    [Fact]
    public void Core_only_online_stage_lines_move_the_stage()
    {
        var core = new DevShotCore(false);
        core.ObserveLogLine(Line("town"));

        foreach (string line in new string[]
        {
            null, "", "hello", "DNF_NET stage=bad", "DNF_ONLINE event=x reason=y",
            "DNF_SHOT saved=x.png w=1 h=1 stage=bad", "DNF_ONLINE substage=bad", "xDNF_ONLINE stage=bad",
        })
        {
            core.ObserveLogLine(line);
            Assert.Equal("town", core.StageLabel);
        }

        core.ObserveLogLine("DNF_ONLINE result=ok stage=done elapsedMs=5");
        Assert.Equal("done", core.StageLabel);
        core.ObserveLogLine("DNF_ONLINE stage= event=x");
        Assert.Equal("app", core.StageLabel);
    }

    [Fact]
    public void Core_manual_shots_stop_at_300_and_only_the_first_extra_press_reports_limit()
    {
        var core = new DevShotCore(false);
        for (int i = 1; i <= 300; i++)
        {
            DevShotDecision d = core.RequestManual(T0);
            Assert.Equal(DevShotAction.Capture, d.Action);
            Assert.StartsWith("shot-" + i.ToString("D4") + "-app-", d.FileName);
        }

        DevShotDecision limit = core.RequestManual(T0);
        Assert.Equal(DevShotAction.Limit, limit.Action);
        Assert.Null(limit.FileName);
        Assert.Null(limit.StageLabel);
        Assert.False(limit.IsAuto);

        for (int k = 0; k < 3; k++)
        {
            DevShotDecision ignored = core.RequestManual(T0);                 // 之后只忽略,不再打日志
            Assert.Equal(DevShotAction.None, ignored.Action);
            Assert.Null(ignored.FileName);
        }
        Assert.Equal(300, core.Taken);
    }

    // ------------------------------------------------------------------ DevShotCore:自动

    [Fact]
    public void Core_without_auto_never_takes_a_shot_by_itself()
    {
        var core = new DevShotCore(false);
        core.ObserveLogLine(Line("login"));

        for (long t = 0; t <= 20000; t += 100)
        {
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
        }
        Assert.Equal(0, core.Taken);
    }

    [Fact]
    public void Core_auto_fires_500_ms_after_a_new_stage_and_never_repeats_the_same_stage()
    {
        var core = new DevShotCore(true);
        foreach (long t in new long[] { 0, 600, 5000 })
        {
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);       // 还没见过任何阶段
        }

        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(10000, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(10499, T0).Action);
        DevShotDecision first = core.PollAuto(10500, T0);
        Assert.Equal(DevShotAction.Capture, first.Action);
        Assert.True(first.IsAuto);
        Assert.Equal("login", first.StageLabel);
        Assert.Equal("shot-0001-login-090503.png", first.FileName);

        for (long t = 10501; t < 30000; t += 250)
        {
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
        }

        core.ObserveLogLine(Line("town"));
        Assert.Equal(DevShotAction.None, core.PollAuto(30000, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(30499, T0).Action);
        DevShotDecision second = core.PollAuto(30500, T0.AddSeconds(1));
        Assert.Equal(DevShotAction.Capture, second.Action);
        Assert.Equal("shot-0002-town-090504.png", second.FileName);
        Assert.Equal("town", second.StageLabel);
        Assert.Equal(2, core.Taken);
        Assert.Equal(2, core.AutoTaken);
    }

    [Fact]
    public void Core_auto_takes_the_latest_stage_if_it_changed_while_waiting()
    {
        var core = new DevShotCore(true);
        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        core.ObserveLogLine(Line("server"));
        Assert.Equal(DevShotAction.None, core.PollAuto(300, T0).Action);          // 变了,从 300 重新等
        Assert.Equal(DevShotAction.None, core.PollAuto(799, T0).Action);
        DevShotDecision d = core.PollAuto(800, T0);

        Assert.Equal(DevShotAction.Capture, d.Action);
        Assert.Equal("server", d.StageLabel);
        Assert.Equal(1, core.Taken);
    }

    [Fact]
    public void Core_auto_flapping_back_to_the_shot_stage_cancels_and_a_repeat_within_two_seconds_waits()
    {
        var core = new DevShotCore(true);
        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(500, T0).Action);       // login 在 500 拍了

        core.ObserveLogLine(Line("town"));
        Assert.Equal(DevShotAction.None, core.PollAuto(600, T0).Action);
        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(700, T0).Action);          // 回到 login:town 的等待取消
        core.ObserveLogLine(Line("town"));
        Assert.Equal(DevShotAction.None, core.PollAuto(800, T0).Action);          // town 从 800 重新等
        Assert.Equal(DevShotAction.None, core.PollAuto(1100, T0).Action);         // 不取消的话 1100 就拍了
        Assert.Equal(DevShotAction.None, core.PollAuto(1299, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(1300, T0).Action);      // town 在 1300 拍了

        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(1400, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(1900, T0).Action);         // 等够 500,但距上一张 login(500)才 1400:压住
        Assert.Equal(DevShotAction.None, core.PollAuto(2499, T0).Action);
        DevShotDecision again = core.PollAuto(2500, T0);                          // 刚好 2000
        Assert.Equal(DevShotAction.Capture, again.Action);
        Assert.Equal("login", again.StageLabel);
        Assert.Equal("shot-0003-login-090503.png", again.FileName);
        Assert.Equal(3, core.AutoTaken);
    }

    [Fact]
    public void Core_auto_stops_at_100_and_reports_limit_exactly_once()
    {
        var core = new DevShotCore(true);
        long t = 0;
        for (int i = 1; i <= 100; i++)
        {
            core.ObserveLogLine(Line("s" + i));
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
            DevShotDecision d = core.PollAuto(t + 500, T0);
            Assert.Equal(DevShotAction.Capture, d.Action);
            Assert.True(d.IsAuto);
            Assert.Equal("s" + i, d.StageLabel);
            Assert.StartsWith("shot-" + i.ToString("D4") + "-s" + i + "-", d.FileName);
            t += 3000;
        }
        Assert.Equal(100, core.AutoTaken);

        core.ObserveLogLine(Line("s101"));
        Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
        DevShotDecision limit = core.PollAuto(t + 500, T0);
        Assert.Equal(DevShotAction.Limit, limit.Action);
        Assert.True(limit.IsAuto);
        Assert.Null(limit.FileName);
        Assert.Null(limit.StageLabel);

        for (int i = 102; i < 112; i++)
        {
            core.ObserveLogLine(Line("s" + i));
            t += 3000;
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
            Assert.Equal(DevShotAction.None, core.PollAuto(t + 500, T0).Action);
            Assert.Equal(DevShotAction.None, core.PollAuto(t + 5000, T0).Action);
        }
        Assert.Equal(100, core.AutoTaken);
        Assert.Equal(100, core.Taken);

        DevShotDecision manual = core.RequestManual(T0);
        Assert.Equal(DevShotAction.Capture, manual.Action);
        Assert.StartsWith("shot-0101-s111-", manual.FileName);

        // 自动那一种上限报过了,不影响总数这一种:手动打满 300 张后第一次超出照样报一次
        for (int i = 102; i <= 300; i++)
        {
            Assert.Equal(DevShotAction.Capture, core.RequestManual(T0).Action);
        }
        DevShotDecision totalLimit = core.RequestManual(T0);
        Assert.Equal(DevShotAction.Limit, totalLimit.Action);
        Assert.False(totalLimit.IsAuto);
        Assert.Equal(DevShotAction.None, core.RequestManual(T0).Action);
    }

    [Fact]
    public void Core_auto_shares_the_total_cap_with_manual_shots()
    {
        var core = new DevShotCore(true);
        for (int i = 0; i < 298; i++)
        {
            Assert.Equal(DevShotAction.Capture, core.RequestManual(T0).Action);
        }

        core.ObserveLogLine(Line("a"));
        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        DevShotDecision a = core.PollAuto(500, T0);
        Assert.Equal(DevShotAction.Capture, a.Action);
        Assert.StartsWith("shot-0299-a-", a.FileName);

        core.ObserveLogLine(Line("b"));
        Assert.Equal(DevShotAction.None, core.PollAuto(1000, T0).Action);
        DevShotDecision b = core.PollAuto(1500, T0);
        Assert.Equal(DevShotAction.Capture, b.Action);
        Assert.StartsWith("shot-0300-b-", b.FileName);

        core.ObserveLogLine(Line("c"));
        Assert.Equal(DevShotAction.None, core.PollAuto(2000, T0).Action);
        Assert.Equal(DevShotAction.Limit, core.PollAuto(2500, T0).Action);
        core.ObserveLogLine(Line("d"));
        Assert.Equal(DevShotAction.None, core.PollAuto(3000, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(3500, T0).Action);
        Assert.Equal(DevShotAction.None, core.RequestManual(T0).Action);       // 总数那一种已经由自动报过,手动不再重复
        Assert.Equal(DevShotAction.None, core.RequestManual(T0).Action);
        Assert.Equal(300, core.Taken);
        Assert.Equal(2, core.AutoTaken);
    }

    [Fact]
    public void Core_total_limit_is_reported_once_even_when_manual_hits_it_first_and_auto_follows()
    {
        var core = new DevShotCore(true);
        for (int i = 0; i < 300; i++)
        {
            Assert.Equal(DevShotAction.Capture, core.RequestManual(T0).Action);
        }
        Assert.Equal(DevShotAction.Limit, core.RequestManual(T0).Action);

        core.ObserveLogLine(Line("a"));
        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(500, T0).Action);       // 自动到点被拒,但总数的上限已报过:不再打
        core.ObserveLogLine(Line("b"));
        Assert.Equal(DevShotAction.None, core.PollAuto(1000, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(1500, T0).Action);
        Assert.Equal(DevShotAction.None, core.RequestManual(T0).Action);
        Assert.Equal(300, core.Taken);
        Assert.Equal(0, core.AutoTaken);
    }

    [Fact]
    public void Core_numbers_manual_and_auto_shots_in_one_sequence_without_suppressing_each_other()
    {
        var core = new DevShotCore(true);
        core.ObserveLogLine(Line("login"));

        DevShotDecision m1 = core.RequestManual(T0);                              // 手动拍了 login
        Assert.Equal("shot-0001-login-090503.png", m1.FileName);

        Assert.Equal(DevShotAction.None, core.PollAuto(1000, T0).Action);
        DevShotDecision a1 = core.PollAuto(1500, T0.AddSeconds(2));               // 自动只看"上一张自动截图":login 照拍
        Assert.Equal(DevShotAction.Capture, a1.Action);
        Assert.True(a1.IsAuto);
        Assert.Equal("shot-0002-login-090505.png", a1.FileName);

        DevShotDecision m2 = core.RequestManual(T0.AddSeconds(3));                // 自动拍过也不影响手动
        Assert.Equal(DevShotAction.Capture, m2.Action);
        Assert.False(m2.IsAuto);
        Assert.Equal("shot-0003-login-090506.png", m2.FileName);

        Assert.Equal(3, core.Taken);
        Assert.Equal(1, core.AutoTaken);
    }

    [Fact]
    public async Task Core_observing_log_lines_from_other_threads_is_safe()
    {
        var core = new DevShotCore(true);
        Task[] writers = Enumerable.Range(0, 4)
            .Select(k => Task.Run(() =>
            {
                for (int i = 0; i < 5000; i++)
                {
                    core.ObserveLogLine(Line("t" + k));
                }
            }))
            .ToArray();
        long now = 0;
        while (!writers.All(w => w.IsCompleted))
        {
            core.PollAuto(now += 7, T0);              // 主线程同时轮询,与写线程交错
        }
        await Task.WhenAll(writers);                   // 写线程里有异常会在这里抛出

        Assert.Matches("^t[0-3]$", core.StageLabel);
    }

    // ------------------------------------------------------------------ 定时截图

    [Fact]
    public void Planner_without_a_period_never_fires_periodically()
    {
        var off = new DevShotAutoPlanner();
        var zero = new DevShotAutoPlanner(0);
        var negative = new DevShotAutoPlanner(-5000);

        foreach (DevShotAutoPlanner p in new[] { off, zero, negative })
        {
            Assert.False(p.PollPeriodic("town", 0));
            Assert.False(p.PollPeriodic("town", 1000));
            Assert.False(p.PollPeriodic("town", 10_000_000));
        }
    }

    [Fact]
    public void Planner_periodic_arms_on_the_first_stage_it_sees_and_fires_one_period_later()
    {
        var p = new DevShotAutoPlanner(5000);

        Assert.False(p.PollPeriodic(null, 0));              // 还没见过阶段:不起算
        Assert.False(p.PollPeriodic(null, 90_000));
        Assert.False(p.PollPeriodic("town", 1000));         // 第一次见到阶段:从这里起算
        Assert.False(p.PollPeriodic("town", 1001));
        Assert.False(p.PollPeriodic("town", 5999));
        Assert.True(p.PollPeriodic("town", 6000));
        Assert.True(p.PollPeriodic("town", 6001));          // 没 Commit 之前一直是"到点"
        Assert.True(p.PollPeriodic("dungeon", 7000));       // 阶段换了也照样到点:定时只看间隔
    }

    [Fact]
    public void Planner_periodic_restarts_after_every_commit_and_a_null_commit_does_not()
    {
        var p = new DevShotAutoPlanner(5000);
        Assert.False(p.PollPeriodic("town", 0));
        p.Commit(null, 4000);
        Assert.True(p.PollPeriodic("town", 5000));          // 没有阶段的提交不算

        p.Commit("town", 6200);
        Assert.False(p.PollPeriodic("town", 6201));
        Assert.False(p.PollPeriodic("town", 11_199));
        Assert.True(p.PollPeriodic("town", 11_200));
        p.Commit("town", 11_200);
        Assert.False(p.PollPeriodic("town", 16_199));
        Assert.True(p.PollPeriodic("town", 16_200));
    }

    [Fact]
    public void Planner_commit_before_any_poll_arms_the_period_from_the_commit()
    {
        var p = new DevShotAutoPlanner(5000);
        p.Commit("login", 1000);

        Assert.False(p.PollPeriodic("login", 5999));
        Assert.True(p.PollPeriodic("login", 6000));
    }

    [Fact]
    public void Core_with_a_period_takes_a_stage_shot_then_one_shot_per_period_in_the_same_stage()
    {
        var core = new DevShotCore(true, 5);
        core.ObserveLogLine(Line("town"));

        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(499, T0).Action);
        DevShotDecision stageShot = core.PollAuto(500, T0);
        Assert.Equal(DevShotAction.Capture, stageShot.Action);
        Assert.Equal("shot-0001-town-090503.png", stageShot.FileName);

        for (long t = 501; t < 5500; t += 100)
        {
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
        }
        DevShotDecision periodic = core.PollAuto(5500, T0.AddSeconds(5));
        Assert.Equal(DevShotAction.Capture, periodic.Action);
        Assert.True(periodic.IsAuto);
        Assert.Equal("town", periodic.StageLabel);
        Assert.Equal("shot-0002-town-090508.png", periodic.FileName);

        Assert.Equal(DevShotAction.None, core.PollAuto(5501, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(10_499, T0).Action);
        DevShotDecision again = core.PollAuto(10_500, T0.AddSeconds(10));
        Assert.Equal(DevShotAction.Capture, again.Action);
        Assert.Equal("shot-0003-town-090513.png", again.FileName);

        Assert.Equal(3, core.Taken);
        Assert.Equal(3, core.AutoTaken);
    }

    [Fact]
    public void Core_periodic_shot_uses_the_label_of_the_latest_stage()
    {
        var core = new DevShotCore(true, 4);
        core.ObserveLogLine(Line("dungeon"));
        core.PollAuto(0, T0);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(500, T0).Action);       // dungeon 的阶段截图

        DevShotDecision d = core.PollAuto(4500, T0);
        Assert.Equal(DevShotAction.Capture, d.Action);
        Assert.Equal("dungeon", d.StageLabel);
    }

    [Fact]
    public void Core_periodic_shot_after_a_stage_change_does_not_pile_on_top_of_the_stage_shot()
    {
        var core = new DevShotCore(true, 5);
        core.ObserveLogLine(Line("town"));
        core.PollAuto(0, T0);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(500, T0).Action);       // town 阶段截图,定时从 500 起算

        core.ObserveLogLine(Line("dungeon"));
        Assert.Equal(DevShotAction.None, core.PollAuto(3000, T0).Action);
        DevShotDecision stage = core.PollAuto(3500, T0);                          // dungeon 阶段截图,定时从 3500 起算
        Assert.Equal(DevShotAction.Capture, stage.Action);
        Assert.Equal("dungeon", stage.StageLabel);

        Assert.Equal(DevShotAction.None, core.PollAuto(5500, T0).Action);         // 按 town 那张算已经到点,按这一张算还没到
        Assert.Equal(DevShotAction.None, core.PollAuto(8499, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(8500, T0).Action);
    }

    [Fact]
    public void Core_does_not_take_periodic_shots_before_any_stage_is_known_and_arms_when_one_appears()
    {
        var core = new DevShotCore(true, 5);

        Assert.Equal(DevShotAction.None, core.PollAuto(0, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(10_000, T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(100_000, T0).Action);

        core.ObserveLogLine(Line("login"));
        Assert.Equal(DevShotAction.None, core.PollAuto(100_000, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(100_500, T0).Action);   // 阶段截图
        Assert.Equal(DevShotAction.None, core.PollAuto(105_499, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(105_500, T0).Action);   // 定时:从阶段截图起算一个间隔
    }

    [Fact]
    public void Core_without_auto_never_takes_periodic_shots_even_with_a_period()
    {
        var core = new DevShotCore(false, 1);
        core.ObserveLogLine(Line("town"));

        for (long t = 0; t <= 60_000; t += 250)
        {
            Assert.Equal(DevShotAction.None, core.PollAuto(t, T0).Action);
        }
        Assert.Equal(0, core.Taken);
    }

    [Fact]
    public void Core_periodic_shots_spend_the_auto_budget_and_stop_at_a_hundred_with_one_limit_line()
    {
        var core = new DevShotCore(true, 1);
        core.ObserveLogLine(Line("town"));

        int captures = 0;
        int limits = 0;
        for (long t = 0; t <= 400_000; t += 250)
        {
            DevShotDecision d = core.PollAuto(t, T0);
            if (d.Action == DevShotAction.Capture)
            {
                captures++;
            }
            else if (d.Action == DevShotAction.Limit)
            {
                limits++;
            }
        }

        Assert.Equal(DevShotBudget.MaxAuto, captures);
        Assert.Equal(1, limits);
        Assert.Equal(DevShotBudget.MaxAuto, core.AutoTaken);
        Assert.Equal(DevShotBudget.MaxAuto, core.Taken);
        Assert.True(core.RequestManual(T0).Action == DevShotAction.Capture);       // 手动不受自动上限影响
    }

    [Fact]
    public void Core_manual_shots_do_not_restart_the_period()
    {
        var core = new DevShotCore(true, 5);
        core.ObserveLogLine(Line("town"));
        core.PollAuto(0, T0);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(500, T0).Action);       // 定时从 500 起算

        Assert.Equal(DevShotAction.Capture, core.RequestManual(T0).Action);
        Assert.Equal(DevShotAction.None, core.PollAuto(5499, T0).Action);
        Assert.Equal(DevShotAction.Capture, core.PollAuto(5500, T0).Action);
    }
}
