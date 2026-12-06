using System;
using System.Collections.Generic;

// 神枪手线 M5c-1(枪手主动技能第二批,机制类 ② B1"单发特殊射击"):射击链里的一类技能,按下后从"挥击 2 的第 2 帧开头"起手,
// 跳过挥击 1 与连发,出一发终结弹,再按各自的收尾方式回站立(换弹一步,或直接站立)。另有一种"挥击变速"(S47,N-8b):不是特殊链,而是起一轮从挥击 1 起手的普通链,
// 两次挥击的动画速度加上技能数据的一列(取消闸门保持开),链结束即失效。
// 本文件只放规格与纯规则(不碰主角、会话、数据读取):
//   · GunnerSpecialShotSpec:一条技能的规格(伤害列、挥击因子列、收尾方式、别名),按职业作用域登记在 SkillRecipes 的第五张表(JobShotEntry,SkillRecipes.CrossJob.cs);
//   · GunnerSpecialShotRules:换算公式(挥击因子)。
// 运行时的链由 TownHero.BeginSpecialShot 走(SpecialShotPlan,Render 层),本类的数字在建槽与放技能时折成那一份纯数据。
// 伤害列、挥击因子列等映射是占位(档 H,只断言形状);规则与占位项的来源是研究线 N-8、N-8b(台账条目随 M5c-1 入账);取消类别沿用 M5a 的形状(GunnerShotCancelClass)。
namespace Dnf.Play
{
    /// <summary>
    /// 单发特殊射击这一批登记的"未接线项"类别词(占位清单;只给检查命令数个数与让占位可见,不参与任何游戏逻辑)。
    /// 数值固定(不要重排),新的类别只加在末尾。变体标志与联动标志恒为假、与原版等价,不算占位,不在这里。
    /// </summary>
    public enum GunnerSpecialUnwired
    {
        None = 0,

        /// <summary>屏幕闪白。</summary>
        ScreenFlash = 1,

        /// <summary>放出的特效对象(技能自带的特效动画与对象)。</summary>
        EffectObjects = 2,

        /// <summary>起手声。</summary>
        StartSound = 3,

        /// <summary>变体入口的声音。</summary>
        VariantSound = 4,

        /// <summary>技能栏槽的标记(另一个技能槽上的角标)。</summary>
        SlotMarker = 5,
    }

    /// <summary>
    /// 单发特殊射击一条技能的规格(不可变)。列号与 [static data] 下标都是引擎常量;-1 表示"没有这一项"。
    /// 别名(<see cref="AliasOfSkillId"/> 非 0)的技能借用被别名技能的魔法值、挥击因子的列与等级,自己只有冷却与伤害列(见 <see cref="HeroSkills.Cast"/>)。
    /// 挥击变速(<see cref="SwingAddColumn"/> 不小于 0,<see cref="IsChainBoost"/>)的技能不带伤害、因子、尾量底数、别名与直接站立的收尾,只有一列"挥击速度加项"。
    /// </summary>
    public sealed class GunnerSpecialShotSpec
    {
        /// <summary>"没有这一项"的列号或下标。</summary>
        public const int NoColumn = -1;

        private readonly GunnerSpecialUnwired[] _unwired;

