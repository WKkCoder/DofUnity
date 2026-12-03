using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 枪手跳射的两个纯函数(G-2b,<see cref="GunnerJumpShot"/>):子弹出生点的偏移(按性别与手,台账 E-517 第 (5) 条)与空中开枪序列的节奏方案(按枪资料表一行、性别、攻速倍率与女性系数,第 (2)(6) 条)。
/// 期望值全是手算的字面数;枪资料表的整数是合成的(<see cref="GunShots"/> 的节奏表),女性系数用二进制能精确表示的 0.75 与 1.25。
/// </summary>
public class GunnerJumpShotTests
{
    // ------------------------------------------------------------------ 枪口偏移

    [Theory]
    // 男性:右手(相位 1)= (30 + 7, 0 + 4, 83 + 7 + 4);左手(相位 2)= (30, 0 − 4, 83 − 4)
    [InlineData(false, 1, false, 37.0, 4.0, 94.0)]
    [InlineData(false, 2, false, 30.0, -4.0, 79.0)]
    [InlineData(false, 1, true, -37.0, 4.0, 94.0)]                  // 面朝左:只有 x 镜像,深度与高度不变
    [InlineData(false, 2, true, -30.0, -4.0, 79.0)]
    // 女性:两只手一样 = (38 + 0, 0, 67 + 0)
    [InlineData(true, 1, false, 38.0, 0.0, 67.0)]
    [InlineData(true, 2, false, 38.0, 0.0, 67.0)]
    [InlineData(true, 1, true, -38.0, 0.0, 67.0)]
    [InlineData(true, 2, true, -38.0, 0.0, 67.0)]
    // 手号不是 1 的都按左手(相位 2)
    [InlineData(false, 0, false, 30.0, -4.0, 79.0)]
    [InlineData(false, 3, false, 30.0, -4.0, 79.0)]
    [InlineData(true, 0, false, 38.0, 0.0, 67.0)]
    public void TheMuzzleOffsetFollowsGenderHandAndFacing(bool female, int hand, bool facingLeft, double x, double y, double z)
    {
        GunnerJumpShot.MuzzleOffset(female, hand, facingLeft, out double dx, out double dy, out double dz);

        Assert.Equal(x, dx, 9);
        Assert.Equal(y, dy, 9);
        Assert.Equal(z, dz, 9);
    }

    [Fact]
    public void TheMuzzleConstantsAreTheLedgerTableNotTheGunTable()
    {
        // 出生点常量是客户端常量表里的数(E-517 公开登记),不随枪种变、也不是枪资料表里的整数;这里把每一项各钉一次
        Assert.Equal((30.0, 0.0, 83.0), (GunnerJumpShot.MaleForward, GunnerJumpShot.MaleDepth, GunnerJumpShot.MaleHeight));
        Assert.Equal((38.0, 0.0, 67.0), (GunnerJumpShot.FemaleForward, GunnerJumpShot.FemaleDepth, GunnerJumpShot.FemaleHeight));
        Assert.Equal((7.0, 7.0), (GunnerJumpShot.MalePhase1Forward, GunnerJumpShot.MalePhase1Height));
        Assert.Equal((0.0, 0.0), (GunnerJumpShot.FemalePhase1Forward, GunnerJumpShot.FemalePhase1Height));
        Assert.Equal((4.0, 4.0), (GunnerJumpShot.MaleHandDepth, GunnerJumpShot.MaleHandHeight));
    }

    // ------------------------------------------------------------------ 节奏方案

    private static GunInfoRow Row(int maxShots, int impulse, int delay, int gap, int holster, int swing, int subType = 0)
    {
        // 十个整数:[1] 发数、[2] 冲量、[3] 开火延迟、[4] 间隔、[5] 收枪基数、[9] 挥击基数;[0]、[6]、[7]、[8] 填 7777(要是被误读就看得出来)
        return new GunInfoRow(subType, new[] { 7777, maxShots, impulse, delay, gap, holster, 7777, 7777, 7777, swing }, null);
    }

