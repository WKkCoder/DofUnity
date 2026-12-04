using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 枪口火光与火枪烟尘的"路径与位置表"(M3b-1 B;原版规则见私有调研 N-1 Q3-a、N-2 Q9-a / Q9-b)——纯函数,不开会话。
/// 期望值是把客户端常量表一行一行手抄进测试的字面数(火光位置表地面 20 行、跳射 10 行,每行 (前向, 深度, 高度),深度全是 0;烟尘偏移 6 个),与产品里的表各抄一遍,抄错一处就对不上。
/// </summary>
public class GunnerMuzzleFlashTests
{
    private const string FlashDir = "character/gunner/effect/animation/shooteffect/";
    private const string SmokeDir = "character/gunner/effect/animation/musketdust/";

    // ------------------------------------------------------------------ 路径 = 固定目录 + 姿势前缀 + 枪种文件

    [Theory]
    // 左轮(0)与自动(1)共用 pistol,火枪 musket、手炮 handcannon、弩 bowgun;三个姿势前缀 up / down / jump
    [InlineData(GunnerFlashPose.Up, 0, FlashDir + "uppistol.ani")]
    [InlineData(GunnerFlashPose.Up, 1, FlashDir + "uppistol.ani")]
    [InlineData(GunnerFlashPose.Up, 2, FlashDir + "upmusket.ani")]
    [InlineData(GunnerFlashPose.Up, 3, FlashDir + "uphandcannon.ani")]
    [InlineData(GunnerFlashPose.Up, 4, FlashDir + "upbowgun.ani")]
    [InlineData(GunnerFlashPose.Down, 0, FlashDir + "downpistol.ani")]
    [InlineData(GunnerFlashPose.Down, 1, FlashDir + "downpistol.ani")]
    [InlineData(GunnerFlashPose.Down, 2, FlashDir + "downmusket.ani")]
    [InlineData(GunnerFlashPose.Down, 3, FlashDir + "downhandcannon.ani")]
    [InlineData(GunnerFlashPose.Down, 4, FlashDir + "downbowgun.ani")]
    [InlineData(GunnerFlashPose.Jump, 0, FlashDir + "jumppistol.ani")]
    [InlineData(GunnerFlashPose.Jump, 1, FlashDir + "jumppistol.ani")]
    [InlineData(GunnerFlashPose.Jump, 2, FlashDir + "jumpmusket.ani")]
    [InlineData(GunnerFlashPose.Jump, 3, FlashDir + "jumphandcannon.ani")]
    [InlineData(GunnerFlashPose.Jump, 4, FlashDir + "jumpbowgun.ani")]
    public void TheFlashPathIsTheDirectoryPlusThePosePrefixPlusTheGunsFile(GunnerFlashPose pose, int gun, string path)
    {
        Assert.Equal(path, GunnerMuzzleFlash.FlashPath(pose, gun));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(38)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void AGunKindOutsideZeroToFourHasNoFlashPathInAnyPose(int gun)
    {
        foreach (GunnerFlashPose pose in Enum.GetValues<GunnerFlashPose>())
        {
            Assert.Null(GunnerMuzzleFlash.FlashPath(pose, gun));
        }
        Assert.Null(GunnerMuzzleFlash.GunFile(gun));
    }

    [Fact]
    public void APoseOutsideTheEnumHasNoFlashPathAndNoSmallSmokePathForAnyGun()
    {
        for (int gun = 0; gun <= GunnerMuzzleFlash.MaxSubType; gun++)
        {
            Assert.Null(GunnerMuzzleFlash.FlashPath((GunnerFlashPose)3, gun));
            Assert.Null(GunnerMuzzleFlash.FlashPath((GunnerFlashPose)(-1), gun));
        }
        Assert.Null(GunnerMuzzleFlash.PosePrefix((GunnerFlashPose)3));
        Assert.Null(GunnerMuzzleFlash.SmokePath((GunnerFlashPose)3, false));
        Assert.Null(GunnerMuzzleFlash.SmokePath((GunnerFlashPose)(-1), false));
    }

    [Theory]
    // 小烟按姿势选 1(上)、2(下)、3(跳);大烟只有一个
    [InlineData(GunnerFlashPose.Up, false, SmokeDir + "musketdustsmall1.ani")]
    [InlineData(GunnerFlashPose.Down, false, SmokeDir + "musketdustsmall2.ani")]
    [InlineData(GunnerFlashPose.Jump, false, SmokeDir + "musketdustsmall3.ani")]
    [InlineData(GunnerFlashPose.Up, true, SmokeDir + "musketdustlarge.ani")]
    [InlineData(GunnerFlashPose.Down, true, SmokeDir + "musketdustlarge.ani")]
    [InlineData(GunnerFlashPose.Jump, true, SmokeDir + "musketdustlarge.ani")]
    public void TheSmokePathsAreTheThreeSmallOnesByPoseAndTheOneLargeOne(GunnerFlashPose pose, bool large, string path)
    {
        Assert.Equal(path, GunnerMuzzleFlash.SmokePath(pose, large));
    }

    [Fact]
    public void OnlyTheMusketHasSmoke()
    {
        Assert.Equal(new[] { false, false, true, false, false }, Enumerable.Range(0, 5).Select(GunnerMuzzleFlash.HasSmoke).ToArray());
        Assert.False(GunnerMuzzleFlash.HasSmoke(-1));
        Assert.False(GunnerMuzzleFlash.HasSmoke(5));
        Assert.False(GunnerMuzzleFlash.HasSmoke(38));
    }

    // ------------------------------------------------------------------ 位置:火光位置表(性别 × 姿势 × 枪种)

    [Theory]
    // 女?、下射?、枪种、前向 bx、高度 bz(地面火光表 20 行;深度 by 全是 0)
    [InlineData(false, false, 0, 86, 117)]
    [InlineData(false, false, 1, 87, 121)]
    [InlineData(false, false, 2, 108, 122)]
    [InlineData(false, false, 3, 100, 109)]
    [InlineData(false, false, 4, 75, 114)]
    [InlineData(false, true, 0, 80, 76)]
    [InlineData(false, true, 1, 80, 79)]
    [InlineData(false, true, 2, 97, 66)]
    [InlineData(false, true, 3, 92, 70)]
    [InlineData(false, true, 4, 80, 76)]
    [InlineData(true, false, 0, 84, 102)]
    [InlineData(true, false, 1, 85, 106)]
    [InlineData(true, false, 2, 106, 107)]
    [InlineData(true, false, 3, 98, 94)]
    [InlineData(true, false, 4, 73, 99)]
    [InlineData(true, true, 0, 75, 72)]
    [InlineData(true, true, 1, 77, 68)]
    [InlineData(true, true, 2, 94, 55)]
    [InlineData(true, true, 3, 89, 59)]
    [InlineData(true, true, 4, 77, 65)]
    public void TheGroundFlashTableGivesEachGenderStanceAndGunItsOwnForwardAndHeightAndFacingLeftMirrorsTheForward(bool female, bool down, int gun, int forward, int height)
    {
        Assert.True(GunnerMuzzleFlash.GroundFlashOffset(female, down, gun, false, false, out double dx, out double dy, out double dz));
        Assert.Equal(((double)forward, 0.0, (double)height), (dx, dy, dz));

        Assert.True(GunnerMuzzleFlash.GroundFlashOffset(female, down, gun, false, true, out double lx, out double ly, out double lz));
        Assert.Equal((-(double)forward, 0.0, (double)height), (lx, ly, lz));
    }

    [Theory]
    // 女?、枪种、前向 bx、高度 bz(跳射火光表 10 行,男女各五行;右手 = 相位 1 之外的左手取表里的值)
    [InlineData(false, 0, 53, 64)]
    [InlineData(false, 1, 51, 64)]
    [InlineData(false, 2, 66, 50)]
    [InlineData(false, 3, 66, 52)]
    [InlineData(false, 4, 53, 60)]
    [InlineData(true, 0, 59, 56)]
    [InlineData(true, 1, 60, 55)]
    [InlineData(true, 2, 78, 41)]
    [InlineData(true, 3, 65, 36)]
    [InlineData(true, 4, 62, 49)]
    public void TheJumpFlashTableGivesEachGenderAndGunItsOwnForwardAndHeightForTheLeftHandAndFacingLeftMirrorsTheForward(bool female, int gun, int forward, int height)
    {
        Assert.True(GunnerMuzzleFlash.AirFlashOffset(female, gun, false, false, out double dx, out double dy, out double dz));
        Assert.Equal(((double)forward, 0.0, (double)height), (dx, dy, dz));

        Assert.True(GunnerMuzzleFlash.AirFlashOffset(female, gun, false, true, out double lx, out double ly, out double lz));
        Assert.Equal((-(double)forward, 0.0, (double)height), (lx, ly, lz));
    }

    [Theory]
    // 终结弹在表值上再加的 (前向, 高度),与出生点的终结弹附加同一份:男上 (38, −7)、男下 (34, −5)、女上 (46, −6)、女下 (46, −5);每一种枪都加同样的数
    [InlineData(false, false, 38, -7)]
    [InlineData(false, true, 34, -5)]
    [InlineData(true, false, 46, -6)]
    [InlineData(true, true, 46, -5)]
    public void TheFinishersFlashAddsTheSameOffsetAsItsSpawnPointForEveryGunAndFacingLeftMirrorsIt(bool female, bool down, int addForward, int addHeight)
    {
        for (int gun = 0; gun <= GunnerMuzzleFlash.MaxSubType; gun++)
        {
            GunnerMuzzleFlash.GroundFlashOffset(female, down, gun, false, false, out double bx, out double by, out double bz);
            Assert.True(GunnerMuzzleFlash.GroundFlashOffset(female, down, gun, true, false, out double fx, out double fy, out double fz));
            Assert.Equal((bx + addForward, by, bz + addHeight), (fx, fy, fz));

            Assert.True(GunnerMuzzleFlash.GroundFlashOffset(female, down, gun, true, true, out double mx, out double my, out double mz));
            Assert.Equal((-(bx + addForward), by, bz + addHeight), (mx, my, mz));
        }
    }

    [Theory]
    // 相位 1(右手)在表值上再加 (前向, 高度),与出生点的相位 1 附加同一份:男 (7, 7)、女 (0, 0);每一种枪都加同样的数
    [InlineData(false, 7, 7)]
    [InlineData(true, 0, 0)]
    public void TheRightHandsJumpFlashAddsTheSameOffsetAsItsSpawnPointForEveryGunAndFacingLeftMirrorsIt(bool female, int addForward, int addHeight)
    {
        for (int gun = 0; gun <= GunnerMuzzleFlash.MaxSubType; gun++)
        {
            GunnerMuzzleFlash.AirFlashOffset(female, gun, false, false, out double bx, out double by, out double bz);
            Assert.True(GunnerMuzzleFlash.AirFlashOffset(female, gun, true, false, out double rx, out double ry, out double rz));
            Assert.Equal((bx + addForward, by, bz + addHeight), (rx, ry, rz));

            Assert.True(GunnerMuzzleFlash.AirFlashOffset(female, gun, true, true, out double mx, out double my, out double mz));
            Assert.Equal((-(bx + addForward), by, bz + addHeight), (mx, my, mz));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(38)]
    [InlineData(int.MinValue)]
    public void AGunKindOutsideZeroToFourHasNoFlashPositionAndTheOutputsAreZero(int gun)
    {
        foreach (bool female in new[] { false, true })
        {
            Assert.False(GunnerMuzzleFlash.GroundFlashOffset(female, false, gun, false, false, out double a, out double b, out double c));
            Assert.Equal((0.0, 0.0, 0.0), (a, b, c));
            Assert.False(GunnerMuzzleFlash.GroundFlashOffset(female, true, gun, true, true, out a, out b, out c));
            Assert.Equal((0.0, 0.0, 0.0), (a, b, c));
            Assert.False(GunnerMuzzleFlash.AirFlashOffset(female, gun, true, false, out a, out b, out c));
            Assert.Equal((0.0, 0.0, 0.0), (a, b, c));
            Assert.False(GunnerMuzzleFlash.AirFlashOffset(female, gun, false, true, out a, out b, out c));
            Assert.Equal((0.0, 0.0, 0.0), (a, b, c));
        }
    }

    // ------------------------------------------------------------------ 烟尘偏移(火枪行:相对同一帧火光;前向为负 = 朝身后)

    [Theory]
    // 姿势、大烟?、前向 dx、高度 dz(深度 dy 全是 0)
    [InlineData(GunnerFlashPose.Up, false, -48, 5)]
    [InlineData(GunnerFlashPose.Down, false, -43, 37)]
    [InlineData(GunnerFlashPose.Jump, false, -38, 47)]
    [InlineData(GunnerFlashPose.Up, true, -99, 5)]
    [InlineData(GunnerFlashPose.Down, true, -83, 72)]
    [InlineData(GunnerFlashPose.Jump, true, -54, 82)]
    public void TheSmokeOffsetsAreBehindTheFlashAndFacingLeftMirrorsThem(GunnerFlashPose pose, bool large, int forward, int height)
    {
        Assert.True(GunnerMuzzleFlash.SmokeOffset(pose, large, false, out double dx, out double dy, out double dz));
        Assert.Equal(((double)forward, 0.0, (double)height), (dx, dy, dz));

        Assert.True(GunnerMuzzleFlash.SmokeOffset(pose, large, true, out double lx, out double ly, out double lz));
        Assert.Equal((-(double)forward, 0.0, (double)height), (lx, ly, lz));
    }

    [Fact]
    public void APoseOutsideTheEnumHasNoSmokeOffset()
    {
        foreach (bool large in new[] { false, true })
        {
            Assert.False(GunnerMuzzleFlash.SmokeOffset((GunnerFlashPose)3, large, false, out double a, out double b, out double c));
            Assert.Equal((0.0, 0.0, 0.0), (a, b, c));
        }
    }
}

/// <summary>
/// 枪口火光在主角与战斗会话里(M3b-1 B):每开出一发(地面连发与终结弹、跳射的右手与左手)在放行那一帧放一个火光动画,放在"主角位置 + 火光位置表偏移"、创建后不再动,速率取放行时主角动画的速率;
/// 火枪另放小烟与大烟两个动画(受 <see cref="RoomCombatSession.GunExtraEffects"/> 闸门管,缺省开),别的枪没有;动画读不到时静默少放。
/// <para>
/// 数据是合成的(<see cref="GunShotSpec.WithMuzzleEffects"/>:十二个火光与四个烟尘动画都是单帧、不循环,火光 70 毫秒、烟尘 130 毫秒,路径是字面写出的)。
/// 主角站在 (300, 100, 0) 朝右;地面链每 10 毫秒一步:第 0 步按下并一直按着攻击键,第 0 把枪(男性)在第 23、33、43、103 步放行(见 <c>GroundShotSessionTests</c>);
/// 其余的枪各有各的节奏(<see cref="GunShots.RowInts"/>),只数"第几次放行",不写死步号。
/// </para>
/// </summary>
public class MuzzleFlashSessionTests
{
    private const string FlashDir = "character/gunner/effect/animation/shooteffect/";
    private const string SmokeDir = "character/gunner/effect/animation/musketdust/";

    /// <summary>职业号:男枪手、女枪手;武器 [sub type]:火枪;火枪一轮地面链的放行次数(普通发 max(1, 连发长度 − 2) 个 + 一发终结弹,连发长度是夹具里编的 <see cref="GunShots.BurstLength"/>)。</summary>
    private const int MaleJob = 2;
    private const int FemaleJob = 5;
    private const int Musket = 2;
    private const int MusketRound = 5;

    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon) => w.CreateSession(w.NewHeroWearing(weapon), false);

    private readonly record struct NewEffect(int Step, AnimatedEffect Effect);

    private readonly record struct Fire(int Step, double X, double Y, double Z, int Hand);

    /// <summary>每步 10 毫秒推进会话;把"这一步新出现在 Effects 里的特效"连同步号、"这一步开出了子弹"时的主角位置与手记下来。</summary>
    private sealed class Watch
    {
        public readonly RoomCombatSession S;
        public readonly List<NewEffect> Born = new List<NewEffect>();
        public readonly List<Fire> Fires = new List<Fire>();
        private readonly HashSet<AnimatedEffect> _seen = new HashSet<AnimatedEffect>();
        private int _step = -1;
        private int _ground;
        private int _air;

        public Watch(RoomCombatSession s)
        {
            S = s;
        }

        public int Step => _step;

        private void Update(int dirX, int dirY, bool press, bool jump)
        {
            _step++;
            long before = S.HeroShotsFired;
            S.Update(10, dirX, dirY, press, jump);
            TownHero h = S.Hero;
            if (S.HeroShotsFired > before)
            {
                Fires.Add(new Fire(_step, h.X, h.Y, h.Z, h.AirShotReleaseHand));
            }
            foreach (AnimatedEffect e in S.Effects)
            {
                if (_seen.Add(e))
                {
                    Born.Add(new NewEffect(_step, e));
                }
            }
        }

        /// <summary>站着按住攻击键 <paramref name="steps"/> 步(第 0 步是按下的边沿);<paramref name="left"/> 为真起手那一步按着 ←(转向左),<paramref name="down"/> 为真起手之后一直按着 ↓(下射)。</summary>
        public void HoldGround(int steps, bool down = false, bool left = false)
        {
            for (int n = 0; n < steps; n++)
            {
                int i = _ground++;
                S.SkillsHeld = SkillKeys.Attack;
                Update(left && i == 0 ? -1 : 0, down && i > 0 ? 1 : 0, i == 0, false);
            }
        }

        /// <summary>站着按住攻击键,直到主角放行了 <paramref name="releases"/> 次(最多 600 步)。</summary>
        public void HoldGroundUntilReleases(long releases, bool down = false, bool left = false)
        {
            for (int guard = 0; guard < 600 && S.Hero.GroundShotReleases < releases; guard++)
            {
                HoldGround(1, down, left);
            }
            Assert.Equal(releases, S.Hero.GroundShotReleases);
        }

        /// <summary>起跳(第 0 步)、第 12 步按下攻击键并一直按着,走 <paramref name="steps"/> 步;<paramref name="dirX"/> 是每步按的方向。</summary>
        public void HoldAir(int steps, int dirX = 0)
        {
            for (int n = 0; n < steps; n++)
            {
                int i = _air++;
                S.SkillsHeld = i >= 12 ? SkillKeys.Attack : SkillKeys.None;
                Update(dirX, 0, i == 12, i == 0);
            }
        }

        /// <summary>空中一直走到主角放行了 <paramref name="releases"/> 次(最多 600 步)。</summary>
        public void HoldAirUntilReleases(long releases, int dirX = 0)
        {
            for (int guard = 0; guard < 600 && S.Hero.AirShotReleases < releases; guard++)
            {
                HoldAir(1, dirX);
            }
            Assert.Equal(releases, S.Hero.AirShotReleases);
        }
    }

    private static (string Path, double X, double Y, double Z)[] Placed(IEnumerable<NewEffect> born)
    {
        return born.Select(b => (b.Effect.Path, b.Effect.X, b.Effect.Y, b.Effect.Z)).ToArray();
    }

    /// <summary>一轮地面链的放行次数:普通发个数 max(1, 连发长度 − 2) 再加一发终结弹(连发长度是夹具里编的 <see cref="GunShots.BurstLength"/>)。</summary>
    private static int ChainReleases(int gun) => Math.Max(1, GunShots.BurstLength[gun] - 2) + 1;

    // ------------------------------------------------------------------ 地面:每发一个,位置取火光表,终结弹加附加

    [Fact]
    public void EachGroundReleaseDropsOneFlashAtTheMuzzleFlashPositionAndNothingElse()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var watch = new Watch(s);

        watch.HoldGround(130);                                          // 链:第 23、33、43 步三发连发、第 103 步终结弹;第 142 步才回站立、起新一轮

        Assert.Equal(4L, s.HeroShotsFired);
        Assert.Equal(new[] { 23, 33, 43, 103 }, watch.Born.Select(b => b.Step).ToArray());     // 挥击 1、挥击 2、换弹都没有火光:只有四次放行各一个
        Assert.Equal(new[] { 23, 33, 43, 103 }, watch.Fires.Select(f => f.Step).ToArray());
        // 男性上射、第 0 把(左轮):连发 (86, 0, 117)、终结弹再加 (38, −7);主角 (300, 100, 0),朝右
        string path = FlashDir + "uppistol.ani";
        Assert.Equal(new[]
        {
            (path, 386.0, 100.0, 117.0), (path, 386.0, 100.0, 117.0), (path, 386.0, 100.0, 117.0), (path, 424.0, 100.0, 110.0),
        }, Placed(watch.Born));
        Assert.All(watch.Born, b =>
        {
            Assert.False(b.Effect.FacingLeft);
            Assert.Equal(1.0, b.Effect.Rate);
        });
        Assert.Equal((4L, 0L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
    }

    [Theory]
    // 职业(2 男 / 5 女)、下射?、枪种、火光文件、前向、高度:第一发火光取"性别 × 姿势 × 枪种"那一行(性别取职业、姿势取方向键、枪种取武器的 [sub type])
    [InlineData(2, false, 0, "uppistol.ani", 86, 117)]
    [InlineData(2, false, 1, "uppistol.ani", 87, 121)]
    [InlineData(2, false, 2, "upmusket.ani", 108, 122)]
    [InlineData(2, false, 3, "uphandcannon.ani", 100, 109)]
    [InlineData(2, false, 4, "upbowgun.ani", 75, 114)]
    [InlineData(2, true, 0, "downpistol.ani", 80, 76)]
    [InlineData(2, true, 1, "downpistol.ani", 80, 79)]
    [InlineData(2, true, 2, "downmusket.ani", 97, 66)]
    [InlineData(2, true, 3, "downhandcannon.ani", 92, 70)]
    [InlineData(2, true, 4, "downbowgun.ani", 80, 76)]
    [InlineData(5, false, 0, "uppistol.ani", 84, 102)]
    [InlineData(5, false, 1, "uppistol.ani", 85, 106)]
    [InlineData(5, false, 2, "upmusket.ani", 106, 107)]
    [InlineData(5, false, 3, "uphandcannon.ani", 98, 94)]
    [InlineData(5, false, 4, "upbowgun.ani", 73, 99)]
    [InlineData(5, true, 0, "downpistol.ani", 75, 72)]
    [InlineData(5, true, 1, "downpistol.ani", 77, 68)]
    [InlineData(5, true, 2, "downmusket.ani", 94, 55)]
    [InlineData(5, true, 3, "downhandcannon.ani", 89, 59)]
    [InlineData(5, true, 4, "downbowgun.ani", 77, 65)]
    public void TheFirstGroundFlashUsesThePathAndTableRowOfTheGunsGenderAndStance(int job, bool down, int gun, string file, int forward, int height)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(1, down);

        NewEffect first = watch.Born[0];
        Assert.Equal((FlashDir + file, 300.0 + forward, 100.0, (double)height), (first.Effect.Path, first.Effect.X, first.Effect.Y, first.Effect.Z));
        Assert.Equal(watch.Fires[0].Step, first.Step);                  // 与这一发子弹同一步出现
    }

    [Theory]
    // 职业、下射?、终结弹相对连发多出的 (前向, 高度):火光与出生点同一份附加
    [InlineData(2, false, 38, -7)]
    [InlineData(2, true, 34, -5)]
    [InlineData(5, false, 46, -6)]
    [InlineData(5, true, 46, -5)]
    public void TheFinishersFlashSitsOffsetFromTheBurstFlashByTheSameAmountAsItsSpawnPoint(int job, bool down, int addForward, int addHeight)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);                // 第 0 把:每轮三发连发 + 一发终结弹
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(4, down);

