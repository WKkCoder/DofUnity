using System;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(M3a,神枪手线):枪手"地面普攻 5 步链"的原版规则里不依赖会话状态的那部分,做成可单测的纯函数:
//   1. 子弹出生点相对主角的偏移(按性别 × 姿势,终结弹再加一份偏移;不随枪种变);
//   2. 一轮连发的节奏方案(按枪资料表那一行、性别、攻速属性 S 与女性系数算 tA、tB、普通发个数、两步挥击速度、换弹速度)。
// 规则来源:台账 E-517 第 (2)(3)(5) 条(私有报告 N-1 的 Q1-c、Q2-a、Q3-a 与 N-2 的 Q6);每一条在下面各标【观】(直接读到)、【推】(推断)或【占位】(项目自己的假设)。
// 代码里没有任何一把枪的数值:枪的整数都是运行时从枪资料表读的;出生点常量是客户端 .rdata 常量表的内容(E-517 第 (5) 条公开登记,不随枪种变,不是枪资料表里的数)。
namespace Dnf.Play
{
    /// <summary>枪手地面连发的出生点与节奏方案(纯函数,无状态)。</summary>
    public static class GunnerGroundShot
    {
        // ---- 枪口:出生点 = 主角位置 + 性别 × 姿势的偏移(x 朝面朝的方向取正、背朝取负;y 是深度;z 是高度),来源 E-517 第 (5) 条【观】:
        //      "地面:男上 (47, 0, 119)、男下 (44, 0, 90)、女上 (45, 0, 104)、女下 (41, 0, 79)",不随枪种变

        /// <summary>男性、上姿势:出生点的前向距离(x)。来源 E-517 第 (5) 条。</summary>
        public const double MaleUpForward = 47.0;

        /// <summary>男性、上姿势:深度偏移(y)。来源 E-517 第 (5) 条。</summary>
        public const double MaleUpDepth = 0.0;

        /// <summary>男性、上姿势:高度(z)。来源 E-517 第 (5) 条。</summary>
        public const double MaleUpHeight = 119.0;

        /// <summary>男性、下姿势:前向距离(x)。来源 E-517 第 (5) 条。</summary>
        public const double MaleDownForward = 44.0;

        /// <summary>男性、下姿势:深度偏移(y)。来源 E-517 第 (5) 条。</summary>
        public const double MaleDownDepth = 0.0;

        /// <summary>男性、下姿势:高度(z)。来源 E-517 第 (5) 条。</summary>
        public const double MaleDownHeight = 90.0;

        /// <summary>女性、上姿势:前向距离(x)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleUpForward = 45.0;

        /// <summary>女性、上姿势:深度偏移(y)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleUpDepth = 0.0;

        /// <summary>女性、上姿势:高度(z)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleUpHeight = 104.0;

        /// <summary>女性、下姿势:前向距离(x)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleDownForward = 41.0;

        /// <summary>女性、下姿势:深度偏移(y)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleDownDepth = 0.0;

        /// <summary>女性、下姿势:高度(z)。来源 E-517 第 (5) 条。</summary>
        public const double FemaleDownHeight = 79.0;

        // ---- 终结弹(参数向量 V = 1)再给 (bx, bz) 加一份偏移,来源 E-517 第 (5) 条【观】:"男上 (38, −7)、男下 (34, −5)、女上 (46, −6)、女下 (46, −5)"

        /// <summary>终结弹:男性、上姿势多加的前向距离(bx)。来源 E-517 第 (5) 条。</summary>
        public const double MaleUpFinisherForward = 38.0;

        /// <summary>终结弹:男性、上姿势多加的高度(bz,负为降低)。来源 E-517 第 (5) 条。</summary>
        public const double MaleUpFinisherHeight = -7.0;

        /// <summary>终结弹:男性、下姿势多加的前向距离。来源 E-517 第 (5) 条。</summary>
        public const double MaleDownFinisherForward = 34.0;

        /// <summary>终结弹:男性、下姿势多加的高度。来源 E-517 第 (5) 条。</summary>
        public const double MaleDownFinisherHeight = -5.0;

        /// <summary>终结弹:女性、上姿势多加的前向距离。来源 E-517 第 (5) 条。</summary>
        public const double FemaleUpFinisherForward = 46.0;

        /// <summary>终结弹:女性、上姿势多加的高度。来源 E-517 第 (5) 条。</summary>
        public const double FemaleUpFinisherHeight = -6.0;

        /// <summary>终结弹:女性、下姿势多加的前向距离。来源 E-517 第 (5) 条。</summary>
        public const double FemaleDownFinisherForward = 46.0;

        /// <summary>终结弹:女性、下姿势多加的高度。来源 E-517 第 (5) 条。</summary>
        public const double FemaleDownFinisherHeight = -5.0;

