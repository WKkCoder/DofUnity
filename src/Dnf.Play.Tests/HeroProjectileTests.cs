using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 枪手子弹(G-2):<see cref="HeroProjectileTemplate.Load"/> 从枪的跳射 .ptl 一路读到被动对象、动画与攻击信息(被动对象编号只从 .ptl 的 [object] 里读),
/// 读不出任何一环都是 null;<see cref="HeroProjectile"/> 按速度与俯仰角直线飞、朝左时水平镜像、寿命到了与落地(.ptl 写 [vanish] 时)消失、打中后收走。
/// 数据全是合成的(<see cref="GunShots"/>:五把枪,速度 1000 / 800 / 600 / 500 / 400、俯仰 0 / −30 / +30 / −45 / 0、寿命 500 / 400 / 600 / 700 / 800),期望值都是手算的字面数。
/// 子弹的攻击框是 x ∈ ±8、y ∈ ±8、z 从 −120 起高 400。
/// </summary>
public class HeroProjectileTests
{
    private const string BulletAni = "passiveobject/gtest/animation/shot.ani";

    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static HeroProjectileTemplate Load(GunnerLookWorld w, string ptl) => HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), ptl, Fallback);

    private static HeroProjectile Bullet(GunnerLookWorld w, int gun, double x, double z, bool left)
    {
        return new HeroProjectile(Load(w, GunShots.JumpPtl(gun)), gun, x, 100, z, left);
    }

    private static void Steps(HeroProjectile p, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            p.Update(10);
        }
    }

    // ------------------------------------------------------------------ 模板:从 .ptl 一路读下去

    [Fact]
    public void EachStandardGunLoadsItsOwnTemplateFromItsOwnParticleFile()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        GameData data = DataOf(w.Assets);
        // 水平分量 = 速度 × cos(俯仰角)、竖直分量 = 速度 × sin(俯仰角)(手算:cos 30° = 0.8660254037844386,cos 45° = 0.7071067811865476)
        double[] horizontal = { 1000, 692.8203230275509, 519.6152422706632, 353.5533905932738, 400 };
        double[] vertical = { 0, -400, 300, -353.5533905932738, 0 };
        foreach (int k in GunShots.SubTypes)
        {
            HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, data, GunShots.JumpPtl(k), Fallback);
            Assert.NotNull(t);
            Assert.Equal(GunShots.Speed[k], t.Speed);
            Assert.Equal(GunShots.PitchDegrees[k], t.PitchDegrees);
            Assert.Equal(horizontal[k], t.HorizontalSpeed, 9);
            Assert.Equal(vertical[k], t.VerticalSpeed, 9);
            Assert.Equal(GunShots.LifeMs[k], t.LifeMs);
            Assert.Equal(GunShots.VanishOnGround[k], t.VanishOnGround);
            Assert.Equal(GunShots.Bonus[k], t.Strike.DamageBonus);           // 每把枪的被动对象不同(编号取自它自己的 .ptl),攻击信息的加成各不相同
            Assert.Equal(GunShots.JumpPtl(k), t.Flight.Particle.Path);
            Assert.Equal(BulletAni, t.Flight.AniPath);
        }
    }

    [Fact]
    public void ThePassiveObjectIdComesFromTheParticleFileAndTheFirstNonAnimationEntryWins()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        // [object] 写了两对:("gtest/a.ani", -1)(动画项,跳过)与 ("", 第 2 把枪的被动对象编号)
        HeroProjectileTemplate t = Load(w, GunShots.SecondEntryPtl);
        Assert.NotNull(t);
        Assert.Equal((GunShots.SecondEntrySpeed, GunShots.SecondEntryPitch, GunShots.SecondEntryLifeMs), ((int)t.Speed, t.PitchDegrees, t.LifeMs));
        Assert.Equal(GunShots.Bonus[2], t.Strike.DamageBonus);                // 取到的是第 2 把枪那个被动对象的攻击信息
    }

    [Fact]
    public void AParticleThatCannotMakeABulletGivesNoTemplate()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        Assert.Null(Load(w, GunShots.NotHorizontalPtl));                      // y 轴也在飞,不是"只沿 x 轴飞"
        Assert.Null(Load(w, GunShots.ZeroSpeedPtl));                          // 速度 0
        Assert.Null(Load(w, GunShots.AnimationObjectPtl));                    // [object type] 是动画,不是被动对象(即使 [object] 里有个编号)
        Assert.Null(Load(w, GunShots.NoObjectPtl));                           // 被动对象类型,可是没有 [object]
        Assert.Null(Load(w, GunShots.UnknownObjectPtl));                      // 编号不在 passiveobject.lst
        Assert.Null(Load(w, GunShots.NoAnimationPtl));                        // 被动对象的基础动画文件不存在
        Assert.Null(Load(w, GunShots.NoMotionPtl));                           // 被动对象没有 [basic motion]
        Assert.Null(Load(w, GunShots.MissingPtl));                            // .ptl 文件不存在
        Assert.Null(Load(w, null));
        Assert.Null(Load(w, string.Empty));
        Assert.Null(HeroProjectileTemplate.Load(null, DataOf(w.Assets), GunShots.JumpPtl(0), Fallback));
        Assert.Null(HeroProjectileTemplate.Load(w.Assets, null, GunShots.JumpPtl(0), Fallback));
        Assert.NotNull(Load(w, GunShots.JumpPtl(0)));                         // 对照:好的那个读得出来
    }

    [Fact]
    public void AParticleWithNoMotionOnAnyAxisLoadsAsAStationaryBurstWithSpeedZero()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.StationaryPtl);          // 与本机数据里手炮的跳射同形:没有任何轴的块,只有寿命、落地方式与一个被动对象

        Assert.NotNull(t);
        Assert.Equal(0.0, t.Speed);
        Assert.Equal(0.0, t.HorizontalSpeed);
        Assert.Equal(0.0, t.VerticalSpeed);
        Assert.Equal(0, t.PitchDegrees);                                     // 没写 [rotation angle](手炮的跳射档就没有):俯仰角 0
        Assert.Equal(GunShots.StationaryLifeMs, t.LifeMs);
        Assert.True(t.VanishOnGround);
        Assert.Equal(GunShots.Bonus[0], t.Strike.DamageBonus);               // 被动对象指向第 0 把标准枪的攻击信息
        Assert.Equal(BulletAni, t.Flight.AniPath);
    }

    [Fact]
    public void AStraightParticleThatWritesNoRotationAngleLifeTimeOrLandingTypeFliesLevelAndPiercesAndTakesTheObjectsLimitElseTheDefaultLife()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate unlimited = Load(w, GunShots.BarePtl(0));      // 被动对象没有时限
        HeroProjectileTemplate limited = Load(w, GunShots.BarePtl(3));        // 被动对象的时限 700

        foreach (HeroProjectileTemplate t in new[] { unlimited, limited })
        {
            Assert.NotNull(t);
            Assert.Equal(900.0, t.Speed);
            Assert.Equal(0, t.PitchDegrees);                                  // 没写 [rotation angle]:不抬不压
            Assert.Equal(900.0, t.HorizontalSpeed, 9);
            Assert.Equal(0.0, t.VerticalSpeed, 9);
            Assert.False(t.VanishOnGround);                                   // 没写 [landing type]:按穿透
            Assert.False(t.Flight.DestroyOnAnimationEnd);
        }
        Assert.Equal(3000, unlimited.LifeMs);                                 // .ptl 与 .obj 都没写寿命:取 E-103 的默认上限
        Assert.Equal(700, limited.LifeMs);                                    // 只有 .obj 的时限:取它
        Assert.Equal(GunShots.Bonus[0], unlimited.Strike.DamageBonus);        // 被动对象各用各的攻击信息
        Assert.Equal(GunShots.Bonus[3], limited.Strike.DamageBonus);
    }

    [Fact]
    public void AStationaryBulletStaysWhereItIsAndVanishesWhenItsLifeEnds()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        var p = new HeroProjectile(Load(w, GunShots.StationaryPtl), GunShots.StationarySubType, 340, 100, 60, false);

        Steps(p, 35);                                                         // 350 毫秒:位置一动不动,还差一步到寿命 360

        Assert.Equal((340.0, 100.0, 60.0), (p.X, p.Y, p.Z));
        Assert.Equal(350.0, p.AgeMs);
        Assert.False(p.Finished);
        Assert.Single(p.AttackBoxes());                                       // 攻击框还在原地(x ∈ [332, 348])

        Steps(p, 1);

        Assert.True(p.Finished);
        Assert.Equal((340.0, 100.0, 60.0), (p.X, p.Y, p.Z));
        Assert.Empty(p.AttackBoxes());
    }

    [Fact]
    public void TheAttackInfoFallsBackWhenTheObjectHasNoneOrItsFileIsMissingAndIsNotUsedOtherwise()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        Assert.Equal(-9, Load(w, GunShots.FallbackPtl).Strike.DamageBonus);   // 被动对象没写 [attack info]
        Assert.Equal(-9, Load(w, GunShots.MissingAtkPtl).Strike.DamageBonus); // 写了,可是 .atk 读不到
        Assert.Equal(GunShots.Bonus[0], Load(w, GunShots.JumpPtl(0)).Strike.DamageBonus);
    }

    // ------------------------------------------------------------------ 飞行

    [Fact]
    public void AHorizontalBulletFliesAtItsSpeedAndMirrorsWhenFacingLeft()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile right = Bullet(w, 0, 340, 60, false);
        HeroProjectile left = Bullet(w, 0, 340, 60, true);
        Steps(right, 10);
        Steps(left, 10);
        Assert.Equal((440.0, 100.0, 60.0), (Math.Round(right.X, 6), right.Y, right.Z));      // 1000 像素/秒 × 0.1 秒
        Assert.Equal((240.0, 100.0, 60.0), (Math.Round(left.X, 6), left.Y, left.Z));
        Assert.Equal(100.0, right.AgeMs);
        Assert.False(right.Finished);
    }

    [Fact]
    public void ThePitchSplitsTheSpeedIntoAHorizontalAndAVerticalPartAndNegativeIsDownward()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        // 枪 1:速度 800、俯仰 −30°,0.1 秒:水平 692.82 × 0.1 = 69.282,竖直 −400 × 0.1 = −40
        HeroProjectile down30 = Bullet(w, 1, 340, 60, false);
        Steps(down30, 10);
        Assert.Equal(409.282032302755, down30.X, 6);
        Assert.Equal(20.0, down30.Z, 6);
        // 枪 2:速度 600、俯仰 +30°,0.2 秒:水平 519.615 × 0.2 = 103.923,竖直 +300 × 0.2 = +60
        HeroProjectile up30 = Bullet(w, 2, 340, 60, false);
        Steps(up30, 20);
        Assert.Equal(443.923048454132, up30.X, 6);
        Assert.Equal(120.0, up30.Z, 6);
        // 枪 3:速度 500、俯仰 −45°,0.1 秒:水平与竖直都是 353.553 × 0.1 = 35.3553
        HeroProjectile down45 = Bullet(w, 3, 340, 60, false);
        Steps(down45, 10);
        Assert.Equal(375.355339059327, down45.X, 6);
        Assert.Equal(24.644660940673, down45.Z, 6);
        // 朝左:水平方向镜像,竖直方向不镜像
        HeroProjectile left = Bullet(w, 1, 340, 60, true);
        Steps(left, 10);
        Assert.Equal(270.717967697245, left.X, 6);
        Assert.Equal(20.0, left.Z, 6);
        Assert.Equal(100.0, left.Y);                                                      // y 轴(进深)不动
    }

    [Fact]
    public void ABulletVanishesWhenItsLifeEndsAndStaysWhereItWas()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile p = Bullet(w, 0, 340, 60, false);
        Steps(p, 49);
        Assert.False(p.Finished);                                                         // 490 毫秒
        Assert.Single(p.AttackBoxes());
        p.Update(10);
        Assert.True(p.Finished);                                                          // 寿命 500 毫秒
        Assert.Equal(500.0, p.AgeMs);
        Assert.Empty(p.AttackBoxes());
        Assert.False(p.Hit);                                                              // 寿命到了不算"打中"
        double x = p.X;
        p.Update(10);
        Assert.Equal((x, 500.0), (p.X, p.AgeMs));                                         // 消失之后不再走

        // .ptl 寿命 1000、被动对象时限 700:取较短的 700;枪 4 的寿命 800
        HeroProjectile limited = Bullet(w, 3, 340, 60, false);
        Steps(limited, 69);
        Assert.False(limited.Finished);
        limited.Update(10);
        Assert.True(limited.Finished);
        HeroProjectile long800 = Bullet(w, 4, 340, 60, false);
        Steps(long800, 79);
        Assert.False(long800.Finished);
        long800.Update(10);
        Assert.True(long800.Finished);
    }

    [Fact]
    public void AVanishLandingBulletIsGoneWhenItReachesTheGroundAndOtherLandingsFlyOn()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        // 枪 1(落地消失)从 65 起每 10 毫秒降 4:160 毫秒时还在 1 的高度,170 毫秒落到 −3 以下
        HeroProjectile vanish = Bullet(w, 1, 340, 65, false);
        Steps(vanish, 16);
        Assert.False(vanish.Finished);
        Assert.True(vanish.Z > 0);
        vanish.Update(10);
        Assert.True(vanish.Finished);
        Assert.True(vanish.Z < 0);
        Assert.False(vanish.Hit);

        // 枪 3(没写落地方式)从 20 起向下 −45°:0.1 秒后在地面以下 15 像素,还在飞,一直飞到寿命
        HeroProjectile pierce = Bullet(w, 3, 340, 20, false);
        Steps(pierce, 10);
        Assert.False(pierce.Finished);
        Assert.True(pierce.Z < 0);
        Steps(pierce, 59);
        Assert.False(pierce.Finished);                                                    // 690 毫秒
        pierce.Update(10);
        Assert.True(pierce.Finished);                                                     // 寿命 700 毫秒

        // 枪 0(落地消失)水平飞,高度一直是 60,不落地;从地面高度(0)水平发射的当步就算落地
        HeroProjectile level = Bullet(w, 0, 340, 60, false);
        Steps(level, 49);
        Assert.False(level.Finished);
        HeroProjectile onGround = Bullet(w, 0, 340, 0, false);
        onGround.Update(10);
        Assert.True(onGround.Finished);
        HeroProjectile justAbove = Bullet(w, 0, 340, 0.5, false);
        Steps(justAbove, 10);
        Assert.False(justAbove.Finished);
    }

    [Fact]
    public void VanishingOnHitMarksTheBulletAsHitAndAnyOtherVanishDoesNot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile hit = Bullet(w, 0, 340, 60, false);
        Assert.False(hit.Hit);
        hit.Vanish(true);
        Assert.True(hit.Finished);
        Assert.True(hit.Hit);
        Assert.Empty(hit.AttackBoxes());
        Assert.Null(hit.Sprite(w.Assets, default));                                       // 已经消失:不画

        HeroProjectile other = Bullet(w, 0, 340, 60, false);
        other.Vanish();
        Assert.True(other.Finished);
        Assert.False(other.Hit);
        other.Vanish(false);
        Assert.False(other.Hit);
    }

    [Fact]
    public void TheAttackBoxFollowsThePositionAndTheHeightAndTheAnimationLoopsOverTwoFrames()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile p = Bullet(w, 0, 340, 60, false);
        Aabb box = Assert.Single(p.AttackBoxes());
        // x ∈ 340 ± 8、y ∈ 100 ± 8、z 从 60 − 120 起高 400
        Assert.Equal((332, 348, 92, 108, -60, 340), (box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ));
        Assert.Equal(0, p.CurrentFrame);
        Steps(p, 10);
        box = Assert.Single(p.AttackBoxes());
        Assert.Equal((432, 448), (box.MinX, box.MaxX));
        Assert.Equal(1, p.CurrentFrame);                                                  // 两帧各 100 毫秒、循环
        Steps(p, 10);
        Assert.Equal(0, p.CurrentFrame);

        HeroProjectile climbing = Bullet(w, 2, 340, 60, false);
        Steps(climbing, 10);                                                              // 俯仰 +30°、速度 600:0.1 秒升 30 像素(浮点误差可能让取整差 1)
        Assert.InRange(climbing.Z, 89.99, 90.01);
        box = Assert.Single(climbing.AttackBoxes());
        Assert.Equal((int)Math.Floor(climbing.Z) - 120, box.MinZ);                        // z 从高度 − 120 起高 400
        Assert.Equal(box.MinZ + 400, box.MaxZ);
    }

    [Fact]
    public void ANonPositiveStepDoesNothingAndANullTemplateIsRejected()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile p = Bullet(w, 0, 340, 60, false);
        p.Update(0);
        p.Update(-5);
        Assert.Equal((340.0, 60.0, 0.0), (p.X, p.Z, p.AgeMs));
        Assert.Throws<ArgumentNullException>(() => new HeroProjectile(null, 0, 0, 0, 0, false));
        Assert.Throws<ArgumentNullException>(() => new HeroProjectileTemplate(null, 0));
    }

    // ------------------------------------------------------------------ G-2 步 6:变异测试补的缺口

    [Fact]
    public void AParticleThatFliesOnlyAlongYOrOnlyAlongZIsNeitherAHorizontalShotNorAStationaryBurst()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        Assert.Null(Load(w, GunShots.OnlyYPtl));                          // x 轴不动、只有 y 轴在飞:三个轴并不都不动
        Assert.Null(Load(w, GunShots.OnlyZPtl));                          // x 轴不动、只有 z 轴在飞
    }

    [Fact]
    public void ObjectIdZeroIsAValidPassiveObjectAndTheFirstValidEntryWinsOverLaterOnes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        HeroProjectileTemplate zero = Load(w, GunShots.ZeroIdPtl);
        Assert.NotNull(zero);                                             // 编号 0 是有效编号(只有负数才是"没有"或动画项)
        Assert.Equal(GunShots.Bonus[0], zero.Strike.DamageBonus);         // 读到的是编号 0 的被动对象,它指向第 0 把标准枪的攻击信息

        // [object] 里写了两个有效编号:取前一个(第 1 把标准枪的,加成 20),不是后一个(第 4 把的,加成 50)
        Assert.Equal(GunShots.Bonus[1], Load(w, GunShots.TwoValidPtl).Strike.DamageBonus);
    }

    [Fact]
    public void AnObjectWhoseBasicAnimationHasNoFramesGivesNoBullet()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        Assert.Null(Load(w, GunShots.NoFramesPtl));
        Assert.NotNull(Load(w, GunShots.JumpPtl(0)));                     // 对照:同样的写法、动画有帧的就读得出
    }

    [Fact]
    public void ASingleFrameBulletAnimationIsAcceptedAndTheBulletFires()
    {
        // G-2 的变异测试里唯一幸存的变异体(把"动画没有帧"的判断 Frames.Length == 0 改成 <= 1)的补测:
        // 只有一帧的动画是有帧的、读得出模板、子弹照样飞;只有零帧才读不出(上一个测试)
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        HeroProjectileTemplate t = Load(w, GunShots.SingleFramePtl);

        Assert.NotNull(t);
        Assert.Single(t.Flight.Ani.Frames);                               // 前提:这个动画确实只有一帧
        Assert.Equal((500, 0, 500, true), ((int)t.Speed, t.PitchDegrees, t.LifeMs, t.VanishOnGround));
        Assert.Equal(GunShots.Bonus[0], t.Strike.DamageBonus);            // 被动对象指向第 0 把标准枪的攻击信息
        var p = new HeroProjectile(t, 0, 340, 100, 60, false);
        Assert.Equal(0, p.CurrentFrame);
        Aabb box = Assert.Single(p.AttackBoxes());                        // 唯一的一帧带攻击框:与两帧子弹的框一样
        Assert.Equal((332, 348, 92, 108, -60, 340), (box.MinX, box.MaxX, box.MinY, box.MaxY, box.MinZ, box.MaxZ));
        Steps(p, 10);                                                     // 0.1 秒,速度 500:飞 50 像素;循环的单帧动画一直是第 0 帧
        Assert.Equal((390.0, 60.0, 0), (p.X, p.Z, p.CurrentFrame));
        Assert.False(p.Finished);
        Assert.Single(p.AttackBoxes());
        Steps(p, 40);                                                     // 寿命 500 毫秒
        Assert.True(p.Finished);
        Assert.Equal(500.0, p.AgeMs);
    }

    [Fact]
    public void ATemplateBuiltByHandWithoutAFlightDefinitionHasNoSpeedAndTheDefaultLife()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        ProjectileTemplate withParticle = Load(w, GunShots.JumpPtl(0)).Flight;
        var noParticle = new ProjectileTemplate(withParticle.Ani, withParticle.AniPath, withParticle.Strike, null);

        var template = new HeroProjectileTemplate(noParticle, 30);

        Assert.Equal((0.0, 0.0, 0.0), (template.Speed, template.HorizontalSpeed, template.VerticalSpeed));    // 没有飞行定义:原地不动,俯仰角也没用
        Assert.False(template.VanishOnGround);
        Assert.Equal(ProjectileTemplate.DefaultLifeMs, template.LifeMs);
        var p = new HeroProjectile(template, 0, 340, 100, 60, false);
        Steps(p, 20);
        Assert.Equal((340.0, 60.0), (p.X, p.Z));
        Assert.False(p.Finished);
    }

    [Theory]
    [InlineData("slide")]
    [InlineData("stop")]
    [InlineData("pierce")]
    public void OnlyAVanishLandingEndsTheBulletOnTheGroundTheOtherWrittenLandingsFlyOn(string landing)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.LandingPtl(landing));       // 速度 500、俯仰 −45°、寿命 500;[slide] / [stop] / [pierce] 占位都按穿透
        Assert.False(t.VanishOnGround);

        var p = new HeroProjectile(t, 0, 340, 100, 20, false);
        Steps(p, 10);                                                           // 0.1 秒竖直 −353.553 × 0.1 = −35.36:高度 −15.36,已经过了地面
        Assert.True(p.Z < 0);
        Assert.False(p.Finished);
        Steps(p, 39);                                                           // 490 毫秒
        Assert.False(p.Finished);
        Steps(p, 1);
        Assert.True(p.Finished);                                                // 寿命 500
    }

    [Fact]
    public void ABulletWhoseObjectEndsWithItsAnimationVanishesWhenTheAnimationEndsUnlessItLoops()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        // 被动对象写了 [on end of animation]、动画两帧各 100 毫秒不循环(总长 200):.ptl 寿命 1000,可子弹在动画播完时就消失
        HeroProjectileTemplate once = Load(w, GunShots.AnimEndPtl);
        Assert.True(once.Flight.DestroyOnAnimationEnd);
        Assert.Equal(GunShots.AnimEndPtlLifeMs, once.LifeMs);
        var p = new HeroProjectile(once, 0, 340, 100, 60, false);
        Steps(p, 19);
        Assert.False(p.Finished);                                               // 190 毫秒
        Steps(p, 1);
        Assert.True(p.Finished);                                                // 200 毫秒:动画播完
        Assert.False(p.Hit);

        // 同样写了 [on end of animation],可是动画循环:永远播不完,一直飞到 .ptl 的寿命 1000
        HeroProjectileTemplate loop = Load(w, GunShots.AnimEndLoopingPtl);
        Assert.True(loop.Flight.DestroyOnAnimationEnd);
        var q = new HeroProjectile(loop, 0, 340, 100, 60, false);
        Steps(q, 99);
        Assert.False(q.Finished);                                               // 990 毫秒
        Steps(q, 1);
        Assert.True(q.Finished);                                                // 1000 毫秒:寿命
    }

    [Fact]
    public void AZeroStepDoesNotEvenCheckTheGround()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile onGround = Bullet(w, 0, 340, 0, false);                  // 第 0 把枪落地消失,从地面高度(0)发射

        onGround.Update(0);
        onGround.Update(-1);

        Assert.False(onGround.Finished);                                        // 非正的步长什么也不做,连"已经落地"也不判
        Assert.Equal(0.0, onGround.AgeMs);
        onGround.Update(10);
        Assert.True(onGround.Finished);                                         // 真走一步才判:高度 0 算落地
    }

    [Fact]
    public void TheHitMarkIsNotErasedByALaterPlainVanish()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectile p = Bullet(w, 0, 340, 60, false);

        p.Vanish(true);
        p.Vanish();
        p.Vanish(false);

        Assert.True(p.Finished);
        Assert.True(p.Hit);
    }

    [Fact]
    public void AnAsymmetricAttackBoxMirrorsWhenTheBulletFacesLeftAndWorldCoordinatesRoundDownNotTowardZero()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = Load(w, GunShots.AsymPtl);                   // 框 x 从 −2 起宽 24、y 从 −8 起深 16、z 从 −120 起高 400

        Aabb right = Assert.Single(new HeroProjectile(t, 0, 340, 100, 60, false).AttackBoxes());
        Assert.Equal((338, 362, 92, 108, -60, 340), (right.MinX, right.MaxX, right.MinY, right.MaxY, right.MinZ, right.MaxZ));
        Aabb left = Assert.Single(new HeroProjectile(t, 0, 340, 100, 60, true).AttackBoxes());
        Assert.Equal((318, 342), (left.MinX, left.MaxX));                       // 朝左镜像:x − (−2 + 24) = x − 22 起宽 24

        // 世界坐标向下取整:x −100.5 → −101、y 100.5 → 100、z −0.5 → −1(截断会得到 −100、100、0)
        Aabb below = Assert.Single(new HeroProjectile(t, 0, -100.5, 100.5, -0.5, false).AttackBoxes());
        Assert.Equal((-103, -79, 92, 108, -121, 279), (below.MinX, below.MaxX, below.MinY, below.MaxY, below.MinZ, below.MaxZ));
    }

    [Fact]
    public void NoObjectEntryMeansNoBulletEvenWhenTheObjectListHappensToHaveTheKeyMinusOne()
    {
        // 夹具的 passiveobject.lst 里放了一行编号 −1(指向一个好好的被动对象):−1 是"没写被动对象编号"的哨兵,读 .ptl 时不能拿它去查表
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        Assert.NotNull(DataOf(w.Assets).GetPassiveObject(-1));                   // 前提:表里真有这一行
        Assert.Null(Load(w, GunShots.NoObjectPtl));                              // 被动对象类型、可是没有 [object]:读不出子弹
    }
}
