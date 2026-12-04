using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check shoot:神枪手线 G-2、G-2b(联网枪手与女枪手在副本里"空中攻击开枪"的最小子弹与节奏)的本机数据核对。
/// 两种用法:
/// <list type="bullet">
/// <item>缺省(核对):对枪资料表(<see cref="GunInfoTable"/>)里的每一种枪,各取一把这个职业能穿、副本里每个动作都画得全的武器(从物品目录里按 [sub type] 挑),
/// 经联网主角进度穿上、用职业档案造副本房间会话(<see cref="DemoCombat.CreateJobSession"/>,与联网副本宿主同一个入口),然后核对:
/// ① 子弹配方读得出(<see cref="HeroProjectileTemplate.Load"/>:速度为正、或 .ptl 没有任何轴的运动而是原地爆发(速度 0,本机数据里手炮的跳射就是这样);寿命为正;子弹动画有帧且至少一帧带攻击框);
/// ② 空房间里起跳、离地后一直按着攻击键直到落地(G-2b,规则见台账 E-517):开枪数 = 资料表里发数上限与"落地前放得出的"取小;第 k 发放行在 起手 + tA + (k − 1) × tB 之后的那一步
///    (<see cref="CheckSequence"/>);手按 右、左、右……交替;子弹出生点 = 主角位置 + 性别 × 手的枪口偏移 + 第一段飞行;放行后垂直速度 = 冲量 + 0.5 × 放行前,反冲速度 = −冲量 × 朝向 × 水平速度系数;
///    发数放完、落地之前进入收枪;每颗子弹每一步的位移与配方一致(水平分量按朝向、竖直分量按俯仰角、y 不变、年龄每步加一步长),到寿命、落地(.ptl 写 [vanish] 时)或动画播完就消失、不留在场上,
///    每颗消失记一行"没打中"的日志;
/// ③ 怪物站在主角前方:按几组"离地后等几步再开始按 × 怪离多远"试(等得太久、落地之前放不出一枪的组不算数,但至少要有一组开得出枪),每个种子都至少有一组打中——
///    打中的那一步怪物挨了一击、总伤害增加、放出伤害数字,打中的那颗子弹同一步消失,每颗打中过东西的子弹只记一次命中,日志的行数 = 开枪数、"打中"的行数 = 命中数。
///    (原地爆发的枪的子弹留在枪口:按下去就在腾空的高处放行,枪口比站在地上的怪物高得多,够不着;要晚按、让放行落在快落地的那一段才碰得到,所以等的步数要试到接近一次腾空的末尾。)
/// 每个职业 × 每种枪 × <see cref="SeedCount"/> 个种子(从 <c>--seed</c> 起)各跑一遍;任何一项不满足退出码为 1。</item>
/// <item>给了 <c>--play "秒:动作,…"</c>(动作写法同 combat-check,再加 jump):每个职业 × 每种枪各按时间表跑一段(怪物站在前方 <see cref="PlayDistance"/> 像素),
/// 打印开枪(含用的手)、命中与日志行,<c>--shots-at 秒,秒,…</c> 配 <c>--png &lt;前缀&gt;</c> 在这些时刻各写一张 800×600 的 PNG(文件名 前缀-j职业-g枪-秒.png)。这一用法只看画面与过程,不判通过与否(造不出会话、抛异常除外)。</item>
/// </list>
/// 只输出个数、毫秒数与通过与否(速度、俯仰、寿命、发数、节奏、伤害这些数来自本机的数据,只在终端看,不要抄进入库的文件);不输出路径、标签名、物品编号与名字。
/// 已校准的(台账 E-517,观/推):枪口偏移、开枪时刻与节奏(起手、tA、tB、发数上限、按键)、反冲与垂直速度公式;仍是<b>占位</b>的:俯仰角的轴与正负号、不随俯仰角旋转的精灵、落地与穿透方式、
/// 命中后的消失、伤害与击退、反冲与垂直速度的单位换算。这里验证"数据对得上、节奏与规则一致、飞得和配方一致、打得到、消失得干净",不验证占位项的手感。
/// </summary>
internal static class GunnerShoot
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大:一步一飞,位移才好与配方逐步比)。</summary>
    internal const int StepMs = 10;

    /// <summary>核对时每种枪、每个职业用几个种子(从 <c>--seed</c> 起各加一)。</summary>
    internal const int SeedCount = 3;

    /// <summary>--play 时怪物站在主角前方多少像素。</summary>
    internal const int PlayDistance = 110;

    /// <summary>起跳后最多等多少步主角才离地。</summary>
    private const int MaxJumpSteps = 150;

    /// <summary>起跳之后最多看多少步(4 秒;一次腾空不到 1 秒、子弹寿命都在一秒上下,飞不完说明消失条件失灵)。</summary>
    private const int MaxFlightSteps = 400;

    /// <summary>再加上落地以后最多多推多少步(等还在飞的子弹飞完)。</summary>
    private const int MaxLandSteps = 300;

    /// <summary>挑房间时最多看副本房间池里的前多少张普通房间。</summary>
    private const int MaxRoomScan = 24;

    /// <summary>--play 缺省模拟多少秒。</summary>
    private const double DefaultPlaySeconds = 3.0;

    /// <summary>位移比对的容差(像素;两边都是同一个公式,只差浮点误差)。</summary>
    private const double Tolerance = 1e-6;

    /// <summary>节奏模型里把"放行时刻 ÷ 步长"取整时防浮点误差的小量(整除的时刻不被浮点噪声推到下一步)。</summary>
    private const double ModelEpsilon = 1e-6;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>
    /// 打中怪物的尝试:离地后再等几步才按攻击键(一次腾空一秒出头;按得晚,第一发的放行落在落下来的那一段,主角离地近,枪口也低——
    /// 原地爆发的枪留在枪口,枪口高了够不着站在地上的怪物,要晚按才碰得到;等得太久、落地之前放不出一枪的组不算数)。
    /// </summary>
    private static readonly int[] AirWaits = { 0, 10, 25, 45, 65, 80, 90, 100 };

    /// <summary>打中怪物的尝试:怪物站在主角前方多少像素。</summary>
    private static readonly int[] Distances = { 70, 110, 160, 230 };

    internal sealed class Tally
    {
        public int Checks;
        public int Failures;

        public void Check(bool ok, string what)
        {
            Checks++;
            if (!ok)
            {
                Failures++;
                Console.WriteLine("  [失败] " + what);
            }
        }
    }

    // ------------------------------------------------------------------ 探测(不依赖数据来源:合成数据的测试也用)

    /// <summary>空中开枪序列里一次放行(开出一枪)的观察(<see cref="Fly"/>)。步号都从按下攻击键的那一步数起(那一步是第 0 步)。</summary>
    internal sealed class ReleaseReport
    {
        /// <summary>放行发生在第几步。</summary>
        public int Step;

        /// <summary>放行用的手(1 右、2 左)。</summary>
        public int Hand;

        /// <summary>这是这次跳跃的第几发(从 1 数)。</summary>
        public int Number;

        /// <summary>放行那一步结束时主角的位置。</summary>
        public double HeroX, HeroY, HeroZ;

        /// <summary>新子弹此刻的位置(已飞了第一段)与年龄(毫秒)。</summary>
        public double BulletX, BulletY, BulletZ, BulletAgeMs;

        /// <summary>放行前一步结束时的垂直速度与放行这一步结束时的垂直速度(像素/秒,向上为正)。</summary>
        public double VzBefore, VzAfter;

        /// <summary>放行那一步结束时的反冲水平速度(像素/秒,正为向右)。</summary>
        public double Kick;
    }

    /// <summary>主角从起跳到落地、子弹从开枪到消失的观察(<see cref="Fly"/>)。</summary>
    internal sealed class FlightReport
    {
        /// <summary>起跳后主角离了地(没离地就没法测)。</summary>
        public bool Airborne;

        /// <summary>主角开出了子弹:场上出现了不是原来就在那里的子弹。</summary>
        public bool Fired;

        /// <summary>从按下攻击键到落地一直按着,一共开了几枪(原来就在场上的子弹不算)。</summary>
        public int Shots;

        /// <summary>第一发的子弹飞了几步(含开枪那一步)。</summary>
        public int Steps;

        /// <summary>每颗子弹每一步的位移都与配方一致。</summary>
        public bool Consistent = true;

        /// <summary>第一次不一致发生在那颗子弹飞的第几步(0 是没有)。</summary>
        public int FirstMismatchStep;

        /// <summary>开出来的子弹全消失了、并且已经不在场上。</summary>
        public bool Vanished;

        /// <summary>第一发消失的原因:寿命、落地、动画播完;都不是时为 null。</summary>
        public string? Cause;

        /// <summary>第一发消失时的年龄(毫秒)。</summary>
        public double EndAgeMs;

        /// <summary>开出来的子弹里有打中东西才消失的(空房间里不该出现)。</summary>
        public bool Hit;

        /// <summary>过程中会话攒下的开枪日志行。</summary>
        public readonly List<string> Log = new();

        /// <summary>每一次放行的观察(G-2b)。</summary>
        public readonly List<ReleaseReport> Releases = new();

        /// <summary>主角落地发生在第几步(按下攻击键的那一步是第 0 步;-1 是没落地)。落地那一步序列被打断,该步到点的放行不出。</summary>
        public int LandingStep = -1;

        /// <summary>序列走到过"收枪"阶段(发数够了、按完了)。</summary>
        public bool ReachedHolster;

        /// <summary>按下攻击键那一刻空中攻击自己的动画按原速播完的长度(毫秒,<see cref="TownHero.JumpAttackBaseMs"/>:不随攻速倍率变、不取整)、攻速倍率、水平速度系数、重力(像素/秒²)与朝向。</summary>
        public double OpeningBaseMs;
        public double AttackRate = 1.0;
        public double SpeedFactorX = 1.0;
        public double Gravity;
        public bool FacingLeft;
    }

    /// <summary>一颗子弹打怪物的观察(<see cref="ShootAtMonster"/>)。</summary>
    internal sealed class HitReport
    {
        public bool Airborne;

        /// <summary>主角开出了子弹(会话的开枪计数增加了)。</summary>
        public bool Fired;

        /// <summary>子弹打中了东西(怪物或物件)。</summary>
        public bool Hit;

        /// <summary>第一次打中的那一步,怪物挨了一击(<see cref="RoomCombatSession.Hits"/> 增加;打中的是物件时为假)。</summary>
        public bool Hurt;

        /// <summary>第一次打中的那一步,总伤害增加了多少。</summary>
        public long Damage;

        /// <summary>第一次打中的那一步放出了伤害数字。</summary>
        public bool Popup;

        /// <summary>第一次打中的那一步,场上没有留着"打中过"的子弹(打中的子弹同一步就消失、被收走了;别的子弹还在飞不碍事)。</summary>
        public bool Gone;

        /// <summary>每颗打中过东西的子弹只记了一次命中:命中数(<see cref="ShotHits"/>)等于日志里"打中"的行数(每颗消失的子弹一行)。打中过东西才有意义,没打中时为假。</summary>
        public bool Once;

        /// <summary>从按下攻击键到所有子弹飞完,一共开了几枪、命中了几次。</summary>
        public int Shots;
        public int ShotHits;

        public readonly List<string> Log = new();
    }

    /// <summary>--play 时、核对时用的"主角起跳、离地后一直按攻击键"的一步:空中按住,落地后松开(不然落地后会变成地面普攻)。</summary>
    private static bool HoldWhileAirborne(TownHero hero) => hero.Z > 0;

    /// <summary>
    /// 在空房间里让主角起跳、离地后第一步按下攻击键并一直按到落地(落地后松开),观察开枪序列、每颗子弹的飞行与消失(G-2b:一次跳跃按着攻击键开出资料表里发数那么多枪,
    /// 每一发的放行时刻、手、枪口、反冲与垂直速度都记在 <see cref="FlightReport.Releases"/> 里,由 <see cref="CheckSequence"/> 与节奏方案对)。
    /// <paramref name="template"/> 是这把枪的子弹配方(逐步位移按它算);会话该是空房间(没有怪物、没有物件挡路);原来就在场上的子弹不算主角开的。
    /// </summary>
    internal static FlightReport Fly(RoomCombatSession session, HeroProjectileTemplate template)
    {
        var report = new FlightReport();
        TownHero hero = session.Hero;
        if (!TakeOff(session))
        {
            return report;
        }
        report.Airborne = true;
        report.AttackRate = hero.AttackAnimationRate > 0.0 ? hero.AttackAnimationRate : 1.0;
        report.OpeningBaseMs = hero.JumpAttackBaseMs;        // 原长:墙钟时长 JumpAttackDurationMs 是除过倍率再向上取整的,倍率不是 1 时乘回去还原不准(M3a 起枪手的倍率是攻速属性 S / 1000,不再恒为 1)
        report.SpeedFactorX = hero.SpeedFactorX;
        report.Gravity = hero.JumpGravity;
        report.FacingLeft = hero.FacingLeft;
        int firedBefore = session.HeroShotsFired;
        var known = new HashSet<HeroProjectile>(session.HeroShots);
        var mine = new List<HeroProjectile>();
        var previous = new Dictionary<HeroProjectile, (double X, double Y, double Z, double Age)>();
        var done = new HashSet<HeroProjectile>();
        double vzBefore = hero.AirVerticalSpeed;
        for (int step = 0; step < MaxFlightSteps + MaxLandSteps; step++)
        {
            session.Update(StepMs, 0, 0, HoldWhileAirborne(hero), false);
            if (report.LandingStep < 0 && hero.Z <= 0)
            {
                report.LandingStep = step;
            }
            if (hero.AirShotStage == AirShotStage.Holster)
            {
                report.ReachedHolster = true;
            }
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (known.Add(bullet))
                {
                    mine.Add(bullet);
                    report.Releases.Add(new ReleaseReport
                    {
                        Step = step, Hand = hero.AirShotReleaseHand, Number = hero.AirShotReleaseNumber,
                        HeroX = hero.X, HeroY = hero.Y, HeroZ = hero.Z,
                        BulletX = bullet.X, BulletY = bullet.Y, BulletZ = bullet.Z, BulletAgeMs = bullet.AgeMs,
                        VzBefore = vzBefore, VzAfter = hero.AirVerticalSpeed, Kick = hero.AirShotKickSpeed,
                    });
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
                    double stepX = (bullet.FacingLeft ? -1.0 : 1.0) * template.HorizontalSpeed * StepMs / 1000.0;
                    double stepZ = template.VerticalSpeed * StepMs / 1000.0;
                    if (report.Consistent && (Math.Abs(bullet.X - p.X - stepX) > Tolerance || Math.Abs(bullet.Z - p.Z - stepZ) > Tolerance
                        || Math.Abs(bullet.Y - p.Y) > Tolerance || Math.Abs(bullet.AgeMs - p.Age - StepMs) > Tolerance))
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
            vzBefore = hero.AirVerticalSpeed;
            if (report.LandingStep >= 0 && mine.All(b => b.Finished))
            {
                break;
            }
        }
        report.Fired = mine.Count > 0;
        if (mine.Count > 0)
        {
            HeroProjectile first = mine[0];
            report.Steps = (int)Math.Round(first.AgeMs / StepMs);
            report.Vanished = mine.All(b => b.Finished) && !session.HeroShots.Any(b => mine.Contains(b));
            report.Hit = mine.Any(b => b.Hit);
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
        report.Shots = session.HeroShotsFired - firedBefore;
        session.DrainGunShotLog(report.Log);
        return report;
    }

    /// <summary>
    /// 让主角起跳、离地后再等 <paramref name="wait"/> 步、开始按着攻击键(空中按住,落地后松开),看子弹打没打中怪物:第一次打中的那一步怪物挨没挨一击、伤害多少、放没放数字、
    /// 场上有没有留着"打中过"的子弹(打中的子弹同一步就消失,别的子弹还在飞不碍事);推到落地并且开出来的子弹都飞完为止,看每颗打中过东西的子弹是不是只记了一次命中
    /// (命中数 = 日志里"打中"的行数:一颗子弹最多一行)。开枪数按会话的计数算(一颗子弹出生那一步就打中消失的,场上看不到,计数里有)。会话里的怪物要摆在主角前方(朝向一侧)。
    /// </summary>
    internal static HitReport ShootAtMonster(RoomCombatSession session, int wait)
    {
        var report = new HitReport();
        TownHero hero = session.Hero;
        if (!TakeOff(session))
        {
            return report;
        }
        report.Airborne = true;
        for (int i = 0; i < wait && hero.Z > 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        int firedBefore = session.HeroShotsFired;
        int shotHitsBefore = session.HeroShotHits;
        var all = new List<HeroProjectile>(session.HeroShots);          // 场上的子弹(含原来就在的):用来看"飞完了没有"
        var known = new HashSet<HeroProjectile>(all);
        bool landed = false;
        for (int i = 0; i < MaxFlightSteps + MaxLandSteps; i++)
        {
            int hitsPrev = session.Hits;
            long damagePrev = session.TotalDamage;
            int shotHitsPrev = session.HeroShotHits;
            session.Update(StepMs, 0, 0, HoldWhileAirborne(hero), false);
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
                report.Popup = session.Popups.Any(p => p.AgeMs <= StepMs * 2 && p.Value > 0);
                report.Gone = !session.HeroShots.Any(b => b.Hit);
            }
            landed = landed || hero.Z <= 0;
            if (landed && all.All(b => b.Finished))
            {
                break;
            }
        }
        report.Shots = session.HeroShotsFired - firedBefore;
        report.Fired = report.Shots > 0;
        report.ShotHits = session.HeroShotHits - shotHitsBefore;
        session.DrainGunShotLog(report.Log);
        if (report.Hit)
        {
            report.Once = report.Log.Count(line => line.EndsWith(" hit=1 air=1", StringComparison.Ordinal)) == report.ShotHits;
        }
        return report;
    }

    /// <summary>
    /// 把 <see cref="Fly"/> 的观察与节奏方案对一遍(G-2b,规则见台账 E-517 第 (5)(6) 条)。方案取自资料表那一行与性别、攻速倍率(<see cref="GunnerJumpShot.PlanFor"/>)。
    /// 模型用连续时间:起手 = 空中攻击动画总长 ÷ 起手速度;第 k 发放行在 起手 + tA + (k − 1) × tB(tB = tA + 间隔)之后的那一步(10 毫秒一步,按住键不松);
    /// 落地那一步序列被打断,到点的放行不出;所以开枪数 = 上限 L 与"落地前放得出的"取小。每一项返回(通过与否,说明)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckSequence(FlightReport r, AirShotPlan plan, bool female, HeroProjectileTemplate template, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        double opening = r.OpeningBaseMs / plan.OpeningSpeed;
        double tA = plan.DelayMs;
        double tB = (double)plan.DelayMs + plan.GapMs;
        var expected = new List<int>();
        int previousStep = -1;
        for (int k = 1; k <= plan.MaxShots; k++)
        {
            int step = Math.Max(previousStep + 1, (int)Math.Ceiling((opening + tA + (k - 1) * tB) / StepMs - ModelEpsilon) - 1);
            if (r.LandingStep >= 0 && step >= r.LandingStep)
            {
                break;
            }
            expected.Add(step);
            previousStep = step;
        }
        checks.Add((r.Shots == expected.Count && r.Releases.Count == r.Shots,
            name + " 一次跳跃按着攻击键开了 " + r.Shots + " 枪(该是 " + expected.Count + " 枪:发数上限 " + plan.MaxShots + "、落地前放得出的)"));
        bool times = r.Releases.Count == expected.Count;
        for (int j = 0; times && j < expected.Count; j++)
        {
            times = r.Releases[j].Step == expected[j];
        }
        checks.Add((times, name + " 的放行时刻与节奏方案对不上(第 j 发该在 起手 + tA + (j − 1) × tB 之后的那一步)"));
        bool hands = true;
        for (int j = 0; j < r.Releases.Count; j++)
        {
            hands = hands && r.Releases[j].Hand == (j % 2 == 0 ? 1 : 2) && r.Releases[j].Number == j + 1;
        }
        checks.Add((hands, name + " 的手没有按 右、左、右……交替,或计数器不是 1、2、3……"));
        bool muzzle = true;
        bool vertical = true;
        bool kick = true;
        double stepX = (r.FacingLeft ? -1.0 : 1.0) * template.HorizontalSpeed * StepMs / 1000.0;
        double stepZ = template.VerticalSpeed * StepMs / 1000.0;
        double dt = StepMs / 1000.0;
        foreach (ReleaseReport rel in r.Releases)
        {
            GunnerJumpShot.MuzzleOffset(female, rel.Hand, r.FacingLeft, out double dx, out double dy, out double dz);
            muzzle = muzzle && Math.Abs(rel.BulletX - (rel.HeroX + dx + stepX)) <= Tolerance && Math.Abs(rel.BulletY - (rel.HeroY + dy)) <= Tolerance
                && Math.Abs(rel.BulletZ - (rel.HeroZ + dz + stepZ)) <= Tolerance && Math.Abs(rel.BulletAgeMs - StepMs) <= Tolerance;
            vertical = vertical && Math.Abs(rel.VzAfter - (plan.Impulse + TownHero.AirShotVerticalCarry * (rel.VzBefore - r.Gravity * dt))) <= Tolerance;
            kick = kick && Math.Abs(rel.Kick - (-plan.Impulse * (r.FacingLeft ? -1.0 : 1.0) * r.SpeedFactorX)) <= Tolerance;
        }
        checks.Add((muzzle, name + " 的子弹出生点与 主角位置 + 性别 × 手的枪口偏移 + 第一段飞行 对不上"));
        checks.Add((vertical, name + " 放行后的垂直速度不是 冲量 + 0.5 × 放行前的垂直速度"));
        checks.Add((kick, name + " 放行后的反冲速度不是 −冲量 × 朝向 × 水平速度系数"));
        int holsterStep = (int)Math.Ceiling((opening + plan.MaxShots * tB) / StepMs - ModelEpsilon) - 1;
        bool holsterDue = expected.Count == plan.MaxShots && (r.LandingStep < 0 || holsterStep < r.LandingStep);
        checks.Add((r.ReachedHolster == holsterDue, name + " 的收枪阶段" + (holsterDue ? "没有走到(发数够了、落地前该进入收枪)" : "不该走到(落地前发数没放完)")));
        return checks;
    }

    /// <summary>按下跳跃键,推到主角离地(最多 <see cref="MaxJumpSteps"/> 步);离了地返回真。</summary>
    private static bool TakeOff(RoomCombatSession session)
    {
        TownHero hero = session.Hero;
        session.Update(StepMs, 0, 0, false, true);
        for (int i = 0; i < MaxJumpSteps && hero.Z <= 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        return hero.Z > 0;
    }

    /// <summary>主角身上穿着的武器的 [sub type](没穿武器返回 -1)。</summary>
    internal static int WornGunKind(TownHero hero)
    {
        if (hero.Outfit == null)
        {
            return -1;
        }
        foreach (AvatarItem item in hero.Outfit.Items)
        {
            if (string.Equals(item.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase))
            {
                return item.SubType;
            }
        }
        return -1;
    }

    // ------------------------------------------------------------------ 命令

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        bool play = !string.IsNullOrEmpty(opts.Play);
        IReadOnlyList<double> shotTimes = ParseShotTimes(opts, play);
        if (play)
        {
            ParsePlay(opts.Play);
        }

        var watch = Stopwatch.StartNew();
        var tally = new Tally();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        string? mapPath = PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        GunInfoTable table = data.GunInfo;
        tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        if (mapPath != null && table.Count > 0)
        {
            RoomMonsterSpawn? sample = FirstMonster(assets, mapPath);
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
                Console.WriteLine("枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;"
                    + (play ? "按 --play 的时间表" : "种子 " + SeedList(opts.Seed) + ",每种枪每个种子最多试 " + AirWaits.Length * Distances.Length + " 组位置")
                    + ",怪物" + (opts.NoDamage ? "不还手" : "还手"));
                foreach (int job in Jobs)
                {
                    if (opts.JobFilter < 0 || opts.JobFilter == job)
                    {
                        ShootJob(assets, data, table, gear, mapPath, sample.Value, job, opts, play, shotTimes, tally);
                    }
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static string SeedList(int first)
    {
        return string.Join("、", Enumerable.Range(0, SeedCount).Select(i => (first + i).ToString(CultureInfo.InvariantCulture)));
    }

    private static void ShootJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
        bool play, IReadOnlyList<double> shotTimes, Tally tally)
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
        Dictionary<int, ItemInfo> weapons = DrawableWeapons(assets, gear, profile, baseOutfit, out int usable, out int drawable);
        Console.WriteLine("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种");
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            if (play)
            {
                PlayGun(assets, data, mapPath, sample, job, row, weapon, opts, shotTimes, tally);
            }
            else
            {
                CheckGun(assets, data, mapPath, sample, job, row, weapon, opts, tally);
            }
        }
    }

    /// <summary>这个职业能穿、城镇与副本都画得出来的武器,按 [sub type](枪的种类)各取物品目录里的第一件。</summary>
    internal static Dictionary<int, ItemInfo> DrawableWeapons(DnfAssets assets, List<ItemInfo> gear, JobCombatProfile profile, AvatarOutfit baseOutfit, out int usable, out int drawable)
    {
        usable = 0;
        drawable = 0;
        AvatarClass cls = baseOutfit.Class;
        DungeonMotionSet motions = DungeonMotionSet.Read(assets, profile.ChrPath);
        var rule = new DungeonLookRule(assets, cls, motions);
        var result = new Dictionary<int, ItemInfo>();
        foreach (ItemInfo item in gear)
        {
            if (item.Part != EquipmentParts.Weapon || !EquipRules.UsableBy(item, profile.Job))
            {
                continue;
            }
            usable++;
            if (!OnlineLook.TryReadWeapon(assets, cls, item.Path, out AvatarItem? look) || look == null || rule.MissingMotions(look) != 0)
            {
                continue;
            }
            drawable++;
            if (!result.ContainsKey(look.SubType))
            {
                result[look.SubType] = item;
            }
        }
        return result;
    }

    internal static RoomMonsterSpawn? FirstMonster(DnfAssets assets, string mapPath)
    {
        try
        {
            RoomMap? map = RoomMap.Read(assets, mapPath);
            if (map != null)
            {
                foreach (RoomMonsterSpawn spawn in map.Monsters)
                {
                    if (!spawn.IsBoss)
                    {
                        return spawn;
                    }
                }
            }
        }
        catch (DnfFormatException)
        {
        }
        return null;
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="weapon"/>(角色列表紧凑记录的外观起点,与 gunner-check look 同一个造法)、用职业档案造副本房间会话。
    /// 造不出返回 null;异常交给调用方。
    /// <para>
    /// <paramref name="scatter"/> 为假(缺省)时把会话的圆形散布随机源换成 <see cref="NoScatter"/>(恒返回 0):<c>shoot</c> 与 <c>ground</c> 的弹道与命中探测因此不依赖随机散布,
    /// 子弹的飞行与 .ptl 配方逐步一致,和 M3b-1 之前相同,判据一条没放宽;为真时保持会话自己的随机源(<c>feel</c> 子命令自己再注入固定种子的、会计数的源,专门核对散布)。
    /// </para>
    /// </summary>
    internal static RoomCombatSession? MakeSession(DnfAssets assets, GameData data, string mapPath, int job, ItemInfo weapon, int seed, Options opts,
        Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan, bool scatter = false)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)weapon.Part, (uint)weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, job, 0, 0, 0, Math.Max(1, opts.HeroLevel), "shoot", "shoot", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(data, null, hero);
        RoomCombatSession? session = progress == null ? null : DemoCombat.CreateJobSession(assets, mapPath, job, seed, !opts.NoDamage, progress, plan);
        if (session != null)
        {
            ApplyScatterPolicy(session, scatter);
        }
        return session;
    }

    /// <summary>
    /// 核对用会话的散布政策:<paramref name="scatter"/> 为假把会话的圆形散布随机源换成 <see cref="NoScatter"/>(见 <see cref="MakeSession"/>),为真不动。
    /// </summary>
    internal static void ApplyScatterPolicy(RoomCombatSession session, bool scatter)
    {
        if (!scatter)
        {
            session.ScatterRandom = NoScatter;
        }
    }

    /// <summary>
    /// 恒为 0 的散布随机源:方位角 0、偏角 0(<see cref="GunnerScatter.Sample"/> 在随机数恒为 0 时偏移为 0),不抽任何有意义的随机数。
    /// <c>shoot</c> 与 <c>ground</c> 用它让命中探测只由子弹与怪物的位置决定。
    /// </summary>
    internal static int NoScatter(int bound) => 0;

    internal static IReadOnlyList<RoomMonsterSpawn> NoMonsters(RoomMap map) => Array.Empty<RoomMonsterSpawn>();

    internal static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> MonsterAhead(RoomMonsterSpawn sample, RoomCombatSession probe, int distance)
    {
        double x = probe.Hero.X + (probe.Hero.FacingLeft ? -distance : distance);
        var placed = new RoomMonsterSpawn(sample.Code, sample.FlagA, sample.FlagB, (int)Math.Round(x), (int)Math.Round(probe.Hero.Y), 0, sample.Grade, sample.FlagC,
            sample.Placement, sample.Class);
        return _ => new[] { placed };
    }

    // ------------------------------------------------------------------ 核对

    private static void CheckGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts, Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        try
        {
            HeroProjectileTemplate? template = HeroProjectileTemplate.Load(assets, data, row.JumpParticle, new HeroStrikeInfo(0, 0, false));
            tally.Check(template != null, name + " 的子弹配方读不出(跳射 .ptl 缺、飞行既不是只沿 x 轴的直线也不是原地不动、速度不是正数、被动对象或它的动画读不到)");
            if (template == null)
            {
                return;
            }
            int attackFrames = template.Flight.Ani.Frames.Count(f => f.Boxes.Any(b => b.Type == AniBoxType.Attack));
            Console.WriteLine("  枪 " + row.SubType + ":子弹 "
                + (template.Speed > 0 ? "速度 " + Number(template.Speed) + " 像素每秒,俯仰 " + template.PitchDegrees + " 度" : "原地爆发(.ptl 没有任何轴的运动,速度 0,留在枪口)")
                + ",寿命 " + template.LifeMs + " 毫秒,落地" + (template.VanishOnGround ? "消失" : "不消失") + ",动画 " + template.Flight.Ani.Frames.Length + " 帧(带攻击框 "
                + attackFrames + " 帧);行里 " + (row.FireSoundA != null ? "有" : "没有") + "开枪声标签");
            tally.Check(template.Speed >= 0 && template.LifeMs > 0, name + " 的子弹速度是负数或寿命不是正数");
            tally.Check(attackFrames > 0, name + " 的子弹动画没有一帧带攻击框(永远打不中)");

            // ② 空房间里飞一次
            RoomCombatSession? empty = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, NoMonsters);
            tally.Check(empty != null, name + " 造不出空房间会话");
            if (empty == null)
            {
                return;
            }
            tally.Check(empty.JobLookActive && WornGunKind(empty.Hero) == row.SubType, name + " 的会话里主角手里不是这种枪(外观链没把武器穿上)");
            FlightReport flight = Fly(empty, template);
            tally.Check(flight.Airborne, name + " 起跳后主角一直没有离地");
            tally.Check(flight.Fired, name + " 离地后一直按着攻击键,一颗子弹也没有开出");
            bool female = job == JobCombatProfile.FemaleGunnerJob;
            AirShotPlan? plan = GunnerJumpShot.PlanFor(row, female, flight.AttackRate, data.GunnerRates);
            tally.Check(plan != null, name + " 的节奏方案算不出(资料表那一行读不出发数、冲量、开火延迟、间隔、收枪基数或挥击基数)");
            if (flight.Airborne && plan != null)
            {
                double opening = flight.OpeningBaseMs / plan.OpeningSpeed;
                Console.WriteLine("     节奏:发数上限 " + plan.MaxShots + ",tA " + plan.DelayMs + " 毫秒,tB " + (plan.DelayMs + plan.GapMs) + " 毫秒,起手 " + Number(opening) + " 毫秒;实测放行 " + flight.Releases.Count + " 次"
                    + (flight.Releases.Count == 0 ? string.Empty : "(第 " + string.Join("、", flight.Releases.Select(rel => (rel.Step + 1) * StepMs)) + " 毫秒,手 "
                        + string.Join("", flight.Releases.Select(rel => rel.Hand == 1 ? "右" : "左")) + ")")
                    + ",落地于第 " + ((flight.LandingStep + 1) * StepMs) + " 毫秒," + (flight.ReachedHolster ? "走到了收枪" : "落地打断了序列"));
                foreach ((bool ok, string what) in CheckSequence(flight, plan, female, template, name))
                {
                    tally.Check(ok, what);
                }
            }
            if (flight.Fired)
            {
                string cause = flight.Cause ?? "不明";
                Console.WriteLine("     空房间:第一发飞 " + flight.Steps + " 步,位移" + (flight.Consistent ? "与配方一致" : "第 " + flight.FirstMismatchStep + " 步起与配方不一致")
                    + ",消失于" + cause + "(" + Number(flight.EndAgeMs) + " 毫秒),一次跳跃共开 " + flight.Shots + " 枪");
                tally.Check(flight.Consistent, name + " 的子弹飞行与配方不一致(第 " + flight.FirstMismatchStep + " 步)");
                tally.Check(flight.Vanished, name + " 的子弹飞完之后还有没消失的");
                tally.Check(flight.Cause != null && flight.EndAgeMs <= template.LifeMs + StepMs, name + " 第一发子弹消失的原因对不上(不是寿命、落地或动画播完,或超过寿命一步以上)");
                tally.Check(!flight.Hit, name + " 在空房间里的子弹却记成打中了东西");
                string miss = RoomCombatSession.GunShotLogLine(job, row.SubType, false, true);
                tally.Check(flight.Log.Count == flight.Shots && flight.Log.All(line => line == miss),
                    name + " 的开枪日志行不对(" + flight.Log.Count + " 行,开了 " + flight.Shots + " 枪;每颗该是一行\"没打中\")");
            }

            // ③ 怪物在前方:每个种子都该有一组位置打得中
            for (int i = 0; i < SeedCount; i++)
            {
                int seed = opts.Seed + i;
                string label = name + " 种子 " + seed;
                HitReport? found = null;
                int foundWait = 0, foundDistance = 0;
                string? problem = null;
                RoomCombatSession? probe = MakeSession(assets, data, mapPath, job, weapon, seed, opts, NoMonsters);
                if (probe == null)
                {
                    tally.Check(false, label + " 造不出探路会话");
                    continue;
                }
                int attempts = 0, fired = 0;
                foreach (int wait in AirWaits)
                {
                    foreach (int distance in Distances)
                    {
                        if (found != null || problem != null)
                        {
                            continue;
                        }
                        attempts++;
                        RoomCombatSession? s = MakeSession(assets, data, mapPath, job, weapon, seed, opts, MonsterAhead(sample, probe, distance));
                        if (s == null)
                        {
                            problem = "造不出会话";
                            continue;
                        }
                        HitReport r = ShootAtMonster(s, wait);
                        if (!r.Airborne)
                        {
                            problem = "没有离地";
                            continue;
                        }
                        if (!r.Fired)
                        {
                            continue;
                        }
                        fired++;
                        if (r.Hit && r.Hurt)
                        {
                            found = r;
                            foundWait = wait;
                            foundDistance = distance;
                        }
                    }
                }
                tally.Check(problem == null, label + " 打怪的尝试中出错:" + problem);
                tally.Check(fired > 0, label + " 试了 " + attempts + " 组位置,没有一组在落地之前开得出枪");
                tally.Check(found != null, label + " 试了 " + attempts + " 组位置(开出枪的 " + fired + " 组),子弹一颗也没打中怪物");
                if (found == null)
                {
                    Console.WriteLine("     种子 " + seed + ":试了 " + attempts + " 组(开出枪的 " + fired + " 组),没打中");
                    continue;
                }
                Console.WriteLine("     种子 " + seed + ":第 " + attempts + " 组(离地后等 " + foundWait + " 步、怪在前方 " + foundDistance + " 像素)打中,伤害 " + found.Damage
                    + ",伤害数字" + (found.Popup ? "有" : "无") + ",打中的子弹" + (found.Gone ? "同一步消失" : "没有消失") + ",每颗" + (found.Once ? "只记一次命中" : "有记了不止一次的")
                    + ";共开 " + found.Shots + " 枪、命中 " + found.ShotHits + " 次");
                tally.Check(found.Damage > 0, label + " 打中怪物的那一步总伤害没有增加");
                tally.Check(found.Popup, label + " 打中怪物的那一步没有放出伤害数字");
                tally.Check(found.Gone, label + " 打中之后那颗子弹没有同一步消失");
                tally.Check(found.Once, label + " 有一颗子弹的命中记了不止一次");
                string hitLine = RoomCombatSession.GunShotLogLine(job, row.SubType, true, true);
                string missLine = RoomCombatSession.GunShotLogLine(job, row.SubType, false, true);
                tally.Check(found.Log.Count == found.Shots && found.Log.Count(line => line == hitLine) == found.ShotHits && found.Log.All(line => line == hitLine || line == missLine),
                    label + " 的开枪日志行不对(" + found.Log.Count + " 行,开了 " + found.Shots + " 枪、命中 " + found.ShotHits + " 次;每颗一行,打中的是\"打中\"那一行)");
            }
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    // ------------------------------------------------------------------ 按时间表跑一段

    private static void PlayGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts,
        IReadOnlyList<double> shotTimes, Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        try
        {
            RoomCombatSession? probe = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, NoMonsters);
            tally.Check(probe != null, name + " 造不出探路会话");
            if (probe == null)
            {
                return;
            }
            RoomCombatSession? session = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, MonsterAhead(sample, probe, PlayDistance));
            tally.Check(session != null, name + " 造不出会话");
            if (session == null)
            {
                return;
            }
            CombatScript script = ParsePlay(opts.Play);
            double totalMs = (opts.SecondsGiven ? opts.Seconds : DefaultPlaySeconds) * 1000.0;
            Console.WriteLine("  枪 " + row.SubType + ":怪物 " + session.Monsters.Count + " 只,主角 (" + F(session.Hero.X) + "," + F(session.Hero.Y) + ") 朝" + (session.Hero.FacingLeft ? "左" : "右")
                + ",怪物站在前方 " + PlayDistance + " 像素");
            int shotIndex = 0, lastFired = 0, lastHits = 0;
            var lines = new List<string>();
            while (script.TimeMs < totalMs)
            {
                script.Step(session);
                double t = script.TimeMs;
                if (session.HeroShotsFired != lastFired)
                {
                    string positions = string.Concat(session.HeroShots.Select(b => " [子弹 (" + F(b.X) + "," + F(b.Y) + "," + F(b.Z) + ") 朝" + (b.FacingLeft ? "左" : "右") + "]"));
                    int hand = session.Hero.AirShotReleaseHand;
                    Console.WriteLine("    t=" + Seconds(t) + "s  开枪 +" + (session.HeroShotsFired - lastFired) + " 累计 " + session.HeroShotsFired + " 手 " + (hand == 1 ? "右" : hand == 2 ? "左" : "无")
                        + " 场上 " + session.HeroShots.Count + positions);
                    lastFired = session.HeroShotsFired;
                }
                if (session.HeroShotHits != lastHits)
                {
                    Console.WriteLine("    t=" + Seconds(t) + "s  子弹命中 +" + (session.HeroShotHits - lastHits) + " 累计 " + session.HeroShotHits + " 总伤害 " + session.TotalDamage
                        + string.Concat(session.Popups.Where(p => !p.OnHero && p.AgeMs <= CombatScript.StepMs * 2).Select(p => " [数字 " + p.Value + "]")));
                    lastHits = session.HeroShotHits;
                }
                lines.Clear();
                session.DrainGunShotLog(lines);
                foreach (string line in lines)
                {
                    Console.WriteLine("    t=" + Seconds(t) + "s  日志 " + line);
                }
                while (shotIndex < shotTimes.Count && shotTimes[shotIndex] * 1000.0 <= t)
                {
                    WriteShot(session, shotTimes[shotIndex], opts.PngFile + "-j" + job + "-g" + row.SubType);
                    shotIndex++;
                }
            }
            Console.WriteLine("    结束:开枪 " + session.HeroShotsFired + " 枪,命中 " + session.HeroShotHits + " 次,场上还有 " + session.HeroShots.Count + " 颗,总伤害 " + session.TotalDamage
                + ",怪物挨打 " + session.Hits + " 次");
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 按时间表跑时抛了 " + e.GetType().Name);
        }
    }

    private static void WriteShot(RoomCombatSession session, double seconds, string prefix)
    {
        var canvas = new RgbaCanvas(800, 600);
        canvas.Clear(40, 40, 40, 255);
        TownScene.Render(canvas, session.Build((long)(seconds * 1000.0)));
        string path = prefix + "-" + seconds.ToString("0.00", CultureInfo.InvariantCulture) + ".png";
        PngWriter.Write(path, 800, 600, canvas.Pixels);
        Console.WriteLine("    已写 " + path);
    }

    private static IReadOnlyList<double> ParseShotTimes(Options opts, bool play)
    {
        var times = new List<double>();
        if (opts.ShotsAt == null)
        {
            return times;
        }
        if (!play)
        {
            throw new UserError("--shots-at 要和 --play 一起用(核对模式不出图)");
        }
        if (opts.PngFile == null)
        {
            throw new UserError("--shots-at 需要 --png <文件名前缀>(每个时刻写成 前缀-j职业-g枪-秒.png)");
        }
        foreach (string item in opts.ShotsAt.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            times.Add(double.Parse(item, NumberStyles.Float, CultureInfo.InvariantCulture));
        }
        times.Sort();
        return times;
    }

    private static CombatScript ParsePlay(string? text)
    {
        try
        {
            return CombatScript.Parse(text ?? string.Empty);
        }
        catch (FormatException e)
        {
            throw new UserError("--play:" + e.Message);
        }
    }

    /// <summary>从副本的房间池里挑一张房间地图:前 <see cref="MaxRoomScan"/> 张普通房间(不是首领、不是假首领)里怪最多的(并列取先出现的)。与 gunner-check 其余子命令同一个挑法。</summary>
    internal static string? PickRoom(DnfAssets assets, string dungeon, out int monsterCount)
    {
        monsterCount = 0;
        DungeonRoomPool pool = DungeonRoomPool.ReadFor(assets, dungeon);
        string? best = null;
        int scanned = 0;
        foreach (RoomCandidate room in pool.Rooms)
        {
            if (room.IsBoss || room.IsDummy)
            {
                continue;
            }
            if (scanned++ >= MaxRoomScan)
            {
                break;
            }
            int count = 0;
            try
            {
                RoomMap? map = RoomMap.Read(assets, room.MapPath);
                count = map?.Monsters.Count ?? 0;
            }
            catch (DnfFormatException)
            {
                count = 0;
            }
            if (count > monsterCount)
            {
                monsterCount = count;
                best = room.MapPath;
            }
        }
        return best;
    }

    private static string F(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

    private static string Number(double v) => ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);

    private static string Seconds(double ms) => (ms / 1000.0).ToString("F2", CultureInfo.InvariantCulture);
}
