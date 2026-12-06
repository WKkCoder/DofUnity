using System;
using System.Collections.Generic;
using Dnf.Data;

// 本项目自己的设计(M3a,神枪手线):主角的"地面开枪链"——TownHero 的 partial,全部新逻辑放在这里,TownHero.cs 只留几行挂接。
// 规则来自台账 E-517 第 (3)(4) 条(客户端状态 8 的 5 步链):
//   步 0 挥击 1(普攻第 0 段动画,带攻击框,播到最后一帧即换步)→ 步 1 连发(射击动画首帧定住、到 tA 放行并开火、到 tB 看键:按住或有缓冲的按下 → 再来一发,
//   到了末发 → 步 2;没按就等到 tEnd 回站立)→ 步 2 挥击 2(普攻第 1 段)→ 步 3 终结弹(tA 放行,tEnd 无条件进换弹)→ 步 4 换弹(播完回站立)。
//   单点一下 = 挥击 1 + 一发 + 等到 tEnd;按住 → 换弹之后站立里键仍按着,立刻从挥击 1 起新一轮。
// 取消规则(N-2 Q7,公开登记在 E-517 之外的部分按【推】):链中方向键不走不转;跳跃键只清"攻击键使能"(不起跳、状态不变,挥击步照常走完,步 1 的"按住续射"失效、
// 只剩缓冲的按下能续,链到 tEnd 回站立);续射条件 = 时间 ≥ tB 且(键读到或缓冲 > 0);tEnd 无条件回站立;受击、倒地、死亡由外面改 Motion,链自动失效。
// 主角不认识枪:节奏由玩法层算好的 GroundShotPlan 给,按住攻击键与上/下姿势都由委托问;没有方案(委托没挂、返回 null、两段挥击或 etc 0 到 4 读不到)就是原来的近战普攻,一个字节不变。
// M3b-2b(自动瞄准接线):选姿势的委托多返回两个整数修正(偏航、俯仰),连同姿势在进入连发步或终结弹步的那一刻"选并存"(原版的两处选姿势调用点,E-539 (4)(5));
// 挥击步与换弹步不选、不动存值;链全新进入时存值清零;放行时把存值原样记进放行快照,开火读快照、不再重算。没挂委托(没有自动瞄准)时姿势用缺省规则、两个修正恒 0。
// 神枪手线 M5c-1(单发特殊射击,SpecialShotPlan):BeginSpecialShot 起一轮特殊链——从挥击 2 的第 StartFrame 帧开头起手(跳过挥击 1 与连发)→ 一发终结弹 → 换弹或直接站立;
// 特殊链里取消闸门关闭(CanBeginSkillFor 看 GroundShotSpecialActive),挥击速度 = 方案挥击速度 × 技能因子,终结弹步的 tEnd 可以按技能自己的底数算(GroundShotPlan.FinisherEndMsFor);
// 放行快照里多记一个技能号(GroundShotReleaseSpecialSkillId,普通链是 0),会话据此给那一发终结弹换伤害。普通链(_gSpecial 为空)的每一步与以前逐位一致。
// 同批的 BeginBoostedShot(S47 一类"挥击变速",N-8b):起一轮从挥击 1 起手的普通链,两次挥击的动画速度 = 方案的挥击速度千分 + 技能的加项(GroundShotPlan.SwingPermilleWith),
// 链不是特殊链(取消闸门照普通链的规矩),链结束即失效。
namespace Dnf.Render
{
    public sealed partial class TownHero
    {
        /// <summary>[etc motion] 里"连发 A 上射"的下标(E-517 第 (3) 条的步 1,上姿势:etc 0)。</summary>
        public const int EtcGroundShootAUp = 0;

        /// <summary>"连发 A 下射"(etc 1)。</summary>
        public const int EtcGroundShootADown = 1;

        /// <summary>"终结弹 B 上射"(etc 2)。</summary>
        public const int EtcGroundShootBUp = 2;

        /// <summary>"终结弹 B 下射"(etc 3)。</summary>
        public const int EtcGroundShootBDown = 3;

        /// <summary>"换弹"(etc 4)。</summary>
        public const int EtcGroundReload = 4;

