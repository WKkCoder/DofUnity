using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M5c-1(枪手主动技能第二批,机制类 ② B1"单发特殊射击"):枪手系两个职业(神枪手、女神枪手)的第五类作用域登记(JobShotEntry,SkillRecipes.CrossJob.cs)。
// 匿名号 S46(枪手系状态 8 的链内起手:挥击 2 第 2 帧起 → 一发终结弹 → 换弹一步 → 站立,挥击因子来自技能数据一列)与 S49(同一条链,终结弹步的尾量用技能自己的静态数据一项,
// 收尾直接站立,不换弹);第二优先的 S48(S46 的变体入口:借用 S46 的魔法值、挥击因子的列与等级、"学会了"的判断,自己只有冷却与伤害列;取消类别是条件类,链里放不出)
// 在 S46、S49 的规则与测试全绿之后登记;第三优先的 S47(挥击变速,N-8b)在 S48 之后登记:它不起特殊链,起一轮从挥击 1 起手的普通链,两次挥击的动画速度加上技能数据的一列,
// 取消闸门保持开(登记为无条件取消),链结束即失效,不是限时增益。枪手系的状态号与剑魂的编号不是一套,别拿去对。
//
// 这个文件与 SkillRecipes.Gunner.cs、SkillRecipes.GunnerAttack.cs 一样,是仓库里仅有的出现真实 (职业, 技能号) 键的地方(GunnerSpecialKeys);
// 每一条登记都带匿名号备注与机器可读的 Label 字段,别处(其他源码、测试、检查命令的输出)只用匿名号。
// 登记里只有引擎常量——列号、静态数据下标、收尾方式、起手帧(SpecialShotPlan.StartFrame)、显示倍率 0.01;没有任何 PVF 里的玩法数值(威力、时间、速度、几率、寿命),
// 取值都在技能数据里,由规格按下标去取。读不到就降级,不抛。伤害列与因子列的对应关系是占位(档 H,只断言形状)。
//
// 不做(研究线 N-8、N-8b):
//   · 变体标志(S46 的变体入口)与联动标志(S33 → S49)恒为假(与原版在这一批里等价),不触发;
//   · 屏幕闪白、放出的特效对象、起手声与变体声、另一个技能槽上的角标:都只落表(GunnerSpecialUnwired),这一批没有消费者;
//   · 特殊射击的子弹出身不记技能号(HeroShotOrigin 不变);近战挥击 2 的命中仍按普攻的攻击信息(起手帧之前的帧不判)。
namespace Dnf.Play
{
    /// <summary>
    /// 枪手主动技能第二批(M5c-1)的引擎常量:规格里的列号与静态数据下标。登记工厂与命令行检查共用这一份——检查按职业独立推出期望,不回头读登记表自证。
    /// </summary>
    public static class GunnerSpecialRules
    {
        /// <summary>S46 的伤害百分比所在的 [level info] 列(没有固定值列)。</summary>
        public const int S46RateColumn = 0;

        /// <summary>S46 的"挥击速度增加率"列(挥击因子 = 1.0 + 列值 × 0.01)。</summary>
        public const int S46SwingFactorColumn = 1;

        /// <summary>S49 的伤害百分比列。</summary>
        public const int S49RateColumn = 2;

        /// <summary>S49 的固定伤害列。</summary>
        public const int S49FixedColumn = 3;

        /// <summary>S48 自己的 [level info] 里伤害百分比所在的列(它自己的脚本只有这一列;没有固定值列;挥击因子取被别名的 S46 的列与等级,不是 S48 自己的)。</summary>
        public const int S48RateColumn = 0;

        /// <summary>S47 的"挥击速度加项"所在的 [level info] 列(千分比量纲的整数;两次挥击的速度 = 方案的挥击速度千分 + 这一列,见 <see cref="Dnf.Render.GroundShotPlan.SwingPermilleWith"/>)。</summary>
        public const int S47SwingAddColumn = 0;

