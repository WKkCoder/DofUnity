using System;
using System.Collections.Generic;
using Dnf.Render;

// 本项目自己的设计(M3b-2b,神枪手线):自动瞄准接进射击链的"换件口实现"——一个类同时实现地面链的 IGroundShotAim 与跳射的 IAirShotAim,
// 只做"把会话的状态翻译成 GunnerAutoAim 纯函数的整数入参、再把整数结果翻译回来",算法本身(锥形、修正量、选姿势)全在 GunnerAutoAim.cs,这里不抄任何公式。
// 规则来源:台账 E-539(调用点、选并存、跳射现算)与流程 §200(研究线 N-6):
//   地面(选并存):进连发步或终结弹步的那一刻主角调 ChooseStance(finisher 只在进终结弹步时为真):查一次 GunnerAutoAim.Pick,姿势、偏航、俯仰三个值交回主角存下,
//     放行时主角把存值记进放行快照,开火读快照、不再查询;Pick 返回"未定"(只在没有下射的基准俯仰时出现)按上姿势处理,偏航与俯仰按返回值原样用【观】。
//   跳射(放行时现算):放行时会话各问一次俯仰与水平修正:查一次 GunnerAutoAim.FindTarget,查询点 = 放行信息里的实际出生点、基准俯仰 = 跳射发射器的、距离上限 NoBest(没有)【观】;
//     没找到目标是 (0, 0)。
//   坐标:主角位置(中心,不是出膛点)与出生点各自向下取整 (int)Math.Floor(v)【占位】;Pick / FindTarget 的输出不再取整、不再夹(它们自己夹过 ±4)。
//   基准俯仰:上 = 上射 .ptl 的俯仰、下 = 下射 .ptl 的俯仰(都是模板里的整数度),没有这份发射器时是 null(绝不当成 0);跳射取跳射 .ptl 的。
// 目标表由会话组装(RoomCombat.GunnerAim.cs:只放怪物,每次选择现建),本类不碰怪物字段。
// 不做:技能键特例(H7)、状态 8 里按技能快捷键的钩子(站点 3)、技能块自己的瞄准、特殊武器、枪口火光跟随(A8)、特殊 .ptl 替换、远端 / 旁观者实例(本线没有对应技能或不在会话里)。
namespace Dnf.Play
{
    /// <summary>
    /// 神枪手自动瞄准的接线实现:地面链"选并存"(<see cref="IGroundShotAim.ChooseStance"/>)与跳射"放行时现算"(<see cref="IAirShotAim"/> 的两个修正口)共用一个实例,
    /// 由会话在装子弹数据时按枪手档案缺省装上(<c>RoomCombatSession.UseHeroShots</c>);随时可以用 <c>GroundShotAim</c> / <c>AirShotAim</c> 的 setter 换掉。
    /// </summary>
    public sealed class GunnerAimController : IGroundShotAim, IAirShotAim
    {
        private readonly RoomCombatSession _session;
        private readonly List<GunnerAimTarget> _targets = new List<GunnerAimTarget>();      // 每次选择现建(复用缓冲区,不跨次保留内容)

        internal GunnerAimController(RoomCombatSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        // ------------------------------------------------------------------ 地面链:选并存

        /// <summary>
        /// 进连发步或终结弹步时选姿势并算两个整数修正:建一份新的目标表,调 <see cref="GunnerAutoAim.Pick"/>(主角中心位置、朝向、性别、方向键、finisher 标志、上/下射的基准俯仰),
        /// 姿势"下"→ 下,"上"与"未定"→ 上;偏航与俯仰原样交回。
        /// </summary>
        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            _session.FillAimTargets(_targets);
            GunnerAimPick pick = GunnerAutoAim.Pick(
                _targets,
                FloorToInt(hero.X),
                FloorToInt(hero.Y),
                FloorToInt(hero.Z),
                hero.FacingLeft,
                _session.AimFemale,
                dirX,
                dirY,
                finisher,
                _session.GroundUpBasePitch,
                _session.GroundDownBasePitch);
            GroundStance stance = pick.Pose == GunnerAimPose.Down ? GroundStance.Down : GroundStance.Up;
            return new GroundStanceChoice(stance, pick.Yaw, pick.Pitch);
        }

        /// <summary>地面一发打出去之后的回调:自动瞄准没有后续动作(火光、附加特效在会话自己那一侧)。</summary>
        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
        }

        // ------------------------------------------------------------------ 跳射:放行时现算

        /// <summary>跳射的俯仰修正:放行时在实际出生点找最近目标的俯仰值(没找到 0)。</summary>
        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return FindForJump(hero, release).Pitch;
        }

        /// <summary>跳射的水平(偏航)修正:同一次查询的偏航值(没找到 0)。</summary>
        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return FindForJump(hero, release).Yaw;
        }

        /// <summary>跳射一发打出去之后的回调:没有后续动作。</summary>
        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
        }

        /// <summary>
        /// 跳射的一次查询:查询点 = 这一发的实际出生点(取整后),朝向 = 主角此刻的朝向,基准俯仰 = 跳射发射器的(没有这份发射器就没有目标可瞄:返回"没找到"),
        /// 距离上限 <see cref="GunnerAutoAim.NoBest"/>。俯仰口与水平口各查一次:查询是纯的(同一时刻同一状态),两次结果一致。
        /// </summary>
        private GunnerAimFound FindForJump(TownHero hero, AirShotRelease release)
        {
            int? basePitch = _session.JumpBasePitch;
            if (!basePitch.HasValue)
            {
                return GunnerAimFound.None;
            }
            _session.FillAimTargets(_targets);
            return GunnerAutoAim.FindTarget(
                _targets,
                !hero.FacingLeft,
                FloorToInt(release.MuzzleX),
                FloorToInt(release.MuzzleY),
                FloorToInt(release.MuzzleZ),
                basePitch.Value,
                GunnerAutoAim.NoBest);
        }

        /// <summary>双精度坐标转整数:向下取整【占位】(指挥官定:位置一律 floor;原版 x87 的取整与此可能差 ±1 像素)。</summary>
        private static int FloorToInt(double value)
        {
            return (int)Math.Floor(value);
        }
    }
}
