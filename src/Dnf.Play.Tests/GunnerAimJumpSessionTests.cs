using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接进跳射(M3b-2b)在战斗会话里的整条路径:放行(tA 到点)那一刻现算——没有姿势、没有"存",每一发各问一次俯仰修正与一次水平修正(<see cref="IAirShotAim"/>),
/// 查询点是这一发的实际出生点(放行那一刻主角位置 + 性别 × 手的枪口偏移),基准俯仰是这把枪的跳射 .ptl 的,距离上限"没有"(<see cref="GunnerAutoAim.NoBest"/>);
/// 找到最近的敌对活目标就把偏航与俯仰两个整数修正加进子弹的发射角,没找到是 (0, 0)。
/// <para>
/// 数据是合成的(<see cref="GunShotSpec.WithAimMonsters"/>):主角站在 (300, 100) 朝右、没有生命值;迷你怪物受击框顶 60、缺省 [width] 40 与 20(半宽 20、半深 10);
/// 每步 10 毫秒,第 0 步跳起、第 12 步起按住攻击键,第 0 把枪(男性)在第 25、35、45 步放行(右手、左手、右手),主角这时的高度是 74.6、91.8、96.2。
/// 男性右手出生点 = 主角 + (37, +4, +94)、左手 + (30, −4, +79)(朝左 x 取负);女性两手都是 + (38, 0, +67)。五把枪的跳射基准俯仰:0、−30、+30、−45、0。
/// 期望的 (偏航, 俯仰) 全是独立的 Python 参考模型(私有,不入库)按"锥形、修正量"的规则对着上面这些查询点逐个算出来的整数;
/// 每一行的查询点写在注释里(出生点 Z 取整后),换枪时放行的步号不同、主角的高度也不同,所以每把枪的查询点各不相同。
/// </para>
/// </summary>
public class GunnerAimJumpSessionTests : IDisposable
{
    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180.0;

    /// <summary>每个职业 × 手的枪口偏移(世界坐标差,朝右时):男性右手 (37, 4, 94)、左手 (30, −4, 79),女性两手 (38, 0, 67)。</summary>
    private static (double Dx, double Dy, double Dz) Offset(int job, int hand)
    {
        if (job == GunnerAimKit.FemaleJob)
        {
            return (38, 0, 67);
        }
        return hand == 1 ? (37, 4, 94) : (30, -4, 79);
    }

    /// <summary>跳起来一直走到放出至少 <paramref name="shots"/> 颗空中子弹(最多 150 步)。</summary>
    private static GunnerAimKit.JumpRig FireJump(RoomCombatSession s, bool left, int shots)
    {
        var rig = new GunnerAimKit.JumpRig(s, left);
        for (int i = 0; i < 150 && rig.Air.Count < shots; i++)
        {
            rig.Run(1);
        }
        Assert.True(rig.Air.Count >= shots, "150 步之内没有放出 " + shots + " 颗空中子弹");
        return rig;
    }

    /// <summary>第 <paramref name="release"/> 次放行(从 0 数)的两次询问:(俯仰口的值, 水平口的值),各恰好一次。</summary>
    private static (GunnerAimKit.AirQuery Pitch, GunnerAimKit.AirQuery Yaw) QueriesOf(GunnerAimKit.JumpRig rig, int release)
    {
        int number = rig.Spy.AirFires[release].Release.Number;                                // 放行信息里的"第几发"(按放行先后配)
        var mine = rig.Spy.AirQueries.Where(q => q.Number == number).ToList();
        Assert.Equal(2, mine.Count);
        return (Assert.Single(mine, q => q.IsPitch), Assert.Single(mine, q => !q.IsPitch));
    }

    // ------------------------------------------------------------------ 第一次放行:对表(独立参考模型)

