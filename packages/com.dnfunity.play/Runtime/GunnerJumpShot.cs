using System;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(G-2b,神枪手线):枪手"跳射"的原版规则里不依赖会话状态的那部分,做成可单测的纯函数:
//   1. 子弹出生点相对主角的偏移(按性别与相位,不随枪种变);
//   2. 空中开枪序列的节奏方案(按枪资料表那一行、性别、攻速倍率与女性系数算 tA、tB、发数上限、起手与收枪速度、冲量)。
// 规则来源:台账 E-517 第 (2)(5)(6) 条(私有报告 N-1 的 Q1-c、Q3-a、Q2-d);每一条在下面各标【观】(直接读到)、【推】(推断)或【占位】(项目自己的假设)。
// 代码里没有任何一把枪的数值:枪的整数都是运行时从枪资料表读的;出生点常量是客户端 .rdata 常量表的内容(E-517 公开登记,不随枪种变,不是枪资料表里的数)。
namespace Dnf.Play
{
    /// <summary>枪手跳射的出生点与节奏方案(纯函数,无状态)。</summary>
    public static class GunnerJumpShot
    {
        // ---- 枪口:出生点 = 主角位置 + 性别 × 相位的偏移(x 朝面朝的方向取正、背朝取负;y 是深度;z 是高度),来源 E-517 第 (5) 条【观】,不随枪种变

        /// <summary>男性:跳射出生点的前向距离(x)。来源 E-517。</summary>
        public const double MaleForward = 30.0;

        /// <summary>男性:深度偏移(y)。来源 E-517。</summary>
        public const double MaleDepth = 0.0;

        /// <summary>男性:高度(z)。来源 E-517。</summary>
        public const double MaleHeight = 83.0;

        /// <summary>女性:前向距离(x)。来源 E-517。</summary>
        public const double FemaleForward = 38.0;

        /// <summary>女性:深度偏移(y)。来源 E-517。</summary>
        public const double FemaleDepth = 0.0;

        /// <summary>女性:高度(z)。来源 E-517。</summary>
        public const double FemaleHeight = 67.0;

        /// <summary>男性在相位 1(右手)再加的前向距离(bx)。来源 E-517。</summary>
        public const double MalePhase1Forward = 7.0;

        /// <summary>男性在相位 1 再加的高度(bz)。来源 E-517。</summary>
        public const double MalePhase1Height = 7.0;

        /// <summary>女性在相位 1 再加的前向距离(bx)。来源 E-517。</summary>
        public const double FemalePhase1Forward = 0.0;

        /// <summary>女性在相位 1 再加的高度(bz)。来源 E-517。</summary>
        public const double FemalePhase1Height = 0.0;

        /// <summary>男性两手的深度错开量:相位 1 的 y 加它、相位 2 的 y 减它。来源 E-517("男性相位 1 的 y、z 再各 + 4、相位 2 各 − 4")。</summary>
        public const double MaleHandDepth = 4.0;

        /// <summary>男性两手的高度错开量:相位 1 的 z 加它、相位 2 的 z 减它。来源 E-517。</summary>
        public const double MaleHandHeight = 4.0;

        /// <summary>
        /// 子弹出生点相对主角位置的偏移。<paramref name="hand"/> 是放行用的手(1 右手 = 相位 1、2 左手 = 相位 2,其余按左手)。
        /// <paramref name="dx"/> 面朝右为正、面朝左取负(镜像),<paramref name="dy"/> 是深度,<paramref name="dz"/> 是高度。
        /// 女性两手一样;男性相位 1 比相位 2 靠前、靠上、偏后 8 像素的深度与 8 像素的高度(两手相差 2 × <see cref="MaleHandDepth"/> 与 2 × <see cref="MaleHandHeight"/>)。
        /// </summary>
        public static void MuzzleOffset(bool female, int hand, bool facingLeft, out double dx, out double dy, out double dz)
        {
            bool right = hand == 1;
            double forward;
            if (female)
            {
                forward = FemaleForward + (right ? FemalePhase1Forward : 0.0);
                dy = FemaleDepth;
                dz = FemaleHeight + (right ? FemalePhase1Height : 0.0);
            }
            else
            {
                forward = MaleForward + (right ? MalePhase1Forward : 0.0);
                dy = MaleDepth + (right ? MaleHandDepth : -MaleHandDepth);
                dz = MaleHeight + (right ? MalePhase1Height : 0.0) + (right ? MaleHandHeight : -MaleHandHeight);
            }
            dx = facingLeft ? -forward : forward;
        }

        // ---- 节奏方案

