using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手的空中开枪序列在战斗会话里(G-2b):每一发放行的步号、每一发的枪口(性别 × 手)、发数上限与计数器、按键、攻速倍率、女性系数、落地打断、反冲。
/// 数据全是合成的(<see cref="GunShots"/> 的五把枪);期望的步号全是手算的字面数。
/// <para>
/// 手算的约定:每步 10 毫秒;第 0 步按跳跃键,第 12 步按攻击键(离地第 3 步)。第 0 把枪(男性,倍率 1.0)的底稿见 <see cref="AirShotSequenceTests"/>:第 12 步起手 100 毫秒、tA = 40、间隔 60 → 第 25、35、45 步放行。
/// 别的枪:起手时长 = 100 ÷ 起手速度(速度 = 挥击千分基数 ÷ 1000),放行在起手结束后再过 tA(开火延迟),第 k 发的 tB = tA + 间隔(从这一发的准备开始算),
/// 每个阶段结束时多出来的毫秒带进下一阶段,所以不是 10 的倍数的时长会让后面的步号错开半拍。
/// </para>
/// </summary>
public class HeroShotSequenceTests
{
    private const int AttackStep = 12;

    /// <summary>每把枪每一步(10 毫秒)水平与竖直方向飞的距离(同 <see cref="HeroShotSessionTests"/>:速度 1000 / 800 / 600 / 500 / 400,俯仰 0 / −30 / +30 / −45 / 0)。</summary>
    private static readonly double[] StepX = { 10, 6.928203230275509, 5.196152422706632, 3.5355339059327378, 4 };

