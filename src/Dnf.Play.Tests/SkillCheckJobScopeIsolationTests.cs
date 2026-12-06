using Dnf.Cli.Analysis;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>skill-check</c> 第 11 项里"职业作用域隔离自检"的判定逻辑 <see cref="SkillCheck.CheckJobScopeIsolation"/>
/// (神枪手线 M5a 接力:原先它是 <c>ReportCrossJobRecipes</c> 里夹在读真 PVF 的代码中间的一段循环,只有本机数据的命令跑得到;
/// 抽成不读游戏数据的函数之后,每个分支都能用合成登记表与假的"已实现"判断单测)。
/// 技能号全是编的(九十多万一带),与真实数据无关;期望值都是手算的:数"首职业专属号"有几个、这个职业自己登记过其中几个。
/// </summary>
public sealed class SkillCheckJobScopeIsolationTests
{
    private const int Other = 3;       // 一个非首职业
    private const int Another = 4;     // 另一个非首职业
    private const int Owner = 7;       // 在合成登记表里自己登记了一个号的职业

    private const int P1 = 910001;     // 首职业的普通配方号
    private const int P2 = 910002;
    private const int ClassBuff = 910011;
    private const int Guard = 910021;
    private const int Throw = 910031;
    private const int SharedBuff = 910041;

    private static SkillRecipe Plain(int id) => SkillRecipes.GunnerAttackS33(id);

    private static BuffRecipe Buff(int id) => SkillRecipes.GunnerBuffS21(id);

    private static GuardRecipe GuardOf(int id) => new GuardRecipe(id, 0, 0, 0, 1, 2, 3);

    private static ThrowRecipe ThrowOf(int id) => SkillRecipes.GunnerHoldingS04(id, id + 100000);

    /// <summary>只回答"是"的号集合(不依赖职业)。</summary>
    private static Func<int, int, bool> Only(params int[] ids) => (job, id) => ids.Contains(id);

    private static readonly Func<int, int, bool> Everything = (job, id) => true;

    private static (int JobsChecked, int Violations) Run(IEnumerable<int> jobs, SkillRecipes recipes, Func<int, int, bool> isImplemented)
    {
        return SkillCheck.CheckJobScopeIsolation(jobs, recipes, isImplemented);
    }

    private static SkillRecipes Empty() => new SkillRecipes(Array.Empty<SkillRecipe>());

    // ------------------------------------------------------------------ 数职业

    [Fact]
    public void EveryJobInTheListIsCountedAndAnEmptyListChecksNothing()
    {
        Assert.Equal((3, 0), Run(new[] { Other, Another, 9 }, Empty(), Only(SkillIds.BackStep, SkillIds.QuickStand)));
        Assert.Equal((1, 0), Run(new[] { Other }, Empty(), Only(SkillIds.BackStep, SkillIds.QuickStand)));
        Assert.Equal((0, 0), Run(Array.Empty<int>(), Empty(), Everything));
    }

    // ------------------------------------------------------------------ 基类共享项(后跳、倒地起身、全部基类增益):缺任何一项记一处,一个职业最多一处

    [Theory]
    [InlineData(true, true, true, 0)]
    [InlineData(false, true, true, 1)]      // 只缺后跳
    [InlineData(true, false, true, 1)]      // 只缺倒地起身
    [InlineData(true, true, false, 1)]      // 只缺那个基类增益
    [InlineData(false, false, false, 1)]    // 三项都缺也只记一处
    public void AMissingSharedBaseAbilityCountsOncePerJob(bool backStep, bool quickStand, bool buff, int expected)
    {
        SkillRecipes recipes = new SkillRecipes(Array.Empty<SkillRecipe>(), buffs: new[] { Buff(SharedBuff) });
        var present = new List<int>();
        if (backStep) present.Add(SkillIds.BackStep);
        if (quickStand) present.Add(SkillIds.QuickStand);
        if (buff) present.Add(SharedBuff);
        Assert.Equal((1, expected), Run(new[] { Other }, recipes, Only(present.ToArray())));
    }

    [Fact]
    public void TheSharedAbilitiesAreCheckedForTheFirstJobToo()
    {
        SkillRecipes recipes = new SkillRecipes(Array.Empty<SkillRecipe>(), buffs: new[] { Buff(SharedBuff) });
        Assert.Equal((1, 0), Run(new[] { EquipRules.SwordmanJob }, recipes, Only(SkillIds.BackStep, SkillIds.QuickStand, SharedBuff)));
        Assert.Equal((1, 1), Run(new[] { EquipRules.SwordmanJob }, recipes, Only(SkillIds.BackStep, SkillIds.QuickStand)));
        Assert.Equal((1, 1), Run(new[] { EquipRules.SwordmanJob }, recipes, Only(SkillIds.QuickStand, SharedBuff)));
    }

