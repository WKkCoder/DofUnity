using System;
using System.Collections.Generic;

// 神枪手线 M4(增益九条)的共用小类型:取值方式、生效条件、"已落表、未接线"类别词、枪种号、一击的上下文与属性消费的结果。
// 这里只有引擎常量与数据形状,没有任何 PVF 里的数据值;真实的 (职业, 技能号) 只出现在 SkillRecipes.Gunner.cs 一个文件里。
namespace Dnf.Play
{
    /// <summary>
    /// 增益数值的取值方式(服务端 loadValueType:"+" → 0、"%" → 1、其余 → 2;客户端属性应用函数按类型分别处理两种模式,台账 E-534)。
    /// 同一个属性号下两种模式落进不同的格子:类型 0 与 1 的模式 0 是整数加和、模式 ≠ 0 是"值 × 0.01 乘进倍率格";类型 6 与 7 只认模式 ≠ 0(整数加和进百分点格);
    /// 类型 50 只认模式 0(值 × 0.01 加进暴击倍率)。既有登记与 <see cref="HeroBuffs.Total"/> 只看 <see cref="Sum"/>(缺省)。
    /// </summary>
    public enum BuffValueMode
    {
        /// <summary>加和(模式 0,"+")。缺省:既有登记都是这一种。</summary>
        Sum = 0,

        /// <summary>百分比(模式 ≠ 0,"%")。</summary>
        Percent = 1,
    }

    /// <summary>
    /// 一条增益属性生效的条件。条件不在伤害结构里(E-535:武器与枪种、技能类别、跳跃状态都不是 SDC 的字段),由调用方在算这一击时判定,
    /// 判定集中在 <see cref="GunnerBuffRules.Evaluate"/> 一个纯函数里;这里只登记"这一条属于哪一种条件"。
    /// </summary>
    public enum BuffCondition
    {
        /// <summary>无条件。</summary>
        None = 0,

        /// <summary>只在跳跃射击(空中序列)的这一击生效。</summary>
        JumpShotOnly = 1,

        /// <summary>只在手持左轮(枪种号 <see cref="GunKinds.Revolver"/>)时的这一击生效。</summary>
        RevolverOnly = 2,

        /// <summary>只在这一击是白名单里某个技能放出来的时候生效;白名单是空表就永不生效(名单内容由 M5 填)。</summary>
        SkillWhitelist = 3,
    }

    /// <summary>
    /// 三个条件伤害率(<c>HumanRate</c>、<c>FortRate</c>、<c>MonsterRate</c>,E-110)里,一个"特定类型时的伤害%"列要落进哪几个(可以多选)。
    /// 哪个技能落哪个是推断(台账【推】):防御者的护甲类别只分三种开关(0x14、0x15、都不是 0x14 到 0x16),"特定类型"具体是哪几种读不到。
    /// </summary>
    [Flags]
    public enum ConditionalRateTarget
    {
        None = 0,
        Human = 1,
        Fort = 2,
        Monster = 4,
    }

    /// <summary>附加攻击力百分比落在物理一侧还是魔法一侧(类型 6 与类型 7)。</summary>
    public enum AdditionalPercentKind
    {
        Physical = 0,
        Magical = 1,
    }

    /// <summary>
    /// "已落表、未接线"的类别词:这一列已经登记、取到数,但还没有消费者(只落表留证)。检查命令只打印匿名号、列号与这个类别词,不打印任何数值。
    /// </summary>
    public enum UnwiredCategory
    {
        None = 0,

        /// <summary>浮空力百分比。</summary>
        FloatPower,

        /// <summary>命中率百分比。</summary>
        HitRate,

        /// <summary>友方机器人的生命上限百分比。</summary>
        RobotMaxHp,

        /// <summary>友方机器人的力量。</summary>
        RobotStrength,

        /// <summary>友方机器人的智力。</summary>
        RobotIntelligence,

        /// <summary>友方机器人的移动速度百分比。</summary>
        RobotMoveSpeed,

        /// <summary>跳跃射击的发射数上限(五个枪种各一列;M4X 起已有消费者 <see cref="GunnerBuffRules.JumpShotCapBonus"/>,S21 的登记里留着这个类别词作证,清单里不再列出)。</summary>
        ShotCap,

        /// <summary>爆炸次数上限。</summary>
        ExplosionCap,

        /// <summary>第二次爆炸的攻击力比率。</summary>
        SecondExplosionRate,

