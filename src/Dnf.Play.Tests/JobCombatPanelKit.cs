using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1c 的测试共用件:在 <see cref="GunnerShapedFixture"/> 之上摆几件数值手写的合成装备(数值都是随手写的小数,不是原版的),
/// 以及按职业档案造战斗会话的几个小函数。路径一律取自职业档案与 <see cref="JobCombatPanel.PlaceholderWeaponPath"/>,测试源码里不出现真实路径。
/// <list type="bullet">
/// <item>占位武器(放在鬼剑士起手武器的路径上):物攻 100、魔攻 60、物暴 2.5、魔暴 1.5。</item>
/// <item>枪手自己的真枪(外观穿得出来):物攻 40、魔攻 7、物暴 0.5、魔暴 0.25。</item>
/// <item>戒指:物攻 5、魔攻 3、物暴 0.25、魔暴 0。</item>
/// <item>写成 [Weapon](大小写不同)的武器:物攻 11,其余 0。</item>
/// <item>装备栏里的"读不到脚本的武器":脚本不存在,外观穿不出来、数值读不到——造"装备栏有武器而外观没有"的场面。</item>
/// </list>
/// </summary>
internal static class PlaceholderKit
{
    public enum PlaceholderData
    {
        /// <summary>占位武器的脚本在,四个数 100、60、2.5、1.5。</summary>
        Normal,

        /// <summary>占位武器的脚本不在(读不到)。</summary>
        Missing,

        /// <summary>占位武器的脚本在,但没有任何数值标签(全零)。</summary>
        Zero,
    }

    public const string RingPath = "equipment/test/ring.equ";

    public const string CasedWeaponPath = "equipment/test/cased-weapon.equ";

    /// <summary>装备栏里的武器:数据里没有这份脚本。</summary>
    public const string UnreadableWeaponPath = "equipment/test/unreadable-weapon.equ";

    public static readonly EquipmentStats PlaceholderStats = new EquipmentStats(100, 60, 2.5f, 1.5f);

    public static readonly EquipmentStats GunStats = new EquipmentStats(40, 7, 0.5f, 0.25f);

    public static readonly EquipmentStats RingStats = new EquipmentStats(5, 3, 0.25f, 0f);

    public static (int, int, float, float) Of(EquipmentStats s) => (s.PhysicalAttack, s.MagicalAttack, s.PhysicalCritical, s.MagicalCritical);

    /// <summary>枪手自己的真枪的脚本路径(这个职业的装备根目录下)。</summary>
    public static string GunPath(int job) => JobCombatProfile.For(job).EquipRoot + "/weapon/gun/gn_real.equ";

    /// <summary>
    /// 这个职业的合成数据:角色脚本、职业标签、装备根目录取自档案;<paramref name="alsoJobs"/> 里的职业号也登记到这份角色脚本上(造鬼剑士或"没有档案"的对照会话要登记职业 0);
    /// <paramref name="damageModel"/> 为真时战斗会话走原版伤害公式(见 <see cref="GunnerShapedFixture"/> 的同名选项)。
    /// </summary>
    public static GunnerShapedFixture Fixture(int job, PlaceholderData placeholder = PlaceholderData.Normal, bool damageModel = false, params int[] alsoJobs)
    {
        JobCombatProfile p = JobCombatProfile.For(job);
        var jobs = new List<int> { job };
        jobs.AddRange(alsoJobs);
        var gear = new List<GunnerGear>
        {
            new GunnerGear(GunPath(job), "[weapon]", 40, 7, 0.5f, 0.25f, layers: true),
            new GunnerGear(RingPath, "[ring]", 5, 3, 0.25f, 0f),
            new GunnerGear(CasedWeaponPath, "[Weapon]", 11, layers: true),
        };
        if (placeholder == PlaceholderData.Normal)
        {
            gear.Add(new GunnerGear(JobCombatPanel.PlaceholderWeaponPath, "[weapon]", 100, 60, 2.5f, 1.5f, layers: true));
        }
        else if (placeholder == PlaceholderData.Zero)
        {
            gear.Add(new GunnerGear(JobCombatPanel.PlaceholderWeaponPath, "[weapon]", layers: true));
        }
        return new GunnerShapedFixture(p.ChrPath, p.JobTag, p.EquipRoot, false, null, gear, damageModel, jobs.ToArray());
    }

    public static RoomMap EmptyMap()
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
        }
        return new RoomMap("map/test/job-panel.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    public static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> PlanAt(params int[] xs)
    {
        RoomMonsterSpawn[] plan = xs.Select(x => HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, x)).ToArray();
        return map => plan;
    }

    /// <summary>走职业档案的生产路径(宿主拼房间的那条):主角站在 (300, 100) 朝右,主角有生命值(攻击面板要有生命值才造得出来)。</summary>
    public static RoomCombatSession CreateJob(GunnerShapedFixture fx, int job, HeroProgress progress, int[] monsterXs = null, int seed = 1)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(fx.Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, seed, true, progress, PlanAt(monsterXs ?? new int[0]), job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>按给定的外观手拼房间再造会话:外观里已经带武器、档案是鬼剑士、没有档案这几种场面用;<paramref name="combatJob"/> 缺省是没有档案。</summary>
    public static RoomCombatSession CreateWith(GunnerShapedFixture fx, AvatarOutfit outfit, string chrPath, HoldFramePolicy policy, HeroProgress progress,
        int combatJob = JobCombatGate.None, int[] monsterXs = null, int seed = 1, bool vitals = true)
    {
        RoomSession room = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), outfit, 300, 100, false, chrPath, policy);
        return RoomCombatSession.Create(fx.Assets, room, seed, vitals, progress, spawnPlan: PlanAt(monsterXs ?? new int[0]), combatJob: combatJob);
    }

    /// <summary>这个职业的基础外观再穿上 <paramref name="weaponPath"/> 这件武器(脚本要在数据里、有本职业的图层)。</summary>
    public static AvatarOutfit OutfitWithWeapon(GunnerShapedFixture fx, AvatarOutfit baseOutfit, string weaponPath)
    {
        AvatarItem weapon = AvatarItem.Read(fx.Assets, baseOutfit.Class, weaponPath);
        Assert.NotNull(weapon);
        return baseOutfit.WithWeapon(weapon);
    }

    public static ItemInfo Gear(int code, string path, int part)
    {
        var item = new ItemInfo(code, path, ItemKind.Equipment) { Part = part, MinimumLevel = 1 };
        item.UsableJobs.Add(EquipRules.JobTag(EquipRules.SwordmanJob));
        return item;
    }

    /// <summary>放进背包并穿上(穿上的是背包里第一件,所以放进去的东西必须马上穿)。</summary>
    public static void Wear(HeroProgress progress, ItemInfo item)
    {
        progress.AddItem(item);
        Assert.Equal(EquipResult.Ok, progress.Equip(0));
    }
}
