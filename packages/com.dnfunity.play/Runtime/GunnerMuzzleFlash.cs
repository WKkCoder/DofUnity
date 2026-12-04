using Dnf.Render;

// 本项目自己的设计(M3b-1,神枪手线):枪口火光与枪种附加特效的"路径与位置表"——纯函数、无状态;整个项目只有这一个文件认识这些目录、姿势前缀、枪种文件名与偏移表。
// 规则来源(私有调研 N-1 Q3-a、N-2 Q9-a / Q9-b,每一项各标【观】直接读到 / 【推】推断 / 【占位】项目自己的假设):
//   火光 = 每发一个,在放行那一帧创建:地面连发步与终结弹步、跳射相位 1 与 2;挥击、换弹、起手、收枪不放【观】。
//   动画路径 = 固定目录 + 姿势前缀(上 up、下 down、跳 jump)+ 枪种文件:左轮(0)与自动(1)共用 pistol,火枪(2)musket,手炮(3)handcannon,弩(4)bowgun;不循环【观】。
//   位置 = 主角位置 + "火光位置表"(性别 × 枪种 × 姿势;x 随朝向镜像;不是子弹出生点的表),创建时一次写入、不随主角移动【观:表与一次写入】【推:不跟随】;
//   终结弹与跳射相位 1 在 (bx, bz) 上再加与出生点同一份的附加偏移(N-1 Q3-a 的"同上的 V==1 附加""相位 1 附加同上");男性两手的深度与高度错开只在出生点的行里写到,火光不加【推】。
//   附加特效只有火枪(2):小烟(按姿势选 1 / 2 / 3 号)与大烟两个动画,放在同一帧火光的世界坐标加上偏移处;偏移的 x 为负 = 朝身后(随朝向镜像)【观】;
//   手炮、弩没有;自动的共享粒子、左轮的条件动画与 R_PANING 这一版不做(见 M3b-1 的"不做"清单)。
// 代码里没有任何 PVF 的数:动画的帧数与时长、枪的整数都是运行时从游戏数据读的;下面的数都是客户端 .rdata 常量表的内容(出生点、火光、烟尘偏移,公开登记的常量,不是资料表里的数)。
namespace Dnf.Play
{
    /// <summary>火光的姿势:地面上射、下射与跳射。</summary>
    public enum GunnerFlashPose
    {
        Up = 0,
        Down = 1,
        Jump = 2,
    }

    /// <summary>枪口火光与火枪烟尘的路径与位置(纯函数,无状态)。</summary>
    public static class GunnerMuzzleFlash
    {
        // ---- 路径(全部小写;PVF 里的原名是 Character/Gunner/Effect/Animation/ShootEffect/ 等,查找不分大小写;来源 N-2 Q9-a、Q9-b)

        /// <summary>火光动画所在的目录。来源 N-2 Q9-a。</summary>
        public const string FlashDirectory = "character/gunner/effect/animation/shooteffect/";

        /// <summary>火枪烟尘动画所在的目录。来源 N-2 Q9-b。</summary>
        public const string SmokeDirectory = "character/gunner/effect/animation/musketdust/";

        /// <summary>上射的姿势前缀。来源 N-2 Q9-a。</summary>
        public const string UpPrefix = "up";

        /// <summary>下射的姿势前缀。来源 N-2 Q9-a。</summary>
        public const string DownPrefix = "down";

        /// <summary>跳射的姿势前缀。来源 N-2 Q9-a。</summary>
        public const string JumpPrefix = "jump";

        /// <summary>左轮(种类 0)与自动(种类 1)共用的火光文件名。来源 N-2 Q9-a。</summary>
        public const string PistolFile = "pistol";

        /// <summary>火枪(种类 2)的火光文件名。来源 N-2 Q9-a。</summary>
        public const string MusketFile = "musket";

        /// <summary>手炮(种类 3)的火光文件名。来源 N-2 Q9-a。</summary>
        public const string HandCannonFile = "handcannon";

