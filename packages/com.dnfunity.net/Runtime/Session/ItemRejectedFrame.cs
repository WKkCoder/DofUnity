using Dnf.Net.Frame;

namespace Dnf.Net.Session
{
    /// <summary>被整包拒绝的物品类帧为什么被拒;与 <see cref="ItemSyncSnapshot.FramesMalformed"/>、<see cref="ItemSyncSnapshot.FramesKindUnresolved"/> 两个计数同一口径。</summary>
    public enum ItemFrameRejectReason
    {
        /// <summary>
        /// 读不通:载荷被截断或错位、条数对不上剩余字节、条目级故障、空间号不支持、货币槽对不上等(只计入 <see cref="ItemSyncSnapshot.FramesMalformed"/>)。
        /// 其中"空间号不支持"(<see cref="ItemParseStatus.UnsupportedSpace"/>)与其它读不通同样归在这里。
        /// </summary>
        Malformed = 1,

        /// <summary>
        /// 需要物品类型而没有判定回调(或回调回答不认识),整包被拒绝(宠物栏包、身上装备增量里的非删除条目);没注入 <see cref="IItemKindResolver"/> 时的预期行为
        /// (同时计入 <see cref="ItemSyncSnapshot.FramesMalformed"/> 与 <see cref="ItemSyncSnapshot.FramesKindUnresolved"/>)。
        /// </summary>
        KindUnresolved = 2,
    }

    /// <summary>
    /// 一帧被整包拒绝的物品类帧的<b>结构信息</b>(纯诊断):类别、包号、解码后载荷长度、拒绝原因,
    /// 以及拿得到时的空间号、条目级故障类型与读取失败偏移。
    /// <b>不含</b>载荷内容、物品号、槽号、数值、名字或唯一号,所以可以原样出现在探针输出里。
    /// 由 <see cref="ItemSyncParser"/> 在整包被拒绝时记录,见 <see cref="ItemSyncSnapshot.RejectedFrames"/>;不可变,构造入口只给解析器。
    /// </summary>
    public sealed class ItemRejectedFrame
    {
        internal ItemRejectedFrame(
            PacketClass packetClass,
            int packetId,
            int payloadLength,
            ItemFrameRejectReason reason,
            int? spaceId,
            ItemEntryFault? fault,
            int? failureOffset)
        {
            PacketClass = packetClass;
            PacketId = packetId;
            PayloadLength = payloadLength;
            Reason = reason;
            SpaceId = spaceId;
            Fault = fault;
            FailureOffset = failureOffset;
        }

        /// <summary>帧的包类别(物品类帧只有类 0 通知与类 1 命令两种会被记录)。</summary>
        public PacketClass PacketClass { get; }

        /// <summary>包号。</summary>
        public int PacketId { get; }

        /// <summary>解码后的载荷字节数(直发帧含 4 字节包序尾与补零,与解析器看到的一致);载荷为 null 时为 0。</summary>
        public int PayloadLength { get; }

        /// <summary>被整包拒绝的原因。</summary>
        public ItemFrameRejectReason Reason { get; }

        /// <summary>
        /// 空间号:只对物品空间包(NOTI/13)与物品增量包(NOTI/14)、且载荷至少有一个字节(空间字节可读)时有值,就是载荷的第一个字节
        /// (不管它是不是受支持的空间号);其它帧为 null。
        /// </summary>
        public int? SpaceId { get; }

        /// <summary>
        /// 条目级故障类型:只有"某个物品条目读不通"(<see cref="ItemEntryReader"/> 给出故障)的拒绝才有值;
        /// 数量对不上、字段缺失、空间号不支持等不是条目故障的拒绝为 null。
        /// </summary>
        public ItemEntryFault? Fault { get; }

        /// <summary>
        /// 解析器放弃时读取游标在载荷里的偏移(诊断提示,含义见 <see cref="ItemReadFailure"/>);载荷为 null 时为 null。
        /// </summary>
        public int? FailureOffset { get; }
    }
}