        // 链的状态。_gRunning 在 GroundShotStart 里置位、在链结束(回站立)与别的路径起手(GroundShotAbort)时清掉;"链算活"还要求 Motion 仍是 Attack
        // (受击、倒地、被技能接管等路径改了 Motion 就自动失效,不留需要清理的状态)。
        private GroundShotPlan _gPlan;
        private bool _gRunning;
        private GroundShotStep _gStep = GroundShotStep.None;
        private GroundStance _gStance;
        private int _gYaw;                      // M3b-2b:最近一次选择存下的偏航修正(整数度;链全新进入时清零,挥击步与换弹步不动它)
        private int _gPitch;                    // M3b-2b:同上,俯仰修正
        private double _gClock;                 // 进入当前步以来的墙钟毫秒
        private int _gCounter;                  // 计数器:每进入一步加一(全新进入先清零,挥击 1 是 1)
        private int _gBuffer;                   // 缓冲:链里攻击键按下的次数(续射时清零)
        private bool _gAttackEnabled = true;    // "攻击键使能":跳跃键清它,再进入一步时置回
        private bool _gReleased;                // 当前射击步的 tA 已放行
        private long _gReleases;
        private GroundShotStep _gReleaseStep = GroundShotStep.None;
        private GroundStance _gReleaseStance;
        private int _gReleaseYaw;               // M3b-2b:放行时记下的存值(开火读它;之后再选姿势也改不了已经放行的这一发)
        private int _gReleasePitch;
        private int _gReleaseNumber;
        private double _gReleaseRate = GroundShotAnimationRate;
        private EtcMotion _gSwing1;
        private EtcMotion _gSwing2;
        private EtcMotion _gReload;
        private readonly EtcMotion[] _gShotA = new EtcMotion[2];
        private readonly EtcMotion[] _gShotB = new EtcMotion[2];

        // M5c-1 单发特殊射击:
        private SpecialShotPlan _gSpecial;      // 这一轮是特殊链时的方案(普通链、链作废与结束时为 null)
        private double _gSwingSpeed;            // 两步挥击的动画速度倍数:普通链恰好是方案的 SwingSpeed(GroundShotStart 起手时落下),特殊链再乘技能因子
        private long _gAnimOffsetMs;            // 当前挥击步的动画起点偏移(毫秒,动画时间):特殊链的挥击 2 从第 StartFrame 帧开头起 = 那一帧的起始时刻;每进一步清零,普通链恒 0
        private int _gStartFrame;               // 同上,以帧号表示(近战命中判定从这一帧起算,见 StrikeFirstFrame);每进一步清零
        private int _gReleaseSpecialSkillId;    // 最近一次放行时的特殊技能编号(普通链是 0)

        /// <summary>
        /// 一轮普攻开始时问玩法层要不要走 5 步开枪链(返回 null 或没挂就是原来的近战普攻)。玩法层按穿着的武器、性别与攻速属性算出 <see cref="GroundShotPlan"/>。
        /// 挂了委托以后,站立或行走时攻击键"按着"(电平)也起手——换弹结束回站立、键仍按着就立刻开下一轮;没挂时只认按下的边沿。
        /// </summary>
        public GroundShotPlanProvider GroundShotPlanSource { get; set; }

        /// <summary>"攻击键此刻是否按着"(电平,不是边沿)。链里到 tB 之后用它判断续不续发、站立里用它起新一轮;没挂时只认边沿(与缓冲)。</summary>
        public Func<bool> GroundShotAttackHeld { get; set; }

        /// <summary>
        /// 进入连发步或终结弹步时问玩法层:用上姿势还是下姿势、偏航与俯仰两个整数修正各是几(没挂时姿势用 <see cref="DefaultGroundStance"/>、修正都是 0)。
        /// 这是自动瞄准(M3b-2b)的换件口;只在这两种步的进入处问,每次进入问一次,答案原样存下(见 <see cref="GroundShotAimYaw"/>)。
        /// </summary>
        public GroundShotStanceProvider GroundShotStanceSource { get; set; }

        /// <summary>
        /// 开枪链里"这个技能能不能取消链直接放"的闸门(神枪手线 M5a;参数是技能编号,返回 true 就放行)。缺省 null = 链里不放行任何技能(与以前一字不差);
        /// 只有玩法层在枪手会话里挂上它(按技能槽登记的取消类放行,见 <see cref="CanBeginSkillFor"/>)。闸门只在链在走(<see cref="GroundShotActive"/>)、
        /// 主角没有腾空、受伤、倒地时被问到;放行后 <see cref="BeginSkillMotion"/> 先清链再放技能,不放行的技能照旧"腾不出手"。
        /// </summary>
        public Func<int, bool> ShotCancelGate { get; set; }

        /// <summary>开枪链在走:这一轮普攻拿到了方案、动作都读到了,并且还是普攻状态(受击等打断后为 false)。</summary>
        public bool GroundShotActive => _gRunning && Motion == HeroMotion.Attack;

        /// <summary>链此刻所处的步;没有链为 <see cref="GroundShotStep.None"/>。</summary>
        public GroundShotStep GroundShotStep => GroundShotActive ? _gStep : GroundShotStep.None;

