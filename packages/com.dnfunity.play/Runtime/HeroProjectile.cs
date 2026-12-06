using System;
using System.Collections.Generic;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(G-2,神枪手线第 2 件):联网枪手在副本里"跳跃射击"的子弹。
// 数据结构取自本机数据的观察(不是原生读码的结果):每种枪的跳射 .ptl(经 GunInfoTable 取得)是一个放"被动对象"的发射体——x 轴直线运动(速度写在 [move variable 1])、
// [rotation angle] 的 y 分量是俯仰角、[life time]、[landing type],[object] 里写着被动对象编号;被动对象 .obj 的 [basic motion] 是子弹的动画,[attack info] 是命中用的攻击信息。
// 飞行的运行时语义(速度的单位、俯仰角的轴与正负号、落地与命中后消失)沿用怪物投射物的推断(E-103)并另加占位,每一处在代码里单独标"占位"。
namespace Dnf.Play
{
    /// <summary>
    /// 一种枪手子弹的"配方":被动对象的基础动画与攻击信息、.ptl 的飞行定义(与怪物投射物同一个 <see cref="ProjectileTemplate"/>,寿命的取法也一样),
    /// 加上 .ptl 发射方向角里的俯仰分量(<see cref="PitchDegrees"/>)。数据一律从用户自备的 PVF 里读,本类不含原版内容。
    /// </summary>
    public sealed class HeroProjectileTemplate
    {
        private readonly ProjectileTemplate _flight;

        /// <param name="flight">动画、攻击信息与飞行定义(速度取它的 x 轴直线运动;没有飞行定义时子弹原地不动)。</param>
        /// <param name="pitchDegrees">俯仰角(度):正向上、负向下(占位:轴与正负号没有核对,按 z 向上为正理解)。</param>
        /// <param name="yawDegrees">水平角(度,.ptl 的 [rotation angle] 的 x 分量 a0,M3b-1):在"向前"与"深度"组成的平面里转这么多;缺省 0(本机数据的普攻 .ptl 全是 0)。</param>
        /// <param name="scatterDiameterDegrees">
        /// 圆形散布的直径(度,.ptl 的 [rotation angle variable] 的第一个数;只有 [rotation angle range type] 是 [circle] 才算,M3b-1):缺省 0 = 没有散布(不抽随机数)。
        /// </param>
        public HeroProjectileTemplate(ProjectileTemplate flight, int pitchDegrees, int yawDegrees = 0, int scatterDiameterDegrees = 0)
        {
            _flight = flight ?? throw new ArgumentNullException(nameof(flight));
            PitchDegrees = pitchDegrees;
            YawDegrees = yawDegrees;
            ScatterDiameterDegrees = scatterDiameterDegrees > 0 ? scatterDiameterDegrees : 0;
            Speed = flight.Particle != null ? flight.Particle.X.StraightSpeed : 0.0;
            HeroProjectile.LaunchVelocity(Speed, pitchDegrees, yawDegrees, out double horizontal, out double depth, out double vertical);
            HorizontalSpeed = horizontal;
            DepthSpeed = depth;
            VerticalSpeed = vertical;
            VanishOnGround = flight.Particle != null && flight.Particle.Landing == ParticleLanding.Vanish;
        }

        /// <summary>动画、攻击信息与飞行定义。</summary>
        public ProjectileTemplate Flight => _flight;

        /// <summary>.ptl 的 [rotation angle] 的 y 分量(度);子弹的飞行方向在"向前"与"向上"组成的平面里抬这么多角度,负数是向下。</summary>
        public int PitchDegrees { get; }

        /// <summary>.ptl 的 [rotation angle] 的 x 分量 a0(度,M3b-1);子弹的飞行方向在 X–Y 平面(向前与深度)里转这么多;缺省 0(本机数据的普攻 .ptl 全是 0)。</summary>
        public int YawDegrees { get; }

        /// <summary>
        /// 圆形散布的直径(度,[rotation angle variable] 的第一个数);只有 [rotation angle range type] 是 [circle] 且这个数是正数才非零,其余一律 0 = 没有散布、不抽随机数。
        /// </summary>
        public int ScatterDiameterDegrees { get; }

        /// <summary>这份配方的子弹要抽圆形散布(<see cref="ScatterDiameterDegrees"/> 是正数)。</summary>
        public bool Scatters => ScatterDiameterDegrees > 0;

        /// <summary>沿飞行方向的速度(像素/秒,取 .ptl 的 x 轴直线运动;单位与怪物投射物一样是推断)。原地爆发的枪(三个轴都不动,见 <see cref="Load"/>)是 0。</summary>
        public double Speed { get; }

