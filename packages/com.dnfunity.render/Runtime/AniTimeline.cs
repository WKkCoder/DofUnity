using System;
using Dnf.Data;

namespace Dnf.Render
{
    /// <summary>某一时刻 .ani 的播放状态:正在显示的帧、插值目标帧,以及当前帧内已经过去的比例。</summary>
    public readonly struct AniSample
    {
        /// <summary>正在显示的帧号;动画没有帧时为 -1。</summary>
        public int Frame { get; }

        /// <summary>插值的目标帧(下一帧);当前帧不插值时等于 <see cref="Frame"/>。</summary>
        public int NextFrame { get; }

        /// <summary>当前帧内已经过去的比例,0 到 1;时长为 0 的帧、停在末尾的动画为 0。</summary>
        public double Progress { get; }

        /// <summary>当前帧带"与下一帧插值"开关并且存在下一帧(证据 E-030,只核对过染色 alpha)。</summary>
        public bool Interpolates { get; }

        public AniSample(int frame, int nextFrame, double progress, bool interpolates)
        {
            Frame = frame;
            NextFrame = nextFrame;
            Progress = progress;
            Interpolates = interpolates;
        }
    }

    /// <summary>
    /// 把时间映射到 .ani 的帧号。每一帧的时长取帧属性 12(毫秒,已核对);没有该属性的帧时长为 0。
    /// 循环与否看全局属性 0(<see cref="AniFile.Loops"/>,推断,证据 E-025)。
    /// 不循环的动画停在最后一帧;循环但总时长为 0 的动画停在第 0 帧。
    /// 带"与下一帧插值"开关的帧(帧属性 10,推断,证据 E-030)在 <see cref="Sample"/> 里给出插值目标与进度。
    /// </summary>
    public sealed class AniTimeline
    {
        private readonly AniFile _ani;
        private readonly long[] _starts;
        private readonly long[] _ends;

        public int FrameCount { get; }
        public long TotalMilliseconds { get; }
        public bool Loops { get; }

        public AniTimeline(AniFile ani) : this(ani, -1)
        {
        }

        /// <summary>
        /// 与 <see cref="AniTimeline(AniFile)"/> 相同,只是第 0 帧的时长换成 <paramref name="firstFrameDelayMs"/>(毫秒,小于 0 不换)。
        /// 波系技能的施法动作第 0 帧写着一个很长的停留(约 10 秒),它是"蓄力"的占位:代码按施法时间算出真正要停多久再放行(证据 E-135,静态读码);
        /// 这里把那个停留换成算出来的值,后面的帧时长不动。
        /// </summary>
        public AniTimeline(AniFile ani, int firstFrameDelayMs)
        {
            if (ani == null)
            {
                throw new ArgumentNullException(nameof(ani));
            }
            _ani = ani;
            FrameCount = ani.Frames.Length;
            _starts = new long[FrameCount];
            _ends = new long[FrameCount];
            long t = 0;
            for (int i = 0; i < FrameCount; i++)
            {
                _starts[i] = t;
                if (i == 0 && firstFrameDelayMs >= 0)
                {
                    t += firstFrameDelayMs;
                }
                else if (ani.Frames[i].TryGetDelayMs(out int ms) && ms > 0)
                {
                    t += ms;
                }
                _ends[i] = t;
            }
            TotalMilliseconds = t;
            Loops = ani.Loops;
        }

