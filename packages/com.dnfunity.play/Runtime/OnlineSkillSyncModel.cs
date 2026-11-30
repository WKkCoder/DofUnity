using System;
using System.Collections.Generic;

namespace Dnf.Play
{
    /// <summary>
    /// 服务端技能树(0/19)这一次进城拿到了什么(中立,不引用 <c>Dnf.Net</c>):没收到、解析成功、解析失败。
    /// 只有 <see cref="Parsed"/> 才带数据;另外两种让主角保持原样(鬼剑士不动、非鬼剑士底栏留空)。
    /// </summary>
    public enum OnlineSkillSyncOutcome
    {
        /// <summary>进城前没收到技能树(旧调用路径、服务端没发、连接在中途断了)。</summary>
        NotReceived = 0,

        /// <summary>收到了并解析成功。</summary>
        Parsed = 1,

        /// <summary>收到了技能树的包,但载荷读不通(长度对不上之类)。</summary>
        ParseFailed = 2,
    }

    /// <summary>
    /// 一条服务端的已学技能(中立):技能号、等级、它在服务端槽位表里的槽号。
    /// 摆放位置不看这里的槽号,看 <see cref="OnlineSkillSyncData.QuickCells"/> 与 <see cref="OnlineSkillSyncData.ExtensionCells"/>;槽号留着做对账与测试。
    /// </summary>
    public sealed class OnlineSkillRow
    {
        public OnlineSkillRow(int skillId, int level, int slot)
        {
            SkillId = skillId;
            Level = level;
            Slot = slot;
        }

        public int SkillId { get; }

        public int Level { get; }

        public int Slot { get; }
    }

    /// <summary>
    /// 中立的联网技能同步数据包:由 Client 层从 <c>SkillSyncSnapshot</c> 投影生成(只取 PvE 技能树,城镇与副本用的就是它),
    /// 再交给 <see cref="HeroProgress.ApplyOnlineSkills"/> 落到技能簿(鬼剑士)或只读的技能视图(其它职业)。
    /// 只有 <see cref="Outcome"/> 为 <see cref="OnlineSkillSyncOutcome.Parsed"/> 时 <see cref="HasData"/> 才为真,其余字段才有意义。
    /// </summary>
    public sealed class OnlineSkillSyncData
    {
        /// <summary>技能栏主行的格数(服务端槽 0 到 5,键 A S D F G H)。</summary>
        public const int QuickCellCount = 6;

        /// <summary>扩展行的格数(服务端槽 198 到 203,键 Q W E R T Y)。城镇底栏(I-5)与联网主角的副本底栏(I-6;有同职业的技能视图或是联网鬼剑士时)的扩展行都画它;扩展行只是显示,没有键位。</summary>
        public const int ExtensionCellCount = 6;

        private static readonly OnlineSkillRow[] NoRows = new OnlineSkillRow[0];

        /// <summary>没收到:没有数据。</summary>
        public static OnlineSkillSyncData NotReceived { get; } = new OnlineSkillSyncData(OnlineSkillSyncOutcome.NotReceived);

        /// <summary>收到了但读不通:没有数据。</summary>
        public static OnlineSkillSyncData ParseFailed { get; } = new OnlineSkillSyncData(OnlineSkillSyncOutcome.ParseFailed);

        private OnlineSkillSyncData(OnlineSkillSyncOutcome outcome)
        {
            Outcome = outcome;
            Learned = Array.AsReadOnly(NoRows);
            QuickCells = CopyCells(null, QuickCellCount);
            ExtensionCells = CopyCells(null, ExtensionCellCount);
        }

        /// <summary>
        /// 解析成功的数据。<paramref name="quickCells"/> 与 <paramref name="extensionCells"/> 按格序给技能号(0 表示空格),
        /// 多了截掉、少了补 0,保证恒为六格;技能号小于 0 当成空格。<paramref name="learned"/> 里的 null 条目丢掉。
        /// </summary>
        public OnlineSkillSyncData(
            int sp,
            int sfp,
            IEnumerable<OnlineSkillRow> learned,
            IEnumerable<int> quickCells,
            IEnumerable<int> extensionCells,
            int slotOutOfRangeCount = 0)
        {
            Outcome = OnlineSkillSyncOutcome.Parsed;
            Sp = sp < 0 ? 0 : sp;
            Sfp = sfp < 0 ? 0 : sfp;
            Learned = CopyRows(learned);
            QuickCells = CopyCells(quickCells, QuickCellCount);
            ExtensionCells = CopyCells(extensionCells, ExtensionCellCount);
            SlotOutOfRangeCount = slotOutOfRangeCount < 0 ? 0 : slotOutOfRangeCount;
        }

        public OnlineSkillSyncOutcome Outcome { get; }

        /// <summary>有没有可用的数据(解析成功才有)。</summary>
        public bool HasData => Outcome == OnlineSkillSyncOutcome.Parsed;

        /// <summary>剩余技能点(服务端 PvE 一侧的剩余 SP)。</summary>
        public int Sp { get; }

        /// <summary>特殊技能点(服务端 PvE 一侧)。</summary>
        public int Sfp { get; }

