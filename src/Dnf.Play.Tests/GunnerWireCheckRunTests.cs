using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 检查命令 <c>gunner-check wire</c> 的入口 <see cref="GunnerWireCheck.Run"/> 与它在 <c>gunner-check</c> 里的接线:参数校验(在打开数据之前)、子命令分发、
/// 用法文本与"需要一个子命令"的清单一致、对读不到数据的目录给出格式完整的失败汇总与退出码 1。不读真数据,不联网;终端输出用 <see cref="Console.SetOut"/> 临时截取。
/// </summary>
[Collection("ConsoleCapture")]
public sealed class GunnerWireCheckRunTests
{
    private static readonly Regex SummaryLine = new(@"^核对 (\d+) 项,失败 (\d+) 项\(用时 \d+\.\d 秒\)$", RegexOptions.CultureInvariant);

    /// <summary>执行 <paramref name="action"/>(返回退出码),截下它写到控制台的内容:退出码与逐行输出(不含空行)。</summary>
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

    private static DnfLocation Location(string dnfDir) => new DnfLocation(dnfDir, "", "", "", "");

    private static string MissingDir() => Path.Combine(Path.GetTempPath(), "m4w-no-such-dir-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void AFilterThatIsNotAGunnerJobIsRejectedBeforeAnyDataIsOpened(int job)
    {
        // 目录根本不存在:校验在打开数据之前,所以得到的是"用户错误"而不是打开目录失败
        UserError error = Assert.Throws<UserError>(() => GunnerWireCheck.Run(Location(MissingDir()), new Options { JobFilter = job }));
        Assert.Contains("--only-job", error.Message);
    }

    [Fact]
    public void NoDamageIsRejectedBeforeAnyDataIsOpenedBecauseTheCheckComparesDamageNumbers()
    {
        UserError error = Assert.Throws<UserError>(() => GunnerWireCheck.Run(Location(MissingDir()), new Options { NoDamage = true }));
        Assert.Contains("--no-damage", error.Message);
        // 两个枪手职业各自的过滤也一样:先校验选项
        UserError withJob = Assert.Throws<UserError>(() => GunnerWireCheck.Run(Location(MissingDir()), new Options { NoDamage = true, JobFilter = JobCombatProfile.GunnerJob }));
        Assert.Contains("--no-damage", withJob.Message);
    }

    [Fact]
    public void TheWireSubcommandOfTheGunnerCheckCommandRunsThisCheck()
    {
        // `gunner-check wire` 经子命令分发进来:走到本检查自己的选项校验(--no-damage 的用户错误),不是"需要一个子命令"
        UserError error = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { NoDamage = true }, new[] { "wire" }));
        Assert.Contains("gunner-check wire", error.Message);
        Assert.DoesNotContain("需要一个子命令", error.Message);
        // 职业过滤也经分发进到本检查的校验
        UserError job = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { "wire" }));
        Assert.Contains("--only-job", job.Message);
    }

    [Fact]
    public void TheBuffsSubcommandIsStillRoutedToItsOwnCheck()
    {
        // 接上 wire 时没有挤掉 buffs:buffs 的职业过滤校验仍然走它自己的入口
        UserError job = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { "buffs" }));
        Assert.Contains("--only-job", job.Message);
    }

    private static string[] ListedSubcommands()
    {
        UserError error = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options(), new[] { "no-such-subcommand" }));
        Assert.Contains("需要一个子命令", error.Message);
        string list = error.Message.Substring(error.Message.IndexOf(':') + 1).Trim();
        return list.Split('|');
    }

    [Fact]
    public void TheListOfSubcommandsInTheUsageErrorNamesEveryCheckIncludingBuffsAndWire()
    {
        string[] listed = ListedSubcommands();
        Assert.Equal(new[] { "profile", "combat", "look", "shoot", "ground", "feel", "aim", "buffs", "wire" }, listed);
    }

    [Fact]
    public void TheHelpTextDocumentsExactlyTheSubcommandsOfTheUsageError()
    {
        (int code, string[] lines) = Capture(() => CommandLine.Run(new[] { "help" }));
        Assert.Equal(0, code);
        const string prefix = "  dnf gunner-check ";
        string[] documented = lines.Where(l => l.StartsWith(prefix, StringComparison.Ordinal))
            .SelectMany(l => l.Substring(prefix.Length).Split(' ')[0].Split('|'))
            .ToArray();
        Assert.Equal(ListedSubcommands().OrderBy(x => x).ToArray(), documented.OrderBy(x => x).ToArray());       // 清单里的每个子命令在帮助里都有,帮助里没有清单之外的
        Assert.Equal(documented.Length, documented.Distinct().Count());                                          // 每个只写一次
        // wire 的那一段说到了它核对的三件事与不能带的选项
        string wire = string.Join("\n", lines.SkipWhile(l => !l.StartsWith(prefix + "wire", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.StartsWith("  dnf ", StringComparison.Ordinal)));
        Assert.Contains("--no-damage", wire);
        Assert.Contains("耗弹", wire);
        Assert.Contains("命中", wire);
        Assert.Contains("限时增益", wire);
    }

    [Fact]
    public void AnUnreadableDataDirectoryEndsInAWellFormedFailureSummaryAndExitCodeOne()
    {
        // 合成目录里没有枪资料表与副本房间,核对命令不抛、把读不到的东西记成失败,汇总行格式固定、退出码 1
        using var fx = new AvatarFixture();
        (int code, string[] lines) = Capture(() => GunnerWireCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.True(lines.Length >= 3, string.Join("\n", lines));
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        int checks = int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture);
        int failures = int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.True(failures > 0 && failures <= checks);
        Assert.Equal("有 " + failures.ToString(CultureInfo.InvariantCulture) + " 项失败", lines[^1]);
        Assert.Equal(failures, lines.Count(l => l.StartsWith("  [失败] ", StringComparison.Ordinal)));              // 每个失败项各打一行
        // 路由进来的输出与直接调入口一致
        (int routedCode, string[] routed) = Capture(() => GunnerCheck.Run(Location(fx.Root), new Options(), new[] { "wire" }));
        Assert.Equal(code, routedCode);
        Assert.Equal(lines.Take(lines.Length - 2), routed.Take(routed.Length - 2));
    }
}
