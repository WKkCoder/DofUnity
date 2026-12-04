using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check feel:神枪手线 M3b-1("手感层":圆形散布、枪口火光、火枪烟尘、枪械固定标签声)的本机数据核对。
/// <list type="bullet">
/// <item>静态一节(与职业无关,对枪资料表里每一种 [sub type] 在 0 到 4 的枪):三个姿势(上射、下射、跳射)的火光动画都读得到且有时长;火枪的四个烟尘动画(三个小烟、一个大烟)读得到;
/// 四个固定标签(挥枪、抓枪、起手、收枪)在 audio.xml 里都有、各自展开成至少一条声音事件、事件指向的文件存在;上射、下射、跳射三份 .ptl 各有没有圆形散布项(只打印有或没有,不打印直径);
/// 带圆形散布项的:用固定种子的客户端同款线性同余随机源抽 <see cref="DrawCount"/> 次,偏移与偏角全都不超过一半直径、不是全 0、随机数调用次数对(每次抽 2 次,一半直径为 0 时 1 次)。</item>
/// <item>会话一节(枪资料表里每一种 0 到 4 的枪 × 枪手 2 与女枪手 5,各取一把这个职业能穿、副本里每个动作都画得全的武器,经联网主角进度穿上、造空的副本房间会话):
/// 地面上射与下射各按住攻击键走完一轮(放行 = 普通发 + 终结弹),空中起跳后一直按着攻击键到落地:每发恰好一个火光(个数等于开枪数等于放行次数),火光路径是"姿势 × 枪种"那一份,位置是放行时主角位置加火光位置表的偏移
/// (终结弹与右手相位的附加、朝向镜像),速率是放行时主角动画的速率;火枪每发另有小烟与大烟各一个(位置在同一帧火光的基点上加烟尘偏移),其它枪没有;动画读不到的计数为 0;
/// 散布随机源(注入固定种子、会计数)被问的次数:没有圆形项的 .ptl 一次也不问,有的话每颗子弹 2 次,每颗子弹的偏移都不超过一半直径、方位角在 [0, 360)、滚转 = 90 − 方位角;
/// 固定声:地面一轮里挥枪与抓枪的标签都放过、空中一跳起手与收枪的标签各放一次,没有串进别的种类的标签;火枪另跑一轮关掉附加特效(<see cref="RoomCombatSession.GunExtraEffects"/>)的:火光照放、烟尘一个也没有;
/// 枪种不在 0 到 4 的特殊行:没有火光、没有附加特效、没有"读不到"的计数(设计上就没有)。</item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、毫秒数、有或没有与枚举词;<b>不输出路径、标签名、物品编号、圆形直径与任何来自本机数据的数值</b>(个数是事件个数,只在终端看,不要抄进入库的文件)。
/// 规则来自私有调研 N-1(火光位置表)与 N-2(取样规则、固定标签声、附加特效);火光速率、不跟随主角、烟尘速率、附加特效缺省开关等标【推】或【占位】的项,这里只验证"实现与规则一致",不验证手感。
/// <para>
/// 关于随机:<c>ground</c> 与 <c>shoot</c> 的弹道、命中探测一律把会话的散布随机源换成恒返回 0 的(<see cref="GunnerShoot.NoScatter"/>:方位角 0、偏角 0 → 偏移 0),
/// 子弹的飞行与 .ptl 配方逐步一致、命中只由位置决定,判据一条没放宽,结果与 M3b-1 之前逐项相同;散布本身只在这一个子命令里核对。
/// </para>
/// </summary>
internal static class GunnerFeel
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>固定种子的散布抽样次数(每个带圆形项的 .ptl 抽这么多次)。</summary>
    internal const int DrawCount = 2000;

    /// <summary>散布抽样用的固定种子(随手取的数,没有含义)。</summary>
    internal const uint DrawSeed = 1000003u;

    /// <summary>会话里散布随机源的固定种子(随手取的数,没有含义)。</summary>
    internal const uint SessionDrawSeed = 7000001u;

    /// <summary>探测开始前先站稳的步数(让攻速属性落实)。</summary>
    private const int SettleSteps = 3;

    /// <summary>地面按住攻击键最多看多少步(30 秒;一轮走不完说明链卡住了)。</summary>
    private const int MaxChainSteps = 3000;

    /// <summary>起跳后最多等多少步主角才离地。</summary>
    private const int MaxJumpSteps = 150;

    /// <summary>起跳之后最多看多少步(7 秒)。</summary>
    private const int MaxAirSteps = 700;

    /// <summary>落地之后再多看几步:把收枪声与最后的特效收齐。</summary>
    private const int TailSteps = 10;

    /// <summary>位置比对的容差(像素;两边是同一份表,只差浮点误差)。</summary>
    private const double Tolerance = 1e-6;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static readonly GunnerFlashPose[] Poses = { GunnerFlashPose.Up, GunnerFlashPose.Down, GunnerFlashPose.Jump };

    private static readonly GunnerFixedSound[] Sounds = { GunnerFixedSound.Swing, GunnerFixedSound.Grab, GunnerFixedSound.Draw, GunnerFixedSound.Holster };

    // ------------------------------------------------------------------ 散布抽样(纯函数)

    /// <summary>固定种子的随机源,会数自己被问了几次(.ptl 没有圆形项时该是 0 次)。</summary>
    internal sealed class ScatterSource
    {
        private uint _seed;

        public ScatterSource(uint seed)
        {
            _seed = seed;
        }

        /// <summary>被问了几次。</summary>
        public int Calls { get; private set; }

        /// <summary><c>rand(n)</c>:[0, n) 的整数(与会话自己的散布随机源同形:客户端同款线性同余,取模)。</summary>
        public int Next(int bound)
        {
            Calls++;
            int r = ClientRandom.Next(ref _seed);
            return bound > 0 ? r % bound : 0;
        }
    }

    /// <summary>一次固定种子抽样的统计。</summary>
    internal sealed class DrawStats
    {
        public int Count;
        public int MaxRadius;
        public int MaxYaw;
        public int MaxPitch;

        /// <summary>偏移(水平或俯仰)不是 0 的次数。</summary>
        public int NonZero;

        /// <summary>方位角超出 [0, 360) 或滚转不是 90 − 方位角的次数(该是 0)。</summary>
        public int Malformed;

        /// <summary>随机源被问的次数。</summary>
        public int Calls;
    }

    /// <summary>一半直径:原版的偏角上限 = 直径 ÷ 2(整数除法)。</summary>
    internal static int Half(int diameter) => diameter / 2;

    /// <summary>每颗子弹抽几次随机数:没有一半直径(直径 1)或一半直径超出累积表时只抽方位角 1 次,否则 2 次;直径不是正数不抽。</summary>
    internal static int CallsPerShot(int diameter)
    {
        if (diameter <= 0)
        {
            return 0;
        }
        int half = Half(diameter);
        return half >= 1 && half < GunnerScatter.TableLength ? 2 : 1;
    }

    /// <summary>
    /// 用固定种子抽 <paramref name="count"/> 次(<see cref="GunnerScatter.Sample"/>),统计偏移、偏角、非零次数与随机数调用次数。
    /// <paramref name="sampler"/> 缺省就是产品里的抽样;测试可以换一份故意做坏的,看四条判据各自报不报。
    /// </summary>
    internal static DrawStats DrawMany(int diameter, uint seed, int count, Func<int, Func<int, int>, ScatterOffset>? sampler = null)
    {
        sampler ??= GunnerScatter.Sample;
        var source = new ScatterSource(seed);
        var stats = new DrawStats { Count = count };
        for (int i = 0; i < count; i++)
        {
            ScatterOffset o = sampler(diameter, source.Next);
            stats.MaxRadius = Math.Max(stats.MaxRadius, o.Radius);
            stats.MaxYaw = Math.Max(stats.MaxYaw, Math.Abs(o.Yaw));
            stats.MaxPitch = Math.Max(stats.MaxPitch, Math.Abs(o.Pitch));
            if (o.Yaw != 0 || o.Pitch != 0)
            {
                stats.NonZero++;
            }
            // 直径不是正数时根本没抽(返回 default,滚转 0 不是"90 减方位角"):不算格式不对
            if (diameter > 0 && (o.Azimuth < 0 || o.Azimuth >= GunnerScatter.AzimuthCount || o.Roll != GunnerScatter.RollBase - o.Azimuth))
            {
                stats.Malformed++;
            }
        }
        stats.Calls = source.Calls;
        return stats;
    }

    /// <summary>
    /// 抽样的统计该满足的四条:偏角与两个偏移都不超过一半直径、不是全 0、方位角与滚转格式对、随机数调用次数 = 次数 × 每颗子弹的调用数。
    /// 说明里只写是哪一条,不写直径与偏角的数值(它们来自本机数据)。
    /// </summary>
    internal static List<(bool Ok, string What)> DrawChecks(DrawStats s, int diameter, string name)
    {
        int half = Half(diameter);
        return new List<(bool Ok, string What)>
        {
            (s.MaxRadius <= half && s.MaxYaw <= half && s.MaxPitch <= half, name + " 固定种子抽 " + s.Count + " 次:偏角或偏移超过了一半直径"),
            (s.NonZero > 0, name + " 固定种子抽 " + s.Count + " 次:偏移全是 0"),
            (s.Malformed == 0, name + " 固定种子抽 " + s.Count + " 次:方位角不在 0 到 359、或滚转不是 90 减方位角(" + s.Malformed + " 次)"),
            (s.Calls == s.Count * CallsPerShot(diameter), name + " 固定种子抽 " + s.Count + " 次:随机数调用 " + s.Calls + " 次,该是每次 " + CallsPerShot(diameter) + " 次"),
        };
    }

    // ------------------------------------------------------------------ 探测(不依赖数据来源:合成数据的测试也用)

    /// <summary>一个新出现的火光或附加特效(<see cref="Probe"/> 逐步观察到的),连同出现那一步主角的状态。</summary>
    internal sealed class EffectObs
    {
        public int Step;
        public string Path = string.Empty;
        public double X, Y, Z;
        public bool FacingLeft;
        public double Rate;

        /// <summary>出现那一步结束时主角的位置、朝向。</summary>
        public double HeroX, HeroY, HeroZ;
        public bool HeroFacingLeft;

        /// <summary>出现那一步主角最近一次放行的步种类、姿势与(空中)手;速率该是的值(放行时主角记下的 <see cref="TownHero.GroundShotReleaseRate"/> 或 <see cref="TownHero.AirShotReleaseRate"/>)。</summary>
        public GroundShotStep ReleaseStep;
        public GroundStance ReleaseStance;
        public int Hand;
        public double ExpectedRate;
    }

    /// <summary>一段探测(地面一轮、或空中一跳)的观察。</summary>
    internal sealed class FeelObs
    {
        /// <summary>探测在步数上限之前没走完(地面没放够、空中没离地或没落地)。</summary>
        public bool TimedOut;

        /// <summary>主角放行了几次(地面累计放行、空中累计放行,探测起算)。</summary>
        public int Releases;

        /// <summary>会话的开枪计数增加了几枪;场上新出现了几颗子弹。</summary>
        public int Fired;
        public int Bullets;

        /// <summary>会话的火光、附加特效、读不到的计数器增量。</summary>
        public long PlacedFlashes;
        public long PlacedExtras;
        public long Missing;

        /// <summary>散布随机源被问了几次。</summary>
        public int Draws;

        public readonly List<EffectObs> FlashEffects = new();
        public readonly List<EffectObs> ExtraEffects = new();
        public readonly List<ScatterOffset> Scatters = new();

        /// <summary>过程中放出的全部声音标签(按先后)。</summary>
        public readonly List<string> SoundKeys = new();
    }

    /// <summary>核对要对照的东西:性别、枪种、姿势(决定火光路径)、期望的放行次数(0 = 不核对次数)、附加特效闸门、配方有没有圆形项与直径。</summary>
    internal sealed class FeelExpect
    {
        public bool Female;
        public int Gun;
        public GunnerFlashPose Pose;
        public int Releases;
        public bool GateOn = true;
        public bool Scatters;
        public int Diameter;
    }

    /// <summary>逐步观察会话:新出现的火光与烟尘特效、新子弹(含它的散布)、放出的声音标签。</summary>
    private sealed class Watch
    {
        private readonly RoomCombatSession _session;
        private readonly FeelObs _obs;
        private readonly bool _air;
        private readonly HashSet<AnimatedEffect> _effects = new();
        private readonly HashSet<HeroProjectile> _bullets = new();
        private readonly List<SoundCue> _cues = new();

        public Watch(RoomCombatSession session, FeelObs obs, bool air)
        {
            _session = session;
            _obs = obs;
            _air = air;
            foreach (AnimatedEffect e in session.Effects)
            {
                _effects.Add(e);
            }
            foreach (HeroProjectile b in session.HeroShots)
            {
                _bullets.Add(b);
            }
        }

        public void After(int step)
        {
            TownHero h = _session.Hero;
            foreach (AnimatedEffect e in _session.Effects)
            {
                if (!_effects.Add(e))
                {
                    continue;
                }
                bool flash = e.Path.StartsWith(GunnerMuzzleFlash.FlashDirectory, StringComparison.Ordinal);
                bool smoke = e.Path.StartsWith(GunnerMuzzleFlash.SmokeDirectory, StringComparison.Ordinal);
                if (!flash && !smoke)
                {
                    continue;
                }
                var o = new EffectObs
                {
                    Step = step, Path = e.Path, X = e.X, Y = e.Y, Z = e.Z, FacingLeft = e.FacingLeft, Rate = e.Rate,
                    HeroX = h.X, HeroY = h.Y, HeroZ = h.Z, HeroFacingLeft = h.FacingLeft,
                    ReleaseStep = h.GroundShotReleaseStep, ReleaseStance = h.GroundShotReleaseStance, Hand = h.AirShotReleaseHand,
                    ExpectedRate = _air ? h.AirShotReleaseRate : h.GroundShotReleaseRate,
                };
                (flash ? _obs.FlashEffects : _obs.ExtraEffects).Add(o);
            }
            foreach (HeroProjectile b in _session.HeroShots)
            {
                if (_bullets.Add(b))
                {
                    _obs.Bullets++;
                    _obs.Scatters.Add(b.Scatter);
                }
            }
            _cues.Clear();
            _session.DrainSounds(_cues);
            foreach (SoundCue c in _cues)
            {
                _obs.SoundKeys.Add(c.Key);
            }
        }
    }

    /// <summary>
    /// 在会话里按住攻击键走地面链,直到主角放行了 <paramref name="releases"/> 次(一轮 = 普通发 + 终结弹):<paramref name="down"/> 为真从第 1 步起一直按着 ↓(下射)。
    /// 会话的散布随机源在这里换成固定种子、会计数的(<see cref="SessionDrawSeed"/>);会话该是空房间。观察放在返回值里。
    /// </summary>
    internal static FeelObs ProbeGround(RoomCombatSession session, int releases, bool down)
    {
        var obs = new FeelObs();
        var source = new ScatterSource(SessionDrawSeed);
        session.ScatterRandom = source.Next;
        TownHero hero = session.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            session.SkillsHeld = SkillKeys.None;
            session.Update(StepMs, 0, 0, false, false);
        }
        long releasesBefore = hero.GroundShotReleases;
        int firedBefore = session.HeroShotsFired;
        long flashesBefore = session.MuzzleFlashesPlaced;
        long extrasBefore = session.MuzzleExtrasPlaced;
        long missingBefore = session.MuzzleEffectsMissing;
        var watch = new Watch(session, obs, air: false);
        bool done = false;
        for (int step = 0; step < MaxChainSteps && !done; step++)
        {
            session.SkillsHeld = SkillKeys.Attack;
            session.Update(StepMs, 0, down && step > 0 ? 1 : 0, step == 0, false);
            watch.After(step);
            done = hero.GroundShotReleases - releasesBefore >= releases;
        }
        session.SkillsHeld = SkillKeys.None;
        obs.TimedOut = !done;
        Finish(obs, session, source, releasesBefore, hero.GroundShotReleases, firedBefore, flashesBefore, extrasBefore, missingBefore);
        return obs;
    }

    /// <summary>
    /// 在会话里让主角起跳、离地后每一步都按攻击键直到落地(落地后松开),再多看几步:一跳里开完空中序列。散布随机源同 <see cref="ProbeGround"/>;会话该是空房间。
    /// </summary>
    internal static FeelObs ProbeAir(RoomCombatSession session)
    {
        var obs = new FeelObs();
        var source = new ScatterSource(SessionDrawSeed);
        session.ScatterRandom = source.Next;
        TownHero hero = session.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            session.SkillsHeld = SkillKeys.None;
            session.Update(StepMs, 0, 0, false, false);
        }
        long releasesBefore = hero.AirShotReleases;
        int firedBefore = session.HeroShotsFired;
        long flashesBefore = session.MuzzleFlashesPlaced;
        long extrasBefore = session.MuzzleExtrasPlaced;
        long missingBefore = session.MuzzleEffectsMissing;
        session.Update(StepMs, 0, 0, false, true);
        for (int i = 0; i < MaxJumpSteps && hero.Z <= 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        if (hero.Z <= 0)
        {
            obs.TimedOut = true;
            Finish(obs, session, source, releasesBefore, hero.AirShotReleases, firedBefore, flashesBefore, extrasBefore, missingBefore);
            return obs;
        }
        var watch = new Watch(session, obs, air: true);
        int tail = 0;
        bool landed = false;
        for (int step = 0; step < MaxAirSteps; step++)
        {
            session.Update(StepMs, 0, 0, hero.Z > 0, false);
            watch.After(step);
            if (hero.Z <= 0)
            {
                landed = true;
            }
            if (landed && ++tail >= TailSteps)
            {
                break;
            }
        }
        obs.TimedOut = !landed;
        Finish(obs, session, source, releasesBefore, hero.AirShotReleases, firedBefore, flashesBefore, extrasBefore, missingBefore);
        return obs;
    }

    private static void Finish(FeelObs obs, RoomCombatSession session, ScatterSource source, long releasesBefore, long releasesAfter, int firedBefore, long flashesBefore, long extrasBefore,
        long missingBefore)
    {
        obs.Releases = (int)(releasesAfter - releasesBefore);
        obs.Fired = session.HeroShotsFired - firedBefore;
        obs.PlacedFlashes = session.MuzzleFlashesPlaced - flashesBefore;
        obs.PlacedExtras = session.MuzzleExtrasPlaced - extrasBefore;
        obs.Missing = session.MuzzleEffectsMissing - missingBefore;
        obs.Draws = source.Calls;
    }

    // ------------------------------------------------------------------ 把观察与规则对一遍

    private static bool Near(double a, double b) => Math.Abs(a - b) <= Tolerance;

    /// <summary>这个火光该有的世界位置(主角位置 + 火光位置表的偏移,地面按放行的姿势与种类、空中按手);枪种不认识返回 false。</summary>
    private static bool FlashPlace(EffectObs f, FeelExpect e, out double x, out double y, out double z)
    {
        x = y = z = 0.0;
        double dx, dy, dz;
        bool known = e.Pose == GunnerFlashPose.Jump
            ? GunnerMuzzleFlash.AirFlashOffset(e.Female, e.Gun, f.Hand == 1, f.HeroFacingLeft, out dx, out dy, out dz)
            : GunnerMuzzleFlash.GroundFlashOffset(e.Female, e.Pose == GunnerFlashPose.Down, e.Gun, f.ReleaseStep == GroundShotStep.Finisher, f.HeroFacingLeft, out dx, out dy, out dz);
        if (!known)
        {
            return false;
        }
        x = f.HeroX + dx;
        y = f.HeroY + dy;
        z = f.HeroZ + dz;
        return true;
    }

    private static bool FlashesPlacedRight(FeelObs r, FeelExpect e)
    {
        foreach (EffectObs f in r.FlashEffects)
        {
            if (!FlashPlace(f, e, out double x, out double y, out double z) || !Near(f.X, x) || !Near(f.Y, y) || !Near(f.Z, z) || f.FacingLeft != f.HeroFacingLeft)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>每个火光那一步恰好跟着两个烟尘(先小烟后大烟),路径与"同一帧火光的基点 + 烟尘偏移"都对,速率 1.0(占位)。</summary>
    private static bool SmokesPlacedRight(FeelObs r, FeelExpect e)
    {
        foreach (EffectObs f in r.FlashEffects)
        {
            List<EffectObs> mine = r.ExtraEffects.Where(x => x.Step == f.Step).ToList();
            if (mine.Count != 2)
            {
                return false;
            }
            for (int k = 0; k < 2; k++)
            {
                bool large = k == 1;
                if (!GunnerMuzzleFlash.SmokeOffset(e.Pose, large, f.HeroFacingLeft, out double dx, out double dy, out double dz))
                {
                    return false;
                }
                EffectObs s = mine[k];
                if (s.Path != GunnerMuzzleFlash.SmokePath(e.Pose, large) || !Near(s.X, f.X + dx) || !Near(s.Y, f.Y + dy) || !Near(s.Z, f.Z + dz) || !Near(s.Rate, 1.0))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static int Count(IEnumerable<string> keys, string tag) => tag == null ? 0 : keys.Count(k => string.Equals(k, tag, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 把一段探测的观察对一遍。每一项返回(通过与否,说明);说明里不写路径、标签与数据里的数值,只写个数。
    /// <paramref name="ground"/> 为真时对地面一轮(挥枪与抓枪标签都放过),否则对空中一跳(起手与收枪的标签各一次)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckProbe(FeelObs r, FeelExpect e, bool ground, string name)
    {
        var c = new List<(bool Ok, string What)>();
        c.Add((!r.TimedOut, name + " 探测在步数上限之前没有走完"));
        c.Add((r.Releases > 0, name + " 一枪也没有开出"));
        if (r.Releases <= 0)
        {
            return c;
        }
        if (e.Releases > 0)
        {
            c.Add((r.Releases == e.Releases, name + " 放行了 " + r.Releases + " 次,该是 " + e.Releases));
        }
        c.Add((r.Fired == r.Releases && r.Bullets == r.Fired, name + " 开枪 " + r.Fired + " 枪、场上新出现 " + r.Bullets + " 颗子弹,放行 " + r.Releases + " 次,三个数该相等"));
        // 火光:每发一个,个数、路径、位置、朝向、速率
        c.Add((r.PlacedFlashes == r.Fired, name + " 放出的火光 " + r.PlacedFlashes + " 个,该是每发一个(开了 " + r.Fired + " 枪)"));
        c.Add((r.FlashEffects.Count == r.PlacedFlashes, name + " 会话数到放出 " + r.PlacedFlashes + " 个火光,场上新出现 " + r.FlashEffects.Count + " 个"));
        c.Add((r.Missing == 0, name + " 有 " + r.Missing + " 个特效因动画读不到而没放出"));
        string flashPath = GunnerMuzzleFlash.FlashPath(e.Pose, e.Gun);
        c.Add((flashPath != null && r.FlashEffects.All(f => f.Path == flashPath), name + " 有火光的动画不是该姿势该枪种的那一份"));
        if (ground)
        {
            GroundStance stance = e.Pose == GunnerFlashPose.Down ? GroundStance.Down : GroundStance.Up;
            c.Add((r.FlashEffects.All(f => f.ReleaseStance == stance), name + " 有火光出现时主角放行的姿势不是探测要的上或下"));
        }
        c.Add((FlashesPlacedRight(r, e), name + " 有火光的位置不是 放行时主角位置 + 火光位置表的偏移(终结弹或右手另加一份、面朝左镜像),或朝向与主角不一致"));
        c.Add((r.FlashEffects.All(f => Near(f.Rate, f.ExpectedRate)), name + " 有火光的播放速率不是放行时主角动画的速率"));
        // 枪种附加特效
        bool extras = e.GateOn && GunnerMuzzleFlash.HasSmoke(e.Gun);
        long expectedExtras = extras ? 2L * r.Fired : 0L;
        c.Add((r.PlacedExtras == expectedExtras && r.ExtraEffects.Count == expectedExtras, name + " 放出的附加特效 " + r.PlacedExtras + " 个(场上新出现 " + r.ExtraEffects.Count + " 个),该是 " + expectedExtras
            + (extras ? "(火枪每发小烟与大烟各一个)" : e.GateOn ? "(这种枪没有附加特效)" : "(附加特效的闸门关着)")));
        if (extras)
        {
            c.Add((SmokesPlacedRight(r, e), name + " 的烟尘不是 每个火光跟着先小烟后大烟、路径与基点偏移都对、速率 1.0"));
        }
        // 散布
        if (e.Scatters)
        {
            int half = Half(e.Diameter);
            c.Add((r.Draws == r.Bullets * CallsPerShot(e.Diameter), name + " 的散布随机数被问了 " + r.Draws + " 次,该是每颗子弹 " + CallsPerShot(e.Diameter) + " 次(共 " + r.Bullets + " 颗)"));
            c.Add((r.Scatters.All(s => s.Radius >= 0 && s.Radius <= half && Math.Abs(s.Yaw) <= half && Math.Abs(s.Pitch) <= half),
                name + " 有子弹的散布偏角或偏移超过一半直径"));
            c.Add((r.Scatters.All(s => s.Azimuth >= 0 && s.Azimuth < GunnerScatter.AzimuthCount && s.Roll == GunnerScatter.RollBase - s.Azimuth), name + " 有子弹的方位角或滚转格式不对"));
        }
        else
        {
            c.Add((r.Draws == 0, name + " 的 .ptl 没有圆形散布项,散布随机数却被问了 " + r.Draws + " 次"));
            c.Add((r.Scatters.All(s => s.Yaw == 0 && s.Pitch == 0 && s.Radius == 0), name + " 的 .ptl 没有圆形散布项,子弹却带了散布偏移"));
        }
        // 固定声
        string swing = GunnerFixedSounds.Tag(e.Gun, GunnerFixedSound.Swing);
        string grab = GunnerFixedSounds.Tag(e.Gun, GunnerFixedSound.Grab);
        string draw = GunnerFixedSounds.Tag(e.Gun, GunnerFixedSound.Draw);
        string holster = GunnerFixedSounds.Tag(e.Gun, GunnerFixedSound.Holster);
        int nSwing = Count(r.SoundKeys, swing), nGrab = Count(r.SoundKeys, grab), nDraw = Count(r.SoundKeys, draw), nHolster = Count(r.SoundKeys, holster);
        if (ground)
        {
            c.Add((nSwing >= 1 && nGrab >= 1, name + " 一轮里挥枪声放了 " + nSwing + " 次、抓枪声放了 " + nGrab + " 次,各该至少 1 次"));
            c.Add((nDraw == 0 && nHolster == 0, name + " 地面一轮里放了空中序列的起手声或收枪声"));
        }
        else
        {
            c.Add((nDraw == 1 && nHolster == 1, name + " 一跳里起手声放了 " + nDraw + " 次、收枪声放了 " + nHolster + " 次,各该恰好 1 次"));
            c.Add((nSwing == 0 && nGrab == 0, name + " 空中一跳里放了地面链的挥枪声或抓枪声"));
        }
        int foreign = r.SoundKeys.Count(k => IsFixedTagShape(k) && !string.Equals(k, swing, StringComparison.OrdinalIgnoreCase) && !string.Equals(k, grab, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(k, draw, StringComparison.OrdinalIgnoreCase) && !string.Equals(k, holster, StringComparison.OrdinalIgnoreCase));
        c.Add((foreign == 0, name + " 放出了 " + foreign + " 条别的枪种的固定声标签"));
        return c;
    }

    /// <summary>这个声音标签是不是"某种枪的固定声标签"的形状(前缀 + 名字,忽略大小写;开枪声、命中声等别的标签不算)。</summary>
    internal static bool IsFixedTagShape(string key)
    {
        foreach (string prefix in new[] { GunnerFixedSounds.GunPrefix, GunnerFixedSounds.BowgunPrefix })
        {
            foreach (string tagName in new[] { GunnerFixedSounds.SwingName, GunnerFixedSounds.GrabName, GunnerFixedSounds.DrawName, GunnerFixedSounds.HolsterName })
            {
                if (string.Equals(key, prefix + tagName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 枪种不在 0 到 4 的特殊行:没有火光、没有附加特效、没有"读不到"的计数(设计上就没有),固定声也静音(四种声音都没有标签、过程中没放出任何固定声形状的标签)。
    /// <paramref name="r"/> 是对它跑的一段探测。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckUnknownGun(FeelObs r, int gun, string name)
    {
        var c = new List<(bool Ok, string What)>();
        c.Add((r.PlacedFlashes == 0 && r.PlacedExtras == 0 && r.Missing == 0 && r.FlashEffects.Count == 0 && r.ExtraEffects.Count == 0,
            name + " 枪种不在 0 到 4 之内,却放了 " + r.PlacedFlashes + " 个火光、" + r.PlacedExtras + " 个附加特效、记了 " + r.Missing + " 个读不到"));
        int tags = Sounds.Count(s => GunnerFixedSounds.Tag(gun, s) != null);
        int played = r.SoundKeys.Count(IsFixedTagShape);
        c.Add((tags == 0 && played == 0, name + " 枪种不在 0 到 4 之内,固定声却不是静音(有标签的声音 " + tags + " 种、放出固定声标签 " + played + " 条)"));
        return c;
    }

    // ------------------------------------------------------------------ 静态一节:动画、标签、散布项

    /// <summary>一个动画读得到、有帧、有时长。</summary>
    internal static bool AnimationReadable(DnfAssets assets, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }
        AnimatedEffect? effect = AnimatedEffect.Create(assets, path, 0.0, 0.0, 0.0, false);
        return effect != null && effect.DurationMs > 0;
    }

    /// <summary>
    /// 一个固定标签:audio.xml 里有、展开出至少一条声音事件、标签可能用到的每个声音文件(RANDOM 的每一项、GROUP 的每一项)都存在。
    /// 返回(有条目, 展开出的事件数, 文件都在)。事件数是个数,只在终端看。
    /// </summary>
    internal static (bool Has, int Events, bool FilesExist) TagExpansion(AudioCatalog catalog, Func<string, bool> fileExists, string? tag)
    {
        if (string.IsNullOrEmpty(tag) || !catalog.Contains(tag))
        {
            return (false, 0, false);
        }
        List<ResolvedSound> events = catalog.Resolve(tag, () => 0.0);
        List<string> files = catalog.CollectFiles(tag);
        return (true, events.Count, events.Count > 0 && files.Count > 0 && files.All(fileExists));
    }

    private static HeroProjectileTemplate? LoadSlot(DnfAssets assets, GameData data, string? path)
    {
        return string.IsNullOrEmpty(path) ? null : HeroProjectileTemplate.Load(assets, data, path, new HeroStrikeInfo(0, 0, false));
    }

    private static string YesNo(bool value) => value ? "有" : "没有";

    private static void CheckStatic(DnfAssets assets, GameData data, SoundLibrary lib, GunInfoTable table, GunnerShoot.Tally tally)
    {
        tally.Check(lib.HasCatalog, "数据目录里没有 audio.xml,固定标签没法核对");
        int guns = 0;
        int anyScatter = 0;
        foreach (GunInfoRow row in table.Rows)
        {
            if (row.SubType < 0 || row.SubType > GunnerMuzzleFlash.MaxSubType)
            {
                continue;
            }
            guns++;
            string name = "枪 " + row.SubType;
            int flashes = Poses.Count(p => AnimationReadable(assets, GunnerMuzzleFlash.FlashPath(p, row.SubType)));
            tally.Check(flashes == Poses.Length, name + " 的火光动画只读得到 " + flashes + "/" + Poses.Length + " 个姿势(读不到、没有帧或没有时长)");
            string smokeText = "没有烟尘";
            if (GunnerMuzzleFlash.HasSmoke(row.SubType))
            {
                int smokes = Poses.Count(p => AnimationReadable(assets, GunnerMuzzleFlash.SmokePath(p, false))) + (AnimationReadable(assets, GunnerMuzzleFlash.SmokePath(GunnerFlashPose.Up, true)) ? 1 : 0);
                tally.Check(smokes == Poses.Length + 1, name + " 的烟尘动画只读得到 " + smokes + "/" + (Poses.Length + 1) + " 个(三个小烟与一个大烟)");
                smokeText = "烟尘 " + smokes + "/" + (Poses.Length + 1);
            }
            int tagsHas = 0, tagsPlayable = 0, events = 0;
            foreach (GunnerFixedSound sound in Sounds)
            {
                (bool has, int n, bool files) = TagExpansion(lib.Catalog, lib.Exists, GunnerFixedSounds.Tag(row.SubType, sound));
                tagsHas += has ? 1 : 0;
                tagsPlayable += files ? 1 : 0;
                events += n;
            }
            tally.Check(lib.HasCatalog && tagsHas == Sounds.Length, name + " 的固定标签 audio.xml 里只有 " + tagsHas + "/" + Sounds.Length + " 个");
            tally.Check(lib.HasCatalog && tagsPlayable == Sounds.Length, name + " 的固定标签只有 " + tagsPlayable + "/" + Sounds.Length + " 个展开出至少一条声音事件且文件都存在");
            string scatter = string.Empty;
            foreach ((string slot, string? path) in new[] { ("上射", row.UpParticle), ("下射", row.DownParticle), ("跳射", row.JumpParticle) })
            {
                HeroProjectileTemplate? t = LoadSlot(assets, data, path);
                tally.Check(t != null, name + " 的" + slot + "子弹配方读不出");
                bool has = t != null && t.Scatters;
                scatter += (scatter.Length > 0 ? "、" : string.Empty) + slot + YesNo(has) + "圆形项";
                if (!has)
                {
                    continue;
                }
                anyScatter++;
                DrawStats stats = DrawMany(t!.ScatterDiameterDegrees, DrawSeed, DrawCount);
                foreach ((bool ok, string what) in DrawChecks(stats, t.ScatterDiameterDegrees, name + " 的" + slot))
                {
                    tally.Check(ok, what);
                }
            }
            Console.WriteLine("  " + name + ":火光动画 " + flashes + "/" + Poses.Length + ";" + smokeText + ";固定标签 audio.xml 里有 " + tagsHas + "/" + Sounds.Length + "、展开出声音事件共 "
                + events + " 条、文件都在的 " + tagsPlayable + "/" + Sounds.Length + ";" + scatter);
        }
        int special = table.Rows.Count(r => r.SubType < 0 || r.SubType > GunnerMuzzleFlash.MaxSubType);
        tally.Check(guns > 0, "枪资料表里没有一种枪的种类在 0 到 " + GunnerMuzzleFlash.MaxSubType + " 之内,手感层没有可核对的东西");
        tally.Check(anyScatter > 0, "没有一份 .ptl 带圆形散布项:散布在本机数据上读不到(要至少一种枪的一个姿势有)");
        Console.WriteLine("  种类在 0 到 " + GunnerMuzzleFlash.MaxSubType + " 之内的枪 " + guns + " 种、带圆形项的 .ptl 共 " + anyScatter + " 份;特殊行 " + special + " 行(没有火光、固定声静音)");
    }

    // ------------------------------------------------------------------ 命令

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        var watch = Stopwatch.StartNew();
        var tally = new GunnerShoot.Tally();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        using SoundLibrary lib = SoundLibrary.Open(loc.DnfDir);
        GunInfoTable table = data.GunInfo;
        tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        string? mapPath = GunnerShoot.PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        if (table.Count > 0)
        {
            Console.WriteLine("枪的种类 " + table.Count + " 种;房间:怪物 " + monsters + " 只(核对用空房间);种子 " + opts.Seed + ";固定种子抽样 " + DrawCount + " 次");
            Console.WriteLine("静态:");
            CheckStatic(assets, data, lib, table, tally);
            if (mapPath != null)
            {
                var catalog = new ItemCatalog(data);
                var gear = new List<ItemInfo>();
                foreach (int code in catalog.EquipmentCodes())
                {
                    ItemInfo? item = catalog.Get(code);
                    if (item != null && item.IsEquipment)
                    {
                        gear.Add(item);
                    }
                }
                foreach (int job in Jobs)
                {
                    if (opts.JobFilter < 0 || opts.JobFilter == job)
                    {
                        FeelJob(assets, data, table, gear, mapPath, job, opts, tally);
                    }
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static void FeelJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, int job, Options opts, GunnerShoot.Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        AvatarOutfit? baseOutfit = profile?.CreateBaseOutfit(assets);
        tally.Check(profile != null && baseOutfit != null, name + " 没有档案或基础外观读不出");
        if (profile == null || baseOutfit == null)
        {
            return;
        }
        Dictionary<int, ItemInfo> weapons = GunnerShoot.DrawableWeapons(assets, gear, profile, baseOutfit, out int usable, out int drawable);
        Console.WriteLine("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种");
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                if (row.SubType >= 0 && row.SubType <= GunnerMuzzleFlash.MaxSubType)
                {
                    tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                }
                continue;
            }
            CheckGun(assets, data, mapPath, job, row, weapon, opts, tally);
        }
    }

    private static RoomCombatSession? Make(DnfAssets assets, GameData data, string mapPath, int job, ItemInfo weapon, Options opts)
    {
        return GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, GunnerShoot.NoMonsters, scatter: true);
    }

    private static FeelExpect ExpectFor(GunInfoRow row, int job, GunnerFlashPose pose, HeroProjectileTemplate? template, int releases, bool gateOn = true)
    {
        return new FeelExpect
        {
            Female = job == JobCombatProfile.FemaleGunnerJob, Gun = row.SubType, Pose = pose, Releases = releases, GateOn = gateOn,
            Scatters = template != null && template.Scatters, Diameter = template == null ? 0 : template.ScatterDiameterDegrees,
        };
    }

    private static void CheckGun(DnfAssets assets, GameData data, string mapPath, int job, GunInfoRow row, ItemInfo weapon, Options opts, GunnerShoot.Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        bool female = job == JobCombatProfile.FemaleGunnerJob;
        bool standard = row.SubType >= 0 && row.SubType <= GunnerMuzzleFlash.MaxSubType;
        try
        {
            HeroProjectileTemplate? up = LoadSlot(assets, data, row.UpParticle);
            HeroProjectileTemplate? down = LoadSlot(assets, data, row.DownParticle);
            HeroProjectileTemplate? jump = LoadSlot(assets, data, row.JumpParticle);
            RoomCombatSession? probe = Make(assets, data, mapPath, job, weapon, opts);
            tally.Check(probe != null, name + " 造不出空房间会话");
            if (probe == null)
            {
                return;
            }
            tally.Check(probe.JobLookActive && GunnerShoot.WornGunKind(probe.Hero) == row.SubType, name + " 的会话里主角手里不是这种枪(外观链没把武器穿上)");
            probe.Update(StepMs, 0, 0, false, false);
            GroundShotPlan? plan = GunnerGroundShot.PlanFor(row, female, probe.HeroAttackSpeed, data.GunnerRates);
            tally.Check(plan != null, name + " 的节奏方案算不出");
            if (plan == null)
            {
                return;
            }
            int releases = plan.NormalShots + 1;
            var summary = new List<string>();
            foreach ((string label, GunnerFlashPose pose, HeroProjectileTemplate? template) in new[]
            {
                ("地面上射", GunnerFlashPose.Up, up), ("地面下射", GunnerFlashPose.Down, down), ("空中", GunnerFlashPose.Jump, jump),
            })
            {
                RoomCombatSession? s = Make(assets, data, mapPath, job, weapon, opts);
                if (s == null)
                {
                    tally.Check(false, name + " " + label + " 造不出会话");
                    continue;
                }
                bool air = pose == GunnerFlashPose.Jump;
                FeelObs obs = air ? ProbeAir(s) : ProbeGround(s, releases, pose == GunnerFlashPose.Down);
                string where = name + " " + label;
                if (standard)
                {
                    foreach ((bool ok, string what) in CheckProbe(obs, ExpectFor(row, job, pose, template, air ? 0 : releases), !air, where))
                    {
                        tally.Check(ok, what);
                    }
                }
                else
                {
                    foreach ((bool ok, string what) in CheckUnknownGun(obs, row.SubType, where))
                    {
                        tally.Check(ok, what);
                    }
                }
                summary.Add(label + " 放行 " + obs.Releases + "、火光 " + obs.PlacedFlashes + "、附加 " + obs.PlacedExtras + "、读不到 " + obs.Missing + "、散布被问 " + obs.Draws + " 次");
            }
            Console.WriteLine("  枪 " + row.SubType + ":" + string.Join(";", summary));
            if (standard && GunnerMuzzleFlash.HasSmoke(row.SubType))
            {
                // 火枪再跑一轮关掉附加特效闸门的:火光照放,烟尘一个也没有
                RoomCombatSession? off = Make(assets, data, mapPath, job, weapon, opts);
                tally.Check(off != null, name + " 关闸门那一轮造不出会话");
                if (off != null)
                {
                    off.GunExtraEffects = false;
                    FeelObs obs = ProbeGround(off, releases, false);
                    foreach ((bool ok, string what) in CheckProbe(obs, ExpectFor(row, job, GunnerFlashPose.Up, up, releases, gateOn: false), true, name + " 关掉附加特效闸门"))
                    {
                        tally.Check(ok, what);
                    }
                    Console.WriteLine("     关掉附加特效闸门:火光 " + obs.PlacedFlashes + "、附加 " + obs.PlacedExtras);
                }
            }
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }
}
