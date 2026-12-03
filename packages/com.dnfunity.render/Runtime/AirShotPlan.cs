using System;

// 本项目自己的设计(G-2b,神枪手线):空中攻击"开枪序列"的方案。
// 规则来自台账 E-517 第 (6) 条(状态 7 的相位:起手 → 右手/左手交替 → 收枪);本类只是玩法层算好、交给主角的一份纯数据——主角不认识枪、不认识枪资料表。
namespace Dnf.Render
{
    /// <summary>
    /// 一次空中攻击里"准备 → 放行 → 再来一发 → 收枪"的节奏方案(纯数据,由玩法层按枪资料表、性别与主角的攻速倍率算好)。
    /// 时间都是墙钟毫秒(已经乘过攻速倍率与性别系数),速度是"相对 .ani 原速的倍数"(1.0 = 原速)。
    /// 主角只负责按它走状态机(<see cref="TownHero"/> 的空中开枪序列)并把"放行"一次次报给外面;子弹怎么生成、从哪里出来是玩法层的事。
    /// </summary>
    public sealed class AirShotPlan
    {
        /// <param name="maxShots">每次起跳最多几发(L),至少 1。</param>
        /// <param name="delayMs">从进入"准备"到放行的时间(tA),不得为负。</param>
        /// <param name="gapMs">放行之后到"可以接下一发"的时间(tB 减 tA),不得为负。</param>
        /// <param name="openingSpeed">起手动画(空中攻击的 [jumpattack motion])的播放速度倍数,必须是正数。</param>
        /// <param name="holsterSpeed">收枪动画的播放速度倍数,必须是正数。</param>
        /// <param name="impulse">跳射冲量(枪资料表里的原始数,单位与角色速度字段同);水平反冲速度的大小,也是垂直速度公式里的加数。</param>
        /// <exception cref="ArgumentOutOfRangeException">任何一个参数越界。</exception>
        public AirShotPlan(int maxShots, int delayMs, int gapMs, double openingSpeed, double holsterSpeed, double impulse)
        {
            if (maxShots < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxShots), maxShots, "每次起跳至少一发");
            }
            if (delayMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(delayMs), delayMs, "放行时间不得为负");
            }
            if (gapMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(gapMs), gapMs, "发间隔不得为负");
            }
            if (!(openingSpeed > 0.0) || double.IsInfinity(openingSpeed))
            {
                throw new ArgumentOutOfRangeException(nameof(openingSpeed), openingSpeed, "起手速度必须是正的有限数");
            }
            if (!(holsterSpeed > 0.0) || double.IsInfinity(holsterSpeed))
            {
                throw new ArgumentOutOfRangeException(nameof(holsterSpeed), holsterSpeed, "收枪速度必须是正的有限数");
            }
            if (double.IsNaN(impulse) || double.IsInfinity(impulse))
            {
                throw new ArgumentOutOfRangeException(nameof(impulse), impulse, "冲量必须是有限数");
            }
            MaxShots = maxShots;
            DelayMs = delayMs;
            GapMs = gapMs;
            OpeningSpeed = openingSpeed;
            HolsterSpeed = holsterSpeed;
            Impulse = impulse;
        }

        /// <summary>每次起跳最多几发(L)。</summary>
        public int MaxShots { get; }

        /// <summary>从进入"准备"到放行的时间(tA,毫秒)。</summary>
        public int DelayMs { get; }

        /// <summary>放行之后到可以接下一发的时间(tB − tA,毫秒)。</summary>
        public int GapMs { get; }

        /// <summary>起手动画的播放速度倍数。</summary>
        public double OpeningSpeed { get; }

        /// <summary>收枪动画的播放速度倍数。</summary>
        public double HolsterSpeed { get; }

        /// <summary>跳射冲量(原始数)。</summary>
        public double Impulse { get; }
    }

    /// <summary>
    /// 主角空中开枪序列所处的阶段(与原版状态 7 的相位对应):起手(相位 0)→ 准备(相位 1 或 2,等放行)→ 已放行(等到可以接下一发的时刻)→
    /// 等待(过了那个时刻、没按键,停在射击姿势,以后一按住就接下一发)→ 收枪(相位 3)。没有序列时是 <see cref="None"/>。
    /// </summary>
    public enum AirShotStage
    {
        None = 0,
        Opening = 1,
        Ready = 2,
        Fired = 3,
        Waiting = 4,
        Holster = 5,
    }

    /// <summary>玩法层给主角的"这一击空中攻击要不要走开枪序列"的询问:返回 null 就是普通的空中攻击(没有子弹、没有序列)。</summary>
    public delegate AirShotPlan AirShotPlanProvider(TownHero hero);
}
