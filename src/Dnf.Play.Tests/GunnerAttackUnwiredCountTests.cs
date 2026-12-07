using Dnf.Cli.Analysis;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 末尾那一行"未接线数据项 N 个"的计数(M5a 验收的两个存活项 N20、N21,神枪手线 MS-1 顺手钉住):
/// 命令里的计数原先只有真数据才跑得到,没有任何测试钉住——"每个职业只数自己的登记"(<see cref="GunnerAttackCheck.PlaceholdersOf"/>)与
/// "各职业的数加总、不是只取最后一个或丢掉"(<see cref="GunnerAttackCheck.SumPlaceholders"/>)。
/// 这里用合成的登记与合成技能定义手算:每个比较位置两侧都有样本(别的职业的登记不数 / 自己的数;累加 / 只取一个;职业过滤选一个 / 选两个)。
/// </summary>
public sealed class GunnerAttackUnwiredCountTests
{
    private static SkillRecipe RecipeWith(int skillId, params UnwiredColumn[] items)
    {
        return new SkillRecipe(skillId, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false).WithUnwired(items);
    }

    private static UnwiredColumn Col(int index) => new UnwiredColumn(false, index, UnwiredCategory.ReservedColumn);

    private static UnwiredColumn Cap(int staticIndex) => new UnwiredColumn(true, staticIndex, UnwiredCategory.ObjectHitCap);

    /// <summary>手算样本表:职业 2 有两条登记(各数 3 与 1 项,其中一条的"次数上限"位读出 1,不算占位)、职业 5 一条(2 项)、职业 3 一条(5 项)。</summary>
    private static List<JobRecipeEntry> Entries()
    {
        return new List<JobRecipeEntry>
        {
            new JobRecipeEntry(2, RecipeWith(7001, Col(1), Col(2), Col(3), Cap(0)), "Sa"),     // 4 项,其中次数上限位 ≤ 1 不算 → 3
            new JobRecipeEntry(2, RecipeWith(7002, Col(4)), "Sb"),                              // 1 项
            new JobRecipeEntry(5, RecipeWith(7003, Col(1), Col(2)), "Sc"),                      // 2 项
            new JobRecipeEntry(3, RecipeWith(7004, Col(1), Col(2), Col(3), Col(4), Col(5)), "Sd"),   // 5 项(别的职业)
        };
    }

    /// <summary>按技能号取定义:7001 有 [static data](第 0 位 = 次数上限 1),别的读不到(null:每项都算)。</summary>
    private static SkillDef Find(int skillId)
    {
        return skillId == 7001 ? GunnerBuffKit.Def(7001, 1, null, null, null, new[] { 1 }, new[] { new[] { 1, 1, 1 } }) : null;
    }

    // ------------------------------------------------------------------ PlaceholdersOf:只数这个职业自己的登记,每条数一次

    [Theory]
    [InlineData(2, 4)]     // 3 + 1:两条登记都数、各数一次(只取最后一条会得 1,只取第一条会得 3)
    [InlineData(5, 2)]     // 只有自己那条的 2 项(别的职业的 4 + 5 不数)
    [InlineData(3, 5)]
    [InlineData(0, 0)]     // 没有登记的职业:0(过滤是恒真时会数出 11)
    [InlineData(9, 0)]
    public void OnlyTheGivenJobsOwnRegistrationsAreCountedEachOnce(int job, int expected)
    {
        Assert.Equal(expected, GunnerAttackCheck.PlaceholdersOf(Entries(), job, Find));
    }

    [Fact]
    public void TheSkillDefinitionIsLookedUpForTheGivenJobsRecipesOnly()
    {
        var asked = new List<int>();
        GunnerAttackCheck.PlaceholdersOf(Entries(), 2, id =>
        {
            asked.Add(id);
            return Find(id);
        });
        Assert.Equal(new[] { 7001, 7002 }, asked);         // 只问职业 2 自己的两条,按登记顺序各一次
    }

    [Fact]
    public void WithoutASkillDefinitionTheHitCapItemStillCounts()
    {
        // 读不到技能定义时次数上限位按占位数(PlaceholderCount 的规则):7001 那条 4 项全算 → 4 + 1
        Assert.Equal(5, GunnerAttackCheck.PlaceholdersOf(Entries(), 2, _ => null));
    }

    // ------------------------------------------------------------------ SumPlaceholders:各职业的数加总,每个职业只问一次

