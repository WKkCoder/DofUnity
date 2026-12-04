using System;

// 本项目自己的设计(G-2b,神枪手线):主角的"空中开枪序列"——TownHero 的 partial,全部新逻辑放在这里,TownHero.cs 只留几行挂接。
// 规则来自台账 E-517 第 (6) 条(客户端状态 7 的相位):
//   相位 0 起手:空中攻击自己的动画([jumpattack motion],一帧、无攻击框),播完进入相位 1;
//   相位 1、2(右手、左手交替):进入时计数器 + 1,动画换成"准备"(etc 5),到 tA 放行——换成右手/左手的射击动画(etc 6/7),同一刻反冲、改垂直速度、生成子弹(子弹由外面的玩法层按"放行"生成);
//     放行只看时间,不看按键;到 tB:计数器 ≥ L → 相位 3,否则攻击键按住 → 再进入(相位 1、2 互换),没按住就停在射击姿势、此后每步都查(之后再按也算);
//   相位 3 收枪(etc 8):播完回到跳跃;落地、受伤、被技能接管等任何改变 Motion 的路径都打断序列(已出手的子弹继续飞)。
// 序列期间只使能攻击键(M3a D2,E-517 第 (6) 条的状态 7):方向键不走位、不转身(TownHero.AdvanceAir 把方向清零),只在放行那一刻被读去决定反冲;跳跃键无意义。
// 主角不认识枪:节奏由玩法层算好的 AirShotPlan 给,按住攻击键由一个委托问;没有方案(委托没挂、返回 null、etc 5 到 8 读不到)就是原来的普通空中攻击,一个字节不变。
namespace Dnf.Render
{
    public sealed partial class TownHero
    {
        /// <summary>[etc motion] 里"跳射准备"的下标(JumpAttackReady,E-517 第 (6) 条:etc 5)。</summary>
        public const int EtcJumpAttackReady = 5;

        /// <summary>"右手射击"的下标(etc 6)。</summary>
        public const int EtcJumpAttackRight = 6;

        /// <summary>"左手射击"的下标(etc 7)。</summary>
        public const int EtcJumpAttackLeft = 7;

        /// <summary>"收枪"的下标(etc 8)。</summary>
        public const int EtcJumpAttackEnd = 8;

        /// <summary>垂直速度公式的系数:每发之后 vz := 冲量 + 这个数 × vz(E-517 第 (6) 条,客户端常量 0.5)。</summary>
        public const double AirShotVerticalCarry = 0.5;

        // 序列状态。_shotRunning 只在 StartAirAttack 里重置;"序列算活"还要求 Motion 仍是 JumpAttack(落地、受伤等路径改了 Motion 就自动失效,不留需要清理的状态)。
        private AirShotPlan _shotPlan;
        private bool _shotRunning;
        private AirShotStage _shotStage;
        private double _shotClock;          // 进入当前相位以来的墙钟毫秒(相位 1、2 里放行之后接着数,到 tB 为止)
        private int _shotCount;             // 计数器:进入相位 1/2 的次数
        private int _shotHand = 2;          // 当前的手(1 右、2 左);第一次进入先换成 1
        private long _shotReleases;         // 放行的累计次数(只增不减,给外面轮询)
        private int _shotReleaseHand;
        private int _shotReleaseNumber;
        private double _shotReleaseRate = 1.0;
        private double _shotKickVx;         // 反冲的水平速度(像素/秒,正为向右),放行时设、序列结束就不再作用
        private EtcMotion _shotReadyMotion;
        private EtcMotion _shotRightMotion;
        private EtcMotion _shotLeftMotion;
        private EtcMotion _shotEndMotion;

        /// <summary>
        /// 空中攻击开始时问玩法层要不要走开枪序列(返回 null 或没挂就是普通的空中攻击)。玩法层按穿着的武器、性别与攻速倍率算出 <see cref="AirShotPlan"/>。
        /// </summary>
        public AirShotPlanProvider AirShotPlanSource { get; set; }

        /// <summary>"攻击键此刻是否按着"(电平,不是边沿)。序列里到 tB 之后用它判断接不接下一发;没挂时只认这一步的边沿。</summary>
        public Func<bool> AirShotAttackHeld { get; set; }

        /// <summary>开枪序列在走:这一击空中攻击拿到了方案、动作都读到了,并且还是空中攻击状态(落地等打断后为 false)。</summary>
        public bool AirShotActive => _shotRunning && Motion == HeroMotion.JumpAttack;

        /// <summary>序列此刻的阶段;没有序列为 <see cref="AirShotStage.None"/>。</summary>
        public AirShotStage AirShotStage => AirShotActive ? _shotStage : AirShotStage.None;

        /// <summary>计数器:这一次序列已经进入"准备"的次数(第一发的准备里是 1)。</summary>
        public int AirShotCount => _shotCount;

