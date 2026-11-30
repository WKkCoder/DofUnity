using Xunit;

namespace Dnf.Play.Tests;

/// <summary>离开副本日志行追加的 <c>confirmed=</c> 与 <c>belief=</c> 字段:只追加在行尾、缺省不输出、不带 e2e 校验器认的失败字样。</summary>
public sealed class OnlineDungeonLeaveLogTests
{
    private const string Base = "DNF_ONLINE stage=dungeon event=leave reason=GaveUp reported=2 dropped=1 rooms=3";

    [Fact]
    public void Without_the_new_fields_the_line_bytes_are_unchanged()
    {
        Assert.Equal(Base, OnlineDungeonLog.Leave("GaveUp", 2, 1, 3));
        Assert.Equal(Base, OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, confirmed: null, belief: null));
        Assert.Equal(Base, OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, confirmed: string.Empty, belief: string.Empty));
        Assert.Equal(Base + " result=Succeeded reward=Failed", OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, "Succeeded", "Failed"));
    }

    [Fact]
    public void The_new_fields_are_appended_at_the_end_in_confirmed_then_belief_order()
    {
        Assert.Equal(Base + " confirmed=true belief=in", OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, confirmed: "true", belief: "in"));
        Assert.Equal(Base + " confirmed=na", OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, confirmed: "na"));
        Assert.Equal(Base + " belief=maybe", OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, belief: "maybe"));
        Assert.Equal(
            Base + " result=Succeeded reward=Failed confirmed=false belief=in",
            OnlineDungeonLog.Leave("GaveUp", 2, 1, 3, "Succeeded", "Failed", "false", "in"));
    }

    [Fact]
    public void The_tokens_from_the_leave_plan_never_contain_the_failure_markers_the_e2e_validator_looks_for()
    {
        foreach (ServerDungeonBelief belief in Enum.GetValues<ServerDungeonBelief>())
        {
            foreach (bool alive in new[] { false, true })
            {
                foreach (DungeonLeaveOrigin origin in Enum.GetValues<DungeonLeaveOrigin>())
                {
                    DungeonLeavePlan plan = DungeonLeavePlan.Decide(belief, alive, origin);
                    foreach (bool confirmed in new[] { false, true })
                    {
                        string line = OnlineDungeonLog.Leave("AutoAbort", 0, 0, 1, null, null, plan.ConfirmedToken(confirmed), DungeonLeaveTokens.Belief(plan.Belief));
                        Assert.DoesNotContain(" event=fail", line);
                        Assert.DoesNotContain(" result=fail ", line);
                        Assert.DoesNotContain("Exception:", line);
                        Assert.Matches(@" confirmed=(true|false|na) belief=(none|maybe|in)$", line);
                    }
                }
            }
        }
    }
}
