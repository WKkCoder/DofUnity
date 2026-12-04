using System.Globalization;
using System.Text;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接线(M3b-2b)的缺省装配与回归:
/// (1) 缺省装配的门——只有"枪手档案 + 装了子弹数据"的会话装上自动瞄准(地面链与跳射共用一个 <see cref="GunnerAimController"/>),鬼剑士档案穿枪、没有档案的默认路径(开关关着)仍是缺省实现;
/// (2) 没有穿枪的三类会话(鬼剑士带枪、枪手没穿枪、默认路径)与接线之前一步不差——同两串输入各跑一遍,每一步的指纹逐步相同,自动瞄准一次也没被问过;
/// (3) 穿枪的枪手在"没有可瞄的目标"时(房里没怪物、怪物全是同队、怪物全在射程外)与"全无目标"的缺省实现一步不差(地面链、跳射、散布、声音都在指纹里);有可瞄目标时指纹确实不同(证明这份指纹看得见瞄准);
/// (4) 换件口照常换:换成别的实现,会话照走它,它给的整数原样进子弹(不夹取、不取整)。
/// <para>
/// 指纹:每一步把主角的位置、动作、帧、朝向、动画路径,子弹数与每颗子弹的位置/角度,命中数,怪物的血量与位置,这一步放出的每一条声音记成一行。
/// 两串输入同 <see cref="ShotFeelRegressionTests"/>:<c>Ground</c> 站着连按,<c>Air</c> 走几步、起跳、空中按住、落地、再点一下。
/// </para>
/// </summary>
public class GunnerAimWiringRegressionTests : IDisposable
{
    /// <summary>三类没有"穿枪的枪手"的会话。</summary>
    public enum Kind
    {
        /// <summary>职业 0(鬼剑士档案)穿着同一把枪:近战。</summary>
        SwordsmanWithAGun,

        /// <summary>枪手档案、没穿武器:近战。</summary>
        GunnerWithoutAWeapon,

        /// <summary>没有职业档案的默认路径(开关关着时宿主走的那条),主角穿着枪。</summary>
        SwitchOffWithAGun,
    }

    /// <summary>站着连按:第 0 步按下并按着攻击键到第 79 步(第 40 步再点一下)。</summary>
    private const int Ground = 0;

    /// <summary>走几步、起跳、空中按住、落地、再点一下(同 <see cref="ShotFeelRegressionTests"/>)。</summary>
    private const int Air = 1;

    /// <summary>原地起跳:第 0 步起跳,第 12 步按下攻击键并一直按着(空中放跳射,落地后接地面链;位置固定,与跳射会话测试同一套)。</summary>
    private const int JumpOnly = 2;

    private const int Steps = 360;

    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private static void Input(int script, int i, out int dirX, out int dirY, out bool press, out bool jump, out bool held)
    {
        dirX = dirY = 0;
        press = jump = held = false;
        if (script == Ground)
        {
            press = i == 0 || i == 40;
            held = i < 80;
            return;
        }
        if (script == JumpOnly)
        {
            jump = i == 0;
            press = i == 12;
            held = i >= 12;
            return;
        }
        dirX = i < 20 ? 1 : (i < 40 ? -1 : 0);
        dirY = i >= 40 && i < 50 ? 1 : 0;
        press = i == 72 || i == 250 || i == 262;
        jump = i == 60;
        held = i >= 72 && i < 170;
    }

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Line(RoomCombatSession s, List<SoundCue> cues)
    {
        TownHero h = s.Hero;
        var b = new StringBuilder();
        b.Append("hero ").Append(F(h.X)).Append(' ').Append(F(h.Y)).Append(' ').Append(F(h.Z)).Append(' ').Append(h.Motion).Append(' ').Append(h.CurrentFrame)
            .Append(h.FacingLeft ? " L " : " R ").Append(h.CurrentAnimationPath);
        b.Append(" | shots ").Append(s.HeroShotsFired).Append('/').Append(s.HeroShots.Count).Append(" | hits ").Append(s.Hits);
        foreach (HeroProjectile shot in s.HeroShots)
        {
            b.Append(" | b ").Append(F(shot.X)).Append(' ').Append(F(shot.Y)).Append(' ').Append(F(shot.Z)).Append(' ').Append(F(shot.YawDegrees)).Append(' ')
                .Append(F(shot.LaunchPitchDegrees)).Append(' ').Append(shot.Gun).Append(shot.Ground ? " g" : " a");
        }
        foreach (MonsterActor m in s.Monsters)
        {
            b.Append(" | mon ").Append(m.Hp).Append(' ').Append(F(m.X)).Append(' ').Append(F(m.Y)).Append(' ').Append(F(m.Z));
        }
        foreach (SoundCue c in cues)
        {
            b.Append(" | snd ").Append(c.Key).Append(' ').Append(c.Kind);
        }
        return b.ToString();
    }

