using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b × G-1c 整合:联网枪手进副本,外观链(G-1b,服务端的武器与时装画在主角身上,外观件在攻击面板里按 0 算)与占位攻击数值(G-1c,没武器的枪手面板补一份
/// 与同级鬼剑士持平的数)叠在一起时,面板的装备加成该是什么。
/// <para>
/// 规则:<b>外观链活动时,"有没有穿着武器"只看装备栏的武器格</b>(<see cref="HeroProgress.Worn"/>)。外观上的武器若不是装备栏里那件(只来自角色列表紧凑记录的枪),
/// 它的数值本来就按 0 算,所以不能让它挡掉占位——否则枪画在手上、面板不算它、占位又让位,每击回到 1 点。装备栏武器格有武器:面板里是那件自己的数,只算一次,没有占位。
/// 外观链没有或已失败(主角是 G-1 的基础外观):G-1c 现行规则(外观里有武器件也算穿着)。
/// 接线两处:造会话时的面板(<c>RoomCombatSession.Create</c>)与装备变更重算面板(外观链接管的那一支 <c>ApplyJobLookEquipment</c>,它不经过老路里 G-1c 的那一行,要自己补占位)。
/// </para>
/// 数据:<see cref="GunnerLookWorld"/>(G-1b 的合成世界)再追加占位武器脚本(G-1c 的 100、60、2.5、1.5,放在鬼剑士起手武器的路径上)。
/// 手算用的数:枪 <c>GunA</c> 物攻 777(别的三项 0)、中性枪 <c>GunNeutral</c> 全 0、戒指 <c>RingA</c> 物攻 33、上衣 <c>CoatA</c>(时装)脚本写了物攻 50;
/// 浮点都取二进制下精确的 0.25 的倍数。期望值全是手算的字面数。
/// </summary>
public sealed class JobCombatLookPlaceholderTests
{
    private static readonly (int, int, float, float) Placeholder = (100, 60, 2.5f, 1.5f);

    private static readonly (int, int, float, float) Nothing = (0, 0, 0f, 0f);

    private static readonly GunnerGear[] PlaceholderGear =
    {
        new GunnerGear(JobCombatPanel.PlaceholderWeaponPath, "[weapon]", 100, 60, 2.5f, 1.5f, layers: true),
    };

    private static GunnerLookWorld World(int job, bool damageModel = false, bool alsoSwordman = false)
    {
        return new GunnerLookWorld(job, alsoSwordman, PlaceholderGear, damageModel);
    }

    /// <summary>
    /// 装备栏的附加来源,专给注入故障用:第 <c>failOnCall</c> 次被问到属性项时抛一次异常(0 = 从不抛),其余次数一律答"没有附加";同时数被问了几次。
    /// 面板、生命值、外观链的算数都会问它,所以"第几次抛"可以把故障落到外观链算面板的那一步里。
    /// </summary>
    private sealed class FlakyOverlay : IEquipOverlay
    {
        private readonly int _failOnCall;

        public FlakyOverlay(int failOnCall)
        {
            _failOnCall = failOnCall;
        }

        public int Calls { get; private set; }

        public IReadOnlyList<EquipStats> Terms(EquipmentSlots slots)
        {
            Calls++;
            if (Calls == _failOnCall)
            {
                throw new InvalidOperationException("injected overlay failure");
            }
            return Array.Empty<EquipStats>();
        }
    }

    /// <summary>装备栏的附加来源:固定给一份属性项(让主角面板的物攻、魔攻是非零且互不相同的数,对调才看得出来)。</summary>
    private sealed class FixedOverlay : IEquipOverlay
    {
        private readonly IReadOnlyList<EquipStats> _terms;

        public FixedOverlay(EquipStats terms)
        {
            _terms = new[] { terms };
        }

        public IReadOnlyList<EquipStats> Terms(EquipmentSlots slots) => _terms;
    }

    private static (int, int, float, float) Equipment(RoomCombatSession s) => PlaceholderKit.Of(s.Panel.Equipment);

    /// <summary>每一次命中的伤害(按命中先后):按一次攻击键、放 600 毫秒,每步之后把新冒出来的怪物伤害数字收下;同时核对数字个数就是命中数、数字之和就是累计伤害。</summary>
    private static List<long> HitDamages(RoomCombatSession s)
    {
        var damages = new List<long>();
        var seen = new HashSet<HitPopup>();
        for (int t = 0; t < 600; t += 10)
        {
            s.Update(10, 0, 0, t == 0);
            foreach (HitPopup popup in s.Popups.ToList())
            {
                if (!popup.OnHero && seen.Add(popup))
                {
                    damages.Add(popup.Value);
                }
            }
        }
        Assert.Equal(s.Hits, damages.Count);
        Assert.Equal(s.TotalDamage, damages.Sum());
        return damages;
    }

    // ------------------------------------------------------------------ (a) 造会话:外观上的枪来自紧凑记录、装备栏武器格空 → 占位

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_drawn_only_from_the_compact_record_does_not_keep_the_placeholder_away_at_creation(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA) });          // 枪只在紧凑记录里:画得出来,但不进装备栏

        RoomCombatSession s = w.CreateSession(progress, true, 360);

        // 前提:外观链在起作用,枪画在主角手上,装备栏的武器格是空的
        Assert.True(s.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Null(progress.Worn.Get(EquipmentParts.Weapon));
        // 面板的装备加成恰是占位的四个数:不是 0(枪不进面板),不是枪的数(物攻 777),也不是枪加占位
        Assert.Equal(Placeholder, Equipment(s));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Avatars_with_numbers_stay_at_zero_and_the_placeholder_is_added_as_before(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;

        // 装备栏空,服务端的时装(上衣的脚本写了物攻 50):时装按 0,面板只有占位
        HeroProgress dressed = w.NewHeroWearing(fx.CoatA, fx.CapA);
        RoomCombatSession a = w.CreateSession(dressed, true, 360);
        Assert.True(a.JobLookActive);
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), GunnerLookWorld.ItemPaths(a.Hero.Outfit));
        Assert.Equal(Placeholder, Equipment(a));

        // 紧凑记录里一把枪加一件上衣:同样只有占位
        HeroProgress seeded = w.NewHero();
        seeded.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA), GunnerLookWorld.Slot(fx.CoatA) });
        RoomCombatSession b = w.CreateSession(seeded, true, 360);
        Assert.True(b.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(b.Hero.Outfit)));
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), GunnerLookWorld.ItemPaths(b.Hero.Outfit));
        Assert.Equal(Placeholder, Equipment(b));
    }

    // ------------------------------------------------------------------ (b) 装备栏穿着枪 → 只有枪的数

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_worn_in_the_equipment_bar_is_counted_once_and_the_placeholder_steps_aside(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;

        HeroProgress gunOnly = w.NewHeroWearing(fx.GunA);
        RoomCombatSession a = w.CreateSession(gunOnly, true, 360);
        Assert.True(a.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(a.Hero.Outfit)));       // 前提:枪画在手上
        Assert.NotNull(gunOnly.Worn.Get(EquipmentParts.Weapon));                                          // 前提:也在装备栏里
        Assert.Equal((777, 0, 0f, 0f), Equipment(a));                                                     // 只有这把枪的数,没有占位

        HeroProgress gunAndRing = w.NewHeroWearing(fx.GunA, fx.RingA, fx.CoatA);
        RoomCombatSession b = w.CreateSession(gunAndRing, true, 360);
        Assert.Equal((810, 0, 0f, 0f), Equipment(b));                                                     // 枪 777 + 戒指 33,时装不算

        // 数值全是 0 的枪也是"穿着武器":占位让位,面板全 0
        HeroProgress zeroGun = w.NewHeroWearing(fx.GunNeutral);
        RoomCombatSession c = w.CreateSession(zeroGun, true, 360);
        Assert.True(c.JobLookActive);
        Assert.NotNull(zeroGun.Worn.Get(EquipmentParts.Weapon));
        Assert.Equal(Nothing, Equipment(c));
    }

    // ------------------------------------------------------------------ (d) 装备变更重算(SyncProgress → ApplyJobLookEquipment)

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_equipment_change_recomputes_the_panel_with_the_placeholder_whenever_the_bar_holds_no_weapon(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(Placeholder, Equipment(s));

        // 戴戒指(物攻 33)与上衣时装:占位 + 戒指,时装不算
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.CoatA));
        s.SyncProgress();
        Assert.True(s.JobLookActive);
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));

        // 穿枪(物攻 777):只有枪与戒指的数,占位让位
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.GunA, fx.CoatA));
        s.SyncProgress();
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal((810, 0, 0f, 0f), Equipment(s));

        // 换成数值全 0 的枪:仍是"穿着武器",没有占位,只剩戒指
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.GunNeutral, fx.CoatA));
        s.SyncProgress();
        Assert.Equal((33, 0, 0f, 0f), Equipment(s));

        // 脱枪:占位补回来
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.CoatA));
        s.SyncProgress();
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));

        // 戒指也脱了:只有占位
        progress.ApplyOnlineItems(GunnerLookWorld.Sync());
        s.SyncProgress();
        Assert.Equal(Placeholder, Equipment(s));
        Assert.True(s.JobLookActive);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_that_arrives_from_the_compact_record_while_playing_does_not_cost_the_placeholder(int job)
    {
        // 装备版本没动、只有紧凑记录里的枪后到(SyncProgress 里"服务端外观变了"那一条分支):外观上画出枪,面板仍是占位
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.Equal(Placeholder, Equipment(s));
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        int equipBefore = progress.EquipVersion;

        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA) });
        Assert.Equal(equipBefore, progress.EquipVersion);
        s.SyncProgress();

        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));       // 前提:枪画上了
        Assert.True(s.JobLookActive);
        Assert.Equal(Placeholder, Equipment(s));
    }

    // ------------------------------------------------------------------ (e) 外观链造会话时就失败 → G-1c 现行规则

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_look_that_fails_while_the_session_is_created_leaves_the_panel_exactly_as_the_placeholder_rule_alone_would(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;

        // 紧凑记录里的枪图片被截断:造会话时外观链读它抛异常,记为失败、主角是基础外观、空手;装备栏空 → 占位照加(与没有外观链时的 G-1c 一样)
        HeroProgress seededBroken = w.NewHero();
        seededBroken.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunCorrupt) });
        RoomCombatSession a = w.CreateSession(seededBroken, true, 360);
        Assert.False(a.JobLookActive);
        Assert.Null(HeroLook.WeaponPathOf(a.Hero.Outfit));
        Assert.Equal(Placeholder, Equipment(a));

        // 装备栏里是一把好枪,另有一件会让外观链出错的灵气:外观链失败,装备栏里有武器 → 只有枪的数,没有占位
        HeroProgress barGun = w.NewHeroWearing(fx.GunA, fx.AuroraCorrupt);
        RoomCombatSession b = w.CreateSession(barGun, true, 360);
        Assert.False(b.JobLookActive);
        Assert.Equal((777, 0, 0f, 0f), Equipment(b));

        // 没武器、只有会出错的灵气:失败、占位照加
        HeroProgress auroraOnly = w.NewHeroWearing(fx.AuroraCorrupt);
        RoomCombatSession c = w.CreateSession(auroraOnly, true, 360);
        Assert.False(c.JobLookActive);
        Assert.Equal(Placeholder, Equipment(c));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_failed_look_over_an_outfit_that_already_holds_a_weapon_follows_the_old_rule_that_the_outfit_weapon_counts(int job)
    {
        // 外观链失败之后,主角退回造会话开始前的外观;那件外观里若本来就有武器(宿主不会这么给,测试手拼),G-1c 的规则是"外观里有武器就算穿着":只有这把枪的数,没有占位
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        JobCombatProfile profile = w.Profile;
        AvatarOutfit armed = PlaceholderKit.OutfitWithWeapon(fx, profile.CreateBaseOutfit(w.Assets), fx.GunA.EquPath);
        HeroProgress progress = w.NewHeroWearing(fx.AuroraCorrupt);

        RoomCombatSession s = PlaceholderKit.CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, progress, job);

        Assert.False(s.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));    // 前提:退回的外观里有枪
        Assert.Null(progress.Worn.Get(EquipmentParts.Weapon));                                         // 前提:装备栏的武器格是空的
        Assert.Equal((777, 0, 0f, 0f), Equipment(s));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_look_that_fails_inside_the_panel_step_lets_the_outfit_weapon_count_because_the_decision_follows_the_failure(int job)
    {
        // 外观链在"算面板"这一步里出错(WornStats 里抓住、记为失败、主角退回开始前的外观,再按老算法算一遍):占位让不让位要按失败之后的状态判,
        // 退回的外观里那把枪算穿着 → 只有枪的数,没有占位。若在 WornStats 之前就取了外观链的 Active(那时还是活动的),会按"只看装备栏"判,多补一份占位。
        // 故障靠附加来源注入:第 k 次被问到属性项时抛一次异常。k 落在外观链的 try 里就是上面的情形(老算法紧接着再问一次,这次不抛);落在别处(生命值取数等)异常照旧外传。
        // 先不抛数一遍总共问几次,再把 k 从 1 试到总数。
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        JobCombatProfile profile = w.Profile;
        AvatarOutfit armed = PlaceholderKit.OutfitWithWeapon(fx, profile.CreateBaseOutfit(w.Assets), fx.GunA.EquPath);

        RoomCombatSession Build(FlakyOverlay overlay)
        {
            HeroProgress progress = w.NewHero();
            progress.Worn.Overlay = overlay;
            return PlaceholderKit.CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, progress, job);
        }

        var counting = new FlakyOverlay(0);
        RoomCombatSession quiet = Build(counting);
        Assert.True(quiet.JobLookActive);                                              // 前提:不出故障时外观链在起作用
        Assert.Equal(Placeholder, Equipment(quiet));                                   // 此时外观上没有枪(服务端没给),占位在
        Assert.True(counting.Calls >= 3);

        int caughtByTheLook = 0;
        int escaped = 0;
        for (int failOnCall = 1; failOnCall <= counting.Calls; failOnCall++)
        {
            RoomCombatSession s;
            try
            {
                s = Build(new FlakyOverlay(failOnCall));
            }
            catch (InvalidOperationException e)
            {
                Assert.Equal("injected overlay failure", e.Message);                   // 落在外观链之外:异常照旧外传
                escaped++;
                continue;
            }
            Assert.False(s.JobLookActive);                                             // 落在外观链里:它拦住、记为失败
            Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));   // 主角退回开始前的外观:枪在手上
            Assert.Equal((777, 0, 0f, 0f), Equipment(s));                              // 外观里的枪算穿着:只有枪的数,没有占位
            caughtByTheLook++;
        }
        Assert.True(caughtByTheLook >= 1, "没有一次故障落进外观链的算面板那一步,这个测试没有测到东西");
        Assert.True(escaped >= 1, "没有一次故障落在外观链之外");
        Assert.Equal(counting.Calls, caughtByTheLook + escaped);
    }

    // ------------------------------------------------------------------ (f) 外观链在重算里出错 → 老路(G-1c 的那一行)接着办,占位仍在

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_look_that_fails_during_a_recalculation_hands_the_change_to_the_old_path_where_the_placeholder_is_still_added(int job)
    {
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(Placeholder, Equipment(s));

        // 戒指与一件会让外观链出错的灵气同一次下发:外观链在这一次换装里失败,由老路接着办;装备栏没有武器 → 占位 + 戒指
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.AuroraCorrupt));
        s.SyncProgress();
        Assert.False(s.JobLookActive);
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));

        // 此后一直走老路:穿枪 → 只有枪与戒指(装备栏有武器),脱枪 → 占位补回来
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.GunA));
        s.SyncProgress();
        Assert.False(s.JobLookActive);
        Assert.Equal((810, 0, 0f, 0f), Equipment(s));

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA));
        s.SyncProgress();
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void After_the_look_has_failed_the_old_path_changes_the_outfit_weapon_before_it_computes_the_panel(int job)
    {
        // 外观链失败之后的每一次换装:ApplyJobLookEquipment 一看外观链已不活动就返回 false,老路接手,老路的顺序是先换外观里的武器、重取常量,最后才算面板。
        // 入口若不看"是否已失败",已失败的外观链 Sync 是空操作、第二道检查照样返回 false,平常看不出区别;区别只在算面板出错时:面板会在换武器之前先被算一遍。
        // 所以让装备栏的附加来源在这次换装里第一次被问到时抛异常:异常照旧外传,但老路已经把枪换上、常量重取了。
        // (生产路径的进度带战斗用武器筛子,老路不会给基础外观换枪;这里造一个不带筛子的进度,枪才换得上、看得出先后,做法同 JobCombatLookCombatTests 里同类的测试。)
        using GunnerLookWorld w = World(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero(productionFilter: false);
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.True(s.JobLookActive);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.AuroraCorrupt));          // 会让外观链出错的灵气:外观链在这一次换装里失败
        s.SyncProgress();
        Assert.False(s.JobLookActive);
        Assert.False(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));   // 前提:主角手上还没有这把枪
        Assert.Equal((0, -1f), (s.WeaponStunMs, s.WeaponDelayRate));                                  // 前提:常量是空手的值

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA));
        progress.Worn.Overlay = new FlakyOverlay(1);
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => s.SyncProgress());
        Assert.Equal("injected overlay failure", e.Message);
        Assert.False(s.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));   // 老路先换上了枪……
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));   // ……重取了常量,面板那一步才出错
    }

    // ------------------------------------------------------------------ (g) 没有外观链的会话:与整合前逐项相同

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Sessions_without_a_look_chain_keep_the_old_panel_even_with_an_online_progress_that_holds_a_gun(int job)
    {
        using GunnerLookWorld w = World(job, alsoSwordman: true);
        GunnerShapedFixture fx = w.Fx;

        // 开关关(没有职业档案的默认路径):没有外观链、没有占位,面板按老算法(外观里没有武器,装备栏的数照算)
        HeroProgress barGun = w.NewHeroWearing(fx.GunA);
        RoomCombatSession offSwitch = w.CreateDefaultSession(barGun, true, 360);
        Assert.Equal(JobCombatGate.None, offSwitch.CombatJob);
        Assert.False(offSwitch.JobLookActive);
        Assert.Null(offSwitch.JobLookReport);
        Assert.Equal((777, 0, 0f, 0f), Equipment(offSwitch));

        HeroProgress bare = w.NewHero();
        RoomCombatSession offSwitchBare = w.CreateDefaultSession(bare, true, 360);
        Assert.Equal(Nothing, Equipment(offSwitchBare));                                // 没有档案:没有占位

        // 鬼剑士档案 + 联网进度:外观链只给枪手系,占位也只给枪手系
        HeroProgress seeded = w.NewHero();
        seeded.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA) });
        AvatarOutfit baseOutfit = w.Profile.CreateBaseOutfit(w.Assets);
        RoomCombatSession swordman = PlaceholderKit.CreateWith(fx, baseOutfit, fx.ChrPath, null, seeded, EquipRules.SwordmanJob);
        Assert.Equal(EquipRules.SwordmanJob, swordman.CombatJob);
        Assert.False(swordman.JobLookActive);
        Assert.Null(swordman.JobLookReport);
        Assert.Equal(Nothing, Equipment(swordman));
    }

    // ------------------------------------------------------------------ (h) 整局:每击是占位的手算数,不是 1

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_online_gunner_whose_gun_is_only_drawn_hits_with_the_placeholders_formula_damage_and_not_one_point(int job)
    {
        // 三只怪物站在 x = 350、360、370(怪物 1 级、零防御、生命 1),主角在 (300, 100) 朝右,按一次攻击键:第 0 段普攻的攻击框一次挥击打中三只。
        // 每击 = (武器物攻 × (10 × 0.01 + 1)) × (面板物攻 / 100 + 1) × 1.1(额外命中:每只怪都是这个主角第一次打),公式常量里的物理伤害常量是 100,取整向零。
        // 联网主角在合成数据里没有成长表,面板物攻是 0:占位 100 → 110 × 1 × 1.1 = 121。没有占位的老毛病是每击 1 点。
        using GunnerLookWorld w = World(job, damageModel: true);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunNeutral) });        // 枪只来自紧凑记录:画在手上,不进装备栏;中性枪不带武器常量,命中手感与空手一样
        RoomCombatSession s = w.CreateSession(progress, true, 350, 360, 370);

        Assert.True(s.UsesFormulaDamage);
        Assert.True(s.JobLookActive);
        Assert.True(HeroLook.SameEquipPath(fx.GunNeutral.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal(Placeholder, Equipment(s));
        Assert.Equal(0, s.Panel.PhysicalAttack);

        List<long> damages = HitDamages(s);

        Assert.Equal(new long[] { 121, 121, 121 }, damages);
        Assert.Equal(363, s.TotalDamage);
        Assert.Equal(3, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void With_the_gun_worn_in_the_bar_each_hit_is_that_guns_formula_damage_and_the_placeholder_adds_nothing(int job)
    {
        // 对照:同一个世界、同一场战斗,枪穿在装备栏里 → 物攻 777:777 × 1.1 = 854.7,面板物攻 0 → ×1 → ×1.1 = 940.17 → 940;占位若叠上去会是 (100 + 777) 的数
        using GunnerLookWorld w = World(job, damageModel: true);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA);
        RoomCombatSession s = w.CreateSession(progress, true, 350, 360, 370);
        Assert.True(s.UsesFormulaDamage);
        Assert.True(s.JobLookActive);
        Assert.Equal((777, 0, 0f, 0f), Equipment(s));

        List<long> damages = HitDamages(s);

        Assert.Equal(new long[] { 940, 940, 940 }, damages);
        Assert.Equal(2820, s.TotalDamage);
        Assert.Equal(3, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_equipment_change_while_the_look_is_active_reaches_the_damage_with_the_placeholder_included(int job)
    {
        // 战斗里的攻击者数值是面板换出来的:外观链接管的重算要把"占位 + 新戴的戒指"都带进去。
        // 占位 100 + 戒指 33 = 133 → 133 × 1.1 = 146.3 → 面板物攻 0 → ×1 → ×1.1 = 160.93 → 160
        using GunnerLookWorld w = World(job, damageModel: true);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunNeutral) });
        RoomCombatSession s = w.CreateSession(progress, true, 350, 360, 370);
        Assert.True(s.JobLookActive);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA));                      // 服务端发来装备数据:紧凑记录里的枪作废,装备栏只有一枚戒指
        s.SyncProgress();
        Assert.True(s.JobLookActive);
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));

        List<long> damages = HitDamages(s);

        Assert.Equal(new long[] { 160, 160, 160 }, damages);
        Assert.Equal(3, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_equipment_change_that_the_session_meets_after_it_took_over_the_progress_version_still_carries_the_new_panel_into_the_damage(int job)
    {
        // SyncProgress 里装备版本变了先走 ApplyEquipment,然后才按"进度版本"从属性重算面板。可会话自己加经验(没升级)时会把"进度版本"先记成最新的(GainExp),
        // 装备变更之后就没有第二次重算:外观链接管的这一支得自己把面板(物攻魔攻照旧、装备加成换新)与战斗里用的攻击者都换成新的。
        using GunnerLookWorld w = World(job, damageModel: true);
        GunnerShapedFixture fx = w.Fx;
        EquipStats attack = EquipStats.Empty.With(EquipStat.PhysicalAttack, 30).With(EquipStat.MagicalAttack, 10);      // 面板物攻 30、魔攻 10:互不相同才看得出对调

        HeroProgress Progress(params GunnerShapedFixture.LookItem[] items)
        {
            HeroProgress p = w.NewHero();
            p.Worn.Overlay = new FixedOverlay(attack);
            if (items.Length > 0)
            {
                p.ApplyOnlineItems(GunnerLookWorld.Sync(items));
            }
            return p;
        }

        HeroProgress progress = Progress();
        RoomCombatSession s = w.CreateSession(progress, true, 350, 360, 370);
        Assert.True(s.JobLookActive);
        Assert.Equal((30, 10), (s.Panel.PhysicalAttack, s.Panel.MagicalAttack));
        Assert.Equal(Placeholder, Equipment(s));

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA));                // 服务端发来装备:一枚戒指(物攻 33),装备版本变
        s.GainExp(1);                                                              // 没升级:会话把"进度版本"记成最新的,装备变更先被它盖过去
        Assert.Equal(0, s.LevelUps);
        s.SyncProgress();

        Assert.True(s.JobLookActive);
        Assert.Equal((30, 10), (s.Panel.PhysicalAttack, s.Panel.MagicalAttack));   // 物攻魔攻不对调
        Assert.Equal((133, 60, 2.5f, 1.5f), Equipment(s));                         // 占位 100 + 戒指 33

        // 对照:同样状态下(戒指在装备栏、同样的附加属性)新造的会话,每一击的伤害与它相同;并且与还没戴戒指的会话不同(不然这条对照什么也没证明)
        RoomCombatSession reference = w.CreateSession(Progress(fx.RingA), true, 350, 360, 370);
        reference.GainExp(1);
        RoomCombatSession ringless = w.CreateSession(Progress(), true, 350, 360, 370);
        List<long> got = HitDamages(s);
        List<long> want = HitDamages(reference);
        List<long> before = HitDamages(ringless);
        Assert.Equal(3, got.Count);
        Assert.Equal(want, got);
        Assert.NotEqual(before, got);
    }
}

