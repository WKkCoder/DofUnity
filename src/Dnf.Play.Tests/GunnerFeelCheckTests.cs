using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check feel</c>(M3b-1)里与数据来源无关的函数:固定种子抽样与它的四条判据(<see cref="GunnerFeel.DrawMany"/>、<see cref="GunnerFeel.DrawChecks"/>)、
/// 会话探测(<see cref="GunnerFeel.ProbeGround"/>、<see cref="GunnerFeel.ProbeAir"/>:空房间里按住攻击键走完地面一轮、起跳后按到落地,逐步记下新出现的火光与烟尘、新子弹的散布、放出的声音标签)、
/// 把观察对一遍的 <see cref="GunnerFeel.CheckProbe"/> 与特殊枪的 <see cref="GunnerFeel.CheckUnknownGun"/>、静态一节的小判据(动画读得到、固定标签展开),
/// 以及 <c>ground</c>/<c>shoot</c> 用的"散布随机源换成恒 0"(<see cref="GunnerShoot.ApplyScatterPolicy"/>)。
/// 拿合成的枪手世界(<see cref="GunShotSpec.WithMuzzleEffects"/>:五把标准枪,上射、下射、跳射 .ptl 各带一个编的圆形直径(<see cref="GunShots.ScatterUp"/> 等,第 3 把没有),十二个火光与四个烟尘动画)跑,
/// 保证这个命令的判据本身站得住:该过的过、该报的报(逐项弄坏一份好的观察、换一份期望、缺动画的世界,都会逐项报)。真数据那一面(挑武器、造会话、读 audio.xml)只能在本机跑,见 M3b-1 的报告。
/// <para>
/// 手算的前提(夹具里编的数):连发长度 <see cref="GunShots.BurstLength"/> 为 5、4、6、2、7 → 普通发 max(1, L − 2) 为 3、2、4、1、5 发,每轮地面链放行 = 普通发 + 1 发终结弹 = 4、3、5、2、6 次;
/// 火枪(第 2 把)每发另有小烟与大烟各一个;每个带圆形项的配方,一颗子弹抽 2 次随机数(方位角、偏角;一半直径在 1 到 181 之内),没有圆形项的(第 3 把)一次也不抽。
/// </para>
/// </summary>
public class GunnerFeelCheckTests
{
    private const int MaleJob = 2;
    private const int FemaleJob = 5;
    private const int Musket = 2;
    private const int NoScatterGun = 3;

    /// <summary>每轮地面链的放行次数(见类说明)。</summary>
    private static readonly int[] ChainReleases = { 4, 3, 5, 2, 6 };

    /// <summary>抽样用的次数与种子:与产品里的常量无关,足够多又不拖慢测试。</summary>
    private const int TestDraws = 600;
    private const uint TestSeed = 424243u;