        /// <summary>链在走、而且这一步是射击或换弹(没有近战攻击框:E-517 第 (3) 条"挥击步的动画带攻击框、射击步的不带")。</summary>
        public bool GroundShotStrikeless => GroundShotActive && _gStep != GroundShotStep.Swing1 && _gStep != GroundShotStep.Swing2;

        /// <summary>
        /// 链在走、而且是一轮特殊射击链(<see cref="BeginSpecialShot"/> 起的,神枪手线 M5c-1):整条特殊链里取消闸门关闭——<see cref="CanBeginSkillFor"/> 对任何技能都不放行。
        /// 普通链、没有链时为 false。
        /// </summary>
        public bool GroundShotSpecialActive => GroundShotActive && _gSpecial != null;

        /// <summary>最近一次放行是哪个特殊射击技能放出来的(放行那一刻记下的快照;普通链放行是 0)。会话据此给那一发终结弹换伤害。</summary>
        public int GroundShotReleaseSpecialSkillId => _gReleaseSpecialSkillId;

        /// <summary>
        /// 近战命中判定从动画的第几帧起算:特殊链的挥击 2 起手在第 <see cref="SpecialShotPlan.StartFrame"/> 帧,前面的帧没播过、不判(同悬停俯冲的做法,E-149);别的情形是 0
        /// (普通链、没有链、链的别的步;<see cref="TownHero.StrikeFirstFrame"/> 在非技能状态下取它)。
        /// </summary>
        private int GroundShotStrikeFirstFrame => GroundShotActive ? _gStartFrame : 0;

        /// <summary>计数器:这一轮进入过多少步(挥击 1 是 1)。</summary>
        public int GroundShotCount => _gCounter;

        /// <summary>缓冲里攒着的攻击键按下次数。</summary>
        public int GroundShotBuffered => _gBuffer;

        /// <summary>"攻击键使能"(跳跃键清它,再进入一步置回)。</summary>
        public bool GroundShotAttackEnabled => _gAttackEnabled;

        /// <summary>放行的累计次数(整个主角生命期只增不减;外面比较它的变化来生成子弹)。</summary>
        public long GroundShotReleases => _gReleases;

        /// <summary>最近一次放行是哪一步(连发或终结弹);还没放行过为 <see cref="GroundShotStep.None"/>。</summary>
        public GroundShotStep GroundShotReleaseStep => _gReleaseStep;

        /// <summary>最近一次放行用的姿势(上/下)。</summary>
        public GroundStance GroundShotReleaseStance => _gReleaseStance;

        /// <summary>
        /// 最近一次放行带着的偏航修正(整数度):放行那一刻把"最近一次选择存下的值"原样记下的快照,开火只读它(之后又选了姿势也不改已经放行的这一发);没有自动瞄准是 0。
        /// </summary>
        public int GroundShotReleaseYaw => _gReleaseYaw;

        /// <summary>最近一次放行带着的俯仰修正(整数度),含义同 <see cref="GroundShotReleaseYaw"/>。</summary>
        public int GroundShotReleasePitch => _gReleasePitch;

        /// <summary>最近一次选择存下的偏航修正(整数度;选了还没放行也读得到;链全新进入时清零,挥击步与换弹步不动它)。</summary>
        public int GroundShotAimYaw => _gYaw;

        /// <summary>最近一次选择存下的俯仰修正(整数度),含义同 <see cref="GroundShotAimYaw"/>。</summary>
        public int GroundShotAimPitch => _gPitch;

        /// <summary>最近一次放行时的计数器。</summary>
        public int GroundShotReleaseNumber => _gReleaseNumber;

        /// <summary>
        /// 射击动画(连发 A、终结弹 B)的播放速率:原速 1.0——放行后动画时钟是墙钟(见 <c>GroundShotAnimMs</c>),不乘攻速(攻速只缩短 tA、tB 与挥击、换弹的速度);N-1 步表里射击步的速度也写 1.0。
        /// </summary>
        public const double GroundShotAnimationRate = 1.0;

        /// <summary>
        /// 最近一次放行那一刻主角放着的动画的播放速率(即 <see cref="GroundShotAnimationRate"/>;放行时记下,不受之后步的变化影响)。
        /// 枪口火光取它当自己的速率(原版创建火光后立刻取主角当前动画的速率,M3b-1)。
        /// </summary>
        public double GroundShotReleaseRate => _gReleaseRate;

        /// <summary>
        /// 缺省的上/下姿势:按着朝向方向键 → 上;否则只按 ↓ → 下;都不是 → 上(E-517 第 (4) 条去掉自动瞄准目标搜索的那一半:原版"全无目标 → 上、修正 0")。
        /// <paramref name="dirX"/>、<paramref name="dirY"/> 是方向键符号(负为左/上、正为右/下)。
        /// </summary>
        public static GroundStance DefaultGroundStance(bool facingLeft, int dirX, int dirY)
        {
            int facing = facingLeft ? -1 : 1;
            if (dirX == facing)
            {
                return GroundStance.Up;
            }
            return dirY > 0 ? GroundStance.Down : GroundStance.Up;
        }

