using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 枪手子弹的发射角(M3b-1 A):最终角 = .ptl 的基准角 + 瞄准修正 + 散布偏移(<see cref="HeroProjectile.ComposeAngles"/>,整个项目只有这一处),
/// (水平角, 俯仰角) → 速度向量只有一处换算(<see cref="HeroProjectile.LaunchVelocity"/>,E-439 的粒子旋转约定:vx = S·cos a1·cos a0、vy = S·cos a1·sin a0·0.29、vz = S·sin a1,
/// y 不随朝向镜像)。没有修正、没有散布的子弹与改动之前逐位相同。数据是合成的(<see cref="GunShots"/>:速度、俯仰各把枪不同;散布直径 <see cref="GunShots.ScatterUp"/> 等是编的数)。
/// 期望值都是手算的字面数(cos 30° = 0.8660254、cos 60° = 0.5、sin 20° = 0.3420201 等)。
/// </summary>
public class HeroProjectileAnglesTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static HeroProjectileTemplate Load(GunnerLookWorld w, string ptl) => HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), ptl, Fallback);

    // ------------------------------------------------------------------ 合成:只相加

    [Fact]
    public void ComposeAnglesAddsTheBaseTheAimAndTheScatterOnEachAxisAndNothingElse()
    {
        // 六个输入取 1、3、9、27、81、243(3 的幂:任意几项之和互不相同,哪一项进了哪个轴一眼看得出);不夹取
        HeroProjectile.ComposeAngles(1, 3, 9, 27, 81, 243, out double yaw, out double pitch);

        Assert.Equal(91.0, yaw);                           // 基准水平角 1 + 瞄准水平 9 + 散布水平 81
        Assert.Equal(273.0, pitch);                        // 基准俯仰 3 + 瞄准俯仰 27 + 散布俯仰 243
        HeroProjectile.ComposeAngles(1000000, -1000000, 0, 0, 0, 0, out double bigYaw, out double bigPitch);
        Assert.Equal((1000000.0, -1000000.0), (bigYaw, bigPitch));   // 不夹取、不取模
    }

    [Fact]
    public void ComposeAnglesKeepsSignsAndFractionsAndHasNoMemory()
    {
        HeroProjectile.ComposeAngles(3, -20, 0.5, -0.25, -7, 5, out double yaw, out double pitch);
        Assert.Equal(-3.5, yaw);                           // 3 + 0.5 − 7
        Assert.Equal(-15.25, pitch);                       // −20 − 0.25 + 5

        HeroProjectile.ComposeAngles(3, -20, 0.5, -0.25, -7, 5, out double yaw2, out double pitch2);
        Assert.Equal((yaw, pitch), (yaw2, pitch2));        // 同样的输入同样的结果:不累积
    }

    // ------------------------------------------------------------------ (水平角, 俯仰角) → 速度向量

    [Theory]
    [InlineData(0, 0, 1000.0, 0.0, 0.0)]                                       // 都是 0:沿 x 轴
    [InlineData(90, 0, 0.0, 0.0, 1000.0)]                                      // 俯仰 90°:竖直向上
    [InlineData(0, 90, 0.0, 290.0, 0.0)]                                       // 水平角 90°:全部进深度方向,乘 29%:1000 × 0.29
    [InlineData(0, 180, -1000.0, 0.0, 0.0)]                                    // 水平角 180°:掉头
    [InlineData(0, -90, 0.0, -290.0, 0.0)]                                     // 水平角 −90°:深度方向反过来
    [InlineData(60, 0, 500.0, 0.0, 866.0254037844386)]                         // cos 60° = 0.5、sin 60° = 0.8660254
    [InlineData(60, 60, 250.0, 125.57368354874363, 866.0254037844386)]         // vx = 1000 × 0.5 × 0.5、vy = 1000 × 0.5 × 0.8660254 × 0.29、vz = 1000 × 0.8660254
    [InlineData(-30, 30, 750.0, 125.57368354874359, -500.0)]                   // vx = 1000 × 0.8660254²、vy = 1000 × 0.8660254 × 0.5 × 0.29、vz = −500
    [InlineData(45, 45, 500.0, 145.0, 707.1067811865474)]                      // vx = 1000 × 0.7071²、vy = 500 × 0.29
    [InlineData(0, 20, 939.6926207859084, 99.18584156444393, 0.0)]             // vx = 1000 × cos 20°、vy = 1000 × sin 20° × 0.29
    public void LaunchVelocityFollowsTheParticleRotationConventionWithTheDepthSquashed(double pitch, double yaw, double vx, double vy, double vz)
    {
        HeroProjectile.LaunchVelocity(1000.0, pitch, yaw, out double ax, out double ay, out double az);

        Assert.Equal(vx, ax, 9);
        Assert.Equal(vy, ay, 9);
        Assert.Equal(vz, az, 9);
    }

    [Fact]
    public void TheDepthSquashIsTwentyNinePercent()
    {
        Assert.Equal(29, HeroProjectile.DepthScalePercent);
    }

    // ------------------------------------------------------------------ 子弹:合成、速度、镜像

    [Fact]
    public void ABulletWithoutCorrectionOrScatterKeepsTheOldVelocitiesBitForBit()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        foreach (int k in GunShots.SubTypes)
        {
            HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(k));
            double radians = GunShots.PitchDegrees[k] * Math.PI / 180.0;                  // 改动之前的写法:速度 × cos(弧度)、速度 × sin(弧度)
            var p = new HeroProjectile(t, k, 300, 100, 119, false);

            Assert.Equal(GunShots.Speed[k] * Math.Cos(radians), t.HorizontalSpeed);       // 逐位相同,不留容差
            Assert.Equal(GunShots.Speed[k] * Math.Sin(radians), t.VerticalSpeed);
            Assert.Equal(t.HorizontalSpeed, p.HorizontalSpeed);
            Assert.Equal(t.VerticalSpeed, p.VerticalSpeed);
            Assert.Equal(0.0, t.DepthSpeed);
            Assert.Equal(0.0, p.DepthSpeed);
            Assert.True(p.Scatter.IsZero);
            Assert.Equal(0.0, p.YawDegrees);
            Assert.Equal((double)GunShots.PitchDegrees[k], p.LaunchPitchDegrees);
        }
    }

    [Fact]
    public void ABulletWithoutCorrectionOrScatterFliesTheSamePathAsBefore()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(1));          // 速度 800、俯仰 −30
        var right = new HeroProjectile(t, 1, 300, 100, 119, false);
        var left = new HeroProjectile(t, 1, 300, 100, 119, true);
        double radians = GunShots.PitchDegrees[1] * Math.PI / 180.0;
        double x = 300, z = 119, xl = 300;
        for (int i = 0; i < 20; i++)
        {
            right.Update(10);
            left.Update(10);
            x += 1.0 * (GunShots.Speed[1] * Math.Cos(radians)) * 0.01;                    // 改动之前每步的位置更新写法
            xl += -1.0 * (GunShots.Speed[1] * Math.Cos(radians)) * 0.01;
            z += GunShots.Speed[1] * Math.Sin(radians) * 0.01;
        }

        Assert.Equal((x, 100.0, z), (right.X, right.Y, right.Z));
        Assert.Equal((xl, 100.0, z), (left.X, left.Y, left.Z));                           // 深度(y)没有速度:纹丝不动
    }

    [Fact]
    public void ThePitchCorrectionStillGoesThroughTheOldFormulaBitForBit()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(1));          // 速度 800、俯仰 −30
        var p = new HeroProjectile(t, 1, 300, 100, 119, false, 2.5);
        double radians = (GunShots.PitchDegrees[1] + 2.5) * Math.PI / 180.0;

        Assert.Equal(GunShots.Speed[1] * Math.Cos(radians), p.HorizontalSpeed);
        Assert.Equal(GunShots.Speed[1] * Math.Sin(radians), p.VerticalSpeed);
        Assert.Equal(0.0, p.DepthSpeed);
        Assert.Equal(2.5, p.PitchCorrectionDegrees);
        Assert.Equal(-27.5, p.LaunchPitchDegrees);
    }

    [Fact]
    public void TheLaunchAngleIsTheTemplateAnglePlusTheAimCorrectionPlusTheScatterOffset()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(1));          // 速度 800、俯仰 −30、水平角 0
        // 俯仰:−30 + 瞄准 2 + 散布 −4 = −32;水平:0 + 瞄准 1 + 散布 3 = 4
        var p = new HeroProjectile(t, 1, 300, 100, 119, false, 2.0, false, 1.0, new ScatterOffset(3, -4, 0, 0, 0));

        Assert.Equal(4.0, p.YawDegrees);
        Assert.Equal(-32.0, p.LaunchPitchDegrees);
        Assert.Equal(1.0, p.YawCorrectionDegrees);
        Assert.Equal(2.0, p.PitchCorrectionDegrees);
        Assert.Equal(3, p.Scatter.Yaw);
        Assert.Equal(-4, p.Scatter.Pitch);
        // 手算:vx = 800 × cos(−32°) × cos 4°、vy = 800 × cos 32° × sin 4° × 0.29、vz = 800 × sin(−32°)
        Assert.Equal(676.7858348935497, p.HorizontalSpeed, 9);
        Assert.Equal(13.724387982763552, p.DepthSpeed, 9);
        Assert.Equal(-423.93541138656394, p.VerticalSpeed, 9);
    }

    [Fact]
    public void TheTemplatesOwnHorizontalAngleIsTheBaseOfTheComposition()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        HeroProjectileTemplate t = Load(w, GunShots.ScatterSpecialPtl(GunShots.YawSubType, "up"));       // 速度 1000、俯仰 0、水平角 20
        // 水平:20(.ptl)+ 1(瞄准)+ 3(散布)= 24;手算 vx = 1000 × cos 24°、vy = 1000 × sin 24° × 0.29
        var p = new HeroProjectile(t, GunShots.YawSubType, 300, 100, 119, false, 0.0, true, 1.0, new ScatterOffset(3, 0, 0, 0, 0));

        Assert.Equal(24.0, p.YawDegrees);
        Assert.Equal(0.0, p.LaunchPitchDegrees);
        Assert.Equal(913.5454576426009, p.HorizontalSpeed, 9);
        Assert.Equal(117.95362649198205, p.DepthSpeed, 9);
        Assert.Equal(0.0, p.VerticalSpeed, 9);
    }

    [Fact]
    public void TheDepthVelocityIsNotMirroredByTheFacingButTheForwardOneIs()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        HeroProjectileTemplate t = Load(w, GunShots.ScatterSpecialPtl(GunShots.YawSubType, "up"));       // 速度 1000、俯仰 0、水平角 20
        var right = new HeroProjectile(t, GunShots.YawSubType, 300, 100, 119, false);
        var left = new HeroProjectile(t, GunShots.YawSubType, 300, 100, 119, true);

        right.Update(100);
        left.Update(100);

        // 一百毫秒:前向 939.6926207859084 × 0.1 = 93.96926207859084(朝左取负)、深度 99.18584156444393 × 0.1 = 9.918584156444393(两个朝向同号:镜像只翻 x)
        Assert.Equal(300 + 93.96926207859084, right.X, 9);
        Assert.Equal(300 - 93.96926207859084, left.X, 9);
        Assert.Equal(100 + 9.918584156444393, right.Y, 9);
        Assert.Equal(100 + 9.918584156444393, left.Y, 9);
        Assert.Equal(119.0, right.Z);                                         // 俯仰 0:不升不降
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANonFiniteYawCorrectionIsTakenAsZero(double correction)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(1));
        var p = new HeroProjectile(t, 1, 300, 100, 119, false, 0.0, false, correction);

        Assert.Equal(0.0, p.YawCorrectionDegrees);
        Assert.Equal(0.0, p.YawDegrees);
        Assert.Equal(0.0, p.DepthSpeed);
        Assert.Equal(t.HorizontalSpeed, p.HorizontalSpeed);
    }

    // ------------------------------------------------------------------ 模板:从 .ptl 读水平角与圆形散布直径

    [Fact]
    public void TheTemplateReadsTheCircleDiameterOfEachSlotFromItsOwnParticleFile()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        foreach (int k in GunShots.SubTypes)
        {
            HeroProjectileTemplate jump = Load(w, GunShots.JumpPtl(k));
            HeroProjectileTemplate up = Load(w, GunShots.UpPtl(k));
            HeroProjectileTemplate down = Load(w, GunShots.DownPtl(k));

            Assert.Equal(GunShots.ScatterJump[k], jump.ScatterDiameterDegrees);           // 三个槽的直径各不相同:取的是各自那份 .ptl 的
            Assert.Equal(GunShots.ScatterUp[k], up.ScatterDiameterDegrees);
            Assert.Equal(GunShots.ScatterDown[k], down.ScatterDiameterDegrees);
            Assert.Equal(GunShots.ScatterJump[k] > 0, jump.Scatters);
            Assert.Equal(GunShots.ScatterUp[k] > 0, up.Scatters);
            Assert.Equal(GunShots.ScatterDown[k] > 0, down.Scatters);
            Assert.Equal(0, jump.YawDegrees);
            Assert.Equal(0.0, up.DepthSpeed);                                             // 没有水平角:没有深度速度
        }
    }

    [Fact]
    public void ARectangleRangeTypeOrAZeroDiameterIsNoScatterAndADiameterOfOneIsAScatterWithNoRadius()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        foreach (string slot in new[] { "up", "down", "jump" })
        {
            HeroProjectileTemplate rectangle = Load(w, GunShots.ScatterSpecialPtl(GunShots.ScatterRectangleSubType, slot));
            HeroProjectileTemplate zero = Load(w, GunShots.ScatterSpecialPtl(GunShots.ScatterZeroSubType, slot));
            HeroProjectileTemplate tiny = Load(w, GunShots.ScatterSpecialPtl(GunShots.ScatterTinySubType, slot));
            HeroProjectileTemplate yawOnly = Load(w, GunShots.ScatterSpecialPtl(GunShots.YawSubType, slot));

            Assert.Equal(0, rectangle.ScatterDiameterDegrees);                            // [rectangle] 写着直径 9,可是不是圆形:不散布
            Assert.False(rectangle.Scatters);
            Assert.Equal(0, zero.ScatterDiameterDegrees);                                 // [circle] 直径 0:不散布
            Assert.False(zero.Scatters);
            Assert.Equal(1, tiny.ScatterDiameterDegrees);                                 // [circle] 直径 1:散布(只抽方位角)
            Assert.True(tiny.Scatters);
            Assert.Equal(0, yawOnly.ScatterDiameterDegrees);                              // 没有 [rotation angle range type]
            Assert.False(yawOnly.Scatters);
        }
    }

    [Fact]
    public void TheTemplateTakesItsHorizontalAngleFromTheXComponentOfTheRotationAngleAndGivesItADepthSpeed()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        HeroProjectileTemplate t = Load(w, GunShots.ScatterSpecialPtl(GunShots.YawSubType, "up"));          // 速度 1000、俯仰 0、水平角 20

        Assert.Equal(GunShots.YawBaseDegrees, t.YawDegrees);
        Assert.Equal(0, t.PitchDegrees);
        Assert.Equal(939.6926207859084, t.HorizontalSpeed, 9);                            // 1000 × cos 20°
        Assert.Equal(99.18584156444393, t.DepthSpeed, 9);                                 // 1000 × sin 20° × 0.29
        Assert.Equal(0.0, t.VerticalSpeed, 9);
    }

    [Fact]
    public void WorldsWithoutTheFeelDataHaveNoScatterAndNoHorizontalAngle()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        foreach (int k in GunShots.SubTypes)
        {
            foreach (string ptl in new[] { GunShots.JumpPtl(k), GunShots.UpPtl(k), GunShots.DownPtl(k) })
            {
                HeroProjectileTemplate t = Load(w, ptl);

                Assert.NotNull(t);
                Assert.Equal(0, t.ScatterDiameterDegrees);
                Assert.False(t.Scatters);
                Assert.Equal(0, t.YawDegrees);
                Assert.Equal(0.0, t.DepthSpeed);
            }
        }
    }

    [Fact]
    public void ANegativeDiameterGivenToTheTemplateConstructorMeansNoScatter()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.JumpPtl(0));
        var negative = new HeroProjectileTemplate(t.Flight, 0, 0, -5);
        var positive = new HeroProjectileTemplate(t.Flight, 0, 0, 5);

        Assert.Equal(0, negative.ScatterDiameterDegrees);
        Assert.False(negative.Scatters);
        Assert.Equal(5, positive.ScatterDiameterDegrees);
        Assert.True(positive.Scatters);
    }
}
