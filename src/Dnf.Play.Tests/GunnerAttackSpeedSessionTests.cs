using Dnf.Game;
using Dnf.Game.Act;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M3a(A):联网枪手(档案是枪手、装了子弹数据)的会话把主角的攻击动画倍率落实成攻速属性 S / 1000
/// (S = max(1, (int)((float)底数 × (1.0 + 装备合计 + 附加物))),公式本身见 <see cref="AttackSpeedStat"/> 的测试);
/// 别的会话(鬼剑士档案、没有档案的默认路径、没有子弹数据)的倍率与以前一字不差。
/// 数据全是合成的:角色脚本底数 733(随手写的数)、快枪装备脚本 +120‰(<see cref="GunShots.QuickAttackSpeed"/>)、附加物 +50 点;
/// 期望值手算(float32):733 → 733;733 × 1.12 = 820.96 → 820;733 × 1.17 = 857.61 → 857(装备与附加物相加,不是相乘的 862);733 × 1.05 = 769.65 → 769。
/// </summary>
public class GunnerAttackSpeedSessionTests
{
    private const int Base = 733;

    private static GunnerLookWorld World(int job = 2) => new GunnerLookWorld(GunShotSpec.WithAttackSpeed(Base), job);

    private static RoomCombatSession Session(GunnerLookWorld w, bool wearQuickGun, bool heroVitals = false)
    {
        HeroProgress hero = wearQuickGun ? w.NewHeroWearing(w.Fx.ShotGunQuick) : w.NewHero();
        return w.CreateSession(hero, heroVitals);
    }

    private static void Idle(RoomCombatSession s, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
    }

    private static StatChange Flat(int points) => new StatChange(StatChangeTypes.AttackSpeed, false, points);

    // ------------------------------------------------------------------ 底数、装备、附加物

