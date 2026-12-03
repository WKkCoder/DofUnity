using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手子弹与怪物出招的结算次序(G-2 步 6):同一步里,枪手的子弹先结算、怪物的出招后结算(与主角的被动对象同一个次序)——
/// 子弹在怪物出招的攻击框本该落地的那一步打中怪物,怪物被打断(受击),这一步就不再伤到主角。
/// 数据全是合成的:迷你职业站在 (300, 100) 朝右,"会伤人的迷你怪物"(<see cref="AvatarFixture.BlobStrikerMobPath"/>)朝左站在 (340, 100),
/// 出招动画第 2 帧的攻击框与主角的受击框相交;子弹是不会飞的那一种(<see cref="GunShots.StationarySubType"/>),攻击框 x ∈ [322, 338]、怪物受击框 x ∈ [310, 350]。
/// </summary>
public class HeroShotRaceTests
{
    private const int HeroX = 300;
    private const int HeroY = 100;

    private static HeroVitals Vitals() => new HeroVitals(1, 100, 50, 100, 0, 0);

    private static DamageConstants Constants()
    {
        return new DamageConstants
        {
            PhysicalDamageRate = 1000f,
            MagicalDamageRate = 1000f,
            PhysicalReduceRate = 100f,
            MagicalReduceRate = 100f,
        };
    }

    /// <summary>一个迷你房间、主角(带受击动作)、一个会伤人的迷你怪物(生命值 100000,打不死)。</summary>
    private sealed class StrikerArena : IDisposable
    {
        private readonly AvatarFixture _fx = new AvatarFixture();

        public DnfAssets Assets { get; }

        public RoomCombatSession Session { get; }

        public MonsterActor Monster { get; }

        public StrikerArena()
        {
            Assets = DnfAssets.Open(_fx.Root);
            var tiles = new List<TileFile>();
            for (int i = 0; i < 5; i++)
            {
                tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
            }
            var map = new RoomMap("map/test/arena.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
                new List<int[]> { null, null, null, null }, null);
            var content = new RoomContent(map, null, null, null, null);
            AvatarClass cls = AvatarClass.FromChr(Assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
            AvatarOutfit outfit = AvatarOutfit.CreateDefault(Assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
            TownHero hero = TownHero.Create(Assets, AvatarFixture.ActionChrPath, outfit, new List<WorldRect>(), HeroX, HeroY, false, TownHero.DungeonRestTag);
            var room = new RoomSession(Assets, content, hero, new TownCamera(0, map.MaxCameraX, hero.X));

            MonsterModel model = MonsterModel.Read(Assets, AvatarFixture.BlobStrikerMobPath);
            var spawn = new RoomMonsterSpawn(1, 0, 0, 340, 100, 0, 1, 0, "[fixed]", "[normal]");
            Monster = new MonsterActor(0, spawn, model, 1, 100000, 222.5, 1500, 0, 0);
            Monster.PhysicalAttack = 40;
            Monster.Strike = HeroStrikeInfo.Read(new GameData(new PvfScriptSource(Assets.Pvf)), AvatarFixture.BlobStrikerAtk);

            var plain = new[] { new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false) };
            Session = new RoomCombatSession(Assets, room, new[] { Monster }, plain, 1, default, default, null, 0, -1f, new HitStunTable(10, 330, 1000),
                Vitals(), Constants());
        }

        /// <summary>每 10 毫秒一步推进 <paramref name="steps"/> 步,主角站着不动。</summary>
        public void Steps(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                Session.Update(10, 0, 0, false, false);
            }
        }

        /// <summary>推进到主角第一次被打中为止(最多 100 步);返回被打中那一步的下标(从 0 数),没打中返回 -1。</summary>
        public int RunToFirstHit()
        {
            for (int i = 0; i < 100; i++)
            {
                Session.Update(10, 0, 0, false, false);
                if (Session.HeroHits > 0)
                {
                    return i;
                }
            }
            return -1;
        }

        public void Dispose()
        {
            Assets.Dispose();
            _fx.Dispose();
        }
    }

    private static HeroProjectileTemplate StationaryTemplate()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, new GameData(new PvfScriptSource(w.Assets.Pvf)), GunShots.StationaryPtl, new HeroStrikeInfo(-9, 0, false));
        Assert.NotNull(t);
        return t;
    }

    [Fact]
    public void ABulletThatReachesAMonsterInTheStepItsStrikeWouldLandInterruptsTheStrikeFirst()
    {
        // 对照:不放子弹,怪物出招,在第 landsAt 步打中主角
        int landsAt;
        using (var control = new StrikerArena())
        {
            landsAt = control.RunToFirstHit();
            Assert.True(landsAt > 0);
            Assert.Equal(1, control.Session.HeroHits);
        }

        // 同一套数据:走到打中的前一步,放一颗叠在怪物受击框里的原地子弹,再走那一步
        HeroProjectileTemplate stationary = StationaryTemplate();
        using var arena = new StrikerArena();
        arena.Steps(landsAt);
        Assert.Equal(0, arena.Session.HeroHits);
        Assert.Equal(MonsterPhase.Attack, arena.Monster.Phase);                  // 前提:怪物正在出招,攻击框这一步才到
        Assert.True(arena.Session.AddHeroShot(new HeroProjectile(stationary, GunShots.StationarySubType, 330, HeroY, 20, false)));

        arena.Steps(1);

        Assert.Equal(1, arena.Session.HeroShotHits);                             // 子弹先结算:打中了怪物
        Assert.Equal(MonsterPhase.Hurt, arena.Monster.Phase);                    // 怪物被打断
        Assert.Equal(0, arena.Session.HeroHits);                                 // 它本该打中主角的这一步,出招已经被打断了
    }
}
