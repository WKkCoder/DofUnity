using System.Collections.Generic;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client
{
    /// <summary>
    /// 联网退出收尾期间(<see cref="OnlineQuitCoordinator.Active"/>)叠在画面上的"正在退出…"提示条:水平居中、顶边 <see cref="Y"/>,
    /// 等待语气(左边转圈,每 80 毫秒走一格,<paramref name="timeMs"/> 决定转到哪一格)。借用联网外壳的提示条画法,不新增素材路径。
    /// <para>
    /// 位置与别的叠层错开:联网副本的"正在放弃副本并返回城镇…"提示在 y=48(城镇里 y=88),联网城镇的提示也在 y=48,
    /// 本条底边 y=40,压不到它们(退出时它们照常显示在下面)。纯逻辑,不碰引擎,所以能在没有 Unity 的测试里核对。
    /// </para>
    /// </summary>
    public static class OnlineQuitOverlay
    {
        /// <summary>提示条顶边(屏幕坐标,屏幕 800×600)。</summary>
        public const int Y = 8;

        /// <summary>提示条最宽(像素)。</summary>
        public const int MaxWidth = 360;

        /// <summary>精灵标签前缀:文字是它本身,另有 -bar、-accent、-spinner。</summary>
        public const string Tag = "onlinequit-notice";

        /// <summary>提示文字:有字体时是中文,没有字体时退回点阵字库能画的英文占位(与别的联网提示一致)。</summary>
        public static string Message(bool hasFonts)
        {
            return hasFonts ? "正在退出…" : "QUITTING...";
        }

        /// <summary>生成提示条精灵;没有美术(<paramref name="art"/> 为 null)或文字画不出来时返回 null。</summary>
        public static List<SceneSprite> Build(OverlayArt art, long timeMs)
        {
            if (art == null)
            {
                return null;
            }
            var paint = new ShellPaint(art);
            string text = Message(paint.HasFonts);
            int width = OnlineShellArt.NoticeBarWidth(paint, text, MaxWidth, icon: true);
            if (width <= 0)
            {
                return null;
            }
            var sprites = new List<SceneSprite>(4);
            int order = 0;
            int x = (OnlineShellArt.ScreenWidth - width) / 2;
            OnlineShellArt.AddNoticeBar(sprites, ref order, paint, ShellTone.Wait, text, x, Y, width, timeMs, Tag, icon: true);
            return sprites.Count == 0 ? null : sprites;
        }
    }
}
