using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <para>
    /// <b>枪口火光计数行(V2a,缺省关)</b>:构造时 <c>muzzleCounts</c> 给 true,泵每一步还会看会话的三个累计数
    /// (<see cref="RoomCombatSession.MuzzleFlashesPlaced"/> 放出的火光、<see cref="RoomCombatSession.MuzzleExtrasPlaced"/> 放出的附加特效、<see cref="RoomCombatSession.MuzzleEffectsMissing"/> 应放而没放出的),
    /// <b>三个数里有任何一个和上一次打出去的不同</b>才打一行 <see cref="MuzzleLogLine"/>(<c>DNF_ONLINE stage=dungeon event=muzzle flashes=&lt;n&gt; extras=&lt;n&gt; missing=&lt;n&gt;</c>,只有整数,没有路径、编号):
    /// 没变化不打、起点是 0 0 0(没开过枪的局一行也不打)、一步里变了几次也只打一行(最新的累计值)。同一步里先交开枪日志、后交这一行。
    /// 数是<b>泵的整个生命期里的累计</b>(不是单个会话的):换了房间(新会话)或离开战斗时,旧会话最后的三个数并进"已退役"的总和,新会话的数加在这个总和上,所以数只增不减;
    /// 一个被换掉的会话不会再回来(与开枪日志的补取同一个假设)。缺省关是因为没有火光动画的世界里每一枪都会记一笔 missing,会多出一行日志;只有宿主明确要这一行时才开。
    /// </para>
    /// </summary>
    public sealed class GunShotLogPump
    {
        private readonly Func<RoomCombatSession> _fight;
        private readonly Action<string> _sink;
        private readonly bool _muzzleCounts;
        private readonly List<string> _lines = new List<string>();
        private RoomCombatSession _last;   // 上一次取过的会话:换会话时补取它

        // 枪口火光计数(V2a;只在 muzzleCounts 开着时用):已退役会话(被换掉、或离开战斗时取到 null)最后的累计数之和,与上一次打出去的累计数
        private long _carriedFlashes;
        private long _carriedExtras;
        private long _carriedMissing;
        private long _shownFlashes;
        private long _shownExtras;
        private long _shownMissing;

        /// <param name="fight">取当前房间战斗会话(没有就返回 null);每次 <see cref="Pump"/> 现调一次。</param>
        /// <param name="sink">一行日志交到哪(逐行调用,按开枪日志产生的先后)。</param>
        /// <param name="muzzleCounts">是否在三个枪口火光累计数变了时多打一行 <see cref="MuzzleLogLine"/>(缺省关,不开时一字不变)。</param>
        public GunShotLogPump(Func<RoomCombatSession> fight, Action<string> sink, bool muzzleCounts = false)
        {
            _fight = fight ?? throw new ArgumentNullException(nameof(fight));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _muzzleCounts = muzzleCounts;
        }

        /// <summary>
        /// 枪口火光计数行(V2a):<c>DNF_ONLINE stage=dungeon event=muzzle flashes=&lt;n&gt; extras=&lt;n&gt; missing=&lt;n&gt;</c>,三个都是累计整数(放出的火光、放出的附加特效、应放而没放出的)。
        /// </summary>
        public static string MuzzleLogLine(long flashes, long extras, long missing)
        {
            return "DNF_ONLINE stage=dungeon event=muzzle flashes=" + flashes.ToString(CultureInfo.InvariantCulture)
                + " extras=" + extras.ToString(CultureInfo.InvariantCulture)
                + " missing=" + missing.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>取一次:返回这次交给 sink 的行数(开枪日志行与枪口火光计数行都算;sink 抛了异常的那几行不算)。</summary>
        public int Pump()
        {
            RoomCombatSession now = _fight();
            int delivered = 0;
            if (_last != null && !ReferenceEquals(_last, now))
            {
                delivered += Deliver(_last);
                RetireMuzzleCounts(_last);
            }
            _last = now;
            if (now != null)
            {
                delivered += Deliver(now);
            }
            if (_muzzleCounts)
            {
                delivered += DeliverMuzzleCounts(now);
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

        /// <summary>旧会话退役(被换掉或离开战斗):它最后的三个累计数并进已退役的总和,之后的累计数 = 总和 + 新会话自己的数。</summary>
        private void RetireMuzzleCounts(RoomCombatSession old)
        {
            if (!_muzzleCounts)
            {
                return;
            }
            _carriedFlashes += old.MuzzleFlashesPlaced;
            _carriedExtras += old.MuzzleExtrasPlaced;
            _carriedMissing += old.MuzzleEffectsMissing;
        }

        /// <summary>三个累计数(已退役的总和 + 当前会话的数)和上一次打出去的有任何一个不同才打一行;sink 抛了异常也记作已打(不重打,下一次变化带着最新的累计值)。</summary>
        private int DeliverMuzzleCounts(RoomCombatSession now)
        {
            long flashes = _carriedFlashes + (now != null ? now.MuzzleFlashesPlaced : 0L);
            long extras = _carriedExtras + (now != null ? now.MuzzleExtrasPlaced : 0L);
            long missing = _carriedMissing + (now != null ? now.MuzzleEffectsMissing : 0L);
            if (flashes == _shownFlashes && extras == _shownExtras && missing == _shownMissing)
            {
                return 0;
            }
            _shownFlashes = flashes;
            _shownExtras = extras;
            _shownMissing = missing;
            try
            {
                _sink(MuzzleLogLine(flashes, extras, missing));
                return 1;
            }
            catch (Exception)
            {
                return 0;       // 日志出不去不碍事
            }
        }
    }
}
