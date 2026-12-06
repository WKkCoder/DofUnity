using Dnf.Render;

// 本项目自己的设计(M3a 起,M3b-2b 改成"选并存"形态,神枪手线):地面开枪链留给自动瞄准的换件口——一个小接口,缺省实现是"全无目标"。
// 原版地面连发的瞄准(台账 E-517 第 (4) 条、E-539 (4)(5))是:进入连发/终结弹步的那一刻,按方向键与前方目标选上/下姿势,同时算出偏航与俯仰两个整数修正并存下,
// 开火时只读存值、不再重新查询。M3a 做的是它去掉目标搜索的那一半(姿势按方向键选、修正恒 0);M3b-2b 把接口改成与原版同形:
// 选姿势的口子一次返回"姿势 + 两个整数修正"(<see cref="GroundStanceChoice"/>),主角存下、放行时记进放行快照(<see cref="GroundShotRelease"/>),
// 开火直接读快照里的整数——原来"放行时现算俯仰修正"的口子去掉了(它与原版"选的时候存、开火读存值"不符)。
namespace Dnf.Play
{
    /// <summary>
    /// 主角这一次放行(tA 到点)的信息:是连发还是终结弹、用的哪个姿势、计数器是几、枪的种类(武器的 [sub type]),
    /// 以及放行那一刻主角存着的两个整数修正(进入这一发的射击步时选下来的偏航与俯仰,E-539 (5);没有自动瞄准是 0)。
    /// </summary>
    public readonly struct GroundShotRelease
    {
        public GroundShotRelease(GroundShotStep step, GroundStance stance, int number, int gun, int yawCorrection = 0, int pitchCorrection = 0, int specialSkillId = 0)
        {
            Step = step;
            Stance = stance;
            Number = number;
            Gun = gun;
            YawCorrection = yawCorrection;
            PitchCorrection = pitchCorrection;
            SpecialSkillId = specialSkillId;
        }

        /// <summary>放行发生在哪一步:<see cref="GroundShotStep.Burst"/>(连发,声音 A)或 <see cref="GroundShotStep.Finisher"/>(终结弹,声音 B)。</summary>
        public GroundShotStep Step { get; }

        /// <summary>这一发用的姿势。</summary>
        public GroundStance Stance { get; }

        /// <summary>放行时的计数器(挥击 1 是 1,第一发连发是 2,……)。</summary>
        public int Number { get; }

        /// <summary>枪的种类(武器的 [sub type])。</summary>
        public int Gun { get; }

        /// <summary>这一发的偏航修正(整数度,加在 .ptl 的水平角上;正 = 目标更深):选姿势那一刻存下、放行时记下的值,开火直接用它。</summary>
        public int YawCorrection { get; }

        /// <summary>这一发的俯仰修正(整数度,加在 .ptl 的俯仰角上;正 = 向上):含义同 <see cref="YawCorrection"/>。</summary>
        public int PitchCorrection { get; }

        /// <summary>
        /// 放出这一发的单发特殊射击技能编号(神枪手线 M5c-1;放行那一刻主角记下的快照,<see cref="TownHero.GroundShotReleaseSpecialSkillId"/>);普通链的放行是 0(缺省)。
        /// 会话据此给这一发换技能伤害(<see cref="HeroProjectile.StrikeOverride"/>),不参与姿势、角度与出生点。
        /// </summary>
        public int SpecialSkillId { get; }

        /// <summary>是终结弹(参数向量 V = 1:出生点多加一份偏移、声音取 B)。</summary>
        public bool IsFinisher => Step == GroundShotStep.Finisher;
    }

    /// <summary>
    /// 地面开枪链的瞄准与开火后回调:两个小口子,都有缺省(<see cref="DefaultGroundShotAim"/>)。
    /// 会话在 <c>RoomCombatSession.GroundShotAim</c> 上持有一份,换一个实现就换了瞄准与特效,不用改开枪链本身。
    /// </summary>
    public interface IGroundShotAim
    {
        /// <summary>
        /// 进入连发步或终结弹步的那一刻选姿势并算两个整数修正("选并存"):<paramref name="dirX"/>、<paramref name="dirY"/> 是这一步的方向键符号(负为左/上、正为右/下);
        /// <paramref name="finisher"/> 只在进入终结弹步时为真(进入连发步,不论从挥击 1 进还是 tB 续发,都为假)。
        /// 返回值主角原样存下、放行时记进放行快照;每次进入问一次,开火时不再问。
        /// </summary>
        GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher);

        /// <summary>一发打出去之后回调(火光、附加特效、自动枪额外粒子等挂在这里);子弹已满没有开出时不回调。缺省什么也不做。</summary>
        void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot);
    }

    /// <summary>缺省的瞄准:姿势按方向键选(<see cref="TownHero.DefaultGroundStance"/>)、两个修正都是 0、开火后什么也不做。</summary>
    public sealed class DefaultGroundShotAim : IGroundShotAim
    {
        /// <summary>共用的一份(无状态)。</summary>
        public static readonly DefaultGroundShotAim Instance = new DefaultGroundShotAim();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            return new GroundStanceChoice(TownHero.DefaultGroundStance(hero.FacingLeft, dirX, dirY), 0, 0);
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
        }
    }
}
