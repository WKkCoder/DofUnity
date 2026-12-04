namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M3b-2a:自动瞄准的纯算法模块 <see cref="GunnerAutoAim"/>——tan 表、锥形判定、找最近目标与两个修正量、地面选姿势、出膛查询点。
/// 期望值有两个来源:(1)研究线 N-6 的虚构算例(机器码对拍过,下面用 C / R / S / H / P 加序号标出),坐标、半宽、高度都是编的;
/// (2)按规则手算的"差一"对照:每条规则一对"刚好通过 / 差一不通过"(上下沿、距离门、夹值、向零截断、并列、空基准俯仰……),算法写在用例旁边。
/// 本文件不碰射击链:没有 TownHero、房间、投射物;目标是手填的整数快照。
/// 没做的算例:H7(原版"技能键特例",本线没有对应技能,不实现)。
/// </summary>
public class GunnerAutoAimTests
{
    // 标准场景(虚构):主角朝右,出膛查询点 M = (997, 300, 119);目标缺省半宽 A = 36、半深 B = 14、高 110;
    // 上姿势基准俯仰 +2 度、下姿势 −21 度。主角中心 (950, 300, 0)(出膛点 = 主角 + 男性上射行 (47, 0, 119))。
    private const int MuzzleX = 997;
    private const int MuzzleY = 300;
    private const int MuzzleZ = 119;
    private const int UpPitch = 2;
    private const int DownPitch = -21;

    private static GunnerAimTarget Mob(int id, int x, int y, int z, int height = 110, int halfWidth = 36, int halfDepth = 14, bool hostile = true, bool dead = false)
    {
        return new GunnerAimTarget(id, x, y, z, height, halfWidth, halfDepth, hostile, dead);
    }

    private static GunnerAimCone StdCone(GunnerAimTarget target, int basePitch = UpPitch)
    {
        return GunnerAutoAim.Cone(true, target, MuzzleX, MuzzleY, MuzzleZ, basePitch);
    }

    // ------------------------------------------------------------------ tan 表

    [Theory]
    // 表项 = float32 的 tan(i°)(i = 0..359):这几项是锥形窗口实际用到的下标——偏航 ±4、基准俯仰 ± 4 在常见基准(+2、−21、0)附近
    [InlineData(0, 0f)]
    [InlineData(1, 0.017455066f)]
    [InlineData(2, 0.03492077f)]
    [InlineData(4, 0.06992681f)]
    [InlineData(6, 0.10510424f)]
    [InlineData(14, 0.249328f)]
    [InlineData(17, 0.30573067f)]
    [InlineData(25, 0.46630767f)]
    [InlineData(30, 0.57735026f)]
    [InlineData(45, 1f)]
    [InlineData(354, -0.10510424f)]     // = tan(−6°):基准俯仰 −2 的高度窗口下沿用到 −2 − 4 = −6,折回 354(负数)
    [InlineData(356, -0.06992681f)]     // = tan(−4°):偏航窗口的下沿用它
    [InlineData(359, -0.017455066f)]
    public void Tan_IsTheFloat32TangentOfWholeDegrees(int degrees, float expected)
    {
        // 期望值是 float32 的最近值(不是 double 的 tan:例如 tan(30°) 的 double 值 0.57735026919 与表项差在 1e-8 量级)
        Assert.Equal(expected, GunnerAutoAim.Tan(degrees));
    }

    [Theory]
    // 下标 = 度,取正模 360:负角度折回表尾(−1 → 359),大于 359 的折回表头
    [InlineData(-1, 359)]
    [InlineData(-4, 356)]
    [InlineData(-6, 354)]       // 基准俯仰 −2 的下沿用到 −2 − 4 = −6
    [InlineData(-25, 335)]      // 基准俯仰 −21 的下沿:−21 − 4
    [InlineData(-360, 0)]       // 整圈:余数 0,不是 360(越界)
    [InlineData(-361, 359)]
    [InlineData(-725, 355)]     // 多圈的负角度
    [InlineData(360, 0)]
    [InlineData(361, 1)]
    [InlineData(365, 5)]
    [InlineData(719, 359)]
    [InlineData(720, 0)]
    public void Tan_WrapsWithAPositiveModulo(int degrees, int index)
    {
        Assert.Equal(GunnerAutoAim.Tan(index), GunnerAutoAim.Tan(degrees));
    }

    // ------------------------------------------------------------------ 锥形判定:研究线 N-6 的 C 系列算例(逐条对表)

    [Theory]
    // 列:名称 | 朝右 | 出膛点 Mx, My, Mz | 目标 Tx, Ty, Tz | h | A | B | 基准俯仰 | 通过? | F | Fmax | dy | 深度窗口 下沿, 上沿 | dz | 高度窗口 下沿, 上沿
    [InlineData("C1", true, 997, 300, 119, 1300, 300, 60, 110, 36, 14, 2, true, 356, 586, 0, -38, 38, -59, -111, 54)]
    [InlineData("C3a", true, 997, 300, 119, 1530, 300, 40, 130, 36, 14, 2, true, 586, 586, 0, -42, 42, -79, -134, 78)]
    [InlineData("C4a", true, 997, 300, 119, 1300, 338, 60, 110, 36, 14, 2, true, 356, 586, 38, -38, 38, -59, -111, 54)]
    [InlineData("C4b", true, 997, 300, 119, 1300, 339, 60, 110, 36, 14, 2, false, 356, 586, 39, -38, 38, -59, -111, 54)]
    [InlineData("C4c", true, 997, 300, 119, 1300, 262, 60, 110, 36, 14, 2, true, 356, 586, -38, -38, 38, -59, -111, 54)]
    [InlineData("C4d", true, 997, 300, 119, 1300, 261, 60, 110, 36, 14, 2, false, 356, 586, -39, -38, 38, -59, -111, 54)]
    [InlineData("C5", false, 903, 300, 119, 600, 300, 60, 110, 36, 14, 2, true, 356, 586, 0, -38, 38, -59, -111, 54)]
    [InlineData("C6", true, 997, 300, 119, 1300, 300, 0, 60, 36, 14, 2, false, 356, 586, 0, -38, 38, -119, -74, 54)]
    [InlineData("C7", true, 997, 300, 119, 1300, 300, 0, 60, 36, 14, -21, true, 356, 586, 0, -38, 38, -119, -228, -91)]
    [InlineData("C8", true, 997, 300, 119, 1300, 300, 200, 110, 36, 14, 2, false, 356, 586, 0, -38, 38, 81, -111, 54)]
    [InlineData("C9a", true, 997, 300, 119, 1515, 300, 60, 110, 150, 14, 2, true, 685, 814, 0, -44, 44, -59, -122, 88)]
    [InlineData("C10a", true, 997, 300, 119, 944, 300, 60, 110, 36, 14, 2, true, 0, 586, 0, -31, 31, -59, -99, 17)]
    [InlineData("C11a", true, 997, 300, 119, 1300, 350, 60, 110, 36, 14, 2, false, 356, 586, 50, -38, 38, -59, -111, 54)]
    [InlineData("C11b", true, 997, 300, 119, 1300, 350, 60, 110, 36, 40, 2, true, 356, 586, 50, -64, 64, -59, -111, 54)]
    [InlineData("C12a", true, 997, 300, 119, 1300, 300, 0, 110, 36, 14, 2, false, 356, 586, 0, -38, 38, -119, -111, 54)]
    [InlineData("C12b", true, 997, 300, 119, 1300, 300, 0, 150, 36, 14, 2, true, 356, 586, 0, -38, 38, -119, -141, 54)]
    public void Cone_OracleExamples_WindowsAndVerdictMatch(
        string name, bool facingRight, int mx, int my, int mz, int tx, int ty, int tz, int height, int halfWidth, int halfDepth, int basePitch,
        bool passes, int f, int fMax, int dy, int yLow, int yHigh, int dz, int zLow, int zHigh)
    {
        var target = Mob(1, tx, ty, tz, height, halfWidth, halfDepth);

        GunnerAimCone cone = GunnerAutoAim.Cone(facingRight, target, mx, my, mz, basePitch);

        // 先对 F / 上限 / 三个差与两个窗口(一次比完,失败时能看到哪一项错);再对结论
        Assert.Equal((f, fMax, dy, yLow, yHigh, dz, zLow, zHigh), (cone.F, cone.FMax, cone.Dy, cone.YLow, cone.YHigh, cone.Dz, cone.ZLow, cone.ZHigh));
        Assert.True(passes == cone.Passes, $"算例 {name}:期望 通过={passes},实际 {cone.Passes}");
        Assert.Equal(passes, GunnerAutoAim.InCone(facingRight, target, mx, my, mz, basePitch));
    }

    [Theory]
    // 射程门不通过的四条(算例只列 F / Fmax / dy / dz,窗口没算):C2 在身后(F 为负)、C3b / C9b 在射程外一步、C10b 在身后一步
    // 列:名称 | 朝右 | 出膛点 | 目标 | h | A | B | 基准俯仰 | F | Fmax | dy | dz
    [InlineData("C2", true, 997, 300, 119, 900, 300, 60, 110, 36, 14, 2, -44, 586, 0, -59)]
    [InlineData("C3b", true, 997, 300, 119, 1531, 300, 40, 130, 36, 14, 2, 587, 586, 0, -79)]
    [InlineData("C9b", true, 997, 300, 119, 1515, 300, 60, 110, 20, 14, 2, 555, 554, 0, -59)]
    [InlineData("C10b", true, 997, 300, 119, 943, 300, 60, 110, 36, 14, 2, -1, 586, 0, -59)]
    public void Cone_OracleExamples_FailTheDistanceGate(
        string name, bool facingRight, int mx, int my, int mz, int tx, int ty, int tz, int height, int halfWidth, int halfDepth, int basePitch,
        int f, int fMax, int dy, int dz)
    {
        var target = Mob(1, tx, ty, tz, height, halfWidth, halfDepth);

        GunnerAimCone cone = GunnerAutoAim.Cone(facingRight, target, mx, my, mz, basePitch);

        Assert.Equal((f, fMax, dy, dz), (cone.F, cone.FMax, cone.Dy, cone.Dz));
        Assert.False(cone.Passes, $"算例 {name}:F 越出 [0, Fmax],深度与高度即使在窗口里也不通过");
        Assert.False(GunnerAutoAim.InCone(facingRight, target, mx, my, mz, basePitch));
    }

