using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本底栏的技能显示来源(I-6,<see cref="DungeonSkillBar"/>)本身的行为,不带战斗会话:
/// 分类(A:有职业档案又有同职业的技能视图;B:有档案没视图或视图的职业对不上;C:联网鬼剑士、技能数据在主簿;D:其余)、
/// A 类的技能表(与城镇底栏同一个排法,逐槽相同)、SP 取视图簿、扩展行状态(画不画的条件、取哪本簿、缓存与重排次数)。
/// 数据是 <see cref="DungeonSkillWorld"/> 的合成世界,期望值是手算的字面数(摆放、等级、耗蓝、冷却都见那里)。
/// </summary>
public sealed class DungeonSkillBarTests
{
    private static readonly JobCombatProfile Gunner = JobCombatProfile.For(DungeonSkillWorld.GunnerJob);
    private static readonly JobCombatProfile FemaleGunner = JobCombatProfile.For(DungeonSkillWorld.FemaleGunnerJob);

    private static HeroProgress Offline(DungeonSkillWorld world)
    {
        return HeroProgress.Create(world.Data, world.Data.GetCharacter(DungeonSkillWorld.SlayerJob), MobRewardTable.Placeholder(world.Data.ExpTable));
    }

    // ------------------------------------------------------------------ 分类

    [Fact]
    public void A_class_needs_a_profile_and_a_view_of_the_same_job()
    {
        using var world = new DungeonSkillWorld();
        foreach ((int job, JobCombatProfile profile) in new[] { (DungeonSkillWorld.GunnerJob, Gunner), (DungeonSkillWorld.FemaleGunnerJob, FemaleGunner) })
        {
            HeroProgress hero = world.HeroWith(job, DungeonSkillWorld.MixedSync());
            Assert.Equal(job, hero.OnlineSkillView.Job);

            DungeonSkillBar bar = DungeonSkillBar.For(profile, hero);

            Assert.NotNull(bar);
            Assert.True(bar.IsJobView);
        }
    }