    /// <summary>按 <paramref name="script"/> 走完 <see cref="Steps"/> 步,每步一行指纹。</summary>
    private static List<string> Play(RoomCombatSession s, int script)
    {
        var lines = new List<string>();
        var cues = new List<SoundCue>();
        for (int i = 0; i < Steps; i++)
        {
            Input(script, i, out int dirX, out int dirY, out bool press, out bool jump, out bool held);
            s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            s.Update(10, dirX, dirY, press, jump);
            cues.Clear();
            s.DrainSounds(cues);
            lines.Add(Line(s, cues));
        }
        return lines;
    }

    private static void UseDefaults(RoomCombatSession s)
    {
        s.GroundShotAim = DefaultGroundShotAim.Instance;
        s.AirShotAim = DefaultAirShotAim.Instance;
    }

    // ------------------------------------------------------------------ (1) 缺省装配的门

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void AnArmedGunnerSessionInstallsOneAimControllerForBothTheGroundChainAndTheJumpShot(int job)
    {
        RoomCombatSession s = _worlds.Build(job, 0, "");

        Assert.IsType<GunnerAimController>(s.GroundShotAim);
        Assert.Same(s.GroundShotAim, s.AirShotAim);
    }

    [Fact]
    public void AGunnerSessionWithoutAWeaponAlsoGetsTheControllerButItIsNeverAsked()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2);
        RoomCombatSession s = w.CreateSession(w.NewHero(productionFilter: false), false, 360);
        Assert.IsType<GunnerAimController>(s.GroundShotAim);                                   // 门看的是"枪手档案 + 有子弹数据",与穿没穿枪无关
        var spy = new GunnerAimKit.Spy(s);

        Play(s, Ground);
        Play(s, Air);

        Assert.Empty(spy.Selections);                                                          // 没有开枪方案:链根本不走,不问自动瞄准
        Assert.Empty(spy.AirQueries);
        Assert.Equal(0, s.HeroShotsFired);
    }

    [Fact]
    public void ASwordsmanProfileWearingAGunKeepsTheDefaultAimHooks()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 360);

        Assert.Same(DefaultGroundShotAim.Instance, s.GroundShotAim);
        Assert.Same(DefaultAirShotAim.Instance, s.AirShotAim);
    }

    [Fact]
    public void TheSwitchedOffDefaultPathKeepsTheDefaultAimHooksEvenWithAGun()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2, alsoSwordman: true);
        HeroProgress hero = w.NewHero(productionFilter: false);
        hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
        RoomCombatSession s = w.CreateDefaultSession(hero, false, 360);

        Assert.Same(DefaultGroundShotAim.Instance, s.GroundShotAim);
        Assert.Same(DefaultAirShotAim.Instance, s.AirShotAim);
    }

    [Fact]
    public void TheControllerNeedsASession()
    {
        Assert.Throws<ArgumentNullException>(() => new GunnerAimController(null));
    }

    // ------------------------------------------------------------------ (2) 没有穿枪的三类会话:一步不差,自动瞄准一次也没被问

    [Theory]
    [InlineData(Kind.SwordsmanWithAGun, Ground)]
    [InlineData(Kind.SwordsmanWithAGun, Air)]
    [InlineData(Kind.GunnerWithoutAWeapon, Ground)]
    [InlineData(Kind.GunnerWithoutAWeapon, Air)]
    [InlineData(Kind.SwitchOffWithAGun, Ground)]
    [InlineData(Kind.SwitchOffWithAGun, Air)]
    public void ASessionWithoutAnArmedGunnerIsStepForStepTheSameWhateverAimHooksItHasAndNeverAsksThem(Kind kind, int script)
    {
        var runs = new List<string>[2];
        var asked = new int[2];
        var fired = new long[2];
        for (int variant = 0; variant < 2; variant++)
        {
            using GunnerLookWorld w = kind == Kind.SwordsmanWithAGun
                ? new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0)
                : new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2, alsoSwordman: kind == Kind.SwitchOffWithAGun);
            RoomCombatSession s;
            switch (kind)
            {
                case Kind.SwordsmanWithAGun:
                    s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 360);
                    break;
                case Kind.GunnerWithoutAWeapon:
                    s = w.CreateSession(w.NewHero(productionFilter: false), false, 360);
                    break;
                default:
                    HeroProgress hero = w.NewHero(productionFilter: false);
                    hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
                    s = w.CreateDefaultSession(hero, false, 360);
                    break;
            }
            if (variant == 1)
            {
                UseDefaults(s);
            }
            var spy = new GunnerAimKit.Spy(s);
            runs[variant] = Play(s, script);
            asked[variant] = spy.Selections.Count + spy.AirQueries.Count + spy.GroundFires.Count + spy.AirFires.Count;
            fired[variant] = s.HeroShotsFired;
        }

        Assert.Equal(runs[1], runs[0]);
        Assert.Equal(new[] { 0, 0 }, asked);
        Assert.Equal(new long[] { 0, 0 }, fired);                                              // 前提:这三类会话确实一发子弹也没有(近战)
    }

    // ------------------------------------------------------------------ (3) 穿枪的枪手:没有可瞄的目标时与缺省实现一步不差

    [Theory]
    // 职业、怪物清单("x,y,z;…")、是否把怪物都改成与主角同队、输入串:房里没怪物、怪物全是同队(不是敌对)、怪物全在射程之外——三种"没有目标"
    [InlineData(2, "", false, Ground)]
    [InlineData(2, "", false, Air)]
    [InlineData(5, "", false, Ground)]
    [InlineData(5, "", false, Air)]
    [InlineData(2, "450,100,0;500,101,0", true, Ground)]
    [InlineData(2, "450,100,0;500,101,0", true, Air)]
    [InlineData(5, "450,100,0;500,101,0", true, Ground)]
    [InlineData(5, "450,100,0;500,101,0", true, Air)]
    [InlineData(2, "850,100,0;900,100,0", false, Ground)]
    [InlineData(2, "850,100,0;900,100,0", false, Air)]
    [InlineData(2, "", false, JumpOnly)]
    [InlineData(5, "", false, JumpOnly)]
    [InlineData(2, "450,105,130;500,101,0", true, JumpOnly)]
    [InlineData(5, "450,120,110;500,101,0", true, JumpOnly)]
    [InlineData(2, "850,100,0;900,100,100", false, JumpOnly)]
    public void AnArmedGunnerWithNothingToAimAtIsStepForStepTheSameAsTheNoTargetDefault(int job, string monsters, bool friendly, int script)
    {
        var runs = new List<string>[2];
        var fired = new long[2];
        for (int variant = 0; variant < 2; variant++)
        {
            RoomCombatSession s = _worlds.Build(job, 0, monsters);
            if (friendly)
            {
                foreach (MonsterActor m in s.Monsters)
                {
                    m.SetActTeam(0);
                }
            }
            if (variant == 1)
            {
                UseDefaults(s);
            }
            runs[variant] = Play(s, script);
            fired[variant] = s.HeroShotsFired;
        }

        Assert.Equal(runs[1], runs[0]);
        Assert.True(fired[0] >= 4 && fired[0] == fired[1], $"前提:确实打出过子弹(地面链 4 发、跳射再加):{fired[0]}/{fired[1]}");
    }

    [Theory]
    // 反过来:怪物敌对、在锥里 → 指纹与缺省实现不同(证明这份指纹看得见瞄准,上面的"相等"不是空转)
    [InlineData(2, "450,125,0", Ground)]
    [InlineData(5, "450,125,0", Ground)]
    [InlineData(2, "450,105,130", JumpOnly)]
    [InlineData(5, "450,120,110", JumpOnly)]
    public void AnArmedGunnerWithAHostileTargetInTheConeDiffersFromTheDefault(int job, string monsters, int script)
    {
        var runs = new List<string>[2];
        for (int variant = 0; variant < 2; variant++)
        {
            RoomCombatSession s = _worlds.Build(job, 0, monsters);
            if (variant == 1)
            {
                UseDefaults(s);
            }
            runs[variant] = Play(s, script);
        }

        Assert.NotEqual(runs[1], runs[0]);
    }

    // ------------------------------------------------------------------ (4) 换件口照常换:整数原样进子弹

    private sealed class FixedGroundAim : IGroundShotAim
    {
        private readonly GroundStanceChoice _choice;

        public FixedGroundAim(GroundStanceChoice choice)
        {
            _choice = choice;
        }

        public List<(bool Finisher, int DirX, int DirY)> Asked { get; } = new List<(bool, int, int)>();

        public List<GroundShotRelease> Releases { get; } = new List<GroundShotRelease>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            Asked.Add((finisher, dirX, dirY));
            return _choice;
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Releases.Add(release);
        }
    }

    private sealed class FixedAirAim : IAirShotAim
    {
        private readonly double _pitch;
        private readonly double _yaw;

        public FixedAirAim(double pitch, double yaw)
        {
            _pitch = pitch;
            _yaw = yaw;
        }

        public int Asked { get; private set; }

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            Asked++;
            return _pitch;
        }

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            Asked++;
            return _yaw;
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
        }
    }

    [Fact]
    public void ACustomGroundAimDrivesTheChainAndItsIntegersGoIntoTheBulletsUnclampedAndUnrounded()
    {
        // 自动瞄准内部夹 ±4,换件口之后的整数不再夹(会话与子弹只相加):(上, +9, −9) 原样进四发子弹,最终偏航 = 0 + 9、最终俯仰 = 0 − 9
        RoomCombatSession s = _worlds.Build(2, 0, "");
        var aim = new FixedGroundAim(new GroundStanceChoice(GroundStance.Up, 9, -9));
        s.GroundShotAim = aim;
        var rig = new GunnerAimKit.GroundRig(s);                                               // 间谍包住它,照样转交

        rig.Run(110);

        Assert.Equal(new[] { (false, 0, 0), (false, 0, 0), (false, 0, 0), (true, 0, 0) }, aim.Asked.ToArray());
        Assert.Equal(4, rig.Fired.Count);
        Assert.All(rig.Fired, f =>
        {
            Assert.Equal((9.0, -9.0), (f.Shot.YawCorrectionDegrees, f.Shot.PitchCorrectionDegrees));
            Assert.Equal((f.Shot.Template.YawDegrees + 9.0, f.Shot.Template.PitchDegrees - 9.0), (f.Shot.YawDegrees, f.Shot.LaunchPitchDegrees));
        });
        Assert.All(aim.Releases, r => Assert.Equal((9, -9, GroundStance.Up), (r.YawCorrection, r.PitchCorrection, r.Stance)));
    }

    private sealed class CountingGroundAim : IGroundShotAim
    {
        public int Calls { get; private set; }

        public List<GroundShotRelease> Releases { get; } = new List<GroundShotRelease>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            Calls++;
            return new GroundStanceChoice(GroundStance.Up, Calls, 10 * Calls);          // 第 n 次选择:偏航 n、俯仰 10n(每次都不同)
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Releases.Add(release);
        }
    }

    [Fact]
    public void AReleaseCarriesItsOwnSelectionEvenWhenTheNextSelectionIsMadeInTheSameStep()
    {
        // 发间隔为 0 的方案(tB = tA):放行之后立刻可以接下一发,下一发的"选并存"与这一发的放行落在同一步里——
        // 这时主角的存值已经是下一次选择的值了;开火必须读放行那一刻拍下的快照,不能读存值(放行快照存在的意义)
        RoomCombatSession s = _worlds.Build(2, 0, "");
        GroundShotPlanProvider original = s.Hero.GroundShotPlanSource;
        s.Hero.GroundShotPlanSource = h =>
        {
            GroundShotPlan p = original(h);
            return p == null ? null : new GroundShotPlan(p.BurstLength, p.DelayMs, 0, p.SwingPermille, p.ReloadPermille);
        };
        var aim = new CountingGroundAim();
        s.GroundShotAim = aim;
        var rig = new GunnerAimKit.GroundRig(s);                                               // 间谍包住它,照样转交

        rig.Run(110);

        Assert.Equal(4, aim.Calls);                                                            // 三发连发 + 终结弹,各选一次
        Assert.Equal(4, rig.Fired.Count);
        Assert.Equal(4, aim.Releases.Count);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal((i + 1, 10 * (i + 1)), (aim.Releases[i].YawCorrection, aim.Releases[i].PitchCorrection));                // 第 i 发读的是第 i 次选择的值
            Assert.Equal(((double)(i + 1), 10.0 * (i + 1)), (rig.Fired[i].Shot.YawCorrectionDegrees, rig.Fired[i].Shot.PitchCorrectionDegrees));
        }
    }

    [Fact]
    public void ACustomAirAimDrivesTheJumpShotAndItsNumbersGoIntoTheBulletUnclamped()
    {
        // 缺省装配的自动瞄准换成固定返回 (俯仰 −7.5, 偏航 12.25) 的实现:子弹的修正就是这两个数(不夹、不取整),最终角 = .ptl 基准角 + 修正
        RoomCombatSession s = _worlds.Build(2, 2, "");                                         // 枪 2:跳射 .ptl 的基准俯仰 +30
        var aim = new FixedAirAim(-7.5, 12.25);
        s.AirShotAim = aim;
        var rig = new GunnerAimKit.JumpRig(s);                                                 // 间谍包住它,照样转交

        rig.Run(60);

        Assert.Equal(6, aim.Asked);                                                            // 三发各问一次俯仰、一次水平
        Assert.Equal(3, rig.Air.Count);
        Assert.All(rig.Air, a =>
        {
            Assert.Equal((12.25, -7.5), (a.Shot.YawCorrectionDegrees, a.Shot.PitchCorrectionDegrees));
            Assert.Equal((a.Shot.Template.YawDegrees + 12.25, GunShots.PitchDegrees[2] - 7.5), (a.Shot.YawDegrees, a.Shot.LaunchPitchDegrees));
        });
    }

    // ------------------------------------------------------------------ (5) 直接问控制器、还没有发射器配方(链没起、方案没摆下)

    [Fact]
    public void AskedDirectlyBeforeAnyChainTheControllerHasNoBasePitchesSoTheAnswerIsUndecidedWhichMeansUpWithNoCorrections()
    {
        // 链没起过:两个基准俯仰都是 null(不是 0);房里有一只地上的怪与一只悬在 60 的怪,基准俯仰若被当成 0,上查询与下查询都能找到它们(修正不为 0)
        RoomCombatSession s = _worlds.Build(2, 0, "450,100,0;450,100,60");
        var controller = (GunnerAimController)s.GroundShotAim;
        Assert.Null(s.GroundUpBasePitch);
        Assert.Null(s.GroundDownBasePitch);

        GroundStanceChoice none = controller.ChooseStance(s.Hero, 0, 0, false);         // 上下都试、两个发射器都没有 → 未定 → 按上,修正 0
        GroundStanceChoice forward = controller.ChooseStance(s.Hero, 1, 0, true);       // 朝向方向键:只试上 → 上
        GroundStanceChoice down = controller.ChooseStance(s.Hero, 0, 1, false);         // 只按 ↓:只试下 → 下(没有下射发射器,修正 0)

        Assert.Equal((GroundStance.Up, 0, 0), (none.Stance, none.YawCorrection, none.PitchCorrection));
        Assert.Equal((GroundStance.Up, 0, 0), (forward.Stance, forward.YawCorrection, forward.PitchCorrection));
        Assert.Equal((GroundStance.Down, 0, 0), (down.Stance, down.YawCorrection, down.PitchCorrection));
    }

    [Fact]
    public void AskedDirectlyBeforeAnyJumpTheControllerHasNoBasePitchSoThereIsNothingToAim()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "390,105,130");
        var controller = (GunnerAimController)s.AirShotAim;
        Assert.Null(s.JumpBasePitch);                                                   // 前提:没有跳射发射器,基准俯仰是 null(不是 0)
        var table = new List<GunnerAimTarget>();
        s.FillAimTargets(table);
        var release = new AirShotRelease(1, 1, 0, 338.0, 100.0, 130.0);
        Assert.True(GunnerAutoAim.FindTarget(table, true, 338, 100, 130, 0, GunnerAutoAim.NoBest).Found);   // 前提:基准俯仰若被当成 0,这只怪就找得到(修正不为 0)

        double pitch = controller.PitchCorrectionDegrees(s.Hero, release);
        double yaw = controller.YawCorrectionDegrees(s.Hero, release);

        Assert.Equal((0.0, 0.0), (pitch, yaw));
    }
}
