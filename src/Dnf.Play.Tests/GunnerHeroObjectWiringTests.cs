using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W:主角技能放出的被动对象的命中(枪手会话里也走带上下文的公式伤害)。规则:被动对象用缺省出身——不是跳射、技能号 0、不吃持有物;
/// 无条件的限时增益照吃【推】,只限跳射的不吃,只限左轮系的在没有枪时不吃(枪种取穿着的枪,没穿枪就是未知);非枪手会话(没有档案、鬼剑士档案)一字不差走旧路径。
/// 世界:竞技场 + 合成的技能(见 <see cref="HeroObjectTests"/> 的波系配方:按键 A 施法,第 3 帧放一个对象,2 级伤害 333% + 12),主角面板同 <see cref="GunnerHitWiringTests"/>;
/// 夹具技能的对象是<b>魔法</b>类命中(基线 24;见下面的前提断言),所以用魔法侧的增益(附加魔法攻击力百分点、持有物列 A 取魔法一侧)才看得出,物理侧的增益碰不到它;
/// 对象的伤害底数是技能公式的数,断言只比"有增益 / 无增益"的比例(+100 个百分点 → 乘 2,向零取整:落在 [2 × 基线, 2 × 基线 + 1])。
/// </summary>
public sealed class GunnerHeroObjectWiringTests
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

    private static RoomCombatTests.Arena ObjectArena(int job)
    {
        var arena = Arena(job, chr: AvatarFixture.ActionChrPath, skillsFactory: Factory);      // 怪物在 (340, 100):对象放在主角脚下(300, 100),攻击框 x 从 320 到 440
        arena.Session.AttachActs(new ActLibrary(arena.Assets, new GameData(new PvfScriptSource(arena.Assets.Pvf))));
        return arena;
    }

    /// <summary>按下 A 键、走 400 毫秒(对象 250 毫秒起放出、之后一两步命中),返回对象这一击的伤害;并确认只命中了这一次。</summary>
    private static long CastAndHit(RoomCombatTests.Arena arena)
    {
        RoomCombatSession s = arena.Session;
        for (int t = 0; t < 400; t += 10)
        {
            s.Update(10, 0, 0, false, false, t == 0 ? SkillKeys.A : SkillKeys.None);
        }
        Assert.Equal((1, 1, 1), (s.HeroObjectHits, s.Hits, s.HeroObjectsSpawned));         // 前提:放了一个对象、打中一次、没有别的命中混进来(身体动画不命中)
        return s.TotalDamage;
    }

    /// <summary>挂一个"附加魔法攻击力 +<paramref name="percent"/>%"的限时增益(夹具技能的对象是魔法命中)。</summary>
    private static HeroBuff MagicalPercent(HeroBuffs buffs, int skillId, double percent, BuffCondition condition = BuffCondition.None, int[] whitelist = null)
    {
        return Timed(buffs, skillId, BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, condition, percent, whitelist);
    }

    /// <summary>列 A 取魔法一侧的虚构持有物(夹具技能的对象是魔法命中,物理一侧的列 A 碰不到它)。</summary>
    private static GunnerHolding MagicalHolding(int ammo, int columnA, int columnB)
    {
        return Holding(ammo, columnA, columnB, spec: Spec(kindA: AdditionalPercentKind.Magical));
    }

    private static void AssertAmplifiedByTwo(long baseline, long actual)
    {
        Assert.InRange(actual, 2 * baseline, 2 * baseline + 1);                             // +100 个百分点 = × 2,向零取整
    }

    [Fact]
    public void AnObjectHitInAGunnerSessionTakesUnconditionalTimedBuffsButNeitherJumpOnlyOnesNorTheHoldingNorARevolverOnlyOneWithoutAGun()
    {
        long baseline;
        using (var plain = ObjectArena(MaleJob))
        {
            baseline = CastAndHit(plain);
        }
        Assert.Equal(24, baseline);                                                         // 前提:对象的魔法技能伤害的底数(竞技场的主角面板 + 技能公式 333% + 12),倍率才看得出

        using (var unconditional = ObjectArena(MaleJob))
        {
            MagicalPercent(unconditional.Session.Buffs, TimedSkillA, 100);
            AssertAmplifiedByTwo(baseline, CastAndHit(unconditional));                      // 无条件:被动对象也吃
        }
        using (var jumpOnly = ObjectArena(MaleJob))
        {
            MagicalPercent(jumpOnly.Session.Buffs, TimedSkillA, 100, BuffCondition.JumpShotOnly);
            Assert.Equal(baseline, CastAndHit(jumpOnly));                                   // 被动对象不是跳射
        }
        using (var revolverOnly = ObjectArena(MaleJob))
        {
            MagicalPercent(revolverOnly.Session.Buffs, TimedSkillA, 100, BuffCondition.RevolverOnly);
            Assert.Equal(baseline, CastAndHit(revolverOnly));                               // 没有穿枪:枪种未知,左轮限定不吃
        }
        using (var whitelisted = ObjectArena(MaleJob))
        {
            MagicalPercent(whitelisted.Session.Buffs, TimedSkillA, 100, BuffCondition.SkillWhitelist, new[] { AvatarFixture.WaveSkill });
            Assert.Equal(baseline, CastAndHit(whitelisted));                                // 被动对象用技能号 0(不替放它的技能认账):白名单即使写了这个技能也不吃
        }
        using (var holding = ObjectArena(MaleJob))
        {
            GunnerHolding h = MagicalHolding(5, 100, 100);
            holding.Session.Buffs.LoadHolding(h);
            Assert.Equal(baseline, CastAndHit(holding));                                    // 被动对象不吃持有物,也不扣弹、不记参与
            Assert.Equal((0, 0, 5), (holding.Session.HoldingShotHits, holding.Session.HoldingShotsConsumed, h.Ammo));
        }
    }

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(0)]
    public void AnObjectHitInASessionThatIsNotAGunnerSessionNeverTakesTheNewBuffInputs(int job)
    {
        long baseline;
        using (var plain = ObjectArena(job))
        {
            baseline = CastAndHit(plain);
        }
        using (var buffed = ObjectArena(job))
        {
            MagicalPercent(buffed.Session.Buffs, TimedSkillA, 100);
            buffed.Session.Buffs.LoadHolding(MagicalHolding(5, 100, 100));

            Assert.Equal(baseline, CastAndHit(buffed));                                     // 没有档案 / 鬼剑士档案:旧签名只认魔法攻击力加和,这些一个也不进
        }
    }

    [Fact]
    public void TheMagicalAttackBuffOfE141ReachesAnObjectHitInEveryKindOfSessionIdentically()
    {
        // 魔法攻击力加和(E-141)在旧路径本来就进伤害:对象命中在三种会话里都被抬高,而且抬得一样(枪手路径折回同一个数)
        long[] raised = new long[3];
        long[] flat = new long[3];
        int[] jobs = { JobCombatGate.None, 0, MaleJob };
        for (int i = 0; i < jobs.Length; i++)
        {
            using (var plain = ObjectArena(jobs[i]))
            {
                flat[i] = CastAndHit(plain);
            }
            using (var buffed = ObjectArena(jobs[i]))
            {
                buffed.Session.Buffs.Apply(TimedSkillA, BuffStat.MagicalAttack, 40, 600000);
                raised[i] = CastAndHit(buffed);
            }
        }

        Assert.True(raised[0] > flat[0], "前提:魔法攻击力加和确实抬高了对象命中(否则下面的相等是空的)");
        Assert.Equal(flat[0], flat[1]);                                 // 三种会话的基线相同(同一套面板与技能)
        Assert.Equal(flat[0], flat[2]);
        Assert.Equal(raised[0], raised[1]);
        Assert.Equal(raised[0], raised[2]);
    }
}
