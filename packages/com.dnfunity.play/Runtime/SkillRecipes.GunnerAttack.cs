using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M5a(枪手主动技能第一批,机制类 ③ 定点 / 身体命中):枪手系两个职业(神枪手、女神枪手)的普通配方登记。
// 匿名号 S58(枪手系状态 0x1f:定点放一个带攻击框的被动对象,身体不打人)与 S33(枪手系状态 0x17:身体动画带攻击框,命中一次,无对象);
// 第二优先的 S30(枪手系状态 0x14:同属身体命中,另有一段前冲这一版不做)在 S58、S33 的规则与测试全绿之后一并登记。枪手系的状态号与剑魂的编号不是一套,别拿去对。
//
// 这个文件与 SkillRecipes.Gunner.cs 一样,是仓库里仅有的出现真实 (职业, 技能号) 键与真实被动对象编号的地方(GunnerAttackKeys);
// 每一条登记都带匿名号备注与机器可读的 Label 字段,别处(其他源码、测试、检查命令的输出)只用匿名号。
// 登记里只有引擎常量与读码结构——状态号、动作与攻击信息下标、列号、帧号、像素立即数、显示倍率 0.01;没有任何 PVF 里的玩法数值(威力、时间、速度、几率、寿命),
// 取值都在技能数据里,由配方按下标去取。读不到就降级,不抛。
//
// 不做(都见 N-7 报告第 4 节):
//   · S33、S30 "从非站立、非奔跑状态进入时多放一个对象"的那一支,以及"前一个状态是 0x13 时的威力放大"(防御姿态联动);
//   · 眩晕几率/等级/持续、击退时间比率、敌人僵直时间比率:只落表(UnwiredColumns),命中侧没有消费者,怪物侧也没有眩晕机制;
//   · 屏幕闪白;技能结束时挂的被动附加物(0x00bfcc90);
//   · S58 放对象时的 [static data] 第 1、2 项(对象创建参数)与另一条分支;对象的运动与行为(对象类在受保护区,项目里只放不动的带攻击框的动画);
//   · S30 的前冲位移(不滑行,按 slides:false 原地)、第 2 列的去向(原版存进一个没读通的字段,只落表,类别 ReservedColumn);
//   · 把技能号写进 HeroShotOrigin.SkillId(射击链的子弹出身)——取消链放技能不改子弹出身;
//   · 技能栏图标在链里亮起(界面仍按 TownHero.CanBeginSkill 变灰);音效、枪口火光与特效图层(S58 对象自己的动画照常播)。
namespace Dnf.Play
{
    /// <summary>
    /// 枪手主动技能第一批(M5a)的引擎常量:状态码里写死的立即数(动作下标、帧号、前方像素、离地高度)与它们的取值开关。
    /// 配方工厂与命令行检查共用这一份——检查按职业独立推出期望(男女高度对调会被抓到),不回头读登记表自证。
    /// </summary>
    public static class GunnerAttackRules
    {
        /// <summary>S58 的施放动作:[etc motion] 第 35 项。</summary>
        public const int S58MotionIndex = 35;

        /// <summary>S58 放对象的帧:动画播到第 3 帧(从 0 数)的开头起放,一次挥击放一次。</summary>
        public const int S58ObjectFrame = 3;

        /// <summary>S58 放的对象在主角前方的像素数(朝左往左,朝右往右)。</summary>
        public const int S58ForwardX = 65;

        /// <summary>S58 放的对象离地高度:男枪手(状态码里的性别旗标为 0)。</summary>
        public const int S58HeightMale = 115;

        /// <summary>S58 放的对象离地高度:女枪手(旗标非 0)。</summary>
        public const int S58HeightFemale = 94;

        /// <summary>S58 状态结束时刻里"恢复毫秒"所在的 [static data] 下标(从第 <see cref="S58ObjectFrame"/> 帧开头起算,再除以收枪速度千分)。</summary>
        public const int S58RecoveryStaticIndex = 0;

