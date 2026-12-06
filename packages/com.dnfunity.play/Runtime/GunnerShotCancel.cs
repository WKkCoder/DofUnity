// 本项目自己的设计(M5a,神枪手线):射击链(地面普攻 5 步链,M3a)里放技能的"取消"类别与它的判断函数。
// 原版里一批枪手技能能从开枪链(枪手系状态 8)里取消出来、直接放;这批技能分四类放行条件(N-4 第 4.4 节、N-7 第 4.5 节):
// 无条件放行、要"场上有某个对象"才放行、转职相关、要辅助指令。M5a 只接线第一类(无条件);另外三类先只声明枚举与登记形状,
// 项目里没有它们要的判断输入(场上对象的存在判断、转职状态、辅助指令输入),所以登记了也不会放行(<see cref="GunnerShotCancel.Allows"/> 只认无条件)。
// 取消类别随配方登记(SkillRecipes.CrossJob.cs 的 JobRecipeEntry.shotCancel),不做可变的全局登记表;会话在装地面链时把"技能号 → 取消类别 → 放不放行"
// 做成主角上的一个委托(TownHero.ShotCancelGate,RoomCombat.GroundShot.cs 的 UseGroundShot),主角只在放配方技能的入口(TownHero.BeginSkillMotion)问它。
namespace Dnf.Play
{
    /// <summary>
    /// 射击链里放技能的取消类别(随配方登记)。<see cref="None"/> 是缺省:没登记的技能在链里一律放不出(<see cref="SkillCastResult.Busy"/>),与以前一字不差。
    /// 数值固定(不要重排):台账与检查命令按名字引用。
    /// </summary>
    public enum GunnerShotCancelClass
    {
        /// <summary>没有取消能力:射击链里放不出来。</summary>
        None = 0,

        /// <summary>无条件取消:射击链的任何一步里都能放(M5a 接线的唯一一类)。</summary>
        Unconditional = 1,

        /// <summary>要"场上有对应对象"才能取消(只声明,没接线:项目里没有这个判断的输入)。</summary>
        ConditionalOnObject = 2,

        /// <summary>转职相关(只声明,没接线)。</summary>
        ClassChange = 3,

        /// <summary>要辅助指令(只声明,没接线:项目里没有辅助指令输入)。</summary>
        AuxiliaryCommand = 4,

        /// <summary>专用接口(只声明,没接线;例如 M4 的 S05 有自己的放法,不走这里)。</summary>
        Dedicated = 5,
    }

    /// <summary>射击链取消的判断函数(无状态、纯函数;类别随配方登记,这里不存任何登记表)。</summary>
    public static class GunnerShotCancel
    {
        /// <summary>
        /// 这一类别的技能能不能在射击链里放出来:只有 <see cref="GunnerShotCancelClass.Unconditional"/> 放行,其余(含没有定义的数值)一律不放。
        /// </summary>
        public static bool Allows(GunnerShotCancelClass cancel)
        {
            return cancel == GunnerShotCancelClass.Unconditional;
        }
    }
}
