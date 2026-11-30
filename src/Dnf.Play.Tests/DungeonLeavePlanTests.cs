using Xunit;

namespace Dnf.Play.Tests;

/// <summary>
/// 统一离开副本过程的决策表(<see cref="DungeonLeavePlan"/>):信念 × 连接 × 来源的全部 18 种组合,期望值手算成字面量
/// (窗口按来源取值:用户放弃 15 秒、其余 5 秒;<c>Maybe</c> 超时当"本来就不在副本"落点,不弹提示)。
/// </summary>
public sealed class DungeonLeavePlanTests
{
    private readonly record struct Row(
        ServerDungeonBelief Belief,
        bool Alive,
        DungeonLeaveOrigin Origin,
        DungeonLeaveAction Action,
        int WindowMs,
        DungeonLeaveTimeoutAction OnTimeout);

    private const ServerDungeonBelief None = ServerDungeonBelief.None;
    private const ServerDungeonBelief Maybe = ServerDungeonBelief.Maybe;
    private const ServerDungeonBelief In = ServerDungeonBelief.In;
    private const DungeonLeaveOrigin User = DungeonLeaveOrigin.UserGiveUp;
    private const DungeonLeaveOrigin Auto = DungeonLeaveOrigin.AutoAbort;
    private const DungeonLeaveOrigin Settle = DungeonLeaveOrigin.SettlementFallback;

    private const DungeonLeaveAction Disconnect = DungeonLeaveAction.DisconnectEnding;
    private const DungeonLeaveAction Land = DungeonLeaveAction.LandDirectly;
    private const DungeonLeaveAction Send = DungeonLeaveAction.SendAndAwait;

    private const DungeonLeaveTimeoutAction NotApplicable = DungeonLeaveTimeoutAction.NotApplicable;
    private const DungeonLeaveTimeoutAction AsNotIn = DungeonLeaveTimeoutAction.LandAsNotInDungeon;
    private const DungeonLeaveTimeoutAction Unconfirmed = DungeonLeaveTimeoutAction.Unconfirmed;

    // 手算:连接已断 → 不发、断线收场(窗口 0);None + 活着 → 不发、直接落点(窗口 0);
    // Maybe + 活着 → 发一次、短窗口 5000 毫秒(与来源无关)、超时当本来就不在副本;
    // In + 活着 → 发一次、用户放弃 15000 毫秒、其余 5000 毫秒、超时未确认。
    private static readonly Row[] Rows =
    {
        new(None, false, User, Disconnect, 0, NotApplicable),
        new(None, false, Auto, Disconnect, 0, NotApplicable),
        new(None, false, Settle, Disconnect, 0, NotApplicable),
        new(None, true, User, Land, 0, NotApplicable),
        new(None, true, Auto, Land, 0, NotApplicable),
        new(None, true, Settle, Land, 0, NotApplicable),

        new(Maybe, false, User, Disconnect, 0, NotApplicable),
        new(Maybe, false, Auto, Disconnect, 0, NotApplicable),
        new(Maybe, false, Settle, Disconnect, 0, NotApplicable),
        new(Maybe, true, User, Send, 5000, AsNotIn),
        new(Maybe, true, Auto, Send, 5000, AsNotIn),
        new(Maybe, true, Settle, Send, 5000, AsNotIn),

        new(In, false, User, Disconnect, 0, NotApplicable),
        new(In, false, Auto, Disconnect, 0, NotApplicable),
        new(In, false, Settle, Disconnect, 0, NotApplicable),
        new(In, true, User, Send, 15000, Unconfirmed),
        new(In, true, Auto, Send, 5000, Unconfirmed),
        new(In, true, Settle, Send, 5000, Unconfirmed),
    };

    public static IEnumerable<object[]> TableData()
    {
        foreach (Row r in Rows)
        {
            yield return new object[] { r.Belief, r.Alive, r.Origin, r.Action, r.WindowMs, r.OnTimeout };
        }
    }

    [Theory]
    [MemberData(nameof(TableData))]
    public void Decide_gives_the_hand_computed_action_window_and_timeout_for_every_combination(
        ServerDungeonBelief belief, bool alive, DungeonLeaveOrigin origin, DungeonLeaveAction action, int windowMs, DungeonLeaveTimeoutAction onTimeout)
    {
        DungeonLeavePlan plan = DungeonLeavePlan.Decide(belief, alive, origin);

        Assert.Equal(action, plan.Action);
        Assert.Equal(TimeSpan.FromMilliseconds(windowMs), plan.Window);
        Assert.Equal(onTimeout, plan.OnTimeout);
        Assert.Equal(belief, plan.Belief);
        Assert.Equal(origin, plan.Origin);
        Assert.Equal(action == DungeonLeaveAction.SendAndAwait, plan.Sends);
    }

    /// <summary>自检:表的行数恰好是 信念数 × 2(连接活着/已断)× 来源数,且每个组合恰好出现一次——以后给任何一个枚举加值,这条会失败,逼着补表。</summary>
    [Fact]
    public void The_table_covers_every_belief_connection_origin_combination_exactly_once()
    {
        ServerDungeonBelief[] beliefs = Enum.GetValues<ServerDungeonBelief>();
        DungeonLeaveOrigin[] origins = Enum.GetValues<DungeonLeaveOrigin>();

        Assert.Equal(beliefs.Length * 2 * origins.Length, Rows.Length);
        var seen = new HashSet<(ServerDungeonBelief, bool, DungeonLeaveOrigin)>();
        foreach (Row r in Rows)
        {
            Assert.True(seen.Add((r.Belief, r.Alive, r.Origin)), "重复的行:" + r);
        }
        foreach (ServerDungeonBelief b in beliefs)
        {
            foreach (bool alive in new[] { false, true })
            {
                foreach (DungeonLeaveOrigin o in origins)
                {
                    Assert.Contains((b, alive, o), seen);
                }
            }
        }
    }