        /// <summary>
        /// 子弹出生点相对主角位置的偏移。<paramref name="down"/> 是下姿势(否则上姿势),<paramref name="finisher"/> 是终结弹(再加一份 (bx, bz) 偏移)。
        /// <paramref name="dx"/> 面朝右为正、面朝左取负(镜像),<paramref name="dy"/> 是深度,<paramref name="dz"/> 是高度。不随枪种变。
        /// </summary>
        public static void MuzzleOffset(bool female, bool down, bool finisher, bool facingLeft, out double dx, out double dy, out double dz)
        {
            double forward;
            double height;
            double finisherForward;
            double finisherHeight;
            if (female)
            {
                if (down)
                {
                    forward = FemaleDownForward;
                    dy = FemaleDownDepth;
                    height = FemaleDownHeight;
                    finisherForward = FemaleDownFinisherForward;
                    finisherHeight = FemaleDownFinisherHeight;
                }
                else
                {
                    forward = FemaleUpForward;
                    dy = FemaleUpDepth;
                    height = FemaleUpHeight;
                    finisherForward = FemaleUpFinisherForward;
                    finisherHeight = FemaleUpFinisherHeight;
                }
            }
            else if (down)
            {
                forward = MaleDownForward;
                dy = MaleDownDepth;
                height = MaleDownHeight;
                finisherForward = MaleDownFinisherForward;
                finisherHeight = MaleDownFinisherHeight;
            }
            else
            {
                forward = MaleUpForward;
                dy = MaleUpDepth;
                height = MaleUpHeight;
                finisherForward = MaleUpFinisherForward;
                finisherHeight = MaleUpFinisherHeight;
            }
            if (finisher)
            {
                forward += finisherForward;
                height += finisherHeight;
            }
            dx = facingLeft ? -forward : forward;
            dz = height;
        }

        // ---- 节奏方案

        /// <summary>
        /// 按枪资料表的一行、性别与攻速属性 S(千分整数,1000 = 1.0 倍)算一轮地面连发的方案;读不出(没有行、五个整数缺一个、延时与间隔为负)返回 null——这把枪不开枪,不抛异常。
        /// 算术一律是单精度浮点、最后向零截断(与客户端同形,N-2 Q6);S 小于 1 按 1。
        /// <list type="bullet">
        /// <item><description>倍率 = 1000.0f ÷ S;女性再乘 <see cref="GunnerRates.FemaleShootDelay"/>【观】。</description></item>
        /// <item><description>tA = 截断(`[3]` × 倍率),tB − tA = 截断(`[4]` × 倍率)【观】;倍率与女性系数先乘好、最后只截断一次(乘法与截断的先后规格没写死)【推】。</description></item>
        /// <item><description>挥击速度 = max(1, 截断(`[9]` × (S × 0.001f) × 性别系数)),千分【观】(女性系数 = <see cref="GunnerRates.FemaleDrawSpeed"/>;手炮的额外系数规格没给数,按 1.0【占位】);两步挥击同速。</description></item>
        /// <item><description>换弹速度 = max(1, 截断(`[5]` × (S × 0.001f))),千分【观】(女性系数只给挥击【推】);步 1、步 3 的 tEnd 也用它(<see cref="GroundShotPlan.BurstEndMs"/>、<see cref="GroundShotPlan.FinisherEndMs"/>)。</description></item>
        /// <item><description>普通发个数 = max(1, `[0]` − 2),另加一发终结弹【观】(<see cref="GroundShotPlan.NormalShots"/>);左轮的被动技能对 tB 的修正没有对应物,不做【占位】。</description></item>
        /// </list>
        /// </summary>
        public static GroundShotPlan PlanFor(GunInfoRow row, bool female, int attackSpeed, GunnerRates rates)
        {
            if (row == null)
            {
                return null;
            }
            int? burst = row.BurstLength;
            int? delay = row.FireDelayMs;
            int? gap = row.FireGapMs;
            int? reload = row.HolsterSpeedBase;
            int? swing = row.SwingSpeedBase;
            if (burst == null || delay == null || gap == null || reload == null || swing == null)
            {
                return null;
            }
            if (delay.Value < 0 || gap.Value < 0)
            {
                return null;
            }
            int s = Math.Max(1, attackSpeed);
            GunnerRates r = rates ?? GunnerRates.Neutral;
            float multiplier = (float)(1000.0f / s);
            if (female)
            {
                multiplier = (float)(multiplier * (float)r.FemaleShootDelay);
            }
            int tA = Truncate((float)(delay.Value * multiplier));
            int tGap = Truncate((float)(gap.Value * multiplier));
            float rate = (float)(s * 0.001f);
            float drawCoefficient = female ? (float)r.FemaleDrawSpeed : 1.0f;
            int swingPermille = Math.Max(1, Truncate((float)((float)(swing.Value * rate) * drawCoefficient)));
            int reloadPermille = Math.Max(1, Truncate((float)(reload.Value * rate)));
            return new GroundShotPlan(burst.Value, tA, tGap, swingPermille, reloadPermille);
        }

        /// <summary>向零截断成整数(C# 的 int 强转);超出 int 范围的夹在两端、非数当 0——枪表里再离谱的整数也不会让转换溢出出怪值。</summary>
        private static int Truncate(float value)
        {
            if (float.IsNaN(value))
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
