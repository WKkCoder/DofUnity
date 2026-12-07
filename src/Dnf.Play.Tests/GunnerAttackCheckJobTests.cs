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
/// (3)核对用的会话把圆形散布随机源换成恒返回 0 的(<see cref="GunnerShoot.NoScatter"/>),弹道与命中探测因此不依赖随机;
/// (4)职业层面打的两行("武器:能穿 … 覆盖枪的种类 …"与"未接线数据项 …")里的数,以及返回的未接线个数;(5)核对会话里怪物的摆法(地上、前方、同一深度)。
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

    private (int Placeholders, GunnerShoot.Tally Tally, List<string> Lines) RunJob(GunInfoTable table, string mapPath, GameData data = null)
    {
        var tally = new GunnerShoot.Tally();
        TextWriter old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        int placeholders;
        try
        {
            placeholders = AttackJob(_world.Assets, data ?? _world.Data, table, _gear, mapPath, _sample, Job, new Options(), tally);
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
            Assert.StartsWith("    S31:放出 通过、对象 通过、命中 通过", lines[head + 4]);          // M5b-1 起 S31 也是本命令的成员(借 S30 的表,所以同一轮里 S30 要学会)
            Assert.StartsWith("    取消(链五步):成员 S58 S33 S30 S31 允许 通过;非成员 S21 被挡 通过;成员被冷却或蓝量挡住时链继续 通过", lines[head + 5]);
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

    [Fact]
    public void AGunWhoseHeroSessionIsReportedUnbuildableByThePreparationStepIsRecordedAsAFailureAndGetsNoSection()
    {
        // 读不到鬼剑士的角色脚本(联网主角进度的成长曲线取自它,读不到就造不出进度):预备步骤返回假而不是抛异常——和上一条的坏房间路径不是同一支。
        // 这一支必须记一项失败,而不是悄悄什么都不核对就返回(那样整把枪的核对全部落空、命令还显示通过)
        CharacterDef sword = _world.Data.GetCharacter(EquipRules.SwordmanJob);
        Assert.NotNull(sword);
        var masked = new GameData(new MaskedScriptSource(_world.Data.Source, sword.Path));
        Assert.Null(masked.GetCharacter(EquipRules.SwordmanJob));

        (int _, GunnerShoot.Tally tally, List<string> lines) = RunJob(TableOf(KindA, KindB), GunnerShapedFixture.RoomMapPath, masked);

        string[] perGun = lines.Where(l => l.Contains("[失败]") && l.Contains("职业 " + Job + " 枪 ")).ToArray();
        Assert.Equal(new[]
        {
            "  [失败] 职业 " + Job + " 枪 " + KindA + " 的联网主角会话造不出",
            "  [失败] 职业 " + Job + " 枪 " + KindB + " 的联网主角会话造不出",
        }, perGun);
        Assert.Equal(1 + 2, tally.Failures);                           // 加上固有的"S04 找不到"
        Assert.DoesNotContain(lines, l => l.StartsWith("  枪 ", StringComparison.Ordinal));          // 没有造出会话,不打小节标题
    }

    // ------------------------------------------------------------------ AttackJob:武器行与未接线行

    [Fact]
    public void TheWeaponLineSaysHowManyWeaponsFitHowManyAreFullyDrawnAndHowManyGunKindsTheyCover()
    {
        JobCombatProfile profile = JobCombatProfile.For(Job);
        AvatarOutfit baseOutfit = profile.CreateBaseOutfit(_world.Assets);
        Dictionary<int, ItemInfo> weapons = GunnerShoot.DrawableWeapons(_world.Assets, _gear, profile, baseOutfit, out int usable, out int drawable);

        (int _, GunnerShoot.Tally _, List<string> lines) = RunJob(TableOf(), GunnerShapedFixture.RoomMapPath);

        // 前提:三个数两两不同,三个位置换一下就看得出
        Assert.True(usable != drawable && drawable != weapons.Count && usable != weapons.Count, usable + "/" + drawable + "/" + weapons.Count);
        string line = Assert.Single(lines, l => l.StartsWith("  武器:", StringComparison.Ordinal));
        Assert.Equal("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种", line);
    }

    [Fact]
    public void TheUnwiredCountOfAJobIsBothPrintedOnItsOwnLineAndReturned()
    {
        // 两个枪手职业登记的是同一份配方,所以在枪手职业之间看不出"统计时按职业过滤"有没有做(下一条用没有登记的职业 0 钉这一点)
        SkillCatalog skills = SkillCatalog.Load(_world.Data, Job);
        int own = SkillRecipes.Default.AllJobRecipes.Where(e => e.Job == Job).Sum(e => GunnerAttackRules.PlaceholderCount(e.Recipe, skills.Find(e.Recipe.SkillId)));
        Assert.True(own > 0, "前提:这个职业登记的技能里有未接线的数据项");

        (int placeholders, GunnerShoot.Tally _, List<string> lines) = RunJob(TableOf(), GunnerShapedFixture.RoomMapPath);

        Assert.Equal(own, placeholders);
        Assert.Single(lines, "  未接线数据项 " + own + " 个");
    }

    [Fact]
    public void AJobWithNothingRegisteredCountsNoUnwiredItemsEvenThoughTheGunnerJobsHaveSome()
    {
        // 职业 0(鬼剑士档案)在登记表里一条都没有:它的未接线数必须是 0,而不是把别的职业登记的也算进来
        Assert.Contains(SkillRecipes.Default.AllJobRecipes, e => e.Job != EquipRules.SwordmanJob);
        Assert.DoesNotContain(SkillRecipes.Default.AllJobRecipes, e => e.Job == EquipRules.SwordmanJob);
        using var swordWorld = new GunnerLookWorld(GunShotSpec.WithAttackSkills, EquipRules.SwordmanJob);
        var tally = new GunnerShoot.Tally();
        TextWriter old = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        int placeholders;
        try
        {
            placeholders = AttackJob(swordWorld.Assets, swordWorld.Data, new GunInfoTable(new List<GunInfoRow>()), new List<ItemInfo>(), GunnerShapedFixture.RoomMapPath, _sample,
                EquipRules.SwordmanJob, new Options(), tally);
        }
        finally
        {
            Console.SetOut(old);
        }

        List<string> lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Contains("  未接线数据项 0 个", lines);               // 前提:走到了这一行(没有在"没有档案或基础外观读不出"那一步提前返回)
        Assert.Equal(0, placeholders);
    }

    // ------------------------------------------------------------------ MakeSession:散布政策与怪物的摆法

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

    [Fact]
    public void TheMonstersOfACheckSessionStandOnTheGroundAtTheRequestedDistancesAheadOfTheHeroAtTheSameDepth()
    {
        GunnerWireCheck.Rig rig = RigOfGun(KindA);
        int[] distances = { 120, 260 };

        RoomCombatSession session = MakeSession(rig, Picks(), new AttackSessionRequest(false, distances));

        Assert.NotNull(session);
        Assert.Equal(distances.Length, session.Monsters.Count);
        double sign = rig.StartFacingLeft ? -1 : 1;
        for (int i = 0; i < distances.Length; i++)
        {
            Assert.Equal(Math.Round(rig.StartX + sign * distances[i]), session.Monsters[i].X);
            Assert.Equal(Math.Round(rig.StartY), session.Monsters[i].Y);
            Assert.Equal(0, session.Monsters[i].Z);                       // 站在地上,不是摆在半空
        }
    }

    [Fact]
    public void ASessionRequestIsNotToughUnlessItAsksToBe()
    {
        Assert.False(new AttackSessionRequest(true, new[] { 100 }).Tough);
        Assert.False(new AttackSessionRequest(false, new[] { 100 }, SessionCut.LenderZero).Tough);
        Assert.True(new AttackSessionRequest(false, new[] { 100 }, Tough: true).Tough);
        Assert.True(new AttackSessionRequest(false, new[] { 100 }, SessionCut.None, true).Tough);
    }

    [Fact]
    public void AToughRequestRaisesOnlyTheHealthOfEveryMonsterAndFillsItUp()
    {
        GunnerWireCheck.Rig rig = RigOfGun(KindA);
        int[] distances = { 120, 260 };
        RoomCombatSession plain = MakeSession(rig, Picks(), new AttackSessionRequest(false, distances));
        RoomCombatSession tough = MakeSession(rig, Picks(), new AttackSessionRequest(false, distances, Tough: true));
        Assert.NotNull(plain);
        Assert.NotNull(tough);
        Assert.Equal(distances.Length, plain.Monsters.Count);
        Assert.Equal(distances.Length, tough.Monsters.Count);

        for (int i = 0; i < distances.Length; i++)
        {
            MonsterActor p = plain.Monsters[i];
            MonsterActor t = tough.Monsters[i];
            // 普通的怪:房间里原来的血量,远小于加的点数(否则两种请求分不出来)
            Assert.Equal(p.HpMax, p.Hp);
            Assert.True(p.HpMax < ToughHpBonus, "普通怪的生命上限 " + p.HpMax);
            // 要挨得住的怪:生命上限正好多出 ToughHpBonus 点,当前生命补满
            Assert.Equal(p.HpMax + ToughHpBonus, t.HpMax);
            Assert.Equal(t.HpMax, t.Hp);
            // 只改血量:同一种怪、同一个位置、同一个类别
            Assert.Equal((p.Spawn.Code, p.Spawn.Class, p.IsBoss, p.X, p.Y, p.Z), (t.Spawn.Code, t.Spawn.Class, t.IsBoss, t.X, t.Y, t.Z));
            Assert.Equal(p.Level, t.Level);
        }
    }

    [Fact]
    public void AToughMonsterSurvivesAHitThatKillsAnOrdinaryOne()
    {
        GunnerWireCheck.Rig rig = RigOfGun(KindA);
        RoomCombatSession plain = MakeSession(rig, Picks(), new AttackSessionRequest(false, new[] { 120 }));
        RoomCombatSession tough = MakeSession(rig, Picks(), new AttackSessionRequest(false, new[] { 120 }, Tough: true));
        MonsterActor p = plain.Monsters.Single();
        MonsterActor t = tough.Monsters.Single();
        int big = p.Hp;                                          // 恰好够打死普通怪的一击

        p.ApplyHit(big, false, 0.0, false);
        t.ApplyHit(big, false, 0.0, false);
        Assert.False(p.IsAlive);
        Assert.True(t.IsAlive);

        t.ApplyHit(10_000_000, false, 0.0, false);              // 占位伤害一击远打不到的数:仍活着
        Assert.True(t.IsAlive);
    }

    [Fact]
    public void AToughMonstersExtraHealthHasNoTimeLimitWhileTheSessionRuns()
    {
        // 属性附体没有时限(时限参数 0):会话走几秒墙钟,上限一点不少、没有附体到期。限时的写法(哪怕只有 1 毫秒)到期后上限会掉回原值,
        // 而"当前生命保持不动"(SetHpMaxKeepingHp),采样里看不出来,但"整段核对期间一直皮"这个口径就丢了。
        GunnerWireCheck.Rig rig = RigOfGun(KindA);
        RoomCombatSession plain = MakeSession(rig, Picks(), new AttackSessionRequest(false, new[] { 120 }));
        RoomCombatSession tough = MakeSession(rig, Picks(), new AttackSessionRequest(false, new[] { 120 }, Tough: true));
        int ordinaryMax = plain.Monsters.Single().HpMax;
        MonsterActor t = tough.Monsters.Single();
        Assert.Equal(0, t.StatAppendagesExpired);
        for (int i = 0; i < 300; i++)
        {
            tough.Update(StepMs, 0, 0, false, false);
        }
        Assert.Equal(0, t.StatAppendagesExpired);
        Assert.Equal(ordinaryMax + ToughHpBonus, t.HpMax);
        Assert.Equal(1, t.StatAppendagesAdded);
    }

    [Fact]
    public void ARequestThatIsNotToughLeavesTheMonstersExactlyAsTheRoomMadeThem()
    {
        GunnerWireCheck.Rig rig = RigOfGun(KindA);
        RoomCombatSession first = MakeSession(rig, Picks(), new AttackSessionRequest(false, new[] { 120 }, SessionCut.None, false));
        RoomCombatSession second = MakeSession(rig, Picks(), new AttackSessionRequest(true, new[] { 120 }));
        Assert.Equal(first.Monsters.Single().HpMax, second.Monsters.Single().HpMax);
        Assert.True(first.Monsters.Single().HpMax < ToughHpBonus);
        Assert.Empty(first.Monsters.Single().StatAppendages.Items);
    }
}
