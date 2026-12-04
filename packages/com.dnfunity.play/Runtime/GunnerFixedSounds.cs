using Dnf.Render;

// 本项目自己的设计(M3b-1,神枪手线):枪械固定标签声的"标签表"——整个项目只有这一个文件认识这些标签字符串(Render 的主角只给枚举 GunnerFixedSound)。
// 来源(私有调研 N-2 Q9-d,【观】):挥枪 GUN_DRAW1、抓枪 GUN_GRAB、起手 GUN_DRAW3、收枪 GUN_IN;标签 = 前缀 + 名字,前缀按枪的种类拼:
// 种类 0 到 3 用 GUN_,种类 4(弩)用 BOWGUN_;名字 DRAW1 / GRAB / DRAW3 / IN。标签在客户端 audio.xml 里展开(Group / Random / DELAY),经现成的 SoundCue → SoundScheduler 路径,
// 这里不新造声音通路。种类不在 0 到 4 的枪、枚举之外的值:没有标签 = 静音,不抛异常【占位:原版对别的种类拼不拼、拼成什么没读】。
namespace Dnf.Play
{
    /// <summary>枪械固定声的标签表(无状态)。</summary>
    public static class GunnerFixedSounds
    {
        /// <summary>种类 0 到 3 的标签前缀。来源 N-2 Q9-d。</summary>
        public const string GunPrefix = "GUN_";

        /// <summary>弩(种类 <see cref="BowgunSubType"/>)的标签前缀。来源 N-2 Q9-d。</summary>
        public const string BowgunPrefix = "BOWGUN_";

        /// <summary>弩的种类号(武器 [sub type])。来源 N-2 Q9-d。</summary>
        public const int BowgunSubType = 4;

        /// <summary>有固定声标签的最大种类号(0 到 4,五把枪)。更大的种类没有标签、静音。</summary>
        public const int MaxSubType = 4;

        /// <summary>挥枪的标签名(拼在前缀后)。来源 N-2 Q9-d。</summary>
        public const string SwingName = "DRAW1";

        /// <summary>抓枪的标签名。来源 N-2 Q9-d。</summary>
        public const string GrabName = "GRAB";

        /// <summary>起手的标签名。来源 N-2 Q9-d。</summary>
        public const string DrawName = "DRAW3";

        /// <summary>收枪的标签名。来源 N-2 Q9-d。</summary>
        public const string HolsterName = "IN";

        /// <summary>
        /// 这一种固定声在这把枪(武器 [sub type])上的标签(= 前缀 + 名字);种类不在 0 到 <see cref="MaxSubType"/> 或枚举之外返回 null(静音)。
        /// </summary>
        public static string Tag(int gunSubType, GunnerFixedSound sound)
        {
            if (gunSubType < 0 || gunSubType > MaxSubType)
            {
                return null;
            }
            string name;
            switch (sound)
            {
                case GunnerFixedSound.Swing:
                    name = SwingName;
                    break;
                case GunnerFixedSound.Grab:
                    name = GrabName;
                    break;
                case GunnerFixedSound.Draw:
                    name = DrawName;
                    break;
                case GunnerFixedSound.Holster:
                    name = HolsterName;
                    break;
                default:
                    return null;
            }
            return (gunSubType == BowgunSubType ? BowgunPrefix : GunPrefix) + name;
        }

        /// <summary>这一种固定声属于地面开枪链(挥枪、抓枪)还是空中开枪序列(起手、收枪):决定取哪一轮的枪行。</summary>
        public static bool IsGround(GunnerFixedSound sound)
        {
            return sound == GunnerFixedSound.Swing || sound == GunnerFixedSound.Grab;
        }
    }
}