        /// <summary>
        /// 开枪链要的动作里读不到的几个(名字是枚举词:<c>swing1</c>、<c>swing2</c> 是普攻的第 0、1 段,<c>burst-up</c>、<c>burst-down</c>、<c>finisher-up</c>、<c>finisher-down</c>、<c>reload</c>
        /// 是 [etc motion] 的下标 0 到 4);全都读得到返回空表。门控与 <c>gunner-check ground</c> 用它列出缺什么。
        /// </summary>
        public IReadOnlyList<string> MissingGroundShotMotions()
        {
            var missing = new List<string>();
            if (_attacks.Length < 1)
            {
                missing.Add("swing1");
            }
            if (_attacks.Length < 2)
            {
                missing.Add("swing2");
            }
            if (EtcAt(EtcGroundShootAUp) == null)
            {
                missing.Add("burst-up");
            }
            if (EtcAt(EtcGroundShootADown) == null)
            {
                missing.Add("burst-down");
            }
            if (EtcAt(EtcGroundShootBUp) == null)
            {
                missing.Add("finisher-up");
            }
            if (EtcAt(EtcGroundShootBDown) == null)
            {
                missing.Add("finisher-down");
            }
            if (EtcAt(EtcGroundReload) == null)
            {
                missing.Add("reload");
            }
            return missing;
        }

        /// <summary>链此刻要播的动作(挥击 1/2、上/下射击、换弹);链不活时为 null。</summary>
        private EtcMotion GroundShotMotion
        {
            get
            {
                if (!GroundShotActive)
                {
                    return null;
                }
                switch (_gStep)
                {
                    case GroundShotStep.Swing1:
                        return _gSwing1;
                    case GroundShotStep.Burst:
                        return _gShotA[(int)_gStance];
                    case GroundShotStep.Swing2:
                        return _gSwing2;
                    case GroundShotStep.Finisher:
                        return _gShotB[(int)_gStance];
                    case GroundShotStep.Reload:
                        return _gReload;
                    default:
                        return null;
                }
            }
        }

        /// <summary>链此刻播的动画的毫秒数:挥击按挥击速度走、换弹按换弹速度走、射击动画首帧定住到放行、放行后跳到第 1 帧起按原速(墙钟)播。</summary>
        private long GroundShotAnimMs
        {
            get
            {
                EtcMotion m = GroundShotMotion;
                if (m == null)
                {
                    return 0;
                }
                switch (_gStep)
                {
                    case GroundShotStep.Swing1:
                    case GroundShotStep.Swing2:
                        return _gAnimOffsetMs + (long)(_gClock * _gSwingSpeed);     // 特殊链的挥击 2 带起点偏移(M5c-1);普通链偏移恒 0、速度恰为方案的 SwingSpeed
                    case GroundShotStep.Reload:
                        return (long)(_gClock * _gPlan.ReloadSpeed);
                    default:
                        return _gReleased ? m.Timeline.StartMs(1) + (long)(_gClock - _gPlan.DelayMs) : 0;
                }
            }
        }

        /// <summary>
        /// 站立或行走时起一轮开枪链:挂了委托、攻击键按下或按着、普攻有两段、方案与五个动作都拿得到才起(起了返回 true,这一步的时间同步走掉);
        /// 一条不满足就返回 false,调用方接着走原来的近战普攻——原来的路径一个字节不变。奔跑状态且有奔跑攻击时,奔跑攻击照旧优先。
        /// 起手这一刻可以转身(取方向键),之后朝向锁定;起手的那一下攻击键不进缓冲。
        /// </summary>
        private bool GroundShotStart(double deltaMs, int dirX, int dirY, bool attackPressed)
        {
            if (GroundShotPlanSource == null || _attacks.Length < 2)
            {
                return false;
            }
            if (Motion == HeroMotion.Dash && _dashAttack != null)
            {
                return false;
            }
            if (!attackPressed && !GroundShotKeyHeld())
            {
                return false;
            }
            if (!LoadGroundShotPlan())
            {
                return false;
            }
            _gSpecial = null;                   // M5c-1:普通链不带特殊方案、挥击速度恰为方案的 SwingSpeed
            _gSwingSpeed = _gPlan.SwingSpeed;
            _gRunning = true;
            _gCounter = 0;
            _gBuffer = 0;
            _gYaw = 0;                          // M3b-2b:链全新进入,上一轮的存值作废【推】(原版的重置例程把两个存值清零,时机以项目的起手为准;每次进射击步都会重选覆盖,所以只影响"选之前读到的值")
            _gPitch = 0;
            if (dirX != 0)
            {
                FacingLeft = dirX < 0;
            }
            EnterGroundStep(GroundShotStep.Swing1, dirX, dirY);
            GroundShotAdvance(deltaMs, dirX, dirY, false, false);
            return true;
        }