        /// <summary>水平分量:<see cref="Speed"/> × cos(俯仰角) × cos(水平角);朝左时 x 方向取负。水平角为 0 时就是 <see cref="Speed"/> × cos(俯仰角)。</summary>
        public double HorizontalSpeed { get; }

        /// <summary>深度分量(y 方向,M3b-1):<see cref="HeroProjectile.LaunchVelocity"/> 的 vy;水平角为 0 时是 0。朝向不镜像它。</summary>
        public double DepthSpeed { get; }

        /// <summary>竖直分量:<see cref="Speed"/> × sin(俯仰角);正向上,负向下。</summary>
        public double VerticalSpeed { get; }

        /// <summary>.ptl 的 [landing type] 是 [vanish]:子弹落到地面(高度不再大于 0)就消失;别的落地方式(穿透、滑行、停住)占位按穿透、不处理。</summary>
        public bool VanishOnGround { get; }

        /// <summary>寿命(毫秒):.ptl 的 [life time] 与 .obj 的时限取较短的(规则同 <see cref="ProjectileTemplate.LifeMs"/>)。</summary>
        public int LifeMs => _flight.LifeMs;

        /// <summary>子弹命中用的攻击信息(.obj 的 [attack info];它读不到时是装配方给的后备,见 <see cref="Load"/>)。</summary>
        public HeroStrikeInfo Strike => _flight.Strike;

        /// <summary>
        /// 三个轴都没写运动(.ptl 里没有 [x axis] 一类的块):放出来的东西不动,留在发射点直到寿命到了。本机数据里手炮的跳射就是这个样子(只有寿命、落地方式与一个被动对象),
        /// 占位:按"原地爆发、速度 0"理解(被动对象自己的动画可能带位移,这一版不解释)。
        /// </summary>
        private static bool IsStationary(ParticleDef flight)
        {
            return flight.X.Type == ParticleMoveType.Stop && flight.Y.Type == ParticleMoveType.Stop && flight.Z.Type == ParticleMoveType.Stop;
        }

        /// <summary>
        /// 按一份枪的 .ptl(PVF 根目录下的完整路径)配出子弹模板;读不出任何一环都返回 null(这把枪不射击):
        /// .ptl 不存在、飞行既不是"只沿 x 轴、速度为正的直线"也不是"三个轴都不动"(<see cref="IsStationary"/>,速度 0、子弹留在枪口)、[object type] 不是被动对象、
        /// [object] 里没有编号、编号不在 passiveobject.lst、被动对象的基础动画读不到或没有帧。被动对象的编号只从 .ptl 的 [object] 里读,代码里不写死任何编号。
        /// </summary>
        /// <param name="fallbackStrike">被动对象没有 [attack info](写成空串)或它指向的 .atk 读不到时用的攻击信息(宿主给的是空中攻击自己的)。</param>
        public static HeroProjectileTemplate Load(DnfAssets assets, GameData data, string particlePath, HeroStrikeInfo fallbackStrike)
        {
            if (assets == null || data == null || string.IsNullOrEmpty(particlePath))
            {
                return null;
            }
            ParticleDef flight = data.GetParticle(particlePath);
            if (flight == null || !(IsStationary(flight) || (flight.IsPlainHorizontalShot && flight.X.StraightSpeed > 0.0)))
            {
                return null;
            }
            ParticleEffectDef full = ParticleEffectDef.Parse(flight.Path, data.ReadScript(flight.Path));
            if (full.ObjectType != ParticleObjectKind.PassiveObject)
            {
                return null;
            }
            int objectId = -1;
            foreach (ParticleObjectEntry entry in full.Objects)
            {
                if (entry.Arg >= 0)
                {
                    objectId = entry.Arg;
                    break;
                }
            }
            Dnf.Game.PassiveObjectDef obj = objectId < 0 ? null : data.GetPassiveObject(objectId);
            string aniPath = obj?.BasicMotionPath;
            AniFile ani = aniPath == null ? null : assets.LoadAni(aniPath);
            if (ani == null || ani.Frames.Length == 0)
            {
                return null;
            }
            HeroStrikeInfo strike = data.GetAttackInfo(obj.AttackInfoPath)?.Data != null ? HeroStrikeInfo.Read(data, obj.AttackInfoPath) : fallbackStrike;
            // M3b-1:水平角取 [rotation angle] 的 x 分量;散布直径只有 [rotation angle range type] 是 [circle] 才取 [rotation angle variable] 的第一个数(矩形与缺省 = 没有圆形散布)
            int scatterDiameter = full.RotationAngleRangeType == ParticleRotationRangeType.Circle ? full.RotationAngleVar0 : 0;
            return new HeroProjectileTemplate(new ProjectileTemplate(ani, aniPath, strike, flight, obj.TimeLimitMs, obj.DestroyOnAnimationEnd), full.RotationAngle.Y,
                full.RotationAngle.X, scatterDiameter);
        }
    }

