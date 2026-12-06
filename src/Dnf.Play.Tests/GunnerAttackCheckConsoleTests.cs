using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<c>gunner-check attack</c> 打到控制台的两处字样(失败行里的链步序号、只差一项失败时的汇总与退出码)。
/// (1)取消环节的每条失败都带"链第 N 步"——N 从 1 数起(<see cref="GroundShotStep"/> 的下标加一),排错的人靠它找到是哪一步;
/// (2)整条命令恰好一项失败时,退出码是 1、汇总写"失败 1 项"、末行写"有 1 项失败"(读不到数据的几条测试里失败数都不止一项,压不出"只有一项"这个边界)。
/// 放在 <see cref="GlobalStateCollection"/>:<see cref="Console.SetOut"/> 改的是全进程的控制台,不能与别的会往控制台写 "[失败]" 行的测试并行。
/// 合成世界与合成技能数据,没有真实数字。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerAttackCheckConsoleTests : IDisposable
{
    private const int Job = JobCombatProfile.GunnerJob;
    private const string FailurePrefix = "  [失败] ";

    private readonly List<AttackRig> _rigs = new();

    /// <summary>成员各一行都写完之后为真:下一个造会话是取消环节的第 0 个探测。</summary>
    private bool _cancelLoopStarted;

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>执行 <paramref name="action"/>,截下它写到控制台的内容(不含空行)。</summary>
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

    // ------------------------------------------------------------------ (1) 失败行里的链步序号

    private const int Members = 3;
    private const int ProbesPerStep = Members + 2 + 2;           // 三个成员、两个非成员、冷却内与魔法不足各一个

    /// <summary>取消环节里第 <paramref name="refuseAt"/> 个探测(从 0 数)造不出会话,别的都正常。</summary>
    private AttackWorld WorldRefusingCancelProbe(int refuseAt)
    {
        int cancelCalls = 0;
        return new AttackWorld
        {
            Job = Job,
            Name = "合成",
            Ids = new Dictionary<string, int>
            {
                ["S58"] = AttackSkillData.S58Id,
                ["S33"] = AttackSkillData.S33Id,
                ["S30"] = AttackSkillData.S30Id,
                ["S21"] = AttackSkillData.S21Id,
                ["S04"] = AttackSkillData.S21Id,                   // 合成目录里没有第二个非成员;限时增益的键在链里一样被挡住
            },
            FarDx = 260,
            Make = request =>
            {
                if (_cancelLoopStarted && cancelCalls++ == refuseAt)
                {
                    return null;
                }
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(Job, 0, xs, vitals: request.Vitals, learnBuff: true, learnS30: true);
                _rigs.Add(rig);
                return rig.S;
            },
        };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AFailureInTheCancelLoopNamesTheChainStepCountedFromOne(int stepIndex)
    {
        var lines = new List<string>();
        AttackWorld world = WorldRefusingCancelProbe(stepIndex * ProbesPerStep);                      // 这一步的第一个成员的探测
        var tally = new GunnerShoot.Tally();

        string[] console = Capture(() => CheckWorld(world, tally, line =>
        {
            lines.Add(line);
            if (lines.Count == Members)
            {
                _cancelLoopStarted = true;
            }
        }));

        string expected = FailurePrefix + "合成 S58 取消 链第 " + (stepIndex + 1).ToString(CultureInfo.InvariantCulture) + " 步 的探测没跑成:带怪物的会话造不出";
        Assert.Equal(new[] { expected }, console.Where(l => l.StartsWith(FailurePrefix, StringComparison.Ordinal)).ToArray());
        Assert.Equal(1, tally.Failures);
    }

    // ------------------------------------------------------------------ (2) 只差一项失败

    [Fact]
    public void ARunWithExactlyOneFailureExitsWithCodeOneAndSaysSoInTheSummary()
    {
        // 合成世界的枪资料表读得出,副本换成一个房间池里一间房也没有的:唯一的失败是"挑不出房间"
        using var world = new GunnerLookWorld(GunShotSpec.WithAttackSkills, Job);
        var opts = new Options { Dungeon = "dungeon/nowhere/nowhere.dgn" };
        int code = -1;

        string[] lines = Capture(() => code = GunnerAttackCheck.Run(new DnfLocation(world.Fx.Root, "", "", "", ""), opts));

        Assert.Equal(new[] { FailurePrefix + "副本的房间池里挑不出带怪的普通房间" }, lines.Where(l => l.StartsWith(FailurePrefix, StringComparison.Ordinal)).ToArray());
        Assert.Equal(1, code);
        Assert.Matches(new Regex(@"^核对 \d+ 项,失败 1 项\(用时 \d+\.\d 秒\)$", RegexOptions.CultureInvariant), lines[^2]);
        Assert.Equal("有 1 项失败", lines[^1]);
    }
}
