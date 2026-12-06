using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 MS-1:怪物侧受控状态(冰冻、眩晕)第一版。
// 数据流:命中(RoomCombatSession.Strike)→ 这一击带的"怪物载荷"(HeroStrikeInfo.MonsterStatuses:S33 身体命中在建槽时折进每一击;
// S05 弹药持有物在子弹命中时折)→ 独立小随机线掷骰 → MonsterActor.ApplyStatus → 逐帧受控的怪物(MonsterActor.Status.cs)→ 到点恢复。
// 这个文件放两样东西:调参/占位开关(MonsterStatusTuning)与把"已落表的 [level info] 列"折成状态槽的纯函数(MonsterStatusRules)。
namespace Dnf.Play
{
    /// <summary>怪物侧受控状态的调参与占位开关(全部是【占位】,每一处读到真规则后只改这里)。</summary>
    public static class MonsterStatusTuning
    {
        /// <summary>
        /// 【占位】首领是否抵抗受控状态(冰冻、眩晕):为 false 时首领与普通怪物同等对待。原版首领对控制类状态的抗性(状态抗性属性、免疫标志)没有读到,
        /// 第一版不给首领任何特殊待遇;读到真规则后只改这一处常量与 <see cref="MonsterActor.ApplyStatus"/> 里唯一用到它的那一行。
        /// </summary>
        public const bool BossesResistControl = false;
    }

    /// <summary>
    /// 把"已落表的 [level info] 列"折成怪物侧的状态槽(<see cref="ActiveStatusEntry"/>)的纯函数,不读游戏数据、不碰会话状态。
    /// 登记仍用 <see cref="UnwiredColumn"/> 记列号与类别词(S05 在持有物规格的列表里、S33 在配方的登记项里),本类认得其中的六个类别词(冰冻三项、眩晕三项),
    /// 这六项从此不再算"未接线占位"(<see cref="IsWired"/>)。
    /// <para>
    /// 量纲读法(全部【占位】,没有原版数据对拍):几率列按百分数读(写 1000 是必中,与 .atk 状态槽同一约定,<see cref="ActiveStatusFormulas.CertainProbability"/>);
    /// 等级列直接当状态等级;持续列按毫秒读。折叠时几率不是正数的状态不产生槽(0 恒不挂上、负数也不当绝对值用,同时不消耗随机数);
    /// 等级与持续为负时按 0(0 的持续取数值表里的默认秒数,与 <see cref="ActiveStatusSet.Apply"/> 同一规则;折出来等级为 0 的槽对怪物不生效——
    /// 怪物一侧的施加与命中结算掷骰都先拒掉它,见 <see cref="MonsterActor.ApplyStatus"/>,MS-1-F2 R3)。
    /// </para>
    /// </summary>
    public static class MonsterStatusRules
    {
        /// <summary>一族状态的三个类别词:种类,以及几率、等级、持续各自的类别词。</summary>
        private readonly struct Family
        {
            public Family(ActiveStatusKind kind, UnwiredCategory chance, UnwiredCategory level, UnwiredCategory duration)
            {
                Kind = kind;
                Chance = chance;
                Level = level;
                Duration = duration;
            }

            public ActiveStatusKind Kind { get; }

            public UnwiredCategory Chance { get; }

            public UnwiredCategory Level { get; }

            public UnwiredCategory Duration { get; }
        }

        private static readonly Family[] Families =
        {
            new Family(ActiveStatusKind.Freeze, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration),
            new Family(ActiveStatusKind.Stun, UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration),
        };

        /// <summary>这个类别词已经有消费者(怪物侧状态):冰冻与眩晕各自的几率、等级、持续共六个;别的类别词仍只落表。</summary>
        public static bool IsWired(UnwiredCategory category)
        {
            foreach (Family f in Families)
            {
                if (category == f.Chance || category == f.Level || category == f.Duration)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 把一组登记项(<paramref name="columns"/>)与按同一顺序取到的值(<paramref name="values"/>,与登记项一一对应)折成状态槽:
        /// 每个状态族要求几率、等级、持续三个类别词各恰有一项且都是 [level info] 的列(不是 [static data] 的位),缺哪一项或多哪一项这一族都不产生槽
        /// (登记核对会把它当错);几率不是正数也不产生槽。冰冻族在前、眩晕族在后。
        /// </summary>
        public static ActiveStatusEntry[] Fold(IReadOnlyList<UnwiredColumn> columns, IReadOnlyList<int> values)
        {
            if (columns == null)
            {
                throw new ArgumentNullException(nameof(columns));
            }
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }
            if (values.Count != columns.Count)
            {
                throw new ArgumentException("取到的值要与登记项一一对应", nameof(values));
            }
            List<ActiveStatusEntry> entries = null;
            foreach (Family f in Families)
            {
                int chanceAt = IndexOfOnly(columns, f.Chance);
                int levelAt = IndexOfOnly(columns, f.Level);
                int durationAt = IndexOfOnly(columns, f.Duration);
                if (chanceAt < 0 || levelAt < 0 || durationAt < 0)
                {
                    continue;
                }
                int chance = values[chanceAt];
                if (chance <= 0)
                {
                    continue;
                }
                (entries ?? (entries = new List<ActiveStatusEntry>())).Add(
                    ActiveStatusEntry.Create(f.Kind, chance, Math.Max(0, values[levelAt]), Math.Max(0, values[durationAt])));
            }
            return entries == null ? Array.Empty<ActiveStatusEntry>() : entries.ToArray();
        }

        /// <summary>某个类别词在登记项里恰有一项、且是 [level info] 的列时给它的下标;没有、不止一项或是 [static data] 的位给 −1。</summary>
        private static int IndexOfOnly(IReadOnlyList<UnwiredColumn> columns, UnwiredCategory category)
        {
            int found = -1;
            for (int i = 0; i < columns.Count; i++)
            {
                if (columns[i].Category != category)
                {
                    continue;
                }
                if (found >= 0 || columns[i].IsStatic)
                {
                    return -1;
                }
                found = i;
            }
            return found;
        }

        /// <summary>
        /// 配方技能这一级的怪物载荷(S33 一类身体命中:眩晕三列):按配方的登记项从技能数据的 [level info] 取当前等级的列值再折叠。
        /// 配方没有登记项或技能数据读不到时返回空表。建槽时每一击都带这份载荷。
        /// </summary>
        public static ActiveStatusEntry[] FromRecipe(SkillRecipe recipe, SkillDef def, int level)
        {
            if (recipe == null || def == null || recipe.UnwiredColumns.Count == 0)
            {
                return Array.Empty<ActiveStatusEntry>();
            }
            var values = new int[recipe.UnwiredColumns.Count];
            for (int i = 0; i < values.Length; i++)
            {
                UnwiredColumn c = recipe.UnwiredColumns[i];
                values[i] = c.IsStatic ? 0 : def.GetLevel(level, c.Index, false);
            }
            return Fold(recipe.UnwiredColumns, values);
        }

        /// <summary>
        /// 弹药持有物的怪物载荷(S05:冰冻三列,施放时已按当时的技能等级记进持有物的列表里,<see cref="GunnerHolding.List"/>):没有列表的持有物返回空表。
        /// 只管"持有物带什么";这一发子弹算不算数(是不是会话此刻的那一个持有物、是否仍在生效)由会话在命中时判。
        /// </summary>
        public static ActiveStatusEntry[] FromHolding(GunnerHolding holding)
        {
            if (holding == null || holding.Spec.List.Count == 0)
            {
                return Array.Empty<ActiveStatusEntry>();
            }
            return Fold(holding.Spec.List, holding.List);
        }
    }
}
