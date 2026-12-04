using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手的地面开枪链在战斗会话里(M3a 的 B 会话一侧、C、E):站立时按攻击键,会话按武器的 [sub type] 在资料表里取行、问出上射与下射两份子弹配方与节奏方案(门控),
/// 主角走 5 步链;每次"放行"(连发的 tA、终结弹的 tA)从枪口生成一颗子弹(性别 × 上/下姿势的出生点,终结弹再加一份偏移)、放枪声(连发 A、终结弹 B);
/// 门控缺一条(没武器、没行、上射或下射读不出、整数不全、五个动作缺一、不是枪手档案)就仍是近战普攻,一字不变。
/// <para>
/// 数据全是合成的(<see cref="GunShots"/>、<see cref="GunShotSpec.WithGroundChain"/>):第 k 把枪的连发长度 5 / 4 / 6 / 2 / 7、开火延迟 40 / 30 / 50 / 60 / 20、间隔 60 / 50 / 70 / 80 / 40、
/// 换弹基数 1000 / 500 / 800 / 400 / 1000、挥击基数 1000 / 500 / 800 / 2000 / 1250;上射 .ptl 速度 1000 / 900 / 800 / 700 / 600、俯仰 0 / 10 / 0 / 20 / 0,
/// 下射速度 500 / 450 / 400 / 350 / 300、俯仰 −30 / −40 / −30 / −45 / −30,寿命都是 600 毫秒。主角站在 (300, 100) 朝右,攻速属性 S 缺省 1000(倍率 1.0)。
/// 手算的底稿(第 0 把枪,男性,链时间轴同 <see cref="GroundShotSequenceTests"/>):每 10 毫秒一步,第 0 步按下(按住则一直按着),
/// 放行在第 23、33、43 步(三发连发)与第 103 步(终结弹);出生那一步子弹已经飞了第一段(10 毫秒);男性上射出生点 (47, 0, 119)、下射 (44, 0, 90),
/// 终结弹再加上射 (38, −7)、下射 (34, −5);女性上射 (45, 0, 104)、下射 (41, 0, 79),终结弹再加上射 (46, −6)、下射 (46, −5)。
/// </para>
/// </summary>
public class GroundShotSessionTests
{
    private static readonly double Cos30 = Math.Cos(30.0 * Math.PI / 180.0);

    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon, params int[] monsterXs)
    {
        return w.CreateSession(weapon == null ? w.NewHero() : w.NewHeroWearing(weapon), false, monsterXs);
    }

    private static List<string> Log(RoomCombatSession s)
    {
        var log = new List<string>();
        s.DrainGunShotLog(log);
        return log;
    }

    private readonly record struct Snap(int Step, long Fired, int Flying, HeroMotion Motion, GroundShotStep Gs, bool Active, int Hits, int ShotHits, double X, double Z, bool FacingLeft, string File);

    /// <summary>每一步的输入:默认只在第 0 步按一下攻击键(边沿)、攻击键不按着。</summary>
    private sealed class Keys
    {
        public Func<int, bool> Press = i => i == 0;
        public Func<int, bool> Held = _ => false;
        public Func<int, bool> Jump = _ => false;
        public Func<int, int> DirX = _ => 0;
        public Func<int, int> DirY = _ => 0;
    }

    /// <summary>第 0 步按下并一直按着攻击键。</summary>
    private static Keys Hold()
    {
        return new Keys { Held = _ => true };
    }

    private sealed class Rig
    {
        public readonly RoomCombatSession S;
        public readonly List<Snap> Log = new List<Snap>();

        /// <summary>每一步放出来的枪声(<c>gs_fire_</c> 开头的标签):步号与标签。</summary>
        public readonly List<(int Step, string Key)> Fire = new List<(int, string)>();

        /// <summary>上面每一条枪声的种类(与 <see cref="Fire"/> 一一对应)。</summary>
        public readonly List<SoundCueKind> FireKinds = new List<SoundCueKind>();

        private int _step = -1;

        public Rig(RoomCombatSession s)
        {
            S = s;
        }

        public Snap Step(int dirX, int dirY, bool press, bool jump, bool held)
        {
            _step++;
            S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            S.Update(10, dirX, dirY, press, jump);
            var cues = new List<SoundCue>();
            S.DrainSounds(cues);
            foreach (SoundCue c in cues)
            {
                if (c.Key != null && c.Key.StartsWith("gs_fire_"))
                {
                    Fire.Add((_step, c.Key));
                    FireKinds.Add(c.Kind);
                }
            }
            TownHero h = S.Hero;
            var snap = new Snap(_step, S.HeroShotsFired, S.HeroShots.Count, h.Motion, h.GroundShotStep, h.GroundShotActive, S.Hits, S.HeroShotHits, h.X, h.Z, h.FacingLeft, h.AttackMotionFile);
            Log.Add(snap);
            return snap;
        }

        public void Run(int steps, Keys keys = null)
        {
            keys ??= new Keys();
            int start = _step + 1;
            for (int i = start; i < start + steps; i++)
            {
                Step(keys.DirX(i), keys.DirY(i), keys.Press(i), keys.Jump(i), keys.Held(i));
            }
        }
    }

    private static List<int> FireSteps(Rig rig)
    {
        var steps = new List<int>();
        long previous = 0;
        foreach (Snap s in rig.Log)
        {
            if (s.Fired > previous)
            {
                steps.Add(s.Step);
            }
            previous = s.Fired;
        }
        return steps;
    }

    // ------------------------------------------------------------------ 开枪:位置、朝向、枪声、配方

    [Fact]
    public void HoldingTheKeyFiresThreeBurstShotsThenTheFinisherFromTheMuzzleAndPlaysSoundAThenB()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(24, Hold());                                            // 第 0 到 23 步:第 23 步放行第一发

        Assert.Equal(1, s.HeroShotsFired);
        HeroProjectile b1 = Assert.Single(s.HeroShots);
        Assert.Equal(0, b1.Gun);
        Assert.False(b1.FacingLeft);
        Assert.Equal(10, b1.AgeMs);                                     // 放行那一步子弹已经飞了第一段
        Assert.Equal(300 + 47 + 10, b1.X, 6);                           // 男性上射出生点前移 47 + 第一段 10(上射速度 1000 像素/秒 × 0.01 秒,俯仰 0)
        Assert.Equal(100, b1.Y, 6);
        Assert.Equal(119, b1.Z, 6);                                     // 男性上射出生点高度 119;俯仰 0,第一段没有升降
        Assert.Equal(GunShots.UpPtl(0), b1.Template.Flight.Particle.Path);
        Assert.Equal(new[] { (23, GunShots.FireSoundA(0)) }, rig.Fire);

        rig.Run(80, Hold());                                            // 到第 103 步

        Assert.Equal(new[] { 23, 33, 43, 103 }, FireSteps(rig));
        Assert.Equal(new[] { GunShots.FireSoundA(0), GunShots.FireSoundA(0), GunShots.FireSoundA(0), GunShots.FireSoundB(0) }, rig.Fire.Select(f => f.Key).ToArray());
        Assert.Equal(new[] { 23, 33, 43, 103 }, rig.Fire.Select(f => f.Step).ToArray());
        // 终结弹:男性上射出生点再加 (38, −7) = (85, 112);前三发寿命 600 毫秒已经到了、消失
        HeroProjectile finisher = Assert.Single(s.HeroShots);
        Assert.Equal(10, finisher.AgeMs);
        Assert.Equal(300 + 85 + 10, finisher.X, 6);
        Assert.Equal(112, finisher.Z, 6);
        Assert.Equal(GunShots.UpPtl(0), finisher.Template.Flight.Particle.Path);
        Assert.Equal(4, s.HeroShotsFired);
    }

    [Fact]
    public void TheDownStanceUsesTheDownBulletAndTheDownMuzzle()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);
        var keys = new Keys { Held = _ => true, DirY = i => i == 0 ? 0 : 1 };       // 起手之后一直按着 ↓:连发与终结弹都用下射

        rig.Run(24, keys);

        // 男性下射出生点 (44, 0, 90);下射 .ptl 速度 500、俯仰 −30°:每步水平 500 × cos 30° × 0.01、竖直 500 × sin(−30°) × 0.01 = −2.5
        HeroProjectile b1 = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.DownPtl(0), b1.Template.Flight.Particle.Path);
        Assert.Equal(GunShots.GroundDownPitch[0], b1.Template.PitchDegrees);
        Assert.Equal(300 + 44 + 5.0 * Cos30, b1.X, 6);
        Assert.Equal(90 - 2.5, b1.Z, 6);
        rig.Run(80, keys);
        // 终结弹:男性下射再加 (34, −5) = (78, 85)
        HeroProjectile finisher = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.DownPtl(0), finisher.Template.Flight.Particle.Path);
        Assert.Equal(300 + 78 + 5.0 * Cos30, finisher.X, 6);
        Assert.Equal(85 - 2.5, finisher.Z, 6);
        Assert.Equal(new[] { 23, 33, 43, 103 }, FireSteps(rig));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFemaleGunnerUsesTheFemaleMuzzleTheFemaleRatesAndItsOwnTimeline(bool down)
    {
        // 女性档案(职业 5):开火延迟 × 0.75 → tA = 30、间隔 × 0.75 → 45(tB = 75),挥击速度 × 1.25 = 1250(挥击 1 = 160 毫秒),换弹 1000;
        // 手算:第 15 步进第一发,第 18 步放行;第 23 步 tB(余 5 毫秒带进下一发),第 26 步放行;第 30 步 tB,第 33 步放行;第 38 步 tB 进挥击 2(400 毫秒、余 5),
        // 第 78 步进终结弹(余 5),第 81 步放行
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 5);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);
        var keys = new Keys { Held = _ => true, DirY = i => i == 0 || !down ? 0 : 1 };

        rig.Run(19, keys);                                              // 第 0 到 18 步

        Assert.Equal(new[] { 18 }, FireSteps(rig));
        HeroProjectile b1 = Assert.Single(s.HeroShots);
        if (down)
        {
            Assert.Equal(300 + 41 + 5.0 * Cos30, b1.X, 6);              // 女性下射 (41, 0, 79)
            Assert.Equal(79 - 2.5, b1.Z, 6);
        }
        else
        {
            Assert.Equal(300 + 45 + 10, b1.X, 6);                       // 女性上射 (45, 0, 104)
            Assert.Equal(104, b1.Z, 6);
        }
        rig.Run(63, keys);                                              // 到第 81 步

        Assert.Equal(new[] { 18, 26, 33, 81 }, FireSteps(rig));
        Assert.Equal(new[] { GunShots.FireSoundA(0), GunShots.FireSoundA(0), GunShots.FireSoundA(0), GunShots.FireSoundB(0) }, rig.Fire.Select(f => f.Key).ToArray());
        // 第 81 步还在飞的有三颗(第一颗 600 毫秒寿命第 77 步就到点消失了):第 26 步的那颗飞了 560 毫秒、第 33 步的 490、终结弹 10
        Assert.Equal(new double[] { 560, 490, 10 }, s.HeroShots.Select(b => b.AgeMs).ToArray());
        HeroProjectile finisher = s.HeroShots[s.HeroShots.Count - 1];
        if (down)
        {
            Assert.Equal(300 + 87 + 5.0 * Cos30, finisher.X, 6);        // 女性下射再加 (46, −5) = (87, 74)
            Assert.Equal(74 - 2.5, finisher.Z, 6);
        }
        else
        {
            Assert.Equal(300 + 91 + 10, finisher.X, 6);                 // 女性上射再加 (46, −6) = (91, 98)
            Assert.Equal(98, finisher.Z, 6);
        }
    }

    [Fact]
    public void FacingLeftTheBulletsFlyLeftFromTheMirroredMuzzle()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);
        var keys = new Keys { Held = _ => true, DirX = i => i == 0 ? -1 : 0 };      // 起手那一步按着 ←:转向左

        rig.Run(24, keys);

        HeroProjectile b1 = Assert.Single(s.HeroShots);
        Assert.True(s.Hero.FacingLeft);
        Assert.True(b1.FacingLeft);
        Assert.Equal(300 - 47 - 10, b1.X, 6);
        rig.Run(1, keys);
        Assert.Equal(300 - 47 - 20, b1.X, 6);
        rig.Run(79, keys);
        HeroProjectile finisher = Assert.Single(s.HeroShots);
        Assert.Equal(300 - 85 - 10, finisher.X, 6);
    }

    [Theory]
    [InlineData(0, new[] { 23, 33, 43, 103 })]
    [InlineData(1, new[] { 42, 50, 158 })]
    [InlineData(2, new[] { 29, 41, 53, 65, 140 })]
    [InlineData(3, new[] { 15, 54 })]
    [InlineData(4, new[] { 17, 23, 29, 35, 41, 87 })]
    public void EachWeaponSubTypeSelectsItsOwnRowForTheTimelineTheBulletRecipeAndTheSound(int k, int[] expectedFires)
    {
        // 手算(男性、S = 1000):挥击 1 = 200 ÷ (挥击基数 ÷ 1000) 毫秒,连发长度 B 的普通发 = max(1, B − 2) 发,末发的 tB 进挥击 2(500 ÷ 同一速度),终结弹 tA 放行
        //   0:挥击 200、tA 40、tB 100:连发进入 19、29、39,放行 23、33、43;挥击 2 从第 49 步起 500 毫秒;终结弹 99 进入,放行 103
        //   1:挥击 400、tA 30、tB 80、B = 4(2 发):进入 39、47,放行 42、50;挥击 2 从第 55 步起 1000 毫秒;终结弹 155 进入,放行 158
        //   2:挥击 250、tA 50、tB 120、B = 6(4 发):进入 24、36、48、60,放行 29、41、53、65;挥击 2 从第 72 步起 625 毫秒;终结弹 135 进入(余 5),放行 140
        //   3:挥击 100、tA 60、tB 140、B = 2(仍是 1 发,至少 1 发):进入 9,放行 15;挥击 2 从第 23 步起 250 毫秒;终结弹 48 进入,放行 54
        //   4:挥击 160、tA 20、tB 60、B = 7(5 发):进入 15、21、27、33、39,放行 17、23、29、35、41;挥击 2 从第 45 步起 400 毫秒;终结弹 85 进入,放行 87
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[k]);
        var rig = new Rig(s);

        rig.Run(expectedFires[0] + 1, Hold());

        HeroProjectile first = Assert.Single(s.HeroShots);
        Assert.Equal(k, first.Gun);
        Assert.Equal(GunShots.GroundUpSpeed[k], first.Template.Speed);
        Assert.Equal(GunShots.GroundUpPitch[k], first.Template.PitchDegrees);
        Assert.Equal(GunShots.GroundLifeMs, first.Template.LifeMs);
        Assert.Equal(GunShots.UpPtl(k), first.Template.Flight.Particle.Path);
        Assert.Equal(GunShots.Bonus[k], first.Strike.DamageBonus);
        Assert.Equal(new[] { GunShots.FireSoundA(k) }, rig.Fire.Select(f => f.Key).ToArray());

        rig.Run(200, Hold());

        Assert.Equal(expectedFires, FireSteps(rig).Take(expectedFires.Length));
        // 最后一发是终结弹:声音 B,其余是连发的声音 A
        Assert.Equal(GunShots.FireSoundB(k), rig.Fire[expectedFires.Length - 1].Key);
        Assert.All(rig.Fire.Take(expectedFires.Length - 1), f => Assert.Equal(GunShots.FireSoundA(k), f.Key));
    }

    [Fact]
    public void ABulletWhoseObjectHasNoAttackInfoTakesTheAirAttacksOwnStrike()
    {
        // "后备"枪的上射与下射 .ptl 都指向没有 [attack info] 的被动对象:地面子弹与空中序列的子弹一样,沿用角色脚本里空中攻击自己的攻击信息
        // (加成 JumpAttackBonus,与五把标准枪的都不同);读不到才用后备,所以标准枪的子弹仍是各自 .atk 里的加成
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGunGroundFallback);
        var rig = new Rig(s);

        rig.Run(24, Hold());                                            // 行与第 0 把标准枪同形:第 23 步放行第一发

        HeroProjectile first = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.FallbackPtl, first.Template.Flight.Particle.Path);
        Assert.Equal(GunShots.JumpAttackBonus, first.Strike.DamageBonus);
        Assert.DoesNotContain(GunShots.JumpAttackBonus, GunShots.Bonus);
    }

    [Fact]
    public void TheReleaseHandedToTheAimNamesTheWornGunsSubType()
    {
        // 第 3 把枪(连发长度 2:只有 1 发普通发):放行在第 15 步;FakeAim 缺省选下姿势。交给瞄准的放行信息与子弹上的枪种都是 3(不是缺省的 0)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[3]);
        var aim = new FakeAim();
        s.GroundShotAim = aim;
        var rig = new Rig(s);

        rig.Run(16, Hold());

        Assert.Equal(new[] { (GroundShotStep.Burst, GroundStance.Down, 2, 3) }, aim.Released);
        (GroundShotRelease release, HeroProjectile shot) = Assert.Single(aim.Fired);
        Assert.Equal(3, release.Gun);
        Assert.Equal(3, shot.Gun);
    }

    [Fact]
    public void TheGunshotsAreEffectCuesNotVoiceCues()
    {
        // 整轮链放出四声枪声(三发连发 A、终结弹 B),种类都是普通音效:语音那一类同一角色不叠放,会把连发的声音吞掉
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(110, Hold());

        Assert.Equal(4, rig.Fire.Count);
        Assert.All(rig.FireKinds, k => Assert.Equal(SoundCueKind.Effect, k));
    }

    [Fact]
    public void TheAttackSpeedScalesTheWholeGroundChainThroughTheRowFormulas()
    {
        // 攻速属性 S = 2000(倍率 0.5):tA = 20、间隔 30(tB = 50),挥击速度 2000、换弹速度 2000;手算:第 9 步进第一发,放行 11;第 14 步 tB 续发,放行 16;第 19 步,放行 21;
        // 第 24 步 tB 进挥击 2(250 毫秒),第 49 步进终结弹,第 51 步放行
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChainAndAttackSpeed(2000), 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(55, Hold());

        Assert.Equal(2000, s.HeroAttackSpeed);
        Assert.Equal(new[] { 11, 16, 21, 51 }, FireSteps(rig));
    }

    [Fact]
    public void ASingleTapFiresOneShotAndTheTailEndsTheChain()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(120);

        Assert.Equal(new[] { 23 }, FireSteps(rig));
        Assert.Equal(new[] { (23, GunShots.FireSoundA(0)) }, rig.Fire);
        Assert.Equal((GroundShotStep.Burst, true), (rig.Log[53].Gs, rig.Log[53].Active));
        Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest), (rig.Log[54].Gs, rig.Log[54].Active, rig.Log[54].Motion));
        Assert.Equal(1, s.HeroShotsFired);
    }

    [Fact]
    public void TheBulletsOfTheChainFlyExpireAndLogLikeAnyOtherShot()
    {
        // 只点一下:第 23 步出生,寿命 600 毫秒(第 82 步到点消失);脱敏日志一行,没打中东西 hit=0
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(82);

        Assert.Single(s.HeroShots);
        Assert.Empty(Log(s));
        rig.Run(1);
        Assert.Empty(s.HeroShots);
        List<string> log = Log(s);
        Assert.Equal(new[] { RoomCombatSession.GunShotLogLine(2, 0, false, false) }, log);
        Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=0 hit=0 air=0", log[0]);        // 地面开枪链的子弹 air=0(空中序列的是 air=1)
    }

    [Fact]
    public void GroundAndAirBulletsOfOneSessionAreToldApartByTheAirFieldInTheLog()
    {
        // 先在地面点一下(第 23 步放行,第 82 步到寿命没打中:air=0);第 100 步起跳、第 112 步在空中按攻击键(空中序列一发,没打中:air=1);行按子弹消失的先后
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(100);
        for (int i = 0; i < 200; i++)
        {
            rig.Step(0, 0, i == 12, i == 0, false);
        }

        Assert.Equal(2, s.HeroShotsFired);
        Assert.Empty(s.HeroShots);
        Assert.Equal(new[] { RoomCombatSession.GunShotLogLine(2, 0, false, false), RoomCombatSession.GunShotLogLine(2, 0, false, true) }, Log(s));
    }

    // ------------------------------------------------------------------ 命中:挥击的近战框、射击步没有近战框、子弹打怪

    [Fact]
    public void TheFirstSwingStillHitsWithItsMeleeBoxInTheMiddleFrameAndTheBulletsComeAfter()
    {
        // 怪物站在 (360, 100) 朝着主角(朝左),受击框镜像成 x ∈ [330, 370]:挥击 1 的第 1 帧(第 9 步)带攻击框 x ∈ [320, 380],打中怪物;这时还没有子弹
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0], 360);
        var rig = new Rig(s);

        rig.Run(12, Hold());

        Assert.Equal(0, rig.Log[8].Hits);
        Assert.Equal((1, 0, 0L), (rig.Log[9].Hits, rig.Log[9].ShotHits, rig.Log[9].Fired));
        Assert.False(s.Monsters[0].IsAlive);
    }

    [Fact]
    public void TheShootingStepsHaveNoMeleeBoxSoOnlyTheBulletHitsAMonsterInsideTheAnimationsBox()
    {
        // 怪物站在 (420, 100) 朝着主角(朝左),受击框镜像成 x ∈ [390, 430]:挥击 1 的框 x ∈ [320, 380] 够不着;连发 A 上射的动画里有虚构的宽框 x ∈ [320, 460],
        // 如果射击步还认动画里的框,第 23 步(帧 1)它会先被近战打死(近战判定在子弹之前),子弹就一发也打不到;没有近战框,只有第一发子弹打中:
        // 第 26 步子弹飞了第 4 段(x = 347 + 40 = 387,框 x ∈ [379, 395]),第 25 步 x = 377(框到 385)还够不着
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0], 420);
        s.GroundShotAim = DefaultGroundShotAim.Instance;                           // M3b-2b:这条测的是"射击步没有近战框",弹道要固定成不瞄准的缺省(上射、修正 0);自动瞄准下姿势与角度会跟着怪物变(旧断言改写表)
        var rig = new Rig(s);

        rig.Run(40, Hold());

        Assert.Equal((0, 0), (rig.Log[25].ShotHits, rig.Log[25].Hits));
        Assert.Equal((1, 1), (rig.Log[26].ShotHits, rig.Log[26].Hits));
        Assert.False(s.Monsters[0].IsAlive);
        Assert.Equal((1, 1), (s.HeroShotHits, s.Hits));
        Assert.Equal(new[] { RoomCombatSession.GunShotLogLine(2, 0, true, false) }, Log(s));      // 打中就消失的那颗:hit=1 air=0
    }

    // ------------------------------------------------------------------ 门控:缺一条就是近战普攻

    private static void AssertMeleeOnly(RoomCombatSession s, bool swingEnds = true)
    {
        var rig = new Rig(s);
        rig.Run(80, Hold());                                                       // 按住攻击键 800 毫秒:没有边沿,只有第 0 步的那一下近战
        Assert.All(rig.Log, x => Assert.False(x.Active));
        Assert.All(rig.Log, x => Assert.Equal(GroundShotStep.None, x.Gs));
        Assert.Equal(0, s.HeroShotsFired);
        Assert.Empty(rig.Fire);
        Assert.Contains(rig.Log, x => x.Motion == HeroMotion.Attack && x.File == "attack1.ani");
        if (swingEnds)
        {
            Assert.Equal(HeroMotion.Rest, rig.Log[79].Motion);                      // 枪手档案的近战占位:一击放完就回站立,键按着也不再起新一击(近战只认边沿)
        }
    }

    private static void AssertChainRuns(RoomCombatSession s)
    {
        var rig = new Rig(s);
        rig.Run(24, Hold());
        Assert.Equal(1, s.HeroShotsFired);
        Assert.Equal(GroundShotStep.Burst, rig.Log[23].Gs);
    }

    [Fact]
    public void WithoutAWeaponTheGroundAttackIsTheMeleeSwing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        AssertMeleeOnly(Gunner(w, null));
        AssertChainRuns(Gunner(w, w.Fx.ShotGuns[0]));
    }

    [Fact]
    public void AWeaponWhoseSubTypeHasNoRowInTheTableIsTheMeleeSwing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        AssertMeleeOnly(Gunner(w, w.Fx.GunNoConst));
        AssertChainRuns(Gunner(w, w.Fx.ShotGuns[0]));
    }

    [Theory]
    [InlineData(GunShots.GroundNoDownSubType)]
    [InlineData(GunShots.GroundNoUpSubType)]
    [InlineData(GunShots.GroundShortRowSubType)]
    [InlineData(GunShots.GroundEmptyUpSlotSubType)]
    [InlineData(GunShots.GroundEmptyDownSlotSubType)]
    public void ARowMissingTheUpOrDownBulletOrAnIntegerIsTheMeleeSwing(int subType)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        AssertMeleeOnly(Gunner(w, w.Fx.GroundGateGuns[subType]));
        AssertChainRuns(Gunner(w, w.Fx.ShotGuns[0]));
    }

    [Fact]
    public void WithoutTheFiveGroundMotionsInTheCharacterScriptTheGroundAttackIsTheMeleeSwing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        AssertMeleeOnly(Gunner(w, w.Fx.ShotGuns[0]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AnyOneUnreadableGroundMotionIsEnoughForTheMeleeSwing(int etcIndex)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(etcIndex), 2);
        AssertMeleeOnly(Gunner(w, w.Fx.ShotGuns[0]));
    }

    [Fact]
    public void ASwordsmanProfileWearingAGunKeepsTheMeleeSwing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 0);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);

        Assert.Null(s.Hero.GroundShotPlanSource);
        AssertMeleeOnly(s, swingEnds: false);                           // 鬼剑士的攻击动画收招规则是原来的,这里只看:没链、没子弹
    }

    [Fact]
    public void AProfileSwappedToANonGunnerAfterInstallingKeepsTheMeleeSwing()
    {
        // 装好之后档案换成鬼剑士的:地面链的委托还挂在主角上,问到会话时门控要自己判"不是枪手",仍是近战普攻(没链、没子弹)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        Assert.NotNull(s.Hero.GroundShotPlanSource);

        s.UseJobProfile(JobCombatProfile.For(0));

        AssertMeleeOnly(s, swingEnds: false);
    }

    [Fact]
    public void TakingTheBulletDataAwayAfterInstallingKeepsTheMeleeSwing()
    {
        // 装好之后子弹数据撤掉(装 null):委托还挂着,门控要自己判"没有数据",仍是近战普攻
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        Assert.NotNull(s.Hero.GroundShotPlanSource);

        s.UseHeroShots(null);

        AssertMeleeOnly(s);
    }

    [Fact]
    public void InstallingTheBulletDataAgainDoesNotReplayTheReleasesTheHeroAlreadyMade()
    {
        // 装上子弹数据时把"已处理的放行数"对到主角当前的值:主角已经放行过一次,再装一遍,那一次不能被当成新的又开一枪
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);
        rig.Run(24, Hold());
        Assert.Equal(1, s.HeroShotsFired);

        s.UseHeroShots(new GameData(new PvfScriptSource(w.Assets.Pvf)));            // 与宿主造会话时同一种读法
        rig.Run(5, Hold());

        Assert.Equal(1, s.HeroShotsFired);
        Assert.Single(s.HeroShots);
    }

    [Fact]
    public void TheGroundChainAndTheAirShotCoexistAndTheJumpAttackStaysAnAirSequence()
    {
        // 同一个世界里:起跳后在空中按攻击键仍是 G-2b 的空中序列(第 12 步按,第 25 步放行,跳射 .ptl 的子弹),地面链不插手
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        for (int i = 0; i < 26; i++)
        {
            rig.Step(0, 0, i == 12, i == 0, false);
        }

        Assert.Equal(1, s.HeroShotsFired);
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.JumpPtl(0), shot.Template.Flight.Particle.Path);
        Assert.All(rig.Log, x => Assert.False(x.Active));
        Assert.Equal(HeroAttackKind.Jump, s.Hero.AttackKind);
    }

    // ------------------------------------------------------------------ 取消规则

    [Fact]
    public void TheJumpKeyDoesNotJumpAndOnlyDisablesTheHeldContinue()
    {
        // 按着键,第 22 步按跳跃键:不起跳(高度一直是 0)、第二发续不上,第 54 步回站立,第 55 步起新一轮(第 78 步放行)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(80, new Keys { Held = _ => true, Jump = i => i == 22 });

        Assert.Equal(new[] { 23, 78 }, FireSteps(rig));
        Assert.All(rig.Log, x => Assert.Equal(0.0, x.Z));
        Assert.All(rig.Log.Take(54), x => Assert.Equal(HeroMotion.Attack, x.Motion));
        Assert.Equal(HeroMotion.Rest, rig.Log[54].Motion);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void DirectionKeysInTheChainNeitherMoveNorTurnTheHero(int dirX)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(142, new Keys { Held = _ => true, DirX = i => i == 0 ? 0 : dirX, DirY = i => i == 0 ? 0 : -1 });

        Assert.All(rig.Log, x => Assert.Equal((300.0, false), (x.X, x.FacingLeft)));
        Assert.Equal(new[] { 23, 33, 43, 103 }, FireSteps(rig));
    }

    [Fact]
    public void ABufferedPressContinuesTheBurstInTheSession()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);

        rig.Run(70, new Keys { Press = i => i == 0 || i == 10 });

        Assert.Equal(new[] { 23, 33 }, FireSteps(rig));
        Assert.Equal(2, s.HeroShotsFired);
    }

    [Fact]
    public void AHurtHeroDropsTheChainAndNoBulletComesOutOfTheDroppedStep()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var rig = new Rig(s);
        rig.Run(30, Hold());                                            // 第 29 步进入第二发(第 33 步才放行)
        Assert.Equal(1, s.HeroShotsFired);

        Assert.True(s.Hero.BeginHurt(100, 0, 100, false));
        rig.Run(30, Hold());

        Snap restart = rig.Log.Skip(31).First(x => x.Active);
        Assert.Equal(GroundShotStep.Swing1, restart.Gs);
        Assert.Equal(1L, rig.Log.Skip(30).TakeWhile(x => x.Step < restart.Step).Max(x => x.Fired));    // 受击期间一发也没有多出来
    }

    // ------------------------------------------------------------------ 瞄准与开火后回调(M3b 的换件口)

    private sealed class FakeAim : IGroundShotAim
    {
        public readonly List<(int DirX, int DirY, bool Finisher)> Asked = new List<(int, int, bool)>();
        public readonly List<(GroundShotStep Step, GroundStance Stance, int Number, int Gun)> Released = new List<(GroundShotStep, GroundStance, int, int)>();
        public readonly List<(GroundShotRelease Release, HeroProjectile Shot)> Fired = new List<(GroundShotRelease, HeroProjectile)>();
        public GroundStance Stance = GroundStance.Down;
        public int Correction = 10;                                     // 选姿势时存下的俯仰整数(M3b-2b:放行时不再现算,放行信息带着这个存值)

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            Asked.Add((dirX, dirY, finisher));
            return new GroundStanceChoice(Stance, 0, Correction);
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            Released.Add((release.Step, release.Stance, release.Number, release.Gun));
            Fired.Add((release, shot));
        }
    }

    [Fact]
    public void AReplacementAimChoosesTheStanceCorrectsTheLaunchAngleAndHearsEveryShot()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        var aim = new FakeAim();
        s.GroundShotAim = aim;
        Assert.Same(aim, s.GroundShotAim);
        var rig = new Rig(s);

        rig.Run(24, new Keys { Held = _ => true, DirX = i => i == 0 ? 0 : -1, DirY = i => i == 0 ? 0 : 1 });

        // 姿势问了一次(进入第一发时拿到当时的方向键 (−1, 1),不是终结弹),返回下与存值 10;子弹是下射 .ptl 的,发射角 = −30° + 10° = −20°
        Assert.Equal(new[] { (-1, 1, false) }, aim.Asked);
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal(GunShots.DownPtl(0), shot.Template.Flight.Particle.Path);
        Assert.Equal(10.0, shot.PitchCorrectionDegrees);
        double cos = Math.Cos(-20.0 * Math.PI / 180.0), sin = Math.Sin(-20.0 * Math.PI / 180.0);
        Assert.Equal(500.0 * cos, shot.HorizontalSpeed, 6);
        Assert.Equal(500.0 * sin, shot.VerticalSpeed, 6);
        Assert.Equal(300 + 44 + 5.0 * cos, shot.X, 6);                  // 男性下射出生点 (44, 0, 90) + 第一段
        Assert.Equal(90 + 5.0 * sin, shot.Z, 6);
        // 开火后回调一次,带着同一颗子弹;放行信息(连发步、下姿势、计数器 2、枪 0)带着选姿势时存下的两个整数(偏航 0、俯仰 10)
        Assert.Equal(new[] { (GroundShotStep.Burst, GroundStance.Down, 2, 0) }, aim.Released);
        (GroundShotRelease release, HeroProjectile fired) = Assert.Single(aim.Fired);
        Assert.Same(shot, fired);
        Assert.Equal((GroundShotStep.Burst, GroundStance.Down, 2, 0, false), (release.Step, release.Stance, release.Number, release.Gun, release.IsFinisher));
        Assert.Equal((0, 10), (release.YawCorrection, release.PitchCorrection));
    }

    [Fact]
    public void SettingTheAimToNullGoesBackToTheDefaultOfNoTargets()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[0]);
        Assert.IsType<GunnerAimController>(s.GroundShotAim);            // M3b-2b:枪手会话缺省装的是自动瞄准(旧断言是 DefaultGroundShotAim:见旧断言改写表);null 才回到"没有目标"的缺省
        s.GroundShotAim = new FakeAim();

        s.GroundShotAim = null;

        Assert.Same(DefaultGroundShotAim.Instance, s.GroundShotAim);
        var rig = new Rig(s);
        rig.Run(24, Hold());
        HeroProjectile shot = Assert.Single(s.HeroShots);
        Assert.Equal((GunShots.UpPtl(0), 0.0), (shot.Template.Flight.Particle.Path, shot.PitchCorrectionDegrees));
    }
}
