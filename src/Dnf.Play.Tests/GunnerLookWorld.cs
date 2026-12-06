using System.Text;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b 测试的整套合成世界:<see cref="GunnerShapedFixture"/>(角色脚本、两段普攻、迷你怪物、一张房间地图,加上 G-1b 追加的装备、图片与武器命中表,
/// 角色脚本、职业标签与装备根目录取自职业档案)与它配套的合成物品目录(<see cref="GunnerShapedFixture.BuildLookGameData"/>),
/// 以及造联网主角、造同步数据、造房间会话与"城镇那一侧"对照会话的小工具。装备一律是合成的,编号与颜色都是编的,与真实数据和真实账号无关。
/// <para>
/// 造出来的联网主角与生产路径一样装了"战斗用武器筛子"(<see cref="HeroProgress.RestrictCombatWeapon"/>,枪手的枪在鬼剑士外观上画不出来,宿主装的就是这样的筛子):
/// 所以战斗会话读 <see cref="HeroProgress.WeaponPath"/> 得 null、不会先于外观链把枪穿上,外观链接手之前主角是 G-1 的"基础外观、空手"。
/// </para>
/// </summary>
internal sealed class GunnerLookWorld : IDisposable
{
    /// <param name="job">枪手系职业号(2 或 5);数据里登记的就是它的角色脚本与外观目录。</param>
    /// <param name="alsoSwordman">职业 0 也登记到同一份角色脚本上:造"没有档案的默认路径"对照会话(<see cref="CreateDefaultSession"/>)用。</param>
    /// <param name="gear">
    /// G-1b × G-1c 整合测试追加:多放几份手写数值的装备脚本(见 <see cref="GunnerGear"/>),主要是 <see cref="JobCombatPanel.PlaceholderWeaponPath"/> 上的占位武器;
    /// 为 null(缺省)时数据与追加之前逐字节相同。
    /// </param>
    /// <param name="damageModel">同上,为真时战斗会话走原版伤害公式(见 <see cref="GunnerShapedFixture"/> 的同名选项);缺省为假。</param>
    public GunnerLookWorld(int job, bool alsoSwordman = false, IReadOnlyList<GunnerGear> gear = null, bool damageModel = false)
    {
        Job = job;
        Profile = JobCombatProfile.For(job);
        Fx = alsoSwordman
            ? new GunnerShapedFixture(Profile.ChrPath, Profile.JobTag, Profile.EquipRoot, false, null, gear, damageModel, job, EquipRules.SwordmanJob)
            : new GunnerShapedFixture(Profile.ChrPath, Profile.JobTag, Profile.EquipRoot, false, null, gear, damageModel, job);
        Data = Fx.BuildLookGameData();
    }

    /// <summary>
    /// G-2(跳跃射击)追加:带枪手子弹数据的世界(<paramref name="shots"/> 见 <see cref="GunShotSpec"/>:资料表、跳射 .ptl、被动对象、子弹动画、八件合成武器、角色脚本里的 [jumpattack info]),
    /// 其余与上面的构造一样;<paramref name="job"/> 可以是 0(鬼剑士档案:造"带枪的鬼剑士"对照会话)。
    /// </summary>
    public GunnerLookWorld(GunShotSpec shots, int job, bool alsoSwordman = false, bool damageModel = false)
    {
        Job = job;
        Profile = JobCombatProfile.For(job);
        Fx = alsoSwordman
            ? GunnerShapedFixture.WithShots(shots, Profile.ChrPath, Profile.JobTag, Profile.EquipRoot, damageModel, job, EquipRules.SwordmanJob)
            : GunnerShapedFixture.WithShots(shots, Profile.ChrPath, Profile.JobTag, Profile.EquipRoot, damageModel, job);
        Data = Fx.BuildLookGameData();
    }

    public int Job { get; }

    public JobCombatProfile Profile { get; }

    public GunnerShapedFixture Fx { get; }

    /// <summary>合成物品目录(游戏数据)。</summary>
    public GameData Data { get; }

    public DnfAssets Assets => Fx.Assets;

    public void Dispose()
    {
        Fx.Dispose();
    }

    // ------------------------------------------------------------------ 联网主角与同步数据

    /// <summary>联网主角档案:职业 <paramref name="job"/>(等级 20,名字是编的)。</summary>
    public static OnlineHeroProfile OnlineProfile(int job)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("Hero900"), 0, (byte)job, 0, 20, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    /// <summary>一个什么也没穿的联网主角进度;<paramref name="productionFilter"/> 为真时装上生产路径那样的战斗用武器筛子(见类说明)。</summary>
    public HeroProgress NewHero(bool productionFilter = true)
    {
        HeroProgress progress = HeroProgress.CreateOnline(Data, null, OnlineProfile(Job));
        Assert.NotNull(progress);
        Assert.True(progress.IsOnline);
        Assert.Equal(Job, progress.OnlineJob);
        if (productionFilter)
        {
            progress.RestrictCombatWeapon(_ => false);
        }
        return progress;
    }

    /// <summary>服务端的一条槽位记录:槽号就是这件装备的部位(时装 0 到 9、武器 10)。</summary>
    public static OnlineItemSlotEntry Slot(GunnerShapedFixture.LookItem item)
    {
        return new OnlineItemSlotEntry((ushort)item.Part, (uint)item.Code);
    }

    /// <summary>只含装备数据的同步包:部位 10 起的(武器、戒指)进身上装备栏(槽号就是部位),部位 0 到 9 的进时装(槽 0 到 9)。</summary>
    public static OnlineItemSyncData Sync(params GunnerShapedFixture.LookItem[] items)
    {
        var worn = new List<OnlineItemSlotEntry>();
        var avatars = new List<OnlineItemSlotEntry>();
        foreach (GunnerShapedFixture.LookItem item in items)
        {
            (item.Part >= EquipmentParts.Weapon ? worn : avatars).Add(Slot(item));
        }
        return new OnlineItemSyncData(
            hasGold: false,
            gold: 0,
            bagEntries: null,
            quickEntries: null,
            wornEquips: worn,
            hasBagData: false,
            hasEquipData: true,
            wornAvatars: avatars);
    }

    /// <summary>造一个穿着 <paramref name="items"/> 的联网主角进度(同步包已经应用)。</summary>
    public HeroProgress NewHeroWearing(params GunnerShapedFixture.LookItem[] items)
    {
        HeroProgress progress = NewHero();
        progress.ApplyOnlineItems(Sync(items));
        return progress;
    }

    // ------------------------------------------------------------------ 房间会话

    /// <summary>五块全可走的瓦片、没有怪物与背景的一间空房(怪物由出生点计划给)。</summary>
    public static RoomMap EmptyMap()
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
        }
        return new RoomMap("map/test/job-look.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    /// <summary>
    /// M5b-1 追加:通行表有 <paramref name="rows"/> 行(每行 12 像素)的可走空房。<see cref="EmptyMap()"/> 的通行表只有 6 行(世界 y &lt; 72),
    /// 主角站的 y = 100 在表外、一步也走不动;要测水平位移(前冲)的测试用这一张(y = 100 落在第 8 行,默认 10 行够用)。
    /// <paramref name="blockedColumn"/> 不为负时,那一列(全图的列号,每列 16 像素宽;瓦片号 = 列号 ÷ 14,瓦片内列 = 余数)整列挡路:
    /// 世界 x ∈ [16 × 列, 16 × 列 + 16) 走不进去,拿来量"撞墙停在墙前"。
    /// </summary>
    public static RoomMap WalkableMap(int blockedColumn = -1, int rows = 10)
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            var pass = new byte[14 * rows];
            if (blockedColumn >= 0 && blockedColumn / 14 == i)
            {
                for (int row = 0; row < rows; row++)
                {
                    pass[row * 14 + blockedColumn % 14] = 2;
                }
            }
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, pass));
        }
        return new RoomMap("map/test/job-look.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    /// <summary>同 <see cref="EmptyMap()"/>,房里另摆 <paramref name="objects"/>(被动物件;G-2 步 6 追加)。</summary>
    public static RoomMap EmptyMapWith(IReadOnlyList<PassivePlacement> objects)
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
        }
        return new RoomMap("map/test/job-look.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null, objects);
    }

    private static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> PlanAt(params int[] xs)
    {
        RoomMonsterSpawn[] plan = xs.Select(x => HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, x)).ToArray();
        return map => plan;
    }

    /// <summary>走职业档案的生产路径(宿主拼房间的那条):主角站在 (300, 100) 朝右;<paramref name="heroVitals"/> 为假时主角没有生命值(怪物打不到他)。</summary>
    public RoomCombatSession CreateSession(HeroProgress progress, bool heroVitals = false, params int[] monsterXs)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(
            Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, heroVitals, progress, PlanAt(monsterXs), Job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>同 <see cref="CreateSession"/>,房间地图由 <paramref name="map"/> 给(M5b-1:要测水平位移的测试给 <see cref="WalkableMap"/>)。</summary>
    public RoomCombatSession CreateSessionOn(RoomMap map, HeroProgress progress, bool heroVitals = false, params int[] monsterXs)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(
            Assets, map, new List<RoomGate>(), 300, 100, false, 1, heroVitals, progress, PlanAt(monsterXs), Job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>
    /// 同 <see cref="CreateSession"/>,怪物的种类与位置由 <paramref name="spawns"/> 逐个给(M3b-2b:自动瞄准的目标表要两种 [width] 不同的怪物;种类见 <see cref="GunnerShapedFixture.WideMonsterCode"/>)。
    /// </summary>
    public RoomCombatSession CreateSessionSpawning(HeroProgress progress, params RoomMonsterSpawn[] spawns)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(
            Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, false, progress, map => spawns, Job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>
    /// 同 <see cref="CreateSession"/>,房里在每个 <paramref name="crateXs"/>(进深 100)各摆一个可破坏的木桶(<see cref="GunShots.CrateObjectId"/>,打 1 下就碎;要用带子弹数据的世界)。
    /// </summary>
    public RoomCombatSession CreateSessionWithCrates(HeroProgress progress, int[] crateXs, params int[] monsterXs)
    {
        var crates = crateXs.Select(x => new PassivePlacement(GunShots.CrateObjectId, x, 100, 0)).ToList();
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(
            Assets, EmptyMapWith(crates), new List<RoomGate>(), 300, 100, false, 1, false, progress, PlanAt(monsterXs), Job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>
    /// 没有档案的默认路径(开关关着时宿主走的那条,与鬼剑士同一条造法):用本数据里登记的职业 0 的角色脚本造房间,不给职业号。
    /// 要用 <c>new GunnerLookWorld(job, alsoSwordman: true)</c> 造的世界。
    /// </summary>
    public RoomCombatSession CreateDefaultSession(HeroProgress progress, bool heroVitals = false, params int[] monsterXs)
    {
        RoomSession room = DemoRoom.CreateRoom(Assets, EmptyMap(), new List<RoomGate>(), Fx.CreateOutfit(), 300, 100, false, Fx.ChrPath, null);
        RoomCombatSession s = HostedRoomCombat.CreateSession(Assets, room, 1, heroVitals, progress, PlanAt(monsterXs));
        Assert.NotNull(s);
        return s;
    }

    // ------------------------------------------------------------------ 城镇那一侧的对照

    /// <summary>
    /// 城镇里同一个主角进度的外观:<see cref="AvatarSession.ForJob(DnfAssets, HeroProgress, JobLook, Func{AvatarOutfit})"/> 不给规则(城镇那一关),
    /// 同步到一个新造的主角上。返回会话(对账结果在 <see cref="AvatarSession.LookReport"/>)与主角。
    /// </summary>
    public (AvatarSession Session, TownHero Hero) TownSide(HeroProgress progress)
    {
        AvatarSession town = AvatarSession.ForJob(Assets, progress, JobLook.For(Job));
        Assert.True(town.Ready);
        TownHero hero = Fx.CreateHero();
        town.Sync(hero);
        return (town, hero);
    }

    // ------------------------------------------------------------------ 外观的"指纹"(逐件对比用)

    /// <summary>外观里穿着的装备脚本路径(不含皮肤),按放入顺序,统一小写。</summary>
    public static string[] ItemPaths(AvatarOutfit outfit)
    {
        return outfit.Items.Select(i => i.EquPath.ToLowerInvariant()).ToArray();
    }

    /// <summary>外观的图层:顺序键、层名、IMG 路径,按绘制顺序(键升序、同键先放进来的先画)。</summary>
    public static string[] LayerPrints(AvatarOutfit outfit)
    {
        return outfit.Layers.Select(l => l.Key + ":" + l.Name + ":" + l.ImagePath).ToArray();
    }

    /// <summary>外观的完整指纹:皮肤编号 + 装备路径序列 + 图层序列(两个外观"逐件相同"当且仅当指纹相等)。</summary>
    public static string[] Print(AvatarOutfit outfit)
    {
        return Expected(outfit.SkinNumber, ItemPaths(outfit), LayerPrints(outfit));
    }

    /// <summary>按 <see cref="Print"/> 的格式拼"期望的指纹":皮肤编号、装备路径(放入顺序)、图层(绘制顺序,<c>顺序键:层名:图片路径</c>)。测试里手算出三样东西,用它拼成可直接比较的数组。</summary>
    public static string[] Expected(int skin, IEnumerable<string> items, IEnumerable<string> layers)
    {
        var list = new List<string> { "skin=" + skin };
        list.AddRange(items.Select(p => "item=" + p));
        list.AddRange(layers.Select(p => "layer=" + p));
        return list.ToArray();
    }

    /// <summary>某件装备脚本相对装备根目录的完整路径(小写),例如 <c>Equ("avatar/cap/g1b_cap_a.equ")</c>。</summary>
    public string Equ(string relative)
    {
        return (Profile.EquipRoot.TrimEnd('/') + "/" + relative).ToLowerInvariant();
    }

    /// <summary>换装根目录下的图片(小写),例如 <c>Img("cap/gt_cap0102a.img")</c>。</summary>
    public string Img(string relative)
    {
        return (Fx.AvatarImageRoot + "/" + relative).ToLowerInvariant();
    }

    /// <summary>武器根目录下的图片(小写),例如 <c>WeaponImg("gun/gun0002b.img")</c>。</summary>
    public string WeaponImg(string relative)
    {
        string root = Fx.AvatarImageRoot.Substring(0, Fx.AvatarImageRoot.LastIndexOf('/')) + "/weapon";
        return (root + "/" + relative).ToLowerInvariant();
    }
}

/// <summary>
/// G-1b 测试里手算的期望值的零件:夹具"基础外观"(皮肤编号 0、默认头发、默认上衣)与单个图层的写法。
/// 图层写成 <c>顺序键:层名:图片路径</c>(同 <see cref="GunnerLookWorld.Print"/>);键与图片编号都是夹具数据里的字面数
/// (见 <see cref="GunnerShapedFixture"/> 的 G-1b 部分:头发 2222、上衣 1111 / 1112、帽子 3000 / 3100 ……,皮肤固定 650)。
/// </summary>
internal static class LookExpect
{
    /// <summary>基础外观里的默认头发脚本。</summary>
    public static string HairDefault(GunnerLookWorld w) => w.Equ("avatar/hair/ahair_default.equ");

    /// <summary>基础外观里的默认上衣脚本。</summary>
    public static string CoatDefault(GunnerLookWorld w) => w.Equ("avatar/coat/acoat_default.equ");

    /// <summary>换装根目录下的一个图层。</summary>
    public static string Layer(GunnerLookWorld w, int key, string name, string relative) => key + ":" + name + ":" + w.Img(relative);

    /// <summary>武器根目录下的一个图层。</summary>
    public static string WeaponLayer(GunnerLookWorld w, int key, string name, string relative) => key + ":" + name + ":" + w.WeaponImg(relative);

    /// <summary>皮肤图层(顺序键固定 650),身体图编号 <paramref name="number"/>。</summary>
    public static string Skin(GunnerLookWorld w, int number) => Layer(w, 650, "skin", "skin/gt_body" + number.ToString("D4") + ".img");

    /// <summary>基础外观的默认上衣图层。</summary>
    public static string CoatDefaultLayer(GunnerLookWorld w) => Layer(w, 1111, "coat_a", "coat/gt_coat0105a.img");

    /// <summary>基础外观的默认头发图层。</summary>
    public static string HairDefaultLayer(GunnerLookWorld w) => Layer(w, 2222, "hair_a", "hair/gt_hair0000a.img");

    /// <summary>帽子 <see cref="GunnerShapedFixture.CapA"/> 的两个图层。</summary>
    public static string[] CapLayers(GunnerLookWorld w) => new[]
    {
        Layer(w, 3000, "cap_a", "cap/gt_cap0102a.img"),
        Layer(w, 3100, "cap_b", "cap/gt_cap0102b.img"),
    };

    /// <summary>基础外观(没穿任何服务端装备)的完整指纹:皮肤 0;头发、上衣各一件;图层按键 650、1111、2222。</summary>
    public static string[] Base(GunnerLookWorld w)
    {
        return GunnerLookWorld.Expected(0, new[] { HairDefault(w), CoatDefault(w) }, new[] { Skin(w, 0), CoatDefaultLayer(w), HairDefaultLayer(w) });
    }

    /// <summary>
    /// G-1 的"手感"三条,穿不穿服务端装备都必须成立(外观只管画面,不碰战斗):
    /// 一击时长(第 0 段 100 + 100 + 放行值 150 = 350 毫秒、第 1 段 100 + 200 + 50 × 4 + 150 = 650 毫秒)、
    /// 身体动画的攻击框命中一次并把怪物击倒(主角 (300, 100) 朝右,第 0 段攻击框世界 x ∈ [320, 380],怪物 (360, 100) 的受击框 x ∈ [330, 370])、
    /// 第二次按键排队第 1 段、宽框够得着更远的怪物(乙 (420, 100) 的受击框 x ∈ [390, 430],只有第 1 段的宽框 x ∈ [320, 460] 够得着)。
    /// 会话由 <paramref name="make"/> 按怪物 x 位置现造。
    /// </summary>
    public static void AssertCombatFeel(Func<int[], RoomCombatSession> make)
    {
        RoomCombatSession durations = make(new[] { 360 });
        Assert.Equal(2, durations.Hero.AttackCount);
        Assert.Equal(new double[] { 350, 650 }, new[] { durations.Hero.AttackDurationMs(0), durations.Hero.AttackDurationMs(1) });

        RoomCombatSession single = make(new[] { 360 });
        MonsterActor monster = single.Monsters[0];
        int hpBefore = monster.Hp;
        bool knockedAtHit = false;
        for (int t = 0; t < 600; t += 10)
        {
            single.Update(10, 0, 0, t == 0);
            if (single.Hits > 0 && !knockedAtHit)
            {
                knockedAtHit = monster.IsKnockedDown;
            }
        }
        Assert.Equal(1, single.Hits);                       // 同一击只算一次
        Assert.True(monster.Hp < hpBefore);
        Assert.True(knockedAtHit);
        Assert.False(single.Hero.IsAttacking);              // 600 毫秒时一击早已放完

        RoomCombatSession chain = make(new[] { 360, 420 });
        for (int t = 0; t < 1200; t += 10)
        {
            chain.Update(10, 0, 0, t == 0 || t == 100);     // 起手后 100 毫秒再按一次:排队第 1 段
        }
        MonsterActor a = chain.Monsters[0], b = chain.Monsters[1];
        Assert.True(a.Hp < a.HpMax || !a.IsAlive);
        Assert.True(b.Hp < b.HpMax || !b.IsAlive, "乙应当被第 1 段的宽框打到");
        Assert.True(chain.Hits >= 2);
        Assert.False(chain.Hero.IsAttacking);               // 350 + 650 = 1000 毫秒放完(命中停顿再加几十毫秒)
    }
}
