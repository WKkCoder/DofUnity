using System.Globalization;
using System.Text;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 进城外观相关计数的探针脱敏格式化器(纯函数):只输出个数,
    /// 绝不输出物品号、槽号、装扮 / 强化 / 增幅数值、角色名、唯一号、坐标或任何载荷字节。
    /// </summary>
    public static class OnlineLookLog
    {
        /// <summary>探针外观计数行的前缀。</summary>
        public const string ProbePrefix = "PROBE_LOOK";

        // 取不到的值(没有选中槽位那一条角色记录)写这个,与"0"区分开。
        private const string Absent = "-";

        /// <summary>
        /// 把物品快照里的视图与装扮背包、进城快照里选中角色的列表记录格式化成单行 <c>PROBE_LOOK ...</c>。
        /// <paramref name="items"/> 为 null 时视图与背包字段全零;<paramref name="town"/> 为 null 或没有选中槽位那一条记录时 <c>listEquips</c> 写 <c>-</c>。
        /// <para>
        /// 字段顺序:<c>selfView self0to9 self10 self11 self12to21 self22to25 pubViews pubEquips avatarBag listEquips</c>。
        /// <c>selfView</c> 是 0/1:有没有读通本人详细视图(0/2 模式 1);<c>self0to9</c> 起的五项是本人详细视图里槽号落在 0..9、10、11、12..21、22..25 的条数
        /// (槽号只用来归类,不输出);<c>pubViews</c> 是读通的公共视图(0/2 模式 0)帧数,<c>pubEquips</c> 是这些视图里紧凑装备记录的总条数;
        /// <c>avatarBag</c> 是装扮背包(空间 1)的条数;<c>listEquips</c> 是角色选择列表里选中槽位那一条记录带的紧凑装备记录条数(<see cref="TownEntrySnapshot.SelectedEquipCount"/>)。
        /// </para>
        /// </summary>
        public static string FormatProbeLine(ItemSyncSnapshot items, TownEntrySnapshot town)
        {
            UserInfoViewNotice self = items != null ? items.SelfView : null;
            int slots0To9 = 0;
            int slot10 = 0;
            int slot11 = 0;
            int slots12To21 = 0;
            int slots22To25 = 0;
            if (self != null)
            {
                for (int i = 0; i < self.DetailedEquips.Count; i++)
                {
                    int slot = self.DetailedEquips[i].Slot;
                    if (slot <= 9)
                    {
                        slots0To9++;
                    }
                    else if (slot == 10)
                    {
                        slot10++;
                    }
                    else if (slot == 11)
                    {
                        slot11++;
                    }
                    else if (slot <= 21)
                    {
                        slots12To21++;
                    }
                    else
                    {
                        // 本人视图的读取器只收槽号 0..25 的条目(更大的槽号整个视图读不通),所以这里剩下的就是 22..25。
                        slots22To25++;
                    }
                }
            }

            int publicViews = 0;
            int publicEquips = 0;
            if (items != null)
            {
                publicViews = items.PublicViews.Count;
                for (int i = 0; i < publicViews; i++)
                {
                    publicEquips += items.PublicViews[i].CompactEquips.Count;
                }
            }

            ItemSpaceState avatarBag = items != null ? items.AvatarBag : null;
            int? listEquips = town != null ? town.SelectedEquipCount : null;

            var sb = new StringBuilder();
            sb.Append(ProbePrefix);
            sb.Append(" selfView=").Append(self != null ? "1" : "0");
            sb.Append(" self0to9=").Append(Number(slots0To9));
            sb.Append(" self10=").Append(Number(slot10));
            sb.Append(" self11=").Append(Number(slot11));
            sb.Append(" self12to21=").Append(Number(slots12To21));
            sb.Append(" self22to25=").Append(Number(slots22To25));
            sb.Append(" pubViews=").Append(Number(publicViews));
            sb.Append(" pubEquips=").Append(Number(publicEquips));
            sb.Append(" avatarBag=").Append(Number(avatarBag != null ? avatarBag.Count : 0));
            sb.Append(" listEquips=").Append(listEquips.HasValue ? Number(listEquips.Value) : Absent);
            return sb.ToString();
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
