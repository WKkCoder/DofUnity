using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手的"跳跃射击"在战斗会话里(G-2、G-2b):空中攻击的新一击开始时按武器的 [sub type] 在资料表里取行、配出开枪序列方案与子弹;
/// 序列到点放行时(起手 → 准备 → 放行)从枪口生成子弹、放枪声;子弹按速度与俯仰角飞、寿命到了消失、打中怪物走和普攻同一条结算(伤害数字、受击)并消失、一颗子弹只打一次;
/// 一次起跳最多开资料表里的发数、子弹有上限;没有武器、没有行、不是枪手档案、没有资料表、读不出配方或动作时与没有这个功能的会话行为逐项相同。
/// <para>
/// 数据全是合成的(<see cref="GunShots"/> 与 <see cref="GunShotSpec"/>:五把枪,速度 1000 / 800 / 600 / 500 / 400、俯仰 0 / −30 / +30 / −45 / 0、寿命 500 / 400 / 600 / 700 / 800,伤害加成 10 到 50;
/// 节奏:发数 3 / 2 / 3 / 1 / 4、开火延迟 40 / 30 / 50 / 60 / 20、间隔 60 / 50 / 70 / 80 / 40 毫秒,挥击与收枪的千分速度基数见 <see cref="GunShots"/>)。
/// 主角站在 (300, 100) 朝右;起跳要先蹲 100 毫秒:第 0 步按跳跃键,第 10 步离地,第 12 步按攻击键时离地 ≈ 16.6 像素。
/// 子弹的攻击框是 x ∈ ±8、y ∈ ±8、z 从 −120 起高 400;怪物站在 (360, 100) 时受击框 x ∈ [350, 390]、y ∈ [94, 106]、z ∈ [0, 60],生命值 1。
/// 枪口位置的规则(G-2b,台账 E-517):男性右手 (30 + 7, +4, 83 + 7 + 4) = (37, +4, 94)、左手 (30, −4, 83 − 4 = 79);女性两只手都是 (38, 0, 67)。
/// </para>
/// </summary>
public class HeroShotSessionTests
{
    /// <summary>第 12 步按攻击键(主角已离地):空中攻击的挥击从这一步开始;第一发在起手 + 准备(开火延迟)之后放行,随枪而定,见 <see cref="JumpUntilFired"/>。</summary>
    private const int AttackStep = 12;

    private const string BulletAni = "passiveobject/gtest/animation/shot.ani";

    /// <summary>每把枪每一步(10 毫秒)水平与竖直方向飞的距离 = 速度 × 方向分量 × 0.01(手算:cos 30° = 0.8660254037844386,cos 45° = 0.7071067811865476,sin 30° = 0.5)。</summary>
    private static readonly double[] StepX = { 10, 6.928203230275509, 5.196152422706632, 3.5355339059327378, 4 };

