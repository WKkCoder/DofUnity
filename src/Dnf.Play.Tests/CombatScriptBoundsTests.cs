using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// <see cref="CombatScript"/> 的只读边界(V2a,联网自动机按键时间表的窗口用):<see cref="CombatScript.Count"/>、<see cref="CombatScript.FirstMs"/>、<see cref="CombatScript.LastMs"/>。
/// 它们只是读出已解析的表,不改既有语法与 <see cref="CombatScript.Poll(double, out int, out int, out bool, out SkillKeys)"/> 的行为;空表没有"第一项"和"末项",两个时刻都是 NaN。
/// </summary>
public sealed class CombatScriptBoundsTests
{
    [Fact]
    public void Count_first_and_last_come_from_the_parsed_items_in_milliseconds()
    {
        CombatScript script = CombatScript.Parse("6:none,6.4:jump,6.8:attack,8:none");
        Assert.Equal(4, script.Count);
        Assert.Equal(6000.0, script.FirstMs);
        Assert.Equal(8000.0, script.LastMs);
        Assert.False(script.IsEmpty);
    }

    [Fact]
    public void The_bounds_follow_the_sorted_order_not_the_written_order()
    {
        CombatScript script = CombatScript.Parse("8:none,6.4:jump,6:left,7:attack");
        Assert.Equal((4, 6000.0, 8000.0), (script.Count, script.FirstMs, script.LastMs));
    }

    [Fact]
    public void A_single_item_has_the_same_first_and_last()
    {
        CombatScript script = CombatScript.Parse("0.5:jump");
        Assert.Equal((1, 500.0, 500.0), (script.Count, script.FirstMs, script.LastMs));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_script_has_no_items_and_NaN_bounds_that_never_compare_true(string text)
    {
        CombatScript script = CombatScript.Parse(text);
        Assert.True(script.IsEmpty);
        Assert.Equal(0, script.Count);
        Assert.True(double.IsNaN(script.FirstMs));
        Assert.True(double.IsNaN(script.LastMs));
        Assert.False(script.FirstMs <= 0.0 || script.FirstMs >= 0.0);       // NaN 与任何数比较都为假:空表不会被当成 0 毫秒起的窗口
    }

    [Theory]
    [InlineData("1:none,NaN:jump", 1000.0)]
    [InlineData("NaN:jump,2:none", 2000.0)]
    [InlineData("3:none,NaN:jump,1:attack", 3000.0)]
    public void A_NaN_time_sorts_before_every_number_so_the_first_bound_is_NaN_whenever_any_item_is_NaN(string text, double expectedLastMs)
    {
        // 联网选项的时间表检查(OnlineAutoOptions)靠这一点:只要有一项时刻是 NaN,首项时刻就是 NaN,"首项 ≥ 0"那一道就把它挡住;
        // 末项时刻的检查因此不会单独碰到 NaN(见 OnlineAutoOptionsKeysTests)
        CombatScript script = CombatScript.Parse(text);
        Assert.True(double.IsNaN(script.FirstMs));
        Assert.Equal(expectedLastMs, script.LastMs);
    }

    [Fact]
    public void Reading_the_bounds_does_not_change_what_poll_returns()
    {
        CombatScript read = CombatScript.Parse("0.1:right,0.2:jump,0.3:attack+a,0.4:none");
        CombatScript untouched = CombatScript.Parse("0.1:right,0.2:jump,0.3:attack+a,0.4:none");
        _ = read.Count + read.FirstMs + read.LastMs;
        for (double t = 0; t < 600; t += CombatScript.StepMs)
        {
            bool a1 = read.Poll(t, out int dx1, out int dy1, out bool j1, out SkillKeys k1);
            bool a2 = untouched.Poll(t, out int dx2, out int dy2, out bool j2, out SkillKeys k2);
            Assert.Equal((a2, dx2, dy2, j2, k2), (a1, dx1, dy1, j1, k1));
        }
    }

    [Fact]
    public void Hold_x_still_marks_the_script_as_using_commands_at_parse_time()
    {
        // 既有语法不变:holdx 解析时就把 UsesCommands 置真(Step 据此打开出招指令);联网机器人不走 Step,不会因此打开出招指令(见 HostedRoomBotKeyScriptTests)
        Assert.True(CombatScript.Parse("1:attack+holdx,2:none").UsesCommands);
        Assert.False(CombatScript.Parse("1:attack+holda,2:none").UsesCommands);
    }
}
