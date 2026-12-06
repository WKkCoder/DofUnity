using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render.Tests;
using TestData = Dnf.Data.Tests.TestData;

namespace Dnf.Play.Tests;

/// <summary>
/// 检查命令 <c>gunner-check status</c> 的入口 <see cref="GunnerStatusCheck.Run"/> 与它在 <c>gunner-check</c> 里的接线:参数校验(在打开数据之前)、子命令分发、
/// 帮助文本、对读不到数据的目录给出格式完整的失败汇总与退出码 1、登记那一行与末尾的"未接线项""占位项"两行总会打印。不读真数据,不联网;终端输出用 <see cref="Console.SetOut"/> 临时截取。
/// 放在 <see cref="GlobalStateCollection"/>(不与任何别的测试并行):<see cref="Console.SetOut"/> 改的是全进程的控制台。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerStatusCheckRunTests
{
    private static readonly Regex SummaryLine = new(@"^核对 (\d+) 项,失败 (\d+) 项\(用时 \d+\.\d 秒\)$", RegexOptions.CultureInvariant);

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

    private static string MissingDir() => Path.Combine(Path.GetTempPath(), "ms1-no-such-dir-" + Guid.NewGuid().ToString("N"));

    private static string[] FailureTexts(string[] lines)
    {
        const string prefix = "  [失败] ";
        return lines.Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l.Substring(prefix.Length)).ToArray();
    }

    /// <summary>登记核对本身产生的判据个数(与命令里第一步同一份采样):读不到数据时汇总里的"核对 N 项"至少有这么多。</summary>
    private static int RegistrationChecks()
    {
        var jobs = new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };
        List<GunnerStatusCheck.PayloadSource> sources = GunnerStatusCheck.SampleSources(SkillRecipes.Default, jobs);
        int count = GunnerStatusCheck.CheckSources(sources.Select(s => (s.Job, s.Label)).ToList(), jobs).Count;
        count += sources.Sum(s => GunnerStatusCheck.CheckPayloadSource(s, "x").Count);
        count += GunnerStatusCheck.CheckWiredSet(Enum.GetValues<UnwiredCategory>().Where(MonsterStatusRules.IsWired).ToList()).Count;
        return count;
    }

    // ------------------------------------------------------------------ 参数与分发

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void AFilterThatIsNotAGunnerJobIsRejectedBeforeAnyDataIsOpened(int job)
    {
        UserError error = Assert.Throws<UserError>(() => GunnerStatusCheck.Run(Location(MissingDir()), new Options { JobFilter = job }));
        Assert.Contains("--only-job", error.Message);
    }

    [Fact]
    public void TheStatusSubcommandOfTheGunnerCheckCommandRunsThisCheck()
    {
        UserError error = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { "status" }));
        Assert.Contains("--only-job", error.Message);
        Assert.DoesNotContain("需要一个子命令", error.Message);
    }

    [Fact]
    public void TheOtherSubcommandsAreStillRoutedToTheirOwnChecks()
    {
        foreach (string sub in new[] { "buffs", "wire", "attack" })
        {
            UserError job = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { sub }));
            Assert.Contains("--only-job", job.Message);
        }
    }

    [Fact]
    public void TheHelpTextDescribesTheStatusSubcommandAndEveryOptionItUnderstands()
    {
        (int code, string[] lines) = Capture(() => CommandLine.Run(new[] { "help" }));
        Assert.Equal(0, code);
        string usage = Assert.Single(lines, l => l.StartsWith("  dnf gunner-check status", StringComparison.Ordinal));
        Assert.Contains("--only-job", usage);
        Assert.Contains("--seed", usage);
        Assert.Contains("--dungeon", usage);
        string paragraph = string.Join("\n", lines.SkipWhile(l => !l.StartsWith("  dnf gunner-check status", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.StartsWith("  dnf ", StringComparison.Ordinal)));
        foreach (string word in new[] { "登记", "施加", "行为", "默认路径", "隔离", "未接线项", "占位项", "退出码为 1", "不打印技能号" })
        {
            Assert.Contains(word, paragraph);
        }
    }

    // ------------------------------------------------------------------ 读不到数据:格式完整的失败汇总

    [Fact]
    public void AnUnreadableDataDirectoryEndsInAWellFormedFailureSummaryAndExitCodeOne()
    {
        using var fx = new AvatarFixture();
        (int code, string[] lines) = Capture(() => GunnerStatusCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.True(lines.Length >= 5, string.Join("\n", lines));
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        int checks = int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture);
        int failures = int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.True(failures > 0 && failures <= checks);
        Assert.Equal("有 " + failures.ToString(CultureInfo.InvariantCulture) + " 项失败", lines[^1]);
        Assert.Equal(failures, lines.Count(l => l.StartsWith("  [失败] ", StringComparison.Ordinal)));
        (int routedCode, string[] routed) = Capture(() => GunnerCheck.Run(Location(fx.Root), new Options(), new[] { "status" }));
        Assert.Equal(code, routedCode);
        Assert.Equal(lines.Take(lines.Length - 2), routed.Take(routed.Length - 2));
    }

    [Fact]
    public void TheRegistrationLineAndTheTwoClosingLinesArePrintedEvenWhenNoDataCanBeRead()
    {
        using var fx = new AvatarFixture();
        (int _, string[] lines) = Capture(() => GunnerStatusCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal("登记:怪物载荷 4 条(2 个职业 × 2 个技能),已接线的类别词 6 个,折叠核对:通过", lines[0]);
        Assert.StartsWith("未接线项 0 个()", lines[^4]);              // 一个职业也没核对到,没有登记的未接线项可数
        Assert.Equal(GunnerStatusCheck.PlaceholderLine(), lines[^3]);
        Assert.StartsWith("占位项 5 个(", lines[^3]);
    }

    [Fact]
    public void ARoomPoolWithoutRoomsAndAMissingGunTableAreEachRecordedAsTheirOwnFailure()
    {
        using var fx = new AvatarFixture();
        RepackPvf(fx.Root, new[] { new TestData.PvfFileSpec("map/map.lst", TestData.BuildTokenScript(Array.Empty<(byte, int)>()), 0) }, 0);
        (int code, string[] lines) = Capture(() => GunnerStatusCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.Equal(new[] { "副本的房间池里挑不出带怪的普通房间", "枪资料表读不到或没有行" }, FailureTexts(lines));
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        Assert.Equal(((RegistrationChecks() + 2).ToString(CultureInfo.InvariantCulture), "2"), (summary.Groups[1].Value, summary.Groups[2].Value));
    }

    [Fact]
    public void ADataDirectoryWhoseRoomPoolAndGunTableCannotBeReadIsRecordedAsTwoFailuresInsteadOfEscapingFromTheCheck()
    {
        using var fx = new AvatarFixture();
        RepackPvf(fx.Root, new[] { new TestData.PvfFileSpec(GunInfoTable.Path, new byte[64], 0) }, 16);
        (int code, string[] lines) = Capture(() => GunnerStatusCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.Equal(new[] { "副本的房间池读不出(DnfFormatException)", "枪资料表读不出(DnfFormatException)" }, FailureTexts(lines));
    }

    /// <summary>把夹具的 PVF 读出来、加上 <paramref name="extra"/> 的文件重新打包写回;<paramref name="cutBytes"/> 大于 0 时再把末尾砍掉这么多字节(最后一项数据被截断)。</summary>
    private static void RepackPvf(string root, IEnumerable<TestData.PvfFileSpec> extra, int cutBytes)
    {
        string pvfPath = Path.Combine(root, "Script.pvf");
        var files = new List<TestData.PvfFileSpec>();
        using (Dnf.Data.PvfArchive archive = Dnf.Data.PvfArchive.Open(pvfPath))
        {
            foreach (Dnf.Data.PvfEntry entry in archive.Entries)
            {
                files.Add(new TestData.PvfFileSpec(entry.Path, archive.Read(entry), 0));
            }
        }
        files.AddRange(extra);
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(pvfPath, cutBytes > 0 ? pvf.AsSpan(0, pvf.Length - cutBytes).ToArray() : pvf);
    }
}
