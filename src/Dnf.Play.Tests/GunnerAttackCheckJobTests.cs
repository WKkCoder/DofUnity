using Dnf.Cli;
using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<c>gunner-check attack</c> 一个职业的整套流程(<see cref="GunnerAttackCheck.AttackJob"/>:读技能目录、每种枪造一个格子的会话来源并整套核对)与它给每把枪造会话的入口
/// (<see cref="GunnerAttackCheck.MakeSession"/>),在合成世界上整条跑一遍:合成技能目录、合成枪资料表与合成武器,没有真实数字。
/// 钉三件事:(1)枪资料表里每一种有可画武器的枪各做一整套核对(每把枪一个"枪 N:"小节、小节里是成员各一行加取消一行),而不是只开了头;
/// (2)每把枪自己的核对出的失败(这里用"造不出会话"这种整把枪的失败)传到总计数里,命令因此退出码为 1;
/// (3)核对用的会话把圆形散布随机源换成恒返回 0 的(<see cref="GunnerShoot.NoScatter"/>),弹道与命中探测因此不依赖随机。
/// 合成世界里没有第二个非成员(弹药制增益 S04)的技能,所以每次整个职业的核对里固定有一条"S04 找不到"的失败,下面按这个事实断言(它也是"登记表或技能目录里找不到"那一支的覆盖)。
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed class GunnerAttackCheckJobTests : IDisposable
{
    private const int Job = JobCombatProfile.GunnerJob;
    private const int KindA = 0;
    private const int KindB = 3;
    private const int KindWithoutWeapon = 50;

    private readonly GunnerLookWorld _world = new(GunShotSpec.WithAttackSkills, Job);
    private readonly List<ItemInfo> _gear = new();
    private readonly RoomMonsterSpawn _sample;

    public GunnerAttackCheckJobTests()
    {
        var catalog = new ItemCatalog(_world.Data);
        foreach (int code in catalog.EquipmentCodes())
        {
            ItemInfo item = catalog.Get(code);
            if (item != null && item.IsEquipment && item.Code != _world.Fx.GunCorrupt.Code)      // 故意画不全的那把:AttackJob 里直接按武器取外观、不防读坏
            {
                _gear.Add(item);
            }
        }
        RoomMonsterSpawn? sample = GunnerShoot.FirstMonster(_world.Assets, GunnerShapedFixture.RoomMapPath);
        Assert.NotNull(sample);
        _sample = sample.Value;
    }

    public void Dispose()
    {
        _world.Dispose();
    }

    /// <summary>世界自带的枪资料表里挑出这几种枪的行(<paramref name="kinds"/> 里没有的种类不出现;<see cref="KindWithoutWeapon"/> 补一行没有数据的)。</summary>
    private GunInfoTable TableOf(params int[] kinds)
    {
        GunInfoTable all = new GameData(new PvfScriptSource(_world.Assets.Pvf)).GunInfo;
        var rows = all.Rows.Where(r => kinds.Contains(r.SubType)).ToList();
        if (kinds.Contains(KindWithoutWeapon))
        {
            rows.Add(new GunInfoRow(KindWithoutWeapon, null, null));
        }
        return new GunInfoTable(rows);
    }

    private (int Placeholders, GunnerShoot.Tally Tally, List<string> Lines) RunJob(GunInfoTable table, string mapPath)
    {
        var tally = new GunnerShoot.Tally();
        TextWriter old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        int placeholders;
        try
        {
            placeholders = AttackJob(_world.Assets, _world.Data, table, _gear, mapPath, _sample, Job, new Options(), tally);
        }
        finally
        {
            Console.SetOut(old);
        }
        List<string> lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        return (placeholders, tally, lines);
    }

    // ------------------------------------------------------------------ AttackJob:每种枪一整套

    [Fact]
    public void EveryGunKindWithADrawableWeaponGetsItsOwnSectionWithTheFullSetOfChecks()
    {
        (int _, GunnerShoot.Tally tally, List<string> lines) = RunJob(TableOf(KindA, KindB, KindWithoutWeapon), GunnerShapedFixture.RoomMapPath);

        // 前提:合成世界里这两种枪有能画全的武器,第三种(没有数据的那一行)没有
        int headA = lines.IndexOf("  枪 " + KindA + ":");
        int headB = lines.IndexOf("  枪 " + KindB + ":");
        Assert.True(headA >= 0 && headB > headA, string.Join("\n", lines));
        Assert.Equal(new[] { "  枪 " + KindA + ":", "  枪 " + KindB + ":" }, lines.Where(l => l.StartsWith("  枪 ", StringComparison.Ordinal)).ToArray());
        foreach (int head in new[] { headA, headB })
        {
            Assert.StartsWith("    S58:放出 通过、对象 通过、命中 通过、时长 通过", lines[head + 1]);
            Assert.StartsWith("    S33:放出 通过、对象 通过、命中 通过", lines[head + 2]);
            Assert.StartsWith("    S30:放出 通过、对象 通过、命中 通过", lines[head + 3]);
            Assert.StartsWith("    取消(链五步):成员 S58 S33 S30 允许 通过;非成员 S21 被挡 通过;成员被冷却或蓝量挡住时链继续 通过", lines[head + 4]);
        }
        // 总计数里有每把枪各自那一整套(几百项),失败只有职业层面的两条:S04 找不到、没有数据的那种枪没有武器
        Assert.True(tally.Checks > 200, "核对项数 " + tally.Checks);
        Assert.Equal(2, tally.Failures);
        Assert.Single(lines, l => l.Contains("[失败]") && l.Contains("S04"));
        Assert.Single(lines, l => l.Contains("[失败]") && l.Contains("枪 " + KindWithoutWeapon));
    }

    [Fact]
    public void EachGunAddsTheSameNumberOfChecksToTheTotalSoOmittingOneIsVisible()
    {
        int none = RunJob(TableOf(), GunnerShapedFixture.RoomMapPath).Tally.Checks;
        int one = RunJob(TableOf(KindA), GunnerShapedFixture.RoomMapPath).Tally.Checks;
        int two = RunJob(TableOf(KindA, KindB), GunnerShapedFixture.RoomMapPath).Tally.Checks;

        Assert.True(one > none, one + " 不大于 " + none);
        Assert.Equal(one - none, two - one);                          // 两种枪的整套核对一样大
    }

    [Fact]
    public void AFailureInAGunsOwnChecksReachesTheTotalForEveryGunOfTheTable()
    {
        // 副本房间的路径不对:每把枪造会话那一步都出错(抛异常或造不出),这条失败是 AttackGun 自己记的(不是 AttackJob 层面的);每把枪各一条
        (int _, GunnerShoot.Tally tally, List<string> lines) = RunJob(TableOf(KindA, KindB), "没有这个房间");

        List<string> perGun = lines.Where(l => l.Contains("[失败]") && l.Contains("职业 " + Job + " 枪 ")).ToList();
        Assert.Equal(2, perGun.Count);
        Assert.Contains(perGun, l => l.Contains("枪 " + KindA));
        Assert.Contains(perGun, l => l.Contains("枪 " + KindB));
        Assert.Equal(1 + 2, tally.Failures);                           // 加上固有的"S04 找不到"
        Assert.DoesNotContain(lines, l => l.StartsWith("    S58:", StringComparison.Ordinal));      // 会话都造不出,没有哪一组跑得起来
    }

    // ------------------------------------------------------------------ MakeSession:散布政策

    private GunnerWireCheck.Rig RigOfGun(int kind)
    {
        JobCombatProfile profile = JobCombatProfile.For(Job);
        AvatarOutfit baseOutfit = profile.CreateBaseOutfit(_world.Assets);
        Dictionary<int, ItemInfo> weapons = GunnerShoot.DrawableWeapons(_world.Assets, _gear, profile, baseOutfit, out int _, out int _);
        var rig = new GunnerWireCheck.Rig
        {
            Assets = _world.Assets,
            Data = _world.Data,
            MapPath = GunnerShapedFixture.RoomMapPath,
            Sample = _sample,
            Job = Job,
            Row = TableOf(kind).Rows.Single(),
            Weapon = weapons[kind],
            Opts = new Options(),
        };
        Assert.True(rig.Prepare());
        return rig;
    }

    private List<GunnerWireCheck.Pick> Picks()
    {
        SkillCatalog skills = SkillCatalog.Load(_world.Data, Job);
        JobRecipeEntry entry = SkillRecipes.Default.AllJobRecipes.First(e => e.Job == Job && e.Label == "S58");
        SkillDef def = skills.Find(entry.Recipe.SkillId);
        Assert.NotNull(def);
        return new List<GunnerWireCheck.Pick>
        {
            new GunnerWireCheck.Pick { Label = "S58", SkillId = entry.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = false },
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCheckSessionsDrawNoScatterSoTheBulletAndHitProbesDoNotDependOnRandomness(bool vitals)
    {
        GunnerWireCheck.Rig rig = RigOfGun(KindA);

        RoomCombatSession session = MakeSession(rig, Picks(), new AttackSessionRequest(vitals, new[] { 260 }));

        Assert.NotNull(session);
        Assert.NotNull(session.ScatterRandom);                 // 缺省是空(产品用自己的随机源);核对用的会话必须换成恒 0 的
        Assert.Equal(0, session.ScatterRandom(360));
        Assert.Equal(0, session.ScatterRandom(1));
        Assert.Equal(0, session.ScatterRandom(100000));
    }
}
