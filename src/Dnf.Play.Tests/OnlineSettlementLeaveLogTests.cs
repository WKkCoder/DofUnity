namespace Dnf.Play.Tests;

/// <summary>
/// 结算阶段"统一离开"日志行(<see cref="OnlineSettlementLog.Leave"/>,S-1)的逐字格式:前缀、事件名 leave、原因、confirmed、belief 四段按序输出,
/// 空值写 "unknown";事件名绝不是 fail(e2e 校验器会把 <c>event=fail</c> 当失败,而统一离开的收场不该被它误判)。期望整行是手写的字面量。
/// </summary>
public sealed class OnlineSettlementLeaveLogTests
{
    private const string P = "DNF_ONLINE stage=settle";

    [Theory]
    [InlineData("eplp_timeout", "true", "in", P + " event=leave reason=eplp_timeout confirmed=true belief=in")]
    [InlineData("eplp_send_failed", "false", "in", P + " event=leave reason=eplp_send_failed confirmed=false belief=in")]
    [InlineData("eplp_rejected", "true", "in", P + " event=leave reason=eplp_rejected confirmed=true belief=in")]
    [InlineData("return_wait_timeout", "false", "in", P + " event=leave reason=return_wait_timeout confirmed=false belief=in")]
    [InlineData("eplp_timeout", "na", "in", P + " event=leave reason=eplp_timeout confirmed=na belief=in")]
    public void Leave_line_lists_reason_confirmed_and_belief_in_order(string reason, string confirmed, string belief, string expected)
    {
        Assert.Equal(expected, OnlineSettlementLog.Leave(reason, confirmed, belief));
    }

    [Theory]
    [InlineData(null, null, null, P + " event=leave reason=unknown confirmed=unknown belief=unknown")]
    [InlineData("", "", "", P + " event=leave reason=unknown confirmed=unknown belief=unknown")]
    [InlineData("eplp_timeout", null, "in", P + " event=leave reason=eplp_timeout confirmed=unknown belief=in")]
    [InlineData("eplp_timeout", "true", "", P + " event=leave reason=eplp_timeout confirmed=true belief=unknown")]
    public void Empty_fields_are_written_as_unknown(string reason, string confirmed, string belief, string expected)
    {
        Assert.Equal(expected, OnlineSettlementLog.Leave(reason, confirmed, belief));
    }

    [Fact]
    public void Leave_line_is_never_a_fail_event_and_carries_the_settle_prefix()
    {
        string line = OnlineSettlementLog.Leave("return_wait_timeout", DungeonLeaveTokens.ConfirmedFalse, DungeonLeaveTokens.Belief(ServerDungeonBelief.In));
        Assert.StartsWith(OnlineSettlementLog.Prefix + " event=leave ", line, StringComparison.Ordinal);
        Assert.DoesNotContain(" event=fail", line, StringComparison.Ordinal);
        Assert.DoesNotContain(" result=fail ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception:", line, StringComparison.Ordinal);
    }
}
