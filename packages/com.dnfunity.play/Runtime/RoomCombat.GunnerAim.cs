using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Game.Act;

// 本项目自己的设计(M3b-2b,神枪手线):自动瞄准在战斗会话里的一侧——组装目标表、默认装配、给自动瞄准实现(GunnerAimController)读的几个量。
// 目标表:只放怪物(含首领;被动对象、可破坏物件、NPC 不进——它们本来就在别的列表里),顺序 = 会话怪物表的顺序(只增不减,稳定),每次选择现建(复用缓冲区,不跨次保留);
// 已死的、不敌对的怪物也放进表里、用标志位标出来,由 GunnerAutoAim 自己跳过(与原版"按标志过滤"同形,E-539 (1))。
// 怪物 → 候选目标的全部映射只在 ToAimTarget 一个函数里(见它的说明):原版目标记录里半宽 A、半深 B、高度 h 对应哪个字段读不出(E-539 (7)),项目侧只能占位,
// 字段来源变了只改那一个函数。
// 默认装配:枪手档案 + 装了子弹数据的会话(UseHeroShots)装上 GunnerAimController 当地面链与跳射的瞄准;别的会话(鬼剑士、离线演示、没有子弹数据)什么也不装,
// 地面链与跳射的行为与接线之前一字不差。装上之后随时可以用 GroundShotAim / AirShotAim 的 setter 换掉(null 回到 Default* 缺省)。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        /// <summary>怪物没有 .mob 定义可读时,[width] 按这两个缺省(与 MonsterDef 里 [width] 缺省一致【占位】:服务端缺省 40 与 20)。</summary>
        private const int AimDefaultWidth = 40;

        private const int AimDefaultDepth = 20;

        private HeroActEntity _aimHeroFallback;          // 没有接 .act(_heroEntity 为 null)时,借来读"主角队号"的一份,只为复用 IActEntity.Team 的默认规则

        /// <summary>
        /// 缺省装配(<see cref="UseHeroShots"/> 对枪手档案调用):地面链与跳射共用一个 <see cref="GunnerAimController"/>。
        /// </summary>
        private void UseGunnerAim()
        {
            var controller = new GunnerAimController(this);
            _groundAim = controller;
            _airAim = controller;
        }

        /// <summary>这一轮地面链上射发射器的基准俯仰(.ptl 的整数度);这一轮没有方案(<see cref="PlanGroundShot"/> 没摆下)时是 null——绝不当成 0。</summary>
        internal int? GroundUpBasePitch => _groundUp?.PitchDegrees;

        /// <summary>这一轮地面链下射发射器的基准俯仰;没有时是 null。</summary>
        internal int? GroundDownBasePitch => _groundDown?.PitchDegrees;

        /// <summary>这一击空中攻击的跳射发射器的基准俯仰;没有方案时是 null。</summary>
        internal int? JumpBasePitch => _airTemplate?.PitchDegrees;

        /// <summary>主角是不是女性枪手(出生点表按性别分行)。</summary>
        internal bool AimFemale => _profile != null && _profile.Job == JobCombatProfile.FemaleGunnerJob;

        /// <summary>
        /// 建一份新的目标表:清空 <paramref name="into"/>,再按会话怪物表的顺序把每只怪物映射成一个候选目标(<see cref="ToAimTarget"/>)。
        /// 主角队号取 <c>IActEntity.Team</c> 的默认规则(主角种类 = 0;接了 .act 就用主角自己的那份,没接就借一份临时的,结果相同)。
        /// </summary>
        internal void FillAimTargets(List<GunnerAimTarget> into)
        {
            into.Clear();
            int heroTeam = AimHeroTeam();
            GameData data = _shotData;
            for (int i = 0; i < _monsters.Count; i++)
            {
                MonsterActor m = _monsters[i];
                into.Add(ToAimTarget(m, data?.GetMonster(m.Code), heroTeam));
            }
        }

        private int AimHeroTeam()
        {
            IActEntity hero = _heroEntity;
            if (hero == null)
            {
                if (_aimHeroFallback == null)
                {
                    _aimHeroFallback = new HeroActEntity(_room.Hero, null);
                }
                hero = _aimHeroFallback;
            }
            return hero.Team;
        }

        /// <summary>
        /// 【占位】怪物 → 自动瞄准候选目标的映射——全仓库只有这一个函数读怪物的这些字段(E-539 (7):原版目标记录里半宽 A、半深 B、高度 h 对应哪个字段读不出,
        /// 项目侧只能占位;字段来源变了只改这里)。每个字段的来源:
        /// <list type="bullet">
        /// <item><description><b>Id</b> = <see cref="MonsterActor.Index"/>(会话里按出生与召唤的先后编的下标,不复用,所以唯一且稳定;只透传到结果,算法按列表下标认"同一个目标")。</description></item>
        /// <item><description><b>X、Y、Z</b> = 怪物的世界坐标(Z = 脚底离地高度),各自向下取整 <c>(int)Math.Floor(v)</c>【占位:指挥官定;原版 x87 取整与此可能差 ±1 像素】;
        /// 不先在双精度里做减法再取整(相对出膛点的差在 GunnerAutoAim 里用整数算)。</description></item>
        /// <item><description><b>Height h</b> = <c>HeadHeight() − (int)Math.Floor(Z)</c>【占位】:<see cref="MonsterActor.HeadHeight"/> 是站立动画第 0 帧受击框的顶再加上浮空高度,
        /// 减回去就是受击框的顶(浮空的怪物 h 不含浮空高度:瞄准点 = 脚底 + ⅔h,脚底已经是 Z);读不到受击框时 HeadHeight 退化成 0 + floor(Z),所以 h = 0(退化、不抛)。</description></item>
        /// <item><description><b>HalfWidth A</b> = <c>[width]</c> 第一个数 ÷ 2、<b>HalfDepth B</b> = <c>[width]</c> 第二个数 ÷ 2(整数除法,向零截断)【占位】;
        /// 读不到 .mob 定义(<paramref name="def"/> 为 null)时用 [width] 的缺省 40 与 20。</description></item>
        /// <item><description><b>Hostile</b> = 怪物的队号(<c>IActEntity.Team</c>:怪物种类缺省 100,[SET TEAM] 覆盖)≠ 主角的队号 <paramref name="heroTeam"/>【推】;
        /// 原版可能有的"中立队"等例外在项目里没有对应的队号语义,不做【占位】。</description></item>
        /// <item><description><b>Dead</b> = 没血了,或阶段是 <see cref="MonsterPhase.Dying"/> / <see cref="MonsterPhase.Gone"/>【占位】(与受击框的"打不到"同一概念,见 <see cref="MonsterActor.DamageBoxes"/>)。</description></item>
        /// </list>
        /// </summary>
        /// <param name="m">要映射的怪物。</param>
        /// <param name="def">这只怪物的 .mob 定义(读 [width]);读不到时传 null。</param>
        /// <param name="heroTeam">主角的队号。</param>
        public static GunnerAimTarget ToAimTarget(MonsterActor m, MonsterDef def, int heroTeam)
        {
            if (m == null)
            {
                throw new ArgumentNullException(nameof(m));
            }
            int x = (int)Math.Floor(m.X);
            int y = (int)Math.Floor(m.Y);
            int z = (int)Math.Floor(m.Z);
            int height = m.HeadHeight() - z;
            int width = def != null ? def.Width.Min : AimDefaultWidth;
            int depth = def != null ? def.Width.Max : AimDefaultDepth;
            bool hostile = m.ActSelf.Team != heroTeam;
            bool dead = !m.IsAlive || m.IsGone || m.Phase == MonsterPhase.Dying;
            return new GunnerAimTarget(m.Index, x, y, z, height, width / 2, depth / 2, hostile, dead);
        }
    }
}
