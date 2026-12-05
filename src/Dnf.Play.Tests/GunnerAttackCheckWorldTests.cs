using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 的采样器加判据,在测试的合成世界里整条跑通(<see cref="GunnerAttackCheck.CheckWorld"/>):
/// 同一套采样代码(命令行里用本机数据造会话)这里用 <see cref="AttackRig"/> 的合成世界造会话,期望值全部手算(见 <see cref="AttackSkillData"/> 的底稿)。
/// 三件事:(1)合成世界里两个职业整套核对 0 失败(采样器没有造出假的失败,也没有绕开判据),连帧开头不落在步边界上的世界也是(本机数据里有这样的枪,
/// 曾经因为把帧开头取整而误报"晚了一步");(2)往会话里塞一个故意做错的改动,对应那一组判据必须红、别的组不受牵连
/// (采样器真的把错误带到了判据面前,不是只在纯函数层面对称);(3)输出里只有匿名号与"通过 / 失败",没有数字。
/// </summary>
public sealed class GunnerAttackCheckWorldTests : IDisposable
{
    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>合成世界:S58、S33、S30 与限时增益 S21 各占一个快捷格;怪物按出生点(300)加偏移摆在朝右的一侧;范围之外取 260(x = 560,房间里够远)。</summary>
    private AttackWorld World(int job, Action<AttackRig> tweak = null, GunShotSpec spec = null, bool quickGun = false, int gun = 0)
    {
        return new AttackWorld
        {
            Job = job,
            Name = "合成 " + job,
            Ids = new Dictionary<string, int>
            {
                ["S58"] = AttackSkillData.S58Id,
                ["S33"] = AttackSkillData.S33Id,
                ["S30"] = AttackSkillData.S30Id,
                ["S21"] = AttackSkillData.S21Id,
            },
            FarDx = 260,
            Make = request =>
            {
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(job, gun, xs, vitals: request.Vitals, learnBuff: true, learnS30: true, spec: spec, quickGun: quickGun);
                _rigs.Add(rig);
                tweak?.Invoke(rig);
                return rig.S;
            },
        };
    }

    private static (GunnerShoot.Tally Tally, List<string> Lines) Run(AttackWorld world)
    {
        var tally = new GunnerShoot.Tally();
        var lines = new List<string>();
        CheckWorld(world, tally, lines.Add);
        return (tally, lines);
    }

