using System;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>角色门(S-2)的判定结果。数值固定:日志与测试按名字读,不按数字。</summary>
    public enum OnlineAutoGateVerdict
    {
        /// <summary>通过(没开门,或开了的条件全满足)。</summary>
        Pass = 0,

        /// <summary>要求鬼剑士,但这个角色的职业不是鬼剑士。</summary>
        RejectJob = 1,

        /// <summary>等级超过上限。</summary>
        RejectLevel = 2,
    }

    /// <summary>
    /// 无人值守驱动的角色门(S-2):在选角页、按下回车之前,对最终要进的那个槽位做一次纯函数判定。
    /// 不合格就不按回车(角色不会进游戏),驱动器按"门拒绝"收场,不算失败。
    /// 判定只看两个字节:职业(服务端原值,不做名称映射)与等级;与名字、UID 无关,也不产生任何要写进日志的敏感字段。
    /// </summary>
    public static class OnlineAutoGate
    {
        /// <summary>日志里"职业不合格"的原因短码。</summary>
        public const string ReasonJob = "job";

        /// <summary>日志里"等级超限"的原因短码。</summary>
        public const string ReasonLevel = "level";

        /// <summary>
        /// 判定一个角色能不能被无人值守驱动选进游戏。
        /// 规则:要求鬼剑士且职业不是 <see cref="OnlineHeroProfile.SwordmanJobId"/> → <see cref="OnlineAutoGateVerdict.RejectJob"/>;
        /// 设了等级上限且等级大于上限 → <see cref="OnlineAutoGateVerdict.RejectLevel"/>(等于上限通过);
        /// 两条都不合格时先报职业(<see cref="OnlineAutoGateVerdict.RejectJob"/>);没开门一律通过。
        /// </summary>
        public static OnlineAutoGateVerdict Evaluate(byte job, byte level, OnlineAutoOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (options.RequireSlayer && job != OnlineHeroProfile.SwordmanJobId)
            {
                return OnlineAutoGateVerdict.RejectJob;
            }
            if (options.MaxLevel.HasValue && level > options.MaxLevel.Value)
            {
                return OnlineAutoGateVerdict.RejectLevel;
            }
            return OnlineAutoGateVerdict.Pass;
        }

        /// <summary>拒绝原因的日志短码(<c>job</c> / <c>level</c>);通过时为 null。</summary>
        public static string Reason(OnlineAutoGateVerdict verdict)
        {
            switch (verdict)
            {
                case OnlineAutoGateVerdict.RejectJob:
                    return ReasonJob;
                case OnlineAutoGateVerdict.RejectLevel:
                    return ReasonLevel;
                default:
                    return null;
            }
        }
    }
}
