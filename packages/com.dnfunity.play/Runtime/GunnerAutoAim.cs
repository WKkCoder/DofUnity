using System;
using System.Collections.Generic;

// 本项目自己的设计(M3b-2a,神枪手线):原版自动瞄准的目标搜索、锥形判定、修正量与姿势选择,做成可单测的纯函数——
// 整数进、整数出,无状态,没有 Unity 依赖,也不依赖 TownHero 与 Render 层。
// 规则来源:台账 E-539(目标集合、锥形判定、修正量、姿势选择、调用点与存值)与流程 §200(研究线 N-6);出膛点表见 §191 与 GunnerGroundShot。
// 每条规则在下面各标【观】(直接从客户端代码读到,或由机器码对拍证实)、【推】(推断)或【占位】(项目自己的假设)。
// 本文件只有算法,没有接射击链:目标的半宽 A、半深 B、高度 h 取项目里的哪个字段、哪些怪算敌对与已死、双精度坐标怎么转整数,
// 都由接线的一侧决定(E-539 第 (7) 条:字段读不出,项目侧只能占位);这里的输入就是已经转好的整数。
// 目标列表由调用方组装:只放怪物,可破坏物件、被动物体不进列表(原版的"种类位"过滤在组装时已经做了,E-539 (1))。
// 不做:技能键特例(本线没有对应技能);状态 8 里按技能快捷键的钩子;跳射的接线(放行时现算:接线的一侧用同一个 FindTarget,基准俯仰取跳射发射器的,bestIn 取 NoBest)。
namespace Dnf.Play
{
    /// <summary>
    /// 自动瞄准的一个候选目标(只读快照,整数世界坐标)。
    /// 目标的 X / Y / Z / 敌对 / 已死是原版直接读的量;<see cref="Height"/>、<see cref="HalfWidth"/>、<see cref="HalfDepth"/> 在怪物记录里对应哪个字段读不出(E-539 (7)),取值由接线的一侧给【占位】。
    /// </summary>
    public readonly struct GunnerAimTarget
    {
        public GunnerAimTarget(int id, int x, int y, int z, int height, int halfWidth, int halfDepth, bool hostile, bool dead)
        {
            Id = id;
            X = x;
            Y = y;
            Z = z;
            Height = height;
            HalfWidth = halfWidth;
            HalfDepth = halfDepth;
            Hostile = hostile;
            Dead = dead;
        }

        /// <summary>
        /// 调用方给的编号(建议非负且唯一:<see cref="GunnerAimPick.TargetId"/> 与 <see cref="GunnerAimFound.TargetId"/> 里 −1 表示"没有")。
        /// 只用于透传到结果(日志、测试);算法按列表下标认"同一个目标"(= 原版比较的是同一个对象),所以同一目标在上、下两次查询里天然同号【推】。
        /// </summary>
        public int Id { get; }

        /// <summary>世界坐标 X(横向,目标中心):距离键只看它【观】(E-539 (1))。</summary>
        public int X { get; }

        /// <summary>世界坐标 Y(深度):锥形的深度窗口与偏航修正用它【观】(E-539 (2)(3))。</summary>
        public int Y { get; }

        /// <summary>世界坐标 Z(脚底高度;浮空怪大于 0):高度窗口与俯仰修正用它【观】(E-539 (2)(3))。</summary>
        public int Z { get; }

        /// <summary>目标高度 h(像素):瞄准点取脚底 + ⅔h,高度窗口下沿向下展开 ¾h【观】(用法,E-539 (2)(3));字段来源【占位】。</summary>
        public int Height { get; }

        /// <summary>目标的 A:锥形里当"半宽"用(F 里加 A、射程上限加 2A)【观】(用法,E-539 (2));字段来源【占位】。</summary>
        public int HalfWidth { get; }

        /// <summary>目标的 B:深度窗口里当"半深"用【观】(用法,E-539 (2));字段来源【占位】。</summary>
        public int HalfDepth { get; }

        /// <summary>与主角敌对【观】(规则:队伍不同,E-539 (1));房间里哪些怪算敌对由接线的一侧定【占位】。</summary>
        public bool Hostile { get; }

        /// <summary>已死【观】(规则:死亡标志为真的不选,E-539 (1));项目里怎样判已死由接线的一侧定【占位】。</summary>
        public bool Dead { get; }
    }