    [Fact]
    public void The_default_windows_are_fifteen_seconds_for_the_user_and_five_seconds_for_everything_else()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), DungeonLeaveWindows.DefaultUserGiveUp);
        Assert.Equal(TimeSpan.FromSeconds(5), DungeonLeaveWindows.DefaultShort);
        Assert.Equal(TimeSpan.FromSeconds(15), DungeonLeaveWindows.Default.UserGiveUp);
        Assert.Equal(TimeSpan.FromSeconds(5), DungeonLeaveWindows.Default.Short);
    }

    /// <summary>窗口可注入(测试与宿主选项用):用户放弃取注入的放弃窗口,其余(含 Maybe)取注入的短窗口。</summary>
    [Fact]
    public void Injected_windows_replace_both_values_and_keep_the_per_origin_choice()
    {
        var windows = new DungeonLeaveWindows(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(120));

        Assert.Equal(TimeSpan.FromMilliseconds(250), DungeonLeavePlan.Decide(In, true, User, windows).Window);
        Assert.Equal(TimeSpan.FromMilliseconds(120), DungeonLeavePlan.Decide(In, true, Auto, windows).Window);
        Assert.Equal(TimeSpan.FromMilliseconds(120), DungeonLeavePlan.Decide(In, true, Settle, windows).Window);
        Assert.Equal(TimeSpan.FromMilliseconds(120), DungeonLeavePlan.Decide(Maybe, true, User, windows).Window);
        Assert.Equal(TimeSpan.Zero, DungeonLeavePlan.Decide(None, true, User, windows).Window);
        Assert.Equal(TimeSpan.Zero, DungeonLeavePlan.Decide(In, false, User, windows).Window);
    }

    /// <summary>
    /// 等待结束之后的收场(手算):断线永远是断线收场;信念 None 永远落点;
    /// Maybe 确认或超时都落点("Maybe 超时不弹提示、不算失败");In 确认才落点,超时是未确认收场。
    /// 日志 confirmed 字段:没发命令 na,发了按结果 true/false。
    /// </summary>
    [Theory]
    [InlineData(ServerDungeonBelief.In, false, DungeonLeaveOrigin.AutoAbort, true, DungeonLeaveEnding.Disconnect, "na")]
    [InlineData(ServerDungeonBelief.In, false, DungeonLeaveOrigin.AutoAbort, false, DungeonLeaveEnding.Disconnect, "na")]
    [InlineData(ServerDungeonBelief.None, true, DungeonLeaveOrigin.AutoAbort, true, DungeonLeaveEnding.Land, "na")]
    [InlineData(ServerDungeonBelief.None, true, DungeonLeaveOrigin.AutoAbort, false, DungeonLeaveEnding.Land, "na")]
    [InlineData(ServerDungeonBelief.Maybe, true, DungeonLeaveOrigin.AutoAbort, true, DungeonLeaveEnding.Land, "true")]
    [InlineData(ServerDungeonBelief.Maybe, true, DungeonLeaveOrigin.AutoAbort, false, DungeonLeaveEnding.Land, "false")]
    [InlineData(ServerDungeonBelief.In, true, DungeonLeaveOrigin.UserGiveUp, true, DungeonLeaveEnding.Land, "true")]
    [InlineData(ServerDungeonBelief.In, true, DungeonLeaveOrigin.UserGiveUp, false, DungeonLeaveEnding.Unconfirmed, "false")]
    [InlineData(ServerDungeonBelief.In, true, DungeonLeaveOrigin.SettlementFallback, true, DungeonLeaveEnding.Land, "true")]
    [InlineData(ServerDungeonBelief.In, true, DungeonLeaveOrigin.SettlementFallback, false, DungeonLeaveEnding.Unconfirmed, "false")]
    public void Resolve_picks_the_ending_and_the_confirmed_token(
        ServerDungeonBelief belief, bool alive, DungeonLeaveOrigin origin, bool confirmed, DungeonLeaveEnding ending, string token)
    {
        DungeonLeavePlan plan = DungeonLeavePlan.Decide(belief, alive, origin);

        Assert.Equal(ending, plan.Resolve(confirmed));
        Assert.Equal(token, plan.ConfirmedToken(confirmed));
    }

    [Fact]
    public void The_belief_tokens_and_confirmed_tokens_are_the_documented_lowercase_words()
    {
        Assert.Equal("none", DungeonLeaveTokens.Belief(ServerDungeonBelief.None));
        Assert.Equal("maybe", DungeonLeaveTokens.Belief(ServerDungeonBelief.Maybe));
        Assert.Equal("in", DungeonLeaveTokens.Belief(ServerDungeonBelief.In));
        Assert.Equal("true", DungeonLeaveTokens.ConfirmedTrue);
        Assert.Equal("false", DungeonLeaveTokens.ConfirmedFalse);
        Assert.Equal("na", DungeonLeaveTokens.ConfirmedNotApplicable);
    }

    [Fact]
    public void The_belief_enum_keeps_its_numeric_values_because_the_flow_controller_stores_it_as_an_int()
    {
        Assert.Equal(0, (int)ServerDungeonBelief.None);
        Assert.Equal(1, (int)ServerDungeonBelief.Maybe);
        Assert.Equal(2, (int)ServerDungeonBelief.In);
    }
}
