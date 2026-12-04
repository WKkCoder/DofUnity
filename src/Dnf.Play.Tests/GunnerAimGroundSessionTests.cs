using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接进地面开枪链(M3b-2b)在战斗会话里的整条路径:进连发步与进终结弹步时按目标表选姿势并存两个整数修正(<see cref="GunnerAimController"/>),放行时主角把存值记进快照,
/// 开火只读快照、不重算;发射角 = .ptl 基准角 + 修正 + 散布。数据全是合成的(<see cref="GunShotSpec.WithAimMonsters"/>):主角站在 (300, 100) 朝右、没有生命值;
/// 迷你怪物受击框顶 60、缺省 [width] 40 与 20(半宽 20、半深 10)、生命值 1(挨一发就死);第 0 把枪上射 .ptl 速度 1000、俯仰 0,下射速度 500、俯仰 −30;
/// 男性上射出生点 (47, 0, 119)、下射 (44, 0, 90),终结弹再加上射 (38, −7)、下射 (34, −5);女性上射 (45, 0, 104)、下射 (41, 0, 79),终结弹再加上射 (46, −6)、下射 (46, −5)。
/// 每步 10 毫秒,第 0 把枪(男性):第 19 步进第一发连发(选姿势)、第 23 步放行,第 29、39 步续发再选、第 33、43 步放行,第 99 步进终结弹(选姿势)、第 103 步放行。
/// <para>
/// 期望的 (姿势, 偏航, 俯仰) 全是独立的 Python 参考模型(私有,不入库;按"锥形、修正量、选姿势"的规则逐步算整数)的结果;用例注释里写着每一行是怎么来的。
/// 怪物只能在会话第一次 Update 之前摆(见 <see cref="GunnerAimKit.Place"/>),所以"中途换目标"用队号翻转或击杀,不搬位置。
/// </para>
/// </summary>
public class GunnerAimGroundSessionTests : IDisposable
{
    private readonly Dictionary<int, GunnerLookWorld> _worlds = new Dictionary<int, GunnerLookWorld>();

    public void Dispose()
    {
        foreach (GunnerLookWorld w in _worlds.Values)
        {
            w.Dispose();
        }
    }