    /// <summary>选姿势的结果:原版返回 −1 未定、0 上、1 下(E-539 (4))。数值与原版一致,可直接转成整数存档或写日志。</summary>
    public enum GunnerAimPose
    {
        /// <summary>未定:只在"上下都试(没按前进键也没按 ↓)且没有下姿势的基准俯仰"时出现;接线时按 <see cref="Up"/> 处理【观】(进入块把 −1 当 0)。</summary>
        Undecided = -1,

        /// <summary>上姿势(水平射)。</summary>
        Up = 0,

        /// <summary>下姿势(向下射)。</summary>
        Down = 1,
    }

    /// <summary>
    /// 锥形判定的三轴数字(沿射向的距离量 F 与上限、深度与高度的窗口、目标相对出膛点的深度差与高度差),给测试与日志对表用。
    /// 三个轴各是一个"区间重叠"检查(含边界,闭区间)【观】(E-539 (2));<see cref="Passes"/> = 三个都落进去。
    /// </summary>
    public readonly struct GunnerAimCone
    {
        public GunnerAimCone(int f, int fMax, int dy, int dz, int yLow, int yHigh, int zLow, int zHigh)
        {
            F = f;
            FMax = fMax;
            Dy = dy;
            Dz = dz;
            YLow = yLow;
            YHigh = yHigh;
            ZLow = zLow;
            ZHigh = zHigh;
        }

        /// <summary>沿射向的距离量(含目标半宽 A 与容差 X 的一半);须落在 [0, <see cref="FMax"/>]。</summary>
        public int F { get; }

        /// <summary>F 的上限 = 射程 + 2A + 容差 X(含目标半宽的两倍)。</summary>
        public int FMax { get; }

        /// <summary>目标深度减出膛点深度。</summary>
        public int Dy { get; }

        /// <summary>目标脚底高度减出膛点高度。</summary>
        public int Dz { get; }

        /// <summary>深度窗口下沿(含)。</summary>
        public int YLow { get; }

        /// <summary>深度窗口上沿(含)。</summary>
        public int YHigh { get; }

        /// <summary>高度窗口下沿(含):目标越高,下沿向下展开越多(¾h)。</summary>
        public int ZLow { get; }

        /// <summary>高度窗口上沿(含)。</summary>
        public int ZHigh { get; }

        /// <summary>三个轴都落进窗口(F 在射程内、深度差在深度窗口内、高度差在高度窗口内;各端点都含)。</summary>
        public bool Passes => F >= 0 && F <= FMax && Dy >= YLow && Dy <= YHigh && Dz >= ZLow && Dz <= ZHigh;
    }

