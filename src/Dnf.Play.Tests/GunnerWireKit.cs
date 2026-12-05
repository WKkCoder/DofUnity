using System.Globalization;
using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W(射击链接上增益九条)测试共用的零件:虚构的持有物与限时增益(技能号、列值全是编的,与原版数据无关;登记表只通过匿名号取用)、
/// "子弹带公式伤害"的合成世界(<see cref="GunShotSpec.WithFormulaBullets"/>:一颗标准枪子弹打一只新怪物 = 100 × (1 + 枪的伤害加成) × 1.1(额外命中) = 121 点,枪 0 的数)、
/// 直接放子弹的竞技场(攻击面板与公式常量沿用 <see cref="GunnerRollDamageTests"/> 的:迷你主角面板物攻 50、装备物攻 30,物理普攻 = 30 × (50 / 100 + 1) = 45;暴击率压成不可能,伤害与种子无关)。
/// 期望值全是手算:附加攻击力百分点 p 使伤害乘 (1 + p / 100),向零取整(45 × 2 = 90、45 × 2.5 = 112.5 → 112;121 × 2 = 242、121 × 1.5 = 181.5 → 181)。
/// </summary>
internal static class GunnerWireKit
{
    public const int MaleJob = GunnerAimKit.MaleJob;

    public const int FemaleJob = GunnerAimKit.FemaleJob;

    /// <summary>两个弹药制增益的虚构技能号(顶掉旧持有物的用例要两个)。</summary>
    public const int AmmoSkillA = 901;

    public const int AmmoSkillB = 902;

    /// <summary>限时增益的虚构技能号(同一个技能号只能挂一个增益,所以每条各用各的)。</summary>
    public const int TimedSkillA = 910;

    public const int TimedSkillB = 911;

    public const int TimedSkillC = 912;

    /// <summary>必不暴击 / 必暴击的 [critical hit] 加成。</summary>
    public const float Never = -1000f;

    public const float Always = 10000f;

    /// <summary>公式世界里一颗新枪 0 子弹打一只新怪物的伤害(见类说明)。</summary>
    public const int FormulaBulletDamage = 121;

    /// <summary>竞技场里一次不带加成的物理命中的伤害(30 × (50 / 100 + 1))。</summary>
    public const int ArenaBaseDamage = 45;

    // ------------------------------------------------------------------ 持有物与限时增益

    /// <summary>虚构的取数规格:列 0 弹药、列 1 列 A(附加攻击力百分点)、列 2 列 B(对"特定类型"目标的百分点)。</summary>
    public static GunnerHoldingSpec Spec(AdditionalPercentKind kindA = AdditionalPercentKind.Physical, ConditionalRateTarget targetB = ConditionalRateTarget.Monster, bool needsTypeMatch = true)
    {
        return new GunnerHoldingSpec("X1", 0, 0, 1, kindA, 2, targetB, needsTypeMatch, 951, 0);
    }

