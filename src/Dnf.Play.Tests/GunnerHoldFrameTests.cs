using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1 第 1 步:"定住帧放行策略"接进主角(<see cref="TownHero.HoldFramePolicy"/>)之后,枪手形态的两段近身普攻
/// (最后一帧延时 10000 毫秒、攻击框就在这一帧的基础动画里)的时长、命中与击倒。数据全是 <see cref="GunnerShapedFixture"/> 的合成数据,期望值是手算的字面数:
/// 第 0 段 100 + 100 + 放行值 = 350 毫秒(不带策略 10200),第 1 段 100 + 200 + 50 × 4 + 放行值 = 650 毫秒(不带策略 10500)。
/// </summary>
public class GunnerHoldFrameTests
{
    /// <summary>每 <paramref name="stepMs"/> 毫秒一步推进主角 <paramref name="ms"/> 毫秒(不按键)。</summary>
    private static void Advance(TownHero hero, int ms, int stepMs = 10)
    {
        for (int t = 0; t < ms; t += stepMs)
        {
            hero.Update(Math.Min(stepMs, ms - t), 0, 0);
        }
    }

    private static int MsUntilSwingEnds(TownHero hero, int limitMs)
    {
        hero.Update(10, 0, 0, true);
        int elapsed = 10;
        while (hero.IsAttacking && elapsed < limitMs)
        {
            hero.Update(10, 0, 0);
            elapsed += 10;
        }
        return elapsed;
    }

    // ------------------------------------------------------------------ 一击的时长