        /// <summary>S58 放的对象的"攻击次数上限"所在的 [static data] 下标(项目里对象按每个目标只打一次算;这一位不大于 1 时与它等价)。</summary>
        public const int S58HitCapStaticIndex = 3;

        /// <summary>S58 对象的伤害百分比所在的 [level info] 列(没有固定值列)。</summary>
        public const int S58DamageRateColumn = 0;

        /// <summary>S33 的施放动作:[etc motion] 第 14 项。</summary>
        public const int S33MotionIndex = 14;

        /// <summary>S33 的攻击信息:[etc attack info] 第 3 项。</summary>
        public const int S33AttackInfoIndex = 3;

        /// <summary>S33 的伤害百分比列与固定值列。</summary>
        public const int S33DamageRateColumn = 6;

        public const int S33DamageFixedColumn = 0;

        /// <summary>S33 的"发动速度增加率"列(动画变速 = 1 + 列值 × 0.01)。</summary>
        public const int S33RateColumn = 1;

        /// <summary>S30 的施放动作:[etc motion] 第 11 项。</summary>
        public const int S30MotionIndex = 11;

        /// <summary>S30 的攻击信息:[etc attack info] 第 1 项。</summary>
        public const int S30AttackInfoIndex = 1;

        /// <summary>S30 的伤害百分比列与固定值列。</summary>
        public const int S30DamageRateColumn = 0;

        public const int S30DamageFixedColumn = 3;

        /// <summary>S30 的"发动速度增加率"列(动画变速 = 1 + 列值 × 0.01)。</summary>
        public const int S30RateColumn = 1;

        /// <summary>S30 的第 2 列:原版把它存进一个没读通的字段(只落表,不接线)。</summary>
        public const int S30ReservedColumn = 2;

        /// <summary>
        /// S58 放的对象离地高度按性别取(状态码里的旗标:男 0、女非 0)。
        /// </summary>
        public static int S58Height(bool female)
        {
            return female ? S58HeightFemale : S58HeightMale;
        }

        /// <summary>
        /// 一条配方登记的未接线项里,在给定技能定义下仍算占位的个数。"攻击次数上限"那一位(<see cref="UnwiredCategory.ObjectHitCap"/>)要看技能数据:
        /// 值不大于 1 时与项目的"每个目标只打一次"等价,不算占位;大于 1 才算(项目没做多次命中)。读不到技能定义时按占位数。
        /// 神枪手线 MS-1 起眩晕三项(几率、等级、持续)有了消费者(怪物侧受控状态,<see cref="MonsterStatusRules.IsWired"/>),不再算占位;其余各项一律算占位。
        /// </summary>
        public static int PlaceholderCount(SkillRecipe recipe, SkillDef def)
        {
            if (recipe == null)
            {
                return 0;
            }
            int count = 0;
            foreach (UnwiredColumn item in recipe.UnwiredColumns)
            {
                if (MonsterStatusRules.IsWired(item.Category))
                {
                    continue;
                }
                if (item.Category == UnwiredCategory.ObjectHitCap && def != null && item.IsStatic && def.GetStatic(item.Index, false) <= 1)
                {
                    continue;
                }
                count++;
            }
            return count;
        }
    }

    public sealed partial class SkillRecipes
    {
        /// <summary>枪手系两个职业登记的主动技能号与被动对象编号全表(两个职业的局部技能号相同)。真实键只在这里写一遍。</summary>
        private static class GunnerAttackKeys
        {
            // ---- 枪手系状态 0x1f:定点放对象 ----
            public const int S58 = 48;
            public const int S58Object = 22253;

            // ---- 枪手系状态 0x17:身体命中 ----
            public const int S33 = 7;

            // ---- 枪手系状态 0x14:身体命中(另有前冲,这一版不做) ----
            public const int S30 = 4;
        }