    [Fact]
    public void TheViolationsOfSeveralJobsAddUp()
    {
        SkillRecipes recipes = new SkillRecipes(Array.Empty<SkillRecipe>(), buffs: new[] { Buff(SharedBuff) });
        // 每个职业都缺后跳:各记一处
        Assert.Equal((3, 3), Run(new[] { Other, Another, 9 }, recipes, Only(SkillIds.QuickStand, SharedBuff)));
        // 只有第二个职业缺后跳(手写的两个首职业技能都不放出,免得又算泄漏):判断按职业,不串
        Assert.Equal((3, 1), Run(new[] { Other, Another, 9 }, recipes,
            (job, id) => id != SkillIds.HardAttack && id != SkillIds.UpperSlash && !(job == Another && id == SkillIds.BackStep)));
    }

    // ------------------------------------------------------------------ 首职业专属号:非首职业不得"已实现"

    [Fact]
    public void WithoutAnyRegistrationOnlyTheTwoHandWrittenFirstJobSkillsCanLeak()
    {
        // 空登记表:首职业专属号只有手写的两个;都放出来 → 每个非首职业各 2 处
        Assert.Equal((1, 2), Run(new[] { Other }, Empty(), Everything));
        Assert.Equal((2, 4), Run(new[] { Other, Another }, Empty(), Everything));
        Assert.Equal((1, 1), Run(new[] { Other }, Empty(), (job, id) => id != SkillIds.UpperSlash));
        Assert.Equal((1, 1), Run(new[] { Other }, Empty(), (job, id) => id != SkillIds.HardAttack));
    }

    [Fact]
    public void TheFirstJobItselfNeverLeaks()
    {
        SkillRecipes recipes = new SkillRecipes(new[] { Plain(P1), Plain(P2) }, new[] { Buff(SharedBuff) }, new[] { GuardOf(Guard) }, new[] { Buff(ClassBuff) }, new[] { ThrowOf(Throw) });
        Assert.Equal((1, 0), Run(new[] { EquipRules.SwordmanJob }, recipes, Everything));
    }

    [Fact]
    public void EveryKindOfFirstJobRegistrationCountsAsOneLeakableNumber()
    {
        // 四类来源(普通配方、基类增益里的"首职业局部"一类、防御姿态、投掷)各 1 个号 + 手写 2 个 = 6;共享基类增益不算首职业专属
        SkillRecipes recipes = new SkillRecipes(new[] { Plain(P1) }, new[] { Buff(SharedBuff) }, new[] { GuardOf(Guard) }, new[] { Buff(ClassBuff) }, new[] { ThrowOf(Throw) });
        Assert.Equal((1, 2 + 4), Run(new[] { Other }, recipes, Everything));
        Assert.Equal((2, 2 * (2 + 4)), Run(new[] { Other, Another }, recipes, Everything));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("classBuff")]
    [InlineData("guard")]
    [InlineData("throw")]
    public void EachSourceOfFirstJobNumbersIsReadOnItsOwn(string source)
    {
        SkillRecipes recipes = source switch
        {
            "plain" => new SkillRecipes(new[] { Plain(P1) }),
            "classBuff" => new SkillRecipes(Array.Empty<SkillRecipe>(), classBuffs: new[] { Buff(ClassBuff) }),
            "guard" => new SkillRecipes(Array.Empty<SkillRecipe>(), guards: new[] { GuardOf(Guard) }),
            _ => new SkillRecipes(Array.Empty<SkillRecipe>(), Array.Empty<BuffRecipe>(), Array.Empty<GuardRecipe>(), Array.Empty<BuffRecipe>(), new[] { ThrowOf(Throw) }),
        };
        int id = source switch { "plain" => P1, "classBuff" => ClassBuff, "guard" => Guard, _ => Throw };
        // 只放出这个来源的那个号(基类共享项照常放出):恰好一处;不放出它:0 处
        Assert.Equal((1, 1), Run(new[] { Other }, recipes, Only(SkillIds.BackStep, SkillIds.QuickStand, id)));
        Assert.Equal((1, 0), Run(new[] { Other }, recipes, Only(SkillIds.BackStep, SkillIds.QuickStand)));
    }

    [Fact]
    public void ANumberThatIsAlsoASharedBaseBuffIsNotAFirstJobExclusiveNumber()
    {
        // 共享基类增益(AllBuffs)不进首职业专属集合:放出它不算泄漏
        SkillRecipes recipes = new SkillRecipes(Array.Empty<SkillRecipe>(), buffs: new[] { Buff(SharedBuff) });
        Assert.Equal((1, 0), Run(new[] { Other }, recipes, Only(SkillIds.BackStep, SkillIds.QuickStand, SharedBuff)));
    }

    // ------------------------------------------------------------------ "这个职业自己登记过的号"不算泄漏:五张作用域表各自单独起作用,且只对登记它的职业起作用(M5c-1 起多了单发特殊射击表)

