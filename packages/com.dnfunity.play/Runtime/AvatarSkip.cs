using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dnf.Game;

// 本项目自己的设计(S-4):联网主角的外观对账(OnlineLookReport)只有计数,不说"为什么跳过"。真服第一次进城,服务端下发的 10 件时装只画出 1 件,
// 日志里没有原因,没法判断是系统性的还是个别件。这里放"跳过原因"的数据:一个枚举(卡在哪一关)和一个只读结构(部位、原因、图层数、缺图数……)。
// 只含枚举与整数,不含物品编号、路径、层名、名字与载荷内容,可以直接写日志(日志行见 OnlineTownLog.LookWhy)。
// 纯诊断:不参与"画不画得出来"的判定(判定仍是 OnlineLook.TryReadAvatar / TryReadWeapon 里原来的那几个调用)。
namespace Dnf.Play
{
    /// <summary>
    /// 一件服务端下发的时装或武器没有被画出来时,卡在哪一关。检查的先后与 <see cref="OnlineLook.TryReadAvatar"/>、<see cref="OnlineLook.TryReadWeapon"/> 里的判定逐关对应。
    /// 只在末尾追加,已有的取值不改(日志里写的是 <see cref="AvatarSkip.ReasonToken"/> 的小写词,不写数值)。
    /// </summary>
    public enum AvatarSkipReason
    {
        /// <summary>没有跳过(画得出来)。日志词 <c>none</c>。</summary>
        None = 0,

        /// <summary>读不出来:路径为空、没有衣柜(底座读不出)、脚本不存在(<c>AvatarItem.Read</c> 返回 null)、读脚本时抛格式错误。日志词 <c>read</c>。</summary>
        ReadFailed = 1,

        /// <summary>脚本的 <c>[equipment type]</c> 对应的部位与槽号不一致(武器:脚本不是 <c>[weapon]</c>)。日志词 <c>part</c>。</summary>
        WrongPart = 2,

        /// <summary>本职业的 <c>[animation job]</c> 块里没有 <c>[variation]</c>(没有本职业的块也是这种情形)。日志词 <c>novariation</c>。</summary>
        NoVariation = 3,

        /// <summary>非皮肤件:有 <c>[variation]</c>,但图层为 0。日志词 <c>nolayers</c>。</summary>
        NoLayers = 4,

        /// <summary>非皮肤件:有图层,但某些图层的第 0 帧读不出(图片缺)。日志词 <c>image</c>。</summary>
        MissingImage = 5,

        /// <summary>皮肤件:它指向的皮肤图片读不出。日志词 <c>skinimage</c>。</summary>
        MissingSkinImage = 6,

        /// <summary>副本里的换装规则(<see cref="IAvatarLookRule"/>)不让穿。日志词 <c>rule</c>。</summary>
        RuleRejected = 7,

        /// <summary>前面每一关都过了,衣柜的 <c>Wear</c> 仍返回 false(防御性,正常不会出现)。日志词 <c>wear</c>。</summary>
        WearRefused = 8,
    }

