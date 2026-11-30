using System.Collections.Generic;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>
    /// 游戏被手动暂停(空格、P、点鼠标)时叠在 800×600 画面上的一行字:有字体表时是"已暂停",没有时是英文占位 PAUSED(点阵字库,不引入新资源)。
    /// 居中、偏上,位置在联机状态条(左上)、进出副本提示条(居中,y 到 120)之下,三者不会叠在一起。
    /// 什么时候画由宿主定(暂停着、没有窗口或系统菜单开着);联网与离线都画。
    /// </summary>
    public static class PausedOverlay
    {
        public const int ScreenWidth = 800;

        /// <summary>这行字的顶边(画布 y)。联机状态条在 y = 10 起,提示条在 y = 48 到 80(城镇里 88 到 120),这里在它们之下。</summary>
        public const int Y = 150;

        /// <summary>字号(像素)。</summary>
        public const int FontPx = 28;

        /// <summary>精灵的标签(测试与调试用)。</summary>
        public const string Tag = "paused";

        /// <summary>
        /// 要不要画这一行:停着、并且没有窗口或系统菜单开着(窗口开着时游戏也是停的,但窗口自己已经说明了情况,字会压在窗口上)。
        /// </summary>
        public static bool Visible(bool paused, bool windowOpen)
        {
            return paused && !windowOpen;
        }

        /// <summary>这行字的文字:有字体表时"已暂停",没有时 PAUSED。</summary>
        public static string Text(bool hasFonts)
        {
            return hasFonts ? "已暂停" : "PAUSED";
        }

        /// <summary>造这一行字的精灵(水平居中);没有画具或画不出来时返回 null。</summary>
        public static List<SceneSprite> Build(OverlayArt art)
        {
            if (art == null)
            {
                return null;
            }
            var paint = new ShellPaint(art);
            SpriteFrame line = paint.Line(Text(paint.HasFonts), FontPx, ShellPaint.GoldPale, ShellPaint.Navy, 0, true);
            if (line == null)
            {
                return null;
            }
            var sprites = new List<SceneSprite>(1);
            sprites.Add(OverlayArt.Place(line, (ScreenWidth - line.Width) / 2, Y, 0, Tag));
            return sprites;
        }
    }
}
