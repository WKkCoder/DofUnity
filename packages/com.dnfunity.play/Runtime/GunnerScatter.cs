using System;

// 本项目自己的设计(M3b-1,神枪手线):枪手子弹的"圆形散布"抽样——客户端发射器对 .ptl 里 [rotation angle range type] [circle] 的取样(私有调研 N-2 Q8 读出的规则),
// 做成与会话无关的纯函数:三角表 + 累积表 + 抽样 + 门控,随机数由调用方注入(rand(n) ∈ [0, n)),没有任何状态。
// 规则(每一条标【观】直接读到、【推】推断):
//   1. 方位角 deg = rand(360)(整数度);滚转 roll = 90 − deg(对沿 x 轴直线飞的子弹没有几何效果,只是照原版记下)【观】;
//   2. 偏角上限 half = v / 2(整数除法):v 是 [rotation angle variable] 的第一个数,是圆锥的直径;half ≤ 0 时没有偏角抽样,只抽了方位角【观】;
//   3. 偏角 ρ:r = rand(cdf[half] + 1),在 cdf[0..half−1] 里取第一个 ≥ r 的下标,找不到就是 half【观】;
//      cdf[k] = cdf[k−1] + (int)(sin(k°) × 1000f),k = 1..180,cdf[0] = 0,表长 182、末项压成 0【观】;
//   4. 偏移:yaw(a0,X–Y 平面,深度方向)= (int)(ρ × cos deg),pitch(a1,X–Z 平面)= (int)(ρ × sin deg),向零截断【观】;
//      只加在 a0、a1 上(与自动瞄准修正叠加,三项只相加、不夹取、不累积、不做二次瞄准)【观】;一颗子弹抽一次(与 [object] 条目数无关)【观】;
//   5. 没有圆形项、类型不是 [circle]、v ≤ 0:没有散布,**一次随机数也不抽**(这条是项目的门控:原版里没有圆形项就没有这段取样;
//      矩形类型的原版取样不做,按没有散布处理)【占位】。
// 三角表是 float32、整度、360 项(原版是 float32 表);乘整数时按双精度相乘(float32 值乘一个不大于 181 的整数,双精度里是精确的)。
// 与 E-439 的粒子模拟(ParticleSimulation 的圆形分支)的差别:E-439 用双精度三角表,累积表个别点差 1(如 k = 30:float32 的 sin 恰为 0.5 → 500,双精度的 0.49999999999999994 → 499),
// 偏移的整数截断因此在极个别点上可能不同【推】:这里沿用客户端的 float32 口径,残差登记为推断,不影响"偏移不超过 v/2"的结论。
// 代码里没有任何一把枪的 v:v 是运行时从 .ptl 读出来的(HeroProjectileTemplate.ScatterDiameterDegrees)。
namespace Dnf.Play
{
    /// <summary>
    /// 一次圆形散布抽样的结果(整数度):<see cref="Yaw"/> 加在发射方向的水平角 a0 上、<see cref="Pitch"/> 加在俯仰角 a1 上。
    /// 默认值(<c>default</c>)是"没有散布"。
    /// </summary>
    public readonly struct ScatterOffset
    {
        public ScatterOffset(int yaw, int pitch, int roll, int azimuth, int radius)
        {
            Yaw = yaw;
            Pitch = pitch;
            Roll = roll;
            Azimuth = azimuth;
            Radius = radius;
        }

        /// <summary>水平偏移(a0,度,向零截断)。</summary>
        public int Yaw { get; }

        /// <summary>俯仰偏移(a1,度,正向上,向零截断)。</summary>
        public int Pitch { get; }

        /// <summary>滚转(a2 被改写成的 90 − 方位角);沿 x 轴直线飞的子弹不受影响,只记下。</summary>
        public int Roll { get; }

        /// <summary>方位角(整数度,0 到 359)。</summary>
        public int Azimuth { get; }

        /// <summary>偏角 ρ(整数度,0 到 half)。</summary>
        public int Radius { get; }

        /// <summary>水平与俯仰偏移都是 0(没有散布,或抽到了圆心附近)。</summary>
        public bool IsZero => Yaw == 0 && Pitch == 0;
    }