        /// <summary>已学技能:PvE 技能树里槽号在有效范围内、等级不小于 1 的条目(含技能窗口各页的被动,也含公会槽位的条目)。</summary>
        public IReadOnlyList<OnlineSkillRow> Learned { get; }

        /// <summary>技能栏主行六格各放的技能号(0 表示空格)。</summary>
        public IReadOnlyList<int> QuickCells { get; }

        /// <summary>扩展行六格各放的技能号(0 表示空格)。</summary>
        public IReadOnlyList<int> ExtensionCells { get; }

        /// <summary>服务端槽号落在有效范围之外(204 起)的条目数(这些条目不进已学、也不进两行)。</summary>
        public int SlotOutOfRangeCount { get; }

        private static IReadOnlyList<OnlineSkillRow> CopyRows(IEnumerable<OnlineSkillRow> source)
        {
            if (source == null)
            {
                return Array.AsReadOnly(NoRows);
            }
            var list = new List<OnlineSkillRow>();
            foreach (OnlineSkillRow row in source)
            {
                if (row != null)
                {
                    list.Add(row);
                }
            }
            return list.Count == 0 ? Array.AsReadOnly(NoRows) : Array.AsReadOnly(list.ToArray());
        }

        private static IReadOnlyList<int> CopyCells(IEnumerable<int> source, int count)
        {
            var cells = new int[count];
            if (source != null)
            {
                int i = 0;
                foreach (int skillId in source)
                {
                    if (i >= count)
                    {
                        break;
                    }
                    cells[i++] = skillId < 0 ? 0 : skillId;
                }
            }
            return Array.AsReadOnly(cells);
        }
    }

    /// <summary>这一次技能同步落到了哪里。</summary>
    public enum OnlineSkillApplyMode
    {
        /// <summary>没有落下任何东西(没有数据、或者这个主角没有可落的技能目录)。</summary>
        None = 0,

        /// <summary>落进了主角的主技能簿(鬼剑士;城镇底栏与副本战斗共用这一本)。</summary>
        Main = 1,

        /// <summary>落进了只读的"联网技能视图"(非鬼剑士;只用于城镇底栏显示,副本战斗的主技能簿不动)。</summary>
        View = 2,
    }

    /// <summary>
    /// 一次 <see cref="HeroProgress.ApplyOnlineSkills"/> 的对账报告(只含计数与落点,不含技能号、等级与名字)。
    /// </summary>
    public sealed class OnlineSkillSyncReport
    {
        public OnlineSkillSyncReport(
            OnlineSkillApplyMode mode,
            int learnedRows,
            int bookLearned,
            int quickFilled,
            int extensionFilled,
            int unknownSkillCount,
            int slotOutOfRangeCount,
            int levelClampedCount,
            int quickDroppedCount)
        {
            Mode = mode;
            LearnedRows = learnedRows < 0 ? 0 : learnedRows;
            BookLearned = bookLearned < 0 ? 0 : bookLearned;
            QuickFilled = quickFilled < 0 ? 0 : quickFilled;
            ExtensionFilled = extensionFilled < 0 ? 0 : extensionFilled;
            UnknownSkillCount = unknownSkillCount < 0 ? 0 : unknownSkillCount;
            SlotOutOfRangeCount = slotOutOfRangeCount < 0 ? 0 : slotOutOfRangeCount;
            LevelClampedCount = levelClampedCount < 0 ? 0 : levelClampedCount;
            QuickDroppedCount = quickDroppedCount < 0 ? 0 : quickDroppedCount;
        }

        /// <summary>没落下任何东西时的报告(全零)。</summary>
        public static OnlineSkillSyncReport NotApplied { get; } = new OnlineSkillSyncReport(OnlineSkillApplyMode.None, 0, 0, 0, 0, 0, 0, 0, 0);

        public OnlineSkillApplyMode Mode { get; }

        /// <summary>真的落下了数据(主技能簿或视图)。</summary>
        public bool Applied => Mode != OnlineSkillApplyMode.None;

        /// <summary>服务端给的已学条数(<see cref="OnlineSkillSyncData.Learned"/> 的条数,含不认识的)。</summary>
        public int LearnedRows { get; }

        /// <summary>落完之后技能簿里实际已学的技能数(不认识的技能被丢掉,新手默认就有的下限技能算在里面)。</summary>
        public int BookLearned { get; }

        /// <summary>落完之后技能栏主行里有技能的格数(也就是玩家在底栏上看到的格数)。</summary>
        public int QuickFilled { get; }

        /// <summary>数据里扩展行有技能的格数(含目录里认不得的号;底栏只画认得的)。</summary>
        public int ExtensionFilled { get; }

        /// <summary>技能目录里查不到的已学条数(被丢掉)。</summary>
        public int UnknownSkillCount { get; }

        /// <summary>服务端槽号越界(204 起)的条数,由适配器统计后随数据带来。</summary>
        public int SlotOutOfRangeCount { get; }

        /// <summary>等级超过该技能的存档上限、被压到上限的条数。</summary>
        public int LevelClampedCount { get; }

        /// <summary>主行里被丢掉的格数(放了被动、没学会的、不认识的,或同一个技能已经在前面的格里)。</summary>
        public int QuickDroppedCount { get; }
    }
}