    [Theory]
    // 职业、枪、朝向左、怪物清单(x,y,z;悬空高度 z)、期望第一次放行的 (偏航修正, 俯仰修正)。主角 (300, 100) 起跳;朝左的行怪物镜像到 x' = 600 − x。
    // ---- 男性、朝右、枪 0(跳射基准俯仰 0):第一发右手,放行时主角高 74.6,查询点 (337, 104, 168)
    [InlineData(2, 0, false, "390,105,130", 3, 2)]
    [InlineData(2, 0, false, "450,105,130", 1, 1)]
    [InlineData(2, 0, false, "460,105,120", 1, -3)]
    [InlineData(2, 0, false, "550,100,140", -3, 3)]                    // 偏航负(目标更浅)、俯仰正(目标更高)
    [InlineData(2, 0, false, "450,100,0", 0, 0)]                       // 地上的矮怪在基准俯仰 0 的锥之下:没有目标 → (0, 0)
    [InlineData(2, 0, false, "880,100,130", 0, 0)]                     // 超出射程:没有目标
    [InlineData(2, 0, false, "", 0, 0)]                                // 房里没有怪物
    // ---- 枪 1(基准俯仰 −30):第一发放行时主角高 101.4,查询点 (337, 104, 195)
    [InlineData(2, 1, false, "390,105,120", 3, -3)]
    [InlineData(2, 1, false, "400,105,120", 3, 1)]
    [InlineData(2, 1, false, "420,105,110", 2, 2)]
    [InlineData(2, 1, false, "420,105,100", 2, -3)]
    // ---- 枪 2(基准俯仰 +30):主角高 87.9,查询点 (337, 104, 181)
    [InlineData(2, 2, false, "390,105,170", 3, -2)]
    [InlineData(2, 2, false, "430,105,200", 2, 2)]
    [InlineData(2, 2, false, "460,105,210", 1, -1)]
    // ---- 枪 3(基准俯仰 −45):主角高 63.3,查询点 (337, 104, 157);地上的矮怪就在锥里
    [InlineData(2, 3, false, "390,105,60", 3, -2)]
    [InlineData(2, 3, false, "400,105,60", 3, 3)]
    [InlineData(2, 3, false, "410,105,50", 2, 3)]
    // ---- 枪 4(基准俯仰 0,速度最慢):主角高 59.2,查询点 (337, 104, 153)
    [InlineData(2, 4, false, "390,105,110", 3, -3)]
    [InlineData(2, 4, false, "440,105,120", 1, 3)]
    // ---- 女性、朝右:枪口偏移 (38, 0, 67),y 不错开(目标 y = 100 时偏航恒为 0)
    [InlineData(5, 0, false, "450,102,90", 3, 0)]                      // 枪 0:主角高 63.3,查询点 (338, 100, 130)
    [InlineData(5, 0, false, "450,98,90", -3, 0)]
    [InlineData(5, 0, false, "490,100,100", 0, 3)]
    [InlineData(5, 0, false, "490,100,80", 0, -3)]
    [InlineData(5, 1, false, "380,100,90", 0, -2)]                     // 枪 1:主角高 90.9,查询点 (338, 100, 157)
    [InlineData(5, 1, false, "390,100,90", 0, 3)]
    [InlineData(5, 1, false, "420,100,70", 0, 1)]
    [InlineData(5, 3, false, "410,100,0", 0, -3)]                      // 枪 3:主角高 55.0,查询点 (338, 100, 122)
    [InlineData(5, 3, false, "360,100,0", 0, -4)]
    // ---- 朝左(起跳那一步按 ← 转身):目标镜像到主角左边,结果与朝右同形(偏航与俯仰不随朝向翻号);出生点 x 取负的偏移
    [InlineData(2, 0, true, "210,105,130", 3, 2)]                      // 男性枪 0:查询点 (263, 104, 168)
    [InlineData(2, 0, true, "150,105,130", 1, 1)]
    [InlineData(2, 0, true, "50,100,140", -3, 3)]
    [InlineData(2, 1, true, "210,105,120", 3, -3)]                     // 男性枪 1:查询点 (263, 104, 195)
    [InlineData(2, 1, true, "180,105,110", 2, 2)]
    [InlineData(5, 0, true, "150,102,90", 3, 0)]                       // 女性枪 0:查询点 (262, 100, 130)
    [InlineData(5, 3, true, "190,100,0", 0, -3)]                       // 女性枪 3:查询点 (262, 100, 122)
    public void TheFirstReleaseIsAimedFromItsActualSpawnPointAndTheCorrectionsGoIntoTheBullet(int job, int gun, bool left, string monsters, int yaw, int pitch)
    {
        RoomCombatSession s = _worlds.Build(job, gun, monsters);

        GunnerAimKit.JumpRig rig = FireJump(s, left, 1);

        Assert.Equal(left, s.Hero.FacingLeft);
        (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, 0);
        Assert.Equal((double)pitch, pitchQuery.Value);
        Assert.Equal((double)yaw, yawQuery.Value);
        HeroProjectile b = rig.Air[0].Shot;
        Assert.Equal((double)pitch, b.PitchCorrectionDegrees);
        Assert.Equal((double)yaw, b.YawCorrectionDegrees);
        Assert.Equal(GunShots.PitchDegrees[gun] + pitch, b.LaunchPitchDegrees);                // 最终俯仰 = 跳射 .ptl 的基准俯仰 + 修正(没有散布)
        Assert.Equal((double)yaw, b.YawDegrees);                                              // .ptl 没有水平角:最终偏航 = 修正
        Assert.Equal(1, rig.Spy.AirFires[0].Release.Hand);                                     // 第一发是右手
    }