    // ------------------------------------------------------------------ 锥形判定:规则的差一对照

    [Theory]
    // 朝左的镜像:F = 容差X/2 + A + mx − tx。近端 F = 0 通过、F = −1 不通过(算例 C10a / C10b 的镜像);
    // 远端 F = Fmax(= 480 + 2·36 + 34 = 586)通过、587 不通过(算例 C3a / C3b 的镜像)。出膛点 mx = 903
    [InlineData(956, 60, 110, 0, true)]
    [InlineData(957, 60, 110, -1, false)]
    [InlineData(370, 40, 130, 586, true)]
    [InlineData(369, 40, 130, 587, false)]
    public void Cone_FacingLeft_NearAndFarEdgesAreInclusive(int tx, int tz, int height, int expectedF, bool passes)
    {
        var target = Mob(1, tx, 300, tz, height);

        GunnerAimCone cone = GunnerAutoAim.Cone(false, target, 903, MuzzleY, MuzzleZ, UpPitch);

        Assert.Equal(expectedF, cone.F);
        Assert.Equal(586, cone.FMax);
        Assert.Equal(passes, cone.Passes);
    }

    [Theory]
    // 标准场景 T = (1300, 300, Z)(F = 356,高度窗口 [−111, 54],dz = Z − 119):下沿含(−111 过、−112 不过),上沿含(54 过、55 不过)
    [InlineData(7, -112, false)]
    [InlineData(8, -111, true)]
    [InlineData(173, 54, true)]
    [InlineData(174, 55, false)]
    public void Cone_HeightWindowEdgesAreInclusive(int tz, int expectedDz, bool passes)
    {
        GunnerAimCone cone = StdCone(Mob(1, 1300, 300, tz));

        Assert.Equal((-111, 54), (cone.ZLow, cone.ZHigh));
        Assert.Equal(expectedDz, cone.Dz);
        Assert.Equal(passes, cone.Passes);
    }

