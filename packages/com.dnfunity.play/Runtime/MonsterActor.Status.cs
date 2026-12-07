using System;
using System.Collections.Generic;
using Dnf.Game;

namespace Dnf.Play
{
    /// <summary>
    /// 怪物身上的受控状态(冰冻、眩晕;神枪手线 MS-1,E-136 的怪物侧第一版)。
    /// <para>
    /// 模型(与主角身上的 <see cref="RoomCombatSession.HeroStatus"/> 同一个 <see cref="ActiveStatusSet"/>,规则不另写):
    /// 状态集合第一次被挂上才建(惰性),没被挂过状态的怪物 <see cref="Status"/> 恒为 null,<see cref="MonsterActor.Update"/> 里只多一次空判断,行为与接线之前逐位相同。
    /// 状态的时钟按墙钟走(每一小步整段推进),与怪物自己的时钟分开:受控期间怪物自己的时钟停——不走路、不选新招、不推进出招程序、不做新的 AI 决策、动画停在原处
    /// (与命中停顿 <see cref="MonsterActor.PauseMs"/> 同一种"定住",两者同时存在就都停、各自按自己的到期时刻恢复,重叠的那一段只定住一次);
    /// 到期那一小步里剩下的时间照常推进,进度一点不丢。受控的怪物仍然挨得到打(<see cref="MonsterActor.ApplyHit(int, bool, double, bool)"/> 不看它);
    /// 召唤物的存活倒计时、属性附加物的时限、受击硬直的秒表都按墙钟,不受控制(与命中停顿同一约定,推断)。
    /// "受控期间怪物自己的时钟整段停"是对原版机制的近似(N-14:原版是对怪物发"受控"的状态请求,怪物的行为状态切到受控态,出招途中被控是打断,见下一段);
    /// 受控态里的表现(受击姿势、着色、特效)与眩晕等受击、倒地结束这里都没有做,登记在 gunner-check status 的占位清单里。
    /// 冰冻被带火属性的一击打碎、眩晕不被普通命中解除(<see cref="NotifyStatusHit"/>);死亡、消失(<see cref="MonsterPhase.Gone"/>)与换房间时清空。
    /// 怪物不"摇脱"(没有方向键可按,<see cref="ActiveStatusSet.Shake"/> 不调用),也没有受击抖动。
    /// </para>
    /// <para>
    /// 出招途中被控住的怪物这一招被打断(MS-1-F2 R4,N-14 的静态读码):受控的第一步里 <see cref="MonsterActor.Update"/> 把阶段从出招换成站立(与受击打断出招走同一条路径,自定义动作同样被打断),
    /// 不算出完招(不进冷却、不跑脚本的收尾、不加出招次数);受控期间停在站立的起点,到期之后的第一步在站立里重新决定,新的一招从阶段计时 0 起、出招次数加 1。
    /// 受控时已在受击硬直里的怪物不变(硬直的秒表按墙钟);受控时不在出招的怪物(站着、走路)仍然只是被定住,到期接着走。
    /// 只有真的挂上了受控状态才打断:掷骰没中(<see cref="ActiveStatusApply.Missed"/>)、被抗性挡下或等级为 0 的槽什么也不改变,怪物接着出招。
    /// </para>
    /// </summary>
    public sealed partial class MonsterActor
    {
        // 惰性:第一次被挂上状态才建;null 表示没挂过
        private ActiveStatusSet _status;

        // 对 17 种异常状态的抗性百分数(下标见 MonsterDef.StatusResistanceTags);null = 全 0(没装过)
        private int[] _statusResistance;

