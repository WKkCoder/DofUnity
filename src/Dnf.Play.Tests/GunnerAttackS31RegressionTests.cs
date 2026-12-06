using System.Security.Cryptography;
using System.Text;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 回归(任务书 G.7):登记了 S31(借表、出身、保持阶段、S30 带前冲)之后,枪手会话里"没放新技能"的那些行为与没有它时逐步逐位一致——
/// 技能放出、命中数、伤害数字(两条伤害路:占位与原版公式,后者带固定种子的暴击随机数)、魔法值、冷却、怪物的位置 / 血量 / 阶段、技能对象。
/// <para>
/// 对照分两层:(1)与基点提交 <c>9e763145</c> 上记录的值逐位对照(<see cref="Baseline"/>,场景代码在基点上一字不差地跑过);(2)同一串输入在两个世界里跑,世界之差只有"S31 学没学"(S31 进快捷格 4 = 键 G,不改别的技能的格号):S58、S33、S30(不按方向键)的逐步签名必须逐位一致;
/// S30 顺按方向键时两个世界同样逐位一致(前冲在两边都发生,与 S31 无关)。S30 与 S31 自身的变化另有各自的测试。
/// 鬼剑士会话、离线演示、没开关的会话、没有职业档案的会话不认识 S31:见 <c>GunnerAttackRegistryTests</c> 与 <c>GunnerAttackS31Tests</c> 里
/// <c>NoOtherJobSeesS31…</c>、<c>OtherJobsAndTheSwordsmanSeeNoneOfTheNewRegistrations</c>(按职业与无职业两个入口查不到、<c>IsImplemented</c> 为假)。
/// </para>
/// </summary>
public class GunnerAttackS31RegressionTests
{
    private const int Steps = 90;

    /// <summary>一个步号的逐位签名:动作与动画帧、对象数、命中数、怪物(位置 / 血量 / 阶段)、主角位置、魔法值、三个槽的冷却、会话累计伤害。</summary>
    private static string Snapshot(AttackRig rig)
    {
        return string.Join("|", rig.Signature(), rig.Hero.X.ToString("F6"), rig.Hero.Y.ToString("F6"), rig.Mp,
            rig.Slot58.CooldownLeftMs, rig.Slot33.CooldownLeftMs, rig.Slot30?.CooldownLeftMs ?? -1.0, rig.S.TotalDamage);
    }

    private readonly record struct Run(List<string> Snapshots, int Hits, long TotalDamage, int MpSpent);

