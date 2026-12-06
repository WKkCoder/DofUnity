using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;
using Kit = Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:枪手的两条怪物侧状态来源,各自从数据一路走到怪物身上。
/// <list type="bullet">
/// <item>S05 一类弹药持有物的冰冻:子弹的出身记着它扣弹药的那个持有物,命中时这个持有物必须就是会话此刻身上的那一个、并且仍在生效(换成新的、摘掉、失效都不算,
/// 弹药打光后的淡出窗口里在飞的子弹照算),才把持有物列表里的冰冻等级、几率、持续折成状态挂给被打中的怪物(与列 A、列 B 吃持有物同一个判据,<see cref="RoomCombatSession.ShotContextOf"/>);
/// 没有列表的持有物、几率不是正数的列表、不带持有物的子弹都没有载荷、不抽随机数。</item>
/// <item>S33 一类身体命中的眩晕:建技能槽时把 [level info] 的几率、等级、持续三列折成每一击都带的载荷(<see cref="HeroStrikeInfo.MonsterStatuses"/>);
/// 击退比率那一列仍然只落表,改了它不改变任何行为;同一份世界里别的技能(S58 的子弹)不带这份载荷。</item>
/// </list>
/// 持有物是虚构的(<see cref="Kit.FreezingHolding"/>:列号、数值都是编的)、S33 世界是合成数据的(<see cref="GunShotSpec.WithAttackSkillsStun"/>),没有原版数值。
/// 竞技场与伤害沿用 <see cref="GunnerHitWiringTests"/>:怪物原地不动、血量 1000,一颗子弹 45 点。
/// </summary>
public sealed class MonsterStatusGunnerTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    private static readonly ActiveStatusTable Tab = Kit.Table();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private HeroProjectileTemplate Bullets() => WithStrike(_worlds.AirTemplate(MaleJob, 0), Physical());

    private static HeroShotOrigin Origin(GunnerHolding holding = null) => new HeroShotOrigin(false, 0, 0, holding);

    /// <summary>枪手竞技场,装好异常状态数值表。</summary>
    private static RoomCombatTests.Arena Gunner(int monsterCount = 1)
    {
        RoomCombatTests.Arena arena = Arena(MaleJob, monsterCount);
        arena.Session.UseStatuses(Tab);
        return arena;
    }

    // ------------------------------------------------------------------ S05:持有物的冰冻

    [Fact]
    public void ABulletCarryingTheLiveFreezingHoldingFreezesTheMonsterForTheDurationInTheList()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Kit.FreezingHolding(1000, 1, 800);
        s.Buffs.LoadHolding(holding);
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;
        MonsterActor m = s.Monsters[0];
        Assert.Null(m.Status);

        Assert.Equal(ArenaBaseDamage, Fire(arena, Bullet(Bullets(), Origin(holding))));
        Assert.Equal((1, 1), (counter.Draws, s.MonsterStatusRolls));
        Assert.Equal(ActiveStatusKind.Freeze, m.ControlKind);
        Assert.Equal(800.0, m.ControlRemainingMs);                                     // 持续列按毫秒读、原样用(不折半)
    }

    [Theory]
    [InlineData(1000, 1, 0, 1000.0)]        // 持续写 0 取数值表默认:冰冻 1 级 2 秒 → 怪物折半 1000
    [InlineData(1000, 6, 0, 1500.0)]        // 状态等级 6:默认 2 + (4 − 2) × 5 / 10 = 3 秒 → 折半 1500(等级列真的当等级用)
    [InlineData(1000, 6, 300, 300.0)]       // 持续写 300:原样 300,等级只影响等级差修正(这里表里的修正比率全是 0)
    public void TheThreeListColumnsAreReadAsLevelChanceAndDurationEachFromItsOwnColumn(int chance, int level, int duration, double expectedMs)
    {
        using var arena = Gunner();
        GunnerHolding holding = Kit.FreezingHolding(chance, level, duration);
        arena.Session.Buffs.LoadHolding(holding);
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(ActiveStatusKind.Freeze, arena.Session.Monsters[0].ControlKind);
        Assert.Equal(expectedMs, arena.Session.Monsters[0].ControlRemainingMs);
    }

    [Theory]
    [InlineData(500, 0.0, true)]            // 几率列是千分数(MS-1-F2 R1):500 = 50%
    [InlineData(500, 0.4999, true)]
    [InlineData(500, 0.5, false)]
    [InlineData(1000, 0.9999, true)]        // 1000 = 100%(不是哨兵值):最大一档的掷骰也中
    [InlineData(10000, 0.9999, true)]       // 10000 才是必中的哨兵值
    public void TheChanceColumnDecidesWhetherTheFreezeLandsWithOneRollPerBullet(int chance, double roll, bool frozen)
    {
        using var arena = Gunner();
        GunnerHolding holding = Kit.FreezingHolding(chance, 1, 800);
        arena.Session.Buffs.LoadHolding(holding);
        var counter = new ScriptedRandom(roll);
        arena.Session.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(1, counter.Draws);
        Assert.Equal(frozen, arena.Session.Monsters[0].ControlLocked);
    }

    [Fact]
    public void ABulletWithoutTheHoldingInItsOriginCarriesNoPayloadEvenWhileTheHeroWearsTheHolding()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        s.Buffs.LoadHolding(Kit.FreezingHolding(1000, 1, 800));
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;
        Assert.Equal(ArenaBaseDamage, Fire(arena, Bullet(Bullets(), Origin())));
        Assert.Equal((0, 0), (counter.Draws, s.MonsterStatusRolls));
        Assert.Null(s.Monsters[0].Status);
    }

    [Fact]
    public void ABulletOfAReplacedHoldingNoLongerFreezesAndTheNewHoldingsBulletDoes()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding first = Kit.FreezingHolding(1000, 1, 800, skillId: AmmoSkillA);
        GunnerHolding second = Kit.FreezingHolding(1000, 1, 400, skillId: AmmoSkillB);
        s.Buffs.LoadHolding(first);
        s.Buffs.LoadHolding(second);                                                   // 顶掉旧的
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;

        Fire(arena, Bullet(Bullets(), Origin(first)));                                  // 在飞的旧持有物的子弹:不算
        Assert.Equal((0, null), (counter.Draws, s.Monsters[0].Status));

        Fire(arena, Bullet(Bullets(), Origin(second)));                                 // 新持有物的子弹:算,时长取新持有物的列表
        Assert.Equal(1, counter.Draws);
        Assert.Equal(400.0, s.Monsters[0].ControlRemainingMs);
    }

    [Fact]
    public void AnActiveHoldingThatIsNotTheSessionsCurrentOneCarriesNoPayload()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding stranger = Kit.FreezingHolding(1000, 1, 800, skillId: AmmoSkillA);
        var donor = new HeroBuffs();
        donor.LoadHolding(Kit.FreezingHolding(1000, 1, 400, skillId: AmmoSkillB));
        s.Buffs.CopyStateFrom(donor);                                                  // 会话身上的是抄来的另一个对象(换房间那条路),陌生的这个没被摘,仍在生效
        Assert.NotNull(s.Buffs.Holding);
        Assert.NotSame(stranger, s.Buffs.Holding);
        Assert.True(stranger.Active);
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin(stranger)));                               // 出身是陌生的持有物:不是会话此刻的那一个,不算
        Assert.Equal((0, null), (counter.Draws, s.Monsters[0].Status));
        Fire(arena, Bullet(Bullets(), Origin(s.Buffs.Holding)));                        // 会话此刻的那一个:算,时长取它的列表
        Assert.Equal(1, counter.Draws);
        Assert.Equal(400.0, s.Monsters[0].ControlRemainingMs);
    }

    [Fact]
    public void ABulletOfAHoldingThatHasBeenTakenOffNoLongerFreezes()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Kit.FreezingHolding(1000, 1, 800);
        s.Buffs.LoadHolding(holding);
        s.Buffs.Clear();                                                               // 主角倒下一类:全部摘掉
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(0, counter.Draws);
        Assert.Null(s.Monsters[0].Status);
    }

    [Fact]
    public void AnAmmoDepletedHoldingStillFreezesInsideTheFadeWindowAndNotAfterIt()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Kit.FreezingHolding(1000, 1, 800, ammo: 1);
        s.Buffs.LoadHolding(holding);
        Assert.True(holding.Consume());                                                // 最后一发:弹药归零,进入淡出窗口
        Assert.True(holding.Fading);
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;

        s.Buffs.Advance(GunnerBuffRules.FadeWindowMs / 2);                             // 窗口过半:持有物还是同一个对象、仍在生效
        Assert.True(holding.Active);
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(1, counter.Draws);                                                // 淡出窗口里在飞的子弹照算
        Assert.True(s.Monsters[0].ControlLocked);

        s.Monsters[0].ClearStatus();
        s.Buffs.Advance(GunnerBuffRules.FadeWindowMs);                                 // 窗口走完:失效
        Assert.False(holding.Active);
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(1, counter.Draws);                                                // 不再抽
        Assert.False(s.Monsters[0].ControlLocked);
    }

    [Fact]
    public void AHoldingWithoutAFreezeListOrWithAZeroChanceCarriesNoPayload()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;

        GunnerHolding noList = Holding(ammo: 5, columnA: 0);                           // 没有列表的持有物(S05 以外的弹药制增益)
        s.Buffs.LoadHolding(noList);
        Fire(arena, Bullet(Bullets(), Origin(noList)));

        GunnerHolding zeroChance = Kit.FreezingHolding(0, 3, 800);                      // 几率 0:折叠时不产生槽
        s.Buffs.LoadHolding(zeroChance);
        Fire(arena, Bullet(Bullets(), Origin(zeroChance)));

        GunnerHolding negativeChance = Kit.FreezingHolding(-50, 3, 800);               // 几率为负:同样不产生槽(不当绝对值用)
        s.Buffs.LoadHolding(negativeChance);
        Fire(arena, Bullet(Bullets(), Origin(negativeChance)));

        Assert.Equal((0, 0), (counter.Draws, s.MonsterStatusRolls));
        Assert.Null(s.Monsters[0].Status);
    }

    [Fact]
    public void ABulletThatBothCarriesAStrikePayloadAndTheHoldingPayloadRollsTheStrikesFirst()
    {
        // 子弹自己的攻击信息带 50% 的眩晕(槽里是百分数 50),持有物带 50% 的冰冻(几率列 500,千分数);脚本化的随机源依次给 0.9、0.0:眩晕没中、冰冻中(顺序反了结果就反)
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Kit.FreezingHolding(500, 1, 800);
        s.Buffs.LoadHolding(holding);
        var counter = new ScriptedRandom(0.9, 0.0);
        s.MonsterStatusRandom = counter;
        HeroStrikeInfo strike = Physical().WithMonsterStatuses(new[] { Kit.Entry(ActiveStatusKind.Stun, 50f, duration: 500) });

        Fire(arena, Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), strike), Origin(holding)));

        Assert.Equal((2, 2), (counter.Draws, s.MonsterStatusRolls));
        Assert.Equal(new[] { ActiveStatusKind.Freeze }, s.Monsters[0].Status.Active.Select(a => a.Kind).ToArray());
    }

    [Fact]
    public void AHoldingBulletThatKillsTheMonsterAppliesNothing()
    {
        using var arena = Gunner();
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Kit.FreezingHolding(1000, 1, 800);
        s.Buffs.LoadHolding(holding);
        s.Monsters[0].ApplyHit(s.Monsters[0].Hp - 1, false, 0, false);                 // 只剩 1 点血
        var counter = new ScriptedRandom(0.0);
        s.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(1, s.Kills);                                                      // 前提:这一发把它打死了
        Assert.Equal(0, counter.Draws);
        Assert.Null(s.Monsters[0].Status);
    }

    // ------------------------------------------------------------------ S33:身体命中的眩晕

    private static AttackRig Rig(int chance, int level, int duration, int job = 2, params int[] monsterXs)
    {
        AttackRig rig = AttackRig.Create(job, 0, monsterXs.Length > 0 ? monsterXs : new[] { 350 }, spec: GunShotSpec.WithAttackSkillsStun(chance, level, duration));
        rig.S.UseStatuses(Tab);
        return rig;
    }

    /// <summary>放一次技能(第 0 步按键),走到第一次命中为止(最多 <paramref name="cap"/> 步)。</summary>
    private static void CastToFirstHit(AttackRig rig, SkillKeys key, int cap = 200)
    {
        rig.Tick(key);
        for (int i = 0; i < cap && rig.S.Hits == 0; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.S.Hits > 0, "前提:技能命中了怪物");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheBodyHitStunLandsOnTheMonsterThatWasHit(int job)
    {
        using AttackRig rig = Rig(1000, 1, 500, job);
        var counter = new ScriptedRandom(0.0);
        rig.S.MonsterStatusRandom = counter;
        CastToFirstHit(rig, SkillKeys.S);
        MonsterActor m = rig.S.Monsters[0];
        Assert.Equal((1, 1), (counter.Draws, rig.S.MonsterStatusRolls));
        Assert.Equal(ActiveStatusKind.Stun, m.ControlKind);
        Assert.Equal(500.0, m.ControlRemainingMs);
    }

    [Fact]
    public void TheStunOnlyAffectsTheMonstersThatWereHit()
    {
        using AttackRig rig = Rig(1000, 1, 500, 2, 350, 900);                           // 第二只离得太远打不到
        CastToFirstHit(rig, SkillKeys.S);
        Assert.True(rig.S.Monsters[0].ControlLocked);
        Assert.Null(rig.S.Monsters[1].Status);
    }

    [Theory]
    [InlineData(1000, 1, 0, 1500.0)]        // 持续写 0:表里眩晕 1 级 3 秒 → 折半 1500
    [InlineData(1000, 6, 0, 2250.0)]        // 状态等级 6:3 + (6 − 3) × 5 / 10 = 4.5 秒 → 折半 2250(等级列没有被当成别的)
    [InlineData(1000, 6, 700, 700.0)]
    public void TheLevelAndDurationColumnsOfTheSkillRowAreReadAsLevelAndDuration(int chance, int level, int duration, double expectedMs)
    {
        using AttackRig rig = Rig(chance, level, duration);
        CastToFirstHit(rig, SkillKeys.S);
        Assert.Equal(expectedMs, rig.S.Monsters[0].ControlRemainingMs);
    }

    [Theory]
    [InlineData(500, 0.0, true)]            // 千分数:500 = 50%
    [InlineData(500, 0.4999, true)]
    [InlineData(500, 0.5, false)]
    [InlineData(0, 0.0, false)]
    public void TheChanceColumnOfTheSkillRowDecidesWhetherTheStunLands(int chance, double roll, bool stunned)
    {
        using AttackRig rig = Rig(chance, 1, 500);
        var counter = new ScriptedRandom(roll);
        rig.S.MonsterStatusRandom = counter;
        CastToFirstHit(rig, SkillKeys.S);
        Assert.Equal(stunned, rig.S.Monsters[0].ControlLocked);
        Assert.Equal(chance > 0 ? 1 : 0, counter.Draws);                               // 几率 0 折叠时就没有槽:一个随机数也不抽
    }

    [Fact]
    public void TheSkillSlotCarriesTheStunPayloadOnEveryStrikeAndItsFieldsMatchTheRow()
    {
        using AttackRig rig = Rig(350, 4, 500);
        HeroSkillSlot slot = rig.Slot33;
        Assert.NotNull(slot);
        HeroStrikeInfo? strike = slot.StrikeAt(0);
        Assert.True(strike.HasValue);
        ActiveStatusEntry entry = Assert.Single(strike.Value.MonsterStatuses);
        Assert.Equal((ActiveStatusKind.Stun, 35f, 4, 500), (entry.Kind, entry.Probability, entry.Level, entry.Duration));          // 几率列 350(千分数)→ 槽里 35%
        Assert.Empty(strike.Value.Statuses);                                           // 这是怪物侧的载荷,不混进 .atk 里打主角用的槽
    }

    [Theory]
    [InlineData(1, 10, 1000.0)]             // 数据行(第 1 到 3 级各一行):几率列 10(千分数,1%)、等级 1、持续 1000 毫秒
    [InlineData(2, 11, 1100.0)]
    [InlineData(3, 12, 1200.0)]
    public void TheSkillRowOfTheCurrentLevelSuppliesChanceAndDurationAndTheChanceColumnIsInThousandths(int skillLevel, int chanceColumn, double durationMs)
    {
        double threshold = chanceColumn / 1000.0;                                      // 成功的概率:几率列 ÷ 1000(手算,不经被测的换算)
        double justBelow = threshold - 1e-6;                                           // 恰在几率之下:中
        double exactly = threshold + 1e-6;                                             // 恰在几率之上:不中(float 的 1.1、1.2 比十进制略大,所以不取"恰等于")
        using var hit = AttackRig.Create(2, 0, new[] { 350 }, level33: skillLevel);
        hit.S.UseStatuses(Tab);
        hit.S.MonsterStatusRandom = new ScriptedRandom(justBelow);
        CastToFirstHit(hit, SkillKeys.S);
        Assert.Equal(ActiveStatusKind.Stun, hit.S.Monsters[0].ControlKind);
        Assert.Equal(durationMs, hit.S.Monsters[0].ControlRemainingMs);

        using var miss = AttackRig.Create(2, 0, new[] { 350 }, level33: skillLevel);
        miss.S.UseStatuses(Tab);
        miss.S.MonsterStatusRandom = new ScriptedRandom(exactly);
        CastToFirstHit(miss, SkillKeys.S);
        Assert.False(miss.S.Monsters[0].ControlLocked);
        Assert.Equal(1, miss.S.MonsterStatusRolls);                                    // 掷了、没中
    }

    [Fact]
    public void TheKnockbackRatioColumnStillChangesNothing()
    {
        // 两个世界只有击退比率那一列不同(×3):眩晕照样一模一样地挂上,逐步的怪物状态也一模一样
        using var plain = AttackRig.Create(2, 0, new[] { 350 });
        using var scaled = AttackRig.Create(2, 0, new[] { 350 }, spec: GunShotSpec.WithAttackSkillsKnockback(3));
        foreach (AttackRig rig in new[] { plain, scaled })
        {
            rig.S.UseStatuses(Tab);
            rig.S.MonsterStatusRandom = new ScriptedRandom(0.0);
        }
        plain.Tick(SkillKeys.S);
        scaled.Tick(SkillKeys.S);
        bool everStunned = false;
        for (int i = 0; i < 150; i++)
        {
            plain.Tick();
            scaled.Tick();
            Assert.Equal(plain.Signature(), scaled.Signature());
            Assert.Equal(plain.S.Monsters[0].ControlRemainingMs, scaled.S.Monsters[0].ControlRemainingMs);
            Assert.Equal(plain.S.MonsterStatusRolls, scaled.S.MonsterStatusRolls);
            everStunned |= plain.S.Monsters[0].ControlLocked;
        }
        Assert.True(everStunned, "前提:眩晕确实挂上过(不是两边都没挂上的空洞相等)");
    }

    [Fact]
    public void TheOtherSkillOfTheSameWorldCarriesNoStunPayload()
    {
        using AttackRig rig = Rig(1000, 1, 500);
        var counter = new ScriptedRandom(0.0);
        rig.S.MonsterStatusRandom = counter;
        rig.Tick(SkillKeys.A);                                                         // S58:放出子弹的技能
        for (int i = 0; i < 300; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.S.Hits > 0, "前提:子弹打中了怪物");
        Assert.Equal((0, 0), (counter.Draws, rig.S.MonsterStatusRolls));
        Assert.Null(rig.S.Monsters[0].Status);
    }

    [Fact]
    public void ANormalSwingInTheSameWorldCarriesNoStunPayload()
    {
        using AttackRig rig = Rig(1000, 1, 500);
        var counter = new ScriptedRandom(0.0);
        rig.S.MonsterStatusRandom = counter;
        rig.Tick(press: true);                                                         // 普攻
        for (int i = 0; i < 100; i++)
        {
            rig.Tick();
        }
        Assert.Equal(0, counter.Draws);
        Assert.Null(rig.S.Monsters[0].Status);
    }
}
