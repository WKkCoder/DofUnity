using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 MS-1:怪物侧受控状态(冰冻、眩晕)第一版。
// 数据流:命中(RoomCombatSession.Strike)→ 这一击带的"怪物载荷"(HeroStrikeInfo.MonsterStatuses:S33 身体命中在建槽时折进每一击;
// S05 弹药持有物在子弹命中时折)→ 独立小随机线掷骰 → MonsterActor.ApplyStatus(按种类取怪物自己的抗性,经 ActiveStatusSet.Apply 折进几率)
// → 逐帧受控的怪物(MonsterActor.Status.cs)→ 到点恢复。
// 这个文件放把"已落表的 [level info] 列"折成状态槽的纯函数,以及状态种类到怪物抗性下标的映射(MonsterStatusRules)。
namespace Dnf.Play
{
    /// <summary>
    /// 把"已落表的 [level info] 列"折成怪物侧的状态槽(<see cref="ActiveStatusEntry"/>)的纯函数,不读游戏数据、不碰会话状态。
    /// 登记仍用 <see cref="UnwiredColumn"/> 记列号与类别词(S05 在持有物规格的列表里、S33 在配方的登记项里),本类认得其中的六个类别词(冰冻三项、眩晕三项),
    /// 这六项从此不再算"未接线占位"(<see cref="IsWired"/>)。
    /// <para>
    /// 量纲读法(MS-1-F2 R1 按 N-14 读通):几率列是千分数,槽里的几率(百分数浮点,与 .atk 状态槽同一单位)= 列值 × <see cref="ChanceColumnScale"/>(0.1),
    /// 所以掷骰成功的概率 = 列值 ÷ 1000,列值 10000 恰好折出 <see cref="ActiveStatusFormulas.CertainProbability"/>(1000,必中的哨兵值);
    /// 等级列直接当状态等级;持续列按毫秒原样写进槽(S33:N-14 读到进入块"取整写持续毫秒、不换算",已证,槽毫秒到怪物身上也不折半;S05 的持有物路径没读通,按同形数据推【推】)。折叠时几率列不是正数的状态不产生槽(0 恒不挂上、负数也不当绝对值用,同时不消耗随机数);
    /// 等级与持续为负时按 0(0 的持续取数值表里的默认秒数,与 <see cref="ActiveStatusSet.Apply"/> 同一规则;折出来等级为 0 的槽对怪物不生效——
    /// 怪物一侧的施加与命中结算掷骰都先拒掉它,见 <see cref="MonsterActor.ApplyStatus"/>,MS-1-F2 R3)。
    /// 怪物对状态的抗性是数据驱动的(.mob 的 <c>[&lt;种类&gt; resistance]</c>),没有"首领是否抵抗"的开关:种类到抗性下标见 <see cref="ResistanceIndex"/>,
    /// 折进几率的位置在 <see cref="ActiveStatusSet.Apply"/>(MS-1-F2 R2)。
    /// </para>
    /// </summary>
    public static class MonsterStatusRules
    {
        /// <summary>
        /// 几率列换成槽里几率(百分数)的比例:客户端读 [level info] 的几率列时乘一个 float 常量 0.1 存成百分数浮点(N-14,静态读码),
        /// 命中结算再把"槽里几率 × 100.0"当上限去掷 <c>rand % 10000</c>——所以列值是千分数(500 → 50%)。
        /// </summary>
        public const float ChanceColumnScale = 0.1f;

        /// <summary>
        /// 几率列的整数值 → 槽里的几率(百分数浮点):按"列值先升成 double、乘 <see cref="ChanceColumnScale"/> 也升成的 double、再落成 float"算——
        /// 乘的是原版那个 float 常量 0.1(0.100000001490116…),不是真正的十分之一:不能写成 <c>column / 10f</c>(在 9、13、18 等 1999 个整数上与乘法差一位)。
        /// 整数乘一个 24 位的 float 常量在 double 里是精确的、只落一次 float,所以与 float 乘法 <c>column * 0.1f</c> 对所有 |列值| ≤ 2^24 逐位相同(测试里穷举 −20000 到 20000 钉住)。
        /// 列值 10000 恰得 1000f(必中的哨兵值)。
        /// </summary>
        public static float ChanceFromColumn(int column)
        {
            return (float)((double)column * (double)ChanceColumnScale);
        }

        /// <summary>
        /// 状态种类 → 怪物状态抗性的下标(<see cref="MonsterDef.StatusResistanceTags"/> 的顺序;客户端 0x008b4e30,N-14 静态读码):种类 0 到 11 同号(缓慢、冰冻、中毒、眩晕、诅咒、失明、
        /// 感电、石化、睡眠、灼烧、武器破坏、出血),混乱 → 14、束缚 → 15、防具破坏 → 16(下标 12、13 是穿刺、硬直两项,与状态种类无关);
        /// 加速、祝福、元素与"没有"没有抗性项,返回 −1(调用方不折抗性)。
        /// </summary>
        public static int ResistanceIndex(ActiveStatusKind kind)
        {
            if (kind <= ActiveStatusKind.Bleeding)
            {
                return (int)kind;
            }
            switch (kind)
            {
                case ActiveStatusKind.Confuse:
                    return 14;
                case ActiveStatusKind.Hold:
                    return 15;
                case ActiveStatusKind.ArmorBreak:
                    return 16;
                default:
                    return -1;
            }
        }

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
                    ActiveStatusEntry.Create(f.Kind, ChanceFromColumn(chance), Math.Max(0, values[levelAt]), Math.Max(0, values[durationAt])));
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
