namespace Dnf.Net.Session
{
    /// <summary>进城回程里技能下行包(类 0、包号 19)的收取结局;区分"没收到"与"收到了但读不通"。</summary>
    public enum SkillSyncOutcome
    {
        /// <summary>进城回程的帧里一个 0/19 也没有(窗口没收到:晚到、被信封吞了、服务端没发都会是这样,从这里分不出来)。</summary>
        NotReceived = 0,

        /// <summary>至少有一个 0/19 读通了;<see cref="SkillSyncSnapshot.Notice"/> 是最后一个读通的。</summary>
        Parsed = 1,

        /// <summary>收到了 0/19,但每一个都读不通(<see cref="SkillSyncSnapshot.Notice"/> 为 null)。</summary>
        ParseFailed = 2,
    }

    /// <summary>
    /// 进城回程里技能下行包(类 0、包号 19)的只读快照,由 <see cref="SkillSyncParser.Parse"/> 从一串解码帧里归约出来。不可变;构造入口只给 <see cref="SkillSyncParser"/>。
    /// <para>
    /// 归约规则:同一批帧里<b>最后一个读通的</b> 0/19 为准(后到的整份覆盖先到的,0/19 是整份状态);读不通的帧只计数,不冲掉之前已读通的状态。
    /// 本类里的三个帧计数只数类 0、包号 19 的帧,与 <see cref="ItemSyncSnapshot.FramesSeen"/>(喂进去的全部帧)不是一回事。
    /// </para>
    /// <para>
    /// 用哪一块技能树:城镇与副本用 <see cref="SkillInfoNotice.Pve"/>,PvP 块只在 PvP 技能树频道使用(T-D §3.1.3)。
    /// 学 / 退 / 重置 / 换槽之后服务端怎么更新还没读通(T-D §5 U-7),所以本快照只是进城时那一份存量。
    /// </para>
    /// </summary>
    public sealed class SkillSyncSnapshot
    {
        /// <summary>什么也没收到的空快照(<see cref="Outcome"/> 为 <see cref="SkillSyncOutcome.NotReceived"/>)。</summary>
        public static readonly SkillSyncSnapshot Empty = new SkillSyncSnapshot(null, 0, 0, 0);

        internal SkillSyncSnapshot(SkillInfoNotice notice, int framesSeen, int framesParsed, int framesMalformed)
        {
            Notice = notice;
            FramesSeen = framesSeen;
            FramesParsed = framesParsed;
            FramesMalformed = framesMalformed;
        }

        /// <summary>最后一个读通的 0/19;没有为 null。</summary>
        public SkillInfoNotice Notice { get; }

        /// <summary>看到的 0/19 帧数(读通的加读不通的)。</summary>
        public int FramesSeen { get; }

        /// <summary>读通的 0/19 帧数。</summary>
        public int FramesParsed { get; }

        /// <summary>读不通的 0/19 帧数。</summary>
        public int FramesMalformed { get; }

        /// <summary>是否有读通的 0/19(<see cref="Notice"/> 非 null)。</summary>
        public bool HasNotice => Notice != null;

        /// <summary>收取结局:没收到、读通、收到但读不通。</summary>
        public SkillSyncOutcome Outcome
        {
            get
            {
                if (Notice != null)
                {
                    return SkillSyncOutcome.Parsed;
                }
                return FramesSeen > 0 ? SkillSyncOutcome.ParseFailed : SkillSyncOutcome.NotReceived;
            }
        }
    }
}