    /// <summary>
    /// 一次"找最近目标"(<see cref="GunnerAutoAim.FindTarget"/>)的结果:有没有找到、是列表里第几个、它的距离键,以及偏航与俯仰两个整数修正。
    /// <see cref="Found"/> 为假时 Index = TargetId = Distance = −1、Yaw = Pitch = 0。
    /// </summary>
    public readonly struct GunnerAimFound
    {
        public GunnerAimFound(bool found, int index, int targetId, int distance, int yaw, int pitch)
        {
            Found = found;
            Index = index;
            TargetId = targetId;
            Distance = distance;
            Yaw = yaw;
            Pitch = pitch;
        }

        /// <summary>没找到:原版返回空指针,两个输出保持入口清的 0【观】(E-539 (1))。</summary>
        public static GunnerAimFound None => new GunnerAimFound(false, -1, -1, -1, 0, 0);

        /// <summary>找到了目标。</summary>
        public bool Found { get; }

        /// <summary>目标在传入列表里的下标。</summary>
        public int Index { get; }

        /// <summary>目标的 <see cref="GunnerAimTarget.Id"/>(只供日志与测试)。</summary>
        public int TargetId { get; }

        /// <summary>距离键 = abs(目标 X − 出膛点 X)(最近者;并列取先出现者)。</summary>
        public int Distance { get; }

        /// <summary>偏航修正(整数度,夹在 ±4;正 = 目标更深,即 Y 更大;不随朝向翻号)【观】(E-539 (3))。</summary>
        public int Yaw { get; }

        /// <summary>俯仰修正(整数度,夹在 ±4;补偿角 = 目标角 − 基准俯仰;正 = 向上;不随朝向翻号)【观】(E-539 (3))。</summary>
        public int Pitch { get; }
    }

    /// <summary>
    /// 选姿势的结果(原版 <c>AimPick</c> 的三个输出):姿势、偏航修正、俯仰修正。选的时候就存下,开火时读存值、不再查询【观】(E-539 (5))。
    /// </summary>
    public readonly struct GunnerAimPick
    {
        public GunnerAimPick(GunnerAimPose pose, int yaw, int pitch, int targetId)
        {
            Pose = pose;
            Yaw = yaw;
            Pitch = pitch;
            TargetId = targetId;
        }

        /// <summary>姿势:上 / 下 / 未定(接线时未定按上处理)。</summary>
        public GunnerAimPose Pose { get; }

        /// <summary>偏航修正(整数度)。</summary>
        public int Yaw { get; }

        /// <summary>俯仰修正(整数度)。</summary>
        public int Pitch { get; }

        /// <summary>选中的目标编号(<see cref="GunnerAimTarget.Id"/>);没有目标为 −1。只供日志与测试。</summary>
        public int TargetId { get; }
    }

    /// <summary>
    /// 神枪手自动瞄准的纯函数集合:锥形判定、找最近目标并算修正、地面选姿势、查询点。无状态,线程安全。
    /// 坐标取游戏世界的合理范围(绝对值远小于 2^30);整数算术按 32 位回绕,与原版一致,不另做溢出保护。
    /// </summary>
    public static class GunnerAutoAim
    {
        /// <summary>射程(锥形的射程门)。原版调用点常量【观】(E-539 (2))。</summary>
        public const int Range = 480;

        /// <summary>X 轴容差(用时除以 2,向零)。原版调用点常量,三轴相同【观】(E-539 (2))。</summary>
        public const int ToleranceX = 34;

        /// <summary>Y(深度)轴容差(用时除以 2,向零)【观】(E-539 (2))。</summary>
        public const int ToleranceY = 34;

        /// <summary>Z(高度)轴容差(用时除以 2,向零)【观】(E-539 (2))。</summary>
        public const int ToleranceZ = 34;

        /// <summary>偏航夹:锥形的偏航半角,也是偏航修正的上下限(度)【观】(E-539 (2)(3))。</summary>
        public const int YawClamp = 4;

        /// <summary>俯仰夹:锥形的俯仰半角,也是俯仰修正的上下限(度)【观】(E-539 (2)(3))。</summary>
        public const int PitchClamp = 4;

        /// <summary>深度压缩百分比(与粒子模拟的 Y 轴缩放同值):锥形深度窗口乘它,偏航修正除它【观】(E-539 (2)(3))。</summary>
        public const int DepthPercent = 29;

        /// <summary><see cref="FindTarget"/> 的 bestIn 取它表示"没有距离上限"(原版传 −1)【观】(E-539 (1))。</summary>
        public const int NoBest = -1;

        /// <summary>基准偏航:所有调用点都传 0【观】(E-539 (2))。</summary>
        private const int BaseYaw = 0;