    private static RoomCombatSession Gunner(GunnerLookWorld w, int gun, bool boostJump = false)
    {
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), false);
        if (boostJump)
        {
            s.Hero.JumpPower *= 3.0;                // 夹具里的一次起跳不够放完一整套空中序列,与 M3b-1 B 的会话测试同一个做法
        }
        return s;
    }

    private static int Diameter(int gun, GunnerFlashPose pose)
    {
        return pose == GunnerFlashPose.Up ? GunShots.ScatterUp[gun] : pose == GunnerFlashPose.Down ? GunShots.ScatterDown[gun] : GunShots.ScatterJump[gun];
    }

    private static GunnerFeel.FeelExpect ExpectOf(int job, int gun, GunnerFlashPose pose, int releases, bool gateOn = true)
    {
        int diameter = Diameter(gun, pose);
        return new GunnerFeel.FeelExpect
        {
            Female = job == FemaleJob, Gun = gun, Pose = pose, Releases = releases, GateOn = gateOn, Scatters = diameter > 0, Diameter = diameter,
        };
    }

    private static void AssertAllPass(IEnumerable<(bool Ok, string What)> checks)
    {
        foreach ((bool ok, string what) in checks)
        {
            Assert.True(ok, what);
        }
    }

    private static List<string> Failed(IEnumerable<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    private static GunnerFeel.FeelObs GoodGround(GunnerLookWorld w, int gun, bool down, out GunnerFeel.FeelExpect expect)
    {
        RoomCombatSession s = Gunner(w, gun);
        GunnerFlashPose pose = down ? GunnerFlashPose.Down : GunnerFlashPose.Up;
        expect = ExpectOf(w.Job, gun, pose, ChainReleases[gun]);
        return GunnerFeel.ProbeGround(s, ChainReleases[gun], down);
    }

    public static IEnumerable<object[]> GunsJobsStances()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            for (int gun = 0; gun < ChainReleases.Length; gun++)
            {
                yield return new object[] { gun, job, false };
                yield return new object[] { gun, job, true };
            }
        }
    }

    public static IEnumerable<object[]> GunsAndJobs()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            for (int gun = 0; gun < ChainReleases.Length; gun++)
            {
                yield return new object[] { gun, job };
            }
        }
    }

    // ------------------------------------------------------------------ 固定种子抽样与四条判据

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]                     // 一半直径 0:只抽方位角
    [InlineData(2, 2)]                     // 一半直径 1:方位角 + 偏角
    [InlineData(363, 2)]                   // 一半直径 181:累积表的最后一格还够
    [InlineData(364, 1)]                   // 一半直径 182:超出累积表,只抽方位角
    [InlineData(1000, 1)]
    public void ThePerShotCallCountFollowsHalfTheDiameterAndTheTableLength(int diameter, int calls)
    {
        Assert.Equal(calls, GunnerFeel.CallsPerShot(diameter));
    }

    [Theory]
    [InlineData(11, 5)]
    [InlineData(1, 0)]
    [InlineData(364, 182)]
    public void HalfTheDiameterIsIntegerDivision(int diameter, int half)
    {
        Assert.Equal(half, GunnerFeel.Half(diameter));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(23)]
    [InlineData(2)]
    [InlineData(361)]                      // 一半直径 180:累积表里最后一格有权重
    public void FixedSeedDrawsStayWithinHalfTheDiameterAreNotAllZeroAndAskTwoRandomsEach(int diameter)
    {
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(diameter, TestSeed, TestDraws);

        Assert.Equal(TestDraws, s.Count);
        Assert.InRange(s.MaxRadius, 0, diameter / 2);
        Assert.InRange(s.MaxYaw, 0, diameter / 2);
        Assert.InRange(s.MaxPitch, 0, diameter / 2);
        Assert.Equal(0, s.Malformed);
        Assert.Equal(TestDraws * 2, s.Calls);
        if (diameter > 2)
        {
            Assert.True(s.NonZero > 0, "半径够大时抽 " + TestDraws + " 次不会全是 0");
            Assert.True(s.MaxRadius > 0 && s.MaxYaw > 0 && s.MaxPitch > 0, "半径够大时三个最大值都该是正的(取最大、不是取最小)");
        }
        AssertAllPass(GunnerFeel.DrawChecks(s, diameter, "枪"));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(23)]
    [InlineData(361)]
    public void TheDrawStatisticsEqualAnIndependentReferenceLoop(int diameter)
    {
        // 参照:自己写一遍循环(用同一个随机源类、同一个抽样),水平与俯仰偏移取绝对值再比大小
        var source = new GunnerFeel.ScatterSource(TestSeed);
        int maxRadius = 0, maxYaw = 0, maxPitch = 0, nonZero = 0;
        for (int i = 0; i < TestDraws; i++)
        {
            ScatterOffset o = GunnerScatter.Sample(diameter, source.Next);
            maxRadius = Math.Max(maxRadius, o.Radius);
            maxYaw = Math.Max(maxYaw, Math.Abs(o.Yaw));
            maxPitch = Math.Max(maxPitch, Math.Abs(o.Pitch));
            nonZero += o.Yaw != 0 || o.Pitch != 0 ? 1 : 0;
        }

        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(diameter, TestSeed, TestDraws);

        Assert.Equal(maxRadius, s.MaxRadius);
        Assert.Equal(maxYaw, s.MaxYaw);
        Assert.Equal(maxPitch, s.MaxPitch);
        Assert.Equal(nonZero, s.NonZero);
        Assert.Equal(source.Calls, s.Calls);
    }

    // ------------------------------------------------------------------ 四条判据对故意做坏的抽样器逐项报(抽样器经 DrawMany 的可选参数注入)

    /// <summary>做坏的抽样器:每次恰好问两次随机数(与好的一样),返回 <paramref name="make"/>(第几次) 给的偏移。</summary>
    private static GunnerFeel.DrawStats DrawBroken(int diameter, Func<int, ScatterOffset> make)
    {
        int shot = 0;
        return GunnerFeel.DrawMany(diameter, TestSeed, TestDraws, (_, rand) =>
        {
            rand(360);
            rand(2);
            return make(shot++);
        });
    }

    private const int BrokenDiameter = 11;                  // 一半直径 5

    [Theory]
    [InlineData(1, 0, 6)]                                   // 只有偏角超过
    [InlineData(6, 0, 5)]                                   // 只有水平偏移超过
    [InlineData(-6, 0, 5)]                                  // 水平偏移是负的:取绝对值
    [InlineData(0, 6, 5)]                                   // 只有俯仰偏移超过
    [InlineData(0, -6, 5)]                                  // 俯仰偏移是负的
    public void ABrokenSamplerWhoseOffsetsExceedHalfTheDiameterIsCaughtOnEachAxis(int yaw, int pitch, int radius)
    {
        GunnerFeel.DrawStats s = DrawBroken(BrokenDiameter, _ => new ScatterOffset(yaw, pitch, 90, 0, radius));
        List<string> failed = Failed(GunnerFeel.DrawChecks(s, BrokenDiameter, "枪"));

        Assert.Equal(Math.Max(radius, 0), s.MaxRadius);
        Assert.Equal(Math.Abs(yaw), s.MaxYaw);
        Assert.Equal(Math.Abs(pitch), s.MaxPitch);
        Assert.Contains("超过了一半直径", Assert.Single(failed));
    }

    [Fact]
    public void ABrokenSamplerThatNeverBendsABulletIsCaughtAsAllZero()
    {
        GunnerFeel.DrawStats s = DrawBroken(BrokenDiameter, _ => new ScatterOffset(0, 0, 90, 0, 0));

        Assert.Equal(0, s.NonZero);
        Assert.Contains("偏移全是 0", Assert.Single(Failed(GunnerFeel.DrawChecks(s, BrokenDiameter, "枪"))));
    }

    [Fact]
    public void AnOffsetOnJustOneAxisAlreadyCountsAsBent()
    {
        GunnerFeel.DrawStats yawOnly = DrawBroken(BrokenDiameter, _ => new ScatterOffset(1, 0, 90, 0, 1));
        GunnerFeel.DrawStats pitchOnly = DrawBroken(BrokenDiameter, _ => new ScatterOffset(0, -1, 90, 0, 1));

        Assert.Equal(TestDraws, yawOnly.NonZero);
        Assert.Equal(TestDraws, pitchOnly.NonZero);
        Assert.Empty(Failed(GunnerFeel.DrawChecks(yawOnly, BrokenDiameter, "枪")));
        Assert.Empty(Failed(GunnerFeel.DrawChecks(pitchOnly, BrokenDiameter, "枪")));
    }

    [Theory]
    [InlineData(-1, 91)]                                    // 方位角为负
    [InlineData(360, -270)]                                 // 方位角到了 360
    [InlineData(361, -271)]                                 // 方位角超过 360
    [InlineData(10, 10)]                                    // 滚转不是 90 − 方位角
    [InlineData(10, 100)]                                   // 滚转是 90 + 方位角
    [InlineData(0, 0)]                                      // 方位角对,滚转没设
    public void ABrokenSamplerWithABadAzimuthOrRollIsCaughtAsMalformed(int azimuth, int roll)
    {
        GunnerFeel.DrawStats s = DrawBroken(BrokenDiameter, _ => new ScatterOffset(1, 0, roll, azimuth, 1));

        Assert.Equal(TestDraws, s.Malformed);
        Assert.Contains("方位角", Assert.Single(Failed(GunnerFeel.DrawChecks(s, BrokenDiameter, "枪"))));
    }

    [Fact]
    public void TheAzimuthEndsZeroAndThreeFiftyNineWithTheirRollsAreNotMalformed()
    {
        // 奇偶次交替给两端:0(滚转 90)与 359(滚转 −269)
        GunnerFeel.DrawStats s = DrawBroken(BrokenDiameter, n => n % 2 == 0 ? new ScatterOffset(1, 0, 90, 0, 1) : new ScatterOffset(1, 0, -269, 359, 1));

        Assert.Equal(0, s.Malformed);
        Assert.Empty(Failed(GunnerFeel.DrawChecks(s, BrokenDiameter, "枪")));
    }

    [Theory]
    [InlineData(0)]                                         // 一次也不问
    [InlineData(1)]                                         // 只问方位角
    [InlineData(3)]                                         // 多问一次
    public void ABrokenSamplerThatAsksTheWrongNumberOfRandomsIsCaughtByTheCallCount(int callsPerShot)
    {
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(BrokenDiameter, TestSeed, TestDraws, (_, rand) =>
        {
            for (int i = 0; i < callsPerShot; i++)
            {
                rand(360);
            }
            return new ScatterOffset(1, 0, 90, 0, 1);
        });

        Assert.Equal(TestDraws * callsPerShot, s.Calls);
        Assert.Contains("随机数调用", Assert.Single(Failed(GunnerFeel.DrawChecks(s, BrokenDiameter, "枪"))));
    }

    [Fact]
    public void ADiameterOfOneDrawsOnlyTheAzimuthAndTheDrawChecksReportTheAllZeroOffsets()
    {
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(1, TestSeed, TestDraws);

        Assert.Equal(TestDraws, s.Calls);                   // 每次只问方位角
        Assert.Equal(0, s.NonZero);
        Assert.Equal(0, s.MaxRadius);
        List<string> failed = Failed(GunnerFeel.DrawChecks(s, 1, "枪"));
        Assert.Single(failed);
        Assert.Contains("偏移全是 0", failed[0]);
    }

    [Fact]
    public void ADiameterOutOfTheTableOnlyDrawsTheAzimuthToo()
    {
        const int Huge = 500;
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(Huge, TestSeed, TestDraws);

        Assert.Equal(TestDraws, s.Calls);
        Assert.Equal(0, s.NonZero);
        Assert.Equal(TestDraws * GunnerFeel.CallsPerShot(Huge), s.Calls);
    }

    [Fact]
    public void ADiameterThatIsNotPositiveDrawsNothingAtAll()
    {
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(0, TestSeed, TestDraws);

        Assert.Equal(0, s.Calls);
        Assert.Equal(0, s.NonZero);
        Assert.Equal(0, s.Malformed);
    }

    [Fact]
    public void TheDrawSourceCountsEveryCallAndIsReproducible()
    {
        var a = new GunnerFeel.ScatterSource(TestSeed);
        var b = new GunnerFeel.ScatterSource(TestSeed);
        var first = new List<int>();
        for (int i = 0; i < 20; i++)
        {
            first.Add(a.Next(360));
        }

        Assert.Equal(20, a.Calls);
        Assert.Equal(first, Enumerable.Range(0, 20).Select(_ => b.Next(360)));
        Assert.All(first, v => Assert.InRange(v, 0, 359));
        Assert.Equal(0, b.Next(0));                         // 没有范围:返回 0(也计一次)
        Assert.Equal(21, b.Calls);
    }

    [Fact]
    public void EachDrawCheckReportsItsOwnViolation()
    {
        const int Diameter = 11;                            // 一半直径 5,每次抽 2 次
        GunnerFeel.DrawStats Good() => GunnerFeel.DrawMany(Diameter, TestSeed, TestDraws);

        GunnerFeel.DrawStats radius = Good();
        radius.MaxRadius = 6;
        GunnerFeel.DrawStats yaw = Good();
        yaw.MaxYaw = 6;
        GunnerFeel.DrawStats pitch = Good();
        pitch.MaxPitch = 6;
        GunnerFeel.DrawStats zero = Good();
        zero.NonZero = 0;
        GunnerFeel.DrawStats bad = Good();
        bad.Malformed = 1;
        GunnerFeel.DrawStats calls = Good();
        calls.Calls += 1;

        Assert.Empty(Failed(GunnerFeel.DrawChecks(Good(), Diameter, "枪")));
        foreach (GunnerFeel.DrawStats s in new[] { radius, yaw, pitch })
        {
            List<string> failed = Failed(GunnerFeel.DrawChecks(s, Diameter, "枪"));
            Assert.Single(failed);
            Assert.Contains("超过了一半直径", failed[0]);
        }
        Assert.Contains("偏移全是 0", Assert.Single(Failed(GunnerFeel.DrawChecks(zero, Diameter, "枪"))));
        Assert.Contains("方位角", Assert.Single(Failed(GunnerFeel.DrawChecks(bad, Diameter, "枪"))));
        Assert.Contains("随机数调用", Assert.Single(Failed(GunnerFeel.DrawChecks(calls, Diameter, "枪"))));
    }

    [Fact]
    public void TheDrawChecksOnTheRadiusLimitAreInclusive()
    {
        GunnerFeel.DrawStats s = GunnerFeel.DrawMany(11, TestSeed, TestDraws);
        s.MaxRadius = 5;                                    // 恰好等于一半直径:不算超过
        s.MaxYaw = 5;
        s.MaxPitch = 5;

        Assert.Empty(Failed(GunnerFeel.DrawChecks(s, 11, "枪")));
    }

    // ------------------------------------------------------------------ 地面探测:每种枪 × 两个性别 × 上下射,逐项过

    [Theory]
    [MemberData(nameof(GunsJobsStances))]
    public void EveryGroundProbeOfTheSyntheticWorldPassesAllTheChecksWithTheHandComputedCounts(int gun, int job, bool down)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);

        GunnerFeel.FeelObs r = GoodGround(w, gun, down, out GunnerFeel.FeelExpect e);

        int releases = ChainReleases[gun];
        Assert.False(r.TimedOut);
        Assert.Equal(releases, r.Releases);
        Assert.Equal(releases, r.Fired);
        Assert.Equal(releases, r.Bullets);
        Assert.Equal((long)releases, r.PlacedFlashes);
        Assert.Equal(releases, r.FlashEffects.Count);
        Assert.Equal(gun == Musket ? 2L * releases : 0L, r.PlacedExtras);
        Assert.Equal(0L, r.Missing);
        Assert.Equal(e.Diameter > 0 ? 2 * releases : 0, r.Draws);
        List<(bool Ok, string What)> checks = GunnerFeel.CheckProbe(r, e, true, "枪 " + gun);
        Assert.True(checks.Count >= 17, "判据个数 " + checks.Count);
        AssertAllPass(checks);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(NoScatterGun, false)]
    public void TheGroundScatterOffsetsAreExactlyTheFixedSeedDrawsInBulletOrder(int gun, bool down)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, gun, down, out GunnerFeel.FeelExpect e);

        var source = new GunnerFeel.ScatterSource(GunnerFeel.SessionDrawSeed);
        List<ScatterOffset> expected = Enumerable.Range(0, ChainReleases[gun]).Select(_ => GunnerScatter.Sample(e.Diameter, source.Next)).ToList();

        Assert.Equal(expected, r.Scatters);
        Assert.Equal(source.Calls, r.Draws);
        if (gun == NoScatterGun)
        {
            Assert.All(r.Scatters, s => Assert.True(s.IsZero));
        }
        else
        {
            Assert.Contains(r.Scatters, s => !s.IsZero);        // 抽样不全是 0:这几发里有真的偏出去的
        }
    }

    [Fact]
    public void TheMusketsSmokesAreTwoPerFlashSmallThenLargeAtTheFlashBasePlusTheSmokeOffset()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);

        Assert.Equal(ChainReleases[Musket], r.ExtraEffects.Count / 2);
        for (int k = 0; k < r.FlashEffects.Count; k++)
        {
            GunnerFeel.EffectObs flash = r.FlashEffects[k];
            GunnerFeel.EffectObs small = r.ExtraEffects[2 * k];
            GunnerFeel.EffectObs large = r.ExtraEffects[2 * k + 1];
            Assert.Equal((flash.Step, flash.Step), (small.Step, large.Step));
            Assert.Equal(GunnerMuzzleFlash.SmokePath(GunnerFlashPose.Up, false), small.Path);
            Assert.Equal(GunnerMuzzleFlash.SmokePath(GunnerFlashPose.Up, true), large.Path);
            Assert.True(GunnerMuzzleFlash.SmokeOffset(GunnerFlashPose.Up, false, false, out double sx, out double sy, out double sz));
            Assert.Equal((flash.X + sx, flash.Y + sy, flash.Z + sz), (small.X, small.Y, small.Z));
            Assert.True(GunnerMuzzleFlash.SmokeOffset(GunnerFlashPose.Up, true, false, out double lx, out double ly, out double lz));
            Assert.Equal((flash.X + lx, flash.Y + ly, flash.Z + lz), (large.X, large.Y, large.Z));
        }
        Assert.Equal(e.Releases, r.FlashEffects.Count);
    }

    // ------------------------------------------------------------------ 空中探测

    [Theory]
    [MemberData(nameof(GunsAndJobs))]
    public void EveryAirProbeOfTheSyntheticWorldPassesAllTheChecks(int gun, int job)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, gun, boostJump: true);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeAir(s);

        Assert.False(r.TimedOut);
        Assert.True(r.Releases >= 1, "一次起跳至少开一枪");
        Assert.Equal((long)r.Releases, r.PlacedFlashes);
        Assert.Equal(gun == Musket ? 2L * r.Releases : 0L, r.PlacedExtras);
        Assert.Equal(0L, r.Missing);
        Assert.Equal(Diameter(gun, GunnerFlashPose.Jump) > 0 ? 2 * r.Releases : 0, r.Draws);
        Assert.Equal(1, r.SoundKeys.Count(k => k == GunnerFixedSounds.Tag(gun, GunnerFixedSound.Draw)));
        Assert.Equal(1, r.SoundKeys.Count(k => k == GunnerFixedSounds.Tag(gun, GunnerFixedSound.Holster)));
        List<(bool Ok, string What)> checks = GunnerFeel.CheckProbe(r, ExpectOf(job, gun, GunnerFlashPose.Jump, 0), false, "枪 " + gun);
        Assert.True(checks.Count >= 15, "判据个数 " + checks.Count);
        AssertAllPass(checks);
    }

    [Fact]
    public void TheAirFlashesAlternateTheHandsAndStandAtTheJumpTablePlusTheRightHandExtra()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, 0, boostJump: true);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeAir(s);

        Assert.True(r.FlashEffects.Count >= 2, "前提:这一跳至少开两枪");
        Assert.Equal(1, r.FlashEffects[0].Hand);            // 第一发是右手
        Assert.Equal(2, r.FlashEffects[1].Hand);
        Assert.All(r.FlashEffects, f => Assert.Equal(GunnerMuzzleFlash.FlashPath(GunnerFlashPose.Jump, 0), f.Path));
        Assert.All(r.FlashEffects, f => Assert.True(f.HeroZ > 0.0, "放行时主角在空中"));
    }

    // ------------------------------------------------------------------ 探测的失败路径

    [Fact]
    public void AGunnerWithoutAWeaponNeverReleasesAndTheGroundProbeTimesOut()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = w.CreateSession(w.NewHero(), false);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(s, 1, false);

        Assert.True(r.TimedOut);
        Assert.Equal(0, r.Releases);
        Assert.Equal(0, r.Draws);
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, 0, GunnerFlashPose.Up, 1), true, "枪 0"));
        Assert.Equal(2, failed.Count);
        Assert.Contains("没有走完", failed[0]);
        Assert.Contains("一枪也没有开出", failed[1]);
    }

    [Fact]
    public void AHeroThatCannotLeaveTheGroundTimesOutTheAirProbe()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, 0);
        s.Hero.JumpPower = 0.0;

        GunnerFeel.FeelObs r = GunnerFeel.ProbeAir(s);

        Assert.True(r.TimedOut);
        Assert.Equal(0, r.Releases);
        Assert.Contains(Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, 0, GunnerFlashPose.Jump, 0), false, "枪 0")), f => f.Contains("没有走完"));
    }

    // ------------------------------------------------------------------ 弄坏世界:该报的报

    [Fact]
    public void AWorldWithoutAnyMuzzleAnimationReportsMissingFlashesAndSmokes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, MaleJob);
        RoomCombatSession s = Gunner(w, Musket);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(s, ChainReleases[Musket], false);

        Assert.Equal(0L, r.PlacedFlashes);
        Assert.Equal(0L, r.PlacedExtras);
        Assert.Equal(3L * ChainReleases[Musket], r.Missing);       // 每发:火光 + 小烟 + 大烟三个都读不到
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket]), true, "枪 2"));
        Assert.Contains(failed, f => f.Contains("放出的火光"));
        Assert.Contains(failed, f => f.Contains("读不到而没放出"));
        Assert.Contains(failed, f => f.Contains("放出的附加特效"));
    }

    [Fact]
    public void AWorldWithTheFlashesButNotTheSmokesStillFlagsTheMusketsMissingSmokes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, MaleJob);

        GunnerFeel.FeelObs musket = GunnerFeel.ProbeGround(Gunner(w, Musket), ChainReleases[Musket], false);
        GunnerFeel.FeelObs pistol = GunnerFeel.ProbeGround(Gunner(w, 0), ChainReleases[0], false);

        Assert.Equal((long)ChainReleases[Musket], musket.PlacedFlashes);
        Assert.Equal(2L * ChainReleases[Musket], musket.Missing);
        List<string> failed = Failed(GunnerFeel.CheckProbe(musket, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket]), true, "枪 2"));
        Assert.Contains(failed, f => f.Contains("读不到而没放出"));
        Assert.Contains(failed, f => f.Contains("放出的附加特效"));
        Assert.DoesNotContain(failed, f => f.Contains("放出的火光"));
        AssertAllPass(GunnerFeel.CheckProbe(pistol, ExpectOf(MaleJob, 0, GunnerFlashPose.Up, ChainReleases[0]), true, "枪 0"));      // 左轮没有烟尘:两样都不缺
    }

    [Fact]
    public void AWorldWithTheSmokesButNotTheFlashesFlagsTheMissingFlashes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, MaleJob);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(Gunner(w, Musket), ChainReleases[Musket], false);

        Assert.Equal(0L, r.PlacedFlashes);
        Assert.Equal((long)ChainReleases[Musket], r.Missing);
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket]), true, "枪 2"));
        Assert.Contains(failed, f => f.Contains("放出的火光"));
        Assert.Contains(failed, f => f.Contains("读不到而没放出"));
    }

    [Fact]
    public void TurningTheExtraEffectsGateOffLeavesTheFlashesAndDropsEverySmokeAndTheCheckKnowsThat()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, Musket);
        s.GunExtraEffects = false;

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(s, ChainReleases[Musket], false);

        Assert.Equal((long)ChainReleases[Musket], r.PlacedFlashes);
        Assert.Equal(0L, r.PlacedExtras);
        Assert.Empty(r.ExtraEffects);
        Assert.Equal(0L, r.Missing);
        AssertAllPass(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket], gateOn: false), true, "枪 2"));
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket], gateOn: true), true, "枪 2"));
        Assert.Contains(failed, f => f.Contains("放出的附加特效") && f.Contains("火枪每发小烟与大烟各一个"));
    }

    [Fact]
    public void AnOpenGateThatStillDropsSmokesIsFlaggedWhenTheCheckExpectsTheGateClosed()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(Gunner(w, Musket), ChainReleases[Musket], false);

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[Musket], gateOn: false), true, "枪 2"));
        Assert.Contains(failed, f => f.Contains("放出的附加特效") && f.Contains("闸门关着"));
    }

    [Fact]
    public void AGunThatIsNotAMusketHasNoExtrasEvenWithTheGateOnAndTheCheckSaysSo()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);

        GunnerFeel.FeelObs r = GunnerFeel.ProbeGround(Gunner(w, 0), ChainReleases[0], false);

        Assert.Equal(0L, r.PlacedExtras);
        Assert.Empty(r.ExtraEffects);
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, ExpectOf(MaleJob, Musket, GunnerFlashPose.Up, ChainReleases[0]), true, "枪 2"));
        Assert.NotEmpty(failed);                            // 期望按火枪对一把没有烟尘的枪:路径、位置、附加特效、标签都对不上
    }

    // ------------------------------------------------------------------ 换一份期望:同一份好观察对不上别的规则

    private static readonly (string Name, Action<GunnerFeel.FeelExpect> Tamper, string Keyword)[] WrongExpectationList =
    {
        ("姿势写成下射", e => e.Pose = GunnerFlashPose.Down, "动画不是该姿势该枪种"),
        ("枪种写成左轮", e => e.Gun = 0, "动画不是该姿势该枪种"),
        ("性别写成女", e => e.Female = true, "位置不是"),
        ("放行次数多一", e => e.Releases += 1, "该是"),
        ("闸门写成关", e => e.GateOn = false, "放出的附加特效"),
        ("写成没有圆形项", e => e.Scatters = false, "没有圆形散布项,散布随机数却被问了"),
        ("直径写成 1", e => e.Diameter = 1, "散布随机数被问了"),
    };

    public static IEnumerable<object[]> WrongExpectations()
    {
        return Enumerable.Range(0, WrongExpectationList.Length).Select(i => new object[] { i, WrongExpectationList[i].Name });
    }

    [Theory]
    [MemberData(nameof(WrongExpectations))]
    public void AGoodMusketObservationDoesNotMatchAWrongExpectation(int index, string what)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        AssertAllPass(GunnerFeel.CheckProbe(r, e, true, "枪 2"));
        WrongExpectationList[index].Tamper(e);
        string keyword = WrongExpectationList[index].Keyword;

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.True(failed.Any(f => f.Contains(keyword)), what + ":失败说明里该有 \"" + keyword + "\",实际:" + string.Join(" | ", failed));
    }

    [Fact]
    public void ANoScatterGunObservationDoesNotMatchAnExpectationThatItScatters()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, NoScatterGun, false, out GunnerFeel.FeelExpect e);
        Assert.False(e.Scatters);
        e.Scatters = true;
        e.Diameter = GunShots.ScatterUp[0];

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 3"));

        Assert.Contains(failed, f => f.Contains("散布随机数被问了 0 次"));
    }

    // ------------------------------------------------------------------ 弄坏一份好的观察:逐项报

    private static readonly (string Name, Action<GunnerFeel.FeelObs> Tamper, string Keyword)[] BrokenObservationList =
    {
        ("没走完", o => o.TimedOut = true, "没有走完"),
        ("一枪也没开", o => o.Releases = 0, "一枪也没有开出"),
        ("放行次数多一", o => o.Releases += 1, "放行了"),
        ("开枪数多一", o => o.Fired += 1, "三个数该相等"),
        ("子弹少一", o => o.Bullets -= 1, "三个数该相等"),
        ("火光计数少一", o => o.PlacedFlashes -= 1, "放出的火光"),
        ("场上少一个火光", o => o.FlashEffects.RemoveAt(0), "会话数到放出"),
        ("读不到计数不为 0", o => o.Missing = 1, "读不到而没放出"),
        ("火光路径不对", o => o.FlashEffects[1].Path = o.FlashEffects[1].Path + "x", "动画不是该姿势该枪种"),
        ("火光 x 偏一", o => o.FlashEffects[0].X += 1.0, "位置不是"),
        ("火光 y 偏一", o => o.FlashEffects[0].Y += 1.0, "位置不是"),
        ("火光 z 偏一", o => o.FlashEffects[2].Z += 1.0, "位置不是"),
        ("火光朝向反了", o => o.FlashEffects[0].FacingLeft = !o.FlashEffects[0].FacingLeft, "朝向"),
        ("火光速率不对", o => o.FlashEffects[0].Rate += 1.0, "播放速率"),
        ("放行的姿势不对", o => o.FlashEffects[0].ReleaseStance = GroundStance.Down, "姿势不是探测要的上或下"),
        ("终结弹不当终结弹", o => o.FlashEffects[^1].ReleaseStep = GroundShotStep.Burst, "位置不是"),
        ("附加特效计数少一", o => o.PlacedExtras -= 1, "放出的附加特效"),
        ("场上少一个烟尘", o => o.ExtraEffects.RemoveAt(3), "放出的附加特效"),
        ("烟尘的小大对调", o => (o.ExtraEffects[0].Path, o.ExtraEffects[1].Path) = (o.ExtraEffects[1].Path, o.ExtraEffects[0].Path), "烟尘不是"),
        ("烟尘 x 偏一", o => o.ExtraEffects[1].X += 1.0, "烟尘不是"),
        ("烟尘 z 偏一", o => o.ExtraEffects[2].Z += 1.0, "烟尘不是"),
        ("烟尘速率不是 1", o => o.ExtraEffects[0].Rate = 0.5, "烟尘不是"),
        ("烟尘跟别的火光错步", o => o.ExtraEffects[0].Step += 1, "烟尘不是"),
        ("散布多问一次", o => o.Draws += 1, "散布随机数被问了"),
        ("散布半径超一", o => o.Scatters[1] = new ScatterOffset(0, 0, 90, 0, GunShots.ScatterUp[Musket] / 2 + 1), "超过一半直径"),
        ("散布水平偏角超一", o => o.Scatters[1] = new ScatterOffset(-(GunShots.ScatterUp[Musket] / 2 + 1), 0, 90, 0, 0), "超过一半直径"),
        ("散布俯仰偏角超一", o => o.Scatters[1] = new ScatterOffset(0, GunShots.ScatterUp[Musket] / 2 + 1, 90, 0, 0), "超过一半直径"),
        ("散布半径是负数", o => o.Scatters[1] = new ScatterOffset(0, 0, 90, 0, -1), "超过一半直径"),
        ("滚转不是九十减方位角", o => o.Scatters[0] = new ScatterOffset(0, 0, 89, 0, 0), "方位角或滚转"),
        ("方位角超界", o => o.Scatters[0] = new ScatterOffset(0, 0, 90 - 360, 360, 0), "方位角或滚转"),
        ("方位角是负数", o => o.Scatters[0] = new ScatterOffset(0, 0, 91, -1, 0), "方位角或滚转"),
        ("没放挥枪声", o => o.SoundKeys.RemoveAll(k => k == GunnerFixedSounds.Tag(Musket, GunnerFixedSound.Swing)), "挥枪声放了 0 次"),
        ("没放抓枪声", o => o.SoundKeys.RemoveAll(k => k == GunnerFixedSounds.Tag(Musket, GunnerFixedSound.Grab)), "抓枪声放了 0 次"),
        ("地面放了起手声", o => o.SoundKeys.Add(GunnerFixedSounds.Tag(Musket, GunnerFixedSound.Draw)), "空中序列的起手声或收枪声"),
        ("地面放了收枪声", o => o.SoundKeys.Add(GunnerFixedSounds.Tag(Musket, GunnerFixedSound.Holster)), "空中序列的起手声或收枪声"),
        ("串进别的枪种的标签", o => o.SoundKeys.Add(GunnerFixedSounds.Tag(GunnerFixedSounds.BowgunSubType, GunnerFixedSound.Grab)), "别的枪种的固定声标签"),
    };

    public static IEnumerable<object[]> BrokenObservations()
    {
        return Enumerable.Range(0, BrokenObservationList.Length).Select(i => new object[] { i, BrokenObservationList[i].Name });
    }

    [Theory]
    [MemberData(nameof(BrokenObservations))]
    public void ABrokenGroundObservationIsReportedByTheMatchingCheck(int index, string what)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        AssertAllPass(GunnerFeel.CheckProbe(r, e, true, "枪 2"));
        Assert.True(r.FlashEffects.Count >= 3 && r.ExtraEffects.Count >= 4 && r.Scatters.Count >= 2, "前提:观察里有足够多的东西可弄坏");

        BrokenObservationList[index].Tamper(r);
        string keyword = BrokenObservationList[index].Keyword;
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.True(failed.Any(f => f.Contains(keyword)), what + ":失败说明里该有 \"" + keyword + "\",实际:" + string.Join(" | ", failed));
    }

    [Fact]
    public void ABrokenAirObservationIsReportedByTheAirOnlyChecks()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, 0, boostJump: true);
        GunnerFeel.FeelObs r = GunnerFeel.ProbeAir(s);
        GunnerFeel.FeelExpect e = ExpectOf(MaleJob, 0, GunnerFlashPose.Jump, 0);
        AssertAllPass(GunnerFeel.CheckProbe(r, e, false, "枪 0"));
        string draw = GunnerFixedSounds.Tag(0, GunnerFixedSound.Draw);
        string holster = GunnerFixedSounds.Tag(0, GunnerFixedSound.Holster);

        GunnerFeel.FeelObs noDraw = Copy(r);
        noDraw.SoundKeys.RemoveAll(k => k == draw);
        GunnerFeel.FeelObs twoHolsters = Copy(r);
        twoHolsters.SoundKeys.Add(holster);
        GunnerFeel.FeelObs swing = Copy(r);
        swing.SoundKeys.Add(GunnerFixedSounds.Tag(0, GunnerFixedSound.Swing));
        GunnerFeel.FeelObs hand = Copy(r);
        hand.FlashEffects[0].Hand = 2;                      // 第一发该是右手,位置表多加的那一份就对不上了

        Assert.Contains(Failed(GunnerFeel.CheckProbe(noDraw, e, false, "枪 0")), f => f.Contains("起手声放了 0 次"));
        Assert.Contains(Failed(GunnerFeel.CheckProbe(twoHolsters, e, false, "枪 0")), f => f.Contains("收枪声放了 2 次"));
        Assert.Contains(Failed(GunnerFeel.CheckProbe(swing, e, false, "枪 0")), f => f.Contains("地面链的挥枪声或抓枪声"));
        Assert.Contains(Failed(GunnerFeel.CheckProbe(hand, e, false, "枪 0")), f => f.Contains("位置不是"));
    }

    private static GunnerFeel.FeelObs Copy(GunnerFeel.FeelObs o)
    {
        var c = new GunnerFeel.FeelObs
        {
            TimedOut = o.TimedOut, Releases = o.Releases, Fired = o.Fired, Bullets = o.Bullets, PlacedFlashes = o.PlacedFlashes, PlacedExtras = o.PlacedExtras, Missing = o.Missing, Draws = o.Draws,
        };
        c.FlashEffects.AddRange(o.FlashEffects.Select(CopyEffect));
        c.ExtraEffects.AddRange(o.ExtraEffects.Select(CopyEffect));
        c.Scatters.AddRange(o.Scatters);
        c.SoundKeys.AddRange(o.SoundKeys);
        return c;
    }

    private static GunnerFeel.EffectObs CopyEffect(GunnerFeel.EffectObs e)
    {
        return new GunnerFeel.EffectObs
        {
            Step = e.Step, Path = e.Path, X = e.X, Y = e.Y, Z = e.Z, FacingLeft = e.FacingLeft, Rate = e.Rate, HeroX = e.HeroX, HeroY = e.HeroY, HeroZ = e.HeroZ,
            HeroFacingLeft = e.HeroFacingLeft, ReleaseStep = e.ReleaseStep, ReleaseStance = e.ReleaseStance, Hand = e.Hand, ExpectedRate = e.ExpectedRate,
        };
    }

    // ------------------------------------------------------------------ 特殊枪(种类不在 0 到 4)

    [Theory]
    [InlineData(GunShots.ScatterRectangleSubType)]
    [InlineData(GunShots.ScatterZeroSubType)]
    [InlineData(GunShots.ScatterTinySubType)]
    [InlineData(GunShots.YawSubType)]
    public void ASpecialGunKindDropsNothingAndPlaysNoFixedSoundAndTheUnknownGunCheckPasses(int subType)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerShapedFixture.LookItem gun = w.Fx.ScatterGuns[subType];
        RoomCombatSession ground = w.CreateSession(w.NewHeroWearing(gun), false);
        RoomCombatSession air = w.CreateSession(w.NewHeroWearing(gun), false);
        air.Hero.JumpPower *= 3.0;

        GunnerFeel.FeelObs g = GunnerFeel.ProbeGround(ground, 1, false);
        GunnerFeel.FeelObs a = GunnerFeel.ProbeAir(air);

        Assert.True(g.Releases >= 1 && a.Releases >= 1, "这两把特殊枪照样开枪");
        Assert.Empty(g.FlashEffects);
        Assert.Empty(a.FlashEffects);
        AssertAllPass(GunnerFeel.CheckUnknownGun(g, subType, "特殊枪"));
        AssertAllPass(GunnerFeel.CheckUnknownGun(a, subType, "特殊枪"));
    }

    [Fact]
    public void TheUnknownGunCheckReportsAFlashAnExtraAMissingCounterAndAFixedSound()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs good = GunnerFeel.ProbeGround(w.CreateSession(w.NewHeroWearing(w.Fx.ScatterGuns[GunShots.ScatterZeroSubType]), false), 1, false);
        AssertAllPass(GunnerFeel.CheckUnknownGun(good, GunShots.ScatterZeroSubType, "特殊枪"));

        GunnerFeel.FeelObs flash = Copy(good);
        flash.PlacedFlashes = 1;
        GunnerFeel.FeelObs extra = Copy(good);
        extra.PlacedExtras = 1;
        GunnerFeel.FeelObs missing = Copy(good);
        missing.Missing = 1;
        GunnerFeel.FeelObs seen = Copy(good);
        seen.FlashEffects.Add(new GunnerFeel.EffectObs());
        GunnerFeel.FeelObs seenExtra = Copy(good);
        seenExtra.ExtraEffects.Add(new GunnerFeel.EffectObs());
        GunnerFeel.FeelObs sound = Copy(good);
        sound.SoundKeys.Add(GunnerFixedSounds.Tag(0, GunnerFixedSound.Grab));
        GunnerFeel.FeelObs bowSound = Copy(good);
        bowSound.SoundKeys.Add(GunnerFixedSounds.Tag(GunnerFixedSounds.BowgunSubType, GunnerFixedSound.Draw));

        foreach ((GunnerFeel.FeelObs bad, string keyword) in new[]
        {
            (flash, "却放了"), (extra, "却放了"), (missing, "却放了"), (seen, "却放了"), (seenExtra, "却放了"), (sound, "固定声却不是静音"), (bowSound, "固定声却不是静音"),
        })
        {
            Assert.Contains(Failed(GunnerFeel.CheckUnknownGun(bad, GunShots.ScatterZeroSubType, "特殊枪")), f => f.Contains(keyword));
        }
    }

    [Fact]
    public void TheUnknownGunCheckAlsoFlagsAGunKindThatDoesHaveTags()
    {
        var obs = new GunnerFeel.FeelObs();

        List<string> failed = Failed(GunnerFeel.CheckUnknownGun(obs, 0, "枪"));

        Assert.Contains(failed, f => f.Contains("固定声却不是静音"));        // 种类 0 有标签:不该当特殊枪对
    }

    // ------------------------------------------------------------------ 固定标签的形状

    [Theory]
    [InlineData("GUN_DRAW1", true)]
    [InlineData("GUN_GRAB", true)]
    [InlineData("GUN_DRAW3", true)]
    [InlineData("GUN_IN", true)]
    [InlineData("BOWGUN_DRAW1", true)]
    [InlineData("BOWGUN_GRAB", true)]
    [InlineData("BOWGUN_DRAW3", true)]
    [InlineData("BOWGUN_IN", true)]
    [InlineData("gun_grab", true)]
    [InlineData("bowgun_in", true)]
    [InlineData("GUN_FIRE", false)]
    [InlineData("GUN_GRAB2", false)]
    [InlineData("XGUN_GRAB", false)]
    [InlineData("GRAB", false)]
    [InlineData("", false)]
    public void OnlyTheEightPrefixPlusNameCombinationsHaveTheFixedTagShape(string key, bool shaped)
    {
        Assert.Equal(shaped, GunnerFeel.IsFixedTagShape(key));
    }

    [Fact]
    public void ANullKeyIsNotAFixedTag()
    {
        Assert.False(GunnerFeel.IsFixedTagShape(null));
    }

    // ------------------------------------------------------------------ 静态一节的小判据

    [Fact]
    public void EveryFlashAnimationOfTheFiveGunsAndThreePosesIsReadableAndTheFourSmokesToo()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);

        foreach (GunnerFlashPose pose in new[] { GunnerFlashPose.Up, GunnerFlashPose.Down, GunnerFlashPose.Jump })
        {
            for (int gun = 0; gun < ChainReleases.Length; gun++)
            {
                Assert.True(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.FlashPath(pose, gun)), "姿势 " + pose + " 枪 " + gun);
            }
            Assert.True(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.SmokePath(pose, false)));
        }
        Assert.True(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.SmokePath(GunnerFlashPose.Up, true)));
    }

    [Fact]
    public void AnimationsOfAWorldWithoutThemAreNotReadableAndNeitherAreNullOrEmptyOrUnknownGunPaths()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, MaleJob);

        Assert.False(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.FlashPath(GunnerFlashPose.Up, 0)));
        Assert.False(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.SmokePath(GunnerFlashPose.Up, true)));
        Assert.False(GunnerFeel.AnimationReadable(w.Assets, null));
        Assert.False(GunnerFeel.AnimationReadable(w.Assets, string.Empty));
        Assert.False(GunnerFeel.AnimationReadable(w.Assets, GunnerMuzzleFlash.FlashPath(GunnerFlashPose.Up, 99)));        // 枪种不认识:路径是 null
    }

    private const string TagXml = @"<AudioTagDatabase>
  <EFFECT ID=""E_OK"" FILE=""sounds\t\ok.ogg""/>
  <EFFECT ID=""E_OK2"" FILE=""sounds\t\ok2.ogg""/>
  <EFFECT ID=""E_GONE"" FILE=""sounds\t\gone.ogg""/>
  <EFFECT ID=""GUN_DRAW1"" FILE=""sounds\t\ok.ogg""/>
  <RANDOM ID=""GUN_GRAB""><ITEM TAG=""E_OK"" PROB=""50""/><ITEM TAG=""E_GONE"" PROB=""50""/></RANDOM>
  <GROUP ID=""GUN_DRAW3""><ITEM TAG=""E_OK"" DELAY=""0""/><ITEM TAG=""E_OK2"" DELAY=""0.5""/></GROUP>
  <RANDOM ID=""BOWGUN_IN""><ITEM TAG=""NOT_THERE"" PROB=""1""/></RANDOM>
