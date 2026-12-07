using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M5a(枪手主动技能第一批):普通配方上两条新的小规则的数据与纯函数——"动画变速来源"与"登记了但没有消费者的数据位"。
// 表里的数都是客户端状态码里写死的常量(列号、显示倍率 0.01),不含 PVF 里的数据值;取值本身在技能数据里,不进代码。
// 没带这两样东西的配方(既有的全部配方)行为与以前逐位一致:变速来源缺省 None(变速系数 1.0,不问枪的方案),未接线项缺省空表。
namespace Dnf.Play
{
    /// <summary>配方的动画变速系数(<see cref="TownHero.BeginSkillMotion"/> 的 rateScale)从哪来。</summary>
    public enum SkillRateKind
    {
        /// <summary>不改:变速系数 1.0(既有配方全是这个)。</summary>
        None = 0,

        /// <summary>
        /// 技能自己的"发动速度增加率"列:系数 = 1 + [level info] 某列 × 0.01(身体命中一族,枪手状态 0x17、0x14 的进入块:列值 × 0.01 再加 1.0 写进动画变速)。
        /// 是纯技能因子,直接当 rateScale 用(主角自己的攻击速度倍率仍照常乘在它上面,与别的配方一致;原版里这个因子与攻速怎么叠没有直接证据,推断)。
        /// </summary>
        LevelColumn = 1,

        /// <summary>
        /// 挥击速度的千分折算:有效播放倍率 = 枪方案的 <c>SwingPermille</c> / 1000(枪手状态 0x1f 的进入前块里 setAnimSpeedB 取 0x00bf8b00 的返回值;枪表第 [9] 项 × 攻速 × 0.001,
        /// 手炮再乘被动系数、女性再乘一个浮点表系数,与 E-517 的 swingPermille 同一个量)。<c>swingPermille</c> 已含攻击速度 S,而主角的动画播放倍率
        /// (<see cref="TownHero.AttackAnimationRate"/>)对枪手也取 S / 1000,直接乘会算两遍,所以系数 = (swingPermille / 1000) ÷ <c>AttackAnimationRate</c>(≤ 0 按 1)【推】,
        /// 乘回主角倍率之后有效倍率恰好是 swingPermille / 1000;原版对"叠加口径"没有直接证据,S = 1000(中性)时两种口径一致。
        /// </summary>
        SwingPermille = 2,
    }

    /// <summary>配方的动画变速来源(<see cref="SkillRateKind"/> 加列号);不可变,<see cref="None"/> 是缺省。</summary>
    public sealed class SkillRateSource
    {
        /// <summary>不改变速(缺省)。</summary>
        public static readonly SkillRateSource None = new SkillRateSource(SkillRateKind.None, -1);

        private SkillRateSource(SkillRateKind kind, int column)
        {
            Kind = kind;
            Column = column;
        }

        /// <summary>变速系数 = 1 + [level info] 第 <paramref name="column"/> 列 × 0.01。</summary>
        public static SkillRateSource FromLevelColumn(int column)
        {
            if (column < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(column), "列号不能为负");
            }
            return new SkillRateSource(SkillRateKind.LevelColumn, column);
        }

        /// <summary>有效播放倍率取枪方案的挥击速度千分 / 1000。</summary>
        public static SkillRateSource FromSwingPermille()
        {
            return new SkillRateSource(SkillRateKind.SwingPermille, -1);
        }

        public SkillRateKind Kind { get; }

