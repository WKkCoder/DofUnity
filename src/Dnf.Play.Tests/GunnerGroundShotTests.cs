using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M3a:地面普攻 5 步链的纯数据与纯函数——<see cref="GroundShotPlan"/>(方案的校验与派生值)、<see cref="GunnerGroundShot.MuzzleOffset"/>(出生点,E-517 第 (5) 条的公开常量表)
/// 与 <see cref="GunnerGroundShot.PlanFor"/>(按枪资料表一行、性别与攻速属性 S 算方案,单精度浮点 + 向零截断)。
/// 枪资料表的行是编的(十个整数是随手的小数,看得出"取的是哪一个下标");期望值全靠手算,算法写在每个用例旁边。
/// </summary>
public class GunnerGroundShotTests
{
    // ------------------------------------------------------------------ 方案的校验与派生值

    [Fact]
    public void ThePlanKeepsEveryParameterAsGiven()
    {
        var plan = new GroundShotPlan(6, 44, 66, 1300, 700);

        Assert.Equal((6, 44, 66, 1300, 700), (plan.BurstLength, plan.DelayMs, plan.GapMs, plan.SwingPermille, plan.ReloadPermille));
        Assert.Equal(1.3, plan.SwingSpeed, 12);
        Assert.Equal(0.7, plan.ReloadSpeed, 12);
    }

