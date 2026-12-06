using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a 的回归:本批只许改枪手系两个职业(登记了 S58、S33、S30 三个主动技能、挂了射击链的"无条件取消"闸门),
/// 鬼剑士会话、没有职业档案的默认路径(没开关的会话与离线演示走的那条)、枪手会话但没放新技能的各种打法,<b>技能放出、伤害数字、随机数序列、命中次数、总伤害、逐步的状态</b>必须与改动之前逐位一致。
/// <para>
/// 期望值是"旧路径的结果":下面每个场景的代码一字不差地在基点提交(<c>6becfef</c>,本批第一个改动之前)上跑过一遍(场景只用基点就有的夹具),
/// 把逐步状态指纹的摘要与几个可读的计数记在 <see cref="Baseline"/> 里;现在的代码再跑同一个场景,必须得到同样的记录。
/// 摘要不可读,所以每条记录的前半是可读的计数(命中、总伤害、伤害数字个数与前几个值、放技能的结果串……),摘要放在最后:计数先对不上就先看计数。
/// 场景分两族:
/// <list type="bullet">
/// <item><b>P 族(档案世界)</b>:合成枪手世界(<see cref="GunnerAimKit.Worlds"/>)里,穿枪的男女枪手(闸门装上了、没学任何技能)、鬼剑士档案穿着枪、枪手没穿武器、
/// 没有档案的默认路径穿着枪,各打"站着连按""走几步起跳按住""原地起跳按住"几串输入,怪物站在射程里挨打。</item>
/// <item><b>S 族(种子世界)</b>:对随机种子敏感的竞技场(<see cref="GunnerSeedKit.SeedArena"/>,换种子伤害数字就变、暴击就跳),四种档案(无档案、鬼剑士、枪手、女枪手)× 两个种子,
/// 技能表是鬼剑士的合成技能表,按脚本放三个技能键再挥击:放技能的结果、动作与帧、每一击的伤害数字与暴击标志(随机数序列)逐位记录。</item>
/// </list>
/// 全是合成数据;摘要里不含任何真实编号。
/// </para>
/// </summary>
public class GunnerAttackRegressionTests : IDisposable
{
    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // <BASELINE>
    /// <summary>每个场景在基点 <c>6becfef</c> 上的记录值(可读计数 + 指纹摘要)。</summary>
    private static readonly Dictionary<string, string> Baseline = new Dictionary<string, string>
    {
        ["P-default-path-with-gun-Air"] = "hits=0;total=0;kills=0;fired=0;shotHits=0;pops=0;dmg=;fp=712d98c17dbeba45",
        ["P-default-path-with-gun-Ground"] = "hits=1;total=28;kills=1;fired=0;shotHits=0;pops=1;dmg=28;fp=5f30c56b46e2833a",
        ["P-gunner-job2-Air"] = "hits=0;total=0;kills=0;fired=6;shotHits=0;pops=0;dmg=;fp=6a9b80145489984c",
        ["P-gunner-job2-Ground"] = "hits=2;total=56;kills=2;fired=4;shotHits=2;pops=2;dmg=28,28;fp=7429ae4317283fa2",
        ["P-gunner-job2-JumpOnly"] = "hits=2;total=56;kills=2;fired=11;shotHits=2;pops=2;dmg=28,28;fp=7240e3ca0a5994be",
        ["P-gunner-job5-Air"] = "hits=0;total=0;kills=0;fired=7;shotHits=0;pops=0;dmg=;fp=faf077fae7e3459c",
        ["P-gunner-job5-Ground"] = "hits=2;total=56;kills=2;fired=4;shotHits=2;pops=2;dmg=28,28;fp=1f5d91b133a59cdb",
        ["P-gunner-job5-JumpOnly"] = "hits=2;total=56;kills=2;fired=14;shotHits=2;pops=2;dmg=28,28;fp=414138cce010455b",
        ["P-gunner-unarmed-Air"] = "hits=0;total=0;kills=0;fired=0;shotHits=0;pops=0;dmg=;fp=39ff1e5af992aa75",
        ["P-gunner-unarmed-Ground"] = "hits=1;total=28;kills=1;fired=0;shotHits=0;pops=1;dmg=28;fp=afd9ae72630594c2",
        ["P-swordsman-with-gun-Air"] = "hits=0;total=0;kills=0;fired=0;shotHits=0;pops=0;dmg=;fp=2a1c8fdfd724f04c",
        ["P-swordsman-with-gun-Ground"] = "hits=1;total=28;kills=1;fired=0;shotHits=0;pops=1;dmg=28;fp=7112ac9c4d787078",
        ["S-job-1-seed11"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=358;pops=7;dmg=51,54,46,66c,50,38,53;fp=5443dff3a70debbd",
        ["S-job-1-seed3"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=384;pops=7;dmg=45,58c,61c,73c,50,50,47;fp=9f018348f2430ebf",
        ["S-job0-seed11"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=358;pops=7;dmg=51,54,46,66c,50,38,53;fp=5443dff3a70debbd",
        ["S-job0-seed3"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=384;pops=7;dmg=45,58c,61c,73c,50,50,47;fp=9f018348f2430ebf",
        ["S-job2-seed11"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=358;pops=7;dmg=51,54,46,66c,50,38,53;fp=5443dff3a70debbd",
        ["S-job2-seed3"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=384;pops=7;dmg=45,58c,61c,73c,50,50,47;fp=9f018348f2430ebf",
        ["S-job5-seed11"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=358;pops=7;dmg=51,54,46,66c,50,38,53;fp=5443dff3a70debbd",
        ["S-job5-seed3"] = "casts=A:Cast,S:Cast,D:Cast;hits=7;total=384;pops=7;dmg=45,58c,61c,73c,50,50,47;fp=9f018348f2430ebf",
    };
    // </BASELINE>

    // <PIN>
    private static void Pin(string key, string observed)
    {
        Assert.True(Baseline.TryGetValue(key, out string expected), "这个场景没有基点记录值:" + key);
        Assert.Equal(expected, observed);
    }
    // </PIN>

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Digest(IEnumerable<string> lines)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(hash).Substring(0, 16).ToLowerInvariant();
    }

    // ================================================================== P 族:档案世界

    /// <summary>P 族的三串输入(同 <see cref="GunnerAimWiringRegressionTests"/>):站着连按、走几步起跳按住、原地起跳按住。</summary>
    public enum Script
    {
        Ground = 0,
        Air = 1,
        JumpOnly = 2,
    }

    private const int ProfileSteps = 360;

    private static void Input(Script script, int i, out int dirX, out int dirY, out bool press, out bool jump, out bool held)
    {
        dirX = dirY = 0;
        press = jump = held = false;
        if (script == Script.Ground)
        {
            press = i == 0 || i == 40;
            held = i < 80;
            return;
        }
        if (script == Script.JumpOnly)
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

    private static string Line(RoomCombatSession s, List<SoundCue> cues)
    {
        TownHero h = s.Hero;
        var b = new StringBuilder();
        b.Append("hero ").Append(F(h.X)).Append(' ').Append(F(h.Y)).Append(' ').Append(F(h.Z)).Append(' ').Append(h.Motion).Append(' ').Append(h.CurrentFrame)
            .Append(h.FacingLeft ? " L " : " R ").Append(h.CurrentAnimationPath);
        b.Append(" | shots ").Append(s.HeroShotsFired).Append('/').Append(s.HeroShots.Count).Append(" | hits ").Append(s.Hits).Append(" total ").Append(s.TotalDamage)
            .Append(" kills ").Append(s.Kills).Append(" pops ").Append(s.Popups.Count);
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

    private static string RunProfileScript(RoomCombatSession s, Script script)
    {
        var lines = new List<string>();
        var cues = new List<SoundCue>();
        var log = new GunnerSeedKit.HitLog(s);
        for (int i = 0; i < ProfileSteps; i++)
        {
            Input(script, i, out int dirX, out int dirY, out bool press, out bool jump, out bool held);
            s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            s.Update(10, dirX, dirY, press, jump);
            log.Collect();
            cues.Clear();
            s.DrainSounds(cues);
            lines.Add(Line(s, cues));
        }
        return "hits=" + s.Hits + ";total=" + s.TotalDamage + ";kills=" + s.Kills + ";fired=" + s.HeroShotsFired + ";shotHits=" + s.HeroShotHits + ";pops=" + log.Hits.Count
            + ";dmg=" + string.Join(",", log.Hits.Take(6).Select(h => h.Damage + (h.Critical ? "c" : ""))) + ";fp=" + Digest(lines);
    }

    /// <summary>怪物清单:一只站在 450、一只在 500(都在射程里,地面链与跳射都打得到)。</summary>
    private const string Monsters = "450,100,0;500,101,0";

    [Theory]
    [InlineData(2, Script.Ground)]
    [InlineData(2, Script.Air)]
    [InlineData(2, Script.JumpOnly)]
    [InlineData(5, Script.Ground)]
    [InlineData(5, Script.Air)]
    [InlineData(5, Script.JumpOnly)]
    public void AnArmedGunnerWhoLearnedNoNewSkillPlaysExactlyAsBeforeTheBatch(int job, Script script)
    {
        // 穿枪的枪手:闸门与方案探针装上了(本批新增),但一个新技能也没学、没按过技能键——开枪、命中、伤害、声音一步不差
        RoomCombatSession s = _worlds.Build(job, 0, Monsters);
        Assert.NotNull(s.Hero.ShotCancelGate);
        Pin("P-gunner-job" + job + "-" + script, RunProfileScript(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void ASwordsmanProfileWearingAGunPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 360);
        Assert.Null(s.Hero.ShotCancelGate);
        Pin("P-swordsman-with-gun-" + script, RunProfileScript(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void AGunnerWithoutAWeaponPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2);
        RoomCombatSession s = w.CreateSession(w.NewHero(productionFilter: false), false, 360);
        Pin("P-gunner-unarmed-" + script, RunProfileScript(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void TheDefaultPathWithoutAProfileWearingAGunPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 2, alsoSwordman: true);
        HeroProgress hero = w.NewHero(productionFilter: false);
        hero.ApplyOnlineItems(GunnerLookWorld.Sync(w.Fx.ShotGuns[0]));
        RoomCombatSession s = w.CreateDefaultSession(hero, false, 360);
        Assert.Null(s.Hero.ShotCancelGate);
        Pin("P-default-path-with-gun-" + script, RunProfileScript(s, script));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void LearningTheNewSkillsButNeverPressingTheirKeysChangesNothingInTheChainOrTheNormalAttack(int job)
    {
        // 同一个合成世界、同一串输入(站着按住攻击键打满几轮链、松开、起跳、空中点按),一边把三个新技能都学上(进了技能栏、闸门挂着)、一边一个都没学:逐步签名、总伤害、开枪数逐位相同
        string Run(bool learn, out long total, out long fired)
        {
            using AttackRig rig = AttackRig.Create(job, 0, new[] { 340, 560 }, learn: learn, learnS30: learn, learnBuff: learn);
            var lines = new List<string>();
            rig.Tick(press: true, held: true);
            for (int i = 1; i < 520; i++)
            {
                bool heldNow = i < 320;
                bool jump = i == 380;
                bool press = i == 400 || i == 412;
                rig.Tick(press: press, held: heldNow || (i >= 400 && i < 440), jump: jump, dirX: i >= 340 && i < 350 ? 1 : 0);
                lines.Add(rig.Signature() + "|" + rig.S.HeroShotsFired + "|" + rig.S.TotalDamage + "|" + rig.Mp);
            }
            total = rig.S.TotalDamage;
            fired = rig.S.HeroShotsFired;
            return string.Join("\n", lines);
        }

        string without = Run(false, out long totalWithout, out long firedWithout);
        string with = Run(true, out long totalWith, out long firedWith);
        Assert.Equal(without, with);
        Assert.Equal(totalWithout, totalWith);
        Assert.Equal(firedWithout, firedWith);
        Assert.True(firedWithout >= 8 && totalWithout > 0, $"前提:确实开过枪、打中过怪物(开枪 {firedWithout}、总伤害 {totalWithout})");
    }

    // ================================================================== S 族:种子世界(技能放出与随机数序列)

    private const int SeedSteps = 640;

    /// <summary>脚本里按技能键的步号:A 在第 5 步、S 在第 175 步、D 在第 345 步,挥击(攻击键点按)在第 100、260、420、430、560 步。</summary>
    private static SkillKeys KeyAt(int i) => i == 5 ? SkillKeys.A : i == 175 ? SkillKeys.S : i == 345 ? SkillKeys.D : SkillKeys.None;

    private static bool SwingAt(int i) => i == 100 || i == 260 || i == 420 || i == 430 || i == 560;

    private static string RunSeedScript(int job, int seed)
    {
        using RoomCombatTests.Arena arena = GunnerSeedKit.SeedArena(job, seed, AvatarFixture.ActionChrPath, data => HeroSkills.Create(data, data.GetCharacter(0), 0));
        RoomCombatSession s = arena.Session;
        var log = new GunnerSeedKit.HitLog(s);
        var lines = new List<string>();
        var casts = new List<string>();
        for (int i = 0; i < SeedSteps; i++)
        {
            SkillKeys key = KeyAt(i);
            s.Update(10, 0, 0, SwingAt(i), false, key);
            log.Collect();
            if (key != SkillKeys.None)
            {
                casts.Add(key + ":" + s.Skills.LastCastResult);
            }
            TownHero h = s.Hero;
            lines.Add(string.Join(" ", F(h.X), F(h.Y), F(h.Z), h.Motion, h.CurrentFrame, h.FacingLeft, s.Hits, s.TotalDamage, s.Kills, s.Popups.Count,
                string.Join(",", s.Monsters.Select(m => m.Hp))));
        }
        return "casts=" + string.Join(",", casts) + ";hits=" + s.Hits + ";total=" + s.TotalDamage + ";pops=" + log.Hits.Count
            + ";dmg=" + string.Join(",", log.Hits.Select(x => x.Damage + (x.Critical ? "c" : ""))) + ";fp=" + Digest(lines);
    }

    [Theory]
    [InlineData(JobCombatGate.None, 3)]
    [InlineData(JobCombatGate.None, 11)]
    [InlineData(0, 3)]
    [InlineData(0, 11)]
    [InlineData(2, 3)]
    [InlineData(2, 11)]
    [InlineData(5, 3)]
    [InlineData(5, 11)]
    public void SwordsmanSkillsCastAndTheDamageNumberSequenceAreBitIdenticalToBeforeTheBatch(int job, int seed)
    {
        string observed = RunSeedScript(job, seed);
        Assert.Contains("pops=", observed);
        Pin("S-job" + job + "-seed" + seed, observed);
    }

    [Fact]
    public void TheSeedWorldReallyIsSensitiveToTheSeedAndTheScriptReallyHitsAndCasts()
    {
        // 前提(让上面的"逐位一致"不是空转):脚本里三个技能键都放得出、有命中;换一个种子伤害数字序列就变
        string a = RunSeedScript(JobCombatGate.None, 3);
        string b = RunSeedScript(JobCombatGate.None, 11);
        Assert.NotEqual(a, b);
        string dmgA = a.Split(';').First(x => x.StartsWith("dmg=", StringComparison.Ordinal));
        string dmgB = b.Split(';').First(x => x.StartsWith("dmg=", StringComparison.Ordinal));
        Assert.NotEqual(dmgA, dmgB);
        Assert.True(dmgA.Split(',').Length >= 4, "伤害数字太少:" + dmgA);
        Assert.Contains("A:Cast", a);
        Assert.Contains("S:Cast", a);
        Assert.Contains("D:Cast", a);
    }
}
