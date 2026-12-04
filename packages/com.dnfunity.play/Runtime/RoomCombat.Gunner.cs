using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M4(增益九条)在房间会话里的几处挂接:增益收尾时记下属性项、投掷类(0x0d)阶段 1 进来时装载持有物、"主角打出一发"的耗弹入口、
// 带射击上下文的公式伤害。本文件不碰射击链:没有任何射击点调这里的入口(接线由 M3b-2 / M5 做)。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        private ThrowRun _holdingLoadedRun;

        /// <summary>主角打出一发时从持有物里扣掉的弹药总数(<see cref="HeroFiredOneShot"/>)。</summary>
        public int HoldingShotsConsumed { get; private set; }

        /// <summary>
        /// 增益挂上之后把这个增益的属性项(主属性与额外属性的属性号、取值方式、生效条件与按当前等级折算的数值)与技能白名单记在增益上,
        /// 供 <see cref="GunnerBuffRules.Evaluate"/> 读。<see cref="HeroBuffs.Total"/> 与既有消费者不看这些。
        /// </summary>
        private void RecordBuffDetail(HeroSkillSlot slot)
        {
            HeroBuff buff = _buffs.Find(slot.SkillId);
            BuffRecipe recipe = slot.Buff;
            if (buff == null || recipe == null)
            {
                return;
            }
            var entries = new List<HeroBuffEntry>();
            foreach (BuffStatEntry entry in recipe.AllStatEntries())
            {
                entries.Add(new HeroBuffEntry(entry.StatType, entry.Mode, entry.Condition, entry.Evaluate(slot.Def, slot.Level)));
            }
            buff.SetDetail(entries, recipe.SkillWhitelist, recipe.PrimaryMode);
        }

        /// <summary>
        /// 弹药制增益(神枪手 A1)的装载:阶段机进入阶段 1 的那一步(客户端:阶段 1 进来时调增益执行体 0x00c02480)按配方的持有物规格从技能数据里取值,
        /// 装进主角身上唯一的持有物槽(<see cref="HeroBuffs.LoadHolding"/>,在场则先摘再装)。阶段 0 里被打断就没有装载。每次施放只装一次。
        /// </summary>
        private void LoadHoldingOnPhaseOne()
        {
            ThrowRun run = _throwRun;
            HeroSkillSlot slot = _throwSlot;
            GunnerHoldingSpec spec = slot?.Throw?.Holding;
            if (run == null || spec == null || run.Phase < 1 || ReferenceEquals(_holdingLoadedRun, run))
            {
                return;
            }
            _holdingLoadedRun = run;
            // 被动加成:被动学到的等级取 HeroSkills.SkillLevelOf(技能簿创建时接上;没接就都当没学,加成为 0),被动的技能数据按槽上的解析函数取
            int passiveLevel = Skills?.SkillLevelOf == null ? 0 : Skills.SkillLevelOf(spec.PassiveSkillId);
            SkillDef passive = passiveLevel >= 1 && slot.PassiveResolveSkill != null ? slot.PassiveResolveSkill(spec.PassiveSkillId) : null;
            _buffs.LoadHolding(GunnerHolding.Create(spec, slot.SkillId, slot.Level, slot.Def, passiveLevel, passive));
        }

        /// <summary>
        /// "主角打出一发":从技能效果持有物里扣 1 发弹药(<see cref="GunnerHolding.Consume"/>),返回这一发有没有用上持有物(没有持有物、已失效或弹药已打光返回 false)。
        /// 这是留给射击链的接口,目前没有任何调用方;调用方把返回值填进 <see cref="GunnerShotContext.UsesHolding"/>。
        /// </summary>
        public bool HeroFiredOneShot()
        {
            GunnerHolding holding = _buffs.Holding;
            if (holding == null || !holding.Consume())
            {
                return false;
            }
            HoldingShotsConsumed++;
            return true;
        }

        /// <summary>
        /// 同 <see cref="RollFormulaDamage(HeroStrikeInfo, MonsterActor, uint, out bool)"/>,另带这一击的射击上下文:增益与持有物给出的各项输入
        /// (<see cref="GunnerBuffRules.Evaluate"/>:攻击力合计、附加攻击力百分点、暴击伤害加成、三个条件百分比)临时覆盖攻击者面板与攻击信息,
        /// 算完在 finally 里还原,所以对会话状态仍然没有副作用(异常时也还原)。没有任何增益与持有物时与不带上下文的重载逐位相同。
        /// 条件(跳跃射击、枪种、技能、目标类型)在上下文里由调用方给,公式不认识它们(E-535)。
        /// </summary>
        public int RollFormulaDamage(HeroStrikeInfo info, MonsterActor monster, uint seed, GunnerShotContext context, out bool critical)
        {
            if (!UsesFormulaDamage)
            {
                throw new InvalidOperationException("没有攻击面板或伤害公式常量");
            }
            if (monster == null)
            {
                throw new ArgumentNullException(nameof(monster));
            }
            monster.SyncDefenseCategoryIds();
            DefenderPanel defender = monster.Defense ?? new DefenderPanel { Level = monster.Level, CategoryIds = monster.GetActCategoryIds() };
            bool bonusHit = HitDamage.BonusHitApplies(defender.Level, monster.LastAttackerId == HeroAttackerId);
            ShotBuffEffects effects = GunnerBuffRules.Evaluate(_buffs, context);
            HitInput input = info.Input.WithConditionalRateAdd(effects.HumanRateAdd, effects.FortRateAdd, effects.MonsterRateAdd);
            bool rolledCritical = false;
            int damage = RollWithPanelOverride(effects,
                panel => HitDamage.Roll(input, panel, defender, bonusHit, _damageConstants, seed, out rolledCritical));
            critical = rolledCritical;
            return damage;
        }

        /// <summary>
        /// 把这一击的增益输入临时覆盖到攻击者面板上(攻击力合计、附加攻击力百分点、暴击伤害加成),调 <paramref name="roll"/> 算伤害,算完在 finally 里还原——
        /// 算的过程抛异常时面板也照样还原。把"真正算伤害的函数"拎成参数,是为了让这条还原路径在测试里可以被一个会抛异常的函数走到。
        /// </summary>
        internal int RollWithPanelOverride(ShotBuffEffects effects, Func<AttackerPanel, int> roll)
        {
            int panelPhysical = _attacker.PhysicalAttack;
            int panelMagical = _attacker.MagicalAttack;
            float panelPhysicalPercent = _attacker.PhysicalPercent;
            float panelMagicalPercent = _attacker.MagicalPercent;
            float panelCriticalAdd = _attacker.CriticalAdd;
            _attacker.PhysicalAttack = effects.PhysicalAttackTotal(panelPhysical);
            _attacker.MagicalAttack = effects.MagicalAttackTotal(panelMagical);
            _attacker.PhysicalPercent = panelPhysicalPercent + effects.PhysicalAdditionalPercent;
            _attacker.MagicalPercent = panelMagicalPercent + effects.MagicalAdditionalPercent;
            _attacker.CriticalAdd = panelCriticalAdd + effects.CriticalAdd;
            try
            {
                return roll(_attacker);
            }
            finally
            {
                _attacker.PhysicalAttack = panelPhysical;
                _attacker.MagicalAttack = panelMagical;
                _attacker.PhysicalPercent = panelPhysicalPercent;
                _attacker.MagicalPercent = panelMagicalPercent;
                _attacker.CriticalAdd = panelCriticalAdd;
            }
        }
    }
}