/// <summary>
/// G-1b × G-1c 整合的单元测试:占位判定新增的可选参数 <c>outfitWeaponCounts</c>(外观里的武器算不算"穿着",缺省为真 = G-1c 的规则)与外观链、占位共用的
/// 装备栏武器格判定 <see cref="JobCombatPanel.SlotWeaponWorn"/>。数据与做法同 <see cref="JobCombatPanelTests"/>(G-1c 的合成夹具与手写的数,期望值是手算的字面数)。
/// 钉住的事:缺省与显式给真逐项一样;给假时只看装备栏;外观里有武器而装备栏空,是两种取值唯一不同的一格;读占位脚本的次数不因这个参数而变。
/// </summary>
public sealed class JobCombatPanelOutfitRuleTests
{
    private static readonly Func<string, EquipmentStats> PlaceholderReader = path => path == JobCombatPanel.PlaceholderWeaponPath ? PlaceholderKit.PlaceholderStats : default;

    private static HeroProgress Progress(bool slotWeapon)
    {
        HeroProgress progress = ExpTests.Progress();
        if (slotWeapon)
        {
            PlaceholderKit.Wear(progress, PlaceholderKit.Gear(1, PlaceholderKit.UnreadableWeaponPath, EquipmentParts.Weapon));    // 这件武器读不出外观,也读不到数值
        }
        return progress;
    }