    [Fact]
    public void B_class_is_a_profile_without_a_view_of_that_job_and_gets_no_source()
    {
        using var world = new DungeonSkillWorld();

        // 有档案、联网主角没收到技能数据:没有视图
        HeroProgress unsynced = world.Hero(DungeonSkillWorld.GunnerJob);
        Assert.Null(unsynced.OnlineSkillView);
        Assert.Null(DungeonSkillBar.For(Gunner, unsynced));

        // 视图的职业与档案的职业对不上(职业 2 的视图,档案是职业 5)
        HeroProgress other = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        Assert.Equal(DungeonSkillWorld.GunnerJob, other.OnlineSkillView.Job);
        Assert.Null(DungeonSkillBar.For(FemaleGunner, other));

        // 有档案、进度是联网鬼剑士(技能落在主簿、没有视图)
        HeroProgress slayer = world.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());
        Assert.Null(slayer.OnlineSkillView);
        Assert.Null(DungeonSkillBar.For(Gunner, slayer));
    }

    [Fact]
    public void C_class_is_an_online_slayer_with_its_skill_data_in_the_main_book_and_has_no_job_view()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress slayer = world.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());
        Assert.True(slayer.HasSkillData);
        Assert.False(slayer.IsJobFallback);

        DungeonSkillBar bar = DungeonSkillBar.For(null, slayer);

        Assert.NotNull(bar);
        Assert.False(bar.IsJobView);
        Assert.Null(bar.SkillPoints);                                              // C 类的 SP 照旧取等级进度的
        Assert.Null(bar.CreateSkills(world.Data, world.Data.GetCharacter(DungeonSkillWorld.SlayerJob)));   // 技能表也照旧
    }

    [Fact]
    public void D_class_is_everything_else_and_gets_no_source()
    {
        using var world = new DungeonSkillWorld();
        using var noSlayerSkills = new DungeonSkillWorld(slayerSkills: false);

        Assert.Null(DungeonSkillBar.For(null, null));
        Assert.Null(DungeonSkillBar.For(Gunner, null));
        Assert.Null(DungeonSkillBar.For(null, Offline(world)));                        // 离线
        Assert.Null(DungeonSkillBar.For(Gunner, Offline(world)));

        // 联网的枪手但没开职业战斗(没有档案):退回鬼剑士的主簿那条路,不画扩展行
        HeroProgress gunnerWithView = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        Assert.True(gunnerWithView.IsJobFallback);
        Assert.NotNull(gunnerWithView.OnlineSkillView);
        Assert.Null(DungeonSkillBar.For(null, gunnerWithView));

        // 联网鬼剑士,但技能目录读不到(主簿没有技能数据)
        HeroProgress noData = noSlayerSkills.Hero(DungeonSkillWorld.SlayerJob);
        Assert.False(noData.HasSkillData);
        Assert.Null(DungeonSkillBar.For(null, noData));
    }

    // ------------------------------------------------------------------ A 类的技能表、SP

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_A_class_table_is_the_view_book_laid_out_like_the_town_bar_slot_by_slot(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        DungeonSkillBar bar = DungeonSkillBar.For(JobCombatProfile.For(job), hero);

        HeroSkills table = bar.CreateSkills(rig.Data, rig.Data.GetCharacter(job));
        HeroSkills expected = rig.ExpectedTable(hero);

        // 手算:主行六格 169 102 175 104 190 106,键 A S D F G H(位 1 2 4 8 16 32),等级 1 17 8 3 22 12
        Assert.Equal(job, table.Job);
        Assert.Equal(6, table.Slots.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, table.Slots.Select(s => s.Position).ToArray());
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32 }, table.Slots.Select(s => (int)s.Key).ToArray());
        Assert.Equal(new[] { 169, 102, 175, 104, 190, 106 }, table.Slots.Select(s => s.SkillId).ToArray());
        Assert.Equal(new[] { 1, 17, 8, 3, 22, 12 }, table.Slots.Select(s => s.Level).ToArray());
        Assert.Equal(new[] { 2, 20, 12, 20, 5, 20 }, table.Slots.Select(s => s.ConsumeMp).ToArray());
        Assert.Equal(new[] { 1500, 5000, 2000, 5000, 4000, 5000 }, table.Slots.Select(s => s.CooldownMs).ToArray());

        // 与"让技能簿按城镇的排法直接排"逐槽相同
        Assert.Equal(expected.Slots.Count, table.Slots.Count);
        for (int i = 0; i < expected.Slots.Count; i++)
        {
            Assert.Equal(expected.Slots[i].Position, table.Slots[i].Position);
            Assert.Equal(expected.Slots[i].Key, table.Slots[i].Key);
            Assert.Equal(expected.Slots[i].SkillId, table.Slots[i].SkillId);
            Assert.Equal(expected.Slots[i].Level, table.Slots[i].Level);
            Assert.Same(expected.Slots[i].Def, table.Slots[i].Def);
        }
    }

    [Fact]
    public void A_gap_in_the_quick_row_leaves_the_key_of_the_gap_unbound_and_each_cell_keeps_its_own_key()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        int[] quick = { 102, 0, DungeonSkillWorld.BackStep, 0, 104, DungeonSkillWorld.QuickStand };
        HeroProgress hero = rig.World.HeroWith(DungeonSkillWorld.GunnerJob,
            DungeonSkillWorld.Sync(5, 0, quick, new[] { 3, 0, 1, 0, 6, 22 }, new int[6], new int[6]));
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);

        HeroSkills table = bar.CreateSkills(rig.Data, rig.Data.GetCharacter(DungeonSkillWorld.GunnerJob));

        // 槽号不等于格号:格 0、2、4、5 有技能,键 A D G H
        Assert.Equal(new[] { 0, 2, 4, 5 }, table.Slots.Select(s => s.Position).ToArray());
        Assert.Equal(new[] { SkillKeys.A, SkillKeys.D, SkillKeys.G, SkillKeys.H }, table.Slots.Select(s => s.Key).ToArray());
        Assert.Equal(new[] { 102, 169, 104, 190 }, table.Slots.Select(s => s.SkillId).ToArray());
        Assert.Equal(169, table.SlotOf(SkillKeys.D).SkillId);
        Assert.Null(table.SlotOf(SkillKeys.S));
        Assert.Null(table.SlotOf(SkillKeys.F));
    }

    [Fact]
    public void The_A_class_sp_is_the_view_book_sp_not_the_main_book_sp()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);

        Assert.Equal(DungeonSkillWorld.MixedSp, bar.SkillPoints);
        Assert.Equal(DungeonSkillWorld.MixedSp, hero.OnlineSkillView.Skills.Sp);
        Assert.Equal(DungeonSkillWorld.MainBookSp, hero.SkillPoints);              // 等级进度自己的(主簿)是另一个数,以前副本底栏画的就是它
        Assert.NotEqual(hero.SkillPoints, bar.SkillPoints);
    }

    // ------------------------------------------------------------------ 扩展行状态

    [Fact]
    public void The_A_class_extension_states_come_from_the_view_book_with_town_style_cells()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);

        IReadOnlyList<HudSkillState> states = bar.ExtensionStates();

        // 手算:格 0 到 5 放 111 176 113 180 115 116,等级 5 14 3 26 9 20;能放、没有冷却、小字不灰(与城镇底栏同一个状态)
        Assert.NotNull(states);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, states.Select(s => s.Slot).ToArray());
        Assert.Equal(new[] { 111, 176, 113, 180, 115, 116 }, states.Select(s => s.Def.Id).ToArray());
        Assert.Equal(new[] { 5, 14, 3, 26, 9, 20 }, states.Select(s => s.Level).ToArray());
        Assert.All(states, s =>
        {
            Assert.True(s.Usable);
            Assert.Equal(0.0, s.CooldownFraction);
            Assert.False(s.LabelGray);
        });
        Assert.Same(hero.OnlineSkillView.Skills.Catalog.Find(176), states[1].Def);   // 取视图簿的目录
    }

    [Fact]
    public void The_C_class_extension_states_come_from_the_main_book()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress slayer = world.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());
        DungeonSkillBar bar = DungeonSkillBar.For(null, slayer);

        IReadOnlyList<HudSkillState> states = bar.ExtensionStates();

        // 扩展行只有第一格:207,6 级
        HudSkillState only = Assert.Single(states);
        Assert.Equal((0, 207, 6), (only.Slot, only.Def.Id, only.Level));
        Assert.Same(slayer.Skills.Catalog.Find(207), only.Def);
    }

    [Fact]
    public void Extension_states_are_absent_without_data_or_without_a_known_skill_in_the_cells()
    {
        using var world = new DungeonSkillWorld();

        // 扩展行六格都是目录里没有的技能号:有数据,但一格也认不得
        var unknown = DungeonSkillWorld.Sync(5, 0, DungeonSkillWorld.MixedQuick, DungeonSkillWorld.MixedQuickLevels,
            new[] { 191, 192, 193, 194, 195, 196 }, new[] { 1, 1, 1, 1, 1, 1 });
        HeroProgress allUnknown = world.HeroWith(DungeonSkillWorld.GunnerJob, unknown);
        Assert.Equal(new[] { 191, 192, 193, 194, 195, 196 }, allUnknown.OnlineExtensionCells);
        DungeonSkillBar unknownBar = DungeonSkillBar.For(Gunner, allUnknown);
        Assert.Null(unknownBar.ExtensionStates());
        Assert.Null(unknownBar.ExtensionStates());
        Assert.Equal(1, unknownBar.ExtensionRebuildCount);                             // 有数据:排一次得出"没有可画的",之后同样的数据不再重排

        // 扩展行六格都是空格
        HeroProgress empty = world.HeroWith(DungeonSkillWorld.GunnerJob,
            DungeonSkillWorld.Sync(5, 0, DungeonSkillWorld.MixedQuick, DungeonSkillWorld.MixedQuickLevels, new int[6], new int[6]));
        Assert.Null(DungeonSkillBar.For(Gunner, empty).ExtensionStates());

        // C 类:扩展行数据还没落过(没有同步数据落下)
        HeroProgress slayerNoSync = world.Hero(DungeonSkillWorld.SlayerJob);
        Assert.Null(slayerNoSync.OnlineExtensionCells);
        DungeonSkillBar bar = DungeonSkillBar.For(null, slayerNoSync);
        Assert.NotNull(bar);                                                           // 主簿接上了技能目录,所以是 C 类;只是扩展行没有数据
        Assert.Null(bar.ExtensionStates());
        Assert.Null(bar.ExtensionStates());
        Assert.Equal(0, bar.ExtensionRebuildCount);                                    // 没有数据:早早返回,一次排序都不做(逐帧什么也不分配)
    }

    [Fact]
    public void A_cell_with_an_unknown_skill_among_known_ones_is_skipped_and_the_others_keep_their_slot_numbers()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.Sync(5, 0, DungeonSkillWorld.MixedQuick, DungeonSkillWorld.MixedQuickLevels,
            new[] { 0, 191, 113, 0, 115, 0 }, new[] { 0, 1, 3, 0, 9, 0 }));

        IReadOnlyList<HudSkillState> states = DungeonSkillBar.For(Gunner, hero).ExtensionStates();

        Assert.Equal(new[] { 2, 4 }, states.Select(s => s.Slot).ToArray());
        Assert.Equal(new[] { 113, 115 }, states.Select(s => s.Def.Id).ToArray());
    }

    // ------------------------------------------------------------------ 缓存

    [Fact]
    public void The_extension_states_are_cached_until_the_book_or_the_cells_change()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);
        Assert.Equal(0, bar.ExtensionRebuildCount);

        IReadOnlyList<HudSkillState> first = bar.ExtensionStates();
        Assert.Equal(1, bar.ExtensionRebuildCount);
        for (int i = 0; i < 100; i++)
        {
            Assert.Same(first, bar.ExtensionStates());                                 // 逐帧调用:同一份列表,不重排
        }
        Assert.Equal(1, bar.ExtensionRebuildCount);

        // 服务端技能数据重新落下(新的视图簿、新的六格数据):重排一次,内容跟着新数据走
        hero.ApplyOnlineSkills(DungeonSkillWorld.Sync(5, 0, DungeonSkillWorld.MixedQuick, DungeonSkillWorld.MixedQuickLevels,
            new[] { 0, 0, 113, 0, 0, 116 }, new[] { 0, 0, 7, 0, 0, 2 }));
        IReadOnlyList<HudSkillState> second = bar.ExtensionStates();
        Assert.Equal(2, bar.ExtensionRebuildCount);
        Assert.NotSame(first, second);
        Assert.Equal(new[] { 2, 5 }, second.Select(s => s.Slot).ToArray());
        Assert.Equal(new[] { 7, 2 }, second.Select(s => s.Level).ToArray());
        for (int i = 0; i < 100; i++)
        {
            Assert.Same(second, bar.ExtensionStates());
        }
        Assert.Equal(2, bar.ExtensionRebuildCount);
    }

    [Fact]
    public void A_book_change_in_place_rebuilds_the_c_class_extension_states_once()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress slayer = world.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());
        DungeonSkillBar bar = DungeonSkillBar.For(null, slayer);
        IReadOnlyList<HudSkillState> first = bar.ExtensionStates();
        Assert.Equal(1, bar.ExtensionRebuildCount);
        Assert.Equal(6, Assert.Single(first).Level);

        // 同一份六格数据的引用,但簿里 207 的等级变了(簿的变化次数 +1):重排
        int version = slayer.Skills.Version;
        slayer.Skills.Restore(slayer.Skills.Learned.Select(p => p.Key == 207 ? new KeyValuePair<int, int>(207, 9) : p).ToList(),
            new List<KeyValuePair<int, int>>(), DungeonSkillWorld.SlayerSp, 4);
        Assert.NotEqual(version, slayer.Skills.Version);

        IReadOnlyList<HudSkillState> second = bar.ExtensionStates();
        Assert.Equal(2, bar.ExtensionRebuildCount);
        Assert.Equal(9, Assert.Single(second).Level);
        Assert.Same(second, bar.ExtensionStates());
        Assert.Equal(2, bar.ExtensionRebuildCount);
    }

    [Fact]
    public void Applying_the_very_same_data_object_again_still_rebuilds_because_the_view_book_is_a_new_object()
    {
        using var world = new DungeonSkillWorld();
        OnlineSkillSyncData data = DungeonSkillWorld.MixedSync();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, data);
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);
        IReadOnlyList<HudSkillState> first = bar.ExtensionStates();
        Assert.Equal(1, bar.ExtensionRebuildCount);
        SkillBook firstBook = hero.OnlineSkillView.Skills;
        IReadOnlyList<int> firstCells = hero.OnlineExtensionCells;

        // 同一个数据对象再落一次("同一份数据应用两次,结果一样"):视图簿是新建的另一个对象,六格数据还是同一份引用,
        // 新簿落完之后的变化次数也与旧簿落完时一样——三个缓存键里只有"簿的引用"看得出换了簿
        hero.ApplyOnlineSkills(data);
        SkillBook secondBook = hero.OnlineSkillView.Skills;
        Assert.NotSame(firstBook, secondBook);
        Assert.Same(firstCells, hero.OnlineExtensionCells);
        Assert.Equal(firstBook.Version, secondBook.Version);

        IReadOnlyList<HudSkillState> second = bar.ExtensionStates();

        Assert.Equal(2, bar.ExtensionRebuildCount);                                    // 簿的引用换了就重排,不留着旧簿的技能定义
        Assert.NotSame(first, second);
        Assert.Equal(first.Select(s => (s.Slot, s.Def.Id, s.Level)).ToArray(), second.Select(s => (s.Slot, s.Def.Id, s.Level)).ToArray());   // 内容一样
        Assert.Same(secondBook.Catalog.Find(176), second[1].Def);                     // 取的是新簿的目录
        Assert.Same(second, bar.ExtensionStates());
        Assert.Equal(2, bar.ExtensionRebuildCount);
    }

    [Fact]
    public void Re_applying_data_that_leaves_nothing_to_draw_clears_the_extension_states_and_a_later_valid_apply_brings_them_back()
    {
        using var world = new DungeonSkillWorld();
        HeroProgress hero = world.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        DungeonSkillBar bar = DungeonSkillBar.For(Gunner, hero);
        Assert.NotNull(bar.ExtensionStates());

        hero.ApplyOnlineSkills(DungeonSkillWorld.Sync(5, 0, DungeonSkillWorld.MixedQuick, DungeonSkillWorld.MixedQuickLevels, new int[6], new int[6]));
        Assert.Null(bar.ExtensionStates());                                            // 六格都空:不画

        hero.ApplyOnlineSkills(DungeonSkillWorld.MixedSync());
        Assert.Equal(6, bar.ExtensionStates().Count);
    }
}
