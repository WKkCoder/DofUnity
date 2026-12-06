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
public sealed partial class GunnerStatusCheckWorldTests : IDisposable
{
    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>
    /// 合成的几率列取样来源:每个匿名号七个等级,原始几率列值覆盖"阈值小于 1"(1、10、250、500、999)与"阈值不小于 1"(1000、10000)两类;列 0 几率、列 1 等级、列 2 持续
    /// (列号、等级值与持续值都是编的)。走与命令行同一个 <see cref="GunnerStatusCheck.ChanceSourcesFor"/>。
    /// </summary>
    internal static List<ChanceColumnSource> SyntheticSources(string label)
    {
        int[] raws = { 1, 10, 250, 500, 999, 1000, 10000 };
        int[][] rows = raws.Select(r => new[] { r, 3, 700 }).ToArray();
        SkillDef def = GunnerBuffKit.Def(900020, raws.Length, null, null, null, new[] { 0 }, rows);
        UnwiredColumn[] columns = label == "S05"
            ? new[] { new UnwiredColumn(false, 0, UnwiredCategory.FreezeChance), new UnwiredColumn(false, 1, UnwiredCategory.FreezeLevel), new UnwiredColumn(false, 2, UnwiredCategory.FreezeDuration) }
            : new[] { new UnwiredColumn(false, 0, UnwiredCategory.StunChance), new UnwiredColumn(false, 1, UnwiredCategory.StunLevel), new UnwiredColumn(false, 2, UnwiredCategory.StunDuration) };
        return ChanceSourcesFor(label, columns, def, raws.Length);
    }

    private StatusWorld World(int job, Func<StatusSessionRequest, int, StatusSessionRequest> tweakRequest = null, bool withS33 = true, bool withFreeze = true, Action<RoomCombatSession> loadFreeze = null, bool fixedDice = false,
        bool withChanceSources = true)
    {
        int calls = 0;
        return new StatusWorld
        {
            ChanceSources = withChanceSources ? SyntheticSources("S05").Concat(SyntheticSources("S33")).ToList() : new List<ChanceColumnSource>(),
            Job = job,
            Name = "合成 " + job,
            Ids = withS33 ? new Dictionary<string, int> { ["S33"] = AttackSkillData.S33Id } : new Dictionary<string, int>(),
            Far = 200,
            Near = new[] { 60, 66 },                          // 合成世界里怪物走不动(行走区只有脚下一块):近处取在占位出招距离(70 像素)之内,第一步就出招——出招被打断那一组才有样本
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
        // 合成世界里整套判据的总项数钉死(少了一组采样或判据就会变)。MS-1 末为 151;MS-1-F2 R3 在等级差判据里多了一条"状态等级为 0 的样本挂上了"(冰冻、眩晕各一次):153;
        // R1 多了"几率量纲"一组(冰冻、眩晕各 4 条:有样本、列值为正、阈值之下、阈值之上):161;
        // R2 多了"抗性折算"(冰冻、眩晕各 11 条:有样本 + 十条判据)与"状态等级 0"(4 条,每个职业一次):161 + 22 + 4 = 187;
        // R4 多了"出招被打断"(冰冻、眩晕 × 两个近处距离各 15 条,合成世界里每个都取得到出招样本):187 + 4 × 15 = 247
        Assert.Equal(247, tally.Checks);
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
    // ------------------------------------------------------------------ 几率列量纲(MS-1-F2 R1)

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheDimensionLinesOfAWorldRunAreOneForEachLabelAndSayZeroDisagreements(int job)
    {
        StatusWorld world = World(job);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
        string who = job.ToString();
        Assert.Equal(
            new[]
            {
                "怪物载荷几率量纲:职业 " + who + " S05:取样 7 个等级,边界两侧各 7 次,0 处不符",
                "怪物载荷几率量纲:职业 " + who + " S33:取样 7 个等级,边界两侧各 7 次,0 处不符",
            },
            world.Lines.Where(l => l.Contains("几率量纲")).ToArray());         // MS-1-F2 R2 起结果行里还有抗性折算与状态等级 0 的行(另见 GunnerStatusCheckWorldTests.Resistance.cs),这里只看量纲行
    }

    [Fact]
    public void TheLightRunDoesNotSampleTheDimensionAndAddsNoLine()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        Run(world, full: false);
        Assert.Empty(world.Lines);
    }

    [Fact]
    public void ASourceListWithoutAnyLevelForAKindIsReportedAsAMissingSampleForThatKindOnly()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob, withChanceSources: false);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.Equal(2, tally.Failures);
        Assert.Contains("S05 几率量纲 没有取到样本:S05 没有可取样的几率列", output);
        Assert.Contains("S33 几率量纲 没有取到样本:S33 没有可取样的几率列", output);
        Assert.DoesNotContain(world.Lines, l => l.Contains("几率量纲"));            // 量纲那一组没有任何结果行(抗性折算与状态等级 0 的行是别的组的,不受牵连)

