using System.Globalization;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 把积木串起来的两个编排函数的行为测试(神枪手线 M5b-1,AGENTS 第 11 条(2)):
/// <see cref="GunnerAttackCheck.CheckRegistrationPhase"/>(命令的第一步:登记 + 登记补充,各写一行、失败记进汇总)与
/// <see cref="GunnerAttackCheck.Conclude"/>(命令的收尾:三个数、汇总行、结论行,退出码规则)。
/// 做法:登记表换成合成的(能故意做错),部分实现集合与汇总直接喂参数;只测"积木"(判据函数)会让这类接线变异——顺序对调、该红的不红、数字取错来源、退出码规则取反——全部存活。
/// <para>
/// 放在 <see cref="GlobalStateCollection"/>:失败项经 <c>GunnerShoot.Tally.Check</c> 写到控制台("[失败]" 行),这里用 <see cref="Console.SetOut"/> 截掉(顺便核对内容),
/// 并且一个用例会临时换当前线程的文化(检验数字格式不随文化变),所以不与别的测试并行。
/// </para>
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerAttackCheckM5b1WiringTests
{
    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static readonly string[] Labels = { "S58", "S33", "S30", "S31" };

    private static JobRecipeEntry Fake(int job, int id, string label, GunnerShotCancelClass cancel = GunnerShotCancelClass.Unconditional)
    {
        return new JobRecipeEntry(job, SkillRecipes.GunnerAttackS33(id), label, cancel);
    }

    /// <summary>合成登记:两个职业 × 四个匿名号各一条(技能号各不相同),取消类别默认都是无条件;<paramref name="cancel"/> 给某一条改类别、<paramref name="skip"/> 少某一条、<paramref name="extra"/> 追加别的条目。</summary>
    private static SkillRecipes Registry(Func<int, string, GunnerShotCancelClass> cancel = null, Func<int, string, bool> skip = null, params JobRecipeEntry[] extra)
    {
        var entries = new List<JobRecipeEntry>();
        int id = 940000;
        foreach (int job in Jobs)
        {
            foreach (string label in Labels)
            {
                id++;
                if (skip != null && skip(job, label))
                {
                    continue;
                }
                entries.Add(Fake(job, id, label, cancel?.Invoke(job, label) ?? GunnerShotCancelClass.Unconditional));
            }
        }
        entries.AddRange(extra);
        return new SkillRecipes(Array.Empty<SkillRecipe>()).WithJobScoped(jobRecipes: entries);
    }

    /// <summary>跑登记那一步,截下控制台(失败项的 "[失败]" 行)。</summary>
    private static (GunnerShoot.Tally Tally, List<string> Lines, string Console) Phase(SkillRecipes recipes, IReadOnlyList<string> partial)
    {
        var tally = new GunnerShoot.Tally();
        var lines = new List<string>();
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            CheckRegistrationPhase(recipes, partial, tally, lines.Add);
        }
        finally
        {
            Console.SetOut(original);
        }
        return (tally, lines, writer.ToString());
    }

    private const string RegistrationLine = "登记:本批 8 条(2 个职业 × 4 个技能),越界 0 条,作用域探测:";

    private static string SupplementLine(string classes, string partial) => "登记补充:每条登记的取消类别都是无条件取消 " + classes + ";部分实现的集合恰为预期 " + partial;

    // ------------------------------------------------------------------ 登记那一步

    [Fact]
    public void TheDefaultRegistryAndTheDefaultPartialSetMakeTwoGreenLinesAndFortyThreeChecks()
    {
        (GunnerShoot.Tally tally, List<string> lines, string console) = Phase(SkillRecipes.Default, GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("通过", "通过") }, lines);
        Assert.Equal(0, tally.Failures);
        Assert.Equal(43, tally.Checks);           // 登记 23(每个职业:四个匿名号各"少了"与"重复了"两项 + "多了"一项,共 9 项 × 2;再加越界、没匿名号与三个探测计数共 5 项)+ 取消类别 16(8 个格子 × 2)+ 部分实现集合 4
        Assert.Equal(string.Empty, console);
    }

    [Fact]
    public void ACompleteSyntheticRegistryIsGreenToo()
    {
        // 对照:合成登记本身是干净的,下面每个红都是故意做错的那一处造成的
        (GunnerShoot.Tally tally, List<string> lines, _) = Phase(Registry(), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("通过", "通过") }, lines);
        Assert.Equal(0, tally.Failures);
        Assert.Equal(43, tally.Checks);
    }

    [Fact]
    public void AnEntryWithoutTheUnconditionalCancelClassTurnsOnlyTheClassClauseRed()
    {
        // S31 漏登成"没有取消能力":登记的集合与作用域没问题(第一行绿),取消类别那一句红、部分实现那一句绿,恰好一项失败
        (GunnerShoot.Tally tally, List<string> lines, string console) =
            Phase(Registry((job, label) => job == JobCombatProfile.GunnerJob && label == "S31" ? GunnerShotCancelClass.None : GunnerShotCancelClass.Unconditional), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("失败", "通过") }, lines);
        Assert.Equal(1, tally.Failures);
        Assert.Contains("职业 " + JobCombatProfile.GunnerJob + " 的 S31 的取消类别不是无条件取消", console, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoEntriesWithTheirCancelClassesSwappedForAnotherNonUnconditionalClassAreBothRed()
    {
        // 同一个职业里 S30 与 S31 都改成别的类别:每条各红一次(两项失败)
        (GunnerShoot.Tally tally, List<string> lines, _) =
            Phase(Registry((job, label) => job == JobCombatProfile.FemaleGunnerJob && (label == "S30" || label == "S31") ? GunnerShotCancelClass.None : GunnerShotCancelClass.Unconditional), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("失败", "通过") }, lines);
        Assert.Equal(2, tally.Failures);
    }

    [Fact]
    public void AMissingEntryTurnsTheRegistrationLineRedAndTheClassClauseRedToo()
    {
        // 少一条:登记集合那一行红("少了")、取消类别那一句也红(没有登记项,取消类别核对不到),部分实现那一句不受牵连;各一项失败
        (GunnerShoot.Tally tally, List<string> lines, string console) =
            Phase(Registry(skip: (job, label) => job == JobCombatProfile.FemaleGunnerJob && label == "S31"), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { RegistrationLine.Replace("本批 8 条", "本批 7 条") + "失败", SupplementLine("失败", "通过") }, lines);
        Assert.Equal(2, tally.Failures);
        Assert.Contains("职业 " + JobCombatProfile.FemaleGunnerJob + " 的登记里少了 S31", console, StringComparison.Ordinal);
        Assert.Contains("职业 " + JobCombatProfile.FemaleGunnerJob + " 的 S31 没有登记项,取消类别核对不到", console, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryUnderAnotherJobIsCountedAsOutOfRangeAndTurnsTheRegistrationLineRed()
    {
        (GunnerShoot.Tally tally, List<string> lines, string console) =
            Phase(Registry(extra: Fake(0, 949001, "S58")), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { "登记:本批 9 条(2 个职业 × 4 个技能),越界 1 条,作用域探测:失败", SupplementLine("通过", "通过") }, lines);
        Assert.True(tally.Failures >= 1);
        Assert.Contains("枪手系之外的职业下的项有 1 条", console, StringComparison.Ordinal);
    }

    [Fact]
    public void ADuplicatedEntryTurnsTheRegistrationLineRedAndTheCountLineShowsIt()
    {
        (GunnerShoot.Tally tally, List<string> lines, _) =
            Phase(Registry(extra: Fake(JobCombatProfile.GunnerJob, 949002, "S33")), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal("登记:本批 9 条(2 个职业 × 4 个技能),越界 0 条,作用域探测:失败", lines[0]);
        Assert.True(tally.Failures >= 1);
    }

    [Fact]
    public void APartialSetThatDropsTheExpectedLabelAndAddsAnotherTurnsOnlyThePartialClauseRed()
    {
        (GunnerShoot.Tally tally, List<string> lines, string console) = Phase(Registry(), new[] { "S30" });
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("通过", "失败") }, lines);
        Assert.Equal(2, tally.Failures);            // 少了 S31;多了 1 项预期之外的(S30 在登记表里,不算"没登记")
        Assert.Contains("部分实现的集合里少了 S31", console, StringComparison.Ordinal);
        Assert.Contains("部分实现的集合里多了 1 项预期之外的", console, StringComparison.Ordinal);
    }

    [Fact]
    public void APartialSetWithAnUnregisteredLabelTurnsOnlyThePartialClauseRed()
    {
        (GunnerShoot.Tally tally, List<string> lines, string console) = Phase(Registry(), new[] { "S31", "S99" });
        Assert.Equal(new[] { RegistrationLine + "通过", SupplementLine("通过", "失败") }, lines);
        Assert.Equal(2, tally.Failures);            // 多了 1 项预期之外的;那一项不在登记表里
        Assert.Contains("部分实现的集合里有 1 项不在登记表里", console, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyPartialSetIsRedForTheMissingExpectedLabel()
    {
        (GunnerShoot.Tally tally, List<string> lines, _) = Phase(Registry(), Array.Empty<string>());
        Assert.Equal(SupplementLine("通过", "失败"), lines[1]);
        Assert.Equal(1, tally.Failures);
    }

    [Fact]
    public void AnEmptyRegistryTurnsBothLinesRedWithOneFailurePerMissingCell()
    {
        (GunnerShoot.Tally tally, List<string> lines, _) = Phase(new SkillRecipes(Array.Empty<SkillRecipe>()), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(new[] { "登记:本批 0 条(2 个职业 × 4 个技能),越界 0 条,作用域探测:失败", SupplementLine("失败", "通过") }, lines);
        Assert.Equal(2 * 8, tally.Failures);        // 登记集合 8 个格子各"少了" + 取消类别 8 个格子各"没有登记项"
    }

    [Fact]
    public void TheRegistrationStepWritesExactlyTwoLinesInThatOrder()
    {
        (_, List<string> lines, _) = Phase(Registry(), GunnerAttackRules.PartialSkillLabels);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("登记:", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("登记补充:", lines[1], StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ 收尾:五行与退出码

    private static (int Code, List<string> Lines) Finish(GunnerShoot.Tally tally, double seconds, int placeholders, IReadOnlyList<string> partial)
    {
        var lines = new List<string>();
        int code = Conclude(tally, TimeSpan.FromSeconds(seconds), placeholders, partial, lines.Add);
        return (code, lines);
    }

    private static GunnerShoot.Tally TallyOf(int checks, int failures)
    {
        // 失败项会写到控制台,这里造汇总时截掉
        var tally = new GunnerShoot.Tally();
        TextWriter original = Console.Out;
        try
        {
            Console.SetOut(new StringWriter(CultureInfo.InvariantCulture));
            for (int i = 0; i < checks; i++)
            {
                tally.Check(i >= failures, "合成的第 " + i + " 项");
            }
        }
        finally
        {
            Console.SetOut(original);
        }
        return tally;
    }

    [Fact]
    public void ANothingFailedSummaryWritesTheFiveLinesInOrderAndExitsWithZero()
    {
        (int code, List<string> lines) = Finish(TallyOf(7, 0), 1.26, 12, new[] { "S31" });
        Assert.Equal(0, code);
        Assert.Equal(
            new[]
            {
                "未接线数据项 12 个(眩晕、击退、僵直……):已落表、还没有消费者的数据位,只计数不取数",
                "占位行为 11 个(声音、特效、对象、保持阶段的怪物控制……):已知还没做的行为,只计数不取数",
                "部分实现 1 条(缺连射:S31)",
                "核对 7 项,失败 0 项(用时 1.3 秒)",
                "全部通过",
            },
            lines);
    }

    [Fact]
    public void ASummaryWithAFailureWritesTheCountsAndTheFailedConclusionAndExitsWithOne()
    {
        (int code, List<string> lines) = Finish(TallyOf(3, 1), 0.04, 0, new[] { "S31" });
        Assert.Equal(1, code);
        Assert.Equal("核对 3 项,失败 1 项(用时 0.0 秒)", lines[3]);
        Assert.Equal("有 1 项失败", lines[4]);
        Assert.Equal(5, lines.Count);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(40, 1)]
    public void ZeroFailuresExitWithZeroAndAnyFailureExitsWithOneAndTheLastTwoLinesNameTheNumber(int failures, int expectedCode)
    {
        (int code, List<string> lines) = Finish(TallyOf(40, failures), 0.0, 0, new[] { "S31" });
        Assert.Equal(expectedCode, code);
        Assert.Equal(failures == 0 ? "全部通过" : "有 " + failures + " 项失败", lines[4]);
        Assert.Equal("核对 40 项,失败 " + failures + " 项(用时 0.0 秒)", lines[3]);
    }

    [Fact]
    public void AnEmptyTallyIsAllPassedWithZeroChecks()
    {
        // 没核对到任何东西(没有职业被选中)也是 0:退出码只看失败数
        (int code, List<string> lines) = Finish(new GunnerShoot.Tally(), 0.0, 0, new[] { "S31" });
        Assert.Equal(0, code);
        Assert.Equal("核对 0 项,失败 0 项(用时 0.0 秒)", lines[3]);
        Assert.Equal("全部通过", lines[4]);
    }

    [Theory]
    [InlineData(1.24, "1.2")]
    [InlineData(1.26, "1.3")]
    [InlineData(59.96, "60.0")]
    [InlineData(0.0, "0.0")]
    [InlineData(123.456, "123.5")]
    public void TheElapsedSecondsAreShownWithOneDecimalAndAPoint(double seconds, string expected)
    {
        (_, List<string> lines) = Finish(TallyOf(1, 0), seconds, 0, new[] { "S31" });
        Assert.Equal("核对 1 项,失败 0 项(用时 " + expected + " 秒)", lines[3]);
    }

    [Fact]
    public void TheElapsedSecondsDoNotFollowTheCurrentCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            (_, List<string> lines) = Finish(TallyOf(1, 0), 1.26, 1234, new[] { "S31" });
            Assert.Equal("核对 1 项,失败 0 项(用时 1.3 秒)", lines[3]);
            Assert.Equal(GunnerAttackCheck.UnwiredLine(1234), lines[0]);
            Assert.Contains("1234", lines[0], StringComparison.Ordinal);       // 不带千分位
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(12)]
    public void TheUnwiredNumberOfTheFirstLineIsTheArgumentAndNothingElse(int placeholders)
    {
        (_, List<string> lines) = Finish(TallyOf(2, 0), 0.0, placeholders, new[] { "S31" });
        Assert.Equal(GunnerAttackCheck.UnwiredLine(placeholders), lines[0]);
        Assert.StartsWith("未接线数据项 " + placeholders + " 个(", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ThePlaceholderBehaviorLineIsTheFixedLiteralSetAndTheSummaryDoesNotDependOnItsArguments()
    {
        (_, List<string> a) = Finish(TallyOf(2, 0), 0.0, 3, new[] { "S31" });
        (_, List<string> b) = Finish(TallyOf(9, 4), 8.0, 99, Array.Empty<string>());
        Assert.Equal(a[1], b[1]);
        Assert.Equal(GunnerAttackCheck.PlaceholderBehaviorLine(), a[1]);
        Assert.Equal(GunnerAttackCheck.PlaceholderBehaviorLine(GunnerAttackCheck.PlaceholderBehaviors), a[1]);
    }

    [Theory]
    [InlineData(new string[0], "部分实现 0 条(缺连射:)")]
    [InlineData(new[] { "S31" }, "部分实现 1 条(缺连射:S31)")]
    [InlineData(new[] { "S31", "S99" }, "部分实现 2 条(缺连射:S31、S99)")]
    public void ThePartialNumberAndTheLabelsOfTheThirdLineComeFromTheGivenSet(string[] labels, string expected)
    {
        (_, List<string> lines) = Finish(TallyOf(2, 0), 0.0, 0, labels);
        Assert.Equal(expected, lines[2]);
    }

    [Fact]
    public void TheSummaryDoesNotChangeTheTally()
    {
        GunnerShoot.Tally tally = TallyOf(10, 3);
        Finish(tally, 1.0, 6, new[] { "S31" });
        Assert.Equal(10, tally.Checks);
        Assert.Equal(3, tally.Failures);
    }
}
