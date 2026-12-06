using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check status</c> 的采样器加判据,在测试的合成世界里整条跑通(<see cref="GunnerStatusCheck.CheckWorld"/>):
/// 同一套采样代码(命令行里用本机数据造会话)这里用 <see cref="AttackRig"/> 的合成世界造会话(S33 走真实的放技能链路,S05 没有可放的合成技能,
/// 用 <see cref="StatusWorld.LoadFreeze"/> 把虚构的冰冻持有物直接装进会话,之后仍是真实的开枪链路)。
/// 三件事:(1)合成世界里两个职业整套核对 0 失败(采样器没有造出假的失败);(2)往世界里塞一个故意做错的改动,对应那一组判据必须红
/// (采样器真的把错误带到了判据面前,不是只在纯函数层面对称);(3)输出里只有匿名号与"通过 / 失败"。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerStatusCheckWorldTests : IDisposable
{
    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    private StatusWorld World(int job, Func<StatusSessionRequest, int, StatusSessionRequest> tweakRequest = null, bool withS33 = true, bool withFreeze = true, Action<RoomCombatSession> loadFreeze = null, bool fixedDice = false)
    {
        int calls = 0;
        return new StatusWorld
        {
            Job = job,
            Name = "合成 " + job,
            Ids = withS33 ? new Dictionary<string, int> { ["S33"] = AttackSkillData.S33Id } : new Dictionary<string, int>(),
            Far = 200,
            Near = new[] { 80, 140 },
            StunGaps = new[] { 500, 60, 100 },                 // 第一个够不着:采样器要往后试
            FreezeGaps = new[] { 500, 100, 160 },
            PlainGap = 100,
            Make = request =>
            {
                StatusSessionRequest r = tweakRequest == null ? request : tweakRequest(request, calls++);
                int[] xs = r.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(job, 0, xs, vitals: r.Vitals);
                _rigs.Add(rig);
                if (fixedDice)
                {
                    rig.S.MonsterStatusRandom = new ScriptedRandom(0.0);        // 掷骰恒为 0:几率为正就必中(采样器自己的计数才有确定的预期)
                }
                return rig.S;
            },
            LoadFreeze = withFreeze ? (loadFreeze ?? (s => s.Buffs.LoadHolding(MonsterStatusKit.FreezingHolding(1000, 1, 800, ammo: 50)))) : s => { },
        };
    }

    private static (GunnerShoot.Tally Tally, string Output) Run(StatusWorld world, bool full = true)
    {
        var tally = new GunnerShoot.Tally();
        TextWriter old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            CheckWorld(world, tally, full, 1);
        }
        finally
        {
            Console.SetOut(old);
        }
        return (tally, writer.ToString());
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheWholeCheckPassesOnTheSyntheticWorld(int job)
    {
        (GunnerShoot.Tally tally, string output) = Run(World(job));
        Assert.True(tally.Failures == 0, output);
        // 合成世界里整套判据的总项数钉死(少了一组采样或判据就会变)。MS-1 末为 151;MS-1-F2 R3 在等级差判据里多了一条"状态等级为 0 的样本挂上了"(冰冻、眩晕各一次):153
        Assert.Equal(153, tally.Checks);
    }

    /// <summary>候选距离里第一个"打中且怪物还活着"的样本(与载荷流程取样挑好样本的口径一致)。</summary>
    private static PayloadObs FirstGood(IEnumerable<int> gaps, Func<int, PayloadObs> sample)
    {
        foreach (int gap in gaps)
        {
            PayloadObs o = sample(gap);
            if (o.Hits >= 1 && o.Alive)
            {
                return o;
            }
        }
        throw new InvalidOperationException("没有好样本");
    }

    [Fact]
    public void TheStunSampleStopsRightAtTheFirstHitAndCountsItsRollAndItsApplication()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob, fixedDice: true);
        PayloadObs o = FirstGood(world.StunGaps, gap => SampleStun(world, gap));
        Assert.Equal((1, 1, 1, true), (o.Hits, o.Rolls, o.Applied, o.Alive));       // 只数到第一次命中(打中之后不再多打),一次掷骰、一次挂上,怪物还活着
    }

    [Fact]
    public void TheFreezeSampleStopsRightAtTheFirstBulletHitAndCountsItsRollAndItsApplication()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob, fixedDice: true);
        PayloadObs o = FirstGood(world.FreezeGaps, gap => SampleFreeze(world, gap, cast: true));
        Assert.Equal((1, 1, 1, true), (o.Hits, o.Rolls, o.Applied, o.Alive));
    }

    [Fact]
    public void TheLightRunSkipsTheMonsterSidePartsAndOnlyChecksThePayloadFlows()
    {
        (GunnerShoot.Tally full, _) = Run(World(JobCombatProfile.GunnerJob), full: true);
        (GunnerShoot.Tally light, string output) = Run(World(JobCombatProfile.GunnerJob), full: false);
        Assert.True(light.Failures == 0, output);
        Assert.True(light.Checks > 0 && light.Checks < full.Checks / 4, "轻量跑只有载荷流程那几项(" + light.Checks + " 项,整套 " + full.Checks + " 项)");
    }

    [Fact]
    public void TwinSessionsThatDifferInTheirSetUpMakeTheTimeShiftAndBystanderChecksRedWithoutTouchingTheOthers()
    {
        // 每造第二个会话时把怪物往外挪 7 像素:孪生不再同摆法,时移、旁观与默认路径的比对必须红;几率、持续、叠加这些单怪物的判据不受牵连
        StatusWorld world = World(JobCombatProfile.GunnerJob, (request, call) => call % 2 == 1 ? request with { MonsterDx = request.MonsterDx.Select(d => d + 7).ToList() } : request);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures > 0, "孪生摆法不同时应当红");
        Assert.Contains("错开受控步数之后有", output);
        Assert.Contains("旁观的怪物有", output);
        Assert.DoesNotContain("几率", output);
        Assert.DoesNotContain("持续毫秒数不对", output);
        Assert.DoesNotContain("叠加", output);
        Assert.DoesNotContain("结果不对", output);
    }

    /// <summary>怪物种类 0 被削到只剩 1 点血(任何一击都打死),种类 1 是正常的合成怪:本机数据里"取样怪一击即死"的缩影。</summary>
    private StatusWorld FragileFirstKindWorld(int job, int flowKinds)
    {
        StatusWorld world = World(job);
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.FlowKinds = flowKinds;
        world.Make = request =>
        {
            RoomCombatSession s = make(request);
            if (request.Kind == 0)
            {
                foreach (MonsterActor m in s.Monsters)
                {
                    m.ApplyHit(m.Hp - 1, false, 0.0, false);
                }
            }
            return s;
        };
        return world;
    }

    [Fact]
    public void WhenEveryAvailableKindDiesToTheFirstHitTheFlowFallsBackToTheLethalHitRulesAndSaysSo()
    {
        StatusWorld world = FragileFirstKindWorld(JobCombatProfile.GunnerJob, 1);
        (GunnerShoot.Tally tally, string output) = Run(world, full: false);
        Assert.True(tally.Failures == 0, output);
        Assert.Equal(new[] { "S33 取样怪被第一击打死,载荷流程按致命一击核对", "S05 取样怪被第一击打死,载荷流程按致命一击核对" }, world.Notes.Distinct().ToArray());
    }

    [Fact]
    public void ASecondKindThatSurvivesTheFirstHitIsTriedAndGivesTheFullPayloadFlow()
    {
        StatusWorld world = FragileFirstKindWorld(JobCombatProfile.GunnerJob, 2);
        (GunnerShoot.Tally tally, string output) = Run(world, full: false);
        Assert.True(tally.Failures == 0, output);
        Assert.Empty(world.Notes);                                                    // 取到了活样本,不需要致命一击的备案
        (GunnerShoot.Tally lethalOnly, _) = Run(FragileFirstKindWorld(JobCombatProfile.GunnerJob, 1), full: false);
        Assert.True(tally.Checks > lethalOnly.Checks, "活样本的载荷流程比致命一击多几项判据(" + tally.Checks + " 对 " + lethalOnly.Checks + ")");
    }

    [Fact]
    public void AStunSlotWhoseStagesCarryNoPayloadIsRedOnTheSlotCheck()
    {
        // 没学 S33 的世界:SlotOf 抛采样失败,记成一条失败,不是通过
        (GunnerShoot.Tally tally, string output) = Run(World(JobCombatProfile.GunnerJob, withS33: false), full: false);
        Assert.True(tally.Failures >= 1);
        Assert.Contains("S33", output);
    }

    [Fact]
    public void AWorldWithoutTheStunSkillReportsItAsAMissingSampleNotAsAPassOrACrash()
    {
        (GunnerShoot.Tally tally, string output) = Run(World(JobCombatProfile.GunnerJob, withS33: false), full: false);
        Assert.True(tally.Failures >= 1);
        Assert.Contains("S33 没有技能号", output);
        Assert.DoesNotContain("S05 没有技能号", output);
    }

    [Fact]
    public void AFreezeLoaderThatLoadsNothingIsReportedAsAMissingHolding()
    {
        (GunnerShoot.Tally tally, string output) = Run(World(JobCombatProfile.GunnerJob, loadFreeze: s => { }), full: false);
        Assert.True(tally.Failures >= 1);
        Assert.Contains("施放之后持有物没有装上", output);
    }

    [Fact]
    public void AWorldThatCannotBuildASessionIsReportedPerSamplerAndNeverThrows()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.Make = _ => null;
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures >= 8, "每个采样器各记一条失败:" + tally.Failures);
        Assert.Contains("带怪物的会话造不出", output);
    }

    [Fact]
    public void TheCheckOutputOfAWorldRunHasNoNumbersFromTheData()
    {
        (_, string output) = Run(World(JobCombatProfile.GunnerJob));
        Assert.Equal(string.Empty, output.Trim());              // 全部通过时一行失败也不打印(采样器自己不往终端写数字)
    }
}
