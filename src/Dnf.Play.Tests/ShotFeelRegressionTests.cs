using System.Globalization;
using System.Text;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M3b-1 步 D 的回归:"手感层"(圆形散布、枪口火光与火枪烟尘、枪械固定标签声)只属于穿着枪的枪手会话;
/// 鬼剑士带着枪、枪手没穿枪、没有职业档案的默认路径(宿主开关关着时走的那条,穿着枪也一样)这三类会话,一步也不能变。
/// <para>
/// 做法:同两串输入(一串站着连按、一串走几步、起跳、空中按住、落地、再点一下)各喂给同一类会话三次,每一步把能看到的东西记成一行指纹——
/// 主角的位置、动作、帧、朝向、动画路径,子弹数,命中数,怪物的血量与位置,会话里每个特效(路径、位置、朝向、年龄、速率),这一步放出的每一条声音,开枪日志行:
/// (1)世界里没有手感层的数据(<see cref="GunShotSpec.WithGroundChain"/>,没有圆形散布项、火光与烟尘动画);
/// (2)世界里有全部手感层的数据(<see cref="GunShotSpec.WithMuzzleEffects"/>);
/// (3)同(2),再把手感层的开关都拨了(关掉附加特效、散布随机源换成一个会计数的)。
/// 三份指纹必须逐步相等,而且散布随机源一次也没被问过、火光与烟尘的计数全是 0。再用一个穿火枪的枪手作对照:它的指纹在有数据与没数据的世界里必须不同
/// (证明这份指纹看得见手感层,不是空转的比较),而它的开枪日志行格式没变。
/// </para>
/// </summary>
public class ShotFeelRegressionTests
{
    /// <summary>三类没有"穿枪的枪手"的会话。</summary>
    public enum NonGun
    {
        /// <summary>职业 0(鬼剑士档案)穿着同一把枪:近战。</summary>
        SwordsmanWithAGun,

        /// <summary>枪手档案、没穿武器:近战。</summary>
        GunnerWithoutAWeapon,

        /// <summary>没有职业档案的默认路径(开关关着时宿主走的那条),主角穿着枪。</summary>
        SwitchOffWithAGun,
    }

    /// <summary>武器 [sub type]:火枪(附加特效、固定声、散布各项都有的那一把)。</summary>
    private const int Musket = 2;

    /// <summary>一个房间会话里怪物的位置(站在主角面前,近战打得到)。</summary>
    private const int MonsterX = 360;

    /// <summary>每次 10 毫秒,共 360 步。</summary>
    private const int Steps = 360;

    private sealed class Run
    {
        public List<string> Lines = new List<string>();
        public int Draws;
        public long Fired;
        public long Flashes;
        public long Extras;
        public long Missing;
    }

