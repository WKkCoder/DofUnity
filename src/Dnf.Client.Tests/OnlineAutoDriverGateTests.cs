using Dnf.Play;
using Dnf.Play.Tests;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2 角色门接进驱动器(<see cref="OnlineAutoDriver"/>)的测试:走真的 <see cref="OnlineShellFlow"/> 加假后端,
/// 在选角页上看"通过 → 照常按回车选角"、"拒绝 → 一次回车都没按、不进游戏、只留一行脱敏日志与一行 gate-reject 结果行、退出码 3"。
/// 期望值全是手写字面量;全部是合成数据(没有真名字、真 UID)。
/// </summary>
public sealed class OnlineAutoDriverGateTests
{
    private static OnlineCharacterEntry Entry(ushort uid, byte job, byte level, uint d2 = 0)
    {
        return new OnlineCharacterEntry(uid, new byte[] { (byte)'H', (byte)'1' }, 0, job, 0, level, 0, 0,
            Array.Empty<OnlineCharacterEquip>(), 0, 0, 0, 0, 0, 0, 0, 0, 0, d2);
    }

    /// <summary>外壳 + 假后端 + 驱动;外壳的选服、选频道走自动放行,登录用合成账号。<see cref="Tick"/> 每次前进 16 毫秒。</summary>
    private sealed class Shell
    {
        public readonly FakeOnlineBackend Backend = new FakeOnlineBackend();
        public readonly OnlineShellFlow Flow;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();
        public long Now;
        public long FinishedAt = -1;

        public Shell(OnlineAutoOptions options, params OnlineCharacterEntry[] roster)
        {
            var list = new OnlineCharacterList(0, 0, 0, 0, roster, 0);
            Backend.OnConnect = (t, ct) => Task.FromResult(OnlineConnectOutcome.Ok(list));
            Flow = new OnlineShellFlow(Backend, new OnlineShellOptions
            {
                Configured = true,
                AutoPassPlaceholders = true,
                CharacterSelect = new OnlineCharacterSelectOptions(),
            });
            Flow.Login.Prefill("syn_user", "syn_pass");
            Driver = new OnlineAutoDriver(options, Logs.Add);
        }

        public void Tick()
        {
            Now += 16;
            Flow.Poll(Now);
            Driver.StepShell(Flow, Now);
            if (Driver.Finished && FinishedAt < 0)
            {
                FinishedAt = Now;
            }
        }

        /// <summary>推进到驱动收场或外壳进了游戏(最多 60 步)。</summary>
        public void Run()
        {
            for (int i = 0; i < 60 && !Driver.Finished && Flow.Stage != OnlineShellStage.InGame; i++)
            {
                Tick();
            }
            Tick();                                              // 多走一步:收场之后再推进不能改变任何东西
        }
    }

    private static OnlineAutoOptions Gate(int? maxLevel, bool requireSlayer, int slot = 0)
    {
        return new OnlineAutoOptions(characterSlot: slot, maxLevel: maxLevel, requireSlayer: requireSlayer);
    }

    private static void AssertEntered(Shell s, int slot)
    {
        Assert.False(s.Driver.Finished, string.Join(" | ", s.Logs));
        Assert.False(s.Driver.GateRejected);
        Assert.Equal(OnlineShellStage.InGame, s.Flow.Stage);
        Assert.Equal(1, s.Backend.SelectCalls);
        Assert.Equal(slot, s.Backend.LastSlot);
        Assert.Empty(s.Logs);                                    // 通过时不写任何门的日志
    }

    private static void AssertRejected(Shell s, string reasonText, string jobText, string levelText)
    {
        Assert.True(s.Driver.Finished);
        Assert.True(s.Driver.GateRejected);
        Assert.False(s.Driver.Succeeded);
        Assert.Equal(3, s.Driver.ExitCode);
        Assert.Equal("charselect", s.Driver.Stage);
        Assert.Equal(0, s.Backend.SelectCalls);                  // 一次回车都没按:选角命令根本没发
        Assert.Equal(OnlineShellStage.CharacterSelect, s.Flow.Stage);

        string expectedResult = "DNF_ONLINE result=gate-reject stage=charselect elapsedMs=" + s.FinishedAt;
        Assert.Equal(new[]
        {
            "DNF_ONLINE_AUTO gate=reject reason=" + reasonText + " job=" + jobText + " level=" + levelText,
            expectedResult,
        }, s.Logs);
        Assert.Equal(expectedResult, s.Driver.ResultLine);
        foreach (string line in s.Logs)
        {
            Assert.DoesNotContain("event=fail", line);
            Assert.DoesNotContain("result=fail ", line);
            Assert.DoesNotContain("Exception:", line);
        }
    }

