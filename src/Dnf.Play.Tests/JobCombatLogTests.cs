using System.Text.RegularExpressions;

namespace Dnf.Play.Tests;

/// <summary>
/// G-1 第 6 步:联网副本按职业档案战斗的日志行 <see cref="JobCombatGate.DungeonLogLine"/>:格式逐字、只有职业号与枚举词,
/// 并且与联网端到端脚本(<c>tools/online-e2e-mac.sh</c>)的校验不冲突(那个脚本把 <c> event=fail</c>、<c> result=fail </c> 与 <c>…Exception:</c> 行当失败,
/// 阶段序列按 <c>^DNF_ONLINE stage=([a-z]+) event=([a-z]+)\b</c> 取)。职业用编号说话。
/// </summary>
public sealed class JobCombatLogTests
{
    [Theory]
    [InlineData(2, "DNF_ONLINE stage=dungeon event=jobcombat job=2 profile=on")]
    [InlineData(5, "DNF_ONLINE stage=dungeon event=jobcombat job=5 profile=on")]
    public void Profile_on_line_carries_only_the_job_number_and_the_enum(int job, string expected)
    {
        Assert.Equal(expected, JobCombatGate.DungeonLogLine(job, true));
    }

    [Fact]
    public void A_reason_is_not_appended_when_the_profile_is_on()
    {
        Assert.Equal("DNF_ONLINE stage=dungeon event=jobcombat job=2 profile=on", JobCombatGate.DungeonLogLine(2, true, "ignored"));
    }

    [Theory]
    [InlineData(2, "base_unavailable", "DNF_ONLINE stage=dungeon event=jobcombat job=2 profile=off reason=base_unavailable")]
    [InlineData(5, "problem_DnfFormatException", "DNF_ONLINE stage=dungeon event=jobcombat job=5 profile=off reason=problem_DnfFormatException")]
    [InlineData(2, null, "DNF_ONLINE stage=dungeon event=jobcombat job=2 profile=off reason=unknown")]
    [InlineData(5, "", "DNF_ONLINE stage=dungeon event=jobcombat job=5 profile=off reason=unknown")]
    public void Profile_off_line_carries_the_reason_word_or_unknown(int job, string reason, string expected)
    {
        Assert.Equal(expected, JobCombatGate.DungeonLogLine(job, false, reason));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "base_unavailable")]
    [InlineData(false, "problem_InvalidOperationException")]
    [InlineData(false, null)]
    public void Neither_form_looks_like_a_failure_to_the_online_end_to_end_checks(bool profileOn, string reason)
    {
        string line = JobCombatGate.DungeonLogLine(2, profileOn, reason);

        Assert.StartsWith("DNF_ONLINE ", line);
        Assert.DoesNotContain(" event=fail", line);
        Assert.DoesNotContain(" result=fail ", line);
        Assert.DoesNotContain("Exception:", line);
        Match stage = Regex.Match(line, @"^DNF_ONLINE stage=([a-z]+) event=([a-z]+)\b");
        Assert.True(stage.Success);
        Assert.Equal("dungeon", stage.Groups[1].Value);
        Assert.Equal("jobcombat", stage.Groups[2].Value);
    }

    [Fact]
    public void The_line_does_not_replace_the_old_fallback_event_name()
    {
        // 老路径(非枪手系)仍写 event=combatfallback;新行用另一个事件名,两者不会混成一个
        Assert.DoesNotContain("combatfallback", JobCombatGate.DungeonLogLine(2, true));
        Assert.DoesNotContain("combatfallback", JobCombatGate.DungeonLogLine(2, false, "base_unavailable"));
    }
}