    /// <summary>
    /// 两串输入。<c>Ground</c>:第 0 步按下并按着攻击键到第 79 步(第 40 步再点一下),之后不再按键(夹具里普攻动画的末帧定得很久,有的会话打完一击要停很久才回站立,所以走路与起跳另用一串从头开始的输入);
    /// <c>Air</c>:第 0 到 19 步向右走、20 到 39 步向左走、40 到 49 步按着 ↓,第 60 步起跳,第 72 步按下并按着攻击键到第 169 步(空中一轮,落地后接地面),第 250、262 步各点一下。
    /// </summary>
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
        dirX = i < 20 ? 1 : (i < 40 ? -1 : 0);
        dirY = i >= 40 && i < 50 ? 1 : 0;
        press = i == 72 || i == 250 || i == 262;
        jump = i == 60;
        held = i >= 72 && i < 170;
    }

    private const int Ground = 0;

    private const int Air = 1;

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Line(RoomCombatSession s, List<SoundCue> cues, List<string> log)
    {
        TownHero h = s.Hero;
        var b = new StringBuilder();
        b.Append("hero ").Append(F(h.X)).Append(' ').Append(F(h.Y)).Append(' ').Append(F(h.Z)).Append(' ').Append(h.Motion).Append(' ').Append(h.CurrentFrame)
            .Append(h.FacingLeft ? " L " : " R ").Append(h.CurrentAnimationPath);
        b.Append(" | shots ").Append(s.HeroShotsFired).Append('/').Append(s.HeroShots.Count).Append(" | hits ").Append(s.Hits);
        foreach (MonsterActor m in s.Monsters)
        {
            b.Append(" | mon ").Append(m.Hp).Append(' ').Append(F(m.X)).Append(' ').Append(F(m.Y)).Append(' ').Append(F(m.Z));
        }
        foreach (AnimatedEffect e in s.Effects)
        {
            b.Append(" | fx ").Append(e.Path).Append(' ').Append(F(e.X)).Append(' ').Append(F(e.Y)).Append(' ').Append(F(e.Z))
                .Append(e.FacingLeft ? " L " : " R ").Append(F(e.AgeMs)).Append(' ').Append(F(e.Rate));
        }
        foreach (SoundCue c in cues)
        {
            b.Append(" | snd ").Append(c.Key).Append(' ').Append(c.Kind);
        }
        foreach (string l in log)
        {
            b.Append(" | log ").Append(l);
        }
        return b.ToString();
    }

    private static RoomCombatSession Make(GunnerLookWorld w, NonGun kind, bool withMonster)
    {
        int[] monsters = withMonster ? new[] { MonsterX } : new int[0];
        switch (kind)
        {
            case NonGun.SwordsmanWithAGun:
                return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[Musket]), false, monsters);
            case NonGun.GunnerWithoutAWeapon:
                return w.CreateSession(w.NewHero(productionFilter: false), false, monsters);
            default:
                HeroProgress hero = w.NewHero(productionFilter: false);
                hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[Musket]));
                return w.CreateDefaultSession(hero, false, monsters);
        }
    }

    /// <summary>把 <paramref name="s"/> 按 <paramref name="script"/> 走完,每步一行指纹记进 <paramref name="run"/>;<paramref name="turnTheKnobs"/> 为真时先拨手感层的开关。</summary>
    private static void Play(Run run, RoomCombatSession s, int script, bool turnTheKnobs)
    {
        int draws = 0;
        if (turnTheKnobs)
        {
            s.GunExtraEffects = false;
            s.ScatterRandom = n =>
            {
                draws++;
                return 0;
            };
        }
        var cues = new List<SoundCue>();
        var log = new List<string>();
        for (int i = 0; i < Steps; i++)
        {
            Input(script, i, out int dirX, out int dirY, out bool press, out bool jump, out bool held);
            s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            s.Update(10, dirX, dirY, press, jump);
            cues.Clear();
            log.Clear();
            s.DrainSounds(cues);
            s.DrainGunShotLog(log);
            run.Lines.Add(Line(s, cues, log));
        }
        run.Draws += draws;
        run.Fired += s.HeroShotsFired;
        run.Flashes += s.MuzzleFlashesPlaced;
        run.Extras += s.MuzzleExtrasPlaced;
        run.Missing += s.MuzzleEffectsMissing;
    }

    private static Run PlayNonGun(GunShotSpec spec, NonGun kind, bool turnTheKnobs)
    {
        var run = new Run();
        foreach (int script in new[] { Ground, Air })
        {
            using var w = kind == NonGun.SwordsmanWithAGun
                ? new GunnerLookWorld(spec, 0)
                : new GunnerLookWorld(spec, 2, alsoSwordman: kind == NonGun.SwitchOffWithAGun);
            Play(run, Make(w, kind, withMonster: true), script, turnTheKnobs);
        }
        return run;
    }

    [Theory]
    [InlineData(NonGun.SwordsmanWithAGun)]
    [InlineData(NonGun.GunnerWithoutAWeapon)]
    [InlineData(NonGun.SwitchOffWithAGun)]
    public void ASessionWithoutAnArmedGunnerIsStepForStepTheSameWithOrWithoutTheFeelDataAndWhateverTheFeelKnobsAre(NonGun kind)
    {
        Run plain = PlayNonGun(GunShotSpec.WithGroundChain, kind, turnTheKnobs: false);
        Run rich = PlayNonGun(GunShotSpec.WithMuzzleEffects, kind, turnTheKnobs: false);
        Run turned = PlayNonGun(GunShotSpec.WithMuzzleEffects, kind, turnTheKnobs: true);

        Assert.Equal(plain.Lines, rich.Lines);
        Assert.Equal(plain.Lines, turned.Lines);
        foreach (Run r in new[] { plain, rich, turned })
        {
            Assert.Equal((0, 0L, 0L, 0L, 0L), (r.Draws, r.Fired, r.Flashes, r.Extras, r.Missing));       // 没抽过散布、没开过枪、没放过火光与烟尘、也没有"读不到"
        }
        // 前提:这串输入确实让主角站、走、近战、起跳、空中挥击(不是一份空转的指纹),怪物也被打到
        string seen = string.Join(",", plain.Lines.Select(l => l.Split(' ')[4]).Distinct()) + " x " + string.Join(",", plain.Lines.Select(l => l.Split(' ')[1]).Distinct());
        Assert.True(plain.Lines.Any(l => l.Contains(" Attack ")), "没有近战 " + seen);
        Assert.True(plain.Lines.Any(l => l.Contains(" Move ")), "没有走路 " + seen);
        Assert.True(plain.Lines.Any(l => l.Contains(" Jump ")), "没有起跳 " + seen);
        Assert.True(plain.Lines.Any(l => l.Contains(" JumpAttack ")), "没有空中挥击 " + seen);
        Assert.DoesNotContain(plain.Lines, l => l.Contains(" | fx character/gunner/effect/animation/") || l.Contains(" | snd GUN_") || l.Contains(" | snd BOWGUN_"));
    }

    [Fact]
    public void AnArmedMusketGunnerIsTheControlItsFingerprintSeesTheFeelDataAndItsGunshotLogLinesKeepTheirFormat()
    {
        // 对照:同一串输入、没有怪物(开枪日志里的子弹各自飞到寿命或落地):有手感层数据的世界里放火光与烟尘、读得到全部动画;
        // 没有数据的世界里一个也读不到(静默少放、记入"读不到"),指纹因此不同
        var plain = new Run();
        var rich = new Run();
        foreach (int script in new[] { Ground, Air })
        {
            using (var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2))
            {
                Play(plain, w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[Musket]), false), script, turnTheKnobs: false);
            }
            using (var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2))
            {
                Play(rich, w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[Musket]), false), script, turnTheKnobs: false);
            }
        }

        Assert.NotEqual(plain.Lines, rich.Lines);
        Assert.Contains(rich.Lines, l => l.Contains(" | fx character/gunner/effect/animation/shooteffect/"));
        Assert.Contains(rich.Lines, l => l.Contains(" | fx character/gunner/effect/animation/musketdust/"));
        Assert.DoesNotContain(plain.Lines, l => l.Contains(" | fx character/gunner/effect/animation/"));
        Assert.True(rich.Flashes > 0 && rich.Extras > 0 && rich.Missing == 0, "火光 " + rich.Flashes + "、附加 " + rich.Extras + "、读不到 " + rich.Missing);
        Assert.True(plain.Flashes == 0 && plain.Extras == 0 && plain.Missing > 0, "火光 " + plain.Flashes + "、附加 " + plain.Extras + "、读不到 " + plain.Missing);
        Assert.Equal(plain.Fired, rich.Fired);                           // 开了几枪不因手感层而变(没有怪物,不影响子弹有没有放得下)

        // 开枪日志行:格式没变(只有整数与枚举词),且两个世界里每种行出现的次数相同(散布只改飞行轨迹,不改一发有几行日志)
        string[] Logs(Run r) => r.Lines.SelectMany(l => l.Split(" | ")).Where(p => p.StartsWith("log ", StringComparison.Ordinal)).Select(p => p.Substring(4)).ToArray();
        string[] plainLog = Logs(plain), richLog = Logs(rich);
        Assert.NotEmpty(richLog);
        Assert.All(richLog, line => Assert.Matches(@"^DNF_ONLINE stage=dungeon event=gunshot job=\d+ gun=\d+ hit=[01] air=[01]$", line));
        Assert.Equal(plainLog.Length, richLog.Length);
        Assert.Equal(plainLog.GroupBy(x => x).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())), richLog.GroupBy(x => x).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())));
    }
}