        /// <summary><see cref="SkillRateKind.LevelColumn"/> 用的 [level info] 列号;别的种类为 -1。</summary>
        public int Column { get; }
    }

    /// <summary>变速系数的纯函数(不碰主角对象,单测直接喂数)。</summary>
    public static class SkillRateRules
    {
        /// <summary>中性的千分速度(没穿枪、读不出方案时的占位,1000 = 1.0 倍)。</summary>
        public const int NeutralPermille = 1000;

        /// <summary>"发动速度增加率"列值的显示倍率(0.01:列值 25 就是快 25%)。</summary>
        public const double LevelColumnStep = 0.01;

        /// <summary>变速系数 = 1.0 + 列值 × <see cref="LevelColumnStep"/>(双精度;客户端是单精度,差远小于一毫秒,推断)。</summary>
        public static double LevelColumnRate(int columnValue)
        {
            return 1.0 + columnValue * LevelColumnStep;
        }

        /// <summary>
        /// 挥击速度口径的变速系数:(<paramref name="swingPermille"/> / 1000) ÷ 主角已有的动画倍率。
        /// 千分速度不为正按中性 1000,动画倍率不为正按 1(主角那一侧同样的保护)。
        /// </summary>
        public static double SwingRateScale(int swingPermille, double attackAnimationRate)
        {
            double heroRate = attackAnimationRate > 0.0 ? attackAnimationRate : 1.0;
            int permille = swingPermille > 0 ? swingPermille : NeutralPermille;
            return permille / 1000.0 / heroRate;
        }

        /// <summary>
        /// 一段技能起手时的变速系数:来源 <see cref="SkillRateKind.None"/> 是 1.0;<see cref="SkillRateKind.LevelColumn"/> 读不到技能定义时也是 1.0(读不到就不变速,不抛);
        /// <see cref="SkillRateKind.SwingPermille"/> 用 <paramref name="swingPermille"/> 与 <paramref name="attackAnimationRate"/>。
        /// </summary>
        public static double RateScaleOf(SkillRateSource source, SkillDef def, int level, int swingPermille, double attackAnimationRate)
        {
            if (source == null)
            {
                return 1.0;
            }
            switch (source.Kind)
            {
                case SkillRateKind.LevelColumn:
                    return def == null ? 1.0 : LevelColumnRate(def.GetLevel(level, source.Column, false));
                case SkillRateKind.SwingPermille:
                    return SwingRateScale(swingPermille, attackAnimationRate);
                default:
                    return 1.0;
            }
        }
    }

    public sealed partial class SkillRecipe
    {
        /// <summary>这个配方的动画变速来源(神枪手线 M5a);缺省 <see cref="SkillRateSource.None"/>。每一段起手时由 <see cref="HeroSkills"/> 算出系数交给主角。</summary>
        public SkillRateSource RateSource { get; private set; } = SkillRateSource.None;

        /// <summary>
        /// 登记了但没有消费者的数据位(例如眩晕几率、击退比率、僵直比率、对象创建参数):只计数、不取数,命令行检查把它们数出来并打印匿名号与类别词。缺省空表。
        /// </summary>
        public IReadOnlyList<UnwiredColumn> UnwiredColumns { get; private set; } = Array.Empty<UnwiredColumn>();

        /// <summary>复制一份并写上动画变速来源(不影响原配方对象)。</summary>
        public SkillRecipe WithRateSource(SkillRateSource source)
        {
            SkillRecipe copy = (SkillRecipe)MemberwiseClone();
            copy.RateSource = source ?? throw new ArgumentNullException(nameof(source));
            return copy;
        }

        /// <summary>复制一份并写上"已落表、未接线"的无取数项(不影响原配方对象)。</summary>
        public SkillRecipe WithUnwired(params UnwiredColumn[] items)
        {
            SkillRecipe copy = (SkillRecipe)MemberwiseClone();
            copy.UnwiredColumns = new List<UnwiredColumn>(items ?? throw new ArgumentNullException(nameof(items))).AsReadOnly();
            return copy;
        }

        /// <summary>
        /// 借表(神枪手线 M5b-1,E-595、E-598):这条配方取"等级列"——伤害百分比、固定值、动画变速("发动速度增加率"列)、怪物状态载荷——用的是另一条技能的 .skl 与学到的等级
        /// (状态 0x14 的 S31 直放取 S30 的技能信息与等级)。0 = 用自己的(缺省,既有配方全是,行为与以前逐位一致)。
        /// 借表只管"等级列"这一类取数:耗蓝、冷却、被动威力倍率与自己的 .skl 无关,仍是自己的。被借的技能没学会(等级不大于 0)或读不到定义时,这条技能放不出(<see cref="SkillCastResult.NotBound"/>,推)。
        /// </summary>
        public int TableSkillId { get; private set; }

        /// <summary>复制一份并写上借表的技能号(必须是正数、不能是自己;不影响原配方对象)。</summary>
        public SkillRecipe WithTableSkill(int tableSkillId)
        {
            if (tableSkillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tableSkillId), "借表的技能号要是正数(不借表就不调这个方法)");
            }
            if (tableSkillId == SkillId)
            {
                throw new ArgumentException("借自己的表没有意义", nameof(tableSkillId));
            }
            SkillRecipe copy = (SkillRecipe)MemberwiseClone();
            copy.TableSkillId = tableSkillId;
            return copy;
        }

        /// <summary>
        /// 出身技能号(神枪手线 M5b-1,E-598):这条配方放着的时候,主角<b>本体攻击框</b>的命中把这个技能号折进命中出身(<see cref="HeroShotOrigin.SkillId"/>),
        /// M4 的技能白名单条件(<see cref="BuffCondition.SkillWhitelist"/>)因此认得它(S25 的白名单里有 S31,没有 S30、S32)。
        /// 0 = 不记(缺省,既有配方全是,行为与以前逐位一致:技能的身体命中走缺省出身,技能号 0)。目前只有 S31 填(填它自己的号);
        /// 技能放出去的对象与子弹有各自的出身,不受这一项影响。
        /// </summary>
        public int OriginSkillId { get; private set; }

        /// <summary>复制一份并写上出身技能号(必须是正数,不记出身就不要调这个方法;不影响原配方对象)。</summary>
        public SkillRecipe WithOriginSkill(int originSkillId)
        {
            if (originSkillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(originSkillId), "出身技能号要是正数(不记出身就不调这个方法)");
            }
            SkillRecipe copy = (SkillRecipe)MemberwiseClone();
            copy.OriginSkillId = originSkillId;
            return copy;
        }

        /// <summary>
        /// 保持规格(神枪手线 M5b-1,E-595、E-622):配了它的配方,放出去之后<b>本次施放的第一个被身体命中击中、命中结算后仍存活的怪物</b>会让主角进入保持阶段
        /// (<see cref="RoomCombatSession"/> 的保持阶段机):技能的结束推迟、主角停在末帧,满了最短保持毫秒才调一次交接缝(<see cref="IAuxCastHandover"/>)。
        /// null = 没有保持阶段(缺省,既有配方全是,行为与以前逐位一致)。目前只有 S31 配(S30 不配)。
        /// </summary>
        public SkillHoldSpec Hold { get; private set; }

        /// <summary>复制一份并写上保持规格(不能为空;不保持就不要调这个方法;不影响原配方对象)。</summary>
        public SkillRecipe WithHold(SkillHoldSpec hold)
        {
            SkillRecipe copy = (SkillRecipe)MemberwiseClone();
            copy.Hold = hold ?? throw new ArgumentNullException(nameof(hold));
            return copy;
        }
    }

    /// <summary>
    /// 技能的保持阶段规格(神枪手线 M5b-1):不可变。与 <see cref="SkillStageHold"/> 不是一回事——后者是"某一段动画播完后占着主角到状态计时器的某个毫秒数",
    /// 这里是"整次施放里打中了东西之后,占着主角至少这么久,到点问交接缝"。
    /// </summary>
    public sealed class SkillHoldSpec
    {
        public SkillHoldSpec(int minHoldMs)
        {
            if (minHoldMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minHoldMs), "最短保持毫秒要是正数");
            }
            MinHoldMs = minHoldMs;
        }

        /// <summary>
        /// 最短保持毫秒:从进入保持阶段那一刻起(会话墙钟),过了这么久的第一步就问交接缝。S31 是 200(客户端状态 0x14 里"状态计时 ≥ 200 毫秒即离开"的代码立即数,
        /// <see cref="GunnerAttackRules.S31MinHoldMs"/>)。
        /// </summary>
        public int MinHoldMs { get; }
    }
}
