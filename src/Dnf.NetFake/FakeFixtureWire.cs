using Dnf.Net.Session;
using Dnf.Net.Tests;

namespace Dnf.NetFake;

/// <summary>
/// 第一个角色"夹具"(<see cref="FakeCharacterDef.Equips"/>、<see cref="FakeCharacterDef.Skills"/>、<see cref="FakeCharacterDef.PveRemainSp"/>)的字节构造:
/// 角色列表里的紧凑装备表、进城后"自己的详细视图"(NOTI/2 模式 1)、技能下行包(NOTI/19)。
/// 与 <see cref="FakeWireCodec"/> 同风格:用 <c>NoticePayloadBuilder</c> 按读序手拼小端字节,不借用 Net 层的写入代码;号码只被编进帧,不查任何目录。
/// <para>
/// 字节布局的依据是 Net 层解析器的读序(<c>EquipListReader</c>、<c>ItemEntryReader</c>、<c>UserInfoViewParser</c>、<c>SkillInfoParser</c>,
/// 它们引的是服务端写入器与客户端读取器的静态读码,T-D 报告 §2.3、§3.1)。<b>没有真包印证的字节</b>(自己的视图里装扮记录的 30 + 4 字节块、
/// 统计块与各占位字段的取值、技能条目的指令字节)一律写 0 或最小形态,对应的测试名带 <c>Assumed</c>。
/// </para>
/// <para>
/// 一个夹具选项都没给时(<c>Equips</c>、<c>Skills</c> 为空)这里什么也不产生:紧凑装备表恰是旧的一个 0 字节,<see cref="BuildEntryFrames"/> 返回空表。
/// </para>
/// </summary>
public static class FakeFixtureWire
{
    /// <summary>角色列表紧凑装备表只写槽 0..11(与公共视图读取器的上限一致;真服的写入循环上界是 12)。</summary>
    public const int CompactMaxSlot = 11;

    /// <summary>自己的视图装备表里宿主认的最大槽号(0..21;22 起的宠物与神器宿主不用,这里不造)。</summary>
    public const int SelfViewMaxSlot = 21;

    /// <summary>详细记录里带两个装扮块的最大槽号(槽 0..9 是时装;进城解析没有物品类型回调时解析器就按槽位这么近似)。</summary>
    public const int AvatarMaxSlot = 9;

    /// <summary>每棵技能树最多写几条(个数是一个字节)。</summary>
    public const int MaxSkillEntries = 255;

    /// <summary>PvP 干扰树的特殊点(PvE 树的特殊点恒为 0,所以两者不同)。</summary>
    public const ushort DistractorPvpSpecialPoints = 3;

    // PvP 干扰树的槽号(升序,分别落在主行第一格、页槽、扩展行第一格)与等级:技能号不固定,见 BuildDistractor
    private static readonly byte[] DistractorSlots = { 0, 6, 198 };
    private static readonly byte[] DistractorLevels = { 7, 8, 9 };

    /// <summary>
    /// 进城窗口里夹具要多发的帧,按真服的先后:先技能包 0/19(有 <c>Skills</c> 才发),再自己的详细视图 0/2 模式 1(有 <c>Equips</c> 才发)。
    /// 两样都没有(没给任何夹具选项)返回空表;参数为 null 也返回空表。
    /// </summary>
    public static IReadOnlyList<(ushort PacketId, byte[] Payload)> BuildEntryFrames(FakeCharacterDef character)
    {
        var frames = new List<(ushort PacketId, byte[] Payload)>();
        if (character == null)
        {
            return frames;
        }
        if (character.Skills.Count > 0)
        {
            frames.Add(((ushort)SkillInfoParser.PacketId, BuildSkillInfo(character)));
        }
        if (character.Equips.Count > 0)
        {
            frames.Add(((ushort)UserInfoViewParser.PacketId, BuildSelfView(character)));
        }
        return frames;
    }

    /// <summary>
    /// 角色列表里一个角色的紧凑装备表:<c>u8 个数 n + n × 22 字节</c>,只写槽 ≤ <see cref="CompactMaxSlot"/> 的穿着(其余只出现在自己的视图里),按槽号升序;
    /// 没有穿着时恰是一个 0 字节(与夹具出现之前的写法一字不差)。每条 22 字节:
    /// <c>u8 槽号, u32 物品号, u32 长度 4 + 4 个 0(装扮扩展信息,占位), u8 packed = 0(强化 0、未增幅), u32 清除装扮 = 0, u32 附魔索引 = 0</c>。
    /// </summary>
    public static byte[] BuildCompactEquipList(FakeCharacterDef character)
    {
        List<FakeEquipEntry> list = SortedEquips(character).Where(e => e.Slot <= CompactMaxSlot).ToList();
        var b = new NoticePayloadBuilder().U8(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            b.U8(list[i].Slot).U32(list[i].ItemId)
                .U32(4).U32(0u)
                .U8(0)
                .U32(0u)
                .U32(0u);
        }
        return b.ToArray();
    }