        /// <summary>弩(种类 4)的火光文件名。来源 N-2 Q9-a。</summary>
        public const string BowgunFile = "bowgun";

        /// <summary>动画文件的扩展名。</summary>
        public const string AnimationExtension = ".ani";

        /// <summary>小烟的文件名前缀(后面接 1 / 2 / 3:上 / 下 / 跳)。来源 N-2 Q9-b。</summary>
        public const string SmallSmokePrefix = "musketdustsmall";

        /// <summary>大烟的文件名。来源 N-2 Q9-b。</summary>
        public const string LargeSmokeFile = "musketdustlarge";

        /// <summary>有火光的最大种类号(0 到 4,五把枪)。种类不在其中:没有火光,也没有附加特效(静默)。</summary>
        public const int MaxSubType = 4;

        /// <summary>有烟尘附加特效的种类:火枪。来源 N-2 Q9-b。</summary>
        public const int MusketSubType = 2;

        // ---- 火光位置表(来源 N-1 Q3-a:客户端 .rdata 常量表,地面 0x00bf4850、跳射 0x00bf48e0;行 = 枪种 0 到 4;每行 (前向 bx, 深度 by, 高度 bz),by 全是 0)

        /// <summary>地面、男性、上射的火光位置(按枪种 0 到 4 的五行)。来源 N-1 Q3-a。</summary>
        private static readonly int[,] GroundMaleUp = { { 86, 0, 117 }, { 87, 0, 121 }, { 108, 0, 122 }, { 100, 0, 109 }, { 75, 0, 114 } };

        /// <summary>地面、男性、下射的火光位置。来源 N-1 Q3-a。</summary>
        private static readonly int[,] GroundMaleDown = { { 80, 0, 76 }, { 80, 0, 79 }, { 97, 0, 66 }, { 92, 0, 70 }, { 80, 0, 76 } };

        /// <summary>地面、女性、上射的火光位置。来源 N-1 Q3-a。</summary>
        private static readonly int[,] GroundFemaleUp = { { 84, 0, 102 }, { 85, 0, 106 }, { 106, 0, 107 }, { 98, 0, 94 }, { 73, 0, 99 } };

        /// <summary>地面、女性、下射的火光位置。来源 N-1 Q3-a。</summary>
        private static readonly int[,] GroundFemaleDown = { { 75, 0, 72 }, { 77, 0, 68 }, { 94, 0, 55 }, { 89, 0, 59 }, { 77, 0, 65 } };

        /// <summary>跳射、男性的火光位置(与姿势无关,按枪种)。来源 N-1 Q3-a。</summary>
        private static readonly int[,] JumpMale = { { 53, 0, 64 }, { 51, 0, 64 }, { 66, 0, 50 }, { 66, 0, 52 }, { 53, 0, 60 } };

        /// <summary>跳射、女性的火光位置。来源 N-1 Q3-a。</summary>
        private static readonly int[,] JumpFemale = { { 59, 0, 56 }, { 60, 0, 55 }, { 78, 0, 41 }, { 65, 0, 36 }, { 62, 0, 49 } };

        // ---- 火枪烟尘偏移(来源 N-2 Q9-b 火枪行:相对同一帧火光的世界坐标;(dx, dy, dz),dx 为负 = 朝身后,函数内随朝向镜像)

        /// <summary>小烟、上射:前向偏移(负为身后)。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeUpForward = -48.0;

        /// <summary>小烟、上射:高度。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeUpHeight = 5.0;

        /// <summary>小烟、下射:前向偏移。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeDownForward = -43.0;

        /// <summary>小烟、下射:高度。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeDownHeight = 37.0;

        /// <summary>小烟、跳射:前向偏移。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeJumpForward = -38.0;

        /// <summary>小烟、跳射:高度。来源 N-2 Q9-b。</summary>
        public const double SmallSmokeJumpHeight = 47.0;

