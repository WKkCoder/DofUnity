namespace Dnf.Net.Tests;

/// <summary>
/// 订阅进程级事件 <see cref="TaskScheduler.UnobservedTaskException"/>、强制 GC 后断言"这段时间没有无主任务异常"的用例,
/// 都放在名为 <c>UnobservedTaskException</c> 的集合里(<c>[Collection("UnobservedTaskException")]</c>)。
/// 这个事件是整个进程全局的:别的测试类(xunit 默认各类并行跑)里只要有一个没人观察的出错任务在这段时间被终结,
/// 就会被报到正在订阅的用例头上(曾实测:另一个类里只看 Status、从不读 Exception 的出错任务,让整套偶发红)。
/// 所以这个集合不与任何其它集合并行:xunit 会等所有并行集合都跑完,再逐个跑这类集合。
/// </summary>
[CollectionDefinition("UnobservedTaskException", DisableParallelization = true)]
public sealed class UnobservedTaskExceptionCollection
{
}

/// <summary>
/// 订阅 <see cref="TaskScheduler.UnobservedTaskException"/> 之前先把此前别的测试留下、还没被终结的垃圾冲掉
/// (强制 GC + 等终结器,做几轮):那时还没有订阅者,它们报到谁头上都不会算进本用例。
/// 不能只靠集合不并行:前一个测试刚结束留下的出错任务,会在本用例的强制 GC 里才被终结。
/// </summary>
internal static class UnobservedTaskExceptionIsolation
{
    internal static void DrainGarbageBeforeSubscribing()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
