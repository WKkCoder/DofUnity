using System.Diagnostics;
using Xunit.Sdk;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// 场景台等待函数(<c>Rig</c> 与 <c>Rig4</c> 的 <c>PumpUntil</c> / <c>PumpControllerUntil</c>)的"真实时间下限"钉子。
/// 旧写法只数圈数(缺省 4000 圈,调用处常给 600~1500 圈):每圈真睡约 2 毫秒,而控制器的后台链路(线程池上的停战斗任务、放独占收包、进图握手的真实窗口)
/// 在机器忙时可能比这慢,圈数先用完就在条件成立之前判超时。新写法:圈数预算与真实时间下限都用尽、条件仍不成立才判超时。
/// 这里把圈数压到 3 圈(约 6 毫秒),逼出三侧:
/// ① 成立侧:条件在圈数用完很久之后(约 200 毫秒真实时间)才成立,等待函数必须还在等,并在条件成立时立刻返回(不是一直等到下限);显式给下限与不给(走缺省下限)各测一遍;
/// ② 失败侧:条件一直不成立,等待函数仍然断言失败(没有变成"永远等"或"悄悄通过"),并且至少等满了下限;
/// ③ 零下限:下限给零时退回纯圈数预算,预算内成立的条件必须等到、预算用满才判失败(圈数预算没有被下限顶替掉)。
/// </summary>
public sealed class OnlineDungeonFlowGapKitPumpFloorTests
{
    /// <summary>四个等待函数里取一个跑;<paramref name="floor"/> 为 null 时不传第三个参数(走缺省下限)。</summary>
    private static void Pump(string which, Func<bool> condition, int maxIterations, TimeSpan? floor)
    {
        switch (which)
        {
            case "Rig.PumpUntil":
                using (var rig = new Rig())
                {
                    if (floor.HasValue) rig.PumpUntil(condition, maxIterations, floor.Value);
                    else rig.PumpUntil(condition, maxIterations);
                }
                break;
            case "Rig.PumpControllerUntil":
                using (var rig = new Rig())
                {
                    if (floor.HasValue) rig.PumpControllerUntil(condition, maxIterations, floor.Value);
                    else rig.PumpControllerUntil(condition, maxIterations);
                }
                break;
            case "Rig4.PumpUntil":
                using (var rig = new Rig4())
                {
                    if (floor.HasValue) rig.PumpUntil(condition, maxIterations, floor.Value);
                    else rig.PumpUntil(condition, maxIterations);
                }
                break;
            case "Rig4.PumpControllerUntil":
                using (var rig = new Rig4())
                {
                    if (floor.HasValue) rig.PumpControllerUntil(condition, maxIterations, floor.Value);
                    else rig.PumpControllerUntil(condition, maxIterations);
                }
                break;
            default:
                throw new ArgumentException("没有这个等待函数:" + which);
        }
    }

    [Theory]
    [InlineData("Rig.PumpUntil", false)]
    [InlineData("Rig.PumpControllerUntil", false)]
    [InlineData("Rig4.PumpUntil", false)]
    [InlineData("Rig4.PumpControllerUntil", false)]
    [InlineData("Rig.PumpUntil", true)]
    [InlineData("Rig.PumpControllerUntil", true)]
    [InlineData("Rig4.PumpUntil", true)]
    [InlineData("Rig4.PumpControllerUntil", true)]
    public async Task A_condition_that_turns_true_long_after_the_iteration_budget_is_used_up_is_still_waited_for(string which, bool defaultFloor)
    {
        // 显式下限给 10 秒(远大于 200 毫秒,留足抖动余量);不给下限时走缺省下限。圈数只给 3 圈,只数圈数的旧写法在条件成立之前就判超时
        TimeSpan? floor = defaultFloor ? null : TimeSpan.FromSeconds(10);
        TimeSpan limit = floor ?? PumpRealTimeFloor;
        int flag = 0;
        Task flip = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            Volatile.Write(ref flag, 1);
        });
        var watch = Stopwatch.StartNew();

        Pump(which, () => Volatile.Read(ref flag) == 1, maxIterations: 3, floor);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(1, Volatile.Read(ref flag));
        Assert.True(took < limit, "条件成立后没有立刻返回,而是等到了下限:" + took.TotalMilliseconds + " 毫秒");
        await flip;   // 条件已经看到标志置位,后台任务早已结束;这里只是把它收掉
    }

    [Theory]
    [InlineData("Rig.PumpUntil")]
    [InlineData("Rig.PumpControllerUntil")]
    [InlineData("Rig4.PumpUntil")]
    [InlineData("Rig4.PumpControllerUntil")]
    public void A_condition_that_never_holds_still_fails_and_only_after_the_floor(string which)
    {
        TimeSpan floor = TimeSpan.FromMilliseconds(400);
        var watch = Stopwatch.StartNew();

        Exception failure = Record.Exception(() => Pump(which, () => false, maxIterations: 3, floor));

        TimeSpan took = watch.Elapsed;
        Assert.NotNull(failure);
        Assert.IsAssignableFrom<XunitException>(failure);   // 是断言失败:不是别的异常,也不是悄悄通过
        Assert.Contains("Timed out waiting for online dungeon", failure.Message);
        Assert.True(took >= floor, "圈数用完就判了超时,没等到真实时间下限:" + took.TotalMilliseconds + " 毫秒");
        Assert.True(took < TimeSpan.FromSeconds(30), "超时判得太晚:" + took.TotalMilliseconds + " 毫秒");
    }

    [Theory]
    [InlineData("Rig.PumpUntil")]
    [InlineData("Rig.PumpControllerUntil")]
    [InlineData("Rig4.PumpUntil")]
    [InlineData("Rig4.PumpControllerUntil")]
    public void With_a_zero_floor_the_plain_iteration_budget_still_applies(string which)
    {
        // 成立侧:条件到第 40 次被问到才成立(每圈至少问一次),预算 50 圈够用——必须等到,并且一成立就返回、不多问
        int asked = 0;
        Pump(which, () => ++asked >= 40, maxIterations: 50, TimeSpan.Zero);
        Assert.Equal(40, asked);

        // 失败侧:条件一直不成立,预算用满才判失败,仍是断言失败(不是悄悄通过,也不是一圈不转就判)
        int askedNever = 0;
        Exception failure = Record.Exception(() => Pump(which, () => { askedNever++; return false; }, maxIterations: 5, TimeSpan.Zero));
        Assert.IsAssignableFrom<XunitException>(failure);
        Assert.Contains("Timed out waiting for online dungeon", failure.Message);
        Assert.True(askedNever >= 5, "圈数预算没用满就判了超时:条件只被问了 " + askedNever + " 次");
    }
}
