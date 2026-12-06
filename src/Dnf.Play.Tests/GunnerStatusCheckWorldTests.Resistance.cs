using System.Collections;
using System.Collections.ObjectModel;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// MS-1-F2 R2、R3 的采样器在合成世界里整条跑通:抗性折算(<see cref="GunnerStatusCheck.SampleResistance"/>)与状态等级 0(<see cref="GunnerStatusCheck.SampleLevelZero"/>)。
/// 合成世界里没有"本机数据读来的抗性",所以每个采样器的输入(抗性格子、掷骰值、载荷)都是采样器自己造的;这里钉死格子、结果行、首领样本的有无、
/// 取样之后不留痕迹、开会话时清掉怪物自带的抗性,以及状态等级 0 取样里"换载荷、抬血"这两步的行为。
/// </summary>
public sealed partial class GunnerStatusCheckWorldTests
{
    /// <summary>合成世界加一个首领种类:种类 <paramref name="bossKind"/>(缺省 1)的会话换成同一怪物代码、房间生成项类别为首领的会话(造一遍默认会话是浪费,但不碰 <see cref="AttackRig"/> 的公共接口);世界共两个种类。</summary>
    private StatusWorld WorldWithBoss(int job, int bossKind = 1)
    {
        StatusWorld world = World(job);
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.FlowKinds = 2;
        world.Make = request =>
        {
            if (request.Kind != bossKind)
            {
                return make(request);
            }
            int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
            AttackRig rig = AttackRig.Create(job, 0, xs, vitals: request.Vitals);
            _rigs.Add(rig);
            RoomMonsterSpawn[] spawns = xs.Select(x => new RoomMonsterSpawn(GunnerShapedFixture.MonsterCode, 0, 0, x, 100, 0, 1, 0, "[fixed]", "[boss]")).ToArray();
            return rig.World.CreateSessionSpawning(rig.Progress, spawns);
        };
        return world;
    }

    private const string BossNote = "未取到首领样本:抗性折算只在普通怪物上核对";

    /// <summary>处处可走的行走区(把取样怪改成召唤物时的落点用)。</summary>
    private sealed class FreeArea : IWalkArea
    {
        public bool IsUnrestricted => true;

        public bool Contains(double x, double y) => true;
    }

    /// <summary>
    /// 请求满足 <paramref name="which"/> 的会话里,每只怪物都改成寿命只有 <paramref name="lifetimeMs"/>(缺省 100)毫秒的召唤物:开会话那一刻活着,寿命一到(缺省:热身
    /// <see cref="WarmSteps"/> 步 × <see cref="StepMs"/> 毫秒走完之前)被按脚本杀死。用来造"取样怪在热身里就死了"的世界。
    /// </summary>
    private static Func<StatusSessionRequest, RoomCombatSession> ShortLived(Func<StatusSessionRequest, RoomCombatSession> make, Func<StatusSessionRequest, bool> which, int lifetimeMs = 100)
    {
        return request =>
        {
            RoomCombatSession s = make(request);
            if (which(request))
            {
                foreach (MonsterActor m in s.Monsters)
                {
                    Assert.True(m.PlaceSummoned(m.X, m.Y, 0, false, new FreeArea(), null, lifetimeMs));
                    Assert.True(m.IsAlive);                                          // 前提:开会话那一刻还活着
                }
            }
            return s;
        };
    }

    /// <summary>抗性取样格子的字面表(顺序就是取样顺序;每组的掷骰个数见 <see cref="ResistRolls"/>):抗性 0、50、100、−50 各三组(50%、80%、必中),再两组"另一种状态免疫"。</summary>
    private static readonly (bool Certain, double Base, int Resist, bool Other, int Rolls)[] ResistanceGroups =
    {
        (false, 50, 0, false, 4), (false, 80, 0, false, 4), (true, 1000, 0, false, 2),
        (false, 50, 50, false, 4), (false, 80, 50, false, 4), (true, 1000, 50, false, 2),
        (false, 50, 100, false, 2), (false, 80, 100, false, 2), (true, 1000, 100, false, 2),
        (false, 50, -50, false, 4), (false, 80, -50, false, 2), (true, 1000, -50, false, 2),
        (false, 50, 0, true, 4), (false, 50, 50, true, 4),
    };

