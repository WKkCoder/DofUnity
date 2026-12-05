using System.Text;
using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.NetFake;
using Dnf.Render;
using Dnf.Script;
using static Dnf.Play.Tests.GunnerFixtureKit;
using TestData = Dnf.Data.Tests.TestData;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 V1 夹具挑选命令里"在已经打开的数据上挑出整套夹具"的那一步(<see cref="GunnerFixture.Resolve"/>),跑在合成世界上:
/// 带五种标准枪(武器 [sub type] 0 到 4)的神枪手世界(<see cref="GunnerLookWorld"/> + <see cref="GunShotSpec.Standard"/>)、合成技能目录与合成物品目录。
/// 钉住:每种枪各挑出自己的那一件、等级刚好够与差一级的两侧、枪资料表里没有这种枪、读不出枪资料表与技能目录、问题要一次收齐而不是见错就停,
/// 以及挑出来的参数交给假服的命令行解析器后原样读回。物品号、技能号与等级全是合成的,与真实数据无关;不读真数据。
/// </summary>
public sealed class GunnerFixtureResolveTests
{
    private const int NoSuchGunKind = 50;

    private static GunInfoTable TableOf(GunnerLookWorld world) => new GameData(new PvfScriptSource(world.Assets.Pvf)).GunInfo;

    private static GunnerFixture.Request Request(int job, int gunKind = 0, int level = 0, int batch = 1) => new GunnerFixture.Request(job, level, gunKind, batch, false, null);

    private static GunnerFixture.Resolved ResolveWith(GunnerLookWorld world, GunnerFixture.Request request, GameData items, GunInfoTable table, SkillCatalog skills)
    {
        return GunnerFixture.Resolve(request, world.Assets, items, table, skills, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows);
    }

    /// <summary>世界自带的物品目录、枪资料表与九条加被动都有定义的技能目录(<see cref="GunnerFixtureKit.Catalog"/>)。</summary>
    private static GunnerFixture.Resolved Resolve(GunnerLookWorld world, GunnerFixture.Request request) => ResolveWith(world, request, world.Data, TableOf(world), Catalog(world.Job));

    /// <summary>
    /// 与 <see cref="GunnerShapedFixture.BuildLookGameData"/> 同一批装备,但每件的装备脚本里多写一行 <c>[minimum level]</c>(<paramref name="minimumLevel"/> 按物品号给,没提到的写 0)。
    /// </summary>
    private static GameData ItemsWithMinimumLevels(GunnerLookWorld world, IReadOnlyDictionary<int, int> minimumLevel)
    {
        const byte tagType = (byte)TokenType.Tag;
        const byte intType = (byte)TokenType.Int;
        const byte strType = (byte)TokenType.String;
        var pool = new List<string>();
        var source = new MemoryScriptSource();
        int Intern(string text)
        {
            int at = pool.IndexOf(text);
            if (at < 0)
            {
                pool.Add(text);
                at = pool.Count - 1;
            }
            return at;
        }

        var list = new List<(byte Type, int Value)>();
        foreach (GunnerShapedFixture.LookItem item in world.Fx.LookItems)
        {
            list.Add((intType, item.Code));
            list.Add((strType, Intern(item.EquPath.Substring("equipment/".Length))));
            source.AddBytes(item.EquPath, TestData.BuildTokenScript(new (byte Type, int Value)[]
            {
                (tagType, Intern("[equipment type]")), (strType, Intern(item.Type)), (intType, 0),
                (tagType, Intern("[minimum level]")), (intType, minimumLevel.TryGetValue(item.Code, out int level) ? level : 0),
                (tagType, Intern("[usable job]")), (strType, Intern("[all]")),
            }));
        }
        source.AddBytes(ItemCatalog.EquipmentListPath, TestData.BuildTokenScript(list.ToArray()));
        source.AddBytes(GameData.StringTablePath, TestData.BuildStringTable(pool.Select(s => Encoding.ASCII.GetBytes(s)).ToList()));
        return new GameData(source);
    }

