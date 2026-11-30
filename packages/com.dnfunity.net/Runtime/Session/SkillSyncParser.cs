using System.Collections.Generic;
using Dnf.Net.Frame;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 进城回程里技能下行包的聚合解析器:输入解码后的帧序列,输出只读的 <see cref="SkillSyncSnapshot"/>(风格同 <see cref="ItemSyncParser"/>)。
    /// <para>
    /// 约定:只认类 0、包号 <see cref="SkillInfoParser.PacketId"/> 的帧,别的一律跳过(也不计数);读不通的 0/19 帧计入 <see cref="SkillSyncSnapshot.FramesMalformed"/>,
    /// 绝不抛异常;空引用的列表项直接忽略;同一批帧里<b>最后一个读通的</b> 0/19 为准,读不通的后到帧不冲掉先到的有效状态。
    /// 类 1 的 19 号是另一个命令空间的包,不是技能下行包,不认。
    /// </para>
    /// </summary>
    public static class SkillSyncParser
    {
        /// <summary>
        /// 解析一段帧。
        /// </summary>
        /// <param name="frames">
        /// 按到达顺序排列的解码帧;可以为 null 或空。进城时喂进来的是这一批:登录回包窗口、登录后拉角色列表的窗口、进城那一槽的选角窗口与尾窗口
        /// (没进城的槽的选角窗口、尾窗口之后才到的帧不在其中,见 <c>OnlineEntryResult.SkillSync</c>)。
        /// </param>
        /// <returns>永不为 null;没有 0/19 时是 <see cref="SkillSyncOutcome.NotReceived"/> 的空快照。</returns>
        public static SkillSyncSnapshot Parse(IReadOnlyList<DecodedFrame> frames)
        {
            SkillInfoNotice latest = null;
            int seen = 0;
            int parsed = 0;
            int malformed = 0;

            if (frames != null)
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    DecodedFrame frame = frames[i];
                    if (frame == null
                        || frame.Header.Class != PacketClass.Noti
                        || frame.Header.PacketId != SkillInfoParser.PacketId)
                    {
                        continue;
                    }

                    seen++;
                    if (SkillInfoParser.TryParse(frame.Payload, out SkillInfoNotice notice, out _))
                    {
                        latest = notice;
                        parsed++;
                    }
                    else
                    {
                        malformed++;
                    }
                }
            }

            return new SkillSyncSnapshot(latest, seen, parsed, malformed);
        }
    }
}
