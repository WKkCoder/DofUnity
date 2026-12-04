using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 圆形散布在战斗会话里(M3b-1 A):每放行一发(地面连发/终结弹 <c>FireGroundShots</c>、空中序列 <c>FireReleasedShots</c>)按这一发配方的 .ptl 抽一次(方位角 + 偏角,两个数),
/// 抽出的偏移加进发射角(水平加 a0、俯仰加 a1),最终角 = .ptl 基准角 + <see cref="IGroundShotAim"/> / <see cref="IAirShotAim"/> 的修正 + 散布;
/// .ptl 没有圆形项(类型不是圆形、直径不是正数)就一次随机数也不抽、子弹与以前逐位相同;子弹已满不开枪也不抽。
/// <para>
/// 数据是合成的(<see cref="GunShotSpec.WithShootingFeel"/>:第 k 把枪上射 .ptl 的直径 11 / 13 / 17 / — / 19、下射 23 / 3 / 5 / — / 29、跳射 9 / 25 / 11 / — / 27,半径上限 = 直径 ÷ 2 取整);
/// 随机数用 <see cref="ScatterDraws"/> 注入(<c>RoomCombatSession.ScatterRandom</c>),期望值全是手算的字面数(累积表 0、17、51、103、172、259、363……、直径 j 的上界 = 累积[j ÷ 2] + 1)。
/// 主角站在 (300, 100) 朝右;地面链每 10 毫秒一步:第 0 步按下并一直按着攻击键,第 0 把枪(男性)在第 23、33、43、103 步放行(见 <c>GroundShotSessionTests</c>)。
/// </para>
/// </summary>
public class ShotScatterSessionTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon) => w.CreateSession(w.NewHeroWearing(weapon), false);

    /// <summary>站着按住攻击键 <paramref name="steps"/> 步(每步 10 毫秒,第 0 步是按下的边沿);<paramref name="down"/> 为真是起手之后一直按着 ↓(下射)。返回按先后放出来的子弹。</summary>
    private static List<HeroProjectile> HoldAttack(RoomCombatSession s, int steps, bool down = false)
    {
        var fired = new List<HeroProjectile>();
        long before = s.HeroShotsFired;
        for (int i = 0; i < steps; i++)
        {
            s.SkillsHeld = SkillKeys.Attack;
            s.Update(10, 0, down && i > 0 ? 1 : 0, i == 0, false);
            if (s.HeroShotsFired > before)
            {
                fired.Add(s.HeroShots[s.HeroShots.Count - 1]);
                before = s.HeroShotsFired;
            }
        }
        return fired;
    }

    /// <summary>跳起来、第 12 步按攻击键,每步 10 毫秒走到又多出一颗子弹为止(最多 300 步);返回这颗子弹。</summary>
    private static HeroProjectile FireInTheAir(RoomCombatSession s)
    {
        long before = s.HeroShotsFired;
        for (int i = 0; i < 300; i++)
        {
            s.Update(10, 0, 0, i == 12, i == 0);
            if (s.HeroShotsFired > before)
            {
                return s.HeroShots[s.HeroShots.Count - 1];
            }
        }
        Assert.Fail("300 步之内没有开出枪");
        return null;
    }

    // ------------------------------------------------------------------ 地面:每一发抽一次,偏移进这一发的发射角

    [Fact]
    public void EachGroundReleaseDrawsTheAzimuthThenTheRadiusOnceAndTheOffsetGoesIntoThatBulletsOwnAngles()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);                         // 上射直径 11:半径上限 5,偏角抽签上界 = 累积[5] + 1 = 260
        // 四次放行(三发连发 + 终结弹):方位角 0 / 90 / 180 / 270,偏角都抽最大值 259 → 偏角 5:偏移 (+5, 0) / (0, +5) / (−5, 0) / (0, −5)
        var draws = new ScatterDraws(0, 259, 90, 259, 180, 259, 270, 259);
        s.ScatterRandom = draws.Next;

        List<HeroProjectile> shots = HoldAttack(s, 110);

        Assert.Equal(4, shots.Count);
        Assert.Equal(new[] { 360, 260, 360, 260, 360, 260, 360, 260 }, draws.Bounds);          // 一发恰好抽两个数:先方位角、后偏角
        Assert.Equal(new[] { (5, 0), (0, 5), (-5, 0), (0, -5) }, shots.Select(b => (b.Scatter.Yaw, b.Scatter.Pitch)).ToArray());
        Assert.Equal(new[] { 5.0, 0.0, -5.0, 0.0 }, shots.Select(b => b.YawDegrees).ToArray());            // 基准水平角 0 + 瞄准 0 + 散布
        Assert.Equal(new[] { 0.0, 5.0, 0.0, -5.0 }, shots.Select(b => b.LaunchPitchDegrees).ToArray());    // 基准俯仰 0(第 0 把上射)+ 修正 0 + 散布
        // 第 2 发(俯仰 +5°,上射速度 1000):vz = 1000 × sin 5° = 87.15574274765817;vx = 1000 × cos 5°;没有水平角:没有深度速度
        Assert.Equal(87.15574274765817, shots[1].VerticalSpeed, 9);
        Assert.Equal(996.1946980917455, shots[1].HorizontalSpeed, 9);
        Assert.Equal(0.0, shots[1].DepthSpeed, 9);
        // 第 1 发(水平 +5°):vy = 1000 × sin 5° × 0.29 = 25.275165396820867、vx = 1000 × cos 5°;没有俯仰:竖直速度 0
        Assert.Equal(25.275165396820867, shots[0].DepthSpeed, 9);
        Assert.Equal(996.1946980917455, shots[0].HorizontalSpeed, 9);
        Assert.Equal(0.0, shots[0].VerticalSpeed, 9);
    }

    [Theory]
    // 枪、姿势、半径上限(直径 ÷ 2 取整)、累积[半径上限](= 偏角抽签上界 − 1)
    [InlineData(0, false, 5, 259)]
    [InlineData(1, false, 6, 363)]
    [InlineData(2, false, 8, 623)]
    [InlineData(4, false, 9, 779)]
    [InlineData(0, true, 11, 1142)]
    [InlineData(1, true, 1, 17)]
    [InlineData(2, true, 2, 51)]
    [InlineData(4, true, 14, 1814)]
    public void TheGroundSlotsOwnDiameterSetsTheDrawBoundAndTheMaximumOffset(int gun, bool down, int half, int cumulative)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        var draws = ScatterDraws.Cycle(0, cumulative);                             // 方位角 0、偏角抽到最大值:偏角 = 半径上限,偏移 (+半径上限, 0)
        s.ScatterRandom = draws.Next;

        List<HeroProjectile> shots = HoldAttack(s, 130, down);

        Assert.NotEmpty(shots);
        Assert.Equal(new[] { 360, cumulative + 1 }, draws.Bounds.Take(2).ToArray());
        Assert.Equal(2 * shots.Count, draws.Calls);                                // 每放行一发恰好抽一次(两个数)
        foreach (HeroProjectile b in shots)
        {
            Assert.Equal((half, 0, half), (b.Scatter.Yaw, b.Scatter.Pitch, b.Scatter.Radius));
            Assert.Equal((double)half, b.YawDegrees);
        }
    }

    [Fact]
    public void TheDownStanceUsesTheDownBulletsDiameterAndPitch()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);                         // 下射直径 23:半径上限 11;下射 .ptl 俯仰 −30°
        var draws = ScatterDraws.Cycle(90, 1142);                                  // 方位角 90°、偏角 11:偏移 (0, +11)
        s.ScatterRandom = draws.Next;

        List<HeroProjectile> shots = HoldAttack(s, 24, down: true);

        HeroProjectile b = Assert.Single(shots);
        Assert.Equal(GunShots.DownPtl(0), b.Template.Flight.Particle.Path);
        Assert.Equal((0, 11), (b.Scatter.Yaw, b.Scatter.Pitch));
        Assert.Equal(-30.0 + 11.0, b.LaunchPitchDegrees);                          // 下射基准俯仰 −30 + 散布 +11
        Assert.Equal(new[] { 360, 1143 }, draws.Bounds);
    }

    // ------------------------------------------------------------------ 空中:每一发抽一次

    [Theory]
    // 枪、半径上限(跳射直径 ÷ 2 取整)、累积[半径上限]
    [InlineData(0, 4, 172)]
    [InlineData(1, 12, 1349)]
    [InlineData(2, 5, 259)]
    [InlineData(4, 13, 1573)]
    public void TheAirSlotsOwnDiameterSetsTheDrawBoundAndTheMaximumOffset(int gun, int half, int cumulative)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        var draws = new ScatterDraws(90, cumulative);                              // 方位角 90°、偏角抽到最大值:偏移 (0, +半径上限)
        s.ScatterRandom = draws.Next;

        HeroProjectile b = FireInTheAir(s);

        Assert.Equal(new[] { 360, cumulative + 1 }, draws.Bounds);                 // 第一发恰好抽两个数
        Assert.Equal((0, half, half), (b.Scatter.Yaw, b.Scatter.Pitch, b.Scatter.Radius));
        Assert.Equal(0.0, b.YawDegrees);
        Assert.Equal(GunShots.PitchDegrees[gun] + (double)half, b.LaunchPitchDegrees);        // 跳射 .ptl 的基准俯仰 + 散布
        Assert.False(b.Ground);
    }

    [Fact]
    public void AnAirShotsFinalAnglesAreTheTemplateAnglesPlusTheScatterAndTheVelocityFollowsThem()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);                         // 第 0 把跳射:速度 1000、俯仰 0、直径 9(半径上限 4)
        s.ScatterRandom = new ScatterDraws(45, 172).Next;                          // 方位角 45°、偏角 4:偏移 (int(4 × 0.7071), int(4 × 0.7071)) = (2, 2)

        HeroProjectile b = FireInTheAir(s);

        Assert.Equal((2, 2), (b.Scatter.Yaw, b.Scatter.Pitch));
        Assert.Equal(2.0, b.YawDegrees);
        Assert.Equal(2.0, b.LaunchPitchDegrees);
        // 手算:vx = 1000 × cos 2° × cos 2°、vy = 1000 × cos 2° × sin 2° × 0.29、vz = 1000 × sin 2°
        Assert.Equal(998.7820251299122, b.HorizontalSpeed, 9);
        Assert.Equal(10.114688692898168, b.DepthSpeed, 9);
        Assert.Equal(34.89949670250097, b.VerticalSpeed, 9);
    }

    // ------------------------------------------------------------------ 没有圆形项:一次随机数也不抽

    [Fact]
    public void AGunWhoseParticleFilesHaveNoCircleItemDrawsNothingOnTheGroundOrInTheAir()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun3 = w.Fx.ShotGuns[3];                      // 第 3 把:上射、下射、跳射 .ptl 都没有圆形项
        foreach (bool down in new[] { false, true })
        {
            RoomCombatSession s = Gunner(w, gun3);
            var strict = new ScatterDraws();                                       // 一个值也没有:抽了就报错
            s.ScatterRandom = strict.Next;

            List<HeroProjectile> shots = HoldAttack(s, 130, down);

            Assert.NotEmpty(shots);
            Assert.Equal(0, strict.Calls);
            foreach (HeroProjectile b in shots)
            {
                Assert.Equal(default(ScatterOffset), b.Scatter);
                Assert.Equal(0.0, b.YawDegrees);
                Assert.Equal(0.0, b.DepthSpeed);
                Assert.Equal(b.Template.HorizontalSpeed, b.HorizontalSpeed);       // 与改动之前逐位相同
                Assert.Equal(b.Template.VerticalSpeed, b.VerticalSpeed);
            }
        }
        RoomCombatSession air = Gunner(w, gun3);
        var strictAir = new ScatterDraws();
        air.ScatterRandom = strictAir.Next;

        HeroProjectile shot = FireInTheAir(air);

        Assert.Equal(0, strictAir.Calls);
        Assert.Equal(default(ScatterOffset), shot.Scatter);
        Assert.Equal(shot.Template.HorizontalSpeed, shot.HorizontalSpeed);
        Assert.Equal(shot.Template.VerticalSpeed, shot.VerticalSpeed);
    }

    [Theory]
    [InlineData(GunShots.ScatterRectangleSubType)]     // 范围类型是 [rectangle](直径 9 照样写着):不是圆形就不散布
    [InlineData(GunShots.ScatterZeroSubType)]          // [circle] 直径 0
    [InlineData(GunShots.YawSubType)]                  // 只写了水平角、没有范围类型
    public void ARectangleAZeroDiameterAndAMissingRangeTypeDrawNothing(int subType)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ScatterGuns[subType];
        RoomCombatSession s = Gunner(w, gun);
        var strict = new ScatterDraws();
        s.ScatterRandom = strict.Next;

        List<HeroProjectile> shots = HoldAttack(s, 130);
        HeroProjectile air = FireInTheAir(Gunner(w, gun));

        Assert.NotEmpty(shots);
        Assert.Equal(0, strict.Calls);
        Assert.All(shots, b => Assert.Equal(default(ScatterOffset), b.Scatter));
        Assert.Equal(default(ScatterOffset), air.Scatter);
    }

    [Fact]
    public void ADiameterOfOneDrawsOnlyTheAzimuthForEachShotAndTheOffsetIsZero()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ScatterGuns[GunShots.ScatterTinySubType]);
        var draws = ScatterDraws.Cycle(123);
        s.ScatterRandom = draws.Next;

        List<HeroProjectile> shots = HoldAttack(s, 130);

        Assert.NotEmpty(shots);
        Assert.Equal(shots.Count, draws.Calls);                                    // 每发一次(只有方位角)
        Assert.All(draws.Bounds, bound => Assert.Equal(360, bound));
        Assert.All(shots, b => Assert.Equal((0, 0, 123, 0), (b.Scatter.Yaw, b.Scatter.Pitch, b.Scatter.Azimuth, b.Scatter.Radius)));
    }

    [Fact]
    public void ATemplatesOwnHorizontalAngleMakesTheBulletDriftSidewaysWithNoRandomNumber()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ScatterGuns[GunShots.YawSubType]);   // 上射 .ptl:速度 1000、俯仰 0、水平角 20
        var strict = new ScatterDraws();
        s.ScatterRandom = strict.Next;

        List<HeroProjectile> shots = HoldAttack(s, 24);

        HeroProjectile b = Assert.Single(shots);
        Assert.Equal(GunShots.YawBaseDegrees, b.YawDegrees);
        Assert.Equal(939.6926207859084, b.HorizontalSpeed, 9);                    // 1000 × cos 20°
        Assert.Equal(99.18584156444393, b.DepthSpeed, 9);                         // 1000 × sin 20° × 0.29
        Assert.Equal(100 + 99.18584156444393 * 0.01, b.Y, 9);                     // 出生那一步已经飞了第一段(10 毫秒):深度方向 +0.99 像素;主角 y = 100
        Assert.Equal(0, strict.Calls);
    }

    // ------------------------------------------------------------------ 子弹已满:不开枪、不抽

    [Fact]
    public void WhenTheBulletListIsFullAGroundReleaseFiresNothingAndDrawsNothing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 100, 50, false)));
        }
        var strict = new ScatterDraws();
        s.ScatterRandom = strict.Next;

        List<HeroProjectile> shots = HoldAttack(s, 30);                            // 第 23 步放行:子弹已满

        Assert.Empty(shots);
        Assert.Equal(0, strict.Calls);
        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));
    }

    [Fact]
    public void WhenTheBulletListIsFullAnAirReleaseFiresNothingAndDrawsNothing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 100, 50, false)));
        }
        var strict = new ScatterDraws();
        s.ScatterRandom = strict.Next;

        for (int i = 0; i < 40; i++)
        {
            s.Update(10, 0, 0, i == 12, i == 0);
        }

        Assert.Equal(1L, s.Hero.AirShotReleases);                                  // 序列照走、放行了一发,可是没有开出、也没有抽
        Assert.Equal(0, strict.Calls);
        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));
    }

    // ------------------------------------------------------------------ 合成:基准角 + 瞄准修正 + 散布

    private sealed class FixedGroundAim : IGroundShotAim
    {
        public int Correction;                                                     // 选姿势时存下的俯仰整数(M3b-2b:放行时不再现算)
        public readonly List<(GroundShotRelease Release, HeroProjectile Shot)> After = new List<(GroundShotRelease, HeroProjectile)>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
            => new GroundStanceChoice(DefaultGroundShotAim.Instance.ChooseStance(hero, dirX, dirY, finisher).Stance, 0, Correction);

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot) => After.Add((release, shot));
    }

    private sealed class FixedAirAim : IAirShotAim
    {
        public double Correction;
        public readonly List<(AirShotRelease Release, HeroProjectile Shot)> After = new List<(AirShotRelease, HeroProjectile)>();

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release) => Correction;

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release) => 0.0;

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot) => After.Add((release, shot));
    }

    [Fact]
    public void TheGroundLaunchPitchIsTheParticlePitchPlusTheAimCorrectionPlusTheScatterAndTheAimGetsItsCallbacks()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1]);                         // 第 1 把上射 .ptl:俯仰取夹具的 GroundUpPitch[1],直径 13(半径上限 6,累积 363)
        var aim = new FixedGroundAim { Correction = 3 };
        s.GroundShotAim = aim;
        s.ScatterRandom = ScatterDraws.Cycle(270, 363).Next;                       // 方位角 270°、偏角 6:偏移 (0, −6)

        List<HeroProjectile> shots = HoldAttack(s, 130);

        Assert.NotEmpty(shots);
        foreach (HeroProjectile b in shots)
        {
            Assert.Equal(3.0, b.PitchCorrectionDegrees);
            Assert.Equal(GunShots.GroundUpPitch[1] + 3.0 - 6.0, b.LaunchPitchDegrees);        // 基准(.ptl 的俯仰)+ 修正 3 + 散布 −6
            Assert.Equal(0.0, b.YawDegrees);                                       // 水平方向:基准 0 + 瞄准(M3b-1 恒 0)+ 散布 0
        }
        Assert.Equal(shots.Count, aim.After.Count);                                // 每开出一发回调一次
        Assert.Equal(shots, aim.After.Select(a => a.Shot).ToList());
    }

    [Fact]
    public void TheAirLaunchPitchIsTheParticlePitchPlusTheAirAimCorrectionPlusTheScatterAndTheAimGetsItsCallbacks()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);                         // 第 0 把跳射:俯仰 0、直径 9(半径上限 4,累积 172)
        var aim = new FixedAirAim { Correction = -2.0 };
        s.AirShotAim = aim;
        s.ScatterRandom = new ScatterDraws(270, 172).Next;                         // 方位角 270°、偏角 4:偏移 (0, −4)

        HeroProjectile b = FireInTheAir(s);

        Assert.Equal(-2.0, b.PitchCorrectionDegrees);
        Assert.Equal(0.0 - 2.0 - 4.0, b.LaunchPitchDegrees);                       // 基准 0 + 修正 −2 + 散布 −4 = −6
        (AirShotRelease release, HeroProjectile shot) = Assert.Single(aim.After);
        Assert.Same(b, shot);
        Assert.Equal((1, 0), (release.Number, release.Gun));                       // 这次跳跃的第 1 发、第 0 把枪
        Assert.Contains(release.Hand, new[] { 1, 2 });
    }

    [Fact]
    public void TheAirAimDefaultsToNoCorrectionAndNullRestoresTheDefault()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[3]);                         // 第 3 把:没有散布,只看修正
        Assert.IsType<GunnerAimController>(s.AirShotAim);                          // M3b-2b:枪手会话缺省装的是自动瞄准(旧断言是 DefaultAirShotAim:见旧断言改写表);null 才回到不修正的缺省
        s.AirShotAim = new FixedAirAim { Correction = 9.0 };
        Assert.IsType<FixedAirAim>(s.AirShotAim);
        s.AirShotAim = null;
        Assert.Same(DefaultAirShotAim.Instance, s.AirShotAim);

        HeroProjectile b = FireInTheAir(s);

        Assert.Equal(0.0, b.PitchCorrectionDegrees);
        Assert.Equal((double)GunShots.PitchDegrees[3], b.LaunchPitchDegrees);
    }

    // ------------------------------------------------------------------ 没有注入随机源时:会话自己的一路(按种子)

    private static RoomCombatSession Seeded(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, int seed)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(w.Assets, GunnerLookWorld.EmptyMap(), new List<RoomGate>(), 300, 100, false, seed, false, w.NewHeroWearing(weapon), null, w.Job);
        Assert.NotNull(s);
        return s;
    }

    [Fact]
    public void WithoutAnInjectedSourceTheSessionDrawsFromItsOwnSeededStreamWithinTheConeAndTheSameSeedGivesTheSameShots()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ShotGuns[0];                       // 上射直径 11:半径上限 5

        List<HeroProjectile> a = HoldAttack(Seeded(w, gun, 7), 110);
        List<HeroProjectile> b = HoldAttack(Seeded(w, gun, 7), 110);
        List<HeroProjectile> c = HoldAttack(Seeded(w, gun, 8), 110);

        Assert.Equal(4, a.Count);
        Func<List<HeroProjectile>, (int, int, int, int)[]> key = list => list.Select(x => (x.Scatter.Azimuth, x.Scatter.Radius, x.Scatter.Yaw, x.Scatter.Pitch)).ToArray();
        Assert.Equal(key(a), key(b));                                              // 同种子同序列
        Assert.NotEqual(key(a), key(c));                                           // 种子不同:序列不同(四发全都相同的概率可以忽略;这里用的两个种子是实测过不同的)
        foreach (HeroProjectile x in a.Concat(c))
        {
            Assert.InRange(x.Scatter.Radius, 0, 5);
            Assert.True(x.Scatter.Yaw * x.Scatter.Yaw + x.Scatter.Pitch * x.Scatter.Pitch <= 25);
            Assert.InRange(x.Scatter.Azimuth, 0, 359);
        }
    }

    [Fact]
    public void TheScatterStreamIsNotTheSessionSeedItselfSoDifferentSeedsGiveDifferentFirstShots()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ShotGuns[0];
        var firsts = new HashSet<(int, int)>();
        for (int seed = 1; seed <= 12; seed++)
        {
            HeroProjectile first = HoldAttack(Seeded(w, gun, seed), 24)[0];
            firsts.Add((first.Scatter.Azimuth, first.Scatter.Radius));
        }

        Assert.True(firsts.Count >= 6, "12 个种子的第一发 (方位角, 偏角) 应当很分散,实际只有 " + firsts.Count + " 种");
    }

    // ------------------------------------------------------------------ 变异补测(接力):固定种子的手算序列;开枪只动自己那一路随机;空中放行信息的手与序号

    private static (int Azimuth, int Radius, int Yaw, int Pitch)[] Key(IEnumerable<ScatterOffset> offsets)
    {
        return offsets.Select(x => (x.Azimuth, x.Radius, x.Yaw, x.Pitch)).ToArray();
    }

    [Fact]
    public void TheSessionsOwnScatterStreamIsTheClientLcgOverTheDerivedSeedAndEachDrawIsItsRawValueModuloTheBound()
    {
        // 固定种子的手算序列(外部脚本照定义推的)。会话种子取 7:这一路的初始种子 = 7 × 668265263 + 2654435761,对 2 的 32 次方取模,得 3037325306;
        // 客户端线性同余(ClientRandom)的前八个原始值(每一发先后各取一个):
        //   1948955250、534904687;761603479、987578079;190923621、2059520972;2015463592、2084352261。
        // 第 0 把枪的上射:方位角抽签的上界是 360,偏角抽签的上界是 260(见类注释);每次抽签 = 原始值 取余 上界:
        //   方位角抽签依次 210、79、141、352;偏角抽签依次 187、59、132、121
        //   (上界各多 1 的写法会得到 2、335、107、231 与 64、15、248、258:一定是别的数)。
        // 偏角(半径)= 累积表里第一个不小于偏角抽签的下标,都小于它就取半径上限;偏移 = 半径 × float32 三角值,向零取整:
        //   第一发:抽签超出表中的前几项,半径取上限;水平 −4.33、俯仰 −2.50,取整后是 (−4, −2)
        //   第二发:第一个 ≥ 59 的累积值是 103,半径 3;水平 0.57、俯仰 2.94 → (0, 2)
        //   第三、四发:第一个 ≥ 132 与 ≥ 121 的都是 172,半径 4;水平 −3.11 与 3.96、俯仰 2.52 与 −0.56 → (−3, 2) 与 (3, 0)
        // 这个测试把"种子派生常量"(668265263、2654435761:本项目自己任意选的占位)也钉住了:换常量要同步改上面的字面数。
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ShotGuns[0];

        List<HeroProjectile> shots = HoldAttack(Seeded(w, gun, 7), 110);

        Assert.Equal(4, shots.Count);
        Assert.Equal(new[] { (210, 5, -4, -2), (79, 3, 0, 2), (141, 4, -3, 2), (352, 4, 3, 0) }, Key(shots.Select(b => b.Scatter)));
    }

    [Fact]
    public void FiringOnTheGroundAndInTheAirAdvancesOnlyTheScatterStreamAndLeavesEveryOtherRandomSequenceWhereItWas()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ShotGuns[0];
        // 前提:快照读得到自己那一路(散布)与别的六路(怪物语音、.act 声音、.act 粒子、三路掉落)
        string[] streams = { "_scatterSeed", "_voiceSeed", "_actSoundSeed", "_actParticleSeed", "_dropRandom", "_itemRandom", "_objectRandom" };
        foreach (bool air in new[] { false, true })
        {
            RoomCombatSession s = Seeded(w, gun, 7);
            SortedDictionary<string, uint> before = SessionRandomStates.Snapshot(s);
            Assert.All(streams, name => Assert.Contains(name, before.Keys));

            if (air)
            {
                Assert.NotNull(FireInTheAir(s));
            }
            else
            {
                Assert.Equal(4, HoldAttack(s, 110).Count);                             // 地面一整轮:三发连发 + 终结弹
            }

            SortedDictionary<string, uint> after = SessionRandomStates.Snapshot(s);
            string[] moved = before.Keys.Where(k => before[k] != after[k]).ToArray();
            Assert.Equal(new[] { "_scatterSeed" }, moved);                             // 动了的只有散布自己那一路:开枪之后别的序列的下一个值与没开枪时相同
        }
    }

    [Fact]
    public void EveryAirReleaseHandsTheAimItsHandItsRunningNumberAndItsGunSoTheNumberCountsOnWhileTheHandAlternates()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);                         // 第 4 把:一次起跳最多 4 发(右、左、右、左)
        var aim = new FixedAirAim();
        s.AirShotAim = aim;
        s.ScatterRandom = ScatterDraws.Cycle(0, 0).Next;
        s.Hero.JumpPower *= 3.0;                                                   // 跳得高一点,一次起跳放得完 4 发

        for (int i = 0; i < 600 && s.Hero.AirShotReleases < 4; i++)
        {
            s.SkillsHeld = i >= 12 ? SkillKeys.Attack : SkillKeys.None;            // 第 12 步按下攻击键并一直按着
            s.Update(10, 0, 0, i == 12, i == 0);
        }

        Assert.Equal(4L, s.Hero.AirShotReleases);
        // (手, 序号, 枪):第 3 发起序号与手不同(右手的第 3 发是 (1, 3))
        Assert.Equal(new[] { (1, 1, 4), (2, 2, 4), (1, 3, 4), (2, 4, 4) }, aim.After.Select(a => (a.Release.Hand, a.Release.Number, a.Release.Gun)).ToArray());
    }
}
