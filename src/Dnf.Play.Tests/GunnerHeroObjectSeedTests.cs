using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerSeedKit;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W-F1(补修一):主角技能放出的被动对象的命中,同样每次恰抽一个种子(结算一击是子弹、近战、被动对象共用的,见 <see cref="GunnerHitSeedTests"/>)。
/// 世界:种子敏感的竞技场(<see cref="GunnerSeedKit.SeedArena"/>:魔法随机幅度非零)+ 合成的波系技能(同 <see cref="GunnerHeroObjectWiringTests"/> 的配方:按键 A 施法,第 3 帧放一个对象,
/// 2 级伤害 333% + 12,魔法命中)。技能冷却 2500 毫秒,所以每次施法之间隔够长,同一个会话里连放四次、对象各打一下:第 k 次命中 = 会话种子序列的第 k 个数交给公式的结果。
/// 枪手档案(男、女)与非枪手(鬼剑士档案、没有档案)各一遍;计数的随机数再数每次命中恰好一次无参 Next()。
/// </summary>
public sealed class GunnerHeroObjectSeedTests
{
    private static SkillRecipes Recipes()
    {
        return new SkillRecipes(new[]
        {
            new SkillRecipe(AvatarFixture.WaveSkill,
                new[] { new SkillStageSpec(motionIndex: 4, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: 0, effectFrame: 1, castHoldFrames: 3) },
                slideSpeedIndex: 1, slideAccelIndex: 2, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: 1, slideFollowsHeldDirection: false,
                objects: new[] { new SkillObjectSpec(AvatarFixture.WaveObjectId, 0, 3, damageRateColumn: 2, damageFixedColumn: 0, forwardX: 0, offsetY: 0) }),
        });
    }

    private static HeroSkills Factory(GameData data)
    {
        CharacterDef chr = data.GetCharacter(0);
        var book = new SkillBook(SkillCatalog.Load(data, 0));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.WaveSkill, 2));
        book.Restore(levels, new[] { new KeyValuePair<int, int>(0, AvatarFixture.WaveSkill) }, 0, 0);   // 波系技能放在第 1 格(键 A)
        return HeroSkills.Create(data, chr, 0, book, Recipes());
    }

    private static RoomCombatTests.Arena ObjectArena(int job, int seed)
    {
        var arena = SeedArena(job, seed, chr: AvatarFixture.ActionChrPath, skillsFactory: Factory);      // 怪物在 (340, 100):对象放在主角脚下(300, 100),攻击框 x 从 320 到 440
        arena.Session.AttachActs(new ActLibrary(arena.Assets, new GameData(new PvfScriptSource(arena.Assets.Pvf))));
        return arena;
    }

    private const int Casts = 4;

    /// <summary>
    /// 连放四次技能(每次按下 A 键后走 2600 毫秒,过了 2500 毫秒的冷却),每步收一次命中记录;返回第一个对象的攻击信息(四次放的是同一个技能同一级,信息相同);
    /// <paramref name="afterStep"/> 在每一步之后调用。
    /// </summary>
    private static HeroStrikeInfo CastFourTimes(RoomCombatSession s, HitLog log, Action afterStep = null)
    {
        HeroStrikeInfo info = default;
        int spawned = 0;
        for (int cast = 0; cast < Casts; cast++)
        {
            for (int t = 0; t < 2600; t += 10)
            {
                s.Update(10, 0, 0, false, false, t == 0 ? SkillKeys.A : SkillKeys.None);
                log.Collect();
                if (s.HeroObjectsSpawned > spawned)
                {
                    spawned = s.HeroObjectsSpawned;
                    info = s.HeroObjects[s.HeroObjects.Count - 1].Strike;
                }
                afterStep?.Invoke();
            }
        }
        return info;
    }

    public static IEnumerable<object[]> Cases()
    {
        foreach (int job in new[] { MaleJob, FemaleJob, 0, JobCombatGate.None })
        {
            foreach (int seed in new[] { 1, 77 })
            {
                yield return new object[] { job, seed };
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryObjectHitTakesTheNextNumberOfTheSessionsSeedSequence(int job, int seed)
    {
        using var arena = ObjectArena(job, seed);
        RoomCombatSession s = arena.Session;
        var log = new HitLog(s);

        HeroStrikeInfo info = CastFourTimes(s, log);

        List<(int Damage, bool Critical)> expected = Expected(s, info, seed, Casts);
        Assert.Equal((Casts, Casts, Casts), (s.HeroObjectsSpawned, s.HeroObjectHits, s.Hits));      // 前提:放了四个对象、各打中一次、没有别的命中混进来
        Assert.True(expected.Select(e => e.Damage).Distinct().Count() >= 3, "前提:世界对种子敏感(四次命中里至少三个不同的伤害数值)");
        Assert.Equal(expected, log.Hits);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryObjectHitCallsTheParameterlessNextExactlyOnceAndNothingElse(int job, int seed)
    {
        using var arena = ObjectArena(job, seed);
        RoomCombatSession s = arena.Session;
        CountingRandom counting = InstallCountingRandom(s, seed);
        var log = new HitLog(s);

        CastFourTimes(s, log, () =>
        {
            Assert.Equal(s.Hits, counting.Plain);                       // 每一步之后:累计抽数 = 累计命中数(放对象、飞行、到期都不抽)
            Assert.Empty(counting.Others);
        });

        Assert.Equal(Casts, s.Hits);
        Assert.Equal(Casts, counting.Plain);
    }
}