    /// <summary>枪手子弹的圆形散布抽样(纯函数,无状态;规则见文件头)。</summary>
    public static class GunnerScatter
    {
        /// <summary>方位角的取值个数:<c>rand(360)</c>。来源 N-2 Q8。</summary>
        public const int AzimuthCount = 360;

        /// <summary>累积表的长度:下标 0 到 181。来源 N-2 Q8(表长 182)。</summary>
        public const int TableLength = 182;

        /// <summary>累积表里有权重的最大下标(k = 1 到 180);下标 181 压成 0。来源 N-2 Q8。</summary>
        public const int MaxTableDegrees = 180;

        /// <summary>累积表的权重系数:每一格的权重 = 截断(sin(k°) × 这个数)。来源 N-2 Q8。</summary>
        public const float WeightScale = 1000.0f;

        /// <summary>滚转的基数:a2 := 这个数 − 方位角。来源 N-2 Q8。</summary>
        public const int RollBase = 90;

        private static readonly float[] SinTable = BuildTrig(Math.Sin);
        private static readonly float[] CosTable = BuildTrig(Math.Cos);
        private static readonly int[] Cdf = BuildCumulative();

        private static float[] BuildTrig(Func<double, double> f)
        {
            var table = new float[AzimuthCount];
            for (int i = 0; i < table.Length; i++)
            {
                table[i] = (float)f(i * Math.PI / 180.0);
            }
            return table;
        }

        private static int[] BuildCumulative()
        {
            var cdf = new int[TableLength];
            for (int k = 1; k <= MaxTableDegrees; k++)
            {
                cdf[k] = cdf[k - 1] + (int)(float)(SinTable[k] * WeightScale);
            }
            return cdf;
        }

        /// <summary>累积表第 <paramref name="k"/> 项(0 到 <see cref="TableLength"/> − 1);越界返回 −1。</summary>
        public static int Cumulative(int k)
        {
            return (uint)k < (uint)Cdf.Length ? Cdf[k] : -1;
        }

        /// <summary>float32 正弦表第 <paramref name="degrees"/> 度(按 360 取模)。</summary>
        public static float SinOf(int degrees)
        {
            return SinTable[Wrap(degrees)];
        }

        /// <summary>float32 余弦表第 <paramref name="degrees"/> 度(按 360 取模)。</summary>
        public static float CosOf(int degrees)
        {
            return CosTable[Wrap(degrees)];
        }

        private static int Wrap(int degrees)
        {
            int m = degrees % AzimuthCount;
            return m < 0 ? m + AzimuthCount : m;
        }

        /// <summary>
        /// 抽一次散布:<paramref name="diameterDegrees"/> 是 .ptl 里 [rotation angle variable] 的第一个数(圆锥直径,整数度);<paramref name="rand"/>(n) 返回 [0, n) 的整数。
        /// 直径不是正数、或没有随机源:没有散布,返回 <c>default</c>,<b>一次随机数也不抽</b>。否则先抽方位角;一半直径(<c>v / 2</c>)为 0(v = 1)只抽方位角、偏移为 0;
        /// 一半直径超出累积表(≥ 182,原版在这里中止、数据里不会有)按没有偏角处理(只抽方位角)【推】;其余再抽偏角。抽出来的方位角若不在 [0, 360)(随机源不守约定)按 360 取模。
        /// </summary>
        public static ScatterOffset Sample(int diameterDegrees, Func<int, int> rand)
        {
            if (diameterDegrees <= 0 || rand == null)
            {
                return default;
            }
            int deg = Wrap(rand(AzimuthCount));
            int roll = RollBase - deg;
            int half = diameterDegrees / 2;
            if (half <= 0 || half >= TableLength)
            {
                return new ScatterOffset(0, 0, roll, deg, 0);
            }
            int r = rand(Cdf[half] + 1);
            int rho = half;
            for (int k = 0; k < half; k++)
            {
                if (Cdf[k] >= r)
                {
                    rho = k;
                    break;
                }
            }
            return new ScatterOffset((int)(rho * (double)CosTable[deg]), (int)(rho * (double)SinTable[deg]), roll, deg, rho);
        }
    }
}
