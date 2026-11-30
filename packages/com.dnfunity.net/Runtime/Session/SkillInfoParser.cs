using System.Collections.Generic;
using Dnf.Net.Frame;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 技能下行包(类 0、包号 19,服务端 <c>CUser::send_skill_info</c> 0x0866c46a)解析器。纯函数,任何畸形输入都只返回假并给出状态,不抛异常、不越界。
    /// <para>
    /// 布局(小端,T-D 报告 §3.1 / §4.1【读码 + 抓帧】):
    /// <c>u16 sp0, u8 n0, n0 × 条目, u16 sp1, u8 n1, n1 × 条目, u16 sfp2, u16 sfp3, 尾部</c>;
    /// 条目 = <c>u8 槽号, u8 技能号, u8 等级, u8 ncmd, ncmd × u8 指令字节</c>(4 + ncmd 字节);
    /// 公会条目线上就是普通条目(槽号 <c>0x8A + k</c>、<c>ncmd = 0</c>),计入 n0 / n1,没有单独的线上形态。
    /// 载荷末尾另有 4 字节包尾校验与会话加密补的零,按本层既有惯例"读完即停、剩余只计数"(<see cref="SkillInfoNotice.TrailingByteCount"/>)。
    /// </para>
    /// <para>
    /// 整包拒绝(<see cref="SkillInfoParseStatus.Malformed"/>):载荷为空;任何一项读不全(只有 sp0 没有 n0、条目少于声明的个数、
    /// <c>ncmd</c> 超出剩余字节、缺少末尾的 sfp);不给部分结果。
    /// </para>
    /// <para>
    /// 宽容(解析成功,只计数,见 <see cref="SkillTreeBlock"/>):槽号 ≥ 204 的条目照样保留并计数;同一槽号出现多次以后者为准并计数;
    /// 等级 0 的条目保留并计数;尾部多余字节计入 <see cref="SkillInfoNotice.TrailingByteCount"/>。
    /// <b>不假定等级上限</b>(u8 原样存取);<b>不解释指令字节</b>(含义未读通,T-D §5 U-3);<b>不假定两棵树相同</b>。
    /// </para>
    /// </summary>
    public static class SkillInfoParser
    {
        /// <summary>技能下行包的包号(类 0)。</summary>
        public const int PacketId = 19;

        /// <summary>
        /// 解析。成功时返回真、<paramref name="status"/> 为 <see cref="SkillInfoParseStatus.Ok"/>;
        /// 失败时返回假、<paramref name="notice"/> 为 null、<paramref name="status"/> 为 <see cref="SkillInfoParseStatus.Malformed"/>。
        /// </summary>
        public static bool TryParse(byte[] payload, out SkillInfoNotice notice, out SkillInfoParseStatus status)
        {
            notice = null;
            status = SkillInfoParseStatus.Malformed;
            if (payload == null)
            {
                return false;
            }

            PacketReader reader = new PacketReader(payload);
            if (!reader.TryGetUShort(out ushort pveRemainSp) || !TryReadBlock(reader, out SkillTreeBlock pve))
            {
                return false;
            }
            if (!reader.TryGetUShort(out ushort pvpRemainSp) || !TryReadBlock(reader, out SkillTreeBlock pvp))
            {
                return false;
            }
            if (!reader.TryGetUShort(out ushort pveSpecialPoints) || !reader.TryGetUShort(out ushort pvpSpecialPoints))
            {
                return false;
            }

            notice = new SkillInfoNotice(pveRemainSp, pvpRemainSp, pveSpecialPoints, pvpSpecialPoints, pve, pvp, reader.Remaining);
            status = SkillInfoParseStatus.Ok;
            return true;
        }

        // 一个树块:u8 个数 n + n 个条目。条目一个个读,哪一条读不全就整块失败(声明的个数放不下也是这样发现的,不预先按个数分配)。
        // 同一槽号后出现的顶掉先出现的:被顶掉的位置先留空,读完再压紧,留下的条目保持线上次序。
        private static bool TryReadBlock(PacketReader reader, out SkillTreeBlock block)
        {
            block = null;
            if (!reader.TryGetByte(out byte declared))
            {
                return false;
            }

            List<SkillInfoEntry> read = new List<SkillInfoEntry>();
            int[] indexOfSlot = new int[256];
            for (int i = 0; i < indexOfSlot.Length; i++)
            {
                indexOfSlot[i] = -1;
            }

            int duplicates = 0;
            for (int i = 0; i < declared; i++)
            {
                if (!TryReadEntry(reader, out SkillInfoEntry entry))
                {
                    return false;
                }
                int earlier = indexOfSlot[entry.Slot];
                if (earlier >= 0)
                {
                    read[earlier] = null;
                    duplicates++;
                }
                indexOfSlot[entry.Slot] = read.Count;
                read.Add(entry);
            }

            List<SkillInfoEntry> kept = new List<SkillInfoEntry>(read.Count - duplicates);
            for (int i = 0; i < read.Count; i++)
            {
                if (read[i] != null)
                {
                    kept.Add(read[i]);
                }
            }
            block = new SkillTreeBlock(kept.ToArray(), declared, duplicates);
            return true;
        }

        private static bool TryReadEntry(PacketReader reader, out SkillInfoEntry entry)
        {
            entry = null;
            if (!reader.TryGetByte(out byte slot)
                || !reader.TryGetByte(out byte skillId)
                || !reader.TryGetByte(out byte level)
                || !reader.TryGetByte(out byte commandCount))
            {
                return false;
            }

            // TryGetBinary 对 0 个字节算失败,没有指令字节的条目不能走它。
            byte[] keys = new byte[0];
            if (commandCount > 0 && !reader.TryGetBinary(commandCount, out keys))
            {
                return false;
            }
            entry = new SkillInfoEntry(slot, skillId, level, keys);
            return true;
        }
    }
}