        /// <summary>
        /// 按枪资料表的一行、性别与主角的攻速倍率算空中开枪序列的方案;读不出(没有行、六个整数缺一个、发数上限不是正数、延时与间隔为负)返回 null——这把枪不开枪,不抛异常。
        /// <list type="bullet">
        /// <item><description>倍率 = 1 ÷ <paramref name="attackRate"/>(≙ E-517 的 1000 ÷ S;攻速倍率不是正的有限数时按 1.0);女性再乘 <see cref="GunnerRates.FemaleShootDelay"/>【观】。</description></item>
        /// <item><description>tA = 截断(`[3]` × 倍率),tB − tA = 截断(`[4]` × 倍率)【观】;倍率与女性系数先乘好、最后只截断一次(乘法与截断的先后规格没写死)【推】。</description></item>
        /// <item><description>起手速度 = max(1, 截断(`[9]` × 攻速倍率 × 性别系数)) ÷ 1000(女性系数 = <see cref="GunnerRates.FemaleDrawSpeed"/>)【观】;手炮的额外系数规格没给数,按 1.0【占位】。</description></item>
        /// <item><description>收枪速度 = max(1, 截断(`[5]` × 攻速倍率)) ÷ 1000【观】(女性系数只给起手【推】);左轮的被动技能对 tB 的修正没有对应物,不做【占位】。</description></item>
        /// <item><description>发数上限 L = `[1]`【观】;冲量 = `[2]`(原始数,单位的换算在主角那一侧)【观】。
        /// 有"瞄准增益"(S21)生效时规格说上限 = 技能表这一枪种那一列 + `[1]`:这里只给表值,增益那一份由会话在问方案时叠加(<see cref="WithBonusShots"/>,神枪手线 M4X)。</description></item>
        /// </list>
        /// </summary>
        public static AirShotPlan PlanFor(GunInfoRow row, bool female, double attackRate, GunnerRates rates)
        {
            if (row == null)
            {
                return null;
            }
            int? maxShots = row.MaxJumpShots;
            int? impulse = row.JumpImpulse;
            int? delay = row.FireDelayMs;
            int? gap = row.FireGapMs;
            int? holster = row.HolsterSpeedBase;
            int? swing = row.SwingSpeedBase;
            if (maxShots == null || impulse == null || delay == null || gap == null || holster == null || swing == null)
            {
                return null;
            }
            if (maxShots.Value < 1 || delay.Value < 0 || gap.Value < 0)
            {
                return null;
            }
            double rate = attackRate > 0.0 && !double.IsInfinity(attackRate) ? attackRate : 1.0;
            GunnerRates r = rates ?? GunnerRates.Neutral;
            double multiplier = 1.0 / rate;
            if (female)
            {
                multiplier *= r.FemaleShootDelay;
            }
            int tA = Truncate(delay.Value * multiplier);
            int tGap = Truncate(gap.Value * multiplier);
            double drawCoefficient = female ? r.FemaleDrawSpeed : 1.0;
            int openingPermille = Math.Max(1, Truncate(swing.Value * rate * drawCoefficient));
            int holsterPermille = Math.Max(1, Truncate(holster.Value * rate));
            return new AirShotPlan(maxShots.Value, tA, tGap, openingPermille / 1000.0, holsterPermille / 1000.0, impulse.Value);
        }

        /// <summary>
        /// "瞄准增益"(S21)抬高之后发数上限的保护上限【占位】。原版是整数相加、没有读到上限;这里只为让技能表里再离谱的列值(或多条增益叠出的和)
        /// 不会把上限推到一次跳跃里永远打不完的数(也不会让加法溢出)。取得很大:一次跳跃的滞空时间有限,每发还要等 tB,真实的上限远到不了这里。
        /// 保护上限只限制"增加的那一部分":表值本身比它大时,上限就是表值(不会被压低)。
        /// </summary>
        public const int ShotCapCeiling = 1000;

        /// <summary>
        /// 增益抬高之后的发数上限 = max(表值, min(表值 + 加数, <see cref="ShotCapCeiling"/>))(神枪手线 M4X,规格:上限 = 技能表这一枪种的那一列 + 枪表 `[1]`,整数相加【观】)。
        /// 加数不大于 0 时就是表值(规格里负数会减,这里不让增益把上限压到表值以下,只当没有增益【推】);用 long 相加,加数再大也不溢出。
        /// </summary>
        public static int RaisedShotCap(int tableMax, int bonus)
        {
            long capped = Math.Min((long)tableMax + bonus, ShotCapCeiling);
            return (int)Math.Max(capped, tableMax);
        }

        /// <summary>
        /// 把方案的发数上限换成 <see cref="RaisedShotCap"/> 的结果,其余(tA、间隔、起手与收枪速度、冲量)原样搬过来。
        /// 上限没有变(加数不大于 0、或表值已经不低于保护上限)就原样返回同一个方案对象——没有增益时与接线之前是同一个对象;方案为 null 返回 null。
        /// </summary>
        public static AirShotPlan WithBonusShots(AirShotPlan plan, int bonus)
        {
            if (plan == null)
            {
                return null;
            }
            int raised = RaisedShotCap(plan.MaxShots, bonus);
            return raised > plan.MaxShots
                ? new AirShotPlan(raised, plan.DelayMs, plan.GapMs, plan.OpeningSpeed, plan.HolsterSpeed, plan.Impulse)
                : plan;
        }

        /// <summary>向零截断成整数(C# 的 int 强转);超出 int 范围的夹在两端、非数当 0——枪表里再离谱的整数也不会让转换溢出出怪值。</summary>
        private static int Truncate(double value)
        {
            if (double.IsNaN(value))
            {
                return 0;
            }
            if (value >= int.MaxValue)
            {
                return int.MaxValue;
            }
            if (value <= int.MinValue)
            {
                return int.MinValue;
            }
            return (int)value;
        }
    }
}
