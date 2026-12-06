using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 检查命令 <c>gunner-check buffs</c> 的入口 <see cref="GunnerBuffsCheck.Run"/>(参数校验、按职业逐个核对、计数、终端输出与退出码)。
/// 对着合成数据目录跑:目录里没有两个枪手职业的角色脚本与技能目录,所以"角色脚本读不到"与逐条核对都会失败;
/// 期望的行与项数用同一份纯逻辑 <see cref="GunnerBuffsCheck.CheckJob"/> 与 <see cref="GunnerBuffsCheck.Describe"/> 对着空目录算出来,这里只钉入口自己做的事。
/// 不读真数据,不联网;终端输出用 <see cref="Console.SetOut"/> 临时截取。
/// 放在 <see cref="GlobalStateCollection"/>(不与别的测试并行):别的测试类里有会往控制台写失败行的用例,原因见 <see cref="GunnerAttackCheckRunTests"/>。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerBuffsCheckRunTests
{
    private static readonly Regex SummaryLine = new(@"^核对 (\d+) 项,失败 (\d+) 项\(用时 \d+\.\d 秒\)$", RegexOptions.CultureInvariant);

    /// <summary>执行 <paramref name="action"/>(返回退出码),截下它写到控制台的内容:返回退出码与逐行输出(不含空行)。</summary>
    private static (int Code, string[] Lines) Capture(Func<int> action)
    {
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            int code = action();
            return (code, writer.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    /// <summary>对 <paramref name="dnfDir"/> 跑一次入口(<paramref name="jobFilter"/> 为 -1 表示不过滤)。</summary>
    private static (int Code, string[] Lines) Run(string dnfDir, int jobFilter)
    {
        return Capture(() => GunnerBuffsCheck.Run(new DnfLocation(dnfDir, "", "", "", ""), new Options { JobFilter = jobFilter }));
    }

    /// <summary>空目录下一个职业应有的输出行:职业行、角色脚本读不到、逐条核对的失败行、汇总与清单;以及它的项数与失败数(都含"角色脚本"那一项)。</summary>
    private static List<string> ExpectedJobLines(int job, out int checks, out int failures)
    {
        GunnerBuffsCheck.JobReport report = GunnerBuffsCheck.CheckJob(job, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows,
            new SkillCatalog(job, Array.Empty<SkillDef>()), _ => null);
        var lines = new List<string> { "职业 " + job + ":", "  [失败] 职业 " + job + " 的角色脚本读不到" };
        lines.AddRange(report.Failures.Select(f => "  [失败] " + f));
        lines.AddRange(GunnerBuffsCheck.Describe(report));
        checks = 1 + report.Checks;
        failures = 1 + report.Failures.Count;
        return lines;
    }

    private static void AssertTail(string[] lines, int checks, int failures)
    {
        Assert.True(lines.Length >= 2);
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        Assert.Equal((checks, failures), (int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture)));
        Assert.Equal("有 " + failures.ToString(CultureInfo.InvariantCulture) + " 项失败", lines[^1]);
    }

    [Fact]
    public void WithoutAFilterBothGunnerJobsAreCheckedInOrderAndEveryCheckAndFailureIsCounted()
    {
        using var fx = new AvatarFixture();
        (int code, string[] lines) = Run(fx.Root, -1);
        List<string> expected = ExpectedJobLines(JobCombatProfile.GunnerJob, out int checksA, out int failuresA);
        expected.AddRange(ExpectedJobLines(JobCombatProfile.FemaleGunnerJob, out int checksB, out int failuresB));
        Assert.Equal(1, code);                                                         // 有失败项 → 退出码 1
        Assert.Equal(expected, lines.Take(lines.Length - 2));                          // 逐行相同:职业 2 的全部输出在前,职业 5 在后,中间不夹别的行
        AssertTail(lines, checksA + checksB, failuresA + failuresB);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AGunnerJobFilterChecksOnlyThatJobAndCountsOnlyIt(int job)
    {
        using var fx = new AvatarFixture();
        (int code, string[] lines) = Run(fx.Root, job);
        List<string> expected = ExpectedJobLines(job, out int checks, out int failures);
        Assert.Equal(1, code);
        Assert.Equal(expected, lines.Take(lines.Length - 2));
        AssertTail(lines, checks, failures);
    }

    [Fact]
    public void TheBuffsSubcommandOfTheGunnerCheckCommandRunsThisCheck()
    {
        // `gunner-check buffs` 经子命令分发进来:输出与直接调入口相同(职业 2、职业 5 的核对与汇总),不是"需要一个子命令"的用户错误
        using var fx = new AvatarFixture();
        (int directCode, string[] direct) = Run(fx.Root, -1);
        (int routedCode, string[] routed) = Capture(() => GunnerCheck.Run(new DnfLocation(fx.Root, "", "", "", ""), new Options(), new[] { "buffs" }));
        Assert.Equal(directCode, routedCode);
        Assert.Equal(direct.Take(direct.Length - 2), routed.Take(routed.Length - 2));
        Assert.Matches(SummaryLine, routed[^2]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void AFilterThatIsNotAGunnerJobIsRejectedBeforeAnyDataIsOpened(int job)
    {
        // 目录根本不存在:校验在打开数据之前,所以得到的是"用户错误"而不是打开目录失败
        string missing = Path.Combine(Path.GetTempPath(), "m4-no-such-dir-" + Guid.NewGuid().ToString("N"));
        UserError error = Assert.Throws<UserError>(() => GunnerBuffsCheck.Run(new DnfLocation(missing, "", "", "", ""), new Options { JobFilter = job }));
        Assert.Contains("--only-job", error.Message);
    }
}