        /// <summary>冰冻等级(神枪手线 MS-1 起有消费者:子弹命中折成怪物身上的冰冻,<see cref="MonsterStatusRules"/>;不再算占位)。</summary>
        FreezeLevel,

        /// <summary>冰冻几率(同上,MS-1 起有消费者)。</summary>
        FreezeChance,

        /// <summary>冰冻持续时间(同上,MS-1 起有消费者)。</summary>
        FreezeDuration,

        // ---- 以下是神枪手线 M5a(主动技能第一批)追加的类别词:加在末尾,既有数值不变 ----

        /// <summary>眩晕几率(神枪手线 MS-1 起有消费者:身体命中折成怪物身上的眩晕,<see cref="MonsterStatusRules"/>;不再算占位)。</summary>
        StunChance,

        /// <summary>眩晕等级(同上,MS-1 起有消费者)。</summary>
        StunLevel,

        /// <summary>眩晕持续时间(同上,MS-1 起有消费者)。</summary>
        StunDuration,

        /// <summary>击退时间比率。</summary>
        KnockbackRatio,

        /// <summary>敌人僵直时间比率。</summary>
        StiffnessRatio,

        /// <summary>放出的对象的创建参数(对象的运动与行为在原生对象类里,没读;项目里只放不动的带攻击框的动画)。</summary>
        ObjectParam,

        /// <summary>对象的"攻击次数上限"([static data] 的一位):项目的对象按"每个目标只打一次"算,这一位不大于 1 时与它等价,大于 1 就是占位。</summary>
        ObjectHitCap,

        /// <summary>登记了但原版用途没读通的数据位(例如某个技能进入块里存进一个未读字段的列)。</summary>
        ReservedColumn,
    }