    private GunnerLookWorld World(int job)
    {
        if (!_worlds.TryGetValue(job, out GunnerLookWorld w))
        {
            w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, job);
            _worlds[job] = w;
        }
        return w;
    }

    /// <summary>"x,y,z;x,y,z" 形式的怪物清单(z 大于 0 是悬在那个高度上);空串是没有怪物。</summary>
    private static (double X, double Y, double Z)[] Parse(string monsters)
    {
        if (monsters.Length == 0)
        {
            return Array.Empty<(double, double, double)>();
        }
        return monsters.Split(';').Select(p =>
        {
            double[] v = p.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            return (v[0], v[1], v[2]);
        }).ToArray();
    }

    /// <summary>造会话:穿第 <paramref name="gun"/> 把标准枪,怪物按清单摆好(出生点先按 x 取整、再精确摆到位)。</summary>
    private RoomCombatSession Build(int job, int gun, params (double X, double Y, double Z)[] monsters)
    {
        GunnerLookWorld w = World(job);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), false, monsters.Select(m => (int)m.X).ToArray());
        for (int i = 0; i < monsters.Length; i++)
        {
            GunnerAimKit.Place(s.Monsters[i], monsters[i].X, monsters[i].Y, monsters[i].Z);
            Assert.Equal((monsters[i].X, monsters[i].Y), (s.Monsters[i].X, s.Monsters[i].Y));      // 前提:怪物确实停在要的位置
        }
        return s;
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180.0;

    // ------------------------------------------------------------------ 第一次选择:对表(独立参考模型)

    [Theory]
    // 职业、枪、怪物清单、方向键 (dirX, dirY)、朝向左、期望的 (姿势, 偏航, 俯仰)。主角 (300, 100, 0);男 = 职业 2、女 = 职业 5;第 0 把枪上射俯仰 0、下射 −30;第 1 把 +10 与 −40;第 3 把 +20 与 −45
    // ---- 男性,朝右,第 0 把枪,没按方向键:站在地上的矮怪(受击框顶 60)从"下"姿势打,俯仰修正碰到 −4 的夹。
    //      注意:同一条深度线上 x 小于 410 的怪物会被挥击 1 的近战框(x ∈ [320, 380],怪物受击框朝主角镜像)打死,选姿势时已经是"死"的,所以近处的行用深度偏移的怪(近战框够不着)
    [InlineData(2, 0, "450,100,0", 0, 0, false, GroundStance.Down, 0, -4)]
    [InlineData(2, 0, "410,100,0", 0, 0, false, GroundStance.Down, 0, -4)]          // 近战够不着的最近一格
    [InlineData(2, 0, "500,100,0", 0, 0, false, GroundStance.Down, 0, 3)]           // 远一点:俯仰修正 +3
    [InlineData(2, 0, "560,100,0", 0, 0, false, GroundStance.Down, 0, 4)]
    [InlineData(2, 0, "400,125,0", 0, 0, false, GroundStance.Down, 4, -4)]          // 近处、深度偏移 25:偏航夹到 +4
    // 太近(出膛点前不到一个身位,锥外)、太远(超射程)、深度偏移超出锥的窗口:没有目标 → 上姿势,两个修正 0
    [InlineData(2, 0, "360,125,0", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "350,125,0", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "850,100,0", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "700,100,0", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "450,130,0", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "450,135,0", 0, 0, false, GroundStance.Up, 0, 0)]
    // ---- 按键:↓ 只查"下"(没有目标也返回下);前进键只查"上"(矮怪在上锥之下,找不到);后退键与 ↓ 一起仍是只查下
    [InlineData(2, 0, "450,100,0", 0, 1, false, GroundStance.Down, 0, -4)]
    [InlineData(2, 0, "450,100,0", 1, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "450,100,0", 1, 1, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "450,100,0", -1, 1, false, GroundStance.Down, 0, -4)]
    [InlineData(2, 0, "450,100,0", -1, 0, false, GroundStance.Down, 0, -4)]         // 后退键本身不改选择(上下都试)
    [InlineData(2, 0, "450,100,0", 0, -1, false, GroundStance.Down, 0, -4)]         // ↑ 根本不读
    [InlineData(2, 0, "", 0, 1, false, GroundStance.Down, 0, 0)]                    // 没有目标、按 ↓:下姿势,修正 0
    [InlineData(2, 0, "", 1, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "", -1, 1, false, GroundStance.Down, 0, 0)]
    // ---- 悬在 60 高的怪:从"上"姿势打,俯仰修正 −4;↓ 强制从下打(+4);前进键从上打
    [InlineData(2, 0, "450,100,60", 0, 0, false, GroundStance.Up, 0, -4)]
    [InlineData(2, 0, "400,100,60", 0, 0, false, GroundStance.Up, 0, -4)]           // 悬空 60 的怪挥击 1 没碰到(会话里实测还活着),所以近处也能测
    [InlineData(2, 0, "450,100,60", 0, 1, false, GroundStance.Down, 0, 4)]
    [InlineData(2, 0, "450,100,60", 1, 0, false, GroundStance.Up, 0, -4)]
    [InlineData(2, 0, "450,100,40", 0, 0, false, GroundStance.Down, 0, 4)]          // 悬在 40:下比上近
    [InlineData(2, 0, "450,100,20", 0, 0, false, GroundStance.Down, 0, 1)]
    [InlineData(2, 0, "450,100,80", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 0, "450,100,100", 0, 0, false, GroundStance.Up, 0, 4)]
    // ---- 深度偏移:偏航的符号随目标更深(Y 大)为正,夹到 ±4;出膛点的深度就是主角的 100(男性两手的 y 错开只在跳射)
    [InlineData(2, 0, "450,101,0", 0, 0, false, GroundStance.Down, 1, -4)]
    [InlineData(2, 0, "450,102,0", 0, 0, false, GroundStance.Down, 3, -4)]
    [InlineData(2, 0, "450,103,0", 0, 0, false, GroundStance.Down, 4, -4)]
    [InlineData(2, 0, "450,125,0", 0, 0, false, GroundStance.Down, 4, -4)]
    [InlineData(2, 0, "450,99,0", 0, 0, false, GroundStance.Down, -1, -4)]
    [InlineData(2, 0, "450,98,0", 0, 0, false, GroundStance.Down, -3, -4)]
    [InlineData(2, 0, "450,75,0", 0, 0, false, GroundStance.Down, -4, -4)]
    [InlineData(2, 0, "500,101,0", 0, 0, false, GroundStance.Down, 1, 3)]
    [InlineData(2, 0, "450,125,60", 0, 0, false, GroundStance.Up, 4, -4)]
    [InlineData(2, 0, "450,75,100", 0, 0, false, GroundStance.Up, -4, 4)]
    // ---- 深度偏移 26 还在窗口里(偏航夹到 +4),30 起放不下(上面的 "450,130,0" 与 "450,135,0" 是没有目标);再往浅处放要出可走区,怪物会被挤回来,所以浅侧只测到 75
    [InlineData(2, 0, "450,126,0", 0, 0, false, GroundStance.Down, 4, -4)]
    // ---- 女性(出生点行不同:上射 (45, 0, 104)、下射 (41, 0, 79);查询点仍共用上射行):同样的怪,俯仰修正不同
    [InlineData(5, 0, "450,100,0", 0, 0, false, GroundStance.Down, 0, -1)]
    [InlineData(5, 0, "500,101,0", 0, 0, false, GroundStance.Down, 1, 4)]
    [InlineData(5, 0, "450,125,0", 0, 0, false, GroundStance.Down, 4, -1)]
    [InlineData(5, 0, "450,100,60", 0, 0, false, GroundStance.Up, 0, -2)]
    [InlineData(5, 0, "450,100,100", 0, 0, false, GroundStance.Up, 0, 4)]
    // ---- 朝左(起手那一步按 ← 转向,之后键放开):目标镜像在左边,结果与朝右时同形(偏航与俯仰不随朝向翻号)
    [InlineData(2, 0, "150,100,0", 0, 0, true, GroundStance.Down, 0, -4)]
    [InlineData(2, 0, "100,101,0", 0, 0, true, GroundStance.Down, 1, 3)]
    [InlineData(2, 0, "150,100,60", 0, 0, true, GroundStance.Up, 0, -4)]
    [InlineData(2, 0, "150,100,0", 0, 1, true, GroundStance.Down, 0, -4)]
    [InlineData(2, 0, "150,100,0", -1, 0, true, GroundStance.Up, 0, 0)]             // 朝左时的前进键是 ←
    [InlineData(2, 0, "150,100,60", -1, 0, true, GroundStance.Up, 0, -4)]
    [InlineData(2, 0, "150,100,60", 1, 1, true, GroundStance.Down, 0, 4)]           // 朝左时 → 是后退键:加 ↓ 只查下
    // ---- 另两把枪:上射、下射的基准俯仰不同(第 1 把 +10 与 −40,第 3 把 +20 与 −45),修正随之变(基准俯仰不能互换、不能当 0)
    [InlineData(2, 1, "450,100,0", 0, 0, false, GroundStance.Down, 0, 3)]
    [InlineData(2, 1, "450,100,60", 0, 0, false, GroundStance.Up, 0, 0)]
    [InlineData(2, 3, "450,100,0", 0, 0, false, GroundStance.Down, 0, 4)]
    [InlineData(2, 3, "450,100,60", 0, 0, false, GroundStance.Up, 0, 0)]
    public void TheFirstSelectionMatchesTheReferenceModelAndTheBulletCarriesIt(int job, int gun, string monsters, int dirX, int dirY, bool facingLeft, GroundStance stance, int yaw, int pitch)
    {
        RoomCombatSession s = Build(job, gun, Parse(monsters));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(110, i => i == 0 ? (facingLeft ? -1 : 0) : dirX, i => i == 0 ? 0 : dirY);

        Assert.Equal(facingLeft, s.Hero.FacingLeft);
        GunnerAimKit.Selection first = rig.Spy.Selections[0];
        Assert.Equal((stance, yaw, pitch), (first.Stance, first.Yaw, first.Pitch));
        Assert.False(first.Finisher);
        Assert.Equal((dirX, dirY), (first.DirX, first.DirY));                                  // 方向键原样交给自动瞄准(取进入那一步的)
        // 存值、放行快照、子弹三处都是这一次选的结果(开火读存值,不重算)
        HeroProjectile b = rig.Fired[0].Shot;
        int releaseStep = rig.Fired[0].Step;
        var snap = rig.Trace[releaseStep];
        Assert.Equal((stance, yaw, pitch), (snap.ReleaseStance, snap.ReleaseYaw, snap.ReleasePitch));
        Assert.Equal((double)pitch, b.PitchCorrectionDegrees);
        Assert.Equal((double)yaw, b.YawCorrectionDegrees);
        int templatePitch = stance == GroundStance.Down ? GunShots.GroundDownPitch[gun] : GunShots.GroundUpPitch[gun];
        Assert.Equal(templatePitch + pitch, b.LaunchPitchDegrees);                              // 最终俯仰 = .ptl 基准俯仰 + 修正(没有散布)
        Assert.Equal((double)yaw, b.YawDegrees);                                                // .ptl 没有水平角:最终偏航 = 修正
        Assert.Equal(stance, StanceOf(b, gun));                                                 // 子弹用的是选中姿势的 .ptl
    }

    // ------------------------------------------------------------------ 子弹:出生点、角度、深度速度

    [Fact]
    public void ADownPoseBulletLeavesTheDownMuzzleWithTheTemplatePitchPlusTheStoredCorrection()
    {
        RoomCombatSession s = Build(2, 0, (450, 100, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        (int step, HeroProjectile b) = Assert.Single(rig.Fired);
        Assert.Equal(23, step);
        Assert.Equal(new[] { (19, false) }, rig.Spy.Selections.Select(c => (c.Step, c.Finisher)).ToArray());
        Assert.Equal((GroundStance.Down, 0, -4), (rig.Spy.Selections[0].Stance, rig.Spy.Selections[0].Yaw, rig.Spy.Selections[0].Pitch));
        // 男性下射出生点 (44, 0, 90);俯仰 −30 + (−4) = −34°,下射速度 500:第一段(10 毫秒)水平 500 × cos 34° × 0.01、竖直 500 × sin(−34°) × 0.01;没有水平角:深度不动
        Assert.Equal(300 + 44 + 500 * Math.Cos(Rad(-34)) * 0.01, b.X, 9);
        Assert.Equal(100.0, b.Y, 9);
        Assert.Equal(90 + 500 * Math.Sin(Rad(-34)) * 0.01, b.Z, 9);
        Assert.Equal(-34.0, b.LaunchPitchDegrees);
        Assert.Equal(0.0, b.YawDegrees);
        Assert.Equal(0.0, b.DepthSpeed, 12);
        Assert.Equal(500 * Math.Sin(Rad(-34)), b.VerticalSpeed, 9);
        Assert.True(b.Ground);
        Assert.Equal(10.0, b.AgeMs);
        // 开火后的回调拿到的放行信息带着这一发的存值
        GroundShotRelease release = Assert.Single(rig.Spy.GroundFires).Release;
        Assert.Equal((0, -4, GroundStance.Down, 0), (release.YawCorrection, release.PitchCorrection, release.Stance, release.Gun));
    }

    [Fact]
    public void AnUpPoseBulletWithACorrectionLeavesTheUpMuzzleAndAddsItToTheUpTemplatePitch()
    {
        RoomCombatSession s = Build(2, 0, (450, 100, 60));                       // 悬在 60:(上, 0, −4)
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        HeroProjectile b = Assert.Single(rig.Fired).Shot;
        // 男性上射出生点 (47, 0, 119);俯仰 0 + (−4) = −4°,上射速度 1000
        Assert.Equal(300 + 47 + 1000 * Math.Cos(Rad(-4)) * 0.01, b.X, 9);
        Assert.Equal(119 + 1000 * Math.Sin(Rad(-4)) * 0.01, b.Z, 9);
        Assert.Equal(-4.0, b.LaunchPitchDegrees);
        Assert.Equal(GunShots.UpPtl(0), b.Template.Flight.Particle.Path);
    }

    [Theory]
    // 目标的深度、期望的偏航修正、期望最终偏航 = 修正:子弹带深度速度 = 速度 × cos(最终俯仰) × sin(最终偏航) × 0.29,符号随偏航;下射 .ptl 速度 500、俯仰 −30,俯仰修正 −4(这几行都是 −4)
    [InlineData(101, 1)]
    [InlineData(102, 3)]
    [InlineData(103, 4)]
    [InlineData(125, 4)]
    [InlineData(99, -1)]
    [InlineData(98, -3)]
    [InlineData(75, -4)]
    public void ADepthOffsetMonsterGetsAnObliqueBulletWhoseDepthSpeedPointsTowardIt(int monsterY, int yaw)
    {
        RoomCombatSession s = Build(2, 0, (450, monsterY, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        HeroProjectile b = Assert.Single(rig.Fired).Shot;
        double expectedDepthSpeed = 500 * Math.Cos(Rad(-34)) * Math.Sin(Rad(yaw)) * 29 / 100.0;       // 俯仰 −30 + (−4) = −34°
        Assert.Equal(yaw, b.YawDegrees);
        Assert.Equal(expectedDepthSpeed, b.DepthSpeed, 9);
        Assert.Equal(Math.Sign(monsterY - 100), Math.Sign(b.DepthSpeed));                              // 目标更深 → 往深处飞;更浅 → 往浅处飞
        Assert.Equal(100 + expectedDepthSpeed * 0.01, b.Y, 9);                                          // 放行那一步已经飞了第一段(10 毫秒)
        Assert.Equal(500 * Math.Cos(Rad(-34)) * Math.Cos(Rad(yaw)), b.HorizontalSpeed, 9);             // 水平分量再乘 cos(偏航)
    }

    [Fact]
    public void ADepthOffsetMonsterIsHitByTheAimedBulletsButNotByTheUnaimedOnes()
    {
        // 怪物在深度 114:受击框 y ∈ [108, 120],子弹攻击框 y ∈ [Y − 8, Y + 8](Y 取整);不瞄准的子弹 Y 恒为 100,框顶 108 与受击框下沿 108 只是相碰(不算重叠);
        // 瞄准的子弹偏航 +4:飞到怪物 x 范围的时候已经往深处漂了两三个像素,框顶 109、110 够得着
        RoomCombatSession aimed = Build(2, 0, (450, 114, 0));
        RoomCombatSession plain = Build(2, 0, (450, 114, 0));
        plain.GroundShotAim = DefaultGroundShotAim.Instance;
        var aimedRig = new GunnerAimKit.GroundRig(aimed);
        var plainRig = new GunnerAimKit.GroundRig(plain);

        aimedRig.Run(60);
        plainRig.Run(60);

        Assert.Equal(1, aimed.HeroShotHits);
        Assert.False(aimed.Monsters[0].IsAlive);
        Assert.Equal(0, plain.HeroShotHits);
        Assert.True(plain.Monsters[0].IsAlive);
    }

    // ------------------------------------------------------------------ 连发每一发各用自己选的值、终结弹用自己的

    [Fact]
    public void EveryBurstShotUsesTheValuesStoredAtItsOwnSelectionAndTheFinisherItsOwn()
    {
        // 目标在深度 125:子弹打不到(偏航 +4 的子弹在 600 毫秒寿命里最多往深处漂 5 像素,攻击框顶 113 < 受击框下沿 119),整个链里它都活着。
        // (500, 125, 0):连发的出膛点 (344, ·, 90)… 查询点是上射行 (47, 0, 119);连发选 (下, +4, +3);终结弹的查询点再加上"下"的额外量 (34, −5),选 (下, +4, −1)
        RoomCombatSession s = Build(2, 0, (500, 125, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(110);

        Assert.Equal(new[] { 19, 29, 39, 99 }, rig.Spy.Selections.Select(c => c.Step).ToArray());
        Assert.Equal(new[] { false, false, false, true }, rig.Spy.Selections.Select(c => c.Finisher).ToArray());
        Assert.Equal(new[] { (GroundStance.Down, 4, 3), (GroundStance.Down, 4, 3), (GroundStance.Down, 4, 3), (GroundStance.Down, 4, -1) },
            rig.Spy.Selections.Select(c => (c.Stance, c.Yaw, c.Pitch)).ToArray());
        Assert.Equal(new[] { 23, 33, 43, 103 }, rig.Fired.Select(f => f.Step).ToArray());
        // 三发连发:最终俯仰 −30 + 3 = −27、偏航 +4;终结弹:−30 + (−1) = −31、偏航 +4
        Assert.Equal(new[] { -27.0, -27.0, -27.0, -31.0 }, rig.Fired.Select(f => f.Shot.LaunchPitchDegrees).ToArray());
        Assert.Equal(new[] { 4.0, 4.0, 4.0, 4.0 }, rig.Fired.Select(f => f.Shot.YawDegrees).ToArray());
        Assert.True(s.Monsters[0].IsAlive);
        Assert.Equal(0, s.HeroShotHits);
    }

    [Fact]
    public void TheFinisherKeepsItsOwnSelectionsValuesEvenWhenTheTargetsAreSwappedAfterTheBurst()
    {
        // 甲在 (450, 125, 0):连发选 (下, +4, −4);乙悬在 100 高、深度 75:(上, −4, +4)(姿势、偏航、俯仰三个量都不同)。连发时只有甲敌对(乙与主角同队);
        // 第 60 步(挥击 2 里)把两只的队号对调:甲同队、乙敌对;第 99 步进终结弹再选,只剩乙:选 (上, −4, +4)。两只都够不着子弹(深度偏移 ±25),生命值 1 也不会被打死。
        RoomCombatSession s = Build(2, 0, (450, 125, 0), (450, 75, 100));
        MonsterActor a = s.Monsters[0];
        MonsterActor b = s.Monsters[1];
        b.SetActTeam(0);
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(60);
        a.SetActTeam(0);
        b.SetActTeam(100);
        rig.Run(50);

        Assert.Equal(new[] { 19, 29, 39, 99 }, rig.Spy.Selections.Select(c => c.Step).ToArray());
        Assert.Equal(new[] { (GroundStance.Down, 4, -4), (GroundStance.Down, 4, -4), (GroundStance.Down, 4, -4), (GroundStance.Up, -4, 4) },
            rig.Spy.Selections.Select(c => (c.Stance, c.Yaw, c.Pitch)).ToArray());
        // 三发连发各带它们自己选的值(下、+4、−4):最终俯仰 −34、偏航 +4;终结弹是它自己那次选的 (上、−4、+4):最终俯仰 0 + 4 = +4、偏航 −4;
        // 连发之后甲乙对调,改不了已经放行的三发,终结弹也没有沿用连发的存值
        Assert.Equal(new[] { 23, 33, 43, 103 }, rig.Fired.Select(f => f.Step).ToArray());
        Assert.Equal(new[] { -34.0, -34.0, -34.0, 4.0 }, rig.Fired.Select(f => f.Shot.LaunchPitchDegrees).ToArray());
        Assert.Equal(new[] { 4.0, 4.0, 4.0, -4.0 }, rig.Fired.Select(f => f.Shot.YawDegrees).ToArray());
        Assert.Equal(new[] { GroundStance.Down, GroundStance.Down, GroundStance.Down, GroundStance.Up }, rig.Fired.Select(f => StanceOf(f.Shot, 0)).ToArray());
        // 终结弹用的是上射行 (47, 0, 119) 再加终结弹额外量 (38, −7)(x 与 z):出生点 (300 + 85, 100, 112);俯仰 +4°、偏航 −4°、上射速度 1000:
        // 水平 1000 × cos 4° × cos(−4°)、深度 1000 × cos 4° × sin(−4°) × 0.29、竖直 1000 × sin 4°,各飞第一段(10 毫秒)
        HeroProjectile finisher = rig.Fired[3].Shot;
        Assert.Equal(70.0, finisher.AgeMs);                                                   // 第 103 步放行、一直飞到第 109 步:七段(每段 10 毫秒)
        Assert.Equal(385 + 1000 * Math.Cos(Rad(4)) * Math.Cos(Rad(-4)) * 0.07, finisher.X, 9);
        Assert.Equal(100 + 1000 * Math.Cos(Rad(4)) * Math.Sin(Rad(-4)) * 29 / 100.0 * 0.07, finisher.Y, 9);
        Assert.Equal(112 + 1000 * Math.Sin(Rad(4)) * 0.07, finisher.Z, 9);
        Assert.Equal(0, s.HeroShotHits);
    }

    /// <summary>这颗子弹用的是哪一种姿势的 .ptl:从 .ptl 的基准俯仰认(每把枪的上射与下射基准俯仰不同)。</summary>
    private static GroundStance StanceOf(HeroProjectile shot, int gun)
    {
        return shot.Template.PitchDegrees == GunShots.GroundDownPitch[gun] ? GroundStance.Down : GroundStance.Up;
    }

    // ------------------------------------------------------------------ 多个目标:最近的、跳过已死与不敌对的、平局取先

    [Theory]
    // 怪物清单(顺序即会话怪物表顺序)、期望 (姿势, 偏航, 俯仰):选 X 距离最近的、通过锥形的目标(并列取先出现者)
    [InlineData("420,100,0;560,100,0", GroundStance.Down, 0, -4)]                    // 甲(420)近、乙(560)远:选甲 = 甲单独时的 (下, 0, −4)
    [InlineData("560,100,0;420,100,0", GroundStance.Down, 0, -4)]                    // 顺序反过来:还是最近的那个
    [InlineData("360,125,0;560,100,0", GroundStance.Down, 0, 4)]                     // 更近的甲在锥外(太近):不挡着乙,选乙 = 乙单独时的 (下, 0, +4)
    [InlineData("450,101,0;450,99,0", GroundStance.Down, 1, -4)]                     // 距离相等:取表里先出现的(甲:偏航 +1)
    [InlineData("450,99,0;450,101,0", GroundStance.Down, -1, -4)]                    // 顺序反:取先出现的(偏航 −1)
    [InlineData("450,100,0;450,100,60", GroundStance.Down, 0, -4)]                   // 同 X 的两只(地上与悬空):并列取先 = 地上那只
    public void TheNearestQualifyingTargetWinsAndTiesGoToTheFirstInTheMonsterList(string monsters, GroundStance stance, int yaw, int pitch)
    {
        RoomCombatSession s = Build(2, 0, Parse(monsters));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        Assert.Equal((stance, yaw, pitch), (rig.Spy.Selections[0].Stance, rig.Spy.Selections[0].Yaw, rig.Spy.Selections[0].Pitch));
    }

    [Theory]
    // 甲 (450, 125, 0)、乙 (450, 75, 0) 与主角隔得一样近(甲先出现),丙 (500, 101, 0) 更远(单独时 (下, +1, +3));两只近的都在深度窗口里、挥击够不着(活着)。
    // 甲的状态、乙的状态("" = 活着敌对、dead = 被杀死、friendly = 改成主角同队)→ 期望选中的 (姿势, 偏航, 俯仰):谁先被选中,谁就是最近的合格目标
    [InlineData("", "", GroundStance.Down, 4, -4)]                                   // 都合格:并列取先 = 甲
    [InlineData("dead", "", GroundStance.Down, -4, -4)]                              // 甲死了:乙
    [InlineData("friendly", "", GroundStance.Down, -4, -4)]                          // 甲同队:乙
    [InlineData("", "dead", GroundStance.Down, 4, -4)]                               // 乙死了不影响甲
    [InlineData("", "friendly", GroundStance.Down, 4, -4)]
    [InlineData("dead", "friendly", GroundStance.Down, 1, 3)]                        // 甲死、乙同队:只剩丙
    [InlineData("friendly", "dead", GroundStance.Down, 1, 3)]
    [InlineData("dead", "dead", GroundStance.Down, 1, 3)]
    public void ADeadMonsterAndAMonsterOfTheHerosTeamAreNeverTheTarget(string stateA, string stateB, GroundStance stance, int yaw, int pitch)
    {
        RoomCombatSession s = Build(2, 0, (450, 125, 0), (450, 75, 0), (500, 101, 0));
        foreach ((MonsterActor m, string state) in new[] { (s.Monsters[0], stateA), (s.Monsters[1], stateB) })
        {
            if (state == "dead")
            {
                m.ActSelf.SetHp(0);
            }
            else if (state == "friendly")
            {
                m.SetActTeam(0);
            }
        }
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        Assert.Equal((stance, yaw, pitch), (rig.Spy.Selections[0].Stance, rig.Spy.Selections[0].Yaw, rig.Spy.Selections[0].Pitch));
        Assert.Equal(stateA != "dead", s.Monsters[0].IsAlive);                               // 前提:状态确实生效了
        Assert.Equal(stateB != "dead", s.Monsters[1].IsAlive);
        Assert.Equal(stateA == "friendly" ? 0 : 100, s.Monsters[0].ActSelf.Team);
        Assert.Equal(stateB == "friendly" ? 0 : 100, s.Monsters[1].ActSelf.Team);
    }

    [Fact]
    public void AMonsterKilledAfterTheBurstIsNoLongerAimedAtByTheFinisher()
    {
        // 甲 (450, 125, 0)、乙 (500, 125, 0) 都在深度 125(子弹打不到):连发时离得最近的是甲 (下, +4, −4)(乙更远);第 60 步杀甲,终结弹只剩乙:选 (下, +4, −1)
        RoomCombatSession s = Build(2, 0, (450, 125, 0), (500, 125, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(60);
        s.Monsters[0].ActSelf.SetHp(0);
        rig.Run(50);

        Assert.Equal(new[] { (GroundStance.Down, 4, -4), (GroundStance.Down, 4, -4), (GroundStance.Down, 4, -4), (GroundStance.Down, 4, -1) },
            rig.Spy.Selections.Select(c => (c.Stance, c.Yaw, c.Pitch)).ToArray());
        Assert.Equal(new[] { -34.0, -34.0, -34.0, -31.0 }, rig.Fired.Select(f => f.Shot.LaunchPitchDegrees).ToArray());
    }

    // ------------------------------------------------------------------ 没有目标:与接线之前一模一样

    [Theory]
    // 朝向、方向键 → 缺省姿势(TownHero.DefaultGroundStance):没有怪物时自动瞄准给出的姿势就是它,两个修正都是 0;整轮四次选择一样
    [InlineData(false, -1, -1)]
    [InlineData(false, -1, 0)]
    [InlineData(false, -1, 1)]
    [InlineData(false, 0, -1)]
    [InlineData(false, 0, 0)]
    [InlineData(false, 0, 1)]
    [InlineData(false, 1, -1)]
    [InlineData(false, 1, 0)]
    [InlineData(false, 1, 1)]
    [InlineData(true, -1, -1)]
    [InlineData(true, -1, 0)]
    [InlineData(true, -1, 1)]
    [InlineData(true, 0, -1)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 0, 1)]
    [InlineData(true, 1, -1)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 1, 1)]
    public void WithNoMonstersTheSelectionIsTheDefaultStanceRuleWithTwoZeroCorrections(bool facingLeft, int dirX, int dirY)
    {
        RoomCombatSession s = Build(2, 0);
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(110, i => i == 0 ? (facingLeft ? -1 : 0) : dirX, i => i == 0 ? 0 : dirY);

        GroundStance expected = TownHero.DefaultGroundStance(facingLeft, dirX, dirY);
        Assert.Equal(facingLeft, s.Hero.FacingLeft);
        Assert.Equal(4, rig.Spy.Selections.Count);
        Assert.All(rig.Spy.Selections, c => Assert.Equal((expected, 0, 0), (c.Stance, c.Yaw, c.Pitch)));
        Assert.Equal(4, rig.Fired.Count);
        Assert.All(rig.Fired, f => Assert.Equal((0.0, 0.0), (f.Shot.PitchCorrectionDegrees, f.Shot.YawCorrectionDegrees)));
    }

    [Fact]
    public void WithNoMonstersTheWholeShootingIsTheSameAsWithoutAnyAimInEveryObservableWay()
    {
        // 同一间空房、同一把枪、同样的按键,一个装着缺省的自动瞄准、一个换回"全无目标"的缺省实现(接线之前的行为):逐步对比子弹的位置与角度、枪声、散布抽签
        var logs = new List<string>[2];
        var draws = new ScatterDraws[2];
        for (int variant = 0; variant < 2; variant++)
        {
            using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
            RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
            if (variant == 1)
            {
                s.GroundShotAim = null;
                s.AirShotAim = null;
                Assert.Same(DefaultGroundShotAim.Instance, s.GroundShotAim);
                Assert.Same(DefaultAirShotAim.Instance, s.AirShotAim);
            }
            draws[variant] = ScatterDraws.Cycle(0, 100, 90, 200, 180, 50, 270, 259);
            s.ScatterRandom = draws[variant].Next;
            var log = new List<string>();
            for (int i = 0; i < 180; i++)
            {
                s.SkillsHeld = SkillKeys.Attack;
                s.Update(10, i > 60 && i < 70 ? 1 : 0, i > 100 ? 1 : 0, i == 0, false);
                var cues = new List<SoundCue>();
                s.DrainSounds(cues);
                string bullets = string.Join("|", s.HeroShots.Select(b => string.Join(",", b.X.ToString("R", CultureInfo.InvariantCulture), b.Y.ToString("R", CultureInfo.InvariantCulture), b.Z.ToString("R", CultureInfo.InvariantCulture), b.YawDegrees, b.LaunchPitchDegrees, b.Gun, b.Ground)));
                log.Add(i + ":" + s.Hero.GroundShotStep + ":" + s.Hero.GroundShotReleaseStance + ":" + s.HeroShotsFired + ":" + string.Join(",", cues.Select(c => c.Key)) + ":" + bullets);
            }
            logs[variant] = log;
        }

        Assert.Equal(logs[1], logs[0]);
        Assert.Equal(draws[1].Bounds, draws[0].Bounds);
        Assert.Contains(logs[0], l => l.Contains(",True"));                                  // 前提:确实打出过地面的子弹
    }

    [Fact]
    public void AnAimThatIsReplacedWithTheSpyStillRunsTheChainAndNullGoesBackToTheDefault()
    {
        RoomCombatSession s = Build(2, 0, (450, 100, 0));
        var spy = new GunnerAimKit.Spy(s);
        Assert.NotSame(DefaultGroundShotAim.Instance, s.GroundShotAim);
        Assert.Same(spy, s.GroundShotAim);
        Assert.Same(spy, s.AirShotAim);
        s.GroundShotAim = null;
        s.AirShotAim = null;

        Assert.Same(DefaultGroundShotAim.Instance, s.GroundShotAim);                          // null 回到缺省
        Assert.Same(DefaultAirShotAim.Instance, s.AirShotAim);
    }

    // ------------------------------------------------------------------ 散布与随机序列、子弹满、开火后回调

    [Fact]
    public void TheFinalAngleIsTheTemplateAnglePlusTheCorrectionPlusTheScatter()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 450);
        GunnerAimKit.Place(s.Monsters[0], 450, 125, 0);                                       // (下, +4, −4),子弹够不着(不会死)
        // 下射 .ptl 直径 23(半径上限 11,偏角抽签上界 1143):方位角 0、偏角 3 → 偏移 (+3, 0)(偏航 +3、俯仰 0);偏角累积表 0、17、51、103、…:抽 103 得 3
        s.ScatterRandom = new ScatterDraws(0, 103).Next;
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(24);

        HeroProjectile b = Assert.Single(rig.Fired).Shot;
        Assert.Equal((3, 0), (b.Scatter.Yaw, b.Scatter.Pitch));
        Assert.Equal((4.0, -4.0), (b.YawCorrectionDegrees, b.PitchCorrectionDegrees));
        Assert.Equal(0 + 4 + 3.0, b.YawDegrees);                                              // 基准水平角 0 + 修正 4 + 散布 3
        Assert.Equal(-30 + -4 + 0.0, b.LaunchPitchDegrees);                                   // 基准俯仰 −30 + 修正 −4 + 散布 0
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AimingDrawsNoRandomNumbersOfItsOwnSoTheScatterSequenceIsExactlyTwoDrawsPerShot(bool withTarget)
    {
        // 子弹打不到的目标(深度 125)或没有目标;同样的按键与同样的抽签源:整条链抽的次数与上界只来自散布本身——每发先抽方位角(上界 360)、再抽偏角(上界 = 累积表[半直径] + 1),
        // 共四发八次,上界序列由每颗子弹自己的 .ptl 散布直径推出,与有没有瞄准、瞄准选了哪个姿势无关
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, withTarget ? new[] { 450 } : Array.Empty<int>());
        if (withTarget)
        {
            GunnerAimKit.Place(s.Monsters[0], 450, 125, 0);
        }
        var draws = ScatterDraws.Cycle(45, 100);
        s.ScatterRandom = draws.Next;
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(110);

        Assert.Equal(4, rig.Fired.Count);
        int[] expected = rig.Fired.SelectMany(f => new[] { GunnerScatter.AzimuthCount, GunnerScatter.Cumulative(f.Shot.Template.ScatterDiameterDegrees / 2) + 1 }).ToArray();
        Assert.Equal(expected, draws.Bounds.ToArray());
        Assert.Equal(withTarget ? GroundStance.Down : GroundStance.Up, StanceOf(rig.Fired[0].Shot, 0));          // 前提:有目标时瞄准确实改了姿势
    }

    [Fact]
    public void WhenTheBulletListIsFullTheSelectionStillHappensButNothingFiresDrawsOrCallsBack()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 450);
        GunnerAimKit.Place(s.Monsters[0], 450, 125, 0);
        var data = new GameData(new PvfScriptSource(w.Assets.Pvf));
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(w.Assets, data, GunShots.JumpPtl(4), new HeroStrikeInfo(-9, 0, false));
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 100, 50, false)));
        }
        var strict = new ScatterDraws();
        s.ScatterRandom = strict.Next;
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(25);

        Assert.Equal(new[] { 19 }, rig.Spy.Selections.Select(c => c.Step).ToArray());          // 选姿势照走(在主角一侧)
        Assert.Empty(rig.Fired);                                                               // 第 23 步放行时子弹已满:不开枪
        Assert.Empty(rig.Spy.GroundFires);                                                     // 不回调
        Assert.Equal(0, strict.Calls);                                                         // 不抽
        Assert.Equal((4, -4), (rig.Trace[23].ReleaseYaw, rig.Trace[23].ReleasePitch));         // 放行快照仍然记下了
    }

    [Fact]
    public void TheAfterFireCallbackIsStillCalledOncePerShotThatFires()
    {
        RoomCombatSession s = Build(2, 0, (500, 125, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(110);

        Assert.Equal(4, rig.Spy.GroundFires.Count);
        Assert.Equal(rig.Fired.Select(f => f.Shot).ToArray(), rig.Spy.GroundFires.Select(f => f.Shot).ToArray());
        Assert.Equal(new[] { 3, -1 }, new[] { rig.Spy.GroundFires[0].Release.PitchCorrection, rig.Spy.GroundFires[3].Release.PitchCorrection });
        Assert.Equal(new[] { false, false, false, true }, rig.Spy.GroundFires.Select(f => f.Release.IsFinisher).ToArray());
    }
}