        /// <summary>放行的累计次数(整个主角生命期只增不减;外面比较它的变化来生成子弹)。</summary>
        public long AirShotReleases => _shotReleases;

        /// <summary>最近一次放行用的手:1 右、2 左(出生点的相位偏移按它取)。还没放行过为 0。</summary>
        public int AirShotReleaseHand => _shotReleaseHand;

        /// <summary>最近一次放行时的计数器(这一发是这次跳跃的第几发,从 1 数)。</summary>
        public int AirShotReleaseNumber => _shotReleaseNumber;

        /// <summary>
        /// 最近一次放行那一刻主角放着的动画的播放速率:准备与射击动画按墙钟乘攻击动画倍率播(<see cref="AttackAnimationRate"/>,不是正数按 1.0),所以就是放行时的倍率。
        /// 枪口火光取它当自己的速率(原版创建火光后立刻取主角当前动画的速率,M3b-1)。还没放行过为 1.0。
        /// </summary>
        public double AirShotReleaseRate => _shotReleaseRate;

        /// <summary>此刻反冲的水平速度(像素/秒,正为向右);序列不活时为 0。</summary>
        public double AirShotKickSpeed => AirShotActive ? _shotKickVx : 0.0;

        /// <summary>此刻的垂直速度(像素/秒,向上为正;不在空中或落地后为 0)。</summary>
        public double AirVerticalSpeed => _vz;

        /// <summary>序列此刻要播的动作(准备、右/左手射击、收枪);起手阶段与没有序列时为 null,表示用空中攻击自己的 [jumpattack motion]。</summary>
        private EtcMotion AirShotMotion
        {
            get
            {
                if (!AirShotActive)
                {
                    return null;
                }
                switch (_shotStage)
                {
                    case AirShotStage.Ready:
                        return _shotReadyMotion;
                    case AirShotStage.Fired:
                    case AirShotStage.Waiting:
                        return _shotHand == 1 ? _shotRightMotion : _shotLeftMotion;
                    case AirShotStage.Holster:
                        return _shotEndMotion;
                    default:
                        return null;
                }
            }
        }

        /// <summary>空中攻击挥击开始(StartAirAttack 的最后一行调它):普通的挥击(<paramref name="plain"/>)才去问方案;技能接管的挥击一律没有序列。</summary>
        private void AirShotStart(bool plain)
        {
            _shotRunning = false;
            _shotStage = AirShotStage.None;
            _shotPlan = null;
            _shotKickVx = 0.0;
            _shotCount = 0;
            _shotHand = 2;
            if (!plain || AirShotPlanSource == null || _jumpAttackTimeline == null)
            {
                return;
            }
            AirShotPlan plan = AirShotPlanSource(this);
            if (plan == null)
            {
                return;
            }
            EtcMotion ready = EtcAt(EtcJumpAttackReady);
            EtcMotion right = EtcAt(EtcJumpAttackRight);
            EtcMotion left = EtcAt(EtcJumpAttackLeft);
            EtcMotion end = EtcAt(EtcJumpAttackEnd);
            if (ready == null || right == null || left == null || end == null)
            {
                return;
            }
            _shotPlan = plan;
            _shotReadyMotion = ready;
            _shotRightMotion = right;
            _shotLeftMotion = left;
            _shotEndMotion = end;
            _shotRunning = true;
            _shotStage = AirShotStage.Opening;
            _shotClock = 0.0;
            QueueGunSound(GunnerFixedSound.Draw);       // M3b-1 固定声:进入相位 0(起手)放一次起手声
        }

