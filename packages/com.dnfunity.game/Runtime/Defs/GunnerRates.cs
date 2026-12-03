using System;
using Dnf.Data;

// 本项目自己的设计(G-2b,神枪手线):女性枪手的两个节奏系数。
// 来源:台账 E-517 第 (2) 条——"女性两个系数取自技能数据里一份枪手专属的小表(两个浮点,按键查)":开火延迟的倍率(女性的 tA、tB 再乘它)与拔枪(挥击)动画速度的倍率;
// 小表在 PVF 的 data/skill/gunner.sd 的 [float] 块里,是"键(字符串)、值"成对排的。键名是文件里的结构,取值是原版数据、不入库——代码里没有写任何一个系数的数值:
// 文件读不到、块缺、键缺或值不是正数,一律读成 1.0(中性,等于"男女一样"),不抛异常。
namespace Dnf.Game
{
    /// <summary>
    /// 女性枪手的两个节奏系数(<c>data/skill/gunner.sd</c> 的 <c>[float]</c> 块里按键查)。
    /// <see cref="FemaleShootDelay"/> 乘在开火延迟 tA 与间隔的倍率上;<see cref="FemaleDrawSpeed"/> 乘在起手(挥击)动画的千分速度上。
    /// 读不到的系数是 1.0。男性不用它们。
    /// </summary>
    public sealed class GunnerRates
    {
        /// <summary>PVF 里的路径。</summary>
        public const string Path = "data/skill/gunner.sd";

        /// <summary>开火延迟倍率的键(文件里的写法)。</summary>
        public const string ShootDelayKey = "at gun shoot delay rate";

        /// <summary>拔枪(挥击)动画速度倍率的键。</summary>
        public const string DrawSpeedKey = "at gun draw speed rate";

        public GunnerRates(double femaleShootDelay, double femaleDrawSpeed)
        {
            FemaleShootDelay = Positive(femaleShootDelay);
            FemaleDrawSpeed = Positive(femaleDrawSpeed);
        }

        /// <summary>两个系数都是 1.0(读不到文件时的结果)。</summary>
        public static GunnerRates Neutral => new GunnerRates(1.0, 1.0);

        /// <summary>女性的开火延迟倍率。</summary>
        public double FemaleShootDelay { get; }

        /// <summary>女性的拔枪(挥击)动画速度倍率。</summary>
        public double FemaleDrawSpeed { get; }

        private static double Positive(double v) => v > 0.0 && !double.IsInfinity(v) ? v : 1.0;

        /// <summary>
        /// 读 data/skill/gunner.sd 的脚本行;<paramref name="lines"/> 为 null 返回中性的(1.0, 1.0)。
        /// 只看第一个 <c>[float]</c> 块,块里是"字符串键、数值"成对排的(数值可以写成整数或浮点);键不分大小写,同一个键写了多次取第一个。
        /// </summary>
        public static GunnerRates Parse(ScriptLine[] lines)
        {
            if (lines == null)
            {
                return Neutral;
            }
            double delay = 1.0;
            double draw = 1.0;
            bool haveDelay = false;
            bool haveDraw = false;
            foreach (ScriptLine line in lines)
            {
                if (line.Tag == null || !line.TagIs("[float]"))
                {
                    continue;
                }
                string key = null;
                foreach (ScriptValue v in line.Values)
                {
                    if (v.Kind == ScriptValueKind.String)
                    {
                        key = v.Text;
                        continue;
                    }
                    if (key == null || !TryNumber(v, out double number))
                    {
                        continue;
                    }
                    if (!haveDelay && string.Equals(key, ShootDelayKey, StringComparison.OrdinalIgnoreCase))
                    {
                        delay = number;
                        haveDelay = true;
                    }
                    else if (!haveDraw && string.Equals(key, DrawSpeedKey, StringComparison.OrdinalIgnoreCase))
                    {
                        draw = number;
                        haveDraw = true;
                    }
                    key = null;
                }
                break;
            }
            return new GunnerRates(delay, draw);
        }

        private static bool TryNumber(ScriptValue v, out double number)
        {
            switch (v.Kind)
            {
                case ScriptValueKind.Int:
                case ScriptValueKind.Hex:
                    number = v.Int;
                    return true;
                case ScriptValueKind.Float:
                    number = v.Float;
                    return true;
                default:
                    number = 0.0;
                    return false;
            }
        }
    }
}