        /// <summary>
        /// 追加枪手系两个职业(<see cref="JobCombatProfile.GunnerJob"/>、<see cref="JobCombatProfile.FemaleGunnerJob"/>)的主动技能第一批普通配方;
        /// 在 <see cref="AttachCrossJobDefaults"/> 末尾、增益九条之后链进默认表。注意不能引用 <see cref="Default"/>(它正在初始化)。
        /// 每条都登记为"射击链里无条件取消"(<see cref="GunnerShotCancelClass.Unconditional"/>)。
        /// </summary>
        private static SkillRecipes AttachGunnerAttackDefaults(SkillRecipes baseRecipes)
        {
            var recipes = new List<JobRecipeEntry>();
            foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
            {
                bool female = job == JobCombatProfile.FemaleGunnerJob;
                recipes.Add(new JobRecipeEntry(job, GunnerAttackS58(GunnerAttackKeys.S58, GunnerAttackKeys.S58Object, female), "S58", GunnerShotCancelClass.Unconditional));
                recipes.Add(new JobRecipeEntry(job, GunnerAttackS33(GunnerAttackKeys.S33), "S33", GunnerShotCancelClass.Unconditional));
                recipes.Add(new JobRecipeEntry(job, GunnerAttackS30(GunnerAttackKeys.S30), "S30", GunnerShotCancelClass.Unconditional));
            }
            return baseRecipes.WithJobScoped(jobRecipes: recipes);
        }

        /// <summary>
        /// S58(枪手系状态 0x1f,单段定点放对象):施放动作是 [etc motion] 第 35 项,身体不打人(没设攻击信息、两个伤害列都是 -1);
        /// 动画播到第 3 帧的开头放一个被动对象:主角前方 65 像素、纵深偏移 0、离地高度按性别(男 115、女 94),朝向同主角,伤害取 [level info] 第 0 列(百分比,没有固定值列),
        /// 对象用自己的 .obj 攻击框命中,同一目标只打一次。不滑行(两个滑行下标都是 -1)。
        /// 动画播放倍率取枪方案的挥击速度千分(<see cref="SkillRateSource.FromSwingPermille"/>;已含攻击速度,系数里除掉主角已有的倍率,不乘两遍,推断);
        /// 状态结束时刻 = 前 3 帧动画时长按有效倍率折成墙钟 + [static data] 第 0 项(恢复毫秒) × 1000 ÷ 收枪速度千分(<see cref="SkillHoldKind.FromFrameStart"/>),
        /// 不看动画播没播完:比动画总时长早就截断,比它晚就定在最后一帧等到那一刻。没有枪或方案读不到时两个千分都取中性 1000(占位)。
        /// 未接线项:[level info] 第 1 列(敌人僵直时间比率)、[static data] 第 1、2 项(对象创建参数)、第 3 项(攻击次数上限,不大于 1 时与"每个目标只打一次"等价)。
        /// <paramref name="objectId"/> 是被动对象编号(passiveobject.lst 的键),<paramref name="female"/> 选离地高度。
        /// </summary>
        public static SkillRecipe GunnerAttackS58(int skillId, int objectId, bool female)
        {
            return new SkillRecipe(skillId,
                    new[]
                    {
                        new SkillStageSpec(motionIndex: GunnerAttackRules.S58MotionIndex, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0),
                    },
                    slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: 1, slideFollowsHeldDirection: false,
                    objects: new[]
                    {
                        new SkillObjectSpec(objectId: objectId, stage: 0, frame: GunnerAttackRules.S58ObjectFrame, damageRateColumn: GunnerAttackRules.S58DamageRateColumn,
                            damageFixedColumn: SkillObjectSpec.NoColumn, forwardX: GunnerAttackRules.S58ForwardX, offsetY: 0, offsetZ: GunnerAttackRules.S58Height(female)),
                    },
                    bodyHit: new SkillBodyHitSpec(holds: new[]
                    {
                        new SkillStageHold(stage: 0, kind: SkillHoldKind.FromFrameStart, staticIndex: GunnerAttackRules.S58RecoveryStaticIndex, frame: GunnerAttackRules.S58ObjectFrame),
                    }))
                .WithRateSource(SkillRateSource.FromSwingPermille())
                .WithUnwired(
                    new UnwiredColumn(false, 1, UnwiredCategory.StiffnessRatio),
                    new UnwiredColumn(true, 1, UnwiredCategory.ObjectParam),
                    new UnwiredColumn(true, 2, UnwiredCategory.ObjectParam),
                    new UnwiredColumn(true, GunnerAttackRules.S58HitCapStaticIndex, UnwiredCategory.ObjectHitCap));
        }