    [Fact]
    public void AGunnerSessionTakesTheCharacterBaseAsItsAttackAnimationRate()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false);

        Idle(s, 1);

        Assert.Equal(Base, s.HeroAttackSpeed);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void WearingAGunWithAttackSpeedAddsItsThousandthsToTheFactor()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: true);

        Idle(s, 1);

        Assert.Equal(820, s.HeroAttackSpeed);                           // 733 × (1 + 0.12) = 820.96,截断
        Assert.Equal(0.82, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void ChangingTheEquipmentMidSessionRecomputesOnTheNextStep()
    {
        using GunnerLookWorld w = World();
        HeroProgress hero = w.NewHero();
        RoomCombatSession s = w.CreateSession(hero, false);
        Idle(s, 2);
        Assert.Equal(Base, s.HeroAttackSpeed);

        hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGunQuick));
        Idle(s, 1);

        Assert.Equal(820, s.HeroAttackSpeed);
        Assert.Equal(0.82, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void AnAppendageAndTheEquipmentFoldIntoOneFactorAndTheAppendageExpiresBackToTheEquipmentValue()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: true, heroVitals: true);
        Idle(s, 1);
        Assert.Equal(820, s.HeroAttackSpeed);

        s.AddHeroStatAppendage(Flat(50), 100, null);                   // +50 点 = +0.05

        Assert.Equal(857, s.HeroAttackSpeed);                           // 相加:733 × 1.17 = 857.61(相乘会是 733 × 1.12 × 1.05 = 862)
        Assert.Equal(0.857, s.Hero.AttackAnimationRate, 12);

        Idle(s, 12);                                                   // 100 毫秒到了:附加物消失

        Assert.Equal(820, s.HeroAttackSpeed);
        Assert.Equal(0.82, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void AnAppendageAloneAddsToTheBaseNotMultipliesIt()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false, heroVitals: true);
        s.AddHeroStatAppendage(Flat(50), 0, null);                     // 没有时限

        Idle(s, 1);

        Assert.Equal(769, s.HeroAttackSpeed);                           // 733 × 1.05 = 769.65,截断(四舍五入会是 770)
        Assert.Equal(0.769, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void ARemovedAppendageGoesBackToTheBase()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false, heroVitals: true);
        s.AddHeroStatAppendage(Flat(50), 0, null);
        Idle(s, 1);
        Assert.Equal(769, s.HeroAttackSpeed);

        s.RemoveHeroStatAppendage(Flat(50), null);

        Assert.Equal(Base, s.HeroAttackSpeed);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void AnAppendageTooSmallToChangeTheTruncatedValueLeavesTheRateAlone()
    {
        // 枪手不走"附加物倍率相乘"的老路:+1 点(+0.001)按老路会把倍率乘成 1.001(0.733 → 0.733733),
        // 但 S 是 733 × 1.001 = 733.733 截断后仍是 733,没变就不碰主角的倍率
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false, heroVitals: true);
        Idle(s, 1);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);

        s.AddHeroStatAppendage(Flat(1), 0, null);
        Idle(s, 2);

        Assert.Equal(Base, s.HeroAttackSpeed);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void TheRateIsOnlyWrittenWhenTheValueChangedNotOnEveryStep()
    {
        // S 没变的步里不碰主角的倍率:外面(别的规则)把它改成 0.5,后面几步它还是 0.5
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false);
        Idle(s, 1);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);

        s.Hero.AttackAnimationRate = 0.5;
        Idle(s, 3);

        Assert.Equal(0.5, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void InstallingTheBulletDataAgainReadsTheCharacterBaseAgainAndRecomputes()
    {
        // 同一个会话再装一份子弹数据(角色脚本的底数换成 517):缓存的 S 作废,下一次问就按新底数重算(装备与附加物都没变,版本号也没变)
        using GunnerLookWorld w = World();
        using var other = new GunnerLookWorld(GunShotSpec.WithAttackSpeed(517), 2);
        RoomCombatSession s = Session(w, wearQuickGun: false);
        Idle(s, 2);
        Assert.Equal(Base, s.HeroAttackSpeed);

        s.UseHeroShots(new GameData(new PvfScriptSource(other.Assets.Pvf)));          // 与宿主造会话时同一种读法:按那个世界的 PVF 现读角色脚本

        Assert.Equal(517, s.HeroAttackSpeed);
        Idle(s, 1);
        Assert.Equal(0.517, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void TheRateIsNotSwappedWhileTheHeroIsAttackingAndLandsWhenTheAttackEnds()
    {
        using GunnerLookWorld w = World();
        RoomCombatSession s = Session(w, wearQuickGun: false, heroVitals: true);
        Idle(s, 1);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);

        s.Update(10, 0, 0, true, false);                               // 出招(没穿枪:占位近战,G-1)
        Assert.True(s.Hero.IsAttacking);
        s.AddHeroStatAppendage(Flat(50), 0, null);

        Assert.True(s.Hero.IsAttacking);
        Assert.Equal(0.733, s.Hero.AttackAnimationRate, 12);            // 出招中不换(动画进行到一半换倍率会让帧号跳)
        Assert.Equal(769, s.HeroAttackSpeed);                           // 属性值本身已经是新的

        for (int i = 0; i < 400 && s.Hero.IsAttacking; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
        Assert.False(s.Hero.IsAttacking);
        Idle(s, 1);

        Assert.Equal(0.769, s.Hero.AttackAnimationRate, 12);
    }

    // ------------------------------------------------------------------ 读不出底数、别的会话

    [Fact]
    public void ACharacterScriptWithoutAnAttackSpeedTagFallsBackToTheResetDefault()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);     // 角色脚本里没有 [attack speed]
        RoomCombatSession s = w.CreateSession(w.NewHero(), false);

        Idle(s, 1);

        Assert.Equal(AttackSpeedStat.DefaultBase, s.HeroAttackSpeed);
        Assert.Equal(1.0, s.Hero.AttackAnimationRate, 12);
    }

    [Fact]
    public void ASwordsmanProfileSessionKeepsTheOldRateEvenWithTheTagAndAnAppendage()
    {
        using var with = new GunnerLookWorld(GunShotSpec.WithAttackSpeed(Base), 0);
        using var without = new GunnerLookWorld(GunShotSpec.Standard, 0);
        RoomCombatSession a = with.CreateSession(with.NewHero(productionFilter: false), true);
        RoomCombatSession b = without.CreateSession(without.NewHero(productionFilter: false), true);

        Assert.Equal(0, a.HeroAttackSpeed);                             // 档案不是枪手:S 不管这个会话
        Idle(a, 1);
        Idle(b, 1);
        Assert.Equal(1.0, a.Hero.AttackAnimationRate, 12);
        Assert.Equal(b.Hero.AttackAnimationRate, a.Hero.AttackAnimationRate);

        a.AddHeroStatAppendage(Flat(50), 0, null);                     // 旧路径:附加物倍率相乘,与有没有 [attack speed] 底数无关
        b.AddHeroStatAppendage(Flat(50), 0, null);
        Idle(a, 1);
        Idle(b, 1);
        Assert.Equal(b.Hero.AttackAnimationRate, a.Hero.AttackAnimationRate);
        Assert.NotEqual(1.0, a.Hero.AttackAnimationRate);
        Assert.Equal(1.05, a.Hero.AttackAnimationRate, 6);
    }

    [Fact]
    public void ASessionWithoutAJobProfileKeepsTheOldRate()
    {
        using var w = new GunnerLookWorld(2, alsoSwordman: true);
        RoomCombatSession s = w.CreateDefaultSession(w.NewHero(productionFilter: false), true);

        Idle(s, 1);

        Assert.Equal(0, s.HeroAttackSpeed);
        Assert.Equal(1.0, s.Hero.AttackAnimationRate, 12);
    }
}
