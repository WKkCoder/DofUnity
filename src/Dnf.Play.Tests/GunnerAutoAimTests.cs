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
