namespace Dnf.Play.Tests;

/// <summary>
/// 枪手子弹的圆形散布抽样(M3b-1 A,<see cref="GunnerScatter"/>):纯函数,随机数由调用方注入。
/// 规则(私有调研 N-2 Q8):方位角 <c>deg = rand(360)</c>;一半直径 <c>half = v / 2</c>(整数除法);偏角 ρ 在累积表里取下界,
/// 抽 <c>r = rand(cdf[half] + 1)</c>、取 <c>cdf[0..half−1]</c> 里第一个 ≥ r 的下标(找不到就是 half);偏移 <c>a0 += (int)(ρ·cos deg)</c>、<c>a1 += (int)(ρ·sin deg)</c>(向零截断);
/// 没有散布(直径不是正数)一次随机数也不抽。
/// <para>
/// 全部是手算的字面数:累积表的权重 = 截断(1000 × sin k°)= 17、34、52、69、87、104、121、139、156、173、190、207……(k = 1、2、3……),
/// 累积 0、17、51、103、172、259、363、484、623、779、952、1142、1349;cos 45° ≈ 0.7071、sin 60° ≈ 0.8660;直径取的都是编的数(与任何一把真枪无关)。
/// </para>
/// </summary>
public class GunnerScatterTests
{
    private static ScatterOffset Sample(int diameter, params int[] draws)
    {
        var source = new ScatterDraws(draws);
        return GunnerScatter.Sample(diameter, source.Next);
    }

    // ------------------------------------------------------------------ 累积表与三角表

    [Fact]
    public void TheCumulativeTableStartsWithTheTruncatedSineWeights()
    {
        // 权重(截断的 1000 × sin k°):17、34、52、69、87、104、121、139、156、173、190、207;累积 = 前缀和
        int[] expected = { 0, 17, 51, 103, 172, 259, 363, 484, 623, 779, 952, 1142, 1349 };

        for (int k = 0; k < expected.Length; k++)
        {
            Assert.Equal(expected[k], GunnerScatter.Cumulative(k));
        }
    }

    [Fact]
    public void TheCumulativeTableNeverDecreasesAndItsLastEntryIsAZeroSentinel()
    {
        Assert.Equal(0, GunnerScatter.Cumulative(0));
        for (int k = 1; k <= GunnerScatter.MaxTableDegrees; k++)
        {
            Assert.True(GunnerScatter.Cumulative(k) >= GunnerScatter.Cumulative(k - 1), "k=" + k);
        }
        Assert.Equal(0, GunnerScatter.Cumulative(GunnerScatter.TableLength - 1));      // 下标 181 压成 0(表长 182)
        Assert.Equal(-1, GunnerScatter.Cumulative(-1));                                 // 越界
        Assert.Equal(-1, GunnerScatter.Cumulative(GunnerScatter.TableLength));
        Assert.Equal(182, GunnerScatter.TableLength);
        Assert.Equal(180, GunnerScatter.MaxTableDegrees);
    }

    [Fact]
    public void TheWeightsAtTheExactSineValuesAreTheFloat32Ones()
    {
        // float32 里 sin 30° 恰为 0.5 → 权重 500(双精度的 0.49999999999999994 会得 499:E-439 的双精度粒子模拟在这一点上差 1,登记为推断)
        Assert.Equal(500, GunnerScatter.Cumulative(30) - GunnerScatter.Cumulative(29));
        Assert.Equal(500, GunnerScatter.Cumulative(150) - GunnerScatter.Cumulative(149));
        Assert.Equal(1000, GunnerScatter.Cumulative(90) - GunnerScatter.Cumulative(89));        // sin 90° = 1
        Assert.Equal(707, GunnerScatter.Cumulative(45) - GunnerScatter.Cumulative(44));         // sin 45° ≈ 0.70710678
        Assert.Equal(17, GunnerScatter.Cumulative(179) - GunnerScatter.Cumulative(178));        // sin 1° 对称
        Assert.Equal(0, GunnerScatter.Cumulative(180) - GunnerScatter.Cumulative(179));         // sin 180° ≈ 1.2e-16:截断成 0
    }