        /// <summary>
        /// S33(枪手系状态 0x17,单段身体命中):施放动作是 [etc motion] 第 14 项,攻击信息取 [etc attack info] 第 3 项,伤害取 [level info] 的百分比第 6 列与固定值第 0 列;
        /// 身体动画自带攻击框,命中一次(同一目标只打一次);没有放出的对象、不滑行、不放特效。
        /// 动画播放倍率 = 1 + [level info] 第 1 列 × 0.01(<see cref="SkillRateSource.FromLevelColumn"/>,纯技能因子直接当 rateScale)。
        /// 未接线项:第 2 列(眩晕几率)、第 3 列(眩晕等级)、第 4 列(眩晕持续时间)、第 5 列(击退时间比率);命中仍走普通受击硬直。
        /// </summary>
        public static SkillRecipe GunnerAttackS33(int skillId)
        {
            return new SkillRecipe(skillId,
                    new[]
                    {
                        new SkillStageSpec(motionIndex: GunnerAttackRules.S33MotionIndex, attackInfoIndex: GunnerAttackRules.S33AttackInfoIndex,
                            damageRateColumn: GunnerAttackRules.S33DamageRateColumn, damageFixedColumn: GunnerAttackRules.S33DamageFixedColumn,
                            effectIndex: -1, effectFrame: 0, slides: false),
                    },
                    slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false)
                .WithRateSource(SkillRateSource.FromLevelColumn(GunnerAttackRules.S33RateColumn))
                .WithUnwired(
                    new UnwiredColumn(false, 2, UnwiredCategory.StunChance),
                    new UnwiredColumn(false, 3, UnwiredCategory.StunLevel),
                    new UnwiredColumn(false, 4, UnwiredCategory.StunDuration),
                    new UnwiredColumn(false, 5, UnwiredCategory.KnockbackRatio));
        }

        /// <summary>
        /// S30(枪手系状态 0x14,单段身体命中):施放动作是 [etc motion] 第 11 项,攻击信息取 [etc attack info] 第 1 项,伤害取 [level info] 的百分比第 0 列与固定值第 3 列;
        /// 身体动画自带攻击框,命中一次(同一目标只打一次);没有放出的对象、不滑行(原版有一段前冲,这一版不做)、不放特效。
        /// 动画播放倍率 = 1 + [level info] 第 1 列 × 0.01(<see cref="SkillRateSource.FromLevelColumn"/>,同 S33)。没有 [static data]。
        /// 未接线项:第 2 列(原版存进一个没读通的字段,<see cref="UnwiredCategory.ReservedColumn"/>);技能结束时的被动附加体也不做。
        /// </summary>
        public static SkillRecipe GunnerAttackS30(int skillId)
        {
            return new SkillRecipe(skillId,
                    new[]
                    {
                        new SkillStageSpec(motionIndex: GunnerAttackRules.S30MotionIndex, attackInfoIndex: GunnerAttackRules.S30AttackInfoIndex,
                            damageRateColumn: GunnerAttackRules.S30DamageRateColumn, damageFixedColumn: GunnerAttackRules.S30DamageFixedColumn,
                            effectIndex: -1, effectFrame: 0, slides: false),
                    },
                    slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false)
                .WithRateSource(SkillRateSource.FromLevelColumn(GunnerAttackRules.S30RateColumn))
                .WithUnwired(new UnwiredColumn(false, GunnerAttackRules.S30ReservedColumn, UnwiredCategory.ReservedColumn));
        }
    }
}
