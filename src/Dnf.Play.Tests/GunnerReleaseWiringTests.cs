using Dnf.Game;
using Dnf.Render;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W:射击链两个放行点(空中序列、地面链)对"持有物弹药"的接线。规则:
/// (1) 一颗子弹放进场(<see cref="RoomCombatSession.AddHeroShot"/> 返回真)就扣一发,不多不少;子弹表满了没放进去的那一枪什么也不扣、也不触发开火后回调与枪声;
/// (2) 最后一发扣完立刻起淡出倒计时(1200 毫秒),窗口里持有物仍在场但不再扣弹,倒计时走完失效、之后一发也不扣;
/// (3) 没有持有物、没穿枪、枪读不到配方时一发也不扣;
/// (4) 子弹的出身(<see cref="HeroShotOrigin"/>)四个字段:跳射与否、枪种(穿的那把枪在资料表里的行的 [sub type])、技能号(普攻放的都是 0)、扣的是哪个持有物(没扣是 null);
/// (5) 装不装持有物,子弹的位置、角度、散布、枪声、枪口火光与开火后回调一步不差(接线不多抽、不改抽随机数);
/// (6) 开火后回调被调用的那一刻,这颗子弹的出身已经写好、这一发弹药已经扣掉(出身与耗弹登记在回调之前)。
/// 世界是合成的(<see cref="GunShotSpec.WithFormulaBullets"/> 等);期望的步号来自 <see cref="GroundShotSessionTests"/> 手算过的时间线(男性枪 0:第 23、33、43 步放三发普通弹、第 103 步放终结弹)。
/// </summary>
public sealed class GunnerReleaseWiringTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    public static IEnumerable<object[]> JobsAndGuns()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            for (int gun = 0; gun < 5; gun++)
            {
                yield return new object[] { job, gun };
            }
        }
    }

    // ------------------------------------------------------------------ (1) 一颗子弹一发

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void EveryAirBulletTakesExactlyOneRoundFromTheHoldingAndRemembersWhichHoldingItTookFrom(int job, int gun)
    {
        RoomCombatSession s = _worlds.Session(job, gun);
        GunnerHolding holding = Holding(ammo: 50, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(70);                                                    // 第 0 步起跳、第 12 步起按住攻击键:70 步之内空中序列放完、主角还没落地

        int air = rig.Air.Count;
        Assert.True(air >= 1, "前提:空中至少放出一发");
        Assert.Empty(rig.Spy.GroundFires);                              // 前提:落地以前没有地面链的子弹,下面的计数全是空中子弹
        Assert.Equal(air, s.HoldingShotsConsumed);                      // 一颗子弹一发:放进场的每一颗各扣一发,不多不少
        Assert.Equal(50 - air, holding.Ammo);                           // 持有物弹药少的正是这个数
        Assert.Equal(air, holding.Consumed);
        Assert.All(rig.Air, a => Assert.Same(holding, a.Shot.Origin.Holding));   // 每一颗子弹都记着自己是从哪个持有物里扣的
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void EveryGroundBulletTakesExactlyOneRoundFromTheHoldingAndRemembersWhichHoldingItTookFrom(int job, int gun)
    {
        RoomCombatSession s = _worlds.Session(job, gun);
        GunnerHolding holding = Holding(ammo: 50, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(250);                                                   // 站着按住攻击键 2.5 秒:至少放完第一轮连发

        int fired = rig.Spy.GroundFires.Count;
        Assert.True(fired >= 3, "前提:地面链至少放出三发");
        Assert.Equal((long)fired, s.HeroShotsFired);                    // 前提:台子数的开枪次数与会话数的子弹数一致
        Assert.Equal(fired, s.HoldingShotsConsumed);                    // 一颗子弹一发:连发里的每一发与终结弹各扣一发
        Assert.Equal(50 - fired, holding.Ammo);
        Assert.All(rig.Spy.GroundFires, f => Assert.Same(holding, f.Shot.Origin.Holding));
    }

    [Fact]
    public void AirAndGroundBulletsOfOneSessionShareTheSameHoldingAndAddUp()
    {
        // 起跳放空中序列、落地后接地面链:同一个持有物从头扣到尾,两个放行点的扣法加起来 = 放进场的子弹总数
        RoomCombatSession s = _worlds.Session(MaleJob, 0);
        GunnerHolding holding = Holding(ammo: 50, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(300);

        Assert.True(rig.Air.Count >= 1 && rig.Spy.GroundFires.Count >= 1, "前提:空中与地面都放过子弹");
        Assert.Equal(rig.Air.Count + rig.Spy.GroundFires.Count, s.HoldingShotsConsumed);
        Assert.Equal(50 - s.HoldingShotsConsumed, holding.Ammo);
        Assert.Equal((long)s.HoldingShotsConsumed, s.HeroShotsFired);
    }

    // ------------------------------------------------------------------ (2) 打光、淡出、失效

    [Theory]
    [InlineData(MaleJob)]
    [InlineData(FemaleJob)]
    public void TheAirShotThatTakesTheLastRoundStartsTheFadeAndTheNextAirBulletTakesNothingWhileTheHoldingStaysInPlace(int job)
    {
        RoomCombatSession s = _worlds.Session(job, 0);                  // 枪 0:每次起跳最多放 3 发
        GunnerHolding holding = Holding(ammo: 2, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(70);

        Assert.Equal(3, rig.Air.Count);                                 // 前提:这把枪每次起跳放三发
        Assert.Equal(new[] { true, true, false }, rig.Air.Select(a => a.Shot.Origin.Holding != null).ToArray());   // 前两发扣了弹,第三发时已经打光
        Assert.Equal(2, s.HoldingShotsConsumed);
        Assert.Equal(0, holding.Ammo);
        Assert.True(holding.Fading);                                    // 第二发把弹药减到不足 1 发:淡出倒计时起了
        Assert.True(holding.Active);                                    // 淡出窗口里持有物仍在场(在飞的子弹还吃得到)
        Assert.Equal(0, s.Buffs.HoldingExpired);
    }

    [Theory]
    [InlineData(MaleJob)]
    [InlineData(FemaleJob)]
    public void AfterTheFadeWindowTheHoldingIsInactiveAndNoLaterGroundBulletTakesARound(int job)
    {
        RoomCombatSession s = _worlds.Session(job, 0);
        GunnerHolding holding = Holding(ammo: 2, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var rig = new GunnerAimKit.GroundRig(s);
        int expiredAt = -1;
        bool fadingBeforeExpiry = false;
        for (int i = 0; i < 420; i++)
        {
            rig.Run(1);
            if (expiredAt < 0 && holding.Active && holding.Fading)
            {
                fadingBeforeExpiry = true;
            }
            if (expiredAt < 0 && !holding.Active)
            {
                expiredAt = i;
            }
        }

        Assert.True(fadingBeforeExpiry, "前提:失效之前先经过一段淡出");
        Assert.True(expiredAt > 0, "前提:420 步之内淡出走完");
        Assert.Equal(2, s.HoldingShotsConsumed);                        // 只有最前面两发扣过弹:第二发把弹药扣光,之后的子弹(含淡出窗口里的)一发也不扣
        Assert.Equal(1, s.Buffs.HoldingExpired);
        int secondShotStep = rig.Fired[1].Step;
        Assert.Equal(120, expiredAt - secondShotStep);                  // 淡出窗口 1200 毫秒 = 120 步(第二发放行的那一步起算)
        List<(int Step, HeroProjectile Shot)> after = rig.Fired.Where(f => f.Step >= expiredAt).ToList();
        Assert.True(after.Count >= 2, "前提:失效之后还放了子弹");
        Assert.All(after, f => Assert.Null(f.Shot.Origin.Holding));     // 失效之后的子弹没扣弹、也不带持有物
        List<(int Step, HeroProjectile Shot)> inWindow = rig.Fired.Skip(2).Where(f => f.Step < expiredAt).ToList();
        Assert.NotEmpty(inWindow);                                      // 淡出窗口里也有子弹(第三发普通弹):它们同样没扣弹
        Assert.All(inWindow, f => Assert.Null(f.Shot.Origin.Holding));
    }

    // ------------------------------------------------------------------ (3) 不扣的情形

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void WithoutAHoldingNoBulletTakesARoundAndNoBulletCarriesOne(int job, int gun)
    {
        RoomCombatSession s = _worlds.Session(job, gun);
        var air = new GunnerAimKit.JumpRig(s);
        air.Run(300);
        RoomCombatSession g = _worlds.Session(job, gun);
        var ground = new GunnerAimKit.GroundRig(g);
        ground.Run(250);

        Assert.True(air.Air.Count >= 1 && ground.Spy.GroundFires.Count >= 1, "前提:两条链都放过子弹");
        Assert.Equal(0, s.HoldingShotsConsumed);                        // 没有持有物:一发也没扣
        Assert.Equal(0, g.HoldingShotsConsumed);
        Assert.All(air.Air, a => Assert.Null(a.Shot.Origin.Holding));
        Assert.All(ground.Spy.GroundFires, f => Assert.Null(f.Shot.Origin.Holding));
    }

    [Fact]
    public void ARemovedHoldingNeverTakesARoundEvenWhileBulletsKeepFlying()
    {
        RoomCombatSession s = _worlds.Session(MaleJob, 0);
        GunnerHolding holding = Holding(ammo: 5, columnA: 10);
        s.Buffs.LoadHolding(holding);
        s.Buffs.Clear();                                                // 摘掉(倒下清空):槽空了,那个对象也置成未激活
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(150);

        Assert.True(rig.Spy.GroundFires.Count >= 3, "前提:放过子弹");
        Assert.Equal(0, s.HoldingShotsConsumed);
        Assert.Equal(5, holding.Ammo);                                  // 被摘掉的持有物弹药原封不动
        Assert.False(holding.Active);
    }

    [Fact]
    public void AGunWhoseBulletRecipeCannotBeReadFiresNothingAndTakesNoRound()
    {
        // "枪的行在、.ptl 文件不存在":配不出子弹配方,这把枪不射击(空中与地面都一样),所以也没有什么可扣
        GunnerLookWorld w = _worlds.World(MaleJob);
        RoomCombatSession air = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGunMissingFile), true);
        GunnerHolding airHolding = Holding(ammo: 5, columnA: 10);
        air.Buffs.LoadHolding(airHolding);
        var jump = new GunnerAimKit.JumpRig(air);
        jump.Run(150);
        RoomCombatSession ground = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGunMissingFile), true);
        GunnerHolding groundHolding = Holding(ammo: 5, columnA: 10);
        ground.Buffs.LoadHolding(groundHolding);
        var stand = new GunnerAimKit.GroundRig(ground);
        stand.Run(150);

        Assert.Equal((0L, 0L), (air.HeroShotsFired, ground.HeroShotsFired));      // 前提:确实没有放出任何子弹
        Assert.Equal((0, 0), (air.HoldingShotsConsumed, ground.HoldingShotsConsumed));
        Assert.Equal((5, 5), (airHolding.Ammo, groundHolding.Ammo));
    }

    [Fact]
    public void AGunWhoseUpOrDownRecipeCannotBeReadTakesNoRoundForTheStanceItCannotFire()
    {
        // 门控缺一条的枪:地面链要的上射(或下射).ptl 读不到,这一姿势放不出子弹,没放出来就不扣
        GunnerLookWorld w = _worlds.World(MaleJob);
        foreach ((int subType, int dirY) in new[] { (GunShots.GroundNoUpSubType, 0), (GunShots.GroundNoDownSubType, 1) })
        {
            RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.GroundGateGuns[subType]), true);
            GunnerHolding holding = Holding(ammo: 5, columnA: 10);
            s.Buffs.LoadHolding(holding);
            var rig = new GunnerAimKit.GroundRig(s);

            rig.Run(150, dirY: i => dirY);

            Assert.Equal(0L, s.HeroShotsFired);                         // 前提:这一姿势没有放出任何子弹
            Assert.Equal(0, s.HoldingShotsConsumed);
            Assert.Equal(5, holding.Ammo);
        }
    }

    [Fact]
    public void ASwordsmanProfileTheDefaultPathAndAnUnarmedGunnerNeverShootSoNeverTakeARound()
    {
        // 鬼剑士档案穿着枪、没有档案的默认路径穿着枪、没穿枪的枪手:近战,射击链没装配,持有物放着也不会被扣
        RoomCombatSession swordsman = _worlds.Session(0, 0);
        RoomCombatSession def = _worlds.Default(MaleJob, 0);
        RoomCombatSession unarmed = _worlds.Unarmed(MaleJob);
        foreach (RoomCombatSession s in new[] { swordsman, def, unarmed })
        {
            GunnerHolding holding = Holding(ammo: 5, columnA: 10);
            s.Buffs.LoadHolding(holding);
            var rig = new GunnerAimKit.GroundRig(s);

            rig.Run(150);

            Assert.Equal(0L, s.HeroShotsFired);                         // 前提:没有放出任何子弹
            Assert.Equal(0, s.HoldingShotsConsumed);
            Assert.Equal(5, holding.Ammo);
        }
    }

    // ------------------------------------------------------------------ 子弹表满

    /// <summary>一次探查的结果:开火后回调的次数、有没有听到枪声、有没有出现枪口火光、扣了几发、持有物剩几发、放进场的子弹数。</summary>
    private readonly record struct Probe(int Callbacks, bool GunSound, bool Flash, int Consumed, int Ammo, long Fired);

    /// <summary>带枪口火光的世界里,男性枪 0 装一个 10 发的持有物走 <paramref name="steps"/> 步(空中:起跳后按住;地面:站着按住);<paramref name="full"/> 为真时先把子弹表塞满。</summary>
    private static Probe Run(bool air, bool full, int steps)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, MaleJob);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
        GunnerHolding holding = Holding(ammo: 10, columnA: 10);
        s.Buffs.LoadHolding(holding);
        if (full)
        {
            HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, new GameData(new PvfScriptSource(w.Assets.Pvf)), GunShots.JumpPtl(0), new HeroStrikeInfo(0, 0, false));
            Assert.Equal(RoomCombatSession.MaxHeroShots, FillBulletTable(s, t));                   // 前提:塞满了
        }
        var cues = new List<SoundCue>();
        bool sound = false;
        bool flash = false;
        int callbacks;
        if (air)
        {
            var rig = new GunnerAimKit.JumpRig(s);
            for (int i = 0; i < steps; i++)
            {
                rig.Run(1);
                Observe(s, cues, ref sound, ref flash);
            }
            callbacks = rig.Spy.AirFires.Count;
        }
        else
        {
            var rig = new GunnerAimKit.GroundRig(s);
            for (int i = 0; i < steps; i++)
            {
                rig.Run(1);
                Observe(s, cues, ref sound, ref flash);
            }
            callbacks = rig.Spy.GroundFires.Count;
        }
        return new Probe(callbacks, sound, flash, s.HoldingShotsConsumed, holding.Ammo, s.HeroShotsFired);
    }

    private static void Observe(RoomCombatSession s, List<SoundCue> cues, ref bool sound, ref bool flash)
    {
        cues.Clear();
        s.DrainSounds(cues);
        sound |= cues.Any(c => c.Key != null && c.Key.StartsWith("gs_fire_"));
        flash |= s.Effects.Any(e => e.Path != null && e.Path.Contains("shooteffect"));
    }

    [Theory]
    [InlineData(false, 45)]
    [InlineData(true, 48)]
    public void AShotThatFindsTheBulletTableFullTakesNoRoundFiresNoCallbackAndMakesNeitherGunSoundNorMuzzleFlash(bool air, int steps)
    {
        // 塞进去的子弹 500 毫秒寿命,到第 49 步才消失;地面链第 23、33、43 步、空中序列第 25、35、45 步本该各放三发,全被挡掉
        Probe free = Run(air, full: false, steps);
        Probe blocked = Run(air, full: true, steps);

        Assert.True(free.Callbacks >= 3 && free.GunSound && free.Flash && free.Consumed >= 3, "对照:子弹表没满时三发都放出去了,回调、枪声、火光、扣弹样样都有");
        Assert.Equal(0, blocked.Callbacks);                             // 子弹没放进去:开火后回调一次也没触发
        Assert.False(blocked.GunSound);                                 // 没放枪声
        Assert.False(blocked.Flash);                                    // 没出枪口火光
        Assert.Equal((long)RoomCombatSession.MaxHeroShots, blocked.Fired);      // 子弹数只有塞进去的那 16 颗(塞子弹也走 AddHeroShot、计入开枪数):本该放的三发一颗也没放进去
        Assert.Equal(0, blocked.Consumed);                              // 没放进去的子弹不扣弹
        Assert.Equal(10, blocked.Ammo);
    }

    [Fact]
    public void OnceTheTableHasRoomAgainTheNextGroundShotTakesItsRound()
    {
        RoomCombatSession s = _worlds.Session(MaleJob, 0);
        GunnerHolding holding = Holding(ammo: 10, columnA: 10);
        s.Buffs.LoadHolding(holding);
        FillBulletTable(s, _worlds.AirTemplate(MaleJob, 0));
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(120);                                                   // 第 103 步放终结弹:这时塞进去的子弹早已消失,放得进去

        Assert.Equal(new[] { 103 }, rig.Fired.Select(f => f.Step).ToArray());   // 前三发(第 23、33、43 步)被挡掉,只有终结弹放进了场
        Assert.Equal(1, s.HoldingShotsConsumed);
        Assert.Equal(9, holding.Ammo);
        Assert.Same(holding, rig.Fired[0].Shot.Origin.Holding);
    }

    // ------------------------------------------------------------------ (4) 子弹的出身

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void AnAirBulletIsStampedAsAJumpShotOfTheWornGunsKindFromTheBasicAttack(int job, int gun)
    {
        RoomCombatSession s = _worlds.Session(job, gun);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(70);

        Assert.True(rig.Air.Count >= 1, "前提:放过空中子弹");
        Assert.All(rig.Air, a =>
        {
            HeroShotOrigin o = a.Shot.Origin;
            Assert.True(o.IsJumpShot);                                  // 空中序列放的是跳射
            Assert.Equal(gun, o.GunKind);                               // 枪种 = 穿的那把枪在资料表里的行的 [sub type](第 gun 把标准枪的 [sub type] 就是 gun)
            Assert.Equal(0, o.SkillId);                                 // 普攻放的:技能号 0
        });
    }

    [Theory]
    [MemberData(nameof(JobsAndGuns))]
    public void AGroundBulletIsStampedAsANonJumpShotOfTheWornGunsKindFromTheBasicAttack(int job, int gun)
    {
        RoomCombatSession s = _worlds.Session(job, gun);
        var rig = new GunnerAimKit.GroundRig(s);

        rig.Run(250);

        Assert.True(rig.Spy.GroundFires.Count >= 3, "前提:放过地面子弹");
        Assert.All(rig.Spy.GroundFires, f =>
        {
            HeroShotOrigin o = f.Shot.Origin;
            Assert.False(o.IsJumpShot);                                 // 地面链放的不是跳射
            Assert.Equal(gun, o.GunKind);
            Assert.Equal(0, o.SkillId);
        });
    }

    [Fact]
    public void TheOriginTakesTheGunKindFromTheRowOfTheWornGunEvenForAKindOutsideTheFiveStandardOnes()
    {
        // 穿"后备枪"(资料表里行的 [sub type] 是 26,不在标准的 0 到 4 之内):出身里的枪种就是 26,不是任何标准枪的数,也不是缺省
        GunnerLookWorld w = _worlds.World(MaleJob);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGunFallback), true);
        var rig = new GunnerAimKit.JumpRig(s);

        rig.Run(70);

        Assert.True(rig.Air.Count >= 1, "前提:这把枪能射击");
        Assert.All(rig.Air, a => Assert.Equal(GunShots.FallbackSubType, a.Shot.Origin.GunKind));   // 行的 [sub type] 原样进出身
    }

    // ------------------------------------------------------------------ (5) 接线不动别的

    public static IEnumerable<object[]> JobsAndChains()
    {
        foreach (int job in new[] { MaleJob, FemaleJob })
        {
            foreach (bool air in new[] { true, false })
            {
                yield return new object[] { job, air };
            }
        }
    }

    [Theory]
    [MemberData(nameof(JobsAndChains))]
    public void LoadingAHoldingChangesNothingAboutTheBulletsTheScatterTheSoundsTheFlashOrTheFiringCallbacks(int job, bool air)
    {
        // 带散布与枪口火光的世界(随机数、声音、特效都在指纹里):同一串输入,一个会话装着一个够用几发的持有物、一个没有,逐步指纹必须相同
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, job);
        List<string> without = Play(w, null, air, out int callbacksWithout);
        List<string> with = Play(w, Holding(ammo: 4, columnA: 10), air, out int callbacksWith);

        Assert.Equal(without, with);                                    // 每一步:位置、角度(含散布)、子弹数、特效、声音逐字相同
        Assert.True(callbacksWithout >= 4, "前提:放过足够多的子弹(够把 4 发持有物扣光)");
        Assert.Equal(callbacksWithout, callbacksWith);                  // 开火后回调的次数相同
    }

    private static List<string> Play(GunnerLookWorld w, GunnerHolding holding, bool air, out int callbacks)
    {
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
        if (holding != null)
        {
            s.Buffs.LoadHolding(holding);
        }
        var lines = new List<string>();
        var cues = new List<SoundCue>();
        if (air)
        {
            var rig = new GunnerAimKit.JumpRig(s);
            for (int i = 0; i < 160; i++)
            {
                rig.Run(1);
                cues.Clear();
                s.DrainSounds(cues);
                lines.Add(Print(s, cues));
            }
            callbacks = rig.Spy.AirFires.Count + rig.Spy.GroundFires.Count;     // 落地以后接地面链:两个放行点的回调一起数
        }
        else
        {
            var rig = new GunnerAimKit.GroundRig(s);
            for (int i = 0; i < 260; i++)
            {
                rig.Run(1);
                cues.Clear();
                s.DrainSounds(cues);
                lines.Add(Print(s, cues));
            }
            callbacks = rig.Spy.GroundFires.Count;
        }
        if (holding != null)
        {
            Assert.Equal(4, s.HoldingShotsConsumed);                    // 前提:这个持有物真的被用上了(否则上面的对比是空的)
        }
        return lines;
    }

    // ------------------------------------------------------------------ (6) 出身与耗弹在"开火后"回调之前就位

    /// <summary>
    /// 包住会话当前的地面与空中两个换件口:每次"开火后"回调被调用的那一刻,记下这颗子弹带着的出身与会话已经扣掉的弹药总数,再原样转交给被包住的那一个。
    /// 要在造 <see cref="GunnerAimKit.JumpRig"/> 与 <see cref="GunnerAimKit.GroundRig"/> 之前装上(台子的间谍包的是会话此刻的口)。
    /// </summary>
    private sealed class AtFireCallbackProbe : IGroundShotAim, IAirShotAim
    {
        private readonly RoomCombatSession _session;
        private readonly IGroundShotAim _ground;
        private readonly IAirShotAim _air;

        public AtFireCallbackProbe(RoomCombatSession session)
        {
            _session = session;
            _ground = session.GroundShotAim;
            _air = session.AirShotAim;
            session.GroundShotAim = this;
            session.AirShotAim = this;
        }

        /// <summary>按先后:回调那一刻子弹带着的出身,与会话已经扣掉的弹药总数。</summary>
        public List<(HeroShotOrigin Origin, int Consumed)> Seen { get; } = new List<(HeroShotOrigin, int)>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            return _ground.ChooseStance(hero, dirX, dirY, finisher);
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Seen.Add((shot.Origin, _session.HoldingShotsConsumed));
            _ground.AfterFire(hero, release, shot);
        }

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return _air.PitchCorrectionDegrees(hero, release);
        }

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            return _air.YawCorrectionDegrees(hero, release);
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
            Seen.Add((shot.Origin, _session.HoldingShotsConsumed));
            _air.AfterFire(hero, release, shot);
        }
    }

    [Theory]
    [MemberData(nameof(JobsAndChains))]
    public void TheFiringCallbackSeesEveryBulletWithItsOriginAlreadyWrittenAndItsRoundAlreadyTaken(int job, bool air)
    {
        // "开火后"回调是"这一枪放完了"的信号:被调用时,这颗子弹的出身已经写好(持有物、跳射标志、枪种),这一发弹药已经扣掉——第 k 次回调时会话总共扣了 k 发。
        // 出身与耗弹登记在回调之前:以后谁在回调里读子弹的出身或会话的耗弹数,拿到的是这颗子弹自己的,不是上一颗的、更不是空的
        RoomCombatSession s = _worlds.Session(job, 0);
        GunnerHolding holding = Holding(ammo: 50, columnA: 10);
        s.Buffs.LoadHolding(holding);
        var probe = new AtFireCallbackProbe(s);

        if (air)
        {
            new GunnerAimKit.JumpRig(s).Run(70);                        // 与第 (1) 节同一套:第 0 步起跳,70 步之内空中序列放完、主角还没落地
        }
        else
        {
            new GunnerAimKit.GroundRig(s).Run(250);                     // 站着按住攻击键 2.5 秒:至少放完第一轮连发
        }

        Assert.True(probe.Seen.Count >= 3, "前提:回调至少来了三次");
        for (int k = 0; k < probe.Seen.Count; k++)
        {
            (HeroShotOrigin origin, int consumed) = probe.Seen[k];
            Assert.Same(holding, origin.Holding);                       // 出身里已经记着持有物(回调之前就写好了)
            Assert.Equal(air, origin.IsJumpShot);                       // 跳射标志:空中序列真、地面链假
            Assert.Equal(0, origin.GunKind);                            // 枪种:这个世界穿的是第 0 把标准枪,它的 [sub type] 就是 0
            Assert.Equal(k + 1, consumed);                              // 第 k + 1 次回调时已经扣了 k + 1 发:这一颗的那一发在回调之前就扣了
        }
    }
}