    /// <summary>
    /// 进城后"自己的详细视图"(类 0、包号 2,模式 1):
    /// <c>u8 1, u16 个数 1, u16 X(= 角色 uid,占位), u32 Y = 0, u32 统计块长度 = 0(没有统计块), u8 统计块后的字节 = 0, u8 n + n × 详细记录</c>,
    /// 到装备表为止(解析器读完装备表就停,表之后的非物品字段宿主不读,这里不造)。记录按槽号升序,槽 0..21 全部写出;
    /// 详细记录 = <c>u8 槽号, u32 物品号, u32 data = 0, u8 ext1 = 0, u16 耐久 = 0, u32 清除装扮 = 0, u32 附魔索引 = 0, u8 增幅类型 = 0, u16 增幅值 = 0,
    /// [槽 ≤ 9:u32 30 + 30 个 0, u32 4 + 4 个 0], u8 C3 个数 = 0, u8 随机选项个数 = 0, u8 分离升级 = 0, u8 交易限制 = 0</c>
    /// (27 字节,时装槽 69 字节)。
    /// </summary>
    public static byte[] BuildSelfView(FakeCharacterDef character)
    {
        List<FakeEquipEntry> list = SortedEquips(character);
        var b = new NoticePayloadBuilder()
            .U8(1)
            .U16(1)
            .U16(character.Uid).U32(0u)
            .U32(0u)
            .U8(0)
            .U8(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            AppendDetailedEntry(b, list[i]);
        }
        return b.ToArray();
    }

    /// <summary>
    /// 技能下行包(类 0、包号 19):<c>u16 PvE 剩余点, u8 n0, n0 × 条目, u16 PvP 剩余点, u8 n1, n1 × 条目, u16 PvE 特殊点 = 0, u16 PvP 特殊点 = 3</c>,
    /// 条目 = <c>u8 槽号, u8 技能号, u8 等级, u8 指令字节数 = 0</c>(夹具不造指令字节),PvE 条目按槽号升序,没有包尾字节。
    /// <para>
    /// 之后固定带一棵 <b>PvP 干扰树</b>(没有选项),专门让"宿主误读了 PvP 块"现形:剩余点 = PvE 剩余点 + 1(u16 回绕,恒不等),特殊点 3(PvE 为 0),
    /// 条目 3 条(槽 0 主行第一格、槽 6 页槽、槽 198 扩展行第一格,等级 7、8、9),技能号取 <b>PvE 树里没有出现过的最大的三个号</b>(从 255 往下找),
    /// 所以与 PvE 树任何技能号都不重叠;只剩不到三个空号时少写(全占满则 PvP 树为空)。
    /// </para>
    /// 没有技能夹具时不该调用(没有 <c>--skill</c> 就不发 0/19):抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    public static byte[] BuildSkillInfo(FakeCharacterDef character)
    {
        if (character.Skills.Count == 0)
        {
            throw new InvalidOperationException("没有技能夹具时不发技能包 0/19");
        }
        if (character.Skills.Count > MaxSkillEntries)
        {
            throw new ArgumentOutOfRangeException(nameof(character), "技能树条数是一个字节,至多 " + MaxSkillEntries + " 条");
        }

        List<FakeSkillEntry> pve = character.Skills.OrderBy(s => s.Slot).ToList();
        int pvpSp = (character.PveRemainSp + 1) & 0xFFFF;
        var b = new NoticePayloadBuilder().U16(character.PveRemainSp);
        AppendTree(b, pve);
        b.U16(pvpSp);
        AppendTree(b, BuildDistractor(pve));
        b.U16(0).U16(DistractorPvpSpecialPoints);
        return b.ToArray();
    }

    private static List<FakeEquipEntry> SortedEquips(FakeCharacterDef character)
    {
        List<FakeEquipEntry> list = character.Equips.OrderBy(e => e.Slot).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Slot > SelfViewMaxSlot)
            {
                throw new ArgumentOutOfRangeException(nameof(character), "装备槽号至多 " + SelfViewMaxSlot + "(宿主不认更大的槽)");
            }
        }
        return list;
    }

    private static void AppendDetailedEntry(NoticePayloadBuilder b, FakeEquipEntry equip)
    {
        b.U8(equip.Slot).U32(equip.ItemId)
            .U32(0u)
            .U8(0)
            .U16(0)
            .U32(0u)
            .U32(0u)
            .U8(0).U16(0);
        if (equip.Slot <= AvatarMaxSlot)
        {
            b.U32(30).Raw(new byte[30]).U32(4).Raw(new byte[4]);
        }
        b.U8(0).U8(0).U8(0).U8(0);
    }

    private static void AppendTree(NoticePayloadBuilder b, List<FakeSkillEntry> entries)
    {
        b.U8(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            b.U8(entries[i].Slot).U8(entries[i].SkillId).U8(entries[i].Level).U8(0);
        }
    }

    // 干扰树:技能号从 255 往下,跳过 PvE 树用过的号,依次给槽 0、6、198(升序)
    private static List<FakeSkillEntry> BuildDistractor(List<FakeSkillEntry> pve)
    {
        var used = new HashSet<int>(pve.Select(s => (int)s.SkillId));
        var tree = new List<FakeSkillEntry>();
        for (int id = 255; id >= 1 && tree.Count < DistractorSlots.Length; id--)
        {
            if (used.Contains(id))
            {
                continue;
            }
            int k = tree.Count;
            tree.Add(new FakeSkillEntry(DistractorSlots[k], (byte)id, DistractorLevels[k]));
        }
        return tree;
    }
}
