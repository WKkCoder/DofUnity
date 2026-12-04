using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 地面开枪链留给自动瞄准的换件口(<see cref="IGroundShotAim"/>:选并存——姿势加两个整数修正、开火后回调;M3b-2b 起发射角修正在选姿势时存、不再有放行时现算的口子)的缺省实现与子弹一侧的发射角修正:
/// 缺省什么都不改(姿势走 <see cref="TownHero.DefaultGroundStance"/> 的规则、修正 0、回调空);<see cref="HeroProjectile"/> 的修正为 0 时速度与模板一字不差,
/// 非 0 时按"模板俯仰角 + 修正"重算水平与竖直速度(速度大小不变),NaN 与无穷当作 0。
/// 子弹配方是合成的:第 0 把枪的上射速度 1000、俯仰 0;下射速度 500、俯仰 −30(见 <see cref="GroundShotSessionTests"/> 的说明)。
/// </summary>
public class GroundShotAimTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static HeroProjectileTemplate Template(GunnerLookWorld w, string path)
    {
        var data = new GameData(new PvfScriptSource(w.Assets.Pvf));
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, data, path, Fallback);
        Assert.NotNull(t);
        return t;
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180.0;

    // ------------------------------------------------------------------ 子弹的发射角修正

    [Fact]
    public void WithoutACorrectionTheBulletFliesExactlyAtTheTemplateSpeeds()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate down = Template(w, GunShots.DownPtl(0));

        var shot = new HeroProjectile(down, 0, 100, 100, 50, false);

        Assert.Equal(0.0, shot.PitchCorrectionDegrees);
        Assert.Equal(down.HorizontalSpeed, shot.HorizontalSpeed);        // 一字不差(不是"差不多"):修正为 0 时走模板算好的两个值
        Assert.Equal(down.VerticalSpeed, shot.VerticalSpeed);
        Assert.Equal(500.0 * Math.Cos(Rad(-30)), shot.HorizontalSpeed, 9);
        Assert.Equal(500.0 * Math.Sin(Rad(-30)), shot.VerticalSpeed, 9);
        shot.Update(10);
        Assert.Equal(100 + 5.0 * Math.Cos(Rad(-30)), shot.X, 9);
        Assert.Equal(50 - 2.5, shot.Z, 9);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ANonFiniteCorrectionCountsAsNone(double correction)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate down = Template(w, GunShots.DownPtl(0));

        var shot = new HeroProjectile(down, 0, 100, 100, 50, false, correction);

        Assert.Equal(0.0, shot.PitchCorrectionDegrees);
        Assert.Equal(down.HorizontalSpeed, shot.HorizontalSpeed);
        Assert.Equal(down.VerticalSpeed, shot.VerticalSpeed);
    }

    [Theory]
    [InlineData(20.0, -10.0)]                                            // 下射 −30° 加 20° 修正 → −10°
    [InlineData(-15.0, -45.0)]
    [InlineData(30.0, 0.0)]                                              // 刚好抵消:不是"没有修正",照样重算成 0°(水平 500、竖直 0)
    public void ACorrectionIsAddedToTheTemplatePitchAndKeepsTheSpeedMagnitude(double correction, double expectedDegrees)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate down = Template(w, GunShots.DownPtl(0));

        var shot = new HeroProjectile(down, 0, 100, 100, 50, false, correction);

        Assert.Equal(correction, shot.PitchCorrectionDegrees);
        Assert.Equal(500.0 * Math.Cos(Rad(expectedDegrees)), shot.HorizontalSpeed, 9);
        Assert.Equal(500.0 * Math.Sin(Rad(expectedDegrees)), shot.VerticalSpeed, 9);
        shot.Update(10);                                                 // 速度 × 0.01 秒
        Assert.Equal(100 + 5.0 * Math.Cos(Rad(expectedDegrees)), shot.X, 9);
        Assert.Equal(50 + 5.0 * Math.Sin(Rad(expectedDegrees)), shot.Z, 9);
    }

    [Fact]
    public void ACorrectionOnTheUpBulletTiltsItUpwardAndTheMirrorFlipsOnlyTheHorizontalDirection()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate up = Template(w, GunShots.UpPtl(0));
        Assert.Equal(1000.0, up.Speed);

        var right = new HeroProjectile(up, 0, 100, 100, 50, false, 30.0);
        var left = new HeroProjectile(up, 0, 100, 100, 50, true, 30.0);
        right.Update(10);
        left.Update(10);

        Assert.Equal(100 + 10.0 * Math.Cos(Rad(30)), right.X, 9);        // 上射俯仰 0°,加 30° → 30°:水平 1000 × cos 30°、竖直 +500
        Assert.Equal(100 - 10.0 * Math.Cos(Rad(30)), left.X, 9);
        Assert.Equal(50 + 5.0, right.Z, 9);
        Assert.Equal(50 + 5.0, left.Z, 9);
    }

    // ------------------------------------------------------------------ 缺省的瞄准

    [Theory]
    [InlineData(false, 1, 0, GroundStance.Up)]                           // 朝右、按着朝向的方向键 → 上
    [InlineData(false, 1, 1, GroundStance.Up)]
    [InlineData(false, -1, 1, GroundStance.Down)]                        // 朝右、按着反方向再加 ↓ → 下
    [InlineData(false, -1, 0, GroundStance.Up)]
    [InlineData(false, 0, 1, GroundStance.Down)]                         // 只按 ↓ → 下
    [InlineData(false, 0, -1, GroundStance.Up)]
    [InlineData(false, 0, 0, GroundStance.Up)]
    [InlineData(true, -1, 0, GroundStance.Up)]                           // 朝左:镜像
    [InlineData(true, -1, 1, GroundStance.Up)]
    [InlineData(true, 1, 1, GroundStance.Down)]
    [InlineData(true, 0, 1, GroundStance.Down)]
    [InlineData(true, 1, 0, GroundStance.Up)]
    public void TheDefaultAimUsesTheHeroOwnStanceRuleCorrectsNothingAndHearsNothing(bool facingLeft, int dirX, int dirY, GroundStance expected)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
        TownHero hero = s.Hero;
        if (facingLeft)
        {
            s.Update(10, -1, 0, false, false);                           // 站着按 ← 转向左(这里只看朝向)
        }
        Assert.Equal(facingLeft, hero.FacingLeft);

        Assert.Equal(expected, TownHero.DefaultGroundStance(facingLeft, dirX, dirY));
        // M3b-2b:接口改成"选并存"——一次返回姿势 + 两个整数修正,缺省的两个修正都是 0;终结弹标志不影响缺省结果
        foreach (bool finisher in new[] { false, true })
        {
            GroundStanceChoice choice = DefaultGroundShotAim.Instance.ChooseStance(hero, dirX, dirY, finisher);
            Assert.Equal((expected, 0, 0), (choice.Stance, choice.YawCorrection, choice.PitchCorrection));
        }
        var release = new GroundShotRelease(GroundShotStep.Burst, expected, 2, 0);
        Assert.Equal((0, 0), (release.YawCorrection, release.PitchCorrection));       // 不给修正的放行信息:两个整数都是 0
        HeroProjectileTemplate up = Template(w, GunShots.UpPtl(0));
        var shot = new HeroProjectile(up, 0, 100, 100, 50, false);
        DefaultGroundShotAim.Instance.AfterFire(hero, release, shot);
        Assert.False(shot.Finished);
        Assert.Equal((100.0, 100.0, 50.0), (shot.X, shot.Y, shot.Z));
    }

    [Theory]
    [InlineData(GroundShotStep.Burst, false)]
    [InlineData(GroundShotStep.Finisher, true)]
    public void AReleaseRecordsWhichStepWasFiredAndOnlyTheFinisherStepIsTheFinisher(GroundShotStep step, bool isFinisher)
    {
        var release = new GroundShotRelease(step, GroundStance.Down, 3, 4);

        Assert.Equal((step, GroundStance.Down, 3, 4, isFinisher), (release.Step, release.Stance, release.Number, release.Gun, release.IsFinisher));
    }

    [Fact]
    public void AReleaseCarriesTheTwoStoredCorrectionsAsGiven()
    {
        // M3b-2b:放行信息带着选姿势时存下的两个整数(偏航、俯仰),原样,正负都收,不夹
        var release = new GroundShotRelease(GroundShotStep.Finisher, GroundStance.Up, 6, 2, -7, 9);

        Assert.Equal((-7, 9), (release.YawCorrection, release.PitchCorrection));
    }
}
