using System.Globalization;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using static Dnf.Cli.Analysis.GunnerStatusCheck;
using static Dnf.Play.Tests.GunnerStatusJobKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条(MS-1 验收的检查命令缝隙 C025、C027、C028、C029、C031):<c>gunner-check status</c> 里"一个职业的登记核对与量纲抽查"(<see cref="GunnerStatusCheck.PlanJob"/>)
/// 与"一个(职业 × 枪)格子的整套核对入口"(<see cref="GunnerStatusCheck.StatusGun"/>)在合成登记表与合成技能目录上整条跑通,终端输出用 <see cref="Console.SetOut"/> 临时截取。规则:
/// (1) 登记表与技能目录都齐的职业:要放的技能是 S33、S05 各一个(先眩晕后冰冻,等级 = 可学等级个数,S05 是弹药制),几率列取样来源每个等级一条,
/// 打印两行"量纲抽查"——带槽的等级个数就是可学等级个数(等级从 1 数起,从 0 起会把第 1 级的重复算进去),每条抽查三条判据,核对项合计 8 项;
/// (2) 登记表里有、技能目录里没有(或登记表里没有)的技能记一条失败、不抽查、不抛异常,别的技能不受牵连;别的职业与别的匿名号的登记项不算;
/// (3) 联网主角会话造不出的格子记一条失败就返回,不继续采样。
/// 放在 <see cref="GlobalStateCollection"/>:截取控制台改的是全进程的 <see cref="Console.Out"/>。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerStatusJobPlanTests
{
    private const string Who = "职业 2";

    private const string StunLine = "  S33 量纲抽查:带眩晕槽的等级 3 个,几率读数都在百分数范围内:是,持续读数都为正:是";

    private const string FreezeLine = "  S05 量纲抽查:带冰冻槽的等级 3 个,几率读数都在百分数范围内:是,持续读数都为正:是";

    private static string[] Capture(Action action)
    {
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            action();
            return writer.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static (JobPlan Plan, GunnerShoot.Tally Tally, string[] Lines) Plan(IReadOnlyList<JobRecipeEntry> recipes, IReadOnlyList<JobThrowEntry> throws, SkillCatalog catalog,
        Func<string, GunnerWireCheck.Pick> findPick = null)
    {
        var tally = new GunnerShoot.Tally();
        JobPlan plan = null;
        string[] lines = Capture(() => plan = PlanJob(Who, Job, recipes, throws, catalog, findPick ?? FindPickIn(Job, throws, catalog), tally));
        return (plan, tally, lines);
    }

    private static SkillCatalog Catalog(params SkillDef[] defs) => new SkillCatalog(Job, defs);

    // ------------------------------------------------------------------ 都齐

    [Fact]
    public void AFullyRegisteredJobYieldsBothPicksSixChanceSourcesAndOneDimensionLineForEach()
    {
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, new[] { FreezeEntry() }, Catalog(Def(StunSkill), Def(FreezeSkill)));

        // 两行抽查先眩晕后冰冻,带槽的等级个数 3 = 可学等级个数(等级从 1 数起:从 0 起会把第 1 级重复算一次变成 4 个),也不能少一行
        Assert.Equal(new[] { StunLine, FreezeLine }, lines);
        Assert.Equal((8, 0), (tally.Checks, tally.Failures));                                              // 眩晕登记 1 + 抽查 3 + 冰冻登记 1 + 抽查 3:少一项判据就变
        Assert.Equal(new[] { "S33", "S05" }, plan.Picks.Select(p => p.Label).ToArray());
        Assert.Equal(new[] { StunSkill, FreezeSkill }, plan.Picks.Select(p => p.SkillId).ToArray());
        Assert.Equal(new[] { 3, 3 }, plan.Picks.Select(p => p.Level).ToArray());                           // 学到的等级 = 可学等级个数
        Assert.Equal(new[] { false, true }, plan.Picks.Select(p => p.Ammo).ToArray());                     // S33 不是弹药制,S05 是
        Assert.Equal(
            new[] { ("S33", 1, 100), ("S33", 2, 250), ("S33", 3, 500), ("S05", 1, 100), ("S05", 2, 250), ("S05", 3, 500) },
            plan.ChanceSources.Select(c => (c.Label, c.Level, c.RawColumn)).ToArray());                    // 取样来源:每个等级一条、先眩晕后冰冻、原始列值取各级自己的
    }

    [Fact]
    public void TheDimensionLinesCarryTheNumberOfLevelsThatReallyFoldIntoASlotAndTheirOwnVerdicts()
    {
        // 只有 2 级、第 2 级几率列为 0(折不出槽):带槽的等级是 1 个而不是可学等级数 2;几率读数越界(列值 5000 → 500%)与持续为 0 各自把"是"换成"否"
        int[][] rows = { new[] { 100, 3, 700 }, new[] { 0, 4, 800 } };
        (_, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, new[] { FreezeEntry() }, Catalog(Def(StunSkill, rows), Def(FreezeSkill, new[] { new[] { 5000, 3, 0 } })));
        Assert.Equal("  S33 量纲抽查:带眩晕槽的等级 1 个,几率读数都在百分数范围内:是,持续读数都为正:是", lines[0]);
        Assert.Equal("  S05 量纲抽查:带冰冻槽的等级 1 个,几率读数都在百分数范围内:否,持续读数都为正:否", lines[1]);
        Assert.Equal(2, tally.Failures);                                                                   // 冰冻那一行的"几率不在范围内""持续不为正"各记一条失败
    }

    // ------------------------------------------------------------------ 缺一半、缺别的职业、缺别的匿名号

    [Fact]
    public void AStunSkillRegisteredButMissingFromTheCatalogIsOneFailureNotSampledAndNeverCrashes()
    {
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, new[] { FreezeEntry() }, Catalog(Def(FreezeSkill)));
        Assert.Equal(new[] { "  [失败] 职业 2 S33 在登记表或技能目录里找不到", FreezeLine }, lines);   // 不抽查眩晕、不抛异常,冰冻照常
        Assert.Equal((5, 1), (tally.Checks, tally.Failures));                                              // 眩晕登记 1(失败) + 冰冻登记 1 + 抽查 3
        Assert.Equal(new[] { "S05" }, plan.Picks.Select(p => p.Label).ToArray());
        Assert.Equal(new[] { "S05" }, plan.ChanceSources.Select(c => c.Label).Distinct().ToArray());
    }

    [Fact]
    public void AStunSkillThatIsNotRegisteredAtAllIsOneFailureWhateverTheCatalogHas()
    {
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(Array.Empty<JobRecipeEntry>(), new[] { FreezeEntry() }, Catalog(Def(StunSkill), Def(FreezeSkill)));
        Assert.Equal(new[] { "  [失败] 职业 2 S33 在登记表或技能目录里找不到", FreezeLine }, lines);
        Assert.Equal((5, 1), (tally.Checks, tally.Failures));
        Assert.Equal(new[] { "S05" }, plan.Picks.Select(p => p.Label).ToArray());
    }

    [Fact]
    public void AFreezeSkillThatCannotBeFoundIsOneFailureAndTheStunPartIsUnaffected()
    {
        // 登记表有 S05、技能目录没有它的定义:找要放的技能给 null → 记一条失败,不抽查冰冻
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, new[] { FreezeEntry() }, Catalog(Def(StunSkill)));
        Assert.Equal(new[] { StunLine, "  [失败] 职业 2 S05 在登记表或技能目录里找不到" }, lines);
        Assert.Equal((5, 1), (tally.Checks, tally.Failures));                                              // 眩晕登记 1 + 抽查 3 + 冰冻登记 1(失败):少记那一条就变成 4 项 0 失败
        Assert.Equal(new[] { "S33" }, plan.Picks.Select(p => p.Label).ToArray());
        Assert.Equal(new[] { "S33" }, plan.ChanceSources.Select(c => c.Label).Distinct().ToArray());
    }

    [Fact]
    public void AJobWithNeitherSkillRegisteredRecordsTwoFailuresAndPicksNothing()
    {
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(Array.Empty<JobRecipeEntry>(), Array.Empty<JobThrowEntry>(), Catalog());
        Assert.Equal(new[] { "  [失败] 职业 2 S33 在登记表或技能目录里找不到", "  [失败] 职业 2 S05 在登记表或技能目录里找不到" }, lines);
        Assert.Equal((2, 2), (tally.Checks, tally.Failures));
        Assert.Empty(plan.Picks);
        Assert.Empty(plan.ChanceSources);
    }

    [Fact]
    public void RegistrationsOfAnotherJobOrUnderAnotherLabelAreNotThisJobsStunOrFreeze()
    {
        // 别的职业(5)登记的 S33 与 S05、本职业登记在别的匿名号(S34、S06)名下的:都不算本职业的
        JobRecipeEntry[] recipes = { StunEntry(job: 5), StunEntry(label: "S34") };
        JobThrowEntry[] throws = { FreezeEntry(job: 5), FreezeEntry(label: "S06") };
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(recipes, throws, Catalog(Def(StunSkill), Def(FreezeSkill)));
        Assert.Equal(new[] { "  [失败] 职业 2 S33 在登记表或技能目录里找不到", "  [失败] 职业 2 S05 在登记表或技能目录里找不到" }, lines);
        Assert.Equal((2, 2), (tally.Checks, tally.Failures));
        Assert.Empty(plan.Picks);
    }

    [Fact]
    public void TheFreezeHoldingIsTakenFromThisJobsEntryUnderTheFreezeLabelOnly()
    {
        // 找要放的技能给了 S05 的技能,但登记表里没有本职业、匿名号 S05 的持有物规格(只有别的职业的、别的匿名号的):不抽查冰冻、也不记失败(没有可折的列)
        var pick = new GunnerWireCheck.Pick { Label = "S05", SkillId = FreezeSkill, Level = 3, Ammo = true };
        JobThrowEntry[] throws = { FreezeEntry(job: 5), FreezeEntry(label: "S06") };
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, throws, Catalog(Def(StunSkill), Def(FreezeSkill)), _ => pick);
        Assert.Equal(new[] { StunLine }, lines);
        Assert.Equal((5, 0), (tally.Checks, tally.Failures));                                              // 眩晕登记 1 + 抽查 3 + 冰冻登记 1
        Assert.Equal(new[] { "S33", "S05" }, plan.Picks.Select(p => p.Label).ToArray());                   // 要放的技能照加
        Assert.Equal(new[] { "S33" }, plan.ChanceSources.Select(c => c.Label).Distinct().ToArray());       // 没有持有物规格就没有冰冻的取样来源
    }

    [Fact]
    public void AFreezePickWhoseSkillIsNotInTheCatalogIsKeptButNotSampled()
    {
        // 找要放的技能给了一个技能目录里没有的技能号的 S05:要放的技能保留,不抽查冰冻(没有技能数据可取列)、不抛异常
        var pick = new GunnerWireCheck.Pick { Label = "S05", SkillId = AbsentSkill, Level = 3, Ammo = true };
        (JobPlan plan, GunnerShoot.Tally tally, string[] lines) = Plan(new[] { StunEntry() }, new[] { FreezeEntry() }, Catalog(Def(StunSkill)), _ => pick);
        Assert.Equal(new[] { StunLine }, lines);
        Assert.Equal((5, 0), (tally.Checks, tally.Failures));
        Assert.Equal(new[] { "S33", "S05" }, plan.Picks.Select(p => p.Label).ToArray());
        Assert.Equal(new[] { "S33" }, plan.ChanceSources.Select(c => c.Label).Distinct().ToArray());
    }

    // ------------------------------------------------------------------ 联网主角会话造不出

    [Fact]
    public void ASessionThatCannotBeBuiltIsOneFailureAndTheSamplingNeverStarts()
    {
        var rig = new GunnerWireCheck.Rig { Job = Job, Row = new GunInfoRow(7, Array.Empty<int>(), Array.Empty<string>()) };
        var tally = new GunnerShoot.Tally();
        int prepared = 0;
        string[] lines = Capture(() => StatusGun(rig, new List<GunnerWireCheck.Pick>(), true, new List<RoomMonsterSpawn>(), Array.Empty<ChanceColumnSource>(), tally, r =>
        {
            prepared++;
            Assert.Same(rig, r);                                                                           // 准备的是这个格子自己的会话
            return false;
        }));
        Assert.Equal(1, prepared);
        Assert.Equal((1, 1), (tally.Checks, tally.Failures));                                              // 恰一条失败,没有继续采样(继续的话会因没有会话再多出失败或异常)
        Assert.Equal(new[] { "  [失败] 职业 2 枪 7 的联网主角会话造不出" }, lines);                          // 也没有打印任何结果行
    }

    // ------------------------------------------------------------------ 职业档案与基础外观(命令入口读本机数据的那一步,抽成 JobReadable)

    [Fact]
    public void AJobIsReadableOnlyWhenBothItsProfileAndItsBaseOutfitAreThereAndEachMissingHalfIsOneFailure()
    {
        object present = new object();
        var cases = new (object Profile, object Outfit, bool Ready)[]
        {
            (present, present, true),                                                                      // 都在:通过(也计一项)
            (present, null, false),                                                                        // 只缺外观
            (null, present, false),                                                                        // 只缺档案
            (null, null, false),                                                                           // 两个都缺
        };
        foreach ((object profile, object outfit, bool ready) in cases)
        {
            var tally = new GunnerShoot.Tally();
            bool result = !ready;
            string[] lines = Capture(() => result = JobReadable(Who, profile, outfit, tally));
            Assert.Equal(ready, result);                                                                   // 返回值就是调用方"往下核对还是停手"
            Assert.Equal((1, ready ? 0 : 1), (tally.Checks, tally.Failures));                              // 无论如何计一项;缺哪个都是恰一条失败
            Assert.Equal(ready ? Array.Empty<string>() : new[] { "  [失败] 职业 2 没有档案或基础外观读不出" }, lines);
        }
    }
}