        /// <summary>S49 终结弹步尾量底数所在的 [static data] 下标(tEnd = tB + 这一项 × 1000 ÷ 换弹速度千分,见 <c>GroundShotPlan.FinisherEndMsFor</c>)。</summary>
        public const int S49FinisherBaseStaticIndex = 0;

        /// <summary>一条规格里仍算占位的未接线项个数。</summary>
        public static int PlaceholderCount(GunnerSpecialShotSpec spec)
        {
            return spec == null ? 0 : spec.Unwired.Count;
        }
    }

    public sealed partial class SkillRecipes
    {
        /// <summary>枪手系两个职业登记的单发特殊射击技能号全表(两个职业的局部技能号相同)。真实键只在这里写一遍。</summary>
        private static class GunnerSpecialKeys
        {
            public const int S46 = 5;
            public const int S47 = 11;
            public const int S48 = 20;
            public const int S49 = 47;
        }

        /// <summary>
        /// 追加枪手系两个职业(<see cref="JobCombatProfile.GunnerJob"/>、<see cref="JobCombatProfile.FemaleGunnerJob"/>)的单发特殊射击登记;
        /// 在 <see cref="AttachCrossJobDefaults"/> 末尾、主动技能第一批之后链进默认表。注意不能引用 <see cref="Default"/>(它正在初始化)。
        /// S46、S49 登记为"射击链里无条件取消"(<see cref="GunnerShotCancelClass.Unconditional"/>):站着、冲刺、连按普攻的链里都能放;
        /// S48 登记为条件类(<see cref="GunnerShotCancelClass.ConditionalOnObject"/>,M5a 不接线):站着、冲刺放得出,连按普攻的链里放不出(<see cref="SkillCastResult.Busy"/>);
        /// S47(挥击变速)与 S46、S49 一样登记为无条件取消:站着、冲刺、连按普攻的链里都能放,放出来的是一轮普通链(取消闸门保持开)。
        /// </summary>
        private static SkillRecipes AttachGunnerSpecialDefaults(SkillRecipes baseRecipes)
        {
            var shots = new List<JobShotEntry>();
            foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
            {
                shots.Add(new JobShotEntry(job, GunnerSpecialS46(GunnerSpecialKeys.S46), "S46", GunnerShotCancelClass.Unconditional));
                shots.Add(new JobShotEntry(job, GunnerSpecialS49(GunnerSpecialKeys.S49), "S49", GunnerShotCancelClass.Unconditional));
                shots.Add(new JobShotEntry(job, GunnerSpecialS48(GunnerSpecialKeys.S48, GunnerSpecialKeys.S46), "S48", GunnerShotCancelClass.ConditionalOnObject));
                shots.Add(new JobShotEntry(job, GunnerSpecialS47(GunnerSpecialKeys.S47), "S47", GunnerShotCancelClass.Unconditional));
            }
            return baseRecipes.WithJobScoped(jobShots: shots);
        }

        /// <summary>
        /// S46:终结弹的伤害百分比取 [level info] 第 0 列(没有固定值列),挥击因子取第 1 列(1.0 + 列值 × 0.01),终结弹步用普通尾量,收尾进换弹一步再回站立。
        /// 未接线项:屏幕闪白、特效对象、起手声、变体声、槽角标。
        /// </summary>
        public static GunnerSpecialShotSpec GunnerSpecialS46(int skillId)
        {
            return new GunnerSpecialShotSpec(skillId, rateColumn: GunnerSpecialRules.S46RateColumn, fixedColumn: GunnerSpecialShotSpec.NoColumn,
                swingFactorColumn: GunnerSpecialRules.S46SwingFactorColumn, finisherBaseStaticIndex: GunnerSpecialShotSpec.NoColumn, endsStanding: false,
                unwired: new[]
                {
                    GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound,
                    GunnerSpecialUnwired.VariantSound, GunnerSpecialUnwired.SlotMarker,
                });
        }

