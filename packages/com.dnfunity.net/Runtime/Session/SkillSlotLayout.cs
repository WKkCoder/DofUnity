namespace Dnf.Net.Session
{
    /// <summary>
    /// 技能槽号(技能下行包 0/19 条目里的 u8 槽号)的分区,纯函数、不依赖任何会话状态。
    /// <para>
    /// 依据(T-D 报告 §3.1.1,服务端 <c>get_skillslot_group</c> 0x086049fc、<c>skill_move</c> 0x08604428 与客户端快捷栏绘制 0x004c92f0 读通,两侧一致【观】):
    /// 槽 0..5 是技能栏六格(热键 A S D F G H);6..197 是技能窗口的四页(每页 48 个),其中 138..149 是公会 / 固定区(<c>skill_move</c> 拒绝移动);
    /// <b>198..203 是扩展技能栏六格</b>(热键 Q W E R T Y);204 及以上无效(<c>skill_move</c> 返回 1)。
    /// 公会条目在线上写成 <c>0x8A + k</c>,0x8A 就是 138。
    /// </para>
    /// <para>
    /// 页号与 <c>.skl</c> 里 <c>[skill class]</c> 的对应没核对(T-D §5 U-4),所以这里只分"快捷格 / 页槽 / 公会区 / 无效",不分第几页。
    /// 本类在联网层,给 <see cref="SkillInfoParser"/> 的计数与探针行用;游戏侧(Play 层)要用同一套分区时自己写一份中立的,不引用联网层。
    /// </para>
    /// </summary>
    public static class SkillSlotLayout
    {
        /// <summary>技能栏格数(主行与扩展行各 6 个)。</summary>
        public const int QuickCellsPerRow = 6;

        /// <summary>主行第一格的槽号。</summary>
        public const int MainRowFirst = 0;

        /// <summary>主行最后一格的槽号。</summary>
        public const int MainRowLast = 5;

        /// <summary>技能窗口页槽的第一个槽号(紧接着主行)。</summary>
        public const int PageFirst = 6;

        /// <summary>技能窗口页槽的最后一个槽号(含公会 / 固定区)。</summary>
        public const int PageLast = 197;

        /// <summary>公会 / 固定区的第一个槽号(0x8A)。</summary>
        public const int GuildFirst = 0x8A;

        /// <summary>公会 / 固定区的最后一个槽号。</summary>
        public const int GuildLast = 149;

        /// <summary>扩展行第一格的槽号(0xC6)。</summary>
        public const int ExtensionRowFirst = 198;

        /// <summary>扩展行最后一格的槽号(0xCB)。</summary>
        public const int ExtensionRowLast = 203;

        /// <summary>第一个无效槽号;不小于它的槽号一律无效。</summary>
        public const int InvalidFrom = 204;

        /// <summary>
        /// 槽号对应的快捷格序号:主行 0..5 → 0..5,扩展行 198..203 → 6..11,其余 → -1。
        /// 序号加 20 恰好就是该格的热键功能号(主行 20..25,扩展行 26..31 即 <c>槽 − 172</c>;热键表见快捷键选项 0/452)。
        /// 入参是 int,方便调用方直接传别处算出来的任意整数。
        /// </summary>
        public static int QuickCellOf(int slot)
        {
            if (slot >= MainRowFirst && slot <= MainRowLast)
            {
                return slot - MainRowFirst;
            }
            if (slot >= ExtensionRowFirst && slot <= ExtensionRowLast)
            {
                return QuickCellsPerRow + (slot - ExtensionRowFirst);
            }
            return -1;
        }

        /// <summary>是否技能栏主行的格(0..5)。</summary>
        public static bool IsMainRowSlot(int slot)
        {
            return slot >= MainRowFirst && slot <= MainRowLast;
        }

        /// <summary>是否扩展行的格(198..203)。</summary>
        public static bool IsExtensionRowSlot(int slot)
        {
            return slot >= ExtensionRowFirst && slot <= ExtensionRowLast;
        }

        /// <summary>是否技能窗口的页槽(6..197,含公会 / 固定区)。</summary>
        public static bool IsPageSlot(int slot)
        {
            return slot >= PageFirst && slot <= PageLast;
        }

        /// <summary>是否公会 / 固定区的槽(138..149)。</summary>
        public static bool IsGuildSlot(int slot)
        {
            return slot >= GuildFirst && slot <= GuildLast;
        }

        /// <summary>是否有效槽号(0..203)。</summary>
        public static bool IsValidSlot(int slot)
        {
            return slot >= MainRowFirst && slot < InvalidFrom;
        }
    }
}
