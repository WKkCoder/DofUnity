using System;
using System.Collections.Generic;

// 神枪手线 M4(增益九条):枪手系两个职业(神枪手、女神枪手)的增益登记。
// 九条里四条是弹药制增益(状态 0x0d 两段投掷 + 持有物,匿名号 S04 S05 S06 S10),五条是限时增益(状态 0x11,匿名号 S21 S22 S23 S24 S25),
// 另有一条被动(匿名号 Pa)给弹药制增益加弹药数。
//
// 这个文件是整个仓库里唯一出现真实 (职业, 技能号) 键的地方:每一条登记都带匿名号注释与机器可读的 Label 字段,别处(其他源码、测试、检查命令的输出)只用匿名号。
// 登记里只有引擎常量与读码结构——列号、[static data] 下标、显示倍率(1、0.1、0.001)、条件枚举、模式序号;没有任何 PVF 里的玩法数值。
namespace Dnf.Play
{
    public sealed partial class SkillRecipes
    {
        /// <summary>枪手系两个职业登记的技能号全表(两个职业的局部技能号相同)。真实键只在这里写一遍。</summary>
        private static class GunnerKeys
        {
            // ---- 弹药制增益(状态 0x0d) ----
            public const int S04 = 1;
            public const int S05 = 2;
            public const int S06 = 30;
            public const int S10 = 52;

            // ---- 限时增益(状态 0x11) ----
            public const int S21 = 33;
            public const int S22 = 37;
            public const int S23 = 46;
            public const int S24 = 60;
            public const int S25 = 62;

            // ---- 被动(给弹药制增益加弹药数) ----
            public const int Pa = 49;
        }

        /// <summary>
        /// 追加枪手系两个职业(<see cref="JobCombatProfile.GunnerJob"/>、<see cref="JobCombatProfile.FemaleGunnerJob"/>)的增益九条;
        /// 在 <see cref="AttachCrossJobDefaults"/> 末尾链进默认表。注意不能引用 <see cref="Default"/>(它正在初始化)。
        /// </summary>
        private static SkillRecipes AttachGunnerDefaults(SkillRecipes baseRecipes)
        {
            var buffs = new List<JobBuffEntry>();
            var throws = new List<JobThrowEntry>();
            foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
            {
                throws.Add(new JobThrowEntry(job, GunnerHoldingS04(GunnerKeys.S04, GunnerKeys.Pa)));     // S04
                throws.Add(new JobThrowEntry(job, GunnerHoldingS05(GunnerKeys.S05, GunnerKeys.Pa)));     // S05
                throws.Add(new JobThrowEntry(job, GunnerHoldingS06(GunnerKeys.S06, GunnerKeys.Pa)));     // S06
                throws.Add(new JobThrowEntry(job, GunnerHoldingS10(GunnerKeys.S10, GunnerKeys.Pa)));     // S10
                buffs.Add(new JobBuffEntry(job, GunnerBuffS21(GunnerKeys.S21)));                         // S21
                buffs.Add(new JobBuffEntry(job, GunnerBuffS22(GunnerKeys.S22)));                         // S22
                buffs.Add(new JobBuffEntry(job, GunnerBuffS23(GunnerKeys.S23)));                         // S23
                buffs.Add(new JobBuffEntry(job, GunnerBuffS24(GunnerKeys.S24)));                         // S24
                buffs.Add(new JobBuffEntry(job, GunnerBuffS25(GunnerKeys.S25)));                         // S25
            }
            return baseRecipes.WithJobScoped(jobBuffs: buffs, jobThrows: throws);
        }

        // ================= A2:五条限时增益(状态 0x11),持续时间都取 [level info] 第 0 列 =================

