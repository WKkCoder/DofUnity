using System.Globalization;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 客户端内部键码 id(0/452 快捷键表里的值)与键的对应,纯函数。键码 id <b>不是 Windows 虚拟键码</b>,是客户端自己的键编号。
    /// <para>
    /// 对应关系(T-D 报告 §3.3 / §4.5,由样本整表对默认键反推:57 个有默认键的功能号 57/57 一致、无冲突【读码 + 抓帧 + 数据】):
    /// 方向键 0 = ←、1 = →、2 = ↑、3 = ↓;Shift 8、空格 13、Esc 26、<c>;</c> 27、<c>.</c> 28、Tab 31;
    /// 数字 <c>0..9</c> = 45..54(<c>1..6</c> = 46..51 来自样本,<c>0</c> 与 <c>7..9</c> 按字模宽度推);
    /// 字母 <c>A..Z</c> = 55..80(= VK − 10);<c>F1..F12</c> = 81..92(= VK − 31);<c>[</c> 104、<c>]</c> 105、<c>'</c> 106;Scroll Lock 108。
    /// </para>
    /// <para>
    /// <b>只有 id &lt; 0x6B 才有标签图</b>(<c>Interface/keyshortcut.img</c>,110 帧,帧号 = 键码 id):所以 <see cref="LabelOf"/> 对 0x6B 及以上一律返回 null,
    /// 其中 0x6C(Scroll Lock)是合法键码 id、只是没有标签图;0x86(未绑定)与 0x5E(空)也不是键。表里没核到的 id 同样返回 null,不猜。
    /// 返回的是 ASCII 文本标签(方向键写 <c>Left</c> 等,不是箭头字符),供日志与没有标签图时的兜底显示;原版画面用的是同号的标签图帧。
    /// </para>
    /// </summary>
    public static class HotkeyKeyId
    {
        /// <summary>← 的键码 id。</summary>
        public const int Left = 0;

        /// <summary>→ 的键码 id。</summary>
        public const int Right = 1;

        /// <summary>↑ 的键码 id。</summary>
        public const int Up = 2;

        /// <summary>↓ 的键码 id。</summary>
        public const int Down = 3;

        /// <summary>Shift 的键码 id。</summary>
        public const int Shift = 8;

        /// <summary>空格的键码 id。</summary>
        public const int Space = 13;

        /// <summary>Esc 的键码 id。</summary>
        public const int Escape = 26;

        /// <summary><c>;</c> 的键码 id。</summary>
        public const int Semicolon = 27;

        /// <summary><c>.</c> 的键码 id。</summary>
        public const int Period = 28;

        /// <summary>Tab 的键码 id。</summary>
        public const int Tab = 31;

        /// <summary>数字 <c>0</c> 的键码 id;<c>0..9</c> 连续,共 10 个。</summary>
        public const int Digit0 = 45;

        /// <summary>字母 <c>A</c> 的键码 id;<c>A..Z</c> 连续,共 26 个(= VK − 10)。</summary>
        public const int LetterA = 55;

        /// <summary><c>F1</c> 的键码 id;<c>F1..F12</c> 连续,共 12 个(= VK − 31)。</summary>
        public const int F1 = 81;

        /// <summary><c>[</c> 的键码 id。</summary>
        public const int LeftBracket = 104;

        /// <summary><c>]</c> 的键码 id。</summary>
        public const int RightBracket = 105;

        /// <summary><c>'</c> 的键码 id。</summary>
        public const int Apostrophe = 106;

        /// <summary>Scroll Lock 的键码 id(合法键码,但没有标签图)。</summary>
        public const int ScrollLock = 108;

        /// <summary>有标签图的键码 id 上界(不含):不小于它的 id 没有标签图。</summary>
        public const int LabelFrameLimit = 0x6B;

        /// <summary>
        /// 键码 id 对应的文本标签:字母 <c>A..Z</c>、数字 <c>0..9</c>、<c>F1..F12</c>、<c>Left</c>/<c>Right</c>/<c>Up</c>/<c>Down</c>、
        /// <c>Shift</c>、<c>Space</c>、<c>Esc</c>、<c>Tab</c>、<c>;</c>、<c>.</c>、<c>[</c>、<c>]</c>、<c>'</c>。
        /// 没有标签图的 id(≥ 0x6B,含 Scroll Lock 与 0x86)、负数、表里没核到的 id 都返回 null。
        /// </summary>
        public static string LabelOf(int keyId)
        {
            if (keyId < 0 || keyId >= LabelFrameLimit)
            {
                return null;
            }

            switch (keyId)
            {
                case Left:
                    return "Left";
                case Right:
                    return "Right";
                case Up:
                    return "Up";
                case Down:
                    return "Down";
                case Shift:
                    return "Shift";
                case Space:
                    return "Space";
                case Escape:
                    return "Esc";
                case Semicolon:
                    return ";";
                case Period:
                    return ".";
                case Tab:
                    return "Tab";
                case LeftBracket:
                    return "[";
                case RightBracket:
                    return "]";
                case Apostrophe:
                    return "'";
            }

            if (keyId >= Digit0 && keyId < Digit0 + 10)
            {
                return ((char)('0' + (keyId - Digit0))).ToString();
            }
            if (keyId >= LetterA && keyId < LetterA + 26)
            {
                return ((char)('A' + (keyId - LetterA))).ToString();
            }
            if (keyId >= F1 && keyId < F1 + 12)
            {
                return "F" + (keyId - F1 + 1).ToString(CultureInfo.InvariantCulture);
            }
            return null;
        }
    }
}
