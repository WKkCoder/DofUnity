using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 严格模式规则 7:可观测。进程内接口(查当前用户状态)与脱敏单行日志(只有事件名与状态编号,没有账号、地址、端口)。
/// </summary>
public sealed partial class StrictObservabilityTests
{
    private static readonly Regex LineShape = LineShapeRegex();

    [GeneratedRegex(@"^DNF_NETFAKE strict event=[a-z0-9_]+( from=\d+)? state=\d+$")]
    private static partial Regex LineShapeRegex();

    private static TimeSpan S(int seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>走一遍几乎所有会记日志的路径:登录选角、换区、进副本、清房换房、被拒的换房、结算回城、装载超时被踢、放弃回城、保活、断线。</summary>
    private static async Task TourAsync(StrictRig rig)
    {
        FakeProtocolClient client = await rig.TownAsync(StrictRig.Account);
        await client.SendAndWaitAsync(38, TownAreaPayloads.BuildSetUserArea(1, 0, 400, 300), 2);
        await rig.EnterDungeonAsync(client);
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);          // 新房还没清:拒绝码 20
        await rig.KillAllAsync(client, new[] { 9200, 9201 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);                   // 结算回城
        await rig.EnterDungeonAsync(client);
        rig.Clock.Advance(S(120));                                                   // 开局房间没报装载完成:被踢
        await client.WaitOuterFramesAsync(client.OuterFrames + 5);
        await rig.EnterDungeonAsync(client);
        await client.SendAndWaitAsync(45, null, 5);                                  // 放弃回城
        int target = client.OuterFrames + 1;
        rig.Clock.Advance(S(180));                                                   // 登录起 300 秒:保活第一次到点
        await client.WaitOuterFramesAsync(target);
        client.Dispose();
        await rig.WaitEventAsync("connection_closed");
    }

    [Fact]
    public async Task Every_log_line_has_the_one_line_shape_and_names_no_account_address_or_port()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        await TourAsync(rig);

        IReadOnlyList<string> log = rig.Server.StrictLog;

        Assert.True(log.Count > 20, "巡一圈应当留下二十多行日志,实际 " + log.Count);
        foreach (string line in log)
        {
            Assert.Matches(LineShape, line);
            Assert.DoesNotContain(StrictRig.Account, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("synthetic", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("127.0.0.1", line, StringComparison.Ordinal);
            Assert.DoesNotContain("localhost", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rig.Server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_tour_logs_every_event_the_rules_define()
    {
        using var rig = new StrictRig(StrictRig.Corridor(2));
        await TourAsync(rig);

        var names = new HashSet<string>();
        foreach (string line in rig.Server.StrictLog)
        {
            Match m = Regex.Match(line, @"event=([a-z0-9_]+)");
            names.Add(m.Groups[1].Value);
        }

        string[] expected =
        {
            "connection_accepted", "login", "select_character", "start_game", "select_dungeon",
            "load_timer_armed_start_room", "load_confirmed_start_room", "move_room_ok", "load_timer_armed_after_move",
            "move_room_refused_20", "settle_return", "load_timeout_kick_start_room", "give_up",
            "load_timer_dropped_start_room", "keepalive_ping", "connection_closed",
        };
        foreach (string name in expected)
        {
            Assert.Contains(name, names);
        }
    }

    [Fact]
    public async Task State_changing_events_carry_the_state_they_came_from_and_the_state_after()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        await rig.EnterDungeonAsync(client);
        await client.SendAndWaitAsync(45, null, 5);

        IReadOnlyList<string> log = rig.Server.StrictLog;

        Assert.Contains("DNF_NETFAKE strict event=login from=0 state=2", log);
        Assert.Contains("DNF_NETFAKE strict event=select_character from=2 state=3", log);
        Assert.Contains("DNF_NETFAKE strict event=start_game from=3 state=5", log);
        Assert.Contains("DNF_NETFAKE strict event=give_up from=5 state=3", log);
        Assert.Contains("DNF_NETFAKE strict event=connection_accepted state=0", log);
    }

    [Fact]
    public async Task The_log_sink_receives_exactly_the_lines_the_server_keeps()
    {
        var sink = new ConcurrentQueue<string>();
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(2)(s);
            s.Strict.Log = sink.Enqueue;
        });
        await TourAsync(rig);

        string[] fromSink = sink.ToArray();
        string[] kept = rig.Server.StrictLog.ToArray();

        Assert.NotEmpty(kept);
        Assert.Equal(kept.OrderBy(l => l, StringComparer.Ordinal), fromSink.OrderBy(l => l, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_throwing_log_sink_does_not_break_the_server()
    {
        using var rig = new StrictRig(s => s.Strict.Log = _ => throw new InvalidOperationException("sink failed"));

        FakeProtocolClient client = await rig.TownAsync();
        await rig.EnterDungeonAsync(client);

        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.NotEmpty(rig.Server.StrictLog);
    }

    [Fact]
    public async Task Event_counts_match_whole_event_names_only()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);          // 在城镇换房:拒绝码 19
        await rig.AssertIgnoredAsync(client, 16, StrictRig.SelectDungeonPayload(), "select_dungeon_ignored");

        Assert.Equal(1, rig.Server.StrictEventCount("move_room_refused_19"));
        Assert.Equal(0, rig.Server.StrictEventCount("move_room_refused_1"));
        Assert.Equal(1, rig.Server.StrictEventCount("select_dungeon_ignored"));
        Assert.Equal(0, rig.Server.StrictEventCount("select_dungeon"));
        Assert.Equal(1, rig.Server.StrictEventCount("login"));
        Assert.Equal(0, rig.Server.StrictEventCount("duplicate_login_kick"));
        Assert.Equal(0, rig.Server.StrictEventCount("log"));
        Assert.Equal(0, rig.Server.StrictEventCount(string.Empty));
    }

    [Fact]
    public void Without_strict_mode_the_interface_reports_nothing()
    {
        using var rig = new StrictRig(strict: false);

        Assert.False(rig.Server.StrictEnabled);
        Assert.Equal(-1, rig.Server.LastUserState);
        Assert.Equal(-1, rig.Server.GetUserState(0));
        Assert.False(rig.Server.IsConnectionClosed(0));
        Assert.Empty(rig.Server.StrictLog);
        Assert.Equal(0, rig.Server.StrictEventCount("connection_accepted"));
    }

    [Fact]
    public void With_strict_mode_on_but_no_connection_yet_the_state_is_minus_1_too()
    {
        using var rig = new StrictRig();

        Assert.True(rig.Server.StrictEnabled);
        Assert.Equal(-1, rig.Server.LastUserState);
        Assert.Equal(-1, rig.Server.GetUserState(0));
        Assert.Equal(-1, rig.Server.GetUserState(-1));
    }

    [Fact]
    public async Task The_hook_that_sets_a_state_ignores_unknown_connections()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        rig.Server.SetUserState(9, 5);
        rig.Server.SetUserState(-1, 5);

        Assert.Equal(3, rig.Server.GetUserState(0));
        GC.KeepAlive(client);
    }
}