    [Fact]
    public void TheTrigTablesAreFloat32WholeDegreesThatWrapAroundThreeHundredSixty()
    {
        Assert.Equal(0.0f, GunnerScatter.SinOf(0));
        Assert.Equal(1.0f, GunnerScatter.CosOf(0));
        Assert.Equal(0.5f, GunnerScatter.SinOf(30));
        Assert.Equal(0.5f, GunnerScatter.CosOf(60));
        Assert.Equal(1.0f, GunnerScatter.SinOf(90));
        Assert.Equal(-1.0f, GunnerScatter.CosOf(180));
        Assert.Equal(-1.0f, GunnerScatter.SinOf(270));
        Assert.Equal(GunnerScatter.SinOf(30), GunnerScatter.SinOf(390));                 // 取模
        Assert.Equal(GunnerScatter.SinOf(30), GunnerScatter.SinOf(-330));
        Assert.Equal(GunnerScatter.CosOf(300), GunnerScatter.CosOf(-60));
        Assert.Equal(1.0f, GunnerScatter.CosOf(720));
        // 表项是 float32(再放大成双精度也不等于双精度的正弦)
        Assert.NotEqual(Math.Sin(Math.PI / 180.0), (double)GunnerScatter.SinOf(1));
        Assert.Equal((float)Math.Sin(Math.PI / 180.0), GunnerScatter.SinOf(1));
    }

    // ------------------------------------------------------------------ 抽样:固定随机数 → 精确的 (ρ, 方位角) → (a0, a1)

    [Theory]
    // 直径 11(半径上限 5,偏角抽的上界 = 累积[5] + 1 = 260)
    [InlineData(11, 0, 0, 0, 0, 90, 0, 0)]               // 圆心:偏角 0
    [InlineData(11, 45, 51, 1, 1, 45, 45, 2)]            // r = 累积[2] = 51:第一个 ≥ 51 的下标是 2(含等号);2 × 0.7071 = 1.41 → 1
    [InlineData(11, 45, 52, 2, 2, 45, 45, 3)]            // r = 52:下一格是 3;3 × 0.7071 = 2.12 → 2
    [InlineData(11, 45, 103, 2, 2, 45, 45, 3)]           // r = 累积[3] = 103:仍是 3
    [InlineData(11, 45, 104, 2, 2, 45, 45, 4)]           // r = 104:跳到 4;4 × 0.7071 = 2.83 → 2(截断,不是四舍五入)
    [InlineData(11, 45, 259, 3, 3, 45, 45, 5)]           // r = 累积[5] = 259(能抽到的最大值):cdf[0..4] 里没有 ≥ 259 的 → 取 half = 5;5 × 0.7071 = 3.54 → 3
    [InlineData(11, 90, 100, 0, 3, 0, 90, 3)]            // 方位角 90°:只有俯仰偏移(cos 90° ≈ 6e-17 → 0)
    [InlineData(11, 180, 259, -5, 0, -90, 180, 5)]       // 方位角 180°:只有水平偏移、向后(负);sin 180° ≈ 1e-16 → 0
    [InlineData(11, 270, 259, 0, -5, -180, 270, 5)]      // 方位角 270°:向下
    [InlineData(11, 315, 259, 3, -3, -225, 315, 5)]      // 方位角 315°:5 × 0.7071 = 3.54:+3.54 → 3、−3.54 → −3(向零截断;向下取整会得 −4)
    [InlineData(11, 225, 259, -3, -3, -135, 225, 5)]     // 方位角 225°:两个分量都是负,向零截断都是 −3
    [InlineData(11, 359, 259, 4, 0, -269, 359, 5)]       // 方位角 359°:5 × 0.99985 = 4.9992 → 4;5 × (−0.01745) = −0.087 → 0
    // 直径 12 与 13(半径上限 6:偶数、奇数各一;上界 = 累积[6] + 1 = 364)
    [InlineData(12, 60, 363, 3, 5, 30, 60, 6)]           // 6 × 0.5 = 3、6 × 0.8660 = 5.20 → 5
    [InlineData(13, 135, 363, -4, 4, -45, 135, 6)]       // 6 × (−0.7071) = −4.24 → −4、6 × 0.7071 = 4.24 → 4
    // 直径 3(半径上限 1:上界 = 累积[1] + 1 = 18)
    [InlineData(3, 200, 17, 0, 0, -110, 200, 1)]         // r = 17:cdf[0] = 0 < 17 → 取 half = 1;1 × cos 200° = −0.94 → 0、1 × sin 200° = −0.34 → 0(偏角 1 但两个偏移都被截成 0)
    [InlineData(3, 200, 0, 0, 0, -110, 200, 0)]          // r = 0:cdf[0] = 0 ≥ 0 → 偏角 0
    public void FixedDrawsGiveTheHandComputedOffsets(int diameter, int azimuthDraw, int radiusDraw, int yaw, int pitch, int roll, int azimuth, int radius)
    {
        ScatterOffset s = Sample(diameter, azimuthDraw, radiusDraw);

        Assert.Equal((yaw, pitch, roll, azimuth, radius), (s.Yaw, s.Pitch, s.Roll, s.Azimuth, s.Radius));
    }

