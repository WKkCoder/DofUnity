using System.Collections.Generic;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>
    /// 联网副本里的一条常驻提示(T-E):非鬼剑士的主角在副本里仍按鬼剑士战斗(外观、技能、普攻都是鬼剑士的),界面左上角明说"战斗暂按鬼剑士",
    /// 免得玩家以为战斗是自己职业的。鬼剑士(<see cref="OnlineHeroProfile.CombatSupported"/>)与没有档案时不画,返回 null。
    /// 借用 <see cref="OnlineShellArt"/> 的提示条,零新素材;位置与城镇里的状态条同一个角(那条只在城镇阶段画,两条不会同时出现)。
    /// </summary>
    public static class OnlineCombatNotice
    {
        public const int MaxWidth = 360;
        public const int NoticeX = OnlineTownOverlay.BadgeX;
        public const int NoticeY = OnlineTownOverlay.BadgeY;

        /// <summary>提示文字:有字体是"战斗暂按鬼剑士",没有字体是英文短句。</summary>
        public static string Text(bool hasFonts)
        {
            return hasFonts ? "战斗暂按鬼剑士" : "COMBAT AS SWORDMAN FOR NOW";
        }

        /// <summary>生成提示条的精灵;不需要提示(鬼剑士、没有档案、没有素材)返回 null。</summary>
        public static List<SceneSprite> Build(OverlayArt art, OnlineHeroProfile profile, long timeMs)
        {
            if (art == null || profile == null || profile.CombatSupported)
            {
                return null;
            }
            var paint = new ShellPaint(art);
            string text = Text(art.HasFonts);
            int width = OnlineShellArt.NoticeBarWidth(paint, text, MaxWidth, icon: true);
            if (width <= 0)
            {
                return null;
            }
            var sprites = new List<SceneSprite>(4);
            int order = 0;
            OnlineShellArt.AddNoticeBar(sprites, ref order, paint, ShellTone.Info, text, NoticeX, NoticeY, width, timeMs, "onlinecombat-notice", icon: true);
            return sprites.Count == 0 ? null : sprites;
        }
    }
}
