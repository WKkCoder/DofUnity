using System;
using System.Collections.Generic;
using Dnf.Render;

// 神枪手线 M4X:副本里的"增益图标栏"(宿主界面,第一版)的画法。数据在 BuffBarModel;这里只管把一排格子摆成精灵。
// 版式(位置、格子大小、间距、占位方块的颜色、小字)全是本工程自己的设计,没有与原版界面对照过。
namespace Dnf.Play
{
    public sealed partial class HudArt
    {
        // ----- 增益图标栏:屏幕左上角一排 28×28 的格子,从左往右排
        /// <summary>第一格的左上角。取在左上角的空地:血条之类的战斗界面都不在这里(怪物血条窗在 y = 100 起,任务提示 y = 92 起,联网提示在 y = 48 附近居中),这一排只占 y = 8 到 36。</summary>
        public const int BuffBarX = 6;

        public const int BuffBarY = 8;

        /// <summary>格距(格宽 28 加 4 像素的空隙)。</summary>
        public const int BuffCellPitch = SkillIconSize + 4;

        /// <summary>
        /// 最多画几格(多的不画,按 <see cref="BuffBarModel"/> 的次序取前面的)。主角身上同时最多一个持有物加几条限时增益,远不到这个数;留着是不让这一排伸到屏幕中间去。
        /// </summary>
        public const int BuffBarMaxCells = 9;

        /// <summary>占位方块(缺图标时代替图标):28×28,边框不透明、内部半透明,深灰底。匿名号小字用浅灰加黑边。</summary>
        public const uint BuffPlaceholderBorderRgb = 0x909090u;

        public const uint BuffPlaceholderFillRgb = 0x303030u;
        public const int BuffPlaceholderFillAlpha = 0xC0;
        public const uint BuffPlaceholderTextRgb = 0xE0E0E0u;
        public const uint BuffPlaceholderTextOutlineRgb = 0x000000u;

        private SpriteFrame _buffPlaceholder;

        /// <summary>第 <paramref name="index"/> 格(从 0 数)的左上角 x。</summary>
        public static int BuffCellX(int index)
        {
            return BuffBarX + BuffCellPitch * index;
        }

        /// <summary>
        /// 把增益图标栏按从左到右的顺序加进 <paramref name="into"/>(<paramref name="order"/> 一路递增);<paramref name="entries"/> 为 null 或空什么也不加。
        /// 每格依次是:背景(同扩展技能栏的背景,<c>hud-buff-slot</c>)→ 图标(取技能栏同一条图标管线 <c>IconFrame</c>,<c>hud-buff-icon</c>);
        /// 图标取不到(没有 [icon]、图包里没有那一帧)就改画占位方块(<c>hud-buff-placeholder</c>)与居中的匿名号小字(<c>hud-buff-label</c>,没有匿名号或字库里没有的字就不画字)→
        /// 弹药制的剩余发数(右上角白字黑边,位置同物品槽的件数,<c>hud-buff-count</c>;淡出窗口里画 0)→ 剩余比例的遮罩(<c>hud-buff-shade</c>):
        /// 盖住图标上面的 (1 − 比例) 部分,亮着的部分从底下往上占比例那么高(行数同冷却遮罩的取整,<see cref="CooldownRows"/>;比例 1 不盖、比例 0 盖满)。
        /// 弹药制没打光时比例是 1,所以只有发数没有遮罩。
        /// </summary>
        public void BuildBuffBar(List<SceneSprite> into, ref int order, IReadOnlyList<BuffBarEntry> entries)
        {
            if (entries == null)
            {
                return;
            }
            int cells = Math.Min(entries.Count, BuffBarMaxCells);
            for (int i = 0; i < cells; i++)
            {
                AddBuffCell(into, ref order, entries[i], BuffCellX(i), BuffBarY);
            }
        }

        private void AddBuffCell(List<SceneSprite> into, ref int order, BuffBarEntry entry, int x, int y)
        {
            SpriteFrame backdrop = Frame(ExtensionSlotImage, ExtensionSlotFrame) ?? ExtensionBackdrop();
            into.Add(OverlayArt.Place(backdrop, x + backdrop.OffsetX, y + backdrop.OffsetY, order++, "hud-buff-slot"));
            if (IconFrame(entry.IconImage, entry.IconFrame) is SpriteFrame icon && icon.Width > 0 && icon.Height > 0)
            {
                PlaceFrom(into, ref order, icon, icon, x, y, "hud-buff-icon");
            }
            else
            {
                AddBuffPlaceholder(into, ref order, entry.Label, x, y);
            }
            if (entry.Kind == BuffBarKind.Ammo)
            {
                SpriteFrame count = LabelText(entry.Shots.ToString(System.Globalization.CultureInfo.InvariantCulture), "c:", CountRgb, CountOutlineRgb);
                into.Add(OverlayArt.Place(count, x + LabelNumberRight + 2 - count.Width, y + ItemCountTop, order++, "hud-buff-count"));
            }
            AddCooldownShade(into, ref order, 1.0 - entry.Fraction, x, y, "hud-buff-shade");
        }

        private void AddBuffPlaceholder(List<SceneSprite> into, ref int order, string label, int x, int y)
        {
            into.Add(OverlayArt.Place(BuffPlaceholder(), x, y, order++, "hud-buff-placeholder"));
            SpriteFrame text = LabelText(label ?? "", "p:", BuffPlaceholderTextRgb, BuffPlaceholderTextOutlineRgb);
            if (text.Width > 2)
            {
                into.Add(OverlayArt.Place(text, x + (SkillIconSize - text.Width) / 2, y + (SkillIconSize - text.Height) / 2, order++, "hud-buff-label"));
            }
        }

        /// <summary>占位方块:同一个 <see cref="HudArt"/> 里总是同一个对象(GPU 端按帧对象缓存贴图)。</summary>
        private SpriteFrame BuffPlaceholder()
        {
            if (_buffPlaceholder != null)
            {
                return _buffPlaceholder;
            }
            const int n = SkillIconSize;
            var rgba = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    bool border = x == 0 || y == 0 || x == n - 1 || y == n - 1;
                    uint rgb = border ? BuffPlaceholderBorderRgb : BuffPlaceholderFillRgb;
                    int o = (y * n + x) * 4;
                    rgba[o] = (byte)((rgb >> 16) & 0xFF);
                    rgba[o + 1] = (byte)((rgb >> 8) & 0xFF);
                    rgba[o + 2] = (byte)(rgb & 0xFF);
                    rgba[o + 3] = border ? (byte)255 : (byte)BuffPlaceholderFillAlpha;
                }
            }
            _buffPlaceholder = new SpriteFrame(n, n, 0, 0, n, n, rgba);
            return _buffPlaceholder;
        }
    }
}