    [Fact]
    public void ByDefaultThereIsNoPolicyAndTheOldTenSecondLockRemains()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero();
        Assert.Null(hero.HoldFramePolicy);
        Assert.Equal(2, hero.AttackCount);
        Assert.Equal(new double[] { 10200, 10500, 0 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1), hero.AttackDurationMs(2) });

        hero.Update(10, 0, 0, true);
        Advance(hero, 10180);                       // 共 10190 毫秒:还在挥,停在最后一帧
        Assert.True(hero.IsAttacking);
        Assert.Equal(2, hero.CurrentFrame);
        Advance(hero, 10);                          // 10200 毫秒:挥完
        Assert.False(hero.IsAttacking);
        Assert.Equal(HeroMotion.Rest, hero.Motion);
    }

    [Fact]
    public void WithThePolicyOneSwingIsTheFirstFramesPlusTheReleaseValue()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Same(HoldFramePolicy.Placeholder, hero.HoldFramePolicy);
        Assert.Equal(new double[] { 350, 650, 0 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1), hero.AttackDurationMs(2) });

        hero.Update(10, 0, 0, true);
        Advance(hero, 180);                         // 190 毫秒:第 1 帧
        Assert.Equal(1, hero.CurrentFrame);
        Advance(hero, 10);                          // 200 毫秒:进入原来定住 10 秒的最后一帧
        Assert.Equal(2, hero.CurrentFrame);
        Advance(hero, 140);                         // 340 毫秒:仍在这一帧
        Assert.True(hero.IsAttacking);
        Assert.Equal(2, hero.CurrentFrame);
        Advance(hero, 10);                          // 350 毫秒:挥完,回到站立
        Assert.False(hero.IsAttacking);
        Assert.Equal(HeroMotion.Rest, hero.Motion);
    }

    [Fact]
    public void ADifferentReleaseValueMovesOnlyTheLastFrame()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero(policy: new HoldFramePolicy(TownHero.HoldDelayMs, 400));
        Assert.Equal(new double[] { 600, 900 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
        Assert.Equal(600, MsUntilSwingEnds(hero, 2000));           // 起手那一步的 10 毫秒也计入
    }

    [Fact]
    public void TheSecondStageChainsAfterTheFirstAndLastsFramesPlusReleaseToo()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        hero.Update(10, 0, 0, true);
        hero.Update(90, 0, 0, true);                // 100 毫秒再按一次:排队
        Assert.Equal(0, hero.AttackStage);
        Advance(hero, 250);                         // 350 毫秒:第 0 段放完,接第 1 段
        Assert.Equal(1, hero.AttackStage);
        Assert.True(hero.IsAttacking);
        Assert.Equal("attack2.ani", hero.AttackMotionFile);
        Assert.Equal(0, hero.CurrentFrame);

        Advance(hero, 490);                         // 第 1 段的 490 毫秒:第 5 帧(450 到 500)
        Assert.Equal(5, hero.CurrentFrame);
        Advance(hero, 10);                          // 500 毫秒:进入最后一帧(原来定住 10 秒)
        Assert.Equal(6, hero.CurrentFrame);
        Advance(hero, 140);                         // 640 毫秒:仍在挥
        Assert.True(hero.IsAttacking);
        Advance(hero, 10);                          // 650 毫秒:第 1 段放完,没有第 2 段,回站立
        Assert.False(hero.IsAttacking);
    }

    [Fact]
    public void ReleasingOrSwappingThePolicyRebuildsTheTimelinesAtOnce()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero();
        Assert.Equal(10200, hero.AttackDurationMs(0));
        hero.HoldFramePolicy = HoldFramePolicy.Placeholder;
        Assert.Equal(350, hero.AttackDurationMs(0));
        hero.HoldFramePolicy = HoldFramePolicy.Placeholder;                      // 同一个策略再设一次:什么也不变
        Assert.Equal(350, hero.AttackDurationMs(0));
        hero.HoldFramePolicy = new HoldFramePolicy(TownHero.HoldDelayMs, 150);   // 值相同的另一个对象:照样是 350
        Assert.Equal(new double[] { 350, 650 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
        hero.HoldFramePolicy = new HoldFramePolicy(TownHero.HoldDelayMs, 1000);
        Assert.Equal(new double[] { 1200, 1500 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
        hero.HoldFramePolicy = null;                                             // 换回 null:与没设过的一样
        Assert.Equal(new double[] { 10200, 10500 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
        Assert.Null(hero.HoldFramePolicy);
    }

    [Fact]
    public void AThresholdAboveTheHoldFramesLeavesTheTimelinesAlone()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero(policy: new HoldFramePolicy(10001, 150));      // 最后一帧 10000 不到阈值:不算定住帧
        Assert.Equal(new double[] { 10200, 10500 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
    }

    [Fact]
    public void DashAttackAndJumpAttackFollowThePolicyWhenTheyCarryAHoldFrame()
    {
        // 这一份数据把冲刺攻击与空中攻击的最后一帧也写成 10000:冲刺攻击 100 + 100 + 10000,空中攻击一帧 10000
        using var fx = new GunnerShapedFixture(holdTails: true);
        TownHero plain = fx.CreateHero();
        Assert.Equal(10200, plain.DashAttackDurationMs);
        Assert.Equal(10000, plain.JumpAttackDurationMs);
        TownHero held = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Equal(350, held.DashAttackDurationMs);
        Assert.Equal(150, held.JumpAttackDurationMs);
        held.HoldFramePolicy = null;
        Assert.Equal(10200, held.DashAttackDurationMs);
        Assert.Equal(10000, held.JumpAttackDurationMs);
    }

    [Fact]
    public void WithoutHoldFramesTheDashAndJumpAttackAreTheSameWithAndWithoutPolicy()
    {
        using var fx = new GunnerShapedFixture();
        TownHero plain = fx.CreateHero();
        TownHero held = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Equal(300, plain.DashAttackDurationMs);
        Assert.Equal(100, plain.JumpAttackDurationMs);
        Assert.Equal(plain.DashAttackDurationMs, held.DashAttackDurationMs);
        Assert.Equal(plain.JumpAttackDurationMs, held.JumpAttackDurationMs);
    }

    // ------------------------------------------------------------------ 先设了策略、后(重新)载入动作:新载入的时间轴也按策略算

    [Fact]
    public void ReloadingTheAttackMotionsAfterThePolicyWasSetKeepsThePolicyOnTheNewTimelines()
    {
        using var fx = new GunnerShapedFixture();
        TownHero hero = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Equal(new double[] { 350, 650 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });

        hero.LoadAttackMotions(fx.Assets, fx.ChrPath);                              // 普攻动作重新读一遍:时间轴是新造的

        Assert.Equal(2, hero.AttackCount);
        Assert.Equal(new double[] { 350, 650 }, new[] { hero.AttackDurationMs(0), hero.AttackDurationMs(1) });
        Assert.Same(HoldFramePolicy.Placeholder, hero.HoldFramePolicy);
    }

    [Fact]
    public void ReloadingTheDashMotionsAfterThePolicyWasSetKeepsThePolicyOnTheNewDashAttack()
    {
        using var fx = new GunnerShapedFixture(holdTails: true);
        TownHero hero = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Equal(350, hero.DashAttackDurationMs);

        hero.LoadDashMotions(fx.Assets, fx.ChrPath);

        Assert.True(hero.CanDashAttack);
        Assert.Equal(350, hero.DashAttackDurationMs);                               // 不带策略是 10200
    }

    [Fact]
    public void ReloadingTheJumpMotionsAfterThePolicyWasSetKeepsThePolicyOnTheNewJumpAttack()
    {
        using var fx = new GunnerShapedFixture(holdTails: true);
        TownHero hero = fx.CreateHero(policy: HoldFramePolicy.Placeholder);
        Assert.Equal(150, hero.JumpAttackDurationMs);

        hero.LoadJumpMotions(fx.Assets, fx.ChrPath);

        Assert.True(hero.CanJumpAttack);
        Assert.Equal(150, hero.JumpAttackDurationMs);                               // 不带策略是 10000
    }

    // ------------------------------------------------------------------ 受击、倒地、跳跃不跟策略走

    private static List<string> Trace(TownHero hero)
    {
        var log = new List<string>();
        void Snap(string label)
        {
            log.Add($"{label}|{hero.Motion}|{hero.X:F2}|{hero.Y:F2}|{hero.Z:F2}|{hero.CurrentFrame}|{hero.FacingLeft}");
        }

        // 走、跳(不攻击)、落地
        for (int i = 0; i < 20; i++)
        {
            hero.Update(10, 1, 0);
            Snap("walk" + i);
        }
        hero.Update(10, 1, 0, false, true);
        for (int i = 0; i < 120; i++)
        {
            hero.Update(10, 1, 0);
            Snap("jump" + i);
        }
        Advance(hero, 600);
        // 受击:硬直 300 毫秒、被推 40 像素
        Assert.True(hero.BeginHurt(300, 40, 200, true));
        for (int i = 0; i < 60; i++)
        {
            hero.Update(10, 0, 0);
            Snap("hurt" + i);
        }
        // 倒地:停留帧靠逻辑放行
        Assert.True(hero.BeginDown());
        for (int i = 0; i < 400; i++)
        {
            hero.Update(10, 0, 0);
            Snap("down" + i);
        }
        return log;
    }

    [Fact]
    public void HurtDownAndJumpPhasesAreIdenticalWithAndWithoutThePolicy()
    {
        using var fx = new GunnerShapedFixture();
        List<string> plain = Trace(fx.CreateHero(x: 100));
        List<string> held = Trace(fx.CreateHero(x: 100, policy: HoldFramePolicy.Placeholder));
        Assert.Equal(plain.Count, held.Count);
        Assert.Equal(plain, held);
        Assert.True(plain.Count > 500);
        // 这条轨迹确实走过跳跃、受击与倒地(不是空转)
        Assert.Contains(plain, l => l.Contains("|Jump|"));
        Assert.Contains(plain, l => l.Contains("|Hurt|"));
        Assert.Contains(plain, l => l.Contains("|Down|"));
    }

    // ------------------------------------------------------------------ 基础外观没有武器

    [Fact]
    public void TheBaseAppearanceCarriesNoWeapon()
    {
        using var fx = new GunnerShapedFixture();
        AvatarOutfit outfit = fx.CreateOutfit();
        Assert.True(outfit.Layers.Count > 0);
        Assert.DoesNotContain(outfit.Items, i => string.Equals(i.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase));
        var data = new GameData(new PvfScriptSource(fx.Assets.Pvf));
        TownHero hero = fx.CreateHero();
        Assert.False(RoomCombatSession.TryWeaponHit(data.GetCharacter(GunnerShapedFixture.Job), hero, out _));
    }

    // ------------------------------------------------------------------ 房间里命中与击倒

    /// <summary>一个迷你房间(五块 14 × 6 全可走的瓦片)、枪手形态的主角站在 (300, 100)、若干迷你怪物;走生产路径之外的直接构造(与 RoomCombatTests.Arena 同法)。</summary>
    private sealed class Rig : IDisposable
    {
        public GunnerShapedFixture Fx { get; } = new GunnerShapedFixture();
        public RoomCombatSession Session { get; }
        public TownHero Hero => Session.Hero;

        public Rig(IReadOnlyList<(int X, int Y)> monsters, HoldFramePolicy policy, bool facingLeft = false, int hp = 100)
        {
            DnfAssets assets = Fx.Assets;
            var tiles = new List<TileFile>();
            for (int i = 0; i < 5; i++)
            {
                tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
            }
            var map = new RoomMap("map/test/gunner.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
                new List<int[]> { null, null, null, null }, null);
            var content = new RoomContent(map, null, null, null, null);
            TownHero hero = Fx.CreateHero(300, 100, facingLeft, policy);
            var room = new RoomSession(assets, content, hero, new TownCamera(0, map.MaxCameraX, hero.X));

            var data = new GameData(new PvfScriptSource(assets.Pvf));
            CharacterDef chr = data.GetCharacter(GunnerShapedFixture.Job);
            var strikes = new List<HeroStrikeInfo>();
            for (int i = 0; i < hero.AttackCount; i++)
            {
                strikes.Add(HeroStrikeInfo.Read(data, chr.AttackInfoPath(i)));
            }
            HeroStrikeInfo dash = HeroStrikeInfo.Read(data, chr.MotionPath("[dashattack info]"));

            MonsterModel model = MonsterModel.Read(assets, GunnerShapedFixture.BlobMobPath);
            var actors = new List<MonsterActor>();
            for (int i = 0; i < monsters.Count; i++)
            {
                var spawn = new RoomMonsterSpawn(GunnerShapedFixture.MonsterCode, 0, 0, monsters[i].X, monsters[i].Y, 0, 1, 0, "[fixed]", "[normal]");
                actors.Add(new MonsterActor(i, spawn, model, 1, hp, 0, 1500, 0, 0));
            }
            Session = new RoomCombatSession(assets, room, actors, strikes, 1, dash);
        }

        public void Run(int ms, params int[] pressAt)
        {
            for (int t = 0; t < ms; t += 10)
            {
                Session.Update(10, 0, 0, Array.IndexOf(pressAt, t) >= 0);
            }
        }

        public void Dispose()
        {
            Fx.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheBodyAnimationAttackBoxHitsOnceAndKnocksTheMonsterDown(bool withPolicy)
    {
        // 主角 (300, 100) 朝右:第 0 段攻击框(基础动画最后一帧)世界 x ∈ [320, 380]、y ∈ [90, 110];怪物朝左站 (360, 100),受击框 x ∈ [330, 370]
        using var rig = new Rig(new[] { (360, 100) }, withPolicy ? HoldFramePolicy.Placeholder : null);
        RoomCombatSession s = rig.Session;
        Assert.Equal(2, s.Strikes.Count);
        Assert.True(s.Strikes[0].KnockDown);
        Assert.Equal((GunnerShapedFixture.Attack1PushAside, GunnerShapedFixture.Attack2PushAside), (s.Strikes[0].PushAside, s.Strikes[1].PushAside));
        MonsterActor m = s.Monsters[0];
        long hitAt = -1;
        bool knockedAtHit = false;
        string animAtHit = null;
        for (int t = 0; t < 600; t += 10)
        {
            s.Update(10, 0, 0, t == 0);
            if (s.Hits > 0 && hitAt < 0)
            {
                hitAt = s.Hero.MotionMs;
                knockedAtHit = m.IsKnockedDown;
                animAtHit = m.CurrentAnimationPath;
            }
        }
        // 攻击框在基础动画的最后一帧(第 2 帧,从 200 毫秒起);同一击只算一次,无论这一帧停多久
        Assert.InRange(hitAt, 200, 209);
        Assert.Equal(1, s.Hits);
        Assert.True(m.Hp < 100);
        Assert.True(knockedAtHit);
        Assert.Equal(GunnerShapedFixture.BlobAnimationDir + "/down.ani", animAtHit);
        Assert.Equal(withPolicy, !s.Hero.IsAttacking);              // 600 毫秒时:带策略早已挥完(350),不带的还锁着
    }

    [Fact]
    public void WithoutThePolicyTheHeroStaysLockedInTheSwingForTenSeconds()
    {
        using var rig = new Rig(new[] { (360, 100) }, null);
        RoomCombatSession s = rig.Session;
        rig.Run(5000, 0);
        Assert.True(s.Hero.IsAttacking);
        Assert.Equal(1, s.Hits);
        rig.Run(5300);
        Assert.False(s.Hero.IsAttacking);
        Assert.Equal(1, s.Hits);                                    // 定住的那一帧攻击框一直在,但同一击不重复算
    }

    [Fact]
    public void TheSecondStageUsesItsOwnAttackInfoAndWiderBox()
    {
        // 怪物甲 (360, 100)(受击框 x ∈ [330, 370])两段都够得着;怪物乙 (420, 100)(受击框 x ∈ [390, 430])只有第 1 段的宽框(x ∈ [320, 460])够得着
        using var rig = new Rig(new[] { (360, 100), (420, 100) }, HoldFramePolicy.Placeholder);
        RoomCombatSession s = rig.Session;
        for (int t = 0; t < 1200; t += 10)
        {
            s.Update(10, 0, 0, t == 0 || t == 100);                 // 起手后 100 毫秒再按一次:排队第 1 段
        }
        MonsterActor a = s.Monsters[0], b = s.Monsters[1];
        // 第 0 段(350 毫秒内)只打到甲;第 1 段从 350 毫秒起、攻击框在 850 毫秒进入(第 6 帧),打到乙
        Assert.True(b.Hp < 100, "乙应当被第 1 段打到");
        Assert.True(a.Hp < 100);
        Assert.Equal(GunnerShapedFixture.BlobAnimationDir + "/down.ani", b.CurrentAnimationPath);
        Assert.True(s.Hits >= 2);
        Assert.False(s.Hero.IsAttacking);                           // 第 1 段 350 + 650 = 1000 毫秒放完
    }
}
