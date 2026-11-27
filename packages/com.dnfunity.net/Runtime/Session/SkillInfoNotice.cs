using System;
using System.Collections.Generic;

namespace Dnf.Net.Session
{
    /// <summary>技能下行包(类 0、包号 19)的解析结论。</summary>
    public enum SkillInfoParseStatus
    {
        /// <summary>解析成功。宽容项(越界槽号、重复槽号、等级 0、尾部多余字节)只计数,不算失败,见 <see cref="SkillTreeBlock"/> 与 <see cref="SkillInfoNotice"/>。</summary>
        Ok = 0,

        /// <summary>
        /// 载荷读不通:为空(含 null)、两个树块与末尾两个 u16 的任何一项读不全、声明的条数比实际放得下的多、
        /// 或某条目声明的指令字节个数超出剩余字节。整包拒绝,不给部分结果。
        /// </summary>
        Malformed = 1,
    }

    /// <summary>
    /// 技能树里的一条:槽号、技能号、等级与指令字节(0/19 的条目,4 + <c>ncmd</c> 字节)。只读;构造入口只给 <see cref="SkillInfoParser"/>。
    /// 四个字段都是线上 u8 的原值,<b>不做任何解释</b>:等级不设上限(线上一个字节,T-D §3.1:只有一个技能的上限超过 100,它怎么上线没核对),
    /// 指令字节的含义没读通(T-D §5 U-3),原样保存。
    /// </summary>
    public sealed class SkillInfoEntry
    {
        private readonly IReadOnlyList<byte> _commandKeys;

        internal SkillInfoEntry(byte slot, byte skillId, byte level, byte[] commandKeys)
        {
            Slot = slot;
            SkillId = skillId;
            Level = level;
            _commandKeys = Array.AsReadOnly(commandKeys ?? new byte[0]);
        }

        /// <summary>槽号(u8 原值;分区见 <see cref="SkillSlotLayout"/>,204 及以上无效但照样保留,由使用方决定怎么处理)。</summary>
        public byte Slot { get; }

        /// <summary>技能号(u8 原值;键是 <c>skill/&lt;职业&gt;skill.lst</c>)。</summary>
        public byte SkillId { get; }

        /// <summary>技能等级(u8 原值,不设上限、不夹)。</summary>
        public byte Level { get; }

        /// <summary>指令字节,按线上顺序;没有时为空列表,不为 null。含义未读通,不解释。</summary>
        public IReadOnlyList<byte> CommandKeys => _commandKeys;

        /// <summary>快捷格序号(主行 0..5、扩展行 6..11,不在快捷格为 -1),见 <see cref="SkillSlotLayout.QuickCellOf"/>。</summary>
        public int QuickCell => SkillSlotLayout.QuickCellOf(Slot);

        /// <summary>槽号是否在公会 / 固定区(138..149)。</summary>
        public bool IsGuildSlot => SkillSlotLayout.IsGuildSlot(Slot);

