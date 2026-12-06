using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<c>gunner-check attack</c> 自己"接线"部分的测试。<see cref="GunnerAttackCheckTests"/> 钉每个判据函数,<see cref="GunnerAttackCheckWorldTests"/> 往会话里塞错、
/// 看对应那一组判据变红;这里钉的是把它们串起来的那一层(<see cref="GunnerAttackCheck.CheckWorld"/> 与采样器里的几处回退):
/// (1)取消环节的汇总三个词("允许"、"被挡"、"链继续")是五步累积的——靠前的一步红、靠后的一步绿,词也必须是"失败"(去掉累积、只看最后一组的写法会被抓到);
/// (2)对象组对有对象的技能朝两个方向各采一次、对没有对象的技能只采一次;(3)S58 的时长组在两个枪手职业里都有;
/// (4)魔法值不足被拒绝时"主角不能进技能动作"这一条判据真的接在放出组上;(5)采样器的两处回退(没有开枪方案时挥击与收枪千分取 1000、前方一个候选距离都够不着时身后取第一个候选距离)。
/// 做法:给合成世界的造会话函数套一层记录与改动("第几次造不出来 / 第几次造出来之后改一改"),探测的次序由 <see cref="CheckWorld"/> 的结构决定,先用一次无故障的跑验证次序假设。
/// 全部是合成的:匿名号与合成技能数据(<see cref="AttackSkillData"/>),没有真实数字。
/// </summary>
public sealed class GunnerAttackCheckWiringTests : IDisposable
{
    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>造会话函数的记录与改动:按"第几次调用"与"第几个取消探测 / 空房间探测"指定造不出来或造出来之后改一改。</summary>
    private sealed class Spy
    {
        /// <summary>每次调用:请求、造出的测试台(造不出来是 null)。</summary>
        public readonly List<(AttackSessionRequest Request, AttackRig Rig)> Calls = new();

        /// <summary>绝对第几次调用(从 0 数)造不出来。</summary>
        public readonly HashSet<int> RefuseCall = new();

        /// <summary>取消环节里第几个探测(从 0 数,环节开头由 <see cref="Run"/> 从日志回调里记下)造不出来。</summary>
        public readonly HashSet<int> RefuseCancelProbe = new();

        /// <summary>第几个"空房间放一次"的探测(没有怪物、主角没有生命魔法值;从 0 数)造不出来。</summary>
        public readonly HashSet<int> RefuseRun = new();

        public readonly Dictionary<int, Action<AttackRig>> TweakCall = new();
        public readonly Dictionary<int, Action<AttackRig>> TweakRun = new();
        public Action<AttackRig> TweakAll;

        /// <summary>取消环节的第一个探测是绝对第几次调用(-1 = 还没到)。</summary>
        public int CancelStart = -1;

        public int RunCount;
    }

    private static Dictionary<string, int> StandardIds() => new()
    {
        ["S58"] = AttackSkillData.S58Id,
        ["S33"] = AttackSkillData.S33Id,
        ["S30"] = AttackSkillData.S30Id,
        ["S21"] = AttackSkillData.S21Id,
    };

    /// <summary>标准的四个号,再把第二个非成员 S04 绑在限时增益上(合成技能目录里没有 S04 自己的技能;增益的键在链里一样被挡住)。</summary>
    private static Dictionary<string, int> TwoOutsiderIds()
    {
        Dictionary<string, int> ids = StandardIds();
        ids["S04"] = AttackSkillData.S21Id;
        return ids;
    }

    private static int IdOf(string label) => label switch
    {
        "S58" => AttackSkillData.S58Id,
        "S33" => AttackSkillData.S33Id,
        _ => AttackSkillData.S30Id,
    };

    private AttackWorld World(int job, Spy spy, Dictionary<string, int> ids = null)
    {
        return new AttackWorld
        {
            Job = job,
            Name = "合成 " + job,
            Ids = ids ?? StandardIds(),
            FarDx = 260,
            Make = request =>
            {
                int n = spy.Calls.Count;
                bool isRun = !request.Vitals && request.MonsterDx.Count == 0;
                int run = isRun ? spy.RunCount++ : -1;
                bool refuse = spy.RefuseCall.Contains(n)
                    || (spy.CancelStart >= 0 && spy.RefuseCancelProbe.Contains(n - spy.CancelStart))
                    || (isRun && spy.RefuseRun.Contains(run));
                if (refuse)
                {
                    spy.Calls.Add((request, null));
                    return null;
                }
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(job, 0, xs, vitals: request.Vitals, learnBuff: true, learnS30: true);
                _rigs.Add(rig);
                spy.Calls.Add((request, rig));
                spy.TweakAll?.Invoke(rig);
                if (spy.TweakCall.TryGetValue(n, out Action<AttackRig> byCall))
                {
                    byCall(rig);
                }
                if (isRun && spy.TweakRun.TryGetValue(run, out Action<AttackRig> byRun))
                {
                    byRun(rig);
                }
                return rig.S;
            },
        };
    }