    /// <summary>一个虚构的持有物(弹药 <paramref name="ammo"/>、列 A <paramref name="columnA"/>、列 B <paramref name="columnB"/>);只造对象,不装进主角。</summary>
    public static GunnerHolding Holding(int ammo, int columnA, int columnB = 0, int skillId = AmmoSkillA, GunnerHoldingSpec spec = null)
    {
        SkillDef def = GunnerBuffKit.Def(skillId, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { ammo, columnA, columnB } });
        return GunnerHolding.Create(spec ?? Spec(), skillId, 1, def, 0, null);
    }

    /// <summary>
    /// 挂一个只有一条属性项的限时增益(主属性就是这一项;60 万毫秒,测试里不会到期)。条件与白名单照给。
    /// <paramref name="statType"/> 用 <see cref="BuffStatIds"/> 的号:<see cref="BuffStatIds.PhysicalAttackPercent"/> + 百分比模式 = 附加攻击力百分点(与面板攻击力无关,所以条件好验)。
    /// </summary>
    public static HeroBuff Timed(HeroBuffs buffs, int skillId, int statType, BuffValueMode mode, BuffCondition condition, double value, int[] whitelist = null)
    {
        HeroBuff buff = buffs.Apply(skillId, (BuffStat)statType, value, 600000);
        buff.SetDetail(new[] { new HeroBuffEntry(statType, mode, condition, value) }, whitelist ?? Array.Empty<int>(), mode);
        return buff;
    }

    /// <summary>挂一个"附加攻击力 +<paramref name="percent"/>%"的限时增益(<paramref name="condition"/> 缺省无条件)。</summary>
    public static HeroBuff AdditionalPercent(HeroBuffs buffs, int skillId, double percent, BuffCondition condition = BuffCondition.None, int[] whitelist = null)
    {
        return Timed(buffs, skillId, BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, condition, percent, whitelist);
    }

    // ------------------------------------------------------------------ 世界与会话

    /// <summary>
    /// 按职业缓存的公式世界(<see cref="GunShotSpec.WithFormulaBullets"/> + 伤害模型,鬼剑士档案也登记了,可以造"没有档案的默认路径"对照会话):一个测试类用一份,每个用例各造自己的会话。
    /// </summary>
    public sealed class Worlds : IDisposable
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
                w = new GunnerLookWorld(GunShotSpec.WithFormulaBullets, job, alsoSwordman: job != 0, damageModel: true);   // 职业 0 本身就是鬼剑士档案,不用再登记一次
                _worlds[job] = w;
            }
            return w;
        }

        /// <summary>职业会话:穿第 <paramref name="gun"/> 把标准枪,主角有生命值(攻击面板要有),怪物按 x 摆(y = 100);主角站在 (300, 100) 朝右。</summary>
        public RoomCombatSession Session(int job, int gun, params int[] monsterXs)
        {
            GunnerLookWorld w = World(job);
            return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), true, monsterXs);
        }

        /// <summary>同上,但主角什么也没穿(没有枪:近战)。</summary>
        public RoomCombatSession Unarmed(int job, params int[] monsterXs)
        {
            GunnerLookWorld w = World(job);
            return w.CreateSession(w.NewHero(), true, monsterXs);
        }

        /// <summary>没有职业档案的默认路径(开关关着时宿主走的那条),主角穿着第 <paramref name="gun"/> 把枪(用 <paramref name="job"/> 那一份世界)。</summary>
        public RoomCombatSession Default(int job, int gun, params int[] monsterXs)
        {
            GunnerLookWorld w = World(job);
            return w.CreateDefaultSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), true, monsterXs);
        }

        /// <summary>第 <paramref name="gun"/> 把标准枪的空中子弹配方(从这一份世界里读出来,不依赖世界还开着)。</summary>
        public HeroProjectileTemplate AirTemplate(int job, int gun)
        {
            GunnerLookWorld w = World(job);
            HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, new GameData(new PvfScriptSource(w.Assets.Pvf)), GunShots.JumpPtl(gun), new HeroStrikeInfo(0, 0, false));
            Assert.NotNull(t);
            return t;
        }
    }

    /// <summary>把子弹表塞满(<see cref="RoomCombatSession.MaxHeroShots"/> 颗,都放在主角脚下、没有怪物可打的位置,寿命 500 毫秒左右),返回放进去的颗数。</summary>
    public static int FillBulletTable(RoomCombatSession s, HeroProjectileTemplate template)
    {
        int added = 0;
        while (s.AddHeroShot(new HeroProjectile(template, 0, 300, 100, 20, false)))
        {
            added++;
        }
        return added;
    }

    // ------------------------------------------------------------------ 直接放子弹的竞技场

    private static DamageConstants Constants()
    {
        return new DamageConstants
        {
            PhysicalDamageRate = 100f,
            MagicalDamageRate = 100f,
            PhysicalReduceRate = 20f,
            MagicalReduceRate = 20f,
            CommonElementBase = 100f,
        };
    }

    /// <summary>一次必不暴击(或必暴击)的物理命中。</summary>
    public static HeroStrikeInfo Physical(float critical = Never)
    {
        return new HeroStrikeInfo(0, 0, false, source: new HitInput(0f, true, AttackKind.Physic, 0f, 0, critical));
    }

    /// <summary>一次必不暴击的魔法命中。</summary>
    public static HeroStrikeInfo Magical(float critical = Never)
    {
        return new HeroStrikeInfo(0, 0, false, source: new HitInput(0f, true, AttackKind.Magic, 0f, 0, critical));
    }

    /// <summary>
    /// 公式竞技场:迷你主角 10 级、面板物攻 50、魔攻 100,装备物攻 30、魔攻 20,装备暴击都压成 −1000(任何一击都不可能暴击:伤害与种子无关);
    /// 防御方 <paramref name="defenderLevel"/> 级、零防御(60 级没有额外命中,期望值干净:物理 45;1 级有额外命中,第一击 × 1.1)。怪物原地不动(frozen)、血量 1000。
    /// <paramref name="chr"/> 与 <paramref name="skillsFactory"/> 原样交给竞技场(放被动对象的测试要带跳跃的角色脚本与自己排的技能槽)。
    /// <paramref name="job"/> 给了就装上这个职业的档案(枪手:走带上下文的伤害;鬼剑士 0:走旧路径;<see cref="JobCombatGate.None"/>:没有档案)。
    /// </summary>
    public static RoomCombatTests.Arena Arena(int job, int monsterCount = 1, int defenderLevel = 60, bool boss = false, bool frozen = true, string chr = null,
        Func<GameData, HeroSkills> skillsFactory = null)
    {
        var panel = new HeroPanel(10, 50, 100, new EquipmentStats(30, 20, -1000f, -1000f));
        var spawns = new List<(int X, int Y)>();
        for (int i = 0; i < monsterCount; i++)
        {
            spawns.Add((340, 100));
        }
        var arena = new RoomCombatTests.Arena(spawns, new[] { Physical(), Physical(), Physical() }, hp: 1000, frozen: frozen, chr: chr, heroPanel: panel, damageConstants: Constants(),
            defense: new DefenderPanel { Level = defenderLevel }, monsterLevel: defenderLevel, monsterBoss: boss, skillsFactory: skillsFactory);
        if (job != JobCombatGate.None)
        {
            arena.Session.UseJobProfile(JobCombatProfile.For(job));
        }
        return arena;
    }

    /// <summary>
    /// 从一份标准的空中子弹配方改出"伤害信息换成 <paramref name="strike"/>"的配方(夹具里的子弹只带 [damage bonus],公式伤害落在下限 1 点,看不出倍率)。
    /// </summary>
    public static HeroProjectileTemplate WithStrike(HeroProjectileTemplate template, HeroStrikeInfo strike)
    {
        ProjectileTemplate f = template.Flight;
        return new HeroProjectileTemplate(new ProjectileTemplate(f.Ani, f.AniPath, strike, f.Particle, f.ObjectLifeMs, f.DestroyOnAnimationEnd),
            template.PitchDegrees, template.YawDegrees, template.ScatterDiameterDegrees);
    }

    /// <summary>
    /// 在 (<paramref name="x"/>, 100, 20) 放一颗朝右的子弹(第一步飞到 x + 10,攻击框与 x = 340 的怪物受击框 [310, 350] 相交),带指定的出身。
    /// </summary>
    public static HeroProjectile Bullet(HeroProjectileTemplate template, HeroShotOrigin origin, double x = 300)
    {
        var shot = new HeroProjectile(template, 0, x, 100, 20, false);
        shot.Origin = origin;
        return shot;
    }

    /// <summary>放进一颗子弹、走一步,返回这一步新增的伤害总数(0 = 没打中)。</summary>
    public static long Fire(RoomCombatTests.Arena arena, HeroProjectile shot)
    {
        long before = arena.Session.TotalDamage;
        Assert.True(arena.Session.AddHeroShot(shot));
        arena.Steps(1);
        return arena.Session.TotalDamage - before;
    }

    // ------------------------------------------------------------------ 指纹(逐步对比两个会话)

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>一步结束时的指纹:主角位置与动作、子弹(位置、角度、枪种、空中或地面)、特效(路径与位置)、命中数、怪物血量、这一步放出来的每条声音。</summary>
    public static string Print(RoomCombatSession s, List<SoundCue> cues)
    {
        TownHero h = s.Hero;
        var b = new StringBuilder();
        b.Append("hero ").Append(F(h.X)).Append(' ').Append(F(h.Y)).Append(' ').Append(F(h.Z)).Append(' ').Append(h.Motion).Append(' ').Append(h.CurrentFrame)
            .Append(h.FacingLeft ? " L" : " R");
        b.Append(" | shots ").Append(s.HeroShotsFired).Append('/').Append(s.HeroShots.Count).Append(" | hits ").Append(s.Hits).Append(" | dmg ").Append(s.TotalDamage);
        foreach (HeroProjectile shot in s.HeroShots)
        {
            b.Append(" | b ").Append(F(shot.X)).Append(' ').Append(F(shot.Y)).Append(' ').Append(F(shot.Z)).Append(' ').Append(F(shot.YawDegrees)).Append(' ')
                .Append(F(shot.LaunchPitchDegrees)).Append(' ').Append(shot.Gun).Append(shot.Ground ? " g" : " a");
        }
        foreach (AnimatedEffect e in s.Effects)
        {
            b.Append(" | fx ").Append(e.Path).Append(' ').Append(F(e.X)).Append(' ').Append(F(e.Y)).Append(' ').Append(F(e.Z));
        }
        foreach (MonsterActor m in s.Monsters)
        {
            b.Append(" | mon ").Append(m.Hp);
        }
        foreach (SoundCue c in cues)
        {
            b.Append(" | snd ").Append(c.Key).Append(' ').Append(c.Kind);
        }
        return b.ToString();
    }
}
