using Dnf.Game;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// "真服形状"的副本技能栏(I-6):与 <see cref="OnlineExtensionRowShapeTests"/> 同一形状的 PvE 树(41 条:主行槽 0 到 5 满、扩展行槽 198 到 203 满、29 条页槽),
/// 另带一棵 12 条的 PvP 树做干扰(技能号 151 到 162);不同的是主行与扩展行里摆了几个"五个共享技能"(后跳 169、增益 175、倒地起身 190、增益 176、增益 180),其余格是放法没有实现的技能。
/// 从技能下行包的合成字节出发,走适配器、联网主角落技能(<c>HeroProgress.ApplyOnlineSkills</c>)、枪手的副本战斗会话(<c>HostedRoomCombat.CreateJobSession</c>,职业档案那条路),
/// 验证副本里最后画出的精灵:12 块图标(主行 y = 558、扩展行 y = 520,x = 538 + 30n)、放得出来的亮、放不出来的灰、互不重叠、没盖住两个球、字母与等级小字、SP 取服务端那一棵树的。
/// 图标与字形全是合成的色块(图标颜色标记 = 技能号);技能号、等级都是编的,与任何真实角色无关。
/// </summary>
public sealed class OnlineDungeonSkillBarShapeTests
{
    // PvE 树,线上顺序:主行 6 条 + 页槽 29 条 + 扩展行 6 条 = 41 条。(槽, 技能号, 等级)
    private static readonly (int Slot, int Id, int Level)[] Pve =
    {
        (0, 169, 1), (1, 102, 17), (2, 175, 8), (3, 104, 3), (4, 190, 22), (5, 106, 12),
        (6, 121, 1), (12, 122, 2), (18, 123, 3), (24, 124, 4), (30, 125, 5), (36, 126, 6),
        (42, 127, 7), (48, 128, 8), (54, 129, 9), (60, 130, 10), (66, 131, 11), (72, 132, 12),
        (78, 133, 13), (84, 134, 14), (90, 135, 15), (96, 136, 16), (102, 137, 17), (108, 138, 18),
        (114, 139, 19), (120, 140, 20), (126, 141, 21), (132, 142, 22), (150, 143, 23), (156, 144, 24),
        (162, 145, 25), (168, 146, 26), (174, 147, 27), (180, 148, 28), (186, 149, 29),
        (198, 111, 5), (199, 176, 14), (200, 113, 3), (201, 180, 26), (202, 115, 9), (203, 116, 20),
    };

    // PvP 树(干扰项):主行 151 到 156、扩展行 157 到 162
    private static readonly (int Slot, int Id, int Level)[] Pvp =
    {
        (0, 151, 2), (1, 152, 4), (2, 153, 6), (3, 154, 8), (4, 155, 10), (5, 156, 12),
        (198, 157, 3), (199, 158, 6), (200, 159, 9), (201, 160, 12), (202, 161, 15), (203, 162, 18),
    };

    private static readonly int[] MainIds = { 169, 102, 175, 104, 190, 106 };
    private static readonly int[] MainLevels = { 1, 17, 8, 3, 22, 12 };
    private static readonly int[] ExtensionIds = { 111, 176, 113, 180, 115, 116 };
    private static readonly int[] ExtensionLevels = { 5, 14, 3, 26, 9, 20 };

    /// <summary>主行六格里放得出来的(五个共享技能里摆在主行的):后跳、增益 175、倒地起身。</summary>
    private static readonly bool[] MainCastable = { true, false, true, false, true, false };

    private static byte[] Entry((int Slot, int Id, int Level) row) => SynthSkillWire.Entry(row.Slot, row.Id, row.Level);

    private static SkillSyncSnapshot Snapshot(IEnumerable<(int Slot, int Id, int Level)> pve, int sp = 45) =>
        SynthSkillWire.Snapshot(SynthSkillWire.Body(
            SynthSkillWire.Block(sp, pve.Select(Entry).ToArray()),
            SynthSkillWire.Block(12, Pvp.Select(Entry).ToArray()),
            sfp2: 7,
            sfp3: 3));

