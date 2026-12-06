using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1 的回归:本批给怪物加了一套"受控状态"(冰冻、眩晕),改了怪物自己的推进、命中结算与会话换房间的两处钩子。
/// 没有载荷的命中、不装状态表的会话、鬼剑士与没有职业档案的默认路径、枪手会话但没有走到新载荷的各种打法,
/// <b>怪物的位置、阶段与阶段计时、AI 时钟、动画帧、出招序号、血量,主角的动作与帧,命中、伤害、随机数序列、声音</b>必须与改动之前逐位一致。
/// <para>
/// 期望值是"旧路径的结果":下面每个场景的代码一字不差地在基点提交(<c>8acd8cf</c>,本批第一个改动之前)的源码上跑过一遍(场景只用基点就有的夹具与公开成员),
/// 把"可读计数 + 逐步状态指纹摘要"记在 <see cref="Baseline"/> 里;现在的代码再跑同一个场景,必须得到同样的记录。
/// 摘要不可读,所以每条记录的前半是可读的计数(命中、总伤害、击杀、开枪数、伤害数字的前几个值、剩余血量……),摘要放在最后:计数先对不上就先看计数。
/// 录制办法:设环境变量 <c>MS1_RECORD</c> 为一个文件路径再跑本类,场景把"键 TAB 记录"追加到那个文件(不比较、不断言)。
/// </para>
/// 场景分四族:
/// <list type="bullet">
/// <item><b>W 族(竞技场)</b>:合成竞技场里三只怪物追着主角打、主角挥击走位,怪物有生命值上限、会出招、会被打死(含首领);没有职业档案的剑士路径。</item>
/// <item><b>D 族(默认路径)</b>:没有职业档案的默认会话(没开开关的联网副本与离线演示走的那条)穿着枪,与鬼剑士档案穿着枪,主角有生命值,怪物会打回来。</item>
/// <item><b>G 族(枪手)</b>:枪手两个职业,没学技能、学了技能但状态表关着(<c>UseStatuses(null)</c>)、学了技能装着表但不放眩晕技能、装着表但不放弹药技能的普通子弹。</item>
/// </list>
/// 全是合成数据;摘要里不含任何真实编号。装了状态表又放了眩晕技能、装了冰冻持有物的场景是新行为,不在这里(见 <see cref="MonsterStatusPinTests"/>)。
/// </summary>
public sealed class MonsterStatusBaselineTests : IDisposable
{
    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // <BASELINE>
    /// <summary>每个场景在基点 <c>8acd8cf</c> 上的记录值(可读计数 + 指纹摘要)。</summary>
    private static readonly Dictionary<string, string> Baseline = new Dictionary<string, string>
    {
        ["D-default-path-Air"] = "hits=0;total=0;kills=0;fired=0;objs=0/0;pops=0;dmg=;hp=1,1;fp=b8667d9c0b368e96",
        ["D-default-path-Ground"] = "hits=1;total=28;kills=1;fired=0;objs=0/0;pops=1;dmg=28;hp=0,1;fp=3732c8a8dff6e18c",
        ["D-swordsman-profile-Air"] = "hits=0;total=0;kills=0;fired=0;objs=0/0;pops=0;dmg=;hp=1,1;fp=2ddfe81a7da0a6ef",
        ["D-swordsman-profile-Ground"] = "hits=1;total=28;kills=1;fired=0;objs=0/0;pops=1;dmg=28;hp=0,1;fp=bb32476f075a0cec",
        ["G-no-skills-job2"] = "hits=13;total=363;kills=0;fired=16;objs=0/0;pops=13;dmg=28,28,28,28,28,28;hp=999693,999944,1000000;fp=85afc10be81cd943",
        ["G-no-skills-job5"] = "hits=20;total=558;kills=0;fired=19;objs=0/0;pops=20;dmg=28,28,28,28,28,28;hp=999526,999916,1000000;fp=087a7db523d07fcf",
        ["G-normal-bullets-table-job2"] = "hits=13;total=363;kills=0;fired=16;objs=0/0;pops=13;dmg=28,28,28,28,28,28;hp=999693,999944,1000000;fp=85afc10be81cd943",
        ["G-normal-bullets-table-job5"] = "hits=20;total=558;kills=0;fired=19;objs=0/0;pops=20;dmg=28,28,28,28,28,28;hp=999526,999916,1000000;fp=087a7db523d07fcf",
        ["G-skills-no-table-job2"] = "hits=12;total=539;kills=0;fired=8;objs=0/0;pops=12;dmg=28,28,28,28,28,169;hp=999517,999944,1000000;fp=dec1303435b7a0a3",
        ["G-skills-no-table-job5"] = "hits=12;total=539;kills=0;fired=8;objs=0/0;pops=12;dmg=28,28,28,28,28,169;hp=999517,999944,1000000;fp=604c2b606564fbce",
        ["G-skills-table-no-stun-job2"] = "hits=11;total=370;kills=0;fired=8;objs=0/0;pops=11;dmg=28,28,28,28,28,91;hp=999686,999944,1000000;fp=64f3e8c4e8e387e1",
        ["G-skills-table-no-stun-job5"] = "hits=11;total=370;kills=0;fired=8;objs=0/0;pops=11;dmg=28,28,28,28,28,91;hp=999686,999944,1000000;fp=c81e5f707ccd71ef",
        ["W-arena-seed1-hp60"] = "hits=9;total=228;kills=3;fired=0;objs=0/0;pops=9;dmg=26,26,25,25,25,25;hp=0,0,0;fp=cb03772cbb6ffc40",
        ["W-arena-seed3-boss-hp90"] = "hits=12;total=304;kills=3;fired=0;objs=0/0;pops=12;dmg=26,25,25,26,25,26;hp=0,0,0;fp=804ec72b74de2290",
        ["W-arena-seed7-hp60"] = "hits=9;total=227;kills=3;fired=0;objs=0/0;pops=9;dmg=25,25,25,26,25,25;hp=0,0,0;fp=705a49d77143e0b0",
    };
    // </BASELINE>