    // ------------------------------------------------------------------ 通过 / 没开门

    [Fact]
    public void With_the_gate_off_any_character_enters_exactly_as_before()
    {
        var s = new Shell(new OnlineAutoOptions(), Entry(901, job: 3, level: 99));

        s.Run();

        AssertEntered(s, 0);
    }

    [Fact]
    public void A_character_that_passes_both_conditions_enters()
    {
        var s = new Shell(Gate(10, true), Entry(901, job: 0, level: 7));

        s.Run();

        AssertEntered(s, 0);
    }

    [Fact]
    public void A_level_exactly_at_the_limit_enters()
    {
        var s = new Shell(Gate(10, false), Entry(901, job: 0, level: 10));

        s.Run();

        AssertEntered(s, 0);
    }

    // ------------------------------------------------------------------ 拒绝

    [Fact]
    public void A_level_over_the_limit_is_rejected_before_enter_with_the_exact_log_and_result_lines()
    {
        var s = new Shell(Gate(10, false), Entry(901, job: 0, level: 11));

        s.Run();

        AssertRejected(s, "level", "0", "11");
        Assert.Equal(OnlineAutoGateVerdict.RejectLevel, s.Driver.GateVerdict);
    }

    [Fact]
    public void A_non_swordman_job_is_rejected_when_the_swordman_is_required_whatever_its_level()
    {
        var s = new Shell(Gate(null, true), Entry(901, job: 2, level: 1));

        s.Run();

        AssertRejected(s, "job", "2", "1");
        Assert.Equal(OnlineAutoGateVerdict.RejectJob, s.Driver.GateVerdict);
    }

    [Fact]
    public void When_both_conditions_fail_the_job_is_the_reason_reported()
    {
        var s = new Shell(Gate(10, true), Entry(901, job: 2, level: 50));

        s.Run();

        AssertRejected(s, "job", "2", "50");
    }

    [Fact]
    public void The_gate_judges_the_requested_slot_not_the_first_character()
    {
        // 槽 0 超限、槽 1 合格:要槽 1 → 进;要槽 0 → 拒绝。两条都说明判定的是最终目标槽位。
        OnlineCharacterEntry high = Entry(901, job: 0, level: 80);
        OnlineCharacterEntry low = Entry(902, job: 0, level: 5);

        var enter = new Shell(Gate(10, true, slot: 1), high, low);
        enter.Run();
        AssertEntered(enter, 1);

        var reject = new Shell(Gate(10, true, slot: 0), high, low);
        reject.Run();
        AssertRejected(reject, "level", "0", "80");
    }

    [Fact]
    public void A_rejection_for_a_slot_on_the_second_row_never_enters_either()
    {
        // 8 个角色,要槽 7(第二行,要先走光标):不合格照样拒绝,选角命令一条都没发(SelectCalls = 0)
        var roster = new List<OnlineCharacterEntry>();
        for (int i = 0; i < 7; i++)
        {
            roster.Add(Entry((ushort)(901 + i), job: 0, level: 5));
        }
        roster.Add(Entry(908, job: 1, level: 5));

        var s = new Shell(Gate(10, true, slot: 7), roster.ToArray());
        s.Run();

        AssertRejected(s, "job", "1", "5");
    }