    [Theory]
    [InlineData("jobRecipes")]
    [InlineData("jobBuffs")]
    [InlineData("jobGuards")]
    [InlineData("jobThrows")]
    [InlineData("jobShots")]
    public void ANumberTheJobRegisteredItselfIsNotALeakInAnyOfTheFiveScopedTables(string table)
    {
        SkillRecipes first = new SkillRecipes(new[] { Plain(P1), Plain(P2) });
        SkillRecipes recipes = table switch
        {
            "jobRecipes" => first.WithJobScoped(jobRecipes: new[] { new JobRecipeEntry(Owner, Plain(P1), "X1") }),
            "jobBuffs" => first.WithJobScoped(jobBuffs: new[] { new JobBuffEntry(Owner, Buff(P1)) }),
            "jobGuards" => first.WithJobScoped(jobGuards: new[] { new JobGuardEntry(Owner, GuardOf(P1)) }),
            "jobShots" => first.WithJobScoped(jobShots: new[] { new JobShotEntry(Owner, SkillRecipes.GunnerSpecialS46(P1), "X1") }),
            _ => first.WithJobScoped(jobThrows: new[] { new JobThrowEntry(Owner, ThrowOf(P1)) }),
        };
        // 首职业专属号 = 手写 2 个 + P1 + P2 = 4;登记了 P1 的职业只剩 3 个会算泄漏,别的职业仍是 4 个
        Assert.Equal((1, 3), Run(new[] { Owner }, recipes, Everything));
        Assert.Equal((1, 4), Run(new[] { Other }, recipes, Everything));
        Assert.Equal((3, 3 + 4 + 4), Run(new[] { Owner, Other, Another }, recipes, Everything));
    }

    [Fact]
    public void RegisteringADifferentNumberDoesNotExemptTheLeakedOne()
    {
        SkillRecipes first = new SkillRecipes(new[] { Plain(P1), Plain(P2) });
        SkillRecipes recipes = first.WithJobScoped(jobRecipes: new[] { new JobRecipeEntry(Owner, Plain(P2 + 1000), "X1") });
        Assert.Equal((1, 4), Run(new[] { Owner }, recipes, Everything));     // 登记的是别的号,P1、P2 照算
    }

    // ------------------------------------------------------------------ 真实默认登记表

    [Fact]
    public void TheDefaultRegistryWithTheRealLookupHasNoLeakForAnyJob()
    {
        // 这就是 skill-check 第 11 项在真数据上的判据(职业号 0 到 10 共 11 个);首职业与神枪手系都登记了号,若漏认普通配方表,神枪手系会误报
        Assert.Equal((11, 0), Run(Enumerable.Range(0, 11), SkillRecipes.Default, HeroSkills.IsImplemented));
    }

    [Fact]
    public void TheDefaultRegistryUnderAnEverythingIsImplementedLookupLeaksExactlyTheFirstJobNumbersTheJobDidNotRegister()
    {
        SkillRecipes r = SkillRecipes.Default;
        // 独立的算法:先把首职业专属号并起来,再逐职业减掉它自己登记过的
        var exclusive = new HashSet<int> { SkillIds.HardAttack, SkillIds.UpperSlash };
        exclusive.UnionWith(r.All.Select(x => x.SkillId));
        exclusive.UnionWith(r.AllClassBuffs.Select(x => x.SkillId));
        exclusive.UnionWith(r.AllGuards.Select(x => x.SkillId));
        exclusive.UnionWith(r.AllThrows.Select(x => x.SkillId));
        Assert.NotEmpty(r.All);
        Assert.NotEmpty(r.AllClassBuffs);
        Assert.NotEmpty(r.AllGuards);
        Assert.NotEmpty(r.AllThrows);
        Assert.NotEmpty(r.AllJobRecipes);
        Assert.NotEmpty(r.AllJobShots);

        for (int job = 1; job <= 10; job++)
        {
            var own = new HashSet<int>();
            own.UnionWith(r.AllJobBuffs.Where(e => e.Job == job).Select(e => e.Recipe.SkillId));
            own.UnionWith(r.AllJobGuards.Where(e => e.Job == job).Select(e => e.Recipe.SkillId));
            own.UnionWith(r.AllJobThrows.Where(e => e.Job == job).Select(e => e.Recipe.SkillId));
            own.UnionWith(r.AllJobRecipes.Where(e => e.Job == job).Select(e => e.Recipe.SkillId));
            own.UnionWith(r.AllJobShots.Where(e => e.Job == job).Select(e => e.Spec.SkillId));      // M5c-1:第五类作用域登记
            int expected = exclusive.Count(id => !own.Contains(id));
            Assert.Equal((1, expected), Run(new[] { job }, r, Everything));
        }
        // 第一职业不泄漏
        Assert.Equal((1, 0), Run(new[] { EquipRules.SwordmanJob }, r, Everything));
    }
}