        /// <summary>tan 表的项数(下标 = 度,取正模)【观】(E-539 (2))。</summary>
        private const int TanTableSize = 360;

        /// <summary>深度窗口里的 −0.01:原版是 float32 常量【观】;按原版同形写成 float,用时放宽成 double(与 double 常量的窗口数字相同,验收量过)。</summary>
        private const float DepthScale = -0.01f;

        /// <summary>弧度转度的两个 double 常量:先乘 −180、再乘 1/π(依次相乘)【观】(E-539 (3));所以截断前得到的是"负的度数"。</summary>
        private const double RadToDegNegative = -180.0;

        private const double RadToDegInverse = 1.0 / Math.PI;

        /// <summary>原版建的 360 项 float32 tan 表:TAN[i] = (float)tan(i°)【观】(E-539 (2))。</summary>
        private static readonly float[] TanTable = BuildTanTable();

        private static float[] BuildTanTable()
        {
            var table = new float[TanTableSize];
            for (int i = 0; i < TanTableSize; i++)
            {
                table[i] = (float)Math.Tan(i * Math.PI / 180.0);
            }
            return table;
        }

        /// <summary>
        /// tan 表取值:下标 = 度,取正模 360(负角度与大于 359 的角度都折回表内)【观】(E-539 (2))。
        /// 返回表里的 float32 值(不是 double 的 tan)。
        /// </summary>
        public static float Tan(int degrees)
        {
            // 取正模:先对 360 取余(可能为负),加 360 后再取一次余【观】
            int index = ((degrees % TanTableSize) + TanTableSize) % TanTableSize;
            return TanTable[index];
        }

        /// <summary>
        /// 锥形判定的三轴数字(原版锥形函数的内部量,E-539 (2));<see cref="InCone"/> = 它的 <see cref="GunnerAimCone.Passes"/>。
        /// <paramref name="facingRight"/> 是主角朝右;(<paramref name="mx"/>, <paramref name="my"/>, <paramref name="mz"/>) 是出膛查询点;
        /// <paramref name="basePitch"/> 是所选姿势发射器的基准俯仰(度,锥体以它为轴)。基准偏航恒为 0。
        /// </summary>
        public static GunnerAimCone Cone(bool facingRight, in GunnerAimTarget t, int mx, int my, int mz, int basePitch)
        {
            // h34 = ¾h,整数除法向零(C# 的 / 就是向零)【观】
            int h34 = (3 * t.Height) / 4;

            // F:沿射向的距离量,含目标半宽 A 与容差 X 的一半;朝右 = tx + A − mx + 容差X/2,朝左 = 容差X/2 + A + mx − tx【观】(朝向只影响 F)
            int f = facingRight
                ? t.X + t.HalfWidth - mx + ToleranceX / 2
                : ToleranceX / 2 + t.HalfWidth + mx - t.X;

            // 射程门:F 须在 [0, 射程 + 2A + 容差X],含目标半宽的两倍【观】
            int fMax = Range + 2 * t.HalfWidth + ToleranceX;

            // 目标相对出膛点的深度差、高度差(深度、高度不随朝向翻号)【观】
            int dy = t.Y - my;
            int dz = t.Z - mz;

            // 深度窗口:v = 向零截断(TAN[基准偏航 ± 夹] × F × K × (−0.01)),依次相乘(先 F、再 K、再 −0.01);
            // 上沿 = 容差Y/2 − v(+夹)+ B,下沿 = −容差Y/2 − v(−夹)− B【观】
            int v1 = (int)((double)Tan(BaseYaw + YawClamp) * f * DepthPercent * DepthScale);
            int yHigh = ToleranceY / 2 - v1 + t.HalfDepth;
            int v2 = (int)((double)Tan(BaseYaw - YawClamp) * f * DepthPercent * DepthScale);
            int yLow = -(ToleranceY / 2) - v2 - t.HalfDepth;

            // 高度窗口以基准俯仰为轴:下沿 = 截断(TAN[基准俯仰 − 夹] × F) − 容差Z/2 − ¾h,上沿 = 截断(TAN[基准俯仰 + 夹] × F) + 容差Z/2;
            // 目标的高度只影响下沿(目标站在上面,向下够得到 ¾h)【观】
            int zLow = (int)((double)Tan(basePitch - PitchClamp) * f) - ToleranceZ / 2 - h34;
            int zHigh = (int)((double)Tan(basePitch + PitchClamp) * f) + ToleranceZ / 2;

            return new GunnerAimCone(f, fMax, dy, dz, yLow, yHigh, zLow, zHigh);
        }

