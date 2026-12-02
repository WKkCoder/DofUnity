using System;
using Dnf.Game;

// 本项目自己的设计(S-7):真服进城时,服务端下发的 10 件时装里有 9 件是"克隆时装"的容器——脚本里带 [clear avatar]、没有任何 [animation job] 块的透明底座,
// 自己读不出变体,画不出来。服务端自己的详细装备记录里每个时装槽另带一个 u32"清除装扮号"。
// 假设 H(未验证,待下一次真服进城核对):这个号是"被克隆的那件时装的物品编号"(与背包物品同一个编号空间),容器所在槽的外观就是它指向的那件。
// 这里放这条线上的两类只读记录:进度侧(号码在目录里解析成什么:AvatarCloneState、OnlineAvatarClone)和会话侧(容器画不出来的部位,最后有没有改画被指向的那件:AvatarCloneLook)。
// 只含枚举、整数与物品信息引用;清除装扮号本身(OnlineAvatarClone.Code)永远不写日志。
namespace Dnf.Play
{
    /// <summary>
    /// 一个时装槽的"清除装扮号"(假设 H:被克隆那件时装的物品编号)在物品目录里解析成什么。只在末尾追加,已有的取值不改。
    /// S-9:原来的 <c>Unknown</c>("号码有效但解析不了")拆成了 <see cref="Absent"/> 与 <see cref="NotEquipment"/> 两个状态,<c>Unknown</c> 不再保留
    /// (枚举从不落盘、不上线,没有外部使用者;它的数值 1 给了占大多数的 <see cref="Absent"/>,<see cref="NotEquipment"/> 追加在末尾)。
    /// </summary>
    public enum AvatarCloneState
    {
        /// <summary>没有克隆:号码是 0 或全 1(0xFFFFFFFF,"没有"的两种写法)。日志词 <c>zero</c>。</summary>
        NotCloned = 0,

        /// <summary>
        /// 号码有效,但目录里查不到这个编号:没登记、或登记了但脚本读不出(<see cref="ItemCatalog.Get"/> 返回 null);包括比 <see cref="int.MaxValue"/> 还大的
        /// (那种号码不去查,直接算查不到)。日志词 <c>absent</c>。若假设 H 不成立,"全是 absent"多半说明这个号不在物品编号这个空间里。
        /// </summary>
        Absent = 1,

        /// <summary>查到了装备,但它的部位不是这个槽(拿别的部位的件来填这个槽,不画)。日志词 <c>part</c>。</summary>
        WrongPart = 2,

        /// <summary>查到了装备,部位与槽号一致:就是它(<see cref="OnlineAvatarClone.Donor"/>);能不能画出来要看它自己的脚本与图片。</summary>
        Resolved = 3,

        /// <summary>
        /// 号码在目录里查到了物品,但它不是装备(例如可叠加物品)。日志词 <c>notequip</c>。若假设 H 不成立,"全是 notequip"多半说明这个号是物品编号、但不是时装的编号。
        /// </summary>
        NotEquipment = 4,
    }

    /// <summary>
    /// 进度侧的记录(<see cref="HeroProgress.OnlineAvatarClones"/> 的一项):清单里某个时装槽的"清除装扮号"与它在目录里的解析结果。
    /// 只有进了外观清单(物品认得、是装备、部位对得上)的槽才有记录。<see cref="Code"/> 是线上的原始数,不得写进日志。
    /// </summary>
    public readonly struct OnlineAvatarClone
    {
        internal OnlineAvatarClone(int part, uint code, AvatarCloneState state, ItemInfo donor)
        {
            Part = part;
            Code = code;
            State = state;
            Donor = state == AvatarCloneState.Resolved ? donor : null;
        }

        /// <summary>时装部位 0 到 9(与槽号一致)。</summary>
        public int Part { get; }

        /// <summary>线上的原始"清除装扮号"(0 与 0xFFFFFFFF 是"没有")。只给判定与测试用,<b>不得写进日志</b>。</summary>
        public uint Code { get; }

        /// <summary>号码在目录里的解析结果。</summary>
        public AvatarCloneState State { get; }

        /// <summary>被指向的那件时装;只有 <see cref="State"/> 是 <see cref="AvatarCloneState.Resolved"/> 时非空,其余恒为 null。</summary>
        public ItemInfo Donor { get; }
    }

    /// <summary>
    /// 会话侧的记录(<see cref="AvatarSession.LookClone"/> 的一项):容器自己没画出来(读不出)的部位,"清除装扮号"这条线最后怎么样。
    /// 只有枚举、整数与布尔,可以直接写日志(日志行见 <see cref="OnlineTownLog.LookClone"/>)。
    /// S-9:按值相等(四个字段全相同才相等;<see cref="AvatarSession"/> 靠它判断"克隆表有没有变",见 <see cref="AvatarSession.LookCloneVersion"/>)。
    /// </summary>
    public readonly struct AvatarCloneLook : IEquatable<AvatarCloneLook>
    {
        internal AvatarCloneLook(int part, AvatarCloneState state, bool used, AvatarSkipReason donorReason)
        {
            Part = part;
            State = state;
            Used = used;
            DonorReason = state == AvatarCloneState.Resolved && !used ? donorReason : AvatarSkipReason.None;
        }

        /// <summary>时装部位 0 到 9。</summary>
        public int Part { get; }

        /// <summary>号码在目录里的解析结果(与 <see cref="OnlineAvatarClone.State"/> 相同)。</summary>
        public AvatarCloneState State { get; }

        /// <summary>被指向的那件是否真的穿上了(容器没画出来、改画了它)。只有 <see cref="State"/> 是 <see cref="AvatarCloneState.Resolved"/> 时可能为真。</summary>
        public bool Used { get; }

        /// <summary>只在"解析成了、但没穿上"(<see cref="State"/> 是 <see cref="AvatarCloneState.Resolved"/> 且 <see cref="Used"/> 为假)时有意义:被指向的那件卡在哪一关(词表同 <see cref="AvatarSkipReason"/>);其余恒为 <see cref="AvatarSkipReason.None"/>。</summary>
        public AvatarSkipReason DonorReason { get; }

        public bool Equals(AvatarCloneLook other)
        {
            return Part == other.Part && State == other.State && Used == other.Used && DonorReason == other.DonorReason;
        }

        public override bool Equals(object obj) => obj is AvatarCloneLook other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Part;
                hash = hash * 31 + (int)State;
                hash = hash * 31 + (Used ? 1 : 0);
                hash = hash * 31 + (int)DonorReason;
                return hash;
            }
        }
    }
}