        /// <summary>
        /// S21:攻击力百分比(列 1,进 <see cref="BuffStatIds.PhysicalAttack"/> 与 <see cref="BuffStatIds.MagicalAttack"/> 的百分比模式,取哪两个号是
        /// <see cref="GunnerBuffRules.ChosenAttackUp"/> 一处开关),只在跳跃射击生效;列 2 到 6 是五个枪种的跳跃射击发射数上限(枪种顺序见 <see cref="GunKinds"/>;
        /// M4X 起有消费者:空中开枪序列开始时把当前枪种那一列加在枪表发数上限上,见 <see cref="GunnerBuffRules.JumpShotCapBonus"/>;类别词仍留在登记里作证)。
        /// </summary>
        public static BuffRecipe GunnerBuffS21(int skillId)
        {
            GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int physicalStat, out int magicalStat);
            return new BuffRecipe(skillId, (BuffStat)physicalStat, durationColumn: 0, amountStaticIndex: -1, amountColumn: 1)
                .WithPrimaryRule(BuffValueMode.Percent, BuffCondition.JumpShotOnly)
                .WithExtraStats(
                    new BuffStatEntry(magicalStat, -1, 1, 1.0, BuffValueMode.Percent, BuffCondition.JumpShotOnly),
                    new BuffStatEntry(BuffStatIds.InternalShotCapRevolver, -1, 2, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap),
                    new BuffStatEntry(BuffStatIds.InternalShotCapAuto, -1, 3, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap),
                    new BuffStatEntry(BuffStatIds.InternalShotCapMusket, -1, 4, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap),
                    new BuffStatEntry(BuffStatIds.InternalShotCapHandCannon, -1, 5, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap),
                    new BuffStatEntry(BuffStatIds.InternalShotCapBowgun, -1, 6, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap))
                .WithLabel("S21");
        }

        /// <summary>
        /// S22:只登记持续时间。列 1 是浮空力百分比,但它的倍率不是 10 的幂(读码得到的是运行期常量),所以不写进库:只用 <see cref="UnwiredColumn"/> 记一条
        /// "第 1 列、浮空力"的未接线项(不取数,不写任何倍率)。
        /// </summary>
        public static BuffRecipe GunnerBuffS22(int skillId)
        {
            return new BuffRecipe(skillId, (BuffStat)BuffStatIds.InternalFloatPower, durationColumn: 0, amountStaticIndex: -1, amountColumn: -1)
                .WithUnwired(new UnwiredColumn(false, 1, UnwiredCategory.FloatPower))
                .WithLabel("S22");
        }

        /// <summary>
        /// S23:友方机器人的属性(都只落表):生命上限百分比(列 1)、力量(列 2)、智力(列 3)、移动速度百分比(列 4,显示倍率 0.1)。
        /// </summary>
        public static BuffRecipe GunnerBuffS23(int skillId)
        {
            return new BuffRecipe(skillId, (BuffStat)BuffStatIds.MaxHpPercent, durationColumn: 0, amountStaticIndex: -1, amountColumn: 1)
                .WithPrimaryRule(BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.RobotMaxHp)
                .WithExtraStats(
                    new BuffStatEntry(BuffStatIds.InternalRobotStrength, -1, 2, 1.0, BuffValueMode.Sum, BuffCondition.None, UnwiredCategory.RobotStrength),
                    new BuffStatEntry(BuffStatIds.InternalRobotIntelligence, -1, 3, 1.0, BuffValueMode.Sum, BuffCondition.None, UnwiredCategory.RobotIntelligence),
                    new BuffStatEntry(BuffStatIds.MoveSpeedPercent, -1, 4, 0.1, BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.RobotMoveSpeed))
                .WithLabel("S23");
        }

        /// <summary>S24:物理暴击伤害(列 1,类型 50,模式定为 0 即加和;<see cref="AttackerPanel.CriticalAdd"/> 的消费者),只在手持左轮时生效。</summary>
        public static BuffRecipe GunnerBuffS24(int skillId)
        {
            return new BuffRecipe(skillId, (BuffStat)BuffStatIds.PhysicalCriticalDamage, durationColumn: 0, amountStaticIndex: -1, amountColumn: 1)
                .WithPrimaryRule(BuffValueMode.Sum, BuffCondition.RevolverOnly)
                .WithLabel("S24");
        }