    // ------------------------------------------------------------------ 查询点就是这一发的实际出生点(不是主角中心)

    [Theory]
    // 职业、枪、朝向左、这把枪一次跳跃放出的空中子弹数(男性手炮一类的枪 0 是 3 发、枪 1 是 2 发、枪 3 只有 1 发):逐发验出生点 = 主角位置 + 手的枪口偏移(男性右手、左手交替;女性两手同偏移)
    [InlineData(2, 0, false, 3)]
    [InlineData(2, 1, false, 2)]
    [InlineData(2, 2, false, 3)]
    [InlineData(2, 0, true, 3)]
    [InlineData(5, 0, false, 3)]
    [InlineData(5, 1, false, 2)]
    [InlineData(5, 0, true, 3)]
    [InlineData(5, 3, true, 1)]
    public void TheQueryPointIsTheShotsOwnSpawnPointNotTheHeroCenterAndEachShotIsAskedOncePerCorrection(int job, int gun, bool left, int shots)
    {
        RoomCombatSession s = _worlds.Build(job, gun, "");

        GunnerAimKit.JumpRig rig = FireJump(s, left, shots);

        Assert.Equal(rig.Air.Count, rig.Spy.AirFires.Count);
        Assert.Equal(rig.Air.Count, rig.Spy.AirQueries.Count(q => q.IsPitch));                // 每发恰好问一次俯仰、一次水平,不多问
        Assert.Equal(rig.Air.Count, rig.Spy.AirQueries.Count(q => !q.IsPitch));
        for (int i = 0; i < shots; i++)
        {
            (_, HeroProjectile b, double hx, double hy, double hz) = rig.Air[i];
            int hand = rig.Spy.AirFires[i].Release.Hand;
            Assert.Equal(i % 2 == 0 ? 1 : 2, hand);                                           // 手:右、左、右……
            (double dx, double dy, double dz) = Offset(job, hand);
            double sign = left ? -1.0 : 1.0;
            (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, i);
            foreach (GunnerAimKit.AirQuery q in new[] { pitchQuery, yawQuery })
            {
                Assert.Equal(hx + sign * dx, q.MuzzleX, 9);
                Assert.Equal(hy + dy, q.MuzzleY, 9);
                Assert.Equal(hz + dz, q.MuzzleZ, 9);
                Assert.Equal((hand, i + 1), (q.Hand, q.Number));
            }
            // 子弹的出生点与查询点是同一组数:现在的位置减去已经飞过的(年龄 × 速度;这几发没有命中、没有重力,匀速直线)
            double seconds = b.AgeMs / 1000.0;
            Assert.Equal(pitchQuery.MuzzleX, b.X - sign * b.HorizontalSpeed * seconds, 6);
            Assert.Equal(pitchQuery.MuzzleY, b.Y - b.DepthSpeed * seconds, 6);
            Assert.Equal(pitchQuery.MuzzleZ, b.Z - b.VerticalSpeed * seconds, 6);
        }
    }