    private static List<(bool Certain, double Base, int Resist, bool Other, int Rolls)> GroupsOf(IEnumerable<ResistTrial> trials)
    {
        var groups = new List<(bool, double, int, bool, int)>();
        foreach (ResistTrial t in trials)
        {
            int last = groups.Count - 1;
            if (last >= 0 && groups[last].Item1 == t.Certain && groups[last].Item2 == t.BasePercent && groups[last].Item3 == t.ResistPercent && groups[last].Item4 == t.OtherKindImmune)
            {
                groups[last] = (groups[last].Item1, groups[last].Item2, groups[last].Item3, groups[last].Item4, groups[last].Item5 + 1);
            }
            else
            {
                groups.Add((t.Certain, t.BasePercent, t.ResistPercent, t.OtherKindImmune, 1));
            }
        }
        return groups;
    }

    // ------------------------------------------------------------------ 整套跑通:结果行、首领样本、项数

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheResultLinesOfAFullRunAreTheDimensionAndResistanceLinesPerLabelThenTheLevelZeroLine(int job)
    {
        StatusWorld world = World(job);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
        string who = job.ToString();
        Assert.Equal(
            new[]
            {
                "怪物载荷几率量纲:职业 " + who + " S05:取样 7 个等级,边界两侧各 7 次,0 处不符",
                "怪物载荷抗性折算:职业 " + who + " S05:取样 42 次,0 处不符",
                "怪物载荷几率量纲:职业 " + who + " S33:取样 7 个等级,边界两侧各 7 次,0 处不符",
                "怪物载荷抗性折算:职业 " + who + " S33:取样 42 次,0 处不符",
                "状态等级 0:职业 " + who + ":直接施加 Ignored,建状态集合 否,命中里掷骰 0 次;对照等级 1:Applied",
            },
            world.Lines.ToArray());
    }

