using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 MS-1:命中结算(Strike)里给怪物挂受控状态(冰冻、眩晕)的那一段。
// 两条来源,每一击最多各掷一次:这一击自己带的载荷(HeroStrikeInfo.MonsterStatuses,S33 身体命中在建槽时折进来)与枪手子弹带着的弹药持有物的载荷(S05 的冰冻)。
// 掷骰用独立的一条小随机线(种子由会话种子派生):只有"这一击真的带着载荷"才抽,没有载荷的命中不抽,所以既有的各条随机线(伤害、物理、数字、状态、触发……)的序列与接线之前逐位相同。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        // 装上异常状态数值表(UseStatuses)之后才有;null = 不给怪物挂状态
        private ActiveStatusTable _monsterStatusTable;

        // 怪物侧状态的独立随机线(构造器里按 MonsterStatusSeedOf 建)
        private Random _monsterStatusRandom;

        /// <summary>怪物侧状态随机线的种子:由会话种子派生的一条独立的线(与伤害、物理、数字、状态、触发各条线的派生式都不同)。</summary>
        internal static int MonsterStatusSeedOf(int seed)
        {
            return unchecked(seed * 313 + 109);
        }

        /// <summary>
        /// 怪物侧状态的随机源(换件口,只给同一程序集与测试用:测试换成固定序列或会计数的源;检查命令走公开的 <see cref="MonsterStatusRolls"/> 计数与对怪物直接调 <see cref="MonsterActor.ApplyStatus"/>);缺省是 <see cref="MonsterStatusSeedOf"/> 派生的那一条线。
        /// 只在"这一击带着载荷"时抽,每个槽抽一个 [0, 1) 的数。
        /// </summary>
        internal Random MonsterStatusRandom
        {
            get => _monsterStatusRandom;
            set => _monsterStatusRandom = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>从开始玩起给怪物挂状态掷了几次骰(含没掷中与没有效果的;观察用)。</summary>
        public int MonsterStatusRolls { get; private set; }

        /// <summary>清空这个房间里所有怪物身上的状态(换房间时由宿主调,<see cref="MonsterActor.ClearStatus"/>);没挂过状态的怪物不受影响。</summary>
        public void ClearMonsterStatuses()
        {
            foreach (MonsterActor m in _monsters)
            {
                m.ClearStatus();
            }
        }

        /// <summary>
        /// 一次命中之后的怪物侧状态(<see cref="Strike(TownHero, MonsterActor, Aabb, HeroStrikeInfo, bool, bool, HeroShotOrigin)"/> 在 <c>ApplyHit</c> 之后调):
        /// 先按这一击解除怪物身上的状态(带火属性打碎冰冻、有受击反应叫醒睡着的;与主角身上同序:先解除、再挂新的,所以这一击自己带的冰冻不会被自己打碎);
        /// 这一击把怪物打死了、或没装数值表就到此为止;否则这一击自己的载荷与持有物的载荷各槽依次掷骰、挂上。
        /// </summary>
        private void ApplyMonsterStatuses(MonsterActor monster, HeroStrikeInfo info, HeroShotOrigin origin, bool killed)
        {
            monster.NotifyStatusHit(!info.ReactionNone, info.FireElement);
            if (killed || _monsterStatusTable == null)
            {
                return;
            }
            RollMonsterStatuses(monster, info.MonsterStatuses);
            RollMonsterStatuses(monster, HoldingMonsterStatuses(origin));
        }

        /// <summary>
        /// 每个槽各掷一次、各挂一次(没有槽时一个随机数也不抽)。状态等级不大于 0 的槽(与空槽)直接跳过——不抽随机数、不计 <see cref="MonsterStatusRolls"/>:
        /// 原版的受击入口对这样的槽先返回,到不了掷骰(N-14,与 <see cref="MonsterActor.ApplyStatus"/> 里的 Ignored 同一条规则)。
        /// </summary>
        private void RollMonsterStatuses(MonsterActor monster, IReadOnlyList<ActiveStatusEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                ActiveStatusEntry entry = entries[i];
                if (entry == null || entry.Level <= 0)
                {
                    continue;
                }
                MonsterStatusRolls++;
                monster.ApplyStatus(entry, _monsterStatusTable, _monsterStatusRandom.NextDouble());
            }
        }

        /// <summary>
        /// 这一发子弹带来的持有物载荷(S05 的冰冻):子弹的出身记着它扣弹药的那个持有物,它必须就是会话此刻身上的那一个、并且仍在生效
        /// (与 <see cref="ShotContextOf"/> 的"持有物参与了这一击"同一个判据:换成了新的弹药制增益、持有物被摘掉、已经失效都不算;
        /// 弹药打光后的淡出窗口里仍是同一个对象、仍在生效,所以在飞的子弹照样算)。别的来源(近战、被动对象、没扣到弹药的子弹)的出身没有持有物,没有载荷。
        /// </summary>
        private ActiveStatusEntry[] HoldingMonsterStatuses(HeroShotOrigin origin)
        {
            GunnerHolding holding = origin.Holding;
            if (holding == null || !ReferenceEquals(_buffs.Holding, holding) || !holding.Active)
            {
                return Array.Empty<ActiveStatusEntry>();
            }
            return MonsterStatusRules.FromHolding(holding);
        }
    }
}