    /// <summary>
    /// 枪手射出去的一颗子弹:从发射点起,沿主角的朝向按 .ptl 的速度与俯仰角直线飞(朝左时水平方向镜像),寿命到了、落地(.ptl 写 [vanish] 时)或打中怪物就消失;
    /// 飞行期间每一帧的攻击框(类型 15)与怪物的受击框相交就算打中(攻击信息取 <see cref="HeroProjectileTemplate.Strike"/>)。
    /// 只管运动、寿命、攻击框与精灵;发射条件、命中结算与伤害都在 <see cref="RoomCombatSession"/> 那一侧。
    /// </summary>
    public sealed class HeroProjectile
    {
        /// <summary>
        /// 2.5D 纵深压缩(%):世界 y 方向的速度分量 = 速度 × cos(俯仰) × sin(水平角) × 这个数 ÷ 100。来源 E-439:客户端全局值 29(0x01a39e60),
        /// <c>ParticleSimulation</c> 的 y 缩放、<see cref="PassiveHoming.DepthScale"/> 同值同义。
        /// </summary>
        public const int DepthScalePercent = PassiveHoming.DepthScale;

        private readonly HeroProjectileTemplate _template;
        private readonly double _horizontalSpeed;
        private readonly double _depthSpeed;
        private readonly double _verticalSpeed;
        private AnimatedEffect _effect;

        /// <param name="gun">这把枪的种类(武器的 [sub type]),只用来记账与日志。</param>
        /// <param name="pitchCorrectionDegrees">
        /// 发射角修正(度,加在模板的俯仰角上;M3a 地面开枪链留给 M3b 自动瞄准的口子)。0(缺省)时水平与竖直速度就是模板算好的那两个值,与加这个参数之前一字不差;
        /// 不是有限数的(NaN、无穷)按 0。
        /// </param>
        /// <param name="ground">这颗子弹是地面开枪链(M3a)放的;缺省 false 是空中序列(G-2b)与别处放的。只用来记账与日志(日志行的 <c>air</c> 字段)。</param>
        /// <param name="yawCorrectionDegrees">
        /// 水平方向的发射角修正(度,加在模板的水平角上;M3b-2 自动瞄准的口子,M3b-1 恒给 0)。0(缺省)时没有深度方向的速度,与加这个参数之前一字不差;不是有限数的按 0。
        /// </param>
        /// <param name="scatter">圆形散布抽出来的偏移(<see cref="GunnerScatter.Sample"/>);缺省(<c>default</c>)没有散布,与加这个参数之前一字不差。</param>
        public HeroProjectile(HeroProjectileTemplate template, int gun, double x, double y, double z, bool facingLeft, double pitchCorrectionDegrees = 0.0, bool ground = false,
            double yawCorrectionDegrees = 0.0, ScatterOffset scatter = default)
        {
            _template = template ?? throw new ArgumentNullException(nameof(template));
            Gun = gun;
            Ground = ground;
            X = x;
            Y = y;
            Z = z;
            FacingLeft = facingLeft;
            if (double.IsNaN(pitchCorrectionDegrees) || double.IsInfinity(pitchCorrectionDegrees))
            {
                pitchCorrectionDegrees = 0.0;
            }
            if (double.IsNaN(yawCorrectionDegrees) || double.IsInfinity(yawCorrectionDegrees))
            {
                yawCorrectionDegrees = 0.0;
            }
            PitchCorrectionDegrees = pitchCorrectionDegrees;
            YawCorrectionDegrees = yawCorrectionDegrees;
            Scatter = scatter;
            ComposeAngles(template.YawDegrees, template.PitchDegrees, yawCorrectionDegrees, pitchCorrectionDegrees, scatter.Yaw, scatter.Pitch, out double yaw, out double pitch);
            YawDegrees = yaw;
            LaunchPitchDegrees = pitch;
            LaunchVelocity(template.Speed, pitch, yaw, out _horizontalSpeed, out _depthSpeed, out _verticalSpeed);
        }