    [Fact]
    public void TheLightRunHasNoResistanceOrLevelZeroGroup()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        (GunnerShoot.Tally light, string output) = Run(world, full: false);
        Assert.True(light.Failures == 0, output);
        Assert.Empty(world.Lines);
        Assert.DoesNotContain(BossNote, world.Notes);
    }

    [Fact]
    public void AWorldWithoutABossKindSaysSoOnceAndStillPassesWithTheSameNumberOfChecks()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
        Assert.Equal(new[] { BossNote }, world.Notes.Distinct().ToArray());          // 冰冻与眩晕各记一次,打印时去重成一条
        Assert.Equal(2, world.Notes.Count(n => n == BossNote));
        Assert.Equal(247, tally.Checks);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ABossKindIsSampledAsWellWithTheSameCriteriaAndNoNote(int job)
    {
        StatusWorld world = WorldWithBoss(job);
        RoomCombatSession ordinary = world.Make(new StatusSessionRequest(new[] { 200 }, false, 0));
        RoomCombatSession boss = world.Make(new StatusSessionRequest(new[] { 200 }, false, 1));
        Assert.False(ordinary.Monsters[0].IsBoss);
        Assert.True(boss.Monsters[0].IsBoss);

        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
        Assert.DoesNotContain(BossNote, world.Notes);
        Assert.Equal(247, tally.Checks);                                              // 首领样本进的是同一组判据,不另加项(247 = 默认合成世界的总项数)
        string who = job.ToString();
        Assert.Contains("怪物载荷抗性折算:职业 " + who + " S05:取样 84 次,0 处不符", world.Lines);                 // 普通怪物与首领各 42 次
        Assert.Contains("怪物载荷抗性折算:职业 " + who + " S33:取样 84 次,0 处不符", world.Lines);
    }

    [Fact]
    public void TheSinglePayloadSamplersTakeTheFirstMonsterKindWhenNoKindIsGivenAndTheGivenKindOtherwise()
    {
        StatusWorld world = WorldWithBoss(JobCombatProfile.GunnerJob);          // 种类 0 普通怪物、种类 1 首领
        var kinds = new List<int>();
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            kinds.Add(request.Kind);
            return make(request);
        };
        SampleStun(world, world.StunGaps[0]);
        SampleFreeze(world, world.FreezeGaps[0], cast: true);
        SampleFreeze(world, world.FreezeGaps[0], cast: false);
        Assert.Equal(3, kinds.Count);                                         // 每个取样只造一个会话
        Assert.All(kinds, k => Assert.Equal(0, k));                           // 没给种类:第一种(逐种类取样传入的 0 同一含义)
        kinds.Clear();
        SampleStun(world, world.StunGaps[0], 1);
        SampleFreeze(world, world.FreezeGaps[0], cast: true, kind: 1);
        Assert.Equal(2, kinds.Count);
        Assert.All(kinds, k => Assert.Equal(1, k));                           // 对侧:给了种类就用给的
    }

    // ------------------------------------------------------------------ 抗性取样本身

    [Theory]
    [InlineData(ActiveStatusKind.Freeze)]
    [InlineData(ActiveStatusKind.Stun)]
    public void TheResistanceSamplerWalksTheWholeGridInOrderOnEachMonsterAndTheProductAgreesWithTheIndependentModel(ActiveStatusKind kind)
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        List<ResistTrial> trials = SampleResistance(world, kind);
        Assert.Equal(42, trials.Count);
        Assert.Equal(ResistanceGroups, GroupsOf(trials));
        Assert.All(trials, t => Assert.Equal(kind, t.Kind));
        Assert.Equal(0, ResistanceMismatches(trials));
        Assert.All(CheckResistance(trials, "x"), c => Assert.True(c.Ok, c.What));
        // 手算的几处观察,直接钉在产品给出的结果上(不经判据):
        bool Landed(int resist, double roll, double basePercent = 50, bool other = false) =>
            trials.Single(t => !t.Certain && t.BasePercent == basePercent && t.ResistPercent == resist && t.OtherKindImmune == other && Math.Abs(t.Roll - roll) < 1e-12).Landed;
        Assert.True(Landed(0, 0.499999));                    // 没有抗性:50% 的槽,阈值之下挂上
        Assert.False(Landed(0, 0.500001));
        Assert.True(Landed(50, 0.249999));                   // 抗性 50:折成 25%
        Assert.False(Landed(50, 0.250001));                  // (没折的话 0.250001 会挂上)
        Assert.False(Landed(100, 0.0));                      // 抗性 100:免疫,最小的掷骰也挂不上
        Assert.True(Landed(-50, 0.749999));                  // 抗性 −50:折成 75%(没折的话 0.749999 挂不上)
        Assert.False(Landed(-50, 0.750001));
        Assert.True(Landed(-50, 0.999999, basePercent: 80)); // 80% × 1.5 = 120%:夹到 100%,封顶的掷骰也挂上
        Assert.True(Landed(0, 0.499999, other: true));       // 另一种状态免疫:这一种不受牵连
        Assert.False(Landed(0, 0.500001, other: true));
        Assert.True(trials.Where(t => t.Certain).All(t => t.Landed && t.BasePercent == 1000.0));          // 必中:任何抗性下都挂上,基准记的是哨兵值
    }

    [Fact]
    public void TheResistanceSamplerLeavesNoResistanceNoStatusAndNoControlBehind()
    {
        using var arena = MonsterStatusKit.Arena(new[] { 700 });
        MonsterActor m = arena.Session.Monsters[0];
        m.SetStatusResistance(Enumerable.Repeat(30, 17).ToArray());           // 怪物自带的抗性(取样先按格子覆盖,取完清到 0)
        var trials = new List<ResistTrial>();
        AddResistanceTrials(m, ActiveStatusKind.Stun, trials);
        Assert.Equal(42, trials.Count);
        Assert.Equal(0, ResistanceMismatches(trials));                         // 取样用的是格子里的抗性,不是怪物自带的 30
        for (int i = 0; i < 17; i++)
        {
            Assert.Equal(0, m.StatusResistance(i));
        }
        Assert.False(m.ControlLocked);
        Assert.Equal(0, m.Status == null ? 0 : m.Status.Active.Count);
    }

    [Fact]
    public void OpeningASessionClearsTheResistancesTheMonstersWereBornWithSoTheOtherSamplersSeeThePlainChance()
    {
        // 前提:怪物带着 100% 抗性时,非必中的槽什么掷骰都挂不上(抗性真的在起作用)
        using (var arena = MonsterStatusKit.Arena(new[] { 700 }))
        {
            MonsterActor m = arena.Session.Monsters[0];
            m.SetStatusResistance(Enumerable.Repeat(100, 17).ToArray());
            ActiveStatusEntry half = ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 1, 300);
            Assert.False(LandsOnNeutral(m, half, 0.0));
        }
        // 世界造出的每只怪物都带 100% 抗性:取样用的新会话必须先把它清掉,几率量纲取样才照常两侧都不差
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            RoomCombatSession s = make(request);
            foreach (MonsterActor m in s.Monsters)
            {
                m.SetStatusResistance(Enumerable.Repeat(100, 17).ToArray());
            }
            return s;
        };
        foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
        {
            Assert.Equal((0, 0), DimensionMismatches(SampleChanceDimension(world, kind)));
        }
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
    }

    [Fact]
    public void AMonsterWhoseKindsAreAllNonBossesContributesOnlyTheOrdinaryTrials()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.FlowKinds = 3;                                       // 三个种类都不是首领(合成世界里都是同一种普通怪物)
        List<ResistTrial> trials = SampleResistance(world, ActiveStatusKind.Stun);
        Assert.Equal(42, trials.Count);
        Assert.Contains(BossNote, world.Notes);
    }

    [Theory]
    [InlineData(ActiveStatusKind.Freeze)]
    [InlineData(ActiveStatusKind.Stun)]
    public void ABossThatIsTheVeryFirstKindOfTheListIsFoundToo(ActiveStatusKind kind)
    {
        StatusWorld world = WorldWithBoss(JobCombatProfile.GunnerJob, bossKind: 0);          // 种类 0 是首领、种类 1 是普通怪物
        List<ResistTrial> trials = SampleResistance(world, kind);
        Assert.Equal(84, trials.Count);                                                      // 取样怪(这个世界里它自己就是首领)与"首领样本"各 42 次
        Assert.DoesNotContain(BossNote, world.Notes);
        Assert.Equal(0, ResistanceMismatches(trials));
    }

    [Fact]
    public void AnOrdinarySampleMonsterThatDiesDuringTheWarmUpIsASampleFailureAndNotASilentPass()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.Make = ShortLived(world.Make, _ => true);
        SampleFailed e = Assert.Throws<SampleFailed>(() => SampleResistance(world, ActiveStatusKind.Stun));
        Assert.Contains("取样开始前就死了或消失了", e.Message);
        Assert.Equal(42, SampleResistance(World(JobCombatProfile.GunnerJob), ActiveStatusKind.Stun).Count);   // 对侧:寿命没缩短的世界照常取到样本
    }

    [Fact]
    public void ABossThatDiesDuringTheWarmUpIsNotTakenAsTheBossSample()
    {
        StatusWorld world = WorldWithBoss(JobCombatProfile.GunnerJob);
        world.Make = ShortLived(world.Make, r => r.Kind == 1);                              // 首领种类的怪物热身里就死了(种类 0 的取样怪照常)
        List<ResistTrial> trials = SampleResistance(world, ActiveStatusKind.Stun);
        Assert.Equal(42, trials.Count);                                                      // 只有普通取样怪的 42 次
        Assert.Contains(BossNote, world.Notes);
        StatusWorld alive = WorldWithBoss(JobCombatProfile.GunnerJob);                       // 对侧:首领不缩寿命,首领样本取得到
        Assert.Equal(84, SampleResistance(alive, ActiveStatusKind.Stun).Count);
        Assert.DoesNotContain(BossNote, alive.Notes);
    }

    // ------------------------------------------------------------------ 状态等级 0 取样

    private static Action<GunnerStatusCheck.Probe, HeroSkillSlot> Carry(int statusLevel)
    {
        return (p, slot) =>
        {
            InjectPayload(slot, ActiveStatusEntry.Create(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, statusLevel, ProbeDurationMs));
            Harden(p.M(0));
        };
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheLevelZeroSamplerSeesIgnoredNoStatusSetNoRollAndAnAppliedLevelOneControl(int job)
    {
        StatusWorld world = World(job, fixedDice: true);
        Assert.Equal(new LevelZeroObs(ActiveStatusApply.Ignored, false, 0, ActiveStatusApply.Applied), SampleLevelZero(world));
    }

    [Fact]
    public void TheInjectedLevelOneControlRollsOnceAndTheInjectedLevelZeroSlotRollsNotAtAllWhileTheOriginalPayloadRollsOnce()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob, fixedDice: true);
        PayloadObs original = FirstGood(world.StunGaps, gap => SampleStun(world, gap));
        Assert.Equal((1, 1, 1, true), (original.Hits, original.Rolls, original.Applied, original.Alive));          // 没换载荷:原来的眩晕槽掷一次、挂上
        PayloadObs control = FirstGood(world.StunGaps, gap => SampleStun(world, gap, 0, Carry(1)));
        Assert.Equal((1, 1, 1, true), (control.Hits, control.Rolls, control.Applied, control.Alive));              // 换成等级 1 的必中槽:掷一次、挂上
        int gap0 = world.StunGaps.First(g => SampleStun(world, g, 0, Carry(1)).Hits >= 1);
        PayloadObs zero = SampleStun(world, gap0, 0, Carry(0));
        Assert.Equal((1, 0, 0, true), (zero.Hits, zero.Rolls, zero.Applied, zero.Alive));                          // 换成等级 0 的:命中了、怪物活着、一次骰也没掷、没挂上
    }

    [Fact]
    public void AHardenedMonsterSurvivesAHitThatWouldKillAnUnhardenedOne()
    {
        using var plain = MonsterStatusKit.Arena(new[] { 700 }, hp: 50);
        MonsterActor weak = plain.Session.Monsters[0];
        Assert.True(weak.ApplyHit(1_000_000, false, 0.0, false));              // 前提:没抬血的怪物,这一击打死
        using var tough = MonsterStatusKit.Arena(new[] { 700 }, hp: 50);
        MonsterActor m = tough.Session.Monsters[0];
        int before = m.HpMax;
        Harden(m);
        Assert.True(m.HpMax >= before + HardenedHp / 2, "生命上限抬高了 " + (m.HpMax - before));
        Assert.Equal(m.HpMax, m.Hp);                                           // 抬完回满
        Assert.False(m.ApplyHit(1_000_000, false, 0.0, false));
        Assert.True(m.IsAlive);

        tough.Steps(30);                                                       // 抬血没有时限:过了 300 毫秒生命上限仍抬着、再来一击仍打不死(有时限的话到期一重算,生命夹回出生上限)
        Assert.True(m.HpMax >= before + HardenedHp / 2, "过了一阵之后生命上限还在 " + (m.HpMax - before));
        Assert.False(m.ApplyHit(1_000_000, false, 0.0, false));
        Assert.True(m.IsAlive);
    }

    [Fact]
    public void ThePayloadInjectionReplacesEveryStageOfAWritableListAndRefusesAListItCannotWrite()
    {
        using AttackRig rig = AttackRig.Create(JobCombatProfile.GunnerJob, 0, new[] { 400 });
        HeroSkillSlot slot = rig.Slot33;
        int stages = slot.StageStrikes.Count;
        Assert.True(stages >= 1);
        ActiveStatusEntry payload = ActiveStatusEntry.Create(ActiveStatusKind.Stun, 1000f, 0, 321);
        InjectPayload(slot, payload);
        Assert.Equal(stages, slot.StageStrikes.Count);
        Assert.All(slot.StageStrikes, st =>
        {
            Assert.Single(st.MonsterStatuses);
            ActiveStatusEntry e = st.MonsterStatuses[0];
            Assert.Equal((ActiveStatusKind.Stun, 1000f, 0, 321), (e.Kind, e.Probability, e.Level, e.Duration));
        });

        slot.StageStrikes = new ReadOnlyCollection<HeroStrikeInfo>(slot.StageStrikes.ToList());          // 不可写的列表(IsReadOnly 为真)
        Assert.Contains("换不了载荷", Assert.Throws<SampleFailed>(() => InjectPayload(slot, payload)).Message);
        slot.StageStrikes = new OnlyReadable(slot.StageStrikes.ToList());                                // 不是 IList 的只读序列
        Assert.Contains("换不了载荷", Assert.Throws<SampleFailed>(() => InjectPayload(slot, payload)).Message);
    }

    /// <summary>只实现 <see cref="IReadOnlyList{T}"/> 的包装(不是可写列表)。</summary>
    private sealed class OnlyReadable : IReadOnlyList<HeroStrikeInfo>
    {
        private readonly List<HeroStrikeInfo> _items;

        public OnlyReadable(List<HeroStrikeInfo> items)
        {
            _items = items;
        }

        public int Count => _items.Count;

        public HeroStrikeInfo this[int index] => _items[index];

        public IEnumerator<HeroStrikeInfo> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void WhenNoCandidateGapHitsTheLevelZeroSamplerReportsAMissingSampleNotAPass()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob, fixedDice: true);
        world.StunGaps = new[] { 500 };                                        // 够不着
        string message = Assert.Throws<SampleFailed>(() => SampleLevelZero(world)).Message;
        Assert.Contains("候选距离里没有", message);
        Assert.Contains("(各距离:0@500:0/0/0活)", message);                    // 每个(种类、距离)的观察缩写:种类@距离:打中/掷骰/挂上 + 活/死
        world.FlowKinds = 2;
        world.StunGaps = new[] { 500, 600 };                                   // 两个种类 × 两个距离:按"种类在外、距离在内"的顺序各一条
        Assert.Contains("(各距离:0@500:0/0/0活 0@600:0/0/0活 1@500:0/0/0活 1@600:0/0/0活)", Assert.Throws<SampleFailed>(() => SampleLevelZero(world)).Message);
        world.FlowKinds = 1;
        world.StunGaps = new[] { 500 };
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.Contains("状态等级 0 没有取到样本", output);
        Assert.True(tally.Failures >= 1);
    }

    [Fact]
    public void ALevelZeroSamplerThatCannotFindAHitOnTheHardenedMonsterDoesNotFallBackToTheDeadMonsterRule()
    {
        // 取样怪在第一击里被打死时(本机数据的实际情形),状态等级 0 取样靠"抬血"仍拿得到活样本,不退回致命一击口径、也不记 Notes
        StatusWorld world = FragileFirstKindWorld(JobCombatProfile.GunnerJob, 1);
        LevelZeroObs obs = SampleLevelZero(world);
        Assert.Equal(new LevelZeroObs(ActiveStatusApply.Ignored, false, 0, ActiveStatusApply.Applied), obs);
        Assert.Empty(world.Notes);
    }
}
