using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check shoot</c>(G-2、G-2b)里与数据来源无关的探测函数:<see cref="GunnerShoot.Fly"/>(空房间里起跳、按着攻击键开完一串枪、飞到消失)、
/// <see cref="GunnerShoot.ShootAtMonster"/>(怪物在前方时开枪)、<see cref="GunnerShoot.CheckSequence"/>(把观察与节奏方案对一遍)与 <see cref="GunnerShoot.WornGunKind"/>,
/// 拿合成的枪手世界(五把标准枪,速度 1000 / 800 / 600 / 500 / 400、俯仰 0 / −30 / +30 / −45 / 0、寿命 500 / 400 / 600 / 700 / 800,发数 3 / 2 / 3 / 1 / 4)跑,
/// 保证这个命令的判据本身站得住:该过的过、该报的报(换一把枪的配方比位移会报不一致,没武器会报没开枪,方案与观察对不上会逐项报)。
/// 真数据那一面(挑武器、造会话、挑怪物)只能在本机跑,见 G-2、G-2b 的报告。
/// </summary>
public class GunnerShootCheckTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static HeroProjectileTemplate TemplateAt(GunnerLookWorld w, string ptl)
    {
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), ptl, Fallback);
        Assert.NotNull(t);
        return t;
    }

    private static HeroProjectileTemplate TemplateOf(GunnerLookWorld w, int k) => TemplateAt(w, GunShots.JumpPtl(k));

    /// <summary>主角穿着 <paramref name="weapon"/>(null 是什么也不穿)、站在 (300, 100) 朝右、没有生命值的联网副本会话;怪物站在 <paramref name="monsterXs"/>。</summary>
    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, params int[] monsterXs)
    {
        return w.CreateSession(weapon == null ? w.NewHero() : w.NewHeroWearing(weapon), false, monsterXs);
    }

    private static string LogLine(int job, int gun, int hit) => "DNF_ONLINE stage=dungeon event=gunshot job=" + job + " gun=" + gun + " hit=" + hit + " air=1";     // M3a:行尾多了 air 字段,空中序列的子弹都是 air=1

    /// <summary>
    /// 独立于 <see cref="GunnerShoot.Fly"/> 的落地步:同样的起跳、同样的按键(离地后一直按到落地),自己数到主角第一次回到地面的那一步(按下攻击键的那一步是第 0 步)。
    /// 一次起跳里主角被每一发的冲量推着,落地的步数随开枪的数与时刻而变,所以每个会话都要自己跑一遍来取。
    /// </summary>
    private static int LandingOracle(RoomCombatSession s, int wait = 0)
    {
        TownHero hero = s.Hero;
        s.Update(10, 0, 0, false, true);
        while (hero.Z <= 0)
        {
            s.Update(10, 0, 0, false, false);
        }
        for (int i = 0; i < wait && hero.Z > 0; i++)
        {
            s.Update(10, 0, 0, false, false);                          // 离地后先空等 wait 步再开始按攻击键(ShootAtMonster 的 wait)
        }
        for (int step = 0; step < 1000; step++)
        {
            s.Update(10, 0, 0, hero.Z > 0, false);
            if (hero.Z <= 0)
            {
                return step;
            }
        }
        return -1;
    }

    // ------------------------------------------------------------------ WornGunKind

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheWornGunKindIsTheWeaponsSubType(int k)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        Assert.Equal(k, GunnerShoot.WornGunKind(Gunner(w, w.Fx.ShotGuns[k]).Hero));
    }

    [Fact]
    public void WithoutAWeaponTheWornGunKindIsMinusOne()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        Assert.Equal(-1, GunnerShoot.WornGunKind(Gunner(w, null).Hero));
    }

    // ------------------------------------------------------------------ Fly:空房间里飞一次

    // 每把枪每一发放行的步号(按下攻击键那一步是第 0 步),手算:起手 = 100 ÷ (挥击基数 ÷ 1000)(女性再乘拔枪系数 1.25),T(j) = 起手 + tA + (j − 1) × tB,步号 = ceil(T ÷ 10) − 1;
    // 男 0 号:起手 100、tA 40、tB 100 → T = 140 / 240 / 340;1 号:200、30、80 → 230 / 310;2 号:125、50、120 → 175 / 295 / 415;3 号:50、60、140 → 110;4 号:80、20、60 → 100 / 160 / 220 / 280;
    // 女 0 号:起手 80、tA 30、tB 75 → 110 / 185 / 260;3 号:起手 40、tA 45、tB 105 → 85。
    [Theory]
    [InlineData(0, 2, new[] { 13, 23, 33 })]
    [InlineData(1, 2, new[] { 22, 30 })]
    [InlineData(2, 2, new[] { 17, 29, 41 })]
    [InlineData(3, 2, new[] { 10 })]
    [InlineData(4, 2, new[] { 9, 15, 21, 27 })]
    [InlineData(0, 5, new[] { 10, 18, 25 })]
    [InlineData(3, 5, new[] { 8 })]
    public void AFlightOverAnEmptyRoomFiresTheRowsShotsFliesAsTheRecipeSaysAndVanishesCleanly(int k, int job, int[] steps)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);
        int landing = LandingOracle(Gunner(w, w.Fx.ShotGuns[k]));

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, k));

        Assert.True(r.Airborne);
        Assert.True(r.Fired);
        Assert.True(r.Consistent);
        Assert.Equal(0, r.FirstMismatchStep);
        Assert.True(r.Vanished);
        Assert.False(r.Hit);
        Assert.Equal(steps.Length, r.Shots);                                        // 一直按着攻击键:开满发数上限(都在落地之前放得出)
        Assert.Equal(steps, r.Releases.Select(x => x.Step));
        Assert.Equal(Enumerable.Range(1, steps.Length), r.Releases.Select(x => x.Number));
        Assert.Equal(Enumerable.Range(0, steps.Length).Select(i => i % 2 == 0 ? 1 : 2), r.Releases.Select(x => x.Hand));      // 右、左、右……
        Assert.Equal("寿命", r.Cause);                                               // 第一发:五把标准枪的子弹都不在寿命内落地
        Assert.Equal(GunShots.LifeMs[k], r.EndAgeMs);                               // 寿命到了的那一步消失:放行那一步 10 毫秒,每步加 10
        Assert.Equal(GunShots.LifeMs[k] / 10, r.Steps);
        Assert.Equal(Enumerable.Repeat(LogLine(job, k, 0), steps.Length), r.Log);   // 每颗一行"没打中"
        Assert.Empty(s.HeroShots);
        Assert.True(r.ReachedHolster);                                              // 发数放完、落地之前进了收枪
        Assert.Equal(landing, r.LandingStep);
        Assert.True(r.LandingStep > steps[^1]);
    }

    [Theory]
    [InlineData(0.75)]
    [InlineData(1.2)]
    [InlineData(0.3)]
    public void TheOpeningLengthInTheFlightReportIsTheExactAnimationLengthWhateverTheRate(double rate)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = rate;                              // 100 ÷ 倍率不是整数:墙钟时长向上取整后再乘回倍率还原不回 100

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Fired);
        Assert.Equal(rate, r.AttackRate);
        Assert.NotEqual((double)GunShots.OpeningAniMs, Math.Ceiling(GunShots.OpeningAniMs / rate) * rate, 6);      // 前提:旧的"向上取整再乘回"确实还原不准
        Assert.Equal((double)GunShots.OpeningAniMs, r.OpeningBaseMs, 9);
    }

    [Fact]
    public void TheFlightReportCarriesTheHeroesRateGravityAndSpeedFactor()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        s.Hero.AttackAnimationRate = 2.0;                               // 动画快一倍:空中攻击自己的动画 100 毫秒播成 50 毫秒

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Fired);
        Assert.Equal(2.0, r.AttackRate);
        Assert.Equal(GunShots.OpeningAniMs, r.OpeningBaseMs, 6);        // 还原成原速的总长:50 毫秒 × 2
        Assert.Equal(s.Hero.JumpGravity, r.Gravity);
        Assert.Equal(s.Hero.SpeedFactorX, r.SpeedFactorX);
        Assert.False(r.FacingLeft);
        Assert.Equal(3, r.Shots);
        // 起手 100 ÷ (1000 × 2 ÷ 1000) = 50,tA = 40 × 0.5 = 20,tB = 20 + 60 × 0.5 = 50:T = 70 / 120 / 170 → 步号 6 / 11 / 16
        Assert.Equal(new[] { 6, 11, 16 }, r.Releases.Select(x => x.Step));
    }

    [Fact]
    public void AStationaryGunsFlightHasNoDisplacementAndExpiresWithItsLifetime()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary);
        HeroProjectileTemplate template = TemplateAt(w, GunShots.StationaryPtl);
        Assert.Equal(0, template.Speed);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, template);

        Assert.True(r.Fired);
        Assert.True(r.Consistent);                                      // 每一步位移都是 0
        Assert.True(r.Vanished);
        Assert.Equal("寿命", r.Cause);
        Assert.Equal(GunShots.StationaryLifeMs, r.EndAgeMs);
        Assert.Equal(3, r.Shots);                                       // 行的节奏与第 0 把一样:发数 3
        Assert.Equal(new[] { 13, 23, 33 }, r.Releases.Select(x => x.Step));
        Assert.Equal(Enumerable.Repeat(LogLine(2, GunShots.StationarySubType, 0), 3), r.Log);
    }

    [Fact]
    public void ASteepBulletThatReachesTheGroundBeforeItsLifetimeEndsByLanding()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunSteep);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateAt(w, GunShots.SteepPtl));

        Assert.True(r.Fired);
        Assert.True(r.Consistent);
        Assert.True(r.Vanished);
        Assert.False(r.Hit);
        Assert.Equal("落地", r.Cause);
        // 第一发出生时(已飞了第一段)高 BulletZ,每步降 500 × sin 45° ÷ 100 像素:第 n 步落到 0 以下,年龄 = 10 × (1 + n)
        double drop = GunShots.SteepSpeed * Math.Sin(45.0 * Math.PI / 180.0) * 10 / 1000.0;
        double expectedAge = 10 + 10 * Math.Ceiling(r.Releases[0].BulletZ / drop);
        Assert.Equal(expectedAge, r.EndAgeMs, 6);
        Assert.InRange(r.EndAgeMs, 100, GunShots.SteepLifeMs - 10);     // 比寿命早得多
        Assert.Equal(3, r.Shots);
        Assert.Equal(Enumerable.Repeat(LogLine(2, GunShots.SteepSubType, 0), 3), r.Log);    // 落地消失不是命中
    }

    [Fact]
    public void FacingLeftTheMirroredFlightIsStillConsistent()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[3]);
        for (int i = 0; i < 5; i++)
        {
            s.Update(10, -1, 0);
        }
        s.Update(10, 0, 0);
        Assert.True(s.Hero.FacingLeft);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 3));

        Assert.True(r.Fired);
        Assert.True(r.Consistent);
        Assert.True(r.Vanished);
        Assert.True(r.FacingLeft);
        Assert.Equal(1, r.Shots);                                       // 3 号枪的发数上限 1
        Assert.Equal(new[] { LogLine(2, 3, 0) }, r.Log);
        GunnerShoot.ReleaseReport rel = Assert.Single(r.Releases);
        // 男性右手:枪口在主角前方 30 + 7 = 37(朝左取负),深度 +4,高 83 + 7 + 4 = 94;速度 500、俯仰 −45°:第一段飞 5 × cos 45° 向左、5 × sin 45° 向下
        double segment = 500 * Math.Cos(45.0 * Math.PI / 180.0) * 10 / 1000.0;
        Assert.Equal(rel.HeroX - 37 - segment, rel.BulletX, 6);
        Assert.Equal(rel.HeroY + 4, rel.BulletY, 6);
        Assert.Equal(rel.HeroZ + 94 - segment, rel.BulletZ, 6);
        Assert.Equal(150 * s.Hero.SpeedFactorX, rel.Kick, 6);           // 朝左:反冲向右(正)
    }

    [Fact]
    public void AnotherGunsRecipeDoesNotMatchTheFlightAndIsReportedFromTheSecondStep()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);              // 平飞的那把枪,拿 −30° 那把的配方去比:竖直方向每步差 4 像素

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 1));

        Assert.True(r.Fired);
        Assert.False(r.Consistent);
        Assert.Equal(2, r.FirstMismatchStep);                           // 子弹自己的第 2 步(第 1 步是出生,没有上一步可比)
        Assert.Equal(3, r.Shots);                                       // 位移不一致不影响别的项照常观察
        Assert.Equal(3, r.Releases.Count);
        Assert.True(r.Vanished);
    }

    [Fact]
    public void WithoutAWeaponTheFlightReportsNoShotAndNoLog()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, null);
        int landing = LandingOracle(Gunner(w, null));

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Airborne);
        Assert.False(r.Fired);
        Assert.Equal(0, r.Shots);
        Assert.Empty(r.Releases);
        Assert.False(r.ReachedHolster);
        Assert.False(r.Vanished);
        Assert.Null(r.Cause);
        Assert.Empty(r.Log);
        Assert.Equal(0, s.HeroShotsFired);
        Assert.Equal(landing, r.LandingStep);                           // 没有开枪的普通起跳也落了地
        Assert.True(r.LandingStep > 0);
    }

    [Fact]
    public void ASwordmanProfileWearingAGunReportsNoShot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 0);      // 职业 0(鬼剑士)的档案:发射条件里的"枪手"不成立
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Airborne);
        Assert.False(r.Fired);
        Assert.Equal(0, r.Shots);
        Assert.Empty(r.Releases);
        Assert.Empty(r.Log);
    }

    // ------------------------------------------------------------------ ShootAtMonster:怪物在前方

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void ABulletAtAMonsterAheadHurtsItOnceShowsANumberAndVanishesInTheSameStep(int wait)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1], 360);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, wait);

        Assert.True(r.Airborne);
        Assert.True(r.Fired);
        Assert.True(r.Hit);
        Assert.True(r.Hurt);
        Assert.InRange(r.Damage, 1, 100);
        Assert.True(r.Popup);
        Assert.True(r.Gone);
        Assert.True(r.Once);
        Assert.Equal(2, r.Shots);                                       // 1 号枪的发数上限 2:第一颗打死了怪物(死了的受击框是空的),第二颗飞过去没有目标
        Assert.Equal(1, r.ShotHits);
        Assert.Equal(new[] { LogLine(2, 1, 1), LogLine(2, 1, 0) }, r.Log);
        Assert.Equal(1, s.HeroShotHits);
        Assert.Equal(1, s.Hits);
    }

    [Fact]
    public void WithNoMonsterAheadTheBulletsMissAndLogMisses()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Fired);
        Assert.False(r.Hit);
        Assert.False(r.Hurt);
        Assert.Equal(0, r.Damage);
        Assert.False(r.Popup);
        Assert.False(r.Gone);                                           // 没有打中:谈不上"打中的子弹消失了没有"
        Assert.False(r.Once);
        Assert.Equal(3, r.Shots);
        Assert.Equal(0, r.ShotHits);
        Assert.Equal(Enumerable.Repeat(LogLine(2, 0, 0), 3), r.Log);
    }

    [Fact]
    public void AMonsterOutOfTheBulletsReachIsMissed()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0], 2000);        // 子弹飞 500 毫秒 ≈ 500 像素,够不到 2000

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Fired);
        Assert.False(r.Hit);
        Assert.Equal(0, s.Hits);
        Assert.Equal(3, r.Shots);
        Assert.Equal(Enumerable.Repeat(LogLine(2, 0, 0), 3), r.Log);
    }

    [Fact]
    public void WithoutAWeaponShootingAtAMonsterReportsNoShot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, null, 360);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Airborne);
        Assert.False(r.Fired);
        Assert.Equal(0, r.Shots);
        Assert.False(r.Hit);
        Assert.Empty(r.Log);
    }

    // ------------------------------------------------------------------ G-2 步 6:变异测试补的缺口(判据本身)

    [Fact]
    public void WithoutAnOutfitTheWornGunKindIsMinusOne()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        TownHero bare = Gunner(w, w.Fx.ShotGuns[0]).Hero;
        Assert.Equal(0, GunnerShoot.WornGunKind(bare));                 // 前提:有外观时读得到

        bare.Outfit = null;

        Assert.Equal(-1, GunnerShoot.WornGunKind(bare));
    }

    [Fact]
    public void ABulletAlreadyInTheAirIsNotMistakenForOneOfTheHeroesShots()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate far = TemplateOf(w, 4);                  // 速度 400、寿命 800:比主角自己的子弹飞得久,而且配方与第 0 把的不一样

        // 穿着枪:先放在场上的那颗不算主角开的——开枪数、放行记录、位移比对与"第一发"的寿命都只看主角自己的三发(它的日志行照样记进会话的日志)
        RoomCombatSession armed = Gunner(w, w.Fx.ShotGuns[0]);
        Assert.True(armed.AddHeroShot(new HeroProjectile(far, 4, 1000, 100, 50, false)));
        GunnerShoot.FlightReport a = GunnerShoot.Fly(armed, TemplateOf(w, 0));
        Assert.True(a.Airborne);
        Assert.True(a.Fired);
        Assert.Equal(3, a.Shots);
        Assert.Equal(3, a.Releases.Count);
        Assert.True(a.Consistent);                                      // 第 4 把的子弹对第 0 把的配方当然对不上:被当成主角的就会报不一致
        Assert.True(a.Vanished);
        Assert.Equal("寿命", a.Cause);
        Assert.Equal(GunShots.LifeMs[0], a.EndAgeMs);                   // 第一发是主角的第一发(500),不是场上先有的那颗(800)
        Assert.Equal(4, a.Log.Count);
        Assert.Equal(3, a.Log.Count(line => line == LogLine(2, 0, 0)));
        Assert.Equal(1, a.Log.Count(line => line == LogLine(2, 4, 0)));

        // 没穿武器:没有新开的枪,可场上恰有那一颗,不能因此当成"开枪了"
        RoomCombatSession bare = Gunner(w, null);
        Assert.True(bare.AddHeroShot(new HeroProjectile(far, 4, 1000, 100, 50, false)));
        GunnerShoot.FlightReport b = GunnerShoot.Fly(bare, TemplateOf(w, 0));
        Assert.True(b.Airborne);
        Assert.Equal(0, b.Shots);
        Assert.Empty(b.Releases);
        Assert.False(b.Fired);
        Assert.Null(b.Cause);
        Assert.Equal(0, b.EndAgeMs);
    }

    [Fact]
    public void AFlightThatEndsInAMonsterReportsTheHitAndNoNaturalCause()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0], 600);         // 怪物站在 600:第一发在 347 出生,约 23 步后碰上

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Airborne);
        Assert.True(r.Fired);
        Assert.True(r.Vanished);
        Assert.True(r.Hit);                                             // 第一发是打中怪物才消失的
        Assert.Null(r.Cause);                                           // 不是寿命、落地或动画播完
        Assert.InRange(r.EndAgeMs, 200, 260);
        Assert.Equal(1, s.Hits);                                        // 怪物挨了第一发就死了:后两发没有目标
        Assert.Equal(3, r.Shots);
        Assert.Equal(new[] { LogLine(2, 0, 1), LogLine(2, 0, 0), LogLine(2, 0, 0) }, r.Log);
    }

    [Fact]
    public void ABulletThatBreaksACrateIsAHitButNotAHurtMonsterAndShowsNoNumber()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = w.CreateSessionWithCrates(w.NewHeroWearing(w.Fx.ShotGuns[0]), new[] { 360 });   // 木桶站在 360(受击框 x ∈ [350, 390]),房里没有怪物
        Assert.Single(s.Breakables);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Airborne);
        Assert.True(r.Fired);
        Assert.True(r.Hit);                                             // 子弹打中了东西(木桶)
        Assert.False(r.Hurt);                                           // ……可是没有怪物挨打
        Assert.Equal(0, r.Damage);
        Assert.False(r.Popup);                                          // 打物件不出伤害数字
        Assert.True(r.Gone);                                            // 第一发在 347 出生、攻击框已经碰着木桶:出生那一步就打碎消失,场上从来没出现过它
        Assert.True(r.Once);
        Assert.Equal(3, r.Shots);                                       // ……可是它算一枪
        Assert.Equal(1, r.ShotHits);
        Assert.Equal((1, 1, 0), (s.ObjectsHit, s.ObjectsDestroyed, s.Hits));
        Assert.Equal(new[] { LogLine(2, 0, 1), LogLine(2, 0, 0), LogLine(2, 0, 0) }, r.Log);      // 木桶碎了,后两发飞过去
    }

    [Fact]
    public void TheShotThatHitsIsGoneEvenWhileAnotherBulletFliesOnAndEachBulletCountsOnce()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1], 360, 700);    // 近处的怪物挨主角的第一颗;远处的怪物(受击框 x ∈ [690, 730])等先放在场上的那颗
        // 先放在场上的那颗(第 4 把,每步飞 4 像素)从 482 起飞:约 50 步后才碰到远处的怪物,晚于主角第一颗打中近处的怪物(约第 36 步)、早于它自己的寿命(80 步)
        Assert.True(s.AddHeroShot(new HeroProjectile(TemplateOf(w, 4), 4, 482, 100, 50, false)));

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Fired);
        Assert.True(r.Hit);
        Assert.True(r.Hurt);
        Assert.True(r.Gone);                                            // 第一次打中那一步,场上还有那一颗在飞,可是打中的那颗已经没有了
        Assert.True(r.Once);                                            // 两次命中是两颗不同的子弹各一次
        Assert.Equal(2, r.Shots);
        Assert.Equal(2, r.ShotHits);
        Assert.Equal(2, s.Hits);
        Assert.Equal(new[] { LogLine(2, 1, 1), LogLine(2, 4, 1), LogLine(2, 1, 0) }, r.Log);   // 主角第一颗、场上先有的那颗(打中远处)、主角第二颗(没有目标)
    }

    [Fact]
    public void AHitLineThatNoCountedHitAccountsForMeansABulletWasNotCountedOnce()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1], 360);
        var ghost = new HeroProjectile(TemplateOf(w, 4), 4, 1000, 100, 50, false);
        ghost.Vanish(true);                                             // 放进场就是"打中过"的:收走时记一行"打中",却没有一次计入的命中
        Assert.True(s.AddHeroShot(ghost));

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Hit);
        Assert.Equal(1, r.ShotHits);                                    // 主角第一颗打中近处的怪物
        Assert.Equal(2, r.Log.Count(line => line.EndsWith("hit=1 air=1", StringComparison.Ordinal)));      // 日志里却有两行"打中"(M3a:行尾多了 air 字段)
        Assert.False(r.Once);
    }

    // ------------------------------------------------------------------ G-2b 步 8:变异测试补的缺口(判据本身的探测)

    /// <summary>每个探测的帮手:让会话里的主角站稳(上一次探测之后落地、恢复),再来下一次。</summary>
    private static void Settle(RoomCombatSession s)
    {
        for (int i = 0; i < 60; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
        Assert.Equal(0.0, s.Hero.Z);
    }

    [Fact]
    public void ASecondProbeOnTheSameSessionReportsOnlyItsOwnDamageAndItsOwnHitCount()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[3], 360, 360);     // 3 号枪一次起跳 1 发;两只怪物各挨一发
        GunnerShoot.HitReport first = GunnerShoot.ShootAtMonster(s, 0);
        Assert.True(first.Hit);
        Assert.True(first.Damage > 0);
        Assert.Equal((first.Damage, 1), (s.TotalDamage, s.HeroShotHits));    // 前提:第一次探测之后,会话里已经有伤害和命中记录
        long damageBefore = s.TotalDamage;
        Settle(s);

        GunnerShoot.HitReport second = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(second.Airborne);
        Assert.True(second.Hit);
        Assert.Equal(s.TotalDamage - damageBefore, second.Damage);       // 第二次的伤害只算这一次探测里新增的
        Assert.Equal(1, second.ShotHits);                                // 命中数也只算这一次(会话的累计是 2)
        Assert.Equal(2, s.HeroShotHits);
        Assert.Equal(1, second.Shots);
        Assert.True(second.Once);
        Assert.Equal(new[] { LogLine(2, 3, 1) }, second.Log);
    }

    [Fact]
    public void OnlyTheFirstHitIsMeasuredEvenWhenALaterBulletBreaksACrateBehindTheMonster()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = w.CreateSessionWithCrates(w.NewHeroWearing(w.Fx.ShotGuns[1]), new[] { 420 }, 360);   // 怪物站在 360、木桶站在 420(受击框 x ∈ [410, 450])

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        // 1 号枪两发:第一颗打中近处的怪物(怪物挨一击、放伤害数字),第二颗飞过死掉的怪物、打碎木桶(没有怪物挨打、没有数字)——记下来的是第一次命中
        Assert.True(r.Hit);
        Assert.True(r.Hurt);
        Assert.True(r.Damage > 0);
        Assert.Equal(s.TotalDamage, r.Damage);                           // 总伤害全是怪物挨的那一下
        Assert.True(r.Popup);
        Assert.True(r.Gone);
        Assert.Equal((2, 2), (r.Shots, r.ShotHits));
        Assert.Equal((1, 1, 1), (s.Hits, s.ObjectsHit, s.ObjectsDestroyed));
        Assert.Equal(new[] { LogLine(2, 1, 1), LogLine(2, 1, 1) }, r.Log);
        Assert.True(r.Once);
    }

    [Theory]
    [InlineData(0, 3)]      // 0 号枪(起手 100、tA 40、tB 100):放行在按下之后第 13、23、33 步;起跳后马上按,落地之前三发都放得出
    [InlineData(70, 1)]     // 空等 70 步再按:剩下的空中时间只够第一发
    [InlineData(80, 0)]     // 空等 80 步:一发也来不及
    public void WaitingBeforeThePressLeavesLessAirTimeForTheShots(int wait, int shots)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        int landing = LandingOracle(Gunner(w, w.Fx.ShotGuns[0]), wait);
        Assert.Equal(shots, new[] { 13, 23, 33 }.Count(step => step < landing));      // 参照:落地那一步到点的放行被打断
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, wait);

        Assert.True(r.Airborne);
        Assert.Equal(shots, r.Shots);
        Assert.Equal(shots > 0, r.Fired);
        Assert.Equal(shots, r.Log.Count);
    }

    [Fact]
    public void AHeroThatCannotLeaveTheGroundIsReportedAsNotAirborneByBothProbes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);

        RoomCombatSession lying = Gunner(w, w.Fx.ShotGuns[0]);
        lying.Update(10, 0, 0, false, false);
        Assert.True(lying.Hero.BeginDown());                             // 倒地:起不了跳
        GunnerShoot.FlightReport flight = GunnerShoot.Fly(lying, TemplateOf(w, 0));
        Assert.False(flight.Airborne);
        Assert.False(flight.Fired);
        Assert.Equal(0, flight.Shots);
        Assert.Empty(flight.Releases);

        RoomCombatSession grounded = Gunner(w, w.Fx.ShotGuns[0], 360);
        grounded.Hero.JumpPower = 0.0;                                   // 按了跳跃键也离不了地
        GunnerShoot.HitReport hit = GunnerShoot.ShootAtMonster(grounded, 0);
        Assert.False(hit.Airborne);
        Assert.False(hit.Fired);
        Assert.False(hit.Hit);
        Assert.Equal(0, hit.Shots);
        Assert.Empty(hit.Log);
    }

    // ------------------------------------------------------------------ CheckSequence:把观察与节奏方案对一遍

    /// <summary>只要一份子弹配方(合成的观察不飞,用不上会话)。</summary>
    private static HeroProjectileTemplate AnyTemplate()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        return TemplateOf(w, 0);
    }

    private const int ShotCountCheck = 0;
    private const int TimesCheck = 1;
    private const int HandsCheck = 2;
    private const int MuzzleCheck = 3;
    private const int VerticalCheck = 4;
    private const int KickCheck = 5;
    private const int HolsterCheck = 6;

    private sealed class Observed
    {
        public GunnerShoot.FlightReport R;
        public AirShotPlan Plan;
        public HeroProjectileTemplate Template;
        public bool Female;

        public List<(bool Ok, string What)> Check() => GunnerShoot.CheckSequence(R, Plan, Female, Template, "枪");
    }

    /// <summary>在合成世界里按 <paramref name="rate"/> 的攻速倍率飞一次,并按那一行、性别与倍率算出节奏方案。</summary>
    private static Observed Observe(int k, int job, double rate = 1.0)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);
        if (rate != 1.0)
        {
            s.Hero.AttackAnimationRate = rate;
        }
        GameData data = DataOf(w.Assets);
        HeroProjectileTemplate template = TemplateOf(w, k);
        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, template);
        bool female = job == JobCombatProfile.FemaleGunnerJob;
        AirShotPlan plan = GunnerJumpShot.PlanFor(data.GunInfo.Row(k), female, r.AttackRate, data.GunnerRates);
        Assert.NotNull(plan);
        return new Observed { R = r, Plan = plan, Template = template, Female = female };
    }

    /// <summary>只有 <paramref name="failing"/> 里的几项不通过,其余都通过。</summary>
    private static void AssertOnlyFailing(List<(bool Ok, string What)> checks, params int[] failing)
    {
        Assert.Equal(7, checks.Count);
        for (int i = 0; i < checks.Count; i++)
        {
            Assert.True(checks[i].Ok == !failing.Contains(i), "第 " + i + " 项" + (checks[i].Ok ? "该不通过却通过了:" : "该通过却没通过:") + checks[i].What);
        }
    }

    [Theory]
    [InlineData(0, 2, 1.0)]
    [InlineData(1, 2, 1.0)]
    [InlineData(2, 2, 1.0)]
    [InlineData(3, 2, 1.0)]
    [InlineData(4, 2, 1.0)]
    [InlineData(0, 5, 1.0)]
    [InlineData(3, 5, 1.0)]
    [InlineData(0, 2, 2.0)]         // 攻速倍率 2:起手 50、tA 20、tB 50
    [InlineData(3, 5, 2.0)]
    [InlineData(1, 2, 0.5)]         // 攻速倍率 0.5:慢一倍(起手与 tA、tB 都翻倍)
    [InlineData(0, 2, 0.25)]        // 攻速倍率 0.25:慢到发数放不完就落地(落地打断序列的那一面)
    [InlineData(2, 2, 0.4)]
    [InlineData(4, 5, 0.3)]
    [InlineData(4, 2, 0.75)]        // 起手动画 100 毫秒 ÷ 0.75 = 133.33 不是整数:墙钟时长向上取整成 134,乘回倍率是 100.5、不是 100;按这个"还原"的原长算,最后一发(第 36 步)会被算成第 37 步
    [InlineData(4, 2, 1.2)]         // 100 ÷ 1.2 = 83.33 → 84,乘回 100.8;同一类错,最后一发第 22 步被算成第 23 步
    public void AnObservationOfTheStandardGunsPassesEverySequenceCheck(int k, int job, double rate)
    {
        Observed o = Observe(k, job, rate);

        AssertOnlyFailing(o.Check());
    }

    [Fact]
    public void ASlowSwingThatLandsBeforeTheCountIsDoneStopsTheSequenceAndSkipsTheHolster()
    {
        // 前提:慢到 0 号枪(发数 3)落地之前放不完(攻速倍率 0.25:起手 400、tA 160、tB 400 毫秒,第二发在第 95 步之后,而主角在那之前落了地)
        Observed o = Observe(0, 2, 0.25);
        Assert.True(o.R.Shots < o.Plan.MaxShots);
        Assert.False(o.R.ReachedHolster);

        AssertOnlyFailing(o.Check());
    }

    [Fact]
    public void TheShotCountMustBeTheExpectedOne()
    {
        Observed o = Observe(0, 2);
        o.R.Shots++;

        AssertOnlyFailing(o.Check(), ShotCountCheck);
    }

    [Fact]
    public void AMissingReleaseRecordIsReportedAsAShotCountProblemAndATimingProblem()
    {
        Observed o = Observe(0, 2);
        o.R.Releases.RemoveAt(2);

        AssertOnlyFailing(o.Check(), ShotCountCheck, TimesCheck);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AReleaseOneStepLateOrEarlyIsATimingProblem(int which)
    {
        Observed late = Observe(0, 2);
        late.R.Releases[which].Step += 1;
        AssertOnlyFailing(late.Check(), TimesCheck);

        Observed early = Observe(0, 2);
        early.R.Releases[which].Step -= 1;
        AssertOnlyFailing(early.Check(), TimesCheck);
    }

    [Fact]
    public void ThePlanOfAnotherDelayGapOrOpeningSpeedDoesNotMatchTheObservedTimes()
    {
        Observed o = Observe(0, 2);                                     // 起手 100、tA 40、tB 100:步号 13 / 23 / 33

        AirShotPlan later = new AirShotPlan(o.Plan.MaxShots, o.Plan.DelayMs + 10, o.Plan.GapMs, o.Plan.OpeningSpeed, o.Plan.HolsterSpeed, o.Plan.Impulse);
        Assert.False(GunnerShoot.CheckSequence(o.R, later, false, o.Template, "枪")[TimesCheck].Ok);

        AirShotPlan longerGap = new AirShotPlan(o.Plan.MaxShots, o.Plan.DelayMs, o.Plan.GapMs + 10, o.Plan.OpeningSpeed, o.Plan.HolsterSpeed, o.Plan.Impulse);
        Assert.False(GunnerShoot.CheckSequence(o.R, longerGap, false, o.Template, "枪")[TimesCheck].Ok);

        AirShotPlan slowerOpening = new AirShotPlan(o.Plan.MaxShots, o.Plan.DelayMs, o.Plan.GapMs, o.Plan.OpeningSpeed / 2.0, o.Plan.HolsterSpeed, o.Plan.Impulse);
        Assert.False(GunnerShoot.CheckSequence(o.R, slowerOpening, false, o.Template, "枪")[TimesCheck].Ok);

        AirShotPlan moreShots = new AirShotPlan(o.Plan.MaxShots + 1, o.Plan.DelayMs, o.Plan.GapMs, o.Plan.OpeningSpeed, o.Plan.HolsterSpeed, o.Plan.Impulse);
        Assert.False(GunnerShoot.CheckSequence(o.R, moreShots, false, o.Template, "枪")[ShotCountCheck].Ok);

        AirShotPlan fewerShots = new AirShotPlan(o.Plan.MaxShots - 1, o.Plan.DelayMs, o.Plan.GapMs, o.Plan.OpeningSpeed, o.Plan.HolsterSpeed, o.Plan.Impulse);
        Assert.False(GunnerShoot.CheckSequence(o.R, fewerShots, false, o.Template, "枪")[ShotCountCheck].Ok);
    }

    [Fact]
    public void TheHandsMustAlternateRightLeftRightAndTheCounterCountUp()
    {
        Observed swapped = Observe(0, 2);
        swapped.R.Releases[1].Hand = 1;
        AssertOnlyFailing(swapped.Check(), HandsCheck, MuzzleCheck);    // 手不对,枪口偏移也就对不上

        Observed firstLeft = Observe(0, 2);
        firstLeft.R.Releases[0].Hand = 2;
        AssertOnlyFailing(firstLeft.Check(), HandsCheck, MuzzleCheck);

        Observed counter = Observe(0, 2);
        counter.R.Releases[2].Number = 2;
        AssertOnlyFailing(counter.Check(), HandsCheck);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("y")]
    [InlineData("z")]
    [InlineData("age")]
    public void ABulletBornAnywhereButTheMuzzleOffsetPlusFirstSegmentIsAMuzzleProblem(string field)
    {
        Observed o = Observe(0, 2);
        GunnerShoot.ReleaseReport rel = o.R.Releases[1];
        switch (field)
        {
            case "x":
                rel.BulletX += 1;
                break;
            case "y":
                rel.BulletY += 1;
                break;
            case "z":
                rel.BulletZ += 1;
                break;
            default:
                rel.BulletAgeMs += 10;
                break;
        }

        AssertOnlyFailing(o.Check(), MuzzleCheck);
    }

    [Fact]
    public void TheMuzzleIsJudgedByGenderAndFacingAndTheRecipesFirstSegment()
    {
        Observed o = Observe(0, 2);

        AssertOnlyFailing(GunnerShoot.CheckSequence(o.R, o.Plan, true, o.Template, "枪"), MuzzleCheck);     // 按女性的枪口偏移比:对不上

        Observed mirrored = Observe(0, 2);
        mirrored.R.FacingLeft = true;                                   // 观察是朝右的:按朝左比,枪口与第一段飞行都对不上,反冲方向也反了
        AssertOnlyFailing(mirrored.Check(), MuzzleCheck, KickCheck);

        Observed other = Observe(0, 2);
        HeroProjectileTemplate steeper;
        using (var w = new GunnerLookWorld(GunShotSpec.Standard, 2))
        {
            steeper = TemplateOf(w, 3);                                 // −45° 的配方:第一段飞行的水平与竖直分量都不一样
        }
        AssertOnlyFailing(GunnerShoot.CheckSequence(other.R, other.Plan, false, steeper, "枪"), MuzzleCheck);
    }

    [Fact]
    public void TheVerticalSpeedAfterAReleaseIsTheImpulsePlusHalfTheSpeedBefore()
    {
        Observed after = Observe(0, 2);
        after.R.Releases[1].VzAfter += 1;
        AssertOnlyFailing(after.Check(), VerticalCheck);

        Observed before = Observe(0, 2);
        before.R.Releases[1].VzBefore += 1;
        AssertOnlyFailing(before.Check(), VerticalCheck);

        Observed gravity = Observe(0, 2);
        gravity.R.Gravity += 100;                                       // 放行那一步里先受了一步重力:重力不对,公式的结果就差 0.5 × 100 × 0.01
        AssertOnlyFailing(gravity.Check(), VerticalCheck);

        Observed impulse = Observe(0, 2);
        AirShotPlan stronger = new AirShotPlan(impulse.Plan.MaxShots, impulse.Plan.DelayMs, impulse.Plan.GapMs, impulse.Plan.OpeningSpeed, impulse.Plan.HolsterSpeed, impulse.Plan.Impulse + 1);
        AssertOnlyFailing(GunnerShoot.CheckSequence(impulse.R, stronger, false, impulse.Template, "枪"), VerticalCheck, KickCheck);
    }

    [Fact]
    public void TheKickMustPushBackwardsByTheImpulseTimesTheHorizontalSpeedFactor()
    {
        Observed sign = Observe(0, 2);
        sign.R.Releases[0].Kick = -sign.R.Releases[0].Kick;
        AssertOnlyFailing(sign.Check(), KickCheck);

        Observed factor = Observe(0, 2);
        factor.R.SpeedFactorX *= 2.0;
        AssertOnlyFailing(factor.Check(), KickCheck);

        Observed zero = Observe(0, 2);
        zero.R.Releases[2].Kick = 0.0;
        AssertOnlyFailing(zero.Check(), KickCheck);
    }

    [Fact]
    public void TheHolsterIsDueExactlyWhenEveryShotIsDoneBeforeLanding()
    {
        // 0 号枪:起手 100 + 3 × tB 100 = 400 毫秒:第 39 步收枪(ceil(400 ÷ 10) − 1)
        Observed notReached = Observe(0, 2);
        notReached.R.ReachedHolster = false;
        AssertOnlyFailing(notReached.Check(), HolsterCheck);

        Observed late = Observe(0, 2);
        late.R.LandingStep = 40;                                        // 落地在第 40 步:第 39 步已经进了收枪
        AssertOnlyFailing(late.Check());

        Observed same = Observe(0, 2);
        same.R.LandingStep = 39;                                        // 落地就在第 39 步:那一步落地打断,没进收枪
        AssertOnlyFailing(same.Check(), HolsterCheck);                  // 观察说进了,可是该没进
        same.R.ReachedHolster = false;
        AssertOnlyFailing(same.Check());

        Observed never = Observe(0, 2);
        never.R.LandingStep = -1;                                       // 一直没落地(观察时间用完了):发数放完、一定进了收枪
        AssertOnlyFailing(never.Check());
        never.R.ReachedHolster = false;
        AssertOnlyFailing(never.Check(), HolsterCheck);
    }

    [Fact]
    public void TheLandingStepInterruptsTheSequenceSoAReleaseDueOnThatStepIsNotExpected()
    {
        Observed o = Observe(0, 2);                                     // 放行的步号 13 / 23 / 33
        Assert.Equal(new[] { 13, 23, 33 }, o.R.Releases.Select(x => x.Step));

        o.R.LandingStep = 34;                                           // 落地在第 34 步:第 33 步的放行还出得了
        AssertOnlyFailing(o.Check(), HolsterCheck);                     // ……可是收枪(第 39 步)到不了:观察里却说进了

        o.R.ReachedHolster = false;
        AssertOnlyFailing(o.Check());

        o.R.LandingStep = 33;                                           // 落地就在第 33 步:那一步到点的放行被打断、不出
        AssertOnlyFailing(o.Check(), ShotCountCheck, TimesCheck);       // 观察里却有第三发

        o.R.Shots = 2;
        o.R.Releases.RemoveAt(2);
        AssertOnlyFailing(o.Check());

        o.R.LandingStep = 23;                                           // 落地在第 23 步:第二发也被打断
        AssertOnlyFailing(o.Check(), ShotCountCheck, TimesCheck);

        o.R.Shots = 1;
        o.R.Releases.RemoveAt(1);
        AssertOnlyFailing(o.Check());

        o.R.LandingStep = 13;                                           // 落地就在第一发到点的那一步:一发也没出
        o.R.Shots = 0;
        o.R.Releases.Clear();
        AssertOnlyFailing(o.Check());
    }

    [Fact]
    public void ADueTimeWithinFloatingNoiseAboveAStepBoundaryCountsAsOnTheBoundary()
    {
        // 起手速度取 100 ÷ 390:100 ÷ 它 = 390.00000000000006(比 390 多一个浮点最小量),加 tA 10 再除以 10 得 40.00000000000001——数学上正好是第 40 步末到点、步号 39,
        // 不能被浮点噪声推到步号 40
        var plan = new AirShotPlan(1, 10, 20, 100.0 / 390, 1.0, 0.0);
        var r = new GunnerShoot.FlightReport { Airborne = true, OpeningBaseMs = 100.0, Shots = 1, LandingStep = -1 };
        r.Releases.Add(new GunnerShoot.ReleaseReport { Step = 39, Hand = 1, Number = 1 });

        List<(bool Ok, string What)> checks = GunnerShoot.CheckSequence(r, plan, false, AnyTemplate(), "枪");

        Assert.True(checks[TimesCheck].Ok);
        Assert.True(checks[ShotCountCheck].Ok);

        r.Releases[0].Step = 40;                                        // 晚一步就是对不上
        Assert.False(GunnerShoot.CheckSequence(r, plan, false, AnyTemplate(), "枪")[TimesCheck].Ok);
    }

    [Fact]
    public void AtMostOneReleaseHappensPerStepEvenWhenSeveralAreDueInIt()
    {
        // tA 1、间隔 1:三发的到点时刻 101 / 103 / 105 毫秒都落在同一步里,可一步最多一发——后两发顺延到下一步、再下一步
        var plan = new AirShotPlan(3, 1, 1, 1.0, 1.0, 0.0);
        var r = new GunnerShoot.FlightReport { Airborne = true, OpeningBaseMs = 100.0, Shots = 3, LandingStep = -1 };
        foreach (int step in new[] { 10, 11, 12 })
        {
            r.Releases.Add(new GunnerShoot.ReleaseReport { Step = step });
        }
        HeroProjectileTemplate template = AnyTemplate();

        Assert.True(GunnerShoot.CheckSequence(r, plan, false, template, "枪")[TimesCheck].Ok);

        r.Releases[1].Step = 10;
        r.Releases[2].Step = 10;
        Assert.False(GunnerShoot.CheckSequence(r, plan, false, template, "枪")[TimesCheck].Ok);
    }

    [Fact]
    public void TheHolsterIsNotDueWhenLandingCutTheShotsShortEvenIfTheNominalHolsterTimeIsEarlierThanLanding()
    {
        // 开火延迟 0、间隔 0:三发都在起手一结束就到点,可一步最多一发,放行步号顺延成 9、10、11;收枪的名义时刻(起手 + 3 × tB = 100 毫秒)在第 9 步,比第 11 步的落地早。
        // 落地在第 11 步打断了第三发:发数没放够,不进收枪——不能只看"名义时刻早于落地"
        var plan = new AirShotPlan(3, 0, 0, 1.0, 1.0, 0.0);
        var r = new GunnerShoot.FlightReport { Airborne = true, OpeningBaseMs = 100.0, Shots = 2, LandingStep = 11 };
        r.Releases.Add(new GunnerShoot.ReleaseReport { Step = 9, Hand = 1, Number = 1 });
        r.Releases.Add(new GunnerShoot.ReleaseReport { Step = 10, Hand = 2, Number = 2 });
        HeroProjectileTemplate template = AnyTemplate();

        List<(bool Ok, string What)> checks = GunnerShoot.CheckSequence(r, plan, false, template, "枪");

        Assert.True(checks[ShotCountCheck].Ok);                          // 前提:该开 2 枪(第三发的第 11 步就是落地那一步)
        Assert.True(checks[TimesCheck].Ok);
        Assert.True(checks[HandsCheck].Ok);
        Assert.True(checks[HolsterCheck].Ok);                            // 观察没进收枪(ReachedHolster 缺省为假)= 该没进

        r.ReachedHolster = true;                                         // 观察说进了收枪,可是发数没放够
        Assert.False(GunnerShoot.CheckSequence(r, plan, false, template, "枪")[HolsterCheck].Ok);
    }

    [Fact]
    public void EveryFailureMessageNamesTheGun()
    {
        Observed o = Observe(0, 2);
        o.R.Shots++;
        o.R.Releases[0].Hand = 2;
        o.R.Releases[1].BulletX += 1;
        o.R.Releases[1].VzAfter += 1;
        o.R.Releases[1].Kick += 1;
        o.R.Releases[2].Step += 1;
        o.R.ReachedHolster = false;

        List<(bool Ok, string What)> checks = GunnerShoot.CheckSequence(o.R, o.Plan, o.Female, o.Template, "枪 7");

        Assert.Equal(7, checks.Count);
        Assert.All(checks, c => Assert.False(c.Ok));
        Assert.All(checks, c => Assert.StartsWith("枪 7 ", c.What));
    }
}
