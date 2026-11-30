using System.Globalization;

namespace Dnf.Play
{
    /// <summary>
    /// 联网城镇进城后技能同步的脱敏日志行(I-2):只有结局、落点与计数,不写技能号、等级、技能名、角色名、坐标、地址、账号。
    /// 形如 <c>DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=41 quick=6 ext=6 unknown=0 clamped=0 dropped=0</c>。
    /// 前缀与 <see cref="OnlineTownLog"/> 的各行一致:联网端到端验证脚本只认 <c>DNF_ONLINE stage=小写 event=小写</c> 的形状,
    /// 并拒绝含 <c> event=fail</c>、<c> result=fail </c> 或 <c>Exception:</c> 的行;这一行的取值词都是小写字母,永远不含这些。
    /// <c>skills</c> 行一次进城只写一行(宿主保证);技能窗口拒绝非鬼剑士时另写 <c>skillwindow</c> 行(<see cref="WindowRefused"/>,每次拒绝一行)。
    /// </summary>
    public static class OnlineSkillTownLog
    {
        /// <summary>
        /// 拼一行。<paramref name="outcome"/> 不是 <see cref="OnlineSkillSyncOutcome.Parsed"/> 时没有数据可落,计数一律为 0、落点为 none
        /// (不看 <paramref name="report"/>);解析成功时按报告写:
        /// <c>learned</c> 服务端给的已学条数(<see cref="OnlineSkillSyncReport.LearnedRows"/>),<c>quick</c> 落完后主行占用格数,<c>ext</c> 扩展行占用格数,
        /// <c>unknown</c> 目录里查不到而被丢的条数,<c>clamped</c> 等级被夹的条数,<c>dropped</c> 主行被丢的格数。
        /// <c>outcome</c> 的取值:<c>applied</c> 落下了;<c>notapplied</c> 数据读通了但这个主角没有可落的技能目录(落点 none,计数只有数据本身的条数);
        /// <c>notreceived</c> 没收到技能树;<c>parsefailed</c> 收到了但读不通。<c>mode</c> 的取值:<c>main</c> 落进主技能簿(鬼剑士)、<c>view</c> 落进只读视图(其它职业)、<c>none</c>。
        /// </summary>
        public static string Line(OnlineSkillSyncOutcome outcome, OnlineSkillSyncReport report)
        {
            OnlineSkillSyncReport r = outcome == OnlineSkillSyncOutcome.Parsed && report != null ? report : OnlineSkillSyncReport.NotApplied;
            return "DNF_ONLINE stage=town event=skills"
                + " outcome=" + OutcomeToken(outcome, r)
                + " mode=" + ModeToken(r.Mode)
                + " learned=" + Number(r.LearnedRows)
                + " quick=" + Number(r.QuickFilled)
                + " ext=" + Number(r.ExtensionFilled)
                + " unknown=" + Number(r.UnknownSkillCount)
                + " clamped=" + Number(r.LevelClampedCount)
                + " dropped=" + Number(r.QuickDroppedCount);
        }

        /// <summary>技能窗口拒绝非鬼剑士时写进日志的话(也是 <see cref="WindowRefused"/> 的 <c>note=</c> 部分)。</summary>
        public const string WindowRefusedNote = "技能窗口暂未支持该职业";

        /// <summary>
        /// 联网的非鬼剑士在城镇按 K、技能窗口拒绝打开时的一行(<see cref="SkillWindow.UnsupportedRefusals"/>):
        /// <c>DNF_ONLINE stage=town event=skillwindow outcome=unsupported refused=N note=技能窗口暂未支持该职业</c>;
        /// <paramref name="refused"/> 是窗口累计拒绝次数。只有次数与固定的话,不含职业、技能与角色信息。
        /// </summary>
        public static string WindowRefused(int refused)
        {
            return "DNF_ONLINE stage=town event=skillwindow outcome=unsupported refused=" + Number(refused) + " note=" + WindowRefusedNote;
        }

        private static string OutcomeToken(OnlineSkillSyncOutcome outcome, OnlineSkillSyncReport report)
        {
            switch (outcome)
            {
                case OnlineSkillSyncOutcome.Parsed:
                    return report.Applied ? "applied" : "notapplied";
                case OnlineSkillSyncOutcome.ParseFailed:
                    return "parsefailed";
                default:
                    return "notreceived";
            }
        }

        private static string ModeToken(OnlineSkillApplyMode mode)
        {
            switch (mode)
            {
                case OnlineSkillApplyMode.Main:
                    return "main";
                case OnlineSkillApplyMode.View:
                    return "view";
                default:
                    return "none";
            }
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
