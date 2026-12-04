using Dnf.Render;

// 本项目自己的设计(M3b-1 起,M3b-2b 补水平口,神枪手线):空中开枪序列留给自动瞄准的换件口——与地面链的 IGroundShotAim 同构的一个小接口,缺省实现是"全无目标"。
// 原版跳射的瞄准(私有调研 N-1 Q3-c、N-6)和地面不同:没有上/下姿势,也没有"选并存"——放行(开火)时现算一次:用实际出生点当查询点、距离上限取"没有"、基准俯仰取跳射发射器的,
// 找到最近的敌对目标就把偏航与俯仰两个整数修正(夹 ±4°,找不到是 (0, 0))加进发射器模板的 a0、a1。
// 所以这里的口子是:放行时问一次水平修正、问一次俯仰修正(会话把"这一发的出生点"随放行信息一起给,实现用它当查询点),再加开火后回调;缺省两个修正都是 0。
namespace Dnf.Play
{
    /// <summary>
    /// 主角空中开枪序列这一次放行(tA 到点)的信息:放行用的手(1 右 = 相位 1、2 左 = 相位 2)、这一发是这次跳跃的第几发(从 1 数)、枪的种类(武器的 [sub type]),
    /// 以及这一发子弹的实际出生点(世界坐标:放行那一刻主角位置 + 性别 × 相位的枪口偏移,与 <see cref="HeroProjectile"/> 的初始位置是同一组数)。
    /// 跳射的自动瞄准以出生点当查询点(原版:放行时在出生点现算,不是主角中心),所以会话把它带在放行信息里,不让实现自己再算一遍偏移。
    /// </summary>
    public readonly struct AirShotRelease
    {
        public AirShotRelease(int hand, int number, int gun, double muzzleX, double muzzleY, double muzzleZ)
        {
            Hand = hand;
            Number = number;
            Gun = gun;
            MuzzleX = muzzleX;
            MuzzleY = muzzleY;
            MuzzleZ = muzzleZ;
        }

        /// <summary>放行用的手:1 右手(相位 1)、2 左手(相位 2)。</summary>
        public int Hand { get; }

        /// <summary>这一发是这次跳跃的第几发(第一发的准备里计数器是 1)。</summary>
        public int Number { get; }

        /// <summary>枪的种类(武器的 [sub type])。</summary>
        public int Gun { get; }

        /// <summary>这一发子弹出生点的世界 X(= 放行时主角 X + 枪口偏移 dx,朝左时 dx 已取负)。</summary>
        public double MuzzleX { get; }

        /// <summary>这一发子弹出生点的世界 Y(深度;男性两手错开各 ±4)。</summary>
        public double MuzzleY { get; }

        /// <summary>这一发子弹出生点的世界 Z(离地高度;含男性两手的高度错开与相位 1 的额外量)。</summary>
        public double MuzzleZ { get; }
    }

    /// <summary>
    /// 空中开枪序列的瞄准与开火后回调:三个小口子,有缺省(<see cref="DefaultAirShotAim"/>)。与 <see cref="IGroundShotAim"/> 同构(少一个选姿势:跳射没有上/下姿势;
    /// 也没有"存":修正在放行时现算,查询点是放行信息里的出生点)。
    /// 会话在 <c>RoomCombatSession.AirShotAim</c> 上持有一份,换一个实现就换了瞄准与特效,不用改开枪序列本身。
    /// </summary>
    public interface IAirShotAim
    {
        /// <summary>发射角的俯仰修正(整数度,加在 .ptl 的俯仰角上,正向上);放行时问一次。缺省 0(没有目标搜索)。</summary>
        double PitchCorrectionDegrees(TownHero hero, AirShotRelease release);

        /// <summary>发射角的水平(偏航)修正(整数度,加在 .ptl 的水平角上,正 = 目标更深);放行时问一次。缺省 0(没有目标搜索)。</summary>
        double YawCorrectionDegrees(TownHero hero, AirShotRelease release);

        /// <summary>一发打出去之后回调(附加特效、自动枪额外粒子等挂在这里);子弹已满没有开出时不回调。缺省什么也不做。</summary>
        void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot);
    }

    /// <summary>缺省的空中瞄准:发射角两个方向都不修正、开火后什么也不做。</summary>
    public sealed class DefaultAirShotAim : IAirShotAim
    {
        /// <summary>共用的一份(无状态)。</summary>
        public static readonly DefaultAirShotAim Instance = new DefaultAirShotAim();

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return 0.0;
        }

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return 0.0;
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
        }
    }
}
