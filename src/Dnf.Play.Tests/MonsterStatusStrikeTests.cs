using Dnf.Game;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:命中结算(<c>RoomCombatSession.Strike</c>)里给怪物挂受控状态的那一段。规则:
/// (1) 一击自己带的载荷(<see cref="HeroStrikeInfo.MonsterStatuses"/>)在 <c>ApplyHit</c> 之后、按槽各掷一次:掷出的数 &lt; 几率才挂上(严格小于;1000 是必中,0 永不中);
/// (2) 掷骰用会话里独立的一条小随机线,只有"这一击真的带着载荷"才抽——没有载荷的命中一个数也不抽、不建怪物的状态集合(既有各条随机线与行为逐位不变);
/// (3) 这一击把怪物打死了、或会话没装异常状态数值表,就不挂也不抽;
/// (4) 先按这一击解除怪物身上已有的状态(带火属性打碎冰冻)、再挂新的:一击自己带的冰冻不会被自己打碎,旧冰冻被打碎后新的照挂;
/// (5) 独立随机线的种子由会话种子派生(<see cref="RoomCombatSession.MonsterStatusSeedOf"/>),不动伤害、物理、数字、状态、触发各条线;
/// (6) 换房间的清空钩子(<see cref="RoomCombatSession.ClearMonsterStatuses"/>)只清已有状态,不给没挂过的怪物建集合。
/// 房间是 <see cref="RoomCombatTests.Arena"/>:主角站在 (300, 100) 不动(可走区只有脚下一格,怪物也原地不动),怪物在 (340, 100),第一击在挥击开始后约 200 毫秒命中;
/// 占位伤害每击 25 左右、怪物血量 10 万,不会被误杀(要杀就把血量给小)。
/// </summary>
public class MonsterStatusStrikeTests
{
    private static readonly ActiveStatusTable Tab = Table();

    private static HeroStrikeInfo Carrying(bool fire, params ActiveStatusEntry[] entries)
    {
        return new HeroStrikeInfo(0, 0, false, fireElement: fire).WithMonsterStatuses(entries);
    }

    private static HeroStrikeInfo[] AllStages(HeroStrikeInfo strike)
    {
        return new[] { strike, strike, strike };
    }

    private static HeroStrikeInfo[] Plain() => AllStages(new HeroStrikeInfo(0, 0, false));

    /// <summary>按下攻击键后每 10 毫秒一步,推到第 <paramref name="hits"/> 次命中的那一步为止(那一步里命中结算已经做完)。</summary>
    private static void RunToHit(RoomCombatSession s, int hits = 1)
    {
        s.Update(10, 0, 0, true);
        for (int i = 0; i < 400 && s.Hits < hits; i++)
        {
            s.Update(10, 0, 0, false);
        }
        Assert.Equal(hits, s.Hits);
    }