        /// <summary>
        /// S48(S46 的变体入口):别名 <paramref name="aliasOfSkillId"/>(各自职业里 S46 的号):魔法值取 S46 那一槽的(只扣一次)、挥击因子取 S46 的第 1 列与 S46 的等级(列号在规格里是 1,
        /// 读的是被别名那一槽)、"S46 学会了(等级 &gt; 0)"是放出来的前提,冷却用自己的;终结弹的伤害百分比取 S48 自己的 [level info] 第 0 列(没有固定值列);
        /// 链与 S46 一样(挥击 2 第 2 帧起 → 一发终结弹 → 换弹一步 → 站立,终结弹步用普通尾量)。变体旗恒假(与原版等价);未接线项同 S46。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">别名号不为正(S48 必须别名一个技能)、或别名自己、技能号不为正。</exception>
        public static GunnerSpecialShotSpec GunnerSpecialS48(int skillId, int aliasOfSkillId)
        {
            if (aliasOfSkillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(aliasOfSkillId), aliasOfSkillId, "S48 必须别名一个技能(被别名的技能号为正)");
            }
            return new GunnerSpecialShotSpec(skillId, rateColumn: GunnerSpecialRules.S48RateColumn, fixedColumn: GunnerSpecialShotSpec.NoColumn,
                swingFactorColumn: GunnerSpecialRules.S46SwingFactorColumn, finisherBaseStaticIndex: GunnerSpecialShotSpec.NoColumn, endsStanding: false,
                aliasOfSkillId: aliasOfSkillId,
                unwired: new[]
                {
                    GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound,
                    GunnerSpecialUnwired.VariantSound, GunnerSpecialUnwired.SlotMarker,
                });
        }

        /// <summary>
        /// S47(挥击变速,N-8b):不起特殊链,起一轮从挥击 1 起手的普通链,两次挥击(挥击 1、挥击 2)的动画速度 = 方案的挥击速度千分 + [level info] 当前等级第 0 列,
        /// 连发间隔、终结弹步、换弹速度都不变;没有伤害、因子、别名,收尾不改(普通链自己的收尾);取消闸门保持开;链结束即失效,不是限时增益。耗蓝与冷却同普通技能(取自技能数据)。
        /// 未接线项:特效对象(五层画面特效)、起手声。
        /// </summary>
        public static GunnerSpecialShotSpec GunnerSpecialS47(int skillId)
        {
            return new GunnerSpecialShotSpec(skillId, rateColumn: GunnerSpecialShotSpec.NoColumn, fixedColumn: GunnerSpecialShotSpec.NoColumn,
                swingFactorColumn: GunnerSpecialShotSpec.NoColumn, finisherBaseStaticIndex: GunnerSpecialShotSpec.NoColumn, endsStanding: false,
                unwired: new[] { GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound },
                swingAddColumn: GunnerSpecialRules.S47SwingAddColumn);
        }

        /// <summary>
        /// S49:终结弹的伤害百分比取 [level info] 第 2 列、固定伤害取第 3 列,没有挥击因子(恒 1.0),终结弹步的尾量底数取 [static data] 第 0 项,收尾直接回站立(不换弹)。
        /// 未接线项:屏幕闪白、特效对象、起手声。
        /// </summary>
        public static GunnerSpecialShotSpec GunnerSpecialS49(int skillId)
        {
            return new GunnerSpecialShotSpec(skillId, rateColumn: GunnerSpecialRules.S49RateColumn, fixedColumn: GunnerSpecialRules.S49FixedColumn,
                swingFactorColumn: GunnerSpecialShotSpec.NoColumn, finisherBaseStaticIndex: GunnerSpecialRules.S49FinisherBaseStaticIndex, endsStanding: true,
                unwired: new[]
                {
                    GunnerSpecialUnwired.ScreenFlash, GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound,
                });
        }
    }
}
