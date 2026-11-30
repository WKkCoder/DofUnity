using System.Collections.Generic;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 快捷键选项(0/452)的语义层:在 <see cref="HotkeyOptionNotice"/>(94 个 u16 原值)之上回答"某个功能绑在哪个键码 id 上"。不可变。
    /// <para>
    /// 语义(T-D 报告 §3.3 / §4.2【读码 + 抓帧】):<b>下标 = 功能号</b>(94 个,已命名的 0..86);<b>值 = 键码 id</b>(客户端内部键编号,不是 Windows 虚拟键码,
    /// 见 <see cref="HotkeyKeyId"/>);客户端读表时 <c>0xFFFF</c> 读作 <c>0x5E</c>(空),不小于 <c>0x86</c> 的值读作 <c>0x86</c>(无效 / 未绑定;
    /// 样本里 37 个没有默认键的功能号全是 0x86)。本类的 <see cref="KeyIdOf"/> 给的就是"读作"之后的值。
    /// </para>
    /// <para>
    /// 与技能栏的关系:格子的<b>内容</b>来自 0/19 的槽 0..5 与 198..203,0/452 只回答"每个格对应哪个键":
    /// 快捷格序号(<see cref="SkillSlotLayout.QuickCellOf"/>)加 <see cref="SkillQuickFunctionFirst"/> 就是功能号(主行 20..25、扩展行 26..31)。
    /// 只做存取与换算,不解释哪个功能"应该"绑什么;玩家改键后底栏字母是否随之变化没有样本(T-D §3.3)。
    /// </para>
    /// </summary>
    public sealed class HotkeyBindings
    {
        /// <summary>功能号个数(= 绑定表的项数 94)。</summary>
        public const int FunctionCount = HotkeyOptionParser.BindingCount;

        /// <summary>功能号:技能(默认键 Z)。</summary>
        public const int SkillFunction = 6;

        /// <summary>功能号:技能 2(默认键空格)。</summary>
        public const int Skill2Function = 7;

        /// <summary>功能号:技能快捷键 1 的功能号;技能快捷键 1..6 是 20..25(默认 A S D F G H)。</summary>
        public const int SkillQuickFunctionFirst = 20;

        /// <summary>功能号:扩展技能快捷键 1 的功能号;扩展技能快捷键 1..6 是 26..31(默认 Q W E R T Y)。</summary>
        public const int ExtensionQuickFunctionFirst = 26;

        /// <summary>功能号:物品快捷键 1 的功能号;物品快捷键 1..6 是 32..37(默认 1 2 3 4 5 6)。</summary>
        public const int ItemQuickFunctionFirst = 32;

        /// <summary>每一行快捷格的个数(技能快捷键、扩展技能快捷键、物品快捷键各 6 个)。</summary>
        public const int QuickCellsPerRow = 6;

        /// <summary>技能栏快捷格总数(主行 6 + 扩展行 6),快捷格序号 0..11 对应功能号 20..31。</summary>
        public const int SkillQuickCellCount = 12;

        /// <summary>表里的"空"值(线上 u16 原值)。</summary>
        public const ushort RawEmpty = 0xFFFF;

        /// <summary>"空"的读作值:客户端把 <see cref="RawEmpty"/> 读成它。</summary>
        public const int EmptyKeyId = 0x5E;

        /// <summary>"无效 / 未绑定"的读作值:客户端把不小于它的值(空除外)都读成它。</summary>
        public const int UnboundKeyId = 0x86;

        private readonly ushort[] _raw;

        private HotkeyBindings(byte type, ushort[] raw)
        {
            Type = type;
            _raw = raw;
        }

        /// <summary>
        /// 从 0/452 解析结果建语义层;<paramref name="notice"/> 为 null 返回 null。
        /// 表的原值被复制一份,所以之后语义层与解析结果互不影响。
        /// </summary>
        public static HotkeyBindings From(HotkeyOptionNotice notice)
        {
            if (notice == null)
            {
                return null;
            }

            IReadOnlyList<ushort> source = notice.Bindings;
            ushort[] raw = new ushort[source.Count];
            for (int i = 0; i < raw.Length; i++)
            {
                raw[i] = source[i];
            }
            return new HotkeyBindings(notice.Type, raw);
        }

        /// <summary>类型字节(u8 原值;账号库里取出的表类型,样本为 0,据读码只有职业 10 取 1)。</summary>
        public byte Type { get; }

        /// <summary>表的项数(解析器给的表恒为 <see cref="FunctionCount"/>)。</summary>
        public int Count => _raw.Length;

        /// <summary>
        /// 某个功能号的键码 id("读作"之后的值):线上 0xFFFF → <see cref="EmptyKeyId"/>,不小于 <see cref="UnboundKeyId"/> 的 → <see cref="UnboundKeyId"/>,其余原值。
        /// 功能号为负或不在表内时也回 <see cref="UnboundKeyId"/>(没有绑定)。
        /// </summary>
        public int KeyIdOf(int function)
        {
            if (function < 0 || function >= _raw.Length)
            {
                return UnboundKeyId;
            }
            return NormalizeKeyId(_raw[function]);
        }

        /// <summary>线上 u16 原值读作的键码 id:0xFFFF → 0x5E,不小于 0x86 → 0x86,其余原值。</summary>
        public static int NormalizeKeyId(ushort raw)
        {
            if (raw == RawEmpty)
            {
                return EmptyKeyId;
            }
            if (raw >= UnboundKeyId)
            {
                return UnboundKeyId;
            }
            return raw;
        }

        /// <summary>快捷格序号(0..11:主行 0..5、扩展行 6..11)对应的功能号 20..31;序号不在范围内为 -1。</summary>
        public static int FunctionOfQuickCell(int quickCell)
        {
            if (quickCell < 0 || quickCell >= SkillQuickCellCount)
            {
                return -1;
            }
            return SkillQuickFunctionFirst + quickCell;
        }

        /// <summary>快捷格序号(0..11)的键码 id;序号不在范围内为 <see cref="UnboundKeyId"/>。</summary>
        public int KeyIdOfQuickCell(int quickCell)
        {
            int function = FunctionOfQuickCell(quickCell);
            return function < 0 ? UnboundKeyId : KeyIdOf(function);
        }

        /// <summary>
        /// 技能槽号(0/19 条目的槽号:主行 0..5、扩展行 198..203)的键码 id,即原版"快捷键标注"的取法:槽 &lt; 6 取功能号 20 + 槽,198..203 取 槽 − 172;
        /// 不是快捷格的槽号为 <see cref="UnboundKeyId"/>。
        /// </summary>
        public int KeyIdOfSkillSlot(int slot)
        {
            return KeyIdOfQuickCell(SkillSlotLayout.QuickCellOf(slot));
        }

        /// <summary>物品快捷键(序号 0..5,功能号 32..37)的键码 id;序号不在范围内为 <see cref="UnboundKeyId"/>。</summary>
        public int KeyIdOfItemQuick(int cell)
        {
            if (cell < 0 || cell >= QuickCellsPerRow)
            {
                return UnboundKeyId;
            }
            return KeyIdOf(ItemQuickFunctionFirst + cell);
        }

        /// <summary>某个功能号的文本标签(<see cref="HotkeyKeyId.LabelOf"/> 对 <see cref="KeyIdOf"/> 的结果);没有标签为 null。</summary>
        public string LabelOf(int function)
        {
            return HotkeyKeyId.LabelOf(KeyIdOf(function));
        }

        /// <summary>读作"无效 / 未绑定"(0x86)的功能号个数(样本里是 37)。</summary>
        public int UnboundCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _raw.Length; i++)
                {
                    if (NormalizeKeyId(_raw[i]) == UnboundKeyId)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>读作"空"(0x5E,线上 0xFFFF)的功能号个数。</summary>
        public int EmptyCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _raw.Length; i++)
                {
                    if (_raw[i] == RawEmpty)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }
}
