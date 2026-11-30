using System;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 探针 <c>orchestrated</c> 进城成功之后依次打印的三条脱敏计数行(纯函数,不连网):
    /// <c>PROBE_ITEMS</c>(沿用既有的 <see cref="OnlineItemSyncLog.FormatProbeLine"/>,一字不变)、<c>PROBE_SKILLS</c>、<c>PROBE_LOOK</c>;
    /// 物品快照里有被整包拒绝的帧时,再追加第四条 <c>PROBE_ITEMS_REJECT</c>(<see cref="OnlineItemSyncLog.FormatRejectLine"/>,只给被拒帧的结构信息)。
    /// 单独成函数,为的是"行的次序、PROBE_ITEMS 不变、没被拒帧时仍恰好三行、没进城就一行也不出"能不靠真服用单元测试钉住。
    /// </summary>
    public static class OnlineEntryProbeLines
    {
        /// <summary>
        /// 进城成功(<see cref="OnlineEntryResult.Entered"/>)时返回三行,次序固定:物品、技能、外观;
        /// 物品快照里有被拒帧(<see cref="ItemSyncSnapshot.RejectedFrameCount"/> 大于 0)时在最后再加第四行 <c>PROBE_ITEMS_REJECT</c>,没有被拒帧时恰好三行、与以前逐字节一致;
        /// 结果为 null 或没进城时返回空数组(不出任何行)。
        /// </summary>
        public static string[] Format(OnlineEntryResult result)
        {
            if (result == null || !result.Entered)
            {
                return Array.Empty<string>();
            }

            string items = OnlineItemSyncLog.FormatProbeLine(result.ItemSync);
            string skills = OnlineSkillSyncLog.FormatProbeLine(result.SkillSync, result.ItemSync);
            string look = OnlineLookLog.FormatProbeLine(result.ItemSync, result.Snapshot);
            if (result.ItemSync != null && result.ItemSync.RejectedFrameCount > 0)
            {
                return new[] { items, skills, look, OnlineItemSyncLog.FormatRejectLine(result.ItemSync) };
            }
            return new[] { items, skills, look };
        }
    }
}
