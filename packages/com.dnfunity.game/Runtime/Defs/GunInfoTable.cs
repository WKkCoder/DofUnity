using System;
using System.Collections.Generic;
using Dnf.Data;

// 本项目自己的设计(G-2,神枪手线第 2 件):枪手各把枪的射击资料表(etc/gunnerdefaultguninfo.etc)。
// 行的结构取自本机数据的观察(不是原生读码的结果):一把枪一行,先是武器的 [sub type](0 到 4 对应五种枪),再是 [integer] 块的十个整数,最后是 [string] 块的七个字符串;
// 七个字符串的含义取自它们的内容(前三个是三份 .ptl,文件名分别带上、下、跳,后四个是声音标签),也是推断;十个整数按原样存着(RawInts)。
// G-2b 起,跳射用到的六个整数有了名字(位置与含义来自台账 E-517 第 (2) 条的原生读码结果,取值不入库):
// [1] 每次起跳最多几发、[2] 跳射冲量、[3] 开火延迟 tA(毫秒量级)、[4] 开火后到可接下一发的间隔、[5] 收枪动画的千分速度基数、[9] 挥击(起手)动画的千分速度基数;
// M3a 起地面普攻的 5 步链再用到 [0] 连发长度参数(一次连发里"普通发"的个数 = max(1, [0] − 2),另加 1 发终结弹,同条 (2)(3));
// 其余三个([6]、[7]、[8])仍只存着、不解释(技能系数等不在射击范围内)。
namespace Dnf.Game
{
    /// <summary>
    /// 枪手资料表里的一行:一种枪的射击资料。字符串槽的顺序是:上射 .ptl、下射 .ptl、跳射 .ptl、开枪声 A、开枪声 B、命中声、爆头命中声
    /// (空串与缺项一律读成 null;路径与标签都按文件里写的原样给出,路径是 PVF 根目录下的完整路径)。
    /// <see cref="RawInts"/> 是 [integer] 块里的整数,按文件里的顺序原样存着,不截断、不补齐;射击用到的七个([0] 与跳射的六个)另有具名读取(<see cref="BurstLength"/>、<see cref="MaxJumpShots"/> 等,越界为 null)。
    /// </summary>
    public sealed class GunInfoRow
    {
        public const int UpSlot = 0;
        public const int DownSlot = 1;
        public const int JumpSlot = 2;
        public const int FireSoundASlot = 3;
        public const int FireSoundBSlot = 4;
        public const int HitSoundSlot = 5;
        public const int HeadHitSoundSlot = 6;

        /// <summary>连发长度参数在整数块里的位置(E-517 第 (2) 条的 [0];地面一次连发里普通发的个数 = max(1, 它 − 2),再加一发终结弹)。</summary>
        public const int BurstLengthIndex = 0;

        /// <summary>每次起跳最多几发(L)在整数块里的位置(E-517 第 (2) 条的 [1])。</summary>
        public const int MaxJumpShotsIndex = 1;

        /// <summary>跳射冲量的位置([2]):水平反冲速度的大小,也是垂直速度公式里的加数。</summary>
        public const int JumpImpulseIndex = 2;

        /// <summary>开火延迟 tA 的位置([3],毫秒量级,还要乘攻速倍率)。</summary>
        public const int FireDelayIndex = 3;

        /// <summary>开火后到可接下一发的间隔的位置([4],毫秒量级,同一个倍率;tB = tA + 它)。</summary>
        public const int FireGapIndex = 4;

        /// <summary>收枪(与换弹)动画的千分速度基数的位置([5])。</summary>
        public const int HolsterSpeedIndex = 5;

        /// <summary>挥击(跳射的起手)动画的千分速度基数的位置([9])。</summary>
        public const int SwingSpeedIndex = 9;

        private readonly IReadOnlyList<string> _strings;

        public GunInfoRow(int subType, IReadOnlyList<int> rawInts, IReadOnlyList<string> strings)
        {
            SubType = subType;
            RawInts = rawInts ?? Array.Empty<int>();
            _strings = strings ?? Array.Empty<string>();
        }

        /// <summary>武器的 [sub type]。</summary>
        public int SubType { get; }

        /// <summary>[integer] 块里的整数,原样。没有这个块是空表。</summary>
        public IReadOnlyList<int> RawInts { get; }

        /// <summary>上射(向上开枪)的 .ptl。</summary>
        public string UpParticle => StringAt(UpSlot);

        /// <summary>下射(向下开枪)的 .ptl。</summary>
        public string DownParticle => StringAt(DownSlot);

        /// <summary>跳跃射击(空中按攻击键)的 .ptl。</summary>
        public string JumpParticle => StringAt(JumpSlot);

        /// <summary>开枪声 A(audio.xml 的标签)。</summary>
        public string FireSoundA => StringAt(FireSoundASlot);

        /// <summary>开枪声 B。</summary>
        public string FireSoundB => StringAt(FireSoundBSlot);

        /// <summary>子弹命中的声音(现在没有人用,只存着)。</summary>
        public string HitSound => StringAt(HitSoundSlot);

        /// <summary>子弹爆头命中的声音(现在没有人用,只存着)。</summary>
        public string HeadHitSound => StringAt(HeadHitSoundSlot);

        /// <summary>整数块里第 <paramref name="index"/> 个整数;整数不够长(越界、负下标)是 null——调用方据此"这把枪不射击",不抛异常。</summary>
        public int? IntAt(int index)
        {
            return (uint)index < (uint)RawInts.Count ? RawInts[index] : (int?)null;
        }