    [Fact]
    public void ARadiusOfOneDrawsOnlyTheAzimuthAndTheRollIsNinetyMinusIt()
    {
        // 直径 1:一半直径 0 → 只抽方位角,没有偏角抽样;偏移 0,滚转 = 90 − 方位角
        var draws = new ScatterDraws(123);
        ScatterOffset s = GunnerScatter.Sample(1, draws.Next);

        Assert.Equal(new[] { 360 }, draws.Bounds);
        Assert.Equal((0, 0, -33, 123, 0), (s.Yaw, s.Pitch, s.Roll, s.Azimuth, s.Radius));
        Assert.True(s.IsZero);
    }

    [Fact]
    public void TheAzimuthIsDrawnFirstThenTheRadiusWithTheCumulativeTotalPlusOneAsItsBound()
    {
        // 上界 = 累积[半径上限] + 1:半径上限 1 → 18、2 → 52、4 → 173、5 → 260、6 → 364、8 → 624、11 → 1143
        (int Diameter, int RadiusBound)[] cases = { (2, 18), (3, 18), (5, 52), (8, 173), (9, 173), (11, 260), (12, 364), (13, 364), (17, 624), (23, 1143) };
        foreach ((int diameter, int radiusBound) in cases)
        {
            var draws = new ScatterDraws(0, 0);
            GunnerScatter.Sample(diameter, draws.Next);

            Assert.Equal(new[] { GunnerScatter.AzimuthCount, radiusBound }, draws.Bounds);          // 先 360(方位角)、后偏角的上界;一次抽样恰好两次
        }
    }

    [Theory]
    [InlineData(8, 9)]
    [InlineData(12, 13)]
    [InlineData(22, 23)]
    public void AnOddDiameterLosesItsHalfDegreeBecauseTheHalfIsAnIntegerDivision(int even, int odd)
    {
        // 偶数直径与比它大 1 的奇数直径:一半直径相同(整数除法),同样的随机数同样的结果,上界也相同
        int half = even / 2;
        int[] radiusDraws = { 0, 1, 17, 51, 52, 100, 103, 104, GunnerScatter.Cumulative(half) };
        foreach (int r in radiusDraws)
        {
            Assert.Equal(Sample(even, 77, r), Sample(odd, 77, r));
        }
    }

