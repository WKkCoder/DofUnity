using Dnf.Net.Frame;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 一次整包读失败的结构信息(只给诊断用,<b>不含任何载荷内容</b>):条目级故障类型,以及解析器放弃时读取游标在载荷里的偏移。
    /// <para>
    /// 各物品类解析器的 internal 重载在返回假时填写它(返回真时是 <c>default</c>:两项都没有值),
    /// <see cref="ItemSyncParser"/> 据此给被整包拒绝的帧记一条 <see cref="ItemRejectedFrame"/>。
    /// 旧的公开签名委托这些重载并丢弃本结构,行为与读失败前后的游标无关。
    /// </para>
    /// <para>
    /// 偏移的依据:<see cref="PacketReader"/> 读不动时不前进,所以解析器返回假之后读取器的 <see cref="PacketReader.Position"/>
    /// 就是"最后一次成功读取的末尾"(下一个读不出来的字段的起点);它是诊断提示,不是"出错字段"的精确定位。
    /// 载荷为 null(没有读取器)时没有偏移。
    /// </para>
    /// </summary>
    internal readonly struct ItemReadFailure
    {
        internal ItemReadFailure(ItemEntryFault? fault, int? offset)
        {
            Fault = fault;
            Offset = offset;
        }

        /// <summary>条目级故障类型(<see cref="ItemEntryReader"/> 给出的);不是条目读不通引起的整包拒绝(数量对不上、字段缺失等)为 null。</summary>
        internal ItemEntryFault? Fault { get; }

        /// <summary>解析器放弃时读取游标在载荷里的偏移;拿不到(载荷为 null)时为 null。</summary>
        internal int? Offset { get; }

        /// <summary>
        /// 取读取器当前游标作偏移;<paramref name="fault"/> 为 <see cref="ItemEntryFault.None"/>(没有条目级故障)时 <see cref="Fault"/> 为 null。
        /// </summary>
        internal static ItemReadFailure At(PacketReader reader, ItemEntryFault fault = ItemEntryFault.None)
        {
            return new ItemReadFailure(
                fault == ItemEntryFault.None ? (ItemEntryFault?)null : fault,
                reader != null ? reader.Position : (int?)null);
        }
    }
}
