using System.Globalization;

namespace Dnf.Play
{
    /// <summary>
    /// 宿主的"要不要走新战斗路径"选择器(G-1):开关(<c>-dnfjobcombat</c>)与联网主角的真实职业(<see cref="HeroProgress.OnlineJob"/>)的纯静态函数,
    /// 宿主程序集(<c>Dnf.Client</c>)只调它、只拿基本类型(职业号),不碰档案对象。
    /// <para>
    /// 规则只有一条:<b>开关开 且 职业是枪手系(2 或 5)</b> 才返回那个职业号;其余一律返回 <see cref="None"/>(宿主据此原样走旧路径:鬼剑士外观、鬼剑士战斗,
    /// 非鬼剑士的联网主角仍提示"战斗暂按鬼剑士")。开关默认关,所以什么都不带时宿主与以前一字不变。
    /// </para>
    /// </summary>
    public static class JobCombatGate
    {
        /// <summary>不走新路径(<see cref="Select"/> 的"否"):负数,与任何职业号都不冲突。</summary>
        public const int None = -1;

        /// <summary>开关 <paramref name="switchOn"/> 开着、<paramref name="onlineJob"/> 是枪手系职业,返回该职业号(≥ 0);否则 <see cref="None"/>。</summary>
        public static int Select(bool switchOn, int onlineJob)
        {
            return switchOn && JobCombatProfile.IsGunner(onlineJob) ? onlineJob : None;
        }

        /// <summary>
        /// 联网副本里按职业档案战斗的日志行(只有职业号与枚举词,不含角色名、编号、路径):<c>profile=on</c> 表示这一局确实按这个职业的角色脚本与近战普攻战斗;
        /// <c>profile=off</c> 表示读不出这个职业的基础外观(或造的时候出了意外)、退回了鬼剑士路径,<paramref name="reason"/> 是
        /// <c>base_unavailable</c>、<c>problem_&lt;异常类型名&gt;</c> 一类的枚举词(没给写 unknown)。
        /// 行里没有 <c> event=fail</c>、<c> result=fail </c> 与 <c>Exception:</c>,联网端到端脚本的校验不会把它当失败。
        /// </summary>
        public static string DungeonLogLine(int job, bool profileOn, string reason = null)
        {
            string line = "DNF_ONLINE stage=dungeon event=jobcombat job=" + job.ToString(CultureInfo.InvariantCulture)
                + " profile=" + (profileOn ? "on" : "off");
            return profileOn ? line : line + " reason=" + (string.IsNullOrEmpty(reason) ? "unknown" : reason);
        }
    }
}
