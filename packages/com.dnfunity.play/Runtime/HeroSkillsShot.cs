using System;
using System.Collections.Generic;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

// 神枪手线 M5c-1(单发特殊射击):技能槽上的射击规格与折好的伤害数,技能簿的建槽、别名接线与放法(主角的地面开枪链从挥击 2 的第 2 帧起手,TownHero.BeginSpecialShot)。
// 与 HeroSkillsThrow.cs 同款的 partial:没有配方,槽上只有规格(Shot)与建槽时折好的两个伤害数;放出来之后的链、放行与换伤害由主角与会话接着做。
namespace Dnf.Play
{
    public sealed partial class HeroSkillSlot
    {
        /// <summary>单发特殊射击类技能的规格(第五类作用域登记,<see cref="SkillRecipes.FindShot"/>);不是这类技能为 null。这类技能没有配方、没有对象,伤害全在那一发终结弹上。</summary>
        public GunnerSpecialShotSpec Shot { get; internal set; }

        /// <summary>终结弹的伤害百分比(建槽时折好:[level info] 当前等级的 <see cref="GunnerSpecialShotSpec.RateColumn"/> 列再乘被动威力倍率,E-181);规格没有伤害列、列无效为 0。</summary>
        public int ShotRatePercent { get; internal set; }

        /// <summary>终结弹的固定伤害(建槽时折好,同 <see cref="ShotRatePercent"/>,取 <see cref="GunnerSpecialShotSpec.FixedColumn"/> 列)。</summary>
        public int ShotFixed { get; internal set; }

        /// <summary>
        /// 别名技能的魔法值与挥击因子来源槽(规格的 <see cref="GunnerSpecialShotSpec.AliasOfSkillId"/> 指的那一槽,技能簿造好后接线);不是别名、或被别名的技能没有槽时为 null。
        /// </summary>
        public HeroSkillSlot MpSourceSlot { get; internal set; }

        /// <summary>放这个技能真正耗的魔法值:别名取被别名那一槽的 <see cref="ConsumeMp"/>(只扣一次),否则是自己的。</summary>
        public int EffectiveConsumeMp => MpSourceSlot != null ? MpSourceSlot.ConsumeMp : ConsumeMp;
    }

    public sealed partial class HeroSkills
    {
        /// <summary>
        /// 给单发特殊射击类技能建槽:挂上规格;规格有伤害列时,终结弹的伤害百分比与固定值取 [level info] 当前等级的对应列,再各乘被动威力倍率(E-181,与投掷类、配方技能同一套,
        /// <see cref="ScaleLevel"/>:列为 -1 得 0)。没有伤害列的规格不折(两个数保持 0)。
        /// 内部可见(不是私有),只为让测试用合成的被动链接直接驱动这一步(会话里的链接来自脚本世界,合成数据摆不出来)。
        /// </summary>
        internal static void BuildShotSlot(HeroSkillSlot slot, GameData data, CharacterDef chr, SkillDef def, GunnerSpecialShotSpec spec, Func<int, int> skillLevelOf,
            Func<int, SkillDef> resolveSkill, IReadOnlyList<SkillPassivePowerRate.Link> registeredLinks)
        {
            slot.Shot = spec;
            if (!spec.HasDamage)
            {
                return;
            }
            IReadOnlyList<SkillPassivePowerRate.Link> powerLinks = SkillPassivePowerRate.RegisteredLinksForActive(registeredLinks, def.Id);
            Func<int, SkillDef> resolve = resolveSkill ?? (id => data.GetSkill(chr.Job, id));
            Func<int, int> levelOf = skillLevelOf ?? (_ => 0);
            float powerRate = SkillPassivePowerRate.Accumulate(1f, def.Id, 0, levelOf, resolve, powerLinks);
            slot.ShotRatePercent = ScaleLevel(def, slot.Level, spec.RateColumn, powerRate);
            slot.ShotFixed = ScaleLevel(def, slot.Level, spec.FixedColumn, powerRate);
        }