        /// <summary>
        /// 取一轮链要的五个动作(换弹、连发上/下、终结弹上/下)并问玩法层要方案(<see cref="GroundShotPlanSource"/>),全都拿到才存进链的字段并返回 true(普攻两段的动作随后也落下);
        /// 一个读不到、或方案为 null 就返回 false、什么字段也不改(问方案的委托在五个动作都读到之后才调,与抽取前的先后一字不差)。
        /// <see cref="GroundShotStart"/>(普通链)与 <see cref="BeginSpecialShot"/>(特殊链)共用;调用方先保证委托挂了、普攻有两段。
        /// </summary>
        private bool LoadGroundShotPlan()
        {
            EtcMotion reload = EtcAt(EtcGroundReload);
            EtcMotion aUp = EtcAt(EtcGroundShootAUp);
            EtcMotion aDown = EtcAt(EtcGroundShootADown);
            EtcMotion bUp = EtcAt(EtcGroundShootBUp);
            EtcMotion bDown = EtcAt(EtcGroundShootBDown);
            if (reload == null || aUp == null || aDown == null || bUp == null || bDown == null)
            {
                return false;
            }
            GroundShotPlan plan = GroundShotPlanSource(this);
            if (plan == null)
            {
                return false;
            }
            _gPlan = plan;
            _gReload = reload;
            _gShotA[(int)GroundStance.Up] = aUp;
            _gShotA[(int)GroundStance.Down] = aDown;
            _gShotB[(int)GroundStance.Up] = bUp;
            _gShotB[(int)GroundStance.Down] = bDown;
            _gSwing1 = SwingMotion(_gSwing1, 0);
            _gSwing2 = SwingMotion(_gSwing2, 1);
            return true;
        }

        /// <summary>
        /// 放一个单发特殊射击技能(神枪手线 M5c-1):从站立、行走、冲刺起手,或在地面开枪链里取消出来(取消闸门认这个技能时,<see cref="CanBeginSkillFor"/>),
        /// 起一轮特殊链——挥击 2 从第 <see cref="SpecialShotPlan.StartFrame"/> 帧的开头起放(跳过挥击 1 与连发;动画不足这么多帧取最后一帧,推断),
        /// 挥击速度 = 方案挥击速度 × <paramref name="special"/> 的因子,接着一发终结弹(tEnd 按方案的底数算,没给底数就是普通尾量),
        /// 再按 <see cref="SpecialShotPlan.EndsStanding"/> 进换弹一步或直接回站立。整条特殊链里取消闸门关闭。
        /// 前提(任何一条不满足返回 false、什么也不改,包括不去问玩法层要方案):<paramref name="special"/> 不为 null;<see cref="CanBeginSkillFor"/> 认这个技能(不在特殊链里);
        /// 链委托已挂、普攻有两段、五个动作读得到、方案拿得到。链在走时先作废(清缓冲与步,在飞的子弹不受影响);
        /// 从站立等状态起手时,<paramref name="dirX"/> 不为 0 就转身,链里取消出来朝向不变(链里方向键本来就不转身);起手这一步不耗时间,时间由接下来的 <see cref="Update"/> 走。
        /// </summary>
        /// <param name="special">方案;技能编号决定取消闸门问谁。</param>
        /// <param name="dirX">这一步的横向方向键符号(负为左、正为右)。</param>
        /// <param name="dirY">这一步的纵向方向键符号(负为上、正为下)。</param>
        public bool BeginSpecialShot(SpecialShotPlan special, int dirX, int dirY)
        {
            if (special == null || !CanBeginSkillFor(special.SkillId))
            {
                return false;
            }
            if (GroundShotPlanSource == null || _attacks.Length < 2)
            {
                return false;
            }
            bool fresh = CanBeginSkill;         // 不在链里(站立、行走、冲刺起手):可以转身;链里取消出来不转
            if (!LoadGroundShotPlan())
            {
                return false;
            }
            GroundShotAbort();                  // 链在走:作废(清缓冲与步),在飞的子弹不受影响;没在走时无事可清
            _gSpecial = special;
            _gSwingSpeed = _gPlan.SwingSpeed * special.SwingFactor;
            _gRunning = true;
            _gCounter = 0;
            _gYaw = 0;
            _gPitch = 0;
            if (fresh && dirX != 0)
            {
                FacingLeft = dirX < 0;
            }
            EnterGroundStep(GroundShotStep.Swing2, dirX, dirY);
            int last = _gSwing2.Timeline.FrameCount > 0 ? _gSwing2.Timeline.FrameCount - 1 : 0;
            _gStartFrame = Math.Min(SpecialShotPlan.StartFrame, last);
            _gAnimOffsetMs = _gSwing2.Timeline.StartMs(_gStartFrame);
            return true;
        }

