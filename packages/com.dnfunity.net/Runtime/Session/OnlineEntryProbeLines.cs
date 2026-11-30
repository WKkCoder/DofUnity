using System;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 探针 <c>orchestrated</c> 进城成功之后依次打印的三条脱敏计数行(纯函数,不连网):
    /// <c>PROBE_ITEMS</c>(沿用既有的 <see cref="OnlineItemSyncLog.FormatProbeLine"/>,一字不变)、<c>PROBE_SKILLS</c>、<c>PROBE_LOOK</c>。
    /// 单独成函数,为的是"三行的次序、PROBE_ITEMS 不变、没进城就一行也不出"能不靠真服用单元测试钉住。
    /// </summary>
    public static class OnlineEntryProbeLines
    {
        /// <summary>
        /// 进城成功(<see cref="OnlineEntryResult.Entered"/>)时返回三行,次序固定:物品、技能、外观;
        /// 结果为 null 或没进城时返回空数组(不出任何行)。
        /// </summary>
        public static string[] Format(OnlineEntryResult result)
        {
            if (result == null || !result.Entered)
            {
                return Array.Empty<string>();
            }
            return new[]
            {
                OnlineItemSyncLog.FormatProbeLine(result.ItemSync),
                OnlineSkillSyncLog.FormatProbeLine(result.SkillSync, result.ItemSync),
                OnlineLookLog.FormatProbeLine(result.ItemSync, result.Snapshot),
            };
        }
    }
}