    [Theory]
    [InlineData(new[] { 2, 5 }, 7)]     // 3 + 4:加总(只取最后一个会得 4,丢掉返回值会得 0)
    [InlineData(new[] { 5 }, 4)]
    [InlineData(new[] { 2 }, 3)]
    [InlineData(new[] { 5, 2 }, 7)]     // 与顺序无关
    [InlineData(new int[0], 0)]         // 没有职业:0
    public void TheJobsCountsAreAddedUp(int[] jobs, int expected)
    {
        Assert.Equal(expected, GunnerAttackCheck.SumPlaceholders(jobs, job => job == 2 ? 3 : 4));
    }

    [Fact]
    public void EachJobIsAskedExactlyOnceInTheGivenOrder()
    {
        var asked = new List<int>();
        int total = GunnerAttackCheck.SumPlaceholders(new[] { 2, 5 }, job =>
        {
            asked.Add(job);
            return 1;
        });
        Assert.Equal(new[] { 2, 5 }, asked);
        Assert.Equal(2, total);
    }

    // ------------------------------------------------------------------ 命令末尾那一行

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(1234)]
    public void TheUnwiredLineStatesTheCountAndKeepsItsWording(int count)
    {
        Assert.Equal("未接线数据项 " + count + " 个(眩晕、击退、僵直……):已落表、还没有消费者的数据位,只计数不取数", GunnerAttackCheck.UnwiredLine(count));
    }

    // ------------------------------------------------------------------ 默认登记表上的整套数(合成技能定义)

    /// <summary>合成技能定义:S58 带 [static data](第 3 位 = 次数上限 <paramref name="hitCap"/>),别的技能只有一行没用的 [level info]。</summary>
    private static Func<int, SkillDef> RegistryDefs(int hitCap)
    {
        int s58 = AttackSkillData.S58Id;
        return id => id == s58
            ? GunnerBuffKit.Def(id, 1, null, null, null, new[] { 5, 6, 7, hitCap }, new[] { new[] { 1, 1, 1 } })
            : GunnerBuffKit.Def(id, 1, null, null, null, null, new[] { new[] { 1, 1, 1, 1, 1, 1, 1 } });
    }

    /// <summary>
    /// 默认登记表里每个枪手职业本批四条登记的占位数(手算):S58 = 僵直比率 1 列 + 对象参数 2 位 + 次数上限 1 位(上限 ≤ 1 不算)= 3;
    /// S33 = 击退比率 1 列(眩晕几率、等级、持续 3 列从神枪手线 MS-1 起有了消费者,不再算占位;此前是 4);S30 = 保留列 1 列;
    /// S31(神枪手线 M5b-1 起登记,借 S30 的表)= 同一个保留列 1 列。四条共 6(M5b-1 之前三条共 5;MS-1 之前是 8)。
    /// </summary>
    private const int PerJobTotal = 6;

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void EachGunnerJobCountsItsOwnFourRegistrations(int job)
    {
        Assert.Equal(PerJobTotal, GunnerAttackCheck.PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, job, RegistryDefs(1)));
    }

    [Fact]
    public void ARaisedHitCapMakesTheS58CapItemAPlaceholderForBothJobs()
    {
        // 次数上限位 > 1:项目没做多次命中,那一位算占位:每个职业多 1,两个职业共多 2(计数跟着数据走,不是写死的)
        Assert.Equal(PerJobTotal + 1, GunnerAttackCheck.PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, JobCombatProfile.GunnerJob, RegistryDefs(2)));
        Assert.Equal(PerJobTotal + 1, GunnerAttackCheck.PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, JobCombatProfile.FemaleGunnerJob, RegistryDefs(2)));
        int both = GunnerAttackCheck.SumPlaceholders(GunnerAttackCheck.SelectedJobs(-1), job => GunnerAttackCheck.PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, job, RegistryDefs(2)));
        Assert.Equal(2 * (PerJobTotal + 1), both);
    }

    [Theory]
    [InlineData(-1, 2 * PerJobTotal)]                        // 不过滤:两个职业各数自己的,加总 12(过滤被取消时每个职业会数两倍;累加丢掉时是 0)
    [InlineData(JobCombatProfile.GunnerJob, PerJobTotal)]    // 过滤成一个职业:只数它自己
    [InlineData(JobCombatProfile.FemaleGunnerJob, PerJobTotal)]
    public void TheTotalFollowsTheJobFilterAndAddsEachSelectedJobOnce(int filter, int expected)
    {
        int total = GunnerAttackCheck.SumPlaceholders(GunnerAttackCheck.SelectedJobs(filter),
            job => GunnerAttackCheck.PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, job, RegistryDefs(1)));
        Assert.Equal(expected, total);
    }
}