    // <PIN>
    private static void Pin(string key, string observed)
    {
        string record = Environment.GetEnvironmentVariable("MS1_RECORD");
        if (!string.IsNullOrEmpty(record))
        {
            File.AppendAllText(record, key + "\t" + observed + "\n");
            return;
        }
        Assert.True(Baseline.TryGetValue(key, out string expected), "这个场景没有基点记录值:" + key);
        Assert.Equal(expected, observed);
    }
    // </PIN>

    internal static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    internal static string Digest(IEnumerable<string> lines)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(hash).Substring(0, 16).ToLowerInvariant();
    }

    /// <summary>此刻的一行状态:主角、会话计数、体力魔力、每个怪物(位置、血量、阶段与计时、AI 时钟、动画帧、出招序号、停顿、击飞、朝向、动画路径)。</summary>
    internal static string Line(RoomCombatSession s)
    {
        TownHero h = s.Hero;
        var b = new StringBuilder();
        b.Append("hero ").Append(F(h.X)).Append(' ').Append(F(h.Y)).Append(' ').Append(F(h.Z)).Append(' ').Append(h.Motion).Append(' ').Append(h.CurrentFrame)
            .Append(h.FacingLeft ? " L " : " R ").Append(h.CurrentAnimationPath);
        b.Append(" | hits ").Append(s.Hits).Append(" total ").Append(s.TotalDamage).Append(" kills ").Append(s.Kills).Append(" combo ").Append(s.Combo)
            .Append(" pops ").Append(s.Popups.Count);
        b.Append(" | shots ").Append(s.HeroShotsFired).Append('/').Append(s.HeroShots.Count).Append(" objs ").Append(s.HeroObjects.Count).Append('/')
            .Append(s.HeroObjectsSpawned).Append('/').Append(s.HeroObjectHits);
        if (s.Vitals != null)
        {
            b.Append(" | v ").Append(s.Vitals.Hp).Append(' ').Append(s.Vitals.Mp);
        }
        foreach (MonsterActor m in s.Monsters)
        {
            b.Append(" | m ").Append(m.Hp).Append(' ').Append(F(m.X)).Append(' ').Append(F(m.Y)).Append(' ').Append(F(m.Z)).Append(' ').Append(m.Phase).Append(' ')
                .Append(m.PhaseMs).Append(' ').Append(m.AiClockMs).Append(' ').Append(m.CurrentFrame).Append(' ').Append(m.AttackIndex).Append(' ').Append(F(m.PauseMs))
                .Append(m.IsKnockedDown ? " K" : " -").Append(m.FacingLeft ? " L " : " R ").Append(m.CurrentAnimationPath);
        }
        return b.ToString();
    }

    private static string Summary(RoomCombatSession s, GunnerSeedKit.HitLog log, List<string> lines)
    {
        return "hits=" + s.Hits + ";total=" + s.TotalDamage + ";kills=" + s.Kills + ";fired=" + s.HeroShotsFired + ";objs=" + s.HeroObjectsSpawned + "/" + s.HeroObjectHits
            + ";pops=" + log.Hits.Count + ";dmg=" + string.Join(",", log.Hits.Take(6).Select(h => h.Damage + (h.Critical ? "c" : "")))
            + ";hp=" + string.Join(",", s.Monsters.Select(m => m.Hp)) + ";fp=" + Digest(lines);
    }

    // ================================================================== W 族:竞技场(没有职业档案的剑士路径)

    private const int ArenaSteps = 700;

    private static HeroStrikeInfo[] PlainStrikes() => new[] { new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false) };

    private static string RunArena(int seed, bool boss, int monsterHp)
    {
        var monsters = new List<(int X, int Y)> { (340, 100), (430, 118), (520, 96) };
        using var arena = new RoomCombatTests.Arena(monsters, PlainStrikes(), seed: seed, hp: monsterHp, vitals: new HeroVitals(1, 400, 50, 0, 0, 0), monsterBoss: boss);
        RoomCombatSession s = arena.Session;
        var log = new GunnerSeedKit.HitLog(s);
        var lines = new List<string>();
        for (int i = 0; i < ArenaSteps; i++)
        {
            int dirX = i % 100 < 25 ? ((i / 100) % 2 == 0 ? 1 : -1) : 0;
            int dirY = i % 150 < 10 ? 1 : 0;
            s.Update(10, dirX, dirY, i % 48 == 0, i == 90 || i == 400);
            log.Collect();
            lines.Add(Line(s));
        }
        return Summary(s, log, lines);
    }

    [Theory]
    [InlineData(1, false, 60)]
    [InlineData(7, false, 60)]
    [InlineData(3, true, 90)]
    public void TheSwordsmanArenaWithThreeFightingMonstersPlaysExactlyAsBeforeTheBatch(int seed, bool boss, int monsterHp)
    {
        Pin("W-arena-seed" + seed + (boss ? "-boss" : "") + "-hp" + monsterHp, RunArena(seed, boss, monsterHp));
    }

    // ================================================================== D 族:默认路径与鬼剑士档案(主角有生命值,怪物会打回来)

    public enum Script
    {
        Ground = 0,
        Air = 1,
    }

    private const int ProfileSteps = 480;

    private static void Input(Script script, int i, out int dirX, out int dirY, out bool press, out bool jump, out bool held)
    {
        dirX = dirY = 0;
        press = jump = held = false;
        if (script == Script.Ground)
        {
            press = i == 0 || i == 40 || i == 200 || i == 240;
            held = i < 80 || (i >= 200 && i < 280);
            return;
        }
        dirX = i < 20 ? 1 : (i < 40 ? -1 : 0);
        dirY = i >= 40 && i < 50 ? 1 : 0;
        press = i == 72 || i == 250 || i == 262;
        jump = i == 60 || i == 300;
        held = i >= 72 && i < 170;
    }

    private static string RunProfileScript(RoomCombatSession s, Script script)
    {
        var lines = new List<string>();
        var log = new GunnerSeedKit.HitLog(s);
        for (int i = 0; i < ProfileSteps; i++)
        {
            Input(script, i, out int dirX, out int dirY, out bool press, out bool jump, out bool held);
            s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            s.Update(10, dirX, dirY, press, jump);
            log.Collect();
            lines.Add(Line(s));
        }
        return Summary(s, log, lines);
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void TheDefaultPathWithoutAProfileWearingAGunAndFacingMonstersThatHitBackPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2, alsoSwordman: true);
        HeroProgress hero = w.NewHero(productionFilter: false);
        hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
        RoomCombatSession s = w.CreateDefaultSession(hero, true, 360, 450);
        Pin("D-default-path-" + script, RunProfileScript(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void ASwordsmanProfileWearingAGunAndFacingMonstersThatHitBackPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), true, 360, 450);
        Pin("D-swordsman-profile-" + script, RunProfileScript(s, script));
    }

    // ================================================================== G 族:枪手

    private const int GunnerSteps = 700;

    private static string RunRig(AttackRig rig, Func<int, (SkillKeys Cast, bool Press, bool Held, int DirX, int DirY, bool Jump)> input)
    {
        RoomCombatSession s = rig.S;
        var log = new GunnerSeedKit.HitLog(s);
        var lines = new List<string>();
        for (int i = 0; i < GunnerSteps; i++)
        {
            (SkillKeys cast, bool press, bool held, int dirX, int dirY, bool jump) = input(i);
            rig.Tick(cast, press, held, dirX, dirY, jump);
            log.Collect();
            lines.Add(Line(s));
        }
        return Summary(s, log, lines);
    }

    /// <summary>不放技能的输入:站着按住攻击键打满几轮、松开、走几步、起跳、空中点按。</summary>
    private static (SkillKeys Cast, bool Press, bool Held, int DirX, int DirY, bool Jump) PlainInput(int i)
    {
        bool held = i < 320 || (i >= 400 && i < 440) || (i >= 560 && i < 640);
        return (SkillKeys.None, i == 0 || i == 400 || i == 412 || i == 560, held, i >= 340 && i < 350 ? 1 : 0, i >= 450 && i < 458 ? 1 : 0, i == 380 || i == 520);
    }

    /// <summary>放技能的输入:第 3 步限时增益、第 12 步 S58、第 220 步 S33(眩晕技能)、第 380 步 S30;其间按住攻击键、走位。<paramref name="stun"/> 为假时不按眩晕技能。</summary>
    private static Func<int, (SkillKeys Cast, bool Press, bool Held, int DirX, int DirY, bool Jump)> SkillInput(AttackRig rig, bool stun)
    {
        SkillKeys buff = rig.SlotBuff.Key;
        SkillKeys s58 = rig.Slot58.Key;
        SkillKeys s33 = rig.Slot33.Key;
        SkillKeys s30 = rig.Slot30.Key;
        return i =>
        {
            SkillKeys cast = i == 3 ? buff : i == 12 ? s58 : i == 220 && stun ? s33 : i == 380 ? s30 : SkillKeys.None;
            bool held = (i >= 100 && i < 190) || (i >= 460 && i < 540);
            return (cast, i == 100 || i == 462, held, i >= 600 && i < 612 ? 1 : 0, 0, i == 560);
        };
    }

    private static int[] GunnerMonsters => new[] { 340, 430, 560 };

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void AGunnerWhoLearnedNoSkillPlaysExactlyAsBeforeTheBatch(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, GunnerMonsters, learn: false);
        Pin("G-no-skills-job" + job, RunRig(rig, PlainInput));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void AGunnerWhoCastsAllThreeSkillsWithTheStatusTableSwitchedOffPlaysExactlyAsBeforeTheBatch(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, GunnerMonsters, learn: true, learnBuff: true, learnS30: true);
        rig.S.UseStatuses(null);
        Pin("G-skills-no-table-job" + job, RunRig(rig, SkillInput(rig, true)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void AGunnerWhoCastsEverythingButTheStunSkillWithAStatusTableInstalledPlaysExactlyAsBeforeTheBatch(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, GunnerMonsters, learn: true, learnBuff: true, learnS30: true);
        rig.S.UseStatuses(Table());
        Pin("G-skills-table-no-stun-job" + job, RunRig(rig, SkillInput(rig, false)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void ANormalBulletThatWasNeverCastAsTheFreezeHoldingPlaysExactlyAsBeforeTheBatchEvenWithAStatusTableInstalled(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, GunnerMonsters, learn: false);
        rig.S.UseStatuses(Table());
        Pin("G-normal-bullets-table-job" + job, RunRig(rig, PlainInput));
    }

    /// <summary>基点就有的合成状态数值表(参数与 MonsterStatusKit.Table 的缺省相同,但只用基点就有的公开成员,好在基点源码上录制):装上它之后主角身上的状态才起作用,怪物身上的由本批才有。</summary>
    internal static ActiveStatusTable Table()
    {
        var power1 = new float[ActiveStatusTable.KindCount * 2];
        power1[(int)ActiveStatusKind.Freeze * 2] = 2f;
        power1[(int)ActiveStatusKind.Freeze * 2 + 1] = 4f;
        power1[(int)ActiveStatusKind.Stun * 2] = 3f;
        power1[(int)ActiveStatusKind.Stun * 2 + 1] = 6f;
        return ActiveStatusTable.Synthetic(11, new int[ActiveStatusTable.KindCount], power1, new float[ActiveStatusTable.KindCount * 2], null, 1f, 1f, 400, 0f, 0f, 0f);
    }
}