        /// <summary>大烟、上射:前向偏移。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeUpForward = -99.0;

        /// <summary>大烟、上射:高度。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeUpHeight = 5.0;

        /// <summary>大烟、下射:前向偏移。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeDownForward = -83.0;

        /// <summary>大烟、下射:高度。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeDownHeight = 72.0;

        /// <summary>大烟、跳射:前向偏移。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeJumpForward = -54.0;

        /// <summary>大烟、跳射:高度。来源 N-2 Q9-b。</summary>
        public const double LargeSmokeJumpHeight = 82.0;

        /// <summary>烟尘偏移的深度(y):六个偏移的 y 全是 0。来源 N-2 Q9-b。</summary>
        public const double SmokeDepth = 0.0;

        // ---- 路径

        /// <summary>这一姿势的火光文件名前缀;姿势不在枚举内返回 null。</summary>
        public static string PosePrefix(GunnerFlashPose pose)
        {
            switch (pose)
            {
                case GunnerFlashPose.Up:
                    return UpPrefix;
                case GunnerFlashPose.Down:
                    return DownPrefix;
                case GunnerFlashPose.Jump:
                    return JumpPrefix;
                default:
                    return null;
            }
        }

        /// <summary>这一种枪(武器 [sub type])的火光文件名(不含姿势前缀与扩展名);种类不在 0 到 <see cref="MaxSubType"/> 返回 null。</summary>
        public static string GunFile(int gunSubType)
        {
            switch (gunSubType)
            {
                case 0:
                case 1:
                    return PistolFile;
                case 2:
                    return MusketFile;
                case 3:
                    return HandCannonFile;
                case 4:
                    return BowgunFile;
                default:
                    return null;
            }
        }

        /// <summary>火光动画的 PVF 路径;姿势或枪种不认识返回 null(没有火光)。</summary>
        public static string FlashPath(GunnerFlashPose pose, int gunSubType)
        {
            string prefix = PosePrefix(pose);
            string file = GunFile(gunSubType);
            return prefix == null || file == null ? null : FlashDirectory + prefix + file + AnimationExtension;
        }

        /// <summary>火枪烟尘动画的路径:<paramref name="large"/> 为真是大烟,否则是按姿势选的小烟(上 1、下 2、跳 3);姿势不在枚举内(小烟)返回 null。</summary>
        public static string SmokePath(GunnerFlashPose pose, bool large)
        {
            if (large)
            {
                return SmokeDirectory + LargeSmokeFile + AnimationExtension;
            }
            switch (pose)
            {
                case GunnerFlashPose.Up:
                    return SmokeDirectory + SmallSmokePrefix + "1" + AnimationExtension;
                case GunnerFlashPose.Down:
                    return SmokeDirectory + SmallSmokePrefix + "2" + AnimationExtension;
                case GunnerFlashPose.Jump:
                    return SmokeDirectory + SmallSmokePrefix + "3" + AnimationExtension;
                default:
                    return null;
            }
        }

        /// <summary>这一种枪放不放烟尘附加特效(只有火枪)。</summary>
        public static bool HasSmoke(int gunSubType)
        {
            return gunSubType == MusketSubType;
        }

        // ---- 位置