        /// <summary>槽号、技能号、等级与指令字节是否逐项相同。</summary>
        internal bool SameAs(SkillInfoEntry other)
        {
            if (other == null || Slot != other.Slot || SkillId != other.SkillId || Level != other.Level
                || _commandKeys.Count != other._commandKeys.Count)
            {
                return false;
            }
            for (int i = 0; i < _commandKeys.Count; i++)
            {
                if (_commandKeys[i] != other._commandKeys[i])
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// 一棵技能树(0/19 里的 PvE 块或 PvP 块)的条目与宽容计数。只读;构造入口只给 <see cref="SkillInfoParser"/>。
    /// <para>
    /// <see cref="Entries"/> 里每个槽号至多一条:线上同一槽号出现多次时<b>以后者为准</b>(前面的被丢掉,计入 <see cref="DuplicateSlotCount"/>),
    /// 留下的条目保持它在线上出现的先后次序。所以 <c>Entries.Count == DeclaredCount - DuplicateSlotCount</c>。
    /// 其余计数描述的都是 <see cref="Entries"/> 里留下的条目:越界槽号、公会区条目、等级 0 的条目都<b>照样保留在列表里</b>,只是另外计数,
    /// 由使用方决定丢不丢(游戏侧要报"槽号越界"之类的计数,不能让联网层先吞掉)。
    /// </para>
    /// <para>
    /// 公会条目线上写成 <c>0x8A + k</c>、指令字节个数 0,并且计入 <see cref="DeclaredCount"/>(T-D §3.1【读码】);
    /// 它们没有特殊的线上形态,是否"公会条目"只按槽号区间判(<see cref="SkillSlotLayout.IsGuildSlot"/>)。
    /// </para>
    /// </summary>
    public sealed class SkillTreeBlock
    {
        private readonly IReadOnlyList<SkillInfoEntry> _entries;

        internal SkillTreeBlock(SkillInfoEntry[] entries, int declaredCount, int duplicateSlotCount)
        {
            SkillInfoEntry[] kept = entries ?? new SkillInfoEntry[0];
            _entries = Array.AsReadOnly(kept);
            DeclaredCount = declaredCount;
            DuplicateSlotCount = duplicateSlotCount;

            int guild = 0;
            int outOfRange = 0;
            int zeroLevel = 0;
            int mainRow = 0;
            int extensionRow = 0;
            int? minLevel = null;
            int? maxLevel = null;
            for (int i = 0; i < kept.Length; i++)
            {
                SkillInfoEntry entry = kept[i];
                if (SkillSlotLayout.IsGuildSlot(entry.Slot))
                {
                    guild++;
                }
                if (!SkillSlotLayout.IsValidSlot(entry.Slot))
                {
                    outOfRange++;
                }
                if (entry.Level == 0)
                {
                    zeroLevel++;
                }
                if (SkillSlotLayout.IsMainRowSlot(entry.Slot))
                {
                    mainRow++;
                }
                if (SkillSlotLayout.IsExtensionRowSlot(entry.Slot))
                {
                    extensionRow++;
                }
                if (!minLevel.HasValue || entry.Level < minLevel.Value)
                {
                    minLevel = entry.Level;
                }
                if (!maxLevel.HasValue || entry.Level > maxLevel.Value)
                {
                    maxLevel = entry.Level;
                }
            }
            GuildEntryCount = guild;
            OutOfRangeSlotCount = outOfRange;
            ZeroLevelCount = zeroLevel;
            MainRowEntryCount = mainRow;
            ExtensionRowEntryCount = extensionRow;
            MinLevel = minLevel;
            MaxLevel = maxLevel;
        }

        /// <summary>条目,每个槽号至多一条(重复槽号以后者为准),按线上先后次序。没有条目时为空列表,不为 null。</summary>
        public IReadOnlyList<SkillInfoEntry> Entries => _entries;

        /// <summary>线上声明的条目数(u8 原值;含公会条目,含后来被同槽后者顶掉的重复条目)。</summary>
        public int DeclaredCount { get; }

        /// <summary>线上出现过、但被同一槽号的后一条顶掉的条目数。</summary>
        public int DuplicateSlotCount { get; }

        /// <summary><see cref="Entries"/> 里槽号在公会 / 固定区(138..149)的条数。</summary>
        public int GuildEntryCount { get; }

        /// <summary><see cref="Entries"/> 里槽号无效(204 及以上)的条数。</summary>
        public int OutOfRangeSlotCount { get; }

        /// <summary><see cref="Entries"/> 里等级为 0 的条数。</summary>
        public int ZeroLevelCount { get; }

        /// <summary><see cref="Entries"/> 里占用技能栏主行(槽 0..5)的条数。</summary>
        public int MainRowEntryCount { get; }

        /// <summary><see cref="Entries"/> 里占用扩展行(槽 198..203)的条数。</summary>
        public int ExtensionRowEntryCount { get; }

        /// <summary><see cref="Entries"/> 里最小的等级;没有条目为 null。</summary>
        public int? MinLevel { get; }

        /// <summary><see cref="Entries"/> 里最大的等级;没有条目为 null。</summary>
        public int? MaxLevel { get; }

        /// <summary>某个槽号上的条目;没有为 null。</summary>
        public SkillInfoEntry FindBySlot(int slot)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Slot == slot)
                {
                    return _entries[i];
                }
            }
            return null;
        }