        /// <summary>
        /// 放一个"挥击变速"技能(神枪手线 M5c-1,S47 一类;N-8b):从站立、行走、冲刺起手,或在地面开枪链里取消出来(取消闸门认这个技能时),
        /// 起一轮<b>普通链</b>——从挥击 1 起手(与普攻起手一样,不跳步),只是两次挥击(挥击 1 与挥击 2)的动画速度换成 <see cref="GroundShotPlan.SwingPermilleWith"/>(方案的挥击速度千分 + 加项);
        /// 连发间隔、终结弹步、换弹的速度都不变。链不是特殊链(<see cref="GroundShotSpecialActive"/> 为假):取消闸门照普通链的规矩继续问,放行记录里的特殊技能号是 0;
        /// 链结束(回站立、被取消、受击等)加项即失效——下一轮普攻起手时挥击速度重新取方案的值。起手这一步不耗时间,时间由接下来的 <see cref="Update"/> 走。
        /// 前提(任何一条不满足返回 false、什么也不改,包括不去问玩法层要方案):<see cref="CanBeginSkillFor"/> 认这个技能(不在特殊链里);链委托已挂、普攻有两段、五个动作读得到、方案拿得到。
        /// 链在走时先作废(清缓冲与步,在飞的子弹不受影响);从站立等状态起手时,<paramref name="dirX"/> 不为 0 就转身,链里取消出来朝向不变。
        /// </summary>
        /// <param name="skillId">放出这一轮的技能编号(取消闸门问谁用;为正才会被闸门认,这里不另校验)。</param>
        /// <param name="swingAddPermille">两次挥击速度的加项(千分,可为负;0 = 与普通链一样)。</param>
        /// <param name="dirX">这一步的横向方向键符号(负为左、正为右)。</param>
        /// <param name="dirY">这一步的纵向方向键符号(负为上、正为下)。</param>
        public bool BeginBoostedShot(int skillId, int swingAddPermille, int dirX, int dirY)
        {
            if (!CanBeginSkillFor(skillId))
            {
                return false;
            }
            if (GroundShotPlanSource == null || _attacks.Length < 2)
            {
                return false;
            }
            bool fresh = CanBeginSkill;         // 不在链里(站立、行走、冲刺起手):可以转身;链里取消出来不转
            if (!LoadGroundShotPlan())
            {
                return false;
            }
            GroundShotAbort();                  // 链在走:作废(清缓冲、步与特殊方案——这一轮是普通链,取消闸门照常、放行记录不带特殊技能号),在飞的子弹不受影响;没在走时无事可清
            _gSwingSpeed = _gPlan.SwingPermilleWith(swingAddPermille) / 1000.0;
            _gRunning = true;
            _gCounter = 0;
            _gYaw = 0;
            _gPitch = 0;
            if (fresh && dirX != 0)
            {
                FacingLeft = dirX < 0;
            }
            EnterGroundStep(GroundShotStep.Swing1, dirX, dirY);
            return true;
        }

        /// <summary>普攻第 <paramref name="index"/> 段的动作(用自然时间轴,不带 G-1 的定住帧策略;缓存按动画对象)。</summary>
        private EtcMotion SwingMotion(EtcMotion cached, int index)
        {
            AniFile ani = _attacks[index];
            if (cached != null && ReferenceEquals(cached.Ani, ani))
            {
                return cached;
            }
            return new EtcMotion { Ani = ani, Path = _attackPaths[index], Timeline = new AniTimeline(ani) };
        }

        private bool GroundShotKeyHeld()
        {
            return GroundShotAttackHeld != null && GroundShotAttackHeld();
        }

        /// <summary>别的路径(近战普攻起手、摆姿势)要用 Attack 状态了:链作废(特殊链的方案一并清掉)。</summary>
        private void GroundShotAbort()
        {
            _gRunning = false;
            _gStep = GroundShotStep.None;
            _gBuffer = 0;
            _gSpecial = null;
        }