    // ------------------------------------------------------------------ 每一发各用自己的出生点

    [Theory]
    // 职业、枪、怪物清单(深度偏移 ≥ 15:跳射的子弹框打不到,三次放行时都还活着)、期望三次放行各自的 (偏航, 俯仰):
    // 男性枪 0 的三个查询点是 (337, 104, 168)、(330, 96, 170)、(337, 104, 190),女性枪 0 的是 (338, 100, 130)、(338, 100, 146)、(338, 100, 152)
    [InlineData(2, 0, "450,125,130", "4,1;4,0;4,-4")]
    [InlineData(2, 0, "500,125,120", "4,-2;4,-3;4,-4")]
    [InlineData(2, 0, "450,75,130", "-4,1;-4,0;-4,-4")]
    [InlineData(5, 0, "450,120,110", "4,4;4,2;4,-1")]
    [InlineData(5, 0, "500,125,90", "4,0;4,-4;4,-4")]
    public void EachReleaseOfOneJumpIsAimedFromItsOwnSpawnPointSoTheCorrectionsDifferShotByShot(int job, int gun, string monsters, string expected)
    {
        RoomCombatSession s = _worlds.Build(job, gun, monsters);

        GunnerAimKit.JumpRig rig = FireJump(s, false, 3);

        string[] want = expected.Split(';');
        for (int i = 0; i < 3; i++)
        {
            int[] v = want[i].Split(',').Select(int.Parse).ToArray();
            (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, i);
            Assert.Equal(((double)v[0], (double)v[1]), (yawQuery.Value, pitchQuery.Value));
            Assert.Equal(((double)v[0], (double)v[1]), (rig.Air[i].Shot.YawCorrectionDegrees, rig.Air[i].Shot.PitchCorrectionDegrees));
        }
        Assert.True(s.Monsters.All(m => m.IsAlive));                                          // 前提:三次放行之前子弹没打死谁
    }

    // ------------------------------------------------------------------ 多个目标:最近的、跳过已死与不敌对的、平局取先

    [Theory]
    // 甲 (400, 105, 130) 乙 (450, 105, 130)(单独时男性枪 0 分别是 (3, 1) 与 (1, 1));甲的状态、乙的状态("" 活着敌对、dead、friendly)→ 期望第一次放行的 (偏航, 俯仰)
    [InlineData("", "", 3, 1)]                                         // 都合格:甲更近
    [InlineData("dead", "", 1, 1)]                                     // 甲死了:乙
    [InlineData("friendly", "", 1, 1)]                                 // 甲同队:乙
    [InlineData("", "dead", 3, 1)]
    [InlineData("", "friendly", 3, 1)]
    [InlineData("dead", "friendly", 0, 0)]                             // 都不合格:(0, 0)
    [InlineData("friendly", "dead", 0, 0)]
    public void TheNearestLivingHostileTargetWinsForTheJumpShotToo(string stateA, string stateB, int yaw, int pitch)
    {
        RoomCombatSession s = _worlds.Build(2, 0, "400,105,130;450,105,130");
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

        GunnerAimKit.JumpRig rig = FireJump(s, false, 1);

        (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, 0);
        Assert.Equal(((double)yaw, (double)pitch), (yawQuery.Value, pitchQuery.Value));
    }