        /// <summary>两个块的条目是否逐条相同(个数、次序、槽号、技能号、等级与指令字节都一样);只比条目,不比剩余技能点。</summary>
        public bool SameEntriesAs(SkillTreeBlock other)
        {
            if (other == null || _entries.Count != other._entries.Count)
            {
                return false;
            }
            for (int i = 0; i < _entries.Count; i++)
            {
                if (!_entries[i].SameAs(other._entries[i]))
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// 技能下行包(类 0、包号 19,<c>CUser::send_skill_info</c> 0x0866c46a)的解析结果:两棵技能树(PvE 块与 PvP 块)与四个 u16。
    /// 只读;构造入口只给 <see cref="SkillInfoParser"/>。
    /// <para>
    /// <b>用哪一块</b>:城镇与副本用 <see cref="Pve"/>(第 1 块);<see cref="Pvp"/> 只在 PvP 技能树频道使用(T-D §3.1.3【读码】)。
    /// <b>不要假定两棵树相同</b>:样本里恰好逐字节相同,但服务端对两棵树各写各的;<see cref="TreesEqual"/> 只报告相同与否。
    /// </para>
    /// </summary>
    public sealed class SkillInfoNotice
    {
        internal SkillInfoNotice(
            ushort pveRemainSp, ushort pvpRemainSp, ushort pveSpecialPoints, ushort pvpSpecialPoints,
            SkillTreeBlock pve, SkillTreeBlock pvp, int trailingByteCount)
        {
            PveRemainSp = pveRemainSp;
            PvpRemainSp = pvpRemainSp;
            PveSpecialPoints = pveSpecialPoints;
            PvpSpecialPoints = pvpSpecialPoints;
            Pve = pve;
            Pvp = pvp;
            TrailingByteCount = trailingByteCount;
        }

        /// <summary>PvE 树的剩余技能点(<c>get_remain_sp_at_index(0)</c>;线上第 1 个字段,u16)。</summary>
        public ushort PveRemainSp { get; }

        /// <summary>PvP 树的剩余技能点(<c>get_remain_sp_at_index(1)</c>;PvE 块之后的 u16)。</summary>
        public ushort PvpRemainSp { get; }

        /// <summary>PvE 树的特殊技能点(觉醒点,<c>get_remain_sfp_at_index(2)</c>;线上倒数第 2 个 u16)。</summary>
        public ushort PveSpecialPoints { get; }

        /// <summary>PvP 树的特殊技能点(<c>get_remain_sfp_at_index(3)</c>;线上最后一个 u16)。</summary>
        public ushort PvpSpecialPoints { get; }

        /// <summary>PvE 块(线上第 1 块;城镇与副本用它)。</summary>
        public SkillTreeBlock Pve { get; }

        /// <summary>PvP 块(线上第 2 块;只在 PvP 技能树频道使用)。</summary>
        public SkillTreeBlock Pvp { get; }

        /// <summary>
        /// 读完最后一个 u16 之后载荷里还剩的字节数:服务端明文末尾的 4 字节包尾校验加会话加密补的零,只计数、不核对;
        /// 也包括多发的字节。不参与解析成败。
        /// </summary>
        public int TrailingByteCount { get; }

        /// <summary>PvP 块与 PvE 块的条目是否逐条相同(剩余技能点不在比较范围内)。</summary>
        public bool TreesEqual => Pve.SameEntriesAs(Pvp);
    }
}
