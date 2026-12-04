using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Act;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check aim:神枪手线 M3b-2b(自动瞄准接进射击链:地面"选并存、开火读存值"、跳射"放行时现算"、会话一侧组装目标表)的本机数据核对。只读本机数据、不联网。
/// 两部分:
/// <list type="bullet">
/// <item><b>映射健康</b>:对 monster/monster.lst 里每个<b>造得出来</b>的怪物定义(读得到 .mob 与模型、有待机动画),造一只怪物,过一遍 <see cref="RoomCombatSession.ToAimTarget"/>(全仓库唯一读怪物字段的映射函数):
/// 不抛;半宽、半深不为负、且就是定义里 [width] 第一个数与第二个数各除以 2(没读反);高度不是负数;出生点坐标原样取整;刚造出来的怪物是"敌对、没死"。
/// 高度退化成 0(待机动画第 0 帧没有受击框)的、半宽或半深为 0(定义本来就写了 0 或 1:诱饵、召唤物一类)的有多少只,只打印个数、不算失败。</item>
/// <item><b>会话探测</b>:对枪资料表里的每一种枪 × 每个职业(2、5),各取一把这个职业能穿、副本里每个动作都画得全的武器(同 <c>ground</c>),经联网主角进度穿上、用职业档案造副本房间会话
/// (缺省装配的自动瞄准在里面),在会话的两个换件口外面各包一层"间谍"(<see cref="GroundSpy"/>、<see cref="AirSpy"/>:每次被问都在<b>同一时刻</b>用本检查自己按公开接口组装的目标表
/// 与 <see cref="GunnerAutoAim"/> 的纯函数重算一遍,与会话给的答案逐个对;基准俯仰取自资料表那一行读出来的子弹配方,不取会话内部的),再按五组场景跑:
/// (a) 同深度、前方三个距离各站一只怪物(三个种子):每次选择都与重算一致、修正都在 ±4 内、存值 = 选的结果、每一发的放行快照与子弹带的修正 = 它自己那次选择的值;
/// (b) 怪物在深度上错开几个像素(三个种子 × 左右两侧、几个距离):修正不为零时偏航的符号与怪物相对主角的深度差同号、有偏航的子弹深度速度不为零且同号;
/// 整把枪至少有一组"偏航不为零而且打中"(瞄准真的把子弹带到了怪物的深度上),并对这样的组各跑一遍"不瞄准"的对照(把换件口换成缺省实现),打印有几组是"瞄准了才打得中"(不作失败条件);
/// (c) 按住 ↓ 每次选择都是下姿势、按住前进键每次都是上姿势,有怪物与没怪物各一遍(没怪物时修正恒为零);
/// (d) 前后各站一只(近的偏深、远的偏浅):连发期间近的一只最近,进入收招挥击时把它改成同队,终结弹的那次选择改选远的一只:每一发读的是自己那次选择存下的值;
/// 整把枪至少有一个种子让终结弹的答案与上一次连发不同(场景真的起了作用;怪物挨几发就死,所以按个数统计);
/// (e) 跳射:空房间里每次放行的两个修正都是 0、子弹带 0;怪物站在前方地面上时每次放行的两个修正都与重算一致、都在 ±4 内、每发子弹带的就是这一发放行时问出来的值、
/// 子弹开火回调时的位置就是放行信息里的出生点(查询点与子弹真正的出生点是同一个);找到目标时俯仰修正按规则核对(补偿角 = 目标仰角截断取整减基准俯仰、夹在 ±4,方向与大小一并核对)。
/// </item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、枚举词与通过与否(来自本机数据的数值只在终端看,不要抄进入库的文件);不输出路径、标签名、怪物编号与名字、<c>[width]</c>、受击框与资料表里的整数。
/// 规则来自台账 E-539、流程 §200;坐标取整、高度、半宽半深、敌对、已死的映射全是占位(见 <see cref="RoomCombatSession.ToAimTarget"/> 的说明)。
/// </summary>
internal static class GunnerAimCheck
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>探测开始前先站稳的步数(让攻速属性落实)。</summary>
    private const int SettleSteps = 3;

    /// <summary>按住攻击键的探测最多看多少步(15 秒;一轮链走完终结弹放行不到这个)。</summary>
    private const int ChainCap = 1500;

    /// <summary>终结弹放行之后再多看几步:让它与前面的子弹飞一会儿、看有没有命中。</summary>
    private const int TailSteps = 20;

    /// <summary>松开之后最多再推多少步(等链与子弹结束)。</summary>
    private const int DrainCap = 800;

    /// <summary>起跳之后最多等多少步主角才离地。</summary>
    private const int MaxJumpSteps = 150;

    /// <summary>跳射的探测最多看多少步(落地并且子弹飞完为止)。</summary>
    private const int AirCap = 700;

    /// <summary>
    /// 怪物站在主角前方多少像素。取 140:出膛点离地有一段高度,太近的脚下怪物落在两种姿势的锥形窗口之外(窗口随距离才向下展开),两种姿势都找不到、修正恒为 0;
    /// 场景都摆在找得到的距离上,修正才有机会不为零(本机数据上 140 像素时每种枪、两个职业都找得到)。
    /// </summary>
    internal const int Ahead = 140;

    /// <summary>"前后各站一只"与"同深度几个距离"的场景里,远一档比近一档再远多少像素。</summary>
    internal const int FarExtra = 60;

    /// <summary>"前后各站一只"里两只怪物各自偏离主角深度的像素(近的偏深、远的偏浅):偏这么多时偏航到夹取上限、子弹多半打不中,怪物活得久,链上每次选择都看得到它们。</summary>
    internal const int SwapDepth = 24;

    /// <summary>主角的队号(<see cref="IActEntity"/> 的默认规则:主角种类 = 0)。</summary>
    internal const int HeroTeam = 0;

    /// <summary>怪物在深度上相对主角错开的像素(正 = 更深、负 = 更浅)。</summary>
    internal static readonly int[] DepthOffsets = { 10, -10, 16, -16, 22, -22 };

    /// <summary>核对时每个会话探测用几个种子(从 <c>--seed</c> 起各加一;(a)、(b)、(d) 全部重复,其余用第一个)。</summary>
    internal const int SeedCount = GunnerShoot.SeedCount;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>开火回调时子弹位置与放行信息里出生点的容差(像素;两者是同一个双精度数,只留一点余量)。</summary>
    private const double SpawnTolerance = 1e-6;

    /// <summary>仰角与最近整数相差小于这个数(度)时当作落在取整边界上。</summary>
    private const double BoundaryEpsilon = 1e-9;

    // ------------------------------------------------------------------ 公共小件:目标表、重算

    private static int Floor(double v) => (int)Math.Floor(v);


    /// <summary>
    /// 本检查自己按公开接口组装的目标表:会话怪物表的顺序、每只怪物过一遍映射函数(<see cref="RoomCombatSession.ToAimTarget"/>)。
    /// 与会话内部组装的那份是两处独立的调用,所以"会话少放了怪物、顺序错了、读错了怪物定义"都会让两边的答案对不上。
    /// </summary>
    internal static List<GunnerAimTarget> BuildTable(RoomCombatSession session, GameData data)
    {
        var table = new List<GunnerAimTarget>();
        foreach (MonsterActor m in session.Monsters)
        {
            table.Add(RoomCombatSession.ToAimTarget(m, data.GetMonster(m.Code), HeroTeam));
        }
        return table;
    }

    /// <summary>核对要用的东西:数据、职业、三份子弹配方(基准俯仰取自它们)。</summary>
    internal sealed class Ctx
    {
        public GameData Data = null!;
        public int Job;
        public int Gun;
        public HeroProjectileTemplate Up = null!;
        public HeroProjectileTemplate Down = null!;
        public HeroProjectileTemplate Jump = null!;

        public bool Female => Job == JobCombatProfile.FemaleGunnerJob;
    }

    // ------------------------------------------------------------------ 地面链:间谍与探测

    /// <summary>地面链一次选择被问到的现场、会话给的答案,与本检查在同一时刻用纯函数重算的答案。</summary>
    internal sealed class Selection
    {
        public int Step;
        public int DirX, DirY;
        public bool Finisher;
        public double HeroX, HeroY, HeroZ;
        public bool FacingLeft;

        /// <summary>会话给的答案。</summary>
        public GroundStance Stance;
        public int Yaw, Pitch;

        /// <summary>纯函数在同一时刻、同一份目标表上的答案(未定按上)。</summary>
        public GroundStance ExpectStance;
        public int ExpectYaw, ExpectPitch;
        public int ExpectTargetId = -1;

        /// <summary>表里敌对且活着的怪物数,以及(只放了一只怪物的场景里)那一只相对主角的深度差(原始坐标)。</summary>
        public int Live;
        public double FirstDeltaY = double.NaN;

        /// <summary>选择那一步结束时主角存着的两个整数(<see cref="TownHero.GroundShotAimYaw"/>)。</summary>
        public int StoredYaw, StoredPitch;

        public bool Matches => Stance == ExpectStance && Yaw == ExpectYaw && Pitch == ExpectPitch;
    }

    /// <summary>
    /// 包住会话当前的 <see cref="RoomCombatSession.GroundShotAim"/>:每次被问先在同一时刻重算一遍,再原样转交、答案不改;每一发打出去的回调也记下。
    /// </summary>
    internal sealed class GroundSpy : IGroundShotAim
    {
        private readonly IGroundShotAim _inner;
        private readonly RoomCombatSession _session;
        private readonly Ctx _ctx;

        public GroundSpy(RoomCombatSession session, Ctx ctx)
        {
            _session = session;
            _ctx = ctx;
            _inner = session.GroundShotAim;
            session.GroundShotAim = this;
        }

        public int Step { get; set; }

        public List<Selection> Selections { get; } = new List<Selection>();

        public List<(GroundShotRelease Release, HeroProjectile Shot, int SelectionIndex)> Fires { get; } = new List<(GroundShotRelease, HeroProjectile, int)>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            List<GunnerAimTarget> table = BuildTable(_session, _ctx.Data);
            GunnerAimPick expect = GunnerAutoAim.Pick(table, Floor(hero.X), Floor(hero.Y), Floor(hero.Z), hero.FacingLeft, _ctx.Female, dirX, dirY, finisher,
                _ctx.Up.PitchDegrees, _ctx.Down.PitchDegrees);
            GroundStanceChoice choice = _inner.ChooseStance(hero, dirX, dirY, finisher);
            var sel = new Selection
            {
                Step = Step, DirX = dirX, DirY = dirY, Finisher = finisher, HeroX = hero.X, HeroY = hero.Y, HeroZ = hero.Z, FacingLeft = hero.FacingLeft,
                Stance = choice.Stance, Yaw = choice.YawCorrection, Pitch = choice.PitchCorrection,
                ExpectStance = expect.Pose == GunnerAimPose.Down ? GroundStance.Down : GroundStance.Up, ExpectYaw = expect.Yaw, ExpectPitch = expect.Pitch,
            };
            foreach (GunnerAimTarget t in table)
            {
                if (t.Hostile && !t.Dead)
                {
                    sel.Live++;
                }
            }
            if (_session.Monsters.Count > 0)
            {
                sel.FirstDeltaY = _session.Monsters[0].Y - hero.Y;
            }
            Selections.Add(sel);
            return choice;
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Fires.Add((release, shot, Selections.Count - 1));
            _inner.AfterFire(hero, release, shot);
        }
    }

    /// <summary>一次地面链探测(<see cref="RunGround"/>)的观察。</summary>
    internal sealed class GroundRun
    {
        public GroundSpy Spy = null!;

        /// <summary>链走到了终结弹的放行。</summary>
        public bool FinisherReleased;

        public int Steps;

        /// <summary>开枪数与子弹命中数(会话的计数)。</summary>
        public int Fired;
        public int Hits;

        /// <summary>这一轮开出来的子弹,按先后。</summary>
        public readonly List<HeroProjectile> Bullets = new List<HeroProjectile>();

        public List<Selection> Selections => Spy.Selections;
    }

    /// <summary>方向键:第几步按哪两个键(横向 −1 左 / 1 右,纵向 −1 上 / 1 下)。</summary>
    internal delegate (int X, int Y) Keys(int step);

    internal static (int X, int Y) NoKeys(int step) => (0, 0);

    /// <summary>
    /// 在会话里按住攻击键(第 0 步是按下的边沿)跑一轮地面链,直到终结弹放行并再多看 <see cref="TailSteps"/> 步,然后松开、推到链与子弹结束。
    /// <paramref name="aimed"/> 为假时先把两个换件口换成缺省实现(不瞄准的对照);为真时间谍在每次选择时重算并记下对照。
    /// <paramref name="beforeStep"/> 在每一步 Update 之前调用(参数是步号),用来在中途改怪物。
    /// </summary>
    internal static GroundRun RunGround(RoomCombatSession session, Ctx ctx, Keys keys, bool aimed = true, Action<RoomCombatSession, int>? beforeStep = null)
    {
        if (!aimed)
        {
            session.GroundShotAim = DefaultGroundShotAim.Instance;
            session.AirShotAim = DefaultAirShotAim.Instance;
        }
        var run = new GroundRun { Spy = new GroundSpy(session, ctx) };
        TownHero hero = session.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            session.SkillsHeld = SkillKeys.None;
            session.Update(StepMs, 0, 0, false, false);
        }
        int firedBefore = session.HeroShotsFired;
        int hitsBefore = session.HeroShotHits;
        var known = new HashSet<HeroProjectile>(session.HeroShots);
        long releasesSeen = hero.GroundShotReleases;
        int tail = 0;
        for (int step = 0; step < ChainCap; step++)
        {
            run.Spy.Step = step;
            beforeStep?.Invoke(session, step);
            (int kx, int ky) = keys(step);
            session.SkillsHeld = SkillKeys.Attack;
            int before = run.Spy.Selections.Count;
            session.Update(StepMs, kx, ky, step == 0, false);
            run.Steps = step + 1;
            if (run.Spy.Selections.Count > before)
            {
                Selection sel = run.Spy.Selections[run.Spy.Selections.Count - 1];
                sel.StoredYaw = hero.GroundShotAimYaw;
                sel.StoredPitch = hero.GroundShotAimPitch;
            }
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (known.Add(bullet))
                {
                    run.Bullets.Add(bullet);
                }
            }
            if (hero.GroundShotReleases != releasesSeen)
            {
                releasesSeen = hero.GroundShotReleases;
                if (hero.GroundShotReleaseStep == GroundShotStep.Finisher)
                {
                    run.FinisherReleased = true;
                }
            }
            if (run.FinisherReleased && ++tail >= TailSteps)
            {
                break;
            }
        }
        session.SkillsHeld = SkillKeys.None;
        for (int i = 0; i < DrainCap; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (known.Add(bullet))
                {
                    run.Bullets.Add(bullet);
                }
            }
            if (!hero.GroundShotActive && run.Bullets.All(b => b.Finished))
            {
                break;
            }
        }
        run.Fired = session.HeroShotsFired - firedBefore;
        run.Hits = session.HeroShotHits - hitsBefore;
        return run;
    }

    /// <summary>
    /// 把一次地面链探测对一遍(每个场景都要过的共同判据):链走到了终结弹;选择次数 = 放行次数、最后一次是终结弹、其余是连发;每次选择都与重算一致;修正都在夹取范围内;
    /// 存值 = 选的结果;每一发的放行快照与子弹带的修正 = 它自己那次选择的值(而不是别的选择的)。<paramref name="stance"/> 不为空时每次选择与每一发的姿势都必须是它。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckChain(GroundRun r, string name, GroundStance? stance = null, bool differential = true)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((r.FinisherReleased, name + " 的地面链没有走到终结弹的放行(" + r.Steps * StepMs + " 毫秒内)"));
        List<Selection> sels = r.Selections;
        var fires = r.Spy.Fires;
        bool counts = sels.Count == fires.Count && sels.Count >= 2 && r.Fired == fires.Count;
        checks.Add((counts, name + " 的选择次数(" + sels.Count + ")、放行回调次数(" + fires.Count + ")与开枪数(" + r.Fired + ")对不上,或不足两次(连发 + 终结弹)"));
        if (!counts)
        {
            return checks;
        }
        bool kinds = true;
        for (int i = 0; i < sels.Count; i++)
        {
            kinds = kinds && sels[i].Finisher == (i == sels.Count - 1);
        }
        checks.Add((kinds, name + " 的选择里终结弹标志不对(只有最后一次进终结弹步,进连发步的都不该是终结弹)"));
        if (differential)
        {
            int bad = sels.Count(s => !s.Matches);
            checks.Add((bad == 0, name + " 有 " + bad + " 次选择与同一时刻用纯函数重算的答案不一致"));
        }
        int outOfRange = sels.Count(s => Math.Abs(s.Yaw) > GunnerAutoAim.YawClamp || Math.Abs(s.Pitch) > GunnerAutoAim.PitchClamp);
        checks.Add((outOfRange == 0, name + " 有 " + outOfRange + " 次选择的修正超出 ±" + GunnerAutoAim.YawClamp + " 度"));
        int notStored = sels.Count(s => s.StoredYaw != s.Yaw || s.StoredPitch != s.Pitch);
        checks.Add((notStored == 0, name + " 有 " + notStored + " 次选择,主角存下的两个整数与选的结果不一致"));
        int wrongRelease = 0;
        int wrongBullet = 0;
        int wrongStance = 0;
        foreach ((GroundShotRelease release, HeroProjectile shot, int index) in fires)
        {
            Selection own = sels[index];
            if (release.YawCorrection != own.Yaw || release.PitchCorrection != own.Pitch || release.Stance != own.Stance || release.IsFinisher != own.Finisher)
            {
                wrongRelease++;
            }
            if (shot.YawCorrectionDegrees != own.Yaw || shot.PitchCorrectionDegrees != own.Pitch || !shot.Ground)
            {
                wrongBullet++;
            }
            if (stance.HasValue && (release.Stance != stance.Value || own.Stance != stance.Value))
            {
                wrongStance++;
            }
        }
        checks.Add((wrongRelease == 0, name + " 有 " + wrongRelease + " 发的放行快照与它自己那次选择的值(姿势、两个修正、终结弹标志)对不上"));
        checks.Add((wrongBullet == 0, name + " 有 " + wrongBullet + " 发子弹带的修正与它自己那次选择的值对不上(或不是地面子弹)"));
        if (stance.HasValue)
        {
            checks.Add((wrongStance == 0, name + " 有 " + wrongStance + " 发(或次选择)的姿势不是 " + (stance.Value == GroundStance.Down ? "下" : "上") + "射"));
        }
        return checks;
    }

    /// <summary>方向键为零、怪物是否在锥里:这一轮里有几次选择修正不为零。</summary>
    internal static int Aimed(GroundRun r) => r.Selections.Count(s => s.Yaw != 0 || s.Pitch != 0);

    /// <summary>
    /// 深度错开的场景(b):修正不为零的那些连发选择,偏航的符号与怪物相对主角的深度差同号;有偏航的子弹深度速度不为零(配方的速度为零时不要求)且与偏航同号。
    /// 返回每一项(通过与否,说明)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckDepth(GroundRun r, string name, HeroProjectileTemplate up, HeroProjectileTemplate down)
    {
        var checks = new List<(bool Ok, string What)>();
        int signBad = 0;
        foreach (Selection s in r.Selections)
        {
            if (s.Yaw != 0 && !double.IsNaN(s.FirstDeltaY) && Math.Sign(s.Yaw) != Math.Sign(s.FirstDeltaY))
            {
                signBad++;
            }
        }
        checks.Add((signBad == 0, name + " 有 " + signBad + " 次选择的偏航符号与怪物相对主角的深度差不同号"));
        int speedBad = 0;
        foreach ((GroundShotRelease release, HeroProjectile shot, int _) in r.Spy.Fires)
        {
            HeroProjectileTemplate template = release.Stance == GroundStance.Down ? down : up;
            if (release.YawCorrection != 0 && template.Speed > 0)
            {
                bool ok = shot.DepthSpeed != 0.0 && Math.Sign(shot.DepthSpeed) == Math.Sign(shot.YawDegrees);
                if (!ok)
                {
                    speedBad++;
                }
            }
        }
        checks.Add((speedBad == 0, name + " 有 " + speedBad + " 发有偏航修正的子弹深度速度为零、或与偏航不同号"));
        return checks;
    }

    // ------------------------------------------------------------------ 跳射:间谍与探测

    /// <summary>跳射一次放行问到的一个修正,以及同一时刻的重算。</summary>
    internal sealed class AirQuery
    {
        public int Number;
        public bool IsPitch;
        public double Value;
        public bool ExpectFound;
        public int ExpectValue;
        public double MuzzleX, MuzzleY, MuzzleZ;
        public bool FacingLeft;

        /// <summary>找到目标时:目标瞄准点(脚底 + ⅔h)与出生点的高度差(取整的整数世界坐标)。</summary>
        public int ExpectDz;

        /// <summary>找到目标时:纯函数给的距离量(目标 X 与出生点 X 的差的绝对值,原版的 best)。</summary>
        public int ExpectDistance;
    }

    /// <summary>跳射的一发子弹:放行信息、子弹本身,以及开火回调那一刻子弹所在的位置与年龄(没飞过的话就是它的出生点)。</summary>
    internal sealed class AirFire
    {
        public AirShotRelease Release;
        public HeroProjectile Shot = null!;
        public double SpawnX, SpawnY, SpawnZ, AgeMs;
    }

    /// <summary>包住会话当前的 <see cref="RoomCombatSession.AirShotAim"/>:每次问修正先在同一时刻用纯函数重算,再原样转交;开火后的回调也记下。</summary>
    internal sealed class AirSpy : IAirShotAim
    {
        private readonly IAirShotAim _inner;
        private readonly RoomCombatSession _session;
        private readonly Ctx _ctx;

        public AirSpy(RoomCombatSession session, Ctx ctx)
        {
            _session = session;
            _ctx = ctx;
            _inner = session.AirShotAim;
            session.AirShotAim = this;
        }

        public List<AirQuery> Queries { get; } = new List<AirQuery>();

        public List<AirFire> Fires { get; } = new List<AirFire>();

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            double value = _inner.PitchCorrectionDegrees(hero, release);
            Queries.Add(Recompute(hero, release, true, value));
            return value;
        }

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            double value = _inner.YawCorrectionDegrees(hero, release);
            Queries.Add(Recompute(hero, release, false, value));
            return value;
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
            Fires.Add(new AirFire { Release = release, Shot = shot, SpawnX = shot.X, SpawnY = shot.Y, SpawnZ = shot.Z, AgeMs = shot.AgeMs });
            _inner.AfterFire(hero, release, shot);
        }

        private AirQuery Recompute(TownHero hero, AirShotRelease release, bool isPitch, double value)
        {
            List<GunnerAimTarget> table = BuildTable(_session, _ctx.Data);
            GunnerAimFound found = GunnerAutoAim.FindTarget(table, !hero.FacingLeft, Floor(release.MuzzleX), Floor(release.MuzzleY), Floor(release.MuzzleZ), _ctx.Jump.PitchDegrees,
                GunnerAutoAim.NoBest);
            int dz = 0;
            if (found.Found)
            {
                GunnerAimTarget t = table[found.Index];
                dz = t.Z + (2 * t.Height) / 3 - Floor(release.MuzzleZ);
            }
            return new AirQuery
            {
                Number = release.Number, IsPitch = isPitch, Value = value, ExpectFound = found.Found, ExpectValue = isPitch ? found.Pitch : found.Yaw,
                MuzzleX = release.MuzzleX, MuzzleY = release.MuzzleY, MuzzleZ = release.MuzzleZ, FacingLeft = hero.FacingLeft, ExpectDz = dz,
                ExpectDistance = found.Found ? found.Distance : 0,
            };
        }
    }

    /// <summary>一次跳射探测的观察。</summary>
    internal sealed class AirRun
    {
        public AirSpy Spy = null!;
        public bool Airborne;
        public int Fired;
        public int Hits;
    }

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

    /// <summary>起跳、离地后再等 <paramref name="wait"/> 步、开始按着攻击键(空中按住,落地后松开),推到落地并且子弹飞完;间谍在每次放行时重算。</summary>
    internal static AirRun RunAir(RoomCombatSession session, Ctx ctx, int wait)
    {
        var run = new AirRun { Spy = new AirSpy(session, ctx) };
        TownHero hero = session.Hero;
        if (!TakeOff(session))
        {
            return run;
        }
        run.Airborne = true;
        for (int i = 0; i < wait && hero.Z > 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        int firedBefore = session.HeroShotsFired;
        int hitsBefore = session.HeroShotHits;
        var all = new List<HeroProjectile>(session.HeroShots);
        var known = new HashSet<HeroProjectile>(all);
        bool landed = false;
        for (int i = 0; i < AirCap; i++)
        {
            session.Update(StepMs, 0, 0, hero.Z > 0, false);
            foreach (HeroProjectile bullet in session.HeroShots)
            {
                if (known.Add(bullet))
                {
                    all.Add(bullet);
                }
            }
            landed = landed || hero.Z <= 0;
            if (landed && all.All(b => b.Finished))
            {
                break;
            }
        }
        run.Fired = session.HeroShotsFired - firedBefore;
        run.Hits = session.HeroShotHits - hitsBefore;
        return run;
    }

    /// <summary>
    /// 把一次跳射探测对一遍:每次放行恰好问了俯仰、水平各一次;每个答案都与同一时刻的重算一致;修正都在夹取范围内;每一发子弹带的修正 = 它自己那次放行问出来的值;
    /// 没有目标(重算也没找到)时两个修正都是 0;查询点就是子弹真正出生的点(开火回调那一刻子弹还没飞过时,位置 = 放行信息里的出生点)。
    /// <paramref name="empty"/> 为真(空房间)时还要求一个目标也没找到。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckAir(AirRun r, string name, bool empty)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((r.Airborne, name + " 起跳后没有离地"));
        if (!r.Airborne)
        {
            return checks;
        }
        List<AirQuery> queries = r.Spy.Queries;
        var fires = r.Spy.Fires;
        checks.Add((fires.Count > 0 && fires.Count == r.Fired, name + " 跳射开枪数(" + r.Fired + ")与开火后回调次数(" + fires.Count + ")对不上,或一枪没开"));
        int notAtMuzzle = fires.Count(f => f.AgeMs == 0.0
            && (Math.Abs(f.SpawnX - f.Release.MuzzleX) > SpawnTolerance || Math.Abs(f.SpawnY - f.Release.MuzzleY) > SpawnTolerance || Math.Abs(f.SpawnZ - f.Release.MuzzleZ) > SpawnTolerance));
        checks.Add((notAtMuzzle == 0, name + " 有 " + notAtMuzzle + " 发子弹开火回调时的位置不是放行信息里的出生点(查询点与子弹真正的出生点不是同一个)"));
        bool asked = fires.Count > 0 && fires.All(f => queries.Count(q => q.Number == f.Release.Number && q.IsPitch) == 1 && queries.Count(q => q.Number == f.Release.Number && !q.IsPitch) == 1);
        checks.Add((asked, name + " 有放行没有恰好问一次俯仰修正、一次水平修正"));
        int differ = queries.Count(q => q.Value != q.ExpectValue || (!q.ExpectFound && q.Value != 0.0));
        checks.Add((differ == 0, name + " 有 " + differ + " 个修正与同一时刻用纯函数重算的答案不一致"));
        int outOfRange = queries.Count(q => Math.Abs(q.Value) > GunnerAutoAim.PitchClamp);
        checks.Add((outOfRange == 0, name + " 有 " + outOfRange + " 个修正超出 ±" + GunnerAutoAim.PitchClamp + " 度"));
        int wrongBullet = 0;
        foreach (AirFire fire in fires)
        {
            AirQuery? p = queries.FirstOrDefault(q => q.Number == fire.Release.Number && q.IsPitch);
            AirQuery? y = queries.FirstOrDefault(q => q.Number == fire.Release.Number && !q.IsPitch);
            if (p == null || y == null || fire.Shot.PitchCorrectionDegrees != p.Value || fire.Shot.YawCorrectionDegrees != y.Value || fire.Shot.Ground)
            {
                wrongBullet++;
            }
        }
        checks.Add((wrongBullet == 0, name + " 有 " + wrongBullet + " 发子弹带的修正与它自己那次放行问出来的值对不上(或标成了地面子弹)"));
        if (empty)
        {
            int found = queries.Count(q => q.ExpectFound || q.Value != 0.0);
            checks.Add((found == 0, name + " 空房间里有 " + found + " 个修正不是 0"));
        }
        return checks;
    }

    /// <summary>
    /// 跳射俯仰修正的方向与大小(与基准俯仰无关的独立核对,规则见台账 E-539 (3):补偿角 = 目标仰角(瞄准点高度差 ÷ 距离量的反正切,取整向零)减基准俯仰、夹在 ±4):
    /// 找到目标且距离量为正时,修正必须等于 <c>夹(截断(仰角) − 基准俯仰, ±4)</c>。这里用高度差与距离用本检查自己算的仰角(双精度、正的度数);
    /// 仰角恰好落在整数边界(与原版逐步乘 −180、1/π 的浮点顺序可能差一个最低位)时,两侧的取整都接受。目标在出生点之下、基准俯仰更陡时修正为正等方向问题都落在这一条里。
    /// 返回(判过的个数,不符的个数)。
    /// </summary>
    internal static (int Judged, int Bad) PitchRule(AirRun r, int basePitch)
    {
        int judged = 0;
        int bad = 0;
        foreach (AirQuery q in r.Spy.Queries.Where(q => q.IsPitch && q.ExpectFound && q.ExpectDistance > 0))
        {
            judged++;
            double elevation = Math.Atan2(q.ExpectDz, q.ExpectDistance) * 180.0 / Math.PI;
            int wantA = Math.Clamp((int)Math.Truncate(elevation) - basePitch, -GunnerAutoAim.PitchClamp, GunnerAutoAim.PitchClamp);
            double nearest = Math.Round(elevation);
            bool boundary = Math.Abs(elevation - nearest) < BoundaryEpsilon;
            int wantB = boundary ? Math.Clamp((int)nearest - basePitch, -GunnerAutoAim.PitchClamp, GunnerAutoAim.PitchClamp) : wantA;
            if (q.Value != wantA && q.Value != wantB)
            {
                bad++;
            }
        }
        return (judged, bad);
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
        CheckMapping(assets, data, tally);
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
                Console.WriteLine("会话探测:枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;种子 "
                    + string.Join("、", Enumerable.Range(0, SeedCount).Select(i => (opts.Seed + i).ToString(CultureInfo.InvariantCulture))));
                foreach (int job in Jobs)
                {
                    if (opts.JobFilter < 0 || opts.JobFilter == job)
                    {
                        AimJob(assets, data, table, gear, mapPath, sample.Value, job, opts, tally);
                    }
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ 映射健康

    /// <summary>映射健康的汇总(只有个数)。</summary>
    internal sealed class MappingReport
    {
        public int Listed;
        public int Constructible;
        public int Threw;
        public int BadSize;
        public int NegativeHeight;
        public int Misplaced;
        public int NotLiveHostile;
        public int HeightDegraded;
        public int ZeroSize;
    }

    /// <summary>
    /// 一只刚造出来的怪物(出生在 (300, 100)、地面、满血)过一遍映射函数,判据:半宽、半深不为负,且就是定义里 [width] 两个数各除以 2(整数除法、向零)——第一个数是半宽、第二个是半深,没读反;
    /// 高度不为负;坐标原样取整;敌对且没死。返回有问题的项(size、height、place、state);高度为 0 与半宽半深为 0(定义本来就写了 0 或 1)的由调用方另计、不算问题。
    /// </summary>
    internal static List<string> MappingProblems(GunnerAimTarget t, MonsterDef def)
    {
        var problems = new List<string>();
        if (t.HalfWidth < 0 || t.HalfDepth < 0 || t.HalfWidth != def.Width.Min / 2 || t.HalfDepth != def.Width.Max / 2)
        {
            problems.Add("size");
        }
        if (t.Height < 0)
        {
            problems.Add("height");
        }
        if (t.X != 300 || t.Y != 100 || t.Z != 0)
        {
            problems.Add("place");
        }
        if (!t.Hostile || t.Dead)
        {
            problems.Add("state");
        }
        return problems;
    }

    internal static MappingReport SweepMapping(DnfAssets assets, GameData data)
    {
        var report = new MappingReport();
        foreach (int id in data.MonsterIds())
        {
            report.Listed++;
            MonsterDef? def = data.GetMonster(id);
            if (def == null)
            {
                continue;
            }
            MonsterModel? model;
            try
            {
                model = MonsterModel.Read(assets, def.Path);
            }
            catch (Exception)
            {
                continue;
            }
            if (model == null || model.Waiting == null)
            {
                continue;
            }
            report.Constructible++;
            try
            {
                var actor = new MonsterActor(0, new RoomMonsterSpawn(id, 0, 0, 300, 100, 0, 1, 0, "[fixed]", "[normal]"), model, 1, 100, 222.5, 1500, 0);
                GunnerAimTarget t = RoomCombatSession.ToAimTarget(actor, def, HeroTeam);
                List<string> problems = MappingProblems(t, def);
                if (problems.Contains("size"))
                {
                    report.BadSize++;
                }
                if (problems.Contains("height"))
                {
                    report.NegativeHeight++;
                }
                if (problems.Contains("place"))
                {
                    report.Misplaced++;
                }
                if (problems.Contains("state"))
                {
                    report.NotLiveHostile++;
                }
                if (t.Height == 0)
                {
                    report.HeightDegraded++;
                }
                if (t.HalfWidth == 0 || t.HalfDepth == 0)
                {
                    report.ZeroSize++;
                }
            }
            catch (Exception)
            {
                report.Threw++;
            }
        }
        return report;
    }

    private static void CheckMapping(DnfAssets assets, GameData data, GunnerShoot.Tally tally)
    {
        Console.WriteLine("映射健康(怪物 → 候选目标,逐个怪物定义过一遍 ToAimTarget):");
        MappingReport r = SweepMapping(assets, data);
        Console.WriteLine("  列表里 " + r.Listed + " 个怪物编号,造得出来的 " + r.Constructible + " 个;高度退化成 0(待机动画第 0 帧没有受击框)的 " + r.HeightDegraded + " 个;半宽或半深为 0(定义的 [width] 本来就写了 0 或 1)的 "
            + r.ZeroSize + " 个");
        tally.Check(r.Constructible > 0, "一个造得出来的怪物定义也没有");
        tally.Check(r.Threw == 0, "有 " + r.Threw + " 个怪物定义过映射函数时抛了异常");
        tally.Check(r.BadSize == 0, "有 " + r.BadSize + " 个怪物定义映射出来的半宽或半深为负,或不是定义里 [width] 第一个数与第二个数各除以 2");
        tally.Check(r.NegativeHeight == 0, "有 " + r.NegativeHeight + " 个怪物定义映射出来的高度是负数");
        tally.Check(r.Misplaced == 0, "有 " + r.Misplaced + " 个怪物定义映射出来的坐标不是出生点原样取整");
        tally.Check(r.NotLiveHostile == 0, "有 " + r.NotLiveHostile + " 个怪物定义刚造出来就不是\"敌对、没死\"");
    }

    // ------------------------------------------------------------------ 会话探测

    private static void AimJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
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
            AimGun(assets, data, mapPath, sample, job, row, weapon, opts, tally);
        }
    }

    private static HeroProjectileTemplate? Load(DnfAssets assets, GameData data, string path, string what, string name, GunnerShoot.Tally tally)
    {
        HeroProjectileTemplate? template = HeroProjectileTemplate.Load(assets, data, path, new HeroStrikeInfo(0, 0, false));
        tally.Check(template != null, name + " 的" + what + "子弹配方读不出");
        return template;
    }

    /// <summary>一次会话探测要用的几个造会话的小函数。</summary>
    private sealed class Maker
    {
        public DnfAssets Assets = null!;
        public GameData Data = null!;
        public string MapPath = null!;
        public RoomMonsterSpawn Sample;
        public int Job;
        public ItemInfo Weapon = null!;
        public Options Opts = null!;

        /// <summary>造一个会话:怪物按清单(相对主角出生点的 x 偏移、y 偏移)站好;<paramref name="seed"/> 是随机种子。</summary>
        public RoomCombatSession? Make(int seed, params (int Dx, int Dy)[] monsters)
        {
            RoomCombatSession? probe = GunnerShoot.MakeSession(Assets, Data, MapPath, Job, Weapon, seed, Opts, GunnerShoot.NoMonsters);
            if (probe == null || monsters.Length == 0)
            {
                return probe;
            }
            double sign = probe.Hero.FacingLeft ? -1.0 : 1.0;
            double x = probe.Hero.X;
            double y = probe.Hero.Y;
            RoomMonsterSpawn s = Sample;
            RoomMonsterSpawn[] placed = monsters
                .Select(m => new RoomMonsterSpawn(s.Code, s.FlagA, s.FlagB, (int)Math.Round(x + sign * m.Dx), (int)Math.Round(y + m.Dy), 0, s.Grade, s.FlagC, s.Placement, s.Class))
                .ToArray();
            return GunnerShoot.MakeSession(Assets, Data, MapPath, Job, Weapon, seed, Opts, _ => placed);
        }
    }

    private static void Report(GunnerShoot.Tally tally, IEnumerable<(bool Ok, string What)> checks)
    {
        foreach ((bool ok, string what) in checks)
        {
            tally.Check(ok, what);
        }
    }

    private static void AimGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts,
        GunnerShoot.Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        try
        {
            HeroProjectileTemplate? up = Load(assets, data, row.UpParticle, "上射", name, tally);
            HeroProjectileTemplate? down = Load(assets, data, row.DownParticle, "下射", name, tally);
            HeroProjectileTemplate? jump = Load(assets, data, row.JumpParticle, "跳射", name, tally);
            if (up == null || down == null || jump == null)
            {
                return;
            }
            var ctx = new Ctx { Data = data, Job = job, Gun = row.SubType, Up = up, Down = down, Jump = jump };
            var maker = new Maker { Assets = assets, Data = data, MapPath = mapPath, Sample = sample, Job = job, Weapon = weapon, Opts = opts };
            RoomCombatSession? first = maker.Make(opts.Seed);
            tally.Check(first != null, name + " 造不出空房间会话");
            if (first == null)
            {
                return;
            }
            tally.Check(first.GroundShotAim is GunnerAimController && ReferenceEquals(first.GroundShotAim, first.AirShotAim),
                name + " 的会话里地面链与跳射没有共用一个自动瞄准(缺省装配不对)");
            double facing = first.Hero.FacingLeft ? -1.0 : 1.0;
            int nonZero = 0;
            int selections = 0;

            // (a) 同深度、前方几个距离各站一只怪物;三个种子
            int[] sameDepthDistances = { Ahead, Ahead + FarExtra, Ahead + 2 * FarExtra };
            var aSummary = new List<string>();
            foreach (int distance in sameDepthDistances)
            {
                int runs = 0;
                int aimedRuns = 0;
                for (int i = 0; i < SeedCount; i++)
                {
                    int seed = opts.Seed + i;
                    RoomCombatSession? s = maker.Make(seed, (distance, 0));
                    if (s == null)
                    {
                        tally.Check(false, name + " 种子 " + seed + " 造不出会话");
                        continue;
                    }
                    GroundRun r = RunGround(s, ctx, NoKeys);
                    Report(tally, CheckChain(r, name + " 同深度前方 " + distance + " 像素 种子 " + seed));
                    int aimed = Aimed(r);
                    nonZero += aimed;
                    selections += r.Selections.Count;
                    runs += r.Selections.Count;
                    aimedRuns += aimed;
                }
                aSummary.Add(runs + " 次选择中 " + aimedRuns + " 次有修正");
            }
            Console.WriteLine("  枪 " + row.SubType + ":同深度前方(三个距离):" + string.Join(";", aSummary));

            // (b) 怪物在深度上错开;三个种子。偏航符号、深度速度逐组核对;整把枪至少有一组"偏航不为零而且打中"(瞄准真的把子弹带到了怪物的深度上)
            int depthRuns = 0;
            int depthHits = 0;
            int depthAimOnly = 0;
            for (int i = 0; i < SeedCount; i++)
            {
                int seed = opts.Seed + i;
                foreach (int dy in DepthOffsets)
                {
                    RoomCombatSession? s = maker.Make(seed, (Ahead, dy));
                    if (s == null)
                    {
                        tally.Check(false, name + " 种子 " + seed + " 深度错开 " + dy + " 造不出会话");
                        continue;
                    }
                    GroundRun r = RunGround(s, ctx, NoKeys);
                    string where = name + " 种子 " + seed + " 深度错开 " + (dy > 0 ? "+" : string.Empty) + dy;
                    Report(tally, CheckChain(r, where));
                    Report(tally, CheckDepth(r, where, up, down));
                    nonZero += Aimed(r);
                    selections += r.Selections.Count;
                    depthRuns++;
                    if (r.Selections.Any(x => x.Yaw != 0) && r.Hits >= 1)
                    {
                        depthHits++;

                        // 对照:同一种子、同一摆法、不瞄准(两个换件口换成缺省实现),看瞄准带来的差别(只打印个数,不作失败条件)
                        RoomCombatSession? plain = maker.Make(seed, (Ahead, dy));
                        if (plain != null)
                        {
                            GroundRun p = RunGround(plain, ctx, NoKeys, aimed: false);
                            if (p.Hits == 0)
                            {
                                depthAimOnly++;
                            }
                        }
                    }
                }
            }
            tally.Check(depthHits > 0, name + " 怪物在深度上错开 " + string.Join("、", DepthOffsets.Select(d => (d > 0 ? "+" : string.Empty) + d)) + "(三个种子)的 " + depthRuns
                + " 组里,没有一组偏航不为零而且打中怪物");
            Console.WriteLine("     深度错开:" + depthRuns + " 组里 " + depthHits + " 组有偏航且打中;其中不瞄准的对照打不中的 " + depthAimOnly + " 组");

            // (c) 方向键:按住 ↓ 每次下姿势、按住前进键每次上姿势;有怪物与没怪物各一遍
            Keys down1 = step => (0, step > 0 ? 1 : 0);
            Keys forward = step => (step > 0 ? (int)facing : 0, 0);
            foreach ((string label, Keys keys, GroundStance stance) in new[] { ("按住下", down1, GroundStance.Down), ("按住前进键", forward, GroundStance.Up) })
            {
                RoomCombatSession? withMonster = maker.Make(opts.Seed, (Ahead, 0));
                RoomCombatSession? empty = maker.Make(opts.Seed);
                if (withMonster == null || empty == null)
                {
                    tally.Check(false, name + " " + label + " 造不出会话");
                    continue;
                }
                GroundRun r = RunGround(withMonster, ctx, keys);
                Report(tally, CheckChain(r, name + " " + label + "(前方有怪物)", stance));
                nonZero += Aimed(r);
                selections += r.Selections.Count;
                GroundRun e = RunGround(empty, ctx, keys);
                Report(tally, CheckChain(e, name + " " + label + "(没有怪物)", stance));
                tally.Check(e.Selections.All(x => x.Yaw == 0 && x.Pitch == 0) && e.Spy.Fires.All(f => f.Shot.YawCorrectionDegrees == 0 && f.Shot.PitchCorrectionDegrees == 0),
                    name + " " + label + " 没有怪物时有选择或子弹带了非零修正");
            }

            // (d) 前后各站一只(近的偏深、远的偏浅):连发期间近的一只敌对,进入收招挥击时把近的改成同队,终结弹改选远的。
            // 每一发读的必须是自己那次选择存下的值(逐发核对在 CheckChain 里);"换了目标"这个场景是不是真起了作用(终结弹的答案与上一次连发的不同)按个数统计,整把枪至少有一个种子起作用
            int swapExercised = 0;
            for (int i = 0; i < SeedCount; i++)
            {
                int seed = opts.Seed + i;
                RoomCombatSession? swap = maker.Make(seed, (Ahead, SwapDepth), (Ahead + FarExtra, -SwapDepth));
                if (swap == null)
                {
                    tally.Check(false, name + " 种子 " + seed + " 前后各站一只造不出会话");
                    continue;
                }
                bool flipped = false;
                GroundRun r = RunGround(swap, ctx, NoKeys, beforeStep: (s, step) =>
                {
                    if (!flipped && s.Hero.GroundShotStep == GroundShotStep.Swing2)
                    {
                        flipped = true;
                        s.Monsters[0].ActSelf.SetActTeam(HeroTeam);
                    }
                });
                string where = name + " 种子 " + seed + " 终结弹前换目标";
                Report(tally, CheckChain(r, where));
                tally.Check(flipped, where + " 链里没有走到收招挥击,没换成目标");
                if (r.Selections.Count >= 2)
                {
                    Selection last = r.Selections[r.Selections.Count - 1];
                    Selection prev = r.Selections[r.Selections.Count - 2];
                    if (prev.Live == 2 && last.Live == 1 && (last.Yaw != prev.Yaw || last.Pitch != prev.Pitch || last.Stance != prev.Stance))
                    {
                        swapExercised++;
                    }
                }
                nonZero += Aimed(r);
                selections += r.Selections.Count;
            }
            tally.Check(swapExercised > 0, name + " 前后各站一只、终结弹前换目标:" + SeedCount + " 个种子里没有一个让终结弹的答案与上一次连发不同(场景没有起作用)");
            Console.WriteLine("     终结弹前换目标:" + SeedCount + " 个种子里 " + swapExercised + " 个让终结弹的答案与上一次连发不同");
            tally.Check(nonZero > 0, name + " 地面链的 " + selections + " 次选择里,没有一次出现非零修正(自动瞄准在会话里没有生效,或怪物从来不在锥里)");
            Console.WriteLine("     地面链:共 " + selections + " 次选择,有修正的 " + nonZero + " 次");

            // (e) 跳射:空房间;怪物在前方地面上,几种离地后的等待
            int asked = 0;
            int found = 0;
            int judged = 0;
            int atMuzzle = 0;
            RoomCombatSession? airEmpty = maker.Make(opts.Seed);
            if (airEmpty == null)
            {
                tally.Check(false, name + " 跳射空房间造不出会话");
            }
            else
            {
                AirRun r = RunAir(airEmpty, ctx, 0);
                Report(tally, CheckAir(r, name + " 跳射(空房间)", true));
                tally.Check(r.Spy.Queries.All(q => q.Value == 0.0) && r.Spy.Fires.All(f => f.Shot.PitchCorrectionDegrees == 0 && f.Shot.YawCorrectionDegrees == 0),
                    name + " 跳射在空房间里有修正不是 0");
            }
            foreach (int wait in new[] { 0, 25, 60 })
            {
                foreach (int distance in new[] { Ahead, Ahead + FarExtra })
                {
                    RoomCombatSession? s = maker.Make(opts.Seed, (distance, 0));
                    if (s == null)
                    {
                        tally.Check(false, name + " 跳射造不出会话");
                        continue;
                    }
                    AirRun r = RunAir(s, ctx, wait);
                    string where = name + " 跳射(离地后等 " + wait + " 步、怪在前方 " + distance + " 像素)";
                    if (!r.Airborne)
                    {
                        continue;                       // 等得太久、落地前放不出的组不算数(同 shoot)
                    }
                    Report(tally, CheckAir(r, where, false));
                    asked += r.Spy.Queries.Count;
                    found += r.Spy.Queries.Count(q => q.IsPitch && q.ExpectFound);
                    atMuzzle += r.Spy.Fires.Count(f => f.AgeMs == 0.0);
                    (int j, int bad) = PitchRule(r, jump.PitchDegrees);
                    judged += j;
                    tally.Check(bad == 0, where + " 有 " + bad + " 次找到目标但俯仰修正不符合规则(补偿角 = 目标仰角截断取整减基准俯仰、夹在 ±" + GunnerAutoAim.PitchClamp + ")");
                }
            }
            tally.Check(asked > 0, name + " 跳射在怪物前方的几组里一个修正也没问到(一发也没放行)");
            tally.Check(atMuzzle > 0, name + " 跳射没有一发子弹在开火回调时还没飞过(查询点与出生点的核对没有对象)");
            Console.WriteLine("     跳射:问了 " + asked + " 次修正,其中找到目标的放行 " + found + " 次(按规则核对过俯仰的 " + judged + " 次;出生点核对过的子弹 " + atMuzzle + " 发)");
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }
}