        /// <summary>
        /// 链里的一步:跳跃键清"攻击键使能"、攻击键按下进缓冲,然后按时间走步。一步最多放行一次,步与步之间多出来的时间带进下一步;
        /// 方向键一概无效(不走、不转;只在进入射击步的那一刻读一下方向选姿势)。
        /// </summary>
        private void GroundShotAdvance(double deltaMs, int dirX, int dirY, bool attackPressed, bool jumpPressed)
        {
            GroundShotPlan plan = _gPlan;
            if (jumpPressed)
            {
                _gAttackEnabled = false;
            }
            if (attackPressed)
            {
                _gBuffer++;
            }
            double tA = plan.DelayMs;
            double tB = plan.ReadyMs;
            double remaining = deltaMs;
            bool released = false;
            for (int guard = 0; guard < 32; guard++)
            {
                if (_gStep == GroundShotStep.Swing1 || _gStep == GroundShotStep.Swing2)
                {
                    // 挥击:动画到达最后一帧即换步(不停留),按挥击速度播
                    EtcMotion m = _gStep == GroundShotStep.Swing1 ? _gSwing1 : _gSwing2;
                    // M3b-1 固定声:挥击 2 的动画走到帧号 ≥ 2 时放一次挥枪声(每步一次;挥击 1 在进入时已放过,见 EnterGroundStep)
                    if (_gStep == GroundShotStep.Swing2 && !_gSwingSounded && m.Timeline.FrameCount > 2
                        && _gAnimOffsetMs + (long)((_gClock + remaining) * _gSwingSpeed) >= m.Timeline.StartMs(2))
                    {
                        _gSwingSounded = true;
                        QueueGunSound(GunnerFixedSound.Swing);
                    }
                    double need = (m.Timeline.StartMs(m.Timeline.FrameCount - 1) - _gAnimOffsetMs) / _gSwingSpeed - _gClock;
                    if (remaining < need)
                    {
                        _gClock += remaining;
                        break;
                    }
                    remaining -= Math.Max(need, 0.0);
                    EnterGroundStep(_gStep == GroundShotStep.Swing1 ? GroundShotStep.Burst : GroundShotStep.Finisher, dirX, dirY);
                }
                else if (_gStep == GroundShotStep.Burst || _gStep == GroundShotStep.Finisher)
                {
                    bool finisher = _gStep == GroundShotStep.Finisher;
                    // 特殊链的终结弹步按技能自己的尾量底数算 tEnd(M5c-1,GroundShotPlan.FinisherEndMsFor);普通链与没给底数的特殊链用普通的 FinisherEndMs
                    double tEnd = finisher ? (_gSpecial != null && _gSpecial.FinisherBase.HasValue ? plan.FinisherEndMsFor(_gSpecial.FinisherBase.Value) : plan.FinisherEndMs) : plan.BurstEndMs;
                    if (!_gReleased)
                    {
                        double need = tA - _gClock;
                        if (remaining < need)
                        {
                            _gClock += remaining;
                            break;
                        }
                        if (released)
                        {
                            _gClock = tA;   // 一步最多放行一次:余下的时间不要了,下一步开头再放
                            break;
                        }
                        remaining -= Math.Max(need, 0.0);
                        _gClock = tA;
                        ReleaseGroundShot();
                        released = true;
                    }
                    else if (finisher)
                    {
                        // 终结弹:到 tEnd 无条件进换弹(不看键)
                        double need = tEnd - _gClock;
                        if (remaining < need)
                        {
                            _gClock += remaining;
                            break;
                        }
                        remaining -= Math.Max(need, 0.0);
                        if (_gSpecial != null && _gSpecial.EndsStanding)
                        {
                            EndGroundShot();    // M5c-1:这一类特殊射击收尾不换弹,终结弹步一到 tEnd 直接回站立
                            return;
                        }
                        EnterGroundStep(GroundShotStep.Reload, dirX, dirY);
                    }
                    else
                    {
                        // 连发:先等到 tB;到了(每一步都查,tB 之后再按也算)键读到或缓冲里有按下就续:没到末发再来一发,到了末发进挥击 2;否则等到 tEnd 回站立
                        if (_gClock < tB)
                        {
                            double toReady = tB - _gClock;
                            if (remaining < toReady)
                            {
                                _gClock += remaining;
                                break;
                            }
                            remaining -= toReady;
                            _gClock = tB;
                        }
                        if (_gBuffer > 0 || (_gAttackEnabled && GroundShotKeyHeld()))
                        {
                            bool last = plan.IsLastBurstShot(_gCounter);
                            _gBuffer = 0;
                            EnterGroundStep(last ? GroundShotStep.Swing2 : GroundShotStep.Burst, dirX, dirY);
                        }
                        else
                        {
                            double need = tEnd - _gClock;
                            if (remaining < need)
                            {
                                _gClock += remaining;
                                break;
                            }
                            EndGroundShot();
                            return;
                        }
                    }
                }
                else
                {
                    // 换弹:动画按换弹速度播完回站立
                    double need = _gReload.Timeline.TotalMilliseconds / plan.ReloadSpeed - _gClock;
                    if (remaining < need)
                    {
                        _gClock += remaining;
                        break;
                    }
                    EndGroundShot();
                    return;
                }
            }
            _motionMs = _gClock;
        }

