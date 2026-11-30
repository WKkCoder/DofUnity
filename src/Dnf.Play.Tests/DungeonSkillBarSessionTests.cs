using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本技能栏(I-6)在战斗会话里的整条链:联网枪手(职业 2、5)按职业档案进副本,技能表按服务端技能视图排(A 类),底栏画主行加扩展行,
/// 没有放法的格画灰,按键放的就是格子上显示的那个技能;以及 B、C、D 三类与以前逐精灵相同(C 类只多扩展行)。
/// 数据是 <see cref="DungeonSkillWorld"/>(技能)与 <see cref="DungeonSkillRig"/>(枪手形战斗数据 + 底栏图集)的合成数据;
/// 精灵的标记色:技能图标 = 技能号、SP 数字 = 60 + 数字、扩展行字母 = 码值,灰图标的不透明度是 254。
/// 底栏里的位置(原版量到的):主行格 n 左上角 (538 + 30n, 558),扩展行 (538 + 30n, 520),血球 x 13、魔法球 x 732,球 y 524、56 见方。
/// </summary>
public sealed class DungeonSkillBarSessionTests
{
    private static readonly int[] NoRow = new int[6];

    /// <summary>"混合摆放"主行:位置 0 到 5 的技能号(169 后跳、175 增益、190 倒地起身放得出来,其余放不出来)。</summary>
    private static readonly int[] MainIds = { 169, 102, 175, 104, 190, 106 };

    private static readonly bool[] MainGray = { false, true, false, true, false, true };

    private static List<SceneSprite> Hud(RoomCombatSession s) => DungeonSkillRig.Scene(s).Where(x => x.AnimationPath.StartsWith("hud-", StringComparison.Ordinal)).ToList();

    private static (int N, int Id, bool Gray)[] Cells(IEnumerable<SceneSprite> list, string tag, int originX = 538)
    {
        return DungeonSkillRig.Of(list, tag).Select(x => ((x.ScreenX - originX) / 30, DungeonSkillRig.Tag(x), DungeonSkillRig.IsGrayIcon(x))).ToArray();
    }

    private static (int, int, int)[] Pixels(IEnumerable<SceneSprite> list)
    {
        return list.Select(x =>
        {
            (string _, int _, int _, int w, int h, int sum) = DungeonSkillRig.Print(x);
            return (w, h, sum);
        }).ToArray();
    }

    /// <summary>期望:让同一个底栏直接画一格(槽 0)有这个等级与灰度的技能,取它的两块"Lv.N"小字(像素尺寸与内容)。</summary>
    private static (int, int, int)[] ExpectedLabel(DungeonSkillRig rig, int level, bool gray)
    {
        HudArt art = HudArt.For(rig.Assets);
        SkillDef def = rig.World.Data.GetSkill(rig.Job, 102);
        var list = new List<SceneSprite>();
        int order = 0;
        art.Build(list, ref order, 52, 100, 100, 50, 50, new[] { new HudSkillState(0, def, !gray, 0.0, level, gray) });
        return Pixels(DungeonSkillRig.Of(list, "hud-skill-level"));
    }

    private static HudExp ExpOf(HeroProgress p) => new HudExp(p.ExpInLevel, p.LevelSpan, p.Level == Leveling.MaxLevel);

    /// <summary>期望(没有这个功能时的老画法):底栏按 <c>Build</c> 不带扩展行参数的老调用画一遍(主行状态取会话此刻的 <c>SkillSlotStates</c>),返回全部精灵的指纹。</summary>
    private static (string, int, int, int, int, int)[] OldCall(DungeonSkillRig rig, RoomCombatSession s, HeroProgress progress)
    {
        HudArt art = HudArt.For(rig.Assets);
        HeroVitals v = s.Vitals;
        var list = new List<SceneSprite>();
        int order = 0;
        art.Build(list, ref order, v.Level, v.Hp, v.HpMax, v.Mp, v.MpMax, s.SkillSlotStates(), ExpOf(progress), progress.SkillPoints, s.ItemSlotStates());
        return DungeonSkillRig.Prints(list);
    }

    // ------------------------------------------------------------------ A 类:技能表

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void An_A_class_session_lays_its_skill_table_out_from_the_view_book_not_the_initial_table(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());

        RoomCombatSession s = rig.Profiled(hero);

