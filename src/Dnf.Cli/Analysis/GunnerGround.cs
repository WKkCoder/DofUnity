using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check ground:神枪手线 M3a(联网枪手与女枪手在副本里"地面普攻 5 步链":挥击 1 → 连发 → 挥击 2 → 终结弹 → 换弹)的本机数据核对。
/// 对枪资料表(<see cref="GunInfoTable"/>)里的每一种枪 × 每个职业(枪手 2、女枪手 5),各取一把这个职业能穿、副本里每个动作都画得全的武器,经联网主角进度穿上、
/// 用职业档案造副本房间会话(与联网副本宿主同一个入口),然后核对:
/// <list type="bullet">
/// <item>门控:主角挂着地面链的方案委托,五个动作(挥击 1、2 与 [etc motion] 的 0 到 4)都读得到;上射、下射两份子弹配方读得出(速度非负、寿命为正、子弹动画至少一帧带攻击框);
/// 资料表那一行算得出节奏方案;射击动画至少两帧(首帧定住、第 1 帧出弹);</item>
/// <item>按住攻击键,上射朝右、下射朝右、上射朝左各跑一遍:完整一轮的步序列(挥击 1、普通发 × N、挥击 2、终结弹、换弹,再接下一轮的挥击 1)与计数器;
/// 每一步的时长对节奏方案(挥击 = 最后一帧的起点 ÷ 挥击速度;连发 = tB;终结弹 = 终结弹的 tEnd;换弹 = 换弹动画总长 ÷ 换弹速度);放行次数 = 普通发 + 1,
/// 放行时刻 = 步的进入 + tA,放行时射击动画离开首帧;每次放行一颗子弹,出生点 = 主角位置 + 性别 × 姿势的枪口偏移(终结弹再加一份)+ 第一段飞行,配方与朝向对;
/// 枪声(连发 A、终结弹 B)在放行那一步;链里主角没有挪位也没有转身;每颗子弹每一步的位移与配方一致;</item>
/// <item>只点一下:挥击 1 + 一发 + 等到 tEnd 回站立,一共只开一枪,子弹按寿命(或落地、动画播完)消失、不留在场上,日志一行"没打中"(<c>air=0</c>);</item>
/// <item>怪物站在前方:几组"上/下射 × 怪离多远"里每个种子至少有一组打中(怪物挨了一击、总伤害增加、放出伤害数字,打中的子弹同一步消失,每颗只记一次命中,日志行数与命中数对得上);</item>
/// <item>女性的两个节奏系数(<see cref="GunnerRates"/>)在本机数据里读得到:两个都是正数且不是 1.0(只打印通过与否,不打印数值)。</item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、毫秒数、枚举词与通过与否(数值来自本机的数据,只在终端看,不要抄进入库的文件);不输出路径、标签名、物品编号与名字。
/// 规则来自台账 E-517 第 (3)(4)(5) 条;时间核对的容差是两个 10 毫秒步(观察只能精确到步)。弹道的俯仰、命中后的消失、伤害与击退仍是<b>占位</b>,这里不验证它们的手感。
/// </summary>
internal static class GunnerGround
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>时间核对的容差(毫秒):进入一步与放行都只能观察到"在哪一步",两头各差一步。</summary>
    internal const int TimeToleranceMs = 2 * StepMs;

    /// <summary>换弹结束后回站立、再起下一轮要多走一步,容差再宽一步。</summary>
    internal const int ReloadToleranceMs = 3 * StepMs;

    /// <summary>按住攻击键的探测最多看多少步(30 秒;一轮不到这个,走不完说明链卡住了)。</summary>
    private const int MaxHoldSteps = 3000;

    /// <summary>只点一下的探测最多看多少步(15 秒)。</summary>
    private const int MaxTapSteps = 1500;

    /// <summary>探测开始前先站稳的步数(让攻速属性落实)。</summary>
    private const int SettleSteps = 3;

    /// <summary>链结束之后再多看几步:确认没有多出来的枪。</summary>
    private const int TailSteps = 20;

    /// <summary>打怪物时一直按着攻击键的步数(2 秒),之后松开、等链与子弹结束。</summary>
    private const int HitHoldSteps = 200;

    /// <summary>松开之后最多再推多少步。</summary>
    private const int HitDrainSteps = 800;

    /// <summary>位移比对的容差(像素;两边都是同一个公式,只差浮点误差)。</summary>
    private const double Tolerance = 1e-6;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>打中怪物的尝试:怪物站在主角前方多少像素。</summary>
    private static readonly int[] Distances = { 70, 110, 160, 230 };

    /// <summary>按住攻击键各跑一遍的三种情形:标签、姿势、是否朝左(起手那一步按 ←)。</summary>
    private static readonly (string Label, GroundStance Stance, bool Left)[] Variants =
    {
        ("上射朝右", GroundStance.Up, false),
        ("下射朝右", GroundStance.Down, false),
        ("上射朝左", GroundStance.Up, true),
    };

    // ------------------------------------------------------------------ 探测(不依赖数据来源:合成数据的测试也用)

    /// <summary>链里连续的一段"同一步同一计数器"(<see cref="Play"/>)。步号都从按下攻击键的那一步数起(那一步是第 0 步)。</summary>
    internal sealed class SpanObs
    {
        public GroundShotStep Step;
        public int Counter;

        /// <summary>第一次观察到它的那一步。</summary>
        public int FirstStep;

        /// <summary>观察到的步数。</summary>
        public int Steps;

        /// <summary>进入这一步的时刻估计(毫秒,从按下起):第一段是 0,其余是"第一次观察到它的那一步的结束"(误差不到一步)。</summary>
        public long EntryMs;

        /// <summary>这一步播的动画(第一次观察到时取的)。</summary>
        public AniFile? Ani;
    }

    /// <summary>一次放行(开出一枪)的观察。</summary>
    internal sealed class ReleaseObs
    {
        public int Step;
        public GroundShotStep Kind;
        public GroundStance Stance;
        public int Number;

        /// <summary>放行那一步结束时主角的位置与朝向。</summary>
        public double HeroX, HeroY, HeroZ;
        public bool HeroFacingLeft;

        /// <summary>放行前一步(在同一段里)与放行那一步结束时,主角动画显示的帧号;前一步不在同一段里为 -1。</summary>
        public int FrameBefore = -1;
        public int FrameAt;

        /// <summary>这一步场上新出现了几颗子弹,以及第一颗的位置、年龄。</summary>
        public int NewBullets;
        public HeroProjectile? Bullet;
        public double BulletX, BulletY, BulletZ, BulletAgeMs;

        /// <summary>这一步会话放出的全部声音标签。</summary>
        public readonly List<string> Sounds = new();
    }

    /// <summary>一次探测(<see cref="Play"/>)的观察。</summary>
    internal sealed class ChainReport
    {
        /// <summary>地面开枪链起来了(没起来就是近战普攻)。</summary>
        public bool Started;

        /// <summary>探测在步数上限之前没等到该等的结束(按住:下一轮的挥击 1;点一下:链结束且子弹飞完)。</summary>
        public bool TimedOut;

        public int Steps;

        /// <summary>从按下到结束,会话的开枪计数增加了几枪。</summary>
        public int Shots;

        /// <summary>不是放行那一步却出现的新子弹个数(不该有)。</summary>
        public int StrayBullets;

        /// <summary>链第一次回到站立的那一步(-1 是没结束)。</summary>
        public int EndStep = -1;

        /// <summary>链里主角挪过位置或转过身(不该有:链里方向键无效)。</summary>
        public bool MovedOrTurned;

        /// <summary>攻速属性 S 与主角的攻击动画倍率(探测开始时)。</summary>
        public int AttackSpeed;
        public double AttackRate = 1.0;

        /// <summary>每颗子弹每一步的位移都与配方一致。</summary>
        public bool Consistent = true;

        public int FirstMismatchStep;

        /// <summary>开出来的子弹全消失了、并且已经不在场上。</summary>
        public bool Vanished;

        /// <summary>第一颗子弹消失的原因:寿命、落地、动画播完;都不是(或没开枪)时为 null。</summary>
        public string? Cause;

        public double EndAgeMs;

        public readonly List<SpanObs> Spans = new();
        public readonly List<ReleaseObs> Releases = new();

        /// <summary>过程中会话攒下的开枪日志行。</summary>
        public readonly List<string> Log = new();
    }

    /// <summary>核对要对照的东西:节奏方案、性别、姿势、朝向、子弹配方、枪种、职业与行里的两条枪声标签。</summary>
    internal sealed class Expect
    {
        public GroundShotPlan Plan = null!;
        public bool Female;
        public GroundStance Stance;
        public bool FacingLeft;
        public HeroProjectileTemplate Template = null!;
        public int Gun;
        public int Job;
        public string? SoundA;
        public string? SoundB;
    }

    /// <summary>
    /// 在会话里按一次攻击键(<paramref name="hold"/> 为真则一直按着)并观察地面开枪链:
    /// 第 0 步按下(<paramref name="left"/> 时同一步按 ←,让主角起手转向左),<paramref name="down"/> 时从第 1 步起一直按着 ↓(连发与终结弹用下射)。
    /// 按住:看到下一轮的挥击 1 开始就停;点一下:链结束且子弹都飞完(再多看 <see cref="TailSteps"/> 步)才停。
    /// <paramref name="template"/> 是这一姿势的子弹配方(逐步位移按它算);会话该是空房间。
    /// </summary>
    internal static ChainReport Play(RoomCombatSession session, HeroProjectileTemplate template, bool hold, bool down, bool left)
    {
        var report = new ChainReport();
        TownHero hero = session.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            session.SkillsHeld = SkillKeys.None;
            session.Update(StepMs, 0, 0, false, false);
        }
        report.AttackSpeed = session.HeroAttackSpeed;
        report.AttackRate = hero.AttackAnimationRate;
        int firedBefore = session.HeroShotsFired;
        long releasesSeen = hero.GroundShotReleases;
        var known = new HashSet<HeroProjectile>(session.HeroShots);
        var mine = new List<HeroProjectile>();
        var previous = new Dictionary<HeroProjectile, (double X, double Y, double Z, double Age)>();
        var done = new HashSet<HeroProjectile>();
        var cues = new List<SoundCue>();
        SpanObs? span = null;
        SpanObs? previousSpan = null;
        int previousFrame = -1;
        bool reloaded = false;
        bool nextRound = false;
        double startX = 0.0, startY = 0.0;
        bool startLeft = false;
        int tail = 0;
        int cap = hold ? MaxHoldSteps : MaxTapSteps;
        for (int step = 0; step < cap; step++)
        {
            session.SkillsHeld = hold ? SkillKeys.Attack : SkillKeys.None;
            session.Update(StepMs, step == 0 && left ? -1 : 0, down && step > 0 ? 1 : 0, step == 0, false);
            cues.Clear();
            session.DrainSounds(cues);
            report.Steps = step + 1;
            int frame = hero.CurrentFrame;
            if (step == 0)
            {
                startX = hero.X;
                startY = hero.Y;
                startLeft = hero.FacingLeft;
            }
            GroundShotStep st = hero.GroundShotStep;
            if (st != GroundShotStep.None)
            {
                report.Started = true;
                if (HeroMoved(hero.X, hero.Y, hero.FacingLeft, startX, startY, startLeft))
                {
                    report.MovedOrTurned = true;
                }
                int counter = hero.GroundShotCount;
                if (span == null || span.Step != st || span.Counter != counter)
                {
                    span = new SpanObs
                    {
                        Step = st, Counter = counter, FirstStep = step, Steps = 1,
                        EntryMs = report.Spans.Count == 0 ? 0 : (long)(step + 1) * StepMs, Ani = hero.CurrentAni,
                    };
                    report.Spans.Add(span);
                    if (reloaded && st == GroundShotStep.Swing1)
                    {
                        nextRound = true;
                    }
                }
                else
                {
                    span.Steps++;
                }
                reloaded = reloaded || st == GroundShotStep.Reload;
            }
            else if (span != null)
            {
                if (report.EndStep < 0)
                {
                    report.EndStep = step;
                }
                span = null;
            }
            long releases = hero.GroundShotReleases;
            bool released = releases != releasesSeen;
            releasesSeen = releases;
            ReleaseObs? obs = null;
            if (released)
            {
                obs = new ReleaseObs
                {
                    Step = step, Kind = hero.GroundShotReleaseStep, Stance = hero.GroundShotReleaseStance, Number = hero.GroundShotReleaseNumber,
                    HeroX = hero.X, HeroY = hero.Y, HeroZ = hero.Z, HeroFacingLeft = hero.FacingLeft,
                    FrameBefore = span != null && ReferenceEquals(span, previousSpan) ? previousFrame : -1, FrameAt = frame,
                };
                foreach (SoundCue cue in cues)
                {
                    obs.Sounds.Add(cue.Key);
                }
                report.Releases.Add(obs);
            }
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (!known.Add(bullet))
                {
                    continue;
                }
                mine.Add(bullet);
                if (obs == null)
                {
                    report.StrayBullets++;
                    continue;
                }
                obs.NewBullets++;
                if (obs.Bullet == null)
                {
                    obs.Bullet = bullet;
                    obs.BulletX = bullet.X;
                    obs.BulletY = bullet.Y;
                    obs.BulletZ = bullet.Z;
                    obs.BulletAgeMs = bullet.AgeMs;
                }
            }
            foreach (HeroProjectile bullet in mine)
            {
                if (done.Contains(bullet))
                {
                    continue;
                }
                if (previous.TryGetValue(bullet, out var p))
                {
                    if (report.Consistent && FlightStepDiffers(template, bullet.FacingLeft, (bullet.X, bullet.Y, bullet.Z, bullet.AgeMs), p))
                    {
                        report.Consistent = false;
                        report.FirstMismatchStep = (int)Math.Round(bullet.AgeMs / StepMs);
                    }
                }
                previous[bullet] = (bullet.X, bullet.Y, bullet.Z, bullet.AgeMs);
                if (bullet.Finished)
                {
                    done.Add(bullet);
                }
            }
            previousSpan = span;
            previousFrame = frame;
            if (hold)
            {
                if (nextRound)
                {
                    break;
                }
            }
            else if (report.EndStep >= 0 && ++tail >= TailSteps && mine.All(b => b.Finished))
            {
                break;
            }
        }
        session.SkillsHeld = SkillKeys.None;
        report.Shots = session.HeroShotsFired - firedBefore;
        report.Vanished = AllGone(mine, session.HeroShots);
        report.TimedOut = ProbeTimedOut(hold, nextRound, report.EndStep, report.Vanished);
        if (mine.Count > 0)
        {
            HeroProjectile first = mine[0];
            report.EndAgeMs = first.AgeMs;
            ProjectileTemplate flight = template.Flight;
            if (first.Hit)
            {
                report.Cause = null;
            }
            else if (first.AgeMs >= flight.LifeMs)
            {
                report.Cause = "寿命";
            }
            else if (template.VanishOnGround && first.Z <= 0.0)
            {
                report.Cause = "落地";
            }
            else if (flight.DestroyOnAnimationEnd && !flight.Timeline.Loops && first.AgeMs >= flight.Timeline.TotalMilliseconds)
            {
                report.Cause = "动画播完";
            }
        }
        session.DrainGunShotLog(report.Log);
        return report;
    }

    /// <summary>
    /// 怪物站在前方时按着攻击键打一段(<see cref="HitHoldSteps"/> 步,之后松开、等链与子弹结束),看子弹打没打中怪物:第一次打中的那一步怪物挨没挨一击、伤害多少、放没放数字、
    /// 打中的子弹是不是同一步就消失;每颗打中过东西的子弹是不是只记了一次命中(命中数 = 日志里"打中"的行数)。<paramref name="down"/> 为真一直按着 ↓(下射)。
    /// 会话里的怪物要摆在主角前方(朝向一侧)。
    /// </summary>
    internal static GunnerShoot.HitReport Hit(RoomCombatSession session, bool down)
    {
        var report = new GunnerShoot.HitReport();
        TownHero hero = session.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            session.SkillsHeld = SkillKeys.None;
            session.Update(StepMs, 0, 0, false, false);
        }
        int firedBefore = session.HeroShotsFired;
        int shotHitsBefore = session.HeroShotHits;
        var all = new List<HeroProjectile>(session.HeroShots);
        var known = new HashSet<HeroProjectile>(all);
        for (int i = 0; i < HitHoldSteps + HitDrainSteps; i++)
        {
            bool holding = i < HitHoldSteps;
            int hitsPrev = session.Hits;
            long damagePrev = session.TotalDamage;
            int shotHitsPrev = session.HeroShotHits;
            session.SkillsHeld = holding ? SkillKeys.Attack : SkillKeys.None;
            session.Update(StepMs, 0, down && i > 0 ? 1 : 0, i == 0, false);
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (known.Add(bullet))
                {
                    all.Add(bullet);
                }
            }
            if (!report.Hit && session.HeroShotHits > shotHitsPrev)
            {
                report.Hit = true;
                report.Hurt = session.Hits > hitsPrev;
                report.Damage = session.TotalDamage - damagePrev;
                report.Popup = FreshPopup(session.Popups);
                report.Gone = NoHitBulletLeft(session.HeroShots);
            }
            if (!holding && !hero.GroundShotActive && all.All(b => b.Finished))
            {
                break;
            }
        }
        session.SkillsHeld = SkillKeys.None;
        report.Shots = session.HeroShotsFired - firedBefore;
        report.Fired = report.Shots > 0;
        report.ShotHits = session.HeroShotHits - shotHitsBefore;
        session.DrainGunShotLog(report.Log);
        if (report.Hit)
        {
            report.Once = HitsLoggedOnce(report.Log, report.ShotHits);
        }
        return report;
    }

    // ------------------------------------------------------------------ 探测里的小判据(单拎出来,好逐项核对)

    /// <summary>链里主角挪过位置或转过身(方向键在链里无效,不该有):与起手那一步的位置、朝向比。</summary>
    internal static bool HeroMoved(double x, double y, bool facingLeft, double startX, double startY, bool startLeft)
    {
        return Math.Abs(x - startX) > Tolerance || Math.Abs(y - startY) > Tolerance || facingLeft != startLeft;
    }

    /// <summary>
    /// 一颗子弹这一步相对上一步的飞行与配方对不上:x 按朝向镜像地走水平速度 × 步长,z 走竖直速度 × 步长,y 不动,年龄正好多一步;
    /// 四项里有一项超出容差就算对不上。
    /// </summary>
    internal static bool FlightStepDiffers(HeroProjectileTemplate template, bool facingLeft, (double X, double Y, double Z, double Age) now, (double X, double Y, double Z, double Age) before)
    {
        double stepX = (facingLeft ? -1.0 : 1.0) * template.HorizontalSpeed * StepMs / 1000.0;
        double stepZ = template.VerticalSpeed * StepMs / 1000.0;
        return Math.Abs(now.X - before.X - stepX) > Tolerance || Math.Abs(now.Z - before.Z - stepZ) > Tolerance
            || Math.Abs(now.Y - before.Y) > Tolerance || Math.Abs(now.Age - before.Age - StepMs) > Tolerance;
    }

    /// <summary>开出来的子弹全消失了:每一颗都打上了消失标记,并且已经不在场上(两头都要看,一头坏了另一头兜不住)。</summary>
    internal static bool AllGone(IReadOnlyList<HeroProjectile> mine, IReadOnlyList<HeroProjectile> onField)
    {
        return mine.All(b => b.Finished) && !onField.Any(b => mine.Contains(b));
    }

    /// <summary>探测在步数上限之前没等到该等的结束:按住——没等到下一轮的挥击 1;点一下——链没结束,或者子弹没飞完。</summary>
    internal static bool ProbeTimedOut(bool hold, bool nextRound, int endStep, bool vanished)
    {
        return hold ? !nextRound : endStep < 0 || !vanished;
    }

    /// <summary>场上有刚放出来的伤害数字(年龄不超过两步、数值为正)。</summary>
    internal static bool FreshPopup(IEnumerable<HitPopup> popups)
    {
        return popups.Any(p => p.AgeMs <= StepMs * 2 && p.Value > 0);
    }

    /// <summary>场上已经没有"打中了东西却还留着"的子弹。</summary>
    internal static bool NoHitBulletLeft(IEnumerable<HeroProjectile> onField)
    {
        return !onField.Any(b => b.Hit);
    }

    /// <summary>每颗打中过东西的子弹只记了一次命中:日志里"打中"的行数(地面链,<c>air=0</c>)正好等于会话数到的命中数。</summary>
    internal static bool HitsLoggedOnce(IEnumerable<string> log, int shotHits)
    {
        return log.Count(line => line.EndsWith(" hit=1 air=0", StringComparison.Ordinal)) == shotHits;
    }

    // ------------------------------------------------------------------ 把观察与节奏方案对一遍

    private static bool Near(double measured, double model, int tolerance) => Math.Abs(measured - model) <= tolerance;

    /// <summary>动画最后一帧的起点(毫秒;挥击步"播到最后一帧即换步,不停留")。没有动画返回 -1。</summary>
    private static long LastFrameStart(AniFile? ani)
    {
        if (ani == null || ani.Frames.Length == 0)
        {
            return -1;
        }
        var timeline = new AniTimeline(ani);
        return timeline.StartMs(timeline.FrameCount - 1);
    }

    private static string StepName(GroundShotStep step)
    {
        switch (step)
        {
            case GroundShotStep.Swing1:
                return "挥击1";
            case GroundShotStep.Burst:
                return "连发";
            case GroundShotStep.Swing2:
                return "挥击2";
            case GroundShotStep.Finisher:
                return "终结弹";
            case GroundShotStep.Reload:
                return "换弹";
            default:
                return "无";
        }
    }

    private static string Describe(ChainReport r) => string.Join(">", r.Spans.Select(s => StepName(s.Step)));

    /// <summary>放行的出生点与朝向镜像、第一段飞行都对得上:主角位置 + 性别 × 姿势的枪口偏移(终结弹再加一份)+ 第一段飞行。</summary>
    private static bool MuzzleOk(ReleaseObs rel, Expect e)
    {
        if (rel.Bullet == null)
        {
            return false;
        }
        GunnerGroundShot.MuzzleOffset(e.Female, e.Stance == GroundStance.Down, rel.Kind == GroundShotStep.Finisher, e.FacingLeft, out double dx, out double dy, out double dz);
        double stepX = (e.FacingLeft ? -1.0 : 1.0) * e.Template.HorizontalSpeed * StepMs / 1000.0;
        double stepZ = e.Template.VerticalSpeed * StepMs / 1000.0;
        return Math.Abs(rel.BulletX - (rel.HeroX + dx + stepX)) <= Tolerance && Math.Abs(rel.BulletY - (rel.HeroY + dy)) <= Tolerance
            && Math.Abs(rel.BulletZ - (rel.HeroZ + dz + stepZ)) <= Tolerance && Math.Abs(rel.BulletAgeMs - StepMs) <= Tolerance;
    }

    /// <summary>每次放行的"子弹配方、枪种、地面标记、朝向"都对。</summary>
    private static bool RecipeOk(ReleaseObs rel, Expect e)
    {
        HeroProjectile? b = rel.Bullet;
        return b != null && b.Gun == e.Gun && b.Ground && b.FacingLeft == e.FacingLeft && rel.HeroFacingLeft == e.FacingLeft
            && b.Template.Flight.Particle?.Path == e.Template.Flight.Particle?.Path;
    }

    /// <summary>放行时射击动画的帧:放行前定在第 0 帧(没有观察到前一步时不判),放行那一步起离开第 0 帧。</summary>
    private static bool FramesOk(ReleaseObs rel) => (rel.FrameBefore == -1 || rel.FrameBefore == 0) && rel.FrameAt >= 1;

    /// <summary>枪声:连发放行那一步放 A、终结弹放 B(行里没有这条标签就不要求)。</summary>
    private static bool SoundOk(ReleaseObs rel, Expect e)
    {
        string? tag = rel.Kind == GroundShotStep.Finisher ? e.SoundB : e.SoundA;
        return string.IsNullOrEmpty(tag) || rel.Sounds.Contains(tag);
    }

    private static string Offset(ReleaseObs rel, Expect e)
    {
        double sign = e.FacingLeft ? -1.0 : 1.0;
        double stepX = sign * e.Template.HorizontalSpeed * StepMs / 1000.0;
        double stepZ = e.Template.VerticalSpeed * StepMs / 1000.0;
        return "(" + Number((rel.BulletX - rel.HeroX - stepX) * sign) + ", " + Number(rel.BulletY - rel.HeroY) + ", " + Number(rel.BulletZ - rel.HeroZ - stepZ) + ")";
    }

    /// <summary>
    /// 把按住攻击键的观察(<see cref="Play"/> 的 hold)与节奏方案对一遍(规则见台账 E-517 第 (3)(4)(5) 条)。每一项返回(通过与否,说明)。
    /// 一轮 = 挥击 1(计数器 1)、普通发 × N(计数器 2 到 N + 1)、挥击 2(N + 2)、终结弹(N + 3)、换弹(N + 4),随后下一轮的挥击 1;放行 N + 1 次(连发的计数器 = k + 1,终结弹 = N + 3)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHold(ChainReport r, Expect e, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((r.Started, name + " 按住攻击键,地面开枪链没有起来(仍是近战普攻)"));
        if (!r.Started)
        {
            return checks;
        }
        GroundShotPlan plan = e.Plan;
        int n = plan.NormalShots;
        var expected = new List<(GroundShotStep Step, int Counter)> { (GroundShotStep.Swing1, 1) };
        for (int k = 1; k <= n; k++)
        {
            expected.Add((GroundShotStep.Burst, k + 1));
        }
        expected.Add((GroundShotStep.Swing2, n + 2));
        expected.Add((GroundShotStep.Finisher, n + 3));
        expected.Add((GroundShotStep.Reload, n + 4));
        expected.Add((GroundShotStep.Swing1, 1));
        bool sequence = r.Spans.Count == expected.Count && !r.TimedOut;
        for (int i = 0; sequence && i < expected.Count; i++)
        {
            sequence = r.Spans[i].Step == expected[i].Step && r.Spans[i].Counter == expected[i].Counter;
        }
        checks.Add((sequence, name + " 的步序列是 " + Describe(r) + (r.TimedOut ? "(" + r.Steps * StepMs + " 毫秒内没等到下一轮)" : string.Empty)
            + ",该是 挥击1>连发 × " + n + ">挥击2>终结弹>换弹>挥击1(下一轮),计数器 1、2 到 " + (n + 1) + "、" + (n + 2) + "、" + (n + 3) + "、" + (n + 4) + "、1"));
        if (!sequence)
        {
            return checks;
        }
        List<SpanObs> spans = r.Spans;
        long swing1Start = LastFrameStart(spans[0].Ani);
        long swing2Start = LastFrameStart(spans[n + 1].Ani);
        long reloadTotal = spans[n + 3].Ani == null ? -1 : new AniTimeline(spans[n + 3].Ani!).TotalMilliseconds;
        checks.Add((swing1Start >= 0 && swing2Start >= 0 && reloadTotal >= 0, name + " 的挥击或换弹动画读不出"));
        double swing1 = swing1Start / plan.SwingSpeed;
        double swing2 = swing2Start / plan.SwingSpeed;
        double reload = reloadTotal / plan.ReloadSpeed;
        double s1 = spans[1].EntryMs - spans[0].EntryMs;
        checks.Add((Near(s1, swing1, TimeToleranceMs), name + " 挥击 1 用了 " + Number(s1) + " 毫秒,该是 " + Number(swing1) + "(最后一帧的起点 ÷ 挥击速度)"));
        int burstBad = 0;
        for (int i = 1; i <= n; i++)
        {
            if (!Near(spans[i + 1].EntryMs - spans[i].EntryMs, plan.ReadyMs, TimeToleranceMs))
            {
                burstBad++;
            }
        }
        checks.Add((burstBad == 0, name + " 有 " + burstBad + " 发连发的间隔不是 tB(" + plan.ReadyMs + " 毫秒)"));
        double s2 = spans[n + 2].EntryMs - spans[n + 1].EntryMs;
        checks.Add((Near(s2, swing2, TimeToleranceMs), name + " 挥击 2 用了 " + Number(s2) + " 毫秒,该是 " + Number(swing2)));
        double fin = spans[n + 3].EntryMs - spans[n + 2].EntryMs;
        checks.Add((Near(fin, plan.FinisherEndMs, TimeToleranceMs), name + " 终结弹用了 " + Number(fin) + " 毫秒,该是 " + plan.FinisherEndMs + "(终结弹的 tEnd)"));
        double rel = spans[n + 4].EntryMs - spans[n + 3].EntryMs;
        checks.Add((Near(rel, reload, ReloadToleranceMs), name + " 换弹用了 " + Number(rel) + " 毫秒,该是 " + Number(reload) + "(换弹动画总长 ÷ 换弹速度,再加回站立的一步)"));

        bool count = r.Releases.Count == n + 1;
        checks.Add((count, name + " 一轮放行了 " + r.Releases.Count + " 次,该是 " + (n + 1) + "(" + n + " 发连发 + 1 发终结弹)"));
        if (count)
        {
            bool kinds = true;
            bool times = true;
            for (int k = 0; k <= n; k++)
            {
                ReleaseObs x = r.Releases[k];
                bool finisher = k == n;
                SpanObs home = spans[finisher ? n + 2 : k + 1];
                kinds = kinds && x.Kind == (finisher ? GroundShotStep.Finisher : GroundShotStep.Burst) && x.Number == (finisher ? n + 3 : k + 2);
                times = times && Near((x.Step + 1) * StepMs - home.EntryMs, plan.DelayMs, TimeToleranceMs);
            }
            checks.Add((kinds, name + " 的放行种类或计数器不对(第 k 发连发该是计数器 k + 1,终结弹该是 " + (n + 3) + ")"));
            checks.Add((times, name + " 的放行时刻与 tA(" + plan.DelayMs + " 毫秒)对不上(该在进入射击步之后 tA)"));
            checks.Add((r.Releases.All(x => x.Stance == e.Stance), name + " 的放行姿势不是 " + (e.Stance == GroundStance.Down ? "下" : "上") + "射"));
            checks.Add((r.Releases.All(x => FramesOk(x)), name + " 的射击动画在放行前不是定在第 0 帧、或放行后没有离开第 0 帧"));
            checks.Add((r.Releases.All(x => x.NewBullets == 1), name + " 有一次放行出的子弹不是一颗"));
            checks.Add((r.Releases.All(x => MuzzleOk(x, e)), name + " 的子弹出生点与 主角位置 + 性别 × 姿势的枪口偏移(终结弹再加一份)+ 第一段飞行 对不上"));
            checks.Add((r.Releases.All(x => RecipeOk(x, e)), name + " 的子弹配方、枪种、地面标记或朝向不对"));
            checks.Add((r.Releases.All(x => SoundOk(x, e)), name + " 放行那一步没有放对枪声(连发放 A、终结弹放 B)"));
        }
        checks.Add((r.StrayBullets == 0, name + " 有 " + r.StrayBullets + " 颗子弹不是放行那一步出现的"));
        checks.Add((r.Shots == r.Releases.Count, name + " 会话的开枪计数增加了 " + r.Shots + ",放行了 " + r.Releases.Count + " 次"));
        checks.Add((!r.MovedOrTurned, name + " 链里主角挪过位置或转过身(方向键在链里该无效)"));
        checks.Add((r.Consistent, name + " 的子弹飞行与配方不一致(第 " + r.FirstMismatchStep + " 步)"));
        return checks;
    }

    /// <summary>
    /// 把只点一下的观察(<see cref="Play"/> 的 tap)对一遍:挥击 1 + 一发连发(计数器 2)+ 等到 tEnd 回站立,一共只开一枪;子弹按寿命(或落地、动画播完)消失,日志一行"没打中"(<c>air=0</c>)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckTap(ChainReport r, Expect e, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((r.Started, name + " 点一下攻击键,地面开枪链没有起来(仍是近战普攻)"));
        if (!r.Started)
        {
            return checks;
        }
        GroundShotPlan plan = e.Plan;
        bool sequence = !r.TimedOut && r.Spans.Count == 2 && r.Spans[0].Step == GroundShotStep.Swing1 && r.Spans[0].Counter == 1
            && r.Spans[1].Step == GroundShotStep.Burst && r.Spans[1].Counter == 2;
        checks.Add((sequence, name + " 点一下的步序列是 " + Describe(r) + (r.TimedOut ? "(" + r.Steps * StepMs + " 毫秒内没结束)" : string.Empty) + ",该是 挥击1>连发 然后回站立"));
        if (!sequence)
        {
            return checks;
        }
        long swing1Start = LastFrameStart(r.Spans[0].Ani);
        double swing1 = swing1Start / plan.SwingSpeed;
        double s1 = r.Spans[1].EntryMs;
        checks.Add((swing1Start >= 0 && Near(s1, swing1, TimeToleranceMs), name + " 挥击 1 用了 " + Number(s1) + " 毫秒,该是 " + Number(swing1)));
        double tail = (r.EndStep + 1) * StepMs - r.Spans[1].EntryMs;
        checks.Add((r.EndStep >= 0 && Near(tail, plan.BurstEndMs, TimeToleranceMs), name + " 点一下之后连发步撑了 " + Number(tail) + " 毫秒才回站立,该是 " + plan.BurstEndMs + "(连发的 tEnd)"));
        bool one = r.Releases.Count == 1 && r.Releases[0].Kind == GroundShotStep.Burst && r.Releases[0].Number == 2 && r.Releases[0].NewBullets == 1;
        checks.Add((one && r.Shots == 1, name + " 点一下该只开一枪(开了 " + r.Shots + " 枪,放行 " + r.Releases.Count + " 次)"));
        if (one)
        {
            ReleaseObs x = r.Releases[0];
            checks.Add((Near((x.Step + 1) * StepMs - r.Spans[1].EntryMs, plan.DelayMs, TimeToleranceMs), name + " 这一枪的放行时刻与 tA(" + plan.DelayMs + " 毫秒)对不上"));
            checks.Add((x.Stance == e.Stance && FramesOk(x) && MuzzleOk(x, e) && RecipeOk(x, e) && SoundOk(x, e), name + " 这一枪的姿势、动画帧、出生点、配方或枪声不对"));
        }
        checks.Add((r.StrayBullets == 0 && !r.MovedOrTurned, name + " 点一下之后出现了多余的子弹,或主角挪过位置、转过身"));
        checks.Add((r.Consistent, name + " 的子弹飞行与配方不一致(第 " + r.FirstMismatchStep + " 步)"));
        checks.Add((r.Vanished, name + " 的子弹飞完之后还有没消失的"));
        checks.Add((r.Cause != null && r.EndAgeMs <= e.Template.LifeMs + StepMs, name + " 子弹消失的原因对不上(不是寿命、落地或动画播完,或超过寿命一步以上)"));
        string miss = RoomCombatSession.GunShotLogLine(e.Job, e.Gun, false, false);
        checks.Add((r.Log.Count == 1 && r.Log[0] == miss, name + " 的开枪日志行不对(" + r.Log.Count + " 行;该是一行\"没打中\"、air=0)"));
        return checks;
    }

    /// <summary>
    /// 女性的两个节奏系数(<see cref="GunnerRates"/>)在本机数据里读得到:读不到的系数是中性的 1.0,所以"两个都是正数且不是 1.0"就是"文件里读到了"。只打印通过与否,不打印数值。
    /// </summary>
    internal static void CheckRates(GunnerRates rates, GunnerShoot.Tally tally)
    {
        bool delay = rates.FemaleShootDelay > 0.0 && rates.FemaleShootDelay != 1.0;
        bool draw = rates.FemaleDrawSpeed > 0.0 && rates.FemaleDrawSpeed != 1.0;
        Console.WriteLine("女性的两个节奏系数:开火延迟倍率" + (delay ? "读到了" : "没读到(仍是中性值)") + ",拔枪(挥击)速度倍率" + (draw ? "读到了" : "没读到(仍是中性值)"));
        tally.Check(delay, "女性的开火延迟倍率在本机数据里没读到(要求是正数且不是 1.0)");
        tally.Check(draw, "女性的拔枪(挥击)速度倍率在本机数据里没读到(要求是正数且不是 1.0)");
    }

    // ------------------------------------------------------------------ 命令

    internal static string Number(double v) => ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);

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
        CheckRates(data.GunnerRates, tally);
        string? mapPath = GunnerShoot.PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        GunInfoTable table = data.GunInfo;
        tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        if (mapPath != null && table.Count > 0)
        {
            RoomMonsterSpawn? sample = GunnerShoot.FirstMonster(assets, mapPath);
            tally.Check(sample != null, "房间的地图读不出可用的怪物");
            if (sample != null)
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
                Console.WriteLine("枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;种子 "
                    + string.Join("、", Enumerable.Range(0, GunnerShoot.SeedCount).Select(i => (opts.Seed + i).ToString(CultureInfo.InvariantCulture)))
                    + ",怪物" + (opts.NoDamage ? "不还手" : "还手"));
                foreach (int job in Jobs)
                {
                    if (opts.JobFilter < 0 || opts.JobFilter == job)
                    {
                        GroundJob(assets, data, table, gear, mapPath, sample.Value, job, opts, tally);
                    }
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static void GroundJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
        GunnerShoot.Tally tally)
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
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            CheckGun(assets, data, mapPath, sample, job, row, weapon, opts, tally);
        }
    }

    private static HeroProjectileTemplate? LoadTemplate(DnfAssets assets, GameData data, string path, string what, string name, GunnerShoot.Tally tally)
    {
        HeroProjectileTemplate? template = HeroProjectileTemplate.Load(assets, data, path, new HeroStrikeInfo(0, 0, false));
        tally.Check(template != null, name + " 的" + what + "子弹配方读不出(.ptl 缺、飞行既不是只沿 x 轴的直线也不是原地不动、速度不是正数、被动对象或它的动画读不到)");
        if (template == null)
        {
            return null;
        }
        int attackFrames = template.Flight.Ani.Frames.Count(f => f.Boxes.Any(b => b.Type == AniBoxType.Attack));
        tally.Check(template.Speed >= 0 && template.LifeMs > 0, name + " 的" + what + "子弹速度是负数或寿命不是正数");
        tally.Check(attackFrames > 0, name + " 的" + what + "子弹动画没有一帧带攻击框(永远打不中)");
        Console.WriteLine("     " + what + "子弹:" + (template.Speed > 0 ? "速度 " + Number(template.Speed) + " 像素每秒,俯仰 " + template.PitchDegrees + " 度" : "原地爆发(速度 0)")
            + ",寿命 " + template.LifeMs + " 毫秒,动画 " + template.Flight.Ani.Frames.Length + " 帧(带攻击框 " + attackFrames + " 帧)");
        return template;
    }

    private static void CheckGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts, GunnerShoot.Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        bool female = job == JobCombatProfile.FemaleGunnerJob;
        try
        {
            Console.WriteLine("  枪 " + row.SubType + ":行里 " + (string.IsNullOrEmpty(row.FireSoundA) ? "没有" : "有") + "连发枪声标签、" + (string.IsNullOrEmpty(row.FireSoundB) ? "没有" : "有") + "终结弹枪声标签");
            HeroProjectileTemplate? up = LoadTemplate(assets, data, row.UpParticle, "上射", name, tally);
            HeroProjectileTemplate? down = LoadTemplate(assets, data, row.DownParticle, "下射", name, tally);
            RoomCombatSession? empty = GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, GunnerShoot.NoMonsters);
            tally.Check(empty != null, name + " 造不出空房间会话");
            if (up == null || down == null || empty == null)
            {
                return;
            }
            TownHero hero = empty.Hero;
            tally.Check(empty.JobLookActive && GunnerShoot.WornGunKind(hero) == row.SubType, name + " 的会话里主角手里不是这种枪(外观链没把武器穿上)");
            IReadOnlyList<string> missing = hero.MissingGroundShotMotions();
            tally.Check(hero.GroundShotPlanSource != null && missing.Count == 0,
                name + " 的地面开枪链不通(" + (hero.GroundShotPlanSource == null ? "主角没挂方案委托" : "缺动作 " + string.Join("、", missing)) + ")");
            GroundShotPlan? plan = GunnerGroundShot.PlanFor(row, female, empty.HeroAttackSpeed, data.GunnerRates);
            tally.Check(plan != null, name + " 的节奏方案算不出(资料表那一行读不出连发长度、开火延迟、间隔、换弹基数或挥击基数)");
            if (plan == null || hero.GroundShotPlanSource == null || missing.Count > 0)
            {
                return;
            }
            Console.WriteLine("     节奏:普通发 " + plan.NormalShots + " 发(另加终结弹 1 发),tA " + plan.DelayMs + " 毫秒,tB " + plan.ReadyMs + " 毫秒,连发的 tEnd " + plan.BurstEndMs
                + " 毫秒,终结弹的 tEnd " + plan.FinisherEndMs + " 毫秒;攻速属性倍率 " + (empty.HeroAttackSpeed / 1000.0).ToString("F2", CultureInfo.InvariantCulture));
            tally.Check(plan.NormalShots >= 1, name + " 的普通发个数不是正数");

            // ① 按住攻击键:三种情形各一遍
            foreach ((string label, GroundStance stance, bool left) in Variants)
            {
                RoomCombatSession? s = GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, GunnerShoot.NoMonsters);
                if (s == null)
                {
                    tally.Check(false, name + " " + label + " 造不出会话");
                    continue;
                }
                HeroProjectileTemplate template = stance == GroundStance.Down ? down : up;
                var expect = new Expect
                {
                    Plan = plan, Female = female, Stance = stance, FacingLeft = left, Template = template, Gun = row.SubType, Job = job,
                    SoundA = row.FireSoundA, SoundB = row.FireSoundB,
                };
                ChainReport r = Play(s, template, true, stance == GroundStance.Down, left);
                int shotFrames = r.Spans.Where(x => x.Step == GroundShotStep.Burst || x.Step == GroundShotStep.Finisher).Select(x => x.Ani?.Frames.Length ?? 0).DefaultIfEmpty(0).Min();
                tally.Check(r.Spans.Count == 0 || shotFrames >= 2, name + " " + label + " 的射击动画不足两帧(首帧定住、第 1 帧出弹)");
                Console.WriteLine("     " + label + ":时间轴(毫秒)" + string.Join(" → ", r.Spans.Select(x => StepName(x.Step) + " " + x.EntryMs))
                    + ";放行 " + string.Join("、", r.Releases.Select(x => (x.Step + 1) * StepMs)));
                if (r.Releases.Count > 0)
                {
                    ReleaseObs first = r.Releases[0];
                    ReleaseObs last = r.Releases[r.Releases.Count - 1];
                    Console.WriteLine("        出生点(相对主角):连发 " + Offset(first, expect) + ",终结弹 " + Offset(last, expect) + ";放行时动画帧 " + first.FrameAt + "、" + last.FrameAt);
                }
                foreach ((bool ok, string what) in CheckHold(r, expect, name + " " + label))
                {
                    tally.Check(ok, what);
                }
            }

            // ② 只点一下
            RoomCombatSession? tapSession = GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, GunnerShoot.NoMonsters);
            if (tapSession == null)
            {
                tally.Check(false, name + " 点一下造不出会话");
            }
            else
            {
                var expect = new Expect
                {
                    Plan = plan, Female = female, Stance = GroundStance.Up, FacingLeft = false, Template = up, Gun = row.SubType, Job = job,
                    SoundA = row.FireSoundA, SoundB = row.FireSoundB,
                };
                ChainReport t = Play(tapSession, up, false, false, false);
                Console.WriteLine("     点一下:时间轴(毫秒)" + string.Join(" → ", t.Spans.Select(x => StepName(x.Step) + " " + x.EntryMs)) + ";回站立于第 " + (t.EndStep < 0 ? -1 : (t.EndStep + 1) * StepMs)
                    + " 毫秒,开 " + t.Shots + " 枪,子弹消失于" + (t.Cause ?? "不明") + "(" + Number(t.EndAgeMs) + " 毫秒),日志 " + t.Log.Count + " 行");
                foreach ((bool ok, string what) in CheckTap(t, expect, name + " 点一下"))
                {
                    tally.Check(ok, what);
                }
            }

            // ③ 怪物在前方:上射、下射各试几组距离,每个种子至少有一种姿势打得中
            // (没有自动瞄准(M3b)时上射的子弹水平飞、出生点与攻击框比站在地上的怪物的受击框高,够不着矮怪是预期之内的;下射朝下飞,近处的怪物够得着)
            for (int i = 0; i < GunnerShoot.SeedCount; i++)
            {
                int seed = opts.Seed + i;
                string label = name + " 种子 " + seed;
                RoomCombatSession? probe = GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, seed, opts, GunnerShoot.NoMonsters);
                if (probe == null)
                {
                    tally.Check(false, label + " 造不出探路会话");
                    continue;
                }
                string? problem = null;
                var summary = new List<string>();
                var hits = new List<(string Word, int Distance, GunnerShoot.HitReport Report)>();
                int attempts = 0, fired = 0;
                foreach (GroundStance stance in new[] { GroundStance.Up, GroundStance.Down })
                {
                    string word = stance == GroundStance.Down ? "下射" : "上射";
                    int tried = 0;
                    bool got = false;
                    foreach (int distance in Distances)
                    {
                        if (got || problem != null)
                        {
                            continue;
                        }
                        tried++;
                        attempts++;
                        RoomCombatSession? s = GunnerShoot.MakeSession(assets, data, mapPath, job, weapon, seed, opts, GunnerShoot.MonsterAhead(sample, probe, distance));
                        if (s == null)
                        {
                            problem = "造不出会话";
                            continue;
                        }
                        GunnerShoot.HitReport h = Hit(s, stance == GroundStance.Down);
                        if (!h.Fired)
                        {
                            continue;
                        }
                        fired++;
                        if (h.Hit && h.Hurt)
                        {
                            got = true;
                            hits.Add((word, distance, h));
                            summary.Add(word + "第 " + tried + " 组(怪在前方 " + distance + " 像素)打中");
                        }
                    }
                    if (!got)
                    {
                        summary.Add(word + "试了 " + tried + " 组没打中");
                    }
                }
                tally.Check(problem == null, label + " 打怪的尝试中出错:" + problem);
                tally.Check(fired > 0, label + " 试了 " + attempts + " 组位置,没有一组开得出枪");
                tally.Check(hits.Count > 0, label + " 试了 " + attempts + " 组位置(开出枪的 " + fired + " 组),上射与下射的子弹都一颗也没打中怪物");
                Console.WriteLine("     种子 " + seed + ":" + string.Join(";", summary));
                foreach ((string word, int distance, GunnerShoot.HitReport found) in hits)
                {
                    string where = label + " " + word + "(怪在前方 " + distance + " 像素)";
                    Console.WriteLine("        " + word + ":伤害 " + found.Damage + ",伤害数字" + (found.Popup ? "有" : "无") + ",打中的子弹" + (found.Gone ? "同一步消失" : "没有消失")
                        + ",每颗" + (found.Once ? "只记一次命中" : "有记了不止一次的") + ";共开 " + found.Shots + " 枪、命中 " + found.ShotHits + " 次");
                    tally.Check(found.Damage > 0, where + " 打中怪物的那一步总伤害没有增加");
                    tally.Check(found.Popup, where + " 打中怪物的那一步没有放出伤害数字");
                    tally.Check(found.Gone, where + " 打中之后那颗子弹没有同一步消失");
                    tally.Check(found.Once, where + " 有一颗子弹的命中记了不止一次");
                    string hitLine = RoomCombatSession.GunShotLogLine(job, row.SubType, true, false);
                    string missLine = RoomCombatSession.GunShotLogLine(job, row.SubType, false, false);
                    tally.Check(found.Log.Count == found.Shots && found.Log.Count(line => line == hitLine) == found.ShotHits && found.Log.All(line => line == hitLine || line == missLine),
                        where + " 的开枪日志行不对(" + found.Log.Count + " 行,开了 " + found.Shots + " 枪、命中 " + found.ShotHits + " 次;每颗一行,打中的是\"打中\"那一行,都是 air=0)");
                }
            }
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }
}
