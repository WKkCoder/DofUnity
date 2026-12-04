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
