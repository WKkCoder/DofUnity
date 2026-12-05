using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W 的检查命令 <c>gunner-check wire</c> 里与数据来源无关的部分(<see cref="GunnerWireCheck"/> 的纯判据与小零件):
/// 耗弹轨迹的对账 <see cref="GunnerWireCheck.CheckConsumption"/>、子弹出身的对账 <see cref="GunnerWireCheck.CheckOrigins"/>、成对对照的对账 <see cref="GunnerWireCheck.CheckPairs"/>、
/// 登记属性项的期望表 <see cref="GunnerWireCheck.ExpectedChange"/> 与条件 <see cref="GunnerWireCheck.ConditionHolds"/>、位置候选 <see cref="GunnerWireCheck.Candidates"/>、
/// 两次探测能否成对 <see cref="GunnerWireCheck.Comparable"/>、探测用的子弹间谍 <see cref="GunnerWireCheck.BulletSpy"/>。全是合成数据(不读真数据、不联网)。
/// 核对命令最怕"该报的没报"——全绿看不出来,所以每一项判据都有"弄坏它就必须变红"的用例:好的观察全过,再逐项弄坏一处、恰好那一项变红(用失败信息里的关键词认)。
/// 数字都是虚构的小数(弹药 3、淡出 6 步),与原版数据无关。
/// </summary>
public sealed class GunnerWireCheckTests : IDisposable
{
    private const int Ammo = 3;
    private const int Fade = 6;

    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // ------------------------------------------------------------------ 零件

    private static string[] Failed(IEnumerable<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToArray();

    private static void AssertAllPass(IEnumerable<(bool Ok, string What)> checks)
    {
        Assert.Empty(Failed(checks));
    }

    /// <summary>失败的项里每一项都带 <paramref name="keyword"/>,且至少有一项:弄坏的恰好是这一处。</summary>
    private static void AssertFailsOnly(IEnumerable<(bool Ok, string What)> checks, string keyword)
    {
        string[] failed = Failed(checks);
        Assert.NotEmpty(failed);
        Assert.All(failed, f => Assert.Contains(keyword, f));
    }

    /// <summary>失败的项里有一项带 <paramref name="keyword"/>(同一处毛病可能同时让别的项也红)。</summary>
    private static void AssertFails(IEnumerable<(bool Ok, string What)> checks, string keyword)
    {
        Assert.Contains(Failed(checks), f => f.Contains(keyword, StringComparison.Ordinal));
    }

    private static GunnerWireCheck.AmmoSample S(int fired, int consumed, bool present, int ammo, bool fading) => new(fired, consumed, present, ammo, fading);

    /// <summary>
    /// 理想的地面链轨迹:每两步开一枪;第 <paramref name="startAmmo"/> 枪把弹药打光、同一步进淡出;再过 <paramref name="fadeSteps"/> 步摘掉(摘掉那一步照常开枪、不耗弹);
    /// 摘掉之后再开 <paramref name="tail"/> 枪收工。
    /// </summary>
    private static List<GunnerWireCheck.AmmoSample> IdealTrace(int startAmmo = Ammo, int fadeSteps = Fade, int tail = 3)
    {
        var trace = new List<GunnerWireCheck.AmmoSample>();
        int fired = 0;
        int consumed = 0;
        int ammo = startAmmo;
        int fadeLeft = -1;
        bool present = true;
        int firedAtRemoval = -1;
        for (int step = 0; step < 1000; step++)
        {
            bool depletedNow = false;
            if (step % 2 == 0)
            {
                fired++;
                if (present && fadeLeft < 0)
                {
                    consumed++;
                    ammo--;
                    if (ammo < 1)
                    {
                        fadeLeft = fadeSteps;
                        depletedNow = true;
                    }
                }
            }
            if (!depletedNow && present && fadeLeft > 0)
            {
                fadeLeft--;
                if (fadeLeft == 0)
                {
                    present = false;
                    firedAtRemoval = fired;
                }
            }
            trace.Add(S(fired, consumed, present, present ? ammo : 0, fadeLeft >= 0));
            if (firedAtRemoval >= 0 && fired >= firedAtRemoval + tail)
            {
                break;
            }
        }
        return trace;
    }

    /// <summary>理想的空中跳射轨迹(不要求打光):每两步开一枪、共 <paramref name="shots"/> 枪,每枪扣一发,弹药大于枪数。</summary>
    private static List<GunnerWireCheck.AmmoSample> AirTrace(int startAmmo = 10, int shots = 4)
    {
        var trace = new List<GunnerWireCheck.AmmoSample>();
        int fired = 0;
        for (int step = 0; step < shots * 2 + 2; step++)
        {
            if (step % 2 == 0 && fired < shots)
            {
                fired++;
            }
            trace.Add(S(fired, fired, true, startAmmo - fired, false));
        }
        return trace;
    }

    private static List<GunnerWireCheck.AmmoSample> With(List<GunnerWireCheck.AmmoSample> trace, int index, GunnerWireCheck.AmmoSample sample)
    {
        var copy = new List<GunnerWireCheck.AmmoSample>(trace);
        copy[index] = sample;
        return copy;
    }

    private static int FirstIndex(List<GunnerWireCheck.AmmoSample> trace, Func<GunnerWireCheck.AmmoSample, bool> predicate)
    {
        int i = trace.FindIndex(new Predicate<GunnerWireCheck.AmmoSample>(predicate));
        Assert.True(i >= 0);
        return i;
    }

    private static IEnumerable<(bool Ok, string What)> Consumption(List<GunnerWireCheck.AmmoSample> trace, bool requireDepletion = true, int startAmmo = Ammo, int fadeSteps = Fade)
    {
        return GunnerWireCheck.CheckConsumption(trace, startAmmo, fadeSteps, requireDepletion, "N");
    }

    // ------------------------------------------------------------------ 耗弹轨迹

    [Fact]
    public void AnIdealGroundTraceSatisfiesEveryConsumptionCheck()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        AssertAllPass(Consumption(trace));
        // 前提:理想轨迹确实走到了打光、淡出、摘掉、摘掉后又开了枪(不是一条空转的轨迹)
        Assert.Contains(trace, t => t.Consumed == Ammo && t.Fading);
        Assert.Contains(trace, t => !t.Present);
        Assert.True(trace[^1].Fired > trace[FirstIndex(trace, t => !t.Present)].Fired);
    }

    [Fact]
    public void AnIdealAirTraceThatNeverRunsOutSatisfiesEveryCheckWhenDepletionIsNotRequired()
    {
        AssertAllPass(Consumption(AirTrace(), requireDepletion: false, startAmmo: 10));
    }

    [Fact]
    public void AnAirTraceThatNeverRunsOutFailsWhenDepletionIsRequired()
    {
        AssertFailsOnly(Consumption(AirTrace(), requireDepletion: true, startAmmo: 10), "弹药没有打光");
    }

    [Fact]
    public void ADepletedAirTraceWithoutRemovalStillPassesBecauseRemovalIsOnlyRequiredWhenDepletionIsRequired()
    {
        // 空中:一次腾空的发数可能正好把弹药打光,这时轨迹在淡出窗口走完前就结束了——不要求摘掉
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace(tail: 0);
        int removedAt = FirstIndex(trace, t => !t.Present);
        trace = trace.Take(removedAt).ToList();                            // 在摘掉之前截断
        AssertAllPass(Consumption(trace, requireDepletion: false));
        AssertFailsOnly(Consumption(trace, requireDepletion: true), "没有摘掉");
    }

    [Fact]
    public void NoTraceOrNoStartingAmmoIsAFailureAndStopsTheOtherChecks()
    {
        string[] none = Failed(Consumption(new List<GunnerWireCheck.AmmoSample>()));
        Assert.Single(none);
        Assert.Contains("没有耗弹轨迹或初始弹药不是正数", none[0]);
        string[] zero = Failed(GunnerWireCheck.CheckConsumption(IdealTrace(), 0, Fade, true, "N"));
        Assert.Single(zero);
        Assert.Contains("没有耗弹轨迹或初始弹药不是正数", zero[0]);
        string[] negative = Failed(GunnerWireCheck.CheckConsumption(IdealTrace(), -1, Fade, true, "N"));
        Assert.Single(negative);
    }