    /// <summary>
    /// 一件服务端下发的时装或武器的"跳过原因"(只读):哪个部位、卡在哪一关,以及这一关的几个整数(图层数、缺图数、脚本里的实际部位、哪些职业有 <c>[variation]</c>)。
    /// 只有枚举与整数,不含物品编号、路径、层名与名字。<see cref="ToString"/> 就是日志行 <c>event=lookwhy </c> 之后的那一段(与 <see cref="OnlineLookReport.ToString"/> 同风格)。
    /// </summary>
    public readonly struct AvatarSkip : IEquatable<AvatarSkip>
    {
        /// <summary>武器的"部位号"(与 <see cref="EquipmentParts.Weapon"/> 相同,排在时装部位 0 到 9 之后);日志里写 <see cref="OnlineLook.WeaponPartToken"/>。</summary>
        public const int WeaponPart = EquipmentParts.Weapon;

        /// <summary><see cref="ActualPart"/> 的取值之一:脚本不是装扮部位的装备。</summary>
        public const int NotAvatarPart = -1;

        /// <summary><see cref="ActualPart"/> 的取值之一:这个原因下它没有意义。</summary>
        public const int NotApplicable = -2;

        private static readonly IReadOnlyList<int> NoJobs = Array.AsReadOnly(new int[0]);

        private readonly int _actualPart;
        private readonly IReadOnlyList<int> _variationJobs;

        /// <param name="part">时装部位 0 到 9,或 <see cref="WeaponPart"/>。</param>
        /// <param name="reason">卡在哪一关。</param>
        /// <param name="layers">脚本里读出的图层数(读不出时 0);负数当 0。</param>
        /// <param name="missingLayers">其中第 0 帧读不出的图层数;夹在 0 到 <paramref name="layers"/> 之间。</param>
        /// <param name="actualPart">只在 <see cref="AvatarSkipReason.WrongPart"/> 有意义:脚本的实际部位,不是装扮部位写 <see cref="NotAvatarPart"/>;其余原因下忽略。</param>
        /// <param name="variationJobs">只在 <see cref="AvatarSkipReason.NoVariation"/> 有意义:有 <c>[variation]</c> 的职业号(整理成升序、去重);其余原因下忽略。</param>
        public AvatarSkip(int part, AvatarSkipReason reason, int layers = 0, int missingLayers = 0, int actualPart = NotApplicable, IEnumerable<int> variationJobs = null)
        {
            Part = part;
            Reason = reason;
            Layers = layers < 0 ? 0 : layers;
            MissingLayers = missingLayers < 0 ? 0 : (missingLayers > Layers ? Layers : missingLayers);
            _actualPart = actualPart;
            if (reason == AvatarSkipReason.NoVariation && variationJobs != null)
            {
                var sorted = new SortedSet<int>(variationJobs);
                var list = new int[sorted.Count];
                sorted.CopyTo(list);
                _variationJobs = Array.AsReadOnly(list);
            }
            else
            {
                _variationJobs = NoJobs;
            }
        }

        /// <summary>时装部位 0 到 9,或 <see cref="WeaponPart"/>(武器)。</summary>
        public int Part { get; }

        /// <summary>卡在哪一关。</summary>
        public AvatarSkipReason Reason { get; }

        /// <summary>脚本里读出的图层数(读不出时 0)。</summary>
        public int Layers { get; }

        /// <summary>其中第 0 帧读不出的图层数(数全部缺的,不是只数第一个);只有 <see cref="AvatarSkipReason.MissingImage"/> 会大于 0。</summary>
        public int MissingLayers { get; }

        /// <summary>只在 <see cref="AvatarSkipReason.WrongPart"/> 有意义:脚本的实际部位(不是装扮部位是 -1);其余原因一律是 -2。</summary>
        public int ActualPart => Reason == AvatarSkipReason.WrongPart ? _actualPart : NotApplicable;

        /// <summary>只在 <see cref="AvatarSkipReason.NoVariation"/> 有意义:有 <c>[variation]</c> 的职业号,升序;一个也没有是空表;其余原因下恒为空表。</summary>
        public IReadOnlyList<int> VariationJobs => _variationJobs ?? NoJobs;

        /// <summary>是不是武器。</summary>
        public bool IsWeapon => Part == WeaponPart;

        /// <summary>原因的日志写法:小写词 <c>none</c>、<c>read</c>、<c>part</c>、<c>novariation</c>、<c>nolayers</c>、<c>image</c>、<c>skinimage</c>、<c>rule</c>、<c>wear</c>;不认识的取值写 <c>unknown</c>。</summary>
        public static string ReasonToken(AvatarSkipReason reason)
        {
            switch (reason)
            {
                case AvatarSkipReason.None: return "none";
                case AvatarSkipReason.ReadFailed: return "read";
                case AvatarSkipReason.WrongPart: return "part";
                case AvatarSkipReason.NoVariation: return "novariation";
                case AvatarSkipReason.NoLayers: return "nolayers";
                case AvatarSkipReason.MissingImage: return "image";
                case AvatarSkipReason.MissingSkinImage: return "skinimage";
                case AvatarSkipReason.RuleRejected: return "rule";
                case AvatarSkipReason.WearRefused: return "wear";
                default: return "unknown";
            }
        }

        /// <summary>部位的日志写法:武器写 <see cref="OnlineLook.WeaponPartToken"/>,其余写部位号。</summary>
        public static string PartToken(int part)
        {
            return part == WeaponPart ? OnlineLook.WeaponPartToken : part.ToString(CultureInfo.InvariantCulture);
        }

        public bool Equals(AvatarSkip other)
        {
            if (Part != other.Part || Reason != other.Reason || Layers != other.Layers || MissingLayers != other.MissingLayers || ActualPart != other.ActualPart)
            {
                return false;
            }
            IReadOnlyList<int> mine = VariationJobs;
            IReadOnlyList<int> theirs = other.VariationJobs;
            if (mine.Count != theirs.Count)
            {
                return false;
            }
            for (int i = 0; i < mine.Count; i++)
            {
                if (mine[i] != theirs[i])
                {
                    return false;
                }
            }
            return true;
        }

        public override bool Equals(object obj) => obj is AvatarSkip other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Part;
                hash = hash * 31 + (int)Reason;
                hash = hash * 31 + Layers;
                hash = hash * 31 + MissingLayers;
                hash = hash * 31 + ActualPart;
                foreach (int job in VariationJobs)
                {
                    hash = hash * 31 + job;
                }
                return hash;
            }
        }

        /// <summary>
        /// 日志行 <c>DNF_ONLINE stage=town|dungeon event=lookwhy </c> 之后的那一段:<c>part=&lt;0..9|weapon&gt; reason=&lt;词&gt;</c>,
        /// 再按原因追加(固定顺序):<c>image</c>、<c>nolayers</c> 追加 <c> layers=&lt;n&gt; missing=&lt;m&gt;</c>;<c>part</c> 追加 <c> actual=&lt;部位号|-1&gt;</c>;
        /// <c>novariation</c> 追加 <c> varjobs=&lt;逗号分隔的职业号|none&gt;</c>。只有枚举词与整数。
        /// </summary>
        public override string ToString()
        {
            var text = new StringBuilder("part=");
            text.Append(PartToken(Part)).Append(" reason=").Append(ReasonToken(Reason));
            switch (Reason)
            {
                case AvatarSkipReason.MissingImage:
                case AvatarSkipReason.NoLayers:
                    text.Append(" layers=").Append(Layers.ToString(CultureInfo.InvariantCulture))
                        .Append(" missing=").Append(MissingLayers.ToString(CultureInfo.InvariantCulture));
                    break;
                case AvatarSkipReason.WrongPart:
                    text.Append(" actual=").Append(ActualPart.ToString(CultureInfo.InvariantCulture));
                    break;
                case AvatarSkipReason.NoVariation:
                    text.Append(" varjobs=");
                    IReadOnlyList<int> jobs = VariationJobs;
                    if (jobs.Count == 0)
                    {
                        text.Append("none");
                    }
                    for (int i = 0; i < jobs.Count; i++)
                    {
                        text.Append(i == 0 ? string.Empty : ",").Append(jobs[i].ToString(CultureInfo.InvariantCulture));
                    }
                    break;
            }
            return text.ToString();
        }
    }
}
