using System.Globalization;
using System.Text;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 进城技能快照(0/19)与快捷键表(0/452)的探针脱敏格式化器(纯函数):只输出计数、等级范围与指令字节的取值直方图,
    /// 绝不输出技能号、槽号、键码 id 清单、剩余技能点、角色信息或任何载荷字节。
    /// </summary>
    public static class OnlineSkillSyncLog
    {
        /// <summary>探针技能汇总行的前缀。</summary>
        public const string ProbePrefix = "PROBE_SKILLS";

        // 取不到的值(没有读通的 0/19、没有 0/452、PvE 块没有条目时的等级)一律写这个,与"0"区分开。
        private const string Absent = "-";

        /// <summary>
        /// 把技能快照与物品快照里的快捷键表格式化成单行 <c>PROBE_SKILLS ...</c>。<paramref name="skills"/> 为 null 等同没收到(<see cref="SkillSyncSnapshot.Empty"/>);
        /// <paramref name="items"/> 为 null 或里面没有 0/452 时,快捷键字段是无值 / 零(同构的一行)。
        /// <para>
        /// 字段顺序:<c>seen n0 n1 quickUsed extUsed levelMin levelMax treesEqual guildEntries malformed keyByteHist</c>(T-D 报告 §6 I-1 的写法),
        /// 之后是补充字段 <c>outcome dup outOfRange zeroLevel tailBytes hkType hkItems hkSame hkDiff hkUnbound</c>。数值字段都是十进制计数,<c>treesEqual</c> 是 0/1。
        /// </para>
        /// <para>
        /// 口径:<c>seen</c> 是看到的 0/19 帧数(读通的加读不通的),<c>malformed</c> 是其中读不通的;<c>outcome</c> 是 <c>NotReceived</c>(窗口里没有 0/19)、
        /// <c>Parsed</c>(至少一个读通,取最后一个)或 <c>ParseFailed</c>(收到了但全读不通),用来区分"没收到"与"读不通"。
        /// 没有读通的 0/19 时,依赖它的字段都写 <c>-</c>。
        /// 其余字段中,<c>n0</c> 与 <c>n1</c> 分别是 PvE 块与 PvP 块留下的条目数(同槽重复的只算后者);<c>quickUsed</c>(主行槽 0..5 的占用数)、<c>extUsed</c>(扩展行槽 198..203 的占用数)、
        /// <c>levelMin</c>、<c>levelMax</c>、<c>guildEntries</c>(槽 138..149 的条数)与 <c>keyByteHist</c> 都只描述 PvE 块(城镇与副本用它);
        /// <c>treesEqual</c> 是 PvP 块与 PvE 块条目是否逐条相同;<c>dup</c>(被同槽后者顶掉的条数)、<c>outOfRange</c>(槽号 ≥ 204 的条数)、<c>zeroLevel</c>(等级 0 的条数)是两个块的合计;
        /// <c>tailBytes</c> 是 0/19 读完最后一个字段之后剩的字节数。
        /// <c>keyByteHist</c> 是 PvE 块全部条目的指令字节的取值直方图,写成 <c>取值:次数</c>(取值是两位十六进制小写,按取值从小到大,逗号分隔,如 <c>04:12,06:3</c>),没有指令字节写 <c>-</c>;
        /// 它数的是指令字节,不带技能号。
        /// 快捷键字段来自 0/452:<c>hkType</c>(类型字节)、<c>hkItems</c>(表项数)、<c>hkSame</c> 与 <c>hkDiff</c>(与样本逐项比较,只比有证据的 20 个功能号,见 <see cref="HotkeyDefaults"/>)、
        /// <c>hkUnbound</c>(读作未绑定的功能号个数,样本里是 <see cref="HotkeyDefaults.SampleUnboundCount"/>);只有个数,没有任何键码 id。
        /// </para>
        /// </summary>
        public static string FormatProbeLine(SkillSyncSnapshot skills, ItemSyncSnapshot items)
        {
            SkillSyncSnapshot snapshot = skills ?? SkillSyncSnapshot.Empty;
            SkillInfoNotice notice = snapshot.Notice;
            SkillTreeBlock pve = notice != null ? notice.Pve : null;
            SkillTreeBlock pvp = notice != null ? notice.Pvp : null;

            HotkeyBindings hotkeys = items != null ? HotkeyBindings.From(items.HotkeyOption) : null;
            HotkeyDefaultsComparison comparison = HotkeyDefaults.Compare(hotkeys);

            var sb = new StringBuilder();
            sb.Append(ProbePrefix);
            sb.Append(" seen=").Append(Number(snapshot.FramesSeen));
            sb.Append(" n0=").Append(pve != null ? Number(pve.Entries.Count) : Absent);
            sb.Append(" n1=").Append(pvp != null ? Number(pvp.Entries.Count) : Absent);
            sb.Append(" quickUsed=").Append(pve != null ? Number(pve.MainRowEntryCount) : Absent);
            sb.Append(" extUsed=").Append(pve != null ? Number(pve.ExtensionRowEntryCount) : Absent);
            sb.Append(" levelMin=").Append(pve != null && pve.MinLevel.HasValue ? Number(pve.MinLevel.Value) : Absent);
            sb.Append(" levelMax=").Append(pve != null && pve.MaxLevel.HasValue ? Number(pve.MaxLevel.Value) : Absent);
            sb.Append(" treesEqual=").Append(notice != null ? Flag(notice.TreesEqual) : Absent);
            sb.Append(" guildEntries=").Append(pve != null ? Number(pve.GuildEntryCount) : Absent);
            sb.Append(" malformed=").Append(Number(snapshot.FramesMalformed));
            sb.Append(" keyByteHist=").Append(pve != null ? KeyByteHistogram(pve) : Absent);
            sb.Append(" outcome=").Append(snapshot.Outcome.ToString());
            sb.Append(" dup=").Append(notice != null ? Number(pve.DuplicateSlotCount + pvp.DuplicateSlotCount) : Absent);
            sb.Append(" outOfRange=").Append(notice != null ? Number(pve.OutOfRangeSlotCount + pvp.OutOfRangeSlotCount) : Absent);
            sb.Append(" zeroLevel=").Append(notice != null ? Number(pve.ZeroLevelCount + pvp.ZeroLevelCount) : Absent);
            sb.Append(" tailBytes=").Append(notice != null ? Number(notice.TrailingByteCount) : Absent);
            sb.Append(" hkType=").Append(hotkeys != null ? Number(hotkeys.Type) : Absent);
            sb.Append(" hkItems=").Append(Number(hotkeys != null ? hotkeys.Count : 0));
            sb.Append(" hkSame=").Append(Number(comparison.Same));
            sb.Append(" hkDiff=").Append(Number(comparison.Different));
            sb.Append(" hkUnbound=").Append(hotkeys != null ? Number(hotkeys.UnboundCount) : Absent);
            return sb.ToString();
        }

        // 一个块全部条目的指令字节:按取值从小到大,"取值(两位十六进制小写):次数",逗号分隔;一个指令字节也没有写 "-"。
        private static string KeyByteHistogram(SkillTreeBlock block)
        {
            int[] counts = new int[256];
            for (int i = 0; i < block.Entries.Count; i++)
            {
                SkillInfoEntry entry = block.Entries[i];
                for (int k = 0; k < entry.CommandKeys.Count; k++)
                {
                    counts[entry.CommandKeys[k]]++;
                }
            }

            var sb = new StringBuilder();
            for (int value = 0; value < counts.Length; value++)
            {
                if (counts[value] == 0)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(',');
                }
                sb.Append(value.ToString("x2", CultureInfo.InvariantCulture)).Append(':').Append(Number(counts[value]));
            }
            return sb.Length == 0 ? Absent : sb.ToString();
        }

        private static string Flag(bool value)
        {
            return value ? "1" : "0";
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
