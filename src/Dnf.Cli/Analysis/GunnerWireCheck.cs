using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check wire:神枪手线 M4W(增益九条接进射击链)的本机数据核对,只读本机数据、不联网。
/// 对两个枪手职业(2、5)× 枪资料表里的每种枪(各取一把这个职业能穿、副本里每个动作都画得全的武器),走<b>真实的链路</b>——
/// 按键放技能 → 施法动作 → 增益登记 / 持有物装载 → 射击链放行(耗弹、记子弹出身)→ 命中结算(折射击上下文、算伤害)——核对三件事:
/// <list type="bullet">
/// <item>(a) 放行耗弹:弹药制增益(S04 S05 S06 S10)装载后,空房间里地面链与空中跳射每放出一颗子弹恰好扣一发(耗弹数 = 开枪数、不超过初始弹药),
/// 每颗子弹记的出身(跳射与否、枪种、技能号、持有物)与场景一致;打光后进淡出窗口、窗口走完持有物摘掉,之后再开的枪不再耗弹、子弹不带持有物。</item>
/// <item>(b) 命中放大:同一个会话种子、同一套动作,有持有物与没有增益的基线<b>成对</b>比第一击(第 i 击用的伤害种子只与种子和击序有关,两边对得上):
/// 空中子弹命中与地面子弹命中都是 每一对 ≥ 基线、至少一对严格更大、合计更大;近战挥击命中不吃持有物、与基线逐对相等;
/// 持有物打光并淡出之后再打,第一击与基线逐对相等(回到基线)。</item>
/// <item>(c) 限时增益(S21 到 S25):在同一套成对对照里,按"哪类命中会变"列一张布尔表(空中跳射命中 / 地面子弹命中 / 近战命中 与基线比),
/// 并与登记的条件逐格对账:只在跳射生效的只改跳射命中、只在手持左轮时生效的只在左轮上改(暴击伤害加成只改暴击的那一击)、没有攻击力项的不变、白名单是空表的永不变。</item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、匿名号(S04 等)与"变 / 不变 / 通过"这类布尔词;不输出技能号、任何数值(伤害、弹药、百分比)、枪表整数或怪物编号。
/// 判据全是不依赖游戏数据的纯函数(<see cref="CheckConsumption"/>、<see cref="CheckOrigins"/>、<see cref="CheckPairs"/>、<see cref="ExpectedChange"/>),测试用合成数据直接驱动。
/// 规则来自台账 E-545 到 E-548、流程 §205(M4W);怪物"特定类型"的判据是占位(<see cref="RoomCombatSession"/> 的占位判定),这里只核对它被问到时给的答案进了公式。
/// </summary>
internal static class GunnerWireCheck
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>每次探测开始前先站稳的步数。</summary>
    internal const int SettleSteps = 3;

    /// <summary>施法(从按下技能键到施法动作结束)最多看多少步。</summary>
    internal const int CastCap = 800;

    /// <summary>对空开枪直到持有物摘掉最多看多少步。</summary>
    internal const int VoidCap = 8000;

    /// <summary>松开攻击键之后最多再推多少步(等链与子弹结束)。</summary>
    internal const int DrainCap = 800;

    /// <summary>场景里等第一次命中最多看多少步。</summary>
    internal const int ScenarioCap = 700;

    /// <summary>起跳后最多等多少步主角才离地。</summary>
    internal const int MaxJumpSteps = 150;

    /// <summary>怪物在施法时离主角多远(像素):远到看不见主角、子弹也够不着,施法与对空开枪期间它不动、也不挨打。</summary>
    internal const int FarDistance = 600;

    /// <summary>核对时每个(职业 × 枪)用几个种子(从 <c>--seed</c> 起各加一)。</summary>
    internal const int SeedCount = 4;

    // ------------------------------------------------------------------ 纯判据(不依赖游戏数据)

    /// <summary>命中的种类:近战挥击、地面子弹、空中(跳射)子弹。</summary>
    internal enum HitKind
    {
        Melee = 0,
        GroundBullet = 1,
        AirBullet = 2,
    }

    /// <summary>期望:这一类命中与基线相比会怎样。</summary>
    internal enum Change
    {
        /// <summary>与基线逐位相同。</summary>
        Unchanged = 0,

        /// <summary>每一对都不小于基线、至少一对严格更大。</summary>
        Raised = 1,

        /// <summary>只有暴击的那一击会变大(其余逐位相同)。</summary>
        CritOnly = 2,
    }

    /// <summary>成对对照里的一对:同一个种子、同一套动作下,基线与有增益时第一击的伤害,以及这一击(基线里)是不是暴击。</summary>
    internal readonly record struct Pair(int Base, int Buffed, bool Critical);

    /// <summary>耗弹轨迹的一个采样点(每步一个):从放行开始累计的开枪数与耗弹数、持有物是否在场(仍然有效:装着、没淡出走完、没被摘掉;失效之后对象还挂在主角身上,但不算在场)、剩余弹药、是否在淡出。</summary>
    internal readonly record struct AmmoSample(int Fired, int Consumed, bool Present, int Ammo, bool Fading);

    /// <summary>一颗子弹的出身快照:跳射与否、枪种、技能号、有没有带持有物、带的是不是装载时的那一个。</summary>
    internal readonly record struct ShotOrigin(bool IsJumpShot, int GunKind, int SkillId, bool HasHolding, bool IsLoadedHolding);

    /// <summary>增益登记里的一项属性(属性号、取值方式、条件、数值)——纯数据,期望函数只看它。</summary>
    internal readonly record struct Entry(int StatType, BuffValueMode Mode, BuffCondition Condition, double Value);

    /// <summary>
    /// 对账耗弹轨迹(规则:每颗放进场的子弹恰好扣一发、打光之后不再扣、淡出窗口走完摘掉)。<paramref name="trace"/> 按步排列,从放行开始;
    /// <paramref name="startAmmo"/> 是装载时的弹药;<paramref name="fadeSteps"/> 是淡出窗口折成的步数(<see cref="GunnerBuffRules.FadeWindowMs"/> ÷ 步长);
    /// <paramref name="requireDepletion"/> 为真时轨迹必须走到打光、淡出走完、摘掉之后又开了枪(核对"打光之后不再耗弹")。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckConsumption(IReadOnlyList<AmmoSample> trace, int startAmmo, int fadeSteps, bool requireDepletion, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((trace.Count > 0 && startAmmo > 0, name + " 没有耗弹轨迹或初始弹药不是正数"));
        if (trace.Count == 0 || startAmmo <= 0)
        {
            return checks;
        }
        int badLedger = 0;
        int badAmmo = 0;
        int backwards = 0;
        int overshoot = 0;
        for (int i = 0; i < trace.Count; i++)
        {
            AmmoSample s = trace[i];
            if (s.Consumed != Math.Min(s.Fired, startAmmo))
            {
                badLedger++;
            }
            if (s.Present && s.Ammo != startAmmo - s.Consumed)
            {
                badAmmo++;
            }
            if (s.Consumed > startAmmo || s.Consumed > s.Fired)
            {
                overshoot++;
            }
            if (i > 0 && (s.Consumed < trace[i - 1].Consumed || s.Fired < trace[i - 1].Fired))
            {
                backwards++;
            }
        }
        checks.Add((badLedger == 0, name + " 有 " + badLedger + " 步的耗弹数不等于 min(开枪数, 初始弹药)(每颗放进场的子弹恰好扣一发、打光之后不再扣)"));
        checks.Add((badAmmo == 0, name + " 有 " + badAmmo + " 步的剩余弹药不等于 初始弹药 − 耗弹数"));
        checks.Add((overshoot == 0, name + " 有 " + overshoot + " 步的耗弹数超过了开枪数或初始弹药"));
        checks.Add((backwards == 0, name + " 的开枪数或耗弹数在中途倒退了 " + backwards + " 次"));
        bool anyFired = trace[trace.Count - 1].Fired > 0;
        checks.Add((anyFired, name + " 一枪也没开出来"));
        int depletedAt = -1;
        for (int i = 0; i < trace.Count; i++)
        {
            if (trace[i].Consumed >= startAmmo)
            {
                depletedAt = i;
                break;
            }
        }
        if (requireDepletion)
        {
            checks.Add((depletedAt >= 0, name + " 的弹药没有打光(轨迹里耗弹数没走到初始弹药)"));
        }
        if (depletedAt >= 0)
        {
            int fadingAt = -1;
            for (int i = depletedAt; i < trace.Count; i++)
            {
                if (trace[i].Fading)
                {
                    fadingAt = i;
                    break;
                }
            }
            checks.Add((fadingAt == depletedAt, name + " 的弹药一减到不足 1 发就该进淡出窗口(持有物的淡出标志没有在打光那一步亮起)"));
            int removedAt = -1;
            for (int i = depletedAt; i < trace.Count; i++)
            {
                if (!trace[i].Present)
                {
                    removedAt = i;
                    break;
                }
            }
            bool gone = removedAt >= 0;
            checks.Add((gone || !requireDepletion, name + " 的持有物在淡出窗口走完之后没有摘掉"));
            if (gone && fadingAt >= 0)
            {
                int span = removedAt - fadingAt;
                bool onTime = Math.Abs(span - fadeSteps) <= 2;
                checks.Add((onTime, name + " 的持有物从进淡出窗口到摘掉的步数与窗口长度对不上(容差 2 步)"));
                bool after = trace[trace.Count - 1].Fired > trace[removedAt].Fired;
                if (requireDepletion)
                {
                    checks.Add((after, name + " 的持有物摘掉之后没有再开枪,无法核对\"摘掉之后不再耗弹\""));
                }
                bool frozen = true;
                for (int i = removedAt; i < trace.Count; i++)
                {
                    frozen = frozen && trace[i].Consumed == startAmmo && !trace[i].Present;
                }
                checks.Add((frozen, name + " 的持有物摘掉之后耗弹数又变了、或持有物又出现了"));
            }
        }
        return checks;
    }

    /// <summary>
    /// 对账每颗子弹的出身(<paramref name="shots"/> 按放出的先后):跳射标志、枪种、技能号(普攻是 0)都与场景一致;
    /// 序号小于 <paramref name="startAmmo"/> 的子弹带着装载时的那个持有物,之后放的不带。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckOrigins(IReadOnlyList<ShotOrigin> shots, int startAmmo, bool expectJumpShot, int expectGunKind, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((shots.Count > 0, name + " 没有子弹可以核对出身"));
        int wrongJump = 0;
        int wrongGun = 0;
        int wrongSkill = 0;
        int missingHolding = 0;
        int strayHolding = 0;
        for (int i = 0; i < shots.Count; i++)
        {
            ShotOrigin o = shots[i];
            wrongJump += o.IsJumpShot == expectJumpShot ? 0 : 1;
            wrongGun += o.GunKind == expectGunKind ? 0 : 1;
            wrongSkill += o.SkillId == 0 ? 0 : 1;
            if (i < startAmmo)
            {
                missingHolding += o.HasHolding && o.IsLoadedHolding ? 0 : 1;
            }
            else
            {
                strayHolding += o.HasHolding ? 1 : 0;
            }
        }
        checks.Add((wrongJump == 0, name + " 有 " + wrongJump + " 颗子弹的跳射标志与场景不符"));
        checks.Add((wrongGun == 0, name + " 有 " + wrongGun + " 颗子弹的枪种与身上的枪不符"));
        checks.Add((wrongSkill == 0, name + " 有 " + wrongSkill + " 颗子弹的技能号不是 0(普攻)"));
        checks.Add((missingHolding == 0, name + " 有 " + missingHolding + " 颗弹药还没打光时放出的子弹没有带装载时的持有物"));
        checks.Add((strayHolding == 0, name + " 有 " + strayHolding + " 颗打光之后放出的子弹还带着持有物"));
        return checks;
    }

    /// <summary>
    /// 一类命中的成对对照与期望对账。<see cref="Change.Unchanged"/>:每一对逐位相同;<see cref="Change.Raised"/>:每一对 Buffed ≥ Base、至少一对严格更大、合计更大;
    /// <see cref="Change.CritOnly"/>:非暴击的对逐位相同,暴击的对 Buffed ≥ Base,且至少有一个暴击样本、至少一个暴击样本严格更大。
    /// 样本不足(<paramref name="minPairs"/>)算失败:没有足够的成对样本就没法下结论。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckPairs(IReadOnlyList<Pair> pairs, Change expected, int minPairs, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        checks.Add((pairs.Count >= minPairs, name + " 的成对样本不足(" + pairs.Count + " 对,至少要 " + minPairs + " 对)"));
        if (pairs.Count < minPairs || pairs.Count == 0)
        {
            return checks;
        }
        switch (expected)
        {
            case Change.Unchanged:
            {
                int differ = pairs.Count(p => p.Buffed != p.Base);
                checks.Add((differ == 0, name + " 应与基线逐位相同,但有 " + differ + " 对不同"));
                break;
            }
            case Change.Raised:
            {
                int lower = pairs.Count(p => p.Buffed < p.Base);
                int higher = pairs.Count(p => p.Buffed > p.Base);
                long sumBase = pairs.Sum(p => (long)p.Base);
                long sumBuffed = pairs.Sum(p => (long)p.Buffed);
                checks.Add((lower == 0, name + " 有 " + lower + " 对比基线更小(增益只该让伤害变大)"));
                checks.Add((higher >= 1, name + " 没有一对比基线严格更大(增益没有进伤害)"));
                checks.Add((sumBuffed > sumBase, name + " 的伤害合计没有大于基线的合计"));
                break;
            }
            default:
            {
                int nonCritDiffer = pairs.Count(p => !p.Critical && p.Buffed != p.Base);
                int critLower = pairs.Count(p => p.Critical && p.Buffed < p.Base);
                int critSamples = pairs.Count(p => p.Critical);
                int critHigher = pairs.Count(p => p.Critical && p.Buffed > p.Base);
                checks.Add((nonCritDiffer == 0, name + " 的非暴击命中应与基线逐位相同,但有 " + nonCritDiffer + " 对不同"));
                checks.Add((critLower == 0, name + " 有 " + critLower + " 个暴击命中比基线更小"));
                checks.Add((critSamples >= 1, name + " 没有暴击样本,无法核对暴击伤害加成"));
                checks.Add((critSamples == 0 || critHigher >= 1, name + " 的暴击命中没有一个比基线严格更大(暴击伤害加成没有进伤害)"));
                break;
            }
        }
        return checks;
    }

    /// <summary>
    /// 登记里的一组属性项在这一类命中里会怎样(期望表,纯函数,只看登记的条件与取值,不调用 <see cref="GunnerBuffRules.Evaluate"/>):
    /// 有消费者(<see cref="GunnerBuffRules.IsConsumed"/>)、数值为正、条件成立的项才算数;条件:无条件恒成立、只跳射只在空中子弹、只左轮只在枪种为左轮、技能白名单对普攻永不成立(普攻的技能号是 0);
    /// 属性号 0 与 6(物理)作用在物理命中、1 与 7(魔法)作用在魔法命中,暴击伤害(50)作用在任何命中,但只改暴击的那一击;加和模式的攻击力(属性号 0 与 1 的模式 0)不看条件(与规则函数的"加和"一致)。
    /// </summary>
    internal static Change ExpectedChange(IReadOnlyList<Entry> entries, HitKind kind, int gunKind, bool magicalHit)
    {
        bool raised = false;
        bool critical = false;
        foreach (Entry e in entries)
        {
            if (e.Value <= 0.0 || !GunnerBuffRules.IsConsumed(e.StatType, e.Mode))
            {
                continue;
            }
            bool physicalStat = e.StatType == BuffStatIds.PhysicalAttack || e.StatType == BuffStatIds.PhysicalAttackPercent;
            bool magicalStat = e.StatType == BuffStatIds.MagicalAttack || e.StatType == BuffStatIds.MagicalAttackPercent;
            bool sumAttack = (e.StatType == BuffStatIds.PhysicalAttack || e.StatType == BuffStatIds.MagicalAttack) && e.Mode == BuffValueMode.Sum;
            if (!sumAttack && !ConditionHolds(e.Condition, kind, gunKind))
            {
                continue;
            }
            if (physicalStat && !magicalHit || magicalStat && magicalHit)
            {
                raised = true;
            }
            else if (e.StatType == BuffStatIds.PhysicalCriticalDamage)
            {
                critical = true;
            }
        }
        return raised ? Change.Raised : critical ? Change.CritOnly : Change.Unchanged;
    }

    /// <summary>登记的条件在这一类命中里成不成立(普攻:技能号 0,所以技能白名单永不成立)。</summary>
    internal static bool ConditionHolds(BuffCondition condition, HitKind kind, int gunKind)
    {
        switch (condition)
        {
            case BuffCondition.None:
                return true;
            case BuffCondition.JumpShotOnly:
                return kind == HitKind.AirBullet;
            case BuffCondition.RevolverOnly:
                return gunKind == GunKinds.Revolver;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ 会话装配与场景驱动(读本机数据)

    /// <summary>
    /// 主角等级固定取命令行 <c>--level</c> 的上限:魔法值付得起各技能的最高等级(1 级的魔法上限放不出其中好几条)。命令行给的 <c>--level</c> 对本检查不起作用。
    /// </summary>
    internal const int WireHeroLevel = 85;

    /// <summary>一个(职业 × 枪)格子要用的东西。</summary>
    internal sealed class Rig
    {
        public DnfAssets Assets = null!;
        public GameData Data = null!;
        public string MapPath = "";
        public RoomMonsterSpawn Sample;
        public int Job;
        public GunInfoRow Row = null!;
        public ItemInfo Weapon = null!;
        public Options Opts = null!;

        /// <summary>每类命中上一次成功的位置(<see cref="Candidates"/> 把它排在最前)。</summary>
        public readonly Dictionary<HitKind, (int Gap, int Wait)> Preferred = new();

        /// <summary>主角出生点(造一个空房间会话读出来,每个格子读一次)与朝向。</summary>
        public double StartX, StartY;
        public bool StartFacingLeft;

        /// <summary>身上这把枪的种类(枪资料表那一行的 [sub type],<see cref="GunKinds"/>)。</summary>
        public int GunKind => Row.SubType;

        public int Level => WireHeroLevel;

        /// <summary>读出主角出生点与朝向;会话造不出返回假。</summary>
        public bool Prepare()
        {
            RoomCombatSession? probe = MakeSession(this, Opts.Seed, GunnerShoot.NoMonsters, null);
            if (probe == null)
            {
                return false;
            }
            StartX = probe.Hero.X;
            StartY = probe.Hero.Y;
            StartFacingLeft = probe.Hero.FacingLeft;
            return true;
        }

        /// <summary>怪物摆在主角出生点朝向一侧 <see cref="FarDistance"/> 像素、同一深度(与 <see cref="GunnerShoot.MonsterAhead"/> 同一个摆法)。</summary>
        public Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> FarPlan()
        {
            double x = StartX + (StartFacingLeft ? -FarDistance : FarDistance);
            var placed = new RoomMonsterSpawn(Sample.Code, Sample.FlagA, Sample.FlagB, (int)Math.Round(x), (int)Math.Round(StartY), 0, Sample.Grade, Sample.FlagC,
                Sample.Placement, Sample.Class);
            return _ => new[] { placed };
        }
    }

    /// <summary>要放的技能:匿名号、技能号、学到的等级、是不是弹药制(状态 0x0d)。技能号只在内存里用,不打印。</summary>
    internal sealed class Pick
    {
        public string Label = "";
        public int SkillId;
        public int Level;
        public bool Ammo;
    }

    /// <summary>
    /// 包住会话当前的两个换件口(地面与空中的瞄准):每颗子弹打出去的回调里记下子弹对象(此时出身已经写好),其余原样转交、答案不改。
    /// 同一步出生就打中的子弹不会留在场上,只有这样才看得见它。
    /// </summary>
    internal sealed class BulletSpy : IGroundShotAim, IAirShotAim
    {
        private readonly IGroundShotAim _ground;
        private readonly IAirShotAim _air;

        public BulletSpy(RoomCombatSession session)
        {
            _ground = session.GroundShotAim;
            _air = session.AirShotAim;
            session.GroundShotAim = this;
            session.AirShotAim = this;
        }

        /// <summary>按先后记下的子弹(地面与空中放在一起)。</summary>
        public List<HeroProjectile> Shots { get; } = new();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher) => _ground.ChooseStance(hero, dirX, dirY, finisher);

        void IGroundShotAim.AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Shots.Add(shot);
            _ground.AfterFire(hero, release, shot);
        }

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release) => _air.PitchCorrectionDegrees(hero, release);

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release) => _air.YawCorrectionDegrees(hero, release);

        void IAirShotAim.AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
            Shots.Add(shot);
            _air.AfterFire(hero, release, shot);
        }
    }

    /// <summary>一次会话里第一次命中的观察。</summary>
    internal sealed class HitSample
    {
        public bool Hit;
        public HitKind Kind;

        /// <summary>这一击弹出的伤害数字(只在内存里比大小,不打印)。</summary>
        public int Damage;
        public bool Critical;

        /// <summary>命中的子弹的攻击信息是魔法的(公式用的攻击类别;近战挥击读不到攻击信息,按物理)。</summary>
        public bool Magical;

        /// <summary>这一击里持有物真的参与了公式(<see cref="RoomCombatSession.HoldingShotHits"/> 加了一)。</summary>
        public bool HoldingUsed;

        /// <summary>弹出的伤害数字之和等于这一步总伤害的增量。</summary>
        public bool Consistent = true;

        /// <summary>命中的子弹(同一步出生就打中的也记得到);近战为 null。</summary>
        public HeroProjectile? Bullet;
    }

    /// <summary>一次探测的程序:施法(或原地等同样长的时间)、可选的"对空开枪直到持有物摘掉"、摆位、再打到第一次命中。</summary>
    internal sealed record Plan(bool Cast, int IdleSteps, bool Deplete, int VoidSteps, int DrainSteps, HitKind Kind, int Gap, int Wait);

    /// <summary>一次探测的结果。</summary>
    internal sealed class WireRun
    {
        /// <summary>前面的阶段都顺利:会话造得出、技能放出来并结束、对空阶段没有命中。</summary>
        public bool Ok;

        /// <summary>不顺利的原因(只在失败时写,不含数值)。</summary>
        public string Why = "";

        public int CastSteps;
        public int VoidSteps;
        public int DrainSteps;

        /// <summary>施法结束后身上限时增益的属性项(弹药制与基线为空)。</summary>
        public IReadOnlyList<Entry> Entries = Array.Empty<Entry>();

        public HitSample First = new();
    }

    private static void Idle(RoomCombatSession session)
    {
        session.SkillsHeld = SkillKeys.None;
        session.Update(StepMs, 0, 0, false, false);
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="rig"/> 的武器、经服务端技能树把 <paramref name="pick"/> 学到并放进快捷格 0(键 A;<paramref name="pick"/> 为 null 时一个也不学),
    /// 用职业档案造副本房间会话(与联网副本宿主同一个入口)。基线与有增益的会话走同一条装配路径,只差有没有按那个键。
    /// </summary>
    internal static RoomCombatSession? MakeSession(Rig rig, int seed, Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan, Pick? pick)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)rig.Weapon.Part, (uint)rig.Weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, rig.Job, 0, 0, 0, rig.Level, "wire", "wire", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(rig.Data, null, hero);
        if (progress == null)
        {
            return null;
        }
        var rows = new List<OnlineSkillRow>();
        var quick = new List<int>();
        if (pick != null)
        {
            rows.Add(new OnlineSkillRow(pick.SkillId, pick.Level, 0));
            quick.Add(pick.SkillId);
        }
        progress.ApplyOnlineSkills(new OnlineSkillSyncData(0, 0, rows, quick, null));
        RoomCombatSession? session = DemoCombat.CreateJobSession(rig.Assets, rig.MapPath, rig.Job, seed, !rig.Opts.NoDamage, progress, plan);
        if (session != null)
        {
            GunnerShoot.ApplyScatterPolicy(session, false);
        }
        return session;
    }

    /// <summary>施法结束:主角离开技能动作、并且增益已经挂上(弹药制:持有物装好;限时:登记里有一条)。</summary>
    private static bool CastDone(RoomCombatSession s, Pick pick)
    {
        return s.Hero.Motion != HeroMotion.Skill && (pick.Ammo ? HoldingLive(s) : s.Buffs.Count > 0);
    }

    /// <summary>持有物在场(装了、没打光淡出走完、没被摘掉):失效之后 <see cref="HeroBuffs.Holding"/> 里的对象还在,但 <see cref="GunnerHolding.Active"/> 为假。</summary>
    private static bool HoldingLive(RoomCombatSession s) => s.Buffs.Holding is { Active: true };

    private static IReadOnlyList<Entry> EntriesOf(RoomCombatSession s)
    {
        var list = new List<Entry>();
        foreach (HeroBuff buff in s.Buffs.Active)
        {
            foreach (HeroBuffEntry e in buff.Entries)
            {
                list.Add(new Entry(e.StatType, e.Mode, e.Condition, e.Value));
            }
        }
        return list;
    }

    /// <summary>
    /// 跑一次探测。程序:站稳 → 施法(按键 A,等施法动作结束)或原地等 <see cref="Plan.IdleSteps"/> 步 → (可选)对着远处的怪物按住攻击键直到持有物摘掉、松开、等链与子弹结束 →
    /// 把主角摆到怪物前 <see cref="Plan.Gap"/> 像素(同一条线、朝向不变)、站稳 → 按场景打到第一次命中。怪物一直在施法时的远处(<see cref="FarDistance"/>),不动、不挨打;
    /// 同种子的会话里第 i 击的伤害种子相同(会话的随机源只在命中结算里取),所以基线与有增益时第一击可以成对比。
    /// </summary>
    internal static WireRun Play(Rig rig, Pick? pick, int seed, Plan plan)
    {
        var run = new WireRun();
        RoomCombatSession? s = MakeSession(rig, seed, rig.FarPlan(), pick);
        if (s == null || s.Monsters.Count != 1 || s.Vitals == null)
        {
            run.Why = "带怪物的会话造不出、怪物数不是 1 或没有生命值";
            return run;
        }
        TownHero hero = s.Hero;
        var spy = new BulletSpy(s);
        for (int i = 0; i < SettleSteps; i++)
        {
            Idle(s);
        }
        if (plan.Cast)
        {
            if (pick == null)
            {
                run.Why = "要施法但没有技能";
                return run;
            }
            s.Vitals.Restore();
            s.Update(StepMs, 0, 0, false, false, SkillKeys.A);
            run.CastSteps = 1;
            if (s.Skills.LastCastResult != SkillCastResult.Cast)
            {
                run.Why = "技能没有放出来(" + s.Skills.LastCastResult + ")";
                return run;
            }
            while (run.CastSteps < CastCap && !CastDone(s, pick))
            {
                Idle(s);
                run.CastSteps++;
            }
            if (!CastDone(s, pick))
            {
                run.Why = "施法动作没有在上限内结束或增益没有挂上";
                return run;
            }
            run.Entries = EntriesOf(s);
        }
        else
        {
            for (int i = 0; i < plan.IdleSteps; i++)
            {
                Idle(s);
            }
        }
        if (plan.Deplete)
        {
            if (plan.Cast)
            {
                while (run.VoidSteps < VoidCap && HoldingLive(s))
                {
                    s.SkillsHeld = SkillKeys.Attack;
                    s.Update(StepMs, 0, 0, run.VoidSteps == 0, false);
                    run.VoidSteps++;
                }
                if (HoldingLive(s))
                {
                    run.Why = "对空开枪没能在上限内把持有物打光摘掉";
                    return run;
                }
            }
            else
            {
                for (int i = 0; i < plan.VoidSteps; i++)
                {
                    s.SkillsHeld = SkillKeys.Attack;
                    s.Update(StepMs, 0, 0, i == 0, false);
                }
                run.VoidSteps = plan.VoidSteps;
            }
            s.SkillsHeld = SkillKeys.None;
            if (plan.Cast)
            {
                while (run.DrainSteps < DrainCap && (hero.GroundShotActive || spy.Shots.Any(b => !b.Finished)))
                {
                    Idle(s);
                    run.DrainSteps++;
                }
            }
            else
            {
                for (int i = 0; i < plan.DrainSteps; i++)
                {
                    Idle(s);
                }
                run.DrainSteps = plan.DrainSteps;
            }
        }
        if (s.Hits != 0 || s.Monsters[0].LastAttackerId != 0)
        {
            run.Why = "摆位之前怪物就挨过打(离得不够远)";
            return run;
        }
        MonsterActor monster = s.Monsters[0];
        double dir = hero.FacingLeft ? -1.0 : 1.0;
        hero.Teleport(monster.X - dir * plan.Gap, monster.Y);
        for (int i = 0; i < SettleSteps; i++)
        {
            Idle(s);
        }
        run.Ok = true;
        var known = new HashSet<HitPopup>(s.Popups);
        if (plan.Kind == HitKind.AirBullet)
        {
            s.Update(StepMs, 0, 0, false, true);
            for (int i = 0; i < MaxJumpSteps && hero.Z <= 0; i++)
            {
                Idle(s);
            }
            if (hero.Z <= 0)
            {
                run.Ok = false;
                run.Why = "起跳后主角没有离地";
                return run;
            }
            for (int i = 0; i < plan.Wait && hero.Z > 0; i++)
            {
                Idle(s);
            }
        }
        bool landed = false;
        for (int step = 0; step < ScenarioCap; step++)
        {
            int hitsPrev = s.Hits;
            int shotHitsPrev = s.HeroShotHits;
            int holdingPrev = s.HoldingShotHits;
            long damagePrev = s.TotalDamage;
            if (plan.Kind == HitKind.AirBullet)
            {
                s.SkillsHeld = SkillKeys.None;
                s.Update(StepMs, 0, 0, hero.Z > 0, false);
            }
            else
            {
                s.SkillsHeld = SkillKeys.Attack;
                s.Update(StepMs, 0, 0, step == 0, false);
            }
            if (s.Hits > hitsPrev)
            {
                run.First = Observe(s, spy, known, shotHitsPrev, holdingPrev, damagePrev);
                return run;
            }
            landed = landed || hero.Z <= 0;
            if (plan.Kind == HitKind.AirBullet && landed && spy.Shots.All(b => b.Finished))
            {
                break;
            }
        }
        return run;
    }

    /// <summary>第一次命中那一步结束时的观察:伤害数字、暴击、种类(近战还是哪种子弹)、命中的子弹与它的攻击信息。</summary>
    private static HitSample Observe(RoomCombatSession s, BulletSpy spy, HashSet<HitPopup> known, int shotHitsPrev, int holdingPrev, long damagePrev)
    {
        var sample = new HitSample { Hit = true };
        var fresh = new List<HitPopup>();
        foreach (HitPopup p in s.Popups)
        {
            if (known.Add(p) && (p.Flags & DamageNumberFlags.AttackerIsHero) != 0 && p.Value > 0)
            {
                fresh.Add(p);
            }
        }
        if (fresh.Count == 0)
        {
            sample.Consistent = false;
        }
        else
        {
            sample.Damage = fresh[0].Value;
            sample.Critical = (fresh[0].Flags & DamageNumberFlags.Critical) != 0;
            sample.Consistent = fresh.Sum(p => (long)p.Value) == s.TotalDamage - damagePrev;
        }
        sample.HoldingUsed = s.HoldingShotHits > holdingPrev;
        if (s.HeroShotHits > shotHitsPrev)
        {
            HeroProjectile? bullet = spy.Shots.FirstOrDefault(b => b.Hit);
            sample.Bullet = bullet;
            sample.Kind = bullet != null && bullet.Origin.IsJumpShot ? HitKind.AirBullet : HitKind.GroundBullet;
            sample.Magical = bullet != null && bullet.Strike.Input.Kind == AttackKind.Magic;
        }
        else
        {
            sample.Kind = HitKind.Melee;
        }
        return sample;
    }

    // ------------------------------------------------------------------ (a) 耗弹探测

    /// <summary>摘掉持有物之后再多开几枪才收工(用来核对摘掉之后不再耗弹)。</summary>
    internal const int AfterRemovalShots = 3;

    /// <summary>一次耗弹探测的观察。</summary>
    internal sealed class ConsumeRun
    {
        public bool Ok;
        public string Why = "";

        /// <summary>装载时的弹药(只在内存里用,不打印)。</summary>
        public int StartAmmo;

        public readonly List<AmmoSample> Trace = new();
        public readonly List<ShotOrigin> Shots = new();

        /// <summary>会话的耗弹计数等于持有物自己记的耗弹数。</summary>
        public bool CountersAgree;
    }

    /// <summary>
    /// 空房间里放 <paramref name="pick"/>(弹药制)、等施法动作结束,再放行:<paramref name="air"/> 为假时站在地上按住攻击键(地面链),一直开到持有物打光、淡出走完摘掉、
    /// 再多开 <see cref="AfterRemovalShots"/> 枪;为真时起跳、在空中按住攻击键直到落地(跳射,一次腾空的发数有上限,不要求打光)。每步记一个采样点,每颗子弹记出身。
    /// </summary>
    internal static ConsumeRun Consume(Rig rig, Pick pick, int seed, bool air)
    {
        var run = new ConsumeRun();
        RoomCombatSession? s = MakeSession(rig, seed, GunnerShoot.NoMonsters, pick);
        if (s == null || s.Vitals == null)
        {
            run.Why = "会话造不出或没有生命值";
            return run;
        }
        TownHero hero = s.Hero;
        for (int i = 0; i < SettleSteps; i++)
        {
            Idle(s);
        }
        s.Vitals.Restore();
        s.Update(StepMs, 0, 0, false, false, SkillKeys.A);
        if (s.Skills.LastCastResult != SkillCastResult.Cast)
        {
            run.Why = "技能没有放出来(" + s.Skills.LastCastResult + ")";
            return run;
        }
        int steps = 1;
        while (steps < CastCap && !CastDone(s, pick))
        {
            Idle(s);
            steps++;
        }
        GunnerHolding? holding = s.Buffs.Holding;
        if (!CastDone(s, pick) || holding == null || holding.Ammo <= 0)
        {
            run.Why = "施法没有结束、持有物没有装好或弹药不是正数";
            return run;
        }
        run.StartAmmo = holding.Ammo;
        int firedAt = s.HeroShotsFired;
        int consumedAt = s.HoldingShotsConsumed;
        var spy = new BulletSpy(s);
        if (!air)
        {
            int removedFired = -1;
            for (int step = 0; step < VoidCap; step++)
            {
                s.SkillsHeld = SkillKeys.Attack;
                s.Update(StepMs, 0, 0, step == 0, false);
                AmmoSample sample = Sample(s, firedAt, consumedAt);
                run.Trace.Add(sample);
                if (!sample.Present && removedFired < 0)
                {
                    removedFired = sample.Fired;
                }
                if (removedFired >= 0 && sample.Fired >= removedFired + AfterRemovalShots)
                {
                    break;
                }
            }
            s.SkillsHeld = SkillKeys.None;
        }
        else
        {
            s.Update(StepMs, 0, 0, false, true);
            for (int i = 0; i < MaxJumpSteps && hero.Z <= 0; i++)
            {
                Idle(s);
            }
            if (hero.Z <= 0)
            {
                run.Why = "起跳后主角没有离地";
                return run;
            }
            bool landed = false;
            for (int step = 0; step < ScenarioCap; step++)
            {
                s.SkillsHeld = SkillKeys.None;
                s.Update(StepMs, 0, 0, hero.Z > 0, false);
                run.Trace.Add(Sample(s, firedAt, consumedAt));
                landed = landed || hero.Z <= 0;
                if (landed && spy.Shots.All(b => b.Finished))
                {
                    break;
                }
            }
        }
        foreach (HeroProjectile bullet in spy.Shots)
        {
            HeroShotOrigin o = bullet.Origin;
            run.Shots.Add(new ShotOrigin(o.IsJumpShot, o.GunKind, o.SkillId, o.Holding != null, ReferenceEquals(o.Holding, holding)));
        }
        run.CountersAgree = holding.Consumed == s.HoldingShotsConsumed - consumedAt;
        run.Ok = true;
        return run;
    }

    private static AmmoSample Sample(RoomCombatSession s, int firedAt, int consumedAt)
    {
        GunnerHolding? h = s.Buffs.Holding;
        return new AmmoSample(s.HeroShotsFired - firedAt, s.HoldingShotsConsumed - consumedAt, h != null && h.Active, h?.Ammo ?? -1, h != null && h.Fading);
    }

    // ------------------------------------------------------------------ (b)(c) 成对对照

    /// <summary>
    /// 每类命中的位置候选(像素间距、空中起跳后再等的步数);按顺序试,取第一个让这一类命中成立的。空中的网格与 <c>gunner-check shoot</c> 的空中位置表同一组数:
    /// 有的枪种的跳射只在某些起跳时刻与间距才打得中怪。
    /// </summary>
    private static readonly int[] MeleeGaps = { 40, 30, 50, 20, 60, 70, 80, 90 };

    private static readonly int[] GroundGaps = { 130, 110, 160, 100, 200, 230, 260 };

    private static readonly int[] AirWaitList = { 0, 65, 90, 10, 25, 45, 80, 100 };

    private static readonly int[] AirGapList = { 70, 110, 160, 230 };

    /// <summary>暴击样本:从 <c>--seed</c> 往后这么多号开始找、最多找几个种子、要几个。</summary>
    internal const int CritSeedBase = 1000;

    internal const int CritScan = 60;
    internal const int CritWanted = 2;

    /// <summary>成对样本至少要几对才能下结论。</summary>
    internal const int MinPairs = 2;

    /// <summary>某类命中的位置候选序列;上一次成功的位置排最前(同一把枪的各个种子、各个增益多半共用同一个位置,省得每次从头试)。</summary>
    internal static IEnumerable<(int Gap, int Wait)> Candidates(Rig rig, HitKind kind)
    {
        (int Gap, int Wait)? first = rig.Preferred.TryGetValue(kind, out (int Gap, int Wait) p) ? p : null;
        if (first.HasValue)
        {
            yield return first.Value;
        }
        IEnumerable<(int Gap, int Wait)> all;
        if (kind == HitKind.Melee)
        {
            all = MeleeGaps.Select(g => (g, 0));
        }
        else if (kind == HitKind.GroundBullet)
        {
            all = GroundGaps.Select(g => (g, 0));
        }
        else
        {
            all = AirWaitList.SelectMany(w => AirGapList.Select(g => (g, w)));
        }
        foreach ((int gap, int wait) in all)
        {
            if (!first.HasValue || first.Value != (gap, wait))
            {
                yield return (gap, wait);
            }
        }
    }

    /// <summary>一类命中的一组成对样本。</summary>
    internal sealed class PairSet
    {
        public readonly List<Pair> Pairs = new();
        public IReadOnlyList<Entry> Entries = Array.Empty<Entry>();
        public bool Magical;
        public int Invalid;
        public int CritFlips;
        public int CastSteps;

        /// <summary>第一个探测没跑成的原因(没有为空)。</summary>
        public string Why = "";
    }

    /// <summary>两次探测可以成对比:都顺利、都命中、都是这一类命中、伤害数字与总伤害对得上、子弹命中的攻击信息(物理魔法、技能项)相同。</summary>
    internal static bool Comparable(WireRun buffed, WireRun baseline, HitKind kind)
    {
        if (!buffed.Ok || !baseline.Ok || !buffed.First.Hit || !baseline.First.Hit)
        {
            return false;
        }
        if (buffed.First.Kind != kind || baseline.First.Kind != kind || !buffed.First.Consistent || !baseline.First.Consistent)
        {
            return false;
        }
        if (kind == HitKind.Melee)
        {
            return true;
        }
        HeroProjectile? a = buffed.First.Bullet;
        HeroProjectile? b = baseline.First.Bullet;
        return a != null && b != null && a.Strike.Input.Kind == b.Strike.Input.Kind && a.Strike.Magical == b.Strike.Magical && a.Strike.DamageBonus == b.Strike.DamageBonus
            && a.Strike.SkillRatePercent == b.Strike.SkillRatePercent && a.Strike.SkillFixed == b.Strike.SkillFixed;
    }

    /// <summary>
    /// 为一个种子找一对可比的样本:按位置候选逐个试——有增益的那一次(<paramref name="deplete"/> 为真时先对空开枪打光淡出)先跑,第一击不是这一类命中就换下一个位置;
    /// 命中了再跑基线(同一技能已学但不按键、等同样多的施法步数、同样的对空开枪与排空步数,所以两边程序逐步相同),两边能比就收下。没有候选可用返回 false。
    /// </summary>
    internal static bool TryPair(Rig rig, Pick pick, int seed, HitKind kind, bool deplete, out WireRun buffed, out WireRun baseline)
    {
        buffed = new WireRun();
        baseline = new WireRun();
        foreach ((int gap, int wait) in Candidates(rig, kind))
        {
            WireRun a = Play(rig, pick, seed, new Plan(true, 0, deplete, 0, 0, kind, gap, wait));
            if (!a.Ok)
            {
                buffed = a;      // 探测本身没跑成(施法放不出、持有物摘不掉、怪物被提前打到……)与位置无关,换位置没有用
                return false;
            }
            if (!a.First.Hit || a.First.Kind != kind || !a.First.Consistent)
            {
                continue;
            }
            WireRun b = Play(rig, pick, seed, new Plan(false, a.CastSteps, deplete, a.VoidSteps, a.DrainSteps, kind, gap, wait));
            if (Comparable(a, b, kind))
            {
                rig.Preferred[kind] = (gap, wait);
                buffed = a;
                baseline = b;
                return true;
            }
        }
        return false;
    }

    /// <summary>收集一类命中的成对样本:每个种子 <see cref="TryPair"/> 一次;凑不出对的计入 <see cref="PairSet.Invalid"/>。</summary>
    internal static PairSet Collect(Rig rig, Pick pick, HitKind kind, bool deplete, IReadOnlyList<int> seeds)
    {
        var set = new PairSet();
        foreach (int seed in seeds)
        {
            if (!TryPair(rig, pick, seed, kind, deplete, out WireRun buffed, out WireRun baseline))
            {
                set.Invalid++;
                if (!buffed.Ok && set.Why.Length == 0)
                {
                    set.Why = buffed.Why;
                }
                continue;
            }
            if (buffed.First.Critical != baseline.First.Critical)
            {
                set.CritFlips++;
            }
            set.Pairs.Add(new Pair(baseline.First.Damage, buffed.First.Damage, baseline.First.Critical));
            if (set.Pairs.Count == 1)
            {
                set.Entries = buffed.Entries;
                set.Magical = baseline.First.Magical;
                set.CastSteps = buffed.CastSteps;
            }
        }
        return set;
    }

    /// <summary>
    /// 第一击是暴击的种子(从 <see cref="CritSeedBase"/> 往后找,最多 <see cref="CritScan"/> 个种子里取 <see cref="CritWanted"/> 个):基线上按位置候选找到这一类命中的第一个位置,看那一击暴不暴击。
    /// 暴击由种子与这一类命中的攻击信息定,有的枪种的某一类命中不会暴击(返回空表)——那一类就没有暴击样本可看。
    /// </summary>
    internal static List<int> CritSeeds(Rig rig, HitKind kind)
    {
        var seeds = new List<int>();
        for (int j = 0; j < CritScan && seeds.Count < CritWanted; j++)
        {
            int seed = rig.Opts.Seed + CritSeedBase + j;
            foreach ((int gap, int wait) in Candidates(rig, kind))
            {
                WireRun r = Play(rig, null, seed, new Plan(false, 0, false, 0, 0, kind, gap, wait));
                if (r.Ok && r.First.Hit && r.First.Kind == kind && r.First.Consistent)
                {
                    if (r.First.Critical)
                    {
                        seeds.Add(seed);
                    }
                    break;
                }
            }
        }
        return seeds;
    }

    // ------------------------------------------------------------------ 命令

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>要核对的职业:命令行给了 <c>--only-job</c> 就只有那一个;没给(负数)就是两个枪手职业。</summary>
    internal static IReadOnlyList<int> SelectedJobs(int filter) => Jobs.Where(job => filter < 0 || filter == job).ToList();

    /// <summary>三类命中的核对顺序。</summary>
    private static readonly HitKind[] Kinds = { HitKind.AirBullet, HitKind.GroundBullet, HitKind.Melee };

    /// <summary>按匿名号找要放的技能:0x11 限时增益与 0x0d 弹药制各查职业登记表,等级取可学的最高级;登记里没有或技能目录里读不到为 null。</summary>
    internal static Pick? FindPick(int job, SkillCatalog catalog, string label)
    {
        foreach (JobBuffEntry e in SkillRecipes.Default.AllJobBuffs)
        {
            if (e.Job == job && e.Recipe.Label == label)
            {
                SkillDef? def = catalog.Find(e.Recipe.SkillId);
                return def == null ? null : new Pick { Label = label, SkillId = e.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = false };
            }
        }
        foreach (JobThrowEntry e in SkillRecipes.Default.AllJobThrows)
        {
            if (e.Job == job && e.Recipe.Label == label)
            {
                SkillDef? def = catalog.Find(e.Recipe.SkillId);
                return def == null ? null : new Pick { Label = label, SkillId = e.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = true };
            }
        }
        return null;
    }

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        if (opts.NoDamage)
        {
            throw new UserError("gunner-check wire 要走原版公式伤害(比的就是伤害数字),不能带 --no-damage");
        }
        var watch = Stopwatch.StartNew();
        var tally = new GunnerShoot.Tally();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        string? mapPath = null;
        int monsters = 0;
        try
        {
            mapPath = GunnerShoot.PickRoom(assets, opts.Dungeon, out monsters);
            tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        }
        catch (DnfFormatException e)
        {
            tally.Check(false, "副本的房间池读不出(" + e.GetType().Name + ")");
        }
        GunInfoTable? table = null;
        try
        {
            table = data.GunInfo;
            tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        }
        catch (DnfFormatException e)
        {
            tally.Check(false, "枪资料表读不出(" + e.GetType().Name + ")");
        }
        if (mapPath != null && table != null && table.Count > 0)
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
                    + string.Join("、", Enumerable.Range(0, SeedCount).Select(i => (opts.Seed + i).ToString(CultureInfo.InvariantCulture)))
                    + ";主角固定取等级上限(魔法值才放得起各技能)");
                foreach (int job in SelectedJobs(opts.JobFilter))
                {
                    WireJob(assets, data, table, gear, mapPath, sample.Value, job, opts, tally);
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static void WireJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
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
        SkillCatalog skills = SkillCatalog.Load(data, job);
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            var rig = new Rig { Assets = assets, Data = data, MapPath = mapPath, Sample = sample, Job = job, Row = row, Weapon = weapon, Opts = opts };
            WireGun(rig, skills, tally);
        }
    }

    private static string KindShort(HitKind kind) => kind == HitKind.AirBullet ? "空中" : kind == HitKind.GroundBullet ? "地面" : "近战";

    private static string Observed(PairSet set) => set.Pairs.Count == 0 ? "无样本" : ChangeWord(set.Pairs.Any(p => p.Buffed != p.Base));

    /// <summary>一组成对样本对账:期望 + 暴击与否不该被增益改变。返回通过与否(这一组新增的失败数为 0)。</summary>
    private static bool CheckSet(GunnerShoot.Tally tally, string name, PairSet set, Change expected)
    {
        int before = tally.Failures;
        var checks = CheckPairs(set.Pairs, expected, MinPairs, name);
        checks.Add((set.CritFlips == 0, name + " 有 " + set.CritFlips + " 对的暴击与否与基线不同(增益不该改变暴击与否)"));
        checks.Add((set.Why.Length == 0, name + " 的探测没跑成:" + set.Why));
        foreach ((bool ok, string what) in checks)
        {
            tally.Check(ok, what);
        }
        return tally.Failures == before;
    }

    private static bool CheckConsumptionRun(GunnerShoot.Tally tally, Rig rig, Pick pick, int seed, bool air, string name)
    {
        int before = tally.Failures;
        ConsumeRun run = Consume(rig, pick, seed, air);
        tally.Check(run.Ok, name + " 的耗弹探测没跑成:" + run.Why);
        if (run.Ok)
        {
            var checks = CheckConsumption(run.Trace, run.StartAmmo, GunnerBuffRules.FadeWindowMs / StepMs, !air, name);
            checks.AddRange(CheckOrigins(run.Shots, run.StartAmmo, air, rig.GunKind, name));
            checks.Add((run.CountersAgree, name + " 的会话耗弹计数与持有物自己记的耗弹数不一致"));
            foreach ((bool ok, string what) in checks)
            {
                tally.Check(ok, what);
            }
        }
        return tally.Failures == before;
    }

    private static void WireGun(Rig rig, SkillCatalog skills, GunnerShoot.Tally tally)
    {
        string name = "职业 " + rig.Job + " 枪 " + rig.GunKind;
        try
        {
            bool ready = rig.Prepare();
            tally.Check(ready, name + " 的联网主角会话造不出");
            if (!ready)
            {
                return;
            }
            Console.WriteLine("  枪 " + rig.GunKind + ":");
            var picks = new Dictionary<string, Pick>();
            foreach (string label in GunnerBuffsCheck.AmmoLabels.Concat(GunnerBuffsCheck.TimedLabels))
            {
                Pick? pick = FindPick(rig.Job, skills, label);
                tally.Check(pick != null, name + " " + label + " 在登记表或技能目录里找不到");
                if (pick != null)
                {
                    picks[label] = pick;
                }
            }
            var seeds = Enumerable.Range(0, SeedCount).Select(i => rig.Opts.Seed + i).ToList();
            var crit = new Dictionary<HitKind, List<int>>();
            foreach (HitKind kind in Kinds)
            {
                crit[kind] = CritSeeds(rig, kind);
            }

            var lineA = new List<string>();
            var lineB = new List<string>();
            foreach (string label in GunnerBuffsCheck.AmmoLabels)
            {
                if (!picks.TryGetValue(label, out Pick? pick))
                {
                    continue;
                }
                string who = name + " " + label;
                bool ground = CheckConsumptionRun(tally, rig, pick, seeds[0], false, who + " 地面链耗弹");
                bool air = CheckConsumptionRun(tally, rig, pick, seeds[0], true, who + " 空中跳射耗弹");
                lineA.Add(label + " 地面 " + (ground ? "通过" : "失败") + "、空中 " + (air ? "通过" : "失败"));
                var words = new List<string>();
                foreach (HitKind kind in Kinds)
                {
                    PairSet set = Collect(rig, pick, kind, false, seeds);
                    CheckSet(tally, who + " " + KindName(kind), set, kind == HitKind.Melee ? Change.Unchanged : Change.Raised);
                    words.Add(KindShort(kind) + " " + Observed(set));
                }
                foreach (HitKind kind in new[] { HitKind.AirBullet, HitKind.GroundBullet })
                {
                    PairSet after = Collect(rig, pick, kind, true, seeds);
                    CheckSet(tally, who + " 打光并淡出之后的" + KindName(kind), after, Change.Unchanged);
                    words.Add("打光后" + KindShort(kind) + " " + Observed(after));
                }
                lineB.Add(label + " " + string.Join("、", words));
            }
            Console.WriteLine("    (a) 放行耗弹:" + string.Join(";", lineA));
            Console.WriteLine("    (b) 命中放大(与基线比):" + string.Join(";", lineB));

            var lineC = new List<string>();
            var degraded = new List<string>();
            int critWanted = 0;
            int critChecked = 0;
            foreach (string label in GunnerBuffsCheck.TimedLabels)
            {
                if (!picks.TryGetValue(label, out Pick? pick))
                {
                    continue;
                }
                var words = new List<string>();
                foreach (HitKind kind in Kinds)
                {
                    var withCrit = new List<int>(seeds);
                    withCrit.AddRange(crit[kind]);
                    PairSet set = Collect(rig, pick, kind, false, withCrit);
                    Change expected = ExpectedChange(set.Entries, kind, rig.GunKind, set.Magical);
                    if (expected == Change.CritOnly)
                    {
                        critWanted++;
                        if (set.Pairs.Any(p => p.Critical))
                        {
                            critChecked++;
                        }
                        else
                        {
                            expected = Change.Unchanged;
                            degraded.Add(label + " " + KindShort(kind));
                        }
                    }
                    CheckSet(tally, name + " " + label + " " + KindName(kind), set, expected);
                    words.Add(KindShort(kind) + " " + Observed(set));
                }
                lineC.Add(label + " " + string.Join("、", words));
            }
            Console.WriteLine("    (c) 限时增益(哪类命中会变):" + string.Join(";", lineC));
            tally.Check(critWanted == 0 || critChecked > 0, name + " 的暴击伤害加成在每一类命中上都没有暴击样本可核对");
            if (degraded.Count > 0)
            {
                Console.WriteLine("    降级:" + string.Join("、", degraded) + " 的这类命中在样本里不暴击,暴击伤害加成只能核对\"不变\"");
            }
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    /// <summary>终端里"变 / 不变"的写法。</summary>
    internal static string ChangeWord(bool changed) => changed ? "变" : "不变";

    /// <summary>这一类命中在终端里的名字。</summary>
    internal static string KindName(HitKind kind)
    {
        switch (kind)
        {
            case HitKind.AirBullet:
                return "空中跳射命中";
            case HitKind.GroundBullet:
                return "地面子弹命中";
            default:
                return "近战命中";
        }
    }
}
