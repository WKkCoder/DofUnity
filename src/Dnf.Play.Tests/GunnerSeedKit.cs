using System.Reflection;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W-F1:钉住"命中结算每次恰抽一个种子"的测试零件。M4W 的承诺之一是"接线不增加、也不打乱任何随机数抽取;没放过增益时随机数序列与接线之前逐位相同"
/// (台账 E-545 到 E-548、流程 §205):会话的随机数源(<c>RoomCombatSession._random</c>)只有结算一击(<c>Strike</c>)用它,每次公式命中抽一个种子交给伤害公式。
/// 可是 M4W 原有的世界里伤害与种子无关(随机幅度的底与系数是 0、暴击压成不可能),这一抽改成任何别的写法(多抽一个、少抽一个、换个值)所有测试照样全绿。
/// 这里造一个<b>对种子敏感</b>的世界(opt-in,别的世界一字不差):随机幅度的底与系数取非零的虚构数、暴击率取中间值(<see cref="MidCritical"/>),
/// 同一个怪物同一份攻击信息,换一个种子伤害就变(也会在暴击与不暴击之间跳)。于是"第 k 次命中的伤害 = 会话种子序列的第 k 个数交给公式的结果"成了可以断言的东西。
/// 另有一个计数的随机数(<see cref="CountingRandom"/>,靠反射装进会话):直接数"每次命中恰好调一次无参 <c>Next()</c>、别的方法一次也不调",
/// 抽数的次数与调用的方法这一层(换成 <c>Next(1, int.MaxValue)</c> 这类数值上几乎一样的写法)只有它看得出来。
/// 全是合成的:常数都是虚构的小数,与原版数据无关。
/// </summary>
internal static class GunnerSeedKit
{
    /// <summary>暴击率 = 3 + 这个 + 装备暴击 − 抗性 = 50%(中间值:每一击的暴击与否随种子变)。数与夹具的种子敏感规格共用一份,见 <see cref="GunShots.SeedCritical"/>。</summary>
    public const float MidCritical = GunShots.SeedCritical;

    /// <summary>
    /// 对种子敏感的公式常量:与 <see cref="GunnerWireKit"/> 竞技场的那一份相同(物理 / 魔法伤害常量 100、减伤常量 20、元素折算的底 100),只多了非零的随机幅度。
    /// </summary>
    public static DamageConstants SeedConstants()
    {
        return new DamageConstants
        {
            PhysicalDamageRate = 100f,
            MagicalDamageRate = 100f,
            PhysicalReduceRate = 20f,
            MagicalReduceRate = 20f,
            CommonElementBase = 100f,
            PhysicalRandomBase = GunShots.SeedPhysicalSpreadBase,
            PhysicalRandomRate = GunShots.SeedPhysicalSpreadRate,
            MagicalRandomBase = GunShots.SeedMagicalSpreadBase,
            MagicalRandomRate = GunShots.SeedMagicalSpreadRate,
        };
    }

    /// <summary>一次暴击率 50% 的物理命中(竞技场的主角装备暴击是 0,暴击率只看攻击信息的 [critical hit])。</summary>
    public static HeroStrikeInfo SeedPhysical() => Physical(MidCritical);

    /// <summary>一次暴击率 50% 的魔法命中。</summary>
    public static HeroStrikeInfo SeedMagical() => Magical(MidCritical);

    /// <summary>
    /// 种子敏感的竞技场:面板同 <see cref="GunnerWireKit.Arena"/>(迷你主角 10 级、物攻 50、魔攻 100,装备物攻 30、魔攻 20),装备暴击 0(不再压成不可能);
    /// 三段普攻都是 <see cref="SeedPhysical"/>;防御方 60 级(没有额外命中:怪物"被主角打过没有"不影响数值)、零防御、血量 10 万(连续几击都不会死);怪物原地不动。
    /// 会话的随机数种子是 <paramref name="seed"/>。<paramref name="job"/> 同 <see cref="GunnerWireKit.Arena"/>:枪手档案走带上下文的伤害,鬼剑士档案与没有档案走旧路径。
    /// </summary>
    public static RoomCombatTests.Arena SeedArena(int job, int seed, string chr = null, Func<GameData, HeroSkills> skillsFactory = null)
    {
        var panel = new HeroPanel(10, 50, 100, new EquipmentStats(30, 20, 0f, 0f));
        var arena = new RoomCombatTests.Arena(new List<(int X, int Y)> { (340, 100) }, new[] { SeedPhysical(), SeedPhysical(), SeedPhysical() }, hp: 100000, frozen: true, seed: seed,
            chr: chr, heroPanel: panel, damageConstants: SeedConstants(), defense: new DefenderPanel { Level = 60 }, monsterLevel: 60, skillsFactory: skillsFactory);
        if (job != JobCombatGate.None)
        {
            arena.Session.UseJobProfile(JobCombatProfile.For(job));
        }
        return arena;
    }

