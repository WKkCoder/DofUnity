using System;

namespace Dnf.Render
{
    /// <summary>
    /// 攻击动画里"定住帧"的放行策略(神枪手线 G-1;纯数据,Render 只认这个类型、不认职业)。
    /// 原版的攻击动画常把一帧的延时写成一个极大的数(枪手的普攻动画最后一帧约 10 秒),它是"定住"的占位:代码按游戏逻辑决定什么时候放行,
    /// 动画文件本身不说停多久。本类给出两个数——延时不短于 <see cref="ThresholdMs"/> 的帧算定住帧,放行时改按 <see cref="ReleaseMs"/> 毫秒算。
    /// <b>占位</b>:<see cref="PlaceholderReleaseMs"/> 没有原版基线(待原版录像或读原生之后校准),只是与剑魂普攻最后一帧同量级的手感值;
    /// 换成校准值时只改这一处常量。
    /// <see cref="TownHero.HoldFramePolicy"/> 为 null(缺省)是老行为:延时多长就停多长,剑魂与离线路径的时间轴一字不变。
    /// </summary>
    public sealed class HoldFramePolicy : IEquatable<HoldFramePolicy>
    {
        /// <summary>占位的放行毫秒数(与剑魂普攻动画的最后一帧同值,没有原版基线;待校准)。</summary>
        public const int PlaceholderReleaseMs = 150;

        /// <summary>占位策略:阈值取 <see cref="TownHero.HoldDelayMs"/>(与跳跃、受击、倒地识别停留帧用的同一个数),放行 <see cref="PlaceholderReleaseMs"/> 毫秒。</summary>
        public static readonly HoldFramePolicy Placeholder = new HoldFramePolicy(TownHero.HoldDelayMs, PlaceholderReleaseMs);

        /// <summary>延时不短于它(毫秒)的帧算定住帧。</summary>
        public int ThresholdMs { get; }

        /// <summary>定住帧放行时按多少毫秒算。</summary>
        public int ReleaseMs { get; }

        /// <param name="thresholdMs">阈值(毫秒,必须为正)。</param>
        /// <param name="releaseMs">放行毫秒数(不得为负)。</param>
        /// <exception cref="ArgumentOutOfRangeException">阈值不是正数,或放行毫秒数为负。</exception>
        public HoldFramePolicy(int thresholdMs, int releaseMs)
        {
            if (thresholdMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(thresholdMs), thresholdMs, "定住帧的阈值必须是正数");
            }
            if (releaseMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(releaseMs), releaseMs, "定住帧的放行毫秒数不得为负");
            }
            ThresholdMs = thresholdMs;
            ReleaseMs = releaseMs;
        }

        /// <summary>一帧原本的延时 <paramref name="delayMs"/> 套用策略之后的毫秒数:不短于阈值的换成放行毫秒数,其余原样。</summary>
        public int Apply(int delayMs)
        {
            return delayMs >= ThresholdMs ? ReleaseMs : delayMs;
        }

        public bool Equals(HoldFramePolicy other)
        {
            return other != null && ThresholdMs == other.ThresholdMs && ReleaseMs == other.ReleaseMs;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as HoldFramePolicy);
        }

        public override int GetHashCode()
        {
            return ThresholdMs * 397 ^ ReleaseMs;
        }
    }
}
