using System.Globalization;
using System.Text;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 进城物品同步快照的探针脱敏格式化器(纯函数):只输出计数与 0/1 标志,
    /// 绝不输出物品编号、金额、槽号、强化/增幅/随机选项数值、角色名或任何载荷字节。
    /// </summary>
    public static class OnlineItemSyncLog
    {
        /// <summary>探针物品汇总行的前缀。</summary>
        public const string ProbePrefix = "PROBE_ITEMS";

        /// <summary>
        /// 把 <see cref="ItemSyncSnapshot"/> 格式化成单行 <c>PROBE_ITEMS ...</c>。
        /// <paramref name="snapshot"/> 为 null 时输出全零的同构行。
        /// <para>
        /// 口径说明:<c>tailBytes</c> 汇总快照里保留的 11 类小包/视图的 <c>TrailingByteCount</c>
        /// (<c>Cera</c>、<c>AvatarCoin</c>、<c>CoolTimeItems</c>、<c>EffectItems</c>、<c>ItemLocks</c>、
        /// <c>MaxEquipLevel</c>、<c>HotkeyOption</c>、<c>PublicViews</c>、<c>SelfView</c>、<c>ExpandEquips</c>、<c>Creatures</c>);
        /// <see cref="ItemSpaceState"/> 不保留 NOTI/13、14 的尾随字节数,故不计入。
        /// <c>ItemSyncParser</c> 对畸形物品包整包拒绝并计入 <c>malformed</c>,不会把异常条目放入空间状态;
        /// 目前唯一会进入快照的"解析成功但非 Ok"状态是装扮币失败应答(<c>AvatarCoin != null &amp;&amp; !AvatarCoin.Success</c>),计入 <c>nonOkEntries</c>。
        /// </para>
        /// </summary>
        public static string FormatProbeLine(ItemSyncSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return ProbePrefix
                    + " seen=0 parsed=0 malformed=0 unresolved=0"
                    + " bag=0 avatarBag=0 cargo=0 petBag=0 bodyEquip=0 accountCargo=0 selfEquip=0"
                    + " gold=0 coin=0 winPoint=0 cera=0 avatarCoin=0"
                    + " tailBytes=0 nonOkEntries=0";
            }

            ItemCurrency currency = snapshot.Currency;
            int selfEquip = snapshot.SelfView != null ? snapshot.SelfView.DetailedEquips.Count : 0;
            bool hasAvatarCoin = snapshot.AvatarCoin != null && snapshot.AvatarCoin.Success;
            int nonOkEntries = snapshot.AvatarCoin != null && !snapshot.AvatarCoin.Success ? 1 : 0;

            var sb = new StringBuilder();
            sb.Append(ProbePrefix);
            sb.Append(" seen=").Append(Number(snapshot.FramesSeen));
            sb.Append(" parsed=").Append(Number(snapshot.FramesParsed));
            sb.Append(" malformed=").Append(Number(snapshot.FramesMalformed));
            sb.Append(" unresolved=").Append(Number(snapshot.FramesKindUnresolved));
            sb.Append(" bag=").Append(Number(SpaceCount(snapshot.Bag)));
            sb.Append(" avatarBag=").Append(Number(SpaceCount(snapshot.AvatarBag)));
            sb.Append(" cargo=").Append(Number(SpaceCount(snapshot.Cargo)));
            sb.Append(" petBag=").Append(Number(SpaceCount(snapshot.PetBag)));
            sb.Append(" bodyEquip=").Append(Number(SpaceCount(snapshot.BodyEquip)));
            sb.Append(" accountCargo=").Append(Number(SpaceCount(snapshot.AccountCargo)));
            sb.Append(" selfEquip=").Append(Number(selfEquip));
            sb.Append(" gold=").Append(Flag(currency != null && currency.Gold.HasValue));
            sb.Append(" coin=").Append(Flag(currency != null && currency.CoinTotal.HasValue));
            sb.Append(" winPoint=").Append(Flag(currency != null && currency.WinPoint.HasValue));
            sb.Append(" cera=").Append(Flag(snapshot.Cera != null));
            sb.Append(" avatarCoin=").Append(Flag(hasAvatarCoin));
            sb.Append(" tailBytes=").Append(Number(SumTailBytes(snapshot)));
            sb.Append(" nonOkEntries=").Append(Number(nonOkEntries));
            return sb.ToString();
        }

        /// <summary>探针被拒帧归因行的前缀(与 <see cref="ProbePrefix"/> 的汇总行分开,只在有被拒帧时才打印)。</summary>
        public const string RejectProbePrefix = "PROBE_ITEMS_REJECT";

        /// <summary>被拒帧归因行里最多列出的帧数;更多的只在 <c>more=</c> 里给个数。</summary>
        public const int MaxListedRejectedFrames = 16;

        /// <summary>
        /// 把 <see cref="ItemSyncSnapshot.RejectedFrames"/> 格式化成单行 <c>PROBE_ITEMS_REJECT n=&lt;被拒帧总数&gt; frames=&lt;逗号分隔的帧&gt;[ more=&lt;未列出的个数&gt;]</c>,
        /// 回答"那几帧被整包拒绝的物品类帧是哪个包、多长、为什么被拒、读到哪里放弃"。<paramref name="snapshot"/> 为 null 或没有被拒帧时输出 <c>n=0 frames=-</c>
        /// (探针只在被拒帧数大于 0 时才打印这一行,见 <see cref="OnlineEntryProbeLines"/>)。
        /// <para>
        /// 每一帧写成 <c>&lt;类&gt;/&lt;包号&gt;:len=&lt;载荷长度&gt;:&lt;原因&gt;[:space=&lt;空间号&gt;][:fault=&lt;故障名&gt;[@&lt;偏移&gt;]|:at=&lt;偏移&gt;]</c>:
        /// <c>类</c>是包类别的数字(0 通知、1 命令);<c>原因</c>是 <c>Malformed</c>(读不通)或 <c>KindUnresolved</c>(缺物品类型回调的整包拒绝,预期行为);
        /// <c>space</c> 只对 0/13、0/14 且空间字节可读时有;<c>fault</c> 是条目级故障的枚举名(<c>Truncated</c>、<c>InvalidBlockLength</c>、<c>InvalidRandomOption</c>、
        /// <c>KindUnresolved</c>)加读取游标偏移(<c>@偏移</c>);不是条目故障的拒绝(数量对不上、字段缺失、空间号不支持等)没有 <c>fault</c>,只有 <c>at=偏移</c>;
        /// 偏移拿不到(载荷为 null)时两者都没有。偏移是解析器放弃时读取游标在载荷里的位置(诊断提示,见 <see cref="ItemRejectedFrame.FailureOffset"/>)。
        /// 最多列出 <see cref="MaxListedRejectedFrames"/> 帧,按到达顺序,其余在 <c>more=</c> 给个数(没有省略时不写 <c>more</c>)。
        /// </para>
        /// <para>
        /// 脱敏:整行只含类别数字、包号、长度、枚举名、空间号与偏移,这些都是结构信息;绝不输出载荷字节、物品号、槽号、数值、名字或唯一号。
        /// 输出字符只有 <c>[A-Za-z0-9_/:=,@ -]</c>。
        /// </para>
        /// </summary>
        public static string FormatRejectLine(ItemSyncSnapshot snapshot)
        {
            int total = snapshot != null ? snapshot.RejectedFrameCount : 0;
            int kept = snapshot != null ? snapshot.RejectedFrames.Count : 0;
            int listed = kept < MaxListedRejectedFrames ? kept : MaxListedRejectedFrames;

            var sb = new StringBuilder();
            sb.Append(RejectProbePrefix);
            sb.Append(" n=").Append(Number(total));
            sb.Append(" frames=");
            if (listed == 0)
            {
                sb.Append('-');
            }
            for (int i = 0; i < listed; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                AppendRejectedFrame(sb, snapshot.RejectedFrames[i]);
            }
            if (total > listed)
            {
                sb.Append(" more=").Append(Number(total - listed));
            }
            return sb.ToString();
        }

        private static void AppendRejectedFrame(StringBuilder sb, ItemRejectedFrame frame)
        {
            sb.Append(Number((int)frame.PacketClass)).Append('/').Append(Number(frame.PacketId));
            sb.Append(":len=").Append(Number(frame.PayloadLength));
            sb.Append(':').Append(frame.Reason.ToString());
            if (frame.SpaceId.HasValue)
            {
                sb.Append(":space=").Append(Number(frame.SpaceId.Value));
            }
            if (frame.Fault.HasValue)
            {
                sb.Append(":fault=").Append(frame.Fault.Value.ToString());
                if (frame.FailureOffset.HasValue)
                {
                    sb.Append('@').Append(Number(frame.FailureOffset.Value));
                }
            }
            else if (frame.FailureOffset.HasValue)
            {
                sb.Append(":at=").Append(Number(frame.FailureOffset.Value));
            }
        }

        private static int SpaceCount(ItemSpaceState space)
        {
            return space != null ? space.Count : 0;
        }

        private static int SumTailBytes(ItemSyncSnapshot snapshot)
        {
            int total = 0;
            if (snapshot.Cera != null) total += snapshot.Cera.TrailingByteCount;
            if (snapshot.AvatarCoin != null) total += snapshot.AvatarCoin.TrailingByteCount;
            if (snapshot.CoolTimeItems != null) total += snapshot.CoolTimeItems.TrailingByteCount;
            if (snapshot.EffectItems != null) total += snapshot.EffectItems.TrailingByteCount;
            if (snapshot.ItemLocks != null) total += snapshot.ItemLocks.TrailingByteCount;
            if (snapshot.MaxEquipLevel != null) total += snapshot.MaxEquipLevel.TrailingByteCount;
            if (snapshot.HotkeyOption != null) total += snapshot.HotkeyOption.TrailingByteCount;
            if (snapshot.SelfView != null) total += snapshot.SelfView.TrailingByteCount;
            if (snapshot.Creatures != null) total += snapshot.Creatures.TrailingByteCount;
            for (int i = 0; i < snapshot.PublicViews.Count; i++)
            {
                UserInfoViewNotice view = snapshot.PublicViews[i];
                if (view != null)
                {
                    total += view.TrailingByteCount;
                }
            }
            for (int i = 0; i < snapshot.ExpandEquips.Count; i++)
            {
                ExpandEquipNotice expand = snapshot.ExpandEquips[i];
                if (expand != null)
                {
                    total += expand.TrailingByteCount;
                }
            }
            return total;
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
