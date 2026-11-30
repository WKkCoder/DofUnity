using Dnf.Play;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网退出收尾的宿主侧粘合 <see cref="OnlineQuitDriver"/>(S-03):手写快照与逻辑时钟,不起控制器。
/// 程序触发(菜单、自动收尾)与人触发(Cmd+Q、红叉)的分流、收尾期间每帧推进、日志行、退出码、强制与放弃;
/// 与真控制器联动的部分见 <see cref="OnlineQuitIntegrationTests"/> 与 <see cref="OnlineQuitSettlementIntegrationTests"/>。
/// </summary>
public sealed class OnlineQuitDriverTests
{
    private const string BeginMenuInDungeon = "DNF_ONLINE stage=quit event=begin source=menu phase=InDungeon";
    private const string GiveUpLine = "DNF_ONLINE stage=quit event=giveup";
    private const string ChooseLine = "DNF_ONLINE stage=quit event=choose choice=ReturnToTown";

    /// <summary>可手动改的快照与时钟,记下执行过的步骤与写过的日志。</summary>
    private sealed class Script
    {
        public OnlineQuitSnapshot Snapshot;
        public long Now;
        public bool ThrowOnRead;
        public readonly List<OnlineQuitStep> Executed = new List<OnlineQuitStep>();
        public readonly List<string> Lines = new List<string>();
        public readonly OnlineQuitDriver Driver;

        public Script(OnlineQuitSnapshot start, long timeoutMs = OnlineQuitCoordinator.DefaultTimeoutMs)
        {
            Snapshot = start;
            Driver = new OnlineQuitDriver(
                () =>
                {
                    if (ThrowOnRead)
                    {
                        throw new InvalidOperationException("读不了联网状态");
                    }
                    return Snapshot;
                },
                Executed.Add,
                () => Now,
                Lines.Add,
                timeoutMs);
        }
    }

    private static OnlineQuitSnapshot Snap(OnlineDungeonFlowPhase? phase, bool disconnected = false, bool pending = false, bool enabled = false)
    {
        return new OnlineQuitSnapshot(disconnected, phase, pending, enabled);
    }

