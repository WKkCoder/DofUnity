using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<see cref="GunnerAttackCheck.Group"/>(把一组"采样 + 判据"包起来的那一层)自己的行为。
/// 其它测试类是借整套核对间接用到它;这里直接钉它的四条承诺:(1)判据逐条记进计数,新增一条失败这一组就返回假、没有新增就返回真(不管之前别的组失败了几条);
/// (2)探测没摆出来(<c>SampleFailed</c>,私有异常,借"造不出会话"与"链走不到请求的那一步"触发)记且只记一条失败,带上采样器给的原因(含链步的序号);
/// (3)抛了别的异常也记且只记一条失败,带上异常类型名,这一组返回假;(4)内存不足(<see cref="OutOfMemoryException"/>)不吞,照常往外抛。
/// 失败的那一行会写到控制台(<see cref="GunnerShoot.Tally.Check"/>),所以放进串行集合、把输出接下来逐字核对。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerAttackCheckGroupTests
{
    /// <summary>接住控制台输出跑一次 <see cref="GunnerAttackCheck.Group"/>。</summary>
    private static (bool Ok, string Console) Run(GunnerShoot.Tally tally, string name, Func<List<(bool Ok, string What)>> body)
    {
        TextWriter old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            bool ok = Group(tally, name, body);
            return (ok, writer.ToString());
        }
        finally
        {
            Console.SetOut(old);
        }
    }

    /// <summary>计数里已经有一条通过、两条失败(别的组留下的)的计数器。</summary>
    private static GunnerShoot.Tally Used()
    {
        var tally = new GunnerShoot.Tally();
        TextWriter old = Console.Out;
        Console.SetOut(new StringWriter());
        try
        {
            tally.Check(true, "之前的通过");
            tally.Check(false, "之前的失败一");
            tally.Check(false, "之前的失败二");
        }
        finally
        {
            Console.SetOut(old);
        }
        Assert.Equal((3, 2), (tally.Checks, tally.Failures));
        return tally;
    }

    private static List<(bool Ok, string What)> Checks(params bool[] oks)
    {
        return oks.Select((ok, i) => (ok, "第 " + i + " 条")).ToList();
    }

    [Theory]
    [InlineData(new bool[0], true, 0, 0)]
    [InlineData(new[] { true }, true, 1, 0)]
    [InlineData(new[] { true, true, true }, true, 3, 0)]
    [InlineData(new[] { false }, false, 1, 1)]
    [InlineData(new[] { true, false, true }, false, 3, 1)]
    [InlineData(new[] { false, true, false }, false, 3, 2)]
    public void EveryCheckOfTheBodyIsCountedAndTheGroupIsGreenOnlyWhenNoneOfThemFailed(bool[] oks, bool expected, int checks, int failures)
    {
        GunnerShoot.Tally tally = Used();                 // 之前别的组已经失败了两条:返回值只看这一组自己新增的
        (bool ok, string console) = Run(tally, "G", () => Checks(oks));

        Assert.Equal(expected, ok);
        Assert.Equal(3 + checks, tally.Checks);
        Assert.Equal(2 + failures, tally.Failures);
        Assert.Equal(failures, console.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("[失败] 第 ")));
    }

    [Fact]
    public void AGroupThatCouldNotBeSampledIsOneNewFailureWithTheSamplersReasonAndFailsTheGroup()
    {
        // 造不出会话:采样器抛出私有的 SampleFailed("带怪物的会话造不出");Group 把它记成"…的探测没跑成:原因"
        var world = new AttackWorld { Job = JobCombatProfile.GunnerJob, Name = "合成", Ids = new Dictionary<string, int> { ["S58"] = 1 }, FarDx = 260, Make = _ => null };
        GunnerShoot.Tally tally = Used();

        (bool ok, string console) = Run(tally, "G1", () =>
        {
            SampleRun(world, "S58", false);
            return Checks(true);
        });

        Assert.False(ok);
        Assert.Equal((4, 3), (tally.Checks, tally.Failures));
        Assert.Equal("  [失败] G1 的探测没跑成:带怪物的会话造不出" + Environment.NewLine, console);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(KeyNotFoundException))]
    [InlineData(typeof(Exception))]
    public void AnyOtherExceptionIsOneNewFailureNamingItsTypeAndFailsTheGroup(Type exceptionType)
    {
        GunnerShoot.Tally tally = Used();

        (bool ok, string console) = Run(tally, "G2", () => throw (Exception)Activator.CreateInstance(exceptionType));

        Assert.False(ok);                                              // 抛异常的这一组必须红(不能因为"没有判据失败"被当成通过)
        Assert.Equal((4, 3), (tally.Checks, tally.Failures));          // 恰好多一条检查、多一条失败
        Assert.Equal("  [失败] G2 核对中抛了 " + exceptionType.Name + Environment.NewLine, console);
    }

    [Theory]
    [InlineData(7, 8)]
    [InlineData(99, 100)]
    public void AChainThatNeverReachesTheRequestedStepIsReportedWithThatStepsOrdinalCountedFromOne(int step, int ordinal)
    {
        // 请求的链步根本不存在(超出枚举范围),开枪链永远走不到:取消采样器在步数上限处放弃,原因里写"第 N 步"(N = 步号 + 1,从 1 数起)
        var rigs = new List<AttackRig>();
        try
        {
            var world = new AttackWorld
            {
                Job = JobCombatProfile.GunnerJob,
                Name = "合成",
                Ids = new Dictionary<string, int> { ["S58"] = AttackSkillData.S58Id },
                FarDx = 260,
                Make = request =>
                {
                    int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                    AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, xs, vitals: request.Vitals, learnBuff: true, learnS30: true);
                    rigs.Add(rig);
                    return rig.S;
                },
            };

            (bool ok, string console) = Run(Used(), "G5", () =>
            {
                SampleCancel(world, "S58", (GroundShotStep)step, CancelMode.Member);
                return Checks(true);
            });

            Assert.False(ok);
            Assert.Equal("  [失败] G5 的探测没跑成:开枪链走不到第 " + ordinal + " 步" + Environment.NewLine, console);
        }
        finally
        {
            foreach (AttackRig rig in rigs)
            {
                rig.Dispose();
            }
        }
    }

    [Fact]
    public void AnExceptionOnAnEmptyTallyStillFailsTheGroupAndCountsOnce()
    {
        var tally = new GunnerShoot.Tally();

        (bool ok, string console) = Run(tally, "G3", () => throw new InvalidOperationException("原因不进输出"));

        Assert.False(ok);
        Assert.Equal((1, 1), (tally.Checks, tally.Failures));
        Assert.Equal("  [失败] G3 核对中抛了 InvalidOperationException" + Environment.NewLine, console);
    }

    [Fact]
    public void OutOfMemoryIsNotSwallowedAndCountsNothing()
    {
        GunnerShoot.Tally tally = Used();

        TextWriter old = Console.Out;
        Console.SetOut(new StringWriter());
        try
        {
            Assert.Throws<OutOfMemoryException>(() => Group(tally, "G4", () => throw new OutOfMemoryException()));
        }
        finally
        {
            Console.SetOut(old);
        }

        Assert.Equal((3, 2), (tally.Checks, tally.Failures));
    }
}
