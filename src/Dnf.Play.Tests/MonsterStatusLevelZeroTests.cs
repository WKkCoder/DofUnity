using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.MonsterStatusKit;
using Kit = Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 R3(N-14):状态等级不大于 0 的槽对怪物不生效。依据是原版客户端的受击入口(0x008184e0)对这样的槽先返回,到不了掷骰;
/// 所以在这里:
/// (1) <see cref="MonsterActor.ApplyStatus"/> 对等级 0、负数的槽一律 Ignored——不看种类、几率、掷骰值,不建状态集合,不动怪物已有的状态,也不记成"没中"(Missed);等级 1 是能生效的最小值;
/// (2) 命中结算里每个槽的掷骰(<c>RollMonsterStatuses</c>)跳过这样的槽:不抽随机数、不计 <see cref="RoomCombatSession.MonsterStatusRolls"/>,同一击里别的槽拿到的是随机线上的下一个数
///     (旧规则下零级槽照抽、照挂,后面的槽就会错位);
/// (3) 来源一侧(<see cref="MonsterStatusRules.Fold"/>)不改:列值为 0 或负数的等级列折出等级 0 的槽(负数夹成 0),所以 S33、S05 数据里等级列读到 0 的等级对怪物没有效果;
/// (4) 主角一侧(<see cref="ActiveStatusSet"/> 的 <c>Apply</c>,Game 层)不变:等级 0 的槽照常挂、不做等级修正。
/// 全是合成数据(状态表、槽、持有物的数值都是编的)。
/// </summary>
public sealed class MonsterStatusLevelZeroTests : IDisposable
{
    private static readonly ActiveStatusTable Tab = Table();

    private readonly GunnerWireKit.Worlds _worlds = new GunnerWireKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private static MonsterActor Monster(RoomCombatTests.Arena arena) => arena.Session.Monsters[0];

    // ------------------------------------------------------------------ (1) 怪物身上的施加

    [Theory]
    [InlineData(ActiveStatusKind.Stun, 0)]
    [InlineData(ActiveStatusKind.Stun, -1)]
    [InlineData(ActiveStatusKind.Stun, -100)]
    [InlineData(ActiveStatusKind.Freeze, 0)]
    [InlineData(ActiveStatusKind.Freeze, -1)]
    [InlineData(ActiveStatusKind.Sleep, 0)]               // 不管会不会让怪物失去控制:规则按槽的等级,不按种类
    [InlineData(ActiveStatusKind.Slow, -7)]
    public void ASlotWhoseStatusLevelIsNotPositiveIsIgnoredForAMonsterWhateverTheChanceAndTheRoll(ActiveStatusKind kind, int level)
    {
        foreach (float chance in new[] { ActiveStatusFormulas.CertainProbability, 100f, 50f })
        {
            foreach (double roll in new[] { 0.0, 0.3, 0.999999 })
            {
                using var arena = Arena(new[] { 700 });
                MonsterActor m = Monster(arena);
                // 必中、100%、50% × 三个掷骰值:凡是旧规则下会挂上的组合(必中、100% 的全部,50% 的 0.0 与 0.3)都得被拒;其余组合旧规则下本来就是 Missed,新规则要的是 Ignored
                ActiveStatusApply result = m.ApplyStatus(Entry(kind, chance, level, 500), Tab, roll);
                Assert.True(result == ActiveStatusApply.Ignored, $"{kind} 等级 {level} 几率 {chance} 掷骰 {roll}:应是 Ignored,实际 {result}");
                Assert.True(m.Status == null, "没有效果的槽不建状态集合");
                Assert.False(m.ControlLocked);
                Assert.Equal(0.0, m.ControlRemainingMs);
            }
        }
    }

    [Theory]
    [InlineData(0, ActiveStatusApply.Ignored)]            // 0 与 1 是分界:0 被拒,1 生效(把 "<= 0" 写成 "< 0" 或 "<= 1" 都会有一边变)
    [InlineData(1, ActiveStatusApply.Applied)]
    [InlineData(2, ActiveStatusApply.Applied)]
    [InlineData(11, ActiveStatusApply.Applied)]
    public void StatusLevelOneIsTheSmallestLevelThatTakesEffectOnAMonster(int level, ActiveStatusApply expected)
    {
        using var arena = Arena(new[] { 700 });
        Assert.Equal(expected, Monster(arena).ApplyStatus(Entry(ActiveStatusKind.Stun, level: level, duration: 400), Tab, 0.0));
        Assert.Equal(expected == ActiveStatusApply.Applied, Monster(arena).ControlLocked);
    }

