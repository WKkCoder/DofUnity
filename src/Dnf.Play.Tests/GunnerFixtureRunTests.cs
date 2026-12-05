using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Render.Tests;
using TestData = Dnf.Data.Tests.TestData;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 V1 夹具挑选命令 <c>gunner-fixture</c> 的终端一侧:汇总输出(<see cref="GunnerFixture.Report"/>)、入口 <see cref="GunnerFixture.Run"/> 对读不到数据的目录的失败汇总与退出码 1、
/// 参数校验在打开数据之前、命令在 <c>CommandLine</c> 里的分发、用法文本里的警示。终端输出用 <see cref="Console.SetOut"/> 临时截取;不读真数据,不联网。
/// 要点是"默认什么都不打印":汇总里只有个数与枚举词,物品号、技能号与等级只在 <c>print</c> 给了时才出现在终端、在 <c>--dump</c> 文件里。
/// </summary>
[Collection("ConsoleCapture")]
public sealed class GunnerFixtureRunTests
{
    // 手算计划里用的"号码":下面几个数字在任何不该打印它们的输出里都不许出现
    private const long SecretWeapon = 3999999111;
    private static readonly int[] SecretSkills = { 211, 212, 213, 214 };

    private static readonly Regex Failed = new(@"^夹具没有生成\((\d+) 项问题,用时 \d+\.\d 秒\)$", RegexOptions.CultureInvariant);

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

