using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// <c>gunner-check profile</c> 的"成长来源"一节(神枪手线 M2):联网枪手(职业 2)与女枪手(职业 5)的生命、魔法与各项属性成长取自<b>自己职业</b>的角色脚本,
/// 不再借鬼剑士的曲线;只换"成长来源"——技能目录与白送技能、装备规则、外观、<see cref="HeroProgress.Job"/>、<see cref="HeroProgress.Growtype"/>、
/// <see cref="HeroProgress.Awakening"/> 与 <see cref="HeroProgress.IsJobFallback"/> 都不变。
/// <para>
/// 每个枪手系职业:① 自己的角色脚本有 <c>[initial value]</c> 与成长类型块(个数与鬼剑士比);② 逐个(成长类型,觉醒)组合、逐个取样等级点(<see cref="Levels"/>)造联网主角进度
/// (<see cref="HeroProgress.CreateOnline"/>,与宿主同一个入口):<see cref="HeroProgress.GrowthFromJob"/> 为真、<see cref="HeroProgress.IsJobFallback"/> 仍为真、
/// 属性等于自己职业成长曲线上的值、生命与魔法上限与鬼剑士曲线(改动前借用的那一条)<b>不同</b>(至少一个等级点);另外数面板物攻、魔攻比鬼剑士高与低的等级点个数
/// (不下结论,只给个数,用来看"没武器的枪手与同级鬼剑士持平"的老说法还成不成立);③ 退路:屏蔽自己职业的角色脚本(<see cref="MaskedScriptSource"/>,不改数据)再造进度——
/// 造得出、<see cref="HeroProgress.GrowthFromJob"/> 为假、成长与鬼剑士曲线逐项相同(与改动前一致)、技能侧与取自己成长时逐项相同。
/// 另有一节对照:鬼剑士取自己的成长、其余非枪手职业仍退回鬼剑士曲线。
/// </para>
/// 只输出个数与布尔(相同/不同、高于/低于的等级点个数),不输出任何成长数值。纯函数(不读文件、不联网),<see cref="GunnerCheck"/> 负责打印与记失败。
/// </summary>
internal static class GunnerGrowthCheck
{
    /// <summary>取样的等级点:1(只有初始值)、14 到 16(新手段与所选成长类型的分界)、49 到 51(觉醒段的分界)、60。</summary>
    internal static readonly int[] Levels = { 1, 14, 15, 16, 49, 50, 51, 60 };

    /// <summary>取样的(成长类型,觉醒)组合:不转职、转职后没觉醒与两次觉醒、另一个成长类型的没觉醒与二觉。</summary>
    internal static readonly (int Growtype, int Awakening)[] Picks = { (0, 0), (1, 0), (1, 1), (1, 2), (4, 0), (4, 2) };

    /// <summary>退路场景用的组合:成长类型与觉醒都不为 0,证明退路与以前一样不理会档案里的这两个值。</summary>
    private const int RetreatGrowtype = 1;

    private const int RetreatAwakening = 1;

    /// <summary>对照一节取样的等级点。</summary>
    private static readonly int[] ControlLevels = { 1, 60 };

    /// <summary>一节检查的结果:要打印的行(只有个数与布尔)与逐项检查(通过与否、失败时的说明)。</summary>
    internal sealed class Report
    {
        public List<string> Lines { get; } = new();

        public List<(bool Ok, string What)> Items { get; } = new();

