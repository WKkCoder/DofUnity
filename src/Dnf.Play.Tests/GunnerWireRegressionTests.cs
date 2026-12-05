using Dnf.Game;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W 回归:接线之后,没挂增益的枪手会话、没有攻击面板的占位伤害会话、没有档案与鬼剑士档案的会话,伤害数字与接线之前的路径一字不差。
/// 旧路径 = 不带上下文的 <c>RollFormulaDamage(info, monster, seed, out critical)</c>(含魔法攻击力加和,E-141),占位路径 = 没有攻击面板时的占位伤害;
/// 这里用"同样的子弹与挥击,在不同档案的会话里各打一遍,逐击比数字"来钉,暴击强制(<see cref="GunnerWireKit.Always"/>)与不暴击各一遍,物理与魔法各一遍
/// (挥击的伤害信息是竞技场自带的物理不暴击那份,所以挥击这一击在四个组合里都是 45)。
/// </summary>
public sealed class GunnerWireRegressionTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    public static IEnumerable<object[]> Strikes()
    {
        yield return new object[] { "物理", false, Never };
        yield return new object[] { "物理必暴击", false, Always };
        yield return new object[] { "魔法", true, Never };
        yield return new object[] { "魔法必暴击", true, Always };
    }

    /// <summary>三颗空中子弹(出身一概缺省)再加一次近战挥击,按先后返回每一击的伤害。</summary>
    private List<long> Sequence(int job, HeroStrikeInfo strike)
    {
        using var arena = Arena(job);
        HeroProjectileTemplate bullets = WithStrike(_worlds.AirTemplate(MaleJob, 0), strike);
        var list = new List<long>();
        for (int i = 0; i < 3; i++)
        {
            list.Add(Fire(arena, Bullet(bullets, default)));
        }
        long before = arena.Session.TotalDamage;
        arena.Run(600, 0);
        list.Add(arena.Session.TotalDamage - before);
        return list;
    }

    [Theory]
    [MemberData(nameof(Strikes))]
    public void WithoutAnyBuffAGunnerSessionDealsExactlyTheDamageOfTheOldPathForEveryHit(string label, bool magical, float critical)
    {
        HeroStrikeInfo strike = magical ? Magical(critical) : Physical(critical);
        List<long> oldPath = Sequence(JobCombatGate.None, strike);
        List<long> swordsman = Sequence(0, strike);
        List<long> male = Sequence(MaleJob, strike);
        List<long> female = Sequence(FemaleJob, strike);

        Assert.All(oldPath.Take(3), d => Assert.True(d > 1, label + ":前提:子弹的伤害是公式数(不是下限 1 点)"));
        Assert.Equal(oldPath, swordsman);                               // 鬼剑士档案与没有档案一样(旧路径)
        Assert.Equal(oldPath, male);                                    // 没挂增益的枪手:逐击相同(三颗子弹 + 一次挥击)
        Assert.Equal(oldPath, female);
        if (critical == Always)
        {
            // 前提:必暴击确实是 × 1.5(只看三颗子弹;挥击的伤害信息是竞技场自带的不暴击那份)——免得"必暴击"悄悄没生效、上面的相等变成空话
            Assert.Equal(Sequence(JobCombatGate.None, magical ? Magical() : Physical()).Take(3).Select(d => d * 3 / 2).ToList(), oldPath.Take(3).ToList());
        }
    }

    [Fact]
    public void ASessionWithoutAnAttackPanelKeepsThePlaceholderDamageEvenForAGunnerWithBuffsAndAHolding()
    {
        // 没有攻击面板与公式常量:Strike 里根本不进公式(带上下文的重载在这种会话里会抛异常),枪手会话照常走占位伤害
        List<long> Run(bool gunner)
        {
            using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, new[] { Physical(), Physical(), Physical() }, hp: 1000, frozen: true);
            RoomCombatSession s = arena.Session;
            GunnerHolding holding = Holding(ammo: 5, columnA: 100, columnB: 100);
            if (gunner)
            {
                s.UseJobProfile(JobCombatProfile.For(MaleJob));
                s.Buffs.LoadHolding(holding);
                AdditionalPercent(s.Buffs, TimedSkillA, 100);
            }
            Assert.False(s.UsesFormulaDamage);                          // 前提:这是占位伤害会话
            HeroProjectileTemplate bullets = WithStrike(_worlds.AirTemplate(MaleJob, 0), Physical());
            var list = new List<long>();
            for (int i = 0; i < 3; i++)
            {
                list.Add(Fire(arena, Bullet(bullets, new HeroShotOrigin(true, 0, 0, holding))));
            }
            long before = s.TotalDamage;
            arena.Run(600, 0);
            list.Add(s.TotalDamage - before);
            return list;
        }

        List<long> plain = Run(false);
        List<long> gunner = Run(true);

        Assert.All(plain, d => Assert.True(d >= 1, "前提:每一击都有伤害"));
        Assert.Equal(plain, gunner);                                    // 占位伤害:增益与持有物一个也不进,逐击相同
    }
}
