using Dnf.Render;

// 本项目自己的设计(M3b-1,神枪手线):空中开枪序列留给 M3b-2(自动瞄准)的换件口——与地面链的 IGroundShotAim 同构的一个小接口,M3b-1 只给"全无目标"的缺省实现。
// 原版跳射的瞄准(私有调研 N-1 Q3-c)和地面一样:开火前把自动瞄准修正(夹 ±4°,找不到目标是 (0, 0))加进发射器模板的 a0、a1;跳射没有上/下姿势,所以比地面链少"选姿势"。
// 这里没有任何目标搜索:缺省实现的发射角修正恒为 0、开火后什么也不做。
namespace Dnf.Play
{
    /// <summary>主角空中开枪序列这一次放行(tA 到点)的信息:放行用的手(1 右 = 相位 1、2 左 = 相位 2)、这一发是这次跳跃的第几发(从 1 数)、枪的种类(武器的 [sub type])。</summary>
    public readonly struct AirShotRelease
    {
        public AirShotRelease(int hand, int number, int gun)
        {
            Hand = hand;
            Number = number;
            Gun = gun;
        }

        /// <summary>放行用的手:1 右手(相位 1)、2 左手(相位 2)。</summary>
        public int Hand { get; }

        /// <summary>这一发是这次跳跃的第几发(第一发的准备里计数器是 1)。</summary>
        public int Number { get; }

        /// <summary>枪的种类(武器的 [sub type])。</summary>
        public int Gun { get; }
    }

    /// <summary>
    /// 空中开枪序列的瞄准与开火后回调:两个小口子,有 M3b-1 的缺省(<see cref="DefaultAirShotAim"/>)。与 <see cref="IGroundShotAim"/> 同构(少一个选姿势:跳射没有上/下姿势)。
    /// 会话在 <c>RoomCombatSession.AirShotAim</c> 上持有一份,换一个实现就换了瞄准与特效,不用改开枪序列本身。水平方向的修正等 M3b-2 需要时再加口子。
    /// </summary>
    public interface IAirShotAim
    {
        /// <summary>发射角修正(度,加在 .ptl 的俯仰角上,正向上);放行时问一次。缺省 0(没有目标搜索)。</summary>
        double PitchCorrectionDegrees(TownHero hero, AirShotRelease release);

        /// <summary>一发打出去之后回调(附加特效、自动枪额外粒子等挂在这里);子弹已满没有开出时不回调。缺省什么也不做。</summary>
        void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot);
    }

    /// <summary>M3b-1 的缺省空中瞄准:发射角不修正、开火后什么也不做。</summary>
    public sealed class DefaultAirShotAim : IAirShotAim
    {
        /// <summary>共用的一份(无状态)。</summary>
        public static readonly DefaultAirShotAim Instance = new DefaultAirShotAim();

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return 0.0;
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
        }
    }
}
