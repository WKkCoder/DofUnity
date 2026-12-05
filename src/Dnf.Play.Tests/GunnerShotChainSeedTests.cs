using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerSeedKit;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W-F1(补修一):真射击链(空中序列、地面链)放行出去的子弹,命中结算每次恰抽一个种子,放行点自己一个数也不抽。
/// 世界是<b>种子敏感的公式世界</b>(<see cref="GunShotSpec.WithSeedSensitiveDamage"/>:在 <see cref="GunShotSpec.WithFormulaBullets"/> 的基础上随机幅度非零、子弹暴击率 50%,常数是虚构的;
/// 别的规格一字不差):第 k 次命中的伤害与暴击标志 = <c>RollFormulaDamage(子弹的攻击信息, 新怪物, 会话种子序列的第 k 个数)</c>。
/// 怪物的血量只有 1 点(一发就死),所以每次命中都打在没被打过的怪物上,期望值用同一只新怪物算。
/// 站位同 <see cref="GunnerShotChainDamageTests"/>:地面链的怪物放在 x = 420(挥击框之外,不被近战混进来)、空中序列的放在 x = 360;
/// 穿第 4 把标准枪(每次起跳 4 发,男女两个职业的空中 4 发都打中;地面链 6 发)。
/// 计数的随机数(<see cref="GunnerSeedKit.CountingRandom"/>)再逐步核对"累计抽数 = 累计命中数、只用无参 Next()":放行点(耗弹、记出身、开火)多抽或少抽一个数,在放出那一步就看得出来;
/// 房间里没有怪物、子弹放了一串却一发没中时,抽数必须是 0。放行点只有装着弹药制的持有物时才扣弹,所以计数与"没有怪物"两类用例各跑一遍没有持有物与装着持有物(扣弹的那条支路)。
/// </summary>
public sealed class GunnerShotChainSeedTests : IDisposable
{
    private readonly SeedWorlds _worlds = new SeedWorlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    /// <summary>标准枪的下标:第 4 把每次起跳最多 4 发(整数 [1] 是 4),地面链连发 6 发(夹具里手算过的链)。</summary>
    private const int Gun = 4;

    private static readonly int[] EightAt420 = { 420, 420, 420, 420, 420, 420, 420, 420 };

    private static readonly int[] FourAt360 = { 360, 360, 360, 360 };