    /// <summary>某一行(以 <paramref name="prefix"/> 开头)里有没有"<paramref name="group"/> 失败"。</summary>
    private static bool Red(IEnumerable<string> lines, string prefix, string group)
    {
        string line = Assert.Single(lines, l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
        Assert.Contains(group + " ", line);
        return line.Contains(group + " 失败", StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ 没有故障:整套通过

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheWholeCheckPassesOnTheSyntheticWorld(int job)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job));
        Assert.Equal(0, tally.Failures);
        Assert.True(tally.Checks > 100, "判据数太少:" + tally.Checks);
        Assert.Equal(4, lines.Count);        // 三条技能各一行加取消一行
        Assert.All(lines, l => Assert.DoesNotContain("失败", l));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.GunnerJob, 3)]
    [InlineData(JobCombatProfile.GunnerJob, 4)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 3)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 4)]
    public void TheWholeCheckPassesForEveryOtherSyntheticGunWhoseSwingAndReloadSpeedsDiffer(int job, int gun)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, gun: gun));
        Assert.Equal(0, tally.Failures);
        Assert.All(lines, l => Assert.DoesNotContain("失败", l));
    }

    [Theory]
    [InlineData(704, 788)]      // 对象帧开头 = 动画毫秒 ÷ 0.788,不落在步边界上(向下取整后正好是步边界)
    [InlineData(733, 820)]
    public void TheObjectAndDurationGroupsPassWhenTheObjectFrameStartIsNotOnAStepBoundary(int speedBase, int expectedSwingPermille)
    {
        // 快枪的合成世界没有地面链的数据(开枪链走不起来),所以这里只跑对象与时长两组的采样加判据
        GunShotSpec spec = GunShotSpec.WithAttackSkillsAndAttackSpeed(speedBase);
        using (AttackRig probe = AttackRig.Create(JobCombatProfile.GunnerJob, 0, spec: spec, quickGun: true))
        {
            probe.Idle(2);
            Assert.Equal(expectedSwingPermille, probe.S.Skills.ShotPlanProbe(probe.Hero).SwingPermille);
        }
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            AttackWorld world = World(job, spec: spec, quickGun: true);
            CastRun run = SampleRun(world, "S58", false);
            Assert.True(run.FrameStartMs % StepMs != 0, "帧开头恰在步边界上,这个样本证明不了什么:" + run.FrameStartMs);
            Assert.All(CheckObjects(run.Obj, 1, run.FrameStartMs, GunnerAttackRules.S58ForwardX, ExpectedHeight(job), "T"), c => Assert.True(c.Ok, c.What));
            Assert.All(CheckDuration(new DurationObs(run.EndMs, run.HoldExpectedMs), "T"), c => Assert.True(c.Ok, c.What));
        }
    }

    [Fact]
    public void TheIntegerTruncatedFrameStartWouldHaveReportedAFalseLateObjectOnTheStepBoundaryWorld()
    {
        // 记下误报是怎么来的:788 千分的世界里对象帧开头 = 动画毫秒 ÷ 0.788,向下取整后落在整十毫秒上,而对象要等计时走到不早于它的下一个步边界才放——
        // 与取整值差整整一步。采样给的是实数帧开头,所以窗口按实数比;下面钉住"取整版的窗口会误报、实数版不会"。
        GunShotSpec spec = GunShotSpec.WithAttackSkillsAndAttackSpeed(704);
        AttackWorld world = World(JobCombatProfile.GunnerJob, spec: spec, quickGun: true);
        CastRun run = SampleRun(world, "S58", false);
        long truncated = (long)Math.Floor(run.FrameStartMs);
        Assert.Equal(0, truncated % StepMs);                                  // 取整后正好在步边界上
        Assert.Equal(StepMs, run.Obj.CreateMs - truncated);                   // 对象在下一个步边界才放:与取整值差整整一步
        Assert.False(run.Obj.CreateMs - truncated < StepMs);                  // 旧窗口(与取整帧开头之差小于一步)会判它"晚了":误报
        Assert.All(CheckObjects(run.Obj, 1, run.FrameStartMs, GunnerAttackRules.S58ForwardX, ExpectedHeight(JobCombatProfile.GunnerJob), "T"), c => Assert.True(c.Ok, c.What));
    }

    // ------------------------------------------------------------------ 取消:允许一侧(成员的取消类别不是"无条件")

    [Theory]
    [InlineData("S58")]
    [InlineData("S33")]
    [InlineData("S30")]
    public void AMemberWhoseShotCancelClassIsNoneMakesTheAllowedSideRedAndNothingElse(string label)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => Slot(rig, label).ShotCancel = GunnerShotCancelClass.None));
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "取消", "允许"));
        Assert.False(Red(lines, "取消", "被挡"));
        Assert.False(Red(lines, "取消", "链继续"));
        foreach (string other in new[] { "S58", "S33", "S30" })
        {
            Assert.False(Red(lines, other + ":", "放出"));           // 不在链里放,技能本身照常
            Assert.False(Red(lines, other + ":", "命中"));
        }
    }

    [Theory]
    [InlineData(GunnerShotCancelClass.ConditionalOnObject)]
    [InlineData(GunnerShotCancelClass.ClassChange)]
    [InlineData(GunnerShotCancelClass.AuxiliaryCommand)]
    [InlineData(GunnerShotCancelClass.Dedicated)]
    public void EveryDeclaredButUnwiredCancelClassAlsoMakesTheAllowedSideRed(GunnerShotCancelClass cancel)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => rig.Slot33.ShotCancel = cancel));
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "取消", "允许"));
    }

    private static HeroSkillSlot Slot(AttackRig rig, string label)
    {
        return label switch
        {
            "S58" => rig.Slot58,
            "S33" => rig.Slot33,
            "S30" => rig.Slot30,
            _ => rig.SlotBuff,
        };
    }

    // ------------------------------------------------------------------ 取消:拒绝一侧(非成员被放行)

    [Theory]
    [InlineData("S21")]
    [InlineData("S04")]
    public void AnOutsiderThatCanBeCastInTheChainMakesTheDeniedSideRedAndNothingElse(string outsider)
    {
        // 把成员 S33 的技能号绑在非成员的匿名号上:链里按它放得出来,"被挡"一侧必须红(增益的键本身不走取消闸门,所以只能这样造一个"放得出的非成员")
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int>
        {
            ["S58"] = AttackSkillData.S58Id,
            ["S33"] = AttackSkillData.S33Id,
            ["S30"] = AttackSkillData.S30Id,
            [outsider] = AttackSkillData.S33Id,
        };
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "取消", "被挡"));
        Assert.False(Red(lines, "取消", "允许"));
        Assert.False(Red(lines, "取消", "链继续"));
    }

    [Fact]
    public void ABuffKeyIsBlockedInTheChainWhateverItsRegisteredCancelClassIs()
    {
        // 限时增益的键走自己的入口(要站着或跑着才放),不问取消闸门:登记成"无条件取消"也不会在链里放出来
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => rig.SlotBuff.ShotCancel = GunnerShotCancelClass.Unconditional));
        Assert.Equal(0, tally.Failures);
        Assert.False(Red(lines, "取消", "被挡"));
    }

    // ------------------------------------------------------------------ 对象与放出

    [Fact]
    public void AnObjectSkillThatDropsNothingMakesItsObjectGroupRedAndOnlyThat()
    {
        // S58 的槽换上身体命中的配方:不再放对象(也不再有保持规则),对象组与时长组红
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => rig.Slot58.Recipe = rig.Slot33.Recipe));
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "S58:", "对象"));
        Assert.False(Red(lines, "S58:", "放出"));
        Assert.False(Red(lines, "S33:", "对象"));
        Assert.False(Red(lines, "S30:", "对象"));
    }

    [Fact]
    public void ABodyHitLabelBoundToTheObjectSkillMakesItsObjectGroupRed()
    {
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int>
        {
            ["S58"] = AttackSkillData.S58Id,
            ["S33"] = AttackSkillData.S58Id,         // 期望不放对象的匿名号绑到了放对象的技能上
            ["S30"] = AttackSkillData.S30Id,
            ["S21"] = AttackSkillData.S21Id,
        };
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "S33:", "对象"));
        Assert.False(Red(lines, "S58:", "对象"));
        Assert.False(Red(lines, "S30:", "对象"));
    }

    [Fact]
    public void AnObjectLabelBoundToABodyHitSkillMakesItsObjectGroupRed()
    {
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int>
        {
            ["S58"] = AttackSkillData.S33Id,         // 期望放一个对象的匿名号绑到了不放对象的技能上
            ["S33"] = AttackSkillData.S33Id,
            ["S30"] = AttackSkillData.S30Id,
            ["S21"] = AttackSkillData.S21Id,
        };
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "S58:", "对象"));
        Assert.False(Red(lines, "S33:", "对象"));
    }

    [Fact]
    public void ASkillThatCannotBeCastMakesItsCastGroupRedAndTheOthersStayGreen()
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => rig.Slot30.Recipe = null));
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "S30:", "放出"));
        Assert.False(Red(lines, "S58:", "放出"));
        Assert.False(Red(lines, "S33:", "放出"));
    }

    [Fact]
    public void ASkillThatIsNotInTheQuickSlotsIsReportedAsFailuresInsteadOfCrashing()
    {
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int>
        {
            ["S58"] = 987654,        // 这个世界里没有这个技能号:没学到
            ["S33"] = AttackSkillData.S33Id,
            ["S30"] = AttackSkillData.S30Id,
            ["S21"] = AttackSkillData.S21Id,
        };
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.True(tally.Failures > 0);
        Assert.True(Red(lines, "S58:", "放出"));
        Assert.True(Red(lines, "S58:", "对象"));
        Assert.True(Red(lines, "S58:", "命中"));
        Assert.False(Red(lines, "S33:", "放出"));
        Assert.False(Red(lines, "S30:", "放出"));
    }

    [Fact]
    public void AWorldThatCannotBuildASessionIsReportedAsFailuresInsteadOfCrashing()
    {
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Make = _ => null;
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.True(tally.Failures > 0);
        Assert.All(lines.Take(3), l => Assert.Contains("失败", l));
        Assert.Contains("失败", lines[3]);
    }

    [Fact]
    public void AWorldWithoutAGroupMemberSimplySkipsItsLine()
    {
        AttackWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int> { ["S58"] = AttackSkillData.S58Id, ["S21"] = AttackSkillData.S21Id };
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.Equal(0, tally.Failures);
        Assert.Equal(2, lines.Count);                 // S58 一行加取消一行
        Assert.StartsWith("    S58:", lines[0]);
        Assert.Contains("成员 S58 ", lines[1]);
        Assert.DoesNotContain("S33", lines[1]);
        Assert.DoesNotContain("S30", lines[1]);
    }

    // ------------------------------------------------------------------ 输出里没有数字

    [Fact]
    public void TheLinesCarryOnlyAnonymousLabelsAndPassOrFailWords()
    {
        (GunnerShoot.Tally _, List<string> lines) = Run(World(JobCombatProfile.FemaleGunnerJob));
        foreach (string line in lines)
        {
            string withoutLabels = Regex.Replace(line, @"S\d\d", string.Empty);
            Assert.DoesNotMatch(@"\d", withoutLabels);
        }
    }
}
