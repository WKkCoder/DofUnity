using System;

namespace Dnf.Play
{
    /// <summary>800×600 逻辑屏放进窗口(或安全区)时的放大方式。</summary>
    public enum ScreenFitMode
    {
        /// <summary>
        /// 等比填满可用区域:倍数不必是整数,像素块大小会略有不均(精灵是点采样,不糊)。桌面默认:
        /// 整数倍常常只用到窗口的一小半(1156×904 的窗口只放 1 倍,800×600 的画面只占窗口面积的 46%),玩起来"太小"。
        /// </summary>
        Fit = 0,

        /// <summary>只取整数倍(窗口不到逻辑屏大小时仍按比例缩小),像素与原版一一对应,四周留黑边;对拍与截图用,启动参数 <c>-dnfscale int</c>。</summary>
        Integer = 1,
    }

    /// <summary>逻辑屏在窗口里的摆放:视口左下角(Unity 相机 <c>pixelRect</c> 的原点,单位像素)、宽高与放大倍数。</summary>
    public readonly struct ScreenPlacement
    {
        public ScreenPlacement(float x, float y, float width, float height, float scale)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Scale = scale;
        }

        public float X { get; }

        public float Y { get; }

        public float Width { get; }

        public float Height { get; }

        /// <summary>逻辑像素到屏幕像素的倍数;可用区域没有面积时为 0。</summary>
        public float Scale { get; }
    }

    /// <summary>
    /// 逻辑屏的放大与摆放:纯函数,宿主每帧用它定舞台相机的视口,鼠标换算读的是同一个视口,所以画面与点击永远对得上。
    /// 摆法:等比放大后在可用区域里居中,起点向下取整到整像素(与此前宿主里内联的写法逐值相同)。
    /// </summary>
    public static class ScreenFit
    {
        /// <summary>
        /// 在可用区域 (<paramref name="regionX"/>, <paramref name="regionY"/>, <paramref name="regionWidth"/> × <paramref name="regionHeight"/>)
        /// 里摆一块 <paramref name="logicalWidth"/>×<paramref name="logicalHeight"/> 的逻辑屏。
        /// 区域没有面积(宽或高不是正数,含 NaN)时返回大小为 0 的摆放、起点取区域起点。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">逻辑屏的宽或高不是正数。</exception>
        public static ScreenPlacement Place(float regionX, float regionY, float regionWidth, float regionHeight,
            int logicalWidth, int logicalHeight, ScreenFitMode mode)
        {
            if (logicalWidth <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalWidth), "逻辑屏宽必须为正");
            }
            if (logicalHeight <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalHeight), "逻辑屏高必须为正");
            }
            if (!(regionWidth > 0f) || !(regionHeight > 0f))
            {
                return new ScreenPlacement(regionX, regionY, 0f, 0f, 0f);
            }
            float scale = Math.Min(regionWidth / logicalWidth, regionHeight / logicalHeight);
            if (mode == ScreenFitMode.Integer && scale >= 1f)
            {
                scale = (float)Math.Floor(scale);
            }
            float width = logicalWidth * scale;
            float height = logicalHeight * scale;
            float x = (float)Math.Floor(regionX + (regionWidth - width) * 0.5f);
            float y = (float)Math.Floor(regionY + (regionHeight - height) * 0.5f);
            return new ScreenPlacement(x, y, width, height, scale);
        }

        /// <summary>
        /// 解析启动参数 <c>-dnfscale</c> 的值:<c>fit</c> 与 <c>int</c>、<c>integer</c>(不分大小写、不带空白)。别的写法不认,返回 false 且 <paramref name="mode"/> 为默认的 <see cref="ScreenFitMode.Fit"/>。
        /// </summary>
        public static bool TryParseMode(string text, out ScreenFitMode mode)
        {
            mode = ScreenFitMode.Fit;
            if (text == null)
            {
                return false;
            }
            if (string.Equals(text, "fit", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (string.Equals(text, "int", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "integer", StringComparison.OrdinalIgnoreCase))
            {
                mode = ScreenFitMode.Integer;
                return true;
            }
            return false;
        }
    }
}
