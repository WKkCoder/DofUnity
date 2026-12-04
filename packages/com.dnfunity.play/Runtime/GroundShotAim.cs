using Dnf.Render;

// 本项目自己的设计(M3a,神枪手线):地面开枪链留给 M3b(自动瞄准、火光与附加特效)的换件口——一个小接口,M3a 只给"全无目标"的缺省实现。
// 原版地面连发的瞄准(台账 E-517 第 (4) 条)是:进入连发/终结弹步时按方向键与前方目标选上/下姿势,发射角再按目标的高低差修正;
// M3a 做的是它去掉目标搜索的那一半:姿势按方向键选(<see cref="TownHero.DefaultGroundStance"/>)、发射角修正 0(子弹按 .ptl 里写的俯仰角飞)。
namespace Dnf.Play
{
    /// <summary>主角这一次放行(tA 到点)的信息:是连发还是终结弹、用的哪个姿势、计数器是几、枪的种类(武器的 [sub type])。</summary>
    public readonly struct GroundShotRelease
    {
        public GroundShotRelease(GroundShotStep step, GroundStance stance, int number, int gun)
        {
            Step = step;
            Stance = stance;
            Number = number;
            Gun = gun;
        }

        /// <summary>放行发生在哪一步:<see cref="GroundShotStep.Burst"/>(连发,声音 A)或 <see cref="GroundShotStep.Finisher"/>(终结弹,声音 B)。</summary>
        public GroundShotStep Step { get; }

        /// <summary>这一发用的姿势。</summary>
        public GroundStance Stance { get; }

        /// <summary>放行时的计数器(挥击 1 是 1,第一发连发是 2,……)。</summary>
        public int Number { get; }

        /// <summary>枪的种类(武器的 [sub type])。</summary>
        public int Gun { get; }

        /// <summary>是终结弹(参数向量 V = 1:出生点多加一份偏移、声音取 B)。</summary>
        public bool IsFinisher => Step == GroundShotStep.Finisher;
    }

    /// <summary>
    /// 地面开枪链的瞄准与开火后回调:三个小口子,都有 M3a 的缺省(<see cref="DefaultGroundShotAim"/>)。
    /// 会话在 <c>RoomCombatSession.GroundShotAim</c> 上持有一份,换一个实现就换了瞄准与特效,不用改开枪链本身。
    /// </summary>
    public interface IGroundShotAim
    {
        /// <summary>进入连发步或终结弹步时选上/下姿势;<paramref name="dirX"/>、<paramref name="dirY"/> 是这一步的方向键符号(负为左/上、正为右/下)。</summary>
        GroundStance ChooseStance(TownHero hero, int dirX, int dirY);

        /// <summary>发射角修正(度,加在 .ptl 的俯仰角上,正向上);放行时问一次。缺省 0(没有目标搜索)。</summary>
        double PitchCorrectionDegrees(TownHero hero, GroundShotRelease release);

        /// <summary>一发打出去之后回调(火光、附加特效、自动枪额外粒子等挂在这里);子弹已满没有开出时不回调。缺省什么也不做。</summary>
        void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot);
    }

    /// <summary>M3a 的缺省瞄准:姿势按方向键选、发射角不修正、开火后什么也不做。</summary>
    public sealed class DefaultGroundShotAim : IGroundShotAim
    {
        /// <summary>共用的一份(无状态)。</summary>
        public static readonly DefaultGroundShotAim Instance = new DefaultGroundShotAim();

        public GroundStance ChooseStance(TownHero hero, int dirX, int dirY)
        {
            return TownHero.DefaultGroundStance(hero.FacingLeft, dirX, dirY);
        }

        public double PitchCorrectionDegrees(TownHero hero, GroundShotRelease release)
        {
            return 0.0;
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
        }
    }
}