        /// <summary>
        /// 装上这只怪物对 17 种异常状态的抗性百分数(<see cref="MonsterDef.StatusResistanceTags"/> 的顺序;100 免疫、大于 100 更强、小于 0 易感):
        /// null 或空表是全 0;不足 17 项的缺的项按 0;多出来的项忽略。拷贝一份,之后改传入的表不影响怪物。出生时由 <see cref="RoomMonsterBuilder.Build"/> 从
        /// 怪物数值(<see cref="MonsterStats.StatusResistance"/>)装进来,不装就是没有抗性。
        /// </summary>
        public void SetStatusResistance(IReadOnlyList<int> percents)
        {
            if (percents == null || percents.Count == 0)
            {
                _statusResistance = null;
                return;
            }
            var copy = new int[MonsterDifficultyTable.StatusCount];
            int n = Math.Min(percents.Count, copy.Length);
            for (int i = 0; i < n; i++)
            {
                copy[i] = percents[i];
            }
            _statusResistance = copy;
        }

        /// <summary>第 <paramref name="index"/> 项异常状态抗性(百分数);没装过或下标越界是 0。</summary>
        public int StatusResistance(int index)
        {
            return _statusResistance != null && index >= 0 && index < _statusResistance.Length ? _statusResistance[index] : 0;
        }

        /// <summary>
        /// 怪物身上的异常状态集合;没被挂上过任何状态的怪物是 null(惰性创建)。状态的施加走 <see cref="ApplyStatus"/>,
        /// 外面可以读它的内容(<see cref="ActiveStatusSet.Active"/>、<see cref="ActiveStatusSet.AppliedCount"/> 等),不要直接往里 <see cref="ActiveStatusSet.Apply"/>
        /// (怪物的持续时间要在这里按怪物的对象类型折算)。
        /// </summary>
        public ActiveStatusSet Status => _status;

        /// <summary>
        /// 怪物此刻被控制住(冰冻、眩晕……:<see cref="ActiveStatusRules.LocksControl"/> 的种类)。已死(血量归零)或已消失的怪物不算受控。
        /// </summary>
        public bool ControlLocked => ControlKind != ActiveStatusKind.None;

        /// <summary>
        /// 此刻让怪物失去控制的状态里剩得最久的那个的种类(同样久取先挂上的);没有受控(含已死、已消失)是 <see cref="ActiveStatusKind.None"/>。
        /// 供画面按种类换着色或特效用。
        /// </summary>
        public ActiveStatusKind ControlKind
        {
            get
            {
                if (_status == null || !IsAlive || Phase == MonsterPhase.Gone)
                {
                    return ActiveStatusKind.None;
                }
                ActiveStatusKind best = ActiveStatusKind.None;
                double bestMs = 0.0;
                foreach (ActiveStatusInstance s in _status.Active)
                {
                    if (ActiveStatusRules.LocksControl(s.Kind) && s.RemainingMs > bestMs)
                    {
                        best = s.Kind;
                        bestMs = s.RemainingMs;
                    }
                }
                return best;
            }
        }

        /// <summary>受控还要持续多少毫秒(<see cref="ControlKind"/> 那个状态剩下的);没有受控是 0。</summary>
        public double ControlRemainingMs => ControlLocked ? _status.LockRemainingMs : 0.0;

