using System;

// 本项目自己的设计(M3a,神枪手线):地面普攻"5 步链"的方案。
// 规则来自台账 E-517 第 (3) 条(客户端状态 8 的 5 步链:挥击 1 → 连发 → 挥击 2 → 终结弹 → 换弹)与第 (2) 条(整数 [0]、[3]、[4]、[5]、[9] 的含义与换算);
// 本类只是玩法层算好、交给主角的一份纯数据——主角不认识枪、不认识枪资料表,也不认识攻速属性 S;S 与女性系数都已经折在这些数里。
namespace Dnf.Render
{
    /// <summary>
    /// 一轮地面连发的节奏方案(纯数据,由玩法层按枪资料表一行、性别与攻速属性 S 算好,见 <c>GunnerGroundShot.PlanFor</c>)。
    /// 时间都是墙钟毫秒(已经乘过 1000 ÷ S 与女性系数),两个速度是千分整数(1000 = 原速)。
    /// 主角只负责按它走 5 步状态机(<see cref="TownHero"/> 的地面开枪链)并把"放行"一次次报给外面;子弹怎么生成、从哪里出来、放什么声音是玩法层的事。
    /// </summary>
    public sealed class GroundShotPlan
    {
        /// <summary>步 1(连发)的尾量的分子:tEnd = tB + max(这个 ÷ 换弹速度, <see cref="BurstTailFloorMs"/>)(E-517 第 (3) 条;整数除法是推断)。</summary>
        public const int BurstTailBaseMs = 250000;

        /// <summary>步 1 尾量的下限(毫秒)。</summary>
        public const int BurstTailFloorMs = 125;

        /// <summary>步 3(终结弹)的尾量的分子:tEnd = tB + 这个 ÷ 换弹速度。</summary>
        public const int FinisherTailBaseMs = 100000;

