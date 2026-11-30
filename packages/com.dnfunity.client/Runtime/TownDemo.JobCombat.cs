using Dnf.Play;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// <see cref="TownDemo"/> 的"按职业档案战斗"一侧(G-1,神枪手线第 0+1 步):命令行开关 <c>-dnfjobcombat</c>(默认关)与它的宿主接线。
    /// 开关开着、而且联网主角的真实职业是枪手系(2 或 5)时,联网副本房间按这个职业的角色脚本、基础形象与近战普攻造
    /// (<see cref="OnlineDungeonRoomBuilder.Build"/> 的 <c>combatJob</c> 参数),不再显示"战斗暂按鬼剑士";其余一律与以前一字不变
    /// (鬼剑士外观与战斗、非枪手系职业仍提示"战斗暂按鬼剑士")。
    /// 这里只拿职业号(基本类型):档案对象不出 Play 层(宿主程序集不引用 Dnf.Game)。
    /// 注意:近战普攻的手感参数(攻击最后一帧的放行时长等)是占位、没有原版基线;这一步没有子弹与射击、没有真实成长、没有枪手技能。
    /// <c>-dnfnetdungeon</c>(另一条联网进副本的调试路径)没有联网角色档案、职业恒为 0,开关在那里不起作用,所以那条路径没有改。
    /// </summary>
    public sealed partial class TownDemo
    {
        private bool _jobCombat;                 // -dnfjobcombat:联网枪手系主角进副本按自己职业的档案战斗(默认关)
        private bool _onlineJobCombatOn;         // 这一局联网副本确实按职业档案造出来了(决定要不要画"战斗暂按鬼剑士"提示)

        /// <summary>
        /// 这一局按哪个职业的档案战斗:开关开着且联网主角的真实职业是枪手系返回职业号,否则 <see cref="JobCombatGate.None"/>(原样走鬼剑士路径)。
        /// 职业优先取等级进度里记的联网职业(<see cref="HeroProgress.OnlineJob"/>);带 -dnfnoexp 或 -dnfnodamage 时没有等级进度,取联网档案里的职业
        /// (两处是同一个来源);离线、没进联网城镇时职业恒为 0,开关在那里不起作用。
        /// </summary>
        private int JobCombatForRun()
        {
            if (!_jobCombat)
            {
                return JobCombatGate.None;
            }
            HeroProgress progress = HeroProgressForRun();
            int job = progress != null ? progress.OnlineJob : (_onlineTown?.Profile?.Job ?? 0);
            return JobCombatGate.Select(_jobCombat, job);
        }

        /// <summary>
        /// 造完联网副本房间之后调:这一局确实按职业档案造出来了(起始房间的会话带着这个职业号)就写一行 <c>jobcombat profile=on</c> 日志、返回 true
        /// (调用方据此不再画"战斗暂按鬼剑士");没要求按档案(<paramref name="combatJob"/> 是 <see cref="JobCombatGate.None"/>)、造房间失败、
        /// 或读不出这个职业的基础外观退回了老路径返回 false(退回时 <see cref="OnlineDungeonRoomBuilder"/> 已经写过 <c>profile=off</c> 那一行)。
        /// </summary>
        private bool NoteOnlineJobCombat(OnlineDungeonRoomBuildResult result, int combatJob)
        {
            if (combatJob == JobCombatGate.None || result == null || !result.Succeeded)
            {
                return false;
            }
            RoomCombatSession room = result.Run?.Room;
            if (room == null || room.CombatJob != combatJob)
            {
                return false;
            }
            Debug.Log(JobCombatGate.DungeonLogLine(combatJob, true));
            return true;
        }
    }
}
