using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render.Tests;
using TestData = Dnf.Data.Tests.TestData;

namespace Dnf.Play.Tests;

/// <summary>
/// 检查命令 <c>gunner-check special</c> 的入口 <see cref="GunnerSpecialCheck.Run"/> 与它在 <c>gunner-check</c> 里的接线:参数校验(在打开数据之前)、子命令分发、
/// 帮助文本、对读不到数据的目录给出格式完整的失败汇总与退出码 1(每一种读不到各记各的失败,没有"什么也没核对却全部通过")、登记那一行总会打印。
/// 不读真数据,不联网;终端输出用 <see cref="Console.SetOut"/> 临时截取。放在 <see cref="GlobalStateCollection"/>:改的是全进程的控制台,不能与会往控制台写 "[失败]" 行的别的测试并行。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerSpecialCheckRunTests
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

    private static string MissingDir() => Path.Combine(Path.GetTempPath(), "m5c-no-such-dir-" + Guid.NewGuid().ToString("N"));

    private static string[] FailureTexts(string[] lines)
    {
        const string prefix = "  [失败] ";
        return lines.Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l.Substring(prefix.Length)).ToArray();
    }

    /// <summary>登记核对本身产生的判据个数(与命令里第一步同一份采样):读不到数据时汇总里的"核对 N 项"至少有这么多。</summary>
    private static int RegistrationChecks()
    {
        (List<GunnerSpecialCheck.RegisteredShot> entries, GunnerSpecialCheck.ShotScopeProbe probe) = GunnerSpecialCheck.SampleRegistration(SkillRecipes.Default);
        return GunnerSpecialCheck.CheckRegistration(entries, new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob }, GunnerSpecialCheck.Labels, probe).Count;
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
        // 目录根本不存在:校验在打开数据之前,所以得到的是"用户错误"而不是打开目录失败
        UserError error = Assert.Throws<UserError>(() => GunnerSpecialCheck.Run(Location(MissingDir()), new Options { JobFilter = job }));
        Assert.Contains("--only-job", error.Message);
    }

    [Fact]
    public void TheSpecialSubcommandOfTheGunnerCheckCommandRunsThisCheck()
    {
        // `gunner-check special` 经子命令分发进来:走到本检查自己的选项校验,不是"需要一个子命令"
        UserError error = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { "special" }));
        Assert.Contains("--only-job", error.Message);
        Assert.DoesNotContain("需要一个子命令", error.Message);
    }

    [Fact]
    public void TheOtherSubcommandsAreStillRoutedToTheirOwnChecks()
    {
        // 接上 special 时没有挤掉 buffs、wire 与 attack:它们的职业过滤校验仍然走自己的入口
        foreach (string sub in new[] { "buffs", "wire", "attack" })
        {
            UserError job = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options { JobFilter = 0 }, new[] { sub }));
            Assert.Contains("--only-job", job.Message);
        }
    }

    [Fact]
    public void TheUsageMessageListsEverySubcommandIncludingSpecial()
    {
        UserError none = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options(), Array.Empty<string>()));
        Assert.Contains("profile|combat|look|shoot|ground|feel|aim|buffs|wire|attack|status|special", none.Message);
        UserError unknown = Assert.Throws<UserError>(() => GunnerCheck.Run(Location(MissingDir()), new Options(), new[] { "no-such-sub" }));
        Assert.Contains("status|special", unknown.Message);
    }

    [Fact]
    public void TheHelpTextDescribesTheSpecialSubcommandAndEveryOptionItUnderstands()
    {
        (int code, string[] lines) = Capture(() => CommandLine.Run(new[] { "help" }));
        Assert.Equal(0, code);
        string usage = Assert.Single(lines, l => l.StartsWith("  dnf gunner-check special", StringComparison.Ordinal));
        Assert.Contains("--only-job", usage);
        Assert.Contains("--seed", usage);
        Assert.Contains("--dungeon", usage);
        string paragraph = string.Join("\n", lines.SkipWhile(l => !l.StartsWith("  dnf gunner-check special", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.StartsWith("  dnf ", StringComparison.Ordinal)));
        foreach (string word in new[] { "登记", "放出", "链形状", "时长", "子弹与伤害", "取消", "回归", "未接线项", "退出码为 1", "不打印技能号" })
        {
            Assert.Contains(word, paragraph);
        }
    }

    [Fact]
    public void TheHelpTextOfTheAttackSubcommandIsStillThereAndStillSeparateFromTheSpecialOne()
    {
        (int _, string[] lines) = Capture(() => CommandLine.Run(new[] { "help" }));
        Assert.Single(lines, l => l.StartsWith("  dnf gunner-check attack", StringComparison.Ordinal));
        Assert.Single(lines, l => l.StartsWith("  dnf gunner-check special", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ 读不到数据:格式完整的失败汇总

    [Fact]
    public void AnUnreadableDataDirectoryEndsInAWellFormedFailureSummaryAndExitCodeOne()
    {
        // 合成目录里没有枪资料表与副本房间,核对命令不抛、把读不到的东西记成失败,汇总行格式固定、退出码 1
        using var fx = new AvatarFixture();
        (int code, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.True(lines.Length >= 4, string.Join("\n", lines));
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        int checks = int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture);
        int failures = int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture);
        Assert.True(failures > 0 && failures <= checks);
        Assert.Equal("有 " + failures.ToString(CultureInfo.InvariantCulture) + " 项失败", lines[^1]);
        Assert.Equal(failures, lines.Count(l => l.StartsWith("  [失败] ", StringComparison.Ordinal)));              // 每个失败项各打一行
        // 路由进来的输出与直接调入口一致(汇总行里的用时除外)
        (int routedCode, string[] routed) = Capture(() => GunnerCheck.Run(Location(fx.Root), new Options(), new[] { "special" }));
        Assert.Equal(code, routedCode);
        Assert.Equal(lines.Take(lines.Length - 2), routed.Take(routed.Length - 2));
    }

    [Fact]
    public void TheRegistrationLineAndTheUnwiredLineArePrintedEvenWhenNoDataCanBeRead()
    {
        using var fx = new AvatarFixture();
        (int _, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal("登记:本批 8 条(2 个职业 × 4 个技能),越界 0 条,作用域探测:通过", lines[0]);
        Assert.StartsWith("未接线项 0 个", lines[^3]);            // 一个职业也没核对到,没有登记的占位可数
        Assert.Contains("只计数不取数", lines[^3]);
    }

    [Fact]
    public void ARoomPoolWithoutRoomsAndAMissingGunTableAreEachRecordedAsTheirOwnFailure()
    {
        // 读得出(没有抛异常)却什么也没有:副本的房间池是空的、没有枪资料表(缺文件是空表)。两样都得各记一项失败,否则"什么也没核对"会以"全部通过"收场。
        using var fx = new AvatarFixture();
        RepackPvf(fx.Root, new[] { new TestData.PvfFileSpec("map/map.lst", TestData.BuildTokenScript(Array.Empty<(byte, int)>()), 0) }, 0);
        (int code, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.Equal(new[] { "副本的房间池里挑不出带怪的普通房间", "枪资料表读不到或没有行" }, FailureTexts(lines));
        Match summary = SummaryLine.Match(lines[^2]);
        Assert.True(summary.Success, lines[^2]);
        Assert.Equal(((RegistrationChecks() + 2).ToString(CultureInfo.InvariantCulture), "2"), (summary.Groups[1].Value, summary.Groups[2].Value));   // 登记之外只有这两项核对,两项都失败:没有继续往下假装核对
    }

    [Fact]
    public void ADataDirectoryWhoseRoomPoolAndGunTableCannotBeReadIsRecordedAsTwoFailuresInsteadOfEscapingFromTheCheck()
    {
        // 房间池的脚本缺失(夹具里没有 map.lst)与枪资料表的数据被截断:读它们时抛 DnfFormatException,核对命令各记一项失败,异常不能逃出入口
        using var fx = new AvatarFixture();
        RepackPvf(fx.Root, new[] { new TestData.PvfFileSpec(GunInfoTable.Path, new byte[64], 0) }, 16);
        (int code, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options()));
        Assert.Equal(1, code);
        Assert.Equal(new[] { "副本的房间池读不出(DnfFormatException)", "枪资料表读不出(DnfFormatException)" }, FailureTexts(lines));
    }

    [Fact]
    public void AValidJobFilterOnAnUnreadableDirectoryStillEndsInTheSameWellFormedFailure()
    {
        using var fx = new AvatarFixture();
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            (int code, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options { JobFilter = job }));
            Assert.Equal(1, code);
            Assert.True(SummaryLine.IsMatch(lines[^2]), lines[^2]);
        }
    }

    // ------------------------------------------------------------------ 输出里没有路径与脚本文件名

    [Fact]
    public void TheOutputOfAnUnreadableRunPrintsNoPathsOrScriptFileNames()
    {
        using var fx = new AvatarFixture();
        (int _, string[] lines) = Capture(() => GunnerSpecialCheck.Run(Location(fx.Root), new Options()));
        string all = string.Join("\n", lines);
        Assert.DoesNotContain(fx.Root, all);                                       // 不打印本机路径
        Assert.DoesNotContain(".skl", all);                                        // 不打印脚本文件名
        Assert.DoesNotContain(".pvf", all);
    }

    /// <summary>
    /// 把夹具目录里的 Script.pvf 拆开重新打包(原有的项按原顺序,stringtable.bin 仍是第一项,所以数据目录照常打得开),末尾追加 <paramref name="extra"/>;
    /// <paramref name="cutBytes"/> 大于 0 时再把文件末尾砍掉这么多字节:最后一项的数据被截断,读它时包层抛 <see cref="Dnf.Data.DnfFormatException"/>。
    /// </summary>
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