    [Theory]
    [InlineData(-1, 0, 1, 1, "delayMs")]
    [InlineData(0, -1, 1, 1, "gapMs")]
    [InlineData(0, 0, 0, 1, "swingPermille")]
    [InlineData(0, 0, -5, 1, "swingPermille")]
    [InlineData(0, 0, 1, 0, "reloadPermille")]
    [InlineData(0, 0, 1, -5, "reloadPermille")]
    public void ThePlanRejectsAnOutOfRangeParameterByName(int delay, int gap, int swing, int reload, string parameter)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new GroundShotPlan(5, delay, gap, swing, reload));

        Assert.Equal(parameter, e.ParamName);
    }

    [Fact]
    public void ThePlanAcceptsTheSmallestLegalParametersAndAnyBurstLength()
    {
        var edge = new GroundShotPlan(int.MinValue, 0, 0, 1, 1);
        var big = new GroundShotPlan(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);

        Assert.Equal((0L, 1), (edge.ReadyMs, edge.NormalShots));
        Assert.Equal(2L * int.MaxValue, big.ReadyMs);
    }

    [Theory]
    [InlineData(int.MinValue, 1)]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(9, 7)]
    [InlineData(int.MaxValue, int.MaxValue - 2)]
    public void TheNormalShotsOfABurstAreTheBurstLengthMinusTwoAndAtLeastOne(int burstLength, int shots)
    {
        Assert.Equal(shots, new GroundShotPlan(burstLength, 0, 0, 1, 1).NormalShots);
    }

    [Fact]
    public void TheReadyTimeIsTheDelayPlusTheGap()
    {
        Assert.Equal(110L, new GroundShotPlan(5, 44, 66, 1000, 1000).ReadyMs);
        Assert.Equal(44L, new GroundShotPlan(5, 44, 0, 1000, 1000).ReadyMs);
        Assert.Equal(66L, new GroundShotPlan(5, 0, 66, 1000, 1000).ReadyMs);
    }

    [Theory]
    // tEnd = tB + max(250000 ÷ 换弹速度(整数除法), 125);tB = 44 + 66 = 110
    [InlineData(1, 110 + 250000)]
    [InlineData(800, 110 + 312)]            // 250000 ÷ 800 = 312.5 → 312(整数除法,不是 313)
    [InlineData(1000, 110 + 250)]
    [InlineData(1999, 110 + 125)]           // 250000 ÷ 1999 = 125.06 → 125,正好压在下限上
    [InlineData(2000, 110 + 125)]
    [InlineData(2001, 110 + 125)]           // 124.9 → 124,低于下限,取 125
    [InlineData(3000, 110 + 125)]           // 83 → 下限 125
    public void TheEndOfABurstStepIsTheReadyTimePlusTheReloadScaledTailWithAFloor(int reloadPermille, int expected)
    {
        Assert.Equal((long)expected, new GroundShotPlan(5, 44, 66, 1000, reloadPermille).BurstEndMs);
    }

    [Theory]
    // tEnd = tB + 100000 ÷ 换弹速度(整数除法);tB = 110
    [InlineData(1, 110 + 100000)]
    [InlineData(7, 110 + 14285)]            // 14285.7 → 14285
    [InlineData(300, 110 + 333)]            // 333.3 → 333
    [InlineData(800, 110 + 125)]            // 整除
    [InlineData(1000, 110 + 100)]
    [InlineData(3000, 110 + 33)]            // 下限 125 只管步 1,终结弹没有下限
    public void TheEndOfTheFinisherStepIsTheReadyTimePlusTheReloadScaledTailWithoutAFloor(int reloadPermille, int expected)
    {
        Assert.Equal((long)expected, new GroundShotPlan(5, 44, 66, 1000, reloadPermille).FinisherEndMs);
    }

    [Theory]
    // 连发长度 5:计数器 ≥ 4 是末发(第 1 发普通发的 tB 里计数器是 2,第 3 发是 4)
    [InlineData(5, 1, false)]
    [InlineData(5, 2, false)]
    [InlineData(5, 3, false)]
    [InlineData(5, 4, true)]
    [InlineData(5, 5, true)]
    [InlineData(5, 100, true)]
    // 连发长度 2、3:第一发(计数器 2)就是末发
    [InlineData(2, 2, true)]
    [InlineData(3, 1, false)]
    [InlineData(3, 2, true)]
    // 连发长度 4:第二发(计数器 3)才是末发
    [InlineData(4, 2, false)]
    [InlineData(4, 3, true)]
    // 极端值:不溢出
    [InlineData(int.MinValue, 0, true)]
    [InlineData(int.MaxValue, int.MaxValue - 2, false)]
    [InlineData(int.MaxValue, int.MaxValue - 1, true)]
    public void TheLastShotFlagIsTheCounterAtLeastTheBurstLengthMinusOne(int burstLength, int counter, bool last)
    {
        Assert.Equal(last, new GroundShotPlan(burstLength, 0, 0, 1, 1).IsLastBurstShot(counter));
    }

    [Fact]
    public void ABurstOfNNormalShotsReachesTheLastFlagOnTheNthBurstEntry()
    {
        // 计数器:挥击 1 进入是 1,第 k 发普通发进入是 k + 1;末发判定落在第 NormalShots 发上
        for (int burstLength = 1; burstLength <= 12; burstLength++)
        {
            var plan = new GroundShotPlan(burstLength, 0, 0, 1, 1);
            int firstLast = 0;
            for (int k = 1; k <= 20; k++)
            {
                if (plan.IsLastBurstShot(k + 1))
                {
                    firstLast = k;
                    break;
                }
            }
            Assert.Equal(plan.NormalShots, firstLast);
        }
    }

    // ------------------------------------------------------------------ 出生点(E-517 第 (5) 条的公开常量表)

    [Theory]
    // 性别 × 姿势:(x 前向, y 深度, z 高度);终结弹再加 (bx, bz):男上 (38, −7)、男下 (34, −5)、女上 (46, −6)、女下 (46, −5)
    [InlineData(false, false, false, 47.0, 0.0, 119.0)]
    [InlineData(false, false, true, 85.0, 0.0, 112.0)]      // 47 + 38、119 − 7
    [InlineData(false, true, false, 44.0, 0.0, 90.0)]
    [InlineData(false, true, true, 78.0, 0.0, 85.0)]        // 44 + 34、90 − 5
    [InlineData(true, false, false, 45.0, 0.0, 104.0)]
    [InlineData(true, false, true, 91.0, 0.0, 98.0)]        // 45 + 46、104 − 6
    [InlineData(true, true, false, 41.0, 0.0, 79.0)]
    [InlineData(true, true, true, 87.0, 0.0, 74.0)]         // 41 + 46、79 − 5
    public void TheMuzzleOffsetIsTheGenderByStanceTableAndTheFinisherAddsItsOwnOffset(bool female, bool down, bool finisher, double forward, double depth, double height)
    {
        GunnerGroundShot.MuzzleOffset(female, down, finisher, false, out double dx, out double dy, out double dz);
        Assert.Equal((forward, depth, height), (dx, dy, dz));

        // 朝左:x 镜像,y 与 z 不变
        GunnerGroundShot.MuzzleOffset(female, down, finisher, true, out double lx, out double ly, out double lz);
        Assert.Equal((-forward, depth, height), (lx, ly, lz));
    }

    // ------------------------------------------------------------------ 节奏方案

    /// <summary>编的一行:[0]、[3]、[4]、[5]、[9] 是地面连发读的;[1]、[2]、[6]、[7]、[8] 填随手的素数(<paramref name="filler"/> 换一批),方案不得受它们影响。</summary>
    private static GunInfoRow Row(int burst, int delay, int gap, int reload, int swing, int filler = 0)
    {
        int[] ints = { burst, 3 + filler, 5 + filler, delay, gap, reload, 7 + filler, 11 + filler, 13 + filler, swing };
        return new GunInfoRow(2, ints, new[] { "u", "d", "j", "sa", "sb", "h", "hh" });
    }

    private static readonly GunnerRates Female = new GunnerRates(0.75, 1.25);

    [Theory]
    // 行 (连发 6、tA 44、间隔 66、换弹基数 700、挥击基数 1300),倍率 = 1000.0f ÷ S;
    //   男性 S = 1000:倍率 1.0 → tA 44、间隔 66;挥击 = 1300 × 1.0 = 1300;换弹 = 700 × 1.0 = 700
    [InlineData(false, 1000, 44, 66, 1300, 700)]
    //   S = 2000:倍率 0.5 → 22、33;速度倍数 2.0 → 挥击 2600、换弹 1400
    [InlineData(false, 2000, 22, 33, 2600, 1400)]
    //   S = 500:倍率 2.0 → 88、132;速度倍数 0.5 → 650、350
    [InlineData(false, 500, 88, 132, 650, 350)]
    //   S = 1250:倍率 0.8 → 44 × 0.8 = 35.2 → 35、66 × 0.8 = 52.8 → 52(向零截断,不是四舍五入);速度倍数 1.25 → 1625、875
    [InlineData(false, 1250, 35, 52, 1625, 875)]
    //   女性(延迟系数 0.75、挥击系数 1.25)S = 1000:倍率 1.0 × 0.75 → 44 × 0.75 = 33、66 × 0.75 = 49.5 → 49;挥击 1300 × 1.0 × 1.25 = 1625;换弹不乘性别系数 = 700
    [InlineData(true, 1000, 33, 49, 1625, 700)]
    //   女性 S = 2000:倍率 0.5 × 0.75 = 0.375 → 16.5 → 16、24.75 → 24;挥击 1300 × 2.0 × 1.25 = 3250;换弹 1400
    [InlineData(true, 2000, 16, 24, 3250, 1400)]
    //   女性 S = 1250:倍率 0.8 × 0.75 = 0.6 → 26.4 → 26、39.6 → 39;挥击 1300 × 1.25 × 1.25 = 2031.25 → 2031;换弹 875
    [InlineData(true, 1250, 26, 39, 2031, 875)]
    //   速度倍数 = S × 0.001f(float32):S = 390 → 0.39000002,挥击 1300 × 0.39000002 = 507.00003 → 507、换弹 273.0 → 273
    //   (写成 S ÷ 1000.0f 得 0.38999999,挥击 506.99997 → 506);倍率 1000.0f ÷ 390 = 2.5641026:44 × 它 = 112.82 → 112、66 × 它 = 169.23 → 169
    [InlineData(false, 390, 112, 169, 507, 273)]
    //   S = 1050:倍率 0.95238096 → 41.9 → 41、62.86 → 62;速度倍数 1.0500001:挥击 1365.0001 → 1365、换弹 735.00006 → 735(÷ 1000.0f 的写法得 1364.9999 → 1364、734.99994 → 734)
    [InlineData(false, 1050, 41, 62, 1365, 735)]
    //   女性 S = 304:倍率 3.2894738 × 0.75 = 2.4671054 → 108.55 → 108、162.83 → 162;速度倍数 0.30400002:挥击 395.2 × 1.25 = 494.0 → 494、换弹 212.8 → 212(÷ 1000.0f 的写法得 493.99997 → 493)
    [InlineData(true, 304, 108, 162, 494, 212)]
    public void ThePlanScalesTheTimesByTheInverseOfSAndTheSpeedsBySAndTruncates(bool female, int s, int tA, int gap, int swing, int reload)
    {
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300), female, s, Female);

        Assert.NotNull(plan);
        Assert.Equal((6, tA, gap, swing, reload), (plan.BurstLength, plan.DelayMs, plan.GapMs, plan.SwingPermille, plan.ReloadPermille));
    }

    [Fact]
    public void TheTimesAreComputedInSinglePrecisionSoAnExactQuotientCanTruncateOneLower()
    {
        // 1000.0f ÷ 720 在单精度里是 1.3888888(比真值 25/18 略小),90 × 它 = 124.999995 → 截断成 124;
        // 用双精度算 90 × 1000 ÷ 720 恰好是 125。间隔 66 × 1.3888888 = 91.67 → 91
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 90, 66, 700, 1300), false, 720, GunnerRates.Neutral);

        Assert.Equal((124, 91), (plan.DelayMs, plan.GapMs));
    }

    [Fact]
    public void TheSpeedsNeverDropBelowOneEvenWhenTheProductTruncatesToZero()
    {
        // S = 1:速度倍数 0.001;换弹 800 × 0.001 = 0.8 → 0 → 取 1;挥击 600 × 0.001 = 0.6 → 0 → 取 1
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 44, 66, 800, 600), false, 1, GunnerRates.Neutral);

        Assert.Equal((1, 1), (plan.SwingPermille, plan.ReloadPermille));
        // S = 1 时倍率 1000:44 × 1000 = 44000、66 × 1000 = 66000
        Assert.Equal((44000, 66000), (plan.DelayMs, plan.GapMs));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void AnAttackSpeedBelowOneCountsAsOne(int s)
    {
        GroundShotPlan reference = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300), false, 1, GunnerRates.Neutral);
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300), false, s, GunnerRates.Neutral);

        Assert.Equal((reference.BurstLength, reference.DelayMs, reference.GapMs, reference.SwingPermille, reference.ReloadPermille),
            (plan.BurstLength, plan.DelayMs, plan.GapMs, plan.SwingPermille, plan.ReloadPermille));
    }

    [Fact]
    public void AProductBeyondTheIntegerRangeIsClampedInsteadOfWrapping()
    {
        // S = 1:倍率 1000,int.MaxValue × 1000 远超 int:夹在 int.MaxValue;挥击基数 int.MaxValue × 0.001 仍在范围内
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, int.MaxValue, int.MaxValue, 700, 1300), false, 1, GunnerRates.Neutral);

        Assert.Equal((int.MaxValue, int.MaxValue), (plan.DelayMs, plan.GapMs));
        // 速度的乘积也夹住:基数 int.MaxValue、S = 2000 → 速度倍数 2.0,乘积 4.29e9 > int.MaxValue
        GroundShotPlan fast = GunnerGroundShot.PlanFor(Row(6, 44, 66, int.MaxValue, int.MaxValue), false, 2000, GunnerRates.Neutral);

        Assert.Equal((int.MaxValue, int.MaxValue), (fast.SwingPermille, fast.ReloadPermille));
    }

    [Fact]
    public void ANegativeSpeedBaseTruncatesToANonPositiveNumberAndFallsBackToOne()
    {
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 44, 66, -700, -1300), false, 1000, GunnerRates.Neutral);

        Assert.Equal((1, 1), (plan.SwingPermille, plan.ReloadPermille));
    }

    [Fact]
    public void ThePlanWithoutTheRatesTableUsesNeutralFemaleCoefficients()
    {
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300), true, 1000, null);

        Assert.Equal((6, 44, 66, 1300, 700), (plan.BurstLength, plan.DelayMs, plan.GapMs, plan.SwingPermille, plan.ReloadPermille));
    }

    [Fact]
    public void TheMaleIgnoresTheFemaleCoefficients()
    {
        GroundShotPlan male = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300), false, 1000, Female);

        Assert.Equal((44, 66, 1300), (male.DelayMs, male.GapMs, male.SwingPermille));
    }

    [Fact]
    public void OnlyTheFiveGroundIntegersMatterAndTheOthersCanBeAnything()
    {
        GroundShotPlan a = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300, filler: 0), false, 1250, GunnerRates.Neutral);
        GroundShotPlan b = GunnerGroundShot.PlanFor(Row(6, 44, 66, 700, 1300, filler: 5000), false, 1250, GunnerRates.Neutral);

        Assert.Equal((a.BurstLength, a.DelayMs, a.GapMs, a.SwingPermille, a.ReloadPermille), (b.BurstLength, b.DelayMs, b.GapMs, b.SwingPermille, b.ReloadPermille));
    }

    [Fact]
    public void EachOfTheFiveGroundIntegersLandsInItsOwnField()
    {
        // 五个整数互不相同、各自只影响一个字段:burst 7、delay 20、gap 30、reload 400、swing 600,S = 1000(倍率 1.0)
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(7, 20, 30, 400, 600), false, 1000, GunnerRates.Neutral);

        Assert.Equal((7, 20, 30, 600, 400), (plan.BurstLength, plan.DelayMs, plan.GapMs, plan.SwingPermille, plan.ReloadPermille));
    }

    [Fact]
    public void AMissingRowOrAShortIntegerBlockMeansTheGunDoesNotShoot()
    {
        Assert.Null(GunnerGroundShot.PlanFor(null, false, 1000, GunnerRates.Neutral));
        // 五个读到的下标是 0、3、4、5、9:整数块不足十个就读不到 [9],一律 null
        for (int n = 0; n < 10; n++)
        {
            var row = new GunInfoRow(2, Enumerable.Range(0, n).Select(i => 10 + i).ToArray(), null);
            Assert.Null(GunnerGroundShot.PlanFor(row, false, 1000, GunnerRates.Neutral));
        }
        Assert.NotNull(GunnerGroundShot.PlanFor(new GunInfoRow(2, Enumerable.Range(0, 10).Select(i => 10 + i).ToArray(), null), false, 1000, GunnerRates.Neutral));
    }

    [Theory]
    [InlineData(-1, 66)]
    [InlineData(44, -1)]
    public void ANegativeDelayOrGapMeansTheGunDoesNotShoot(int delay, int gap)
    {
        Assert.Null(GunnerGroundShot.PlanFor(Row(6, delay, gap, 700, 1300), false, 1000, GunnerRates.Neutral));
    }

    [Fact]
    public void AZeroDelayAndGapAreLegal()
    {
        GroundShotPlan plan = GunnerGroundShot.PlanFor(Row(6, 0, 0, 700, 1300), false, 1000, GunnerRates.Neutral);

        Assert.NotNull(plan);
        Assert.Equal((0, 0), (plan.DelayMs, plan.GapMs));
    }
}