    [Fact]
    public void AZeroLevelSlotIsNeitherAMissNorARefreshAndLeavesWhatTheMonsterAlreadyHas()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.0));
        int missedBefore = m.Status.MissedCount;
        int appliedBefore = m.Status.AppliedCount;
        // 更久的零级眩晕:要是被当成普通槽就会 Refreshed 成 5000;被当成"掷骰没中"就会让 MissedCount 加一
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 0, duration: 5000), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, level: 0, duration: 5000), Tab, 0.99));
        Assert.Equal(300.0, m.ControlRemainingMs);
        Assert.Single(m.Status.Active);
        Assert.Equal((missedBefore, appliedBefore), (m.Status.MissedCount, m.Status.AppliedCount));
    }

    [Fact]
    public void AZeroLevelSlotWithNoDurationAndATableDefaultIsStillIgnoredNotLiftedToLevelOne()
    {
        // 旧规则里零级槽的默认时长按"等级抬到 1"去查表(3 秒折半 → 1500);现在根本到不了那一步
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 0, duration: 0), Tab, 0.0));
        Assert.Null(m.Status);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 1, duration: 0), Tab, 0.0));     // 对照:等级 1 同一个槽挂得上
        Assert.Equal(1500.0, m.ControlRemainingMs);
    }

    [Fact]
    public void ADeadMonsterIsStillIgnoredEvenForALevelOneSlot()
    {
        // 新加的等级判断放在"已死或已消失"那道门之后:已死的怪物对等级 1 的槽照旧 Ignored、不建集合(这条门没被新判断挤掉)
        using var arena = Arena(new[] { 700 }, hp: 100);
        MonsterActor m = Monster(arena);
        Assert.True(m.ApplyHit(100, false, 0, false));
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 1, duration: 300), Tab, 0.0));
        Assert.Null(m.Status);
    }

    // ------------------------------------------------------------------ (4) 主角一侧不变

    [Theory]
    [InlineData(0, 1000f, 0.999)]          // 零级必中:照挂
    [InlineData(0, 50f, 0.49)]             // 零级 50%:不做等级修正,0.49 < 0.5 挂上
    [InlineData(-3, 50f, 0.49)]            // 负数等级:同样照挂(只有"为 0"才跳过修正,负数走等级差分支;表里的比率全是 0,所以几率还是 50%)
    public void TheHeroSideSetStillAppliesAZeroOrNegativeLevelSlot(int level, float chance, double roll)
    {
        var set = new ActiveStatusSet(Tab);
        ActiveStatusApply result = set.Apply(Entry(ActiveStatusKind.Stun, chance, level, 300), 15, roll);
        Assert.Equal(ActiveStatusApply.Applied, result);                // 怪物一侧的"等级不大于 0 就不生效"没有漏到主角身上(Game 层这一条没改)
        Assert.True(set.ControlLocked);
    }

    // ------------------------------------------------------------------ (2) 命中结算里的掷骰

    private static HeroStrikeInfo Carrying(params ActiveStatusEntry[] entries)
    {
        return new HeroStrikeInfo(0, 0, false).WithMonsterStatuses(entries);
    }

    private static HeroStrikeInfo[] AllStages(HeroStrikeInfo strike) => new[] { strike, strike, strike };

    /// <summary>按下攻击键后每 10 毫秒一步,推到第一次命中的那一步为止(那一步里命中结算已经做完)。</summary>
    private static void RunToFirstHit(RoomCombatSession s)
    {
        s.Update(10, 0, 0, true);
        for (int i = 0; i < 400 && s.Hits < 1; i++)
        {
            s.Update(10, 0, 0, false);
        }
        Assert.Equal(1, s.Hits);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-50)]
    public void AHitCarryingOnlyANonPositiveLevelSlotDrawsNothingCountsNothingAndCreatesNoStatusSet(int level)
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, level, 500))));
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToFirstHit(arena.Session);
        Assert.Equal(0, counter.Draws);                                                // 一个随机数也不抽
        Assert.Equal(0, arena.Session.MonsterStatusRolls);                             // 也不计一次掷骰
        Assert.Null(Monster(arena).Status);                                            // 怪物没有被建出状态集合
        Assert.False(Monster(arena).ControlLocked);
    }

    [Fact]
    public void AZeroLevelSlotBesideAPositiveOneDrawsExactlyOnceAndTheNumberGoesToThePositiveOneInEitherOrder()
    {
        // 随机源依次给 0.4、0.9,两个槽都是 50%:零级槽若也抽了数,排在后面的正级槽拿到的是 0.9(没中);它只有拿到第一个数 0.4 才中
        using var zeroFirst = Arena(new[] { 340 }, frozen: true,
            strikes: AllStages(Carrying(Entry(ActiveStatusKind.Stun, 50f, 0, 500), Entry(ActiveStatusKind.Freeze, 50f, 1, 400))));
        var counterA = new ScriptedRandom(0.4, 0.9);
        zeroFirst.Session.MonsterStatusRandom = counterA;
        RunToFirstHit(zeroFirst.Session);
        Assert.Equal((1, 1), (counterA.Draws, zeroFirst.Session.MonsterStatusRolls));
        Assert.Equal(new[] { ActiveStatusKind.Freeze }, Monster(zeroFirst).Status.Active.Select(s => s.Kind).ToArray());

        // 反过来:正级槽在前,拿 0.4 中;零级槽在后,不抽、不挂(要是它抽了,抽到的 0.9 也不中,看不出来——所以只数抽取次数)
        using var zeroLast = Arena(new[] { 340 }, frozen: true,
            strikes: AllStages(Carrying(Entry(ActiveStatusKind.Stun, 50f, 1, 500), Entry(ActiveStatusKind.Freeze, 50f, 0, 400))));
        var counterB = new ScriptedRandom(0.4, 0.1);
        zeroLast.Session.MonsterStatusRandom = counterB;
        RunToFirstHit(zeroLast.Session);
        Assert.Equal((1, 1), (counterB.Draws, zeroLast.Session.MonsterStatusRolls));
        Assert.Equal(new[] { ActiveStatusKind.Stun }, Monster(zeroLast).Status.Active.Select(s => s.Kind).ToArray());           // 0.1 本可以让零级冰冻中,但它没抽
    }

    [Fact]
    public void AnEmptySlotInThePayloadIsSkippedLikeAZeroLevelOneAndNeverThrows()
    {
        // 生产里折叠不会产出空槽;这里只钉住"空槽按没有槽处理,不抽数、不抛异常、不挡住后面的槽"(随机源依次 0.4、0.9)
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(null, Entry(ActiveStatusKind.Stun, 50f, 1, 500))));
        var counter = new ScriptedRandom(0.4, 0.9);
        arena.Session.MonsterStatusRandom = counter;
        RunToFirstHit(arena.Session);
        Assert.Equal((1, 1), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.Equal(ActiveStatusKind.Stun, Monster(arena).ControlKind);               // 后面的槽拿到的是 0.4(第一个数):中
    }

    [Fact]
    public void APositiveLevelSlotStillDrawsOnceAndIsCountedSoTheZeroLevelTestsAboveAreNotVacuous()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, 500))));
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToFirstHit(arena.Session);
        Assert.Equal((1, 1), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.True(Monster(arena).ControlLocked);
    }

    // ------------------------------------------------------------------ (3) 来源:等级列读到 0 的等级(S05 持有物、S33 身体命中)

    private HeroProjectileTemplate Bullets() => GunnerWireKit.WithStrike(_worlds.AirTemplate(GunnerWireKit.MaleJob, 0), GunnerWireKit.Physical());

    private static HeroShotOrigin Origin(GunnerHolding holding) => new HeroShotOrigin(false, 0, 0, holding);

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void AFreezingHoldingWhoseLevelColumnReadsNotPositiveRollsNothingAndFreezesNobody(int levelColumn)
    {
        RoomCombatTests.Arena arena = GunnerWireKit.Arena(GunnerWireKit.MaleJob, 1);
        using (arena)
        {
            arena.Session.UseStatuses(Tab);
            GunnerHolding holding = Kit.FreezingHolding(1000, levelColumn, 800);
            arena.Session.Buffs.LoadHolding(holding);
            var counter = new ScriptedRandom(0.0);
            arena.Session.MonsterStatusRandom = counter;
            Assert.Equal(GunnerWireKit.ArenaBaseDamage, GunnerWireKit.Fire(arena, GunnerWireKit.Bullet(Bullets(), Origin(holding))));
            Assert.Equal((0, 0), (counter.Draws, arena.Session.MonsterStatusRolls));      // 折出来是等级 0 的槽(负数夹成 0),对怪物没有效果
            Assert.Null(arena.Session.Monsters[0].Status);
        }
    }

    [Fact]
    public void TheFoldClampsANegativeLevelColumnToZeroButStillProducesTheSlot()
    {
        // 来源一侧没改:折叠照出槽(几率 1000 列 → 100%、持续 800),等级列 −3 夹成 0、列 0 就是 0;"不生效"是怪物一侧的规则
        GunnerHolding negative = Kit.FreezingHolding(1000, -3, 800);
        ActiveStatusEntry slot = Assert.Single(MonsterStatusRules.FromHolding(negative));
        Assert.Equal((ActiveStatusKind.Freeze, 0, 800), (slot.Kind, slot.Level, slot.Duration));
        GunnerHolding zero = Kit.FreezingHolding(1000, 0, 800);
        Assert.Equal(0, Assert.Single(MonsterStatusRules.FromHolding(zero)).Level);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void AStunSkillRowWhoseLevelColumnReadsNotPositiveRollsNothingAndStunsNobody(int levelColumn)
    {
        using AttackRig rig = AttackRig.Create(2, 0, new[] { 350 }, spec: GunShotSpec.WithAttackSkillsStun(1000, levelColumn, 500));
        rig.S.UseStatuses(Tab);
        var counter = new ScriptedRandom(0.0);
        rig.S.MonsterStatusRandom = counter;
        rig.Tick(SkillKeys.S);
        for (int i = 0; i < 200 && rig.S.Hits == 0; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.S.Hits > 0, "前提:技能命中了怪物");
        Assert.Equal((0, 0), (counter.Draws, rig.S.MonsterStatusRolls));
        Assert.Null(rig.S.Monsters[0].Status);
    }
}