    /// <summary>在副本里(1000 毫秒那一刻)由菜单触发,开始了收尾。</summary>
    private static Script BeganInDungeon(long timeoutMs = OnlineQuitCoordinator.DefaultTimeoutMs, int exitCode = 0)
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon), timeoutMs) { Now = 1000 };
        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, exitCode));
        return s;
    }

    // ---------- 程序触发:开始 ----------

    [Fact]
    public void A_programmatic_trigger_in_the_dungeon_starts_the_wind_down_with_one_giveup_and_two_log_lines()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 5000 };

        bool taken = s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0);

        Assert.True(taken);
        Assert.True(s.Driver.Active);
        Assert.False(s.Driver.Finished);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        Assert.Equal(new[] { BeginMenuInDungeon, GiveUpLine }, s.Lines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_programmatic_trigger_with_no_dungeon_to_leave_is_not_taken_over_and_writes_nothing(bool controllerExists)
    {
        // 城镇(控制器空闲)、选角、外壳(没有控制器):照原来的直接退出走,端到端成功路径的日志不变
        var s = new Script(Snap(controllerExists ? OnlineDungeonFlowPhase.Idle : (OnlineDungeonFlowPhase?)null)) { Now = 5000 };

        bool taken = s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0);

        Assert.False(taken);
        Assert.False(s.Driver.Active);
        Assert.False(s.Driver.Finished);
        Assert.Empty(s.Executed);
        Assert.Empty(s.Lines);
        Assert.False(s.Driver.Pump());
    }

    [Fact]
    public void A_programmatic_trigger_with_the_connection_already_gone_is_not_taken_over()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon, disconnected: true)) { Now = 5000 };

        Assert.False(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));

        Assert.False(s.Driver.Active);
        Assert.Empty(s.Executed);
        Assert.Empty(s.Lines);
    }

    [Theory]
    [InlineData(OnlineDungeonFlowPhase.HoldingForSettlement, "HoldingForSettlement")]
    [InlineData(OnlineDungeonFlowPhase.SettlingExit, "SettlingExit")]
    public void A_programmatic_trigger_on_the_settlement_page_chooses_return_to_town_once(OnlineDungeonFlowPhase phase, string phaseName)
    {
        var s = new Script(Snap(phase, enabled: true)) { Now = 5000 };

        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceAuto, 0));

        Assert.Equal(new[] { OnlineQuitStep.ChooseReturnToTown }, s.Executed);
        Assert.Equal(new[] { "DNF_ONLINE stage=quit event=begin source=auto phase=" + phaseName, ChooseLine }, s.Lines);
    }

    [Fact]
    public void A_programmatic_trigger_during_the_enter_handshake_only_waits()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.Entering)) { Now = 5000 };

        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceQuitAfter, 0));

        Assert.True(s.Driver.Active);
        Assert.Empty(s.Executed);   // 握手没完:不放弃,不选
        Assert.Equal(new[] { "DNF_ONLINE stage=quit event=begin source=quitafter phase=Entering" }, s.Lines);
    }

    [Fact]
    public void A_repeated_programmatic_trigger_keeps_waiting_without_forcing_or_repeating_log_lines()
    {
        // 系统菜单的退出标志是粘性的,收尾期间每帧都会再来一次:只是继续等,不能当成第二次触发
        Script s = BeganInDungeon();

        for (int i = 0; i < 5; i++)
        {
            s.Now += 16;
            Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));
        }

        Assert.True(s.Driver.Active);
        Assert.False(s.Driver.Finished);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        Assert.Equal(new[] { BeginMenuInDungeon, GiveUpLine }, s.Lines);
    }

    [Theory]
    [InlineData("returned")]
    [InlineData("timeout")]
    [InlineData("forced")]
    public void A_programmatic_trigger_after_the_wind_down_finished_is_not_taken_over_again_and_does_not_read_the_state(string ending)
    {
        // 收尾走完(完成、超时、强制)之后,宿主自己退出的路上还可能再来一次程序触发(菜单的粘性标志、-dnfquitafter 到点):
        // 绝不能再开一轮(重复放弃、重复选结算项),也不该再去读联网状态——这时控制器与连接多半已被释放,读到什么都不可信。
        // 协调器自己也锁着"已走完",所以光看返回值分不出驱动器这一层的守卫在不在:这里用"读状态就抛"的探针钉住它。
        Script s = BeganInDungeon(timeoutMs: 3000, exitCode: 2);
        switch (ending)
        {
            case "returned":
                s.Snapshot = Snap(OnlineDungeonFlowPhase.Idle);
                s.Now = 1500;
                Assert.True(s.Driver.Pump());
                break;
            case "timeout":
                s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);
                s.Now = 4000;
                Assert.True(s.Driver.Pump());
                break;
            default:
                s.Now = 2000;
                Assert.True(s.Driver.AllowWindowQuit());
                break;
        }
        Assert.True(s.Driver.Finished);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        int lines = s.Lines.Count;

        s.ThrowOnRead = true;   // 联网状态读不了:再来一次触发既不能去读(会抛),也不能接管
        Assert.False(s.Driver.TryBegin(OnlineQuitDriver.SourceQuitAfter, 3));
        s.ThrowOnRead = false;
        s.Snapshot = Snap(OnlineDungeonFlowPhase.InDungeon);   // 读得到、又在副本里:同样不再接管
        s.Now += 100;
        Assert.False(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 4));

        Assert.False(s.Driver.Active);
        Assert.True(s.Driver.Finished);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);   // 没有第二次放弃
        Assert.Equal(lines, s.Lines.Count);                           // 没有新的 begin、giveup 或 done 行
        Assert.Equal(2, s.Driver.ExitCode);                           // 后到的退出码不改第一次定下的
        Assert.False(s.Driver.Pump());
    }

    // ---------- 每帧推进 ----------

    [Fact]
    public void Pump_reports_the_end_once_when_the_controller_is_idle_again_and_logs_the_elapsed_time()
    {
        Script s = BeganInDungeon();
        s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);
        s.Now = 1500;

        Assert.False(s.Driver.Pump());
        Assert.True(s.Driver.Active);
        Assert.Equal(2, s.Lines.Count);   // 等的时候不写日志

        s.Snapshot = Snap(OnlineDungeonFlowPhase.Idle);
        s.Now = 2240;
        Assert.True(s.Driver.Pump());

        Assert.Equal(3, s.Lines.Count);
        Assert.Equal("DNF_ONLINE stage=quit event=done reason=returned elapsedMs=1240", s.Lines[2]);
        Assert.False(s.Driver.Active);
        Assert.True(s.Driver.Finished);
        Assert.Equal(OnlineQuitReason.Returned, s.Driver.Reason);
        Assert.False(s.Driver.Pump());   // 只返回一次 true
        Assert.Equal(3, s.Lines.Count);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
    }

    [Fact]
    public void Pump_gives_up_waiting_at_the_cap_and_logs_the_timeout()
    {
        Script s = BeganInDungeon(timeoutMs: 3000);
        s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);

        s.Now = 3999;
        Assert.False(s.Driver.Pump());
        s.Now = 4000;
        Assert.True(s.Driver.Pump());

        Assert.Equal("DNF_ONLINE stage=quit event=done reason=timeout elapsedMs=3000", s.Lines[s.Lines.Count - 1]);
        Assert.Equal(OnlineQuitReason.Timeout, s.Driver.Reason);
        Assert.True(s.Driver.Finished);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);   // 超时不再发任何东西
    }

    [Fact]
    public void The_default_cap_is_fifteen_seconds_counted_from_the_trigger()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 100 };
        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));
        s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);

        s.Now = 15099;
        Assert.False(s.Driver.Pump());
        s.Now = 15100;
        Assert.True(s.Driver.Pump());

        Assert.Equal("DNF_ONLINE stage=quit event=done reason=timeout elapsedMs=15000", s.Lines[s.Lines.Count - 1]);
    }

    [Fact]
    public void Pump_ends_at_once_when_the_connection_drops_during_the_wind_down()
    {
        Script s = BeganInDungeon();
        s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp, disconnected: true);
        s.Now = 1100;

        Assert.True(s.Driver.Pump());

        Assert.Equal("DNF_ONLINE stage=quit event=done reason=disconnected elapsedMs=100", s.Lines[s.Lines.Count - 1]);
        Assert.Equal(OnlineQuitReason.Disconnected, s.Driver.Reason);
    }

    [Fact]
    public void Pump_chooses_return_to_town_once_the_settlement_menu_becomes_ready_and_not_again()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.HoldingForSettlement, enabled: false)) { Now = 1000 };   // 页面还在推进
        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));
        Assert.Empty(s.Executed);

        s.Snapshot = Snap(OnlineDungeonFlowPhase.HoldingForSettlement, enabled: true);
        s.Now = 1100;
        Assert.False(s.Driver.Pump());
        Assert.Equal(new[] { OnlineQuitStep.ChooseReturnToTown }, s.Executed);

        s.Snapshot = Snap(OnlineDungeonFlowPhase.HoldingForSettlement, pending: true, enabled: false);
        s.Now = 1200;
        Assert.False(s.Driver.Pump());
        s.Snapshot = Snap(OnlineDungeonFlowPhase.HoldingForSettlement, enabled: true);   // 即便又变得可选,也绝不再发
        s.Now = 1300;
        Assert.False(s.Driver.Pump());

        Assert.Single(s.Executed);
        Assert.Equal(new[]
        {
            "DNF_ONLINE stage=quit event=begin source=menu phase=HoldingForSettlement",
            ChooseLine,
        }, s.Lines);
    }

    [Fact]
    public void Pump_without_a_wind_down_does_nothing()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 1000 };

        Assert.False(s.Driver.Pump());

        Assert.Empty(s.Executed);
        Assert.Empty(s.Lines);
        Assert.False(s.Driver.Active);
    }

    // ---------- 退出码 ----------

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 1, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(3, 0, 3)]
    [InlineData(0, 5, 5)]
    public void The_first_nonzero_exit_code_wins_so_a_later_zero_never_masks_a_failure(int first, int second, int expected)
    {
        Script s = BeganInDungeon(exitCode: first);

        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceAuto, second));

        Assert.Equal(expected, s.Driver.ExitCode);
    }

    [Fact]
    public void The_exit_code_is_zero_before_any_trigger_and_after_a_not_needed_trigger()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.Idle)) { Now = 1000 };
        Assert.Equal(0, s.Driver.ExitCode);

        Assert.False(s.Driver.TryBegin(OnlineQuitDriver.SourceAuto, 7));

        Assert.Equal(0, s.Driver.ExitCode);   // 没接管就不记码:宿主自己带着原来的码直接退出
    }

    // ---------- 人触发:Cmd+Q、窗口红叉、编辑器停止播放 ----------

    [Fact]
    public void A_window_trigger_outside_a_dungeon_is_allowed_and_writes_nothing()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.Idle)) { Now = 1000 };

        Assert.True(s.Driver.AllowWindowQuit());

        Assert.False(s.Driver.Active);
        Assert.False(s.Driver.Finished);
        Assert.Empty(s.Executed);
        Assert.Empty(s.Lines);
    }

    [Fact]
    public void A_window_trigger_in_the_dungeon_is_cancelled_and_starts_the_wind_down()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 1000 };

        bool allow = s.Driver.AllowWindowQuit();

        Assert.False(allow);   // 取消这次退出,先放弃
        Assert.True(s.Driver.Active);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        Assert.Equal(new[] { "DNF_ONLINE stage=quit event=begin source=window phase=InDungeon", GiveUpLine }, s.Lines);
        Assert.Equal(0, s.Driver.ExitCode);
    }

    [Fact]
    public void A_second_window_trigger_forces_the_quit_without_another_giveup()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 1000 };
        Assert.False(s.Driver.AllowWindowQuit());
        s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);
        s.Now = 3500;

        bool allow = s.Driver.AllowWindowQuit();

        Assert.True(allow);
        Assert.Equal("DNF_ONLINE stage=quit event=done reason=forced elapsedMs=2500", s.Lines[s.Lines.Count - 1]);
        Assert.Equal(3, s.Lines.Count);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        Assert.False(s.Driver.Active);
        Assert.True(s.Driver.Finished);
        Assert.Equal(OnlineQuitReason.Forced, s.Driver.Reason);
        Assert.False(s.Driver.Pump());   // 强制之后宿主不会再收到"结束"
        Assert.False(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));   // 也不会被程序触发再接管
        Assert.True(s.Driver.AllowWindowQuit());
        Assert.Equal(3, s.Lines.Count);
    }

    [Fact]
    public void A_window_trigger_after_the_wind_down_finished_is_allowed_without_new_lines()
    {
        // 收尾走完后宿主自己调 Application.Quit,Unity 又会问一次 wantsToQuit:必须放行,不能再开一轮
        Script s = BeganInDungeon();
        s.Snapshot = Snap(OnlineDungeonFlowPhase.Idle);
        s.Now = 1500;
        Assert.True(s.Driver.Pump());
        int lines = s.Lines.Count;

        Assert.True(s.Driver.AllowWindowQuit());

        Assert.Equal(lines, s.Lines.Count);
        Assert.Equal(new[] { OnlineQuitStep.GiveUp }, s.Executed);
        Assert.False(s.Driver.Active);
    }

    [Fact]
    public void A_window_trigger_with_the_connection_gone_is_allowed_at_once()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon, disconnected: true)) { Now = 1000 };

        Assert.True(s.Driver.AllowWindowQuit());

        Assert.Empty(s.Executed);
        Assert.Empty(s.Lines);
        Assert.False(s.Driver.Active);
    }

    // ---------- 放弃与强制不读联网状态 ----------

    [Fact]
    public void Forcing_a_wind_down_does_not_need_to_read_the_connection_state()
    {
        Script s = BeganInDungeon();
        s.ThrowOnRead = true;
        s.Now = 2000;

        bool allow = s.Driver.AllowWindowQuit();

        Assert.True(allow);
        Assert.Equal("DNF_ONLINE stage=quit event=done reason=forced elapsedMs=1000", s.Lines[s.Lines.Count - 1]);
        Assert.True(s.Driver.Finished);
    }

    [Fact]
    public void Abandon_ends_the_wind_down_as_forced_even_when_reading_the_state_throws()
    {
        Script s = BeganInDungeon();
        s.ThrowOnRead = true;
        s.Now = 1800;

        s.Driver.Abandon();

        Assert.Equal("DNF_ONLINE stage=quit event=done reason=forced elapsedMs=800", s.Lines[s.Lines.Count - 1]);
        Assert.False(s.Driver.Active);
        Assert.True(s.Driver.Finished);
        Assert.False(s.Driver.Pump());
    }

    [Fact]
    public void Abandon_without_a_wind_down_does_nothing()
    {
        var s = new Script(Snap(OnlineDungeonFlowPhase.InDungeon)) { Now = 1000 };

        s.Driver.Abandon();

        Assert.Empty(s.Lines);
        Assert.False(s.Driver.Finished);
        Assert.False(s.Driver.Active);
        Assert.True(s.Driver.TryBegin(OnlineQuitDriver.SourceMenu, 0));   // 之后仍可以正常开始
    }

    // ---------- 日志与构造 ----------

    [Fact]
    public void No_line_of_any_wind_down_can_trip_the_end_to_end_log_validation()
    {
        // 端到端脚本只认 DNF_ONLINE result=(ok|fail) 一行,并把含 " event=fail" 的行当失败:收尾的每一行都不能踩到
        var lines = new List<string>();
        foreach (string ending in new[] { "returned", "timeout", "forced", "disconnected" })
        {
            Script s = BeganInDungeon(timeoutMs: 3000);
            switch (ending)
            {
                case "returned":
                    s.Snapshot = Snap(OnlineDungeonFlowPhase.Idle);
                    s.Now = 1500;
                    Assert.True(s.Driver.Pump());
                    break;
                case "timeout":
                    s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp);
                    s.Now = 4000;
                    Assert.True(s.Driver.Pump());
                    break;
                case "forced":
                    Assert.True(s.Driver.AllowWindowQuit());
                    break;
                default:
                    s.Snapshot = Snap(OnlineDungeonFlowPhase.GivingUp, disconnected: true);
                    Assert.True(s.Driver.Pump());
                    break;
            }
            Assert.EndsWith("reason=" + ending + " elapsedMs=" + (ending == "timeout" ? 3000 : ending == "returned" ? 500 : 0), s.Lines[s.Lines.Count - 1]);
            lines.AddRange(s.Lines);
        }
        lines.Add(OnlineQuitLog.Error("InvalidOperationException"));

        Assert.NotEmpty(lines);
        foreach (string line in lines)
        {
            Assert.StartsWith("DNF_ONLINE stage=quit event=", line);
            Assert.DoesNotContain(" event=fail", line);
            Assert.DoesNotContain("result=", line);
        }
    }

    [Fact]
    public void The_error_line_names_only_the_exception_type()
    {
        Assert.Equal("DNF_ONLINE stage=quit event=error kind=InvalidOperationException", OnlineQuitLog.Error("InvalidOperationException"));
        Assert.Equal("DNF_ONLINE stage=quit event=error kind=unknown", OnlineQuitLog.Error(null));
    }

    [Fact]
    public void The_source_tokens_are_the_documented_ones()
    {
        Assert.Equal("menu", OnlineQuitDriver.SourceMenu);
        Assert.Equal("window", OnlineQuitDriver.SourceWindow);
        Assert.Equal("auto", OnlineQuitDriver.SourceAuto);
        Assert.Equal("quitafter", OnlineQuitDriver.SourceQuitAfter);
    }

    [Fact]
    public void The_constructor_rejects_missing_collaborators_and_a_non_positive_cap()
    {
        OnlineQuitSnapshot Read() => default;
        void Execute(OnlineQuitStep step) { }
        long Clock() => 0;
        void Log(string line) { }

        Assert.Equal("snapshot", Assert.Throws<ArgumentNullException>(() => new OnlineQuitDriver(null, Execute, Clock, Log)).ParamName);
        Assert.Equal("execute", Assert.Throws<ArgumentNullException>(() => new OnlineQuitDriver(Read, null, Clock, Log)).ParamName);
        Assert.Equal("clock", Assert.Throws<ArgumentNullException>(() => new OnlineQuitDriver(Read, Execute, null, Log)).ParamName);
        Assert.Equal("log", Assert.Throws<ArgumentNullException>(() => new OnlineQuitDriver(Read, Execute, Clock, null)).ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineQuitDriver(Read, Execute, Clock, Log, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineQuitDriver(Read, Execute, Clock, Log, -5));
    }
}