    private static readonly double[] StepZ = { 0, -4, 3, -3.5355339059327378, 0 };

    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, params int[] monsterXs)
    {
        return w.CreateSession(weapon == null ? w.NewHero() : w.NewHeroWearing(weapon), false, monsterXs);
    }

    private static List<SoundCue> Cues(RoomCombatSession s)
    {
        var cues = new List<SoundCue>();
        s.DrainSounds(cues);
        return cues;
    }

    private static List<string> Log(RoomCombatSession s)
    {
        var log = new List<string>();
        s.DrainGunShotLog(log);
        return log;
    }

    /// <summary>一发枪放出的那一步的快照:步号、那颗新子弹(此刻年龄 10 毫秒,已飞了第一段)与主角的位置。</summary>
    private sealed class Fire
    {
        public int Step;
        public HeroProjectile Bullet;
        public double HeroX, HeroY, HeroZ;
        public double X, Y, Z;
        public double Age;
    }

    /// <summary>
    /// 走 <paramref name="steps"/> 步(每步 10 毫秒):第 0 步按跳跃键;<paramref name="attack"/> 给每一步攻击键是不是按下(边沿),
    /// <paramref name="before"/> 在每步开头调用(放按键电平、改主角等)。返回每一发放出的快照(一步最多一发)。
    /// </summary>
    private static List<Fire> Run(RoomCombatSession s, int steps, Func<int, bool> attack, Action<int> before = null)
    {
        var fires = new List<Fire>();
        for (int i = 0; i < steps; i++)
        {
            before?.Invoke(i);
            int fired = s.HeroShotsFired;
            s.Update(10, 0, 0, attack(i), i == 0);
            Assert.True(s.HeroShotsFired - fired <= 1, "一步里只会放出一发,第 " + i + " 步放了 " + (s.HeroShotsFired - fired));
            if (s.HeroShotsFired > fired)
            {
                HeroProjectile b = s.HeroShots[s.HeroShots.Count - 1];
                fires.Add(new Fire { Step = i, Bullet = b, HeroX = s.Hero.X, HeroY = s.Hero.Y, HeroZ = s.Hero.Z, X = b.X, Y = b.Y, Z = b.Z, Age = b.AgeMs });
            }
        }
        return fires;
    }

    /// <summary>从第 12 步起攻击键一直按下。</summary>
    private static bool Held(int step) => step >= AttackStep;

    private static void Idle(RoomCombatSession s, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
    }

    // ------------------------------------------------------------------ 每把枪的节奏与枪口

    public static IEnumerable<object[]> GunCadences()
    {
        // 枪 k:发数 / 开火延迟 / 间隔 / 挥击速度 / 收枪速度 → 手算的放行步号(攻击键从第 12 步起一直按着)
        // 0:3 / 40 / 60 / 1.0  / 1.0  起手 100 毫秒到第 21 步,准备 40:第 25 步;tB 100 毫秒:第 31 步再进准备,第 35、45 步
        // 1:2 / 30 / 50 / 0.5  / 0.5  起手 200 毫秒到第 31 步,准备 30:第 34 步;tB 80 毫秒(放行后 50):第 39 步,第 42 步
        // 2:3 / 50 / 70 / 0.8  / 0.8  起手 125 毫秒:第 24 步结束(多出 5 毫秒),准备再 45 毫秒:第 29 步(多 5),tB 120 毫秒:第 36 步(多 5)进准备,第 41 步,第 48 步,第 53 步
        // 3:1 / 60 / 80 / 2.0  / 0.4  起手 50 毫秒到第 16 步,准备 60:第 22 步;只有一发
        // 4:4 / 20 / 40 / 1.25 / 1.0  起手 80 毫秒到第 19 步,准备 20:第 21 步;tB 60 毫秒:第 25 步,第 27 步,第 31 步,第 33 步,第 37 步,第 39 步
        yield return new object[] { 0, new[] { 25, 35, 45 } };
        yield return new object[] { 1, new[] { 34, 42 } };
        yield return new object[] { 2, new[] { 29, 41, 53 } };
        yield return new object[] { 3, new[] { 22 } };
        yield return new object[] { 4, new[] { 21, 27, 33, 39 } };
    }

    [Theory]
    [MemberData(nameof(GunCadences))]
    public void EachGunReleasesItsShotsAtTheHandComputedStepsAndFromTheMaleMuzzles(int k, int[] steps)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);

        List<Fire> fires = Run(s, 120, Held);

        Assert.Equal(steps, fires.Select(f => f.Step).ToArray());
        Assert.Equal(steps.Length, GunShots.MaxShots[k]);                // 一跳放满资料表里的发数([1])
        for (int n = 0; n < fires.Count; n++)
        {
            Fire f = fires[n];
            bool right = n % 2 == 0;                                     // 第 1、3 发右手(相位 1),第 2、4 发左手(相位 2)
            double dx = right ? 37.0 : 30.0;                             // 男性:前移 30,右手再 + 7
            double dy = right ? 4.0 : -4.0;                              // 纵深:右手 +4,左手 −4
            double dz = right ? 94.0 : 79.0;                             // 高度:83,右手 + 7 + 4,左手 − 4
            Assert.Equal(k, f.Bullet.Gun);
            Assert.Equal(10.0, f.Age, 6);
            Assert.Equal(f.HeroX + dx + StepX[k], f.X, 6);
            Assert.Equal(f.HeroY + dy, f.Y, 6);
            Assert.Equal(f.HeroZ + dz + StepZ[k], f.Z, 6);
        }
    }

    [Fact]
    public void TheFirstGunsThreeBulletsComeOutOfTheRightLeftAndRightMuzzlesWithTheLiteralOffsets()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 120, Held);

        Assert.Equal(3, fires.Count);
        Assert.Equal(300.0, fires[0].HeroX, 6);                          // 这间房里主角站在走区外,反冲推不动他:x 一直是 300
        // 右手 (30 + 7, +4, 83 + 7 + 4) = (37, 4, 94),子弹出生后飞了第一段 10(速度 1000 × 0.01);左手 (30, −4, 83 − 4) = (30, −4, 79)
        Assert.Equal((347.0, 104.0), (fires[0].X, fires[0].Y));
        Assert.Equal(fires[0].HeroZ + 94.0, fires[0].Z, 6);
        Assert.Equal((340.0, 96.0), (fires[1].X, fires[1].Y));
        Assert.Equal(fires[1].HeroZ + 79.0, fires[1].Z, 6);
        Assert.Equal((347.0, 104.0), (fires[2].X, fires[2].Y));
        Assert.Equal(fires[2].HeroZ + 94.0, fires[2].Z, 6);
    }

    [Fact]
    public void TheFemaleGunnerHasHerOwnMuzzleAndHerCadenceFollowsTheTwoRateCoefficients()
    {
        // 女性(职业 5)、第 0 把枪、倍率 1.0:tA = 40 × 0.75 = 30、间隔 = 60 × 0.75 = 45;起手速度 = 1000 × 1.25 = 1.25 → 80 毫秒。
        // 第 12 步起手,80 毫秒到第 19 步(同一步进准备);准备 30:第 22 步放行;tB 75:第 27 步(多出 5)进下一发,准备再 25:第 30 步放行(多 5);
        // 第二发 tB:第 34 步进下一发,准备 30:第 37 步放行
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 5);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 120, Held);

        Assert.Equal(new[] { 22, 30, 37 }, fires.Select(f => f.Step).ToArray());
        foreach (Fire f in fires)
        {
            // 女性两只手一样:(38, 0, 67);速度 1000 的子弹出生后飞了第一段 10
            Assert.Equal(f.HeroX + 38 + 10, f.X, 6);
            Assert.Equal(f.HeroY, f.Y, 6);
            Assert.Equal(f.HeroZ + 67, f.Z, 6);
        }
    }

    [Fact]
    public void WithoutTheRatesFileTheFemaleKeepsTheMalesCadenceButNotTheMalesMuzzle()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithoutRatesFile, 5);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 120, Held);

        Assert.Equal(new[] { 25, 35, 45 }, fires.Select(f => f.Step).ToArray());       // 系数 1.0:与男性同拍
        foreach (Fire f in fires)
        {
            Assert.Equal(f.HeroX + 38 + 10, f.X, 6);
            Assert.Equal(f.HeroZ + 67, f.Z, 6);
        }
    }

    [Theory]
    [InlineData(2.0, new[] { 18, 23, 28 })]
    [InlineData(0.5, new[] { 39, 59, 79 })]
    public void TheAttackSpeedRateScalesTheWholeCadence(double rate, int[] steps)
    {
        // 倍率 2.0:tA = 40 ÷ 2 = 20、间隔 30、起手速度 2.0 → 50 毫秒:第 16 步进准备,第 18 步放行;tB 50 毫秒:第 21 步进下一发(整除),第 23 步;第 26 步,第 28 步。
        // 倍率 0.5:tA = 80、间隔 120、起手速度 0.5 → 200 毫秒:第 31 步进准备,第 39 步放行;tB 200 毫秒:第 51 步,第 59 步;第 71 步,第 79 步
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = rate;

        List<Fire> fires = Run(s, 120, Held);

        Assert.Equal(steps, fires.Select(f => f.Step).ToArray());
    }

    // ------------------------------------------------------------------ 按键

    [Fact]
    public void WithoutTheKeyTheHeroWaitsInTheFiringPoseAndALatePressFiresTheNextShot()
    {
        // 只在第 12 步按一下;第 31 步到 tB,没按键,停在右手的射击姿势;第 63 步又按一下:当步进下一发的准备,第 66 步放行(左手)
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var stages = new List<AirShotStage>();

        List<Fire> fires = Run(s, 120, i => i == AttackStep || i == 63, before: i =>
        {
            if (i == 50)
            {
                stages.Add(s.Hero.AirShotStage);                         // 第 50 步开头(第 49 步结束):在等
            }
        });

        Assert.Equal(new[] { 25, 66 }, fires.Select(f => f.Step).ToArray());
        Assert.Equal(new[] { AirShotStage.Waiting }, stages);
        Assert.Equal(347.0, fires[0].X, 6);                              // 右手
        Assert.Equal(340.0, fires[1].X, 6);                              // 左手
        Assert.Equal(96.0, fires[1].Y, 6);
        Assert.Equal(2, s.HeroShotsFired);                               // 第二发的 tB 在第 72 步,没有再按键:停下,落地后也没有第三发
    }

    [Fact]
    public void TheHostsAttackKeyLevelKeepsTheSequenceGoingLikeAPressOnEveryStep()
    {
        // 宿主每步把按键电平放进会话的 SkillsHeld;只在第 12 步有边沿,之后只有电平:与每步都按的结果一样
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 120, i => i == AttackStep, before: i => s.SkillsHeld = i > AttackStep ? SkillKeys.Attack | SkillKeys.D : SkillKeys.None);

        Assert.Equal(new[] { 25, 35, 45 }, fires.Select(f => f.Step).ToArray());
    }

    [Fact]
    public void AKeyLevelWithoutTheAttackBitDoesNotKeepTheSequenceGoing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 120, i => i == AttackStep, before: i => s.SkillsHeld = i > AttackStep ? SkillKeys.A | SkillKeys.S | SkillKeys.CommandSkill : SkillKeys.None);

        Assert.Equal(new[] { 25 }, fires.Select(f => f.Step).ToArray());
    }

    // ------------------------------------------------------------------ 计数器、落地、反冲

    [Fact]
    public void EachJumpFiresTheRowsShotCountAndTheCounterStartsOverAtTheNextTakeoff()
    {
        // 第 1 把枪每跳 2 发(放行在第 34、42 步);落地、站稳之后再跳一次,又是 2 发,不是 0 发也不是 4 发
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1]);

        List<Fire> first = Run(s, 140, i => i >= AttackStep && i < 60);       // 只在空中按着键(落地后接着按会变成地面普攻)
        Assert.Equal(new[] { 34, 42 }, first.Select(f => f.Step).ToArray());
        Assert.Equal(HeroMotion.Rest, s.Hero.Motion);                    // 前提:已经落地站稳
        List<Fire> second = Run(s, 140, i => i >= AttackStep && i < 60);

        Assert.Equal(new[] { 34, 42 }, second.Select(f => f.Step).ToArray());
        Assert.Equal(4, s.HeroShotsFired);
        Assert.Equal(2, s.Hero.AirShotCount);                            // 计数器是这一跳的:2,不是累计的 4
    }

    [Theory]
    [InlineData(70, 83)]            // 第 70 步按攻击键:第 83 步放行,主角还在空中
    [InlineData(80, 93)]            // 第 93 步放行:落地之前的最后几步
    [InlineData(82, -1)]            // 第 95 步该放行,主角在第 94 步已经落地:序列被打断,一发也没有
    [InlineData(85, -1)]
    public void LandingInterruptsTheSequenceBeforeTheReleaseIsDue(int attackAt, int releaseStep)
    {
        // 起跳初速度 574.4 像素/秒、重力 1350:腾空 0.851 秒 = 85.1 步,第 9 步离地,落地在第 94 步
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        List<Fire> fires = Run(s, 160, i => i == attackAt);

        Assert.Equal(releaseStep < 0 ? new int[0] : new[] { releaseStep }, fires.Select(f => f.Step).ToArray());
        Assert.Equal(HeroMotion.Rest, s.Hero.Motion);
        Assert.False(s.Hero.AirShotActive);
    }

    [Fact]
    public void BulletsAlreadyInTheAirKeepFlyingAfterTheHeroLands()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        HeroProjectile last = null;
        int landedAt = -1;

        List<Fire> fires = Run(s, 140, Held, before: i =>
        {
            if (landedAt < 0 && i > 60 && s.Hero.Z <= 0.0)
            {
                landedAt = i;                                            // 这一步开头主角已经在地上
                Assert.Contains(last, s.HeroShots);                      // 第三发(第 45 步放行,寿命 500 毫秒)还在飞
                Assert.False(last.Finished);
            }
            if (s.HeroShots.Count > 0)
            {
                last = s.HeroShots[s.HeroShots.Count - 1];
            }
        });

        Assert.Equal(3, fires.Count);
        Assert.True(landedAt > 60 && landedAt < 100, "落地的步号 " + landedAt);
        Assert.Empty(s.HeroShots);                                       // 最后都飞完了
        Assert.Equal(Enumerable.Repeat("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1", 3).ToList(), Log(s));
    }

    [Fact]
    public void TheKickPushesTheHeroBackAtTheImpulseTimesTheSpeedFactorUntilTheSequenceEnds()
    {
        // 第 0 把枪冲量 60,水平速度系数 2.0:反冲 = −60 × 2.0 = −120 像素/秒,每步 −1.2;第 25 步放行,第 26 到第 71 步共 46 步(第 71 步收枪播完)
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.Teleport(350, 50);                                        // 走区里(这间房默认出生点在走区外,推不动)
        s.Hero.SpeedFactorX = 2.0;
        var xs = new List<double>();
        var kicks = new List<double>();

        Run(s, 90, Held, before: i =>
        {
            xs.Add(s.Hero.X);                                            // 第 i 步开头的 x = 第 i − 1 步结束时的
            kicks.Add(s.Hero.AirShotKickSpeed);
        });

        Assert.Equal(350.0, xs[26], 6);                                  // 第 25 步结束时:放行那一步还没推
        Assert.Equal(-120.0, kicks[26]);
        Assert.Equal(350.0 - 1.2, xs[27], 6);
        Assert.Equal(350.0 - 1.2 * 25, xs[51], 6);
        Assert.Equal(350.0 - 1.2 * 46, xs[72], 6);                       // 第 71 步结束时
        Assert.Equal(350.0 - 1.2 * 46, xs[89], 6);                       // 之后一动不动
        Assert.Equal(0.0, kicks[73]);
    }

    // ------------------------------------------------------------------ 声音与日志

    [Fact]
    public void EachReleasePlaysTheFireSoundOnceAndEachBulletLogsOneLine()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var fireCues = new List<int>();

        Run(s, 160, Held, before: i =>
        {
            int count = Cues(s).Count(c => c.Key == GunShots.FireSoundA(0));
            for (int n = 0; n < count; n++)
            {
                fireCues.Add(i - 1);                                     // 声音是上一步放的
            }
        });

        Assert.Equal(new[] { 25, 35, 45 }, fireCues.ToArray());
        List<string> log = Log(s);
        Assert.Equal(3, log.Count);
        Assert.All(log, line => Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1", line));
        Assert.Empty(Log(s));                                            // 取走之后清空
    }

    // ------------------------------------------------------------------ 条件不满足

    /// <summary>每一步记下主角、命中统计与声音提示的一行(只用来逐步比较两个会话)。</summary>
    private static string Trace(RoomCombatSession s, int steps)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, i == AttackStep, i == 0);
            TownHero h = s.Hero;
            sb.Append(i).Append('|').Append(h.Motion).Append('|').Append(h.AttackKind).Append('|').Append(h.X.ToString("R")).Append('|').Append(h.Z.ToString("R"))
                .Append('|').Append(h.AttackMotionFile).Append('|').Append(h.CurrentFrame).Append('|').Append(s.Hits).Append('|').Append(s.HeroShotsFired)
                .Append('|').Append(string.Join(",", Cues(s).Select(c => c.Kind + ":" + c.Key))).Append('\n');
        }
        return sb.ToString();
    }

    [Fact]
    public void WithoutTheFourAirMotionsTheGunDoesNotShootAndTheAirAttackIsTheSameAsWithoutAGunTable()
    {
        using var noMotions = new GunnerLookWorld(GunShotSpec.WithoutAirMotions, 2);
        using var noTable = new GunnerLookWorld(GunShotSpec.WithoutEtcFile, 2);
        RoomCombatSession a = Gunner(noMotions, noMotions.Fx.ShotGuns[0]);
        RoomCombatSession b = Gunner(noTable, noTable.Fx.ShotGuns[0]);

        string traceA = Trace(a, 120);
        string traceB = Trace(b, 120);

        Assert.Equal(traceB, traceA);
        Assert.Contains("|JumpAttack|", traceA);                        // 空中攻击确实出过手
        Assert.DoesNotContain("gs_fire_", traceA);
        Assert.Equal(0, a.HeroShotsFired);
        Assert.Empty(a.HeroShots);
        Assert.Empty(Log(a));
    }
}