        Assert.Equal(4, watch.Born.Count);
        AnimatedEffect burst = watch.Born[2].Effect;
        AnimatedEffect finisher = watch.Born[3].Effect;
        Assert.Equal((burst.X + addForward, burst.Y, burst.Z + addHeight), (finisher.X, finisher.Y, finisher.Z));
        Assert.Equal(burst.Path, finisher.Path);                         // 同一个姿势、同一把枪:同一个动画文件
        Assert.Equal(watch.Born[0].Effect.X, burst.X);                   // 三发连发彼此的位置相同
        Assert.Equal(watch.Born[0].Effect.Z, burst.Z);
    }

    [Theory]
    // 职业、下射?、枪种、火光文件、连发的 (x, z)、终结弹的 (x, z):面朝左时 x 取反(主角 x = 300)
    [InlineData(2, false, 3, "uphandcannon.ani", 200, 109, 162, 102)]
    [InlineData(5, true, 4, "downbowgun.ani", 223, 65, 177, 60)]
    public void FacingLeftTheFlashesSitAtTheMirroredPositionAndFaceLeft(int job, bool down, int gun, string file, int burstX, int burstZ, int finisherX, int finisherZ)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(ChainReleases(gun), down, left: true);

        Assert.True(s.Hero.FacingLeft);
        Assert.All(watch.Born, b => Assert.True(b.Effect.FacingLeft));
        Assert.All(watch.Born, b => Assert.Equal(FlashDir + file, b.Effect.Path));
        NewEffect first = watch.Born[0];
        NewEffect last = watch.Born[watch.Born.Count - 1];
        Assert.Equal((double)burstX, first.Effect.X);
        Assert.Equal((double)burstZ, first.Effect.Z);
        Assert.Equal((double)finisherX, last.Effect.X);
        Assert.Equal((double)finisherZ, last.Effect.Z);
    }

    // ------------------------------------------------------------------ 速率与寿命

    [Fact]
    public void TheGroundFlashRunsAtOriginalSpeedWhateverTheHeroAttackAnimationRateIsAndEndsAfterItsDuration()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = 1.75;                              // 攻速倍率只缩短挥击与换弹、不动射击动画(原速),所以火光也是原速
        var watch = new Watch(s);

        watch.HoldGround(24);                                           // 第 23 步放行第一发
        AnimatedEffect flash = Assert.Single(s.Effects);
        Assert.Equal(1.0, flash.Rate);
        Assert.Equal((double)GunShots.FlashMs, flash.DurationMs);       // 合成动画 70 毫秒,单帧
        Assert.Equal(10.0, flash.AgeMs);                                // 放出那一步就跟着走了一步

        watch.HoldGround(5);                                            // 第 24 到 28 步:60 毫秒
        Assert.Contains(flash, s.Effects);
        Assert.Equal(60.0, flash.AgeMs);

        watch.HoldGround(1);                                            // 第 29 步:70 毫秒,播完,收走
        Assert.True(flash.Finished);
        Assert.DoesNotContain(flash, s.Effects);
    }

    [Fact]
    public void TheAirFlashRunsAtTheHeroAttackAnimationRateOfTheReleaseAndEndsSoonerAtAFastRate()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = 1.75;
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);
        AnimatedEffect flash = Assert.Single(s.Effects);
        Assert.Equal(1.75, flash.Rate);
        Assert.Equal(17.5, flash.AgeMs);                                // 10 毫秒 × 1.75

        watch.HoldAir(2);                                               // +35:52.5,还在
        Assert.Contains(flash, s.Effects);
        Assert.Equal(52.5, flash.AgeMs);

        watch.HoldAir(1);                                               // 70:播完(原速要七步,这里四步)
        Assert.True(flash.Finished);
        Assert.DoesNotContain(flash, s.Effects);
    }

    [Fact]
    public void AGroundFlashStaysAtOriginalSpeedEvenAfterAnAirReleaseRecordedAFasterRate()
    {
        // 变异补测:主角分别记着地面与空中两个"放行时的速率"。先在空中放一发(空中记下 1.75),落地再开地面链:地面火光仍然是原速 1.0,不会借空中那份
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = 1.75;
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);
        Assert.Equal(1.75, s.Hero.AirShotReleaseRate);                  // 前提:空中那一发记下了较快的速率
        Assert.Equal(1.0, s.Hero.GroundShotReleaseRate);                // 前提:地面还没放过,仍是原速

        s.SkillsHeld = SkillKeys.None;                                  // 松开攻击键,一直等到落地并站稳
        for (int guard = 0; guard < 1200 && s.Hero.IsAirborne; guard++)
        {
            s.Update(10, 0, 0, false, false);
        }
        Assert.False(s.Hero.IsAirborne);
        for (int i = 0; i < 40; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
        watch.Born.Clear();

        watch.HoldGroundUntilReleases(1);
        AnimatedEffect flash = Assert.Single(watch.Born).Effect;

        Assert.Equal(1.0, flash.Rate);
        Assert.Equal(1.75, s.Hero.AirShotReleaseRate);                  // 空中那份没被动过
        Assert.Equal(1.0, s.Hero.GroundShotReleaseRate);
    }

    [Fact]
    public void TheFlashIsNotFollowingTheHeroItStaysWhereItWasCreated()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[3]);              // 第 3 把:冲量最大,放行后主角被弹起得最明显
        s.Hero.AttackAnimationRate = 0.5;                               // 慢速:火光 70 毫秒 ÷ 0.5 = 140 毫秒才播完,有足够多的步看它不动
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);
        AnimatedEffect flash = Assert.Single(s.Effects);
        (double x, double y, double z) = (flash.X, flash.Y, flash.Z);
        double heroZ = s.Hero.Z;

        watch.HoldAir(4);                                               // 空中:放行把主角往上弹,高度每步都在变(测试地图是空的,水平方向走不动,所以拿高度看)

        Assert.Contains(flash, s.Effects);
        Assert.True(Math.Abs(s.Hero.Z - heroZ) > 1.0, "前提:主角在这几步里离开了放行时的高度");
        Assert.Equal((x, y, z), (flash.X, flash.Y, flash.Z));
    }

    // ------------------------------------------------------------------ 空中:每发一个(右手与左手),位置取跳射火光表

    [Fact]
    public void EachAirReleaseDropsOneFlashAtTheJumpTableWithTheRightHandsExtraAndTheFirstShotIsTheRightHand()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);              // 第 0 把:一次起跳最多 3 发(右、左、右)
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(3);

        Assert.Equal(new[] { 1, 2, 1 }, watch.Fires.Select(f => f.Hand).ToArray());
        Assert.Equal(watch.Fires.Select(f => f.Step).ToArray(), watch.Born.Select(b => b.Step).ToArray());     // 每发一个、与子弹同一步
        // 男性跳射第 0 把:表 (53, 0, 64);右手再加 (7, 7);基点是放行那一步的主角位置(它在空中,x、z 每步都在变)
        string path = FlashDir + "jumppistol.ani";
        var expected = new List<(string, double, double, double)>();
        foreach (Fire f in watch.Fires)
        {
            double forward = f.Hand == 1 ? 53 + 7 : 53;
            double height = f.Hand == 1 ? 64 + 7 : 64;
            expected.Add((path, f.X + forward, f.Y, f.Z + height));
        }
        Assert.Equal(expected, Placed(watch.Born));
        Assert.All(watch.Born, b => Assert.Equal(1.0, b.Effect.Rate));      // 攻速倍率缺省 1.0
    }

    [Theory]
    // 职业、枪种、火光文件、左手的 (前向, 高度)(表值)、右手多加的 (前向, 高度)(男 (7, 7)、女 (0, 0))
    [InlineData(2, 0, "jumppistol.ani", 53, 64, 7, 7)]
    [InlineData(2, 2, "jumpmusket.ani", 66, 50, 7, 7)]
    [InlineData(2, 4, "jumpbowgun.ani", 53, 60, 7, 7)]
    [InlineData(5, 1, "jumppistol.ani", 60, 55, 0, 0)]
    [InlineData(5, 3, "jumphandcannon.ani", 65, 36, 0, 0)]
    [InlineData(5, 4, "jumpbowgun.ani", 62, 49, 0, 0)]
    public void TheFirstAirFlashIsTheRightHandsAndUsesThePathAndTableRowOfTheGunsGender(int job, int gun, string file, int forward, int height, int addForward, int addHeight)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);

        Fire f = Assert.Single(watch.Fires);
        Assert.Equal(1, f.Hand);
        NewEffect flash = watch.Born[0];
        Assert.Equal(f.Step, flash.Step);
        Assert.Equal(FlashDir + file, flash.Effect.Path);
        Assert.Equal((f.X + forward + addForward, f.Y, f.Z + height + addHeight), (flash.Effect.X, flash.Effect.Y, flash.Effect.Z));
    }

    // ------------------------------------------------------------------ 火枪:两个烟尘(小烟按姿势、大烟),放在火光基点身后;别的枪没有

    private static (string Path, double X, double Y, double Z) At(string path, double x, double y, double z) => (path, x, y, z);

    [Fact]
    public void TheMusketDropsASmallAndALargeSmokeBehindEachGroundFlashInOrderFlashSmallLargeAndTheFinisherOnesFollowItsFlash()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);              // 火枪:连发长度 6 → 四发连发 + 一发终结弹
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(5);

        var expected = new List<(string, double, double, double)>();
        for (int k = 0; k < 4; k++)
        {
            // 男性上射火枪 (108, 0, 122);小烟 (−48, 0, 5)、大烟 (−99, 0, 5)
            expected.Add(At(FlashDir + "upmusket.ani", 408, 100, 122));
            expected.Add(At(SmokeDir + "musketdustsmall1.ani", 360, 100, 127));
            expected.Add(At(SmokeDir + "musketdustlarge.ani", 309, 100, 127));
        }
        // 终结弹再加 (38, −7):火光 (446, 100, 115);烟尘取这一个火光做基点
        expected.Add(At(FlashDir + "upmusket.ani", 446, 100, 115));
        expected.Add(At(SmokeDir + "musketdustsmall1.ani", 398, 100, 120));
        expected.Add(At(SmokeDir + "musketdustlarge.ani", 347, 100, 120));
        Assert.Equal(expected, Placed(watch.Born));
        Assert.Equal(watch.Fires.SelectMany(f => new[] { f.Step, f.Step, f.Step }).ToArray(), watch.Born.Select(b => b.Step).ToArray());     // 三个特效与子弹同一步
        Assert.Equal((5L, 10L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
        Assert.All(watch.Born, b => Assert.False(b.Effect.FacingLeft));
    }

    [Fact]
    public void TheMusketsSmokeFollowsTheStanceTheDownSmallSmokeIsNumberTwo()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(1, down: true);

        // 男性下射火枪 (97, 0, 66);小烟 2 (−43, 0, 37)、大烟 (−83, 0, 72)
        Assert.Equal(new[]
        {
            At(FlashDir + "downmusket.ani", 397, 100, 66),
            At(SmokeDir + "musketdustsmall2.ani", 354, 100, 103),
            At(SmokeDir + "musketdustlarge.ani", 314, 100, 138),
        }, Placed(watch.Born));
    }

    [Fact]
    public void FacingLeftTheSmokeSitsOnTheOtherSideBehindTheMirroredFlash()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(1, left: true);

        // 火光 300 − 108 = 192;身后在右边:小烟 192 + 48、大烟 192 + 99
        Assert.Equal(new[]
        {
            At(FlashDir + "upmusket.ani", 192, 100, 122),
            At(SmokeDir + "musketdustsmall1.ani", 240, 100, 127),
            At(SmokeDir + "musketdustlarge.ani", 291, 100, 127),
        }, Placed(watch.Born));
        Assert.All(watch.Born, b => Assert.True(b.Effect.FacingLeft));
    }

    [Theory]
    [InlineData(MaleJob)]
    [InlineData(FemaleJob)]
    public void TheSmokeOffsetsDoNotDependOnTheGender(int job)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[Musket]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(1);

        Assert.Equal(3, watch.Born.Count);
        AnimatedEffect flash = watch.Born[0].Effect;
        AnimatedEffect small = watch.Born[1].Effect;
        AnimatedEffect large = watch.Born[2].Effect;
        Assert.Equal((flash.X - 48, flash.Y, flash.Z + 5), (small.X, small.Y, small.Z));
        Assert.Equal((flash.X - 99, flash.Y, flash.Z + 5), (large.X, large.Y, large.Z));
    }

    [Fact]
    public void TheMusketDropsTheJumpSmokeBehindEachAirFlash()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);

        Fire f = Assert.Single(watch.Fires);
        // 男性跳射火枪 (66, 0, 50),右手再加 (7, 7) → 火光 (73, 57);小烟 3 (−38, 0, 47)、大烟 (−54, 0, 82)
        double fx = f.X + 73;
        double fz = f.Z + 57;
        (string, double, double, double)[] placed = Placed(watch.Born);
        Assert.Equal(3, placed.Length);
        Assert.Equal(FlashDir + "jumpmusket.ani", placed[0].Item1);
        Assert.Equal((fx, f.Y, fz), (placed[0].Item2, placed[0].Item3, placed[0].Item4));
        Assert.Equal(SmokeDir + "musketdustsmall3.ani", placed[1].Item1);
        Assert.Equal((fx - 38, f.Y, fz + 47), (placed[1].Item2, placed[1].Item3, placed[1].Item4));
        Assert.Equal(SmokeDir + "musketdustlarge.ani", placed[2].Item1);
        Assert.Equal((fx - 54, f.Y, fz + 82), (placed[2].Item2, placed[2].Item3, placed[2].Item4));
        Assert.Equal((1L, 2L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryOtherGunDropsOnlyTheFlashOnTheGroundAndInTheAir(int gun)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession ground = Gunner(w, w.Fx.ShotGuns[gun]);
        var groundWatch = new Watch(ground);
        groundWatch.HoldGroundUntilReleases(ChainReleases(gun));

        RoomCombatSession air = Gunner(w, w.Fx.ShotGuns[gun]);
        air.Hero.JumpPower *= 3.0;
        var airWatch = new Watch(air);
        airWatch.HoldAirUntilReleases(1);

        Assert.Equal(groundWatch.Fires.Count, groundWatch.Born.Count);
        Assert.Single(airWatch.Born);
        Assert.All(groundWatch.Born.Concat(airWatch.Born), b => Assert.StartsWith(FlashDir, b.Effect.Path));
        Assert.Equal((0L, 0L), (ground.MuzzleExtrasPlaced, air.MuzzleExtrasPlaced));
    }

    // ------------------------------------------------------------------ 图形选项闸门:只管附加特效

    [Fact]
    public void TheExtraEffectsGateIsOnByDefault()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);

        Assert.True(s.GunExtraEffects);
    }

    [Fact]
    public void WithTheGateOffTheMusketOnlyLosesTheSmokeAndTheFlashIsUntouched()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[Musket]);
        s.GunExtraEffects = false;
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(MusketRound);

        Assert.Equal(MusketRound, watch.Born.Count);
        Assert.All(watch.Born, b => Assert.Equal(FlashDir + "upmusket.ani", b.Effect.Path));
        Assert.Equal(new[] { 408.0, 408.0, 408.0, 408.0, 446.0 }, watch.Born.Select(b => b.Effect.X).ToArray());
        Assert.Equal((5L, 0L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));

        RoomCombatSession air = Gunner(w, w.Fx.ShotGuns[2]);
        air.GunExtraEffects = false;
        air.Hero.JumpPower *= 3.0;
        var airWatch = new Watch(air);
        airWatch.HoldAirUntilReleases(1);
        Assert.Equal(new[] { FlashDir + "jumpmusket.ani" }, airWatch.Born.Select(b => b.Effect.Path).ToArray());
        Assert.Equal((1L, 0L), (air.MuzzleFlashesPlaced, air.MuzzleExtrasPlaced));
    }

    [Fact]
    public void TheGateIsReadAtEveryReleaseSoSwitchingItOnMidChainAddsTheSmokeFromThenOn()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        s.GunExtraEffects = false;
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(2);                               // 两发都没有烟尘
        Assert.Equal((2L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced));
        s.GunExtraEffects = true;
        watch.HoldGroundUntilReleases(3);                               // 第三发起有

        Assert.Equal((3L, 2L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced));
        Assert.Equal(new[]
        {
            FlashDir + "upmusket.ani", FlashDir + "upmusket.ani",                                                       // 前两发:只有火光
            FlashDir + "upmusket.ani", SmokeDir + "musketdustsmall1.ani", SmokeDir + "musketdustlarge.ani",             // 第三发:火光 + 小烟 + 大烟
        }, watch.Born.Select(b => b.Effect.Path).ToArray());
    }

    // ------------------------------------------------------------------ 子弹已满:没开枪就没有火光

    [Fact]
    public void WhenTheBulletListIsFullAGroundReleaseDropsNoFlashAndNoSmoke()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 100, 50, false)));
        }
        var watch = new Watch(s);

        watch.HoldGround(60);                                           // 火枪的第一发在 40 步上下放行:子弹已满

        Assert.True(s.Hero.GroundShotReleases >= 1, "前提:主角放行过");
        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));
        Assert.Empty(watch.Born);
        Assert.Equal((0L, 0L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
    }

    [Fact]
    public void WhenTheBulletListIsFullAnAirReleaseDropsNoFlashAndNoSmoke()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 100, 50, false)));
        }
        s.Hero.JumpPower *= 3.0;
        var watch = new Watch(s);

        watch.HoldAirUntilReleases(1);

        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));
        Assert.Empty(watch.Born);
        Assert.Equal((0L, 0L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
    }

    // ------------------------------------------------------------------ 静默降级:动画读不到、枪种不认识

    [Fact]
    public void WithoutAnyFlashOrSmokeAnimationTheShotsStillFlyAndTheMissingOnesAreCounted()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);      // 世界里没有火光与烟尘动画
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(5);

        Assert.Equal(5L, s.HeroShotsFired);                             // 照样开枪
        Assert.Empty(watch.Born);
        Assert.Empty(s.Effects);
        Assert.Equal((0L, 0L, 15L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));      // 五发 × (火光 + 小烟 + 大烟)

        RoomCombatSession air = Gunner(w, w.Fx.ShotGuns[0]);
        air.Hero.JumpPower *= 3.0;
        var airWatch = new Watch(air);
        airWatch.HoldAirUntilReleases(1);
        Assert.Equal(1L, air.HeroShotsFired);
        Assert.Equal((0L, 0L, 1L), (air.MuzzleFlashesPlaced, air.MuzzleExtrasPlaced, air.MuzzleEffectsMissing));  // 左轮没有烟尘:只少一个火光
    }

    [Fact]
    public void WithoutTheSmokeAnimationsTheMusketKeepsItsFlashAndOnlyTheSmokeIsMissing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(5);

        Assert.Equal(5, watch.Born.Count);
        Assert.All(watch.Born, b => Assert.StartsWith(FlashDir, b.Effect.Path));
        Assert.Equal((5L, 0L, 10L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
    }

    [Fact]
    public void WithoutTheFlashAnimationsTheMusketKeepsItsSmokeAndOnlyTheFlashIsMissing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[2]);
        var watch = new Watch(s);

        watch.HoldGroundUntilReleases(5);

        Assert.Equal(10, watch.Born.Count);
        Assert.All(watch.Born, b => Assert.StartsWith(SmokeDir, b.Effect.Path));
        Assert.Equal((0L, 10L, 5L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
    }

    [Theory]
    [InlineData(GunShots.ScatterRectangleSubType)]
    [InlineData(GunShots.ScatterZeroSubType)]
    [InlineData(GunShots.ScatterTinySubType)]
    [InlineData(GunShots.YawSubType)]
    public void AGunKindOutsideZeroToFourDropsNoFlashNoSmokeAndIsNotCountedMissingButStillShoots(int subType)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        GunnerShapedFixture.LookItem gun = w.Fx.ScatterGuns[subType];
        RoomCombatSession ground = Gunner(w, gun);
        var groundWatch = new Watch(ground);
        groundWatch.HoldGround(130);
        RoomCombatSession air = Gunner(w, gun);
        air.Hero.JumpPower *= 3.0;
        var airWatch = new Watch(air);
        airWatch.HoldAirUntilReleases(1);

        Assert.True(ground.HeroShotsFired >= 1);
        Assert.Equal(1L, air.HeroShotsFired);
        Assert.Empty(groundWatch.Born);
        Assert.Empty(airWatch.Born);
        Assert.Equal((0L, 0L, 0L), (ground.MuzzleFlashesPlaced + air.MuzzleFlashesPlaced, ground.MuzzleExtrasPlaced + air.MuzzleExtrasPlaced,
            ground.MuzzleEffectsMissing + air.MuzzleEffectsMissing));
    }

    // ------------------------------------------------------------------ 没有这个功能的会话:一个特效也不多

    [Fact]
    public void ASwordsmansSessionAndAGunnerWithoutAWeaponDropNoMuzzleEffectsEvenWithTheAnimationsPresent()
    {
        using var sw = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 0);       // 职业 0(鬼剑士档案)带着同一份子弹数据与枪
        using var gw = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2, alsoSwordman: true);
        HeroProgress Armed()
        {
            HeroProgress hero = gw.NewHero(productionFilter: false);
            hero.ApplyOnlineItems(GunnerLookWorld.Sync(gw.Fx.ShotGuns[2]));
            return hero;
        }
        var sessions = new List<(RoomCombatSession S, bool Air)>
        {
            (sw.CreateSession(sw.NewHeroWearing(sw.Fx.ShotGuns[2]), false, 360), false),
            (sw.CreateSession(sw.NewHeroWearing(sw.Fx.ShotGuns[2]), false, 360), true),
            (gw.CreateSession(gw.NewHero(productionFilter: false), false, 360), false),                // 枪手档案、没穿枪
            (gw.CreateDefaultSession(Armed(), false, 360), false),                                     // 没有档案的默认路径(开关关着时宿主走的那条),穿着枪
            (gw.CreateDefaultSession(Armed(), false, 360), true),
        };

        foreach ((RoomCombatSession s, bool air) in sessions)
        {
            var watch = new Watch(s);
            if (air)
            {
                watch.HoldAir(300);
            }
            else
            {
                watch.HoldGround(160);
            }

            Assert.All(watch.Born, b =>
            {
                Assert.DoesNotContain("shooteffect", b.Effect.Path);
                Assert.DoesNotContain("musketdust", b.Effect.Path);
            });
            Assert.Equal(0, s.HeroShotsFired);
            Assert.Equal((0L, 0L, 0L), (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing));
        }
    }
}