        /// <summary>
        /// S25:命中率百分比(列 1,显示倍率 0.1,疑似属性号 33,只落表)加攻击力百分比(列 2,同 S21 的一处开关,百分比模式);
        /// 攻击力那一项只对技能白名单里的技能生效,白名单现在是空表(= 永不生效,名单内容由 M5 填)。
        /// </summary>
        public static BuffRecipe GunnerBuffS25(int skillId)
        {
            GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int physicalStat, out int magicalStat);
            return new BuffRecipe(skillId, (BuffStat)BuffStatIds.GoodHit, durationColumn: 0, amountStaticIndex: -1, amountColumn: 1, amountScale: 0.1)
                .WithPrimaryRule(BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.HitRate)
                .WithExtraStats(
                    new BuffStatEntry(physicalStat, -1, 2, 1.0, BuffValueMode.Percent, BuffCondition.SkillWhitelist),
                    new BuffStatEntry(magicalStat, -1, 2, 1.0, BuffValueMode.Percent, BuffCondition.SkillWhitelist))
                .WithWhitelist()
                .WithLabel("S25");
        }

        // ================= A1:四条弹药制增益(状态 0x0d 两段投掷 + 持有物) =================
        // 共同点:阶段 0 的时长是施法时间(随施法速度折算),姿态 [throw motion 1-1];阶段 1 的时长是 [static data] 第 0 位(0 = 马上到时),姿态 [throw motion 1-2];
        // 阶段 1 进来时装载持有物;没有伤害物体,也没有任何要读的动画命中信息。

        /// <summary>
        /// S04:弹药数列 0;列 A = 列 1(附加魔法攻击力%),列 B = 列 2(对特定怪类型的附加魔法攻击力%,落 <see cref="ConditionalRateTarget.Monster"/> 且要调用方给类型符合);
        /// 被动加成取被动的第 0 列;[static data] 第 2、3 位(爆炸次数上限、第二次爆炸攻击比率)只落表;模式序号 0。
        /// </summary>
        public static ThrowRecipe GunnerHoldingS04(int skillId, int passiveSkillId)
        {
            return ThrowRecipe.ForHolding(skillId, shootStaticIndex: 0, poseSelector: 1, new GunnerHoldingSpec(
                label: "S04", modeIndex: 0, ammoColumn: 0,
                columnA: 1, kindA: AdditionalPercentKind.Magical,
                columnB: 2, targetB: ConditionalRateTarget.Monster, targetBNeedsTypeMatch: true,
                passiveSkillId: passiveSkillId, passiveColumn: 0,
                unwired: new[]
                {
                    new UnwiredColumn(true, 2, UnwiredCategory.ExplosionCap),
                    new UnwiredColumn(true, 3, UnwiredCategory.SecondExplosionRate),
                }));
        }

        /// <summary>
        /// S05:弹药数列 0;列 A = 列 3(魔法),列 B = 列 5(同 S04);列 1、2、4 是冰冻等级、几率、持续时间,按这个顺序记进持有物的"异常状态表"(只落表,没有施加冰冻的代码);
        /// 被动加成第 0 列;模式序号 1。
        /// </summary>
        public static ThrowRecipe GunnerHoldingS05(int skillId, int passiveSkillId)
        {
            return ThrowRecipe.ForHolding(skillId, shootStaticIndex: 0, poseSelector: 1, new GunnerHoldingSpec(
                label: "S05", modeIndex: 1, ammoColumn: 0,
                columnA: 3, kindA: AdditionalPercentKind.Magical,
                columnB: 5, targetB: ConditionalRateTarget.Monster, targetBNeedsTypeMatch: true,
                passiveSkillId: passiveSkillId, passiveColumn: 0,
                list: new[]
                {
                    new UnwiredColumn(false, 1, UnwiredCategory.FreezeLevel),
                    new UnwiredColumn(false, 2, UnwiredCategory.FreezeChance),
                    new UnwiredColumn(false, 4, UnwiredCategory.FreezeDuration),
                }));
        }

        /// <summary>S06:弹药数列 0;列 A = 列 1(魔法),列 B = 列 2(同 S04);被动加成第 0 列;模式序号 3。</summary>
        public static ThrowRecipe GunnerHoldingS06(int skillId, int passiveSkillId)
        {
            return ThrowRecipe.ForHolding(skillId, shootStaticIndex: 0, poseSelector: 1, new GunnerHoldingSpec(
                label: "S06", modeIndex: 3, ammoColumn: 0,
                columnA: 1, kindA: AdditionalPercentKind.Magical,
                columnB: 2, targetB: ConditionalRateTarget.Monster, targetBNeedsTypeMatch: true,
                passiveSkillId: passiveSkillId, passiveColumn: 0));
        }

        /// <summary>
        /// S10:弹药数列 0;列 A = 列 1(附加<b>物理</b>攻击力%),列 B = 列 2(对特定护甲类型的伤害%,推断落 <see cref="ConditionalRateTarget.Fort"/>,
        /// 防御者护甲类别是开关,不需要调用方另给类型符合);被动加成取被动的<b>第 1 列</b>;模式序号 4。
        /// </summary>
        public static ThrowRecipe GunnerHoldingS10(int skillId, int passiveSkillId)
        {
            return ThrowRecipe.ForHolding(skillId, shootStaticIndex: 0, poseSelector: 1, new GunnerHoldingSpec(
                label: "S10", modeIndex: 4, ammoColumn: 0,
                columnA: 1, kindA: AdditionalPercentKind.Physical,
                columnB: 2, targetB: ConditionalRateTarget.Fort, targetBNeedsTypeMatch: false,
                passiveSkillId: passiveSkillId, passiveColumn: 1));
        }
    }
}