        /// <summary>锥形判定:目标是否落在以出膛查询点为顶点、以基准俯仰为轴的射向锥里(三轴区间重叠,含边界)【观】(E-539 (2))。</summary>
        public static bool InCone(bool facingRight, in GunnerAimTarget t, int mx, int my, int mz, int basePitch)
        {
            return Cone(facingRight, in t, mx, my, mz, basePitch).Passes;
        }

        /// <summary>
        /// 找最近的活着的敌对目标并算偏航、俯仰修正(原版找目标函数,E-539 (1)(3))。
        /// <paramref name="bestIn"/>:<see cref="NoBest"/>(−1)= 没有距离上限;否则距离键 ≥ bestIn 的目标直接跳过(连锥形都不判)。
        /// </summary>
        public static GunnerAimFound FindTarget(IReadOnlyList<GunnerAimTarget> targets, bool facingRight, int mx, int my, int mz, int basePitch, int bestIn)
        {
            int best = bestIn;
            int chosen = -1;
            int count = targets == null ? 0 : targets.Count;

            // 按列表下标序遍历(顺序 = 宿主碰撞向量的顺序)【观】
            for (int i = 0; i < count; i++)
            {
                GunnerAimTarget o = targets[i];

                // 只要活着的、敌对的:死的与不敌对的跳过;没有别的过滤(屏幕内、状态、无敌都不看)【观】
                if (o.Dead || !o.Hostile)
                {
                    continue;
                }

                // 距离键 = abs(目标 X − 出膛点 X),只看 X;深度、高度不参与排序【观】
                int d = Math.Abs(o.X - mx);

                // best 门:入参不是 −1 时,距离 ≥ best 的直接跳过,不做锥形判定;严格 >=(等于也跳过)【观】
                if (best != NoBest && d >= best)
                {
                    continue;
                }

                // 通过锥形者才有资格;锥形不通过的跳过(哪怕更近)【观】
                if (!InCone(facingRight, in o, mx, my, mz, basePitch))
                {
                    continue;
                }

                // 严格更近才替换(上面的 best 门保证 d < best):并列保留先出现者【观】
                best = d;
                chosen = i;
            }

            // 没有目标:两个修正保持 0【观】
            if (chosen < 0)
            {
                return GunnerAimFound.None;
            }

            GunnerAimTarget c = targets[chosen];

            // best == 0(目标正在出膛点的正上 / 正下):修正都记 0,但仍返回该目标【观】
            if (best == 0)
            {
                return new GunnerAimFound(true, chosen, c.Id, best, 0, 0);
            }

            // 偏航:atan(dy × 100.0 ÷ K ÷ best)(dy = 目标深度 − 出膛点深度;深度被压缩 29%,×100÷K 还原),
            // 乘 −180、再乘 1/π 后向零截断(−0.9° → 0,不是 −1);yaw = 夹(−基准偏航 − 截断值,±偏航夹);
            // 不随朝向翻号,yaw > 0 ⇔ 目标更深【观】(E-539 (3))
            double yawRad = Math.Atan((double)(c.Y - my) * 100.0 / DepthPercent / best);
            int yawDegNegative = (int)(yawRad * RadToDegNegative * RadToDegInverse);
            int yaw = Clamp(-BaseYaw - yawDegNegative, -YawClamp, YawClamp);

            // 俯仰:瞄准点 = 目标脚底 + ⅔h(整数除法向零);atan(瞄准点高度差 ÷ best),同样乘 −180、再乘 1/π 向零截断;
            // pitch = 夹(−基准俯仰 − 截断值,±俯仰夹),即(目标角 − 基准俯仰)夹在 ±4:补偿角,不随朝向翻号【观】(E-539 (3))
            int h23 = (2 * c.Height) / 3;
            int dze = c.Z + h23 - mz;
            double pitchRad = Math.Atan((double)dze / best);
            int pitchDegNegative = (int)(pitchRad * RadToDegNegative * RadToDegInverse);
            int pitch = Clamp(-basePitch - pitchDegNegative, -PitchClamp, PitchClamp);

            return new GunnerAimFound(true, chosen, c.Id, best, yaw, pitch);
        }

