using System.Collections.Generic;
using Dnf.Net.Session;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>
    /// 纯适配器:把 Net 层的 <see cref="SkillSyncSnapshot"/>(进城回程里的技能下行包 0/19)转成 Play 层中立的 <see cref="OnlineSkillSyncData"/>,
    /// 不接触本地存档,也不引用 <c>Dnf.Game</c>。
    /// <para>
    /// 只取 PvE 技能树(<see cref="SkillInfoNotice.Pve"/>,城镇与副本用它;PvP 树只在 PvP 技能树频道用,这里不看)。槽号分区:
    /// 0..5 是技能栏主行,198..203 是扩展行,6..197 是技能窗口的页槽(含公会 / 固定区 138..149),204 及以上无效。
    /// 摆放只认槽号;"已学"只认等级不小于 1 的条目。
    /// </para>
    /// </summary>
    public static class OnlineSkillSyncAdapter
    {
        /// <summary>
        /// 转换。没有快照、没收到、读不通都返回没有数据的结果(<see cref="OnlineSkillSyncData.HasData"/> 为假),让主角保持原样;永不抛异常、永不返回 null。
        /// </summary>
        public static OnlineSkillSyncData ToPlayData(SkillSyncSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return OnlineSkillSyncData.NotReceived;
            }

            SkillInfoNotice notice = snapshot.Notice;
            if (notice == null || notice.Pve == null)
            {
                return snapshot.Outcome == SkillSyncOutcome.NotReceived ? OnlineSkillSyncData.NotReceived : OnlineSkillSyncData.ParseFailed;
            }

            var learned = new List<OnlineSkillRow>();
            var quick = new int[OnlineSkillSyncData.QuickCellCount];
            var extension = new int[OnlineSkillSyncData.ExtensionCellCount];
            int outOfRange = 0;

            IReadOnlyList<SkillInfoEntry> entries = notice.Pve.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                SkillInfoEntry entry = entries[i];
                if (entry == null)
                {
                    continue;
                }
                if (!SkillSlotLayout.IsValidSlot(entry.Slot))
                {
                    // 204 及以上:不进已学、也不进两行,只计数(联网层照样保留这样的条目,由这里决定怎么处理)
                    outOfRange++;
                    continue;
                }

                int cell = SkillSlotLayout.QuickCellOf(entry.Slot);
                if (cell >= 0 && cell < SkillSlotLayout.QuickCellsPerRow)
                {
                    quick[cell] = entry.SkillId;
                }
                else if (cell >= SkillSlotLayout.QuickCellsPerRow)
                {
                    extension[cell - SkillSlotLayout.QuickCellsPerRow] = entry.SkillId;
                }

                if (entry.Level >= 1)
                {
                    learned.Add(new OnlineSkillRow(entry.SkillId, entry.Level, entry.Slot));
                }
            }

            return new OnlineSkillSyncData(notice.PveRemainSp, notice.PveSpecialPoints, learned, quick, extension, outOfRange);
        }
    }
}