        /// <param name="burstLength">连发长度参数(枪资料表 [0]):普通发的个数 = max(1, 它 − 2),另加一发终结弹;任何整数都收(≤ 3 都是 1 发)。</param>
        /// <param name="delayMs">从进入射击步到放行的时间(tA),不得为负。</param>
        /// <param name="gapMs">放行之后到"可以接下一发"的时间(tB 减 tA),不得为负。</param>
        /// <param name="swingPermille">两步挥击的动画速度(千分,1000 = 原速),至少 1。</param>
        /// <param name="reloadPermille">换弹的动画速度(千分),至少 1;步 1、步 3 的 tEnd 也按它算。</param>
        /// <exception cref="ArgumentOutOfRangeException">任何一个参数越界。</exception>
        public GroundShotPlan(int burstLength, int delayMs, int gapMs, int swingPermille, int reloadPermille)
        {
            if (delayMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(delayMs), delayMs, "放行时间不得为负");
            }
            if (gapMs < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(gapMs), gapMs, "发间隔不得为负");
            }
            if (swingPermille < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(swingPermille), swingPermille, "挥击速度至少是 1(千分)");
            }
            if (reloadPermille < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(reloadPermille), reloadPermille, "换弹速度至少是 1(千分)");
            }
            BurstLength = burstLength;
            DelayMs = delayMs;
            GapMs = gapMs;
            SwingPermille = swingPermille;
            ReloadPermille = reloadPermille;
        }

        /// <summary>连发长度参数(枪资料表 [0])。</summary>
        public int BurstLength { get; }

        /// <summary>从进入射击步到放行的时间(tA,毫秒)。</summary>
        public int DelayMs { get; }

        /// <summary>放行之后到可以接下一发的时间(tB − tA,毫秒)。</summary>
        public int GapMs { get; }

        /// <summary>两步挥击的动画速度(千分)。</summary>
        public int SwingPermille { get; }

        /// <summary>换弹的动画速度(千分)。</summary>
        public int ReloadPermille { get; }

        /// <summary>一次连发里普通发的个数:max(1, 连发长度参数 − 2)(终结弹另算一发)。</summary>
        public int NormalShots => (int)Math.Max(1L, (long)BurstLength - 2L);

        /// <summary>tB:自进入射击步起,到"可以接下一发"的时刻(毫秒)= tA + 间隔。</summary>
        public long ReadyMs => (long)DelayMs + GapMs;

        /// <summary>步 1(连发)的 tEnd:tB + max(250000 ÷ 换弹速度, 125)。没按键续发就等到这一刻回站立。</summary>
        public long BurstEndMs => ReadyMs + Math.Max(BurstTailBaseMs / ReloadPermille, BurstTailFloorMs);

        /// <summary>步 3(终结弹)的 tEnd:tB + 100000 ÷ 换弹速度。到点无条件进换弹。</summary>
        public long FinisherEndMs => ReadyMs + FinisherTailBaseMs / ReloadPermille;

        /// <summary>
        /// 终结弹步的 tEnd,尾量的底数换成 <paramref name="baseValue"/>(技能自己的 [static data] 一项,神枪手线 M5c-1):tB + (long)底数 × 1000 ÷ 换弹速度;
        /// 底数为负按 0。底数取 <c>FinisherTailBaseMs / 1000</c> 时与 <see cref="FinisherEndMs"/> 逐位相同(普通链的尾量就是这个底数的千倍)。
        /// </summary>
        public long FinisherEndMsFor(int baseValue)
        {
            long tail = baseValue < 0 ? 0L : baseValue;
            return ReadyMs + tail * 1000L / ReloadPermille;
        }

        /// <summary>两步挥击的动画速度倍数(1.0 = 原速)。</summary>
        public double SwingSpeed => SwingPermille / 1000.0;

        /// <summary>挥击速度加项的结果的上限(千分);再大的和按它取,免得浮点转整数越界(原版没有这一条,数据里的加项也远不到这个量级)。</summary>
        public const int MaxBoostedSwingPermille = 2000000000;

        /// <summary>
        /// 挥击速度加上一个加项之后的千分整数(S47 一类"挥击变速"技能,神枪手线 M5c-1,N-8b):ftol((float)<see cref="SwingPermille"/> + <paramref name="addPermille"/>)——
        /// 先在浮点里相加、再向零截断(与原版一致),结果至少 1,至多 <see cref="MaxBoostedSwingPermille"/>。方案速度不超过 2 的 24 次方时加项 0 恰等于 <see cref="SwingPermille"/>
        /// (更大的整数单精度浮点装不下,会舍入,原版同样如此)。加项可以为负(变慢)。技能数据的列按整数读(项目的数据层不读浮点列,数据里这一列是几位整数)。
        /// </summary>
        public int SwingPermilleWith(int addPermille)
        {
            float sum = (float)SwingPermille + addPermille;
            return (int)Math.Max(1f, Math.Min(sum, (float)MaxBoostedSwingPermille));
        }

        /// <summary>换弹动画的速度倍数。</summary>
        public double ReloadSpeed => ReloadPermille / 1000.0;

        /// <summary>
        /// 连发步到 tB 时的"末发"判定:计数器 ≥ 连发长度参数 − 1(E-517 第 (3) 条,<c>lastFlag</c>)。
        /// 计数器每进入一步加一,挥击 1 是 1,所以第 k 发普通发(k 从 1 数)的 tB 里计数器是 k + 1;末发之后进挥击 2。
        /// </summary>
        public bool IsLastBurstShot(int counter)
        {
            return counter >= (long)BurstLength - 1L;
        }
    }

    /// <summary>
    /// 地面开枪链所处的步(与原版状态 8 的步号对应:0 挥击 1、1 连发、2 挥击 2、3 终结弹、4 换弹)。链没在走是 <see cref="None"/>。
    /// </summary>
    public enum GroundShotStep
    {
        None = -1,
        Swing1 = 0,
        Burst = 1,
        Swing2 = 2,
        Finisher = 3,
        Reload = 4,
    }

    /// <summary>射击的姿势:上(水平射)或下(向下射),决定用哪份发射器脚本、哪张出生点表与哪个射击动作。</summary>
    public enum GroundStance
    {
        Up = 0,
        Down = 1,
    }

    /// <summary>玩法层给主角的"这一轮普攻要不要走 5 步开枪链"的询问:返回 null 就是原来的近战普攻(G-1/G-1c 的占位),没有子弹、没有链。</summary>
    public delegate GroundShotPlan GroundShotPlanProvider(TownHero hero);

    /// <summary>
    /// 进入连发步或终结弹步那一刻的"选择"(M3b-2b;原版自动瞄准选姿势的三个输出,E-539 (4)(5)):姿势(决定用哪份发射器脚本、出生点表与射击动作),
    /// 外加两个整数度数修正——偏航(正 = 目标更深)与俯仰(正 = 向上),由玩法层的自动瞄准算好交来。主角不认识这两个数的含义:选择那一刻原样存下,放行时原样记进放行快照,
    /// 开火读快照、不再重算(E-539 (5):选的时候存、开火时读存值)。没有自动瞄准的缺省是"缺省姿势规则 + 两个修正都是 0"。
    /// </summary>
    public readonly struct GroundStanceChoice
    {
        public GroundStanceChoice(GroundStance stance, int yawCorrection = 0, int pitchCorrection = 0)
        {
            Stance = stance;
            YawCorrection = yawCorrection;
            PitchCorrection = pitchCorrection;
        }

        /// <summary>选中的姿势。</summary>
        public GroundStance Stance { get; }

        /// <summary>偏航修正(整数度;正 = 目标更深;不随朝向翻号)。</summary>
        public int YawCorrection { get; }

        /// <summary>俯仰修正(整数度;正 = 向上;不随朝向翻号)。</summary>
        public int PitchCorrection { get; }
    }

    /// <summary>
    /// 玩法层给主角的"这一发用上姿势还是下姿势、两个修正是几"的询问(进入连发步或终结弹步的那一刻问一次,不在挥击步与换弹步问;
    /// <paramref name="dirX"/>、<paramref name="dirY"/> 是这一步的方向键符号,负为左/上、正为右/下;<paramref name="finisher"/> 只在进入终结弹步时为真,
    /// 进入连发步(从挥击 1 进,或到 tB 续发)为假——对应原版选姿势的两处调用点,E-539 (4))。
    /// 没挂时主角用自己的缺省规则(按着朝向方向键 → 上,只按 ↓ → 下,否则上;E-517 第 (4) 条去掉自动瞄准的那一半)与两个 0 修正;自动瞄准(M3b-2b)换这个委托即可。
    /// </summary>
    public delegate GroundStanceChoice GroundShotStanceProvider(TownHero hero, int dirX, int dirY, bool finisher);
}
