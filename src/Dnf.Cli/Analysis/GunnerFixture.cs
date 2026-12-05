using System.Diagnostics;
using System.Globalization;
using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-fixture:神枪手线 V1(本地回环"神枪手窗口验证台")的夹具挑选。只读本机数据、不联网,给回环假服(<c>dnf-netfake</c>)的第一个角色挑一套枪手夹具,
/// 由 <c>tools/play-gunner-loopback.sh</c> 在运行时取走、原样交给假服的 <c>--job / --level / --equip / --skill / --sp</c>:
/// <list type="bullet">
/// <item><b>一把枪</b>:这个职业能穿(<see cref="EquipRules.UsableBy"/>)、等级够得上、城镇与副本里每个动作都画得全(与 <c>gunner-check shoot / wire</c> 同一个候选逻辑
/// <see cref="GunnerShoot.DrawableWeapons"/>)、枪的种类是命令行点名的那一种(缺省左轮系,即枪资料表里的 0 号种类)的第一件。</item>
/// <item><b>技能</b>:登记表里这个职业的九条增益(五条限时增益 S21 到 S25、四条弹药制增益 S04 S05 S06 S10,与 <c>gunner-check buffs / wire</c> 同一份登记)与给弹药数加数的被动,
/// 等级取"主角等级下能学到的最高级"。主行只有 6 格(键 A S D F G H),九条要分两批放(<c>batch=1|2</c>,见 <see cref="Batches"/>);另一批里放不下的接着放扩展行
/// (槽 198 到 203,只显示、没有键),被动与再放不下的只进"已学"(槽 6 起,不占快捷格)。</item>
/// <item><b>等级</b>:缺省取"能解锁全部技能"的最低等级与 <see cref="FloorLevel"/>(魔法值才放得起各技能,与 <c>gunner-check wire</c> 同口径)里较大的一个,封顶是等级上限;
/// <c>--level N</c> 或 <c>level=N</c> 可以改,低于某条技能的解锁等级就报错(不悄悄少给)。</item>
/// </list>
/// 命令行:<c>--only-job 2|5</c>(必给)、<c>--level N</c>、<c>--dump &lt;文件&gt;</c>(把给假服的参数一行一个写进去,文件只有本人可读写)、
/// 位置参数 <c>gun=K</c>(枪的种类)、<c>batch=1|2</c>、<c>level=N</c>、<c>print</c>(把参数打印到终端)。<b>默认什么都不打印</b>:不给 <c>--dump</c> 与 <c>print</c> 就只做挑选与自检、打印个数。
/// <b>参数里是真实的物品号与技能号,只交给下游进程、只在终端看,不要抄进入库的文件、日志或文档。</b>终端汇总只有个数与枚举词。
/// 挑选与摆放都是不依赖游戏数据的纯函数(<see cref="Targets"/>、<see cref="ResolveLevel"/>、<see cref="Place"/>、<see cref="Assemble"/>、<see cref="Tokens"/>、
/// <see cref="Violations"/>、<see cref="ParseRequest"/>),测试用合成技能目录与合成物品直接驱动;只有 <see cref="Run"/> 读数据。
/// </summary>
internal static class GunnerFixture
{
    /// <summary>主行六格的第一个服务端槽号(键 A S D F G H)。</summary>
    internal const int MainRowFirstSlot = 0;

    /// <summary>主行格数。</summary>
    internal const int MainRowCells = 6;

    /// <summary>"只进已学、不占快捷格"的第一个服务端槽号。</summary>
    internal const int LearnedOnlyFirstSlot = 6;

    /// <summary>扩展行六格(只显示、没有键)的第一个服务端槽号。</summary>
    internal const int ExtensionRowFirstSlot = 198;

    /// <summary>扩展行格数。</summary>
    internal const int ExtensionRowCells = 6;

    /// <summary>武器的装备槽号(装备部位 <see cref="EquipmentParts.Weapon"/>)。</summary>
    internal const int WeaponSlot = EquipmentParts.Weapon;

