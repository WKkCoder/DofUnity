using System;
using System.Collections.Generic;
using Dnf.Game.Act;

// 神枪手线 M3a(A):攻速属性 S 的公式(客户端的攻速访问函数与底数、装备、属性改变附加物类型 10 三个写入者的只读读码结果,登记为观察)。
// 全部是纯函数,不读任何数据:底数、装备合计、附加物表都由调用方给。
//   S = max(1, (int)((float)I × F)),float32 运算、截断取整(CVTTSS2SI),不是四舍五入;
//   I = 角色脚本 [attack speed] 的整数底数(加载处:浮点 × 10.0 取整写成字,基础块写入时再 ÷ 10;重置缺省 1000);
//   F = 1.0 + 装备件的 [attack speed](千分整数 × 0.001,武器也算一件) + 附加物类型 10(带 [%] 的 × 0.01,否则 × 0.001),全部相加,不相乘,整数底数不动;
//   时间类倍率 = 1000 / S,速度类倍率 = S / 1000。
// 登记为推断的几处:F 的下限夹取(客户端有下限格,写入者没追,这里不夹)、属性块 2 → 3 的传递(受保护区,没读)、装备逐件的 float32 累加次序
// (这里是"装备合计的千分数 × 0.001 一次折"进 F,单件时与客户端逐位一致,多件时可能差最后一位)。
namespace Dnf.Game
{
    /// <summary>攻速属性 S 的公式(神枪手线 M3a;float32、截断、加法口径)。</summary>
    public static class AttackSpeedStat
    {
        /// <summary>底数的重置缺省(客户端的重置函数把三个速度类整数格置 1000、浮点格置 1.0):角色脚本没有可用的 [attack speed] 时用它。</summary>
        public const int DefaultBase = 1000;

        /// <summary>装备件的单位:千分整数 × 0.001(加进 F 的加数)。</summary>
        public const float EquipmentUnit = 0.001f;

        /// <summary>角色脚本加载处把 [attack speed] 乘的系数(浮点 × 10.0 取整写成字)。</summary>
        private const float LoadScale = 10.0f;

        /// <summary>基础块写入时的除数(记录值 ÷ 10 → 整数底数)。</summary>
        private const int RecordDivisor = 10;

        /// <summary>
        /// 角色脚本 [attack speed] 的第一个数 → 整数底数 I:浮点 × 10.0 截断取整、再整除 10。没有这个标签(<paramref name="chrValue"/> 为 null)或结果不是正数返回 0(= 读不出,调用方用 <see cref="DefaultBase"/>)。
        /// </summary>
        public static int BaseFromChr(double? chrValue)
        {
            if (!chrValue.HasValue)
            {
                return 0;
            }
            float scaled = (float)((float)chrValue.Value * LoadScale);
            if (!(scaled >= 1.0f))
            {
                return 0;
            }
            int record = scaled >= int.MaxValue ? int.MaxValue : (int)scaled;
            return record / RecordDivisor;
        }

        /// <summary>
        /// 浮点格 F:1.0 + 装备合计的千分数 × 0.001 + 附加物里类型 10 的每一项(<see cref="StatChangeEffects.SpeedDelta"/>:比例 × 0.01、点数 × 0.001),逐项加、不相乘。
        /// <paramref name="equipmentPermille"/> 是穿着的全部装备(含武器)的 [attack speed] 千分整数之和(<see cref="EquipStat.AttackSpeed"/>);<paramref name="appendages"/> 可为 null。
        /// 不夹下限(见文件头)。
        /// </summary>
        public static float Factor(double equipmentPermille, IReadOnlyList<StatAppendage> appendages)
        {
            float f = 1.0f;
            f += (float)((float)equipmentPermille * EquipmentUnit);
            if (appendages != null)
            {
                for (int i = 0; i < appendages.Count; i++)
                {
                    StatChange change = appendages[i].Change;
                    if (change.Type == StatChangeTypes.AttackSpeed)
                    {
                        f += StatChangeEffects.SpeedDelta(change);
                    }
                }
            }
            return f;
        }

        /// <summary>S = max(1, (int)((float)底数 × F)):float32 乘、截断取整(向零),不小于 1。</summary>
        public static int Value(int baseValue, float factor)
        {
            float product = (float)((float)baseValue * factor);
            if (!(product >= 1.0f))
            {
                return 1;
            }
            return product >= int.MaxValue ? int.MaxValue : (int)product;
        }

        /// <summary>把底数、装备合计与附加物一次算成 S(<see cref="Factor"/> 再 <see cref="Value"/>)。</summary>
        public static int Compute(int baseValue, double equipmentPermille, IReadOnlyList<StatAppendage> appendages)
        {
            return Value(baseValue, Factor(equipmentPermille, appendages));
        }

        /// <summary>速度类倍率 S / 1000(动画速度、移动速度一类):主角的 <c>AttackAnimationRate</c> 取它。</summary>
        public static double SpeedRate(int s)
        {
            return s / 1000.0;
        }

        /// <summary>时间类倍率 1000 / S(开火延迟、间隔一类的毫秒要乘它)。</summary>
        public static double TimeRate(int s)
        {
            return 1000.0 / Math.Max(1, s);
        }
    }
}