        /// <summary>
        /// 给怪物挂一个状态:<paramref name="roll"/> 是调用方掷的 [0, 1) 随机数(几率在 <see cref="ActiveStatusSet.Apply"/> 里与它比),
        /// <paramref name="table"/> 是异常状态数值表(第一次挂上时建集合用)。返回 <see cref="ActiveStatusApply"/> 的四种结果(没中 Missed、新挂上 Applied、
        /// 刷新成更久的 Refreshed、已有的不比新的短 Kept)加"没有效果" Ignored。
        /// <para>
        /// 受害者等级取怪物自己的 <see cref="Level"/>(状态等级与它之差修正几率与时长,<see cref="ActiveStatusSet.Apply"/> 的既有规则);
        /// 持续时间:槽里写了(&gt; 0)的毫秒数原样用(不折半;N-14 读码已证:受击链上没有"怪物减半",槽毫秒经攻击者加成与等级差修正就是最终持续);
        /// 没写(0 或负)就按数值表,并按怪物的对象类型折半(<see cref="ActiveStatusFormulas.DurationMs"/> 的 <see cref="ActiveStatusFormulas.MonsterObjectType"/> 那一支;
        /// "槽为 0 取表默认并折半"没有客户端依据【推】,沿用 MS-1 的写法,当前内容的槽持续都不为 0、走不到);
        /// 算出来不是正数就 Ignored。已死或已消失的怪物、表为 null、槽为 null 一律 Ignored(不建集合)。
        /// 状态等级不大于 0 的槽对怪物不生效(MS-1-F2 R3,N-14:客户端受击入口 0x008184e0 对这样的槽先返回、到不了掷骰),同样 Ignored、不建集合;
        /// 主角一侧的 <see cref="ActiveStatusSet.Apply"/> 不受这条影响。
        /// 抗性(MS-1-F2 R2,N-14):按种类取怪物自己的那一项(<see cref="MonsterStatusRules.ResistanceIndex"/>,没有抗性项的种类按 0),
        /// 传给 <see cref="ActiveStatusSet.Apply"/> 在等级差修正之后、掷骰之前折进非必中的几率;必中(1000)不折。没有"首领是否抵抗"的开关——
        /// 首领与普通怪物走同一条路,差别只在 .mob 里各自写的抗性数。
        /// </para>
        /// </summary>
        public ActiveStatusApply ApplyStatus(ActiveStatusEntry entry, ActiveStatusTable table, double roll)
        {
            if (entry == null || table == null || !IsAlive || Phase == MonsterPhase.Gone)
            {
                return ActiveStatusApply.Ignored;
            }
            if (entry.Level <= 0)
            {
                // 状态等级不大于 0 的槽对怪物不生效(N-14:客户端受击入口 0x008184e0 先返回,不掷骰;英雄侧的 ActiveStatusSet.Apply 仍照常挂,不在这里管)
                return ActiveStatusApply.Ignored;
            }
            int duration = entry.Duration > 0
                ? entry.Duration
                : ActiveStatusFormulas.DurationMs(table, (int)entry.Kind, Math.Max(1, entry.Level), ActiveStatusFormulas.MonsterObjectType, 1);
            if (duration <= 0)
            {
                return ActiveStatusApply.Ignored;
            }
            ActiveStatusEntry effective = duration == entry.Duration
                ? entry
                : ActiveStatusEntry.Create(entry.Kind, entry.Probability, entry.Level, duration, entry.Extra);
            if (_status == null)
            {
                _status = new ActiveStatusSet(table);
            }
            int resistanceIndex = MonsterStatusRules.ResistanceIndex(entry.Kind);
            float resistance = resistanceIndex < 0 ? 0f : StatusResistance(resistanceIndex);
            return _status.Apply(effective, Level, roll, resistance);
        }

        /// <summary>
        /// 怪物挨了一击(命中结算在 <see cref="MonsterActor.ApplyHit(int, bool, double, bool)"/> 之后调):带火属性的一击打碎身上的冰冻、有受击反应的一击叫醒睡着的
        /// (<see cref="ActiveStatusSet.NotifyHit"/>);眩晕不会被命中解除。没有状态集合时什么也不做。
        /// </summary>
        public void NotifyStatusHit(bool hasReaction, bool fire)
        {
            _status?.NotifyHit(hasReaction, fire);
        }

        /// <summary>清掉身上所有状态(死亡、消失、换房间);没有状态集合时什么也不做。</summary>
        public void ClearStatus()
        {
            _status?.Clear();
        }

        /// <summary>
        /// 状态时钟往前走 <paramref name="deltaMs"/> 毫秒(墙钟,整段),返回这一小步的开头起怪物还被控制住的毫秒数(取步初的剩余时间,不超过这一步):
        /// 调用方(<see cref="MonsterActor.Update"/>)把这段时间从怪物自己的时钟里扣掉。已死的怪物先清空状态、返回 0(死亡动画照常走)。
        /// </summary>
        private double StepStatus(double deltaMs)
        {
            if (!IsAlive)
            {
                _status.Clear();
                return 0.0;
            }
            double locked = Math.Min(_status.LockRemainingMs, deltaMs);
            _status.Advance(deltaMs, null);
            return locked;
        }
    }
}