    [Theory]
    // 高度窗口下沿 = −12(tan(−2°)·356 向零)− 17(容差Z/2)− ¾h,¾h 是整数除法向零:
    // h=1 → 0.75 → 0(不是 1);h=2 → 1.5 → 1;h=111 → 83.25 → 83;h=113 → 84.75 → 84(不是 85);负高度向零:−110 → −82.5 → −82(不是 −83)
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(110, 82)]
    [InlineData(111, 83)]
    [InlineData(112, 84)]
    [InlineData(113, 84)]
    [InlineData(114, 85)]
    [InlineData(-4, -3)]
    [InlineData(-110, -82)]
    [InlineData(-111, -83)]
    public void Cone_HeightLowerEdgeExpandsByThreeQuartersOfHeightTowardZero(int height, int threeQuarters)
    {
        GunnerAimCone cone = StdCone(Mob(1, 1300, 300, 60, height));

        Assert.Equal(-29 - threeQuarters, cone.ZLow);

        // 目标高度只影响下沿(目标站在上面,向下够得到 ¾h);上沿不变
        Assert.Equal(54, cone.ZHigh);
    }

    [Theory]
    // 高度窗口以基准俯仰为轴:下沿用 TAN[基准 − 4]、上沿用 TAN[基准 + 4](下标取正模),乘 F 后向零截断。
    // 场景 T = (1300, 300, 60),F = 356,h = 110(¾h = 82,容差 Z 的一半 17):下沿 = 截断(tan(基准−4°)·356) − 17 − 82,上沿 = 截断(tan(基准+4°)·356) + 17
    // 基准 +2:tan(−2°)·356 = −12.4 → −12;tan(6°)·356 = 37.4 → 37 → [−111, 54]
    [InlineData(2, -111, 54)]
    [InlineData(362, -111, 54)]         // 362 ≡ 2(模 360):同一张窗口
    // 基准 +10:tan(6°)·356 = 37.4 → 37;tan(14°)·356 = 88.8 → 88 → [−62, 105](下标全是正的、没有折回)
    [InlineData(10, -62, 105)]
    // 基准 −2:下标 −6 与 2:tan(−6°)·356 = −37.4 → −37(向零,不是 −38);tan(2°)·356 = 12.4 → 12 → [−136, 29]
    [InlineData(-2, -136, 29)]
    [InlineData(358, -136, 29)]         // 358 ≡ −2
    [InlineData(-362, -136, 29)]        // −362 ≡ −2:负的多圈角度也要折回
    // 基准 −4:下标 −8 与 0:tan(−8°)·356 = −50.04 → −50;tan(0°) = 0 → [−149, 17]
    [InlineData(-4, -149, 17)]
    // 基准 −21(下姿势):下标 −25 与 −17:tan(−25°)·356 = −166.0 → −166;tan(−17°)·356 = −108.8 → −108 → [−265, −91]
    [InlineData(-21, -265, -91)]
    [InlineData(339, -265, -91)]        // 339 ≡ −21
    public void Cone_HeightWindowTanIndexUsesAPositiveModulo(int basePitch, int zLow, int zHigh)
    {
        GunnerAimCone cone = StdCone(Mob(1, 1300, 300, 60), basePitch);

        Assert.Equal((zLow, zHigh), (cone.ZLow, cone.ZHigh));
    }

    [Theory]
    // 深度窗口随 F 一格一格变宽:半宽 = 容差Y/2(17)+ B(14)+ 截断(tan 4°·F·29·0.01),tan 4° = 0.069927,约每 49.3 个 F 进一格,
    // 台阶在 F = 50、99、148、198、247、296、346、395、444、494、543:每对行是"台阶前一格 / 台阶上"。场景:目标 X = F + 944(F = Tx + A − Mx + 17),深度居中
    [InlineData(49, 31)]
    [InlineData(50, 32)]
    [InlineData(98, 32)]
    [InlineData(99, 33)]
    [InlineData(147, 33)]
    [InlineData(148, 34)]
    [InlineData(197, 34)]
    [InlineData(198, 35)]
    [InlineData(246, 35)]
    [InlineData(247, 36)]
    [InlineData(295, 36)]
    [InlineData(296, 37)]
    [InlineData(345, 37)]
    [InlineData(346, 38)]
    [InlineData(394, 38)]
    [InlineData(395, 39)]
    [InlineData(443, 39)]
    [InlineData(444, 40)]
    [InlineData(493, 40)]
    [InlineData(494, 41)]
    [InlineData(542, 41)]
    [InlineData(543, 42)]
    public void Cone_DepthWindowWidensInWholeStepsAsFGrows(int f, int halfWidth)
    {
        GunnerAimCone cone = StdCone(Mob(1, f + 944, 300, 60));

        Assert.Equal(f, cone.F);
        Assert.Equal((-halfWidth, halfWidth), (cone.YLow, cone.YHigh));
    }

    [Theory]
    // 高度窗口的"tan·F 向零截断"随 F 一格一格走(场景 h = 110:¾h = 82;目标 X = F + 944)。每对行是"台阶前一格 / 台阶上":
    // 基准 +2:上沿 = 截断(tan 6°·F)+ 17,台阶在 F = 10、20、…(tan 6° = 0.1051);下沿 = 截断(tan(−2°)·F)− 17 − 82,第一个台阶在 F = 29
    // (负数向零:F = 28 时 −0.98 → 0,不是 −1)。基准 −21:上沿用 tan(−17°) = −0.3057(F = 3:−0.92 → 0;F = 4:−1.22 → −1),
    // 下沿用 tan(−25°) = −0.4663(F = 2:−0.93 → 0;F = 3:−1.40 → −1)。列:基准俯仰 | F | 下沿 | 上沿
    [InlineData(2, 9, -99, 17)]
    [InlineData(2, 10, -99, 18)]
    [InlineData(2, 19, -99, 18)]
    [InlineData(2, 20, -99, 19)]
    [InlineData(2, 28, -99, 19)]
    [InlineData(2, 29, -100, 20)]
    [InlineData(2, 143, -103, 32)]
    [InlineData(2, 144, -104, 32)]
    [InlineData(-21, 2, -99, 17)]
    [InlineData(-21, 3, -100, 17)]
    [InlineData(-21, 4, -100, 16)]
    [InlineData(-21, 6, -101, 16)]
    [InlineData(-21, 7, -102, 15)]
    public void Cone_HeightWindowEdgesFollowTheTruncatedTanTimesF(int basePitch, int f, int zLow, int zHigh)
    {
        GunnerAimCone cone = StdCone(Mob(1, f + 944, 300, 60), basePitch);

        Assert.Equal(f, cone.F);
        Assert.Equal((zLow, zHigh), (cone.ZLow, cone.ZHigh));
    }

    // ------------------------------------------------------------------ 找最近目标:辅助

    private static GunnerAimFound FindRight(IReadOnlyList<GunnerAimTarget> targets, int basePitch = UpPitch, int bestIn = GunnerAutoAim.NoBest)
    {
        return GunnerAutoAim.FindTarget(targets, true, MuzzleX, MuzzleY, MuzzleZ, basePitch, bestIn);
    }

    private static (bool Found, int Index, int TargetId, int Distance, int Yaw, int Pitch) Shape(GunnerAimFound result)
    {
        return (result.Found, result.Index, result.TargetId, result.Distance, result.Yaw, result.Pitch);
    }

    // ------------------------------------------------------------------ 找最近目标:N-6 的 S 系列算例

    [Fact]
    public void Find_BothInCone_NearestWinsInEitherListOrder()
    {
        // 算例 S1a / S1b:近的 |dx| = 153、远的 263,锥形都过;选近的,与列表顺序无关
        var near = Mob(101, 1150, 300, 40);
        var far = Mob(102, 1260, 300, 40);

        // 同深度 → 偏航 0;瞄准点高度差 = 40 + ⅔·110(73)− 119 = −6,atan(−6/153) = −2.25° → 向零 −2,pitch = −2 − 基准 2 = −4
        Assert.Equal((true, 0, 101, 153, 0, -4), Shape(FindRight(new[] { near, far })));
        Assert.Equal((true, 1, 101, 153, 0, -4), Shape(FindRight(new[] { far, near })));
    }

    [Fact]
    public void Find_TieKeepsTheFirstInListOrder()
    {
        // 算例 S2a / S2b:两只 |dx| 都是 203(深度差 ±10),严格更近才替换 → 先出现的赢;换顺序换赢家
        var deeper = Mob(201, 1200, 310, 40);       // dy = +10:atan(10·100/29/203) = 9.6° → 9 → 夹到 +4
        var shallower = Mob(202, 1200, 290, 40);    // dy = −10 → −4

        // 俯仰:高度差 −6,atan(−6/203) = −1.69° → −1,pitch = −1 − 2 = −3
        Assert.Equal((true, 0, 201, 203, 4, -3), Shape(FindRight(new[] { deeper, shallower })));
        Assert.Equal((true, 0, 202, 203, -4, -3), Shape(FindRight(new[] { shallower, deeper })));
    }

    [Fact]
    public void Find_TieAmongThreeKeepsTheFirst_ButAStrictlyNearerLaterOneReplacesIt()
    {
        var a = Mob(211, 1200, 310, 40);
        var b = Mob(212, 1200, 290, 40);
        var c = Mob(213, 1200, 300, 40);
        var nearer = Mob(214, 1150, 300, 40);

        // 三只并列:取最先出现的,不管后面还有几个并列(深度差 10 → 偏航 +4;换成 c 打头则偏航 0)
        Assert.Equal((true, 0, 211, 203, 4, -3), Shape(FindRight(new[] { a, b, c })));
        Assert.Equal((true, 0, 213, 203, 0, -3), Shape(FindRight(new[] { c, b, a })));

        // 后面出现的严格更近者(153 < 203)替换前面的并列赢家
        Assert.Equal((true, 2, 214, 153, 0, -4), Shape(FindRight(new[] { a, b, nearer })));
    }

    [Fact]
    public void Find_NearestOutsideTheCone_IsSkippedForTheNextOne()
    {
        // 算例 S3:最近的基点太高(Z = 220,高度差 101 > 窗口上沿)锥形不过,次近的通过 → 选次近;
        // 锥形不过的目标不更新"最近",所以先后顺序都一样
        var tooHigh = Mob(301, 1150, 300, 220);
        var farther = Mob(302, 1300, 300, 40);

        // 远的:高度差 −6,atan(−6/303) = −1.13° → −1,pitch = −1 − 2 = −3
        Assert.Equal((true, 1, 302, 303, 0, -3), Shape(FindRight(new[] { tooHigh, farther })));
        Assert.Equal((true, 0, 302, 303, 0, -3), Shape(FindRight(new[] { farther, tooHigh })));
    }

    [Theory]
    // 算例 S4a / S4b:近的 |dx| = 153、远的 263,锥形都过。bestIn = −1 表示没有上限;其它值时 |dx| ≥ bestIn 的直接跳过(严格 >=,等于也跳过)
    [InlineData(-1, true)]
    [InlineData(1000, true)]
    [InlineData(264, true)]
    [InlineData(154, true)]     // S4a:153 < 154 通过;远的 263 ≥ 154 跳过
    [InlineData(153, false)]    // S4b:153 ≥ 153 跳过,远的也跳过 → 无目标(差一:154 能通过)
    [InlineData(152, false)]
    [InlineData(0, false)]
    public void Find_BestInGate_SkipsDistanceEqualToBestIn(int bestIn, bool found)
    {
        var near = Mob(401, 1150, 300, 40);
        var far = Mob(402, 1260, 300, 40);

        GunnerAimFound result = FindRight(new[] { near, far }, UpPitch, bestIn);

        Assert.Equal(found ? (true, 0, 401, 153, 0, -4) : (false, -1, -1, -1, 0, 0), Shape(result));
    }

    [Theory]
    // bestIn = 0:连 |dx| = 0 的目标也被跳过(0 ≥ 0);只有 −1 才是"没有上限"。bestIn = 1:0 < 1,通过
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Find_BestInGate_AppliesToAZeroDistanceTargetToo(int bestIn, bool found)
    {
        GunnerAimFound result = FindRight(new[] { Mob(411, MuzzleX, 300, 40) }, UpPitch, bestIn);

        Assert.Equal(found, result.Found);
    }

    [Fact]
    public void Find_SkipsNonHostileAndDeadTargets()
    {
        // 算例 S5:非敌对(|dx| = 103)、已死(123)的都不算,选到第三只。
        // (算例里的第四只"被动物体"原版靠种类位滤掉,这里由调用方不放进列表,见 GunnerAimTarget 的说明)
        var friendly = Mob(501, 1100, 300, 40, hostile: false);
        var dead = Mob(502, 1120, 300, 40, dead: true);
        var enemy = Mob(503, 1200, 300, 40);

        Assert.Equal((true, 2, 503, 203, 0, -3), Shape(FindRight(new[] { friendly, dead, enemy })));
    }

    [Theory]
    // 两个标志各自单独起作用:必须"敌对且活着"
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void Find_AliveHostileIsRequired_EachFlagAlone(bool hostile, bool dead, bool found)
    {
        GunnerAimFound result = FindRight(new[] { Mob(511, 1200, 300, 40, hostile: hostile, dead: dead) });

        Assert.Equal(found, result.Found);
    }

    [Fact]
    public void Find_TargetBehindTheMuzzleFailsTheCone_AndTheFrontOneIsPicked()
    {
        // 算例 S6:身后的 |dx| = 97 更近,但 F = 900 + 36 − 997 + 17 = −44 < 0,锥形不过;选前方的
        var behind = Mob(601, 900, 300, 40);
        var front = Mob(602, 1300, 300, 40);

        Assert.Equal((true, 1, 602, 303, 0, -3), Shape(FindRight(new[] { behind, front })));
    }

    [Fact]
    public void Find_FacingLeft_MirrorsFacingRight()
    {
        // 算例 S7:S1a 的镜像——出膛点 903,近的在 750、远的在 640,朝左;结果与 S1a 完全一样
        var near = Mob(701, 750, 300, 40);
        var far = Mob(702, 640, 300, 40);

        GunnerAimFound result = GunnerAutoAim.FindTarget(new[] { near, far }, false, 903, MuzzleY, MuzzleZ, UpPitch, GunnerAutoAim.NoBest);

        Assert.Equal((true, 0, 701, 153, 0, -4), Shape(result));
    }

    [Fact]
    public void Find_ZeroDistanceTarget_WinsAndKeepsZeroCorrections()
    {
        // 算例 S8:|dx| = 0 的目标(出膛点正上 / 正下)永远最近;best == 0 时偏航、俯仰都记 0(没有除零),但仍返回这个目标
        var onTop = Mob(801, MuzzleX, 300, 40);
        var far = Mob(802, 1200, 300, 40);
        Assert.Equal((true, 0, 801, 0, 0, 0), Shape(FindRight(new[] { onTop, far })));

        // 后出现的 0 严格比先出现的 203 更近 → 替换
        Assert.Equal((true, 1, 801, 0, 0, 0), Shape(FindRight(new[] { far, onTop })));

        // 深度差 30、高度差 −6 都不为 0 也一样:best == 0 时修正量不是"目标角度",是 0
        Assert.Equal((true, 0, 803, 0, 0, 0), Shape(FindRight(new[] { Mob(803, MuzzleX, 330, 40) })));

        // 两只都在 0 距离:严格更近才替换,后者不换
        Assert.Equal((true, 0, 801, 0, 0, 0), Shape(FindRight(new[] { onTop, Mob(804, MuzzleX, 310, 40) })));
    }

    [Fact]
    public void Find_ShortMonsterIsOnlyInTheDownCone()
    {
        // 算例 S9 / S9':矮怪(脚在地面、h = 60):上基准(+2)无目标,下基准(−21)命中,
        // 高度差 = 0 + ⅔·60(40)− 119 = −79,atan(−79/303) = −14.6° → −14,pitch = −14 + 21 = 7 → 夹到 +4
        var shortMob = Mob(901, 1300, 300, 0, 60);

        Assert.Equal((false, -1, -1, -1, 0, 0), Shape(FindRight(new[] { shortMob }, UpPitch)));
        Assert.Equal((true, 0, 901, 303, 0, 4), Shape(FindRight(new[] { shortMob }, DownPitch)));
    }

    [Fact]
    public void Find_EmptyOrMissingList_FindsNothing()
    {
        Assert.Equal((false, -1, -1, -1, 0, 0), Shape(FindRight(Array.Empty<GunnerAimTarget>())));
        Assert.Equal((false, -1, -1, -1, 0, 0), Shape(FindRight(null)));
    }

    [Fact]
    public void Find_DistanceKeyIsOnlyTheHorizontalGap_NotTheThreeDimensionalDistance()
    {
        // 距离键只看 |dx|:offAxis 的 |dx| = 153,但深度差 30、高度差 −100(三维距离约 187);
        // onAxis 的 |dx| = 170,深度、高度都对齐(三维距离 170)。两只都在锥形里,选 |dx| 小的 offAxis
        var offAxis = Mob(1001, 1150, 330, 19);
        var onAxis = Mob(1002, 1167, 300, 40);

        // offAxis:偏航 atan(30·100/29/153) = 34° → 夹到 +4;瞄准点高度差 = 19 + 73 − 119 = −27,atan(−27/153) = −10° → −12 → 夹 −4
        Assert.Equal((true, 0, 1001, 153, 4, -4), Shape(FindRight(new[] { offAxis, onAxis })));
        Assert.Equal((true, 1, 1001, 153, 4, -4), Shape(FindRight(new[] { onAxis, offAxis })));
    }

    // ------------------------------------------------------------------ 找最近目标:修正量(N-6 的 R 系列算例与差一对照)

    [Theory]
    // 列:名称 | 朝右 | 出膛点 | 目标 | h | A | B | 基准俯仰 | yaw | pitch | best(= |dx|)
    [InlineData("R1", true, 997, 300, 119, 1300, 306, 60, 110, 36, 14, 2, 3, 0, 303)]
    [InlineData("R2", false, 903, 300, 119, 600, 306, 60, 110, 36, 14, 2, 3, 0, 303)]
    [InlineData("R3", true, 997, 300, 119, 1300, 300, 0, 60, 36, 14, -21, 0, 4, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 300, 60, 110, 36, 14, 2, 0, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 303, 60, 110, 36, 14, 2, 1, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 297, 60, 110, 36, 14, 2, -1, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 307, 60, 110, 36, 14, 2, 4, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 308, 60, 110, 36, 14, 2, 4, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 292, 60, 110, 36, 14, 2, -4, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 330, 60, 110, 36, 14, 2, 4, 0, 303)]
    [InlineData("R5", true, 997, 300, 119, 1300, 270, 60, 110, 36, 14, 2, -4, 0, 303)]
    [InlineData("R6", true, 997, 300, 119, 997, 300, 60, 110, 36, 14, 2, 0, 0, 0)]
    public void Find_OracleExamples_DistanceAndCorrectionsMatch(
        string name, bool facingRight, int mx, int my, int mz, int tx, int ty, int tz, int height, int halfWidth, int halfDepth, int basePitch,
        int yaw, int pitch, int best)
    {
        var target = Mob(1, tx, ty, tz, height, halfWidth, halfDepth);

        GunnerAimFound result = GunnerAutoAim.FindTarget(new[] { target }, facingRight, mx, my, mz, basePitch, GunnerAutoAim.NoBest);

        Assert.True(result.Found, $"算例 {name}:目标应在锥形里");
        Assert.Equal((best, yaw, pitch), (result.Distance, result.Yaw, result.Pitch));
    }

    [Fact]
    public void Find_OracleExampleR4_ShortMonsterWithTheUpBasePitchFindsNothing()
    {
        // 算例 R4:与 C6 同场景(矮怪、上基准):锥形不过 → 无目标
        Assert.False(FindRight(new[] { Mob(1, 1300, 300, 0, 60) }, UpPitch).Found);
    }

    [Theory]
    // N-6 的"各 (pitch, bp) 组合"索引表:每个修正值在两个基准俯仰下各一个样例(M = (997, 300, 119),朝右,A = 36,B = 14,同深度 → 偏航 0)
    // 列:pitch | 基准俯仰 | 目标 Tx, Ty, Tz | h
    [InlineData(-4, -21, 1150, 300, -60, 90)]
    [InlineData(-4, 2, 1450, 300, -50, 180)]
    [InlineData(-3, -21, 1300, 300, -60, 60)]
    [InlineData(-3, 2, 1450, 300, -16, 180)]
    [InlineData(-2, -21, 1300, 300, -55, 60)]
    [InlineData(-2, 2, 1450, 300, -8, 180)]
    [InlineData(-1, -21, 1300, 300, -49, 60)]
    [InlineData(-1, 2, 1150, 300, 2, 180)]
    [InlineData(0, -21, 1300, 300, -60, 90)]
    [InlineData(0, 2, 1150, 300, 5, 180)]
    [InlineData(1, -21, 1150, 300, -59, 180)]
    [InlineData(1, 2, 1150, 300, 8, 180)]
    [InlineData(2, -21, 1300, 300, -60, 110)]
    [InlineData(2, 2, 1150, 300, 10, 180)]
    [InlineData(3, -21, 1300, 300, -58, 110)]
    [InlineData(3, 2, 1150, 300, 13, 180)]
    [InlineData(4, -21, 1450, 300, -60, 60)]
    [InlineData(4, 2, 1150, 300, 16, 180)]
    public void Find_OracleExamples_EveryPitchValueAtBothBasePitches(int pitch, int basePitch, int tx, int ty, int tz, int height)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, tx, ty, tz, height) }, basePitch);

        Assert.True(result.Found);
        Assert.Equal((0, pitch), (result.Yaw, result.Pitch));
    }

    [Theory]
    // 标准场景 T = (1300, 300 + dy, 60):|dx| = 303,瞄准点高度差 = 60 + 73 − 119 = 14 → 2.6° → 2,pitch = 2 − 2 = 0,只看偏航。
    // 偏航 = 向零截断(atan(dy·100/29/303) 的度数),夹到 ±4;深度更大(dy > 0)为正
    [InlineData(-30, -4)]   // −18.9°
    [InlineData(-9, -4)]    // −5.85° → −5 → 夹到 −4
    [InlineData(-8, -4)]    // −5.20° → −5 → 夹到 −4(第一个越界的)
    [InlineData(-7, -4)]    // −4.56° → −4(正好不用夹)
    [InlineData(-6, -3)]    // −3.91° → −3(向零,不是 −4)
    [InlineData(-3, -1)]    // −1.96° → −1(向零,不是 −2)
    [InlineData(-2, -1)]    // −1.30° → −1
    [InlineData(-1, 0)]     // −0.65° → 0(向零,不是 −1)
    [InlineData(0, 0)]
    [InlineData(1, 0)]      // +0.65° → 0
    [InlineData(2, 1)]      // +1.30° → 1
    [InlineData(3, 1)]
    [InlineData(6, 3)]      // +3.91° → 3(向零,不是 4)
    [InlineData(7, 4)]      // +4.56° → 4(正好)
    [InlineData(8, 4)]      // +5.20° → 5 → 夹到 4(第一个越界的)
    [InlineData(9, 4)]
    [InlineData(30, 4)]
    public void Find_Yaw_TruncatesTowardZeroAndClampsAtFour(int dy, int yaw)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, 1300, 300 + dy, 60) });

        Assert.Equal((303, yaw, 0), (result.Distance, result.Yaw, result.Pitch));
    }

    [Theory]
    // 标准场景 T = (1300, 300, Z):|dx| = 303,瞄准点高度差 dze = Z + 73 − 119 = Z − 46;
    // pitch = 向零截断(atan(dze/303) 的度数)− 基准俯仰 2,夹到 ±4;偏航恒 0(同深度)
    [InlineData(8, -4)]     // dze = −38:−7.1° → −7 → −9 → 夹到 −4
    [InlineData(30, -4)]    // dze = −16:−3.02° → −3 → −5 → 夹到 −4(第一个越界的)
    [InlineData(31, -4)]    // dze = −15:−2.83° → −2 → −4(正好)
    [InlineData(35, -4)]    // dze = −11:−2.08° → −2 → −4
    [InlineData(36, -3)]    // dze = −10:−1.89° → −1 → −3(向零,不是 −2)
    [InlineData(40, -3)]    // dze = −6:−1.13° → −1 → −3
    [InlineData(41, -2)]    // dze = −5:−0.95° → 0 → −2(向零,不是 −3)
    [InlineData(46, -2)]    // dze = 0
    [InlineData(51, -2)]    // dze = 5:+0.95° → 0 → −2
    [InlineData(52, -1)]    // dze = 6:+1.13° → 1 → −1
    [InlineData(60, 0)]     // dze = 14:+2.65° → 2 → 0
    [InlineData(71, 2)]     // dze = 25:+4.72° → 4 → 2
    [InlineData(72, 2)]     // dze = 26:+4.90° → 4 → 2
    [InlineData(73, 3)]     // dze = 27:+5.09° → 5 → 3
    [InlineData(77, 3)]     // dze = 31:+5.84° → 5 → 3
    [InlineData(78, 4)]     // dze = 32:+6.03° → 6 → 4(正好)
    [InlineData(83, 4)]     // dze = 37:+6.96° → 6 → 4
    [InlineData(84, 4)]     // dze = 38:+7.15° → 7 → 5 → 夹到 4(第一个越界的)
    [InlineData(173, 4)]    // dze = 127:+22.7° → 夹到 4
    public void Find_Pitch_TruncatesTowardZeroAndClampsAtFour(int tz, int pitch)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, 1300, 300, tz) });

        Assert.Equal((303, 0, pitch), (result.Distance, result.Yaw, result.Pitch));
    }

    [Theory]
    // 卡在整数度边界两侧的偏航:弧度转度要用精确的 π(不是 3.14),深度差或距离差 1 就翻边。场景 T = (997 + 距离, 300 + dy, 60):|dx| = 距离。
    // 偏航 = 向零截断(atan(dy·100/29/|dx|) 的度数);tan 4° = 0.069927、tan 3° = 0.052408、tan 2° = 0.034921、tan 1° = 0.017455。列:|dx| | 深度差 dy | 偏航
    [InlineData(148, 3, 3)]     // 0.069897 < tan 4°:3.998° → 3(不是 4)
    [InlineData(148, -3, -3)]
    [InlineData(329, 5, 2)]     // 0.052405 < tan 3°:2.9999° → 2(不是 3)
    [InlineData(329, -5, -2)]
    [InlineData(395, 4, 1)]     // 0.034919 < tan 2°:1.9999° → 1(不是 2)
    [InlineData(395, -4, -1)]
    [InlineData(395, 2, 1)]     // 0.017460 > tan 1°:1.0003° → 1
    [InlineData(395, -2, -1)]
    [InlineData(296, 3, 2)]     // 0.034949 > tan 2°:2.0016° → 2(不是 1)
    [InlineData(296, -3, -2)]
    [InlineData(493, 10, 4)]    // 0.069945 > tan 4°:4.001° → 4
    [InlineData(493, -10, -4)]
    public void Find_Yaw_JustBelowOrAboveAWholeDegreeStaysOnItsSide(int best, int dy, int yaw)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, MuzzleX + best, MuzzleY + dy, 60) });

        Assert.True(result.Found);
        Assert.Equal((best, yaw), (result.Distance, result.Yaw));
    }

    [Theory]
    // 距离 1(目标就在出膛点前一格)不是"距离 0"的特例:只有 |dx| = 0 才把两个修正记 0(防除零);|dx| = 1 照常算,角度接近 90° → 夹到 ±4。
    // 场景 T = (998, 300 + dy, tz):F = 54,深度窗口 [−32, 32]、高度窗口 [−100, 22] 都够得着;瞄准点高度差 dze = tz + 73 − 119。列:dy | tz | 偏航 | 俯仰
    [InlineData(5, 60, 4, 4)]       // atan(5·100/29/1) = 86.7° → 夹到 4;dze = 14:atan(14) = 85.9° → 85 → 85 − 2 → 夹到 4
    [InlineData(-5, 60, -4, 4)]
    [InlineData(5, 30, 4, -4)]      // dze = −16:−86.4° → −86 → 夹到 −4
    [InlineData(-5, 30, -4, -4)]
    [InlineData(0, 60, 0, 4)]       // 深度同层:偏航 0,俯仰照常算
    [InlineData(0, 30, 0, -4)]
    public void Find_DistanceOfOne_IsNotTheZeroDistanceSpecialCase(int dy, int tz, int yaw, int pitch)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, MuzzleX + 1, MuzzleY + dy, tz) });

        Assert.True(result.Found);
        Assert.Equal((1, yaw, pitch), (result.Distance, result.Yaw, result.Pitch));
    }

    [Theory]
    // 卡在整数度边界两侧的俯仰。场景 T = (997 + 距离, 300, dze + 46):h = 110 → ⅔h = 73,瞄准点高度差 = dze + 46 + 73 − 119 = dze;基准俯仰 2。
    // pitch = 向零截断(atan(dze/|dx|) 的度数)− 2,夹到 ±4。列:|dx| | 高度差 dze | pitch
    [InlineData(186, 13, 1)]    // 0.069892 < tan 4°:3.998° → 3 → 1(不是 4 → 2)
    [InlineData(143, 10, 2)]    // 0.069930 > tan 4°:4.0002° → 4 → 2
    [InlineData(248, 13, 1)]    // 0.052419 > tan 3°:3.0007° → 3 → 1
    [InlineData(229, 12, 0)]    // 0.052402 < tan 3°:2.9997° → 2 → 0(不是 3 → 1)
    [InlineData(229, 8, 0)]     // 0.034934 > tan 2°:2.0008° → 2 → 0
    [InlineData(315, 11, -1)]   // 0.0349206 < tan 2°(0.0349208):1.99999° → 1 → −1(不是 2 → 0)
    [InlineData(401, 14, -1)]   // 0.034913 < tan 2°:1.9995° → 1 → −1
    [InlineData(229, 4, -1)]    // 0.017467 > tan 1°:1.0007° → 1 → −1
    [InlineData(315, -11, -3)]  // −1.99999° → −1 → −3(向零,不是 −2 → −4)
    [InlineData(401, -14, -3)]
    [InlineData(229, -4, -3)]   // −1.0007° → −1 → −3
    [InlineData(229, -8, -4)]   // −2.0008° → −2 → −4
    public void Find_Pitch_JustBelowOrAboveAWholeDegreeStaysOnItsSide(int best, int dze, int pitch)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, MuzzleX + best, MuzzleY, dze + 46) });

        Assert.True(result.Found);
        Assert.Equal((best, pitch), (result.Distance, result.Pitch));
    }

    [Theory]
    // 瞄准点 = 脚底 + ⅔h,⅔h 是整数除法向零。每组两行卡在 1° 的边界上(高度差 5 → 0.95° → 0 → pitch −2;高度差 6 → 1.13° → 1 → pitch −1),
    // 所以 ⅔h 多算或少算 1 都会翻到另一边
    [InlineData(112, 50, -2)]   // ⅔·112 = 74.67 → 74(不是 75):dze = 50 + 74 − 119 = 5
    [InlineData(112, 51, -1)]   // dze = 6
    [InlineData(1, 124, -2)]    // ⅔ → 0(不是 1):dze = 124 + 0 − 119 = 5
    [InlineData(1, 125, -1)]    // dze = 6
    [InlineData(-4, 126, -2)]   // 负高度(不会出现,只钉整数除法向零):−8/3 = −2.67 → −2(不是 −3):dze = 126 − 2 − 119 = 5
    [InlineData(-4, 127, -1)]   // dze = 6
    public void Find_PitchAimPointIsTwoThirdsOfHeightTowardZero(int height, int tz, int pitch)
    {
        GunnerAimFound result = FindRight(new[] { Mob(1, 1300, 300, tz, height) });

        Assert.True(result.Found);
        Assert.Equal(pitch, result.Pitch);
    }

    // ------------------------------------------------------------------ 出膛查询点

    [Theory]
    // 查询点 = 主角 + "上射出生点行"(男 (47, 0, 119) / 女 (45, 0, 104));上、下姿势共用同一行(不是各自的出生点行);
    // 终结弹步再加所查姿势的额外量:男上 (38, −7)、男下 (34, −5)、女上 (46, −6)、女下 (46, −5)(只加 x、z)。朝左时 x 整体取负,y、z 不变。
    // 列:主角 X, Y, Z | 朝左 | 女 | 下姿势 | 终结弹 || 期望 x, y, z
    // —— 主角 (950, 300, 0):N-6 算例 H1(男,上 / 下同点)、H9(终结弹上 / 下不同点)、H10(朝左)、H11(女)
    [InlineData(950, 300, 0, false, false, false, false, 997, 300, 119)]
    [InlineData(950, 300, 0, false, false, true, false, 997, 300, 119)]
    [InlineData(950, 300, 0, true, false, false, false, 903, 300, 119)]
    [InlineData(950, 300, 0, true, false, true, false, 903, 300, 119)]
    [InlineData(950, 300, 0, false, false, false, true, 1035, 300, 112)]
    [InlineData(950, 300, 0, false, false, true, true, 1031, 300, 114)]
    [InlineData(950, 300, 0, true, false, false, true, 865, 300, 112)]
    [InlineData(950, 300, 0, true, false, true, true, 869, 300, 114)]
    [InlineData(950, 300, 0, false, true, false, false, 995, 300, 104)]
    [InlineData(950, 300, 0, false, true, true, false, 995, 300, 104)]
    [InlineData(950, 300, 0, true, true, false, false, 905, 300, 104)]
    [InlineData(950, 300, 0, true, true, true, false, 905, 300, 104)]
    [InlineData(950, 300, 0, false, true, false, true, 1041, 300, 98)]
    [InlineData(950, 300, 0, false, true, true, true, 1041, 300, 99)]
    [InlineData(950, 300, 0, true, true, false, true, 859, 300, 98)]
    [InlineData(950, 300, 0, true, true, true, true, 859, 300, 99)]
    // —— 主角 (−120, 41, 23):坐标各不相同,防 x / y / z 串用
    [InlineData(-120, 41, 23, false, false, false, false, -73, 41, 142)]
    [InlineData(-120, 41, 23, false, false, true, false, -73, 41, 142)]
    [InlineData(-120, 41, 23, true, false, false, false, -167, 41, 142)]
    [InlineData(-120, 41, 23, true, false, true, false, -167, 41, 142)]
    [InlineData(-120, 41, 23, false, false, false, true, -35, 41, 135)]
    [InlineData(-120, 41, 23, false, false, true, true, -39, 41, 137)]
    [InlineData(-120, 41, 23, true, false, false, true, -205, 41, 135)]
    [InlineData(-120, 41, 23, true, false, true, true, -201, 41, 137)]
    [InlineData(-120, 41, 23, false, true, false, false, -75, 41, 127)]
    [InlineData(-120, 41, 23, false, true, true, false, -75, 41, 127)]
    [InlineData(-120, 41, 23, true, true, false, false, -165, 41, 127)]
    [InlineData(-120, 41, 23, true, true, true, false, -165, 41, 127)]
    [InlineData(-120, 41, 23, false, true, false, true, -29, 41, 121)]
    [InlineData(-120, 41, 23, false, true, true, true, -29, 41, 122)]
    [InlineData(-120, 41, 23, true, true, false, true, -211, 41, 121)]
    [InlineData(-120, 41, 23, true, true, true, true, -211, 41, 122)]
    public void QueryPoint_IsTheHeroPlusTheUpRowPlusTheStanceFinisherExtras(
        int heroX, int heroY, int heroZ, bool facingLeft, bool female, bool downStance, bool finisher, int x, int y, int z)
    {
        GunnerAutoAim.QueryPoint(heroX, heroY, heroZ, facingLeft, female, downStance, finisher, out int qx, out int qy, out int qz);

        Assert.Equal((x, y, z), (qx, qy, qz));
    }

    // ------------------------------------------------------------------ 地面选姿势:辅助

    // 主角中心 (950, 300, 0),朝右,男性;基准俯仰上 +2、下 −21;查询点见上面的表(无终结弹时 (997, 300, 119))
    private const int HeroX = 950;
    private const int HeroY = 300;
    private const int HeroZ = 0;

    private static GunnerAimPick PickGround(
        IReadOnlyList<GunnerAimTarget> targets,
        bool facingLeft = false,
        bool female = false,
        int dirX = 0,
        int dirY = 0,
        bool finisher = false,
        int? upPitch = UpPitch,
        int? downPitch = DownPitch)
    {
        return GunnerAutoAim.Pick(targets, HeroX, HeroY, HeroZ, facingLeft, female, dirX, dirY, finisher, upPitch, downPitch);
    }

    private static (GunnerAimPose Pose, int Yaw, int Pitch, int TargetId) Shape(GunnerAimPick pick)
    {
        return (pick.Pose, pick.Yaw, pick.Pitch, pick.TargetId);
    }

    // 矮怪(脚在地面,h = 60,只落在下姿势的锥里)与中高度怪(悬空 Z = 60,h = 110,只落在上姿势的锥里),都在 X = 1300
    private static GunnerAimTarget ShortMob(int id, int x = 1300) => Mob(id, x, 300, 0, 60);

    private static GunnerAimTarget MidMob(int id, int x = 1300) => Mob(id, x, 300, 60);

    // ------------------------------------------------------------------ 地面选姿势:N-6 的 H 系列算例(单次选择)

    [Fact]
    public void Pick_NoDirectionKey_OnlyAShortMonster_ChoosesDown()
    {
        // 算例 H1:无方向键 → 上下都查;矮怪不在上锥里(高度窗口 [−74, 54] 够不到脚底 −119),在下锥里 → 选下;
        // 下:高度差 = ⅔·60(40)− 119 = −79,atan(−79/303) = −14.6° → −14,pitch = −14 + 21 = 7 → 夹到 +4
        Assert.Equal((GunnerAimPose.Down, 0, 4, 11), Shape(PickGround(new[] { ShortMob(11) })));
    }

    [Fact]
    public void Pick_NoDirectionKey_OnlyAMidHeightMonster_ChoosesUp()
    {
        // 算例 H2:中高度怪在上锥里(高度差 60 + 73 − 119 = 14 → 2.6° → 2,pitch = 2 − 2 = 0),下锥的窗口 [−265, −91] 太低 → 选上
        Assert.Equal((GunnerAimPose.Up, 0, 0, 12), Shape(PickGround(new[] { MidMob(12) })));
    }

    [Fact]
    public void Pick_SameTargetWithEqualAbsPitch_KeepsUp()
    {
        // 算例 H3:高个怪(h = 150,脚在地面)两个锥都命中,同一个目标;上 pitch = −4、下 pitch = +4,|4| < |−4| 不成立(严格小于)→ 保持上
        var tall = Mob(13, 1300, 300, 0, 150);

        Assert.Equal((GunnerAimPose.Up, 0, -4, 13), Shape(PickGround(new[] { tall })));
    }

    [Fact]
    public void Pick_SameTargetWithSmallerAbsPitchDown_ChoosesDown()
    {
        // 算例 H3b:同上,下基准改成 −5:下的高度差 = 0 + ⅔·150(100)− 119 = −19,atan(−19/303) = −3.6° → −3,pitch = −3 − (−5) = +2;
        // 上 pitch 仍是 −4,|2| < |−4| → 改选下
        var tall = Mob(13, 1300, 300, 0, 150);

        Assert.Equal((GunnerAimPose.Down, 0, 2, 13), Shape(PickGround(new[] { tall }, downPitch: -5)));
    }

    [Fact]
    public void Pick_SameTargetWithLargerAbsPitchDown_KeepsUp()
    {
        // 上、下都命中同一个高个怪(Z = 24,h = 140):上 pitch = −2,下 pitch 夹到 +4;|4| < |−2| 不成立 → 保持上,修正取上的
        var tall = Mob(14, 1300, 300, 24, 140);

        Assert.Equal((GunnerAimPose.Up, 0, -2, 14), Shape(PickGround(new[] { tall })));
    }

    [Theory]
    // 同一个目标上下两次都命中时,下赢 = 下的 |pitch| 严格小于上的 |pitch|(两边都取绝对值,与正负无关;相等保持上)。
    // 场景:目标的瞄准点正好与出膛点同高(俯仰角 0° → 截断 0),所以 pitch = −基准俯仰,可以直接指定两个 pitch(上基准 = −上 pitch,下基准 = −下 pitch):
    // T = (1300, 304, 79),h = 60:⅔h = 40,瞄准点高度差 = 79 + 40 − 119 = 0,|dx| = 303;深度差 +4 → 偏航 2(上 / 下两种结果都要带着所查询的偏航)。
    // 列:上 pitch | 下 pitch | 结果姿势 | 结果 pitch
    [InlineData(0, -1, GunnerAimPose.Up, 0)]        // |−1| < |0| 不成立 → 保持上(下的 pitch 不取绝对值会写成 −1 < 0 而误选下)
    [InlineData(1, -1, GunnerAimPose.Up, 1)]        // 绝对值相等 → 保持上
    [InlineData(1, -2, GunnerAimPose.Up, 1)]
    [InlineData(2, -1, GunnerAimPose.Down, -1)]     // |−1| < |2| → 选下
    [InlineData(-1, 1, GunnerAimPose.Up, -1)]
    [InlineData(-2, 1, GunnerAimPose.Down, 1)]      // |1| < |−2| → 选下(上的 pitch 不取绝对值会写成 1 < −2 而误保持上)
    [InlineData(0, 0, GunnerAimPose.Up, 0)]
    [InlineData(0, 1, GunnerAimPose.Up, 0)]
    [InlineData(3, 3, GunnerAimPose.Up, 3)]
    [InlineData(-3, -3, GunnerAimPose.Up, -3)]
    [InlineData(4, -4, GunnerAimPose.Up, 4)]
    [InlineData(-4, 4, GunnerAimPose.Up, -4)]
    [InlineData(3, -2, GunnerAimPose.Down, -2)]
    [InlineData(-3, 2, GunnerAimPose.Down, 2)]
    public void Pick_SameTarget_DownWinsOnlyWithAStrictlySmallerAbsolutePitch(int upPitch, int downPitch, GunnerAimPose pose, int pitch)
    {
        var target = Mob(7, 1300, 304, 79, 60);

        Assert.Equal((pose, 2, pitch, 7), Shape(PickGround(new[] { target }, upPitch: -upPitch, downPitch: -downPitch)));
    }

    [Fact]
    public void Pick_DownFindsANearerTargetThanTheUpOne_ChoosesDown()
    {
        // 算例 H4:远处中高度怪(上命中,upDist = |950 − 1450| = 500)+ 近处矮怪(下命中,距离 |1200 − 997| = 203 < 501):不是同一个目标 → 选下;
        // 矮怪:高度差 −79,|dx| = 203:atan(−79/203) = −21.3° → −21,pitch = −21 + 21 = 0
        var farMid = MidMob(15, 1450);
        var nearShort = ShortMob(16, 1200);

        Assert.Equal((GunnerAimPose.Down, 0, 0, 16), Shape(PickGround(new[] { farMid, nearShort })));
    }

    [Fact]
    public void Pick_DownTargetBeyondTheUpDistanceGate_KeepsUp()
    {
        // 算例 H4b:近处中高度怪(上命中,upDist = |950 − 1150| = 200)+ 远处矮怪(|1450 − 997| = 453 ≥ 201):下查询的距离门把远矮怪跳过 → 选上;
        // 上:高度差 = 60 + 73 − 119 = 14,|dx| = 153,atan(14/153) = 5.2° → 5,pitch = 5 − 2 = +3
        var nearMid = MidMob(17, 1150);
        var farShort = ShortMob(18, 1450);

        Assert.Equal((GunnerAimPose.Up, 0, 3, 17), Shape(PickGround(new[] { nearMid, farShort })));
    }

    [Fact]
    public void Pick_SameTargetLaterInTheList_StillCountsAsTheSameTarget_AndKeepsUp()
    {
        // 同 H3(高个怪两个锥都命中,|4| < |−4| 不成立 → 保持上),但高个怪排在列表第二位,前面有个够不着的怪(在主角身后,两个锥都不命中):
        // 上、下查到的都是下标 1 → 仍是"同一个目标",相等的绝对值保持上;不能把上目标的下标当成固定的 0
        var behind = Mob(40, 100, 300, 0, 60);
        var tall = Mob(13, 1300, 300, 0, 150);

        Assert.Equal((GunnerAimPose.Up, 0, -4, 13), Shape(PickGround(new[] { behind, tall })));
    }

    [Fact]
    public void Pick_DownTargetEarlierInTheListThanTheUpOne_IsADifferentTarget_AndWins()
    {
        // 下查到的矮怪(X = 1300,深度差 −4 → 偏航 −2,下 pitch +4)排在列表第一位;上查到的中高度怪(X = 1450,深度差 +4 → 偏航 +1,上 pitch −1)排第二位:
        // 下标不同 = 不是同一个目标 → 不比 pitch(|4| < |−1| 不成立),直接选下,偏航与 pitch 取下查询的;上目标的下标必须是真实下标,不能固定成 0
        var shortMob = Mob(31, 1300, 296, 0, 60);
        var farMid = Mob(32, 1450, 304, 60);

        Assert.Equal((GunnerAimPose.Down, -2, 4, 31), Shape(PickGround(new[] { shortMob, farMid })));
    }

    [Fact]
    public void Pick_ForwardKey_QueriesOnlyUp()
    {
        // 算例 H5:按住朝向方向键 → 只查上;只有矮怪(上够不到)→ 上无目标,修正 0,仍选上
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(new[] { ShortMob(19) }, dirX: 1)));
    }

    [Fact]
    public void Pick_DownKeyWithoutAnyTarget_StillChoosesDownWithZeroCorrections()
    {
        // 算例 H6:按住 ↓(没有前进键)→ 只查下;什么怪都没有也返回"下",修正 0
        Assert.Equal((GunnerAimPose.Down, 0, 0, -1), Shape(PickGround(Array.Empty<GunnerAimTarget>(), dirY: 1)));
    }

    [Fact]
    public void Pick_DownKey_QueriesOnlyDown()
    {
        // 算例 H6b:按住 ↓,只有中高度怪(上能命中,但下锥窗口太低)→ 只查下 → 无目标;仍选下,修正 0,没有目标编号
        Assert.Equal((GunnerAimPose.Down, 0, 0, -1), Shape(PickGround(new[] { MidMob(20) }, dirY: 1)));
    }

    [Fact]
    public void Pick_NoDownBasePitch_ReturnsUndecided()
    {
        // 算例 H8:没有下姿势的基准俯仰(没有下射发射器),上也没目标 → 返回"未定"(−1),修正 0;接线时未定按上处理
        Assert.Equal((GunnerAimPose.Undecided, 0, 0, -1), Shape(PickGround(new[] { ShortMob(21) }, downPitch: null)));
    }

    [Fact]
    public void Pick_FinisherStep_UsesTheFinisherQueryPoints()
    {
        // 算例 H9:终结弹步,查询点上 (1035, 300, 112)、下 (1031, 300, 114)(见查询点表);同一只中高度怪,
        // 上:|dx| = 1300 − 1035 = 265,高度差 = 60 + 73 − 112 = 21,atan(21/265) = 4.5° → 4,pitch = 4 − 2 = +2(非终结弹的 H2 是 0)
        Assert.Equal((GunnerAimPose.Up, 0, 2, 22), Shape(PickGround(new[] { MidMob(22) }, finisher: true)));
    }

    [Fact]
    public void Pick_FacingLeft_MirrorsTheDownChoice()
    {
        // 算例 H10:H1 的镜像——朝左,矮怪在 600(= 1900 − 1300),查询点 (903, 300, 119);结论与 H1 相同
        Assert.Equal((GunnerAimPose.Down, 0, 4, 23), Shape(PickGround(new[] { ShortMob(23, 600) }, facingLeft: true)));
    }

    [Fact]
    public void Pick_Female_UsesTheFemaleRow_AndStillChoosesDownForTheShortMonster()
    {
        // 算例 H11:女性(查询点 (995, 300, 104))同 H1 → 选下,pitch +4
        Assert.Equal((GunnerAimPose.Down, 0, 4, 24), Shape(PickGround(new[] { ShortMob(24) }, female: true)));
    }

    // ------------------------------------------------------------------ 地面选姿势:N-6 的时间线算例(P1–P4,一轮连发里的四次选择)

    [Fact]
    public void Pick_OneBurstTimeline_P1ToP4()
    {
        var shortOne = Mob(31, 1300, 300, 0, 60);         // S:矮怪,脚在地面
        var shortOneMoved = Mob(31, 1250, 308, 0, 60);    // S 走近到 (1250, 308, 0)
        var mid = Mob(32, 1450, 300, 60);                 // M:中等高度怪,悬空 z = 60,后来才出现在 (1450, 300, 60)

        // P1(挥击 1 最后一帧,键按着、无方向键):只有 S → 上够不到、下命中:下,pitch +4
        Assert.Equal((GunnerAimPose.Down, 0, 4, 31), Shape(PickGround(new[] { shortOne })));

        // P2(连发步 tB):S 走近且深了 8,M 出现:上命中 M(upDist = 500),下的距离门 501,S 的 |dx| = 253 → 下赢;
        // 偏航 = atan(8·100/29/253) = 6.2° → 夹到 +4,俯仰 = atan(−79/253) = −17.3° → −17,pitch = −17 + 21 = 4
        Assert.Equal((GunnerAimPose.Down, 4, 4, 31), Shape(PickGround(new[] { shortOneMoved, mid })));

        // P3(S 被打死,只剩 M):上命中 M:高度差 = 60 + 73 − 119 = 14,atan(14/453) = 1.8° → 1,pitch = 1 − 2 = −1;下不命中 → 上
        Assert.Equal((GunnerAimPose.Up, 0, -1, 32), Shape(PickGround(new[] { mid })));

        // P4(终结弹步,查询点上 (1035, 300, 112)):高度差 = 60 + 73 − 112 = 21,|dx| = 415,atan(21/415) = 2.9° → 2,pitch = 2 − 2 = 0
        Assert.Equal((GunnerAimPose.Up, 0, 0, 32), Shape(PickGround(new[] { mid }, finisher: true)));
    }

    // ------------------------------------------------------------------ 地面选姿势:规则的差一对照

    [Theory]
    // 下查询的距离门 = 上目标到主角中心的 |dx| + 1(不是到出膛点的),而下查询里目标的距离键是到出膛点 (997) 的 |dx|。
    // 上目标 U = (1300, 300, 60, h 110)(只在上锥里),upDist = |950 − 1300| = 350,门 = 351;下目标 D = (X, 300, 0, h 60)(只在下锥里):
    // X = 1347 → |1347 − 997| = 350 < 351 通过 → 下;X = 1348 → 351 ≥ 351 被跳过 → 保持上。
    // (若 upDist 误用出膛点:|997 − 1300| = 303,门 304,1347 就被跳过;若漏掉 + 1:门 350,1347 也被跳过;若 + 2:门 352,1348 会通过)
    [InlineData(1346, GunnerAimPose.Down, 0, 4, 2)]
    [InlineData(1347, GunnerAimPose.Down, 0, 4, 2)]
    [InlineData(1348, GunnerAimPose.Up, 0, 0, 1)]
    [InlineData(1349, GunnerAimPose.Up, 0, 0, 1)]
    public void Pick_DownGate_IsTheUpTargetsHeroDistancePlusOne(int downX, GunnerAimPose pose, int yaw, int pitch, int targetId)
    {
        var up = MidMob(1);
        var down = ShortMob(2, downX);

        Assert.Equal((pose, yaw, pitch, targetId), Shape(PickGround(new[] { up, down })));
    }

    [Theory]
    // 方向键对"查哪几个姿势"的影响。dirX 相对朝向:+1 = 前进键(朝向方向键),−1 = 后退键,0 = 无;dirY:+1 = ↓,−1 = ↑,0 = 无。
    // 模式 0(有前进键,优先于 ↓):只查上;模式 1(↓、没有前进键):只查下;模式 −1(其它:无键、↑、后退键,↑ 原版不读):上下都查。
    // 场景:矮怪(只在下锥里,脚在地面)→ 查上一定没有、查下命中(pitch +4);中高度怪(只在上锥里)→ 查上命中(pitch 0)、查下没有
    // 列:朝左 | 前进键(相对) | dirY | 中高度怪? | 姿势 | pitch | 找到了
    [InlineData(false, 0, 0, false, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 1, 0, false, GunnerAimPose.Up, 0, false)]
    [InlineData(false, -1, 0, false, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 0, 1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 0, -1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 1, 1, false, GunnerAimPose.Up, 0, false)]
    [InlineData(false, -1, 1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 1, -1, false, GunnerAimPose.Up, 0, false)]
    [InlineData(false, 0, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(false, 1, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(false, -1, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(false, 0, 1, true, GunnerAimPose.Down, 0, false)]
    [InlineData(false, 0, -1, true, GunnerAimPose.Up, 0, true)]
    [InlineData(false, 1, 1, true, GunnerAimPose.Up, 0, true)]
    [InlineData(false, -1, 1, true, GunnerAimPose.Down, 0, false)]
    [InlineData(false, 1, -1, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 0, 0, false, GunnerAimPose.Down, 4, true)]
    [InlineData(true, 1, 0, false, GunnerAimPose.Up, 0, false)]
    [InlineData(true, -1, 0, false, GunnerAimPose.Down, 4, true)]
    [InlineData(true, 0, 1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(true, 0, -1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(true, 1, 1, false, GunnerAimPose.Up, 0, false)]
    [InlineData(true, -1, 1, false, GunnerAimPose.Down, 4, true)]
    [InlineData(true, 1, -1, false, GunnerAimPose.Up, 0, false)]
    [InlineData(true, 0, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 1, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, -1, 0, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 0, 1, true, GunnerAimPose.Down, 0, false)]
    [InlineData(true, 0, -1, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 1, 1, true, GunnerAimPose.Up, 0, true)]
    [InlineData(true, -1, 1, true, GunnerAimPose.Down, 0, false)]
    [InlineData(true, 1, -1, true, GunnerAimPose.Up, 0, true)]
    public void Pick_DirectionKeys_DecideWhichStancesAreQueried(bool facingLeft, int forwardKey, int dirY, bool midMonster, GunnerAimPose pose, int pitch, bool found)
    {
        // 朝左时目标镜像到 1900 − X(主角中心 950 为轴);朝向方向键:朝右 = +1、朝左 = −1
        int x = facingLeft ? 600 : 1300;
        GunnerAimTarget monster = midMonster ? MidMob(41, x) : ShortMob(41, x);
        int dirX = facingLeft ? -forwardKey : forwardKey;

        GunnerAimPick result = PickGround(new[] { monster }, facingLeft, false, dirX, dirY);

        Assert.Equal((pose, 0, pitch, found ? 41 : -1), Shape(result));
    }

    [Theory]
    // 没有某个姿势的基准俯仰(null = 没有这个发射器)时的各分支。场景在朝右,前进键 = dirX +1,↓ = dirY +1
    // 模式 0:只查上,有没有下的基准俯仰无所谓;没有上的基准俯仰 → 不查,上无目标
    // 模式 1:只查下;没有下的基准俯仰 → 不查,仍返回下,修正 0
    // 模式 −1:没有上的基准俯仰 → 只查下,下没赢也当作上(修正 0);没有下的基准俯仰 → 返回未定,输出保持上查询的结果
    // 列:中高度怪? | 上基准 | 下基准 | dirX | dirY | 姿势 | pitch | 找到了
    [InlineData(false, 2, -21, 0, 0, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 2, -21, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(false, 2, -21, 0, 1, GunnerAimPose.Down, 4, true)]
    [InlineData(false, null, -21, 0, 0, GunnerAimPose.Down, 4, true)]
    [InlineData(false, null, -21, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(false, null, -21, 0, 1, GunnerAimPose.Down, 4, true)]
    [InlineData(false, 2, null, 0, 0, GunnerAimPose.Undecided, 0, false)]
    [InlineData(false, 2, null, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(false, 2, null, 0, 1, GunnerAimPose.Down, 0, false)]
    [InlineData(false, null, null, 0, 0, GunnerAimPose.Undecided, 0, false)]
    [InlineData(false, null, null, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(false, null, null, 0, 1, GunnerAimPose.Down, 0, false)]
    [InlineData(true, 2, -21, 0, 0, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 2, -21, 1, 0, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 2, -21, 0, 1, GunnerAimPose.Down, 0, false)]
    [InlineData(true, null, -21, 0, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(true, null, -21, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(true, null, -21, 0, 1, GunnerAimPose.Down, 0, false)]
    [InlineData(true, 2, null, 0, 0, GunnerAimPose.Undecided, 0, true)]
    [InlineData(true, 2, null, 1, 0, GunnerAimPose.Up, 0, true)]
    [InlineData(true, 2, null, 0, 1, GunnerAimPose.Down, 0, false)]
    [InlineData(true, null, null, 0, 0, GunnerAimPose.Undecided, 0, false)]
    [InlineData(true, null, null, 1, 0, GunnerAimPose.Up, 0, false)]
    [InlineData(true, null, null, 0, 1, GunnerAimPose.Down, 0, false)]
    public void Pick_MissingBasePitch_SkipsThatQueryAndKeepsTheModesFallback(bool midMonster, int? upPitch, int? downPitch, int dirX, int dirY, GunnerAimPose pose, int pitch, bool found)
    {
        GunnerAimTarget monster = midMonster ? MidMob(42) : ShortMob(42);

        GunnerAimPick result = PickGround(new[] { monster }, false, false, dirX, dirY, false, upPitch, downPitch);

        // "未定 + 找到了"(行 true, 2, null, 0, 0)就是:只试了上、上命中、没有下发射器 → 返回未定,输出保持上查询的结果(接线时按上处理)
        Assert.Equal((pose, 0, pitch, found ? 42 : -1), Shape(result));
    }

    [Fact]
    public void Pick_FinisherUpQuery_UsesTheUpStanceExtras()
    {
        // 终结弹的上查询点 x = 950 + 47 + 38 = 1035:目标在 X = 1568 时 F = 1568 + 36 − 1035 + 17 = 586 = Fmax 刚好通过(上 pitch:高度差 60 + 73 − 112 = 21,|dx| = 533 → 2.3° → 2 → 0);
        // 1569 → F = 587 不通过。若上查询误用下姿势的额外量(x = 1031):1568 的 F = 590 就找不到了
        var edge = MidMob(51, 1568);
        var past = MidMob(52, 1569);

        Assert.Equal((GunnerAimPose.Up, 0, 0, 51), Shape(PickGround(new[] { edge }, finisher: true)));
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(new[] { past }, finisher: true)));
    }

    [Fact]
    public void Pick_FinisherDownQuery_UsesTheDownStanceExtras()
    {
        // 终结弹的下查询点 x = 950 + 47 + 34 = 1031(上查询点 1035):目标 X = 978 时下查询 F = 978 + 36 − 1031 + 17 = 0 刚好通过 → 下;
        // X = 977 → F = −1 不通过。若下查询误用上姿势的额外量(1035):978 的 F = −4 就找不到了;
        // 若上查询误用下姿势的额外量(1031):978 在上查询里就通过(F = 0),结果会变成上
        var edge = Mob(53, 978, 300, 60, 60);
        var past = Mob(54, 977, 300, 60, 60);

        Assert.Equal((GunnerAimPose.Down, 0, 4, 53), Shape(PickGround(new[] { edge }, finisher: true)));
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(new[] { past }, finisher: true)));
    }

    [Fact]
    public void Pick_FacingLeft_UsesTheMirroredQueryPointAtTheFarEdge()
    {
        // 朝左的出膛查询点 x = 950 − 47 = 903:目标 X = 370 时 F = 17 + 36 + 903 − 370 = 586 = Fmax 刚好通过;369 → 587 不通过。
        // 若朝左不镜像查询点(x = 997),370 的 F = 680 就找不到了
        Assert.Equal((GunnerAimPose.Up, 0, -1, 55), Shape(PickGround(new[] { Mob(55, 370, 300, 60) }, facingLeft: true)));
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(new[] { Mob(56, 369, 300, 60) }, facingLeft: true)));
    }

    [Fact]
    public void Pick_Female_DifferentMuzzleRowFlipsTheChoice()
    {
        // 同一只怪(X = 1300、脚在地面、h = 110):男性查询点 z = 119 → 高度差 −119 低于上锥下沿 −111 → 只有下命中 → 选下;
        // 女性查询点 z = 104 → 高度差 −104 进了上锥 → 两个锥都命中同一目标,|pitch| 都是 4 → 保持上
        var monster = Mob(57, 1300, 300, 0);

        Assert.Equal((GunnerAimPose.Down, 0, 4, 57), Shape(PickGround(new[] { monster })));
        Assert.Equal((GunnerAimPose.Up, 0, -4, 57), Shape(PickGround(new[] { monster }, female: true)));
    }

    [Fact]
    public void Pick_NoTargetsAtAll_ReportsThePoseOfTheMode()
    {
        // 没有目标(空列表或没有列表):模式 0 → 上;模式 1 → 下;模式 −1 → 下查询执行过却没赢,当作上;修正都是 0,编号 −1
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(Array.Empty<GunnerAimTarget>())));
        Assert.Equal((GunnerAimPose.Up, 0, 0, -1), Shape(PickGround(null, dirX: 1)));
        Assert.Equal((GunnerAimPose.Down, 0, 0, -1), Shape(PickGround(null, dirY: 1)));
    }

    // ------------------------------------------------------------------ 随机场景:朝左与朝右互为镜像(固定种子)

    [Fact]
    public void Find_FacingLeftIsTheExactMirrorOfFacingRight_OnRandomScenes()
    {
        // 把整个场景沿一条竖直轴镜像(x → axis − x,出膛点与全部目标一起),同时把朝向翻过来:结果必须一模一样。
        // 朝向只影响 F 的算式(朝左 = 容差/2 + A + mx − tx);距离键 |dx|、深度、高度、两个修正量都不随朝向翻号
        var rng = new Random(20261204);
        const int scenes = 4000;
        int foundScenes = 0;
        for (int scene = 0; scene < scenes; scene++)
        {
            int mx = rng.Next(-200, 1500);
            int my = rng.Next(100, 500);
            int mz = rng.Next(0, 200);
            int basePitch = rng.Next(-40, 41);
            int axis = rng.Next(-1000, 3000);
            int bestIn = rng.Next(4) == 0 ? rng.Next(0, 700) : GunnerAutoAim.NoBest;
            int count = rng.Next(0, 7);
            var right = new GunnerAimTarget[count];
            var left = new GunnerAimTarget[count];
            for (int i = 0; i < count; i++)
            {
                int x = mx + rng.Next(-120, 700);
                int y = my + rng.Next(-70, 71);
                int z = mz + rng.Next(-260, 100);
                int height = rng.Next(0, 260);
                int halfWidth = rng.Next(5, 90);
                int halfDepth = rng.Next(5, 50);
                bool hostile = rng.Next(8) != 0;
                bool dead = rng.Next(8) == 0;
                right[i] = new GunnerAimTarget(100 + i, x, y, z, height, halfWidth, halfDepth, hostile, dead);
                left[i] = new GunnerAimTarget(100 + i, axis - x, y, z, height, halfWidth, halfDepth, hostile, dead);
            }

            var onRight = Shape(GunnerAutoAim.FindTarget(right, true, mx, my, mz, basePitch, bestIn));
            var onLeft = Shape(GunnerAutoAim.FindTarget(left, false, axis - mx, my, mz, basePitch, bestIn));

            Assert.True(onRight == onLeft, $"场景 {scene}:朝右 {onRight},镜像后朝左 {onLeft}");
            if (onRight.Found)
            {
                foundScenes++;
            }
        }

        // 场景不能是空转:要有相当多的场景真的找到了目标(否则"镜像一致"只是在比两个"没找到");固定种子下实测约 30%,这里要求不低于 20%
        Assert.True(foundScenes > scenes / 5, $"找到目标的场景数 {foundScenes} / {scenes}");
    }

    [Fact]
    public void Pick_FacingLeftIsTheExactMirrorOfFacingRight_OnRandomScenes()
    {
        // 同上,选姿势版:主角、目标一起沿竖直轴镜像,朝向翻过来,朝向方向键也相应翻号(前进键仍是前进键);其余输入不变。
        // 查询点 x 随朝向取负、upDist 用 |主角 X − 目标 X|(镜像不变),所以 姿势 / 偏航 / 俯仰 / 目标编号 必须一模一样
        var rng = new Random(20261205);
        const int scenes = 4000;
        int withTarget = 0;
        int chosenDown = 0;
        int chosenUp = 0;
        for (int scene = 0; scene < scenes; scene++)
        {
            int heroX = rng.Next(-200, 1500);
            int heroY = rng.Next(100, 500);
            int heroZ = rng.Next(0, 80);
            int axis = rng.Next(-1000, 3000);
            bool female = rng.Next(2) == 0;
            bool finisher = rng.Next(3) == 0;
            int forwardKey = rng.Next(-1, 2);
            int dirY = rng.Next(-1, 2);
            int? upPitch = rng.Next(8) == 0 ? null : rng.Next(-10, 11);
            int? downPitch = rng.Next(8) == 0 ? null : rng.Next(-40, -4);
            int count = rng.Next(0, 6);
            var right = new GunnerAimTarget[count];
            var left = new GunnerAimTarget[count];
            for (int i = 0; i < count; i++)
            {
                int x = heroX + rng.Next(-150, 650);
                int y = heroY + rng.Next(-60, 61);
                int z = rng.Next(0, 160);
                int height = rng.Next(30, 250);
                int halfWidth = rng.Next(10, 80);
                int halfDepth = rng.Next(5, 40);
                bool hostile = rng.Next(8) != 0;
                bool dead = rng.Next(8) == 0;
                right[i] = new GunnerAimTarget(200 + i, x, y, z, height, halfWidth, halfDepth, hostile, dead);
                left[i] = new GunnerAimTarget(200 + i, axis - x, y, z, height, halfWidth, halfDepth, hostile, dead);
            }

            // 朝右时前进键 = dirX +1;镜像后朝左,前进键 = dirX −1
            var onRight = Shape(GunnerAutoAim.Pick(right, heroX, heroY, heroZ, false, female, forwardKey, dirY, finisher, upPitch, downPitch));
            var onLeft = Shape(GunnerAutoAim.Pick(left, axis - heroX, heroY, heroZ, true, female, -forwardKey, dirY, finisher, upPitch, downPitch));

            Assert.True(onRight == onLeft, $"场景 {scene}:朝右 {onRight},镜像后朝左 {onLeft}");
            if (onRight.TargetId >= 0)
            {
                withTarget++;
                if (onRight.Pose == GunnerAimPose.Down)
                {
                    chosenDown++;
                }
                else if (onRight.Pose == GunnerAimPose.Up)
                {
                    chosenUp++;
                }
            }
        }

        // 场景不能空转:要有选中目标的场景,而且上、下姿势各有一批(固定种子下实测:选中约 46%,其中下 11%、上 32%)
        Assert.True(withTarget > scenes / 4 && chosenDown > scenes / 20 && chosenUp > scenes / 8, $"选中目标 {withTarget},其中下 {chosenDown}、上 {chosenUp}(共 {scenes} 个场景)");
    }

    // ------------------------------------------------------------------ 载体结构只是把字段原样带出来(防参数顺序写反)

    [Fact]
    public void Carriers_KeepEveryFieldInTheDeclaredOrder()
    {
        var target = new GunnerAimTarget(1, 2, 3, 4, 5, 6, 7, true, false);
        var deadTarget = new GunnerAimTarget(8, 9, 10, 11, 12, 13, 14, false, true);
        var cone = new GunnerAimCone(1, 2, 3, 4, 5, 6, 7, 8);
        var found = new GunnerAimFound(true, 1, 2, 3, 4, 5);
        var pick = new GunnerAimPick(GunnerAimPose.Down, 1, 2, 3);

        Assert.Equal((1, 2, 3, 4, 5, 6, 7, true, false), (target.Id, target.X, target.Y, target.Z, target.Height, target.HalfWidth, target.HalfDepth, target.Hostile, target.Dead));
        Assert.Equal((8, 9, 10, 11, 12, 13, 14, false, true), (deadTarget.Id, deadTarget.X, deadTarget.Y, deadTarget.Z, deadTarget.Height, deadTarget.HalfWidth, deadTarget.HalfDepth, deadTarget.Hostile, deadTarget.Dead));
        Assert.Equal((1, 2, 3, 4, 5, 6, 7, 8), (cone.F, cone.FMax, cone.Dy, cone.Dz, cone.YLow, cone.YHigh, cone.ZLow, cone.ZHigh));
        Assert.Equal((true, 1, 2, 3, 4, 5), (found.Found, found.Index, found.TargetId, found.Distance, found.Yaw, found.Pitch));
        Assert.Equal((GunnerAimPose.Down, 1, 2, 3), (pick.Pose, pick.Yaw, pick.Pitch, pick.TargetId));
    }

    [Fact]
    public void Found_NoneIsTheOriginalNullResult()
    {
        // 没找到:原版返回空指针,两个修正保持入口清的 0;下标、编号、距离用 −1 表示"没有"
        GunnerAimFound none = GunnerAimFound.None;

        Assert.Equal((false, -1, -1, -1, 0, 0), (none.Found, none.Index, none.TargetId, none.Distance, none.Yaw, none.Pitch));
    }

    [Fact]
    public void Pose_EnumValuesMatchTheOriginalReturnCodes()
    {
        // 原版 AimPick 返回 −1 未定 / 0 上 / 1 下;数值保持一致,可以直接转整数写日志
        Assert.Equal(-1, (int)GunnerAimPose.Undecided);
        Assert.Equal(0, (int)GunnerAimPose.Up);
        Assert.Equal(1, (int)GunnerAimPose.Down);
    }
}
