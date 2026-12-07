using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// MS-1-F2 采样器扩抽样之后补钉的几处探针与守卫(先存活、补测试后杀死):探针开头先清掉怪物身上已有的状态、
/// 几率列取样只读普通那份等级表、首领搜索只问世界里有的怪物种类、出招取样缺省取第一个怪物种类,
/// 以及状态等级 0 取样里"对照是否有效"的两道守卫(对照打中却死了、等级 0 的流程没打中)。
/// 都是合成数据,技能号与列号全是编的。
/// </summary>
public sealed partial class GunnerStatusCheckWorldTests
{
    // ------------------------------------------------------------------ 探针先清状态

    [Fact]
    public void TheNeutralLandingWipesAStatusAlreadyOnTheMonsterBeforeProbingAndLeavesNoneBehind()
    {
        using var arena = MonsterStatusKit.Arena(new[] { 700 });
        MonsterActor m = arena.Session.Monsters[0];
        // 前提:怪物身上已经挂着一个比探针长得多的同种状态——探针不先清的话,它的 300 毫秒槽对这个状态只是"保持原样",挂不上
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(MonsterStatusKit.Entry(ActiveStatusKind.Stun, duration: 60000), MonsterStatusKit.Table(), 0.0));
        Assert.True(m.ControlLocked);
        ActiveStatusEntry half = MonsterStatusKit.Entry(ActiveStatusKind.Stun, 50f);
        Assert.True(LandsOnNeutral(m, half, 0.1));                                       // 先清:旧状态不在了,新槽挂上
        Assert.False(m.ControlLocked);                                                   // 取完不留状态
        Assert.Empty(m.Status.Active);
    }

    [Theory]
    [InlineData(ActiveStatusKind.Freeze)]
    [InlineData(ActiveStatusKind.Stun)]
    public void AStatusAlreadyOnTheMonsterNeverLeaksIntoTheResistanceTrials(ActiveStatusKind kind)
    {
        using var arena = MonsterStatusKit.Arena(new[] { 700 });
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(MonsterStatusKit.Entry(kind, duration: 600000), MonsterStatusKit.Table(), 0.0));
        var trials = new List<ResistTrial>();
        AddResistanceTrials(m, kind, trials);
        // 第一格是"基准 50%、没有抗性、掷骰 0":干净的怪物上必挂上;身上原有的 600 秒同种状态不许把它挡成"保持原样"(每格先清状态)
        Assert.Equal((false, 50.0, 0, false, 0.0), (trials[0].Certain, trials[0].BasePercent, trials[0].ResistPercent, trials[0].OtherKindImmune, trials[0].Roll));
        Assert.True(trials[0].Landed);
        Assert.Equal(0, ResistanceMismatches(trials));
    }

    // ------------------------------------------------------------------ 几率列取样只读普通那份数据

    [Fact]
    public void ChanceSourcesReadTheOrdinaryLevelTableAndNeverTheDuelOne()
    {
        int[][] rows = { new[] { 500, 3, 700 }, new[] { 600, 4, 800 } };
        int[][] duel = { new[] { 111, 9, 99 }, new[] { 222, 8, 88 } };
        SkillDef def = GunnerBuffKit.Def(900025, 2, null, null, null, new[] { 0 }, rows, duelLevelRows: duel);
        Assert.Equal(111, def.GetLevel(1, 0, true));                                     // 前提:决斗那份存在、读得到、与普通那份不同
        Assert.Equal(500, def.GetLevel(1, 0, false));
        var columns = new[]
        {
            new UnwiredColumn(false, 0, UnwiredCategory.StunChance), new UnwiredColumn(false, 1, UnwiredCategory.StunLevel), new UnwiredColumn(false, 2, UnwiredCategory.StunDuration),
        };
        List<ChanceColumnSource> sources = ChanceSourcesFor("S33", columns, def, 2);
        Assert.Equal(new[] { 500, 600 }, sources.Select(s => s.RawColumn).ToArray());
        Assert.Equal(new[] { 3, 4 }, sources.Select(s => s.Entry.Level).ToArray());
        Assert.Equal(new[] { 700, 800 }, sources.Select(s => s.Entry.Duration).ToArray());
    }

    // ------------------------------------------------------------------ 取样只问世界里有的怪物种类

    [Fact]
    public void TheBossSearchOnlyAsksForMonsterKindsTheWorldHas()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);                          // 合成世界:没有首领
        world.FlowKinds = 2;
        var asked = new List<int>();
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            asked.Add(request.Kind);
            return make(request);
        };
        SampleResistance(world, ActiveStatusKind.Stun);
        Assert.Equal(new[] { 0, 0, 1 }, asked.ToArray());                                // 普通取样怪一个(种类 0),首领搜索依次问种类 0、1,不问世界里没有的种类 2
        Assert.Contains(BossNote, world.Notes);
    }

    [Fact]
    public void TheInterruptSamplerTakesTheFirstMonsterKindWhenNoKindIsGivenAndTheGivenKindOtherwise()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        var asked = new List<int>();
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            asked.Add(request.Kind);
            return make(request);
        };
        Assert.NotNull(SampleInterrupt(world, ActiveStatusKind.Stun, 60));
        Assert.Equal(new[] { 0, 0, 0 }, asked.ToArray());                                // 侦察、挂状态、对照三个会话都是种类 0
        asked.Clear();
        Assert.NotNull(SampleInterrupt(world, ActiveStatusKind.Stun, 60, 1));
        Assert.Equal(new[] { 1, 1, 1 }, asked.ToArray());
    }

    // ------------------------------------------------------------------ 状态等级 0 取样的对照守卫

    /// <summary>每次被要随机数就先把会话里的第一只怪物打死(挨一击 <see cref="int.MaxValue"/> 点,抬过血也扛不住)再回 0:造出"打中了、掷了骰、可到观察时怪物已经死了"的样本。</summary>
    private sealed class KillOnDrawRandom : Random
    {
        private readonly RoomCombatSession _session;

        public KillOnDrawRandom(RoomCombatSession session)
        {
            _session = session;
        }

        public override double NextDouble()
        {
            _session.Monsters[0].ApplyHit(int.MaxValue, false, 0.0, false);
            return 0.0;
        }
    }

    [Fact]
    public void AControlSampleWhoseMonsterHasDiedAfterBeingHitAndRolledIsNotAUsableControl()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            RoomCombatSession s = make(request);
            s.MonsterStatusRandom = new KillOnDrawRandom(s);
            return s;
        };
        // 对照每个够得着的距离都是"打中了(1)、掷了骰(1)、怪物死了":三个条件里只有"怪物活着"不成立,仍得整个跳过、取不到对照样本
        string message = Assert.Throws<SampleFailed>(() => SampleLevelZero(world)).Message;
        Assert.Contains("候选距离里没有", message);
        Assert.Contains("0@60:1/1/", message);
        Assert.Contains("死", message);
    }

    [Fact]
    public void ALevelZeroFlowThatHitsNothingWhileTheControlDidIsAFailureNotASample()
    {
        // 第 0、1 个会话是两只直接施加的新怪物,之后每个(种类、距离)先试等级 1 的对照、对照有效再试等级 0 的:
        // 第 2 个会话(距离 500,够不着)对照跳过,第 3 个(距离 60)对照有效,第 4 个会话就是同一距离的等级 0 流程——把它的怪物挪到够不着的地方
        StatusWorld world = World(JobCombatProfile.GunnerJob, tweakRequest: (request, call) => call == 4 ? request with { MonsterDx = new[] { 500 } } : request);
        string message = Assert.Throws<SampleFailed>(() => SampleLevelZero(world)).Message;
        Assert.Contains("状态等级 0 的对照流程没有\"打中且怪物活着\"", message);
        Assert.Contains("(0@60:0/0/0活)", message);                                     // 没打中、没掷骰、怪物活着
    }
}
