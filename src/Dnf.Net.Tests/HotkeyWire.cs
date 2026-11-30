using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// 快捷键选项(0/452)语义层的合成夹具:手工拼 <c>u8 类型 + u32 0xBC + 94 × u16 + 4 字节尾</c>,期望的键码 id 一律写成字面量(T-D 报告 V6),
/// 不引产品里的默认键位表。报告里的"样本整表"没有逐项抄录(只说 94 项中 57 项有默认键),所以这里的"样本表"只含 V6 逐项写明的 20 个功能号,其余填 0x86。
/// </summary>
internal static class HotkeyWire
{
    /// <summary>表的项数。</summary>
    public const int Count = 94;

    /// <summary>读作"未绑定"的线上值。</summary>
    public const ushort Unbound = 0x86;

    /// <summary>读作"空"的线上值。</summary>
    public const ushort Empty = 0xFFFF;

    /// <summary>
    /// V6 的样本表:功能 6 = 0x50(Z)、7 = 0x0D(空格)、20..25 = 0x37 0x49 0x3a 0x3c 0x3d 0x3e(A S D F G H)、
    /// 26..31 = 0x47 0x4d 0x3b 0x48 0x4a 0x4f(Q W E R T Y)、32..37 = 46..51(1..6);其余 0x86。
    /// </summary>
    public static ushort[] SampleTable()
    {
        ushort[] table = new ushort[Count];
        for (int i = 0; i < Count; i++)
        {
            table[i] = Unbound;
        }
        table[6] = 0x50;
        table[7] = 0x0D;
        ushort[] skill = { 0x37, 0x49, 0x3a, 0x3c, 0x3d, 0x3e };
        ushort[] extension = { 0x47, 0x4d, 0x3b, 0x48, 0x4a, 0x4f };
        for (int i = 0; i < 6; i++)
        {
            table[20 + i] = skill[i];
            table[26 + i] = extension[i];
            table[32 + i] = (ushort)(46 + i);
        }
        return table;
    }

    /// <summary>0/452 的正文:类型字节、长度前缀 0xBC、<paramref name="table"/>(94 项)、4 字节尾。</summary>
    public static byte[] Body(int type, ushort[] table)
    {
        NoticePayloadBuilder b = new NoticePayloadBuilder().U8(type).U32(0xBC);
        foreach (ushort value in table)
        {
            b.U16(value);
        }
        return b.U32(0x5A3C96E1).ToArray();
    }

    /// <summary>经真实的 <see cref="HotkeyOptionParser"/> 解出 0/452,再建语义层。</summary>
    public static HotkeyBindings Bindings(ushort[] table, int type = 0)
    {
        Assert.True(HotkeyOptionParser.TryParse(Body(type, table), out HotkeyOptionNotice notice));
        return HotkeyBindings.From(notice);
    }
}