        /// <summary>
        /// 与 <see cref="AniTimeline(AniFile)"/> 相同,只是延时不短于 <paramref name="holdThresholdMs"/> 的帧("定住帧")一律按 <paramref name="holdReleaseMs"/> 毫秒算(神枪手线 G-1,见 <see cref="HoldFramePolicy"/>)。
        /// 枪手的普攻动画最后一帧写着约 10 秒的停留(占位,由游戏逻辑决定何时放行),不换的话一击的时长就是 10 秒多;换了之后总时长、取帧与攻击框所在的帧都跟着这个时间轴走。
        /// 延时没写或不是正数的帧时长仍是 0。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">阈值不是正数,或放行毫秒数为负。</exception>
        public AniTimeline(AniFile ani, int holdThresholdMs, int holdReleaseMs)
        {
            if (ani == null)
            {
                throw new ArgumentNullException(nameof(ani));
            }
            if (holdThresholdMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(holdThresholdMs), holdThresholdMs, "定住帧的阈值必须是正数");
            }
            if (holdReleaseMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(holdReleaseMs), holdReleaseMs, "定住帧的放行毫秒数不得为负");
            }
            _ani = ani;
            FrameCount = ani.Frames.Length;
            _starts = new long[FrameCount];
            _ends = new long[FrameCount];
            long t = 0;
            for (int i = 0; i < FrameCount; i++)
            {
                _starts[i] = t;
                if (ani.Frames[i].TryGetDelayMs(out int ms) && ms > 0)
                {
                    t += ms >= holdThresholdMs ? holdReleaseMs : ms;
                }
                _ends[i] = t;
            }
            TotalMilliseconds = t;
            Loops = ani.Loops;
        }

        /// <summary>第 <paramref name="frame"/> 帧自己的时长(毫秒);帧号越界或没有时长属性为 0。</summary>
        public long FrameLengthMs(int frame)
        {
            return (uint)frame < (uint)FrameCount ? _ends[frame] - _starts[frame] : 0;
        }

        /// <summary>第 <paramref name="frame"/> 帧的起始时刻(毫秒,从动画开始算);帧号越界时夹在 [0, 最后一帧]。</summary>
        public long StartMs(int frame)
        {
            if (FrameCount == 0)
            {
                return 0;
            }
            return _starts[frame < 0 ? 0 : (frame >= FrameCount ? FrameCount - 1 : frame)];
        }

        /// <summary>时刻 <paramref name="ms"/>(从动画开始算)正在显示的帧号;没有帧时返回 -1。</summary>
        public int FrameAt(long ms)
        {
            return Sample(ms).Frame;
        }

        /// <summary>
        /// 时刻 <paramref name="ms"/> 的播放状态。帧号的选法与 <see cref="FrameAt"/> 相同(它就是调用这里);
        /// 插值信息只在帧带插值开关、且有下一帧时才有意义。
        /// </summary>
        public AniSample Sample(long ms)
        {
            if (FrameCount == 0)
            {
                return new AniSample(-1, -1, 0, false);
            }
            if (ms < 0)
            {
                ms = 0;
            }
            if (TotalMilliseconds == 0)
            {
                // 没有任何延时:时间推不动它,固定显示第 0 帧
                return new AniSample(0, 0, 0, false);
            }
            if (Loops)
            {
                ms %= TotalMilliseconds;
            }
            else if (ms >= TotalMilliseconds)
            {
                return new AniSample(FrameCount - 1, FrameCount - 1, 0, false);
            }
            // 第一个"结束时刻 > ms"的帧;时长为 0 的帧不会被选中
            int frame = FrameCount - 1;
            for (int i = 0; i < FrameCount; i++)
            {
                if (ms < _ends[i])
                {
                    frame = i;
                    break;
                }
            }
            long length = _ends[frame] - _starts[frame];
            double progress = length > 0 ? (double)(ms - _starts[frame]) / length : 0.0;
            int next = frame + 1 < FrameCount ? frame + 1 : frame;
            bool interpolates = next != frame && _ani.Frames[frame].InterpolatesToNext;
            return new AniSample(frame, interpolates ? next : frame, progress, interpolates);
        }

        /// <summary>
        /// 时刻 <paramref name="ms"/> 的染色 alpha(0 到 255,四舍五入)。当前帧带插值开关时,在当前帧与下一帧的染色 alpha 之间线性插值,
        /// 否则就是当前帧的染色 alpha(没有染色属性按 255)。线性插值已用城镇的三个光效层核对(证据 E-030)。
        /// </summary>
        public int TintAlphaAt(long ms)
        {
            AniSample s = Sample(ms);
            if (s.Frame < 0)
            {
                return 255;
            }
            int a0 = _ani.Frames[s.Frame].TintAlpha;
            if (!s.Interpolates)
            {
                return a0;
            }
            int a1 = _ani.Frames[s.NextFrame].TintAlpha;
            return (int)Math.Round(a0 + (a1 - a0) * s.Progress, MidpointRounding.AwayFromZero);
        }
    }
}