    /// <summary>会话随机数源的前 <paramref name="count"/> 个数,按结算一击的写法折成公式的种子:<c>unchecked((uint)new Random(seed).Next())</c>,第 k 个数给第 k 次命中。</summary>
    public static uint[] Seeds(int sessionSeed, int count)
    {
        var random = new Random(sessionSeed);
        var seeds = new uint[count];
        for (int i = 0; i < count; i++)
        {
            seeds[i] = unchecked((uint)random.Next());
        }
        return seeds;
    }

    /// <summary>
    /// 期望的命中序列:同一份攻击信息、同一个怪物(新的:没被打过),第 k 次命中用 <see cref="Seeds"/> 的第 k 个种子,直接问公式(旧签名,任何会话都能问;
    /// 没有增益时枪手路径折回同一个数,这一点另有用例钉住)。
    /// </summary>
    public static List<(int Damage, bool Critical)> Expected(RoomCombatSession s, HeroStrikeInfo info, int sessionSeed, int count)
    {
        var expected = new List<(int Damage, bool Critical)>();
        foreach (uint seed in Seeds(sessionSeed, count))
        {
            int damage = s.RollFormulaDamage(info, s.Monsters[0], seed, out bool critical);
            expected.Add((damage, critical));
        }
        return expected;
    }

    /// <summary>
    /// 命中记录:每走一步调一次 <see cref="Collect"/>,把这一步新冒出来的、主角打出去的伤害数字(数与暴击标志)按先后记下。
    /// 一次命中恰好冒一个数字;按引用去重,数字过期被摘掉也不影响已记的。
    /// </summary>
    public sealed class HitLog
    {
        private readonly RoomCombatSession _session;
        private readonly HashSet<HitPopup> _seen = new HashSet<HitPopup>();

        public HitLog(RoomCombatSession session)
        {
            _session = session;
            Collect();
        }

        public List<(int Damage, bool Critical)> Hits { get; } = new List<(int Damage, bool Critical)>();

        public void Collect()
        {
            foreach (HitPopup p in _session.Popups)
            {
                if ((p.Flags & DamageNumberFlags.AttackerIsHero) != 0 && _seen.Add(p))
                {
                    Hits.Add((p.Value, (p.Flags & DamageNumberFlags.Critical) != 0));
                }
            }
        }
    }

    /// <summary>站着不动按一下攻击键、走 600 毫秒(挥完一击,200 毫秒起命中),每步收一次记录;确认这一击恰好命中一次(一击一个怪物一次命中)。</summary>
    public static void Swing(RoomCombatTests.Arena arena, HitLog log)
    {
        int before = log.Hits.Count;
        for (int t = 0; t < 600; t += 10)
        {
            arena.Session.Update(10, 0, 0, t == 0);
            log.Collect();
        }
        Assert.Equal(before + 1, log.Hits.Count);
    }

    /// <summary>放进一颗子弹、走一步(第一步就打中站在 340 的怪物),收一次记录;确认这一步恰好命中一次。</summary>
    public static void Shoot(RoomCombatTests.Arena arena, HitLog log, HeroProjectile shot)
    {
        int before = log.Hits.Count;
        Assert.True(arena.Session.AddHeroShot(shot));
        arena.Session.Update(10, 0, 0, false);
        log.Collect();
        Assert.Equal(before + 1, log.Hits.Count);
    }

    /// <summary>一颗空中(跳射)子弹:出身是跳射,其余缺省。</summary>
    public static HeroProjectile AirBullet(HeroProjectileTemplate template)
    {
        return Bullet(template, new HeroShotOrigin(true, 0, 0, null));
    }

    /// <summary>一颗地面链放的子弹:<see cref="HeroProjectile.Ground"/> 为真,出身不是跳射。命中结算不看这个标志,但出身与标志是两种子弹最直观的区别。</summary>
    public static HeroProjectile GroundBullet(HeroProjectileTemplate template, double x = 300)
    {
        var shot = new HeroProjectile(template, 0, x, 100, 20, false, ground: true);
        shot.Origin = new HeroShotOrigin(false, 0, 0, null);
        return shot;
    }

    /// <summary>
    /// 按职业缓存的种子敏感的公式世界(<see cref="GunShotSpec.WithSeedSensitiveDamage"/> + 伤害模型,鬼剑士档案也登记了):一个测试类用一份,每个用例各造自己的会话。
    /// 与 <see cref="GunnerWireKit.Worlds"/> 同形,只是数据换成种子敏感的那一份、会话的随机数种子可以给。
    /// </summary>
    public sealed class SeedWorlds : IDisposable
    {
        private readonly Dictionary<int, GunnerLookWorld> _worlds = new Dictionary<int, GunnerLookWorld>();

        public void Dispose()
        {
            foreach (GunnerLookWorld w in _worlds.Values)
            {
                w.Dispose();
            }
        }