        /// <param name="skillId">这条技能的编号(为正)。</param>
        /// <param name="rateColumn">伤害百分比取 [level info] 的哪一列(-1 = 没有,这一发沿用子弹自己的攻击信息)。</param>
        /// <param name="fixedColumn">固定伤害取 [level info] 的哪一列(-1 = 没有)。</param>
        /// <param name="swingFactorColumn">挥击因子取 [level info] 的哪一列(-1 = 因子恒为 1.0);因子 = <see cref="GunnerSpecialShotRules.SwingFactor"/>。</param>
        /// <param name="finisherBaseStaticIndex">终结弹步的尾量底数取 [static data] 的哪一项(-1 = 用普通链的终结弹尾量);见 <c>GroundShotPlan.FinisherEndMsFor</c>。</param>
        /// <param name="endsStanding">终结弹步结束后直接回站立(真)还是进换弹一步再回站立(假)。</param>
        /// <param name="aliasOfSkillId">不为 0 时这条技能是那一条的别名(魔法值、挥击因子的列与等级都取那一条的槽;0 = 不是别名)。</param>
        /// <param name="unwired">这条技能已落表、未接线的项(类别词,按给的顺序;缺省空)。</param>
        /// <param name="swingAddColumn">挥击速度加项取 [level info] 的哪一列(-1 = 不是挥击变速类;不小于 0 时这条技能是挥击变速,见 <see cref="IsChainBoost"/>,此时不得带伤害列、因子列、尾量底数、别名、直接站立的收尾)。</param>
        /// <exception cref="ArgumentOutOfRangeException">编号不为正、任何列号或下标小于 -1、别名号为负或等于自己。</exception>
        /// <exception cref="ArgumentException">未接线项里有 <see cref="GunnerSpecialUnwired.None"/>;挥击变速类同时带了伤害列、因子列、尾量底数、别名或直接站立的收尾。</exception>
        public GunnerSpecialShotSpec(int skillId, int rateColumn, int fixedColumn, int swingFactorColumn, int finisherBaseStaticIndex, bool endsStanding, int aliasOfSkillId = 0,
            GunnerSpecialUnwired[] unwired = null, int swingAddColumn = NoColumn)
        {
            if (skillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(skillId), skillId, "技能编号必须为正");
            }
            if (rateColumn < NoColumn)
            {
                throw new ArgumentOutOfRangeException(nameof(rateColumn), rateColumn, "列号不得小于 -1");
            }
            if (fixedColumn < NoColumn)
            {
                throw new ArgumentOutOfRangeException(nameof(fixedColumn), fixedColumn, "列号不得小于 -1");
            }
            if (swingFactorColumn < NoColumn)
            {
                throw new ArgumentOutOfRangeException(nameof(swingFactorColumn), swingFactorColumn, "列号不得小于 -1");
            }
            if (finisherBaseStaticIndex < NoColumn)
            {
                throw new ArgumentOutOfRangeException(nameof(finisherBaseStaticIndex), finisherBaseStaticIndex, "下标不得小于 -1");
            }
            if (aliasOfSkillId < 0 || aliasOfSkillId == skillId)
            {
                throw new ArgumentOutOfRangeException(nameof(aliasOfSkillId), aliasOfSkillId, "别名号不得为负,也不得是自己");
            }
            if (swingAddColumn < NoColumn)
            {
                throw new ArgumentOutOfRangeException(nameof(swingAddColumn), swingAddColumn, "列号不得小于 -1");
            }
            if (swingAddColumn >= 0
                && (rateColumn != NoColumn || fixedColumn != NoColumn || swingFactorColumn != NoColumn || finisherBaseStaticIndex != NoColumn || endsStanding || aliasOfSkillId != 0))
            {
                throw new ArgumentException("挥击变速类技能不得再带伤害列、挥击因子列、尾量底数、别名或直接站立的收尾", nameof(swingAddColumn));
            }
            if (unwired != null && Array.IndexOf(unwired, GunnerSpecialUnwired.None) >= 0)
            {
                throw new ArgumentException("未接线项里不能有 None", nameof(unwired));
            }
            _unwired = unwired == null ? Array.Empty<GunnerSpecialUnwired>() : (GunnerSpecialUnwired[])unwired.Clone();
            SkillId = skillId;
            RateColumn = rateColumn;
            FixedColumn = fixedColumn;
            SwingFactorColumn = swingFactorColumn;
            FinisherBaseStaticIndex = finisherBaseStaticIndex;
            EndsStanding = endsStanding;
            AliasOfSkillId = aliasOfSkillId;
            SwingAddColumn = swingAddColumn;
        }

        public int SkillId { get; }

        /// <summary>伤害百分比的 [level info] 列;-1 没有。</summary>
        public int RateColumn { get; }

        /// <summary>固定伤害的 [level info] 列;-1 没有。</summary>
        public int FixedColumn { get; }

        /// <summary>挥击因子的 [level info] 列;-1 = 因子恒为 1.0。</summary>
        public int SwingFactorColumn { get; }

        /// <summary>终结弹步尾量底数的 [static data] 下标;-1 = 用普通链的终结弹尾量。</summary>
        public int FinisherBaseStaticIndex { get; }

        /// <summary>终结弹步结束后直接回站立(不进换弹)。</summary>
        public bool EndsStanding { get; }

        /// <summary>被别名的技能编号;0 = 这条技能不是别名。</summary>
        public int AliasOfSkillId { get; }

        public bool IsAlias => AliasOfSkillId != 0;

        /// <summary>挥击速度加项的 [level info] 列;-1 = 不是挥击变速类。</summary>
        public int SwingAddColumn { get; }

        /// <summary>
        /// 挥击变速类(S47,N-8b):不起特殊链,起一轮从挥击 1 起手的普通链,两次挥击的动画速度 = 方案的挥击速度千分 + 当前等级的 <see cref="SwingAddColumn"/> 列值
        /// (<see cref="GroundShotPlan.SwingPermilleWith"/>);取消闸门照普通链的规矩,链结束即失效。
        /// </summary>
        public bool IsChainBoost => SwingAddColumn >= 0;

        /// <summary>有伤害列:这一发终结弹的伤害数由技能覆盖(<see cref="HeroProjectile.StrikeOverride"/>);没有就沿用子弹自己的攻击信息。</summary>
        public bool HasDamage => RateColumn >= 0 || FixedColumn >= 0;

        /// <summary>终结弹步的尾量按这条技能自己的底数算(<see cref="FinisherBaseStaticIndex"/> 不为 -1)。</summary>
        public bool HasFinisherBase => FinisherBaseStaticIndex >= 0;

        /// <summary>这条技能已落表、未接线的项(占位清单;没有为空表)。</summary>
        public IReadOnlyList<GunnerSpecialUnwired> Unwired => _unwired;
    }

    /// <summary>单发特殊射击的换算公式(纯函数)。</summary>
    public static class GunnerSpecialShotRules
    {
        /// <summary>挥击因子 = 1.0 + 列值 × 0.01;结果不为正(含 NaN、无穷)按 1.0。因子乘在枪的挥击速度之上,不乘攻击动画倍率(推断,N-8)。</summary>
        public static double SwingFactor(double columnValue)
        {
            double factor = 1.0 + columnValue * 0.01;
            return factor > 0.0 && !double.IsInfinity(factor) ? factor : 1.0;
        }
    }
}
