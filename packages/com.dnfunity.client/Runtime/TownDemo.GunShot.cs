using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// <see cref="TownDemo"/> 的"开枪日志"一侧(G-2b、M3a,神枪手线):联网枪手系主角(<c>-dnfjobcombat</c> 开着、<see cref="_onlineJobCombatOn"/> 为真)在副本里
    /// 开出的子弹(空中序列与地面开枪链),房间会话每颗消失时记一行脱敏日志(<c>DNF_ONLINE stage=dungeon event=gunshot job=&lt;n&gt; gun=&lt;n&gt; hit=&lt;0|1&gt; air=&lt;0|1&gt;</c>,只有整数与枚举词;<c>air=0</c> 是地面开枪链的子弹),
    /// 宿主每一步取走、打进 Unity 的日志(取的逻辑在不碰引擎类型的 <see cref="GunShotLogPump"/> 里,命令行测试覆盖;这里只给它当前会话与 <c>Debug.Log</c>)。
    /// 没开 <c>-dnfjobcombat</c>、主角不是枪手系、或不在联网副本里时一步都不取,与以前一字不变(离线演示与鬼剑士不受影响)。
    /// V2a:泵同时开着"枪口火光计数行"(<c>DNF_ONLINE stage=dungeon event=muzzle flashes=&lt;n&gt; extras=&lt;n&gt; missing=&lt;n&gt;</c>,累计整数,三个数有变化才打一行;没有火光的局一行也没有)。
    /// </summary>
    public sealed partial class TownDemo
    {
        private GunShotLogPump _gunShotPump;

        /// <summary>每一步调一次(<c>StepFlow</c> 里在房间事件通报之后):这一局联网副本按职业档案造出来了,就把当前房间会话攒下的开枪日志取走打出去。</summary>
        private void PumpGunShotLog()
        {
            if (!_onlineJobCombatOn)
            {
                return;
            }
            if (_gunShotPump == null)
            {
                _gunShotPump = new GunShotLogPump(FightSession, line => Debug.Log(line), muzzleCounts: true);
            }
            _gunShotPump.Pump();
        }
    }
}