    private static (int Code, string Text) CaptureError(Func<int> action)
    {
        TextWriter original = Console.Error;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetError(writer);
            int code = action();
            return (code, writer.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }

    private static DnfLocation Location(string dnfDir) => new DnfLocation(dnfDir, "", "", "", "");

    private static string MissingDir() => Path.Combine(Path.GetTempPath(), "v1-no-such-dir-" + Guid.NewGuid().ToString("N"));

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "v1-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static GunnerFixture.Request Request(string dump = null, bool print = false, int level = 0)
        => new GunnerFixture.Request(2, level, 0, 1, print, dump);

    private static GunnerFixture.Resolved Success(GunnerFixture.Plan plan = null)
    {
        plan ??= new GunnerFixture.Plan(2, 70, 0, SecretWeapon, 1,
            new[]
            {
                new GunnerFixture.Placement("S21", 0, SecretSkills[0], 7), new GunnerFixture.Placement("S22", 1, SecretSkills[1], 6),
                new GunnerFixture.Placement("Pa", 6, SecretSkills[2], 5), new GunnerFixture.Placement("S25", 198, SecretSkills[3], 4),
            },
            GunnerFixture.FixtureSkillPoints);
        return new GunnerFixture.Resolved(plan, 41, 17, 1, Array.Empty<string>());
    }

    private static void AssertNoSecrets(IEnumerable<string> lines)
    {
        string text = string.Join("\n", lines);
        Assert.DoesNotContain(SecretWeapon.ToString(CultureInfo.InvariantCulture), text);
        foreach (int skill in SecretSkills)
        {
            Assert.DoesNotContain(skill.ToString(CultureInfo.InvariantCulture), text);
        }
        Assert.DoesNotContain("--equip", text);
        Assert.DoesNotContain("--skill", text);
    }

    // ------------------------------------------------------------------ 汇总输出

    [Fact]
    public void ByDefaultTheSummaryHasOnlyCountsAndWordsAndNeverTheNumbersOfTheFixture()
    {
        (int code, string[] lines) = Capture(() => GunnerFixture.Report(Request(), Success(), "0.5"));
        Assert.Equal(0, code);
        Assert.Equal(new[]
        {
            "夹具:职业 2,批次 1,主角等级来自缺省规则",
            "  武器 1 把(枪的种类 0);技能 4 条(主行 2 格、扩展行 1 格、只进已学 1 条,其中被动 1 条)",
            "  能穿 41 把、画得全 17 把(这一等级下)",
            "夹具完成(用时 0.5 秒)",
        }, lines);
        AssertNoSecrets(lines);
        Assert.DoesNotContain("70", string.Join("\n", lines));                                    // 主角等级也不打印
    }

    [Fact]
    public void ALevelGivenOnTheCommandLineIsSaidSoInTheSummary()
    {
        (_, string[] lines) = Capture(() => GunnerFixture.Report(Request(level: 70), Success(), "1.0"));
        Assert.Equal("夹具:职业 2,批次 1,主角等级来自命令行", lines[0]);
    }

    [Fact]
    public void PrintAddsExactlyOneLineWithTheTokensBeforeTheClosingLine()
    {
        GunnerFixture.Resolved resolved = Success();
        (int code, string[] lines) = Capture(() => GunnerFixture.Report(Request(print: true), resolved, "0.5"));
        Assert.Equal(0, code);
        Assert.Equal(5, lines.Length);
        Assert.Equal(string.Join(" ", GunnerFixture.Tokens(resolved.Plan)), lines[3]);
        Assert.Equal("夹具完成(用时 0.5 秒)", lines[4]);
        Assert.Contains(SecretWeapon.ToString(CultureInfo.InvariantCulture), lines[3]);
        AssertNoSecrets(lines.Where((_, i) => i != 3));                                           // 只有那一行有号码
    }

    [Fact]
    public void DumpWritesTheTokensToTheFileAndTheTerminalOnlySaysHowManyItemsWereWritten()
    {
        string dir = TempDir();
        try
        {
            string file = Path.Combine(dir, "args.txt");
            GunnerFixture.Resolved resolved = Success();
            (int code, string[] lines) = Capture(() => GunnerFixture.Report(Request(dump: file), resolved, "0.5"));
            Assert.Equal(0, code);
            List<string> tokens = GunnerFixture.Tokens(resolved.Plan);
            Assert.Equal(tokens, File.ReadAllLines(file));
            Assert.Equal(5, lines.Length);
            Assert.Equal("已写入给假服的参数 " + tokens.Count.ToString(CultureInfo.InvariantCulture) + " 项(文件里是真实的物品号与技能号,只交给下游进程,不要抄进入库的文件)", lines[3]);
            Assert.Equal("夹具完成(用时 0.5 秒)", lines[4]);
            AssertNoSecrets(lines);                                                               // 写了文件也不把号码打印出来
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DumpAndPrintTogetherWriteTheFileFirstThenPrintTheTokens()
    {
        string dir = TempDir();
        try
        {
            string file = Path.Combine(dir, "args.txt");
            GunnerFixture.Resolved resolved = Success();
            (int code, string[] lines) = Capture(() => GunnerFixture.Report(Request(dump: file, print: true), resolved, "0.5"));
            Assert.Equal(0, code);
            Assert.Equal(6, lines.Length);
            Assert.StartsWith("已写入给假服的参数 ", lines[3]);
            Assert.Equal(string.Join(" ", GunnerFixture.Tokens(resolved.Plan)), lines[4]);
            Assert.Equal("夹具完成(用时 0.5 秒)", lines[5]);
            Assert.True(File.Exists(file));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AFailureListsEveryProblemAndNeitherWritesTheFileNorPrintsTheTokens()
    {
        string dir = TempDir();
        try
        {
            string file = Path.Combine(dir, "args.txt");
            var resolved = new GunnerFixture.Resolved(null, 3, 1, 0, new[] { "甲", "乙" });
            (int code, string[] lines) = Capture(() => GunnerFixture.Report(Request(dump: file, print: true), resolved, "0.5"));
            Assert.Equal(1, code);
            Assert.Equal(new[] { "  [失败] 甲", "  [失败] 乙", "夹具没有生成(2 项问题,用时 0.5 秒)" }, lines);
            Assert.False(File.Exists(file));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ------------------------------------------------------------------ 入口:读不到数据、校验在前

    [Fact]
    public void AnUnreadableDataDirectoryEndsInAWellFormedFailureSummaryAndExitCodeOne()
    {
        // 合成目录里没有枪资料表、技能列表与这个职业的外观:各记各的失败,汇总行格式固定、退出码 1,不写 --dump 文件
        using var fx = new AvatarFixture();
        string dir = TempDir();
        try
        {
            string file = Path.Combine(dir, "args.txt");
            (int code, string[] lines) = Capture(() => GunnerFixture.Run(Location(fx.Root), new Options { JobFilter = 2, DumpFile = file }, new[] { "print" }));
            Assert.Equal(1, code);
            Assert.True(lines.Length >= 3, string.Join("\n", lines));
            Match summary = Failed.Match(lines[^1]);
            Assert.True(summary.Success, lines[^1]);
            Assert.Equal(lines.Length - 1, int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture));
            Assert.All(lines.Take(lines.Length - 1), l => Assert.StartsWith("  [失败] ", l));
            Assert.Contains(lines, l => l.Contains("枪资料表里没有命令行点名的这种枪"));
            Assert.Equal(10, lines.Count(l => l.Contains("读不到")));                              // 九条增益加一条被动,技能目录里一条也没有
            Assert.False(File.Exists(file));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>把夹具目录里的 Script.pvf 拆开重新打包,末尾追加 <paramref name="extra"/> 并把文件末尾砍掉 <paramref name="cutBytes"/> 字节:最后一项被截断,读它时包层抛 <see cref="Dnf.Data.DnfFormatException"/>。</summary>
    private static void RepackPvfWithTruncatedTail(string root, string path)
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
        files.Add(new TestData.PvfFileSpec(path, new byte[64], 0));
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(pvfPath, pvf.AsSpan(0, pvf.Length - 16).ToArray());
    }

    [Fact]
    public void AGunTableThatCannotBeReadIsRecordedExactlyOnceNotTwice()
    {
        using var fx = new AvatarFixture();
        RepackPvfWithTruncatedTail(fx.Root, Dnf.Game.GunInfoTable.Path);
        (int code, string[] lines) = Capture(() => GunnerFixture.Run(Location(fx.Root), new Options { JobFilter = 5 }, Array.Empty<string>()));
        Assert.Equal(1, code);
        Assert.Equal(1, lines.Count(l => l.Contains("枪资料表读不出")));
        Assert.DoesNotContain(lines, l => l.Contains("枪资料表里没有"));                           // 读不出就不再追问"有没有这种枪"
        Assert.Equal(lines.Length - 1, int.Parse(Failed.Match(lines[^1]).Groups[1].Value, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ASkillListThatCannotBeReadIsRecordedAsOneProblemInsteadOfTheTenMissingEntries()
    {
        using var fx = new AvatarFixture();
        RepackPvfWithTruncatedTail(fx.Root, Dnf.Game.GameData.SkillListPath);
        (int code, string[] lines) = Capture(() => GunnerFixture.Run(Location(fx.Root), new Options { JobFilter = 2 }, Array.Empty<string>()));
        Assert.Equal(1, code);
        Assert.Equal(1, lines.Count(l => l.Contains("技能目录读不出")));
        Assert.DoesNotContain(lines, l => l.Contains("读不到"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void AJobFilterThatIsNotAGunnerJobIsRejectedBeforeAnyDataIsOpened(int job)
    {
        // 目录根本不存在:校验在打开数据之前,所以得到的是"用户错误"而不是打开目录失败
        UserError error = Assert.Throws<UserError>(() => GunnerFixture.Run(Location(MissingDir()), new Options { JobFilter = job }, Array.Empty<string>()));
        Assert.Contains("--only-job", error.Message);
    }

    [Theory]
    [InlineData("gun=x", "gun=")]
    [InlineData("batch=3", "batch=")]
    [InlineData("level=0", "level=")]
    [InlineData("nonsense", "nonsense")]
    public void ABadTokenIsRejectedBeforeAnyDataIsOpened(string token, string fragment)
    {
        UserError error = Assert.Throws<UserError>(() => GunnerFixture.Run(Location(MissingDir()), new Options { JobFilter = 2 }, new[] { token }));
        Assert.Contains(fragment, error.Message);
    }

    // ------------------------------------------------------------------ 命令分发与用法文本

    [Fact]
    public void TheCommandIsRoutedThroughTheCommandLineAndUserErrorsGiveExitCodeTwoOnTheErrorStream()
    {
        using var fx = new AvatarFixture();
        string outDir = TempDir();
        try
        {
            (int code, string error) = CaptureError(() => CommandLine.Run(new[] { "gunner-fixture", "--dnf-dir", fx.Root, "--out", outDir, "--only-job", "0" }));
            Assert.Equal(2, code);
            Assert.Contains("--only-job", error);
            // 职业对了就走到本命令自己的失败汇总(合成数据里挑不出夹具):退出码 1
            (int routedCode, string[] lines) = Capture(() => CommandLine.Run(new[] { "gunner-fixture", "--dnf-dir", fx.Root, "--out", outDir, "--only-job", "2" }));
            Assert.Equal(1, routedCode);
            Assert.True(Failed.IsMatch(lines[^1]), lines[^1]);
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }

    [Fact]
    public void TheHelpTextDocumentsEveryOptionAndWarnsThatTheArgumentsHoldRealNumbers()
    {
        (int code, string[] lines) = Capture(() => CommandLine.Run(new[] { "help" }));
        Assert.Equal(0, code);
        string usage = Assert.Single(lines, l => l.StartsWith("  dnf gunner-fixture ", StringComparison.Ordinal));
        foreach (string option in new[] { "--only-job 2|5", "--level N", "--dump", "gun=<种类>", "batch=1|2", "level=N", "print" })
        {
            Assert.Contains(option, usage);
        }
        string body = string.Join("\n", lines.SkipWhile(l => !l.StartsWith("  dnf gunner-fixture ", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.StartsWith("  dnf ", StringComparison.Ordinal)));
        Assert.Contains("默认什么都不打印", body);
        Assert.Contains("真实的物品号与技能号", body);
        Assert.Contains("不要抄进入库的文件", body);
        Assert.Contains("tools/play-gunner-loopback.sh", body);
        Assert.Contains("退出码为 1", body);
    }
}
