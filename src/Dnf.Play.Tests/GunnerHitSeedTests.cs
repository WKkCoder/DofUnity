using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerSeedKit;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W-F1(补修一):命中结算"每次命中恰抽一个种子"。M4W 的承诺之一是接线不增加、不打乱任何随机数抽取,没放过增益时随机数序列与接线之前逐位相同(台账 E-545 到 E-548、流程 §205)。
/// 指挥官独立验收的变异找到缺口 ST03:结算一击(<c>RoomCombatSession.Strike</c>)里 <c>unchecked((uint)_random.Next())</c> 这一抽被改成多抽一个、少抽一个、换个值,
/// M4W 原有的世界里伤害与种子无关(随机幅度的底与系数是 0、暴击压成不可能),所有测试照样全绿。
/// 这里用<b>种子敏感</b>的竞技场(<see cref="GunnerSeedKit.SeedArena"/>:非零的随机幅度、50% 暴击率,常数是虚构的):第 k 次命中的伤害与暴击标志必须等于
/// <c>RollFormulaDamage(同一份攻击信息, 同一个新怪物, 会话种子序列的第 k 个数)</c>。每一类命中都在同一个会话里连续打 6 下(近战挥击、空中子弹、地面子弹),
/// 再加一条把三类混着打的序列(种子序列不分来源,谁先命中谁先用);枪手档案(男、女)与非枪手(鬼剑士档案、没有档案)各一遍,两个会话种子各一遍。
/// 计数的随机数(<see cref="GunnerSeedKit.CountingRandom"/>)再直接数"每次命中恰好调用一次无参 Next()、别的方法一次也不调":
/// 换成 <c>Next(1, int.MaxValue)</c> 这类数值上几乎一样的写法,只有这一层看得出来。真射击链的放行点不抽数、链上的命中跟着种子序列走,在 <see cref="GunnerShotChainSeedTests"/>;
/// 被动对象在 <see cref="GunnerHeroObjectSeedTests"/>。
/// </summary>
public sealed class GunnerHitSeedTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    /// <summary>命中的来源:近战挥击、空中(跳射)子弹、地面链子弹、三类混着打。</summary>
    public enum Kind
    {
        Melee,
        AirBullet,
        GroundBullet,
        Mixed,
    }

    private static readonly Kind[] MixedPlan =
    {
        Kind.Melee, Kind.AirBullet, Kind.GroundBullet, Kind.GroundBullet, Kind.Melee, Kind.AirBullet, Kind.AirBullet, Kind.Melee,
    };

    private static Kind[] Plan(Kind kind) => kind == Kind.Mixed ? MixedPlan : Enumerable.Repeat(kind, 6).ToArray();

    /// <summary>四种会话(男枪手、女枪手、鬼剑士档案、没有档案)× 四种来源 × 两个会话种子(这两个种子的前八击里都有暴击也有不暴击,见 <see cref="AssertSeedSensitive"/>)。</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (int job in new[] { MaleJob, FemaleJob, 0, JobCombatGate.None })
        {
            foreach (Kind kind in Enum.GetValues<Kind>())
            {
                foreach (int seed in new[] { 1, 77 })
                {
                    yield return new object[] { job, kind, seed };
                }
            }
        }
    }

    /// <summary>子弹的配方:标准世界的空中子弹,伤害信息换成 50% 暴击的物理命中(夹具原来的子弹落在下限 1 点)。</summary>
    private HeroProjectileTemplate Bullets() => WithStrike(_worlds.AirTemplate(MaleJob, 0), SeedPhysical());

    private static void Hit(RoomCombatTests.Arena arena, HitLog log, Kind kind, HeroProjectileTemplate bullets)
    {
        switch (kind)
        {
            case Kind.Melee:
                Swing(arena, log);
                break;
            case Kind.AirBullet:
                Shoot(arena, log, AirBullet(bullets));
                break;
            case Kind.GroundBullet:
                Shoot(arena, log, GroundBullet(bullets));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "混合序列是按单个来源逐个展开的");
        }
    }

    /// <summary>前提:这条期望序列里伤害数值随种子变(不止一两个值)、暴击与不暴击都出现过——否则"实际 = 期望"可能是空的。</summary>
    private static void AssertSeedSensitive(List<(int Damage, bool Critical)> expected)
    {
        Assert.True(expected.Select(e => e.Damage).Distinct().Count() >= 4, "期望序列里不同的伤害数值太少:世界对种子不够敏感");
        Assert.Contains(expected, e => e.Critical);
        Assert.Contains(expected, e => !e.Critical);
    }

    // ------------------------------------------------------------------ 第 k 次命中 = 种子序列的第 k 个数

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryHitTakesTheNextNumberOfTheSessionsSeedSequenceWhateverItsSource(int job, Kind kind, int seed)
    {
        using var arena = SeedArena(job, seed);
        RoomCombatSession s = arena.Session;
        HeroProjectileTemplate bullets = Bullets();
        var log = new HitLog(s);
        Kind[] plan = Plan(kind);

        foreach (Kind k in plan)
        {
            Hit(arena, log, k, bullets);
        }

        List<(int Damage, bool Critical)> expected = Expected(s, SeedPhysical(), seed, plan.Length);
        Assert.Equal(plan.Length, s.Hits);                              // 前提:每一击恰好命中一次,没有多出来的命中混进来
        AssertSeedSensitive(expected);
        Assert.Equal(expected, log.Hits);                               // 第 k 次命中的伤害与暴击标志 = 会话种子序列的第 k 个数交给公式的结果
    }

    [Theory]
    [InlineData(1)]
    [InlineData(77)]
    public void TheWorldAndTheExpectedSequenceTellTheCommonWrongDrawsApart(int seed)
    {
        // 上面那条断言不是空的:下面几种"抽错了"的写法,在这个世界里算出来的序列与正确的序列处处对不上(变异测试另有记录)
        using var arena = SeedArena(MaleJob, seed);
        RoomCombatSession s = arena.Session;
        const int n = 6;
        uint[] draws = Seeds(seed, 2 * n + 2);
        List<(int Damage, bool Critical)> right = Expected(s, SeedPhysical(), seed, n);

        (int Damage, bool Critical) Roll(uint wrongSeed)
        {
            int damage = s.RollFormulaDamage(SeedPhysical(), s.Monsters[0], wrongSeed, out bool critical);
            return (damage, critical);
        }

        var shifted = Enumerable.Range(0, n).Select(k => Roll(draws[k + 1])).ToList();                   // 少抽了一个(整条序列错开一位)
        var extraDrawAfter = Enumerable.Range(0, n).Select(k => Roll(draws[2 * k])).ToList();            // 每次命中后多抽一个(第一击对、之后错)
        var constant = Enumerable.Range(0, n).Select(_ => Roll(1u)).ToList();                            // 种子写死成常数
        var xored = Enumerable.Range(0, n).Select(k => Roll(draws[2 * k] ^ draws[2 * k + 1])).ToList();  // 每次命中抽两个、异或
        var otherSession = Expected(s, SeedPhysical(), seed + 1, n);                                     // 换了会话种子

        foreach ((string name, List<(int Damage, bool Critical)> wrong) in new[]
        {
            ("少抽一个", shifted), ("每击后多抽一个", extraDrawAfter), ("种子写死", constant), ("每击抽两个异或", xored), ("别的会话种子", otherSession),
        })
        {
            int differing = Enumerable.Range(0, n).Count(k => wrong[k] != right[k]);
            Assert.True(differing >= n - 1, name + ":与正确序列只有 " + differing + " 处不同,这个世界分不开");
        }
    }

    // ------------------------------------------------------------------ 每次命中恰好调一次无参 Next()

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryFormulaHitCallsTheParameterlessNextExactlyOnceAndNothingElse(int job, Kind kind, int seed)
    {
        using var arena = SeedArena(job, seed);
        RoomCombatSession s = arena.Session;
        CountingRandom counting = InstallCountingRandom(s, seed);
        HeroProjectileTemplate bullets = Bullets();
        var log = new HitLog(s);
        Kind[] plan = Plan(kind);

        for (int k = 0; k < plan.Length; k++)
        {
            Hit(arena, log, plan[k], bullets);
            Assert.Equal(k + 1, counting.Plain);                        // 第 k + 1 次命中之后,无参 Next() 一共被调了 k + 1 次:每次命中恰好一次
            Assert.Empty(counting.Others);                              // 带范围的 Next、NextDouble、NextBytes 等别的方法一次也没调
        }

        Assert.Equal(Expected(s, SeedPhysical(), seed, plan.Length), log.Hits);        // 替身与同种子的 Random 逐位相同:换上它序列不变
    }

    [Theory]
    [InlineData(MaleJob)]
    [InlineData(0)]
    [InlineData(JobCombatGate.None)]
    public void ABulletThatNeverHitsAndAnIdleSessionDrawNothing(int job)
    {
        using var arena = SeedArena(job, 1);
        RoomCombatSession s = arena.Session;
        CountingRandom counting = InstallCountingRandom(s, 1);
        HeroProjectileTemplate bullets = Bullets();

        // 子弹放在怪物(340)身后、朝右飞远:飞行、到期消失都不命中,也就不该抽数;空转的会话同样
        Assert.True(s.AddHeroShot(Bullet(bullets, new HeroShotOrigin(true, 0, 0, null), 400)));
        for (int i = 0; i < 100; i++)
        {
            s.Update(10, 0, 0, false);
        }

        Assert.Equal((0, 0), (s.Hits, counting.Plain));
        Assert.Empty(counting.Others);
        Assert.Empty(s.HeroShots);                                      // 前提:子弹确实飞完了(寿命到了),不是还在飞
    }
}