        StatusWorld onlyFreeze = World(JobCombatProfile.GunnerJob);
        onlyFreeze.ChanceSources = onlyFreeze.ChanceSources.Where(s => s.Label == "S05").ToList();
        (GunnerShoot.Tally half, string halfOutput) = Run(onlyFreeze);
        Assert.Equal(1, half.Failures);
        Assert.Contains("S33 没有可取样的几率列", halfOutput);
        Assert.DoesNotContain("S05 没有可取样", halfOutput);
        Assert.Single(onlyFreeze.Lines, l => l.Contains("几率量纲"));
    }

    /// <summary>把每个取样来源的槽里几率换成"列值 × factor 个百分点"(故意读错的折法),其余字段不变。</summary>
    private static List<ChanceColumnSource> Misread(IEnumerable<ChanceColumnSource> sources, double factor)
    {
        return sources.Select(s => s with { Entry = ActiveStatusEntry.Create(s.Entry.Kind, (float)(s.RawColumn * factor), s.Entry.Level, s.Entry.Duration) }).ToList();
    }

    [Theory]
    [InlineData(0.1, 0, 0)]          // 对的读法:两侧都不差
    [InlineData(1.0, 0, 5)]          // 按百分数原样读:列值 1、10、250、500、999 在阈值之上的掷骰也挂上(1000 是必中哨兵、10000 折出 100%,本来就该挂上)
    [InlineData(0.01, 6, 1)]         // ×0.01:阈值之下的掷骰挂不上(列值 1 到 1000 六个;10000 折出 100% 仍挂上),列值 1000 两侧同一个掷骰值,上侧也不符
    [InlineData(0.2, 0, 5)]          // ×0.2:读大了,阈值之上挂上(1、10、250、500、999;列值 1000 起折出不小于 100%)
    [InlineData(0.05, 6, 1)]         // ×0.05:读小了
    public void ADriftedFoldIsCarriedByTheSamplerAllTheWayToTheRightSideOfTheCriterion(double factor, int expectedBelow, int expectedAbove)
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.ChanceSources = Misread(world.ChanceSources, factor);
        foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
        {
            List<ChanceDimObs> obs = SampleChanceDimension(world, kind);
            Assert.Equal(7, obs.Count);
            Assert.Equal((expectedBelow, expectedAbove), DimensionMismatches(obs));
            Assert.Equal(expectedBelow == 0 && expectedAbove == 0, CheckChanceDimension(obs, "x").All(c => c.Ok));
        }
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.Equal(expectedBelow == 0 && expectedAbove == 0, tally.Failures == 0);
        if (expectedBelow + expectedAbove > 0)
        {
            Assert.Contains("S05 几率量纲", output);
            Assert.Contains("S33 几率量纲", output);
            Assert.DoesNotContain("持续毫秒数不对", output);            // 只有量纲那一组红,别的组不受牵连
            Assert.DoesNotContain("与\"掷骰 < 几率\"不一致", output);
        }
    }

    [Fact]
    public void TheDimensionProbeIsolatesTheChanceFromTheLevelOfTheSourceSlotAndItsDuration()
    {
        // 来源槽的状态等级与持续故意取会碍事的值:状态等级 11、持续 0 取表默认;状态等级 0(对怪物不生效,不整理就挂不上)、负持续——
        // 取样把它们整理成固定值,量纲判据照样两侧都不差(合成世界的怪物是 1 级,"怪物等级不同于取样用的状态等级"由下一条用 5 级、30 级的怪物另测)
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        foreach ((int level, int duration) in new[] { (11, 0), (0, 700), (0, -5), (30, 1) })
        {
            world.ChanceSources = SyntheticSources("S05").Concat(SyntheticSources("S33"))
                .Select(s => s with { Entry = ActiveStatusEntry.Create(s.Entry.Kind, s.Entry.Probability, level, duration) })
                .ToList();
            foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
            {
                Assert.Equal((0, 0), DimensionMismatches(SampleChanceDimension(world, kind)));
            }
        }
    }

    [Fact]
    public void TheProbeStatusLevelAndDurationAreThePinnedConstants()
    {
        Assert.Equal(1, ProbeStatusLevel);
        Assert.Equal(300, ProbeDurationMs);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(30)]
    public void TheNeutralLandingIgnoresTheMonstersLevelWhileATableWithALevelRateWouldShiftTheThreshold(int monsterLevel)
    {
        ActiveStatusEntry half = ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 1, 300);
        using var neutral = MonsterStatusKit.Arena(new[] { 700 }, monsterLevel: monsterLevel);
        MonsterActor m = neutral.Session.Monsters[0];
        Assert.Equal(monsterLevel, m.Level);
        Assert.True(LandsOnNeutral(m, half, 0.499999));                                  // 阈值 0.5 之下:怪物是几级都挂上
        Assert.False(LandsOnNeutral(m, half, 0.500001));                                 // 阈值之上:挂不上
        Assert.False(m.ControlLocked);                                                   // 取完不留状态
        if (monsterLevel > 1)
        {
            // 对照:换一张"几率的等级差比率不为 0"的表,同一个槽对这只怪物的阈值就挪了(状态等级低于怪物 → 几率降低),0.499999 挂不上——中性表正是为了避开它
            using var shifted = MonsterStatusKit.Arena(new[] { 700 }, monsterLevel: monsterLevel);
            Assert.Equal(ActiveStatusApply.Missed, shifted.Session.Monsters[0].ApplyStatus(half, MonsterStatusKit.Table(levelRateForProb: 100f), 0.499999));
        }
    }

    [Fact]
    public void TheDimensionProbeUsesAFreshMonsterEachTimeAndLeavesNoStatusBehind()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        var made = new List<RoomCombatSession>();
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            RoomCombatSession s = make(request);
            made.Add(s);
            return s;
        };
        SampleChanceDimension(world, ActiveStatusKind.Freeze);
        SampleChanceDimension(world, ActiveStatusKind.Stun);
        Assert.Equal(2, made.Count);                                                  // 每个种类一个新会话(中性表在它的怪物第一次挂上时装进状态集)
        Assert.All(made, s => Assert.All(s.Monsters, m => Assert.False(m.ControlLocked)));
        Assert.All(made, s => Assert.All(s.Monsters, m => Assert.Equal(0, m.Status == null ? 0 : m.Status.Active.Count)));
    }

    [Fact]
    public void ChanceSourcesAreReadFromTheRegisteredColumnsPerLevelAndSkipLevelsWhoseColumnIsNotPositive()
    {
        // 列号故意与类别词的先后无关:几率在列 2、等级在列 0、持续在列 1;第 L 级的行 = { 等级 L、持续 100 × L、几率 raw[L - 1] },第 3 级几率列为 0、第 5 级为负
        int[] raws = { 7, 500, 0, 1000, -3, 10000 };
        int[][] rows = Enumerable.Range(1, raws.Length).Select(l => new[] { l, 100 * l, raws[l - 1] }).ToArray();
        SkillDef def = GunnerBuffKit.Def(900021, raws.Length, null, null, null, new[] { 0 }, rows);
        var columns = new[]
        {
            new UnwiredColumn(false, 2, UnwiredCategory.StunChance), new UnwiredColumn(false, 0, UnwiredCategory.StunLevel), new UnwiredColumn(false, 1, UnwiredCategory.StunDuration),
        };
        List<ChanceColumnSource> sources = ChanceSourcesFor("S33", columns, def, raws.Length);
        Assert.Equal(new[] { 1, 2, 4, 6 }, sources.Select(s => s.Level).ToArray());                      // 几率列不为正的等级(3、5)不列入
        Assert.Equal(new[] { 7, 500, 1000, 10000 }, sources.Select(s => s.RawColumn).ToArray());          // 原始列值直接读自几率那一列
        Assert.All(sources, s => Assert.Equal("S33", s.Label));
        Assert.Equal(new[] { 0.7f, 50f, 100f, 1000f }, sources.Select(s => s.Entry.Probability).ToArray());          // 折出的槽是产品折叠的结果(千分数 ×0.1)
        Assert.Equal(new[] { 1, 2, 4, 6 }, sources.Select(s => s.Entry.Level).ToArray());                 // 等级取自等级那一列
        Assert.Equal(new[] { 100, 200, 400, 600 }, sources.Select(s => s.Entry.Duration).ToArray());      // 持续取自持续那一列
        Assert.All(sources, s => Assert.Equal(ActiveStatusKind.Stun, s.Entry.Kind));
    }

    [Fact]
    public void AStaticChanceColumnReadsAsZeroAndAMissingChanceColumnGivesNoSource()
    {
        SkillDef def = GunnerBuffKit.Def(900022, 2, null, null, null, new[] { 0 }, new[] { new[] { 500, 3, 700 }, new[] { 500, 3, 700 } });
        var staticChance = new[]
        {
            new UnwiredColumn(true, 0, UnwiredCategory.FreezeChance), new UnwiredColumn(false, 1, UnwiredCategory.FreezeLevel), new UnwiredColumn(false, 2, UnwiredCategory.FreezeDuration),
        };
        Assert.Empty(ChanceSourcesFor("S05", staticChance, def, 2));                // 静态位按 0 读:折叠不产生槽,不列入
        var noChance = new[] { new UnwiredColumn(false, 1, UnwiredCategory.FreezeLevel), new UnwiredColumn(false, 2, UnwiredCategory.FreezeDuration) };
        Assert.Empty(ChanceSourcesFor("S05", noChance, def, 2));
        Assert.Empty(ChanceSourcesFor("S33", staticChance, def, 2));                // 匿名号对不上的列(冰冻列放在 S33 名下)折不出眩晕槽
    }
}