    private static readonly GunnerRates FemaleRates = new GunnerRates(GunShots.FemaleShootDelayRate, GunShots.FemaleDrawSpeedRate);

    private static void AssertPlan(AirShotPlan plan, int maxShots, int delay, int gap, double opening, double holster, double impulse)
    {
        Assert.NotNull(plan);
        Assert.Equal(maxShots, plan.MaxShots);
        Assert.Equal(delay, plan.DelayMs);
        Assert.Equal(gap, plan.GapMs);
        Assert.Equal(opening, plan.OpeningSpeed, 12);
        Assert.Equal(holster, plan.HolsterSpeed, 12);
        Assert.Equal(impulse, plan.Impulse, 12);
    }

    [Fact]
    public void AMalePlanAtNormalSpeedUsesTheRowsNumbersAsTheyAre()
    {
        // 倍率 = 1 ÷ 1.0 = 1:tA = 40、间隔 = 60;起手速度 = 截断(1000 × 1.0)‰ = 1.0、收枪速度同
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, 1.0, FemaleRates), 3, 40, 60, 1.0, 1.0, 60);
    }

    [Fact]
    public void EachNamedIntegerIsReadFromItsOwnPosition()
    {
        // 六个整数各不相同(5、11、23、47、31、17 都不是别的位置上的数),哪一个读错了位置都会露馅
        var row = new GunInfoRow(0, new[] { 101, 5, 11, 23, 47, 31, 102, 103, 104, 17 }, null);

        AirShotPlan plan = GunnerJumpShot.PlanFor(row, false, 1.0, null);

        AssertPlan(plan, 5, 23, 47, 17 / 1000.0, 31 / 1000.0, 11);
    }

    [Fact]
    public void AFasterAttackRateShortensTheTimesAndSpeedsTheAnimationsUp()
    {
        // 攻速倍率 2.0:倍率 0.5 → tA = 20、间隔 = 30;起手 = 截断(1000 × 2.0)‰ = 2.0、收枪 = 2.0
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, 2.0, null), 3, 20, 30, 2.0, 2.0, 60);
        // 攻速倍率 0.5:倍率 2.0 → tA = 80、间隔 = 120;起手与收枪都是 0.5
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, 0.5, null), 3, 80, 120, 0.5, 0.5, 60);
        // 攻速倍率 4.0:倍率 0.25 → tA = 10、间隔 = 15
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, 4.0, null), 3, 10, 15, 4.0, 4.0, 60);
    }

    [Fact]
    public void TheTimesAreTruncatedTowardZeroNotRounded()
    {
        // 倍率 1.0:45 → 45;倍率 0.5:45 × 0.5 = 22.5 → 22(不是 23)、间隔 61 × 0.5 = 30.5 → 30
        AssertPlan(GunnerJumpShot.PlanFor(Row(2, 5, 45, 61, 1000, 1000), false, 2.0, null), 2, 22, 30, 2.0, 2.0, 5);
    }

    [Fact]
    public void TheDelayAndTheGapAreTruncatedEvenWhereRoundingToEvenWouldGoUp()
    {
        // 倍率 0.5:47 × 0.5 = 23.5 → 23、63 × 0.5 = 31.5 → 31(四舍五入到偶数会是 24 与 32;上一条的 22.5 恰好舍到偶数 22,测不出来)
        AssertPlan(GunnerJumpShot.PlanFor(Row(2, 5, 47, 63, 1000, 1000), false, 2.0, null), 2, 23, 31, 2.0, 2.0, 5);
    }

    [Fact]
    public void AMicroscopicAttackRateStillMakesAPlanWhereZeroTimesStayZeroAndTheRestClamp()
    {
        // 攻速倍率是最小的正数:倍率 = 1 ÷ 它 = 无穷。0 × 无穷 = 非数,当 0(时间 0 还是 0,不是 1);10 × 无穷夹在 int 上限;
        // 千分速度 = 截断(1000 × 极小) = 0 → 取下限 1 → 0.001
        double tiny = double.Epsilon;

        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 0, 0, 1000, 1000), false, tiny, null), 1, 0, 0, 0.001, 0.001, 0);
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 10, 0, 1000, 1000), false, tiny, null), 1, int.MaxValue, 0, 0.001, 0.001, 0);
    }

    [Fact]
    public void TheSpeedPermilleIsTruncatedAndNeverBelowOne()
    {
        // 起手千分速度 = 截断(1500 × 1.0) / 1000;收枪 = 截断(250 × 3.0 = 750) / 1000
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 10, 10, 250, 1500), false, 3.0, null), 1, 3, 3, 4.5, 0.75, 0);
        // 基数是 0 或负数:千分速度取下限 1(0.001),不会是 0 或负数——不然动画永远播不完或倒着播
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 10, 10, 0, 0), false, 1.0, null), 1, 10, 10, 0.001, 0.001, 0);
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 10, 10, -5, -1), false, 1.0, null), 1, 10, 10, 0.001, 0.001, 0);
        // 截断后不足 1 的也取 1:基数 1 × 倍率 0.5 = 0.5 → 0 → 1
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, 0, 10, 10, 1, 1), false, 0.5, null), 1, 20, 20, 0.001, 0.001, 0);
    }

    [Fact]
    public void AFemalePlanMultipliesTheDelayAndTheOpeningSpeedByHerTwoCoefficients()
    {
        // 倍率 1.0 × 0.75:tA = 40 × 0.75 = 30、间隔 = 60 × 0.75 = 45;起手 = 截断(1000 × 1.0 × 1.25) = 1250‰;收枪不乘女性系数 = 1.0
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), true, 1.0, FemaleRates), 3, 30, 45, 1.25, 1.0, 60);
        // 男性不吃这两个系数(同一份系数表)
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, 1.0, FemaleRates), 3, 40, 60, 1.0, 1.0, 60);
    }

    [Fact]
    public void ThePlanMultipliesTheRateAndTheFemaleCoefficientBeforeTruncatingOnce()
    {
        // 规格没写死先乘后截断还是先截断再乘(推断,台账登记);项目取"全部乘好、最后截断一次"。
        // 倍率 1 ÷ 2.0 = 0.5,女性 × 0.75 = 0.375:tA = 截断(43 × 0.375 = 16.125) = 16(要是先截断 43 × 0.5 = 21 再乘 0.75 = 15.75 → 15);
        // 起手 = 截断(1000 × 2.0 × 1.25) = 2500‰ = 2.5(攻速倍率与女性系数都要乘进去);收枪 = 截断(1000 × 2.0) = 2.0(不乘女性系数)
        AssertPlan(GunnerJumpShot.PlanFor(Row(2, 5, 43, 43, 1000, 1000), true, 2.0, FemaleRates), 2, 16, 16, 2.5, 2.0, 5);
    }

    [Fact]
    public void WithoutTheRatesTableTheFemaleCoefficientsAreNeutral()
    {
        // 系数表读不到(null,或文件缺时的中性值 1.0):女性的节奏与男性一样,只是枪口不同(枪口在 MuzzleOffset 里)
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), true, 1.0, null), 3, 40, 60, 1.0, 1.0, 60);
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), true, 1.0, GunnerRates.Neutral), 3, 40, 60, 1.0, 1.0, 60);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANonPositiveOrNonFiniteAttackRateIsTreatedAsNormalSpeed(double rate)
    {
        AssertPlan(GunnerJumpShot.PlanFor(Row(3, 60, 40, 60, 1000, 1000), false, rate, null), 3, 40, 60, 1.0, 1.0, 60);
    }

    [Fact]
    public void ZeroTimesAreAllowedAndANegativeImpulseIsKept()
    {
        AssertPlan(GunnerJumpShot.PlanFor(Row(1, -30, 0, 0, 1000, 1000), false, 1.0, null), 1, 0, 0, 1.0, 1.0, -30);
    }

    [Fact]
    public void HugeNumbersAreClampedInsteadOfOverflowing()
    {
        // 开火延迟是 int 上限、攻速倍率 0.5(倍率 2.0):乘积超过 int 范围,夹在 int 上限,不抛、不变成负数
        AirShotPlan plan = GunnerJumpShot.PlanFor(Row(1, 0, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue), false, 0.5, null);

        Assert.NotNull(plan);
        Assert.Equal(int.MaxValue, plan.DelayMs);
        Assert.Equal(int.MaxValue, plan.GapMs);
        Assert.Equal(1073741823 / 1000.0, plan.OpeningSpeed, 6);            // 千分速度 = 截断(int 上限 × 0.5) = 1073741823
        Assert.Equal(1073741823 / 1000.0, plan.HolsterSpeed, 6);
    }

    [Fact]
    public void ARowThatCannotMakeAPlanGivesNull()
    {
        Assert.Null(GunnerJumpShot.PlanFor(null, false, 1.0, null));                                       // 没有行
        Assert.Null(GunnerJumpShot.PlanFor(Row(0, 60, 40, 60, 1000, 1000), false, 1.0, null));              // 发数不是正数
        Assert.Null(GunnerJumpShot.PlanFor(Row(-1, 60, 40, 60, 1000, 1000), false, 1.0, null));
        Assert.Null(GunnerJumpShot.PlanFor(Row(3, 60, -1, 60, 1000, 1000), false, 1.0, null));              // 开火延迟为负
        Assert.Null(GunnerJumpShot.PlanFor(Row(3, 60, 40, -1, 1000, 1000), false, 1.0, null));              // 间隔为负
        Assert.NotNull(GunnerJumpShot.PlanFor(Row(1, 60, 0, 0, 1000, 1000), false, 1.0, null));             // 对照:边界值(发数 1、时间 0)是好的
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(9)]
    public void ARowWhoseIntegerBlockIsTooShortToReachANeededPositionGivesNull(int length)
    {
        // 需要的位置是 [1]、[2]、[3]、[4]、[5]、[9]:块短到够不着 [9](长度 < 10)就读不出;长度 10 时读得出
        int[] ints = Enumerable.Repeat(5, length).ToArray();

        Assert.Null(GunnerJumpShot.PlanFor(new GunInfoRow(0, ints, null), false, 1.0, null));
    }

    [Fact]
    public void AnIntegerBlockOfExactlyTenIsEnoughAndLongerOnesAreFine()
    {
        Assert.NotNull(GunnerJumpShot.PlanFor(new GunInfoRow(0, Enumerable.Repeat(5, 10).ToArray(), null), false, 1.0, null));
        Assert.NotNull(GunnerJumpShot.PlanFor(new GunInfoRow(0, Enumerable.Repeat(5, 14).ToArray(), null), false, 1.0, null));
    }

    [Fact]
    public void TheStandardFixtureRowsMakeTheHandComputedPlans()
    {
        // 夹具里第 k 把枪的整数(见 GunShots):男性、倍率 1.0 的方案各不相同
        // k: 发数 / 冲量 / tA / 间隔 / 起手 / 收枪
        // 0: 3 / 60 / 40 / 60 / 1.0   / 1.0
        // 1: 2 / 30 / 30 / 50 / 0.5   / 0.5
        // 2: 3 / 90 / 50 / 70 / 0.8   / 0.8
        // 3: 1 / 150 / 60 / 80 / 2.0  / 0.4
        // 4: 4 / 20 / 20 / 40 / 1.25  / 1.0
        double[,] expected =
        {
            { 3, 60, 40, 60, 1.0, 1.0 },
            { 2, 30, 30, 50, 0.5, 0.5 },
            { 3, 90, 50, 70, 0.8, 0.8 },
            { 1, 150, 60, 80, 2.0, 0.4 },
            { 4, 20, 20, 40, 1.25, 1.0 },
        };
        for (int k = 0; k < 5; k++)
        {
            var row = new GunInfoRow(k, GunShots.RowInts(k), null);
            AirShotPlan plan = GunnerJumpShot.PlanFor(row, false, 1.0, null);
            AssertPlan(plan, (int)expected[k, 0], (int)expected[k, 2], (int)expected[k, 3], expected[k, 4], expected[k, 5], expected[k, 1]);
        }
    }
}