        Assert.NotNull(s.SkillBar);
        Assert.True(s.SkillBar.IsJobView);
        Assert.Equal(job, s.CombatJob);
        Assert.Equal(job, s.Skills.Job);
        Assert.Equal(DungeonSkillWorld.HeroMp, s.Vitals.MpMax);                     // 前提:合成主角的魔法 100,够放任何合成技能
        // 手算:主行六格 169 102 175 104 190 106,键 A S D F G H,等级 1 17 8 3 22 12(G-1 的初始表会是 0 个槽:合成角色脚本没有初始技能)
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, s.Skills.Slots.Select(x => x.Position).ToArray());
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32 }, s.Skills.Slots.Select(x => (int)x.Key).ToArray());
        Assert.Equal(MainIds, s.Skills.Slots.Select(x => x.SkillId).ToArray());
        Assert.Equal(new[] { 1, 17, 8, 3, 22, 12 }, s.Skills.Slots.Select(x => x.Level).ToArray());

        HeroSkills expected = rig.ExpectedTable(hero);
        Assert.Equal(expected.Slots.Count, s.Skills.Slots.Count);
        for (int i = 0; i < expected.Slots.Count; i++)
        {
            Assert.Equal(expected.Slots[i].Position, s.Skills.Slots[i].Position);
            Assert.Equal(expected.Slots[i].Key, s.Skills.Slots[i].Key);
            Assert.Equal(expected.Slots[i].SkillId, s.Skills.Slots[i].SkillId);
            Assert.Equal(expected.Slots[i].Level, s.Skills.Slots[i].Level);
            Assert.Same(expected.Slots[i].Def, s.Skills.Slots[i].Def);
            Assert.Equal(expected.Slots[i].ConsumeMp, s.Skills.Slots[i].ConsumeMp);
            Assert.Equal(expected.Slots[i].CooldownMs, s.Skills.Slots[i].CooldownMs);
        }
    }

    // ------------------------------------------------------------------ A 类:底栏

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void An_A_class_bar_has_two_aligned_rows_with_bright_castable_cells_and_gray_the_rest(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);

        List<SceneSprite> hud = Hud(s);

        // 主行:格 n 在 (538 + 30n, 558),图标是各格的技能(标记色 = 技能号),放得出来的亮、放不出来的灰
        List<SceneSprite> main = DungeonSkillRig.Of(hud, "hud-skill");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, main.Select(x => x.ScreenX).ToArray());
        Assert.All(main, x => Assert.Equal(558, x.ScreenY));
        Assert.Equal(MainIds, main.Select(DungeonSkillRig.Tag).ToArray());
        Assert.Equal(MainGray, main.Select(DungeonSkillRig.IsGrayIcon).ToArray());

        // 扩展行:格 n 在 (538 + 30n, 520),111 176 113 180 115 116,城镇画法(都亮、没有冷却遮罩)
        List<SceneSprite> extension = DungeonSkillRig.Of(hud, "hud-ext-skill");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, extension.Select(x => x.ScreenX).ToArray());
        Assert.All(extension, x => Assert.Equal(520, x.ScreenY));
        Assert.Equal(new[] { 111, 176, 113, 180, 115, 116 }, extension.Select(DungeonSkillRig.Tag).ToArray());
        Assert.All(extension, x => Assert.False(DungeonSkillRig.IsGrayIcon(x)));
        Assert.Equal(6, DungeonSkillRig.Of(hud, "hud-ext-slot").Count);
        Assert.Equal("QWERTY", new string(DungeonSkillRig.Of(hud, "hud-ext-key").Select(x => (char)DungeonSkillRig.Tag(x)).ToArray()));
        Assert.Empty(DungeonSkillRig.Of(hud, "hud-skill-cooldown"));                // 放不出来的格不盖遮罩,放得出来的没在冷却
        Assert.Empty(DungeonSkillRig.Of(hud, "hud-ext-skill-cooldown"));

        // 12 块图标互不重叠,也没盖住两个球(血球 x 13、魔法球 x 732,y 524,56 见方)
        List<SceneSprite> blocks = main.Concat(extension).ToList();
        Assert.Equal(12, blocks.Count);
        for (int i = 0; i < blocks.Count; i++)
        {
            for (int j = i + 1; j < blocks.Count; j++)
            {
                Assert.False(DungeonSkillRig.Overlaps(blocks[i], blocks[j]), "图标 " + i + " 与 " + j + " 重叠");
            }
        }
        SceneSprite hp = Assert.Single(DungeonSkillRig.Of(hud, "hud-hp"));
        SceneSprite mp = Assert.Single(DungeonSkillRig.Of(hud, "hud-mp"));
        Assert.All(blocks, x =>
        {
            Assert.False(DungeonSkillRig.Overlaps(x, hp));
            Assert.False(DungeonSkillRig.Overlaps(x, mp));
        });
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void An_A_class_bar_draws_the_same_cells_at_the_same_places_as_the_town_bar(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);
        List<SceneSprite> dungeon = Hud(s);

        var town = new List<SceneSprite>();
        int order = 0;
        Assert.True(TownHud.TryCreate(rig.Assets).Build(town, ref order, hero));

        // 扩展行:与城镇逐精灵相同(背景、图标、小字、字母)
        Assert.Equal(DungeonSkillRig.Prints(DungeonSkillRig.Extension(town)), DungeonSkillRig.Prints(DungeonSkillRig.Extension(dungeon)));
        // 主行:位置、尺寸与图标(技能号)逐格相同;城镇里全是亮的,副本里放不出来的格是灰的(只差灰度)
        Assert.Equal(Cells(town, "hud-skill").Select(c => (c.N, c.Id)).ToArray(), Cells(dungeon, "hud-skill").Select(c => (c.N, c.Id)).ToArray());
        Assert.Equal(DungeonSkillRig.Of(town, "hud-skill").Select(x => (x.ScreenX, x.ScreenY, x.Frame.Width, x.Frame.Height)).ToArray(),
            DungeonSkillRig.Of(dungeon, "hud-skill").Select(x => (x.ScreenX, x.ScreenY, x.Frame.Width, x.Frame.Height)).ToArray());
        Assert.Equal(DungeonSkillRig.Of(town, "hud-skill-level").Select(x => (x.ScreenX, x.ScreenY)).ToArray(),
            DungeonSkillRig.Of(dungeon, "hud-skill-level").Select(x => (x.ScreenX, x.ScreenY)).ToArray());
        Assert.Equal(DungeonSkillRig.Of(town, "hud-key").Select(DungeonSkillRig.Print).ToArray(), DungeonSkillRig.Of(dungeon, "hud-key").Select(DungeonSkillRig.Print).ToArray());
        Assert.Equal(new[] { false, false, false, false, false, false }, Cells(town, "hud-skill").Select(c => c.Gray).ToArray());
    }

    [Fact]
    public void An_A_class_bar_takes_the_sp_from_the_view_book_and_the_old_path_would_have_drawn_the_main_book_sp()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress hero = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);

        // SP 47(视图簿的剩余点数):两个数字,标记色 64 与 67;主簿的 156 会是三个数字 61 65 66
        Assert.Equal(new[] { 64, 67 }, DungeonSkillRig.Of(Hud(s), "hud-sp").Select(DungeonSkillRig.Tag).ToArray());
        Assert.Equal(new[] { 61, 65, 66 }, DungeonSkillRig.Of(Hud(rig.Profiled(rig.World.Hero(DungeonSkillWorld.GunnerJob))), "hud-sp").Select(DungeonSkillRig.Tag).ToArray());
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_small_level_text_of_a_cell_is_gray_exactly_when_the_icon_is_gray_because_the_skill_has_no_recipe(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);

        List<SceneSprite> labels = DungeonSkillRig.Of(Hud(s), "hud-skill-level");

        // 每格两块小字("Lv." 与数字);等级 1 17 8 3 22 12;灰与不灰分别与"魔法不够"的灰、正常的金色是同一套像素
        Assert.Equal(12, labels.Count);
        int[] levels = { 1, 17, 8, 3, 22, 12 };
        for (int n = 0; n < 6; n++)
        {
            Assert.Equal(ExpectedLabel(rig, levels[n], MainGray[n]), Pixels(labels.Skip(2 * n).Take(2)));
        }
        Assert.NotEqual(ExpectedLabel(rig, 17, true), ExpectedLabel(rig, 17, false));        // 前提:灰与金色的像素确实不同
    }

    [Fact]
    public void An_unimplemented_cell_is_gray_and_never_shaded_even_with_a_cooldown_on_it()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress hero = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);
        s.Skills.SlotOfSkill(102).CooldownLeftMs = 2500;                           // 病态:放不出来的技能身上有冷却(正常不会有)

        IReadOnlyList<HudSkillState> states = s.SkillSlotStates();

        HudSkillState cell = states.Single(x => x.Def.Id == 102);
        Assert.False(cell.Usable);
        Assert.True(cell.LabelGray);
        Assert.Equal(0.0, cell.CooldownFraction);
        Assert.Empty(DungeonSkillRig.Of(Hud(s), "hud-skill-cooldown"));
    }

    [Fact]
    public void An_implemented_cell_follows_the_old_rules_for_mp_busy_hero_and_cooldown()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress hero = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());

        // 魔法不够:只剩 5 点——后跳(耗 2)与倒地起身(耗 5)够,增益 175(耗 12)不够:灰图标、灰小字、不盖遮罩
        RoomCombatSession poor = rig.Profiled(hero);
        Assert.True(poor.Vitals.TrySpendMp(95));
        Assert.Equal(5, poor.Vitals.Mp);
        IReadOnlyList<HudSkillState> states = poor.SkillSlotStates();
        Assert.Equal(new[] { true, false, false, false, true, false }, states.Select(x => x.Usable).ToArray());
        Assert.Equal(new[] { false, true, true, true, false, true }, states.Select(x => x.LabelGray).ToArray());
        Assert.All(states, x => Assert.Equal(0.0, x.CooldownFraction));

        // 只是冷却中:后跳冷却到一半(750/1500):图标灰,小字仍是金色,盖半个图标高(14 行)的遮罩
        RoomCombatSession cooling = rig.Profiled(hero);
        cooling.Skills.SlotOfSkill(169).CooldownLeftMs = 750;
        HudSkillState backStep = cooling.SkillSlotStates().Single(x => x.Def.Id == 169);
        Assert.False(backStep.Usable);
        Assert.False(backStep.LabelGray);
        Assert.Equal(0.5, backStep.CooldownFraction);
        SceneSprite shade = Assert.Single(DungeonSkillRig.Of(Hud(cooling), "hud-skill-cooldown"));
        Assert.Equal((28, 14, 538, 558), (shade.Frame.Width, shade.Frame.Height, shade.ScreenX, shade.ScreenY));

        // 主角腾不出手(后跳起跳后):所有格小字灰、图标灰
        RoomCombatSession busy = rig.Profiled(hero);
        DungeonSkillRig.Run(busy, 10, SkillKeys.A);
        Assert.False(busy.Hero.CanBeginSkill);
        Assert.All(busy.SkillSlotStates(), x =>
        {
            Assert.False(x.Usable);
            Assert.True(x.LabelGray);
        });
    }

    // ------------------------------------------------------------------ A 类:按键

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_key_of_the_back_step_cell_casts_it_with_displacement_cost_and_cooldown(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);
        double startX = s.Hero.X;
        Assert.Equal(100, s.Vitals.Mp);

        DungeonSkillRig.Run(s, 10, SkillKeys.A);                                   // 格 0(键 A)放的是后跳

        Assert.Equal(SkillCastResult.Cast, s.Skills.LastCastResult);
        Assert.Equal(1, s.SkillCasts);
        Assert.True(s.Hero.IsBackStep);
        Assert.Equal(98, s.Vitals.Mp);                                             // 耗蓝 2
        HeroSkillSlot slot = s.Skills.SlotOfSkill(169);
        Assert.InRange(slot.CooldownLeftMs, 1400, 1500);                           // 冷却 1500 毫秒,放出来时开始
        Assert.False(slot.Ready);

        DungeonSkillRig.Run(s, 300);
        // 手算:后跳水平速度 = 奔跑表 286 × [move speed] 400 / 1000 = 114.4 像素/秒;主角朝右,所以往左退;腾空 310 毫秒左右,退出 30 到 36 像素(上限 114.4 × 0.31 = 35.5)
        Assert.InRange(startX - s.Hero.X, 30.0, 36.0);
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob, SkillKeys.S)]
    [InlineData(DungeonSkillWorld.GunnerJob, SkillKeys.F)]
    [InlineData(DungeonSkillWorld.GunnerJob, SkillKeys.H)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob, SkillKeys.S)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob, SkillKeys.F)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob, SkillKeys.H)]
    public void The_key_of_a_cell_without_a_recipe_does_nothing_but_report_not_implemented(int job, SkillKeys key)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero);
        DungeonSkillRig.Run(s, 10);
        (HeroMotion, int, double, double, double) before = (s.Hero.Motion, s.Hero.SkillId, s.Hero.X, s.Hero.Y, s.Hero.Z);
        Assert.Equal(100, s.Vitals.Mp);

        DungeonSkillRig.Run(s, 10, key);
        DungeonSkillRig.Run(s, 200);

        Assert.Equal(SkillCastResult.NotImplemented, s.Skills.LastCastResult);
        Assert.Equal(0, s.SkillCasts);
        Assert.Equal(100, s.Vitals.Mp);                                            // 不扣魔法
        Assert.All(s.Skills.Slots, x => Assert.Equal(0.0, x.CooldownLeftMs));      // 不进冷却
        Assert.Equal(before, (s.Hero.Motion, s.Hero.SkillId, s.Hero.X, s.Hero.Y, s.Hero.Z));   // 主角状态不变
    }

    [Fact]
    public void With_a_gap_in_the_quick_row_each_key_casts_the_skill_shown_in_its_own_cell()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        int[] quick = { 102, 0, DungeonSkillWorld.BackStep, 0, 104, DungeonSkillWorld.QuickStand };
        HeroProgress hero = rig.World.HeroWith(DungeonSkillWorld.GunnerJob,
            DungeonSkillWorld.Sync(5, 0, quick, new[] { 3, 0, 1, 0, 6, 22 }, NoRow, NoRow));
        RoomCombatSession s = rig.Profiled(hero);

        // 显示的每个格子(位置 n)对应的键是第 n 个键;键对着的槽放的就是格子上的那个技能
        List<SceneSprite> main = DungeonSkillRig.Of(Hud(s), "hud-skill");
        Assert.Equal(new[] { 0, 2, 4, 5 }, main.Select(x => (x.ScreenX - 538) / 30).ToArray());
        Assert.Equal(new[] { 102, 169, 104, 190 }, main.Select(DungeonSkillRig.Tag).ToArray());
        foreach (SceneSprite icon in main)
        {
            SkillKeys key = (SkillKeys)(1 << ((icon.ScreenX - 538) / 30));
            Assert.Equal(DungeonSkillRig.Tag(icon), s.Skills.SlotOf(key).SkillId);
        }

        // 空格(位置 1 与 3)的键没有技能:按下什么也不发生;格 2 的键 D 放的是后跳,不是别处的技能
        DungeonSkillRig.Run(s, 10, SkillKeys.S);
        Assert.Equal(SkillCastResult.NotBound, s.Skills.LastCastResult);
        Assert.Equal((0, 100), (s.SkillCasts, s.Vitals.Mp));
        DungeonSkillRig.Run(s, 10, SkillKeys.D);
        Assert.Equal(SkillCastResult.Cast, s.Skills.LastCastResult);
        Assert.True(s.Hero.IsBackStep);
        Assert.Equal(98, s.Vitals.Mp);
        Assert.Equal(1500, s.Skills.SlotOfSkill(169).CooldownMs);
    }

    // ------------------------------------------------------------------ 多房间:同一份视图造出的每个新会话,表与底栏逐个相同

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void Two_sessions_built_from_the_same_view_have_identical_tables_and_bars(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());

        RoomCombatSession first = rig.Profiled(hero);
        RoomCombatSession second = rig.Profiled(hero);

        Assert.NotSame(first.SkillBar, second.SkillBar);
        Assert.Equal(first.Skills.Slots.Select(x => (x.Position, x.Key, x.SkillId, x.Level, x.ConsumeMp, x.CooldownMs)).ToArray(),
            second.Skills.Slots.Select(x => (x.Position, x.Key, x.SkillId, x.Level, x.ConsumeMp, x.CooldownMs)).ToArray());
        Assert.Equal(DungeonSkillRig.Prints(Hud(first)), DungeonSkillRig.Prints(Hud(second)));
    }

    // ------------------------------------------------------------------ B 类:有档案没有同职业的视图,与以前逐精灵相同

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_profile_session_without_a_view_is_the_g1_session_with_no_extension_row(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress unsynced = rig.World.Hero(job);

        RoomCombatSession s = rig.Profiled(unsynced);

        Assert.Null(s.SkillBar);
        Assert.Equal(job, s.Skills.Job);
        Assert.Empty(s.Skills.Slots);                                              // G-1:初始技能表(合成角色脚本没有初始技能)
        List<SceneSprite> hud = Hud(s);
        Assert.Empty(DungeonSkillRig.Extension(hud));
        Assert.Equal(new[] { 61, 65, 66 }, DungeonSkillRig.Of(hud, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());      // SP 取等级进度的(156)
        Assert.Equal(OldCall(rig, s, unsynced), DungeonSkillRig.Prints(hud));       // 与"没有这个功能时"的老画法逐精灵相同
    }

    [Fact]
    public void A_view_of_another_job_than_the_profile_is_treated_as_no_view()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.FemaleGunnerJob);
        HeroProgress other = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());     // 视图是职业 2 的,档案是职业 5

        RoomCombatSession s = rig.Profiled(other);

        Assert.Null(s.SkillBar);
        Assert.Equal(DungeonSkillWorld.FemaleGunnerJob, s.Skills.Job);
        Assert.Empty(s.Skills.Slots);
        List<SceneSprite> hud = Hud(s);
        Assert.Empty(DungeonSkillRig.Extension(hud));
        Assert.Equal(OldCall(rig, s, other), DungeonSkillRig.Prints(hud));
    }

    // ------------------------------------------------------------------ C 类:联网鬼剑士只多画扩展行

    [Fact]
    public void An_online_slayer_gets_only_the_extension_row_added_to_the_unchanged_bar()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress slayer = rig.World.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());

        RoomCombatSession s = rig.Default(slayer);

        Assert.NotNull(s.SkillBar);
        Assert.False(s.SkillBar.IsJobView);
        Assert.Equal(0, s.Skills.Job);
        Assert.Equal(new[] { 201, 202, 203, 204, 205, 206 }, s.Skills.Slots.Select(x => x.SkillId).ToArray());   // 技能表还是主簿的
        List<SceneSprite> withRow = Hud(s);

        // 扩展行:只有第一格 207(6 级),六块背景、六个字母照画
        List<SceneSprite> extension = DungeonSkillRig.Extension(withRow);
        SceneSprite icon = Assert.Single(DungeonSkillRig.Of(extension, "hud-ext-skill"));
        Assert.Equal((538, 520, 207), (icon.ScreenX, icon.ScreenY, DungeonSkillRig.Tag(icon)));
        Assert.Equal(6, DungeonSkillRig.Of(extension, "hud-ext-slot").Count);
        Assert.Equal(6, DungeonSkillRig.Of(extension, "hud-ext-key").Count);

        // 去掉扩展行的精灵,剩下的与"没有这个功能时"的老画法逐精灵相同;SP 是主簿的 33
        Assert.Equal(OldCall(rig, s, slayer), DungeonSkillRig.Prints(withRow.Where(x => !x.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal))));
        Assert.Equal(new[] { 63, 63 }, DungeonSkillRig.Of(withRow, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());

        // 同一个会话摘掉来源后画的底栏,就是上面去掉扩展行之后的样子(整条链上只差扩展行)
        s.UseSkillBar(null);
        Assert.Equal(DungeonSkillRig.Prints(Hud(s)), DungeonSkillRig.Prints(withRow.Where(x => !x.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal))));
    }

    // ------------------------------------------------------------------ D 类:其余一切与以前逐精灵相同

    [Fact]
    public void Offline_and_data_less_and_switched_off_sessions_are_the_old_bar_without_an_extension_row()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        using var noSlayerSkills = new DungeonSkillWorld(slayerSkills: false);

        // 离线主角
        HeroProgress offline = HeroProgress.Create(rig.World.Data, rig.World.Data.GetCharacter(0), MobRewardTable.Placeholder(rig.World.Data.ExpTable));
        // 联网鬼剑士但读不到技能目录
        HeroProgress noData = noSlayerSkills.Hero(DungeonSkillWorld.SlayerJob);
        // 联网枪手,开关关(没有档案):退回鬼剑士的主簿那条路,即使服务端技能已经同步
        HeroProgress switchedOff = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());

        foreach (HeroProgress progress in new[] { offline, noData, switchedOff })
        {
            RoomCombatSession s = rig.Default(progress);

            Assert.Null(s.SkillBar);
            List<SceneSprite> hud = Hud(s);
            Assert.Empty(DungeonSkillRig.Extension(hud));
            Assert.Equal(OldCall(rig, s, progress), DungeonSkillRig.Prints(hud));
        }
    }
}
