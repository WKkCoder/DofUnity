using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W:命中结算按子弹的出身折射击上下文、走带上下文的公式伤害(枪手会话),其余会话原样走旧路径。规则:
/// (1) 子弹带着的持有物就是会话此刻身上的那一个、且仍在生效,这一击才吃持有物(列 A 进附加攻击力百分点、列 B 在目标类型符合时进条件伤害率);
/// 换成了新的弹药制增益(新对象)、摘掉、失效都不再吃,淡出窗口里在飞的子弹照吃;
/// (2) 限时增益的条件(跳射、枪种、技能)按出身判:跳射标志、枪种、技能号都来自子弹,近战挥击与被动对象用缺省出身(不是跳射、技能号 0、不吃持有物,枪种取穿着的枪);
/// (3) 目标类型只有一个占位判定,缺省普通怪物(含首领)符合、脚本召唤的与已死的不符合,换件口可以整个换掉;
/// (4) 非枪手的会话(鬼剑士档案、没有档案)一字不差走旧路径,出身与增益的新输入一个也不进。
/// 竞技场:迷你主角面板物攻 50、装备物攻 30,物理普攻 = 30 × (50 / 100 + 1) = 45,暴击压成不可能(见 <see cref="GunnerWireKit.Arena"/>);
/// 附加攻击力 p 个百分点 → 伤害乘 (1 + p / 100) 向零取整。子弹的伤害信息换成必不暴击的物理命中(夹具原本的子弹落在下限 1 点)。
/// </summary>
public sealed class GunnerHitWiringTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private HeroProjectileTemplate Bullets() => WithStrike(_worlds.AirTemplate(MaleJob, 0), Physical());

    private static HeroShotOrigin Origin(bool jump = false, int gun = 0, int skill = 0, GunnerHolding holding = null)
    {
        return new HeroShotOrigin(jump, gun, skill, holding);
    }

    /// <summary>竞技场里的主角站着不动按一下攻击键、挥完一击(200 毫秒起命中),返回这一击的伤害总数。</summary>
    private static long Swing(RoomCombatTests.Arena arena)
    {
        long before = arena.Session.TotalDamage;
        arena.Run(600, 0);
        return arena.Session.TotalDamage - before;
    }

    // ------------------------------------------------------------------ (1) 持有物

    [Fact]
    public void ABulletCarryingTheLiveHoldingTakesItsColumnABonusAndABulletWithoutOneDoesNot()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 5, columnA: 100);
        s.Buffs.LoadHolding(holding);
        HeroProjectileTemplate bullets = Bullets();

        long with = Fire(arena, Bullet(bullets, Origin(holding: holding)));
        long without = Fire(arena, Bullet(bullets, Origin()));

        Assert.Equal(ArenaBaseDamage * 2, with);                        // 列 A +100 个百分点:45 × (1 + 100 / 100) = 90
        Assert.Equal(ArenaBaseDamage, without);                         // 没带持有物的子弹:45(持有物在身上也不吃,吃不吃由子弹带不带它定)
        Assert.Equal(1, s.HoldingShotHits);                             // 持有物真的参与计算的只有第一颗
        Assert.Equal(0, s.HoldingShotsConsumed);                        // 命中结算不扣弹(扣弹在放行点)
        Assert.Equal(5, holding.Ammo);
    }

    [Fact]
    public void AMagicalColumnAGoesToTheMagicalSideOnlyAndLeavesAPhysicalHitAlone()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 5, columnA: 100, spec: Spec(kindA: AdditionalPercentKind.Magical));
        s.Buffs.LoadHolding(holding);

        long physical = Fire(arena, Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), Physical()), Origin(holding: holding)));
        long magical = Fire(arena, Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), Magical()), Origin(holding: holding)));

        Assert.Equal(ArenaBaseDamage, physical);                        // 列 A 是魔法一侧的附加百分点:物理命中不动
        Assert.Equal(80, magical);                                      // 魔法命中 20 × (100 / 100 + 1) = 40,再 × (1 + 100 / 100) = 80
    }

    [Fact]
    public void TheColumnBBonusNeedsTheTargetTypeToMatchAndTheDefaultJudgeCountsOrdinaryMonstersAndBossesButNotSummonedOnes()
    {
        GunnerHolding Make() => Holding(ammo: 5, columnA: 0, columnB: 100);                // 只有列 B:对"怪物类"目标 +100%,要求类型符合
        HeroProjectileTemplate bullets = Bullets();

        using (var ordinary = Arena(MaleJob))
        {
            GunnerHolding h = Make();
            ordinary.Session.Buffs.LoadHolding(h);
            Assert.Equal(ArenaBaseDamage * 2, Fire(ordinary, Bullet(bullets, Origin(holding: h))));       // 普通怪物符合:45 × 2
        }
        using (var boss = Arena(MaleJob, boss: true))
        {
            GunnerHolding h = Make();
            boss.Session.Buffs.LoadHolding(h);
            Assert.True(boss.Session.Monsters[0].IsBoss, "前提:这是首领");
            Assert.Equal(ArenaBaseDamage * 2, Fire(boss, Bullet(bullets, Origin(holding: h))));           // 首领也符合(占位口径:只排除召唤的与已死的)
        }
        using (var summoned = Arena(MaleJob))
        {
            GunnerHolding h = Make();
            summoned.Session.Buffs.LoadHolding(h);
            Assert.True(summoned.Session.Monsters[0].PlaceSummoned(340, 100, 0, false, new FreeArea(), null, 0));
            Assert.Equal(ArenaBaseDamage, Fire(summoned, Bullet(bullets, Origin(holding: h))));           // 脚本召唤的不符合:列 B 不加,45
        }
    }

    [Fact]
    public void TheTargetTypeJudgeCanBeSwappedWholesaleAndSwappingItBackRestoresTheDefault()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 9, columnA: 0, columnB: 100);
        s.Buffs.LoadHolding(holding);
        HeroProjectileTemplate bullets = Bullets();

        s.TargetTypeJudge = _ => false;                                 // 总假:连普通怪物也不符合
        Assert.Equal(ArenaBaseDamage, Fire(arena, Bullet(bullets, Origin(holding: holding))));
        s.TargetTypeJudge = _ => true;                                  // 总真:符合
        Assert.Equal(ArenaBaseDamage * 2, Fire(arena, Bullet(bullets, Origin(holding: holding))));
        s.TargetTypeJudge = null;                                       // 换回缺省:普通怪物符合
        Assert.Equal(ArenaBaseDamage * 2, Fire(arena, Bullet(bullets, Origin(holding: holding))));
        Assert.Equal(3, s.HoldingShotHits);                             // 三颗子弹都带着在场的持有物:每颗都算参与(目标类型只决定列 B 加不加)
    }

    [Fact]
    public void ADeadMonsterAndNoMonsterNeverMatchTheDefaultTargetType()
    {
        using var arena = Arena(MaleJob, monsterCount: 2);
        RoomCombatSession s = arena.Session;
        MonsterActor alive = s.Monsters[0];
        MonsterActor dead = s.Monsters[1];
        dead.ActSelf.SetHp(0);
        Assert.False(dead.IsAlive);                                     // 前提:确实死了

        Assert.True(s.GunnerTargetTypeMatches(alive));                  // 活着的普通怪物符合
        Assert.False(s.GunnerTargetTypeMatches(dead));                  // 已死的不符合
        Assert.False(s.GunnerTargetTypeMatches(null));                  // 没有目标不符合(不抛异常)
        Assert.True(RoomCombatSession.DefaultTargetTypeMatches(alive));
        Assert.False(RoomCombatSession.DefaultTargetTypeMatches(dead));
        Assert.False(RoomCombatSession.DefaultTargetTypeMatches(null));
    }

    // ------------------------------------------------------------------ (1) 持有物引用:换新的 / 淡出窗口 / 失效 / 摘掉

    [Fact]
    public void BulletsOfAReplacedHoldingDoNotTakeTheNewHoldingsBonusButTheNewHoldingsOwnBulletsDo()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding older = Holding(ammo: 5, columnA: 100, skillId: AmmoSkillA);
        s.Buffs.LoadHolding(older);
        HeroProjectileTemplate bullets = Bullets();
        HeroProjectile oldBullet = Bullet(bullets, Origin(holding: older));      // 老的那颗:出膛时带着旧持有物
        GunnerHolding newer = Holding(ammo: 5, columnA: 50, skillId: AmmoSkillB);
        s.Buffs.LoadHolding(newer);                                              // 又放了另一个弹药制增益:旧的被顶掉(新对象)
        Assert.False(older.Active);                                              // 前提:旧的已摘

        long oldDamage = Fire(arena, oldBullet);
        long newDamage = Fire(arena, Bullet(bullets, Origin(holding: newer)));

        Assert.Equal(ArenaBaseDamage, oldDamage);                       // 旧子弹的引用已不是会话身上的那个:不吃新的(45 × (1 + 50 / 100) 也不吃),旧的已摘也不吃
        Assert.Equal(67, newDamage);                                    // 新持有物自己的子弹:列 A +50:45 × 1.5 = 67.5 向零取整 67
        Assert.Equal(1, s.HoldingShotHits);                             // 只有新子弹算参与
    }

    [Fact]
    public void BulletsAlreadyInFlightKeepTakingTheBonusInsideTheFadeWindow()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 1, columnA: 100);
        s.Buffs.LoadHolding(holding);
        HeroProjectile inFlight = Bullet(Bullets(), Origin(holding: holding));
        Assert.True(holding.Consume());                                 // 最后一发扣完:弹药 0,淡出倒计时起
        Assert.True(holding.Fading && holding.Active);                  // 前提:正处在淡出窗口里

        long damage = Fire(arena, inFlight);

        Assert.Equal(ArenaBaseDamage * 2, damage);                      // 在飞的子弹照吃(窗口 1200 毫秒,这一步才走 10 毫秒)
        Assert.Equal(1, s.HoldingShotHits);
    }

    [Fact]
    public void BulletsThatHitAfterTheHoldingExpiredTakeNothingAndDoNotCountAsParticipating()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 1, columnA: 100);
        s.Buffs.LoadHolding(holding);
        HeroProjectile late = Bullet(Bullets(), Origin(holding: holding));
        Assert.True(holding.Consume());
        s.Buffs.Advance(GunnerBuffRules.FadeWindowMs);                  // 淡出窗口走完:失效(对象还在槽里,只是不再生效)
        Assert.False(holding.Active);                                   // 前提
        Assert.Same(holding, s.Buffs.Holding);                          // 前提:引用比对仍然相等,所以拦住它的只能是"仍在生效"

        long damage = Fire(arena, late);

        Assert.Equal(ArenaBaseDamage, damage);                          // 失效了:不吃
        Assert.Equal(0, s.HoldingShotHits);                             // 也不算"持有物参与了这一击"
    }

    [Fact]
    public void BulletsThatHitAfterTheHoldingWasRemovedTakeNothing()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 5, columnA: 100);
        s.Buffs.LoadHolding(holding);
        HeroProjectile bullet = Bullet(Bullets(), Origin(holding: holding));
        s.Buffs.Clear();                                                // 倒下清空:槽空了

        long damage = Fire(arena, bullet);

        Assert.Equal(ArenaBaseDamage, damage);                          // 槽里没有持有物:引用比对不成立,不吃
        Assert.Equal(0, s.HoldingShotHits);
    }

    // ------------------------------------------------------------------ (2) 限时增益的条件按出身判

    public static IEnumerable<object[]> Conditions()
    {
        // 条件、白名单、(跳射, 枪种, 技能号)、期望是否被放大
        yield return new object[] { BuffCondition.None, null, false, 1, 0, true };                       // 无条件:任何出身都吃(含普攻技能号 0、非跳射)
        yield return new object[] { BuffCondition.None, null, true, 4, 7, true };
        yield return new object[] { BuffCondition.JumpShotOnly, null, true, 0, 0, true };                // 只限跳射:跳射吃
        yield return new object[] { BuffCondition.JumpShotOnly, null, false, 0, 0, false };              // 地面子弹不吃
        yield return new object[] { BuffCondition.RevolverOnly, null, false, GunKinds.Revolver, 0, true };          // 只限左轮系:枪种是左轮吃(与跳射与否无关)
        yield return new object[] { BuffCondition.RevolverOnly, null, true, GunKinds.Revolver, 0, true };
        yield return new object[] { BuffCondition.RevolverOnly, null, true, GunKinds.Auto, 0, false };              // 换成别的枪种不吃
        yield return new object[] { BuffCondition.RevolverOnly, null, false, GunKinds.Musket, 0, false };
        yield return new object[] { BuffCondition.SkillWhitelist, new[] { 7, 9 }, false, 0, 7, true };   // 技能白名单:出身技能号在名单里才吃
        yield return new object[] { BuffCondition.SkillWhitelist, new[] { 7, 9 }, false, 0, 8, false };
        yield return new object[] { BuffCondition.SkillWhitelist, new[] { 7, 9 }, false, 0, 0, false };  // 普攻(技能号 0)永远不在名单里
        yield return new object[] { BuffCondition.SkillWhitelist, new int[0], false, 0, 7, false };      // 白名单为空 = 永不生效(名单内容是后续里程碑的事)
        yield return new object[] { BuffCondition.SkillWhitelist, new int[0], false, 0, 0, false };
    }

    [Theory]
    [MemberData(nameof(Conditions))]
    public void ATimedBuffsConditionIsJudgedFromTheBulletsOwnOrigin(BuffCondition condition, int[] whitelist, bool jump, int gun, int skill, bool amplified)
    {
        using var arena = Arena(MaleJob);
        AdditionalPercent(arena.Session.Buffs, TimedSkillA, 100, condition, whitelist);

        long damage = Fire(arena, Bullet(Bullets(), Origin(jump, gun, skill)));

        Assert.Equal(amplified ? ArenaBaseDamage * 2 : ArenaBaseDamage, damage);     // +100 个百分点:放大时 45 × 2 = 90,否则 45
        Assert.Equal(0, arena.Session.HoldingShotHits);                 // 限时增益不是持有物
    }

    [Fact]
    public void TheDefaultOriginTakesTheGunKindFromTheWornGunAndIsUnknownWhenNoGunIsWorn()
    {
        // 缺省出身(近战挥击、被动对象)没有枪种:取穿着的枪在资料表里的行;竞技场没有资料表 → 未知,左轮限定不吃
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;

        GunnerShotContext context = s.ShotContextOf(default, s.Monsters[0]);

        Assert.Equal(GunKinds.Unknown, context.GunKind);
        Assert.False(context.IsJumpShot);
        Assert.Equal(0, context.SkillId);
        Assert.False(context.UsesHolding);
        Assert.True(context.TargetTypeMatches);                         // 普通活怪物符合
    }

    public static IEnumerable<object[]> JobsAndWornGuns()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            for (int gun = 0; gun < 5; gun++)
            {
                yield return new object[] { job, gun };
            }
        }
    }

    [Theory]
    [MemberData(nameof(JobsAndWornGuns))]
    public void TheDefaultOriginTakesTheGunKindFromTheRowOfTheWornGunWhileABulletsOwnKindWins(int job, int gun)
    {
        // 有枪资料表的世界:缺省出身(近战挥击、被动对象)没给枪种 → 取穿着的枪在表里那一行的 [sub type](第 gun 把标准枪的 [sub type] 就是 gun),
        // 所以穿左轮时近战挥击也算"手持左轮";子弹自己的出身给了枪种就照子弹的,不看身上穿的枪
        RoomCombatSession s = _worlds.Session(job, gun, 420);
        MonsterActor m = s.Monsters[0];
        int other = (gun + 1) % 5;

        Assert.Equal(gun, s.ShotContextOf(default, m).GunKind);                         // 缺省出身:身上穿的那把枪的种类
        Assert.Equal(other, s.ShotContextOf(Origin(gun: other), m).GunKind);            // 子弹出身给了种类:照子弹的(与穿的那把不同)
    }

    // ------------------------------------------------------------------ 出身 + 怪物 → 射击上下文:唯一的折法

    [Fact]
    public void ShotContextOfFoldsEachOriginFieldIntoTheMatchingContextField()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        GunnerHolding holding = Holding(ammo: 5, columnA: 1);
        s.Buffs.LoadHolding(holding);

        GunnerShotContext full = s.ShotContextOf(new HeroShotOrigin(true, GunKinds.HandCannon, 31, holding), m);
        GunnerShotContext plain = s.ShotContextOf(new HeroShotOrigin(false, GunKinds.Musket, 0, null), m);

        Assert.Equal((true, GunKinds.HandCannon, 31, true, true), (full.IsJumpShot, full.GunKind, full.SkillId, full.UsesHolding, full.TargetTypeMatches));
        Assert.Equal((false, GunKinds.Musket, 0, false, true), (plain.IsJumpShot, plain.GunKind, plain.SkillId, plain.UsesHolding, plain.TargetTypeMatches));
        s.TargetTypeJudge = _ => false;
        Assert.False(s.ShotContextOf(new HeroShotOrigin(true, GunKinds.Revolver, 1, holding), m).TargetTypeMatches);   // 目标类型只由判定函数定
        GunnerHolding other = Holding(ammo: 5, columnA: 1, skillId: AmmoSkillB);
        Assert.False(s.ShotContextOf(new HeroShotOrigin(true, GunKinds.Revolver, 1, other), m).UsesHolding);        // 带的不是身上这个:不用
    }

    // ------------------------------------------------------------------ 叠加、与旧签名的关系

    [Fact]
    public void TheHoldingAndAnUnconditionalBuffStackAsAdditionalPercentPointsAndMatchTheDirectContextCall()
    {
        using var arena = Arena(MaleJob);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 5, columnA: 100, columnB: 50);
        s.Buffs.LoadHolding(holding);
        AdditionalPercent(s.Buffs, TimedSkillA, 50);
        MonsterActor m = s.Monsters[0];
        var context = new GunnerShotContext(false, GunKinds.Revolver, 0, true, true);
        int expected = s.RollFormulaDamage(Physical(), m, 1u, context, out _);

        long damage = Fire(arena, Bullet(Bullets(), Origin(holding: holding)));

        // 列 A 100 + 限时 50 = 150 个百分点,列 B(对怪物类 +50)再作为条件伤害率进公式:这里钉"接线与直接调用一致"与一个手算的下界
        Assert.Equal(expected, (int)damage);                            // 命中结算折出的上下文与手工给的等价
        Assert.True(damage > ArenaBaseDamage * 2, "两处加成叠加后必然大于只吃列 A 的 90");
    }

    [Fact]
    public void ABulletsSecondHitOnTheSameMonsterGetsNoBonusHitBecauseTheStrikeRecordsTheAttacker()
    {
        // 防御方 1 级:额外命中只算每只怪物被主角打的第一下(E-110);结算(Strike)记下攻击者,这条在枪手的子弹路径上同样成立
        using var arena = Arena(MaleJob, defenderLevel: 1);
        RoomCombatSession s = arena.Session;
        int fresh = s.RollFormulaDamage(Physical(), s.Monsters[0], 1u, new GunnerShotContext(), out _);
        HeroProjectileTemplate bullets = Bullets();

        long first = Fire(arena, Bullet(bullets, Origin()));
        long second = Fire(arena, Bullet(bullets, Origin()));

        Assert.Equal(fresh, (int)first);                                // 第一下 = 新怪物的公式伤害(含额外命中)
        Assert.True(first > second, "第一下有额外命中,比第二下大");
        Assert.Equal(ArenaBaseDamage, second);                          // 第二下没有额外命中:45
        Assert.Equal(RoomCombatSession.HeroAttackerId, s.Monsters[0].LastAttackerId);
    }

    // ------------------------------------------------------------------ 近战挥击

    [Fact]
    public void AMeleeSwingInAGunnerSessionTakesUnconditionalTimedBuffsButNotJumpOnlyOnesNorTheHolding()
    {
        // 近战用缺省出身:不是跳射、技能号 0、不吃持有物;无条件的限时增益照吃【推】
        using var baseline = Arena(MaleJob);
        using var unconditional = Arena(MaleJob);
        using var jumpOnly = Arena(MaleJob);
        using var withHolding = Arena(MaleJob);
        AdditionalPercent(unconditional.Session.Buffs, TimedSkillA, 100);
        AdditionalPercent(jumpOnly.Session.Buffs, TimedSkillA, 100, BuffCondition.JumpShotOnly);
        GunnerHolding holding = Holding(ammo: 5, columnA: 100, columnB: 100);
        withHolding.Session.Buffs.LoadHolding(holding);

        Assert.Equal(ArenaBaseDamage, Swing(baseline));                 // 对照:45
        Assert.Equal(ArenaBaseDamage * 2, Swing(unconditional));        // 无条件 +100 个百分点:近战也吃,90
        Assert.Equal(ArenaBaseDamage, Swing(jumpOnly));                 // 近战不是跳射:不吃
        Assert.Equal(ArenaBaseDamage, Swing(withHolding));              // 近战不吃持有物(也不扣弹)
        Assert.Equal((0, 0), (withHolding.Session.HoldingShotHits, withHolding.Session.HoldingShotsConsumed));
        Assert.Equal(5, holding.Ammo);
    }

    // ------------------------------------------------------------------ (4) 非枪手会话走旧路径

    [Theory]
    [InlineData(JobCombatGate.None, false)]
    [InlineData(0, false)]
    [InlineData(MaleJob, true)]
    [InlineData(FemaleJob, true)]
    public void OnlyAGunnerSessionReadsTheBulletsOriginAndTheNewBuffInputsAndEveryOtherSessionKeepsTheOldPath(int job, bool gunner)
    {
        // 没有职业档案、鬼剑士档案:出身里的持有物、无条件的附加攻击力增益一律不进(旧签名只认魔法攻击力加和,E-141);枪手档案(男、女)走带上下文的路径
        using var arena = Arena(job);
        RoomCombatSession s = arena.Session;
        GunnerHolding holding = Holding(ammo: 5, columnA: 100, columnB: 0);
        s.Buffs.LoadHolding(holding);
        AdditionalPercent(s.Buffs, TimedSkillA, 100);
        var ctx = new GunnerShotContext(true, GunKinds.Revolver, 0, true, true);
        int viaContext = s.RollFormulaDamage(Physical(), s.Monsters[0], 1u, ctx, out _);          // 带上下文的直接调用(任何会话都能调)
        int viaOldSignature = s.RollFormulaDamage(Physical(), s.Monsters[0], 1u, out _);

        long bullet = Fire(arena, Bullet(Bullets(), Origin(true, GunKinds.Revolver, 0, holding)));
        long swing = Swing(arena);

        Assert.Equal(ArenaBaseDamage, viaOldSignature);                 // 前提:旧签名不看新输入,45
        Assert.Equal(ArenaBaseDamage * 3, viaContext);                  // 前提:带上下文的直接调用:列 A 100 + 限时 100 = 200 个百分点 → 45 × 3 = 135
        Assert.Equal(gunner ? viaContext : viaOldSignature, (int)bullet);          // 子弹:枪手会话 = 带上下文的 135;其余会话 = 旧路径的 45(出身与增益的新输入一个也不进)
        Assert.Equal(gunner ? ArenaBaseDamage * 2 : ArenaBaseDamage, swing);       // 挥击:枪手会话只吃无条件的限时增益(+100 → 90,不吃持有物);其余会话 45
        Assert.Equal(gunner ? 1 : 0, s.HoldingShotHits);                // 持有物参与计数:只有枪手会话的那颗子弹
    }

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(0)]
    [InlineData(MaleJob)]
    public void TheMagicalAttackBuffOfE141ReachesMagicalHitsInEveryKindOfSession(int job)
    {
        // 魔法攻击力加和(E-141)旧路径本来就认;枪手路径经 GunnerBuffRules 折回同一个数(没有百分比项时逐位相同)
        using var baseline = Arena(job);
        using var buffed = Arena(job);
        buffed.Session.Buffs.Apply(TimedSkillA, BuffStat.MagicalAttack, 40, 600000);
        HeroStrikeInfo magical = Magical();
        int expectedBase = baseline.Session.RollFormulaDamage(magical, baseline.Session.Monsters[0], 1u, out _);

        long a = Fire(baseline, Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), magical), Origin()));
        long b = Fire(buffed, Bullet(WithStrike(_worlds.AirTemplate(MaleJob, 0), magical), Origin()));

        Assert.Equal(40, expectedBase);                                 // 魔法普攻 20 × (100 / 100 + 1) = 40
        Assert.Equal(40, a);
        Assert.Equal(48, b);                                            // 魔法攻击力 +40:面板 100 + 40 = 140 → 20 × (140 / 100 + 1) = 48
    }

    private sealed class FreeArea : IWalkArea
    {
        public bool IsUnrestricted => true;

        public bool Contains(double x, double y) => true;
    }
}