/// <summary>
/// 主角记下的"放行时的动画速率"(M3b-1 B,枪口火光的速率来源):地面射击动画原速(<see cref="TownHero.GroundShotAnimationRate"/> = 1.0,不乘攻速),
/// 空中取放行那一刻的攻击动画倍率(不是正数按 1.0,与开枪序列自己的动画时钟同口径)。放行时记下,之后倍率变了也不动,下一次放行才更新。
/// 时间线同 <c>GunnerFixedSoundTests</c>:地面方案(连发长度 5、tA = 40、间隔 = 60、挥击与换弹速度 1.0)下第 23、33、43、103 步放行;
/// 空中方案(3 发、tA = 40、间隔 = 60)第 12 步按攻击键起手。
/// </summary>
public class HeroShotReleaseRateTests : IDisposable
{
    private const int AttackStep = 12;

    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private TownHero GroundHero(double rate)
    {
        TownHero hero = _w.Fx.CreateHero(500, 100, false, HoldFramePolicy.Placeholder);
        hero.AttackAnimationRate = rate;
        var plan = new GroundShotPlan(5, 40, 60, 1000, 1000);
        hero.GroundShotPlanSource = _ => plan;
        hero.GroundShotAttackHeld = () => true;
        return hero;
    }

    /// <summary>自由行走的主角 + 手工空中方案:第 0 步起跳、第 12 步按攻击键并一直按着。</summary>
    private sealed class AirRig
    {
        public readonly TownHero Hero;
        private int _step = -1;