    /// <summary>空手的主角;<paramref name="outfitWeapon"/> 为真时外观里穿上 <paramref name="job"/> 这个职业自己的真枪(夹具要是用这个职业造的)。</summary>
    private static TownHero Hero(GunnerShapedFixture fx, int job, bool outfitWeapon)
    {
        TownHero hero = fx.CreateHero();
        if (outfitWeapon)
        {
            Assert.True(HeroLook.TrySwapWeapon(fx.Assets, hero, PlaceholderKit.GunPath(job)));
        }
        return hero;
    }

    [Fact]
    public void The_slot_check_looks_at_the_weapon_slot_and_nothing_else()
    {
        Assert.False(JobCombatPanel.SlotWeaponWorn(null));
        Assert.False(JobCombatPanel.SlotWeaponWorn(Progress(false)));
        Assert.True(JobCombatPanel.SlotWeaponWorn(Progress(true)));

        HeroProgress ring = ExpTests.Progress();                                   // 装备栏里穿的不是武器
        PlaceholderKit.Wear(ring, PlaceholderKit.Gear(2, PlaceholderKit.RingPath, EquipmentParts.Ring));
        Assert.False(JobCombatPanel.SlotWeaponWorn(ring));
    }

    [Theory]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, true)]        // 外观里有武器、装备栏空:缺省(与显式给真)算穿着……
    [InlineData(true, false, false, false)]      // ……给假就不算:这是两种取值唯一不同的一格
    [InlineData(false, true, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, true)]
    public void The_outfit_weapon_counts_as_worn_only_when_asked_to_while_the_weapon_slot_always_counts(bool outfitWeapon, bool slotWeapon, bool outfitWeaponCounts, bool expected)
    {
        using GunnerShapedFixture fx = PlaceholderKit.Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = Hero(fx, JobCombatProfile.GunnerJob, outfitWeapon);
        HeroProgress progress = Progress(slotWeapon);

        Assert.Equal(expected, JobCombatPanel.WeaponWorn(hero, progress, outfitWeaponCounts));
        if (outfitWeaponCounts)
        {
            Assert.Equal(expected, JobCombatPanel.WeaponWorn(hero, progress));     // 缺省就是给真
        }
    }

    [Fact]
    public void Without_a_hero_or_a_progress_the_outfit_rule_changes_nothing_and_nothing_throws()
    {
        using GunnerShapedFixture fx = PlaceholderKit.Fixture(JobCombatProfile.GunnerJob);
        TownHero bare = fx.CreateHero();

        foreach (bool outfitWeaponCounts in new[] { true, false })
        {
            Assert.False(JobCombatPanel.WeaponWorn(null, null, outfitWeaponCounts));
            Assert.False(JobCombatPanel.WeaponWorn(bare, null, outfitWeaponCounts));
            Assert.False(JobCombatPanel.WeaponWorn(null, Progress(false), outfitWeaponCounts));
            Assert.True(JobCombatPanel.WeaponWorn(null, Progress(true), outfitWeaponCounts));
        }
    }

    [Theory]
    [InlineData(-1, true, false, false, false)]                                // 没有档案:没有占位
    [InlineData(0, true, false, false, false)]                                 // 鬼剑士档案:不论怎样都没有占位
    [InlineData(0, false, true, false, false)]
    [InlineData(0, true, true, true, false)]
    [InlineData(JobCombatProfile.GunnerJob, true, false, false, true)]         // 枪手、什么武器也没有:不论给真给假都补
    [InlineData(JobCombatProfile.FemaleGunnerJob, true, false, false, true)]
    [InlineData(JobCombatProfile.GunnerJob, false, false, false, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false, false, false, true)]
    [InlineData(JobCombatProfile.GunnerJob, true, true, false, false)]         // 外观里有武器、装备栏空:给真(G-1c)让位……
    [InlineData(JobCombatProfile.FemaleGunnerJob, true, true, false, false)]
    [InlineData(JobCombatProfile.GunnerJob, false, true, false, true)]         // ……给假(外观链活动的会话)照补
    [InlineData(JobCombatProfile.FemaleGunnerJob, false, true, false, true)]
    [InlineData(JobCombatProfile.GunnerJob, true, false, true, false)]         // 装备栏里有武器:不论给真给假都让位
    [InlineData(JobCombatProfile.FemaleGunnerJob, false, false, true, false)]
    [InlineData(JobCombatProfile.GunnerJob, false, true, true, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true, true, true, false)]
    public void The_placeholder_decision_follows_the_outfit_rule_per_call(int job, bool outfitWeaponCounts, bool outfitWeapon, bool slotWeapon, bool expected)
    {
        using GunnerShapedFixture fx = PlaceholderKit.Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = Hero(fx, JobCombatProfile.GunnerJob, outfitWeapon);
        HeroProgress progress = Progress(slotWeapon);

        Assert.Equal(expected, JobCombatPanel.GivesPlaceholder(JobCombatProfile.For(job), hero, progress, outfitWeaponCounts));
        if (outfitWeaponCounts)
        {
            Assert.Equal(expected, JobCombatPanel.GivesPlaceholder(JobCombatProfile.For(job), hero, progress));    // 缺省就是给真
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void With_the_outfit_rule_off_a_drawn_weapon_does_not_keep_the_placeholder_away_and_it_is_read_once(int job)
    {
        using GunnerShapedFixture fx = PlaceholderKit.Fixture(job);
        TownHero armed = Hero(fx, job, outfitWeapon: true);
        HeroProgress empty = Progress(false);
        var reads = new List<string>();
        Func<string, EquipmentStats> read = path =>
        {
            reads.Add(path);
            return PlaceholderReader(path);
        };
        var worn = new EquipmentStats(7, 5, 0.5f, 0.25f);

        // 外观里有枪、装备栏空:缺省(与显式给真)占位让位,原样返回、不读脚本
        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, read, JobCombatProfile.For(job), armed, empty)));
        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, read, JobCombatProfile.For(job), armed, empty, true)));
        Assert.Empty(reads);

        // 给假:占位照加,读一次占位那一件
        Assert.Equal((107, 65, 3.0f, 1.75f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, read, JobCombatProfile.For(job), armed, empty, false)));
        Assert.Equal(new[] { JobCombatPanel.PlaceholderWeaponPath }, reads);

        // 从数据里读的那个重载同样转发这个参数
        Assert.Equal((107, 65, 3.0f, 1.75f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, fx.Assets, JobCombatProfile.For(job), armed, empty, false)));
        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, fx.Assets, JobCombatProfile.For(job), armed, empty, true)));
        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, fx.Assets, JobCombatProfile.For(job), armed, empty)));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void With_the_outfit_rule_off_a_weapon_in_the_slot_still_makes_the_placeholder_step_aside(int job)
    {
        using GunnerShapedFixture fx = PlaceholderKit.Fixture(job);
        var worn = new EquipmentStats(7, 5, 0.5f, 0.25f);
        TownHero bare = Hero(fx, job, outfitWeapon: false);
        TownHero armed = Hero(fx, job, outfitWeapon: true);
        HeroProgress slot = Progress(true);

        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, PlaceholderReader, JobCombatProfile.For(job), bare, slot, false)));
        Assert.Equal((7, 5, 0.5f, 0.25f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, PlaceholderReader, JobCombatProfile.For(job), armed, slot, false)));
        // 对照:同样没有武器的外观 + 空的装备栏,给假与给真一样加占位
        Assert.Equal((107, 65, 3.0f, 1.75f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, PlaceholderReader, JobCombatProfile.For(job), bare, Progress(false), false)));
        Assert.Equal((107, 65, 3.0f, 1.75f), PlaceholderKit.Of(JobCombatPanel.WithPlaceholder(worn, PlaceholderReader, JobCombatProfile.For(job), bare, Progress(false), true)));
    }
}