    /// <summary>
    /// 这个世界的目录里每种标准枪该挑出的那一件("目录里靠前的第一件画得全的"):种类 0 是中性枪、种类 1 是 A 枪(两件都在标准枪之前登记,[sub type] 与标准枪 0、1 相同),种类 2 到 4 就是标准枪自己。
    /// </summary>
    private static GunnerShapedFixture.LookItem ExpectedWeapon(GunnerLookWorld world, int kind)
    {
        return kind == 0 ? world.Fx.GunNeutral : kind == 1 ? world.Fx.GunA : world.Fx.ShotGuns[kind];
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 0)]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.GunnerJob, 3)]
    [InlineData(JobCombatProfile.GunnerJob, 4)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 0)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 3)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 4)]
    public void EachGunKindResolvesToItsOwnWeaponAndTheWholeFixtureForBothJobs(int job, int kind)
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, job);
        GunnerFixture.Resolved resolved = Resolve(world, Request(job, kind));
        Assert.Empty(resolved.Problems);
        GunnerFixture.Plan plan = Assert.IsType<GunnerFixture.Plan>(resolved.Plan);
        Assert.Equal(job, plan.Job);
        Assert.Equal(kind, plan.GunKind);
        Assert.Equal(ExpectedWeapon(world, kind).Code, plan.WeaponItem);                       // 这一种枪的那一件,不是别的种类的
        Assert.Equal(GunnerFixture.FloorLevel, plan.Level);                                    // 合成技能 10 级就解锁,缺省等级是下限
        Assert.Equal(10, plan.Skills.Count);                                                   // 九条加一条被动
        Assert.Equal(1, resolved.Passives);
        Assert.True(resolved.Drawable >= 5 && resolved.Usable >= resolved.Drawable, resolved.Usable + "/" + resolved.Drawable);
    }

    [Fact]
    public void TheFiveStandardGunKindsResolveToFiveDifferentWeapons()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        long[] weapons = Enumerable.Range(0, 5).Select(k => Resolve(world, Request(JobCombatProfile.GunnerJob, k)).Plan.WeaponItem).ToArray();
        Assert.Equal(5, weapons.Distinct().Count());
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    public void TheResolvedPlanBecomesFakeServerArgumentsThatReadBackUnchanged(int job, int batch)
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, job);
        GunnerFixture.Plan plan = Resolve(world, Request(job, 3, 0, batch)).Plan;
        Assert.True(FakeCommandLine.TryParse(GunnerFixture.Tokens(plan).ToArray(), null, out FakeCommandLine parsed));
        Assert.Equal((byte)job, parsed.Job);
        Assert.Equal((byte)GunnerFixture.FloorLevel, parsed.Level);
        Assert.Equal(new[] { new FakeEquipEntry(10, (uint)ExpectedWeapon(world, 3).Code) }, parsed.Equips.ToArray());
        Assert.Equal(10, parsed.Skills.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, parsed.Skills.Where(s => s.Slot < 6).Select(s => (int)s.Slot).OrderBy(x => x).ToArray());           // 主行六格放满
        Assert.Equal((ushort)GunnerFixture.FixtureSkillPoints, parsed.PveRemainSp);
    }

    [Fact]
    public void AGunKindWithoutARowInTheTableIsOneProblemAndNoWeaponIsLookedFor()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        Assert.Null(TableOf(world).Row(NoSuchGunKind));
        GunnerFixture.Resolved resolved = Resolve(world, Request(JobCombatProfile.GunnerJob, NoSuchGunKind));
        Assert.Null(resolved.Plan);
        string problem = Assert.Single(resolved.Problems);
        Assert.Contains("枪资料表里没有", problem);
        Assert.Equal(0, resolved.Usable);                                                      // 有问题就不再挑武器
        Assert.Equal(0, resolved.Drawable);
    }

    [Fact]
    public void ATableThatCannotBeReadIsOneProblemEvenWhenEverythingElseIsFine()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob), world.Data, null, Catalog(JobCombatProfile.GunnerJob));
        Assert.Null(resolved.Plan);
        Assert.Equal(new[] { "枪资料表读不出" }, resolved.Problems.ToArray());
    }

    [Fact]
    public void ASkillCatalogThatCannotBeReadIsOneProblemEvenWhenEverythingElseIsFine()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob), world.Data, TableOf(world), null);
        Assert.Null(resolved.Plan);
        Assert.Equal(new[] { "技能目录读不出" }, resolved.Problems.ToArray());
    }

    [Fact]
    public void EveryKindOfProblemIsCollectedInOnePassInsteadOfStoppingAtTheFirst()
    {
        // 枪资料表里没有这种枪 + 技能目录缺两条(S22、Pa):三项问题一次报全,每一项一条
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob, NoSuchGunKind), world.Data, TableOf(world), Catalog(JobCombatProfile.GunnerJob, 10, "S22", "Pa"));
        Assert.Null(resolved.Plan);
        Assert.Equal(3, resolved.Problems.Count);
        Assert.Equal(1, resolved.Problems.Count(p => p.Contains("枪资料表里没有")));
        Assert.Equal(1, resolved.Problems.Count(p => p.StartsWith("S22:")));
        Assert.Equal(1, resolved.Problems.Count(p => p.StartsWith("Pa:")));
        // 表读不出 + 目录读不出 + 目录里什么也没有的对照:各记各的
        GunnerFixture.Resolved both = ResolveWith(world, Request(JobCombatProfile.GunnerJob), world.Data, null, null);
        Assert.Equal(new[] { "枪资料表读不出", "技能目录读不出" }, both.Problems.ToArray());
    }

    [Theory]
    [InlineData(4, 10)]            // 低于每条技能的解锁等级:十条各一项问题,整套夹具不产出
    [InlineData(9, 10)]
    [InlineData(10, 0)]            // 刚好解锁:没有问题
    public void ARequestedLevelBelowTheUnlockOfEverySkillBlocksTheFixtureAndExactlyAtTheUnlockDoesNot(int level, int expectedProblems)
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GunnerFixture.Resolved resolved = Resolve(world, Request(JobCombatProfile.GunnerJob, 0, level));
        Assert.Equal(expectedProblems, resolved.Problems.Count);
        Assert.All(resolved.Problems, p => Assert.Contains("解锁等级高于主角等级", p));
        Assert.Equal(expectedProblems == 0, resolved.Plan != null);
        Assert.Equal(expectedProblems == 0 ? level : 0, resolved.Plan?.Level ?? 0);
    }

    [Fact]
    public void AJobWithoutAProfileIsOneProblemAndStillCollectsTheRest()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        const int jobWithoutProfile = 7;
        Assert.Null(JobCombatProfile.For(jobWithoutProfile));                                  // 前提:这个职业没有档案
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(jobWithoutProfile), world.Data, TableOf(world), new SkillCatalog(jobWithoutProfile, Array.Empty<SkillDef>()));
        Assert.Null(resolved.Plan);
        Assert.Equal(1, resolved.Problems.Count(p => p.Contains("没有档案")));
        Assert.Equal(9, resolved.Problems.Count(p => p.Contains("实际 0 条")));                // 登记表里也没有这个职业的九条:各记各的
        Assert.Equal(10, resolved.Problems.Count);
    }

    // ------------------------------------------------------------------ 候选里有一件外观图读不出来

    private static List<ItemInfo> AllGear(GunnerLookWorld world)
    {
        var catalog = new ItemCatalog(world.Data);
        return GunnerFixture.GearAt(catalog.EquipmentCodes().Select(catalog.Get), 85);
    }

    [Fact]
    public void ACorruptWeaponImageIsCountedAsWearableButNotDrawableAndTheOtherPicksAreUnchanged()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        List<ItemInfo> all = AllGear(world);
        ItemInfo corrupt = all.Single(i => i.Code == world.Fx.GunCorrupt.Code);
        JobCombatProfile profile = world.Profile;
        AvatarOutfit outfit = profile.CreateBaseOutfit(world.Assets);

        // 前提:整批筛法遇到这件会抛格式错误(下面走的是一件一件筛的降级)
        Assert.Throws<DnfFormatException>(() => GunnerShoot.DrawableWeapons(world.Assets, all, profile, outfit, out _, out _));

        // 同一批去掉读不出的那件:整批筛一次,是对照
        List<ItemInfo> clean = all.Where(i => i.Code != corrupt.Code).ToList();
        Dictionary<int, ItemInfo> expected = GunnerShoot.DrawableWeapons(world.Assets, clean, profile, outfit, out int cleanUsable, out int cleanDrawable);

        Dictionary<int, ItemInfo> picked = GunnerFixture.DrawableWeapons(world.Assets, all, profile, outfit, out int usable, out int drawable);
        Assert.Equal(expected.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Code)).ToArray(), picked.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Code)).ToArray());
        Assert.Equal(cleanUsable + 1, usable);                                                  // 读不出的那件算"能穿"
        Assert.Equal(cleanDrawable, drawable);                                                  // 但不算"画得全"
        Assert.Equal(all.Count(i => i.Part == EquipmentParts.Weapon), usable);                  // 这个世界里的武器都是任何职业能穿的
        Assert.True(drawable >= 5 && drawable < usable, drawable + "/" + usable);
    }

    [Fact]
    public void WithoutAnyUnreadableImageTheDropInGivesExactlyTheWholeBatchResult()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.FemaleGunnerJob);
        List<ItemInfo> clean = AllGear(world).Where(i => i.Code != world.Fx.GunCorrupt.Code).ToList();
        JobCombatProfile profile = world.Profile;
        AvatarOutfit outfit = profile.CreateBaseOutfit(world.Assets);
        Dictionary<int, ItemInfo> expected = GunnerShoot.DrawableWeapons(world.Assets, clean, profile, outfit, out int expectedUsable, out int expectedDrawable);
        Dictionary<int, ItemInfo> picked = GunnerFixture.DrawableWeapons(world.Assets, clean, profile, outfit, out int usable, out int drawable);
        Assert.Equal(expected.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Code)).ToArray(), picked.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.Code)).ToArray());
        Assert.Equal((expectedUsable, expectedDrawable), (usable, drawable));
    }

    [Fact]
    public void AnEarlierDrawableWeaponOfTheSameKindWinsInTheDropInJustAsInTheWholeBatch()
    {
        // 目录里同一种枪有两件画得全的时,取目录里靠前的那件(降级的一件一件筛也不例外):把 g1b 的 A 与标准枪 1 都放进来,它们都是 [sub type] 1
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        List<ItemInfo> all = AllGear(world);
        JobCombatProfile profile = world.Profile;
        AvatarOutfit outfit = profile.CreateBaseOutfit(world.Assets);
        ItemInfo gunA = all.Single(i => i.Code == world.Fx.GunA.Code);
        ItemInfo standardOne = all.Single(i => i.Code == world.Fx.ShotGuns[1].Code);
        int first = all.IndexOf(gunA) < all.IndexOf(standardOne) ? gunA.Code : standardOne.Code;
        int second = first == gunA.Code ? standardOne.Code : gunA.Code;
        Dictionary<int, ItemInfo> picked = GunnerFixture.DrawableWeapons(world.Assets, all, profile, outfit, out _, out _);
        Assert.Equal(first, picked[1].Code);
        // 把顺序倒过来再筛一次:赢家跟着变(证明取的是"靠前的",而不是某一件固定的)
        var reversed = new List<ItemInfo>(all);
        reversed.Reverse();
        Dictionary<int, ItemInfo> pickedReversed = GunnerFixture.DrawableWeapons(world.Assets, reversed, profile, outfit, out _, out _);
        Assert.Equal(second, pickedReversed[1].Code);
    }

    // ------------------------------------------------------------------ 等级够不够穿(物品的最低等级)

    /// <summary>每件候选的最低等级:种类 0 的中性枪 50、种类 1 的 A 枪 51、标准枪 2 到 4 各 52、53、54;标准枪 0 与 1(目录里排在中性枪与 A 枪之后)与别的装备都是 0。</summary>
    private static Dictionary<int, int> Levels(GunnerLookWorld world)
    {
        return new Dictionary<int, int>
        {
            [world.Fx.GunNeutral.Code] = 50,
            [world.Fx.GunA.Code] = 51,
            [world.Fx.ShotGuns[2].Code] = 52,
            [world.Fx.ShotGuns[3].Code] = 53,
            [world.Fx.ShotGuns[4].Code] = 54,
        };
    }

    [Theory]
    [InlineData(0, 49, "standard")]            // 中性枪差一级:穿不上,同一种枪里排在后面的标准枪 0 顶上
    [InlineData(0, 50, "first")]               // 刚好等于最低等级:能穿,而且目录里靠前
    [InlineData(1, 50, "standard")]
    [InlineData(1, 51, "first")]
    [InlineData(2, 51, "none")]                // 这种枪只有一件:差一级就没有
    [InlineData(2, 52, "first")]
    [InlineData(3, 52, "none")]
    [InlineData(3, 53, "first")]
    [InlineData(4, 53, "none")]
    [InlineData(4, 54, "first")]
    public void AWeaponIsOnlyPickedWhenTheHeroLevelReachesItsMinimumLevel(int kind, int level, string expected)
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GameData items = ItemsWithMinimumLevels(world, Levels(world));
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob, kind, level), items, TableOf(world), Catalog(JobCombatProfile.GunnerJob));
        if (expected == "none")
        {
            Assert.Null(resolved.Plan);
            string problem = Assert.Single(resolved.Problems);
            Assert.Contains("没有这个职业在该等级下能穿", problem);
            return;
        }
        Assert.Empty(resolved.Problems);
        Assert.Equal(level, resolved.Plan.Level);
        int wanted = expected == "first" ? ExpectedWeapon(world, kind).Code : world.Fx.ShotGuns[kind].Code;
        Assert.Equal(wanted, resolved.Plan.WeaponItem);
    }

    [Fact]
    public void TheCountsOfWearableWeaponsFollowTheHeroLevelAndNeverShrinkWhenTheLevelRises()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        GameData items = ItemsWithMinimumLevels(world, Levels(world));
        int previousUsable = -1;
        foreach (int level in new[] { 40, 50, 51, 52, 53, 54, 85 })
        {
            GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob, 0, level), items, TableOf(world), Catalog(JobCombatProfile.GunnerJob));
            Assert.True(resolved.Usable >= previousUsable, level + ":" + resolved.Usable + "<" + previousUsable);
            previousUsable = resolved.Usable;
        }
        // 40 级与 54 级之间恰好多出五把(五件有最低等级的武器各自在 50 到 54 级放行)
        GunnerFixture.Resolved low = ResolveWith(world, Request(JobCombatProfile.GunnerJob, 0, 40), items, TableOf(world), Catalog(JobCombatProfile.GunnerJob));
        GunnerFixture.Resolved high = ResolveWith(world, Request(JobCombatProfile.GunnerJob, 0, 54), items, TableOf(world), Catalog(JobCombatProfile.GunnerJob));
        Assert.Equal(5, high.Usable - low.Usable);
    }

    [Fact]
    public void WithoutAnyEquipmentInTheCatalogTheProblemSaysNothingIsWearable()
    {
        using var world = new GunnerLookWorld(GunShotSpec.Standard, JobCombatProfile.GunnerJob);
        var empty = new GameData(new MemoryScriptSource());
        GunnerFixture.Resolved resolved = ResolveWith(world, Request(JobCombatProfile.GunnerJob), empty, TableOf(world), Catalog(JobCombatProfile.GunnerJob));
        Assert.Null(resolved.Plan);
        string problem = Assert.Single(resolved.Problems);
        Assert.Contains("能穿 0 把", problem);
        Assert.Contains("画得全 0 把", problem);
        Assert.Equal(0, resolved.Usable);
        Assert.Equal(0, resolved.Drawable);
    }
}