        /// <summary>连发长度参数(地面连发的普通发个数 = max(1, 它 − 2));整数不够长为 null。</summary>
        public int? BurstLength => IntAt(BurstLengthIndex);

        /// <summary>每次起跳最多几发(L);整数不够长为 null。</summary>
        public int? MaxJumpShots => IntAt(MaxJumpShotsIndex);

        /// <summary>跳射冲量;整数不够长为 null。</summary>
        public int? JumpImpulse => IntAt(JumpImpulseIndex);

        /// <summary>开火延迟 tA 的基数(毫秒量级);整数不够长为 null。</summary>
        public int? FireDelayMs => IntAt(FireDelayIndex);

        /// <summary>开火后到可接下一发的间隔的基数(毫秒量级);整数不够长为 null。</summary>
        public int? FireGapMs => IntAt(FireGapIndex);

        /// <summary>收枪动画的千分速度基数;整数不够长为 null。</summary>
        public int? HolsterSpeedBase => IntAt(HolsterSpeedIndex);

        /// <summary>挥击(起手)动画的千分速度基数;整数不够长为 null。</summary>
        public int? SwingSpeedBase => IntAt(SwingSpeedIndex);

        /// <summary>第 <paramref name="slot"/> 个字符串;越界与空串是 null。</summary>
        public string StringAt(int slot)
        {
            return (uint)slot < (uint)_strings.Count && !string.IsNullOrEmpty(_strings[slot]) ? _strings[slot] : null;
        }
    }

    /// <summary>
    /// etc/gunnerdefaultguninfo.etc:枪手每种枪(武器的 [sub type])的射击资料(<see cref="GunInfoRow"/>)。
    /// 缺文件、缺某一行、某一行缺块或缺槽都不抛异常,也不记失败:对应的那把枪读不到行(<see cref="Row"/> 为 null)或读不到跳射 .ptl(<see cref="GunInfoRow.JumpParticle"/> 为 null),
    /// 调用方据此"这把枪不射击"。同一个 [sub type] 写了多行时取第一行(与本项目别的表"先到先得"的读法一致)。数据是原版的,不入库。
    /// </summary>
    public sealed class GunInfoTable
    {
        public const string Path = "etc/gunnerdefaultguninfo.etc";

        private readonly Dictionary<int, GunInfoRow> _bySubType = new Dictionary<int, GunInfoRow>();
        private readonly List<GunInfoRow> _rows = new List<GunInfoRow>();

        public GunInfoTable(IEnumerable<GunInfoRow> rows)
        {
            if (rows == null)
            {
                return;
            }
            foreach (GunInfoRow row in rows)
            {
                if (row != null && !_bySubType.ContainsKey(row.SubType))
                {
                    _bySubType.Add(row.SubType, row);
                    _rows.Add(row);
                }
            }
        }

        /// <summary>没有一行的空表。</summary>
        public static GunInfoTable Empty => new GunInfoTable(null);

        /// <summary>行数。</summary>
        public int Count => _rows.Count;

        /// <summary>全部的行,按文件里的顺序(重复的 [sub type] 只留第一行)。</summary>
        public IReadOnlyList<GunInfoRow> Rows => _rows;

        /// <summary>武器 [sub type] 对应的行;没有这一行返回 null。</summary>
        public GunInfoRow Row(int subType)
        {
            return _bySubType.TryGetValue(subType, out GunInfoRow row) ? row : null;
        }

        /// <summary>
        /// 读 etc/gunnerdefaultguninfo.etc 的脚本行;<paramref name="lines"/> 为 null 返回空表。
        /// 每个 <c>[sub type]</c> 开一行(它后面没有整数的那一行连同它的块一起丢掉),到下一个 <c>[sub type]</c> 为止:
        /// 第一个 <c>[integer]</c> 块给 <see cref="GunInfoRow.RawInts"/>,第一个 <c>[string]</c> 块给字符串槽;没写的块就是空。
        /// </summary>
        public static GunInfoTable Parse(ScriptLine[] lines)
        {
            if (lines == null)
            {
                return Empty;
            }
            var rows = new List<GunInfoRow>();
            bool open = false;
            int subType = 0;
            List<int> ints = null;
            List<string> strings = null;
            foreach (ScriptLine line in lines)
            {
                if (line.Tag == null)
                {
                    continue;
                }
                if (line.TagIs("[sub type]"))
                {
                    if (open)
                    {
                        rows.Add(new GunInfoRow(subType, ints, strings));
                    }
                    List<int> head = line.Ints();
                    open = head.Count > 0;
                    subType = open ? head[0] : 0;
                    ints = null;
                    strings = null;
                }
                else if (open && ints == null && line.TagIs("[integer]"))
                {
                    ints = line.Ints();
                }
                else if (open && strings == null && line.TagIs("[string]"))
                {
                    strings = Strings(line);
                }
            }
            if (open)
            {
                rows.Add(new GunInfoRow(subType, ints, strings));
            }
            return new GunInfoTable(rows);
        }

        private static List<string> Strings(ScriptLine line)
        {
            var list = new List<string>(line.Values.Length);
            foreach (ScriptValue v in line.Values)
            {
                if (v.Kind == ScriptValueKind.String)
                {
                    list.Add(v.Text ?? string.Empty);
                }
            }
            return list;
        }
    }
}
