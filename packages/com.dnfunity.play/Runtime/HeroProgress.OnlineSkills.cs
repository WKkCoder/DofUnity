using System;
using System.Collections.Generic;
using Dnf.Game;

namespace Dnf.Play
{
    /// <summary>
    /// 联网非鬼剑士主角的"技能视图"(只用于城镇底栏显示,不参与副本战斗):按服务端的真实职业建的技能簿,用服务端下发的技能树还原过;
    /// 主角的主技能簿(<see cref="HeroProgress.Skills"/>,副本战斗与退回鬼剑士的数值用)原样不动。
    /// 技能簿的类型来自 <c>Dnf.Game</c>:只有 Play 层(底栏)读它,宿主(Client)只通过 <see cref="HeroProgress.OnlineSkillReport"/> 看计数。
    /// </summary>
    public sealed class OnlineSkillView
    {
        internal OnlineSkillView(int job, SkillBook skills, OnlineSkillSyncReport report, IReadOnlyList<int> extensionCells)
        {
            Job = job;
            Skills = skills;
            Report = report;
            ExtensionCells = extensionCells;
        }

        /// <summary>服务端角色的真实职业号(不是退回的鬼剑士)。</summary>
        public int Job { get; }

        /// <summary>该职业的技能簿,已按服务端数据还原(等级、主行六格、剩余技能点)。</summary>
        public SkillBook Skills { get; }

        /// <summary>这次还原的对账报告。</summary>
        public OnlineSkillSyncReport Report { get; }

        /// <summary>扩展行六格各放的技能号(0 为空格)。底栏的扩展行取的是 <see cref="HeroProgress.OnlineExtensionCells"/>(同一份数据,鬼剑士也有)。</summary>
        public IReadOnlyList<int> ExtensionCells { get; }
    }

    public sealed partial class HeroProgress
    {
        // CreateOnline 记下:真实职业号与游戏数据(非鬼剑士的技能视图按它读该职业的技能目录)
        private GameData _onlineData;
        private int _onlineJob;
        private OnlineSkillView _onlineSkillView;

        /// <summary>
        /// 联网非鬼剑士主角的技能视图:收到了服务端技能树并且落成功才有;鬼剑士(技能直接落进 <see cref="Skills"/>)与没有数据时为 null。
        /// </summary>
        public OnlineSkillView OnlineSkillView => _onlineSkillView;

        /// <summary>最近一次 <see cref="ApplyOnlineSkills"/> 真的落下数据时的对账报告;没落过为 null。</summary>
        public OnlineSkillSyncReport OnlineSkillReport { get; private set; }

        /// <summary>
        /// 最近一次 <see cref="ApplyOnlineSkills"/> 真的落下数据时,服务端扩展技能栏(槽 198..203)六格各放的技能号(0 为空格;原样存,不筛技能号认不认得);
        /// 没落过为 null。鬼剑士(技能落在主技能簿)与其它职业(技能落在 <see cref="OnlineSkillView"/>,它的 <see cref="OnlineSkillView.ExtensionCells"/> 是同一份)都存。
        /// 只给底栏的扩展行用(城镇 I-5、联网副本 I-6),扩展行不绑键、不参与战斗,也不写进 <see cref="HeroSave"/>。
        /// </summary>
        public IReadOnlyList<int> OnlineExtensionCells { get; private set; }