    /// <summary>
    /// 给假服的剩余技能点:一个合成的四位数,只为了让底栏的 SP 数字有四位可看(排版是否溢出);不是任何游戏数据。
    /// </summary>
    internal const int FixtureSkillPoints = 1234;

    /// <summary>缺省主角等级的下限:与 <c>gunner-check wire</c> 同口径(魔法值才放得起各技能,低等级的魔法上限放不出其中好几条)。</summary>
    internal const int FloorLevel = GunnerWireCheck.WireHeroLevel;

    /// <summary>假服 <c>--skill</c> 能收的技能条数上限(与假服命令行的上限一致)。</summary>
    internal const int MaxSkillEntries = 255;

    /// <summary>被动的匿名号前缀:第一条叫 Pa,有第二条不同的就叫 Pb,依此类推。</summary>
    internal const string PassivePrefix = "P";

    /// <summary>九条增益的固定次序:五条限时增益在前、四条弹药制在后。</summary>
    internal static readonly string[] AllLabels = GunnerBuffsCheck.TimedLabels.Concat(GunnerBuffsCheck.AmmoLabels).ToArray();

    /// <summary>
    /// 两个批次放进主行六格的匿名号(按键 A S D F G H 的次序)。两批合起来覆盖九条:
    /// 批次 1 是五条限时增益加一条弹药制(同一批里就能看限时增益与弹药制叠加、S21 只在跳射、S24 看枪种、S22 S23 S25 不该变大);
    /// 批次 2 是四条弹药制(互斥与顶掉、重放补满)加两条有效果的限时增益(叠加)。没放进主行的接着放扩展行。
    /// </summary>
    internal static readonly string[][] Batches =
    {
        new[] { "S21", "S22", "S23", "S24", "S25", "S04" },
        new[] { "S04", "S05", "S06", "S10", "S21", "S24" },
    };

    /// <summary>位置参数里认得的键。</summary>
    internal const string TokenHelp = "gun=<种类> batch=<1|2> level=<等级> print";

    // ------------------------------------------------------------------ 命令行

    /// <summary>解析好的命令行。<see cref="Level"/> 为 0 表示缺省(由数据决定)。</summary>
    internal sealed record Request(int Job, int Level, int GunKind, int Batch, bool Print, string? DumpFile);