    [Fact]
    public void ConsumingTwiceForOneBulletBreaksTheLedgerAndTheAmmoCount()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 1);                      // 第一枪那一步起,每步多扣一发
        var doubled = new List<GunnerWireCheck.AmmoSample>(trace);
        for (int k = i; k < doubled.Count; k++)
        {
            GunnerWireCheck.AmmoSample t = doubled[k];
            if (t.Consumed < Ammo)
            {
                doubled[k] = S(t.Fired, Math.Min(Ammo, t.Consumed + 1), t.Present, t.Ammo - 1, t.Fading);
            }
        }
        AssertFails(Consumption(doubled), "耗弹数不等于 min(开枪数, 初始弹药)");
    }

    [Fact]
    public void FiringWithoutConsumingBreaksTheLedger()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 2);
        var swallowed = new List<GunnerWireCheck.AmmoSample>(trace);
        swallowed[i] = S(2, 1, true, Ammo - 1, false);                     // 开了两枪只扣了一发
        AssertFails(Consumption(swallowed), "耗弹数不等于 min(开枪数, 初始弹药)");
    }

    [Fact]
    public void AnAmmoCountThatIsNotStartMinusConsumedIsCaughtWhileTheHoldingIsPresent()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 1);
        AssertFailsOnly(Consumption(With(trace, i, S(1, 1, true, Ammo, false))), "剩余弹药不等于");        // 扣了账、弹药没少
        // 摘掉之后弹药数不再对账(持有物已不在场)
        int removed = FirstIndex(trace, t => !t.Present);
        AssertAllPass(Consumption(With(trace, removed, S(trace[removed].Fired, Ammo, false, 99, true))));
    }

    [Fact]
    public void ConsumingMoreThanFiredOrMoreThanTheStartingAmmoIsAnOvershoot()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 1);
        AssertFails(Consumption(With(trace, i, S(1, 2, true, Ammo - 2, false))), "耗弹数超过了开枪数或初始弹药");           // 耗弹数 > 开枪数
        int last = trace.Count - 1;
        AssertFails(Consumption(With(trace, last, S(trace[last].Fired, Ammo + 1, false, 0, true))), "耗弹数超过了开枪数或初始弹药");   // 耗弹数 > 初始弹药
    }

    [Fact]
    public void CountersThatGoBackwardsAreCaught()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 2);
        AssertFails(Consumption(With(trace, i + 1, S(1, 1, true, Ammo - 1, false))), "中途倒退");                          // 开枪数回退
        int j = FirstIndex(trace, t => t.Consumed == 2);
        AssertFails(Consumption(With(trace, j + 1, S(trace[j + 1].Fired, 1, true, Ammo - 1, false))), "中途倒退");         // 耗弹数回退
    }

    [Fact]
    public void ATraceThatNeverFiresIsAFailureEvenWhenDepletionIsNotRequired()
    {
        var idle = new List<GunnerWireCheck.AmmoSample> { S(0, 0, true, 10, false), S(0, 0, true, 10, false) };
        AssertFailsOnly(Consumption(idle, requireDepletion: false, startAmmo: 10), "一枪也没开出来");
    }

    [Fact]
    public void TheFadeFlagMustLightOnTheStepTheAmmoRunsOut()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int depleted = FirstIndex(trace, t => t.Consumed == Ammo);
        // 打光那一步没亮淡出标志(晚一步才亮)
        var late = With(trace, depleted, S(trace[depleted].Fired, Ammo, true, 0, false));
        AssertFailsOnly(Consumption(late), "淡出标志");
        // 完全没亮过
        var never = trace.Select(t => S(t.Fired, t.Consumed, t.Present, t.Ammo, false)).ToList();
        AssertFails(Consumption(never), "淡出标志");
    }

    [Fact]
    public void TheHoldingMustBeRemovedWhenTheFadeWindowRunsOutNotBeforeAndNotAfter()
    {
        // 窗口长度 6 步:早摘 2 步、晚摘 2 步都在容差内,3 步就超出
        foreach (int offset in new[] { -2, -1, 0, 1, 2 })
        {
            AssertAllPass(Consumption(IdealTrace(fadeSteps: Fade + offset)));
        }
        foreach (int offset in new[] { -3, 3 })
        {
            AssertFailsOnly(Consumption(IdealTrace(fadeSteps: Fade + offset)), "窗口长度对不上");
        }
    }

    [Fact]
    public void ATraceThatEndsBeforeTheHoldingIsRemovedFailsWhenDepletionIsRequired()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace(tail: 0);
        List<GunnerWireCheck.AmmoSample> stillThere = trace.Select(t => t.Present ? t : S(t.Fired, t.Consumed, true, 0, true)).ToList();
        AssertFailsOnly(Consumption(stillThere), "没有摘掉");
    }

    [Fact]
    public void FiringMustContinueAfterRemovalAndNothingMayBeConsumedOrReappearAfterwards()
    {
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int removed = FirstIndex(trace, t => !t.Present);
        // 摘掉之后一枪也没再开
        List<GunnerWireCheck.AmmoSample> noMore = trace.Take(removed + 1).ToList();
        AssertFailsOnly(Consumption(noMore), "没有再开枪");
        // 摘掉之后持有物又出现了
        AssertFailsOnly(Consumption(With(trace, trace.Count - 1, S(trace[^1].Fired, Ammo, true, 0, true))), "又出现");
        // 摘掉之后耗弹数变了(超过初始弹药)
        AssertFails(Consumption(With(trace, trace.Count - 1, S(trace[^1].Fired, Ammo - 1, false, 0, true))), "耗弹数又变了");
    }

    // ---- 边界:轨迹里第一步就是关键一步(下标 0)、先站几步再开枪、同一步打光与摘掉

    [Fact]
    public void ATraceMayStartWithIdleStepsBeforeTheFirstShot()
    {
        // "开过枪没有"看整条轨迹(末尾的累计开枪数),不是只看第 0 步:先站几步再开枪的理想轨迹照样全过
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        trace.Insert(0, S(0, 0, true, Ammo, false));
        trace.Insert(0, S(0, 0, true, Ammo, false));
        AssertAllPass(Consumption(trace));
    }

    [Fact]
    public void AHoldingEmptiedByTheVeryFirstShotIsJudgedLikeAnyOtherDepletion()
    {
        // 只有 1 发弹药:第一步开的第一枪就打光、同一步进淡出(打光的下标是 0,淡出标志亮的下标也是 0)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace(startAmmo: 1);
        Assert.Equal((1, 1, true, true), (trace[0].Fired, trace[0].Consumed, trace[0].Present, trace[0].Fading));        // 前提:第 0 步就打光、进淡出
        AssertAllPass(Consumption(trace, startAmmo: 1));

        // 打光之后的核对一项不少:淡出标志没亮、窗口长度不对、摘掉后没再开枪、摘掉后耗弹数又变
        List<GunnerWireCheck.AmmoSample> noFlag = trace.Select(t => S(t.Fired, t.Consumed, t.Present, t.Ammo, false)).ToList();
        AssertFails(Consumption(noFlag, startAmmo: 1), "淡出标志");
        AssertFailsOnly(Consumption(trace, startAmmo: 1, fadeSteps: Fade * 2), "窗口长度对不上");
        int removed = FirstIndex(trace, t => !t.Present);
        AssertFailsOnly(Consumption(trace.Take(removed + 1).ToList(), startAmmo: 1), "没有再开枪");
        AssertFails(Consumption(With(trace, trace.Count - 1, S(trace[^1].Fired, 0, false, 0, true)), startAmmo: 1), "耗弹数又变了");
    }

    [Fact]
    public void AHoldingRemovedOnTheSameStepTheAmmoRunsOutIsAZeroLengthWindow()
    {
        // 打光与摘掉同一步(下标 0):窗口长度 0。要求窗口 0 步(容差内)才算对;要求 3 步就超出容差,不能因为"从打光后一步开始找摘掉的位置"而蒙混过关
        var instant = new List<GunnerWireCheck.AmmoSample> { S(1, 1, false, 0, true), S(2, 1, false, 0, true), S(3, 1, false, 0, true) };
        AssertAllPass(GunnerWireCheck.CheckConsumption(instant, 1, 0, true, "N"));
        AssertFailsOnly(GunnerWireCheck.CheckConsumption(instant, 1, 3, true, "N"), "窗口长度对不上");
    }

    [Fact]
    public void ABadSampleOnTheVeryStepOfRemovalIsNotExcusedByTheFrozenCheck()
    {
        // 摘掉那一步的耗弹数也要等于初始弹药(冻结核对从摘掉那一步起,不是从下一步起)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int removed = FirstIndex(trace, t => !t.Present);
        AssertFails(Consumption(With(trace, removed, S(trace[removed].Fired, Ammo - 1, false, 0, true))), "耗弹数又变了");
    }

    // ---- M4W-F1(补修一):判据的两侧都要有会变红的样例(较多 / 较少、早 / 晚、边界内 / 边界外)。
    //      下面每一条对应"只拦一侧"的变异体(比较符改成只认一侧、边界下标挪一格、整个子条件换成恒真 / 恒假):它们必须变红。

    private static void AssertFailureSays(IEnumerable<(bool Ok, string What)> checks, string fragment)
    {
        Assert.Contains(Failed(checks), f => f.Contains(fragment, StringComparison.Ordinal));
    }

    [Fact]
    public void ARemainingAmmoBelowStartMinusConsumedIsCaughtJustLikeOneAboveIt()
    {
        // 弹药数对账两侧都拦:比账上"该剩的"多(扣了账、弹药没少,上面已有用例)与比它少(弹药多扣了、账没记)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int i = FirstIndex(trace, t => t.Fired == 1);                                  // 第一枪那一步:账上扣 1 发,该剩 Ammo - 1
        AssertFailsOnly(Consumption(With(trace, i, S(1, 1, true, Ammo - 2, false))), "剩余弹药不等于");        // 少 1 发
        AssertFailsOnly(Consumption(With(trace, i, S(1, 1, true, -5, false))), "剩余弹药不等于");              // 少得多(负数)
        // 打光那一步该剩 0:少 1 发(-1)与多 1 发(1)都红
        int depleted = FirstIndex(trace, t => t.Consumed == Ammo);
        AssertFailsOnly(Consumption(With(trace, depleted, S(trace[depleted].Fired, Ammo, true, -1, true))), "剩余弹药不等于");
        AssertFailsOnly(Consumption(With(trace, depleted, S(trace[depleted].Fired, Ammo, true, 1, true))), "剩余弹药不等于");
        // 淡出窗口里(持有物仍在场):同样两侧
        int fading = FirstIndex(trace, t => t.Fading && t.Present && t.Fired > trace[depleted].Fired);
        AssertFailsOnly(Consumption(With(trace, fading, S(trace[fading].Fired, Ammo, true, -2, true))), "剩余弹药不等于");
        AssertFailsOnly(Consumption(With(trace, fading, S(trace[fading].Fired, Ammo, true, 2, true))), "剩余弹药不等于");
    }

    [Fact]
    public void AOneSampleTraceIsEnoughAndAShotInTheLastSampleCountsAsFired()
    {
        // 轨迹只有一个采样点、且这一步开了第一枪(开枪数恰好是 1):不要求打光时可以全过("有没有轨迹""开过枪没有"的边界)
        AssertAllPass(Consumption(new List<GunnerWireCheck.AmmoSample> { S(1, 1, true, 9, false) }, requireDepletion: false, startAmmo: 10));
        // 第一枪出现在最后一个采样点(前面全是空闲步):照样算开过枪("开过枪没有"看的是最后一个采样点)
        AssertAllPass(Consumption(new List<GunnerWireCheck.AmmoSample> { S(0, 0, true, 10, false), S(1, 1, true, 9, false) }, requireDepletion: false, startAmmo: 10));
        // 开枪数不是正数(含不可能的负数)一律是"一枪也没开出来"
        AssertFails(Consumption(new List<GunnerWireCheck.AmmoSample> { S(-1, 0, true, 10, false) }, requireDepletion: false, startAmmo: 10), "一枪也没开出来");
    }

    [Fact]
    public void EitherCounterGoingBackwardsIsCaughtEvenBetweenTheFirstTwoSamples()
    {
        // 倒退核对从第 1 个采样点起(与第 0 个比):开枪数单独回退(耗弹数不变)、耗弹数单独回退(开枪数不变),各自都红
        var firedBack = new List<GunnerWireCheck.AmmoSample> { S(2, 2, true, 8, false), S(1, 2, true, 8, false) };
        AssertFailureSays(Consumption(firedBack, requireDepletion: false, startAmmo: 10), "中途倒退了 1 次");
        var consumedBack = new List<GunnerWireCheck.AmmoSample> { S(2, 2, true, 8, false), S(2, 1, true, 9, false) };
        AssertFailureSays(Consumption(consumedBack, requireDepletion: false, startAmmo: 10), "中途倒退了 1 次");
        // 对照:同样两步、没有倒退的不红
        AssertAllPass(Consumption(new List<GunnerWireCheck.AmmoSample> { S(2, 2, true, 8, false), S(3, 3, true, 7, false) }, requireDepletion: false, startAmmo: 10));
    }

    [Fact]
    public void EachFailureMessageCountsTheOffendingStepsExactlyOneAndTwo()
    {
        // 失败信息里的步数 / 次数就是出错的步数(1 步与 2 步各验一遍):计数多记或少记都看得出来
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        // 耗弹数不等于 min(开枪数, 初始弹药):第 1 步(只这一步)、第 0 与第 1 步
        AssertFailureSays(Consumption(With(trace, 1, S(1, 0, true, Ammo, false))), "有 1 步的耗弹数不等于");
        AssertFailureSays(Consumption(With(With(trace, 1, S(1, 0, true, Ammo, false)), 0, S(1, 0, true, Ammo, false))), "有 2 步的耗弹数不等于");
        // 剩余弹药不等于 初始弹药 − 耗弹数
        AssertFailureSays(Consumption(With(trace, 1, S(1, 1, true, Ammo, false))), "有 1 步的剩余弹药不等于");
        AssertFailureSays(Consumption(With(With(trace, 1, S(1, 1, true, Ammo, false)), 0, S(1, 1, true, Ammo, false))), "有 2 步的剩余弹药不等于");
        // 耗弹数超过开枪数
        AssertFailureSays(Consumption(With(trace, 1, S(1, 2, true, Ammo - 2, false))), "有 1 步的耗弹数超过了");
        AssertFailureSays(Consumption(With(With(trace, 1, S(1, 2, true, Ammo - 2, false)), 0, S(1, 2, true, Ammo - 2, false))), "有 2 步的耗弹数超过了");
        // 倒退:一处回退(第 3 步退回第 1 枪的状态)、两处回退(再加第 5 步)
        AssertFailureSays(Consumption(With(trace, 3, S(1, 1, true, Ammo - 1, false))), "中途倒退了 1 次");
        AssertFailureSays(Consumption(With(With(trace, 3, S(1, 1, true, Ammo - 1, false)), 5, S(2, 2, true, Ammo - 2, true))), "中途倒退了 2 次");
    }

    [Fact]
    public void WhenTheVeryFirstShotEmptiesTheHoldingTheFadeFlagMustLightOnThatFirstSampleNotOneLater()
    {
        // 只有 1 发弹药、第 0 步就打光(打光的下标是 0,不是从下一个采样点起找):淡出标志在第 0 步亮 → 过;晚一步才亮 → 红
        var onTime = new List<GunnerWireCheck.AmmoSample> { S(1, 1, true, 0, true), S(2, 1, true, 0, false), S(3, 1, true, 0, false) };
        AssertAllPass(Consumption(onTime, requireDepletion: false, startAmmo: 1));
        var oneLate = new List<GunnerWireCheck.AmmoSample> { S(1, 1, true, 0, false), S(2, 1, true, 0, true), S(3, 1, true, 0, true) };
        AssertFailsOnly(Consumption(oneLate, requireDepletion: false, startAmmo: 1), "淡出标志");
    }

    [Fact]
    public void ACounterThatJumpsOverTheStartingAmmoIsReportedAsAnOvershootNotAsNeverDepleted()
    {
        // 耗弹数从 Ammo - 1 一步跳到 Ammo + 1(中间没有"恰好等于初始弹药"的那一步):报"超出",不再另报"没有打光"(越过去的也算打光了)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int depleted = FirstIndex(trace, t => t.Consumed == Ammo);
        List<GunnerWireCheck.AmmoSample> jumped = trace.Select((t, k) => k < depleted ? t : S(t.Fired, Ammo + 1, t.Present, t.Ammo, t.Fading)).ToList();
        Assert.DoesNotContain(jumped, t => t.Consumed == Ammo);                         // 前提:耗弹数从没等于过初始弹药
        string[] failed = Failed(Consumption(jumped));
        Assert.Contains(failed, f => f.Contains("超过了开枪数或初始弹药", StringComparison.Ordinal));
        Assert.DoesNotContain(failed, f => f.Contains("没有打光", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutAnyFadeFlagOnlyTheFlagIsReportedBecauseTheWindowHasNoStart()
    {
        // 淡出标志一直没亮:窗口没有起点,不再去量窗口长度、也不再核对"摘掉之后"(再开枪、冻结),只报标志这一项
        List<GunnerWireCheck.AmmoSample> never = IdealTrace().Select(t => S(t.Fired, t.Consumed, t.Present, t.Ammo, false)).ToList();
        Assert.Contains(never, t => !t.Present);                                        // 前提:持有物确实被摘掉了
        AssertFailsOnly(Consumption(never), "淡出标志");
    }

    [Fact]
    public void ASingleShotAfterTheRemovalIsEnoughAndAFiringCounterThatFallsAfterItIsNotFiringEither()
    {
        // 摘掉之后只开了一枪、而且就在最后一个采样点:够了("摘掉之后再开了枪"看的是最后一个采样点)
        AssertAllPass(Consumption(IdealTrace(tail: 1)));
        // 摘掉之后开枪数反而回退:既是倒退,也谈不上"摘掉之后又开了枪"
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int removed = FirstIndex(trace, t => !t.Present);
        List<GunnerWireCheck.AmmoSample> fell = With(trace, trace.Count - 1, S(trace[removed].Fired - 1, Ammo, false, 0, true));
        AssertFailureSays(Consumption(fell), "中途倒退");
        AssertFailureSays(Consumption(fell), "没有再开枪");
    }

    [Fact]
    public void AConsumptionCountThatChangesAfterTheRemovalIsCaughtWhetherItFallsOrRises()
    {
        // 摘掉那一步与最后一步:耗弹数比初始弹药少 1(上面已有)与多 1(新增)都算"又变了"
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int removed = FirstIndex(trace, t => !t.Present);
        AssertFailureSays(Consumption(With(trace, trace.Count - 1, S(trace[^1].Fired, Ammo + 1, false, 0, true))), "耗弹数又变了");
        AssertFailureSays(Consumption(With(trace, removed, S(trace[removed].Fired, Ammo + 1, false, 0, true))), "耗弹数又变了");
    }

    [Fact]
    public void ARemovedHoldingWithNoShotAfterItIsFineWhenDepletionIsNotRequired()
    {
        // "摘掉之后再开了枪"只在要求打光(地面链)时才是要求:不要求打光(空中)时,一次腾空的发数正好打光、淡出走完摘掉、轨迹就在摘掉那一步结束,照样全过;
        // 要求打光时同一条轨迹只红在"没有再开枪"上
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace(tail: 0);
        Assert.False(trace[^1].Present);                                                // 前提:轨迹结束在摘掉那一步(摘掉之后一枪也没再开)
        AssertAllPass(Consumption(trace, requireDepletion: false));
        AssertFailsOnly(Consumption(trace, requireDepletion: true), "没有再开枪");
    }

    [Fact]
    public void FiringIsJudgedByTheFiredCounterAndDepletionByTheConsumedCounter()
    {
        // "一枪也没开出来"看开枪数:最后一个采样点开枪数是正数、耗弹数是 0(开了枪没扣弹)时不该报它,只红在账上
        string[] firedNothingConsumed = Failed(Consumption(new List<GunnerWireCheck.AmmoSample> { S(1, 0, true, 10, false) }, requireDepletion: false, startAmmo: 10));
        Assert.Contains(firedNothingConsumed, f => f.Contains("耗弹数不等于", StringComparison.Ordinal));
        Assert.DoesNotContain(firedNothingConsumed, f => f.Contains("一枪也没开出来", StringComparison.Ordinal));
        // 反过来:开枪数是 0、耗弹数是正数(没开枪却扣了弹)时照样报"一枪也没开出来"
        AssertFailureSays(Consumption(new List<GunnerWireCheck.AmmoSample> { S(0, 1, true, 9, false) }, requireDepletion: false, startAmmo: 10), "一枪也没开出来");
        // "打光"看耗弹数:开枪数到了初始弹药、耗弹数没到(账上还有弹药),不能当成打光
        var firedAllButConsumedLess = new List<GunnerWireCheck.AmmoSample> { S(1, 1, true, 2, false), S(2, 1, true, 2, false), S(3, 2, true, 1, false) };
        AssertFailureSays(Consumption(firedAllButConsumedLess), "没有打光");
        // 反过来:耗弹数到了初始弹药、开枪数没到(不可能的账),耗弹数越过了就是打光了,不再另报"没有打光"
        var consumedAllButFiredLess = new List<GunnerWireCheck.AmmoSample> { S(1, 1, true, 2, false), S(1, 2, true, 1, false), S(1, 3, true, 0, true) };
        Assert.DoesNotContain(Failed(Consumption(consumedAllButFiredLess)), f => f.Contains("没有打光", StringComparison.Ordinal));
    }

    [Fact]
    public void TheWindowLengthIsMeasuredFromTheStepTheFlagActuallyLitNotFromTheDepletionStep()
    {
        // 淡出标志晚了 3 步才亮,摘掉恰好在亮灯后 Fade 步:标志那一项红(晚了),窗口长度那一项不红(从亮灯那一步量起;从打光那一步量就成了 Fade + 3 步,超出容差)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace(fadeSteps: Fade + 3);
        int depleted = FirstIndex(trace, t => t.Consumed == Ammo);
        List<GunnerWireCheck.AmmoSample> lateFlag = trace.Select((t, k) => k < depleted + 3 ? S(t.Fired, t.Consumed, t.Present, t.Ammo, false) : t).ToList();
        AssertFailsOnly(Consumption(lateFlag), "淡出标志");
    }

    [Fact]
    public void SamplesBeforeTheDepletionStepTakeNoPartInTheFadeAndRemovalJudgement()
    {
        // 淡出窗口与摘掉都从打光那一步起往后找:打光之前提前一步亮灯(灯一直亮到摘掉),标志与窗口长度照样过(窗口从打光那一步量起)
        List<GunnerWireCheck.AmmoSample> trace = IdealTrace();
        int depleted = FirstIndex(trace, t => t.Consumed == Ammo);
        GunnerWireCheck.AmmoSample before = trace[depleted - 1];
        AssertAllPass(Consumption(With(trace, depleted - 1, S(before.Fired, before.Consumed, true, before.Ammo, true))));
        // 打光之前的一个空闲采样点里持有物"不在场"(装载之前)不算摘掉:窗口长度、摘掉之后的核对都照常
        List<GunnerWireCheck.AmmoSample> withLeadingGap = IdealTrace();
        withLeadingGap.Insert(0, S(0, 0, false, 0, false));
        AssertAllPass(Consumption(withLeadingGap));
    }

    // ------------------------------------------------------------------ 子弹出身

    private static List<GunnerWireCheck.ShotOrigin> GoodShots(int count, int startAmmo, bool jump, int gun)
    {
        return Enumerable.Range(0, count).Select(i => new GunnerWireCheck.ShotOrigin(jump, gun, 0, i < startAmmo, i < startAmmo)).ToList();
    }

    private static IEnumerable<(bool Ok, string What)> Origins(List<GunnerWireCheck.ShotOrigin> shots, bool jump = false, int gun = GunKinds.Revolver)
    {
        return GunnerWireCheck.CheckOrigins(shots, Ammo, jump, gun, "N");
    }

    [Fact]
    public void BulletsWithTheRightOriginPassEveryOriginCheck()
    {
        AssertAllPass(Origins(GoodShots(5, Ammo, false, GunKinds.Revolver)));
        AssertAllPass(Origins(GoodShots(2, Ammo, true, GunKinds.Auto), jump: true, gun: GunKinds.Auto));       // 弹药还没打光:每颗都带持有物
        AssertAllPass(Origins(GoodShots(Ammo, Ammo, false, GunKinds.Revolver)));                              // 恰好打光:没有"打光之后"的子弹
    }

    [Fact]
    public void NoBulletsMeansThereIsNothingToCheck()
    {
        AssertFailsOnly(Origins(new List<GunnerWireCheck.ShotOrigin>()), "没有子弹可以核对出身");
    }

    private static List<GunnerWireCheck.ShotOrigin> WithShot(List<GunnerWireCheck.ShotOrigin> shots, int index, GunnerWireCheck.ShotOrigin shot)
    {
        var copy = new List<GunnerWireCheck.ShotOrigin>(shots);
        copy[index] = shot;
        return copy;
    }

    [Fact]
    public void EachWrongOriginFieldIsCaughtByItsOwnCheck()
    {
        List<GunnerWireCheck.ShotOrigin> good = GoodShots(5, Ammo, false, GunKinds.Revolver);
        AssertFailsOnly(Origins(WithShot(good, 1, new GunnerWireCheck.ShotOrigin(true, GunKinds.Revolver, 0, true, true))), "跳射标志");
        AssertFailsOnly(Origins(WithShot(good, 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Auto, 0, true, true))), "枪种");
        AssertFailsOnly(Origins(WithShot(good, 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 7, true, true))), "技能号");
        // 跳射场景里放出的子弹标成了地面
        AssertFailsOnly(Origins(GoodShots(3, Ammo, false, GunKinds.Revolver), jump: true), "跳射标志");
    }

    [Fact]
    public void TheHoldingMustRideOnTheFirstBulletsAndMustNotRideOnTheOnesAfterTheAmmoIsGone()
    {
        List<GunnerWireCheck.ShotOrigin> good = GoodShots(5, Ammo, false, GunKinds.Revolver);
        // 弹药还没打光的子弹(序号 < 初始弹药)没带持有物,或带的不是装载时的那个
        AssertFailsOnly(Origins(WithShot(good, 0, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, false, false))), "没有带装载时的持有物");
        AssertFailsOnly(Origins(WithShot(good, Ammo - 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, true, false))), "没有带装载时的持有物");
        // 打光之后的子弹(序号 ≥ 初始弹药)还带着持有物
        AssertFailsOnly(Origins(WithShot(good, Ammo, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, true, true))), "还带着持有物");
        AssertFailsOnly(Origins(WithShot(good, 4, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, true, false))), "还带着持有物");
    }

    [Fact]
    public void BeingTheLoadedHoldingDoesNotExcuseAMissingHolding()
    {
        // "带着持有物"与"带的是装载时那个"是两个独立的条件:只有后者为真(前者假)也不算带着
        List<GunnerWireCheck.ShotOrigin> good = GoodShots(5, Ammo, false, GunKinds.Revolver);
        AssertFailsOnly(Origins(WithShot(good, 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, false, true))), "没有带装载时的持有物");
    }

    [Fact]
    public void OneBulletIsEnoughToJudgeTheOriginAndTheMessagesCountTheOffendingBulletsExactly()
    {
        // 只有 1 颗子弹:照样核对,全对就全过
        AssertAllPass(Origins(GoodShots(1, Ammo, false, GunKinds.Revolver)));
        // 失败信息里的颗数就是出错的子弹数(1 颗与 2 颗各验一遍):下标 0 到 2 是弹药还没打光时放的(带持有物),3 起是打光之后放的
        List<GunnerWireCheck.ShotOrigin> good = GoodShots(6, Ammo, false, GunKinds.Revolver);
        GunnerWireCheck.ShotOrigin wrongJump = new(true, GunKinds.Revolver, 0, true, true);
        AssertFailureSays(Origins(WithShot(good, 1, wrongJump)), "有 1 颗子弹的跳射标志");
        AssertFailureSays(Origins(WithShot(WithShot(good, 1, wrongJump), 2, wrongJump)), "有 2 颗子弹的跳射标志");
        GunnerWireCheck.ShotOrigin wrongGun = new(false, GunKinds.Auto, 0, true, true);
        AssertFailureSays(Origins(WithShot(good, 1, wrongGun)), "有 1 颗子弹的枪种");
        AssertFailureSays(Origins(WithShot(WithShot(good, 1, wrongGun), 2, wrongGun)), "有 2 颗子弹的枪种");
        GunnerWireCheck.ShotOrigin wrongSkill = new(false, GunKinds.Revolver, 7, true, true);
        AssertFailureSays(Origins(WithShot(good, 1, wrongSkill)), "有 1 颗子弹的技能号");
        AssertFailureSays(Origins(WithShot(WithShot(good, 1, wrongSkill), 2, wrongSkill)), "有 2 颗子弹的技能号");
        GunnerWireCheck.ShotOrigin bare = new(false, GunKinds.Revolver, 0, false, false);
        AssertFailureSays(Origins(WithShot(good, 0, bare)), "有 1 颗弹药还没打光时");
        AssertFailureSays(Origins(WithShot(WithShot(good, 0, bare), 1, bare)), "有 2 颗弹药还没打光时");
        GunnerWireCheck.ShotOrigin stray = new(false, GunKinds.Revolver, 0, true, true);
        AssertFailureSays(Origins(WithShot(good, 4, stray)), "有 1 颗打光之后放出的子弹");
        AssertFailureSays(Origins(WithShot(WithShot(good, 3, stray), 4, stray)), "有 2 颗打光之后放出的子弹");
    }

    [Fact]
    public void AWrongGunKindIsCaughtWhetherItIsAboveOrBelowTheExpectedOneAndASkillIdWhetherItIsAboveOrBelowZero()
    {
        // 枪种比场景里的号大(上面已有:期望左轮、子弹标成自动)与比它小(期望自动、子弹标成左轮;期望左轮、子弹没给枪种)都红
        AssertFailsOnly(Origins(WithShot(GoodShots(5, Ammo, false, GunKinds.Auto), 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, 0, true, true)), gun: GunKinds.Auto), "枪种");
        AssertFailsOnly(Origins(WithShot(GoodShots(5, Ammo, false, GunKinds.Revolver), 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Unknown, 0, true, true))), "枪种");
        // 技能号:比 0 大(上面已有)与比 0 小(不可能出现的负数)都不是普攻
        AssertFailsOnly(Origins(WithShot(GoodShots(5, Ammo, false, GunKinds.Revolver), 1, new GunnerWireCheck.ShotOrigin(false, GunKinds.Revolver, -1, true, true))), "技能号");
    }

    // ------------------------------------------------------------------ 成对对照

    private static GunnerWireCheck.Pair P(int baseline, int buffed, bool critical = false) => new(baseline, buffed, critical);

    private static IEnumerable<(bool Ok, string What)> Pairs(GunnerWireCheck.Change expected, params GunnerWireCheck.Pair[] pairs)
    {
        return GunnerWireCheck.CheckPairs(pairs, expected, 2, "N");
    }

    [Fact]
    public void TooFewPairsIsAFailureNoMatterWhatTheExpectationIs()
    {
        foreach (GunnerWireCheck.Change change in new[] { GunnerWireCheck.Change.Unchanged, GunnerWireCheck.Change.Raised, GunnerWireCheck.Change.CritOnly })
        {
            string[] failed = Failed(Pairs(change, P(10, 20, true)));
            Assert.Single(failed);
            Assert.Contains("成对样本不足", failed[0]);
            Assert.Contains("1 对", failed[0]);
            Assert.Single(Failed(Pairs(change)));                                      // 一对也没有
        }
        // 刚好够数就继续往下对账
        AssertAllPass(Pairs(GunnerWireCheck.Change.Unchanged, P(10, 10), P(20, 20)));
        // 最低样本数是 0 时,一对也没有就在第一项之后直接收尾(不去求空集的合计)
        Assert.Empty(Failed(GunnerWireCheck.CheckPairs(new List<GunnerWireCheck.Pair>(), GunnerWireCheck.Change.Raised, 0, "N")));
    }

    [Fact]
    public void AnUnchangedExpectationDemandsBitIdenticalPairs()
    {
        AssertAllPass(Pairs(GunnerWireCheck.Change.Unchanged, P(10, 10), P(20, 20, true), P(30, 30)));
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.Unchanged, P(10, 10), P(20, 21)), "逐位相同");        // 大了 1 点
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.Unchanged, P(10, 10), P(20, 19)), "逐位相同");        // 小了 1 点
    }

    [Fact]
    public void ARaisedExpectationDemandsNoLowerPairsAtLeastOneHigherAndAHigherTotal()
    {
        AssertAllPass(Pairs(GunnerWireCheck.Change.Raised, P(10, 15), P(20, 20)));                       // 一对更大、一对相等
        AssertAllPass(Pairs(GunnerWireCheck.Change.Raised, P(10, 11), P(20, 40)));
        // 全相等:没有更大、合计也不大(只有这两项红)
        Assert.Equal(2, Failed(Pairs(GunnerWireCheck.Change.Raised, P(10, 10), P(20, 20))).Length);
        AssertFails(Pairs(GunnerWireCheck.Change.Raised, P(10, 10), P(20, 20)), "没有一对比基线严格更大");
        AssertFails(Pairs(GunnerWireCheck.Change.Raised, P(10, 10), P(20, 20)), "合计没有大于");
        AssertFails(Pairs(GunnerWireCheck.Change.Raised, P(10, 5), P(20, 40)), "比基线更小");              // 有一对更小(其余更大,合计也大)
        Assert.DoesNotContain(Failed(Pairs(GunnerWireCheck.Change.Raised, P(10, 5), P(20, 40))), f => f.Contains("合计", StringComparison.Ordinal));
        // 有一对更小、有一对更大、合计恰好相等:合计那项单独失败(不能是"大于等于")
        AssertFails(Pairs(GunnerWireCheck.Change.Raised, P(10, 5), P(10, 15)), "合计没有大于");
        // 合计用 64 位累加:大数不溢出
        AssertAllPass(Pairs(GunnerWireCheck.Change.Raised, P(int.MaxValue - 1, int.MaxValue), P(int.MaxValue - 1, int.MaxValue)));
    }

    [Fact]
    public void ACritOnlyExpectationDemandsEqualNonCritPairsNoLowerCritPairsAndAStrictlyHigherCritSample()
    {
        AssertAllPass(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 10), P(20, 20), P(30, 45, true)));
        AssertAllPass(Pairs(GunnerWireCheck.Change.CritOnly, P(30, 45, true), P(40, 45, true)));         // 全是暴击样本
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 11), P(30, 45, true)), "非暴击命中应与基线逐位相同");
        AssertFails(Pairs(GunnerWireCheck.Change.CritOnly, P(30, 29, true), P(40, 60, true)), "暴击命中比基线更小");
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 10), P(20, 20)), "没有暴击样本");
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 10), P(30, 30, true)), "没有一个比基线严格更大");
    }

    [Fact]
    public void ACritOnlyExpectationRejectsANonCritPairThatGotSmallerJustLikeOneThatGotLarger()
    {
        // 非暴击的对要逐位相同:变小与变大都不行(不能只拦变大的)
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 9), P(30, 45, true)), "非暴击命中应与基线逐位相同");
    }

    [Fact]
    public void MorePairsThanTheMinimumStillGetEveryCheck()
    {
        // 样本比最低要求(2 对)多:后面的对账一项不少(不能因为"不是恰好够数"就收尾),每种期望下第三对是坏的都照样红
        AssertFailsOnly(Pairs(GunnerWireCheck.Change.Unchanged, P(10, 10), P(20, 20), P(30, 31)), "逐位相同");
        AssertFails(Pairs(GunnerWireCheck.Change.Raised, P(10, 15), P(20, 20), P(30, 25)), "比基线更小");
        AssertFails(Pairs(GunnerWireCheck.Change.CritOnly, P(10, 10), P(30, 45, true), P(40, 41)), "非暴击命中应与基线逐位相同");
    }

    [Fact]
    public void ARaisedExpectationReportsAllThreeFailuresWhenOnlyLowerPairsExist()
    {
        // 只有变小的对(没有一对更大、合计也变小):三项都要红——"有对不相等"不能当成"有更大的",合计"变小"也不能当成"变了"
        IEnumerable<(bool Ok, string What)> lowerOnly = Pairs(GunnerWireCheck.Change.Raised, P(10, 5), P(20, 15));
        AssertFailureSays(lowerOnly, "比基线更小");
        AssertFailureSays(lowerOnly, "没有一对比基线严格更大");
        AssertFailureSays(lowerOnly, "合计没有大于");
    }

    [Fact]
    public void ACritOnlyExpectationWantsAStrictlyHigherCritSampleNotJustAnyHigherOrDifferentPair()
    {
        // 暴击样本全变小:除了"更小",还要报"没有一个比基线严格更大"
        IEnumerable<(bool Ok, string What)> critsLower = Pairs(GunnerWireCheck.Change.CritOnly, P(30, 29, true), P(40, 39, true));
        AssertFailureSays(critsLower, "暴击命中比基线更小");
        AssertFailureSays(critsLower, "没有一个比基线严格更大");
        // 只有非暴击的对变大、暴击的对都没变:非暴击的变大不能算"暴击命中严格更大"
        IEnumerable<(bool Ok, string What)> nonCritHigher = Pairs(GunnerWireCheck.Change.CritOnly, P(10, 11), P(30, 30, true));
        AssertFailureSays(nonCritHigher, "没有一个比基线严格更大");
        AssertFailureSays(nonCritHigher, "非暴击命中应与基线逐位相同");
    }

    // ------------------------------------------------------------------ 期望表

    private static GunnerWireCheck.Entry E(int stat, BuffValueMode mode, BuffCondition condition, double value) => new(stat, mode, condition, value);

    private static GunnerWireCheck.Change Expect(GunnerWireCheck.HitKind kind, int gun, bool magical, params GunnerWireCheck.Entry[] entries)
    {
        return GunnerWireCheck.ExpectedChange(entries, kind, gun, magical);
    }

    [Fact]
    public void AnEmptyOrUnconsumedOrNonPositiveEntryListChangesNothing()
    {
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false));
            // 没有消费者的属性号(移动速度、命中、吃加和与百分比之外的组合)
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, E(BuffStatIds.CastSpeed, BuffValueMode.Percent, BuffCondition.None, 50)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Sum, BuffCondition.None, 50)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Percent, BuffCondition.None, 50)));
            // 数值不是正数
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 0)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, E(BuffStatIds.PhysicalAttack, BuffValueMode.Sum, BuffCondition.None, -5)));
        }
    }

    [Fact]
    public void PhysicalStatsRaisePhysicalHitsAndMagicalStatsRaiseMagicalHitsOnly()
    {
        foreach (int stat in new[] { BuffStatIds.PhysicalAttack, BuffStatIds.PhysicalAttackPercent })
        {
            BuffValueMode mode = stat == BuffStatIds.PhysicalAttack ? BuffValueMode.Sum : BuffValueMode.Percent;
            Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.GroundBullet, GunKinds.Auto, false, E(stat, mode, BuffCondition.None, 25)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.GroundBullet, GunKinds.Auto, true, E(stat, mode, BuffCondition.None, 25)));
        }
        foreach (int stat in new[] { BuffStatIds.MagicalAttack, BuffStatIds.MagicalAttackPercent })
        {
            BuffValueMode mode = stat == BuffStatIds.MagicalAttack ? BuffValueMode.Sum : BuffValueMode.Percent;
            Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.GroundBullet, GunKinds.Auto, true, E(stat, mode, BuffCondition.None, 25)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.GroundBullet, GunKinds.Auto, false, E(stat, mode, BuffCondition.None, 25)));
        }
        // 倍率格的物理攻击力(模式百分比)也是物理命中才变
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 25)));
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, true, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 25)));
    }

    [Fact]
    public void AJumpShotOnlyEntryRaisesOnlyAirBulletHitsAndARevolverOnlyEntryOnlyTheRevolver()
    {
        GunnerWireCheck.Entry jump = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 25);
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.AirBullet, GunKinds.Auto, false, jump));
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.GroundBullet, GunKinds.Auto, false, jump));
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, jump));

        GunnerWireCheck.Entry revolverCrit = E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.RevolverOnly, 25);
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(kind, GunKinds.Revolver, false, revolverCrit));
            foreach (int gun in new[] { GunKinds.Auto, GunKinds.Musket, GunKinds.HandCannon, GunKinds.Bowgun, GunKinds.Unknown })
            {
                Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, gun, false, revolverCrit));
            }
        }
    }

    [Fact]
    public void ASkillWhitelistEntryNeverAppliesToAnOrdinaryAttack()
    {
        GunnerWireCheck.Entry whitelisted = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 25);
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(kind, GunKinds.Revolver, false, whitelisted));
        }
    }

    [Fact]
    public void ASumModeAttackEntryAppliesRegardlessOfItsConditionButAPercentOneDoesNot()
    {
        // 与 GunnerBuffRules 一致:属性号 0 与 1 的加和模式是既有登记形态,不看条件
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttack, BuffValueMode.Sum, BuffCondition.JumpShotOnly, 8)));
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, true, E(BuffStatIds.MagicalAttack, BuffValueMode.Sum, BuffCondition.SkillWhitelist, 8)));
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 8)));
    }

    [Fact]
    public void ARaisingEntryWinsOverACritOnlyOneAndTheEntriesCombine()
    {
        GunnerWireCheck.Entry crit = E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 10);
        GunnerWireCheck.Entry raise = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 10);
        GunnerWireCheck.Entry raiseJump = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 10);
        Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, crit));
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, crit, raise));
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, raise, crit));
        Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, raiseJump, crit));        // 跳射项在近战里不成立,只剩暴击
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.AirBullet, GunKinds.Auto, false, raiseJump, crit));
    }

    [Fact]
    public void ConditionsHoldExactlyWhereTheRegistrationSaysTheyDo()
    {
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            foreach (int gun in new[] { GunKinds.Revolver, GunKinds.Auto, GunKinds.Musket, GunKinds.HandCannon, GunKinds.Bowgun, GunKinds.Unknown })
            {
                Assert.True(GunnerWireCheck.ConditionHolds(BuffCondition.None, kind, gun));
                Assert.Equal(kind == GunnerWireCheck.HitKind.AirBullet, GunnerWireCheck.ConditionHolds(BuffCondition.JumpShotOnly, kind, gun));
                Assert.Equal(gun == GunKinds.Revolver, GunnerWireCheck.ConditionHolds(BuffCondition.RevolverOnly, kind, gun));
                Assert.False(GunnerWireCheck.ConditionHolds(BuffCondition.SkillWhitelist, kind, gun));
            }
        }
    }

    [Fact]
    public void TheExpectationTableAgreesWithTheRulesFunctionOnWhetherAHitIsTouchedAtAll()
    {
        // 期望表是独立写的(不调用规则函数);这里用规则函数当裁判:每个 (属性号, 取值方式, 条件, 数值, 命中种类, 枪种) 上,
        // "规则函数给出的效果不是中性" 与 "期望表说会变" 必须一致(魔法属性按魔法命中、其余按物理命中问)
        int disagreements = 0;
        int touched = 0;
        foreach (int stat in new[] { BuffStatIds.PhysicalAttack, BuffStatIds.MagicalAttack, BuffStatIds.PhysicalAttackPercent, BuffStatIds.MagicalAttackPercent, BuffStatIds.PhysicalCriticalDamage, BuffStatIds.CastSpeed })
        {
            bool magical = stat == BuffStatIds.MagicalAttack || stat == BuffStatIds.MagicalAttackPercent;
            foreach (BuffValueMode mode in new[] { BuffValueMode.Sum, BuffValueMode.Percent })
            {
                foreach (BuffCondition condition in new[] { BuffCondition.None, BuffCondition.JumpShotOnly, BuffCondition.RevolverOnly, BuffCondition.SkillWhitelist })
                {
                    foreach (double value in new[] { 25.0, 0.0 })
                    {
                        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
                        {
                            foreach (int gun in new[] { GunKinds.Revolver, GunKinds.Auto, GunKinds.Unknown })
                            {
                                var buffs = new HeroBuffs();
                                Timed(buffs, TimedSkillA, stat, mode, condition, value);
                                ShotBuffEffects fx = GunnerBuffRules.Evaluate(buffs, new GunnerShotContext(kind == GunnerWireCheck.HitKind.AirBullet, gun, 0, false, false));
                                bool ruleTouches = !fx.IsNeutral;
                                bool tableTouches = GunnerWireCheck.ExpectedChange(new[] { E(stat, mode, condition, value) }, kind, gun, magical) != GunnerWireCheck.Change.Unchanged;
                                disagreements += ruleTouches == tableTouches ? 0 : 1;
                                touched += ruleTouches ? 1 : 0;
                            }
                        }
                    }
                }
            }
        }
        Assert.Equal(0, disagreements);
        Assert.True(touched > 20, "前提:组合里确实有不少会改动命中的(不是两边都全中性)");
    }

    [Fact]
    public void ACriticalDamageEntryOnlyEverChangesTheCriticalHitsOfAnyKindOfHitMagicalOnesIncluded()
    {
        // 暴击伤害项(属性号 50)对任何命中、物理的或魔法的,都只改暴击的那一击;魔法命中不会因为它而"整体变大"
        GunnerWireCheck.Entry crit = E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 10);
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(kind, GunKinds.Auto, true, crit));
            Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(kind, GunKinds.Auto, false, crit));
        }
    }

    [Fact]
    public void AnEntryValueJustAboveZeroCountsLikeAnyOtherPositiveOneAndZeroOrBelowDoesNot()
    {
        // 数值"是不是正数"的边界两侧:比 0 大一点点、小于 1、恰好 1、大于 1 都算(数值是"整数 × 显示倍率",可以是小数);0 与负数(含小于 -1 与 -1 到 0 之间)都不算
        foreach (double value in new[] { 0.001, 0.5, 1.0, 1.5 })
        {
            Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, value)));
            Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, value)));
        }
        foreach (double value in new[] { 0.0, -0.001, -0.5, -1.0, -1.5 })
        {
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, value)));
            Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, value)));
        }
    }

    [Fact]
    public void AnEntryThatDoesNotCountDoesNotHideTheOnesAfterIt()
    {
        // 登记表是逐项看的:排在前面的一项不算数(没有消费者、数值不是正数)只是跳过它,后面算数的照样算(不是"遇到不算数的就收工")
        GunnerWireCheck.Entry unconsumed = E(BuffStatIds.CastSpeed, BuffValueMode.Percent, BuffCondition.None, 50);
        GunnerWireCheck.Entry zero = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 0);
        GunnerWireCheck.Entry raise = E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 10);
        GunnerWireCheck.Entry crit = E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 10);
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, unconsumed, raise));
        Assert.Equal(GunnerWireCheck.Change.Raised, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, zero, raise));
        Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, unconsumed, crit));
        Assert.Equal(GunnerWireCheck.Change.CritOnly, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, zero, unconsumed, crit));
    }

    [Fact]
    public void ANumberOutsideTheEnumerationIsNeitherTheSumModeNorAnAirBullet()
    {
        // 枚举之外的号(不可能从登记或探测里来)不是任何一个成员:"加和"只认加和这一个成员(才不看条件),"空中子弹"只认空中子弹这一个(不是"不低于它")
        BuffValueMode belowSum = (BuffValueMode)(-1);
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(GunnerWireCheck.HitKind.Melee, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttack, belowSum, BuffCondition.JumpShotOnly, 8)));
        GunnerWireCheck.HitKind aboveAirBullet = (GunnerWireCheck.HitKind)3;
        Assert.False(GunnerWireCheck.ConditionHolds(BuffCondition.JumpShotOnly, aboveAirBullet, GunKinds.Auto));
        Assert.Equal(GunnerWireCheck.Change.Unchanged, Expect(aboveAirBullet, GunKinds.Auto, false, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 8)));
    }

    // ------------------------------------------------------------------ 位置候选

    [Fact]
    public void CandidatesListEveryPositionOnceAndPutTheLastSuccessfulOneFirst()
    {
        foreach (GunnerWireCheck.HitKind kind in Enum.GetValues<GunnerWireCheck.HitKind>())
        {
            var fresh = new GunnerWireCheck.Rig();
            (int Gap, int Wait)[] all = GunnerWireCheck.Candidates(fresh, kind).ToArray();
            Assert.NotEmpty(all);
            Assert.Equal(all.Length, all.Distinct().Count());                          // 每个位置只出现一次
            if (kind != GunnerWireCheck.HitKind.AirBullet)
            {
                Assert.All(all, c => Assert.Equal(0, c.Wait));                         // 近战与地面不用等起跳
            }
            else
            {
                Assert.Contains(all, c => c.Wait > 0);                                 // 空中有"起跳后再等"的位置
                Assert.True(all.Select(c => c.Gap).Distinct().Count() > 1);
            }

            // 记住成功的位置:排最前,总数不变
            (int Gap, int Wait) pick = all[all.Length - 1];
            var remembered = new GunnerWireCheck.Rig();
            remembered.Preferred[kind] = pick;
            (int Gap, int Wait)[] reordered = GunnerWireCheck.Candidates(remembered, kind).ToArray();
            Assert.Equal(pick, reordered[0]);
            Assert.Equal(all.Length, reordered.Length);
            Assert.Equal(all.OrderBy(c => c).ToArray(), reordered.OrderBy(c => c).ToArray());

            // 记住的位置不在表里(不会发生,但不能重复也不能丢)
            var outside = new GunnerWireCheck.Rig();
            outside.Preferred[kind] = (-1, -1);
            (int Gap, int Wait)[] extended = GunnerWireCheck.Candidates(outside, kind).ToArray();
            Assert.Equal((-1, -1), extended[0]);
            Assert.Equal(all.Length + 1, extended.Length);
        }
    }

    [Fact]
    public void PreferredPositionsAreRememberedPerKindOfHit()
    {
        var rig = new GunnerWireCheck.Rig();
        rig.Preferred[GunnerWireCheck.HitKind.Melee] = (1, 2);
        Assert.NotEqual((1, 2), GunnerWireCheck.Candidates(rig, GunnerWireCheck.HitKind.GroundBullet).First());
        Assert.NotEqual((1, 2), GunnerWireCheck.Candidates(rig, GunnerWireCheck.HitKind.AirBullet).First());
    }

    [Fact]
    public void MeleeStandsCloserThanGroundBulletsAndTheAirWaitStaysInsideOneJump()
    {
        var rig = new GunnerWireCheck.Rig();
        (int Gap, int Wait)[] melee = GunnerWireCheck.Candidates(rig, GunnerWireCheck.HitKind.Melee).ToArray();
        (int Gap, int Wait)[] ground = GunnerWireCheck.Candidates(rig, GunnerWireCheck.HitKind.GroundBullet).ToArray();
        (int Gap, int Wait)[] air = GunnerWireCheck.Candidates(rig, GunnerWireCheck.HitKind.AirBullet).ToArray();
        Assert.All(melee.Concat(ground).Concat(air), c => Assert.True(c.Gap > 0, "间距是正数"));
        // 近战要贴身;地面子弹要站在近战够不到的地方(站得太近,近战挥击会先把怪打了,就打不出"地面子弹命中"):两张间距表不能串
        Assert.True(melee.Max(c => c.Gap) < ground.Min(c => c.Gap), "近战的间距都小于地面子弹的间距");
        // 空中:"起跳后再等"的步数落在一跳之内;间距与等待两列不能互换
        Assert.All(air, c => Assert.InRange(c.Wait, 0, GunnerWireCheck.MaxJumpSteps - 1));
    }

    // ------------------------------------------------------------------ 能不能成对

    private static GunnerWireCheck.WireRun Run(GunnerWireCheck.HitKind kind, bool ok = true, bool hit = true, bool consistent = true, HeroProjectile bullet = null,
        int damage = 50, bool critical = false)
    {
        return new GunnerWireCheck.WireRun
        {
            Ok = ok,
            First = new GunnerWireCheck.HitSample { Hit = hit, Kind = kind, Consistent = consistent, Bullet = bullet, Damage = damage, Critical = critical },
        };
    }

    private HeroProjectile Bullet(HeroStrikeInfo strike) => GunnerWireKit.Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), strike), default);

    [Fact]
    public void TwoMeleeRunsCanBePairedOnlyWhenBothAreOkBothHitAsMeleeAndTheirNumbersAddUp()
    {
        const GunnerWireCheck.HitKind melee = GunnerWireCheck.HitKind.Melee;
        Assert.True(GunnerWireCheck.Comparable(Run(melee), Run(melee), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(melee, ok: false), Run(melee), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(melee), Run(melee, ok: false), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(melee, hit: false), Run(melee), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(melee), Run(melee, hit: false), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(GunnerWireCheck.HitKind.GroundBullet), Run(melee), melee));        // 一边命中的是别的种类
        Assert.False(GunnerWireCheck.Comparable(Run(melee), Run(GunnerWireCheck.HitKind.AirBullet), melee));
        Assert.False(GunnerWireCheck.Comparable(Run(melee, consistent: false), Run(melee), melee));                   // 伤害数字与总伤害对不上
        Assert.False(GunnerWireCheck.Comparable(Run(melee), Run(melee, consistent: false), melee));
    }

    [Fact]
    public void TwoBulletRunsCanBePairedOnlyWhenTheHittingBulletsCarryTheSameAttackInfo()
    {
        const GunnerWireCheck.HitKind air = GunnerWireCheck.HitKind.AirBullet;
        HeroProjectile physicalA = Bullet(Physical());
        HeroProjectile physicalB = Bullet(Physical());
        Assert.True(GunnerWireCheck.Comparable(Run(air, bullet: physicalA), Run(air, bullet: physicalB), air));
        Assert.False(GunnerWireCheck.Comparable(Run(air), Run(air, bullet: physicalB), air));                                   // 子弹读不到
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: physicalA), Run(air), air));
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: physicalA), Run(air, bullet: Bullet(Magical())), air));        // 攻击类别不同
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: Bullet(new HeroStrikeInfo(10, 0, false, source: Physical().Input))),
            Run(air, bullet: Bullet(new HeroStrikeInfo(20, 0, false, source: Physical().Input))), air));                         // [damage bonus] 不同
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, 100, 0, source: Physical().Input))),
            Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, 200, 0, source: Physical().Input))), air));                  // 技能的攻击力百分比不同
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, 100, 5, source: Physical().Input))),
            Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, 100, 9, source: Physical().Input))), air));                  // 技能的固定值不同
        Assert.False(GunnerWireCheck.Comparable(Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, magical: false, source: Physical().Input))),
            Run(air, bullet: Bullet(new HeroStrikeInfo(0, 0, false, magical: true, source: Physical().Input))), air));           // [attack type] 标志不同(公式输入相同)
    }

    // ---- M4W-F1(补修一):能不能成对的判据同样两侧都要有会变红的样例(命中种类偏小 / 偏大、每个字段两个方向)。

    [Fact]
    public void ARunThatHitAsAKindBelowTheExpectedOneCannotBePairedJustLikeOneAboveIt()
    {
        // 命中的种类比要比的这一类小(近战 < 地面子弹 < 空中子弹):与比它大的一样不能成对;有增益与基线两边各验一遍。两边都带着读得到的同一种子弹,别的条件都满足,所以只有"种类"这一项在起作用
        HeroProjectile bulletA = Bullet(Physical());
        HeroProjectile bulletB = Bullet(Physical());
        foreach (GunnerWireCheck.HitKind expected in new[] { GunnerWireCheck.HitKind.GroundBullet, GunnerWireCheck.HitKind.AirBullet })
        {
            Assert.True(GunnerWireCheck.Comparable(Run(expected, bullet: bulletA), Run(expected, bullet: bulletB), expected));       // 对照:两边都是这一类就能成对
            foreach (GunnerWireCheck.HitKind lower in Enum.GetValues<GunnerWireCheck.HitKind>().Where(k => k < expected))
            {
                Assert.False(GunnerWireCheck.Comparable(Run(lower, bullet: bulletA), Run(expected, bullet: bulletB), expected));      // 有增益那一边命中的种类偏小
                Assert.False(GunnerWireCheck.Comparable(Run(expected, bullet: bulletA), Run(lower, bullet: bulletB), expected));      // 基线那一边偏小
            }
            foreach (GunnerWireCheck.HitKind higher in Enum.GetValues<GunnerWireCheck.HitKind>().Where(k => k > expected))
            {
                Assert.False(GunnerWireCheck.Comparable(Run(higher, bullet: bulletA), Run(expected, bullet: bulletB), expected));     // 偏大(只有"地面子弹"这一类有更大的:空中子弹)
                Assert.False(GunnerWireCheck.Comparable(Run(expected, bullet: bulletA), Run(higher, bullet: bulletB), expected));
            }
        }
    }

    [Fact]
    public void BulletRunsWhoseAttackInfoDiffersCannotBePairedWhicheverSideHoldsTheLargerValue()
    {
        // 每个参与比较的字段(攻击类别、[damage bonus]、技能的攻击力百分比、技能的固定值)在两个方向上都不能成对:有增益那边较大与较小各验一遍
        const GunnerWireCheck.HitKind air = GunnerWireCheck.HitKind.AirBullet;
        bool Paired(HeroStrikeInfo a, HeroStrikeInfo b) => GunnerWireCheck.Comparable(Run(air, bullet: Bullet(a)), Run(air, bullet: Bullet(b)), air);
        HitInput source = Physical().Input;
        foreach ((int x, int y) in new[] { (10, 20), (20, 10) })
        {
            Assert.False(Paired(new HeroStrikeInfo(x, 0, false, source: source), new HeroStrikeInfo(y, 0, false, source: source)));                      // [damage bonus]
            Assert.False(Paired(new HeroStrikeInfo(0, 0, false, x, 0, source: source), new HeroStrikeInfo(0, 0, false, y, 0, source: source)));          // 技能的攻击力百分比
            Assert.False(Paired(new HeroStrikeInfo(0, 0, false, 100, x, source: source), new HeroStrikeInfo(0, 0, false, 100, y, source: source)));      // 技能的固定值
        }
        Assert.False(Paired(Physical(), Magical()));                                                                                                       // 攻击类别(公式输入里的 Kind)
        Assert.False(Paired(Magical(), Physical()));
        Assert.False(Paired(new HeroStrikeInfo(0, 0, false, magical: false, source: source), new HeroStrikeInfo(0, 0, false, magical: true, source: source)));   // [attack type] 标志
        Assert.False(Paired(new HeroStrikeInfo(0, 0, false, magical: true, source: source), new HeroStrikeInfo(0, 0, false, magical: false, source: source)));
        // 对照:每个字段两边相同就能成对
        Assert.True(Paired(new HeroStrikeInfo(10, 0, false, 100, 5, source: source), new HeroStrikeInfo(10, 0, false, 100, 5, source: source)));
    }

    [Fact]
    public void AKindBelowTheDeclaredOnesIsTakenForNeitherMeleeNorAGroundBullet()
    {
        // 枚举之外(比近战还小)的号:不是近战,也不是地面子弹——候选拿不到那两类"不用等起跳"的表,能不能成对也不会走近战"不看子弹"的捷径
        GunnerWireCheck.HitKind below = (GunnerWireCheck.HitKind)(-1);
        Assert.Contains(GunnerWireCheck.Candidates(new GunnerWireCheck.Rig(), below), c => c.Wait > 0);
        Assert.False(GunnerWireCheck.Comparable(Run(below, bullet: Bullet(Physical())), Run(below, bullet: Bullet(Magical())), below));
    }

    // ------------------------------------------------------------------ 子弹间谍

    [Fact]
    public void TheBulletSpyRecordsEveryReleasedBulletInOrderAndDoesNotChangeTheSession()
    {
        // 同一个世界、同一套输入跑两个会话,一个包了间谍:逐步的伤害、开枪数与主角位置完全一样;间谍记下的子弹数 = 开枪数,出身都是跳射
        RoomCombatSession plain = _worlds.Session(MaleJob, 0, 420);
        RoomCombatSession spied = _worlds.Session(MaleJob, 0, 420);
        var spy = new GunnerWireCheck.BulletSpy(spied);
        foreach (RoomCombatSession s in new[] { plain, spied })
        {
            s.Update(10, 0, 0, false, true);                                           // 起跳
        }
        for (int step = 0; step < 150; step++)
        {
            bool air = plain.Hero.Z > 0;
            Assert.Equal(air, spied.Hero.Z > 0);
            plain.Update(10, 0, 0, air, false);
            spied.Update(10, 0, 0, air, false);
            Assert.Equal((plain.TotalDamage, plain.HeroShotsFired, plain.Hero.X, plain.Hero.Y, plain.Hero.Z), (spied.TotalDamage, spied.HeroShotsFired, spied.Hero.X, spied.Hero.Y, spied.Hero.Z));
        }
        Assert.True(spied.HeroShotsFired > 0, "前提:空中按住攻击键确实开了枪");
        Assert.Equal(spied.HeroShotsFired, spy.Shots.Count);
        Assert.All(spy.Shots, b => Assert.True(b.Origin.IsJumpShot));
        Assert.Same(spy, spied.AirShotAim);
        Assert.Same(spy, spied.GroundShotAim);
    }

    [Fact]
    public void TheBulletSpyAlsoRecordsGroundBulletsWithAGroundOrigin()
    {
        RoomCombatSession s = _worlds.Session(MaleJob, 0, 420);
        var spy = new GunnerWireCheck.BulletSpy(s);
        for (int step = 0; step < 400; step++)
        {
            s.SkillsHeld = SkillKeys.Attack;
            s.Update(10, 0, 0, step == 0, false);
        }
        s.SkillsHeld = SkillKeys.None;
        Assert.True(s.HeroShotsFired > 0, "前提:地面按住攻击键确实开了枪");
        Assert.Equal(s.HeroShotsFired, spy.Shots.Count);
        Assert.All(spy.Shots, b => Assert.False(b.Origin.IsJumpShot));
    }

    /// <summary>"原来的瞄准":每个答案都由实参算出来,所以间谍转交时改了实参、问错了口子、没转交回调,都看得出来。</summary>
    private sealed class EchoAim : IGroundShotAim, IAirShotAim
    {
        public List<HeroProjectile> GroundShots { get; } = new();
        public List<HeroProjectile> AirShots { get; } = new();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
            => new(finisher ? GroundStance.Down : GroundStance.Up, dirX * 10 + 1, dirY * 10 + 2);

        void IGroundShotAim.AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot) => GroundShots.Add(shot);

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release) => release.Number + 0.25;

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release) => release.Hand + 0.5;

        void IAirShotAim.AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot) => AirShots.Add(shot);
    }

    [Fact]
    public void TheBulletSpyPassesEveryQuestionAndEveryFiringCallbackOnToTheAimItWrappedAndAnswersWithItsAnswers()
    {
        // 间谍只是旁观:被它包住的原来的瞄准照样被问到、照样收到每一次开火后回调,答案原样交回。
        // 缺省的瞄准对实参不敏感(答案恒定),看不出转交有没有错,所以这里换一个"答案由实参算出来"的瞄准再包。
        RoomCombatSession s = _worlds.Session(MaleJob, 0, 420);
        var inner = new EchoAim();
        s.GroundShotAim = inner;
        s.AirShotAim = inner;
        var spy = new GunnerWireCheck.BulletSpy(s);

        // 选姿势:实参原样交下去、答案原样交回来(连发与终结弹各一遍:终结弹标志不能被改)
        GroundStanceChoice burst = spy.ChooseStance(s.Hero, 3, -2, false);
        Assert.Equal((GroundStance.Up, 31, -18), (burst.Stance, burst.YawCorrection, burst.PitchCorrection));
        GroundStanceChoice finisher = spy.ChooseStance(s.Hero, 3, -2, true);
        Assert.Equal((GroundStance.Down, 31, -18), (finisher.Stance, finisher.YawCorrection, finisher.PitchCorrection));

        // 空中的两个修正:各问各的口子(俯仰问俯仰、偏航问偏航)
        var air = new AirShotRelease(2, 7, 3, 1.5, -2.5, 3.5);
        Assert.Equal(7.25, spy.PitchCorrectionDegrees(s.Hero, air));
        Assert.Equal(2.5, spy.YawCorrectionDegrees(s.Hero, air));

        // 开火后回调:间谍记下,同时把同一颗子弹转交给原来的瞄准
        HeroProjectile groundShot = Bullet(Physical());
        HeroProjectile airShot = Bullet(Physical());
        ((IGroundShotAim)spy).AfterFire(s.Hero, new GroundShotRelease(GroundShotStep.Burst, GroundStance.Up, 4, 2, 5, 6), groundShot);
        ((IAirShotAim)spy).AfterFire(s.Hero, air, airShot);
        Assert.Equal(new[] { groundShot, airShot }, spy.Shots.ToArray());
        Assert.Equal(new[] { groundShot }, inner.GroundShots.ToArray());
        Assert.Equal(new[] { airShot }, inner.AirShots.ToArray());
    }

    // ------------------------------------------------------------------ 小零件

    [Fact]
    public void TheTerminalWordsAreTheAgreedOnes()
    {
        Assert.Equal("变", GunnerWireCheck.ChangeWord(true));
        Assert.Equal("不变", GunnerWireCheck.ChangeWord(false));
        Assert.Equal("近战命中", GunnerWireCheck.KindName(GunnerWireCheck.HitKind.Melee));
        Assert.Equal("地面子弹命中", GunnerWireCheck.KindName(GunnerWireCheck.HitKind.GroundBullet));
        Assert.Equal("空中跳射命中", GunnerWireCheck.KindName(GunnerWireCheck.HitKind.AirBullet));
    }
}