        public AirRig(GunnerLookWorld w, double rate)
        {
            Hero = w.Fx.CreateHero(500, 100, false);
            Hero.JumpPower *= 3.0;
            Hero.SpeedFactorX = 2.0;
            Hero.AttackAnimationRate = rate;
            var plan = new AirShotPlan(3, 40, 60, 1.0, 1.0, 60.0);
            Hero.AirShotPlanSource = _ => plan;
            Hero.AirShotAttackHeld = () => _step >= AttackStep;
        }

        public void RunUntilReleases(long releases)
        {
            for (int guard = 0; guard < 600 && Hero.AirShotReleases < releases; guard++)
            {
                _step++;
                Hero.Update(10, 0, 0, _step == AttackStep, _step == 0);
            }
            Assert.Equal(releases, Hero.AirShotReleases);
        }
    }

    [Fact]
    public void TheGroundReleaseRateIsOriginalSpeedAtEveryReleaseWhateverTheAttackAnimationRateIs()
    {
        TownHero hero = GroundHero(1.75);
        Assert.Equal(1.0, TownHero.GroundShotAnimationRate);
        Assert.Equal(1.0, hero.GroundShotReleaseRate);                  // 还没放行过

        var seen = new List<double>();
        long before = 0;
        for (int i = 0; i < 110; i++)
        {
            hero.Update(10, 0, 0, i == 0, false);
            if (hero.GroundShotReleases > before)
            {
                before = hero.GroundShotReleases;
                seen.Add(hero.GroundShotReleaseRate);
            }
        }

        Assert.Equal(4L, hero.GroundShotReleases);
        Assert.Equal(new[] { 1.0, 1.0, 1.0, 1.0 }, seen.ToArray());
    }