        /// <summary>
        /// 发射角的合成(整个项目只有这一处):<c>最终角 = .ptl 的基准角 + 瞄准修正 + 散布偏移</c>,水平角(a0)与俯仰角(a1)各自三项<b>只相加</b>——
        /// 不夹取、不累积、不做二次瞄准(N-2 Q8:开火块每发都先重新拷贝 .ptl,再加自动瞄准修正,粒子创建时再加圆锥偏移)。单位都是度。
        /// 瞄准修正只经 <see cref="IGroundShotAim"/>(空中序列经 <see cref="IAirShotAim"/>)进来;M3b-2 的自动瞄准水平修正也走 <paramref name="aimYaw"/>,不用改这里。
        /// </summary>
        public static void ComposeAngles(double baseYaw, double basePitch, double aimYaw, double aimPitch, double scatterYaw, double scatterPitch, out double yaw, out double pitch)
        {
            yaw = baseYaw + aimYaw + scatterYaw;
            pitch = basePitch + aimPitch + scatterPitch;
        }

        /// <summary>
        /// (水平角, 俯仰角) → 速度向量的换算(整个项目只有这一处;M3b-2 的自动瞄准水平角也用它),约定取 E-439 的粒子旋转:先绕 y/z 滚转(a2,对沿 +x 的直线运动没有作用),
        /// 再在 X–Z 平面里转俯仰角 a1(正向上),最后在 X–Y 平面里转水平角 a0。对沿 +x 方向、大小为 <paramref name="speed"/> 的速度:
        /// <c>vx = speed × cos(a1) × cos(a0)</c>(朝右为正,朝左的子弹由调用方取负——镜像只翻 x)、
        /// <c>vy = speed × cos(a1) × sin(a0) × 29 ÷ 100</c>(深度方向,乘 <see cref="DepthScalePercent"/> 的纵深压缩;y <b>不</b>随朝向镜像)、
        /// <c>vz = speed × sin(a1)</c>。水平角为 0 时 <c>vx = speed × cos(a1)</c>、<c>vy = 0</c>,与只有俯仰角时逐位相同。
        /// </summary>
        public static void LaunchVelocity(double speed, double pitchDegrees, double yawDegrees, out double vx, out double vy, out double vz)
        {
            double pitch = pitchDegrees * Math.PI / 180.0;
            double yaw = yawDegrees * Math.PI / 180.0;
            vx = speed * Math.Cos(pitch) * Math.Cos(yaw);
            vy = speed * Math.Cos(pitch) * Math.Sin(yaw) * DepthScalePercent / 100.0;
            vz = speed * Math.Sin(pitch);
        }

        public HeroProjectileTemplate Template => _template;

        /// <summary>发射角修正(度);0 是按模板的俯仰角飞。</summary>
        public double PitchCorrectionDegrees { get; }

        /// <summary>水平方向的发射角修正(度);0 是按模板的水平角飞(没有深度方向的速度)。</summary>
        public double YawCorrectionDegrees { get; }

        /// <summary>圆形散布抽出来的偏移(没有散布是 <c>default</c>)。</summary>
        public ScatterOffset Scatter { get; }

        /// <summary>合成之后的水平角(度,<see cref="ComposeAngles"/>)。</summary>
        public double YawDegrees { get; }

        /// <summary>合成之后的俯仰角(度,<see cref="ComposeAngles"/>)。</summary>
        public double LaunchPitchDegrees { get; }

        /// <summary>这一颗实际的水平分量(像素/秒,朝左时 x 方向取负):没有任何修正与散布时就是模板的 <see cref="HeroProjectileTemplate.HorizontalSpeed"/>。</summary>
        public double HorizontalSpeed => _horizontalSpeed;

        /// <summary>这一颗实际的深度分量(y 方向,像素/秒;不随朝向镜像):没有水平角、水平修正与水平散布时是 0。</summary>
        public double DepthSpeed => _depthSpeed;

        /// <summary>这一颗实际的竖直分量(像素/秒,正向上):没有任何修正与散布时就是模板的 <see cref="HeroProjectileTemplate.VerticalSpeed"/>。</summary>
        public double VerticalSpeed => _verticalSpeed;

        /// <summary>这把枪的种类(武器的 [sub type])。</summary>
        public int Gun { get; }

        /// <summary>是地面开枪链放的(日志行 <c>air=0</c>);空中序列与别处放的为 false(<c>air=1</c>)。</summary>
        public bool Ground { get; }

        public double X { get; private set; }
        public double Y { get; private set; }
        public double Z { get; private set; }
        public bool FacingLeft { get; }

        /// <summary>发射以来经过的毫秒数。</summary>
        public double AgeMs { get; private set; }

        /// <summary>已经消失(寿命到了、动画播完、落地或打中了东西)。</summary>
        public bool Finished { get; private set; }