        /// <summary>
        /// 地面火光相对主角位置的偏移:取"火光位置表"的(性别 × 上/下 × 枪种)那一行,终结弹再加一份与出生点相同的 (bx, bz) 附加偏移(<see cref="GunnerGroundShot"/> 的 *Finisher* 常量)。
        /// <paramref name="dx"/> 面朝右为正、面朝左取负(镜像),<paramref name="dy"/> 是深度,<paramref name="dz"/> 是高度。枪种不在 0 到 <see cref="MaxSubType"/> 返回 false(没有火光)。
        /// </summary>
        public static bool GroundFlashOffset(bool female, bool down, int gunSubType, bool finisher, bool facingLeft, out double dx, out double dy, out double dz)
        {
            dx = 0.0;
            dy = 0.0;
            dz = 0.0;
            if (gunSubType < 0 || gunSubType > MaxSubType)
            {
                return false;
            }
            int[,] table = female ? (down ? GroundFemaleDown : GroundFemaleUp) : (down ? GroundMaleDown : GroundMaleUp);
            double forward = table[gunSubType, 0];
            double height = table[gunSubType, 2];
            dy = table[gunSubType, 1];
            if (finisher)
            {
                double addForward;
                double addHeight;
                if (female)
                {
                    addForward = down ? GunnerGroundShot.FemaleDownFinisherForward : GunnerGroundShot.FemaleUpFinisherForward;
                    addHeight = down ? GunnerGroundShot.FemaleDownFinisherHeight : GunnerGroundShot.FemaleUpFinisherHeight;
                }
                else
                {
                    addForward = down ? GunnerGroundShot.MaleDownFinisherForward : GunnerGroundShot.MaleUpFinisherForward;
                    addHeight = down ? GunnerGroundShot.MaleDownFinisherHeight : GunnerGroundShot.MaleUpFinisherHeight;
                }
                forward += addForward;
                height += addHeight;
            }
            dx = facingLeft ? -forward : forward;
            dz = height;
            return true;
        }

        /// <summary>
        /// 跳射火光相对主角位置的偏移:取"跳射火光位置表"的(性别 × 枪种)那一行,相位 1(右手,<paramref name="rightHand"/>)再加一份与出生点相同的 (bx, bz) 附加偏移
        /// (<see cref="GunnerJumpShot"/> 的 *Phase1* 常量);男性两手的深度与高度错开不加。枪种不认识返回 false。
        /// </summary>
        public static bool AirFlashOffset(bool female, int gunSubType, bool rightHand, bool facingLeft, out double dx, out double dy, out double dz)
        {
            dx = 0.0;
            dy = 0.0;
            dz = 0.0;
            if (gunSubType < 0 || gunSubType > MaxSubType)
            {
                return false;
            }
            int[,] table = female ? JumpFemale : JumpMale;
            double forward = table[gunSubType, 0];
            double height = table[gunSubType, 2];
            dy = table[gunSubType, 1];
            if (rightHand)
            {
                forward += female ? GunnerJumpShot.FemalePhase1Forward : GunnerJumpShot.MalePhase1Forward;
                height += female ? GunnerJumpShot.FemalePhase1Height : GunnerJumpShot.MalePhase1Height;
            }
            dx = facingLeft ? -forward : forward;
            dz = height;
            return true;
        }

        /// <summary>
        /// 火枪烟尘相对"同一帧火光的世界坐标"的偏移(<paramref name="large"/> 为真是大烟,否则是小烟);前向偏移是负数(朝身后),面朝左时镜像取反。姿势不在枚举内返回 false。
        /// </summary>
        public static bool SmokeOffset(GunnerFlashPose pose, bool large, bool facingLeft, out double dx, out double dy, out double dz)
        {
            dx = 0.0;
            dy = SmokeDepth;
            dz = 0.0;
            double forward;
            switch (pose)
            {
                case GunnerFlashPose.Up:
                    forward = large ? LargeSmokeUpForward : SmallSmokeUpForward;
                    dz = large ? LargeSmokeUpHeight : SmallSmokeUpHeight;
                    break;
                case GunnerFlashPose.Down:
                    forward = large ? LargeSmokeDownForward : SmallSmokeDownForward;
                    dz = large ? LargeSmokeDownHeight : SmallSmokeDownHeight;
                    break;
                case GunnerFlashPose.Jump:
                    forward = large ? LargeSmokeJumpForward : SmallSmokeJumpForward;
                    dz = large ? LargeSmokeJumpHeight : SmallSmokeJumpHeight;
                    break;
                default:
                    return false;
            }
            dx = facingLeft ? -forward : forward;
            return true;
        }
    }
}