    [Fact]
    public void TheAirReleaseRateIsTheAttackAnimationRateAtTheMomentOfEachRelease()
    {
        var rig = new AirRig(_w, 1.75);
        Assert.Equal(1.0, rig.Hero.AirShotReleaseRate);                 // 还没放行过

        rig.RunUntilReleases(1);
        Assert.Equal(1.75, rig.Hero.AirShotReleaseRate);

        rig.Hero.AttackAnimationRate = 2.5;                             // 序列中途倍率变了:已记下的不动
        Assert.Equal(1.75, rig.Hero.AirShotReleaseRate);

        rig.RunUntilReleases(2);                                        // 下一次放行才更新
        Assert.Equal(2.5, rig.Hero.AirShotReleaseRate);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    public void AnAttackAnimationRateThatIsNotPositiveCountsAsOneAtTheRelease(double rate)
    {
        var rig = new AirRig(_w, rate);

        rig.RunUntilReleases(1);

        Assert.Equal(1.0, rig.Hero.AirShotReleaseRate);
    }

    [Fact]
    public void ADefaultAttackAnimationRateGivesAReleaseRateOfOne()
    {
        var rig = new AirRig(_w, 1.0);

        rig.RunUntilReleases(2);

        Assert.Equal(1.0, rig.Hero.AirShotReleaseRate);
    }
}