    [Theory]
    // 并列(两只离出生点一样远)取表里先出现的:(450, 105, 130) 单独是 (1, 1)、(450, 95, 130) 单独是 (−4, 1)
    [InlineData("450,105,130;450,95,130", 1, 1)]
    [InlineData("450,95,130;450,105,130", -4, 1)]
    [InlineData("450,105,130;400,105,130", 3, 1)]                      // 远的先出现也不占便宜:最近的赢
    public void TiesGoToTheFirstInTheMonsterListAndTheNearerAlwaysWins(string monsters, int yaw, int pitch)
    {
        RoomCombatSession s = _worlds.Build(2, 0, monsters);

        GunnerAimKit.JumpRig rig = FireJump(s, false, 1);

        (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, 0);
        Assert.Equal(((double)yaw, (double)pitch), (yawQuery.Value, pitchQuery.Value));
    }

    // ------------------------------------------------------------------ 放行时现算:没有姿势、不存

    [Fact]
    public void TheCorrectionsAreComputedAtReleaseSoAMonsterThatTurnsHostileAfterTheAttackKeyIsPressedIsStillAimedAt()
    {
        // 怪物 (390, 105, 130) 起先与主角同队;第 12 步按下攻击键,第 20 步才改成敌对,第 25 步放行:放行时它是敌对的,修正是 (3, 2)(攻击键按下时没有目标,所以没有"选了就存"这回事)
        RoomCombatSession s = _worlds.Build(2, 0, "390,105,130");
        s.Monsters[0].SetActTeam(0);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(40, i =>
        {
            if (i == 20)
            {
                s.Monsters[0].SetActTeam(100);
            }
        });

        (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, 0);
        Assert.Equal(25, rig.Air[0].Step);
        Assert.Equal((3.0, 2.0), (yawQuery.Value, pitchQuery.Value));
    }

