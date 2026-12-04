using System;
using System.Collections.Generic;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>
    /// 宿主取走房间会话攒下的开枪日志(神枪手线 G-2b)。
    /// <para>
    /// 联网枪手(<c>-dnfjobcombat</c> 开着时的神枪手、女神枪手)在副本里开出的子弹(空中序列 G-2b、地面开枪链 M3a),每颗消失时由房间会话记一行脱敏日志
    /// (<see cref="RoomCombatSession.GunShotLogLine"/>:<c>DNF_ONLINE stage=dungeon event=gunshot job=&lt;n&gt; gun=&lt;n&gt; hit=&lt;0|1&gt; air=&lt;0|1&gt;</c>,只有整数与枚举词;<c>air=0</c> 是地面开枪链的子弹),
    /// 攒在会话里等宿主取(<see cref="RoomCombatSession.DrainGunShotLog"/>,取一次清一次)。宿主每一步调一次 <see cref="Pump"/>,
    /// 把"当前房间会话"攒下的行按先后各交给 sink(Unity 里是 <c>Debug.Log</c>,见 <c>TownDemo.GunShot.cs</c>)。
    /// </para>
    /// <para>
    /// 没有房间会话、会话里没有日志都是什么也不做(返回 0);sink 抛异常不影响这一帧(那一行丢掉,后面的行照常交)——日志出不去不该碍着战斗。
    /// 会话由 <c>fight</c> 每次现取。换了房间(新的会话)或离开了战斗(取到 null)时,上一次取过的那个旧会话里这一步攒下、还没人取的行补取一次,
    /// 再认新会话——宿主在同一帧里先推进房间、后切阶段,不补的话切换那一帧开出的枪的日志就丢了。
    /// 本类不碰任何 Unity 类型,所以能在命令行下测;Unity 一侧只负责给出当前会话与 sink。
    /// </para>
    /// </summary>
    public sealed class GunShotLogPump
    {
        private readonly Func<RoomCombatSession> _fight;
        private readonly Action<string> _sink;
        private readonly List<string> _lines = new List<string>();
        private RoomCombatSession _last;   // 上一次取过的会话:换会话时补取它

        /// <param name="fight">取当前房间战斗会话(没有就返回 null);每次 <see cref="Pump"/> 现调一次。</param>
        /// <param name="sink">一行日志交到哪(逐行调用,按开枪日志产生的先后)。</param>
        public GunShotLogPump(Func<RoomCombatSession> fight, Action<string> sink)
        {
            _fight = fight ?? throw new ArgumentNullException(nameof(fight));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>取一次:返回这次交给 sink 的行数(sink 抛了异常的那几行不算)。</summary>
        public int Pump()
        {
            RoomCombatSession now = _fight();
            int delivered = 0;
            if (_last != null && !ReferenceEquals(_last, now))
            {
                delivered += Deliver(_last);
            }
            _last = now;
            if (now != null)
            {
                delivered += Deliver(now);
            }
            return delivered;
        }

        private int Deliver(RoomCombatSession room)
        {
            _lines.Clear();
            room.DrainGunShotLog(_lines);
            int delivered = 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                try
                {
                    _sink(_lines[i]);
                    delivered++;
                }
                catch (Exception)
                {
                    // 日志出不去不碍事:这一行丢掉,后面的照常交
                }
            }
            _lines.Clear();
            return delivered;
        }
    }
}