        /// <summary>是被打中了东西才消失的(<see cref="Vanish"/> 带着 <c>true</c> 调过)。</summary>
        public bool Hit { get; private set; }

        /// <summary>
        /// 命中用的攻击信息:缺省取模板的;会话给单发特殊射击放出来的那一发写了 <see cref="StrikeOverride"/>(神枪手线 M5c-1)时取它。
        /// </summary>
        public HeroStrikeInfo Strike => StrikeOverride ?? _template.Strike;

        /// <summary>
        /// 这一颗子弹自己的攻击信息(只换伤害数:模板的攻击信息 <see cref="HeroStrikeInfo.WithSkillDamage"/> 一份);缺省 null = 用模板的。
        /// 会话在子弹放进场之后写、命中结算时读;不参与飞行、寿命、散布与角度。
        /// </summary>
        public HeroStrikeInfo? StrikeOverride { get; internal set; }

        /// <summary>
        /// 这颗子弹的出身(M4W:是不是跳射、枪种、技能号、从哪个持有物里扣了那一发弹药)。会话在子弹放进场之后写、命中结算时读;不参与飞行、寿命、散布与角度。
        /// 没写过是 <c>default</c>(不是跳射、枪种没给、普攻、没有持有物)。
        /// </summary>
        public HeroShotOrigin Origin { get; internal set; }

        /// <summary>当前帧(动画从发射那一刻起放;不循环的停在最后一帧)。</summary>
        public int CurrentFrame => _template.Flight.Timeline.FrameAt((long)AgeMs);

        /// <summary>推进 <paramref name="deltaMs"/> 毫秒:先按速度挪位置,再老化并判断消失。消失之后不再动。</summary>
        public void Update(double deltaMs)
        {
            if (Finished || deltaMs <= 0)
            {
                return;
            }
            double seconds = deltaMs / 1000.0;
            X += (FacingLeft ? -1.0 : 1.0) * _horizontalSpeed * seconds;
            Y += _depthSpeed * seconds;      // M3b-1:深度方向不随朝向镜像(E-439:镜像只翻 x);没有水平角与水平散布时这个速度是 0
            Z += _verticalSpeed * seconds;
            AgeMs += deltaMs;
            _effect?.Advance(deltaMs);
            _effect?.MoveTo(X, Y, Z);
            ProjectileTemplate flight = _template.Flight;
            if (AgeMs >= flight.LifeMs
                || (flight.DestroyOnAnimationEnd && !flight.Timeline.Loops && AgeMs >= flight.Timeline.TotalMilliseconds)
                || (_template.VanishOnGround && Z <= 0.0))
            {
                Finished = true;
            }
        }

        /// <summary>收走这颗子弹:不再飞,不再画,没有攻击框。<paramref name="hit"/> 为真表示它打中了东西。</summary>
        public void Vanish(bool hit = false)
        {
            Finished = true;
            if (hit)
            {
                Hit = true;
            }
        }

        /// <summary>当前帧的攻击框(世界坐标,类型 15,跟着朝向镜像、跟着高度抬升);已经消失或这一帧没有攻击框时返回空表。</summary>
        public List<Aabb> AttackBoxes()
        {
            var result = new List<Aabb>();
            if (Finished)
            {
                return result;
            }
            int frame = CurrentFrame;
            AniFile ani = _template.Flight.Ani;
            if ((uint)frame >= (uint)ani.Frames.Length)
            {
                return result;
            }
            int direction = FacingLeft ? Direction.Left : Direction.Right;
            int wx = (int)Math.Floor(X), wy = (int)Math.Floor(Y), wz = (int)Math.Floor(Z);
            foreach (AniBox box in ani.Frames[frame].Boxes)
            {
                if (box.Type == AniBoxType.Attack)
                {
                    result.Add(Combat.ToWorld(box, wx, wy, wz, direction));
                }
            }
            return result;
        }

        /// <summary>此刻的精灵(占位:图不随俯仰角旋转);当前帧没有图或已经消失时返回 null。</summary>
        public SceneSprite Sprite(DnfAssets assets, TownProjection projection)
        {
            if (Finished)
            {
                return null;
            }
            if (_effect == null)
            {
                ProjectileTemplate flight = _template.Flight;
                _effect = AnimatedEffect.CreateFromAni(flight.Ani, flight.AniPath, X, Y, Z, FacingLeft, 1, true);
                if (_effect == null)
                {
                    return null;
                }
                _effect.Advance(AgeMs);
            }
            return _effect.Sprite(assets, projection);
        }
    }
}
