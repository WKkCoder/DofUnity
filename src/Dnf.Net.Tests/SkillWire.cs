using Dnf.Net.Frame;

namespace Dnf.Net.Tests;

/// <summary>
/// 技能下行包(类 0、包号 19)的合成夹具:手工拼字节,独立于产品代码(不用产品的包号常量与解析器),读写两边同错时测试会失败。
/// 布局照 T-D 报告 §4.1:u16 sp + u8 n + n × 条目(u8 槽, u8 技能号, u8 等级, u8 指令字节数, 指令字节),PvE、PvP 各一块,再两个 u16 特殊点。
/// 取值全是编造的(技能号 1..254 之内的任意数,不对应任何真实角色);V1 是报告里"不含账号数据"的样本重构。
/// </summary>
internal static class SkillWire
{
    /// <summary>技能下行包的包号(字面量,不引产品常量)。</summary>
    public const int PacketId = 19;

    /// <summary>一个条目:槽号、技能号、等级、指令字节个数与指令字节。</summary>
    public static byte[] Entry(int slot, int skillId, int level, params int[] commandKeys)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(slot).U8(skillId).U8(level).U8(commandKeys.Length);
        foreach (int key in commandKeys)
        {
            b.U8(key);
        }
        return b.ToArray();
    }

    /// <summary>一个树块:u16 剩余技能点 + u8 个数(取条目数)+ 条目。</summary>
    public static byte[] Block(int sp, params byte[][] entries)
    {
        return BlockDeclaring(sp, entries.Length, entries);
    }

    /// <summary>个数字节写成 <paramref name="declared"/>(可以与实际条目数不符)的树块。</summary>
    public static byte[] BlockDeclaring(int sp, int declared, params byte[][] entries)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U16(sp).U8(declared);
        foreach (byte[] entry in entries)
        {
            b.Raw(entry);
        }
        return b.ToArray();
    }

    /// <summary>整包正文(不含包尾):PvE 块 + PvP 块 + 两个 u16 特殊技能点。</summary>
    public static byte[] Body(byte[] pve, byte[] pvp, int sfp2 = 0, int sfp3 = 0)
    {
        return new NoticePayloadBuilder().Raw(pve).Raw(pvp).U16(sfp2).U16(sfp3).ToArray();
    }

    /// <summary>
    /// T-D 报告 §6 的 V1:样本重构(不含账号数据)。三个主动技能在快捷格 0..2,五个被动落第 2 页(槽 102..106),
    /// 两棵树逐条相同,剩余技能点 60,特殊点 0 / 0;正文 80 字节。
    /// </summary>
    public static byte[] V1Body()
    {
        byte[][] entries =
        {
            Entry(0, 5, 1, 4), Entry(1, 46, 1, 4), Entry(2, 169, 1, 6),
            Entry(102, 181, 2), Entry(103, 182, 2), Entry(104, 184, 1), Entry(105, 179, 7), Entry(106, 174, 1),
        };
        return Body(Block(60, entries), Block(60, entries));
    }

    /// <summary>
    /// 一个怎么补零都读不通的正文:PvE 块声明 255 个条目,后面一个条目也没有(补零最多十几个字节,放不下 255 个条目)。
    /// 走会话加密的帧载荷会被补零到块长,所以别用"只有一两个字节"的载荷当读不通的样本:补零之后它可能恰好是个合法的空包。
    /// </summary>
    public static byte[] BrokenBody()
    {
        return new NoticePayloadBuilder().U16(5).U8(255).ToArray();
    }

    /// <summary>在正文后追加 4 字节包尾(合成的非零值,解析器不核对)。</summary>
    public static byte[] WithTail(byte[] body)
    {
        return ItemWire.InnerFramePayload(body);
    }

    /// <summary>类 0、包号 19 的解码帧,载荷是 <paramref name="body"/> 加 4 字节包尾。</summary>
    public static DecodedFrame Noti19(byte[] body)
    {
        return ItemWire.FrameOf(ItemWire.ClassNoti, PacketId, WithTail(body));
    }

    /// <summary>类 0、包号 19 的解码帧,载荷原样(不加包尾),用来造读不通的包。</summary>
    public static DecodedFrame Noti19Raw(byte[] payload)
    {
        return ItemWire.FrameOf(ItemWire.ClassNoti, PacketId, payload);
    }

    /// <summary>类 0 的 0/19 在线上的形态:直连帧(包尾 + 补零),给走会话加密的进城脚本用。</summary>
    public static byte[] Noti19Wire(byte[] body)
    {
        return DungeonEntryWire.Notice(PacketId, ItemWire.DirectFramePayload(body, PacketId));
    }
}