    public static IEnumerable<object[]> JobsAndSeeds()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            foreach (int seed in new[] { 1, 77 })
            {
                yield return new object[] { job, seed };
            }
        }
    }

    public static IEnumerable<object[]> Jobs()
    {
        yield return new object[] { MaleJob };
        yield return new object[] { FemaleJob };
    }

    /// <summary>站着按住攻击键走 <paramref name="steps"/> 步(地面链),每步收一次命中记录;<paramref name="afterStep"/> 在每一步之后调用。</summary>
    private static void RunGround(RoomCombatSession s, HitLog log, int steps, Action afterStep = null)
    {
        for (int i = 0; i < steps; i++)
        {
            s.SkillsHeld = SkillKeys.Attack;
            s.Update(10, 0, 0, i == 0, false);
            log.Collect();
            afterStep?.Invoke();
        }
    }

    /// <summary>起跳、按住攻击键走 70 步(落地以前,空中序列),每步收一次命中记录;<paramref name="afterStep"/> 在每一步之后调用。</summary>
    private static void RunAir(RoomCombatSession s, HitLog log, Action afterStep = null)
    {
        var rig = new GunnerAimKit.JumpRig(s);
        for (int i = 0; i < 70; i++)
        {
            rig.Run(1);
            log.Collect();
            afterStep?.Invoke();
        }
    }

    // ------------------------------------------------------------------ 链上命中的伤害跟着种子序列走

    [Theory]
    [MemberData(nameof(JobsAndSeeds))]
    public void TheHitsOfTheGroundChainTakeTheSessionsSeedSequenceInOrder(int job, int seed)
    {
        RoomCombatSession s = _worlds.Session(job, Gun, seed, EightAt420);
        HeroStrikeInfo bullet = _worlds.AirTemplate(job, Gun).Flight.Strike;
        List<(int Damage, bool Critical)> expected = Expected(s, bullet, seed, 6);
        var log = new HitLog(s);

        RunGround(s, log, 110);

        Assert.True(log.Hits.Count >= 4, "前提:地面链至少四发命中");
        Assert.Equal(log.Hits.Count, s.Hits);
        Assert.Equal(expected.Take(log.Hits.Count).ToList(), log.Hits);                  // 第 k 次命中 = 会话种子序列的第 k 个数交给公式的结果
        Assert.Contains(log.Hits, h => h.Critical);                                      // 前提:世界对种子敏感(有暴击也有不暴击、数值在变)
        Assert.Contains(log.Hits, h => !h.Critical);
        Assert.True(log.Hits.Select(h => h.Damage).Distinct().Count() >= 4);
    }

    [Theory]
    [MemberData(nameof(JobsAndSeeds))]
    public void TheHitsOfTheAirSequenceTakeTheSessionsSeedSequenceInOrder(int job, int seed)
    {
        RoomCombatSession s = _worlds.Session(job, Gun, seed, FourAt360);
        HeroStrikeInfo bullet = _worlds.AirTemplate(job, Gun).Flight.Strike;
        List<(int Damage, bool Critical)> expected = Expected(s, bullet, seed, 4);
        var log = new HitLog(s);

        RunAir(s, log);

        Assert.True(log.Hits.Count >= 3, "前提:空中序列至少三发命中");
        Assert.Equal(log.Hits.Count, s.Hits);
        Assert.Equal(expected.Take(log.Hits.Count).ToList(), log.Hits);
        Assert.Contains(log.Hits, h => h.Critical);
        Assert.Contains(log.Hits, h => !h.Critical);
        Assert.True(log.Hits.Select(h => h.Damage).Distinct().Count() >= 3);
    }

    /// <summary>
    /// 装着持有物(列 A +100 个百分点)的链:前 <paramref name="ammo"/> 发各扣一发弹药、带着持有物;第 k 次命中的期望 = 同一份攻击信息、新怪物、会话种子序列的第 k 个数,
    /// 按"这颗子弹带不带持有物"(k &lt; ammo)折出的射击上下文交给公式(带上下文的重载,不是旧签名)。放行点扣弹的支路多抽或少抽一个数,序列就错位。
    /// </summary>
    private static List<(int Damage, bool Critical)> ExpectedWithHolding(RoomCombatSession s, HeroStrikeInfo bullet, int seed, int count, int ammo, bool jumpShot)
    {
        uint[] seeds = Seeds(seed, count);
        var expected = new List<(int Damage, bool Critical)>();
        for (int k = 0; k < count; k++)
        {
            var context = new GunnerShotContext(jumpShot, Gun, 0, k < ammo, true);
            int damage = s.RollFormulaDamage(bullet, s.Monsters[0], seeds[k], context, out bool critical);
            expected.Add((damage, critical));
        }
        return expected;
    }

    [Theory]
    [MemberData(nameof(JobsAndSeeds))]
    public void TheHitsOfBothChainsStillTakeTheSeedSequenceWhileAHoldingIsBeingConsumed(int job, int seed)
    {
        // 地面链:弹药 2,前两发带持有物(× 2),之后的不带
        RoomCombatSession ground = _worlds.Session(job, Gun, seed, EightAt420);
        ground.Buffs.LoadHolding(Holding(ammo: 2, columnA: 100));
        HeroStrikeInfo bullet = _worlds.AirTemplate(job, Gun).Flight.Strike;
        List<(int Damage, bool Critical)> expectedGround = ExpectedWithHolding(ground, bullet, seed, 6, 2, false);
        Assert.NotEqual(Expected(ground, bullet, seed, 6).Take(2).ToList(), expectedGround.Take(2).ToList());     // 前提:持有物的加成在数上看得出来
        var groundLog = new HitLog(ground);
        RunGround(ground, groundLog, 110);
        Assert.True(groundLog.Hits.Count >= 4, "前提:地面链至少四发命中");
        Assert.Equal(2, ground.HoldingShotsConsumed);                                   // 前提:放行点真的扣了弹(扣弹的支路走到了)
        Assert.Equal(expectedGround.Take(groundLog.Hits.Count).ToList(), groundLog.Hits);

        // 空中序列:弹药 1,第一发带持有物
        RoomCombatSession air = _worlds.Session(job, Gun, seed, FourAt360);
        air.Buffs.LoadHolding(Holding(ammo: 1, columnA: 100));
        List<(int Damage, bool Critical)> expectedAir = ExpectedWithHolding(air, bullet, seed, 4, 1, true);
        Assert.NotEqual(Expected(air, bullet, seed, 4).Take(1).ToList(), expectedAir.Take(1).ToList());
        var airLog = new HitLog(air);
        RunAir(air, airLog);
        Assert.True(airLog.Hits.Count >= 3, "前提:空中序列至少三发命中");
        Assert.Equal(1, air.HoldingShotsConsumed);
        Assert.Equal(expectedAir.Take(airLog.Hits.Count).ToList(), airLog.Hits);
    }

    // ------------------------------------------------------------------ 放行点不抽数,每次命中恰好抽一个

    public static IEnumerable<object[]> JobsAndHolding()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            foreach (bool withHolding in new[] { false, true })
            {
                yield return new object[] { job, withHolding };
            }
        }
    }

    [Theory]
    [MemberData(nameof(JobsAndHolding))]
    public void TheGroundChainDrawsExactlyOneNumberPerHitStepByStepAndNothingWhenReleasingShots(int job, bool withHolding)
    {
        RoomCombatSession s = _worlds.Session(job, Gun, 1, EightAt420);
        if (withHolding)
        {
            s.Buffs.LoadHolding(Holding(ammo: 2, columnA: 100));
        }
        CountingRandom counting = InstallCountingRandom(s, 1);
        var log = new HitLog(s);

        // 每一步之后:累计抽数 = 累计命中数(放行点多抽或少抽一个,在放出那一步、命中之前就对不上);别的方法一次也不调
        RunGround(s, log, 110, () =>
        {
            Assert.Equal(s.Hits, counting.Plain);
            Assert.Empty(counting.Others);
        });

        Assert.True(s.Hits >= 4, "前提:地面链至少四发命中");
        Assert.True(s.HeroShotsFired >= s.Hits);
        Assert.Equal(withHolding ? 2 : 0, s.HoldingShotsConsumed);                      // 前提:装着持有物时放行点真的扣了弹
    }

    [Theory]
    [MemberData(nameof(JobsAndHolding))]
    public void TheAirSequenceDrawsExactlyOneNumberPerHitStepByStepAndNothingWhenReleasingShots(int job, bool withHolding)
    {
        RoomCombatSession s = _worlds.Session(job, Gun, 1, FourAt360);
        if (withHolding)
        {
            s.Buffs.LoadHolding(Holding(ammo: 1, columnA: 100));
        }
        CountingRandom counting = InstallCountingRandom(s, 1);
        var log = new HitLog(s);

        RunAir(s, log, () =>
        {
            Assert.Equal(s.Hits, counting.Plain);
            Assert.Empty(counting.Others);
        });

        Assert.True(s.Hits >= 3, "前提:空中序列至少三发命中");
        Assert.True(s.HeroShotsFired >= s.Hits);
        Assert.Equal(withHolding ? 1 : 0, s.HoldingShotsConsumed);
    }

    [Theory]
    [MemberData(nameof(JobsAndHolding))]
    public void ShotsReleasedIntoAnEmptyRoomDrawNothing(int job, bool withHolding)
    {
        // 房间里没有怪物:放了一串子弹(耗弹、记出身、开火、飞行、到期)却一发没中,随机数一个也不该抽
        RoomCombatSession ground = _worlds.Session(job, Gun, 1);
        if (withHolding)
        {
            ground.Buffs.LoadHolding(Holding(ammo: 2, columnA: 100));
        }
        CountingRandom groundCounting = InstallCountingRandom(ground, 1);
        RunGround(ground, new HitLog(ground), 110);
        Assert.True(ground.HeroShotsFired >= 4, "前提:地面链放了一串子弹");
        Assert.Equal(withHolding ? 2 : 0, ground.HoldingShotsConsumed);
        Assert.Equal((0, 0), (ground.Hits, groundCounting.Plain));
        Assert.Empty(groundCounting.Others);

        RoomCombatSession air = _worlds.Session(job, Gun, 1);
        if (withHolding)
        {
            air.Buffs.LoadHolding(Holding(ammo: 1, columnA: 100));
        }
        CountingRandom airCounting = InstallCountingRandom(air, 1);
        RunAir(air, new HitLog(air));
        Assert.True(air.HeroShotsFired >= 3, "前提:空中序列放了一串子弹");
        Assert.Equal(withHolding ? 1 : 0, air.HoldingShotsConsumed);
        Assert.Equal((0, 0), (air.Hits, airCounting.Plain));
        Assert.Empty(airCounting.Others);
    }
}