    /// <summary>推 <paramref name="steps"/> 步,第 0 步起每 450 毫秒按一次攻击键(连出三段普攻)。</summary>
    private static void RunSwinging(RoomCombatSession s, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, i % 45 == 0);
        }
    }

    // ------------------------------------------------------------------ (1) 载荷挂在命中之后,按几率

    [Fact]
    public void AStrikeCarryingAPayloadAppliesItToTheMonsterInTheStepOfTheHit()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 500))));
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Null(m.Status);                                                         // 前提:没挨打之前没有状态集合
        RunToHit(arena.Session);
        Assert.Equal((1, 1), (counter.Draws, arena.Session.MonsterStatusRolls));       // 一个槽、掷一次
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);
        Assert.Equal(500.0, m.ControlRemainingMs);                                     // 命中结算发生在怪物这一步的更新之后:剩余还是整 500
        Run(arena.Session, 49);
        Assert.True(m.ControlLocked);                                                  // 49 步后还剩 10
        Run(arena.Session, 1);
        Assert.False(m.ControlLocked);                                                 // 第 50 步到期
    }

    [Theory]
    [InlineData(50f, 0.0, true)]               // 几率 50(百分数):掷出 0 → 中
    [InlineData(50f, 0.4999, true)]
    [InlineData(50f, 0.5, false)]              // 严格小于:恰好等于几率不中
    [InlineData(50f, 0.9999, false)]
    [InlineData(1f, 0.0099, true)]             // 几率 1%
    [InlineData(1f, 0.01, false)]
    [InlineData(1000f, 0.9999, true)]          // 1000 是必中
    [InlineData(0f, 0.0, false)]               // 0 永不中(掷出 0 也不中)
    public void TheRollMustBeStrictlyBelowTheChanceAndExactlyOneNumberIsDrawnPerSlot(float chance, double roll, bool applied)
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, chance, duration: 500))));
        var counter = new ScriptedRandom(roll);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        Assert.Equal(1, counter.Draws);
        Assert.Equal(applied, arena.Session.Monsters[0].ControlLocked);
    }

    [Fact]
    public void ASlotWithoutAnEffectStillConsumesItsRollAndTwoSlotsDrawInOrder()
    {
        // 两个槽:眩晕(几率 50)先、冰冻(几率 50)后;脚本化的随机源依次给 0.9、0.0 → 眩晕没中(0.9 ≥ 0.5)、冰冻中(0.0 < 0.5):顺序反了结果就反
        using var arena = Arena(new[] { 340 }, frozen: true,
            strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, 50f, duration: 500), Entry(ActiveStatusKind.Freeze, 50f, duration: 400))));
        var counter = new ScriptedRandom(0.9, 0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Equal((2, 2), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.Equal(new[] { ActiveStatusKind.Freeze }, m.Status.Active.Select(s => s.Kind).ToArray());
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);
        Assert.Equal(400.0, m.ControlRemainingMs);
    }

    [Fact]
    public void ASlotThatCannotTakeEffectStillDrawsItsNumberSoTheStreamStaysInStep()
    {
        // 持续写 0、表里也没有默认时长 → 算出来不是正数,没有效果(Ignored);但这个槽的随机数照抽,后面的槽拿到的是第二个数
        ActiveStatusTable noDefault = Table(0f, 0f, 0f, 0f);
        using var arena = Arena(new[] { 340 }, frozen: true, table: noDefault,
            strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 0), Entry(ActiveStatusKind.Freeze, 50f, duration: 400))));
        var counter = new ScriptedRandom(0.0, 0.4);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        Assert.Equal(2, counter.Draws);
        Assert.Equal(new[] { ActiveStatusKind.Freeze }, arena.Session.Monsters[0].Status.Active.Select(s => s.Kind).ToArray());   // 第二个槽的数是 0.4 < 0.5:中
    }

    [Fact]
    public void ABossIsControlledLikeAnyOtherMonsterByAHit()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, boss: true, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Freeze, duration: 500))));
        RunToHit(arena.Session);
        Assert.True(arena.Session.Monsters[0].IsBoss);
        Assert.Equal(ActiveStatusKind.Freeze, arena.Session.Monsters[0].ControlKind);
    }

    // ------------------------------------------------------------------ (2) 没有载荷就不抽

    [Fact]
    public void HitsWithoutAPayloadDrawNothingAndNeverCreateAStatusSet()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: Plain());
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunSwinging(arena.Session, 1500);                                              // 连出三段普攻,每段命中一击
        Assert.True(arena.Session.Hits >= 3, "前提:至少打出了三击");
        Assert.Equal((0, 0), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.Null(arena.Session.Monsters[0].Status);
    }

    [Fact]
    public void ADefaultStrikeAndAnEmptyPayloadAreTheSameAsNoPayload()
    {
        Assert.Empty(default(HeroStrikeInfo).MonsterStatuses);
        Assert.Empty(new HeroStrikeInfo(0, 0, false).MonsterStatuses);
        Assert.Empty(new HeroStrikeInfo(0, 0, false).WithMonsterStatuses(Array.Empty<ActiveStatusEntry>()).MonsterStatuses);
        Assert.Empty(new HeroStrikeInfo(0, 0, false).WithMonsterStatuses(null).MonsterStatuses);
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(new HeroStrikeInfo(0, 0, false).WithMonsterStatuses(Array.Empty<ActiveStatusEntry>())));
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        Assert.Equal(0, counter.Draws);
    }

    [Fact]
    public void CopyingAStrikeKeepsItsPayloadAndItsOtherFields()
    {
        ActiveStatusEntry stun = Entry(ActiveStatusKind.Stun, duration: 500);
        HeroStrikeInfo carrying = new HeroStrikeInfo(7, 3, true, fireElement: true, reactionNone: true).WithMonsterStatuses(new[] { stun });
        HeroStrikeInfo withDamage = carrying.WithSkillDamage(120, 30);
        Assert.Same(stun, Assert.Single(withDamage.MonsterStatuses));                  // 换伤害数时载荷不丢
        Assert.Equal((7, 3, true, true, true, 120, 30), (withDamage.DamageBonus, withDamage.PushAside, withDamage.KnockDown, withDamage.FireElement, withDamage.ReactionNone,
            withDamage.SkillRatePercent, withDamage.SkillFixed));
        HeroStrikeInfo dropped = carrying.WithMonsterStatuses(null);
        Assert.Empty(dropped.MonsterStatuses);                                         // 传 null 是摘掉
        Assert.Same(stun, Assert.Single(carrying.MonsterStatuses));                    // 原来的不受影响(值类型,拷贝)
        Assert.Equal((7, 3, true, true, true), (dropped.DamageBonus, dropped.PushAside, dropped.KnockDown, dropped.FireElement, dropped.ReactionNone));
    }

    // ------------------------------------------------------------------ (3) 打死了不挂、没装表不挂

    [Fact]
    public void AKillingHitNeitherAppliesNorDrawsAndANonKillingOneDoes()
    {
        HeroStrikeInfo[] strikes = AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 500)));
        using var killed = Arena(new[] { 340 }, frozen: true, hp: 1, strikes: strikes);
        var counterKilled = new ScriptedRandom(0.0);
        killed.Session.MonsterStatusRandom = counterKilled;
        RunToHit(killed.Session);
        Assert.Equal(1, killed.Session.Kills);                                         // 前提:这一击确实把它打死了
        Assert.Equal((0, 0), (counterKilled.Draws, killed.Session.MonsterStatusRolls));
        Assert.Null(killed.Session.Monsters[0].Status);

        using var alive = Arena(new[] { 340 }, frozen: true, hp: 100000, strikes: strikes);
        var counterAlive = new ScriptedRandom(0.0);
        alive.Session.MonsterStatusRandom = counterAlive;
        RunToHit(alive.Session);
        Assert.Equal(0, alive.Session.Kills);
        Assert.Equal(1, counterAlive.Draws);
    }

    [Fact]
    public void WithoutAStatusTableNothingIsAppliedAndNothingIsDrawn()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, installTable: false, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 500))));
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        Assert.Equal((0, 0), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.Null(arena.Session.Monsters[0].Status);
    }

    [Fact]
    public void TakingTheTableAwayAgainStopsApplyingAtOnce()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 500))));
        arena.Session.UseStatuses(null);                                               // 关掉
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        RunToHit(arena.Session);
        Assert.Equal(0, counter.Draws);
        Assert.Null(arena.Session.Monsters[0].Status);
    }

    // ------------------------------------------------------------------ (4) 先解除、再挂

    [Fact]
    public void AFireStrikeShattersTheOldFreezeFirstAndThenAppliesItsOwnNewOne()
    {
        // 怪物先被冰冻 5000 毫秒;带火属性、自己也带 300 毫秒冰冻的一击命中:旧的先被打碎,新的 300 再挂上(要是先挂后碎,新的会被"不比旧的久"保留成 Kept 然后一起碎掉;
        // 要是不碎,剩余会是 5000)
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(true, Entry(ActiveStatusKind.Freeze, duration: 300))));
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0));
        RunToHit(arena.Session);
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);
        Assert.Equal(300.0, m.ControlRemainingMs);
    }

    [Fact]
    public void AFireStrikeWithoutAPayloadJustShattersTheFreezeAndLeavesTheStun()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(new HeroStrikeInfo(0, 0, false, fireElement: true)));
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 4000), Tab, 0.0);
        RunToHit(arena.Session);
        Assert.Equal(new[] { ActiveStatusKind.Stun }, m.Status.Active.Select(s => s.Kind).ToArray());
    }

    [Theory]
    [InlineData(false, 0)]                 // 有受击反应:睡着的怪物被打醒
    [InlineData(true, 1)]                  // [damage reaction] 是 none:不叫醒
    public void OnlyAHitWithAReactionWakesASleepingMonster(bool reactionNone, int sleepersLeft)
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(new HeroStrikeInfo(0, 0, false, reactionNone: reactionNone)));
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Sleep, duration: 5000), Tab, 0.0));
        RunToHit(arena.Session);
        Assert.Equal(sleepersLeft, m.Status.Active.Count(s => s.Kind == ActiveStatusKind.Sleep));
    }

    [Fact]
    public void ANonFireStrikeLeavesAnExistingFreezeAlone()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: Plain());
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        RunToHit(arena.Session);
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);
    }

    [Fact]
    public void AHitOnAMonsterThatAlreadyHasTheSameKindKeepsTheLongerOneAndDoesNotStack()
    {
        using var arena = Arena(new[] { 340 }, frozen: true, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, duration: 500))));
        MonsterActor m = arena.Session.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 4000), Tab, 0.0);
        RunToHit(arena.Session);
        Assert.Single(m.Status.Active);                                                // 不叠加
        Assert.Equal(3800.0, m.ControlRemainingMs);                                    // 新的 500 不比旧的久:保留旧的(旧的 4000 毫秒在命中前走了 200 毫秒的挥击)
    }

    // ------------------------------------------------------------------ (5) 独立随机线与种子

    [Theory]
    [InlineData(0, 109)]
    [InlineData(1, 422)]
    [InlineData(2, 735)]
    [InlineData(7, 2300)]
    [InlineData(-1, -204)]
    [InlineData(100, 31409)]
    [InlineData(12345, 3864094)]
    [InlineData(int.MaxValue, 2147483444)]     // 溢出回绕(不检查):2147483647 × 313 + 109 对 2^32 取模
    [InlineData(int.MinValue, -2147483539)]
    public void TheMonsterStatusSeedIsTheSessionSeedTimes313Plus109WrappingAround(int seed, int expected)
    {
        Assert.Equal(expected, RoomCombatSession.MonsterStatusSeedOf(seed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(100)]
    public void TheMonsterStatusLineIsNotTheHeroStatusLineOfTheSameSeed(int seed)
    {
        Assert.NotEqual(unchecked(seed * 197 + 83), RoomCombatSession.MonsterStatusSeedOf(seed));    // 英雄侧状态线的派生式是 seed × 197 + 83;两条线不共用序列
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void TheDefaultLineIsARandomSeededWithTheDerivedSeedAndDrawsOneNumberPerSlot(int seed)
    {
        // 几率 50:第一个数小于 0.5 就中;期望由同一个种子的 Random 独立算出(种子的派生式另有字面值测试钉住)
        double first = new Random(RoomCombatSession.MonsterStatusSeedOf(seed)).NextDouble();
        using var arena = Arena(new[] { 340 }, frozen: true, seed: seed, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, 50f, duration: 500))));
        RunToHit(arena.Session);
        Assert.Equal(first < 0.5, arena.Session.Monsters[0].ControlLocked);
        Assert.Equal(1, arena.Session.MonsterStatusRolls);
    }

    [Fact]
    public void TheDefaultLineGivesBothOutcomesAcrossSeedsSoTheSeedTestAboveIsNotVacuous()
    {
        var outcomes = new HashSet<bool>();
        for (int seed = 1; seed <= 8; seed++)
        {
            outcomes.Add(new Random(RoomCombatSession.MonsterStatusSeedOf(seed)).NextDouble() < 0.5);
        }
        Assert.Equal(2, outcomes.Count);
    }

    [Fact]
    public void ThePayloadRollsDoNotDisturbTheDamageSequenceOrTheOtherLines()
    {
        // 同一个种子、同一套摆位:带载荷的世界与不带载荷的世界,三段普攻的伤害一个不差(怪物与主角都不动,命中时刻也相同)
        using var plain = Arena(new[] { 340 }, frozen: true, seed: 11, strikes: Plain());
        using var withPayload = Arena(new[] { 340 }, frozen: true, seed: 11, strikes: AllStages(Carrying(false, Entry(ActiveStatusKind.Stun, 50f, duration: 500))));
        var damagesA = new List<long>();
        var damagesB = new List<long>();
        long a = 0, b = 0;
        for (int i = 0; i < 1500; i++)
        {
            plain.Session.Update(10, 0, 0, i % 45 == 0);                               // 每 450 毫秒再按一次,连出三段
            withPayload.Session.Update(10, 0, 0, i % 45 == 0);
            if (plain.Session.TotalDamage != a)
            {
                damagesA.Add(plain.Session.TotalDamage - a);
                a = plain.Session.TotalDamage;
            }
            if (withPayload.Session.TotalDamage != b)
            {
                damagesB.Add(withPayload.Session.TotalDamage - b);
                b = withPayload.Session.TotalDamage;
            }
        }
        Assert.True(damagesA.Count >= 3, "前提:至少打出了三击");
        Assert.Equal(damagesA, damagesB);
        Assert.Equal(plain.Session.Hits, withPayload.Session.Hits);
        Assert.True(withPayload.Session.MonsterStatusRolls > 0, "前提:带载荷的世界确实掷了骰");
    }

    // ------------------------------------------------------------------ (6) 换房间的清空钩子

    [Fact]
    public void ClearingTheRoomEmptiesEveryMonsterStatusAndDoesNotCreateSetsForTheOthers()
    {
        using var arena = Arena(new[] { 700, 800, 900 }, frozen: true);
        RoomCombatSession s = arena.Session;
        s.Monsters[0].ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: 5000), Tab, 0.0);
        s.Monsters[1].ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 5000), Tab, 0.0);
        s.ClearMonsterStatuses();
        Assert.False(s.Monsters[0].ControlLocked);
        Assert.False(s.Monsters[1].ControlLocked);
        Assert.Empty(s.Monsters[0].Status.Active);
        Assert.Empty(s.Monsters[1].Status.Active);
        Assert.Null(s.Monsters[2].Status);                                             // 没挂过的怪物仍然没有集合
        s.ClearMonsterStatuses();                                                      // 幂等
        Assert.False(s.Monsters[0].ControlLocked);
    }
}
