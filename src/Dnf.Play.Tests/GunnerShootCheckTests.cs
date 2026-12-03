using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check shoot</c>(G-2)里与数据来源无关的探测函数:<see cref="GunnerShoot.Fly"/>(空房间里起跳开枪、飞到消失)、
/// <see cref="GunnerShoot.ShootAtMonster"/>(怪物在前方时开枪)与 <see cref="GunnerShoot.WornGunKind"/>,拿合成的枪手世界(五把枪,速度 1000 / 800 / 600 / 500 / 400、
/// 俯仰 0 / −30 / +30 / −45 / 0、寿命 500 / 400 / 600 / 700 / 800)跑,保证这个命令的判据本身站得住:该过的过、该报的报(换一把枪的配方比位移会报不一致,没武器会报没开枪)。
/// 真数据那一面(挑武器、造会话、挑怪物)只能在本机跑,见 G-2 的报告。
/// </summary>
public class GunnerShootCheckTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    /// <summary>每把枪在空房间里怎么消失:0 号平飞到寿命,1 号俯仰 −30° 且落地消失所以落地,2 号上扬到寿命(没写落地方式),3 号下扬但没写落地方式、取 .obj 较短的时限,4 号平飞到寿命。</summary>
    private static readonly string[] Cause = { "寿命", "落地", "寿命", "寿命", "寿命" };

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static HeroProjectileTemplate TemplateOf(GunnerLookWorld w, int k)
    {
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(k), Fallback);
        Assert.NotNull(t);
        return t;
    }

    /// <summary>主角穿着 <paramref name="weapon"/>(null 是什么也不穿)、站在 (300, 100) 朝右、没有生命值的联网副本会话;怪物站在 <paramref name="monsterXs"/>。</summary>
    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, params int[] monsterXs)
    {
        return w.CreateSession(weapon == null ? w.NewHero() : w.NewHeroWearing(weapon), false, monsterXs);
    }

    private static string LogLine(int job, int gun, int hit) => "DNF_ONLINE stage=dungeon event=gunshot job=" + job + " gun=" + gun + " hit=" + hit;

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

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(0, 5)]
    [InlineData(3, 5)]
    public void AFlightOverAnEmptyRoomFiresOneBulletFliesAsTheRecipeSaysAndVanishesCleanly(int k, int job)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, k));

        Assert.True(r.Airborne);
        Assert.True(r.Fired);
        Assert.True(r.Consistent);
        Assert.Equal(0, r.FirstMismatchStep);
        Assert.True(r.Vanished);
        Assert.False(r.Hit);
        Assert.Equal(1, r.Shots);                                       // 一直按着攻击键:一次跳跃一枪
        Assert.Equal(Cause[k], r.Cause);
        Assert.Equal(new[] { LogLine(job, k, 0) }, r.Log);
        Assert.Empty(s.HeroShots);
        if (k == 1)
        {
            Assert.InRange(r.EndAgeMs, 50, GunShots.LifeMs[k] - 10);    // 落地比寿命早
        }
        else
        {
            Assert.Equal(GunShots.LifeMs[k], r.EndAgeMs);               // 寿命到了的那一步消失:开枪那一步 10 毫秒,每步加 10
        }
    }

    [Fact]
    public void AStationaryGunsFlightHasNoDisplacementAndExpiresWithItsLifetime()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary);
        HeroProjectileTemplate template = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.StationaryPtl, Fallback);
        Assert.NotNull(template);
        Assert.Equal(0, template.Speed);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, template);

        Assert.True(r.Fired);
        Assert.True(r.Consistent);                                      // 每一步位移都是 0
        Assert.True(r.Vanished);
        Assert.Equal("寿命", r.Cause);
        Assert.Equal(GunShots.StationaryLifeMs, r.EndAgeMs);
        Assert.Equal(1, r.Shots);
        Assert.Equal(new[] { LogLine(2, GunShots.StationarySubType, 0) }, r.Log);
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
        Assert.Equal(new[] { LogLine(2, 3, 0) }, r.Log);
    }

    [Fact]
    public void AnotherGunsRecipeDoesNotMatchTheFlightAndIsReportedFromTheSecondStep()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);              // 平飞的那把枪,拿 −30° 那把的配方去比:竖直方向每步差 4 像素

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 1));

        Assert.True(r.Fired);
        Assert.False(r.Consistent);
        Assert.Equal(2, r.FirstMismatchStep);
        Assert.Equal(1, r.Shots);                                       // 位移不一致不影响别的项照常观察
        Assert.True(r.Vanished);
    }

    [Fact]
    public void WithoutAWeaponTheFlightReportsNoShotAndNoLog()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, null);

        GunnerShoot.FlightReport r = GunnerShoot.Fly(s, TemplateOf(w, 0));

        Assert.True(r.Airborne);
        Assert.False(r.Fired);
        Assert.Equal(0, r.Shots);
        Assert.False(r.Vanished);
        Assert.Null(r.Cause);
        Assert.Empty(r.Log);
        Assert.Equal(0, s.HeroShotsFired);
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
        Assert.Equal(new[] { LogLine(2, 1, 1) }, r.Log);
        Assert.Equal(1, s.HeroShotHits);
        Assert.Equal(1, s.Hits);
    }

    [Fact]
    public void WithNoMonsterAheadTheBulletMissesAndLogsAMiss()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Fired);
        Assert.False(r.Hit);
        Assert.False(r.Hurt);
        Assert.Equal(0, r.Damage);
        Assert.False(r.Once);
        Assert.Equal(new[] { LogLine(2, 0, 0) }, r.Log);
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
        Assert.Equal(new[] { LogLine(2, 0, 0) }, r.Log);
    }

    [Fact]
    public void WithoutAWeaponShootingAtAMonsterReportsNoShot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, null, 360);

        GunnerShoot.HitReport r = GunnerShoot.ShootAtMonster(s, 0);

        Assert.True(r.Airborne);
        Assert.False(r.Fired);
        Assert.False(r.Hit);
        Assert.Empty(r.Log);
    }
}
