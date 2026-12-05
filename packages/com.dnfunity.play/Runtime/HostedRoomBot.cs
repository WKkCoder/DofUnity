using System;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>联网房间自动机(<see cref="HostedRoomBot"/>)停手的原因。</summary>
    public enum HostedBotStop
    {
        /// <summary>还没停手,在打。</summary>
        None = 0,

        /// <summary>联网结算收齐(<see cref="HostedRoomRun.Finished"/>)或结算选项已选定:这一局该做的做完了。自动机不再出手,时间照走,流程在回城延迟之后回城。</summary>
        Settled = 1,

        /// <summary>副本失败:宿主给了复活窗口、失败计时走完了(<see cref="HostedRoomRun.Failed"/>)。流程据此让主角回城。</summary>
        Failed = 2,

        /// <summary>主角倒下而房间没有复活窗口(<see cref="RoomCombatSession.Revive"/> 为 null):再也站不起来,打不下去了。</summary>
        HeroDown = 3,

        /// <summary>整段时间用完了(<see cref="HostedRoomBot.TotalLimitMs"/>),结算还没来。</summary>
        TimedOut = 4,

        /// <summary>房间里还有活着的怪,但连续 <see cref="HostedRoomBot.NoProgressLimitMs"/> 没有任何进展(没打中、没打死、没上报、没打翻物件):走不到、打不着。</summary>
        NoProgress = 5,

        /// <summary>
        /// 本地的怪已经全部打死(也都交了),但联网结算连续 <see cref="HostedRoomBot.NoProgressLimitMs"/> 没有来:服务端没有清图
        /// (多个房间的副本只在最后一间清图;没有出口可走的单房间托管里,这就是"清图没来")或这边与服务端对不上(起始地图的怪记录有本地造不出来的)。
        /// </summary>
        NoSettlement = 6,

        /// <summary>
        /// 联网多房间副本:宿主放弃了这一局(<see cref="HostedRoomRun.Aborted"/>,原因在 <see cref="HostedRoomRun.AbortReason"/>:换房被拒到额度、等不到新房间、
        /// 新房间与服务端怪表对不上、本地迷宫对不上、对端断开……)。优先于 <see cref="Failed"/>(放弃也会让 <see cref="HostedRoomRun.Failed"/> 为真)。流程据此回城。
        /// </summary>
        Aborted = 7,

        /// <summary>
        /// 联网多房间副本:本地的怪已经全部打死、通向下一间的出口也定了,但出口没走成:房间地图里没有这一侧出口的位置(立刻停手),或连续
        /// <see cref="HostedRoomBot.NoProgressLimitMs"/> 没有触发换房、也没有新的进展(走不到门、门顶不开、换房请求一直没有结果)。
        /// </summary>
        NoExit = 8,
    }

    /// <summary>
    /// 联网房间(<see cref="HostedRoomRun"/>)里的无人值守自动机(r16-onlinebot):让既有的自动机(<see cref="DungeonBot"/>)在联网房间里也能打,
    /// 免得批量对真服跑 <c>-dnfbot</c> 时房间里没有人动、击杀包一个也发不出去。
    /// <list type="bullet">
    /// <item>决策不新写:找最近打得到的怪、走位、寻路、出手间隔、主角死了的处理都是 <see cref="DungeonBot.NextInRoom"/>,与离线(<see cref="DungeonBot.Next"/>)是同一份代码、同样的数。</item>
    /// <item>节奏不新写:与 <see cref="DungeonBot.Advance"/> 一样按固定的 1/60 秒心跳补步(一帧最多补 <see cref="DungeonBot.MaxBeatsPerFrame"/> 个、欠账不超过 <see cref="DungeonBot.MaxDebtMs"/>),
    /// 同一局不管帧长是多少打出的是同一场;每个心跳让 <see cref="HostedRoomRun"/> 走一步(本地怪死了由它按序号交给联网战斗,交几次、报什么都是它的事,这里不碰)。</item>
    /// <item>联网房间里主角没有复活窗口(默认 <see cref="RoomCombatSession.Revive"/> 为 null):打不过就躺到底。所以自动机带上限,绝不无限挂机,到了上限就停手(<see cref="Reason"/>、<see cref="LogLine"/> 写明):
    /// <see cref="HostedBotStop.Settled"/> 结算收齐;<see cref="HostedBotStop.HeroDown"/> 主角倒下且没有复活窗口;<see cref="HostedBotStop.TimedOut"/> 整段超时;
    /// <see cref="HostedBotStop.NoProgress"/> 还有怪但长时间没有进展;<see cref="HostedBotStop.NoSettlement"/> 怪都死了结算却不来;<see cref="HostedBotStop.Failed"/> 宿主给的复活窗口走完失败计时。
    /// 上限是有限的正数,构造时就拒绝 0、负数、无穷与 NaN。时间按 <see cref="Advance"/> 收到的毫秒累计(宿主把一帧的时间乘上 <c>-dnftimescale</c> 之后再封顶 100 毫秒),不是墙钟。</item>
    /// <item>停手之后不再出手也不再走位,但时间照走(<see cref="HostedRoomRun.Update(double, int, int, bool, bool)"/> 喂 0 方向):结算收齐之后要等回城延迟走完,流程才回城镇。</item>
    /// <item>与 <c>-dnfnodamage</c> 的关系按既有语义:主角没有生命值,永远不会倒下(<see cref="HostedBotStop.HeroDown"/> 不会出现),怪物打不到他,上限照常生效。</item>
    /// <item><b>多房间(r18-hostmulti)</b>:托管的 <see cref="HostedRoomRun"/> 设了通向下一间的出口(<see cref="HostedRoomRun.ExitSide"/>)时,房间里的怪杀光、金币与物件都处理完(决策是
    /// <see cref="DungeonBot.NextInRoom"/> 给的"出口"意图)之后,自动机用 <see cref="HostedRoomDoorWalker"/> 走向那扇门,触发换房(请求怎么排、新房间怎么进都是宿主与 <see cref="HostedRoomRun"/> 的事);
    /// 换房请求排出去之后站着等(<see cref="HostedRoomRun.MovePending"/>),新房间进来接着打。整段上限与无进展上限<b>仍按整局算</b>(进新房间、排换房请求都算进展):
    /// 新增停手原因 <see cref="HostedBotStop.Aborted"/>(宿主放弃)与 <see cref="HostedBotStop.NoExit"/>(出口没走成)。单房间(没有出口)时这一段不起作用,行为与日志一字不变;
    /// 多房间时日志行末尾多写 <c>room= rooms= moves= refused= exit=</c>(与放弃时的 <c>abort=</c>),只有序号、只数与状态名。</item>
    /// <item><b>按键时间表(V2a,默认关)</b>:设了 <see cref="KeyScript"/>(<c>-dnfonlineauto-keys</c>,联网无人值守驱动给)时,时间表覆盖的那一段心跳里主角的方向、攻击、跳跃、技能键全部取自时间表
    /// (<see cref="CombatScript.Poll(double, out int, out int, out bool, out SkillKeys)"/>,走 6 参数的 <see cref="HostedRoomRun.Update(double, int, int, bool, bool, SkillKeys)"/>),
    /// 机器人自己的决策丢弃——但每个心跳照样做(<see cref="DungeonBot.NextInRoom"/>:它的内部计时、<see cref="Steps"/> 与停手判断照常走,窗口结束后它接着打)。
    /// 时间基准是机器人自己的<b>心跳钟</b>(进入这个心跳时已做过决策的心跳数 × <see cref="CombatScript.StepMs"/>,第一个心跳是 0),不是墙钟、帧累计或 <see cref="ElapsedMs"/>:同一时间表在同一局里确定地落在同一个心跳上。
    /// 窗口 = 读到第一项的那个心跳起、到读到最后一项的那个心跳止(含):每一项都会在窗口里生效一次。窗口内不走"去出口"的走位、不压制出手(最短清图时间),这些由时间表说了算;
    /// 每个心跳让 <see cref="HostedRoomRun.SkillsHeld"/> 等于时间表此刻按住的键(<c>holda</c> <c>holds</c> <c>holdd</c> <c>holdf</c> <c>holdg</c> <c>holdh</c>、<c>holdx</c> 即攻击键按住),离开窗口或停手时清成 <see cref="SkillKeys.None"/>;
    /// 出招指令的开关(<see cref="HostedRoomRun.CommandsEnabled"/>)一概不碰。停手之后不再发键。没设时间表(缺省)时 <see cref="Advance"/> 的代码路径、日志与以前一字不变。</item>
    /// </list>
    /// 一个实例只管一局(造房间的宿主每局新造一个);不是线程安全的,与房间会话一样只在宿主主线程用。它只是测试工具,不代表原版的 AI,也不绕过任何官方服务。
    /// </summary>
    public sealed class HostedRoomBot
    {
        /// <summary>日志行首:与联网房间接线的日志(<c>DNF_NET stage=room …</c>)同一族;行里只有状态名与只数,没有任何服务端编号、地图或坐标。</summary>
        public const string LogPrefix = "DNF_NET stage=room bot";

        /// <summary>整段上限的缺省值(毫秒):10 分钟。一间房的战斗再肉也该在这个时间内有结果;超了就是打不动。</summary>
        public const double DefaultTotalLimitMs = 600000.0;

        /// <summary>无进展上限的缺省值(毫秒):1 分钟。走到怪跟前、够着开打的路程只有几秒,一分钟里一击也没命中、一只怪也没打死,就是打不到。</summary>
        public const double DefaultNoProgressLimitMs = 60000.0;

        private readonly DungeonBot _bot = new DungeonBot(false);
        private readonly HostedRoomDoorWalker _walker = new HostedRoomDoorWalker();
        private double _debtMs;
        private bool _marked;
        private int _markHits;
        private int _markKills;
        private int _markObjects;
        private int _markReported;
        private int _markDropped;
        private int _markRooms;
        private int _markMoves;
        private double _progressAtMs;
        private bool _logTaken;

        // 最近一次检查时的现状(给日志用)
        private int _reported;
        private int _dropped;
        private int _alive;
        private int _hits;
        private int _kills;
        private bool _heroDown;
        private bool _multi;
        private int _roomIndex;
        private int _rooms;
        private int _moves;
        private int _refused;
        private string _exit = "none";
        private HostedAbort _abort;
        private double _minClearTimeMs;

        // 按键时间表(V2a):窗口按心跳序号算(整数),设时间表时一次算好;_keysHeld 记着窗口里有没有写过 SkillsHeld(离开窗口或停手时要清)
        private CombatScript _keyScript;
        private long _keyFirstBeat = 1;
        private long _keyLastBeat;
        private bool _keysHeld;

        /// <param name="totalLimitMs">整段上限(毫秒):自动机从第一次推进起累计这么久结算还没来就停手。</param>
        /// <param name="noProgressLimitMs">无进展上限(毫秒):连续这么久没有任何进展(命中、击杀、上报、打翻物件)就停手。</param>
        /// <exception cref="ArgumentOutOfRangeException">任一上限不是有限的正数(不许无限挂机)。</exception>
        public HostedRoomBot(double totalLimitMs = DefaultTotalLimitMs, double noProgressLimitMs = DefaultNoProgressLimitMs)
        {
            if (!(totalLimitMs > 0.0) || double.IsInfinity(totalLimitMs))
            {
                throw new ArgumentOutOfRangeException(nameof(totalLimitMs), totalLimitMs, "整段上限必须是有限的正数(自动机不许无限挂机)");
            }
            if (!(noProgressLimitMs > 0.0) || double.IsInfinity(noProgressLimitMs))
            {
                throw new ArgumentOutOfRangeException(nameof(noProgressLimitMs), noProgressLimitMs, "无进展上限必须是有限的正数(自动机不许无限挂机)");
            }
            TotalLimitMs = totalLimitMs;
            NoProgressLimitMs = noProgressLimitMs;
        }

        /// <summary>整段上限(毫秒)。</summary>
        public double TotalLimitMs { get; }

        /// <summary>无进展上限(毫秒)。</summary>
        public double NoProgressLimitMs { get; }

        /// <summary>清房之后顺手打翻房间里的可破坏物件(与 <see cref="DungeonBot.SmashObjects"/> 同一个开关,默认关)。</summary>
        public bool SmashObjects
        {
            get { return _bot.SmashObjects; }
            set { _bot.SmashObjects = value; }
        }

        /// <summary>
        /// 最短清图时间(毫秒,缺省 0 = 关闭,缺省时行为与日志逐字不变;r20-e2e):
        /// 设为正数时,在最后一间(没有下一间出口)且只剩最后 1 只活怪时,若 <see cref="ElapsedMs"/> 尚未达到该阈值则压制攻击并刷新无进展基线,
        /// 防止清图过快触发服务端反作弊计数(E-414)。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">负数、NaN 或无穷大。</exception>
        public double MinClearTimeMs
        {
            get { return _minClearTimeMs; }
            set
            {
                if (value < 0.0 || double.IsNaN(value) || double.IsInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "最短清图时间必须是有限的非负数");
                }
                _minClearTimeMs = value;
            }
        }

        /// <summary>
        /// 按键时间表(V2a,缺省 null = 关,<see cref="Advance"/> 的行为一字不变):设了之后,时间表覆盖的那一段心跳(<b>接管窗口</b>)里主角的方向、攻击、跳跃与技能键取自时间表,见类说明。
        /// <see cref="CombatScript"/> 读键时会记下"这一项的攻击、跳跃、技能已经按过"(每一项只给一次边沿),所以一份时间表只能给一个机器人用一局;多局要每局解析一份新的。
        /// 空表与含 NaN 时刻的表没有窗口(等于没设)。
        /// </summary>
        public CombatScript KeyScript
        {
            get { return _keyScript; }
            set
            {
                _keyScript = value;
                if (value == null || value.IsEmpty || double.IsNaN(value.FirstMs))
                {
                    _keyFirstBeat = 1;      // 空窗口:第一个心跳比最后一个心跳还晚
                    _keyLastBeat = 0;
                }
                else
                {
                    _keyFirstBeat = BeatReaching(value.FirstMs);
                    _keyLastBeat = BeatReaching(value.LastMs);
                }
            }
        }

        /// <summary>停手的原因;<see cref="HostedBotStop.None"/> 是还在打。停手之后不再变。</summary>
        public HostedBotStop Reason { get; private set; }

        /// <summary>已经停手(不再出手也不再走位,时间照走)。</summary>
        public bool Stopped => Reason != HostedBotStop.None;

        /// <summary>自动机收到的时间累计(毫秒;停手之后不再累计)。整段上限与无进展上限都按它算。</summary>
        public double ElapsedMs { get; private set; }

        /// <summary>已经做过决策的心跳数(与 <see cref="DungeonBot.Steps"/> 同一个数)。</summary>
        public int Steps => _bot.Steps;

        /// <summary>最近一步的意图(诊断用,见 <see cref="DungeonBot.Intent"/>)。</summary>
        public string Intent => _bot.Intent;

        /// <summary>
        /// <c>-dnfnetbot</c> 开关要不要生效:它只在 <c>-dnfbot</c>(自动机)、<c>-dnfnet</c>(联网)、<c>-dnfnetdungeon</c>(联网进副本)三者齐全时才有意义。
        /// 返回 null 表示三者齐全、可以生效;否则返回缺的第一项的原因(<c>NeedsDnfbot</c>、<c>NeedsDnfnet</c>、<c>NeedsDnfnetdungeon</c>),宿主把它写进日志(与
        /// <c>DNF_NET stage=dungeon ignored reason=NeedsDnfnet</c> 同一个风格)、开关当没带。这样没有联网进副本时自动机的行为一字不变。
        /// </summary>
        public static string IgnoredReason(bool botOn, bool netMode, bool netDungeon)
        {
            if (!botOn)
            {
                return "NeedsDnfbot";
            }
            if (!netMode)
            {
                return "NeedsDnfnet";
            }
            return netDungeon ? null : "NeedsDnfnetdungeon";
        }

        /// <summary>
        /// 过去了一帧、<paramref name="deltaMs"/> 毫秒:没停手时按固定心跳补步(每个心跳先 <see cref="DungeonBot.NextInRoom"/> 决策、再让 <paramref name="run"/> 走 <see cref="CombatScript.StepMs"/>,
        /// 每步之后查一遍停手条件,停了就不再补)并返回这一帧补了几个心跳;已经停手就只让时间走(方向 0、不按键),返回 0。负的时间当 0。
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="run"/> 为 null。</exception>
        public int Advance(HostedRoomRun run, double deltaMs)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }
            double delta = deltaMs > 0.0 ? deltaMs : 0.0;
            if (Reason == HostedBotStop.None)
            {
                ElapsedMs += delta;
                Check(run);
            }
            if (Reason != HostedBotStop.None)
            {
                // 停手:主角站着不动,只让时间走(结算收齐之后要等回城延迟);一帧最多走 MaxDebtMs,卡了几秒的帧不会一步跨过去(与按心跳补步同一个规矩,也防住荒谬的帧长)
                ReleaseKeys(run);       // 按键时间表(V2a):停手后不再发键,窗口里按住的键也松开(没设时间表时是空操作)
                run.Update(Math.Min(delta, DungeonBot.MaxDebtMs), 0, 0, false, false);
                return 0;
            }
            _debtMs = Math.Min(_debtMs + delta, DungeonBot.MaxDebtMs);
            int beats = 0;
            while (beats < DungeonBot.MaxBeatsPerFrame && _debtMs >= CombatScript.StepMs && Reason == HostedBotStop.None)
            {
                int beat = _bot.Steps;      // 心跳钟(V2a):进入这个心跳时已经做过决策的心跳数,第一个心跳是 0;只读,不影响默认路径
                bool attack = _bot.NextInRoom(run.Room, out int dirX, out int dirY);
                bool noExit = false;
                if (InKeyWindow(beat))
                {
                    // 按键时间表的接管窗口:机器人的决策(上面照常做了,计时、Steps 与停手判断照常走)丢弃,主角听时间表的;不走出口、不压制出手
                    StepWithKeys(run, beat);
                }
                else
                {
                    ReleaseKeys(run);       // 刚离开窗口:窗口里写进去的"按住"清成 None(没进过窗口、没设时间表时是空操作)
                    bool holdingForMinClear = _minClearTimeMs > 0.0
                        && ElapsedMs < _minClearTimeMs
                        && ShouldHoldForMinClear(run);
                    if (holdingForMinClear)
                    {
                        attack = false;
                        dirX = 0;
                        dirY = 0;
                        _progressAtMs = ElapsedMs;
                    }
                    if (!attack && !holdingForMinClear && WantsExit(run) && !_walker.Next(run.Room, run.ExitSide.Value, out dirX, out dirY))
                    {
                        noExit = true;      // 房间地图没有这一侧出口的位置:没法走过去,这一步站着,走完这一步就停手
                    }
                    run.Update(CombatScript.StepMs, dirX, dirY, attack, false);
                }
                _debtMs -= CombatScript.StepMs;
                beats++;
                Check(run);
                if (noExit && Reason == HostedBotStop.None)
                {
                    Reason = HostedBotStop.NoExit;
                }
            }
            if (Reason != HostedBotStop.None)
            {
                ReleaseKeys(run);           // 这一帧里停了手:窗口里按住的键马上松开(不等下一帧;没设时间表时是空操作)
            }
            return beats;
        }

        /// <summary>第 <paramref name="beat"/> 个心跳在不在按键时间表的接管窗口里(没设时间表恒为假)。</summary>
        private bool InKeyWindow(int beat)
        {
            return _keyScript != null && beat >= _keyFirstBeat && beat <= _keyLastBeat;
        }

        /// <summary>
        /// 窗口里的一个心跳:按心跳钟读时间表(<see cref="CombatScript.Poll(double, out int, out int, out bool, out SkillKeys)"/>,每一项的攻击、跳跃、技能边沿只给一次),
        /// 先把此刻按住的键写进 <see cref="HostedRoomRun.SkillsHeld"/>,再用 6 参数的 <c>Update</c> 走一步(同一小步里放出技能时攻击键与跳跃键作废,是会话既有的语义)。不碰 <see cref="HostedRoomRun.CommandsEnabled"/>。
        /// </summary>
        private void StepWithKeys(HostedRoomRun run, int beat)
        {
            bool attack = _keyScript.Poll(beat * CombatScript.StepMs, out int dirX, out int dirY, out bool jump, out SkillKeys skills);
            run.SkillsHeld = _keyScript.HeldSkills;
            _keysHeld = true;
            run.Update(CombatScript.StepMs, dirX, dirY, attack, jump, skills);
        }

        /// <summary>窗口里写过 <see cref="HostedRoomRun.SkillsHeld"/> 的话清成 <see cref="SkillKeys.None"/>(只清一次);没写过就什么也不碰。</summary>
        private void ReleaseKeys(HostedRoomRun run)
        {
            if (_keysHeld)
            {
                run.SkillsHeld = SkillKeys.None;
                _keysHeld = false;
            }
        }

        /// <summary>
        /// 第一个满足"心跳钟读数 <c>beat × StepMs</c> 不早于 <paramref name="ms"/>"的心跳序号(与 <see cref="CombatScript.Poll(double, out int, out int, out bool, out SkillKeys)"/> 判"到点了没有"同一个比较,
        /// 浮点误差落在哪一边都一样):时间表的一项在这个心跳上被读到。0、负数与 NaN 以内的时刻在第 0 个心跳就到点,超出 <see cref="int.MaxValue"/> 个心跳的取上限。
        /// </summary>
        private static long BeatReaching(double ms)
        {
            if (!(ms > 0.0))
            {
                return 0;
            }
            double estimate = Math.Ceiling(ms / CombatScript.StepMs);
            if (!(estimate < int.MaxValue))
            {
                return int.MaxValue;
            }
            long beat = (long)estimate;
            while (beat > 0 && (beat - 1) * CombatScript.StepMs >= ms)
            {
                beat--;
            }
            while (beat * CombatScript.StepMs < ms)
            {
                beat++;
            }
            return beat;
        }

        /// <summary>
        /// 是否应为最短清图时间压制出手：仅在最后一间（无下一间出口）且仍有活怪时生效；
        /// 只剩 1 只活怪、或所有活怪都挤在主角单次攻击可同时清场的范围内时压制，避免一刀同时收掉最后多只怪提前清图；
        /// 活怪数为 0 时绝不压制（避免掩盖 <see cref="HostedBotStop.NoSettlement"/>）。
        /// </summary>
        private static bool ShouldHoldForMinClear(HostedRoomRun run)
        {
            if (run.ExitSide.HasValue)
            {
                return false;
            }
            RoomCombatSession room = run.Room;
            if (room.AliveCount <= 0)
            {
                return false;
            }
            if (room.AliveCount == 1)
            {
                return true;
            }
            double hx = room.Hero.X;
            var monsters = room.Monsters;
            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterActor m = monsters[i];
                if (m.IsAlive && Math.Abs(m.X - hx) > 160.0)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 该走向出口了:托管的房间定了通向下一间的出口、本地怪杀光(出口开了)、没有在等换房结果、没放弃也没结算,
        /// 而且自动机自己已经没别的事(<see cref="DungeonBot.NextInRoom"/> 给的是"出口"意图:打怪、捡金币、打物件、复活都还没轮到走位)。
        /// </summary>
        private bool WantsExit(HostedRoomRun run)
        {
            return run.ExitSide.HasValue && run.RoomCleared && !run.MovePending && !run.Aborted && !run.Finished
                && _bot.Intent != null && _bot.Intent.StartsWith(ExitIntent, StringComparison.Ordinal);
        }

        /// <summary><see cref="DungeonBot.Intent"/> 在"房间里没有怪、没有金币与物件要处理"时的开头(<see cref="DungeonBot"/> 里就写死在这几个字上)。</summary>
        private const string ExitIntent = "出口";

        /// <summary>
        /// 一行日志:<c>DNF_NET stage=room bot state=running|stopped reason=… steps=… elapsedMs=… reported=… dropped=… alive=… hits=… kills=… hero=up|down</c>。
        /// 多房间(<see cref="HostedRoomRun.MultiRoom"/>)时末尾再多写 <c> room=… rooms=… moves=… refused=… exit=Left|Right|Up|Down|none</c>,放弃了还有 <c> abort=…</c>。
        /// 只有状态名与只数(取自最近一次检查),没有服务端编号、地图与坐标。
        /// </summary>
        public string LogLine()
        {
            string line = LogPrefix + " state=" + (Stopped ? "stopped" : "running") + " reason=" + Reason + " steps=" + Steps + " elapsedMs=" + (long)ElapsedMs
                + " reported=" + _reported + " dropped=" + _dropped + " alive=" + _alive + " hits=" + _hits + " kills=" + _kills + " hero=" + (_heroDown ? "down" : "up");
            if (_multi)
            {
                // 多房间:末尾多写换房字段(单房间的行一个字不变)
                line += " room=" + _roomIndex + " rooms=" + _rooms + " moves=" + _moves + " refused=" + _refused + " exit=" + _exit;
                if (_abort != HostedAbort.None)
                {
                    line += " abort=" + _abort;
                }
            }
            return line;
        }

        /// <summary>
        /// 宿主该写的那一行日志,只给一次:自动机停手之后第一次来取,或者 <paramref name="atQuit"/>(宿主收尾、自动机还在打,留一行它当时的状态)时来取,给 <see cref="LogLine"/>;
        /// 其余时候(还在打又不是收尾、已经给过)返回 null。"只写一次"放在这里(可测),宿主只管转发。
        /// </summary>
        public string TakeLogLine(bool atQuit)
        {
            if (_logTaken || (!Stopped && !atQuit))
            {
                return null;
            }
            _logTaken = true;
            return LogLine();
        }

        /// <summary>读一遍现状、刷新"最近一次有进展"的时刻,再按优先级判断要不要停手:失败、结算收齐、主角倒下无复活窗口、整段超时、长时间无进展。</summary>
        private void Check(HostedRoomRun run)
        {
            RoomCombatSession room = run.Room;
            _reported = run.Reported;
            _dropped = run.Dropped;
            _alive = room.AliveCount;
            _hits = room.Hits;
            _kills = room.Kills;
            _heroDown = room.HeroDead;
            _multi = run.MultiRoom;
            _roomIndex = run.RoomIndex;
            _rooms = run.RoomsEntered;
            _moves = run.MoveRequests;
            _refused = run.MoveRefusals;
            _exit = run.ExitSide.HasValue ? run.ExitSide.Value.ToString() : "none";
            _abort = run.AbortReason;
            // 进展 = 命中、击杀、上报(或被拒收)、打翻物件、进了新房间、排了换房请求里任何一个计数动了;血量再厚的怪只要一直在挨打就不算"没进展",由整段上限兜底。
            // 命中、击杀、物件是当前房间的计数(进新房间清零),所以逐项比较而不是加起来比和:换房那一刻有的计数掉回 0 也算动了
            if (!_marked || room.Hits != _markHits || room.Kills != _markKills || room.ObjectsDestroyed != _markObjects || run.Reported != _markReported
                || run.Dropped != _markDropped || run.RoomsEntered != _markRooms || run.MoveRequests != _markMoves)
            {
                _marked = true;
                _markHits = room.Hits;
                _markKills = room.Kills;
                _markObjects = room.ObjectsDestroyed;
                _markReported = run.Reported;
                _markDropped = run.Dropped;
                _markRooms = run.RoomsEntered;
                _markMoves = run.MoveRequests;
                _progressAtMs = ElapsedMs;
            }
            if (run.Aborted)
            {
                Reason = HostedBotStop.Aborted;
            }
            else if (run.Failed)
            {
                Reason = HostedBotStop.Failed;
            }
            else if (run.Finished || run.Choice != SettlementChoice.None)
            {
                Reason = HostedBotStop.Settled;
            }
            else if (room.HeroDead && room.Revive == null)
            {
                Reason = HostedBotStop.HeroDown;
            }
            else if (ElapsedMs >= TotalLimitMs)
            {
                Reason = HostedBotStop.TimedOut;
            }
            else if (ElapsedMs - _progressAtMs >= NoProgressLimitMs)
            {
                Reason = _alive > 0 ? HostedBotStop.NoProgress : (run.ExitSide.HasValue ? HostedBotStop.NoExit : HostedBotStop.NoSettlement);
            }
        }
    }
}