    private static string Digest(IEnumerable<string> lines)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(hash).Substring(0, 16).ToLowerInvariant();
    }

    /// <summary>一次运行的记录:可读的计数在前(命中、总伤害、花的蓝),逐步签名的摘要在后(计数先对不上就先看计数)。</summary>
    private static string Describe(Run run) => $"hits={run.Hits};total={run.TotalDamage};mp={run.MpSpent};fp={Digest(run.Snapshots)}";

    /// <summary>
    /// 学了 S58、S33(2 级)与 S30(<paramref name="learnS30"/>),<paramref name="learnS31"/> 为真再学 S31;第 0 步按 <paramref name="key"/> 并按住 <paramref name="castX"/>,
    /// 之后什么也不按,逐步记签名。怪物摆在近处(350、380、420)让技能打得到。
    /// </summary>
    private static Run Play(int job, bool learnS30, bool learnS31, bool damageModel, SkillKeys key, int castX, bool walkable = true)
    {
        using AttackRig rig = AttackRig.Create(job, 0, new[] { 350, 380, 420 }, learnS30: learnS30, learnS31: learnS31, damageModel: damageModel, map: walkable ? GunnerLookWorld.WalkableMap() : null);
        rig.Idle(30);                                       // 怪物过了出场阶段
        int mpBefore = rig.Mp;
        var snapshots = new List<string>();
        for (int i = 0; i < Steps; i++)
        {
            rig.Tick(i == 0 ? key : SkillKeys.None, dirX: i == 0 ? castX : 0);
            snapshots.Add(Snapshot(rig));
        }
        return new Run(snapshots, rig.S.Hits + rig.S.HeroObjectHits, rig.S.TotalDamage, mpBefore - rig.Mp);
    }

    // ------------------------------------------------------------------ 与基点的记录逐位一致(S58、S33、S30 不带方向键)

    // <BASELINE>
    /// <summary>
    /// 本批第一个改动之前的基点提交(<c>9e763145</c>)上记录的值:同一份场景代码(世界、输入、逐步签名的取法一字不差)在基点上跑过一遍,
    /// 每条记录前半是可读计数(命中、总伤害、花的蓝),后半是 90 步逐步签名的摘要。键 = 世界|职业|技能键|是否走伤害公式;
    /// 世界 learnS30 = 学了 S58、S33、S30(2 级),noS30 = 只学 S58、S33。主角站的是空地图(走不动),所以 S30 在这里没有前冲的可能。
    /// </summary>
    private static readonly Dictionary<string, string> Baseline = new Dictionary<string, string>
    {
        ["learnS30|2|A|False"] = "hits=6;total=132;mp=7;fp=cac8bb7b62dcd531",
        ["learnS30|2|A|True"] = "hits=6;total=3;mp=7;fp=b982c2a2cd41db36",
        ["learnS30|2|S|False"] = "hits=2;total=338;mp=11;fp=2a5913c215d914a0",
        ["learnS30|2|S|True"] = "hits=2;total=132;mp=11;fp=02cac3b5d6d51478",
        ["learnS30|2|F|False"] = "hits=2;total=182;mp=9;fp=b248ad7bb2c6459e",
        ["learnS30|2|F|True"] = "hits=2;total=110;mp=9;fp=42a13ab98ea1c1a9",
        ["noS30|2|A|True"] = "hits=6;total=3;mp=7;fp=cc22d2ea05286dec",
        ["noS30|2|S|True"] = "hits=2;total=132;mp=11;fp=49861a855a1d6156",
        ["learnS30|5|A|False"] = "hits=6;total=132;mp=7;fp=2932e398ff53171d",
        ["learnS30|5|A|True"] = "hits=6;total=3;mp=7;fp=3281b094d2577681",
        ["learnS30|5|S|False"] = "hits=2;total=338;mp=11;fp=2a5913c215d914a0",
        ["learnS30|5|S|True"] = "hits=2;total=132;mp=11;fp=02cac3b5d6d51478",
        ["learnS30|5|F|False"] = "hits=2;total=182;mp=9;fp=b248ad7bb2c6459e",
        ["learnS30|5|F|True"] = "hits=2;total=110;mp=9;fp=42a13ab98ea1c1a9",
        ["noS30|5|A|True"] = "hits=6;total=3;mp=7;fp=a07aa153b3c746c8",
        ["noS30|5|S|True"] = "hits=2;total=132;mp=11;fp=49861a855a1d6156",
    };
    // </BASELINE>

    [Fact]
    public void TheBaselineTableIsTheLiteralSetOfSixteenRecords()
    {
        // 表被删掉一项,下面按表驱动的用例也会少一项:把键集合钉成字面值
        Assert.Equal(new[]
        {
            "learnS30|2|A|False", "learnS30|2|A|True", "learnS30|2|S|False", "learnS30|2|S|True", "learnS30|2|F|False", "learnS30|2|F|True",
            "noS30|2|A|True", "noS30|2|S|True",
            "learnS30|5|A|False", "learnS30|5|A|True", "learnS30|5|S|False", "learnS30|5|S|True", "learnS30|5|F|False", "learnS30|5|F|True",
            "noS30|5|A|True", "noS30|5|S|True",
        }.OrderBy(k => k, StringComparer.Ordinal), Baseline.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(2, SkillKeys.A, false)]
    [InlineData(2, SkillKeys.A, true)]
    [InlineData(2, SkillKeys.S, false)]
    [InlineData(2, SkillKeys.S, true)]
    [InlineData(2, SkillKeys.F, false)]
    [InlineData(2, SkillKeys.F, true)]
    [InlineData(5, SkillKeys.A, false)]
    [InlineData(5, SkillKeys.A, true)]
    [InlineData(5, SkillKeys.S, false)]
    [InlineData(5, SkillKeys.S, true)]
    [InlineData(5, SkillKeys.F, false)]
    [InlineData(5, SkillKeys.F, true)]
    public void S58S33AndS30WithoutTheDirectionKeyReproduceTheRecordOfTheBaseCommitBitForBit(int job, SkillKeys key, bool damageModel)
    {
        string name = $"learnS30|{job}|{key}|{damageModel}";
        Assert.Equal(Baseline[name], Describe(Play(job, learnS30: true, learnS31: false, damageModel, key, 0, walkable: false)));
        // 学了 S31 的世界也要得到同一份记录(S31 不进这三个技能的任何一步)
        Assert.Equal(Baseline[name], Describe(Play(job, learnS30: true, learnS31: true, damageModel, key, 0, walkable: false)));
    }

    [Theory]
    [InlineData(2, SkillKeys.A)]
    [InlineData(2, SkillKeys.S)]
    [InlineData(5, SkillKeys.A)]
    [InlineData(5, SkillKeys.S)]
    public void WithoutS30TheOtherTwoSkillsReproduceTheRecordOfTheBaseCommitWhetherOrNotS31IsLearned(int job, SkillKeys key)
    {
        string name = $"noS30|{job}|{key}|True";
        Assert.Equal(Baseline[name], Describe(Play(job, learnS30: false, learnS31: false, damageModel: true, key, 0, walkable: false)));
        Assert.Equal(Baseline[name], Describe(Play(job, learnS30: false, learnS31: true, damageModel: true, key, 0, walkable: false)));
    }

    // ------------------------------------------------------------------ S58、S33、S30:学没学 S31 逐位一致

    [Theory]
    [InlineData(2, SkillKeys.A, 0, false)]
    [InlineData(2, SkillKeys.A, 0, true)]
    [InlineData(5, SkillKeys.A, 0, false)]
    [InlineData(5, SkillKeys.A, 0, true)]
    [InlineData(2, SkillKeys.S, 0, false)]
    [InlineData(2, SkillKeys.S, 0, true)]
    [InlineData(5, SkillKeys.S, 1, false)]
    [InlineData(5, SkillKeys.S, 1, true)]
    [InlineData(2, SkillKeys.F, 0, false)]
    [InlineData(2, SkillKeys.F, 0, true)]
    [InlineData(5, SkillKeys.F, 0, true)]
    [InlineData(2, SkillKeys.F, 1, false)]     // S30 顺按方向键:两个世界里前冲都发生,逐位一致
    [InlineData(2, SkillKeys.F, 1, true)]
    [InlineData(5, SkillKeys.F, 1, true)]
    public void LearningS31ChangesNothingStepByStepForTheOtherThreeSkills(int job, SkillKeys key, int castX, bool damageModel)
    {
        Run without = Play(job, learnS30: true, learnS31: false, damageModel, key, castX);
        Run with = Play(job, learnS30: true, learnS31: true, damageModel, key, castX);
        Assert.Equal(without.Snapshots, with.Snapshots);
        // 对照要有区分力:这一串输入里技能真的放出了、打到了人、花了蓝(不是两边都没动)
        Assert.True(without.Hits > 0, "这一串输入没有命中");
        Assert.True(without.TotalDamage > 0);
        Assert.True(without.MpSpent > 0);
        Assert.Equal(without.TotalDamage, with.TotalDamage);
        Assert.Equal(without.MpSpent, with.MpSpent);
    }

    [Theory]
    [InlineData(2, SkillKeys.A)]
    [InlineData(5, SkillKeys.A)]
    [InlineData(2, SkillKeys.S)]
    [InlineData(5, SkillKeys.S)]
    public void LearningS31WithoutItsLenderChangesNothingForS58AndS33Either(int job, SkillKeys key)
    {
        // 只学 S31、没学被借的 S30:S31 自己放不出,别的技能照旧
        Run without = Play(job, learnS30: false, learnS31: false, damageModel: true, key, 0);
        Run with = Play(job, learnS30: false, learnS31: true, damageModel: true, key, 0);
        Assert.Equal(without.Snapshots, with.Snapshots);
        Assert.True(without.Hits > 0 && without.TotalDamage > 0 && without.MpSpent > 0);
    }

    [Theory]
    [InlineData(SkillKeys.F)]
    [InlineData(SkillKeys.G)]
    public void WhenNeitherS30NorS31IsLearnedTheirKeysAreUnboundAndNothingMoves(SkillKeys key)
    {
        // S30 与 S31 都没学的会话:按 F、G 不放出、不花蓝、主角不动、不冲(两个键都没绑定)
        using AttackRig rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: false, learnS31: false, map: GunnerLookWorld.WalkableMap());
        rig.Idle(30);
        int mp = rig.Mp;
        rig.Tick(key, dirX: 1);                             // 这一步按着前:主角照常走一步(普通移动),但没有技能被放出
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
        double x = rig.Hero.X;
        rig.Idle(60);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0, rig.S.BodySlides);                  // 没有前冲发生
        Assert.Equal(0, rig.S.Hits);
        Assert.Equal(x, rig.Hero.X);                        // 走完那一步之后没有任何后续位移
    }

    // ------------------------------------------------------------------ 伤害数字的两条路都不受登记影响

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheFormulaDamageOfS58S33AndS30IsTheSameWhetherOrNotS31IsLearned(int job)
    {
        // 公式路径带固定种子的随机数(暴击等):两个世界的伤害序列必须一致——学了 S31 不得多消耗或少消耗一个随机数
        foreach (SkillKeys key in new[] { SkillKeys.A, SkillKeys.S, SkillKeys.F })
        {
            Run without = Play(job, learnS30: true, learnS31: false, damageModel: true, key, 0);
            Run with = Play(job, learnS30: true, learnS31: true, damageModel: true, key, 0);
            Assert.Equal(without.TotalDamage, with.TotalDamage);
            Assert.True(without.TotalDamage > 0);
        }
    }
}