        /// <summary>
        /// 进入链的一步(对应原版再进入状态 8):清时钟与放行标志、"攻击键使能"置回、计数器加一;挥击步记一次新的挥击(SwingNumber,打击判定按它分一击);
        /// 射击步(连发、终结弹)在这一刻"选并存":选姿势与两个整数修正(<see cref="SelectGroundStance"/>);挥击步与换弹步不选、不动存值。
        /// </summary>
        private void EnterGroundStep(GroundShotStep step, int dirX, int dirY)
        {
            bool freshEntry = _gCounter == 0;       // M3b-1 固定声:计数器为 0 = 链的全新进入(GroundShotStart 先清零再进入)
            _gStep = step;
            _gClock = 0.0;
            _gAnimOffsetMs = 0;                     // M5c-1:动画起点偏移与命中起算帧每进一步清零(特殊链的起手挥击 2 进来之后由 BeginSpecialShot 再落)
            _gStartFrame = 0;
            _gReleased = false;
            _gSwingSounded = false;
            _gAttackEnabled = true;
            _gCounter++;
            if (step == GroundShotStep.Swing1)
            {
                _gSwingSounded = true;
                QueueGunSound(GunnerFixedSound.Swing);      // 挥枪:挥击 1 一进入就放(每步只放一次)
            }
            if (step == GroundShotStep.Finisher || freshEntry)
            {
                QueueGunSound(GunnerFixedSound.Grab);       // 抓枪(原版在进入状态 8 的公共尾部,排在各步自己的进入块之后):进入终结弹步,或链全新进入
            }
            Motion = HeroMotion.Attack;
            _attackQueued = false;
            _motionMs = 0;
            switch (step)
            {
                case GroundShotStep.Swing1:
                    AttackStage = 0;
                    SwingNumber++;
                    break;
                case GroundShotStep.Burst:
                    AttackStage = 0;
                    SelectGroundStance(dirX, dirY, false);      // 原版选姿势的第一处调用点:挥击 1 末帧进连发、连发 tB 续发再进连发(都不是终结弹)
                    break;
                case GroundShotStep.Swing2:
                    AttackStage = 1;
                    SwingNumber++;
                    break;
                case GroundShotStep.Finisher:
                    AttackStage = 1;
                    SelectGroundStance(dirX, dirY, true);       // 原版选姿势的第二处调用点:挥击 2 末帧进终结弹
                    break;
                default:
                    AttackStage = 1;
                    break;
            }
        }

        /// <summary>
        /// 选并存:问玩法层(<see cref="GroundShotStanceSource"/>)姿势与两个整数修正,三个值原样存下;没挂委托就用缺省姿势规则与两个 0。
        /// <paramref name="finisher"/> 只在进入终结弹步时为真。存值一直留到下一次选择(或链全新进入时清零);放行时才被复制进放行快照。
        /// </summary>
        private void SelectGroundStance(int dirX, int dirY, bool finisher)
        {
            GroundStanceChoice choice = GroundShotStanceSource != null
                ? GroundShotStanceSource(this, dirX, dirY, finisher)
                : new GroundStanceChoice(DefaultGroundStance(FacingLeft, dirX, dirY), 0, 0);
            _gStance = choice.Stance;
            _gYaw = choice.YawCorrection;
            _gPitch = choice.PitchCorrection;
        }

        /// <summary>放行(tA 到点):记一次放行给外面生成子弹(哪一步、什么姿势、计数器是几、选姿势时存下的两个修正)。射击动画从这一刻起离开首帧。</summary>
        private void ReleaseGroundShot()
        {
            _gReleased = true;
            _gReleases++;
            _gReleaseStep = _gStep;
            _gReleaseStance = _gStance;
            _gReleaseYaw = _gYaw;               // M3b-2b:快照 = 此刻的存值;开火只读这里,不再回头问自动瞄准
            _gReleasePitch = _gPitch;
            _gReleaseNumber = _gCounter;
            _gReleaseRate = GroundShotAnimationRate;
            _gReleaseSpecialSkillId = _gSpecial != null ? _gSpecial.SkillId : 0;     // M5c-1:特殊链的放行记下技能号(普通链 0)
        }

        /// <summary>链结束:回站立(与近战普攻打完一样:段号归 0、动作时钟归 0)。</summary>
        private void EndGroundShot()
        {
            _gRunning = false;
            _gStep = GroundShotStep.None;
            _gBuffer = 0;
            _gSpecial = null;
            Motion = HeroMotion.Rest;
            AttackStage = 0;
            _attackQueued = false;
            _motionMs = 0;
        }
    }
}