    [Fact]
    public void AMonsterKilledAfterTheAttackKeyIsPressedButBeforeTheReleaseIsNotAimedAt()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "390,105,130");
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(40, i =>
        {
            if (i == 20)
            {
                s.Monsters[0].ActSelf.SetHp(0);
            }
        });

        (GunnerAimKit.AirQuery pitchQuery, GunnerAimKit.AirQuery yawQuery) = QueriesOf(rig, 0);
        Assert.Equal(25, rig.Air[0].Step);
        Assert.Equal((0.0, 0.0), (yawQuery.Value, pitchQuery.Value));
    }

    [Fact]
    public void AMonsterThatTheFirstBulletKilledIsNotAimedAtByTheLaterReleases()
    {
        // 怪物 (450, 105, 130)(男性枪 0 的三个查询点单独各自的修正是 (1, 1)、(4, 0)、(1, −4)):第一发(第 25 步放行,速度 1000)约第 31 步飞到它身上打死它,
        // 第二发(第 35 步)与第三发(第 45 步)放行时它已经死了:都是 (0, 0)
        RoomCombatSession s = _worlds.Build(2, 0, "450,105,130");

        GunnerAimKit.JumpRig rig = FireJump(s, false, 3);

        Assert.Equal(new[] { 25, 35, 45 }, rig.Air.Take(3).Select(a => a.Step).ToArray());
        Assert.Equal(new[] { (1.0, 1.0), (0.0, 0.0), (0.0, 0.0) },
            Enumerable.Range(0, 3).Select(i => (QueriesOf(rig, i).Yaw.Value, QueriesOf(rig, i).Pitch.Value)).ToArray());
        Assert.False(s.Monsters[0].IsAlive);
        Assert.Equal(1, s.HeroShotHits);                                                      // 前提:是第一发打死的(第二发放行时已经没有目标)
    }

    // ------------------------------------------------------------------ 散布、随机序列、开火后回调、子弹满

    [Theory]
    // 跳射 .ptl 直径 9(男性枪 0;半径上限 4,偏角抽签上界 173):方位角抽 0 → 偏移 (+4, 0)、抽 90 → (0, +4);偏角抽 172 = 累积表[4] 得 4。
    // 目标 (390, 105, 130) 的修正是 (3, 2):最终偏航 = 0 + 3 + 散布偏航、最终俯仰 = 0 + 2 + 散布俯仰
    [InlineData(0, 7.0, 2.0)]
    [InlineData(90, 3.0, 6.0)]
    public void TheFinalJumpAngleIsTheTemplateAnglePlusTheCorrectionPlusTheScatter(int azimuth, double finalYaw, double finalPitch)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 390);
        GunnerAimKit.Place(s.Monsters[0], 390, 105, 130);
        var draws = ScatterDraws.Cycle(azimuth, 172);
        s.ScatterRandom = draws.Next;

        GunnerAimKit.JumpRig rig = FireJump(s, false, 1);

        HeroProjectile b = rig.Air[0].Shot;
        Assert.Equal((3.0, 2.0), (b.YawCorrectionDegrees, b.PitchCorrectionDegrees));
        Assert.Equal((finalYaw, finalPitch), (b.YawDegrees, b.LaunchPitchDegrees));
        Assert.Equal(new[] { 360, 173 }, draws.Bounds.Take(2).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AimingDrawsNoRandomNumbersOfItsOwnSoTheJumpScatterIsExactlyTwoDrawsPerShot(bool withTarget)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, withTarget ? new[] { 450 } : Array.Empty<int>());
        if (withTarget)
        {
            GunnerAimKit.Place(s.Monsters[0], 450, 125, 130);                                 // 子弹打不到(深度偏移 21),三次放行时都在
        }
        var draws = ScatterDraws.Cycle(45, 100);
        s.ScatterRandom = draws.Next;

        GunnerAimKit.JumpRig rig = FireJump(s, false, 3);

        int shots = rig.Air.Count;
        int[] expected = rig.Air.SelectMany(a => new[] { GunnerScatter.AzimuthCount, GunnerScatter.Cumulative(a.Shot.Template.ScatterDiameterDegrees / 2) + 1 }).ToArray();
        Assert.Equal(expected, draws.Bounds.Take(2 * shots).ToArray());
        Assert.Equal(withTarget ? 4.0 : 0.0, rig.Air[0].Shot.YawCorrectionDegrees);            // 前提:有目标时瞄准确实生效了
    }

    [Fact]
    public void TheAfterFireCallbackIsCalledOncePerShotThatFiresWithItsReleaseInfo()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "450,125,130");

        GunnerAimKit.JumpRig rig = FireJump(s, false, 3);

        Assert.Equal(rig.Air.Select(a => a.Shot).ToArray(), rig.Spy.AirFires.Take(3).Select(f => f.Shot).ToArray());
        Assert.Equal(new[] { (1, 1), (2, 2), (1, 3) }, rig.Spy.AirFires.Take(3).Select(f => (f.Release.Hand, f.Release.Number)).ToArray());
        Assert.All(rig.Spy.AirFires.Take(3), f => Assert.Equal(0, f.Release.Gun));
    }

    [Fact]
    public void WhenTheBulletListIsFullNothingFiresAndTheAfterFireCallbackIsNotCalled()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "390,105,130");
        var data = new GameData(new PvfScriptSource(_worlds.World(2).Assets.Pvf));
        HeroProjectileTemplate far = HeroProjectileTemplate.Load(_worlds.World(2).Assets, data, GunShots.JumpPtl(4), new HeroStrikeInfo(-9, 0, false));
        for (int i = 0; i < RoomCombatSession.MaxHeroShots; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(far, 4, 1000 + i, 500, 50, false)));
        }
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(30);

        Assert.Empty(rig.Air);
        Assert.Empty(rig.Spy.AirFires);
        Assert.Equal(16, s.HeroShotsFired);
    }
}