        /// <summary>
        /// 技能簿造好之后给别名技能接线:规格有别名号的槽,<see cref="HeroSkillSlot.MpSourceSlot"/> 指向被别名技能的槽(快捷槽或只靠指令放的槽都找);找不到留 null
        /// (放的时候 <see cref="SkillCastResult.NotBound"/>)。构造函数里两张槽表都装好之后调用。
        /// </summary>
        private void WireShotAliases(IEnumerable<HeroSkillSlot> slots)
        {
            foreach (HeroSkillSlot s in slots)
            {
                if (s.Shot != null && s.Shot.IsAlias)
                {
                    s.MpSourceSlot = SlotOfSkill(s.Shot.AliasOfSkillId);
                }
            }
        }

        /// <summary>
        /// 放一个单发特殊射击技能:挥击因子 = <see cref="GunnerSpecialShotRules.SwingFactor"/>(被别名的槽或自己的 [level info] 因子列当前等级的值;规格没有因子列为 1.0),
        /// 终结弹尾量底数 = 自己的 [static data] 那一项(负数按 0;规格没有底数就用普通尾量),收尾方式取规格;再请主角起特殊链(<see cref="TownHero.BeginSpecialShot"/>)。
        /// 主角腾不出手(不在站立、行走、冲刺,也不在认这个技能的取消闸门的开枪链里;特殊链里一律不认)、没有开枪方案等条件不满足时返回 false,主角什么也不改。
        /// 挥击变速类(<see cref="GunnerSpecialShotSpec.IsChainBoost"/>,S47)不走上面这条:请主角起一轮从挥击 1 起手的普通链(<see cref="TownHero.BeginBoostedShot"/>),
        /// 两次挥击速度的加项 = 自己的 [level info] 当前等级的加项列值(没有技能数据按 0)。
        /// </summary>
        private static bool BeginSpecialShot(HeroSkillSlot slot, TownHero hero, int heldX, int heldY)
        {
            GunnerSpecialShotSpec spec = slot.Shot;
            if (spec.IsChainBoost)
            {
                // 挥击变速(S47):不起特殊链,起一轮从挥击 1 起手的普通链,两次挥击速度加上当前等级的加项列值(没有技能数据按 0:与普通链一样,不抛)
                int add = slot.Def == null ? 0 : slot.Def.GetLevel(slot.Level, spec.SwingAddColumn, false);
                return hero.BeginBoostedShot(slot.SkillId, add, Math.Sign(heldX), Math.Sign(heldY));
            }
            SpecialShotPlan plan = SpecialPlanOf(slot);
            return hero.BeginSpecialShot(plan, Math.Sign(heldX), Math.Sign(heldY));
        }

        /// <summary>
        /// 单发特殊射击(非挥击变速类)放出时给主角的起手方案:技能号取槽自己的(别名也是自己的:放行快照与取消闸门认的是它),
        /// 挥击因子 = <see cref="GunnerSpecialShotRules.SwingFactor"/>(被别名的槽或自己的 [level info] 因子列当前等级的值;规格没有因子列或槽没有技能数据为 1.0),
        /// 终结弹尾量底数 = 自己的 [static data] 那一项(负数按 0;没有技能数据按 0;规格没有底数就是空,用普通尾量),收尾方式取规格。
        /// 内部可见(不是私有),只为让测试用合成的槽与数据直接驱动这一步(会话里的数据来自脚本世界,摆不出每一种列号与缺数据的组合);调用方保证槽上有规格、规格不是挥击变速类。
        /// </summary>
        internal static SpecialShotPlan SpecialPlanOf(HeroSkillSlot slot)
        {
            GunnerSpecialShotSpec spec = slot.Shot;
            HeroSkillSlot factorSlot = slot.MpSourceSlot ?? slot;
            int factorColumn = spec.SwingFactorColumn >= 0 && factorSlot.Def != null ? factorSlot.Def.GetLevel(factorSlot.Level, spec.SwingFactorColumn, false) : 0;
            int? finisherBase = spec.HasFinisherBase ? (int?)Math.Max(0, slot.Def == null ? 0 : slot.Def.GetStatic(spec.FinisherBaseStaticIndex, false)) : null;
            return new SpecialShotPlan(slot.SkillId, GunnerSpecialShotRules.SwingFactor(factorColumn), finisherBase, spec.EndsStanding);
        }
    }
}