    /// <summary>
    /// 解析命令行(纯函数,在打开任何数据之前):职业只能是枪手 2 或女枪手 5;等级来自 <c>--level</c>(大于 1 才算给了:缺省值就是 1)或 <c>level=N</c>(1 到等级上限),两处都给且不一样是错;
    /// 位置参数只认 <see cref="TokenHelp"/> 里的键、每个至多一次。
    /// </summary>
    internal static Request ParseRequest(Options opts, IReadOnlyList<string> positional)
    {
        if (opts.JobFilter != JobCombatProfile.GunnerJob && opts.JobFilter != JobCombatProfile.FemaleGunnerJob)
        {
            throw new UserError("gunner-fixture 需要 --only-job 2(枪手)或 5(女枪手)");
        }
        int level = opts.HeroLevel > 1 ? opts.HeroLevel : 0;
        int gun = 0;
        int batch = 1;
        bool print = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string token in positional)
        {
            int eq = token.IndexOf('=');
            string key = eq < 0 ? token : token.Substring(0, eq);
            string value = eq < 0 ? string.Empty : token.Substring(eq + 1);
            if (!seen.Add(key))
            {
                throw new UserError("gunner-fixture 的位置参数 " + key + " 给了不止一次");
            }
            switch (key)
            {
                case "print" when eq < 0:
                    print = true;
                    break;
                case "gun":
                    gun = ParseWhole(key, value, 0, 99);
                    break;
                case "batch":
                    batch = ParseWhole(key, value, 1, Batches.Length);
                    break;
                case "level":
                {
                    int fromToken = ParseWhole(key, value, 1, Leveling.MaxLevel);
                    if (level != 0 && level != fromToken)
                    {
                        throw new UserError("gunner-fixture 的 --level 与 level= 给了不同的值");
                    }
                    level = fromToken;
                    break;
                }
                default:
                    throw new UserError("gunner-fixture 不认得位置参数 " + token + "(认得: " + TokenHelp + ")");
            }
        }
        return new Request(opts.JobFilter, level, gun, batch, print, opts.DumpFile);
    }

    private static int ParseWhole(string key, string value, int min, int max)
    {
        if (value.Length == 0 || value.Length > 4 || !value.All(char.IsAsciiDigit)
            || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) || parsed < min || parsed > max)
        {
            throw new UserError("gunner-fixture 的 " + key + "= 要写成 " + min.ToString(CultureInfo.InvariantCulture) + " 到 " + max.ToString(CultureInfo.InvariantCulture) + " 的整数");
        }
        return parsed;
    }

    // ------------------------------------------------------------------ 技能:登记、等级、摆放(纯逻辑)

    /// <summary>夹具要用的一条技能:匿名号(S21 等或被动的 Pa)、登记表里的技能号、技能目录里的定义、是不是被动。</summary>
    internal sealed record Target(string Label, int SkillId, SkillDef Def, bool Passive);

    /// <summary>摆好的一条技能:匿名号、服务端槽号、技能号与等级。</summary>
    internal readonly record struct Placement(string Label, int Slot, int SkillId, int Level);

    /// <summary>
    /// 按登记表与技能目录解出九条增益与被动(与 <see cref="GunnerWireCheck.FindPick"/> 同一份登记,按职业作用域各查 0x11 与 0x0d 两张表):
    /// 每个匿名号应恰好登记一条、技能目录里读得到;被动取弹药制配方持有物规格里的被动技能号(去重、不为 0、目录里读得到)。
    /// 不满足的写进 <paramref name="problems"/>(只含匿名号与个数),并跳过这一条。
    /// </summary>
    internal static List<Target> Targets(int job, IReadOnlyList<JobBuffEntry> buffs, IReadOnlyList<JobThrowEntry> throws, SkillCatalog catalog, List<string> problems)
    {
        var result = new List<Target>();
        foreach (string label in GunnerBuffsCheck.TimedLabels)
        {
            List<int> ids = buffs.Where(e => e.Job == job && e.Recipe.Label == label).Select(e => e.Recipe.SkillId).ToList();
            AddTarget(result, catalog, problems, label, ids, passive: false);
        }
        var passives = new List<int>();
        foreach (string label in GunnerBuffsCheck.AmmoLabels)
        {
            List<JobThrowEntry> found = throws.Where(e => e.Job == job && e.Recipe.Label == label).ToList();
            AddTarget(result, catalog, problems, label, found.Select(e => e.Recipe.SkillId).ToList(), passive: false);
            foreach (JobThrowEntry e in found)
            {
                int passive = e.Recipe.Holding?.PassiveSkillId ?? 0;
                if (passive > 0 && !passives.Contains(passive))
                {
                    passives.Add(passive);
                }
            }
        }
        for (int i = 0; i < passives.Count; i++)
        {
            AddTarget(result, catalog, problems, PassivePrefix + (char)('a' + i), new List<int> { passives[i] }, passive: true);
        }
        return result;
    }

    private static void AddTarget(List<Target> into, SkillCatalog catalog, List<string> problems, string label, List<int> ids, bool passive)
    {
        if (ids.Count != 1)
        {
            problems.Add(label + ":职业登记里应恰有一条(实际 " + ids.Count.ToString(CultureInfo.InvariantCulture) + " 条)");
            return;
        }
        SkillDef? def = catalog.Find(ids[0]);
        if (def == null)
        {
            problems.Add(label + ":技能目录里读不到");
            return;
        }
        into.Add(new Target(label, ids[0], def, passive));
    }

    /// <summary>第 1 级的解锁等级(技能目录里的 [required level])。</summary>
    internal static int UnlockLevel(SkillDef def) => SkillRules.RequiredHeroLevel(def, 1);

    /// <summary>
    /// 主角等级 <paramref name="heroLevel"/> 下这条技能能学到的最高级:可学上限(<see cref="GunnerBuffsCheck.LearnableLevels"/>)以内、
    /// 第 n 级的解锁等级(<see cref="SkillRules.RequiredHeroLevel"/>)不高于主角等级的最大 n;连第 1 级都学不了是 0。
    /// </summary>
    internal static int HighestLevelAt(SkillDef def, int heroLevel)
    {
        int cap = GunnerBuffsCheck.LearnableLevels(def);
        int best = 0;
        for (int n = 1; n <= cap; n++)
        {
            if (SkillRules.RequiredHeroLevel(def, n) <= heroLevel)
            {
                best = n;
            }
        }
        return best;
    }

    /// <summary>缺省主角等级:"能解锁全部技能"的最低等级与 <see cref="FloorLevel"/> 里较大的一个。</summary>
    internal static int DefaultLevel(IReadOnlyList<Target> targets)
    {
        int level = FloorLevel;
        foreach (Target target in targets)
        {
            level = Math.Max(level, UnlockLevel(target.Def));
        }
        return level;
    }

    /// <summary>
    /// 定主角等级:命令行给了(<paramref name="requested"/> 大于 0)就用它,否则 <see cref="DefaultLevel"/>。超过等级上限、或低于某条技能第 1 级的解锁等级都写进
    /// <paramref name="problems"/>(超限只写一句;低的逐条写匿名号)。
    /// </summary>
    internal static int ResolveLevel(int requested, IReadOnlyList<Target> targets, List<string> problems)
    {
        int level = requested > 0 ? requested : DefaultLevel(targets);
        if (level > Leveling.MaxLevel)
        {
            problems.Add("夹具需要的主角等级超过了等级上限");
        }
        foreach (Target target in targets)
        {
            if (HighestLevelAt(target.Def, level) < 1)
            {
                problems.Add(target.Label + ":第 1 级的解锁等级高于主角等级");
            }
        }
        return level;
    }

    /// <summary>
    /// 摆放:批次 <paramref name="batch"/>(1 起)的六个匿名号依次进主行(槽 0 起);九条里没进主行的按固定次序接着放扩展行(槽 198 起,至多六格);
    /// 被动与再放不下的只进"已学"(槽 6 起)。每条的等级是 <see cref="HighestLevelAt"/>。同一条技能只出现一次;<paramref name="targets"/> 里缺的匿名号跳过(主行不留空格)。
    /// <paramref name="extensionCells"/> 是扩展行能放几格(缺省六格;九条里没进主行的至多四条,放得下,这个参数只为让测试能走到"扩展行放不下"的那条退路)。
    /// </summary>
    internal static List<Placement> Place(int batch, IReadOnlyList<Target> targets, int heroLevel, int extensionCells = ExtensionRowCells)
    {
        var byLabel = new Dictionary<string, Target>(StringComparer.Ordinal);
        foreach (Target target in targets)
        {
            byLabel[target.Label] = target;
        }
        var placements = new List<Placement>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        int cell = 0;
        foreach (string label in Batches[batch - 1])
        {
            if (cell < MainRowCells && byLabel.TryGetValue(label, out Target? target) && placed.Add(label))
            {
                placements.Add(new Placement(label, MainRowFirstSlot + cell, target.SkillId, HighestLevelAt(target.Def, heroLevel)));
                cell++;
            }
        }
        int extension = 0;
        int learned = 0;
        foreach (string label in AllLabels)
        {
            if (placed.Contains(label) || !byLabel.TryGetValue(label, out Target? target))
            {
                continue;
            }
            placed.Add(label);
            int slot = extension < extensionCells ? ExtensionRowFirstSlot + extension++ : LearnedOnlyFirstSlot + learned++;
            placements.Add(new Placement(label, slot, target.SkillId, HighestLevelAt(target.Def, heroLevel)));
        }
        foreach (Target target in targets)
        {
            if (placed.Add(target.Label))
            {
                placements.Add(new Placement(target.Label, LearnedOnlyFirstSlot + learned++, target.SkillId, HighestLevelAt(target.Def, heroLevel)));
            }
        }
        placements.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return placements;
    }

    // ------------------------------------------------------------------ 整套夹具与给假服的参数(纯逻辑)

    /// <summary>整套夹具:职业、主角等级、枪的种类、枪的物品号、批次、摆好的技能(按槽号升序)与剩余技能点。</summary>
    internal sealed record Plan(int Job, int Level, int GunKind, long WeaponItem, int Batch, IReadOnlyList<Placement> Skills, int SkillPoints);

    /// <summary>把挑好的东西装配成整套夹具;剩余技能点固定是 <see cref="FixtureSkillPoints"/>。</summary>
    internal static Plan Assemble(Request request, int level, long weaponItem, IReadOnlyList<Target> targets)
    {
        return new Plan(request.Job, level, request.GunKind, weaponItem, request.Batch, Place(request.Batch, targets, level), FixtureSkillPoints);
    }

    /// <summary>
    /// 给假服的参数记号(一个记号一项,<c>--skill</c> 按槽号升序):<c>--job J --level L --equip 10=&lt;物品号&gt; --skill &lt;槽&gt;=&lt;技能号&gt;:&lt;等级&gt; … --sp &lt;点数&gt;</c>。
    /// 里面是真实的物品号与技能号:只交给下游进程,不打印、不入库。
    /// </summary>
    internal static List<string> Tokens(Plan plan)
    {
        var tokens = new List<string>
        {
            "--job", Num(plan.Job),
            "--level", Num(plan.Level),
            "--equip", Num(WeaponSlot) + "=" + plan.WeaponItem.ToString(CultureInfo.InvariantCulture),
        };
        foreach (Placement skill in plan.Skills.OrderBy(p => p.Slot))
        {
            tokens.Add("--skill");
            tokens.Add(Num(skill.Slot) + "=" + Num(skill.SkillId) + ":" + Num(skill.Level));
        }
        tokens.Add("--sp");
        tokens.Add(Num(plan.SkillPoints));
        return tokens;
    }

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 自检:整套夹具是否都落在假服命令行能收的范围里(职业 0 到 10、等级 1 到 99、武器物品号 1 到 4294967295、技能槽 0 到 255 且不重复、技能号 1 到 255、技能等级 0 到 255、
    /// 条数不超过 <see cref="MaxSkillEntries"/>、剩余技能点 0 到 65535;有技能才可以带剩余技能点)和本命令自己的摆放规则(主行 0 到 5、扩展行 198 到 203、已学 6 到 197;同一技能号只出现一次)。
    /// 返回违规说明(空表 = 都合格);说明里只有项名与个数,不含号码。
    /// </summary>
    internal static List<string> Violations(Plan plan)
    {
        var bad = new List<string>();
        if (plan.Job < 0 || plan.Job > 10)
        {
            bad.Add("职业超出假服的范围");
        }
        if (plan.Level < 1 || plan.Level > 99)
        {
            bad.Add("等级超出假服的范围");
        }
        if (plan.WeaponItem < 1 || plan.WeaponItem > uint.MaxValue)
        {
            bad.Add("武器物品号超出假服的范围");
        }
        if (plan.SkillPoints < 0 || plan.SkillPoints > ushort.MaxValue)
        {
            bad.Add("剩余技能点超出假服的范围");
        }
        if (plan.Skills.Count > MaxSkillEntries)
        {
            bad.Add("技能条数超出假服的上限");
        }
        if (plan.SkillPoints != 0 && plan.Skills.Count == 0)
        {
            bad.Add("没有技能却带了剩余技能点(假服不收)");
        }
        if (plan.Skills.Select(s => s.Slot).Distinct().Count() != plan.Skills.Count)
        {
            bad.Add("技能槽号有重复");
        }
        if (plan.Skills.Select(s => s.SkillId).Distinct().Count() != plan.Skills.Count)
        {
            bad.Add("同一条技能放了不止一次");
        }
        foreach (Placement skill in plan.Skills)
        {
            if (skill.Slot < 0 || skill.Slot > 255)
            {
                bad.Add(skill.Label + ":槽号超出假服的范围");
            }
            else if (!InMainRow(skill.Slot) && !InExtensionRow(skill.Slot) && !InLearnedOnly(skill.Slot))
            {
                bad.Add(skill.Label + ":槽号不在主行、扩展行与已学三段里");
            }
            if (skill.SkillId < 1 || skill.SkillId > 255)
            {
                bad.Add(skill.Label + ":技能号超出假服的范围");
            }
            if (skill.Level < 0 || skill.Level > 255)
            {
                bad.Add(skill.Label + ":技能等级超出假服的范围");
            }
            if (skill.Level < 1)
            {
                bad.Add(skill.Label + ":等级为 0(没学会)");
            }
        }
        return bad;
    }

    private static bool InMainRow(int slot) => slot >= MainRowFirstSlot && slot < MainRowFirstSlot + MainRowCells;

    private static bool InExtensionRow(int slot) => slot >= ExtensionRowFirstSlot && slot < ExtensionRowFirstSlot + ExtensionRowCells;

    private static bool InLearnedOnly(int slot) => slot >= LearnedOnlyFirstSlot && slot < ExtensionRowFirstSlot;

    /// <summary>
    /// 终端汇总的几行(只有个数与枚举词,没有任何号码、等级与名字):技能共几条、主行几格、扩展行几格、只进已学几条、其中被动几条;批次;主角等级的来源词(默认 / 命令行)。
    /// </summary>
    internal static IEnumerable<string> Describe(Plan plan, int passives, bool levelFromRequest)
    {
        int main = plan.Skills.Count(s => InMainRow(s.Slot));
        int extension = plan.Skills.Count(s => InExtensionRow(s.Slot));
        int learned = plan.Skills.Count(s => InLearnedOnly(s.Slot));
        yield return "夹具:职业 " + plan.Job + ",批次 " + plan.Batch + ",主角等级来自" + (levelFromRequest ? "命令行" : "缺省规则");
        yield return "  武器 1 把(枪的种类 " + plan.GunKind + ");技能 " + plan.Skills.Count + " 条(主行 " + main + " 格、扩展行 " + extension + " 格、只进已学 " + learned + " 条,其中被动 " + passives + " 条)";
    }

    // ------------------------------------------------------------------ 解析成整套夹具(读已经打开的数据)

    /// <summary>
    /// 与 <see cref="GunnerShoot.DrawableWeapons"/> 同一个筛法,多一层保护:候选里有一件的外观图读不出来(<see cref="DnfFormatException"/>)时,整批筛法会抛出去;
    /// 这里改成一件一件筛,读不出的那件算"能穿、画不出来"(外观链读它也是读不出、画不出),其余照常;没有读不出的就是整批筛一次的结果,件数与挑选一致。
    /// 一件一件筛要重复读动作集合,只在出了格式错误的情形下才走。
    /// </summary>
    internal static Dictionary<int, ItemInfo> DrawableWeapons(DnfAssets assets, List<ItemInfo> gear, JobCombatProfile profile, AvatarOutfit baseOutfit, out int usable, out int drawable)
    {
        try
        {
            return GunnerShoot.DrawableWeapons(assets, gear, profile, baseOutfit, out usable, out drawable);
        }
        catch (DnfFormatException)
        {
            var result = new Dictionary<int, ItemInfo>();
            usable = 0;
            drawable = 0;
            foreach (ItemInfo item in gear)
            {
                try
                {
                    Dictionary<int, ItemInfo> one = GunnerShoot.DrawableWeapons(assets, new List<ItemInfo> { item }, profile, baseOutfit, out int itemUsable, out int itemDrawable);
                    usable += itemUsable;
                    drawable += itemDrawable;
                    foreach (KeyValuePair<int, ItemInfo> pair in one)
                    {
                        result.TryAdd(pair.Key, pair.Value);                    // 目录里的第一件
                    }
                }
                catch (DnfFormatException)
                {
                    if (item.Part == EquipmentParts.Weapon && EquipRules.UsableBy(item, profile.Job))
                    {
                        usable++;
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// 主角等级 <paramref name="level"/> 下穿得上的候选:装备类、<see cref="ItemInfo.MinimumLevel"/> 不高于主角等级(等于也算);空项与非装备跳过,保持原有次序。
    /// 职业能不能穿由后面的 <see cref="GunnerShoot.DrawableWeapons"/> 再筛。
    /// </summary>
    internal static List<ItemInfo> GearAt(IEnumerable<ItemInfo?> items, int level)
    {
        var gear = new List<ItemInfo>();
        foreach (ItemInfo? item in items)
        {
            if (item != null && item.IsEquipment && item.MinimumLevel <= level)
            {
                gear.Add(item);
            }
        }
        return gear;
    }

    /// <summary>
    /// <see cref="Resolve"/> 的结果:整套夹具(有问题时为 null)、这一等级下能穿与画得全的武器件数、被动条数、问题清单(只含项名、匿名号与个数)。
    /// </summary>
    internal sealed record Resolved(Plan? Plan, int Usable, int Drawable, int Passives, IReadOnlyList<string> Problems);

    /// <summary>
    /// 在已经打开的数据上挑出整套夹具:职业档案与基础外观、枪资料表里有这种枪(<paramref name="table"/> 为 null 表示读不出)、九条增益与被动(<see cref="Targets"/>;<paramref name="skills"/> 为 null 表示技能目录读不出)、
    /// 主角等级(<see cref="ResolveLevel"/>)、这一等级下穿得上(<see cref="ItemInfo.MinimumLevel"/> 不高于主角等级)的候选里与 <c>gunner-check shoot / wire</c> 同一个筛法
    /// (<see cref="GunnerShoot.DrawableWeapons"/>)挑出的这种枪,最后装配并自检(<see cref="Violations"/>)。任何一步有问题就继续尽量多查、把问题都收齐,不产出整套夹具。
    /// </summary>
    internal static Resolved Resolve(Request request, DnfAssets assets, GameData data, GunInfoTable? table, SkillCatalog? skills,
        IReadOnlyList<JobBuffEntry> buffs, IReadOnlyList<JobThrowEntry> throws)
    {
        var problems = new List<string>();
        int job = request.Job;
        JobCombatProfile? profile = JobCombatProfile.For(job);
        AvatarOutfit? baseOutfit = profile?.CreateBaseOutfit(assets);
        if (profile == null || baseOutfit == null)
        {
            problems.Add("职业 " + job + " 没有档案或基础外观读不出");
        }
        if (table == null)
        {
            problems.Add("枪资料表读不出");
        }
        else if (table.Row(request.GunKind) == null)
        {
            problems.Add("枪资料表里没有命令行点名的这种枪");
        }

        List<Target> targets = new List<Target>();
        if (skills == null)
        {
            problems.Add("技能目录读不出");
        }
        else
        {
            targets = Targets(job, buffs, throws, skills, problems);
        }
        int level = ResolveLevel(request.Level, targets, problems);
        int passives = targets.Count(t => t.Passive);

        long weapon = 0;
        int usable = 0;
        int drawable = 0;
        if (profile != null && baseOutfit != null && problems.Count == 0)
        {
            var catalog = new ItemCatalog(data);
            List<ItemInfo> gear = GearAt(catalog.EquipmentCodes().Select(catalog.Get), level);
            Dictionary<int, ItemInfo> weapons = DrawableWeapons(assets, gear, profile, baseOutfit, out usable, out drawable);
            if (weapons.TryGetValue(request.GunKind, out ItemInfo? chosen))
            {
                weapon = chosen.Code;
            }
            else
            {
                problems.Add("没有这个职业在该等级下能穿、副本里每个动作都画得全的这种枪(能穿 " + usable + " 把,画得全 " + drawable + " 把)");
            }
        }

        Plan? plan = null;
        if (problems.Count == 0)
        {
            plan = Assemble(request, level, weapon, targets);
            problems.AddRange(Violations(plan));
            if (problems.Count > 0)
            {
                plan = null;
            }
        }
        return new Resolved(plan, usable, drawable, passives, problems);
    }

    // ------------------------------------------------------------------ 入口(读本机数据)

    public static int Run(DnfLocation loc, Options opts, IReadOnlyList<string> positional)
    {
        Request request = ParseRequest(opts, positional);
        var watch = Stopwatch.StartNew();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        GunInfoTable? table = null;
        try
        {
            table = data.GunInfo;
        }
        catch (DnfFormatException)
        {
            table = null;                                                           // Resolve 会把"枪资料表读不出"记成问题
        }
        SkillCatalog? skills;
        try
        {
            skills = SkillCatalog.Load(data, request.Job);
        }
        catch (DnfFormatException)
        {
            skills = null;                                                          // Resolve 会把"技能目录读不出"记成问题
        }
        Resolved resolved = Resolve(request, assets, data, table, skills, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows);
        return Report(request, resolved, watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 把 <see cref="Resolve"/> 的结果写到终端并给出退出码:没有整套夹具时逐条 <c>  [失败] …</c>、再一行 <c>夹具没有生成(N 项问题,用时 X 秒)</c>、退出码 1(这时不写 <c>--dump</c> 文件、不打印参数);
    /// 有整套夹具时是 <see cref="Describe"/> 的两行、能穿与画得全的件数,<c>--dump</c> 给了就写文件并说一句个数,<c>print</c> 给了才把参数打印出来,最后 <c>夹具完成(用时 X 秒)</c>、退出码 0。
    /// 默认不打印任何物品号、技能号与等级。
    /// </summary>
    internal static int Report(Request request, Resolved resolved, string elapsed)
    {
        Plan? plan = resolved.Plan;
        if (plan == null)
        {
            foreach (string problem in resolved.Problems)
            {
                Console.WriteLine("  [失败] " + problem);
            }
            Console.WriteLine("夹具没有生成(" + resolved.Problems.Count + " 项问题,用时 " + elapsed + " 秒)");
            return 1;
        }

        foreach (string line in Describe(plan, resolved.Passives, request.Level > 0))
        {
            Console.WriteLine(line);
        }
        Console.WriteLine("  能穿 " + resolved.Usable + " 把、画得全 " + resolved.Drawable + " 把(这一等级下)");
        List<string> tokens = Tokens(plan);
        if (request.DumpFile != null)
        {
            WriteTokens(request.DumpFile, tokens);
            Console.WriteLine("已写入给假服的参数 " + tokens.Count + " 项(文件里是真实的物品号与技能号,只交给下游进程,不要抄进入库的文件)");
        }
        if (request.Print)
        {
            Console.WriteLine(string.Join(" ", tokens));
        }
        Console.WriteLine("夹具完成(用时 " + elapsed + " 秒)");
        return 0;
    }

    /// <summary>
    /// 把参数记号一行一个写进文件(UTF-8、无 BOM、行尾 LF);在 Unix 上建文件时就只给本人读写,免得里面的真实号码被别的账号看到。已有同名文件会被覆盖。
    /// </summary>
    internal static void WriteTokens(string path, IReadOnlyList<string> tokens)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using var stream = new FileStream(path, options);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (string token in tokens)
        {
            writer.WriteLine(token);
        }
    }
}