        /// <summary>
        /// 腾空的一步里、物理积分之后推进序列(AdvanceAir 在"空中攻击播完回跳跃"的判断之前调它):先让上一发的反冲作用这一步,再按时间走相位。
        /// 一步最多放行一次;相位切换时多出来的时间带进下一个相位。
        /// </summary>
        private void AirShotAdvance(double deltaMs, int dirX, bool attackPressed)
        {
            if (!AirShotActive)
            {
                return;
            }
            AirShotPlan plan = _shotPlan;
            if (_shotKickVx != 0.0)
            {
                X = MoveAxis(X, _shotKickVx * deltaMs / 1000.0, true);
            }
            bool down = attackPressed || (AirShotAttackHeld != null && AirShotAttackHeld());
            double tA = plan.DelayMs;
            double tB = (double)plan.DelayMs + plan.GapMs;
            double remaining = deltaMs;
            bool released = false;
            for (int guard = 0; guard < 16; guard++)
            {
                if (_shotStage == AirShotStage.Opening)
                {
                    double need = _jumpAttackTimeline.TotalMilliseconds / plan.OpeningSpeed - _shotClock;
                    if (remaining < need)
                    {
                        _shotClock += remaining;
                        break;
                    }
                    remaining -= Math.Max(need, 0.0);
                    EnterShotHand();
                }
                else if (_shotStage == AirShotStage.Ready)
                {
                    double need = tA - _shotClock;
                    if (remaining < need)
                    {
                        _shotClock += remaining;
                        break;
                    }
                    if (released)
                    {
                        _shotClock = tA;   // 一步最多放行一次:余下的时间不要了,下一步开头再放
                        break;
                    }
                    remaining -= Math.Max(need, 0.0);
                    _shotClock = tA;
                    ReleaseShot(dirX);
                    released = true;
                }
                else if (_shotStage == AirShotStage.Fired)
                {
                    double need = tB - _shotClock;
                    if (remaining < need)
                    {
                        _shotClock += remaining;
                        break;
                    }
                    remaining -= Math.Max(need, 0.0);
                    _shotClock = tB;
                    if (_shotCount >= plan.MaxShots)
                    {
                        _shotStage = AirShotStage.Holster;
                        _shotClock = 0.0;
                    }
                    else if (down)
                    {
                        EnterShotHand();
                    }
                    else
                    {
                        _shotStage = AirShotStage.Waiting;
                    }
                }
                else if (_shotStage == AirShotStage.Waiting)
                {
                    if (!down)
                    {
                        _shotClock += remaining;
                        break;
                    }
                    EnterShotHand();
                }
                else
                {
                    double need = _shotEndMotion.Timeline.TotalMilliseconds / plan.HolsterSpeed - _shotClock;
                    if (remaining < need)
                    {
                        _shotClock += remaining;
                        break;
                    }
                    // 收枪播完:序列结束,回到跳跃(这一跳的空中攻击已经用掉,不会再起新的序列)
                    QueueGunSound(GunnerFixedSound.Holster);       // M3b-1 固定声:离开跳射回到跳跃,放一次收枪声
                    _shotRunning = false;
                    _shotStage = AirShotStage.None;
                    _shotKickVx = 0.0;
                    Motion = HeroMotion.Jump;
                    return;
                }
            }
            SyncShotMotionClock();
        }

        /// <summary>进入相位 1 或 2:换手、计数器 + 1、动作换成"准备"、重新计时。</summary>
        private void EnterShotHand()
        {
            _shotHand = _shotHand == 1 ? 2 : 1;
            _shotCount++;
            _shotStage = AirShotStage.Ready;
            _shotClock = 0.0;
        }

        /// <summary>
        /// 放行(tA 到点):动作换成右手/左手射击,反冲与垂直速度,并记一次放行给外面生成子弹。
        /// 反冲:R = −冲量;按住朝向方向键 R = 0(按住反向键规格还要再加一个属性项,项目里没有对应物,当 0);水平速度 = |R|,R ≥ 0 朝向、R &lt; 0 反向。
        /// 垂直速度 := 冲量 + 0.5 × 垂直速度。单位沿用项目里既有的换算:垂直速度直接是像素/秒,水平速度的引擎数乘 <see cref="SpeedFactorX"/>(占位,见台账)。
        /// </summary>
        private void ReleaseShot(int dirX)
        {
            AirShotPlan plan = _shotPlan;
            _shotStage = AirShotStage.Fired;
            _shotReleases++;
            _shotReleaseHand = _shotHand;
            _shotReleaseNumber = _shotCount;
            _shotReleaseRate = AttackAnimationRate > 0.0 ? AttackAnimationRate : 1.0;

            int facing = FacingLeft ? -1 : 1;
            double r = -plan.Impulse;
            if (dirX == facing)
            {
                r = 0.0;
            }
            _shotKickVx = (r >= 0.0 ? facing : -facing) * Math.Abs(r) * SpeedFactorX;

            _vz = plan.Impulse + AirShotVerticalCarry * _vz;
            if (_vz > 0.0 && _descending)
            {
                _descending = false;   // 又被弹起来了:还没过最高点,让物理积分重新判定
                _descendMs = 0.0;
            }
        }

        /// <summary>把动作时钟写进 _motionMs(AttackAnimationMs = _motionMs × 攻速倍率):起手与收枪按各自的速度,准备与射击按墙钟(乘攻速倍率)播。</summary>
        private void SyncShotMotionClock()
        {
            double rate = AttackAnimationRate > 0.0 ? AttackAnimationRate : 1.0;
            switch (_shotStage)
            {
                case AirShotStage.Opening:
                    _motionMs = _shotClock * _shotPlan.OpeningSpeed / rate;
                    break;
                case AirShotStage.Ready:
                    _motionMs = _shotClock;
                    break;
                case AirShotStage.Fired:
                case AirShotStage.Waiting:
                    _motionMs = Math.Max(0.0, _shotClock - _shotPlan.DelayMs);
                    break;
                case AirShotStage.Holster:
                    _motionMs = _shotClock * _shotPlan.HolsterSpeed / rate;
                    break;
            }
        }
    }
}
