using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;

// 神枪手线 M4(增益九条)在房间会话里的几处挂接:增益收尾时记下属性项、投掷类(0x0d)阶段 1 进来时装载持有物、"主角打出一发"的耗弹入口、
// 带射击上下文的公式伤害。M4W 起射击链接上了这些入口(只在枪手会话里):空中序列与地面链各一个放行点,每放进一颗子弹就扣一发持有物的弹药、把子弹的"出身"
// (HeroShotOrigin:跳射与否、枪种、技能号、扣的是哪个持有物)记在子弹上;命中结算(Strike,含近战与被动对象)按出身折成 GunnerShotContext 走带上下文的公式伤害。
// 非枪手的会话(鬼剑士、离线演示、没有职业档案、没开职业战斗)一字不差地走老的重载。
// 不做:元素变体的子弹资源名与图标刷新、冰冻的实际施加、爆炸次数、机器人、浮空力、命中率的消费者、S25 的白名单内容、声音(见 M4 报告第 9.2 节)。
// M4X 补上了两件:"跳跃射击发射数上限"这一个消费者(S21 的五列,空中开枪序列开始时由 PlanAirShot 读,见 RoomCombat.HeroShot.cs 与 GunnerBuffRules.JumpShotCapBonus),
// 与副本里的增益图标栏(宿主界面第一版,只在枪手会话里画:BuffBarEntries / AddBuffBar,数据 BuffBarModel,画法 HudArt.BuildBuffBar;版式是本工程自己的设计,没有与原版界面对照过)。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        private ThrowRun _holdingLoadedRun;

        /// <summary>主角打出一发时从持有物里扣掉的弹药总数(<see cref="HeroFiredOneShot"/>)。</summary>
        public int HoldingShotsConsumed { get; private set; }

        /// <summary>
        /// 枪手的子弹命中时,持有物真的参与了这一击计算的次数(子弹带着的持有物就是会话此刻的那一个、且仍在生效,见 <see cref="ShotContextOf"/>)。
        /// 只是观察用的计数:不进日志、不影响任何结算。
        /// </summary>
        public int HoldingShotHits { get; private set; }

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
        /// 射击链的两个放行点(空中序列、地面链)在子弹放进场之后各调一次(<see cref="StampShotOrigin"/>),一颗子弹扣一发;子弹满了没放进去的那一枪不扣。
        /// 返回值不直接填进 <see cref="GunnerShotContext.UsesHolding"/>:命中时由子弹带着的持有物引用与会话此刻的持有物比对之后再填(<see cref="ShotContextOf"/>)。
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

        /// <summary>基础攻击(普攻)放出来的子弹的技能号。</summary>
        private const int BasicAttackSkillId = 0;

        /// <summary>
        /// 一颗子弹放进场之后(<see cref="AddHeroShot"/> 返回 true 的那一支,两个放行点各调一次)的出身登记:先 <see cref="HeroFiredOneShot"/> 扣这一发的弹药,
        /// 再把"是不是跳射、枪种、技能号(现在所有子弹都是普攻放的,0)、扣的是哪个持有物(没扣是 null)"写到子弹的 <see cref="HeroProjectile.Origin"/> 上。
        /// 不抽随机数、不放声音、不创建火光、不碰开火后回调,也不改子弹的飞行、寿命、散布与角度。
        /// </summary>
        private void StampShotOrigin(HeroProjectile shot, bool jumpShot, int gunKind)
        {
            GunnerHolding holding = _buffs.Holding;
            bool consumed = HeroFiredOneShot();
            shot.Origin = new HeroShotOrigin(jumpShot, gunKind, BasicAttackSkillId, consumed ? holding : null);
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

        // ---- M4W:命中结算(Strike)里按子弹的出身折射击上下文、选公式伤害的重载

        /// <summary>枪手会话:职业档案是枪手的会话(与装配开枪序列同一个判据,<see cref="UseHeroShots"/>)。只有它们的命中结算走带射击上下文的公式伤害。</summary>
        private bool IsGunnerSession => _profile != null && JobCombatProfile.IsGunner(_profile.Job);

        /// <summary>
        /// 命中结算(<see cref="Strike(TownHero, MonsterActor, Aabb, HeroStrikeInfo, bool, bool, HeroShotOrigin)"/>)里算这一击的原版公式伤害:
        /// 枪手会话按子弹的出身折出射击上下文(<see cref="ShotContextOf"/>)、走带上下文的重载(限时增益与持有物的各项输入随之进公式);
        /// 其他会话(鬼剑士、离线演示、没有职业档案、没开职业战斗)原样走不带上下文的重载,数字与随机序列同接线之前逐位相同(含鬼剑士的魔法攻击力增益,E-141)。
        /// 持有物真的参与了这一击的计算(上下文说用持有物、且持有物仍在生效)时记一次 <see cref="HoldingShotHits"/>。种子由调用方给(一次命中抽一个,这里不再抽)。
        /// </summary>
        private int RollHeroStrikeDamage(HeroStrikeInfo info, MonsterActor monster, uint seed, HeroShotOrigin origin, out bool critical)
        {
            if (!IsGunnerSession)
            {
                return RollFormulaDamage(info, monster, seed, out critical);
            }
            GunnerShotContext context = ShotContextOf(origin, monster);
            if (context.UsesHolding && _buffs.Holding.Active)
            {
                HoldingShotHits++;
            }
            return RollFormulaDamage(info, monster, seed, context, out critical);
        }

        /// <summary>
        /// 把"子弹的出身 + 被打的怪物"折成这一击的射击上下文(全会话唯一的一处折法;近战挥击与被动对象传缺省的出身,它们不是跳射、技能号 0、不吃持有物):
        /// 跳射标志与技能号照出身;枪种照出身,没给(缺省的出身)就取身上穿的枪(<see cref="WornGunKind"/>);
        /// <see cref="GunnerShotContext.UsesHolding"/> 要子弹带着持有物、且它就是会话此刻身上的那一个(<see cref="object.ReferenceEquals"/>):
        /// 换成了新的弹药制增益(新对象)、或持有物被摘掉都不再算;淡出窗口里仍是同一个对象,所以在飞的子弹照吃;失效与否由 <see cref="GunnerBuffRules.Evaluate"/> 自己看 <see cref="GunnerHolding.Active"/>;
        /// 目标类型符合与否问 <see cref="GunnerTargetTypeMatches"/>。
        /// </summary>
        internal GunnerShotContext ShotContextOf(HeroShotOrigin origin, MonsterActor monster)
        {
            bool usesHolding = origin.Holding != null && ReferenceEquals(_buffs.Holding, origin.Holding);
            int gunKind = origin.GunKind != GunKinds.Unknown ? origin.GunKind : WornGunKind();
            return new GunnerShotContext(origin.IsJumpShot, gunKind, origin.SkillId, usesHolding, GunnerTargetTypeMatches(monster));
        }

        /// <summary>主角身上穿的枪的种类(枪资料表那一行的 <c>SubType</c>,<see cref="GunKinds"/>);没穿武器、穿的不是枪、没有资料表或表里没有行是 <see cref="GunKinds.Unknown"/>。</summary>
        private int WornGunKind()
        {
            GunInfoRow row = GunRowOf(_shotData?.GunInfo, _room.Hero);
            return row == null ? GunKinds.Unknown : row.SubType;
        }

        /// <summary>
        /// 目标类型判定的换件口(M4W,仅供测试替换整个判定:设成总真或总假来走持有物列 B 的两个分支);null = 用占位判定 <see cref="DefaultTargetTypeMatches"/>。
        /// </summary>
        internal Func<MonsterActor, bool> TargetTypeJudge { get; set; }

        /// <summary>
        /// 【占位】目标是不是持有物列 B 要求的"特定类型"(<see cref="GunnerShotContext.TargetTypeMatches"/>)。全项目只有这一处判目标类型,没有别处另判。
        /// 原因:怪物类型不在伤害结构里(E-535),登记表只记了列 B"要求类型符合"这个事实,<b>哪类怪物算符合</b>的判据(原版怪物类型字段的取值与对应关系)没有读到。
        /// 占位口径:活着的、不是脚本召唤出来的怪物都算符合(含首领);脚本召唤的(没有经验、掉落与战绩的那种,E-134)与已经死了的不算。读到真判据后只换这一个函数(与 <see cref="TargetTypeJudge"/>)。
        /// </summary>
        internal bool GunnerTargetTypeMatches(MonsterActor monster)
        {
            Func<MonsterActor, bool> judge = TargetTypeJudge;
            return judge != null ? judge(monster) : DefaultTargetTypeMatches(monster);
        }

        /// <summary>【占位】<see cref="GunnerTargetTypeMatches"/> 的缺省判定:活着且不是脚本召唤的怪物为真(含首领)。</summary>
        internal static bool DefaultTargetTypeMatches(MonsterActor monster)
        {
            return monster != null && monster.IsAlive && !monster.IsSummoned;
        }

        // ---- M4X:增益图标栏(宿主界面,第一版)

        private static readonly IReadOnlyList<BuffBarEntry> NoBuffBar = Array.Empty<BuffBarEntry>();

        /// <summary>
        /// 增益图标栏此刻的格子(<see cref="BuffBarModel"/>:限时增益加弹药制持有物,图标与匿名号按技能表找)。只有枪手会话(<see cref="IsGunnerSession"/>,联网枪手且开了职业战斗)才有,
        /// 其他会话(鬼剑士、离线演示、没有职业档案、没开职业战斗)恒为空表——它们的画面一个精灵也不多。
        /// </summary>
        public IReadOnlyList<BuffBarEntry> BuffBarEntries()
        {
            return IsGunnerSession ? BuffBarModel.Build(_buffs, Skills) : NoBuffBar;
        }

        /// <summary>画增益图标栏:紧接着底栏(<see cref="AddHud"/> 调,所以只有用原版底栏图的会话才画;退回占位色块血条的会话不画)。空表什么也不加。</summary>
        private void AddBuffBar(List<SceneSprite> into, ref int order)
        {
            _hud.BuildBuffBar(into, ref order, BuffBarEntries());
        }
    }
}