    /// <summary>整条核对;成员各一行写完之后(取消环节就要开始)记下下一次造会话是取消环节的第 0 个探测。</summary>
    private static (GunnerShoot.Tally Tally, List<string> Lines) Run(AttackWorld world, Spy spy)
    {
        int members = MemberLabels.Count(l => world.Ids.ContainsKey(l));
        var tally = new GunnerShoot.Tally();
        var lines = new List<string>();
        CheckWorld(world, tally, line =>
        {
            lines.Add(line);
            if (lines.Count == members)
            {
                spy.CancelStart = spy.Calls.Count;
            }
        });
        return (tally, lines);
    }

    private static string LineOf(IEnumerable<string> lines, string prefix)
    {
        return Assert.Single(lines, l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>取消那一行里的三个词:(允许、被挡、链继续),每个是"通过"或"失败"。</summary>
    private static (string Allowed, string Denied, string Blocked) CancelWords(IEnumerable<string> lines)
    {
        string line = LineOf(lines, "取消(链五步)");
        Match m = Regex.Match(line, @"允许 (通过|失败);.*被挡 (通过|失败);成员被冷却或蓝量挡住时链继续 (通过|失败)$");
        Assert.True(m.Success, line);
        return (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
    }

    // ------------------------------------------------------------------ (1) 取消环节的汇总词:五步累积

    public enum Kind
    {
        Member,
        Outsider,
        Cooling,
        NoMp,
    }

    private const int Members = 3;
    private const int Outsiders = 2;

    /// <summary>取消环节里某个探测在环节内的序号:每一步先是各成员,再是各非成员,然后第一个成员的冷却内、魔法不足(见 <see cref="CheckWorld"/>)。</summary>
    private static int ProbeIndex(int step, Kind kind, int which)
    {
        int perStep = Members + Outsiders + 2;
        int within = kind switch
        {
            Kind.Member => which,
            Kind.Outsider => Members + which,
            Kind.Cooling => Members + Outsiders,
            _ => Members + Outsiders + 1,
        };
        return step * perStep + within;
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheCancelLoopRunsFiveStepsOfThreeMembersTwoOutsidersAndTwoBlockedPressesInThatOrder(int job)
    {
        // 前提:下面按探测序号造不出来的做法假设了这个次序与个数;无故障的跑也要整条通过
        var spy = new Spy();
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, spy, TwoOutsiderIds()), spy);

        Assert.Equal(0, tally.Failures);
        Assert.Equal(4, lines.Count);
        Assert.Equal(5 * (Members + Outsiders + 2), spy.Calls.Count - spy.CancelStart);
        Assert.All(spy.Calls.Skip(spy.CancelStart), c =>
        {
            Assert.True(c.Request.Vitals);
            Assert.Equal(new[] { 260 }, c.Request.MonsterDx.ToArray());
        });
        Assert.Contains("成员 S58 S33 S30 允许 通过", LineOf(lines, "取消(链五步)"));
        Assert.Contains("非成员 S21 S04 被挡 通过", LineOf(lines, "取消(链五步)"));
        Assert.Equal(("通过", "通过", "通过"), CancelWords(lines));
    }

    [Theory]
    [InlineData(Kind.Member, 0, 0, "允许")]          // 第 1 步的第一个成员红,后面十几个格子全绿
    [InlineData(Kind.Member, 2, 4, "允许")]          // 第 5 步的最后一个成员红
    [InlineData(Kind.Outsider, 0, 0, "被挡")]        // 第 1 步的第一个非成员红,第二个非成员与后面各步全绿
    [InlineData(Kind.Outsider, 1, 4, "被挡")]        // 第 5 步的最后一个非成员红
    [InlineData(Kind.Cooling, 0, 0, "链继续")]       // 第 1 步的冷却内按键红,同一步的魔法不足与后面各步全绿
    [InlineData(Kind.Cooling, 0, 4, "链继续")]       // 第 5 步的冷却内按键红,紧接着的魔法不足那一格绿
    [InlineData(Kind.NoMp, 0, 0, "链继续")]          // 第 1 步的魔法不足红
    [InlineData(Kind.NoMp, 0, 4, "链继续")]          // 第 5 步的魔法不足红
    public void AFailureInOneProbeOfTheCancelLoopTurnsExactlyItsOwnSummaryWordRed(Kind kind, int which, int step, string red)
    {
        var spy = new Spy();
        spy.RefuseCancelProbe.Add(ProbeIndex(step, kind, which));

        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, spy, TwoOutsiderIds()), spy);

        Assert.Equal(1, tally.Failures);
        Assert.Null(spy.Calls[spy.CancelStart + ProbeIndex(step, kind, which)].Rig);       // 造不出来的就是这一个
        (string allowed, string denied, string blocked) = CancelWords(lines);
        Assert.Equal(red == "允许" ? "失败" : "通过", allowed);
        Assert.Equal(red == "被挡" ? "失败" : "通过", denied);
        Assert.Equal(red == "链继续" ? "失败" : "通过", blocked);
        Assert.DoesNotContain("失败", LineOf(lines, "S58:"));            // 取消环节之外的各组不受牵连
        Assert.DoesNotContain("失败", LineOf(lines, "S33:"));
        Assert.DoesNotContain("失败", LineOf(lines, "S30:"));
    }