        /// <summary>
        /// 地面选姿势并算存值(原版 <c>AimPick</c>,E-539 (4)):按方向键与前方目标选上 / 下姿势,同时给出偏航与俯仰两个整数修正。
        /// 选的时候就存下,开火时读存值、不再查询【观】(E-539 (5));选择时刻与 M3a 的两处姿势选择一一对应,本函数不管时刻。
        /// <para>
        /// <paramref name="heroX"/> / <paramref name="heroY"/> / <paramref name="heroZ"/> 是主角位置(英雄中心,不是出膛点);
        /// <paramref name="dirX"/> / <paramref name="dirY"/> 是方向键符号(负 = 左 / 上,正 = 右 / 下);
        /// <paramref name="finisher"/> = 这是终结弹步(参数向量 V = 1:查询点多加终结弹额外量);
        /// <paramref name="upBasePitch"/> / <paramref name="downBasePitch"/> 是上 / 下射发射器的基准俯仰(度),没有这个发射器时为 null。
        /// </para>
        /// <para>
        /// 不做:技能键特例(本线没有对应技能)——原版里最近进入的技能键为某固定值时直接返回下姿势、不碰输出。
        /// </para>
        /// </summary>
        public static GunnerAimPick Pick(
            IReadOnlyList<GunnerAimTarget> targets,
            int heroX,
            int heroY,
            int heroZ,
            bool facingLeft,
            bool female,
            int dirX,
            int dirY,
            bool finisher,
            int? upBasePitch,
            int? downBasePitch)
        {
            // 两个输出每次调用先清零【观】
            int yaw = 0;
            int pitch = 0;
            int pickedId = -1;
            bool facingRight = !facingLeft;

            // 模式:按住朝向方向键(前进键)→ 0,只试上;否则按住 ↓ → 1,只试下;其它(↑ 根本不读、后退键、无键)→ −1,上下都试【观】
            bool forward = dirX == (facingLeft ? -1 : 1);
            int mode = forward ? 0 : (dirY > 0 ? 1 : -1);

            int upIndex = -1;
            int upDist = -1;

            // 上查询:模式 0 或 −1,且有上射的基准俯仰(没有上射发射器就不查)【观】
            if ((mode == 0 || mode == -1) && upBasePitch.HasValue)
            {
                // 查询点:上、下共用"上射出生点行"(不是各自的出生点行),终结弹步再加所查姿势的额外量【观】
                QueryPoint(heroX, heroY, heroZ, facingLeft, female, false, finisher, out int qx, out int qy, out int qz);

                // 上查询没有距离上限(bestIn = −1)【观】
                GunnerAimFound up = FindTarget(targets, facingRight, qx, qy, qz, upBasePitch.Value, NoBest);
                if (up.Found)
                {
                    upIndex = up.Index;

                    // upDist 用英雄中心到上目标的 abs(dx),不是出膛点的:下查询的距离门对"下"略宽松【观】
                    upDist = Math.Abs(heroX - targets[up.Index].X);
                    yaw = up.Yaw;
                    pitch = up.Pitch;
                    pickedId = up.TargetId;
                }
            }

            // 下查询:模式 1 或 −1,且有下射的基准俯仰(没有下射发射器就不查)【观】
            if ((mode == 1 || mode == -1) && downBasePitch.HasValue)
            {
                QueryPoint(heroX, heroY, heroZ, facingLeft, female, true, finisher, out int qx, out int qy, out int qz);

                // 下查询的距离门 = 上目标的英雄中心距离 + 1;上没有目标时没有上限(−1)【观】
                int bestIn = upDist == -1 ? NoBest : upDist + 1;
                GunnerAimFound down = FindTarget(targets, facingRight, qx, qy, qz, downBasePitch.Value, bestIn);

                // 下赢:有下目标,且(与上目标不是同一个,或下的 abs(pitch) 严格小于上的;相等保持上)【观】
                if (down.Found && (down.Index != upIndex || Math.Abs(down.Pitch) < Math.Abs(pitch)))
                {
                    return new GunnerAimPick(GunnerAimPose.Down, down.Yaw, down.Pitch, down.TargetId);
                }

                // 模式 −1 且下查询执行过却没赢 → 当作上(全无目标也是上,修正 0);输出保持上查询的结果【观】
                if (mode == -1)
                {
                    mode = 0;
                }
            }

            // 模式 1 时下没目标(或没有下射发射器)仍返回下,修正 0;模式 −1 且没有下射发射器 → 返回未定(−1),
            // 输出保持上查询的结果;接线时未定按上处理【观】(E-539 (4) 写了取值域,没有下射发射器的分支读自 N-6)
            return new GunnerAimPick((GunnerAimPose)mode, yaw, pitch, pickedId);
        }

