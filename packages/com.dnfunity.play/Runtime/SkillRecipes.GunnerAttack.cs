using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M5a(枪手主动技能第一批,机制类 ③ 定点 / 身体命中):枪手系两个职业(神枪手、女神枪手)的普通配方登记。
// 匿名号 S58(枪手系状态 0x1f:定点放一个带攻击框的被动对象,身体不打人)与 S33(枪手系状态 0x17:身体动画带攻击框,命中一次,无对象);
// 第二优先的 S30(枪手系状态 0x14:同属身体命中)在 S58、S33 的规则与测试全绿之后一并登记;神枪手线 M5b-1 起 S30 另带一段帧触发的前冲(E-593)。
// M5b-1 同批登记 S31(同一个状态 0x14 的另一个入口,"部分实现(缺连射)"):它不是自己的技能信息,而是借 S30 的 .skl 与等级(SkillRecipe.TableSkillId,E-595),不位移,
// 命中后进一段"保持"(抓取 ≥ 200 毫秒,E-595、E-622)再交给 AuxCastHandover 接口——连射阶段(状态 0x1a)归 M5e-1,默认交接口直接结束技能。
// 枪手系的状态号与剑魂的编号不是一套,别拿去对。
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
//   · S30 前冲的速度类千分(原版乘一个约等于攻速倍率的系数,这一版不乘,占位)、前冲期间的怪物碰撞(只查可走区)、联网远端主角的前冲;S30 第 2 列的去向(原版存进枪手侧没有读者的参数格,只落表,类别 ReservedColumn);
//   · 把技能号写进射击链子弹的出身(HeroShotOrigin.SkillId)——取消链放技能不改子弹出身。M5b-1 起只有 S31 的身体命中带出身技能号(SkillRecipe.OriginSkillId = 它自己的号,E-598,
//     S25 的技能白名单里有它);S58、S33、S30 的命中仍走缺省出身(技能号 0),技能放出去的对象与子弹也不受影响;
//   · S31 保持阶段里的怪物控制(按进状态 9、两个受保护字节标志、松开时 200 毫秒的位置补间与放回受击状态 4、辅助体挂接、动作第 2 帧重播)与连射(状态 0x1a):占位,只记账;
//     "吃控制类、不免疫"两条判断取"命中后仍存活";被动附加体(叠层增益)不做,它只在离开 0x1a 时才挂(M5e-1);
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

        /// <summary>
        /// S30 的第 2 列:原版把它存进攻击者身上的"第二个攻击效果参数"格(受保护的整数格,与相邻一格成对),枪手两个类的可读代码里没有任何读者,
        /// 所以只落表、不接线(<see cref="UnwiredCategory.ReservedColumn"/>;E-594)。
        /// </summary>
        public const int S30ReservedColumn = 2;

        /// <summary>
        /// 第一批里"只做了一部分"的技能匿名号(神枪手线 M5b-1):S31 的抓取保持与交接口已做,连射阶段(状态 0x1a)没做(归 M5e-1)。
        /// 命令行检查按这张表打"部分实现 K 条(缺连射:S31)"。内容字面钉在测试里,改这里要有意识地同步改测试。
        /// </summary>
        public static IReadOnlyList<string> PartialSkillLabels { get; } = Array.AsReadOnly(new[] { "S31" });

        /// <summary>
        /// S31 保持阶段的最短保持毫秒:状态 0x14 里"状态计时 ≥ 200 毫秒即离开"的代码立即数(E-595、E-622;M5b-1,<see cref="SkillHoldSpec.MinHoldMs"/>)。
        /// S30 不挂保持规格,不用它。
        /// </summary>
        public const int S31MinHoldMs = 200;

        /// <summary>S30 前冲所在的段(单段配方,第 0 段)。</summary>
        public const int S30LungeStage = 0;

        /// <summary>
        /// S30 前冲的起始帧:状态 0x14 的逐帧块在"主动画帧号不小于 1"的第一步发一次(M5b-1,E-593;客户端代码立即数)。
        /// </summary>
        public const int S30LungeStartFrame = 1;

        /// <summary>S30 前冲的起滑速度(像素/秒,客户端代码立即数,存无符号;单位是推断;原版再乘一个速度类系数,这一版不乘,占位)。</summary>
        public const int S30LungeSpeed = 600;

        /// <summary>S30 前冲的减速度(像素/秒²,客户端代码立即数,存无符号,发射时取与速度相反的符号):速度 ÷ 减速度 = 停止时刻 75 毫秒,总位移 22.5 像素(中性速度类下)。</summary>
        public const int S30LungeDecel = 8000;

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

            // ---- 枪手系状态 0x14:身体命中(另有帧触发的前冲) ----
            public const int S30 = 4;

            // ---- 枪手系状态 0x14 的另一个入口(S31:同一个状态,模式不同;技能信息与等级借 S30 的) ----
            public const int S31 = 14;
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
                recipes.Add(new JobRecipeEntry(job, GunnerAttackS31(GunnerAttackKeys.S31, GunnerAttackKeys.S30), "S31", GunnerShotCancelClass.Unconditional));      // M5b-1:S31,借 S30 的表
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
        /// 身体动画自带攻击框,命中一次(同一目标只打一次);没有放出的对象、不放特效。
        /// 不走通用起滑(<c>slides: false</c>,两个滑行下标都是 -1),唯一的位移来源是 M5b-1 加上的帧触发前冲(<see cref="SkillBodyHitSpec.FrameLunges"/>,E-593):
        /// 放技能那一步按着朝向一侧的方向键,动画走到第 <see cref="GunnerAttackRules.S30LungeStartFrame"/> 帧的第一步往前冲一次
        /// (速度 <see cref="GunnerAttackRules.S30LungeSpeed"/>、减速度 <see cref="GunnerAttackRules.S30LungeDecel"/>,中性速度类下总位移 22.5 像素);没按、反着按、只按上下都原地。
        /// 动画播放倍率 = 1 + [level info] 第 1 列 × 0.01(<see cref="SkillRateSource.FromLevelColumn"/>,同 S33)。没有 [static data]。
        /// 未接线项:第 2 列(原版存进"第二个攻击效果参数"格,枪手侧没有读者,<see cref="UnwiredCategory.ReservedColumn"/>)。
        /// 不做:前冲的速度类千分(原版乘一个约等于攻速倍率的系数,占位)、技能结束时的被动附加体(0x14 的离开块传的是 S30 的号,不在白名单表里,本来就是空操作,E-596)。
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
                    slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false,
                    bodyHit: new SkillBodyHitSpec(frameLunges: new[]
                    {
                        new SkillFrameLunge(stage: GunnerAttackRules.S30LungeStage, startFrame: GunnerAttackRules.S30LungeStartFrame,
                            speed: GunnerAttackRules.S30LungeSpeed, decel: GunnerAttackRules.S30LungeDecel),
                    }))
                .WithRateSource(SkillRateSource.FromLevelColumn(GunnerAttackRules.S30RateColumn))
                .WithUnwired(new UnwiredColumn(false, GunnerAttackRules.S30ReservedColumn, UnwiredCategory.ReservedColumn));
        }

        /// <summary>
        /// S31(枪手系状态 0x14 的另一个入口,"部分实现(缺连射)",神枪手线 M5b-1,E-595):动作、攻击信息、伤害百分比与固定值列、动画变速列、未接线的第 2 列都与 S30 同形
        /// (原版里它直接取 S30 的技能信息与等级,不是自己的),<b>没有前冲</b>(S31 从不位移);所以配方是 S30 的形状 + <see cref="SkillRecipe.TableSkillId"/> = S30 的技能号:
        /// 所有"等级列"取数(伤害、动画变速、怪物状态载荷)用 S30 的 .skl 与 S30 学到的等级,耗蓝与冷却是 S31 自己的;S30 没学会时 S31 放不出(<see cref="SkillCastResult.NotBound"/>)。
        /// 身体命中带出身技能号(<see cref="SkillRecipe.OriginSkillId"/> = S31 自己的号,E-598):S25 的技能白名单里有 S31,M4 的白名单条件因此对它的命中生效(S30、S58、S33 不记)。
        /// 带保持规格(<see cref="SkillRecipe.Hold"/>,最短 <see cref="GunnerAttackRules.S31MinHoldMs"/> 毫秒):打中了仍存活的怪物就进保持阶段,满时间后问交接缝(<see cref="IAuxCastHandover"/>),
        /// 默认交接口(<see cref="AuxCastHandovers.EndDirectly"/>)不接手、直接结束技能回站立——连射(状态 0x1a)接上之前,这就是 S31 的全部效果。
        /// <paramref name="skillId"/> 是 S31 自己的技能号,<paramref name="tableSkillId"/> 是被借的 S30 的技能号。
        /// 不做:连射阶段(状态 0x1a,归神枪手线 M5e-1)、技能结束时的被动附加体(叠层增益,归统一钩子批,M5e-1;被动附加体只在离开 0x1a 时才挂,所以保持满了直接结束的这条路上本来就没有它)。
        /// 保持阶段里怪物被按进状态 9、两个受保护字节标志、松开时的目标补间与放回受击状态、辅助体挂接、动作第 2 帧重播都是占位(只记账,不碰怪物与动画)。
        /// </summary>
        public static SkillRecipe GunnerAttackS31(int skillId, int tableSkillId)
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
                .WithUnwired(new UnwiredColumn(false, GunnerAttackRules.S30ReservedColumn, UnwiredCategory.ReservedColumn))
                .WithTableSkill(tableSkillId)
                .WithOriginSkill(skillId)
                .WithHold(new SkillHoldSpec(GunnerAttackRules.S31MinHoldMs));
        }
    }
}