    /// <summary>联网主角落上这份快照里的技能(走适配器与 <c>ApplyOnlineSkills</c>;必须落下)。</summary>
    private static HeroProgress Landed(DungeonSkillRig rig, SkillSyncSnapshot snapshot, int job)
    {
        HeroProgress hero = rig.World.Hero(job);
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillSyncAdapter.ToPlayData(snapshot));
        Assert.True(report.Applied);
        return hero;
    }

    private static List<SceneSprite> Hud(RoomCombatSession s) => DungeonSkillRig.Scene(s).Where(x => x.AnimationPath.StartsWith("hud-", StringComparison.Ordinal)).ToList();

    private static bool IsSkillBarSprite(SceneSprite s) =>
        s.AnimationPath.StartsWith("hud-skill", StringComparison.Ordinal) || s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal) || s.AnimationPath == "hud-key";

    private static bool Inside(SceneSprite inner, int x, int y, int size) =>
        inner.ScreenX >= x && inner.ScreenY >= y && inner.ScreenX + inner.Frame.Width <= x + size && inner.ScreenY + inner.Frame.Height <= y + size;

    /// <summary>期望:让同一个底栏直接画手算的状态(主行放得出来的亮、其余灰字灰图,扩展行都亮),取技能栏相关的精灵指纹。</summary>
    private static (string, int, int, int, int, int)[] Expected(DungeonSkillRig rig, SkillBook book, bool withExtension = true)
    {
        HudSkillState[] main = Enumerable.Range(0, 6)
            .Select(n => new HudSkillState(n, book.Catalog.Find(MainIds[n]), MainCastable[n], 0.0, MainLevels[n], !MainCastable[n]))
            .ToArray();
        HudSkillState[] extension = withExtension
            ? Enumerable.Range(0, 6).Select(n => new HudSkillState(n, book.Catalog.Find(ExtensionIds[n]), true, 0.0, ExtensionLevels[n], false)).ToArray()
            : null;
        var list = new List<SceneSprite>();
        int order = 0;
        HudArt.For(rig.Assets).Build(list, ref order, 52, 100, 100, 50, 50, main, null, null, null, extension);
        return DungeonSkillRig.Prints(list.Where(IsSkillBarSprite));
    }

    // ------------------------------------------------------------------ A 类:枪手(职业 2 与 5)的副本底栏

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_with_the_41_row_tree_gets_the_server_layout_in_the_dungeon_bright_where_castable_and_gray_elsewhere(int job)
    {
        using var rig = new DungeonSkillRig(job);
        SkillSyncSnapshot snapshot = Snapshot(Pve);
        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);
        Assert.Equal(MainIds, data.QuickCells);                                         // 前提:线上的主行与扩展行摆放读对了(PvE 树,不是 PvP 树的 151 到 162)
        Assert.Equal(ExtensionIds, data.ExtensionCells);
        Assert.Equal(45, data.Sp);
        HeroProgress hero = Landed(rig, snapshot, job);
        Assert.True(hero.IsJobFallback);
        Assert.Equal(job, hero.OnlineSkillView.Job);

        RoomCombatSession s = rig.Profiled(hero);

        // 技能表:视图簿排的主行六格(键 A S D F G H),等级是 PvE 树的;不是 G-1 的初始表(合成角色脚本没有初始技能,会是 0 个槽)
        Assert.Equal(job, s.CombatJob);
        Assert.Equal(job, s.Skills.Job);
        Assert.Equal(MainIds, s.Skills.Slots.Select(x => x.SkillId).ToArray());
        Assert.Equal(MainLevels, s.Skills.Slots.Select(x => x.Level).ToArray());
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32 }, s.Skills.Slots.Select(x => (int)x.Key).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, s.Skills.Slots.Select(x => x.Position).ToArray());

        List<SceneSprite> hud = Hud(s);

        // 12 块图标:主行 169 102 175 104 190 106 在 y = 558,扩展行 111 176 113 180 115 116 在 y = 520,x = 538 + 30n
        List<SceneSprite> main = DungeonSkillRig.Of(hud, "hud-skill");
        List<SceneSprite> extension = DungeonSkillRig.Of(hud, "hud-ext-skill");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, main.Select(x => x.ScreenX).ToArray());
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, extension.Select(x => x.ScreenX).ToArray());
        Assert.All(main, x => Assert.Equal(558, x.ScreenY));
        Assert.All(extension, x => Assert.Equal(520, x.ScreenY));
        Assert.Equal(MainIds, main.Select(DungeonSkillRig.Tag).ToArray());
        Assert.Equal(ExtensionIds, extension.Select(DungeonSkillRig.Tag).ToArray());
        Assert.DoesNotContain(main.Concat(extension), x => DungeonSkillRig.Tag(x) >= 151 && DungeonSkillRig.Tag(x) <= 162);                // PvP 树的 151 到 162 一个也不画

        // 放得出来的(后跳 169、增益 175、倒地起身 190)亮,放不出来的灰;扩展行没有键、没有冷却,城镇画法都亮
        Assert.Equal(new[] { false, true, false, true, false, true }, main.Select(DungeonSkillRig.IsGrayIcon).ToArray());
        Assert.All(extension, x => Assert.False(DungeonSkillRig.IsGrayIcon(x)));
        Assert.Empty(DungeonSkillRig.Of(hud, "hud-skill-cooldown"));

        // 12 块互不重叠,也没盖住两个球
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

        // 12 个热键字母:主行 6 个、扩展行 Q W E R T Y,都落在自己那一格里
        List<SceneSprite> mainKeys = DungeonSkillRig.Of(hud, "hud-key");
        List<SceneSprite> extensionKeys = DungeonSkillRig.Of(hud, "hud-ext-key");
        Assert.Equal(6, mainKeys.Count);
        Assert.Equal("QWERTY", new string(extensionKeys.Select(x => (char)DungeonSkillRig.Tag(x)).ToArray()));
        for (int n = 0; n < 6; n++)
        {
            Assert.True(Inside(mainKeys[n], 538 + 30 * n, 558, 28), "主行字母 " + n);
            Assert.True(Inside(extensionKeys[n], 538 + 30 * n, 520, 28), "扩展行字母 " + n);
        }

        // 整个技能栏(图标、灰度、等级小字、字母、背景)与"让同一个底栏直接画手算的状态"逐个相同
        Assert.Equal(Expected(rig, hero.OnlineSkillView.Skills), DungeonSkillRig.Prints(hud.Where(IsSkillBarSprite)));

        // SP 取服务端那一棵 PvE 树的 45(数字 4、5,标记色 64、65),不是主簿按等级算的 156
        Assert.Equal(new[] { 64, 65 }, DungeonSkillRig.Of(hud, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_dungeon_extension_row_is_the_town_extension_row_and_the_main_cells_sit_where_the_town_ones_do(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = Landed(rig, Snapshot(Pve), job);
        RoomCombatSession s = rig.Profiled(hero);
        List<SceneSprite> dungeon = Hud(s);

        var town = new List<SceneSprite>();
        int order = 0;
        Assert.True(TownHud.TryCreate(rig.Assets).Build(town, ref order, hero));

        Assert.Equal(DungeonSkillRig.Prints(DungeonSkillRig.Extension(town)), DungeonSkillRig.Prints(DungeonSkillRig.Extension(dungeon)));
        Assert.Equal(DungeonSkillRig.Of(town, "hud-skill").Select(x => (x.ScreenX, x.ScreenY, DungeonSkillRig.Tag(x), x.Frame.Width, x.Frame.Height)).ToArray(),
            DungeonSkillRig.Of(dungeon, "hud-skill").Select(x => (x.ScreenX, x.ScreenY, DungeonSkillRig.Tag(x), x.Frame.Width, x.Frame.Height)).ToArray());
        Assert.Equal(DungeonSkillRig.Prints(DungeonSkillRig.Of(town, "hud-key")), DungeonSkillRig.Prints(DungeonSkillRig.Of(dungeon, "hud-key")));
        Assert.Equal(DungeonSkillRig.Of(town, "hud-sp").Select(DungeonSkillRig.Tag).ToArray(), DungeonSkillRig.Of(dungeon, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());
    }

    [Fact]
    public void Without_a_usable_extension_row_on_the_wire_the_dungeon_bar_has_the_same_main_row_and_no_extension_sprites()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        IEnumerable<(int Slot, int Id, int Level)> mainAndPages = Pve.Where(r => r.Slot < 198);
        // 扩展行放了目录里没有的号(191 到 196):适配器照收,簿子认不得、丢掉
        IEnumerable<(int Slot, int Id, int Level)> unknownIds = mainAndPages.Concat(new[] { (198, 191, 5), (199, 192, 14), (200, 193, 3), (201, 194, 26), (202, 195, 9), (203, 196, 20) });
        IEnumerable<(int Slot, int Id, int Level)>[] trees = { mainAndPages, unknownIds };

        foreach (IEnumerable<(int Slot, int Id, int Level)> tree in trees)
        {
            HeroProgress hero = Landed(rig, Snapshot(tree), DungeonSkillWorld.GunnerJob);
            Assert.Equal(MainIds, Enumerable.Range(0, SkillBook.QuickSlots).Select(hero.OnlineSkillView.Skills.QuickAt).ToArray());   // 前提:主行照落

            RoomCombatSession s = rig.Profiled(hero);
            List<SceneSprite> hud = Hud(s);

            Assert.DoesNotContain(hud, x => x.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal));
            Assert.Equal(MainIds, DungeonSkillRig.Of(hud, "hud-skill").Select(DungeonSkillRig.Tag).ToArray());
            Assert.Equal(Expected(rig, hero.OnlineSkillView.Skills, withExtension: false), DungeonSkillRig.Prints(hud.Where(IsSkillBarSprite)));
        }
    }

    // ------------------------------------------------------------------ B 类:读不通的技能包,没有视图,与 G-1 一样

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_whose_skill_packet_cannot_be_read_keeps_the_g1_bar_in_the_dungeon(int job)
    {
        using var rig = new DungeonSkillRig(job);
        HeroProgress hero = rig.World.Hero(job);
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillSyncAdapter.ToPlayData(SynthSkillWire.Snapshot(SynthSkillWire.BrokenBody())));
        Assert.False(report.Applied);
        Assert.Null(hero.OnlineSkillView);

        RoomCombatSession s = rig.Profiled(hero);
        List<SceneSprite> hud = Hud(s);

        Assert.Equal(job, s.Skills.Job);
        Assert.Empty(s.Skills.Slots);                                                   // G-1:初始技能表(合成角色脚本没有初始技能)
        Assert.Empty(DungeonSkillRig.Of(hud, "hud-skill"));
        Assert.DoesNotContain(hud, x => x.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal));
        Assert.Equal(new[] { 61, 65, 66 }, DungeonSkillRig.Of(hud, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());   // SP 取等级进度的 156
    }

    // ------------------------------------------------------------------ C 类:联网鬼剑士,主行不变、多一行扩展行

    [Fact]
    public void An_online_slayer_with_a_tree_on_the_wire_gets_its_extension_row_in_the_dungeon_and_the_main_row_is_unchanged()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        var slayerTree = new[]
        {
            (0, 201, 10), (1, 202, 3), (2, 203, 4), (3, 204, 5), (4, 205, 2), (5, 206, 8), (6, 211, 3), (198, 207, 6),
        };
        HeroProgress hero = rig.World.Hero(DungeonSkillWorld.SlayerJob);
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(OnlineSkillSyncAdapter.ToPlayData(Snapshot(slayerTree, sp: 33)));
        Assert.True(report.Applied);
        Assert.Null(hero.OnlineSkillView);                                              // 鬼剑士落在主簿上

        RoomCombatSession s = rig.Default(hero);
        List<SceneSprite> hud = Hud(s);

        // 主行:主簿的六格(技能表不变);扩展行:只有第一格 207(6 级),六块背景与六个字母照画;SP 是主簿的 33
        Assert.Equal(0, s.Skills.Job);
        Assert.Equal(new[] { 201, 202, 203, 204, 205, 206 }, DungeonSkillRig.Of(hud, "hud-skill").Select(DungeonSkillRig.Tag).ToArray());
        SceneSprite icon = Assert.Single(DungeonSkillRig.Of(hud, "hud-ext-skill"));
        Assert.Equal((538, 520, 207), (icon.ScreenX, icon.ScreenY, DungeonSkillRig.Tag(icon)));
        Assert.Equal(6, DungeonSkillRig.Of(hud, "hud-ext-slot").Count);
        Assert.Equal("QWERTY", new string(DungeonSkillRig.Of(hud, "hud-ext-key").Select(x => (char)DungeonSkillRig.Tag(x)).ToArray()));
        Assert.Equal(new[] { 63, 63 }, DungeonSkillRig.Of(hud, "hud-sp").Select(DungeonSkillRig.Tag).ToArray());

        // 与城镇底栏的扩展行逐精灵相同
        var town = new List<SceneSprite>();
        int order = 0;
        Assert.True(TownHud.TryCreate(rig.Assets).Build(town, ref order, hero));
        Assert.Equal(DungeonSkillRig.Prints(DungeonSkillRig.Extension(town)), DungeonSkillRig.Prints(DungeonSkillRig.Extension(hud)));
    }
}