    /// <summary>一个"已落表、未接线"的数据位:[level info] 的某一列或 [static data] 的某一位,加上类别词。</summary>
    public readonly struct UnwiredColumn
    {
        public UnwiredColumn(bool isStatic, int index, UnwiredCategory category)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "列号或静态位下标不能为负");
            }
            IsStatic = isStatic;
            Index = index;
            Category = category;
        }

        /// <summary>true = [static data] 的下标;false = [level info] 的列号。</summary>
        public bool IsStatic { get; }

        public int Index { get; }

        public UnwiredCategory Category { get; }
    }

    /// <summary>
    /// 枪种号(客户端枪支子类型,虚槽 +0x7ac 的返回值;台账 E-517 的枚举:0 左轮、1 自动、2 火枪、3 手炮、4 弩)。
    /// 代码里没有枪种枚举,条件判定用这里的具名常量;不含枪信息表里的任何整数。
    /// </summary>
    public static class GunKinds
    {
        public const int Revolver = 0;
        public const int Auto = 1;
        public const int Musket = 2;
        public const int HandCannon = 3;
        public const int Bowgun = 4;

        /// <summary>没有给枪种(<see cref="GunnerShotContext"/> 的缺省)。</summary>
        public const int Unknown = -1;
    }

    /// <summary>
    /// 一条已挂上的增益里的一项属性(主属性与每条额外属性各一项):属性号、取值方式、生效条件与按当前等级折算好的数值。
    /// 数值是"整数 × 显示倍率"的结果(同 <see cref="HeroBuff.Amount"/>)。
    /// </summary>
    public readonly struct HeroBuffEntry
    {
        public HeroBuffEntry(int statType, BuffValueMode mode, BuffCondition condition, double value)
        {
            StatType = statType;
            Mode = mode;
            Condition = condition;
            Value = value;
        }

        public int StatType { get; }

        public BuffValueMode Mode { get; }

        public BuffCondition Condition { get; }

        public double Value { get; }
    }

    /// <summary>
    /// 算一击伤害时调用方给的上下文:这一击是不是跳跃射击、当前枪种、是哪个技能放出来的、有没有从"持有物"里扣了一发弹药、目标是不是持有物那一列要求的类型。
    /// 缺省值(<c>default</c>)是"普攻、枪种未知、没扣弹药、类型不符"——什么条件都不满足。
    /// </summary>
    public readonly struct GunnerShotContext
    {
        private readonly int _gunKindPlusOne;

        public GunnerShotContext(bool isJumpShot, int gunKind, int skillId, bool usesHolding, bool targetTypeMatches)
        {
            IsJumpShot = isJumpShot;
            _gunKindPlusOne = gunKind + 1;
            SkillId = skillId;
            UsesHolding = usesHolding;
            TargetTypeMatches = targetTypeMatches;
        }

        /// <summary>这一击是跳跃射击(空中序列)。</summary>
        public bool IsJumpShot { get; }

        /// <summary>当前枪种(<see cref="GunKinds"/>);没给是 <see cref="GunKinds.Unknown"/>。</summary>
        public int GunKind => _gunKindPlusOne - 1;

        /// <summary>放出这一击的技能号;0 是普攻。</summary>
        public int SkillId { get; }

        /// <summary>这一击的子弹是从技能效果持有物里扣的弹药,且那个持有物此刻还是主角身上的那一个(射击链:放行时 <see cref="RoomCombatSession.HeroFiredOneShot"/> 扣弹药、把持有物记在子弹上,命中时比对后填进来)。</summary>
        public bool UsesHolding { get; }

        /// <summary>目标的类型符合持有物"特定类型"那一列的要求(怪物类型不在伤害结构里,由调用方判定)。</summary>
        public bool TargetTypeMatches { get; }
    }

    /// <summary>
    /// <see cref="GunnerBuffRules.Evaluate"/> 的结果:这一击里增益与持有物给出的各项输入。全是"没有时的中性值"起步——
    /// 加和 0、倍率 1.0、百分点 0——所以什么增益也没有时 <see cref="IsNeutral"/> 为真,折进攻击者面板后与没有增益逐位相同。
    /// </summary>
    public readonly struct ShotBuffEffects
    {
        public ShotBuffEffects(int physicalAttackSum, int magicalAttackSum, float physicalAttackMultiplier, float magicalAttackMultiplier,
            float physicalAdditionalPercent, float magicalAdditionalPercent, float criticalAdd, float humanRateAdd, float fortRateAdd, float monsterRateAdd)
        {
            PhysicalAttackSum = physicalAttackSum;
            MagicalAttackSum = magicalAttackSum;
            PhysicalAttackMultiplier = physicalAttackMultiplier;
            MagicalAttackMultiplier = magicalAttackMultiplier;
            PhysicalAdditionalPercent = physicalAdditionalPercent;
            MagicalAdditionalPercent = magicalAdditionalPercent;
            CriticalAdd = criticalAdd;
            HumanRateAdd = humanRateAdd;
            FortRateAdd = fortRateAdd;
            MonsterRateAdd = monsterRateAdd;
        }

        /// <summary>物理攻击力的加和(整数,已向零取整;属性号 0 的模式 0)。</summary>
        public int PhysicalAttackSum { get; }

        /// <summary>魔法攻击力的加和(整数;属性号 1 的模式 0,与 E-141 的既有消费同一份)。</summary>
        public int MagicalAttackSum { get; }

        /// <summary>物理攻击力的倍率格(1.0 起,每项加 值 × 0.01;属性号 0 的模式 ≠ 0)。</summary>
        public float PhysicalAttackMultiplier { get; }

        /// <summary>魔法攻击力的倍率格(属性号 1 的模式 ≠ 0)。</summary>
        public float MagicalAttackMultiplier { get; }

        /// <summary>附加物理攻击力的百分点(整数加和;属性号 6 的模式 ≠ 0 与持有物的物理列 A),进 <c>AttackerPanel.PhysicalPercent</c>。</summary>
        public float PhysicalAdditionalPercent { get; }

        /// <summary>附加魔法攻击力的百分点(属性号 7 的模式 ≠ 0 与持有物的魔法列 A),进 <c>AttackerPanel.MagicalPercent</c>。</summary>
        public float MagicalAdditionalPercent { get; }

        /// <summary>暴击倍率的加成(属性号 50 的模式 0:值 × 0.01 的合计),进 <c>AttackerPanel.CriticalAdd</c>。</summary>
        public float CriticalAdd { get; }

        /// <summary>加在 <c>HitInput.HumanRate</c> 上的百分点。</summary>
        public float HumanRateAdd { get; }

        /// <summary>加在 <c>HitInput.FortRate</c> 上的百分点。</summary>
        public float FortRateAdd { get; }

        /// <summary>加在 <c>HitInput.MonsterRate</c> 上的百分点。</summary>
        public float MonsterRateAdd { get; }

        /// <summary>
        /// 一项输入都没有(算这一击不需要改攻击者面板与攻击信息)。比较的是"中性值":加和 0、倍率正好 1.0、百分点与加成 0。
        /// </summary>
        public bool IsNeutral => PhysicalAttackSum == 0 && MagicalAttackSum == 0 && PhysicalAttackMultiplier == 1.0f && MagicalAttackMultiplier == 1.0f
            && PhysicalAdditionalPercent == 0.0f && MagicalAdditionalPercent == 0.0f && CriticalAdd == 0.0f
            && HumanRateAdd == 0.0f && FortRateAdd == 0.0f && MonsterRateAdd == 0.0f;

        /// <summary>物理攻击力合计:<see cref="GunnerBuffRules.AttackTotal"/>(面板 + 加和,再乘倍率格)。</summary>
        public int PhysicalAttackTotal(int panel)
        {
            return GunnerBuffRules.AttackTotal(panel, PhysicalAttackSum, PhysicalAttackMultiplier);
        }

        /// <summary>魔法攻击力合计。</summary>
        public int MagicalAttackTotal(int panel)
        {
            return GunnerBuffRules.AttackTotal(panel, MagicalAttackSum, MagicalAttackMultiplier);
        }
    }

    public sealed partial class BuffRecipe
    {
        /// <summary>登记备注用的匿名号(如 "S21");给检查命令与测试按号取项用,M4X 起增益图标栏缺图标时也把它画在占位方块里(纯显示),不参与任何游戏逻辑。没有为空串。</summary>
        public string Label { get; private set; } = "";

        /// <summary>主属性的取值方式(缺省 <see cref="BuffValueMode.Sum"/>)。</summary>
        public BuffValueMode PrimaryMode { get; private set; } = BuffValueMode.Sum;

        /// <summary>主属性的生效条件(缺省无条件)。</summary>
        public BuffCondition PrimaryCondition { get; private set; } = BuffCondition.None;

        /// <summary>主属性要是没有消费者,它落进哪一类"已落表、未接线"。</summary>
        public UnwiredCategory PrimaryCategory { get; private set; } = UnwiredCategory.None;

        /// <summary>
        /// <see cref="BuffCondition.SkillWhitelist"/> 条件用的技能白名单(技能号)。缺省空表;条件为白名单而名单为空时,这一项永不生效。
        /// </summary>
        public IReadOnlyList<int> SkillWhitelist { get; private set; } = Array.Empty<int>();

        /// <summary>
        /// 登记了但没有取数列的"已落表、未接线"项(例如只登记持续时间、倍率不是 10 的幂所以不写进库的那一列):只计数,不取数。
        /// </summary>
        public IReadOnlyList<UnwiredColumn> UnwiredColumns { get; private set; } = Array.Empty<UnwiredColumn>();

        /// <summary>复制一份并写上匿名号。</summary>
        public BuffRecipe WithLabel(string label)
        {
            BuffRecipe copy = (BuffRecipe)MemberwiseClone();
            copy.Label = label ?? throw new ArgumentNullException(nameof(label));
            return copy;
        }

        /// <summary>复制一份并写上主属性的取值方式、生效条件与"未接线"类别(不影响原配方对象)。</summary>
        public BuffRecipe WithPrimaryRule(BuffValueMode mode, BuffCondition condition, UnwiredCategory category = UnwiredCategory.None)
        {
            BuffRecipe copy = (BuffRecipe)MemberwiseClone();
            copy.PrimaryMode = mode;
            copy.PrimaryCondition = condition;
            copy.PrimaryCategory = category;
            return copy;
        }

        /// <summary>复制一份并写上技能白名单。</summary>
        public BuffRecipe WithWhitelist(params int[] skillIds)
        {
            BuffRecipe copy = (BuffRecipe)MemberwiseClone();
            copy.SkillWhitelist = (skillIds ?? throw new ArgumentNullException(nameof(skillIds))).Clone() as int[];
            return copy;
        }

        /// <summary>复制一份并写上"已落表、未接线"的无取数项。</summary>
        public BuffRecipe WithUnwired(params UnwiredColumn[] items)
        {
            BuffRecipe copy = (BuffRecipe)MemberwiseClone();
            copy.UnwiredColumns = new List<UnwiredColumn>(items ?? throw new ArgumentNullException(nameof(items))).AsReadOnly();
            return copy;
        }

        /// <summary>
        /// 主属性(有取数来源时)加全部额外属性,按登记顺序排成的属性项表。主属性只有持续时间、没有取数列的增益,表里没有主属性那一项。
        /// </summary>
        public IEnumerable<BuffStatEntry> AllStatEntries()
        {
            if (AmountStaticIndex >= 0 || AmountColumn >= 0)
            {
                yield return new BuffStatEntry((int)Stat, AmountStaticIndex, AmountColumn, AmountScale, PrimaryMode, PrimaryCondition, PrimaryCategory);
            }
            foreach (BuffStatEntry extra in ExtraStats)
            {
                yield return extra;
            }
        }
    }
}
