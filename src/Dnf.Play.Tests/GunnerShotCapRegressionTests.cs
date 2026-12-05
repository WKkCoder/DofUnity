using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(A:S21 的"跳跃射击发射数上限"接进空中开枪序列)的回归:接线只许在"S21 此刻生效 + 枪手会话 + 这是跳射序列 + 枪种认得 + 这一列大于 0"时改发数上限,
/// 其余一切——S21 没放、放了但每一列都是 0 或负数、放了但只有别的枪种的列大于 0、放了但枪种不认得、放了但在地面链上、放了但在跳射开始之前已经到期、鬼剑士档案里挂着同样的增益——
/// <b>开枪数、子弹位置与角度、命中、伤害数字、声音、逐步的状态</b>必须与接线之前逐位一致。
/// <para>
/// 期望值是"旧路径的结果":P 族每个场景的代码一字不差地在基点提交(<c>5a7329f</c>,本批第一个改动之前)上跑过一遍,
/// 把逐步状态指纹的摘要与几个可读的计数记在 <see cref="Baseline"/> 里;现在的代码再跑同一个场景,必须得到同样的记录。
/// 摘要不可读,所以每条记录的前半是可读的计数(命中、总伤害、开枪数、空中放行次数……),摘要放在最后:计数先对不上就先看计数。
/// 场景两族:
/// <list type="bullet">
/// <item><b>P 族(没放 S21)</b>:合成枪手世界(<see cref="GunnerAimKit.Worlds"/>)里,男女两个枪手各穿五把标准枪,各打"站着连按""走几步起跳按住""原地起跳按住"三串输入;
/// 另有两把枪种不在 0 到 4 的特殊枪(陡射枪、大写类型枪)与鬼剑士档案穿着枪的对照。</item>
/// <item><b>N 族(S21 放了但不该起作用)</b>:同一批场景里挂一个按真登记折出来的 S21 形状增益(<see cref="GunnerShotCapKit.Aim"/>),记录必须<b>等于</b> P 族里对应场景的基点记录
/// (基点上 S21 的发射数列没有消费者,这些场景本来就与没放时相同;接线之后仍必须相同)。</item>
/// </list>
/// 全是合成数据;摘要里不含任何真实编号。
/// </para>
/// </summary>
public sealed class GunnerShotCapRegressionTests : IDisposable
{
    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // <BASELINE>
    /// <summary>每个场景在基点 <c>5a7329f</c> 上的记录值(可读计数 + 指纹摘要)。</summary>
    private static readonly Dictionary<string, string> Baseline = new Dictionary<string, string>
    {
        ["P-job2-capital-Air"] = "hits=0;total=0;kills=0;fired=3;releases=3;shotHits=0;pops=0;dmg=;fp=bcd965d0931c9b9b",
        ["P-job2-capital-JumpOnly"] = "hits=2;total=56;kills=2;fired=3;releases=3;shotHits=2;pops=2;dmg=28,28;fp=3d71c01b1a096430",
        ["P-job2-gun0-Air"] = "hits=0;total=0;kills=0;fired=6;releases=3;shotHits=0;pops=0;dmg=;fp=c384f4f9c65b6616",
        ["P-job2-gun0-Ground"] = "hits=2;total=56;kills=2;fired=4;releases=0;shotHits=2;pops=2;dmg=28,28;fp=5ac5afab71586b7f",
        ["P-job2-gun0-JumpOnly"] = "hits=2;total=56;kills=2;fired=11;releases=3;shotHits=2;pops=2;dmg=28,28;fp=ae3943b5d7fdda90",
        ["P-job2-gun1-Air"] = "hits=0;total=0;kills=0;fired=4;releases=2;shotHits=0;pops=0;dmg=;fp=d85268cb647c1462",
        ["P-job2-gun1-Ground"] = "hits=2;total=62;kills=2;fired=3;releases=0;shotHits=2;pops=2;dmg=31,31;fp=5201f9aff66ec020",
        ["P-job2-gun1-JumpOnly"] = "hits=2;total=62;kills=2;fired=5;releases=2;shotHits=2;pops=2;dmg=31,31;fp=a50740c2b0cbed8a",
        ["P-job2-gun2-Air"] = "hits=0;total=0;kills=0;fired=6;releases=3;shotHits=0;pops=0;dmg=;fp=b4d400aa9b0efa4d",
        ["P-job2-gun2-Ground"] = "hits=2;total=66;kills=2;fired=5;releases=0;shotHits=2;pops=2;dmg=33,33;fp=59bbb6dfaabf4f53",
        ["P-job2-gun2-JumpOnly"] = "hits=2;total=66;kills=2;fired=12;releases=3;shotHits=2;pops=2;dmg=33,33;fp=4fbf95151eb209ef",
        ["P-job2-gun3-Air"] = "hits=0;total=0;kills=0;fired=4;releases=1;shotHits=0;pops=0;dmg=;fp=0d7f4a95c3cd1b8e",
        ["P-job2-gun3-Ground"] = "hits=2;total=72;kills=2;fired=2;releases=0;shotHits=2;pops=2;dmg=36,36;fp=66215fe2647d3df9",
        ["P-job2-gun3-JumpOnly"] = "hits=2;total=72;kills=2;fired=5;releases=1;shotHits=2;pops=2;dmg=36,36;fp=c13e78903e544d6f",
        ["P-job2-gun4-Air"] = "hits=0;total=0;kills=0;fired=9;releases=4;shotHits=0;pops=0;dmg=;fp=79da995f4b9f86de",
        ["P-job2-gun4-Ground"] = "hits=2;total=76;kills=2;fired=6;releases=0;shotHits=2;pops=2;dmg=38,38;fp=7f047f1baa94703c",
        ["P-job2-gun4-JumpOnly"] = "hits=2;total=76;kills=2;fired=19;releases=4;shotHits=2;pops=2;dmg=38,38;fp=9bce1e5810b10a4a",
        ["P-job2-steep-Air"] = "hits=0;total=0;kills=0;fired=3;releases=3;shotHits=0;pops=0;dmg=;fp=0c983490f5055287",
        ["P-job2-steep-JumpOnly"] = "hits=2;total=56;kills=2;fired=3;releases=3;shotHits=2;pops=2;dmg=28,28;fp=f38fad6c3e759cfa",
        ["P-job5-capital-Air"] = "hits=0;total=0;kills=0;fired=3;releases=3;shotHits=0;pops=0;dmg=;fp=84aa592b6aadb013",
        ["P-job5-capital-JumpOnly"] = "hits=2;total=56;kills=2;fired=3;releases=3;shotHits=2;pops=2;dmg=28,28;fp=a4bbedb8dc3884e5",
        ["P-job5-gun0-Air"] = "hits=0;total=0;kills=0;fired=7;releases=3;shotHits=0;pops=0;dmg=;fp=f35c3549b9f9cdd6",
        ["P-job5-gun0-Ground"] = "hits=2;total=56;kills=2;fired=4;releases=0;shotHits=2;pops=2;dmg=28,28;fp=7da941d7e7c2f5bd",
        ["P-job5-gun0-JumpOnly"] = "hits=2;total=56;kills=2;fired=14;releases=3;shotHits=2;pops=2;dmg=28,28;fp=219882e9a6eda595",
        ["P-job5-gun1-Air"] = "hits=0;total=0;kills=0;fired=5;releases=2;shotHits=0;pops=0;dmg=;fp=d7e9d762e8607a47",
        ["P-job5-gun1-Ground"] = "hits=2;total=62;kills=2;fired=3;releases=0;shotHits=2;pops=2;dmg=31,31;fp=0f0217344f92cdbf",
        ["P-job5-gun1-JumpOnly"] = "hits=2;total=62;kills=2;fired=7;releases=2;shotHits=2;pops=2;dmg=31,31;fp=c6f2d5224c800084",
        ["P-job5-gun2-Air"] = "hits=0;total=0;kills=0;fired=6;releases=3;shotHits=0;pops=0;dmg=;fp=b1097e2037eb933f",
        ["P-job5-gun2-Ground"] = "hits=2;total=66;kills=2;fired=5;releases=0;shotHits=2;pops=2;dmg=33,33;fp=23ad9ca51193c9e3",
        ["P-job5-gun2-JumpOnly"] = "hits=2;total=66;kills=2;fired=12;releases=3;shotHits=2;pops=2;dmg=33,33;fp=1298435f8a4ee9a7",
        ["P-job5-gun3-Air"] = "hits=0;total=0;kills=0;fired=4;releases=1;shotHits=0;pops=0;dmg=;fp=ef6ea1a42f9713c4",
        ["P-job5-gun3-Ground"] = "hits=2;total=72;kills=2;fired=2;releases=0;shotHits=2;pops=2;dmg=36,36;fp=72f5f205e26f182f",
        ["P-job5-gun3-JumpOnly"] = "hits=2;total=72;kills=2;fired=5;releases=1;shotHits=2;pops=2;dmg=36,36;fp=f1b0b071e9999501",
        ["P-job5-gun4-Air"] = "hits=0;total=0;kills=0;fired=12;releases=4;shotHits=0;pops=0;dmg=;fp=f1b002f48b727bfb",
        ["P-job5-gun4-Ground"] = "hits=2;total=76;kills=2;fired=6;releases=0;shotHits=2;pops=2;dmg=38,38;fp=9c4e8e5f7e99e496",
        ["P-job5-gun4-JumpOnly"] = "hits=2;total=76;kills=2;fired=22;releases=4;shotHits=2;pops=2;dmg=38,38;fp=a4447bd2aa0ee418",
        ["P-job5-steep-Air"] = "hits=0;total=0;kills=0;fired=3;releases=3;shotHits=0;pops=0;dmg=;fp=4fbf69d27f4b3d93",
        ["P-job5-steep-JumpOnly"] = "hits=2;total=56;kills=2;fired=3;releases=3;shotHits=2;pops=2;dmg=28,28;fp=a16944773bc8df8b",
        ["P-swordsman-with-gun-Air"] = "hits=0;total=0;kills=0;fired=0;releases=0;shotHits=0;pops=0;dmg=;fp=f931a501d37adc35",
        ["P-swordsman-with-gun-Ground"] = "hits=1;total=28;kills=1;fired=0;releases=0;shotHits=0;pops=1;dmg=28;fp=4fa62d0f9fec3b3e",
    };
    // </BASELINE>