        /// <summary>
        /// 选姿势时的出膛查询点(整数世界坐标)。上、下两次查询共用"上射出生点行"(男 / 女行),不是所查姿势的出生点行【观】(E-539 (4));
        /// 终结弹步再加<b>所查姿势</b>那一组终结弹额外量(x、z),所以只有终结弹步里上、下查询点才不同【观】;
        /// x 随朝向镜像,y、z 不镜像。全部经 <see cref="GunnerGroundShot.MuzzleOffset"/> 组合,不另抄数字。
        /// <paramref name="downStance"/> = 这次查的是下姿势(只在 <paramref name="finisher"/> 时有区别)。
        /// </summary>
        public static void QueryPoint(int heroX, int heroY, int heroZ, bool facingLeft, bool female, bool downStance, bool finisher, out int x, out int y, out int z)
        {
            // 上射出生点行(男 / 女);MuzzleOffset 已按朝向把 x 取负【观】
            GunnerGroundShot.MuzzleOffset(female, false, false, facingLeft, out double rowX, out double rowY, out double rowZ);

            double extraX = 0.0;
            double extraZ = 0.0;
            if (finisher)
            {
                // 终结弹额外量 = 同一姿势下 finisher = true 与 false 的差(x、z;原版只加这两轴,朝左时 x 也随之取负)【观】
                GunnerGroundShot.MuzzleOffset(female, downStance, true, facingLeft, out double withX, out _, out double withZ);
                GunnerGroundShot.MuzzleOffset(female, downStance, false, facingLeft, out double plainX, out _, out double plainZ);
                extraX = withX - plainX;
                extraZ = withZ - plainZ;
            }

            // 出生点表全是整数(客户端常量表),转整数不改值;四舍五入只是防浮点噪声【推】
            x = heroX + ToInt(rowX + extraX);
            y = heroY + ToInt(rowY);
            z = heroZ + ToInt(rowZ + extraZ);
        }

        private static int ToInt(double value)
        {
            return (int)Math.Round(value);
        }

        /// <summary>夹到 [low, high](原版先取大、再取小)。</summary>
        private static int Clamp(int value, int low, int high)
        {
            return Math.Min(Math.Max(value, low), high);
        }
    }
}
