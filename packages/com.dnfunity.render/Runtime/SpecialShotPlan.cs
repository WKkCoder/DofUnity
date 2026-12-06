using System;

// 神枪手线 M5c-1(枪手主动技能第二批,单发特殊射击):地面开枪链的"特殊射击"方案。
// 玩法层按技能槽算好这一份纯数据(技能编号、挥击因子、终结弹尾量底数、收尾方式),交给 TownHero.BeginSpecialShot;主角不认识技能与数据表,只按它走链:
// 从挥击 2 的第 StartFrame 帧开头起手(跳过挥击 1 与连发)→ 一发终结弹 → 换弹一步或直接站立;整条特殊链里取消闸门关闭(任何技能键都放不出)。
// 普通链(GroundShotStart 起的)不带这份方案(_gSpecial 为空),节奏与以前逐位一致。规则来源:研究线 N-8、N-8b(台账条目随 M5c-1 入账)。
namespace Dnf.Render
{
    /// <summary>一轮"特殊射击"链的方案(不可变纯数据)。</summary>
    public sealed class SpecialShotPlan
    {
        /// <summary>
        /// 起手的帧:挥击 2 动画的第几帧(从 0 数)的开头;动画不足这么多帧时取最后一帧(推断)。
        /// 起手前的帧不播、不判近战攻击框(<see cref="TownHero.StrikeFirstFrame"/> 报这一帧)。
        /// </summary>
        public const int StartFrame = 2;

        /// <param name="skillId">放出这一轮的技能编号(为正;放行快照里记它,会话据此给终结弹换伤害)。</param>
        /// <param name="swingFactor">挥击因子:乘在方案的挥击速度上(不乘攻击动画倍率);不为正、NaN 或无穷按 1.0。</param>
        /// <param name="finisherBase">终结弹步尾量的底数(<see cref="GroundShotPlan.FinisherEndMsFor"/> 的参数);null = 用普通链的终结弹尾量。不得为负。</param>
        /// <param name="endsStanding">终结弹步结束后直接回站立(真)还是进换弹一步(假)。</param>
        /// <exception cref="ArgumentOutOfRangeException">技能编号不为正,或尾量底数为负。</exception>
        public SpecialShotPlan(int skillId, double swingFactor, int? finisherBase, bool endsStanding)
        {
            if (skillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(skillId), skillId, "技能编号必须为正");
            }
            if (finisherBase.HasValue && finisherBase.Value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(finisherBase), finisherBase, "尾量底数不得为负");
            }
            SkillId = skillId;
            SwingFactor = swingFactor > 0.0 && !double.IsInfinity(swingFactor) ? swingFactor : 1.0;
            FinisherBase = finisherBase;
            EndsStanding = endsStanding;
        }

        public int SkillId { get; }

        /// <summary>挥击因子(正的有限数)。</summary>
        public double SwingFactor { get; }

        /// <summary>终结弹步尾量的底数;null = 用普通链的终结弹尾量。</summary>
        public int? FinisherBase { get; }

        /// <summary>终结弹步结束后直接回站立(不进换弹)。</summary>
        public bool EndsStanding { get; }
    }
}
