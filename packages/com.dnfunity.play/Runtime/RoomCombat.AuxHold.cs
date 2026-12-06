using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>保持阶段此刻在哪一档(只读,给检查命令与测试看)。</summary>
    public enum AuxHoldPhase
    {
        /// <summary>没有保持阶段(没打中、已经结束、被打断、或这个技能没有保持规格)。</summary>
        None = 0,

        /// <summary>保持中:技能的结束被推迟,主角停在末帧,等最短保持毫秒到点问交接缝。</summary>
        Holding = 1,

        /// <summary>交接缝返回了 true:接手方接了手,会话不再管(主角仍按着,收尾由接手方负责)。</summary>
        TakenOver = 2,
    }

    // 技能的保持阶段机(神枪手线 M5b-1,S31:枪手状态 0x14 的"抓取 ≥ 200 毫秒"一段,E-595、E-622)。
    //
    // 触发:放着带保持规格(SkillRecipe.Hold)的技能,本次施放里主角本体攻击框第一次打中一个"命中结算后仍存活"的怪物(对象与弹体的命中不算:它们不走 EvaluateFrame)
    // → 记下被跟踪的怪物与会话墙钟,按住主角(TownHero.HoldSkill),进入保持中。同一次施放只触发一次(SwingNumber 闩)。
    // 保持中:技能不因动画播完而结束(主角停在末帧,Motion 仍是技能);攻击键与技能键天然是 Busy(主角还在放技能);不再有新的命中结算(EvaluateFrame 直接返回,沿用这一击的命中名单)。
    // 保持满:会话墙钟 − 起点 ≥ MinHoldMs 的第一步,调交接缝恰好一次(TrackedPresent = 被跟踪的怪物血量仍大于 0)。返回 true → 记为已接手、之后什么也不做;
    //        返回 false → 放下主角(ReleaseSkill:结束技能回站立,不等动画播完)并清账。
    // 打断:保持中主角受击、倒地、腾空或被强制切换(也就是主角不再是"被按住的技能"状态)→ 清账、不调交接缝。
    // 没有命中:不进保持阶段,动画播完就结束(与 S30 一样)。清理幂等:账清了之后再来一步,不再调交接缝、不再改主角。
    //
    // 不走 BeginSkillMotion 的门、不重复扣蓝、不重新走 Cast:保持阶段是同一次施放的内部阶段(原版再进入不再调 trySkill)。
    // 占位(只记账、不做):怪物被按进状态 9;两个受保护字节标志每帧置 0、离开置 1;松开时目标 200 毫秒位置补间与放回受击状态 4;辅助体挂接;动作从第 2 帧重播;连射(状态 0x1a,M5e-1)。
    // TrackedMonsterId 只记账,不改怪物的任何状态与位置。被动附加体(叠层增益)不在这里:它只在离开 0x1a 时才挂(M5e-1),保持满了直接结束的路上本来就没有。
    public sealed partial class RoomCombatSession
    {
        /// <summary>
        /// 保持阶段的交接缝(见 <see cref="IAuxCastHandover"/>):保持满最短时间的那一步调用一次;返回 true 表示接手方接了手(会话不结束技能、不回站立),
        /// 返回 false(或置空,视同 <see cref="AuxCastHandovers.EndDirectly"/>)就结束技能回站立。缺省是 <see cref="AuxCastHandovers.EndDirectly"/>,与原版"无目标或目标无效时直接结束"等价。
        /// </summary>
        public IAuxCastHandover AuxHandover { get; set; } = AuxCastHandovers.EndDirectly;

        /// <summary>保持阶段此刻的相位(没有保持阶段是 <see cref="AuxHoldPhase.None"/>)。</summary>
        public AuxHoldPhase AuxHoldState { get; private set; }

        /// <summary>被跟踪的怪物在房间里的序号(<see cref="MonsterActor.Index"/>);没有保持阶段为 -1。</summary>
        public int AuxHoldMonsterId => _auxHoldMonster == null ? -1 : _auxHoldMonster.Index;

        private MonsterActor _auxHoldMonster;
        private SkillHoldSpec _auxHoldSpec;
        private JobSkillKey _auxHoldMode;
        private double _auxHoldStartMs;

        /// <summary>已经触发过保持阶段的那一击(<see cref="TownHero.SwingNumber"/>):同一次施放只触发一次,换一次施放(新一击)才能再触发。</summary>
        private long _auxHoldLatchSwing = -1;

        /// <summary>
        /// 主角本体攻击框打中了怪物、命中已结算之后(<c>EvaluateFrame</c> 里,<c>Strike</c> 之后)调用:放着带保持规格的技能、这一次施放还没触发过、怪物仍存活,
        /// 就把主角按住(<see cref="TownHero.HoldSkill"/>)并记账,进入保持中。命中已死的怪物、打中的不是技能(普攻)、主角按不住(起手阶段等)都不触发。
        /// </summary>
        private void NoteAuxHoldHit(TownHero hero, MonsterActor monster)
        {
            if (_auxHoldLatchSwing == hero.SwingNumber || !monster.IsAlive)
            {
                return;
            }
            SkillHoldSpec spec = Skills.SlotOfSkill(hero.SkillId)?.Recipe?.Hold;
            if (spec == null || !hero.HoldSkill())
            {
                return;
            }
            _auxHoldLatchSwing = hero.SwingNumber;
            _auxHoldMonster = monster;
            _auxHoldSpec = spec;
            _auxHoldMode = new JobSkillKey(Skills.Job, hero.SkillId);
            _auxHoldStartMs = _actClockMs;
            AuxHoldState = AuxHoldPhase.Holding;
        }

        /// <summary>
        /// 每个小步命中判定之前办一次(<c>ResolveHits</c> 开头):主角不再被按住了(被打断、倒地、腾空、被强制切换)就清账、不调交接缝;
        /// 还在保持中而且满了最短保持毫秒,就调交接缝一次:接手(true)记为已接手,没接手(false)放下主角结束技能并清账。没有保持阶段或已接手时什么也不做。
        /// </summary>
        private void StepAuxHold(TownHero hero)
        {
            if (AuxHoldState == AuxHoldPhase.None)
            {
                return;
            }
            if (!hero.SkillHeld)
            {
                ClearAuxHold();
                return;
            }
            if (AuxHoldState != AuxHoldPhase.Holding)
            {
                return;
            }
            double elapsed = _actClockMs - _auxHoldStartMs;
            if (elapsed < _auxHoldSpec.MinHoldMs)
            {
                return;
            }
            // "仍在场且有效":怪物只有血量归零之后才会消失(MonsterPhase.Gone),所以活着就一定还在场上
            var ctx = new AuxCastHandoverContext(_auxHoldMode, _auxHoldMonster.IsAlive, _auxHoldMonster.Index, (long)elapsed);
            if ((AuxHandover ?? AuxCastHandovers.EndDirectly).TryHandOver(in ctx))
            {
                AuxHoldState = AuxHoldPhase.TakenOver;
                return;
            }
            hero.ReleaseSkill();
            ClearAuxHold();
        }

        private void ClearAuxHold()
        {
            AuxHoldState = AuxHoldPhase.None;
            _auxHoldMonster = null;
            _auxHoldSpec = null;
        }
    }
}