</AudioTagDatabase>";

    private static bool OnDisk(string file) => !file.EndsWith("gone.ogg", StringComparison.Ordinal);

    [Fact]
    public void AFixedTagExpandsToEventsAndEveryFileItCouldUseMustExist()
    {
        AudioCatalog catalog = AudioCatalog.ParseText(TagXml);

        Assert.Equal((true, 1, true), GunnerFeel.TagExpansion(catalog, OnDisk, "GUN_DRAW1"));          // 一个条目一个文件
        Assert.Equal((true, 1, false), GunnerFeel.TagExpansion(catalog, OnDisk, "GUN_GRAB"));          // RANDOM:这次抽到的在,可是另一支的文件缺 → 不算齐
        Assert.Equal((true, 2, true), GunnerFeel.TagExpansion(catalog, OnDisk, "GUN_DRAW3"));          // GROUP:两条事件都展开
        Assert.Equal((true, 0, false), GunnerFeel.TagExpansion(catalog, OnDisk, "BOWGUN_IN"));         // 有条目、展开不出任何事件
        Assert.Equal((false, 0, false), GunnerFeel.TagExpansion(catalog, OnDisk, "GUN_IN"));           // 没有这个标签
        Assert.Equal((false, 0, false), GunnerFeel.TagExpansion(catalog, OnDisk, null));
        Assert.Equal((false, 0, false), GunnerFeel.TagExpansion(catalog, OnDisk, string.Empty));
    }

    [Fact]
    public void ATagWhoseFilesAreAllMissingIsNotPlayable()
    {
        AudioCatalog catalog = AudioCatalog.ParseText(TagXml);

        Assert.Equal((true, 1, false), GunnerFeel.TagExpansion(catalog, _ => false, "GUN_DRAW1"));
        Assert.Equal((true, 2, false), GunnerFeel.TagExpansion(catalog, _ => false, "GUN_DRAW3"));
    }

    // ------------------------------------------------------------------ ground / shoot 的零散布政策

    [Fact]
    public void TheNoScatterSourceIsAlwaysZeroSoEveryDiameterSamplesToNoOffset()
    {
        Assert.Equal(0, GunnerShoot.NoScatter(360));
        Assert.Equal(0, GunnerShoot.NoScatter(1));
        Assert.Equal(0, GunnerShoot.NoScatter(0));
        foreach (int diameter in new[] { 1, 2, 11, 23, 363, 500 })
        {
            ScatterOffset o = GunnerScatter.Sample(diameter, GunnerShoot.NoScatter);
            Assert.True(o.IsZero, "直径 " + diameter);
            Assert.Equal(0, o.Radius);
        }
    }

    [Fact]
    public void TheDefaultPolicyReplacesTheSessionsScatterSourceAndTheScatterPolicyLeavesItAlone()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession off = Gunner(w, Musket);
        RoomCombatSession on = Gunner(w, Musket);
        Assert.Null(off.ScatterRandom);
        Assert.Null(on.ScatterRandom);

        GunnerShoot.ApplyScatterPolicy(off, false);
        GunnerShoot.ApplyScatterPolicy(on, true);

        Assert.NotNull(off.ScatterRandom);
        Assert.Equal(0, off.ScatterRandom(360));
        Assert.Null(on.ScatterRandom);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Musket)]
    [InlineData(4)]
    public void WithTheZeroPolicyEveryBulletOfARoundFliesLikeTheOnesOfAWorldWithoutScatterData(int gun)
    {
        using var scattering = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        using var plain = new GunnerLookWorld(GunShotSpec.WithGroundChain, MaleJob);
        RoomCombatSession a = Gunner(scattering, gun);
        RoomCombatSession b = Gunner(plain, gun);
        GunnerShoot.ApplyScatterPolicy(a, false);

        var seenA = new List<(double X, double Y, double Z, bool Left)>();
        var seenB = new List<(double X, double Y, double Z, bool Left)>();
        for (int step = 0; step < 160; step++)
        {
            foreach (RoomCombatSession s in new[] { a, b })
            {
                s.SkillsHeld = SkillKeys.Attack;
                s.Update(10, 0, 0, step == 0, false);
            }
            seenA.AddRange(a.HeroShots.Select(x => (x.X, x.Y, x.Z, x.FacingLeft)));
            seenB.AddRange(b.HeroShots.Select(x => (x.X, x.Y, x.Z, x.FacingLeft)));
            Assert.All(a.HeroShots, x => Assert.True(x.Scatter.IsZero));
        }

        Assert.NotEmpty(seenA);
        Assert.Equal(seenB, seenA);
    }

    [Fact]
    public void WithoutThePolicyTheScatteringWorldDoesBendSomeBulletsSoTheEqualityAboveIsMeaningful()
    {
        using var scattering = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        using var plain = new GunnerLookWorld(GunShotSpec.WithGroundChain, MaleJob);
        RoomCombatSession a = Gunner(scattering, 0);
        RoomCombatSession b = Gunner(plain, 0);

        var seenA = new List<(double X, double Y, double Z)>();
        var seenB = new List<(double X, double Y, double Z)>();
        for (int step = 0; step < 160; step++)
        {
            foreach (RoomCombatSession s in new[] { a, b })
            {
                s.SkillsHeld = SkillKeys.Attack;
                s.Update(10, 0, 0, step == 0, false);
            }
            seenA.AddRange(a.HeroShots.Select(x => (x.X, x.Y, x.Z)));
            seenB.AddRange(b.HeroShots.Select(x => (x.X, x.Y, x.Z)));
        }

        Assert.NotEqual(seenB, seenA);
    }

    // ------------------------------------------------------------------ 变异补测(接力):核对函数里先前没有单独钉住的判据

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(360)]
    public void TheCountingSourceStaysBelowItsBoundAndReachesEveryValueOfASmallBound(int bound)
    {
        // 随机源的取值范围是 [0, bound)(取模):上界多 1 时,小上界很快就会取到上界本身;大上界(360)靠次数多
        var source = new GunnerFeel.ScatterSource(TestSeed);
        var seen = new HashSet<int>();
        for (int i = 0; i < 3000; i++)
        {
            int v = source.Next(bound);
            Assert.InRange(v, 0, bound - 1);
            seen.Add(v);
        }

        Assert.Equal(3000, source.Calls);
        if (bound <= 5)
        {
            Assert.Equal(bound, seen.Count);                // 小上界里每个值都取得到(范围少 1 也会露馅)
        }
    }

    [Fact]
    public void TheFiredEqualsReleasesCheckStandsOnItsOwnWhenTheExpectationDoesNotPinTheReleaseCount()
    {
        // "开枪数 = 放行数 = 新子弹数"一条要单独站得住:期望的放行次数为 0 表示不核对次数(空中探测就是这样),这时放行数对不上开枪数只有这一条能报
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        e.Releases = 0;
        AssertAllPass(GunnerFeel.CheckProbe(r, e, true, "枪 2"));         // 前提:不核对次数时好的观察照样全过

        r.Releases += 1;
        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.Contains(failed, f => f.Contains("三个数该相等"));
        Assert.DoesNotContain(failed, f => f.Contains("放行了"));         // 次数那一条没有参与
    }

    [Fact]
    public void AnExpectedFlashPathThatCannotBeWorkedOutFailsEvenWhenNoFlashWasSeen()
    {
        // 算不出期望的火光路径(枪种不认识)时不能因为"一个火光也没有"就当没问题
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        r.FlashEffects.Clear();
        e.Gun = 99;

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.Contains(failed, f => f.Contains("动画不是该姿势该枪种"));
    }

    [Fact]
    public void ANegativePitchBeyondHalfTheDiameterIsReportedLikeAPositiveOne()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        Assert.True(r.Scatters.Count >= 2, "前提:观察里有子弹可弄坏");
        r.Scatters[1] = new ScatterOffset(0, -(GunShots.ScatterUp[Musket] / 2 + 1), 90, 0, 0);

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.Contains(failed, f => f.Contains("超过一半直径"));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    public void AScatterOffsetOnAnyAxisOfAGunWithoutACircleItemIsReported(int yaw, int pitch, int radius)
    {
        // 没有圆形项的枪:子弹的水平偏移、俯仰偏移、偏角三者之一不是 0 就报,三条各自站得住
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, NoScatterGun, false, out GunnerFeel.FeelExpect e);
        Assert.False(e.Scatters);
        AssertAllPass(GunnerFeel.CheckProbe(r, e, true, "枪 3"));
        Assert.NotEmpty(r.Scatters);                        // 前提:每颗子弹都记了一份偏移
        r.Scatters[0] = new ScatterOffset(yaw, pitch, 90, 0, radius);

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 3"));

        Assert.Contains(failed, f => f.Contains("子弹却带了散布偏移"));
    }

    [Fact]
    public void AGroundChainGrabSoundDuringAnAirJumpIsReportedByTheAirOnlyCheck()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, 0, boostJump: true);
        GunnerFeel.FeelObs r = GunnerFeel.ProbeAir(s);
        GunnerFeel.FeelExpect e = ExpectOf(MaleJob, 0, GunnerFlashPose.Jump, 0);
        AssertAllPass(GunnerFeel.CheckProbe(r, e, false, "枪 0"));
        r.SoundKeys.Add(GunnerFixedSounds.Tag(0, GunnerFixedSound.Grab));

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, false, "枪 0"));

        Assert.Contains(failed, f => f.Contains("地面链的挥枪声或抓枪声"));
    }

    [Fact]
    public void TheFixedSoundCountsIgnoreTheCaseOfTheKeys()
    {
        // 声音队列里的标签大小写以音频表为准,核对时忽略大小写:全部改成小写的好观察照样全过
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        Assert.NotEmpty(r.SoundKeys);
        for (int i = 0; i < r.SoundKeys.Count; i++)
        {
            r.SoundKeys[i] = r.SoundKeys[i].ToLowerInvariant();
        }

        AssertAllPass(GunnerFeel.CheckProbe(r, e, true, "枪 2"));
    }

    [Fact]
    public void AFlashOfAGunKindWithNoPositionTableRowIsReportedEvenWhenItSitsExactlyOnTheHero()
    {
        // 枪种不认识就没有火光位置表的行:即使火光正好落在主角位置(偏移全 0 的算法会判对)也要报
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        Assert.NotEmpty(r.FlashEffects);
        foreach (GunnerFeel.EffectObs f in r.FlashEffects)
        {
            (f.X, f.Y, f.Z) = (f.HeroX, f.HeroY, f.HeroZ);
        }
        e.Gun = 99;

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.Contains(failed, f => f.Contains("位置不是"));
    }

    [Fact]
    public void AThirdSmokeOnTheStepOfAFlashIsReportedBySmokeCheck()
    {
        // 每个火光那一步恰好跟着两个烟尘:多一个也不行
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, Musket, false, out GunnerFeel.FeelExpect e);
        Assert.True(r.ExtraEffects.Count >= 2, "前提:观察里有烟尘可弄坏");
        r.ExtraEffects.Add(CopyEffect(r.ExtraEffects[0]));    // 与第一个火光同一步的第三个烟尘

        List<string> failed = Failed(GunnerFeel.CheckProbe(r, e, true, "枪 2"));

        Assert.Contains(failed, f => f.Contains("烟尘不是"));
    }

    [Fact]
    public void AnAnimationWhoseFramesAddUpToNoTimeIsNotReadableButOneWithTimeIs()
    {
        // "读得到、有帧、有时长"三条都要:只有一帧、帧时长 0 的动画读得到但没有时长,不算
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, MaleJob);

        Assert.True(GunnerFeel.AnimationReadable(w.Assets, w.Fx.TwoFrameAnimationPath));        // 正对照
        Assert.False(GunnerFeel.AnimationReadable(w.Assets, w.Fx.ZeroLengthAnimationPath));
    }

    [Fact]
    public void TheFlashPositionToleranceIsInclusiveAndAnythingBeyondItIsReported()
    {
        // 位置比对的容差是 1e-6 像素,差正好等于容差算对、再大一点就报。让第一个火光的期望 x 恰好是 0(主角 x 取成负的偏移),观察到的 x 取容差本身
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        GunnerFeel.FeelObs r = GoodGround(w, 0, false, out GunnerFeel.FeelExpect e);
        GunnerFeel.EffectObs f = r.FlashEffects[0];
        Assert.True(GunnerMuzzleFlash.GroundFlashOffset(e.Female, false, e.Gun, f.ReleaseStep == GroundShotStep.Finisher, f.HeroFacingLeft, out double dx, out _, out _));
        f.HeroX = -dx;

        f.X = 1e-6;
        Assert.DoesNotContain(Failed(GunnerFeel.CheckProbe(r, e, true, "枪 0")), m => m.Contains("位置不是"));

        f.X = 2e-6;
        Assert.Contains(Failed(GunnerFeel.CheckProbe(r, e, true, "枪 0")), m => m.Contains("位置不是"));
    }
}