        public int Failures
        {
            get
            {
                int n = 0;
                foreach ((bool ok, string _) in Items)
                {
                    if (!ok)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        public void Check(bool ok, string what)
        {
            Items.Add((ok, what));
        }

        /// <summary>把结果交给宿主:先逐行打印(<paramref name="print"/>,行首缩进两格),再逐项记账(<paramref name="check"/>,项名前加 <paramref name="name"/> 与一个空格)。</summary>
        public void Replay(string name, Action<bool, string> check, Action<string> print)
        {
            foreach (string line in Lines)
            {
                print("  " + line);
            }
            foreach ((bool ok, string what) in Items)
            {
                check(ok, name + " " + what);
            }
        }
    }

    private static string Yn(bool value)
    {
        return value ? "是" : "否";
    }

    private static string Frac(int part, int total)
    {
        return part + "/" + total;
    }

    /// <summary>
    /// 造联网主角进度的函数(缺省是 <see cref="Make"/>,与宿主同一个入口)。核对函数接受它是为了让测试注入"退化了的"进度
    /// (一次只坏一个字段),证明每一条判据都真起作用,而不是只在数据恰好健康时碰巧通过。
    /// </summary>
    internal delegate HeroProgress? ProgressFactory(GameData data, int job, int growtype, int awakening, int level);

    /// <summary>用档案(成长类型 <paramref name="growtype"/>、觉醒 <paramref name="awakening"/>、等级 <paramref name="level"/>)造联网主角进度,与宿主同一个入口。</summary>
    internal static HeroProgress? Make(GameData data, int job, int growtype, int awakening, int level)
    {
        var profile = new OnlineHeroProfile(0, 9201, 9202, job, (byte)(growtype | (awakening << 4)), growtype, awakening, level, "growth", "growth", 0, null, default, null);
        return HeroProgress.CreateOnline(data, null, profile);
    }

    /// <summary>两份联网主角进度的"技能侧"(与成长无关的那些字段,含主技能簿已学的技能与等级)是不是逐项相同。</summary>
    internal static bool SameSkillSide(HeroProgress a, HeroProgress b)
    {
        return a.Job == b.Job && a.IsJobFallback == b.IsJobFallback && a.OnlineJob == b.OnlineJob && a.Growtype == b.Growtype && a.Awakening == b.Awakening
            && a.Level == b.Level && a.Skills.Catalog.Count == b.Skills.Catalog.Count && a.SkillPoints == b.SkillPoints && a.AwakeningPoints == b.AwakeningPoints
            && a.Skills.Learned.SequenceEqual(b.Skills.Learned);
    }

    /// <summary>枪手系职业 <paramref name="job"/> 的成长来源核对;<paramref name="factory"/> 缺省就是 <see cref="Make"/>。</summary>
    internal static Report Evaluate(GameData data, int job, ProgressFactory? factory = null)
    {
        ProgressFactory make = factory ?? Make;
        var report = new Report();
        CharacterDef? swordman = data.GetCharacter(EquipRules.SwordmanJob);
        CharacterDef? chr = data.GetCharacter(job);
        report.Check(swordman != null, "鬼剑士的角色脚本读不出,没有对照");
        report.Check(chr != null, "自己职业的角色脚本读不出");
        if (swordman == null || chr == null)
        {
            return report;
        }
        CharacterGrowth sword = data.GetGrowth(swordman);
        CharacterGrowth own = data.GetGrowth(chr);
        report.Check(own.HasInitial, "自己职业的角色脚本没有 [initial value] 块");
        report.Check(own.GrowtypeBlocks > 0, "自己职业的角色脚本一个成长类型块都没有");
        report.Lines.Add("角色脚本成长:[initial value] " + Yn(own.HasInitial) + ",成长类型块 " + own.GrowtypeBlocks + " 个(鬼剑士 " + sword.GrowtypeBlocks
            + " 个,相同 " + Yn(own.GrowtypeBlocks == sword.GrowtypeBlocks) + ")");

        int total = Levels.Length;
        foreach ((int growtype, int awakening) in Picks)
        {
            int fromOwn = 0;
            int hpDiff = 0;
            int mpDiff = 0;
            int paHigher = 0;
            int paLower = 0;
            int maHigher = 0;
            int maLower = 0;
            bool fieldsKept = true;
            foreach (int level in Levels)
            {
                HeroProgress? progress = make(data, job, growtype, awakening, level);
                if (progress == null)
                {
                    fieldsKept = false;
                    continue;
                }
                fieldsKept &= progress.GrowthFromJob && progress.IsJobFallback && progress.Job == EquipRules.SwordmanJob && progress.OnlineJob == job
                    && progress.Growtype == 0 && progress.Awakening == 0 && progress.GrowthGrowtype == growtype && progress.GrowthAwakening == awakening
                    && progress.Level == level;
                StatBlock now = progress.BaseStats;
                StatBlock before = sword.StatsAt(level, 0, 0);
                if (now.Equals(own.StatsAt(level, growtype, awakening)))
                {
                    fromOwn++;
                }
                if (now.HpMax != before.HpMax)
                {
                    hpDiff++;
                }
                if (now.MpMax != before.MpMax)
                {
                    mpDiff++;
                }
                HeroPanel panelNow = HeroPanel.FromStats(level, now, default);
                HeroPanel panelBefore = HeroPanel.FromStats(level, before, default);
                if (panelNow.PhysicalAttack > panelBefore.PhysicalAttack)
                {
                    paHigher++;
                }
                if (panelNow.PhysicalAttack < panelBefore.PhysicalAttack)
                {
                    paLower++;
                }
                if (panelNow.MagicalAttack > panelBefore.MagicalAttack)
                {
                    maHigher++;
                }
                if (panelNow.MagicalAttack < panelBefore.MagicalAttack)
                {
                    maLower++;
                }
            }
            string label = "成长类型 " + growtype + " 觉醒 " + awakening;
            report.Check(fieldsKept, label + ":进度的字段不对(应是取自自己职业的成长、仍是鬼剑士退路、Job 0、成长类型与觉醒仍是 0、成长下标取档案值、等级对得上)");
            report.Check(fromOwn == total, label + ":有 " + (total - fromOwn) + " 个等级点的属性不等于自己职业成长曲线上的值");
            report.Check(hpDiff >= 1, label + ":生命上限在所有取样等级点上都与鬼剑士曲线相同");
            report.Check(mpDiff >= 1, label + ":魔法上限在所有取样等级点上都与鬼剑士曲线相同");
            report.Lines.Add(label + ":取自自己职业 " + Frac(fromOwn, total) + ",生命上限不同 " + Frac(hpDiff, total) + ",魔法上限不同 " + Frac(mpDiff, total)
                + ",面板物攻高于鬼剑士 " + Frac(paHigher, total) + "、低于 " + Frac(paLower, total)
                + ",面板魔攻高于鬼剑士 " + Frac(maHigher, total) + "、低于 " + Frac(maLower, total) + ",字段不变 " + Yn(fieldsKept));
        }

        // 退路:屏蔽自己职业的角色脚本(不改数据),进度仍造得出,成长退回鬼剑士曲线,技能侧与取自己成长时逐项相同
        var masked = new GameData(new MaskedScriptSource(data.Source, chr.Path));
        bool hidden = masked.GetCharacter(job) == null;
        report.Check(hidden, "屏蔽自己职业的角色脚本后仍读得到它,退路场景没造成");
        bool reachable = hidden;
        bool curveSame = hidden;
        bool skillSame = hidden;
        if (hidden)
        {
            foreach (int level in Levels)
            {
                HeroProgress? retreated = make(masked, job, RetreatGrowtype, RetreatAwakening, level);
                HeroProgress? normal = make(data, job, RetreatGrowtype, RetreatAwakening, level);
                if (retreated == null || normal == null)
                {
                    reachable = false;
                    curveSame = false;
                    skillSame = false;
                    continue;
                }
                reachable &= !retreated.GrowthFromJob && retreated.IsJobFallback && retreated.GrowthGrowtype == 0 && retreated.GrowthAwakening == 0;
                curveSame &= retreated.BaseStats.Equals(sword.StatsAt(level, 0, 0));
                skillSame &= SameSkillSide(retreated, normal);
            }
        }
        report.Check(reachable, "退路不对:屏蔽自己职业的角色脚本后进度造不出,或仍说成长取自自己职业");
        report.Check(curveSame, "退路不对:屏蔽自己职业的角色脚本后成长与鬼剑士曲线(改动前)不同");
        report.Check(skillSame, "退路不对:屏蔽自己职业的角色脚本后技能侧与取自己成长时不同");
        report.Lines.Add("退路(屏蔽自己职业的角色脚本):进度造得出且不取自自己职业 " + Yn(reachable) + ",成长与鬼剑士曲线(改动前)相同 " + Yn(curveSame)
            + ",技能侧与取自己成长时逐项相同 " + Yn(skillSame));
        return report;
    }

    /// <summary>对照:鬼剑士仍取自己的成长(档案的成长类型与觉醒生效)、其余非枪手职业仍退回鬼剑士(成长类型与觉醒 0/0)曲线,成长都不是"取自职业自己的脚本"。</summary>
    internal static Report EvaluateControl(GameData data, ProgressFactory? factory = null)
    {
        ProgressFactory make = factory ?? Make;
        var report = new Report();
        CharacterDef? swordman = data.GetCharacter(EquipRules.SwordmanJob);
        report.Check(swordman != null, "鬼剑士的角色脚本读不出,没有对照");
        if (swordman == null)
        {
            return report;
        }
        CharacterGrowth sword = data.GetGrowth(swordman);
        int jobs = 0;
        bool ok = true;
        for (int job = 0; job < EquipRules.JobCount; job++)
        {
            if (JobCombatProfile.IsGunner(job))
            {
                continue;
            }
            jobs++;
            foreach (int level in ControlLevels)
            {
                HeroProgress? progress = make(data, job, RetreatGrowtype, RetreatAwakening, level);
                if (progress == null)
                {
                    ok = false;
                    continue;
                }
                StatBlock expected = job == EquipRules.SwordmanJob ? sword.StatsAt(level, RetreatGrowtype, RetreatAwakening) : sword.StatsAt(level, 0, 0);
                ok &= !progress.GrowthFromJob && progress.BaseStats.Equals(expected);
            }
        }
        report.Check(ok, "鬼剑士与其它非枪手职业的成长来源变了(鬼剑士应取自己的成长,其余应退回鬼剑士曲线,都不取自职业自己的脚本)");
        report.Lines.Add("非枪手职业共 " + jobs + " 个(含鬼剑士):成长来源不变(鬼剑士取自己的,其余退回鬼剑士曲线,都不取自职业自己的脚本)" + (ok ? "(符合)" : "(不符)"));
        return report;
    }
}

/// <summary>
/// 在另一个脚本来源上"藏起"一份脚本:读它得到"不存在"(路径按 PVF 规则规范化后比较,大小写不敏感),其余原样透传。
/// 只给成长来源核对造"自己职业的角色脚本读不到"的退路场景用,不改任何数据。
/// </summary>
internal sealed class MaskedScriptSource : IScriptSource
{
    private readonly IScriptSource _inner;
    private readonly string _hidden;

    public MaskedScriptSource(IScriptSource inner, string hiddenPath)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _hidden = PvfPath.Normalize(hiddenPath);
    }

    public bool TryRead(string path, out byte[] data)
    {
        if (string.Equals(PvfPath.Normalize(path), _hidden, StringComparison.OrdinalIgnoreCase))
        {
            data = null!;
            return false;
        }
        return _inner.TryRead(path, out data);
    }
}