        /// <summary>
        /// 把服务端的技能树落到内存中的联网主角(只给 <see cref="IsOnline"/> 为真的实例用,绝不读写 <see cref="HeroSave"/>):
        /// <list type="bullet">
        /// <item>鬼剑士(<see cref="IsJobFallback"/> 为假):整个换掉主技能簿 <see cref="Skills"/>(<see cref="SkillBook.Restore"/>:已学技能与等级、主行六格、剩余技能点与特殊点),
        /// 城镇底栏与副本战斗共用这一本。开局白送的技能仍是等级下限(<see cref="SkillBook.Restore"/> 的既有规则)。</item>
        /// <item>其它职业:主技能簿不动,另建只用于显示的 <see cref="OnlineSkillView"/>(该职业自己的技能目录)。</item>
        /// </list>
        /// <paramref name="data"/> 没有数据(<see cref="OnlineSkillSyncData.HasData"/> 为假)时什么也不动,返回全零的 <see cref="OnlineSkillSyncReport.NotApplied"/>。
        /// 同一份数据应用两次,结果一样。目录里没有可落的技能(读不到职业的技能列表)时也不动,报告里 <see cref="OnlineSkillSyncReport.Applied"/> 为假、
        /// 只带数据本身的条数与扩展行占用数。真的落下数据时,扩展行六格的技能号一并记进 <see cref="OnlineExtensionCells"/>(两条路径都记)。
        /// </summary>
        public OnlineSkillSyncReport ApplyOnlineSkills(OnlineSkillSyncData data)
        {
            if (!_isOnline)
            {
                throw new InvalidOperationException("只有联网主角才能应用线上技能同步数据");
            }
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            if (!data.HasData)
            {
                return OnlineSkillSyncReport.NotApplied;
            }

            OnlineSkillSyncReport report;
            if (!IsJobFallback)
            {
                report = HasSkillData
                    ? RestoreOnlineSkillBook(Skills, data, OnlineSkillApplyMode.Main)
                    : DataOnlyReport(data);
            }
            else
            {
                SkillCatalog catalog = SkillCatalog.Load(_onlineData, _onlineJob);
                if (catalog.Count == 0)
                {
                    _onlineSkillView = null;
                    report = DataOnlyReport(data);
                }
                else
                {
                    var book = new SkillBook(catalog);
                    report = RestoreOnlineSkillBook(book, data, OnlineSkillApplyMode.View);
                    _onlineSkillView = new OnlineSkillView(_onlineJob, book, report, data.ExtensionCells);
                }
            }
            if (report.Applied)
            {
                OnlineSkillReport = report;
                OnlineExtensionCells = data.ExtensionCells;
            }
            return report;
        }

        /// <summary>没有可落的技能目录:什么也没落,报告只带数据本身的条数、越界数与扩展行占用数。</summary>
        private static OnlineSkillSyncReport DataOnlyReport(OnlineSkillSyncData data)
        {
            return new OnlineSkillSyncReport(OnlineSkillApplyMode.None, data.Learned.Count, 0, 0, CountFilled(data.ExtensionCells), 0, data.SlotOutOfRangeCount, 0, 0);
        }

        private static OnlineSkillSyncReport RestoreOnlineSkillBook(SkillBook book, OnlineSkillSyncData data, OnlineSkillApplyMode mode)
        {
            SkillCatalog catalog = book.Catalog;
            var levels = new List<KeyValuePair<int, int>>();
            int unknown = 0;
            int clamped = 0;
            for (int i = 0; i < data.Learned.Count; i++)
            {
                OnlineSkillRow row = data.Learned[i];
                SkillDef def = catalog.Find(row.SkillId);
                if (def == null)
                {
                    unknown++;
                    continue;
                }
                if (row.Level < 1)
                {
                    continue;   // 等级不到 1 的不算已学(适配器不会给这样的条目;直接构造数据的调用方才可能)
                }
                if (row.Level > Math.Max(1, def.SaveCeilingLevel))
                {
                    clamped++;
                }
                levels.Add(new KeyValuePair<int, int>(row.SkillId, row.Level));
            }

            var quick = new List<KeyValuePair<int, int>>();
            for (int cell = 0; cell < OnlineSkillSyncData.QuickCellCount; cell++)
            {
                int skillId = data.QuickCells[cell];
                if (skillId != 0)
                {
                    quick.Add(new KeyValuePair<int, int>(cell, skillId));
                }
            }

            // 等级条目已经筛过,Restore 返回的丢弃数就只剩快捷格那一部分
            int quickDropped = book.Restore(levels, quick, data.Sp, data.Sfp);

            int quickFilled = 0;
            for (int cell = 0; cell < SkillBook.QuickSlots; cell++)
            {
                if (book.QuickAt(cell) != 0)
                {
                    quickFilled++;
                }
            }
            return new OnlineSkillSyncReport(mode, data.Learned.Count, book.LearnedCount, quickFilled, CountFilled(data.ExtensionCells), unknown, data.SlotOutOfRangeCount, clamped, quickDropped);
        }

        private static int CountFilled(IReadOnlyList<int> cells)
        {
            int filled = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] != 0)
                {
                    filled++;
                }
            }
            return filled;
        }
    }
}