    // <PIN>
    private static void Pin(string key, string observed)
    {
        Assert.True(Baseline.TryGetValue(key, out string expected), "这个场景没有基点记录值:" + key + " => " + observed);
        Assert.Equal(expected, observed);
    }
    // </PIN>

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Digest(IEnumerable<string> lines)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(hash).Substring(0, 16).ToLowerInvariant();
    }

    // ================================================================== 场景驱动

    /// <summary>三串输入:站着连按、走几步起跳按住、原地起跳按住(同 M5a 回归的 P 族)。</summary>
    public enum Script
    {
        Ground = 0,
        Air = 1,
        JumpOnly = 2,
    }

    private const int Steps = 360;

    /// <summary>怪物清单:一只站在 450、一只在 500(都在射程里,地面链与跳射都打得到)。</summary>
    private const string Monsters = "450,100,0;500,101,0";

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
        b.Append(" | air ").Append(h.AirShotReleases).Append('/').Append(h.AirShotCount).Append('/').Append(h.AirShotStage);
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

    /// <summary>跑一串输入,返回记录(可读计数 + 指纹摘要)。</summary>
    private static string Run(RoomCombatSession s, Script script)
    {
        var lines = new List<string>();
        var cues = new List<SoundCue>();
        var log = new GunnerSeedKit.HitLog(s);
        for (int i = 0; i < Steps; i++)
        {
            Input(script, i, out int dirX, out int dirY, out bool press, out bool jump, out bool held);
            s.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            s.Update(10, dirX, dirY, press, jump);
            log.Collect();
            cues.Clear();
            s.DrainSounds(cues);
            lines.Add(Line(s, cues));
        }
        return "hits=" + s.Hits + ";total=" + s.TotalDamage + ";kills=" + s.Kills + ";fired=" + s.HeroShotsFired + ";releases=" + s.Hero.AirShotReleases
            + ";shotHits=" + s.HeroShotHits + ";pops=" + log.Hits.Count
            + ";dmg=" + string.Join(",", log.Hits.Take(6).Select(h => h.Damage + (h.Critical ? "c" : ""))) + ";fp=" + Digest(lines);
    }

    /// <summary>造会话:穿 <paramref name="gun"/> 这把枪,怪物按清单精确摆到位。</summary>
    private RoomCombatSession Build(int job, GunnerShapedFixture.LookItem gun)
    {
        (double X, double Y, double Z)[] list = GunnerAimKit.ParseMonsters(Monsters);
        GunnerLookWorld w = _worlds.World(job);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(gun), false, list.Select(m => (int)m.X).ToArray());
        for (int i = 0; i < list.Length; i++)
        {
            GunnerAimKit.Place(s.Monsters[i], list[i].X, list[i].Y, list[i].Z);
            Assert.Equal((list[i].X, list[i].Y), (s.Monsters[i].X, s.Monsters[i].Y));
        }
        return s;
    }

    private RoomCombatSession BuildStandard(int job, int gun)
    {
        return Build(job, _worlds.World(job).Fx.ShotGuns[gun]);
    }

    private RoomCombatSession BuildSpecial(int job, string gun)
    {
        GunnerShapedFixture fx = _worlds.World(job).Fx;
        return Build(job, gun == "steep" ? fx.ShotGunSteep : fx.ShotGunCapitalType);
    }

    private static string KeyOf(int job, string gun, Script script) => "P-job" + job + "-" + gun + "-" + script;

    public static IEnumerable<object[]> JobsGunsScripts()
    {
        foreach (int job in new[] { GunnerAimKit.MaleJob, GunnerAimKit.FemaleJob })
        {
            for (int gun = 0; gun < 5; gun++)
            {
                foreach (Script script in new[] { Script.Ground, Script.Air, Script.JumpOnly })
                {
                    yield return new object[] { job, gun, script };
                }
            }
        }
    }

    public static IEnumerable<object[]> JobsGunsGround()
    {
        foreach (object[] row in JobsGunsScripts())
        {
            if ((Script)row[2] == Script.Ground)
            {
                yield return row;
            }
        }
    }

    public static IEnumerable<object[]> SpecialGuns()
    {
        foreach (int job in new[] { GunnerAimKit.MaleJob, GunnerAimKit.FemaleJob })
        {
            foreach (string gun in new[] { "steep", "capital" })
            {
                foreach (Script script in new[] { Script.Air, Script.JumpOnly })
                {
                    yield return new object[] { job, gun, script };
                }
            }
        }
    }

    // ================================================================== P 族:S21 没放

    [Theory]
    [MemberData(nameof(JobsGunsScripts))]
    public void WithoutS21AGunnerPlaysExactlyAsBeforeTheBatch(int job, int gun, Script script)
    {
        RoomCombatSession s = BuildStandard(job, gun);
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
    }

    [Theory]
    [MemberData(nameof(SpecialGuns))]
    public void WithoutS21ASpecialGunOutsideTheFiveKindsPlaysExactlyAsBeforeTheBatch(int job, string gun, Script script)
    {
        RoomCombatSession s = BuildSpecial(job, gun);
        Pin(KeyOf(job, gun, script), Run(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void ASwordsmanProfileWearingAGunPlaysExactlyAsBeforeTheBatch(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 360);
        Assert.Null(s.Hero.AirShotPlanSource);
        Pin("P-swordsman-with-gun-" + script, Run(s, script));
    }

    // ================================================================== N 族:S21 放了但不该起作用(记录必须等于 P 族的基点记录)

    [Theory]
    [MemberData(nameof(JobsGunsScripts))]
    public void S21WithEveryColumnZeroChangesNothing(int job, int gun, Script script)
    {
        RoomCombatSession s = BuildStandard(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(0));
        Assert.Equal(1, s.Buffs.Count);
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
    }

    [Theory]
    [MemberData(nameof(JobsGunsScripts))]
    public void S21WithEveryColumnNegativeChangesNothing(int job, int gun, Script script)
    {
        RoomCombatSession s = BuildStandard(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(-4));
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
    }

    [Theory]
    [MemberData(nameof(JobsGunsScripts))]
    public void S21WhoseOnlyPositiveColumnsBelongToOtherGunKindsChangesNothing(int job, int gun, Script script)
    {
        // 五列里只有"这把枪的那一列"是 0,别的四列都大于 0:本枪种的列不大于 0,别的枪种的列一概不该被读
        int[] caps = GunnerShotCapKit.All(7);
        caps[gun] = 0;
        RoomCombatSession s = BuildStandard(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, caps);
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
    }

    [Theory]
    [MemberData(nameof(JobsGunsScripts))]
    public void S21ThatExpiredBeforeTheJumpShotBeginsChangesNothing(int job, int gun, Script script)
    {
        // 五列都大于 0,但只活 50 毫秒:第 12 步(120 毫秒)按攻击键时早已到期
        RoomCombatSession s = BuildStandard(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(5), durationMs: 50.0);
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
        Assert.Equal(1, s.Buffs.Expired);
    }

    [Theory]
    [MemberData(nameof(JobsGunsGround))]
    public void S21OnTheGroundChainChangesNothingEvenWithEveryColumnPositive(int job, int gun, Script script)
    {
        // 地面链只有站着连按那一串;跳射的两串在别的用例里测
        RoomCombatSession s = BuildStandard(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(6));
        Pin(KeyOf(job, "gun" + gun, script), Run(s, script));
    }

    [Theory]
    [MemberData(nameof(SpecialGuns))]
    public void S21WithEveryColumnPositiveChangesNothingForAGunKindOutsideTheFive(int job, string gun, Script script)
    {
        RoomCombatSession s = BuildSpecial(job, gun);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(6));
        Pin(KeyOf(job, gun, script), Run(s, script));
    }

    [Theory]
    [InlineData(Script.Ground)]
    [InlineData(Script.Air)]
    public void S21InASwordsmanProfileSessionChangesNothing(Script script)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, 0);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false, 360);
        GunnerShotCapKit.Aim(s.Buffs, GunnerShotCapKit.AimSkill, GunnerShotCapKit.All(6));
        Pin("P-swordsman-with-gun-" + script, Run(s, script));
    }
}