    [Fact]
    public void The_gate_decides_on_the_first_character_select_frame_before_any_cursor_key_is_pressed()
    {
        // 槽 0 与槽 7 都不合格:要槽 7 得先走光标(右一格、下一行),但门在走光标之前就判定——
        // 两种情况在同一帧拒绝,拒绝之前连方向键都没按过(先走光标再判门会让槽 7 的拒绝晚两帧)。
        var roster = new List<OnlineCharacterEntry> { Entry(901, job: 1, level: 5) };
        for (int i = 1; i < 7; i++)
        {
            roster.Add(Entry((ushort)(901 + i), job: 0, level: 5));
        }
        roster.Add(Entry(908, job: 1, level: 5));

        var near = new Shell(Gate(10, true, slot: 0), roster.ToArray());
        near.Run();
        var far = new Shell(Gate(10, true, slot: 7), roster.ToArray());
        far.Run();

        AssertRejected(near, "job", "1", "5");
        AssertRejected(far, "job", "1", "5");
        Assert.True(near.FinishedAt > 0);
        Assert.Equal(near.FinishedAt, far.FinishedAt);
    }

    // ------------------------------------------------------------------ 回退的角色同样要过门

    [Fact]
    public void A_fallback_character_must_pass_the_gate_too_and_the_driver_does_not_keep_searching()
    {
        // 槽 0 待删除(不可进):回退到第一个可进的槽 1(职业 1、等级 50,不合格);槽 2 本来合格,但驱动不会继续往后找
        var s = new Shell(
            Gate(10, true, slot: 0),
            Entry(901, job: 0, level: 5, d2: 3),
            Entry(902, job: 1, level: 50),
            Entry(903, job: 0, level: 5));

        s.Run();

        AssertRejected(s, "job", "1", "50");
    }

    [Fact]
    public void A_fallback_character_that_passes_the_gate_enters()
    {
        var s = new Shell(
            Gate(10, true, slot: 0),
            Entry(901, job: 0, level: 5, d2: 3),
            Entry(902, job: 0, level: 9));

        s.Run();

        AssertEntered(s, 1);
    }

    [Fact]
    public void A_requested_slot_beyond_the_list_falls_back_to_the_first_enterable_one_and_that_one_is_gated()
    {
        var s = new Shell(Gate(10, false, slot: 5), Entry(901, job: 0, level: 30), Entry(902, job: 0, level: 5));

        s.Run();

        AssertRejected(s, "level", "0", "30");
    }

    [Fact]
    public void A_list_with_nothing_enterable_still_fails_instead_of_gate_rejecting()
    {
        var s = new Shell(Gate(10, true), Entry(901, job: 0, level: 5, d2: 3));

        s.Run();

        Assert.True(s.Driver.Finished);
        Assert.False(s.Driver.GateRejected);
        Assert.Equal(1, s.Driver.ExitCode);
        Assert.Equal("DNF_ONLINE result=fail stage=charselect elapsedMs=" + s.FinishedAt, s.Driver.ResultLine);
        Assert.Equal(0, s.Backend.SelectCalls);
    }

    // ------------------------------------------------------------------ 收场与退出码

    [Fact]
    public void After_a_rejection_the_driver_stays_finished_and_a_late_failure_changes_nothing()
    {
        var s = new Shell(Gate(10, false), Entry(901, job: 0, level: 11));
        s.Run();
        string[] before = s.Logs.ToArray();

        for (int i = 0; i < 5; i++)
        {
            s.Tick();
        }
        s.Driver.Fail("charselect", s.Now);

        Assert.Equal(before, s.Logs);
        Assert.Equal(3, s.Driver.ExitCode);
        Assert.True(s.Driver.GateRejected);
        Assert.Equal(0, s.Backend.SelectCalls);
    }

    [Fact]
    public void The_exit_codes_are_zero_one_and_three()
    {
        Assert.Equal(0, OnlineAutoDriver.ExitCodeOk);
        Assert.Equal(1, OnlineAutoDriver.ExitCodeFailed);
        Assert.Equal(3, OnlineAutoDriver.ExitCodeGateRejected);

        var fresh = new OnlineAutoDriver(new OnlineAutoOptions());
        Assert.False(fresh.Finished);
        Assert.Equal(0, fresh.ExitCode);                         // 还没收场:0

        var failed = new OnlineAutoDriver(new OnlineAutoOptions());
        failed.Fail("login", 5);
        Assert.Equal(1, failed.ExitCode);
        Assert.False(failed.GateRejected);

        var s = new Shell(Gate(10, false), Entry(901, job: 0, level: 11));
        s.Run();
        Assert.Equal(3, s.Driver.ExitCode);
    }
}