    [Fact]
    public void TheOffsetNeverExceedsHalfTheDiameterForEveryAzimuthAndEveryRadiusDraw()
    {
        // 穷举:每个方位角 × 每个可能的偏角抽签值;偏角不超过一半直径,两个偏移的模长也不超过它(向零截断只会变小)
        foreach (int diameter in new[] { 2, 3, 5, 9, 12, 17, 23 })
        {
            int half = diameter / 2;
            int total = GunnerScatter.Cumulative(half);
            for (int deg = 0; deg < 360; deg++)
            {
                for (int r = 0; r <= total; r++)
                {
                    int[] seq = { deg, r };
                    int i = 0;
                    ScatterOffset s = GunnerScatter.Sample(diameter, _ => seq[i++]);

                    if (s.Radius < 0 || s.Radius > half || s.Yaw * s.Yaw + s.Pitch * s.Pitch > half * half || s.Azimuth != deg)
                    {
                        Assert.Fail("v=" + diameter + " deg=" + deg + " r=" + r + " → ρ=" + s.Radius + " (a0=" + s.Yaw + ", a1=" + s.Pitch + ")");
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(11, new[] { 1, 17, 34, 52, 69, 87 })]            // 半径上限 5:r = 0 → 偏角 0(1 个);r = 1..17 → 1(17 个);18..51 → 2(34 个);52..103 → 3(52 个);104..172 → 4(69 个);173..259 → 5(87 个)
    [InlineData(12, new[] { 1, 17, 34, 52, 69, 87, 104 })]       // 半径上限 6:多一格,r = 260..363 → 6(104 个)
    [InlineData(3, new[] { 1, 17 })]                              // 半径上限 1:r = 0 → 0;r = 1..17 → 1
    public void EachRadiusDrawMapsToTheFirstCumulativeEntryAtOrAboveItSoTheBucketsFollowTheWeights(int diameter, int[] expectedBuckets)
    {
        int half = diameter / 2;
        var buckets = new int[half + 1];
        for (int r = 0; r <= GunnerScatter.Cumulative(half); r++)
        {
            buckets[Sample(diameter, 0, r).Radius]++;
        }

        Assert.Equal(expectedBuckets, buckets);
    }

    // ------------------------------------------------------------------ 门控:没有散布就一次随机数也不抽

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-9)]
    [InlineData(int.MinValue)]
    public void ANonPositiveDiameterGivesNoScatterAndConsumesNoRandomNumber(int diameter)
    {
        var draws = new ScatterDraws();                                // 一个值也没有:抽了就报错
        ScatterOffset s = GunnerScatter.Sample(diameter, draws.Next);

        Assert.Empty(draws.Bounds);
        Assert.Equal(default(ScatterOffset), s);
        Assert.True(s.IsZero);
    }

    [Fact]
    public void WithoutARandomSourceThereIsNoScatterAndNoException()
    {
        ScatterOffset s = GunnerScatter.Sample(11, null);

        Assert.Equal(default(ScatterOffset), s);
    }

    [Fact]
    public void AnOutOfRangeAzimuthDrawIsTakenModuloThreeHundredSixty()
    {
        // 随机源不守约定(返回 [0, 360) 之外的数):按 360 取模,方位角永远在 0 到 359;直径 1 只有这一次抽签
        Assert.Equal((40, 50), (Sample(1, 400).Azimuth, Sample(1, 400).Roll));
        Assert.Equal((340, -250), (Sample(1, -20).Azimuth, Sample(1, -20).Roll));
        Assert.Equal((0, 90), (Sample(1, 360).Azimuth, Sample(1, 360).Roll));
    }

    [Theory]
    [InlineData(362)]       // 一半直径 181:落在累积表的"压成 0"的末项上:上界 1、只能抽到 0 → 偏角 0
    [InlineData(363)]
    public void AHalfDiameterOnTheSentinelEntryDrawsAnEmptyRadiusRange(int diameter)
    {
        var draws = new ScatterDraws(11, 0);
        ScatterOffset s = GunnerScatter.Sample(diameter, draws.Next);

        Assert.Equal(new[] { 360, 1 }, draws.Bounds);
        Assert.Equal((0, 0, 0), (s.Yaw, s.Pitch, s.Radius));
    }

    [Theory]
    [InlineData(364)]       // 一半直径 182 起超出累积表:原版在这里中止、数据里不会有;这里按"只抽了方位角、没有偏角"处理(推断),不抛异常
    [InlineData(1000)]
    [InlineData(int.MaxValue)]
    public void AHalfDiameterBeyondTheTableDrawsOnlyTheAzimuth(int diameter)
    {
        var draws = new ScatterDraws(200);
        ScatterOffset s = GunnerScatter.Sample(diameter, draws.Next);

        Assert.Equal(new[] { 360 }, draws.Bounds);
        Assert.Equal((0, 0, -110, 200, 0), (s.Yaw, s.Pitch, s.Roll, s.Azimuth, s.Radius));
    }

    [Fact]
    public void TheDefaultOffsetIsZeroAndAZeroSampleIsNotTheDefault()
    {
        Assert.True(default(ScatterOffset).IsZero);
        Assert.Equal(0, default(ScatterOffset).Radius);
        Assert.Equal(0, default(ScatterOffset).Roll);
        // 抽到偏角 0 的一次抽样偏移也是 0,但它的滚转与方位角记下了(与"没有抽"的 default 不同)
        ScatterOffset drawn = Sample(11, 45, 0);
        Assert.True(drawn.IsZero);
        Assert.NotEqual(default(ScatterOffset), drawn);
    }

    // ------------------------------------------------------------------ 变异补测(接力):IsZero 要两个偏移都是 0;抽样永远不问 ≤ 0 的上界

    [Theory]
    // 水平偏移、俯仰偏移、是否算"零偏移":只有两个都是 0 才算;只有一个轴是 0 的仍然是散布
    [InlineData(0, 0, true)]
    [InlineData(0, 3, false)]          // 只有水平偏移是 0
    [InlineData(0, -3, false)]
    [InlineData(2, 0, false)]          // 只有俯仰偏移是 0
    [InlineData(-2, 0, false)]
    [InlineData(2, 3, false)]
    [InlineData(-1, -1, false)]
    public void IsZeroNeedsBothOffsetsToBeZeroAndASingleZeroAxisIsStillAScatter(int yaw, int pitch, bool zero)
    {
        var offset = new ScatterOffset(yaw, pitch, 123, 45, 6);            // 滚转、方位角、半径取别的值:它们不参与 IsZero

        Assert.Equal(zero, offset.IsZero);
        Assert.Equal(zero, new ScatterOffset(yaw, pitch, 0, 0, 0).IsZero);
    }

    [Theory]
    // 方位角抽签、偏角抽签(直径 11:偏角 3 或 5);四个方向各有一个轴被截成 0
    [InlineData(0, 100)]               // 方位角 0°:(+3, 0),只有俯仰是 0
    [InlineData(90, 100)]              // 方位角 90°:(0, +3),只有水平是 0
    [InlineData(180, 259)]             // 方位角 180°:(−5, 0)
    [InlineData(270, 259)]             // 方位角 270°:(0, −5)
    public void ASampleWhoseOffsetIsZeroOnOnlyOneAxisIsNotAZeroOffset(int azimuthDraw, int radiusDraw)
    {
        ScatterOffset s = Sample(11, azimuthDraw, radiusDraw);

        Assert.True((s.Yaw == 0) != (s.Pitch == 0), "前提:恰好一个轴的偏移是 0,实际 (" + s.Yaw + ", " + s.Pitch + ")");
        Assert.False(s.IsZero);
    }

    [Fact]
    public void ASampleOnlyEverAsksTheRandomSourceForABoundOfAtLeastOneAndAtMostTwoTimes()
    {
        // 会话自己那一路随机数(RoomCombatSession.NextScatterRandom)对 bound ≤ 0 返回 0、不做除法:这条防护"到不了"——
        // 穷举每个正直径(含超出累积表的):抽样问的上界都是 360 或 累积[半径上限] + 1(≥ 1),一次抽样问一到两次
        for (int diameter = 1; diameter <= 2 * GunnerScatter.TableLength + 8; diameter++)
        {
            var draws = ScatterDraws.Cycle(0);
            GunnerScatter.Sample(diameter, draws.Next);

            Assert.InRange(draws.Calls, 1, 2);
            foreach (int bound in draws.Bounds)
            {
                Assert.True(bound >= 1, "直径 " + diameter + " 问了上界 " + bound);
            }
        }
    }
}