    private static readonly double[] StepZ = { 0, -4, 3, -3.5355339059327378, 0 };

    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    /// <summary>主角穿着 <paramref name="weapon"/>(null 是什么也不穿)、站在 (300, 100) 朝右、没有生命值的联网副本会话;怪物站在 <paramref name="monsterXs"/>。</summary>
    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, params int[] monsterXs)
    {
        return w.CreateSession(weapon == null ? w.NewHero() : w.NewHeroWearing(weapon), false, monsterXs);
    }

    /// <summary>每 10 毫秒一步:第 0 步按跳跃键,第 <paramref name="attackAt"/> 步按攻击键(负数不按),共 <paramref name="steps"/> 步。</summary>
    private static void Jump(RoomCombatSession s, int steps, int attackAt = AttackStep)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, i == attackAt, i == 0);
        }
    }

    /// <summary>
    /// 跳起来、第 <paramref name="attackAt"/> 步按攻击键,每步 10 毫秒一直走到又多出一颗子弹为止(最多 300 步);返回走了几步。
    /// 开出第一发的那一步就是返回前的最后一步(子弹年龄 10 毫秒)。
    /// </summary>
    private static int JumpUntilFired(RoomCombatSession s, int attackAt = AttackStep)
    {
        long before = s.HeroShotsFired;
        for (int i = 0; i < 300; i++)
        {
            s.Update(10, 0, 0, i == attackAt, i == 0);
            if (s.HeroShotsFired > before)
            {
                return i + 1;
            }
        }
        Assert.Fail("300 步之内没有开出枪");
        return -1;
    }

    private static void Idle(RoomCombatSession s, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
    }

    private static List<SoundCue> Cues(RoomCombatSession s)
    {
        var cues = new List<SoundCue>();
        s.DrainSounds(cues);
        return cues;
    }

    private static List<string> Log(RoomCombatSession s)
    {
        var log = new List<string>();
        s.DrainGunShotLog(log);
        return log;
    }

    private static string LogLine(int job, int gun, int hit) => "DNF_ONLINE stage=dungeon event=gunshot job=" + job + " gun=" + gun + " hit=" + hit + " air=1";     // M3a:行尾多了 air 字段,G-2b 的空中子弹都是 air=1

    // ------------------------------------------------------------------ 开枪:位置、朝向、枪声

    [Fact]
    public void AnAirAttackFiresOneBulletAtTheMuzzleAndPlaysTheFireSound()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        int steps = JumpUntilFired(s);

        Assert.Equal(26, steps);                                        // 第 12 步起手(100 毫秒 ÷ 挥击速度 1.0),第 22 到 25 步准备 40 毫秒:第 25 步放行(手算见 HeroShotSequenceTests)
        Assert.Equal(HeroAttackKind.Jump, s.Hero.AttackKind);
        Assert.Equal(1, s.HeroShotsFired);
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(0, shot.Gun);
        Assert.False(shot.FacingLeft);
        Assert.Equal(10, shot.AgeMs);                                   // 开枪那一步子弹已经飞了第一段
        Assert.Equal(300 + 37 + 10, shot.X, 6);                         // 主角 x 300 + 男性右手枪口前移 30 + 7 + 第一段 10(速度 1000 像素/秒 × 0.01 秒)
        Assert.Equal(100 + 4, shot.Y, 6);                               // 男性右手(相位 1):纵深 +4
        Assert.Equal(s.Hero.Z + 94, shot.Z, 6);                         // 枪口高度 = 离地 + 83 + 7 + 4;俯仰 0,第一段没有升降
        List<SoundCue> cues = Cues(s);
        Assert.Single(cues, c => c.Key == GunShots.FireSoundA(0) && c.Kind == SoundCueKind.Effect);
        Assert.Equal(0, s.HeroShotHits);
        Assert.Empty(Log(s));                                           // 还在飞:没有"消失"的日志
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheBulletFliesTheRowsSpeedAndPitchStepByStep(int k)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);

        JumpUntilFired(s);
        double muzzleZ = s.Hero.Z + 94;
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(337 + StepX[k], shot.X, 6);
        Assert.Equal(muzzleZ + StepZ[k], shot.Z, 6);

        Idle(s, 5);                                                     // 再飞 5 步:共 6 段
        Assert.Same(shot, Assert.Single(s.HeroShots));
        Assert.Equal(60, shot.AgeMs);
        Assert.Equal(337 + 6 * StepX[k], shot.X, 6);
        Assert.Equal(muzzleZ + 6 * StepZ[k], shot.Z, 6);
        Assert.Equal(104, shot.Y, 6);
    }

    [Fact]
    public void FacingLeftTheBulletFliesLeftFromTheMirroredMuzzle()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        for (int i = 0; i < 5; i++)
        {
            s.Update(10, -1, 0);                                        // 向左走几步:面朝左
        }
        s.Update(10, 0, 0);
        Assert.True(s.Hero.FacingLeft);
        double heroX = s.Hero.X;

        JumpUntilFired(s);

        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.True(shot.FacingLeft);
        Assert.Equal(heroX - 37 - 10, shot.X, 6);                       // 朝左:男性右手枪口前移 37 镜像到主角左边
        Idle(s, 1);
        Assert.Equal(heroX - 37 - 20, shot.X, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EachWeaponSubTypeSelectsItsOwnRowAndItsOwnBulletRecipe(int k)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);

        JumpUntilFired(s);

        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(k, shot.Gun);
        Assert.Equal(GunShots.Speed[k], shot.Template.Speed);
        Assert.Equal(GunShots.PitchDegrees[k], shot.Template.PitchDegrees);
        Assert.Equal(GunShots.LifeMs[k], shot.Template.LifeMs);
        Assert.Equal(GunShots.Bonus[k], shot.Strike.DamageBonus);
        Assert.Equal(GunShots.JumpPtl(k), shot.Template.Flight.Particle.Path);
        List<SoundCue> fire = Cues(s).Where(c => c.Key != null && c.Key.StartsWith("gs_fire_")).ToList();
        Assert.Equal(new[] { GunShots.FireSoundA(k) }, fire.Select(c => c.Key).ToArray());      // 只有这一行的枪声 A,不是别的枪、也不是 B
    }

    [Fact]
    public void TheFallbackGunUsesTheJumpAttacksOwnStrikeWhenItsObjectHasNoAttackInfo()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunFallback);

        JumpUntilFired(s);

        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.FallbackSubType, shot.Gun);
        Assert.Equal(GunShots.JumpAttackBonus, s.JumpStrike.DamageBonus);
        Assert.Equal(GunShots.JumpAttackBonus, shot.Strike.DamageBonus);
        Assert.Equal(GunShots.FallbackSpeed, shot.Template.Speed);
    }

    [Fact]
    public void TheBulletRecipeIsLoadedOncePerGunAndReusedByTheNextShot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        JumpUntilFired(s);
        HeroProjectileTemplate first = Assert.Single(s.HeroShots).Template;
        Idle(s, 150);                                                   // 子弹早已消失、主角落地站稳
        Assert.Empty(s.HeroShots);

        JumpUntilFired(s);

        Assert.Equal(2, s.HeroShotsFired);
        Assert.Same(first, Assert.Single(s.HeroShots).Template);
    }

    // ------------------------------------------------------------------ 飞完:寿命、落地、日志

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void ABulletThatHitsNothingExpiresWithItsLifetimeAndLogsAMiss(int job)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        JumpUntilFired(s);
        Idle(s, 48);                                                    // 寿命 500 毫秒:开枪那一步 10,再 48 步 = 490,还差一步
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(490, shot.AgeMs);
        Assert.Empty(Log(s));

        Idle(s, 1);

        Assert.Empty(s.HeroShots);
        Assert.True(shot.Finished);
        Assert.False(shot.Hit);
        Assert.Equal(new[] { LogLine(job, 0, 0) }, Log(s));
        Assert.Empty(Log(s));                                           // 取走就清空
        Assert.Equal((1, 0), (s.HeroShotsFired, s.HeroShotHits));
        Assert.Equal(0, s.Hits);
    }

    [Fact]
    public void ABulletThatFallsToTheGroundVanishesWhenItsHeightIsNoLongerPositive()
    {
        // 旧写法(G-2,占位):从枪口(主角离地 16 像素左右时的 + 48)真开一枪,等它落地。
        // 新写法(G-2b):放行时主角已经在 100 像素上下(第 1 把:起手 200 + 准备 30 毫秒),枪口高 190 以上,俯仰 −30° 每步降 4 像素要 47 步以上,而寿命只有 400 毫秒:真开的枪等不到落地。
        // "高度不再为正就消失"这条规则改为直接放一颗低的子弹来测(走同一条步进与日志路径)
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1]);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(1), Fallback);
        var shot = new HeroProjectile(t, 1, 400, 100, 22, false);       // 俯仰 −30°、落地消失:每步降 4 像素;高度 22:第 5 段之后还剩 2,第 6 段降到 −2
        Assert.True(s.AddHeroShot(shot));

        Idle(s, 5);
        Assert.Same(shot, Assert.Single(s.HeroShots));
        Assert.True(shot.Z > 0);
        Idle(s, 1);

        Assert.Empty(s.HeroShots);
        Assert.True(shot.Finished);
        Assert.Equal(new[] { LogLine(2, 1, 0) }, Log(s));
    }

    [Fact]
    public void AStationaryGunsBulletStaysAtTheMuzzleUntilItsLifeEndsThenLogsAMiss()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary);        // 跳射 .ptl 没有任何轴的运动:速度 0,寿命 360

        JumpUntilFired(s);
        double muzzleZ = s.Hero.Z + 94;
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.StationarySubType, shot.Gun);
        Assert.Equal((337.0, 104.0), (shot.X, shot.Y));                 // 主角 x 300 + 男性右手枪口前移 37、纵深 + 4;开枪那一步也飞了第一段,可是速度是 0
        Assert.Equal(muzzleZ, shot.Z, 6);

        Idle(s, 34);                                                    // 开枪那一步 10,再 34 步 = 350,还差一步到寿命 360
        Assert.Same(shot, Assert.Single(s.HeroShots));
        Assert.Equal((337.0, 104.0), (shot.X, shot.Y));
        Assert.Equal(muzzleZ, shot.Z, 6);
        Assert.Empty(Log(s));

        Idle(s, 1);

        Assert.Empty(s.HeroShots);
        Assert.Equal(new[] { LogLine(2, GunShots.StationarySubType, 0) }, Log(s));
        Assert.Contains(Cues(s), c => c.Key == GunShots.FireSoundA(GunShots.StationarySubType));
    }

    [Fact]
    public void AStationaryGunsBulletHurtsAMonsterRightInFrontOfTheMuzzleThroughTheNormalStrikePath()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary, 345);   // 受击框 x ∈ [335, 375],子弹攻击框 x ∈ [329, 345](枪口 337):开枪那一步就相交
        MonsterActor monster = s.Monsters[0];

        JumpUntilFired(s);

        Assert.Equal((1, 1), (s.HeroShotHits, s.Hits));
        Assert.Empty(s.HeroShots);
        Assert.InRange(s.TotalDamage, 1, 100);
        Assert.NotEmpty(s.Popups);
        Assert.False(monster.IsAlive);                                  // 夹具里怪物生命值 1
        Assert.Equal(new[] { LogLine(2, GunShots.StationarySubType, 1) }, Log(s));
    }

    // ---- 手炮(原地爆发枪)的会话层用例,接力补全(G-2 步 5):逐步不动并与带速度的枪对照、朝左、画面、不穿透、与带速度的枪种行并存各选各的

    private static List<string> FireCues(RoomCombatSession s)
    {
        return Cues(s).Where(c => c.Key != null && c.Key.StartsWith("gs_fire_")).Select(c => c.Key).ToList();
    }

    [Fact]
    public void AStationaryBulletNeverMovesWhileAMovingGunsBulletAdvancesEveryStepAndTheStationaryOneStaysUntilItsLifeEnds()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession still = Gunner(w, w.Fx.ShotGunStationary);    // 速度 0、寿命 360
        RoomCombatSession moving = Gunner(w, w.Fx.ShotGuns[0]);        // 速度 1000、俯仰 0、寿命 500:每步水平飞 10 像素

        JumpUntilFired(still);
        JumpUntilFired(moving);
        HeroProjectile a = Assert.Single(still.HeroShots);
        HeroProjectile b = Assert.Single(moving.HeroShots);
        double muzzleZ = still.Hero.Z + 94;
        Assert.Equal(muzzleZ, moving.Hero.Z + 94, 6);                   // 两个主角一模一样地起跳:枪口一样高

        for (int n = 2; n <= 35; n++)                                   // 开枪那一步是第 1 段;第 n 段之后年龄 10 × n,35 段 = 350 毫秒,还差一步到寿命 360
        {
            Idle(still, 1);
            Idle(moving, 1);
            Assert.Same(a, Assert.Single(still.HeroShots));             // 原地爆发的一直在场
            Assert.Equal((337.0, 104.0), (a.X, a.Y));                   // 一动不动:x = 主角 300 + 男性右手枪口前移 37,y = 100 + 4
            Assert.Equal(muzzleZ, a.Z, 6);
            Assert.Equal(10.0 * n, a.AgeMs);
            Assert.Equal(337 + 10.0 * n, b.X, 6);                       // 带速度的每步 10 像素
            Assert.Equal(muzzleZ, b.Z, 6);
            Assert.Equal(10.0 * n, b.AgeMs);
        }

        Idle(still, 1);                                                 // 第 36 段:年龄 360 = 寿命
        Idle(moving, 1);

        Assert.Empty(still.HeroShots);
        Assert.True(a.Finished);
        Assert.False(a.Hit);
        Assert.Equal((337.0, 104.0), (a.X, a.Y));                       // 消失时也还在枪口
        Assert.Same(b, Assert.Single(moving.HeroShots));                // 带速度的寿命 500,这时还在飞
        Assert.Equal(337 + 360.0, b.X, 6);                              // 36 段各 10 像素
    }

    [Fact]
    public void FacingLeftAStationaryBulletSitsAtTheMirroredMuzzleAndStaysThere()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary);
        for (int i = 0; i < 5; i++)
        {
            s.Update(10, -1, 0);                                        // 向左走几步:面朝左
        }
        s.Update(10, 0, 0);
        Assert.True(s.Hero.FacingLeft);
        double heroX = s.Hero.X;

        JumpUntilFired(s);

        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.True(shot.FacingLeft);
        Assert.Equal(heroX - 37, shot.X, 6);                            // 枪口在主角左边 37(男性右手);速度 0,开枪那一步也没有飞
        Assert.Equal(104.0, shot.Y, 6);
        Idle(s, 20);
        Assert.Equal(heroX - 37, shot.X, 6);
        Assert.Equal(210.0, shot.AgeMs);                                // 开枪那一步 10 毫秒,再 20 步
    }

    [Fact]
    public void AStationaryBulletInFrontOfTwoMonstersHurtsOnlyTheFirstOneAndVanishes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary, 345, 350);   // 受击框 x ∈ [335, 375] 与 [340, 380],子弹攻击框 x ∈ [329, 345](枪口 337):两个都相交

        JumpUntilFired(s);

        Assert.Equal((1, 1), (s.HeroShotHits, s.Hits));
        Assert.False(s.Monsters[0].IsAlive);                            // 怪物表里第一个打得到的挨了一击(夹具里生命值 1)
        Assert.True(s.Monsters[1].IsAlive);                             // 不穿透:第二个一根毛也没少
        Assert.Equal(s.Monsters[1].HpMax, s.Monsters[1].Hp);
        Assert.Empty(s.HeroShots);
        Assert.Equal(new[] { LogLine(2, GunShots.StationarySubType, 1) }, Log(s));
        Idle(s, 40);
        Assert.Equal((1, 1), (s.HeroShotHits, s.Hits));                 // 之后也没有补刀
        Assert.Equal(s.Monsters[1].HpMax, s.Monsters[1].Hp);
    }

    [Fact]
    public void AStationaryBulletIsDrawnInPlaceAndStopsBeingDrawnWhenItsLifeEnds()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunStationary);
        Assert.DoesNotContain(s.Build(0), sp => sp.AnimationPath == BulletAni);

        JumpUntilFired(s);
        SceneSprite first = s.Build(0).Single(sp => sp.AnimationPath == BulletAni);
        Idle(s, 20);
        SceneSprite later = s.Build(0).Single(sp => sp.AnimationPath == BulletAni);

        Assert.Equal(first.ScreenX, later.ScreenX);                     // 原地:屏幕位置不跟着挪(带速度的那一条在 ABulletInTheAirIsDrawnAndMovesAcrossTheScreen 里挪了)
        Assert.Equal(first.ScreenY, later.ScreenY);
        Idle(s, 14);                                                    // 开枪那一步 10 毫秒,再 20 + 14 步 = 350 毫秒,还差一步到寿命 360
        Assert.Single(s.Build(0), sp => sp.AnimationPath == BulletAni);
        Idle(s, 1);
        Assert.DoesNotContain(s.Build(0), sp => sp.AnimationPath == BulletAni);   // 年龄 360 = 寿命:不再画
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheStationaryRowAndAMovingRowInTheSameTableEachFireTheirOwnBulletByTheWornWeaponsSubType(int k)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);         // 表里同时有原地爆发的行(27)与五个带速度的行(0 到 4)
        GunInfoTable table = DataOf(w.Assets).GunInfo;
        RoomCombatSession still = Gunner(w, w.Fx.ShotGunStationary);
        RoomCombatSession moving = Gunner(w, w.Fx.ShotGuns[k]);

        Assert.Equal(GunShots.StationarySubType, RoomCombatSession.GunRowOf(table, still.Hero).SubType);
        Assert.Equal(GunShots.StationaryPtl, RoomCombatSession.GunRowOf(table, still.Hero).JumpParticle);
        Assert.Equal(k, RoomCombatSession.GunRowOf(table, moving.Hero).SubType);
        Assert.Equal(GunShots.JumpPtl(k), RoomCombatSession.GunRowOf(table, moving.Hero).JumpParticle);

        JumpUntilFired(still);
        JumpUntilFired(moving);

        HeroProjectile a = Assert.Single(still.HeroShots);
        HeroProjectile b = Assert.Single(moving.HeroShots);
        Assert.Equal((GunShots.StationarySubType, 0.0, GunShots.StationaryLifeMs, GunShots.Bonus[0]), (a.Gun, a.Template.Speed, a.Template.LifeMs, a.Strike.DamageBonus));
        Assert.Equal((k, (double)GunShots.Speed[k], GunShots.LifeMs[k], GunShots.Bonus[k]), (b.Gun, b.Template.Speed, b.Template.LifeMs, b.Strike.DamageBonus));
        Assert.Equal(GunShots.StationaryPtl, a.Template.Flight.Particle.Path);
        Assert.Equal(GunShots.JumpPtl(k), b.Template.Flight.Particle.Path);
        Assert.Equal(new[] { GunShots.FireSoundA(GunShots.StationarySubType) }, FireCues(still));    // 各放各的枪声 A,不串行
        Assert.Equal(new[] { GunShots.FireSoundA(k) }, FireCues(moving));
        Assert.True(b.X > a.X);                                         // 开枪那一步:带速度的已经飞出去,原地爆发的还在枪口
        Assert.Equal(337.0, a.X);
    }

    // ------------------------------------------------------------------ 命中:走普攻同一条结算

    [Fact]
    public void ABulletHitsAMonsterThroughTheNormalStrikePathThenVanishes()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1], 360);         // 第 1 把:加成 20,武器命中表与声音表有项(挥动 sw_a、命中 hit_a)
        MonsterActor monster = s.Monsters[0];
        Assert.Equal(1, monster.Hp);

        JumpUntilFired(s);                                              // 第 34 步放行:子弹从枪口 337 飞到 x ≈ 343.9,横向已经与怪物受击框 [350, 390] 相交
        Assert.Equal(0, s.Hits);                                        // 旧断言(G-2):开枪那一步就命中。放行时主角离地 101 像素,枪口高 195 − 4:攻击框的下沿 = 子弹高 − 120 还在怪物受击框顶 60 之上
        int extra = 0;
        while (s.Hits == 0 && extra < 20)
        {
            Idle(s, 1);                                                 // 子弹俯仰 −30°,每步降 4 像素
            extra++;
        }
        Assert.Equal(3, extra);                                         // 离地 101.4 + 94 − 4 = 191.4 → 187.4 → 183.4 → 179.4:第 3 步后下沿 59.4 ≤ 60,开始相交

        Assert.Equal((1, 1, 1), (s.Hits, s.HeroShotHits, s.Kills));
        Assert.Equal(0, monster.Hp);
        Assert.Equal(MonsterPhase.Hurt, monster.Phase);                 // 受击反应(生命值 1,这一击打死:先走受击)
        Assert.Same(monster, s.Target);
        Assert.InRange(s.TotalDamage, 30, 31);                          // 25.3 × (100 + 20) / 100 = 30.36(概率进位)
        HitPopup popup = Assert.Single(s.Popups);
        Assert.Equal((int)s.TotalDamage, popup.Value);
        Assert.Equal(DamageNumberFlags.AttackerIsHero, popup.Flags & DamageNumberFlags.AttackerIsHero);
        Assert.Empty(s.HeroShots);                                      // 打中就消失
        List<SoundCue> cues = Cues(s);
        Assert.Contains(cues, c => c.Key == GunShots.FireSoundA(1));
        Assert.Contains(cues, c => c.Key == GunnerShapedFixture.GunSounds[2]);    // 命中声:武器命中表的 hit_a
        Assert.Equal(new[] { LogLine(2, 1, 1) }, Log(s));

        Idle(s, 20);                                                    // 之后不会再打同一个怪物
        Assert.Equal((1, 1), (s.Hits, s.HeroShotHits));
    }

    [Fact]
    public void TheBulletsHitStopFreezesTheMonsterButNotTheHero()
    {
        // 武器命中停顿 44 毫秒:打中时怪物定住 44 毫秒,主角不定住(与被动对象一样)——有怪物挨打与没有怪物时主角的跳跃曲线逐步相同
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession hit = Gunner(w, w.Fx.ShotGuns[1], 360);
        RoomCombatSession miss = Gunner(w, w.Fx.ShotGuns[1]);
        for (int i = 0; i < 40; i++)                                    // 第 1 把枪第 34 步放行(起手 200 毫秒 + 准备 30 毫秒),多走几步
        {
            hit.Update(10, 0, 0, i == AttackStep, i == 0);
            miss.Update(10, 0, 0, i == AttackStep, i == 0);
            Assert.Equal(miss.Hero.Z, hit.Hero.Z, 9);
            Assert.Equal(miss.Hero.Motion, hit.Hero.Motion);
        }
        Assert.Equal(1, hit.Hits);
        Assert.Equal(0, miss.Hits);
    }

    // ------------------------------------------------------------------ 一颗子弹的命中结算(直接放子弹,不经开枪)

    /// <summary>第 <paramref name="k"/> 把标准枪的子弹配方,从一个独立的合成世界里读出来(配方只含解析好的动画与数值,不依赖那个世界还开着)。</summary>
    private static HeroProjectileTemplate TemplateOf(int k)
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(k), Fallback);
        Assert.NotNull(t);
        return t;
    }

    /// <summary>在主角 (300, 100) 朝右的竞技场里放一颗第 <paramref name="k"/> 把枪的子弹(高度 20、y 100),起点 <paramref name="x"/>。</summary>
    private static HeroProjectile Bullet(int k, double x, bool left = false, double y = 100)
    {
        return new HeroProjectile(TemplateOf(k), k, x, y, 20, left);
    }

    [Fact]
    public void ABulletThatOverlapsAMonsterHurtsItOnceWithTheNormalDamagePathAndVanishes()
    {
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, frozen: true);
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        Assert.True(s.AddHeroShot(Bullet(0, 300)));                     // 第一步飞到 x = 310:攻击框 [302, 318] 与受击框 [310, 350] 相交

        s.Update(10, 0, 0);

        Assert.Equal((1, 1, 1), (s.Hits, s.HeroShotHits, s.Combo));
        Assert.InRange(s.TotalDamage, 27, 28);                          // 25.3 × (100 + 10) / 100 = 27.83
        Assert.Equal(1000 - (int)s.TotalDamage, m.Hp);
        Assert.Equal(MonsterPhase.Hurt, m.Phase);
        Assert.Same(m, s.Target);
        Assert.Single(s.Popups);
        Assert.Empty(s.HeroShots);
        arena.Steps(20);
        Assert.Equal((1, 1), (s.Hits, s.HeroShotHits));                 // 同一颗不再打第二次
    }

    [Fact]
    public void ASingleFrameBulletFliesIntoAMonsterAndHurtsItThroughTheNormalDamagePath()
    {
        // G-2b 补测(G-2 变异测试的幸存者:动画只有一帧就被当成"没有帧"):单帧子弹模板读得出,放进会话照样飞、打中、走普攻的结算
        HeroProjectileTemplate template;
        using (var w = new GunnerLookWorld(GunShotSpec.Standard, 2))
        {
            template = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.SingleFramePtl, Fallback);
        }
        Assert.NotNull(template);
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, frozen: true);
        RoomCombatSession s = arena.Session;
        var shot = new HeroProjectile(template, 0, 300, 100, 20, false);
        Assert.True(s.AddHeroShot(shot));

        s.Update(10, 0, 0);                                             // 速度 500:第一步飞到 x = 305,攻击框 [297, 313] 与怪物受击框 [310, 350] 相交

        Assert.Equal((1, 1, 1), (s.Hits, s.HeroShotHits, s.Combo));
        Assert.InRange(s.TotalDamage, 27, 28);                          // 被动对象指向第 0 把标准枪的攻击信息(加成 10):25.3 × (100 + 10) / 100 = 27.83
        Assert.True(shot.Hit);
        Assert.Empty(s.HeroShots);
    }

    /// <summary>原地爆发枪(<see cref="GunShots.StationaryPtl"/>)的子弹配方,从一个独立的合成世界里读出来。</summary>
    private static HeroProjectileTemplate StationaryTemplate()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.StationaryPtl, Fallback);
        Assert.NotNull(t);
        Assert.Equal(0.0, t.Speed);
        return t;
    }

    [Fact]
    public void AStationaryBulletInsideAMonstersBoxHurtsItExactlyOnceThroughTheNormalDamagePathThenVanishes()
    {
        // 怪物生命值 1000(打得死不了),所以"只伤一次"看得出:子弹原地不动,若打中后没消失,它在 360 毫秒的寿命里会一步一步地再打
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, frozen: true);
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        var shot = new HeroProjectile(StationaryTemplate(), GunShots.StationarySubType, 320, 100, 20, false);   // 攻击框 x ∈ [312, 328],怪物受击框 [310, 350]:不用飞就相交
        Assert.True(s.AddHeroShot(shot));

        s.Update(10, 0, 0);

        Assert.Equal((1, 1, 1), (s.Hits, s.HeroShotHits, s.Combo));
        Assert.InRange(s.TotalDamage, 27, 28);                          // 被动对象用第 0 把标准枪的攻击信息(加成 10):25.3 × (100 + 10) / 100 = 27.83,大于 0
        Assert.Equal(1000 - (int)s.TotalDamage, m.Hp);
        Assert.Equal(MonsterPhase.Hurt, m.Phase);
        Assert.Same(m, s.Target);
        HitPopup popup = Assert.Single(s.Popups);
        Assert.Equal((int)s.TotalDamage, popup.Value);
        Assert.Equal(DamageNumberFlags.AttackerIsHero, popup.Flags & DamageNumberFlags.AttackerIsHero);
        Assert.True(shot.Finished);
        Assert.True(shot.Hit);
        Assert.Empty(s.HeroShots);

        int hpAfterTheHit = m.Hp;
        arena.Steps(30);                                                // 年龄 20…310 毫秒,都在寿命 360 之内:子弹若还在这里,每一步都会再打一次
        Assert.Equal((1, 1), (s.Hits, s.HeroShotHits));
        Assert.Equal(hpAfterTheHit, m.Hp);
    }

    [Fact]
    public void ABulletHurtsOnlyTheFirstMonsterItReaches()
    {
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100), (344, 100) }, hp: 1000, frozen: true);   // 两个怪物的受击框都与子弹相交
        RoomCombatSession s = arena.Session;
        s.AddHeroShot(Bullet(0, 300));

        arena.Steps(20);

        Assert.Equal((1, 1), (s.Hits, s.HeroShotHits));
        Assert.True(s.Monsters[0].Hp < 1000);
        Assert.Equal(1000, s.Monsters[1].Hp);                           // 不穿透
    }

    [Fact]
    public void ABulletInAnotherLaneMissesAndFliesOnUntilItsLifetimeEnds()
    {
        using var arena = new RoomCombatTests.Arena(new[] { (340, 160) }, hp: 1000, frozen: true);   // 受击框 y ∈ [154, 166],子弹攻击框 y ∈ [92, 108]
        RoomCombatSession s = arena.Session;
        s.AddHeroShot(Bullet(0, 300));

        arena.Steps(49);                                                // 寿命 500:共 49 步 = 490 毫秒,还在飞
        Assert.Single(s.HeroShots);
        arena.Steps(1);

        Assert.Empty(s.HeroShots);
        Assert.Equal((0, 0), (s.Hits, s.HeroShotHits));
        Assert.Equal(1000, s.Monsters[0].Hp);
    }

    [Fact]
    public void ADeadMonsterCannotBeHitAgainByALaterBullet()
    {
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1, frozen: true);
        RoomCombatSession s = arena.Session;
        s.AddHeroShot(Bullet(0, 300));
        arena.Steps(1);
        Assert.Equal((1, 1), (s.Kills, s.HeroShotHits));

        s.AddHeroShot(Bullet(0, 300));
        arena.Steps(5);

        Assert.Equal((1, 1, 1), (s.Hits, s.HeroShotHits, s.Kills));     // 第二颗穿过尸体
        Assert.Single(s.HeroShots);
    }

    [Theory]
    [InlineData(true, 358)]
    [InlineData(false, 302)]
    public void TheBulletsOwnFacingDecidesTheKnockbackDirection(bool bulletFacesLeft, double start)
    {
        // 主角朝右站着;朝左飞的子弹把怪物往左推、朝右飞的往右推(取子弹的朝向,不取主角的)
        // 朝左:第一步从 358 飞到 348,攻击框 [340, 356];朝右:第一步从 302 飞到 312,攻击框 [304, 320];怪物受击框都是 [310, 350],相交
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, monsterSpeed: 0);
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        Assert.False(s.Hero.FacingLeft);
        s.AddHeroShot(Bullet(0, start, left: bulletFacesLeft));

        arena.Steps(30);

        Assert.Equal(1, s.HeroShotHits);
        Assert.True(bulletFacesLeft ? m.X < 340 : m.X > 340, "x = " + m.X);
    }

    // ------------------------------------------------------------------ 可破坏物件

    private static Func<DnfAssets, IReadOnlyList<RoomObject>> Crates(params int[] xs)
    {
        return assets =>
        {
            PassiveObjectCatalog catalog = PassiveObjectCatalog.Read(assets);
            var list = new List<RoomObject>();
            foreach (int x in xs)
            {
                Dnf.Render.PassiveObjectDef def = Dnf.Render.PassiveObjectDef.Read(assets, catalog, AvatarFixture.CrateObjectId);
                Assert.NotNull(def);
                RoomObject o = RoomObject.Create(assets, def, new PassivePlacement(AvatarFixture.CrateObjectId, x, 100, 0), null);
                Assert.NotNull(o);
                list.Add(o);
            }
            return list;
        };
    }

    [Fact]
    public void ABulletBreaksACrateAfterTwoHitsAndThenFliesThroughTheWreck()
    {
        var none = new (int X, int Y)[0];
        using var arena = new RoomCombatTests.Arena(none, objects: Crates(340));    // 箱子受击框 x ∈ [330, 370](打 2 下碎)
        RoomCombatSession s = arena.Session;
        BreakableObject crate = Assert.Single(s.Breakables);

        s.AddHeroShot(Bullet(0, 320));                                  // 第一步飞到 x = 330:攻击框 [322, 338] 与受击框相交
        arena.Steps(1);
        Assert.Equal((1, 1, 0), (s.ObjectsHit, crate.HitsTaken, s.ObjectsDestroyed));
        Assert.Equal(1, s.HeroShotHits);
        Assert.Empty(s.HeroShots);
        Assert.Empty(s.Popups);                                         // 打物件不出伤害数字
        Assert.Equal(0, s.Hits);
        Assert.Contains(Cues(s), c => c.Key == AvatarFixture.CrateHitSound);

        s.AddHeroShot(Bullet(0, 320));
        arena.Steps(1);
        Assert.Equal((2, 1), (s.ObjectsHit, s.ObjectsDestroyed));
        Assert.True(crate.Destroyed);

        s.AddHeroShot(Bullet(0, 320));                                  // 碎了的箱子不再挡子弹
        arena.Steps(5);
        Assert.Equal((2, 2), (s.ObjectsHit, s.HeroShotHits));
        Assert.Single(s.HeroShots);
    }

    [Fact]
    public void AMonsterInTheWayIsHitInsteadOfTheCrateBehindIt()
    {
        // 怪物受击框 x ∈ [310, 350],箱子(站在 330)受击框 x ∈ [320, 360];子弹从 312 起飞,第一步到 322:攻击框 [314, 330] 同时与两者相交
        using var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, frozen: true, objects: Crates(330));
        RoomCombatSession s = arena.Session;
        s.AddHeroShot(Bullet(0, 312));

        arena.Steps(5);

        Assert.Equal((1, 1), (s.Hits, s.HeroShotHits));
        Assert.Equal(0, s.ObjectsHit);                                  // 同一颗子弹打了怪物就不再打物件
        Assert.Equal(0, s.Breakables[0].HitsTaken);
    }

    // ------------------------------------------------------------------ 一次跳跃一枪;只有空中攻击才开枪

    [Fact]
    public void WhileTheAttackKeyStaysDownOneJumpFiresTheRowsMaximumNumberOfBulletsAndNoMore()
    {
        // 旧断言(G-2,占位):一次跳跃一枪(HeroShotsFired == 1)。新断言(G-2b,E-517):按住攻击键时一次起跳最多开资料表整数 [1] 那么多发(第 4 把:4 发),之后收枪;落地后的是地面普攻,不开枪
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);

        for (int i = 0; i < 150; i++)                                   // 整个跳跃里每一步都按攻击键,落地后接着按
        {
            s.Update(10, 0, 0, i >= AttackStep, i == 0);
        }

        Assert.Equal(GunShots.MaxShots[4], s.HeroShotsFired);
        Assert.Equal(4, s.HeroShotsFired);
    }

    [Fact]
    public void EachNewJumpFiresItsOwnBulletAndAGroundAttackFiresNone()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        s.Update(10, 0, 0, true, false);                                // 站在地上按攻击键:地面普攻
        Assert.Equal(HeroAttackKind.Normal, s.Hero.AttackKind);
        Assert.True(s.Hero.IsAttacking);
        Idle(s, 100);
        Assert.Equal(0, s.HeroShotsFired);
        Assert.DoesNotContain(Cues(s), c => c.Key != null && c.Key.StartsWith("gs_fire_"));

        JumpUntilFired(s);
        Assert.Equal(1, s.HeroShotsFired);
        Idle(s, 150);
        JumpUntilFired(s);
        Assert.Equal(2, s.HeroShotsFired);
    }

    [Fact]
    public void ADashAttackFiresNoBullet()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        TownHero hero = s.Hero;
        hero.Update(50, 1, 0);                                          // 双击右进入奔跑
        hero.Update(50, 0, 0);
        hero.Update(50, 1, 0);
        Assert.Equal(HeroMotion.Dash, hero.Motion);

        s.Update(10, 1, 0, true, false);

        Assert.Equal(HeroAttackKind.Dash, hero.AttackKind);
        Idle(s, 40);
        Assert.Equal(0, s.HeroShotsFired);
        Assert.Empty(Log(s));
    }

    // ------------------------------------------------------------------ 条件不满足:与没有这个功能的会话逐步相同

    /// <summary>每一步记下主角、怪物、命中统计与声音提示的一行(只用来逐步比较两个会话)。</summary>
    private static string Trace(RoomCombatSession s, int steps)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < steps; i++)
        {
            s.Update(10, 0, 0, i == AttackStep, i == 0);
            TownHero h = s.Hero;
            sb.Append(i).Append('|').Append(h.Motion).Append('|').Append(h.AttackKind).Append('|').Append(h.X.ToString("R")).Append('|').Append(h.Z.ToString("R"))
                .Append('|').Append(s.Hits).Append('|').Append(s.TotalDamage).Append('|').Append(s.Popups.Count)
                .Append('|').Append(string.Join(",", s.Monsters.Select(m => m.Hp + ":" + m.Phase)))
                .Append('|').Append(string.Join(",", Cues(s).Select(c => c.Kind + ":" + c.Key))).Append('\n');
        }
        return sb.ToString();
    }

    private static void AssertNoShot(RoomCombatSession s)
    {
        Assert.Equal(0, s.HeroShotsFired);
        Assert.Empty(s.HeroShots);
        Assert.Empty(Log(s));
    }

    /// <summary>同一份数据、同一套操作:带资料表的世界与不带资料表的世界(那里没有一把枪能射击)逐步相同,带资料表的这边什么子弹也没有。</summary>
    private static void AssertSameAsTheWorldWithoutTheGunTable(Func<GunShotSpec, (GunnerLookWorld World, RoomCombatSession Session)> make)
    {
        (GunnerLookWorld withTable, RoomCombatSession a) = make(GunShotSpec.Standard);
        (GunnerLookWorld withoutTable, RoomCombatSession b) = make(GunShotSpec.WithoutEtcFile);
        using (withTable)
        using (withoutTable)
        {
            string traceA = Trace(a, 60);
            string traceB = Trace(b, 60);
            Assert.Equal(traceB, traceA);
            Assert.Contains("|JumpAttack|Jump|", traceA);              // 空中攻击确实出过手(不是空转)
            Assert.DoesNotContain("gs_fire_", traceA);
            AssertNoShot(a);
            AssertNoShot(b);
        }
    }

    [Fact]
    public void WithoutAWeaponNothingFiresAndTheSessionIsUnchanged()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2);
            return (w, Gunner(w, null, 360));
        });
    }

    [Fact]
    public void AWeaponWithoutARowInTheTableDoesNotFire()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2);
            return (w, Gunner(w, w.Fx.GunNoConst, 360));                // [sub type] 5:表里没有这一行
        });
    }

    [Fact]
    public void ARowWhoseParticleFileIsMissingDoesNotFire()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2);
            return (w, Gunner(w, w.Fx.ShotGunMissingFile, 360));
        });
    }

    [Fact]
    public void AnAvatarThatIsNotAWeaponIsNotAGun()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2);
            return (w, Gunner(w, w.Fx.CapA, 360));                      // 帽子没有 [sub type](读成 0),可它不是 [weapon]
        });
    }

    [Fact]
    public void ASwordmanProfileSessionNeverFiresEvenWearingAGunTheTableKnows()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 0);                       // 鬼剑士档案(职业 0):没有枪手档案的开关
            HeroProgress hero = w.NewHero(productionFilter: false);     // 不装战斗用武器筛子:鬼剑士的会话真的把这把枪穿在手上
            hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
            RoomCombatSession s = w.CreateSession(hero, false, 360);
            Assert.Contains(s.Hero.Outfit.Items, i => i.EquipmentType == "[weapon]" && i.SubType == 0);
            return (w, s);
        });
    }

    [Fact]
    public void ASessionWithoutAJobProfileNeverFiresEvenWearingAGunTheTableKnows()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2, alsoSwordman: true);
            HeroProgress hero = w.NewHero(productionFilter: false);
            hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
            RoomCombatSession s = w.CreateDefaultSession(hero, false, 360);   // 没有档案的默认路径(开关关着时宿主走的那条)
            Assert.Contains(s.Hero.Outfit.Items, i => i.EquipmentType == "[weapon]" && i.SubType == 0);
            return (w, s);
        });
    }

    [Fact]
    public void TheTraceHarnessSeesTheShotWhenOneIsFired()
    {
        // 对照:同一套操作、穿着有行的枪,带表与不带表的两边确实不同(上面那些"逐步相同"的断言不是空转)
        using var withTable = new GunnerLookWorld(GunShotSpec.Standard, 2);
        using var withoutTable = new GunnerLookWorld(GunShotSpec.WithoutEtcFile, 2);
        string a = Trace(Gunner(withTable, withTable.Fx.ShotGuns[0], 360), 60);
        string b = Trace(Gunner(withoutTable, withoutTable.Fx.ShotGuns[0], 360), 60);
        Assert.NotEqual(b, a);
        Assert.Contains("gs_fire_0a", a);
        Assert.DoesNotContain("gs_fire_", b);
    }

    [Fact]
    public void AGunnerSessionThatWasNeverGivenShotDataDoesNotFireOrThrow()
    {
        // 直接 new 出来的会话(没经过 Create,没有子弹数据),装上枪手档案:空中攻击照常出手,没有子弹、不抛
        var jump = new HeroStrikeInfo(-50, 0, false);
        using var arena = new RoomCombatTests.Arena(new[] { (900, 100) }, chr: AvatarFixture.ActionChrPath, jump: jump, monsterSpeed: 0);
        RoomCombatSession s = arena.Session;
        s.UseJobProfile(JobCombatProfile.For(2));

        arena.Steps(60, jumpAt: 0, attackAt: 10);

        Assert.Equal(1L, s.Hero.SwingNumber);
        AssertNoShot(s);
    }

    [Fact]
    public void OnlyAGunnerSessionThatHasShotDataHooksTheHeroToTheSequenceDelegates()
    {
        // 联网枪手(职业 2 与 5)装了子弹数据:主角挂上"问方案"与"攻击键按着吗"两个委托
        foreach (int job in new[] { 2, 5 })
        {
            using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
            RoomCombatSession gunner = Gunner(w, w.Fx.ShotGuns[0]);
            Assert.NotNull(gunner.Hero.AirShotPlanSource);
            Assert.NotNull(gunner.Hero.AirShotAttackHeld);
        }
        // 鬼剑士(职业 0)带着同一份子弹数据:什么也不挂(空中攻击与没有这个功能时一字不差)
        using (var w = new GunnerLookWorld(GunShotSpec.Standard, 0))
        {
            RoomCombatSession swordsman = w.CreateSession(w.NewHero(), false, 360);
            Assert.Null(swordsman.Hero.AirShotPlanSource);
            Assert.Null(swordsman.Hero.AirShotAttackHeld);
        }
        // 枪手档案、可是没有子弹数据(null):也什么都不挂
        var jump = new HeroStrikeInfo(-50, 0, false);
        using var arena = new RoomCombatTests.Arena(new[] { (900, 100) }, chr: AvatarFixture.ActionChrPath, jump: jump, monsterSpeed: 0);
        arena.Session.UseJobProfile(JobCombatProfile.For(2));
        arena.Session.UseHeroShots(null);
        Assert.Null(arena.Session.Hero.AirShotPlanSource);
        Assert.Null(arena.Session.Hero.AirShotAttackHeld);
    }

    // ------------------------------------------------------------------ 取枪与枪口

    [Fact]
    public void TheGunRowIsTheTableRowOfTheWornWeaponsSubType()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        GunInfoTable table = DataOf(w.Assets).GunInfo;
        foreach (int k in GunShots.SubTypes)
        {
            GunInfoRow row = RoomCombatSession.GunRowOf(table, Gunner(w, w.Fx.ShotGuns[k]).Hero);
            Assert.NotNull(row);
            Assert.Equal(k, row.SubType);
            Assert.Equal(GunShots.JumpPtl(k), row.JumpParticle);
        }
        Assert.Equal(GunShots.MissingFileSubType, RoomCombatSession.GunRowOf(table, Gunner(w, w.Fx.ShotGunMissingFile).Hero).SubType);   // 行在,文件不在
        Assert.Null(RoomCombatSession.GunRowOf(table, Gunner(w, w.Fx.GunNoConst).Hero));       // 表里没有 [sub type] 5
        Assert.Null(RoomCombatSession.GunRowOf(table, Gunner(w, w.Fx.CapA).Hero));             // 不是武器
        Assert.Null(RoomCombatSession.GunRowOf(table, Gunner(w, null).Hero));                  // 没穿武器
        Assert.Null(RoomCombatSession.GunRowOf(null, Gunner(w, w.Fx.ShotGuns[0]).Hero));       // 没有表
        TownHero bare = Gunner(w, w.Fx.ShotGuns[0]).Hero;
        bare.Outfit = null;
        Assert.Null(RoomCombatSession.GunRowOf(table, bare));                                   // 没有外观
        using var noTable = new GunnerLookWorld(GunShotSpec.WithoutEtcFile, 2);
        Assert.Null(RoomCombatSession.GunRowOf(DataOf(noTable.Assets).GunInfo, Gunner(noTable, noTable.Fx.ShotGuns[0]).Hero));   // 资料表读不到:空表,没有行
    }

    // ------------------------------------------------------------------ 子弹上限

    [Fact]
    public void AtMostSixteenBulletsAreInTheAirAndANewShotIsRefusedWhenFull()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);

        Assert.False(s.AddHeroShot(null));
        for (int i = 0; i < 16; i++)
        {
            Assert.True(s.AddHeroShot(new HeroProjectile(t, 4, 1000 + i, 100, 50, false)));
        }
        Assert.False(s.AddHeroShot(new HeroProjectile(t, 4, 1000, 100, 50, false)));
        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));

        Jump(s, 40);                                                    // 子弹满着:第 21 步照常放行(序列照走),可是子弹生成被拒绝,也没有枪声
        Assert.Equal(1L, s.Hero.AirShotReleases);
        Assert.Equal((16, 16), (s.HeroShots.Count, s.HeroShotsFired));
        Assert.DoesNotContain(Cues(s), c => c.Key == GunShots.FireSoundA(4));

        Assert.Equal(16, RoomCombatSession.MaxHeroShots);
    }

    [Fact]
    public void AFreedSlotCanBeUsedAgain()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        for (int i = 0; i < 16; i++)
        {
            s.AddHeroShot(new HeroProjectile(t, 4, 1000, 100, 50, false));
        }
        s.HeroShots[0].Vanish();
        Idle(s, 1);                                                     // 收走消失的那一颗
        Assert.Equal(15, s.HeroShots.Count);

        Assert.True(s.AddHeroShot(new HeroProjectile(t, 4, 1000, 100, 50, false)));
        Assert.Equal(16, s.HeroShots.Count);
    }

    // ------------------------------------------------------------------ 画面

    [Fact]
    public void ABulletInTheAirIsDrawnAndMovesAcrossTheScreen()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        Assert.DoesNotContain(s.Build(0), sp => sp.AnimationPath == BulletAni);

        JumpUntilFired(s);
        SceneSprite first = s.Build(0).Single(sp => sp.AnimationPath == BulletAni);
        Idle(s, 10);
        SceneSprite later = s.Build(0).Single(sp => sp.AnimationPath == BulletAni);

        Assert.True(later.ScreenX > first.ScreenX);                     // 朝右飞:屏幕位置跟着挪
        Idle(s, 60);
        Assert.DoesNotContain(s.Build(0), sp => sp.AnimationPath == BulletAni);   // 寿命到了:不再画
    }

    [Fact]
    public void ABulletThatIsAlreadyFinishedOrHasNoImageAddsNoSprite()
    {
        using var arena = new RoomCombatTests.Arena(new (int X, int Y)[0]);
        RoomCombatSession s = arena.Session;
        HeroProjectile gone = Bullet(0, 300);
        s.AddHeroShot(gone);
        gone.Vanish();
        s.AddHeroShot(Bullet(1, 300));                                  // 这间竞技场的素材里没有子弹的图

        Assert.DoesNotContain(s.Build(0), sp => sp.AnimationPath == BulletAni);
    }

    // ------------------------------------------------------------------ 日志

    [Fact]
    public void TheLogLineHasOnlyEnumWordsAndIntegers()
    {
        // 旧断言(G-2b):行尾是 hit=。新断言(M3a F):行尾多一个 air 字段(空中序列的子弹 air=1,地面开枪链的 air=0),前面的字段不变
        Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=1", RoomCombatSession.GunShotLogLine(2, 0, false, true));
        Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=5 gun=4 hit=1 air=1", RoomCombatSession.GunShotLogLine(5, 4, true, true));
        Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=0", RoomCombatSession.GunShotLogLine(2, 0, false, false));
        Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=5 gun=4 hit=1 air=0", RoomCombatSession.GunShotLogLine(5, 4, true, false));
        Assert.Matches(@"^DNF_ONLINE stage=dungeon event=gunshot job=\d+ gun=\d+ hit=[01] air=[01]$", RoomCombatSession.GunShotLogLine(2, 3, true, false));
    }

    [Fact]
    public void ASessionWithoutAJobProfileWritesNoLogLines()
    {
        using var arena = new RoomCombatTests.Arena(new (int X, int Y)[0]);
        RoomCombatSession s = arena.Session;
        HeroProjectile shot = Bullet(0, 300);
        s.AddHeroShot(shot);
        shot.Vanish();

        arena.Steps(1);

        Assert.Empty(s.HeroShots);
        Assert.Empty(Log(s));
        Assert.Throws<ArgumentNullException>(() => s.DrainGunShotLog(null));
    }

    [Fact]
    public void UndrainedLogLinesAreCappedKeepingTheNewest()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[4]);
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), GunShots.JumpPtl(4), Fallback);
        int gun = 0;
        for (int round = 0; round < 5; round++)                         // 5 轮 × 16 颗 = 80 行(用枪号 0 到 79 区分)
        {
            for (int i = 0; i < 16; i++)
            {
                var shot = new HeroProjectile(t, gun++, 1000, 100, 50, false);
                Assert.True(s.AddHeroShot(shot));
                shot.Vanish();
            }
            Idle(s, 1);
            Assert.Empty(s.HeroShots);
        }

        List<string> log = Log(s);

        Assert.Equal(RoomCombatSession.MaxGunShotLogLines, log.Count);
        Assert.Equal(64, log.Count);
        Assert.Equal(LogLine(2, 16, 0), log[0]);                        // 最旧的 16 行(枪号 0 到 15)被丢掉了
        Assert.Equal(LogLine(2, 79, 0), log[63]);
    }

    // ------------------------------------------------------------------ G-2 步 6:变异测试补的缺口

    [Fact]
    public void ARowWhoseJumpParticleSlotIsEmptyDoesNotFireAndDoesNotThrow()
    {
        AssertSameAsTheWorldWithoutTheGunTable(spec =>
        {
            var w = new GunnerLookWorld(spec, 2);
            return (w, Gunner(w, w.Fx.ShotGunNoJumpSlot, 360));         // 表里有 [sub type] 28 这一行,可是跳射槽是空串
        });

        using var w2 = new GunnerLookWorld(GunShotSpec.Standard, 2);
        GunInfoRow row = RoomCombatSession.GunRowOf(DataOf(w2.Assets).GunInfo, Gunner(w2, w2.Fx.ShotGunNoJumpSlot).Hero);
        Assert.NotNull(row);                                            // 前提:行读得到,只是槽是空的
        Assert.Equal(GunShots.NoJumpSlotSubType, row.SubType);
        Assert.Null(row.JumpParticle);
    }

    [Fact]
    public void AnOutfitWithTwoWeaponsUsesTheFirstOneWhoseSubTypeHasARow()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        GunInfoTable table = DataOf(w.Assets).GunInfo;
        TownHero hero = Gunner(w, w.Fx.ShotGuns[2]).Hero;
        AvatarItem noRow = Assert.Single(Gunner(w, w.Fx.GunNoConst).Hero.Outfit.Items, i => i.EquipmentType == "[weapon]");   // [sub type] 5:表里没有这一行
        AvatarOutfit worn = hero.Outfit;

        // 外观的构造函数不限制武器的件数:先排一件表里没有行的武器,再排那把有行的枪
        hero.Outfit = new AvatarOutfit(worn.Class, worn.SkinNumber, new[] { noRow }.Concat(worn.Items));
        Assert.Equal(2, hero.Outfit.Items.Count(i => i.EquipmentType == "[weapon]"));
        Assert.Null(table.Row(noRow.SubType));

        GunInfoRow row = RoomCombatSession.GunRowOf(table, hero);

        Assert.NotNull(row);                                                    // 第一件武器没有行,不就此认定"没有枪":接着找下一件
        Assert.Equal(2, row.SubType);
    }

    [Fact]
    public void TheWeaponTypeTagIsComparedIgnoringCase()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunCapitalType);
        Assert.Contains(s.Hero.Outfit.Items, i => i.EquipmentType == "[WEAPON]" && i.SubType == GunShots.CapitalTypeSubType);   // 前提:外观里这件武器的类型标签确实是大写

        GunInfoRow row = RoomCombatSession.GunRowOf(DataOf(w.Assets).GunInfo, s.Hero);
        Assert.NotNull(row);
        Assert.Equal(GunShots.CapitalTypeSubType, row.SubType);

        JumpUntilFired(s);

        Assert.Equal(1, s.HeroShotsFired);                              // 大写的 [WEAPON] 照样是武器、照样射击
        Assert.Contains(Cues(s), c => c.Key == GunShots.FireSoundA(GunShots.CapitalTypeSubType));
    }

    [Fact]
    public void TheSwingSoundPlaysWhenTheAttackStartsAndTheFireSoundOnlyAtTheRelease()
    {
        // 旧断言(G-2,占位):挥动声与开枪声在同一步、挥动声在前。新断言(G-2b):挥动声在起手那一步(第 12 步),开枪声在放行那一步(第 1 把枪:起手 100 ÷ 0.5 = 200 毫秒、准备 30 毫秒,第 34 步),中间没有开枪声
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[1]);              // 第 1 把:武器声音表有项,空中攻击挥动放 sw_a

        var heard = new List<(int Step, string Key)>();
        for (int i = 0; i < 40; i++)
        {
            s.Update(10, 0, 0, i == AttackStep, i == 0);
            foreach (SoundCue c in Cues(s))
            {
                if (c.Kind == SoundCueKind.Effect)
                {
                    heard.Add((i, c.Key));
                }
            }
        }

        Assert.Equal(new[] { 12 }, heard.Where(h => h.Key == GunnerShapedFixture.GunSounds[0]).Select(h => h.Step).ToArray());
        Assert.Equal(new[] { 34 }, heard.Where(h => h.Key == GunShots.FireSoundA(1)).Select(h => h.Step).ToArray());
    }

    [Fact]
    public void TheBulletsAdvanceByTheRealStepEvenWhenItIsShorterThanTenMilliseconds()
    {
        using var arena = new RoomCombatTests.Arena(new (int X, int Y)[0]);
        RoomCombatSession s = arena.Session;
        HeroProjectile shot = Bullet(0, 300);                           // 速度 1000 像素/秒、朝右
        s.AddHeroShot(shot);

        s.Update(5, 0, 0);                                              // 短帧:一步只有 5 毫秒
        Assert.Equal(305.0, shot.X, 6);
        Assert.Equal(5.0, shot.AgeMs, 6);

        s.Update(2.5, 0, 0);
        Assert.Equal(307.5, shot.X, 6);
        Assert.Equal(7.5, shot.AgeMs, 6);

        s.Update(30, 0, 0);                                             // 长帧被切成三个 10 毫秒的小步
        Assert.Equal(337.5, shot.X, 6);
        Assert.Equal(37.5, shot.AgeMs, 6);
    }

    [Fact]
    public void TheBulletSpriteFollowsTheBulletsOwnAnimationClockAndTheFacing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);              // 子弹动画:两帧各 100 毫秒、循环

        JumpUntilFired(s);                                             // 子弹年龄 10 毫秒
        SceneSprite first = s.Build(0).Single(sp => sp.AnimationPath == BulletAni);
        Assert.Equal(0, first.AniFrame);
        Assert.False(first.Mirrored);                                   // 朝右:不镜像

        Idle(s, 10);                                                    // 年龄 110 毫秒:第 1 帧(每一步都推进动画才看得到)
        Assert.Equal(1, s.Build(0).Single(sp => sp.AnimationPath == BulletAni).AniFrame);
        Idle(s, 10);                                                    // 年龄 210 毫秒:循环回第 0 帧
        Assert.Equal(0, s.Build(0).Single(sp => sp.AnimationPath == BulletAni).AniFrame);
    }

    [Fact]
    public void ABulletDrawnForTheFirstTimeLateStartsAtTheFrameItsAgeCallsFor()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        JumpUntilFired(s);
        Idle(s, 14);                                                    // 子弹年龄 150 毫秒,一直没人画过它

        Assert.Equal(1, s.Build(0).Single(sp => sp.AnimationPath == BulletAni).AniFrame);   // 第一次画就快进到年龄 150 对应的第 1 帧
    }

    [Fact]
    public void ALeftFacingBulletIsDrawnMirrored()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        for (int i = 0; i < 5; i++)
        {
            s.Update(10, -1, 0);                                        // 向左走几步:面朝左
        }
        s.Update(10, 0, 0);
        Assert.True(s.Hero.FacingLeft);

        JumpUntilFired(s);

        Assert.True(Assert.Single(s.HeroShots).FacingLeft);
        Assert.True(s.Build(0).Single(sp => sp.AnimationPath == BulletAni).Mirrored);
    }

    [Fact]
    public void ABulletHitsOnlyTheFirstCrateItReachesAndIsMarkedAsHit()
    {
        var none = new (int X, int Y)[0];
        using var arena = new RoomCombatTests.Arena(none, objects: Crates(340, 345));   // 受击框 x ∈ [330, 370] 与 [335, 375]
        RoomCombatSession s = arena.Session;
        HeroProjectile shot = Bullet(0, 320);
        s.AddHeroShot(shot);                                            // 第一步飞到 x = 330:攻击框 [322, 338] 与两个箱子的受击框都相交

        arena.Steps(1);

        Assert.Equal(new[] { 1, 0 }, s.Breakables.Select(b => b.HitsTaken).ToArray());   // 只打了先找到的那一个
        Assert.Equal((1, 1), (s.ObjectsHit, s.HeroShotHits));
        Assert.True(shot.Finished);
        Assert.True(shot.Hit);                                          // 打中物件消失,也带"打中"标记
        Assert.Empty(s.HeroShots);
    }

    [Fact]
    public void ABulletsHitStopFreezesTheMonsterItHitButNeverTheHeroAndNeitherDoesHittingACrate()
    {
        using (var arena = new RoomCombatTests.Arena(new[] { (340, 100) }, hp: 1000, frozen: true, weaponStun: 150))
        {
            RoomCombatSession s = arena.Session;
            s.AddHeroShot(Bullet(0, 300));
            s.Update(10, 0, 0);
            Assert.Equal(1, s.HeroShotHits);
            Assert.True(s.Monsters[0].PauseMs > 0);                     // 前提:武器命中停顿 150 对子弹的攻击信息算得出正的停顿,怪物定住了
            Assert.Equal(0.0, s.HeroPauseMs);                           // 主角不定住(与被动对象一样)
        }

        var none = new (int X, int Y)[0];
        using (var arena = new RoomCombatTests.Arena(none, objects: Crates(340), weaponStun: 150))
        {
            RoomCombatSession s = arena.Session;
            s.AddHeroShot(Bullet(0, 320));
            arena.Steps(1);
            Assert.Equal(1, s.ObjectsHit);
            Assert.Equal(0.0, s.HeroPauseMs);                           // 打中箱子也不定住主角
        }
    }
}