        public GunnerLookWorld World(int job)
        {
            if (!_worlds.TryGetValue(job, out GunnerLookWorld w))
            {
                w = new GunnerLookWorld(GunShotSpec.WithSeedSensitiveDamage, job, alsoSwordman: job != 0, damageModel: true);
                _worlds[job] = w;
            }
            return w;
        }

        /// <summary>
        /// 职业会话,同 <see cref="GunnerWireKit.Worlds.Session"/>(穿第 <paramref name="gun"/> 把标准枪、主角有生命值、怪物按 x 摆、主角站在 (300, 100) 朝右),
        /// 但会话的随机数种子是 <paramref name="seed"/>。
        /// </summary>
        public RoomCombatSession Session(int job, int gun, int seed, params int[] monsterXs)
        {
            GunnerLookWorld w = World(job);
            HeroProgress hero = w.NewHeroWearing(w.Fx.ShotGuns[gun]);
            RoomMonsterSpawn[] plan = monsterXs.Select(x => HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, x)).ToArray();
            RoomCombatSession s = HostedRoomCombat.CreateJobSession(w.Assets, GunnerLookWorld.EmptyMap(), new List<RoomGate>(), 300, 100, false, seed, true, hero, map => plan, job);
            Assert.NotNull(s);
            return s;
        }

        /// <summary>第 <paramref name="gun"/> 把标准枪的空中子弹配方(它的攻击信息就是这把枪每一颗子弹命中时用的,地面链的子弹同一份 .atk)。</summary>
        public HeroProjectileTemplate AirTemplate(int job, int gun)
        {
            GunnerLookWorld w = World(job);
            HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, new GameData(new PvfScriptSource(w.Assets.Pvf)), GunShots.JumpPtl(gun), new HeroStrikeInfo(0, 0, false));
            Assert.NotNull(t);
            return t;
        }
    }

    /// <summary>会话随机数源的计数替身(靠反射装进会话,见 <see cref="InstallCountingRandom"/>):无参 <c>Next()</c> 与别的方法分开数,数值序列与同种子的 <see cref="Random"/> 逐位相同。</summary>
    public sealed class CountingRandom : Random
    {
        private readonly Random _inner;

        public CountingRandom(int seed)
            : base(seed)
        {
            _inner = new Random(seed);
        }

        /// <summary>无参 <c>Next()</c> 被调了几次。</summary>
        public int Plain { get; private set; }

        /// <summary>别的任何方法被调过的记录(方法名,按先后)。</summary>
        public List<string> Others { get; } = new List<string>();

        public override int Next()
        {
            Plain++;
            return _inner.Next();
        }

        public override int Next(int maxValue)
        {
            Others.Add("Next(max)");
            return _inner.Next(maxValue);
        }

        public override int Next(int minValue, int maxValue)
        {
            Others.Add("Next(min, max)");
            return _inner.Next(minValue, maxValue);
        }

        public override long NextInt64()
        {
            Others.Add("NextInt64()");
            return _inner.NextInt64();
        }

        public override long NextInt64(long maxValue)
        {
            Others.Add("NextInt64(max)");
            return _inner.NextInt64(maxValue);
        }

        public override long NextInt64(long minValue, long maxValue)
        {
            Others.Add("NextInt64(min, max)");
            return _inner.NextInt64(minValue, maxValue);
        }

        public override float NextSingle()
        {
            Others.Add("NextSingle()");
            return _inner.NextSingle();
        }

        public override double NextDouble()
        {
            Others.Add("NextDouble()");
            return _inner.NextDouble();
        }

        public override void NextBytes(byte[] buffer)
        {
            Others.Add("NextBytes(byte[])");
            _inner.NextBytes(buffer);
        }

        public override void NextBytes(Span<byte> buffer)
        {
            Others.Add("NextBytes(Span)");
            _inner.NextBytes(buffer);
        }

        protected override double Sample()
        {
            Others.Add("Sample()");
            return _inner.NextDouble();
        }
    }

    /// <summary>
    /// 把会话私有的随机数源 <c>_random</c> 换成计数替身(同一个种子,序列不变)。读不到约定的字段(改了名、改了类型)时让调用它的测试直接失败,不会静默放过;
    /// 要在会话开始产生任何命中之前调用。
    /// </summary>
    public static CountingRandom InstallCountingRandom(RoomCombatSession session, int seed)
    {
        FieldInfo field = typeof(RoomCombatSession).GetField("_random", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.True(field != null && field.FieldType == typeof(Random), "RoomCombatSession 不再有私有的 System.Random 字段 _random:请同步 GunnerSeedKit");
        Assert.NotNull(field.GetValue(session));
        var counting = new CountingRandom(seed);
        field.SetValue(session, counting);
        Assert.Same(counting, field.GetValue(session));
        return counting;
    }
}
