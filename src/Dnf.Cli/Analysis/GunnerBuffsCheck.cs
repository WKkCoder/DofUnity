using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check buffs:神枪手线 M4(增益九条)的本机数据核对。对枪手(职业 2)与女枪手(职业 5)各核对登记表里的九条(匿名号:五条限时增益 S21 到 S25、
/// 状态 0x11;四条弹药制增益 S04 S05 S06 S10、状态 0x0d)和给弹药制增益加弹药数的那条被动:
/// <list type="bullet">
/// <item>登记:九个匿名号在各自的状态族里恰好登记一条(限时增益在 0x11 的职业登记表、弹药制增益在 0x0d 的职业登记表),技能号不同时落在另一个族里;</item>
/// <item>技能数据:技能脚本读得到且是主动技能;[level info] 结构自洽、行数不少于最高级;<b>列数等于登记引用的最大列号加一</b>(引用越界、或数据比登记多出列都算失败——后者说明登记可能漏了列);
/// 登记引用的 [static data] 下标都在范围内;限时增益的时长列在每个可学等级上都是正数;弹药制增益有施法时间数据、弹药数列在每个可学等级上都是正数、列 A 与列 B 非负、阶段 1 的时长位非负;
/// 被动读得到、是被动技能、列数等于被登记引用的最大列号加一、被引用的列逐级非负;</item>
/// <item>动画:角色脚本的 <c>[buff motion]</c> 读得到、有帧、不带攻击框(限时增益的施法姿势);<c>[throw motion 1-1]</c> 与 <c>[throw motion 1-2]</c> 读得到、有帧(弹药制增益的两段姿势);</item>
/// <item>"已落表、未接线"清单:每个没有消费者的属性项或数据位各一行,只写匿名号、"列"或"静态位"、序号与类别词(枚举词,<see cref="UnwiredCategory"/>);另数出"有消费者(纯函数已写)、射击链已调用(命中结算与空中开枪方案)"的项数。
/// 神枪手线 M4X 起 S21 的五个"跳跃射击发射数上限"列有了消费者(<see cref="GunnerBuffRules.JumpShotCapBonus"/>,空中开枪序列开始时读),从清单挪进有消费者的项数;
/// 同时核对这五项"成套"(<see cref="ShotCapItemsWellFormed"/>):每个枪种恰好一项、取数列按枪种顺序连续、加和、只在跳射生效——消费者靠属性号认枪种,登记里列与枪种对错了会让某个枪种多发或少发。</item>
/// </list>
/// 只输出个数、匿名号、序号、枚举词与通过与否;不输出任何列值、毫秒数、技能号、技能名或路径(列数与等级数来自本机数据,只在终端看)。
/// 任何一项不满足以退出码 1 结束。检查的纯逻辑(<see cref="CheckJob"/>、<see cref="Describe"/>)不依赖游戏数据,测试用合成技能目录直接调用。
/// 它不核对手感,也不核对射击链上的接线(九条的属性消费者与耗弹接口已接进枪手会话的放行点与命中结算,接线由 gunner-check wire 与测试核对)。
/// </summary>
internal static class GunnerBuffsCheck
{
    /// <summary>五条限时增益的匿名号(状态 0x11)。</summary>
    internal static readonly string[] TimedLabels = { "S21", "S22", "S23", "S24", "S25" };

    /// <summary>四条弹药制增益的匿名号(状态 0x0d)。</summary>
    internal static readonly string[] AmmoLabels = { "S04", "S05", "S06", "S10" };

    /// <summary>限时增益的施法姿势标签。</summary>
    internal const string BuffMotionTag = "[buff motion]";

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>一个动作动画读出来的事实:帧数与有没有攻击框(读不出为 null)。</summary>
    internal readonly record struct MotionFacts(int Frames, bool HasAttackBox);

    /// <summary>一个"已落表、未接线"的数据位:登记它的匿名号、是 [static data] 的下标还是 [level info] 的列、序号与类别词。</summary>
    internal readonly record struct DataItem(string Label, bool IsStatic, int Index, UnwiredCategory Category)
    {
        /// <summary>终端里的一行(只有匿名号、种类、序号与枚举词)。</summary>
        public string Describe()
        {
            return Label + " " + (IsStatic ? "静态位" : "列") + " " + Index.ToString(CultureInfo.InvariantCulture) + " " + Category;
        }
    }

    /// <summary>一个职业的核对结果。</summary>
    internal sealed class JobReport
    {
        public JobReport(int job)
        {
            Job = job;
        }

        public int Job { get; }

        public int Checks { get; private set; }

        public List<string> Failures { get; } = new();

        /// <summary>登记到的限时增益条数(0 到 5)。</summary>
        public int TimedRegistered { get; set; }

        /// <summary>登记到的弹药制增益条数(0 到 4)。</summary>
        public int AmmoRegistered { get; set; }

        /// <summary>读得到、类型与列数都对的被动条数 / 登记里引用到的被动条数。</summary>
        public int PassivesGood { get; set; }

        public int PassivesWanted { get; set; }

        /// <summary>限时增益时长列检查过的等级数(逐条累加)。</summary>
        public int DurationLevels { get; set; }

        /// <summary>弹药制增益弹药数列检查过的等级数(逐条累加)。</summary>
        public int AmmoLevels { get; set; }

        /// <summary>"已落表、未接线"的项(没有消费者),按登记顺序。</summary>
        public List<DataItem> Unwired { get; } = new();

        /// <summary>有消费者(<see cref="GunnerBuffRules.Evaluate"/> 里已写,或发数上限的 <see cref="GunnerBuffRules.JumpShotCapBonus"/>)、射击链已调用的项数。</summary>
        public int Consumed { get; set; }

        public void Check(bool ok, string what)
        {
            Checks++;
            if (!ok)
            {
                Failures.Add(what);
            }
        }
    }

    // ------------------------------------------------------------------ 登记引用的数据位(纯函数)

    /// <summary>限时增益登记引用的最大 [level info] 列号与最大 [static data] 下标(没有引用为 -1):时长列、主属性与额外属性的取数来源、"已落表"的无取数项。</summary>
    internal static (int MaxColumn, int MaxStatic) Footprint(BuffRecipe recipe)
    {
        int maxColumn = recipe.DurationColumn;
        int maxStatic = -1;
        foreach (BuffStatEntry entry in recipe.AllStatEntries())
        {
            if (entry.AmountStaticIndex >= 0)
            {
                maxStatic = Math.Max(maxStatic, entry.AmountStaticIndex);
            }
            else
            {
                maxColumn = Math.Max(maxColumn, entry.AmountColumn);
            }
        }
        foreach (UnwiredColumn item in recipe.UnwiredColumns)
        {
            if (item.IsStatic)
            {
                maxStatic = Math.Max(maxStatic, item.Index);
            }
            else
            {
                maxColumn = Math.Max(maxColumn, item.Index);
            }
        }
        return (maxColumn, maxStatic);
    }

    /// <summary>弹药制增益登记引用的最大列号与最大静态位下标:弹药数列、列 A、列 B、异常状态表、"已落表"的列与静态位、阶段 1 的时长位。</summary>
    internal static (int MaxColumn, int MaxStatic) Footprint(ThrowRecipe recipe)
    {
        GunnerHoldingSpec spec = recipe.Holding!;
        int maxColumn = Math.Max(spec.AmmoColumn, Math.Max(spec.ColumnA, spec.ColumnB));
        int maxStatic = recipe.ShootStaticIndex;
        foreach (UnwiredColumn item in spec.List.Concat(spec.Unwired))
        {
            if (item.IsStatic)
            {
                maxStatic = Math.Max(maxStatic, item.Index);
            }
            else
            {
                maxColumn = Math.Max(maxColumn, item.Index);
            }
        }
        return (maxColumn, maxStatic);
    }

    /// <summary>
    /// 把一条限时增益登记里的项分成两类:没有消费者的(<see cref="GunnerBuffRules.IsConsumed"/> 为假、以及"已落表"的无取数项)记进 <paramref name="unwired"/>,
    /// 有消费者的数个数。没有消费者却没有类别词的项记成类别 <see cref="UnwiredCategory.None"/>(调用方据此判失败)。
    /// </summary>
    internal static void Classify(BuffRecipe recipe, List<DataItem> unwired, ref int consumed)
    {
        foreach (BuffStatEntry entry in recipe.AllStatEntries())
        {
            if (GunnerBuffRules.IsConsumed(entry.StatType, entry.Mode))
            {
                consumed++;
            }
            else
            {
                bool isStatic = entry.AmountStaticIndex >= 0;
                unwired.Add(new DataItem(recipe.Label, isStatic, isStatic ? entry.AmountStaticIndex : entry.AmountColumn, entry.Category));
            }
        }
        foreach (UnwiredColumn item in recipe.UnwiredColumns)
        {
            unwired.Add(new DataItem(recipe.Label, item.IsStatic, item.Index, item.Category));
        }
    }

    /// <summary>
    /// 一条限时增益里"跳跃射击发射数上限"五项是否成套(消费者 <see cref="GunnerBuffRules.JumpShotCapBonus"/> 按枪种号找属性号、再按属性号读这一项的值):
    /// 登记里没有这类项(属性号不在五个发数上限内部号里)算成套——别的增益不带;有就必须正好五项,五个枪种各一项(不得有两项同枪种、也不得缺枪种),
    /// 每一项的数值来自 [level info] 的列(不是静态位)、取值方式是加和、生效条件是只在跳射生效,并且取数列从最小的那一列起按枪种顺序(<see cref="GunKinds"/>)逐个加一。
    /// </summary>
    internal static bool ShotCapItemsWellFormed(BuffRecipe recipe)
    {
        return ShotCapItemsWellFormed(recipe.AllStatEntries()
            .Select(e => new ShotCapRow(e.StatType, e.AmountStaticIndex, e.AmountColumn, e.Mode, e.Condition)).ToList());
    }

    /// <summary>
    /// "发数上限项成套"核对看到的一项:属性号、取数的 [static data] 下标、取数的 [level info] 列号、取值方式、生效条件(都是 <see cref="BuffStatEntry"/> 的同名字段)。
    /// 单独成型,是因为 <see cref="BuffStatEntry"/> 的构造器不让"静态位下标与列号同时为负"的项存在,而核对里"列号为负就拒"这一支是对构造器规则的纵深防御:
    /// 只有用这一层才造得出让它起作用的样本(M4X 之后的验收里这一支没有样本卡住)。
    /// </summary>
    internal readonly record struct ShotCapRow(int StatType, int AmountStaticIndex, int AmountColumn, BuffValueMode Mode, BuffCondition Condition);

    /// <summary><see cref="ShotCapItemsWellFormed(BuffRecipe)"/> 的本体:对一组项逐项判定(规则见上)。</summary>
    internal static bool ShotCapItemsWellFormed(IReadOnlyList<ShotCapRow> rows)
    {
        var stats = new HashSet<int>();
        for (int kind = 0; kind < 5; kind++)
        {
            stats.Add(GunnerBuffRules.ShotCapStatOf(kind));
        }
        List<ShotCapRow> items = rows.Where(e => stats.Contains(e.StatType)).ToList();
        if (items.Count == 0)
        {
            return true;
        }
        if (items.Count != 5 || items.Any(e => e.AmountStaticIndex >= 0 || e.AmountColumn < 0))
        {
            return false;
        }
        int firstColumn = items.Min(e => e.AmountColumn);
        for (int kind = 0; kind < 5; kind++)
        {
            List<ShotCapRow> own = items.Where(e => e.StatType == GunnerBuffRules.ShotCapStatOf(kind)).ToList();
            if (own.Count != 1)
            {
                return false;
            }
            ShotCapRow item = own[0];
            if (item.Mode != BuffValueMode.Sum || item.Condition != BuffCondition.JumpShotOnly || item.AmountColumn != firstColumn + kind)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// 弹药制增益:列 A、列 B 的消费者在纯函数里(各数一项);异常状态表(S05 的冰冻几率、等级、持续)神枪手线 MS-1 起有了消费者
    /// (<see cref="MonsterStatusRules.IsWired"/>,子弹命中时折成怪物身上的冰冻),也各数一项;其余"已落表"的列和静态位没有消费者。
    /// </summary>
    internal static void Classify(ThrowRecipe recipe, List<DataItem> unwired, ref int consumed)
    {
        GunnerHoldingSpec spec = recipe.Holding!;
        consumed += 2;
        foreach (UnwiredColumn item in spec.List.Concat(spec.Unwired))
        {
            if (MonsterStatusRules.IsWired(item.Category))
            {
                consumed++;
                continue;
            }
            unwired.Add(new DataItem(recipe.Label, item.IsStatic, item.Index, item.Category));
        }
    }

    /// <summary>可学的最高等级:成长类型里最高的最高级与 [maximum level] 取小(没有成长类型表就取 [maximum level]),与 skill-check 的跨职业部分同口径。</summary>
    internal static int LearnableLevels(SkillDef def)
    {
        return def.GrowtypeMaxLevels.Length > 0 ? Math.Min(def.GrowtypeMaxLevels.Max(), def.MaximumLevel) : def.MaximumLevel;
    }

    // ------------------------------------------------------------------ 一个职业的核对(纯逻辑,不依赖游戏数据)

    /// <summary>
    /// 核对一个职业:登记表里的九条与被动对着 <paramref name="catalog"/>(这个职业的技能目录)与 <paramref name="motion"/>(按角色脚本的动作标签读出动画的事实,读不到给 null)。
    /// <paramref name="buffs"/> 与 <paramref name="throws"/> 是按职业作用域登记的 0x11 与 0x0d 配方表(通常是 <see cref="SkillRecipes.AllJobBuffs"/> 与 <see cref="SkillRecipes.AllJobThrows"/>)。
    /// </summary>
    internal static JobReport CheckJob(int job, IReadOnlyList<JobBuffEntry> buffs, IReadOnlyList<JobThrowEntry> throws, SkillCatalog catalog, Func<string, MotionFacts?> motion)
    {
        var report = new JobReport(job);
        string who = "职业 " + job;

        var timed = new List<BuffRecipe>();
        foreach (string label in TimedLabels)
        {
            List<BuffRecipe> found = buffs.Where(e => e.Job == job && e.Recipe.Label == label).Select(e => e.Recipe).ToList();
            report.Check(found.Count == 1, who + " " + label + ":0x11 的职业登记里应恰有一条(实际 " + found.Count.ToString(CultureInfo.InvariantCulture) + " 条)");
            if (found.Count == 1)
            {
                timed.Add(found[0]);
                report.Check(!throws.Any(e => e.Job == job && e.Recipe.SkillId == found[0].SkillId), who + " " + label + ":同一技能号还登记在 0x0d 里");
            }
        }
        report.TimedRegistered = timed.Count;

        var ammo = new List<ThrowRecipe>();
        foreach (string label in AmmoLabels)
        {
            List<ThrowRecipe> found = throws.Where(e => e.Job == job && e.Recipe.Label == label).Select(e => e.Recipe).ToList();
            report.Check(found.Count == 1, who + " " + label + ":0x0d 的职业登记里应恰有一条(实际 " + found.Count.ToString(CultureInfo.InvariantCulture) + " 条)");
            if (found.Count == 1)
            {
                ammo.Add(found[0]);
                report.Check(!buffs.Any(e => e.Job == job && e.Recipe.SkillId == found[0].SkillId), who + " " + label + ":同一技能号还登记在 0x11 里");
            }
        }
        report.AmmoRegistered = ammo.Count;

        foreach (BuffRecipe recipe in timed)
        {
            CheckTimed(report, who + " " + recipe.Label, recipe, catalog.Find(recipe.SkillId), motion);
        }
        foreach (ThrowRecipe recipe in ammo)
        {
            CheckAmmo(report, who + " " + recipe.Label, recipe, catalog.Find(recipe.SkillId), motion);
        }
        CheckPassives(report, who, ammo, catalog);
        return report;
    }

    private static void CheckShape(JobReport report, string what, SkillDef def, (int MaxColumn, int MaxStatic) footprint)
    {
        SkillLevelTable table = def.LevelInfo;
        report.Check(table.IsConsistent && def.MaximumLevel > 0 && table.Levels >= def.MaximumLevel, what + ":[level info] 结构不自洽或行数不到最高级");
        bool inRange = table.Columns > footprint.MaxColumn;
        report.Check(inRange, what + ":登记引用了数据里没有的列(列号越界)");
        report.Check(!inRange || table.Columns == footprint.MaxColumn + 1, what + ":数据的列数比登记引用的多(登记可能漏了列)");
        if (footprint.MaxStatic >= 0)
        {
            report.Check(def.StaticData.Length > footprint.MaxStatic, what + ":[static data] 不够长(登记引用的静态位越界)");
        }
    }

    private static void CheckTimed(JobReport report, string what, BuffRecipe recipe, SkillDef? def, Func<string, MotionFacts?> motion)
    {
        int consumed = report.Consumed;
        Classify(recipe, report.Unwired, ref consumed);
        report.Consumed = consumed;
        report.Check(report.Unwired.Where(i => i.Label == recipe.Label).All(i => i.Category != UnwiredCategory.None), what + ":有没有消费者的项没有写类别词");
        report.Check(ShotCapItemsWellFormed(recipe), what + ":发数上限项不成套(应是五个枪种各恰好一项、取数列按枪种顺序连续、加和、只在跳射生效)");
        report.Check(def != null && def.IsActive, what + ":技能脚本读不到或不是主动技能");
        if (def != null && def.IsActive)
        {
            CheckShape(report, what, def, Footprint(recipe));
            int learnable = LearnableLevels(def);
            report.Check(learnable > 0, what + ":没有可学等级");
            bool allPositive = learnable > 0;
            for (int level = 1; level <= learnable; level++)
            {
                report.DurationLevels++;
                allPositive &= def.GetLevel(level, recipe.DurationColumn, false) > 0;
            }
            report.Check(allPositive, what + ":时长列在某个可学等级上不是正数");
        }
        MotionFacts? buff = motion(BuffMotionTag);
        report.Check(buff is { Frames: > 0, HasAttackBox: false }, what + ":角色脚本的 " + BuffMotionTag + " 读不到、没有帧或带攻击框");
    }

    private static void CheckAmmo(JobReport report, string what, ThrowRecipe recipe, SkillDef? def, Func<string, MotionFacts?> motion)
    {
        int consumed = report.Consumed;
        Classify(recipe, report.Unwired, ref consumed);
        report.Consumed = consumed;
        report.Check(report.Unwired.Where(i => i.Label == recipe.Label).All(i => i.Category != UnwiredCategory.None), what + ":有没有消费者的项没有写类别词");
        GunnerHoldingSpec spec = recipe.Holding!;
        report.Check(def != null && def.IsActive, what + ":技能脚本读不到或不是主动技能");
        if (def != null && def.IsActive)
        {
            CheckShape(report, what, def, Footprint(recipe));
            report.Check(def.CastingTime.Length > 0, what + ":没有施法时间数据(阶段 0 的时长来源)");
            report.Check(def.GetStatic(recipe.ShootStaticIndex, false) >= 0, what + ":阶段 1 的时长位是负数");
            int learnable = LearnableLevels(def);
            report.Check(learnable > 0, what + ":没有可学等级");
            bool ammoPositive = learnable > 0;
            bool columnsNonNegative = true;
            for (int level = 1; level <= learnable; level++)
            {
                report.AmmoLevels++;
                ammoPositive &= def.GetLevel(level, spec.AmmoColumn, false) > 0;
                columnsNonNegative &= def.GetLevel(level, spec.ColumnA, false) >= 0 && def.GetLevel(level, spec.ColumnB, false) >= 0;
            }
            report.Check(ammoPositive, what + ":弹药数列在某个可学等级上不是正数");
            report.Check(columnsNonNegative, what + ":列 A 或列 B 在某个可学等级上是负数");
        }
        MotionFacts? charge = motion(recipe.ChargePoseTag);
        MotionFacts? shoot = motion(recipe.ShootPoseTag);
        report.Check(charge is { Frames: > 0 }, what + ":角色脚本的 " + recipe.ChargePoseTag + " 读不到或没有帧");
        report.Check(shoot is { Frames: > 0 }, what + ":角色脚本的 " + recipe.ShootPoseTag + " 读不到或没有帧");
    }

    private static void CheckPassives(JobReport report, string who, List<ThrowRecipe> ammo, SkillCatalog catalog)
    {
        // 被动按技能号分组,每组取被登记引用的最大列号
        var wanted = new SortedDictionary<int, int>();
        foreach (ThrowRecipe recipe in ammo)
        {
            GunnerHoldingSpec spec = recipe.Holding!;
            wanted[spec.PassiveSkillId] = wanted.TryGetValue(spec.PassiveSkillId, out int column) ? Math.Max(column, spec.PassiveColumn) : spec.PassiveColumn;
        }
        report.PassivesWanted = wanted.Count;
        report.Check(wanted.Count == 1 || ammo.Count == 0, who + ":弹药制增益应共用同一条被动(实际 " + wanted.Count.ToString(CultureInfo.InvariantCulture) + " 条)");
        foreach (KeyValuePair<int, int> passive in wanted)
        {
            string what = who + " 被动";
            int failuresBefore = report.Failures.Count;
            SkillDef? def = catalog.Find(passive.Key);
            bool isPassive = def != null && string.Equals(def.Type, "[passive]", StringComparison.OrdinalIgnoreCase);
            report.Check(isPassive, what + ":技能脚本读不到或不是被动技能");
            if (def == null || !isPassive)
            {
                continue;
            }
            CheckShape(report, what, def, (passive.Value, -1));
            int learnable = LearnableLevels(def);
            report.Check(learnable > 0, what + ":没有可学等级");
            bool nonNegative = learnable > 0;
            for (int level = 1; level <= learnable; level++)
            {
                for (int column = 0; column <= passive.Value; column++)
                {
                    nonNegative &= def.GetLevel(level, column, false) >= 0;
                }
            }
            report.Check(nonNegative, what + ":被引用的列在某个可学等级上是负数");
            if (report.Failures.Count == failuresBefore)
            {
                report.PassivesGood++;
            }
        }
    }

    // ------------------------------------------------------------------ 终端输出

    /// <summary>一个职业的终端输出(失败行之外的汇总与"已落表、未接线"清单);只有匿名号、序号、个数与枚举词。</summary>
    internal static IEnumerable<string> Describe(JobReport report)
    {
        string timed = report.TimedRegistered.ToString(CultureInfo.InvariantCulture) + "/" + TimedLabels.Length.ToString(CultureInfo.InvariantCulture);
        string ammo = report.AmmoRegistered.ToString(CultureInfo.InvariantCulture) + "/" + AmmoLabels.Length.ToString(CultureInfo.InvariantCulture);
        yield return "  登记:限时增益 " + timed + " 条(0x11)、弹药制增益 " + ammo + " 条(0x0d);被动 " + report.PassivesGood + "/" + report.PassivesWanted + " 条读得到且列数对";
        yield return "  逐级核对:限时增益时长列 " + report.DurationLevels + " 个等级、弹药制增益弹药数列 " + report.AmmoLevels + " 个等级";
        int columns = report.Unwired.Count(i => !i.IsStatic);
        int statics = report.Unwired.Count(i => i.IsStatic);
        yield return "  已落表、未接线(没有消费者)" + report.Unwired.Count + " 项:列 " + columns + " 项、静态位 " + statics + " 项";
        foreach (DataItem item in report.Unwired)
        {
            yield return "    " + item.Describe();
        }
        yield return "  有消费者(纯函数已写)、射击链已调用(命中结算与空中开枪方案) " + report.Consumed + " 项";
    }

    // ------------------------------------------------------------------ 命令入口

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        var watch = Stopwatch.StartNew();
        int checks = 0;
        int failures = 0;
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        foreach (int job in Jobs)
        {
            if (opts.JobFilter >= 0 && opts.JobFilter != job)
            {
                continue;
            }
            Console.WriteLine("职业 " + job + ":");
            CharacterDef? chr = data.GetCharacter(job);
            checks++;
            if (chr == null)
            {
                failures++;
                Console.WriteLine("  [失败] 职业 " + job + " 的角色脚本读不到");
            }
            SkillCatalog catalog = SkillCatalog.Load(data, job);
            JobReport report = CheckJob(job, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows, catalog, tag => ReadMotion(assets, chr, tag));
            checks += report.Checks;
            failures += report.Failures.Count;
            foreach (string failure in report.Failures)
            {
                Console.WriteLine("  [失败] " + failure);
            }
            foreach (string line in Describe(report))
            {
                Console.WriteLine(line);
            }
        }
        Console.WriteLine("核对 " + checks + " 项,失败 " + failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(failures == 0 ? "全部通过" : "有 " + failures + " 项失败");
        return failures == 0 ? 0 : 1;
    }

    private static MotionFacts? ReadMotion(DnfAssets assets, CharacterDef? chr, string tag)
    {
        string? path = chr?.MotionPath(tag);
        AniFile? ani = string.IsNullOrEmpty(path) ? null : assets.LoadAni(path);
        return ani == null ? null : new MotionFacts(ani.Frames.Length, ani.Frames.Any(f => f.Boxes.Any(b => b.Type == AniBoxType.Attack)));
    }
}