    [Fact]
    public void FailuresInEarlyProbesOfAllThreeSidesEachKeepTheirOwnWordRedAtTheSameTime()
    {
        var spy = new Spy();
        spy.RefuseCancelProbe.Add(ProbeIndex(0, Kind.Member, 0));
        spy.RefuseCancelProbe.Add(ProbeIndex(1, Kind.Outsider, 0));
        spy.RefuseCancelProbe.Add(ProbeIndex(2, Kind.Cooling, 0));

        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, spy, TwoOutsiderIds()), spy);

        Assert.Equal(3, tally.Failures);
        Assert.Equal(("失败", "失败", "失败"), CancelWords(lines));
    }

    [Fact]
    public void ABlockedPressThatFailsEarlyIsNotForgivenByTheLaterStepsOfEitherKind()
    {
        // 冷却内按键与魔法不足两种拒绝共用一个累积词:第 2 步的魔法不足红,第 4 步的冷却内按键绿、第 5 步两种都绿,词仍是失败
        var spy = new Spy();
        spy.RefuseCancelProbe.Add(ProbeIndex(1, Kind.NoMp, 0));
        spy.RefuseCancelProbe.Add(ProbeIndex(3, Kind.NoMp, 0));

        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, spy, TwoOutsiderIds()), spy);

        Assert.Equal(2, tally.Failures);
        Assert.Equal(("通过", "通过", "失败"), CancelWords(lines));
    }

    // ------------------------------------------------------------------ (2) 对象组的朝向:有对象的技能两个方向,没有对象的一个方向

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S58", 3, 1)]
    [InlineData(JobCombatProfile.GunnerJob, "S33", 1, 0)]
    [InlineData(JobCombatProfile.GunnerJob, "S30", 1, 0)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S58", 3, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S33", 1, 0)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S30", 1, 0)]
    public void OnlyTheObjectSkillIsSampledInBothFacingsAndOnlyTheHoldRuleSkillGetsAnExtraRun(int job, string label, int runs, int facingLeft)
    {
        // "空房间放一次"的探测:S58 三次(对象组朝出生朝向与朝反向各一次、时长组一次),S33 与 S30 各一次(对象组只有出生朝向)
        var spy = new Spy();
        AttackWorld world = World(job, spy, new Dictionary<string, int> { [label] = IdOf(label), ["S21"] = AttackSkillData.S21Id });

        (GunnerShoot.Tally tally, List<string> lines) = Run(world, spy);

        Assert.Equal(0, tally.Failures);
        List<AttackRig> emptyRoomRuns = spy.Calls.Where(c => !c.Request.Vitals && c.Request.MonsterDx.Count == 0).Select(c => c.Rig).ToList();
        Assert.Equal(runs, emptyRoomRuns.Count);
        Assert.Equal(facingLeft, emptyRoomRuns.Count(r => r.Hero.FacingLeft));
        Assert.Equal(2, lines.Count);                 // 该技能一行加取消一行
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheObjectOfEitherFacingSampleReachesTheObjectGroupVerdict(int ordinalOfTheFacingSample)
    {
        // 对象组的两次采样(朝出生朝向、朝反向)都把结果交给判据:改坏其中任意一次的会话,对象组红(别的组不受牵连)
        var spy = new Spy();
        spy.TweakRun[ordinalOfTheFacingSample] = rig => rig.Slot58.Recipe = rig.Slot33.Recipe;       // 不再放对象
        AttackWorld world = World(JobCombatProfile.GunnerJob, spy, new Dictionary<string, int> { ["S58"] = AttackSkillData.S58Id, ["S21"] = AttackSkillData.S21Id });

        (GunnerShoot.Tally tally, List<string> lines) = Run(world, spy);

        Assert.True(tally.Failures > 0);
        Assert.StartsWith("S58:放出 通过、对象 失败、命中 通过", LineOf(lines, "S58:").TrimStart());
        List<AttackRig> emptyRoomRuns = spy.Calls.Where(c => !c.Request.Vitals && c.Request.MonsterDx.Count == 0).Select(c => c.Rig).ToList();
        Assert.False(emptyRoomRuns[0].Hero.FacingLeft);           // 前提:第 0 个空房间探测是朝出生朝向、第 1 个是朝反向
        Assert.True(emptyRoomRuns[1].Hero.FacingLeft);
    }

    // ------------------------------------------------------------------ (3) 时长组:S58 在两个枪手职业里都有

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheHoldRuleSkillGetsItsDurationGroupInBothGunnerJobsAndTheBodyHitSkillsDoNot(int job)
    {
        var spy = new Spy();

        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, spy), spy);

        Assert.Equal(0, tally.Failures);
        Assert.Equal("S58:放出 通过、对象 通过、命中 通过、时长 通过", LineOf(lines, "S58:").TrimStart());
        Assert.Equal("S33:放出 通过、对象 通过、命中 通过", LineOf(lines, "S33:").TrimStart());
        Assert.Equal("S30:放出 通过、对象 通过、命中 通过", LineOf(lines, "S30:").TrimStart());
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ADurationProbeThatCannotBeBuiltMakesTheDurationGroupRedInBothGunnerJobs(int job)
    {
        var spy = new Spy();
        spy.RefuseRun.Add(2);              // S58 的第三个空房间探测就是时长组的那一个

        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, spy), spy);

        Assert.Equal(1, tally.Failures);
        Assert.Equal("S58:放出 通过、对象 通过、命中 通过、时长 失败", LineOf(lines, "S58:").TrimStart());
        Assert.DoesNotContain("失败", LineOf(lines, "S33:"));
        Assert.DoesNotContain("失败", LineOf(lines, "S30:"));
        Assert.Equal(("通过", "通过", "通过"), CancelWords(lines));
    }

    // ------------------------------------------------------------------ (4) 放出组:魔法值不足被拒绝时主角不能进技能动作

    /// <summary>放出组的第三个会话(S58 的第 0 个技能组:满蓝放一次 → 魔法值恰等于耗蓝 → 魔法值少一点)就是"少一点"的那个;让主角在按键之前已经在放别的技能。</summary>
    private static void StartAnotherSkillMotion(AttackRig rig)
    {
        Assert.True(rig.Hero.BeginSkillMotion(AttackSkillData.S33Id, GunnerAttackRules.S33MotionIndex, 0.0, 0.0));
    }

    [Fact]
    public void ThePremise_ARefusedPressWithTheHeroAlreadyInASkillMotionIsOnlyCaughtByTheOutOfSkillCheck()
    {
        var spy = new Spy();
        spy.TweakCall[1] = StartAnotherSkillMotion;                   // 直接调 SampleMpEdges:第 0 个会话是恰等于耗蓝,第 1 个是少一点
        AttackWorld world = World(JobCombatProfile.GunnerJob, spy);

        (CastObs exact, RefusalObs low) = SampleMpEdges(world, "S58");

        Assert.Equal(SkillCastResult.NoMp, low.Result);                // 魔法值不够:结果照旧是"魔法不足"
        Assert.True(low.InSkill);                                      // 可是主角在技能动作里
        Assert.All(CheckCast(exact, "T"), c => Assert.True(c.Ok, c.What));
        Assert.All(CheckRefusal(low, SkillCastResult.NoMp, false, "T"), c => Assert.True(c.Ok, c.What));      // 不要求"在技能动作之外"时没有任何一条红
        Assert.Single(CheckRefusal(low, SkillCastResult.NoMp, true, "T"), c => !c.Ok);                      // 要求时恰有一条红:进了技能动作
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ARefusedLowManaPressWithTheHeroInASkillMotionMakesTheCastGroupRed(int job)
    {
        var spy = new Spy();
        spy.TweakCall[2] = StartAnotherSkillMotion;                   // CheckWorld 里第一个成员(S58)放出组的第三个会话
        AttackWorld world = World(job, spy);

        (GunnerShoot.Tally tally, List<string> lines) = Run(world, spy);

        Assert.Equal(1, tally.Failures);
        Assert.Equal("S58:放出 失败、对象 通过、命中 通过、时长 通过", LineOf(lines, "S58:").TrimStart());
        Assert.DoesNotContain("失败", LineOf(lines, "S33:"));
        Assert.DoesNotContain("失败", LineOf(lines, "S30:"));
        Assert.Equal(("通过", "通过", "通过"), CancelWords(lines));
    }

    // ------------------------------------------------------------------ (5) 采样器的回退

    [Fact]
    public void WithoutAShotPlanTheSwingAndReloadSpeedsFallBackToTheNeutralThousand()
    {
        // 会话没有开枪方案(探针为空)时:挥击与收枪千分都取中性 1000——产品那一侧(HeroSkills.SwingPermilleOf / ReloadPermilleOf)也取 1000,所以两边一致、整套通过;
        // 采样器里的两个回退写成别的数,期望的帧开头或保持时长就与产品差一点点
        var spy = new Spy { TweakAll = rig => rig.S.Skills.ShotPlanProbe = null };
        AttackWorld world = World(JobCombatProfile.GunnerJob, spy);

        CastRun run = SampleRun(world, "S58", false);

        AttackRig rig = spy.Calls[0].Rig;
        Assert.Null(rig.S.Skills.ShotPlanProbe);
        int animMs = rig.Hero.EtcFrameStartMs(GunnerAttackRules.S58MotionIndex, GunnerAttackRules.S58ObjectFrame);
        int recovery = rig.Slot58.Def.GetStatic(GunnerAttackRules.S58RecoveryStaticIndex, false);
        Assert.True(recovery > 0, "前提:恢复值是正数,收枪千分的回退才影响结果");
        Assert.Equal((double)animMs, run.FrameStartMs);                                          // 挥击千分 1000:帧开头的墙钟 = 动画毫秒
        Assert.Equal(animMs + recovery, run.HoldExpectedMs);                                     // 收枪千分 1000:恢复值原样加上
        Assert.All(CheckDuration(new DurationObs(run.EndMs, run.HoldExpectedMs), "T"), c => Assert.True(c.Ok, c.What));
    }

    [Fact]
    public void WhenNoFrontCandidateGapIsInReachTheBehindProbeUsesTheFirstCandidateGap()
    {
        // 前方的候选距离一个都够不着(都在范围之外):身后的那一个怪摆在第一个候选距离上(不是第二个)
        var spy = new Spy();
        AttackWorld world = World(JobCombatProfile.GunnerJob, spy);
        world.HitGaps = new[] { 300, 320, 340 };

        HitObs obs = SampleHits(world, "S33");

        Assert.Equal(new[] { 0, 0, 0 }, obs.Front.ToArray());            // 前提:真的一个都够不着
        Assert.Equal(5, spy.Calls.Count);                                  // 三个前方、一个身后、一个范围之外
        Assert.Equal(new[] { 300 }, spy.Calls[3].Request.MonsterDx.ToArray());
        Assert.Equal(new[] { 260 }, spy.Calls[4].Request.MonsterDx.ToArray());
    }

    [Fact]
    public void WhenSomeFrontCandidateGapsAreInReachTheBehindProbeUsesTheFarthestOneThatWasHit()
    {
        var spy = new Spy();
        AttackWorld world = World(JobCombatProfile.GunnerJob, spy);

        HitObs obs = SampleHits(world, "S33");

        int farthest = Enumerable.Range(0, obs.Front.Count).Last(i => obs.Front[i] >= 1);
        Assert.True(farthest >= 0 && farthest < DefaultHitGaps.Length - 1, "前提:够得着的最远一个不是最后一个候选(够不着的也有)");
        Assert.Equal(DefaultHitGaps.Length + 2, spy.Calls.Count);
        Assert.Equal(new[] { DefaultHitGaps[farthest] }, spy.Calls[DefaultHitGaps.Length].Request.MonsterDx.ToArray());
    }
}
