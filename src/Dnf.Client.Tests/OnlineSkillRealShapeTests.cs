using Dnf.Game;
using Dnf.Net.Session;
using Dnf.Play;

namespace Dnf.Client.Tests;

/// <summary>
/// "真服形状"的技能树(I-2):形状取自一次真服观察里的计数(没有任何技能号与等级细节)——PvE 树 41 条、PvP 树 38 条且两棵树不同,
/// 主行(槽 0 到 5)满 6 格、扩展行(槽 198 到 203)满 6 格,其余 29 条散在槽 6 到 197 的不同页槽里,主动与被动混着,等级 1 到 29 各一条,
/// 没有公会槽、越界槽、重复槽与零级条目。技能号、等级、槽号、剩余点全是编的(技能号都在 101 到 188 之间,能进下行包的 u8),表在本文件里手写成字面量。
/// <para>
/// 去重规则(<see cref="SkillBook.Restore"/> 与适配器共同决定,线上真数据里没有重复,这里用合成数据钉死):
/// ① 等级:每个技能号一个等级,线上顺序里后出现的行覆盖先出现的(页槽行与主行行谁在后谁赢);已学条数按行数记(<c>learned=</c>),落进技能簿的按技能号去重(<see cref="OnlineSkillSyncReport.BookLearned"/>);
/// ② 主行:只认槽 0 到 5 的条目,页槽行永远不会往主行里放东西,也不会把主行里已有的拿走;
/// ③ 同一个技能在主行两格:只留第一格,第二格计入 <c>dropped</c>。
/// </para>
/// </summary>
public sealed class OnlineSkillRealShapeTests
{
    // PvE 树,线上顺序(槽号从小到大):主行 6 条 + 页槽 29 条 + 扩展行 6 条 = 41 条。(槽, 技能号, 等级)
    // 主行 101 到 106;页槽 121 到 149(奇数号主动、偶数号被动;等级 = 技能号 - 120,即 1 到 29);扩展行 111 到 116。
    // 手算:等级总和 = 主行 29+1+17+8+22+12 = 89,扩展行 5+14+3+26+9+20 = 77,页槽 1+2+…+29 = 435,合计 601。
    private static readonly (int Slot, int Id, int Level)[] Pve =
    {
        (0, 101, 29), (1, 102, 1), (2, 103, 17), (3, 104, 8), (4, 105, 22), (5, 106, 12),
        (6, 121, 1), (12, 122, 2), (18, 123, 3), (24, 124, 4), (30, 125, 5), (36, 126, 6),
        (42, 127, 7), (48, 128, 8), (54, 129, 9), (60, 130, 10), (66, 131, 11), (72, 132, 12),
        (78, 133, 13), (84, 134, 14), (90, 135, 15), (96, 136, 16), (102, 137, 17), (108, 138, 18),
        (114, 139, 19), (120, 140, 20), (126, 141, 21), (132, 142, 22), (150, 143, 23), (156, 144, 24),
        (162, 145, 25), (168, 146, 26), (174, 147, 27), (180, 148, 28), (186, 149, 29),
        (198, 111, 5), (199, 112, 14), (200, 113, 3), (201, 114, 26), (202, 115, 9), (203, 116, 20),
    };

    // PvP 树(干扰项):38 条,技能号 151 到 188 与 PvE 树完全不同;主行 6 + 页槽 26 + 扩展行 6。
    private static readonly (int Slot, int Id, int Level)[] Pvp =
    {
        (0, 151, 2), (1, 152, 4), (2, 153, 6), (3, 154, 8), (4, 155, 10), (5, 156, 12),
        (6, 163, 1), (11, 164, 2), (16, 165, 3), (21, 166, 4), (26, 167, 5), (31, 168, 6),
        (36, 169, 7), (41, 170, 8), (46, 171, 9), (51, 172, 10), (56, 173, 11), (61, 174, 12),
        (66, 175, 13), (71, 176, 14), (76, 177, 15), (81, 178, 16), (86, 179, 17), (91, 180, 18),
        (96, 181, 19), (101, 182, 20), (106, 183, 21), (111, 184, 22), (116, 185, 23), (121, 186, 24),
        (126, 187, 25), (131, 188, 26),
        (198, 157, 3), (199, 158, 6), (200, 159, 9), (201, 160, 12), (202, 161, 15), (203, 162, 18),
    };

    // 两个职业(0 与 2)都用同一份目录:101 到 106、111 到 116、151 到 162 全是主动,121 到 149 与 163 到 188 里奇数号主动、偶数号被动;最高级一律 30(不会夹等级)
    private static readonly IReadOnlyList<(int Job, string Folder, (int Id, bool Active, int Max)[] Skills)> Catalogs = BuildCatalogs();

    private static IReadOnlyList<(int Job, string Folder, (int Id, bool Active, int Max)[] Skills)> BuildCatalogs()
    {
        var skills = new List<(int Id, bool Active, int Max)>();
        for (int id = 101; id <= 106; id++)
        {
            skills.Add((id, true, 30));
        }
        for (int id = 111; id <= 116; id++)
        {
            skills.Add((id, true, 30));
        }
        for (int id = 121; id <= 149; id++)
        {
            skills.Add((id, id % 2 == 1, 30));
        }
        for (int id = 151; id <= 162; id++)
        {
            skills.Add((id, true, 30));
        }
        for (int id = 163; id <= 188; id++)
        {
            skills.Add((id, id % 2 == 1, 30));
        }
        return new[] { (0, "swordman", skills.ToArray()), (2, "gunner", skills.ToArray()) };
    }

    // 指令键字节与结果无关(适配器不看),给每个条目一份不同长度的,贴近真包
    private static int[] Commands(int id) => (id % 3) switch
    {
        0 => new[] { 4, 6, 2 },
        1 => Array.Empty<int>(),
        _ => new[] { 8 },
    };

    private static byte[] Entry((int Slot, int Id, int Level) row) => SynthSkillWire.Entry(row.Slot, row.Id, row.Level, Commands(row.Id));

    private static SkillSyncSnapshot Snapshot(IEnumerable<(int Slot, int Id, int Level)> pve) =>
        SynthSkillWire.Snapshot(SynthSkillWire.Body(
            SynthSkillWire.Block(45, pve.Select(Entry).ToArray()),
            SynthSkillWire.Block(12, Pvp.Select(Entry).ToArray()),
            sfp2: 7,
            sfp3: 3));

    private static int[] Counts(OnlineSkillSyncReport r) => new[]
    {
        r.LearnedRows, r.BookLearned, r.QuickFilled, r.ExtensionFilled, r.UnknownSkillCount, r.SlotOutOfRangeCount, r.LevelClampedCount, r.QuickDroppedCount,
    };

    private static int[] QuickRow(SkillBook book) => Enumerable.Range(0, SkillBook.QuickSlots).Select(book.QuickAt).ToArray();

    private static int[] LearnedFlat(SkillBook book) => book.Learned.SelectMany(p => new[] { p.Key, p.Value }).ToArray();

    /// <summary>一次完整的落地:合成资源 → 测试台里的真会话宿主与控制器 → 与 TownDemo 一样先带着数据建主角、再绑定(记状态、写日志)。<see cref="Reference"/> 是同一档案、没带技能数据的主角,拿来对照主簿有没有被动过。</summary>
    private sealed class Run : IDisposable
    {
        private readonly SyntheticSkillAssets _assets;

        public Run(SkillSyncSnapshot snapshot, int slot)
        {
            _assets = new SyntheticSkillAssets(Catalogs);
            Rig = OnlineSkillFlowTests.Rig(snapshot, slot);
            Controller = OnlineSkillFlowTests.Controller(Rig);
            Reference = HeroProgress.CreateForOnlineHero(_assets.Assets, Controller.Profile);
            Hero = HeroProgress.CreateForOnlineHero(_assets.Assets, Controller.Profile, null, Controller.BuildInitialSkillSyncData());
            Report = Controller.BindOnlineSkills(Hero, applyInitial: false);
        }

        public TownHostRig Rig { get; }

        public OnlineTownController Controller { get; }

        public HeroProgress Reference { get; }

        public HeroProgress Hero { get; }

        public OnlineSkillSyncReport Report { get; }

        public void Dispose()
        {
            Controller.Dispose();
            Rig.Dispose();
            _assets.Dispose();
        }
    }

    // ------------------------------------------------------------------ 适配器:41 条、两行、PvP 树不进来

    [Fact]
    public void The_pve_tree_adapts_to_41_rows_six_main_cells_six_extension_cells_and_the_pvp_tree_is_ignored()
    {
        SkillSyncSnapshot snapshot = Snapshot(Pve);
        Assert.Equal(SkillSyncOutcome.Parsed, snapshot.Outcome);
        Assert.Equal(41, snapshot.Notice.Pve.Entries.Count);                                   // 前提:联网层读到的就是这个形状
        Assert.Equal(38, snapshot.Notice.Pvp.Entries.Count);
        Assert.False(snapshot.Notice.TreesEqual);

        OnlineSkillSyncData data = OnlineSkillSyncAdapter.ToPlayData(snapshot);

        Assert.True(data.HasData);
        Assert.Equal(41, data.Learned.Count);
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, data.QuickCells);
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, data.ExtensionCells);
        Assert.Equal(45, data.Sp);                                                             // PvE 树的剩余点(PvP 树的是 12)
        Assert.Equal(7, data.Sfp);                                                             // PvE 的特殊点(PvP 的是 3)
        Assert.Equal(0, data.SlotOutOfRangeCount);
        Assert.Equal(Pve.Select(r => (r.Id, r.Level, r.Slot)).ToArray(), data.Learned.Select(r => (r.SkillId, r.Level, r.Slot)).ToArray());   // 线上顺序原样,一条不多一条不少
        Assert.Equal(601, data.Learned.Sum(r => r.Level));
        Assert.DoesNotContain(data.Learned, r => r.SkillId >= 151);                            // PvP 树独有的技能一条也没混进来
    }

    // ------------------------------------------------------------------ 落到主角:非鬼剑士的视图、鬼剑士的主簿

    [Fact]
    public void A_gunner_gets_all_41_skills_and_the_main_row_on_its_view_the_extension_row_is_only_carried_and_the_main_book_is_left_alone()
    {
        using var run = new Run(Snapshot(Pve), slot: 1);
        HeroProgress hero = run.Hero;
        Assert.True(hero.IsJobFallback);
        Assert.NotNull(hero.OnlineSkillView);
        SkillBook book = hero.OnlineSkillView.Skills;

        Assert.Equal(OnlineSkillApplyMode.View, run.Report.Mode);
        Assert.Equal(new[] { 41, 41, 6, 6, 0, 0, 0, 0 }, Counts(run.Report));
        Assert.Equal(41, book.LearnedCount);
        Assert.Equal(Enumerable.Range(101, 6).Concat(Enumerable.Range(111, 6)).Concat(Enumerable.Range(121, 29)), book.Learned.Select(p => p.Key));
        Assert.Equal(601, book.Learned.Sum(p => p.Value));
        Assert.Equal(new[] { 29, 1, 17, 8, 22, 12 }, new[] { 101, 102, 103, 104, 105, 106 }.Select(book.LevelOf));      // 主行六个技能的等级
        Assert.Equal(new[] { 5, 14, 3, 26, 9, 20 }, new[] { 111, 112, 113, 114, 115, 116 }.Select(book.LevelOf));        // 扩展行六个技能的等级
        Assert.Equal(new[] { 1, 2, 15, 28, 29 }, new[] { 121, 122, 135, 148, 149 }.Select(book.LevelOf));                // 页槽:头、尾与中间几个
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, QuickRow(book));                                          // 主行只有槽 0 到 5 的那六个
        Assert.Equal((45, 7), (book.Sp, book.Sfp));

        foreach (int id in Enumerable.Range(111, 6).Concat(Enumerable.Range(121, 29)))
        {
            Assert.Equal(-1, book.QuickSlotOf(id));                                            // 扩展行与页槽的技能(含 15 个页槽主动)学了,但不会跑进主行
        }
        foreach (int id in Enumerable.Range(121, 29))
        {
            Assert.Equal(id - 120, book.LevelOf(id));
        }
        foreach (int id in Enumerable.Range(151, 38))
        {
            Assert.Equal(0, book.LevelOf(id));                                                 // PvP 树独有的技能没学
        }
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, hero.OnlineSkillView.ExtensionCells);                      // 扩展行数据带在视图里(这一轮不画)

        Assert.Equal(0, hero.Skills.LearnedCount);                                             // 主簿(副本战斗用,鬼剑士目录):一点没动
        Assert.Equal(run.Reference.Skills.Version, hero.Skills.Version);
        Assert.Equal(run.Reference.Skills.Sp, hero.Skills.Sp);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, QuickRow(hero.Skills));

        Assert.True(run.Controller.Profile.SkillsSynced);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=41 quick=6 ext=6 unknown=0 clamped=0 dropped=0", Assert.Single(OnlineSkillFlowTests.SkillLines(run.Rig)));
    }

    [Fact]
    public void A_slayer_gets_the_same_tree_on_its_main_book_and_has_no_view()
    {
        using var run = new Run(Snapshot(Pve), slot: 0);
        HeroProgress hero = run.Hero;
        Assert.False(hero.IsJobFallback);
        Assert.Null(hero.OnlineSkillView);
        SkillBook book = hero.Skills;

        Assert.Equal(OnlineSkillApplyMode.Main, run.Report.Mode);
        Assert.Equal(new[] { 41, 41, 6, 6, 0, 0, 0, 0 }, Counts(run.Report));
        Assert.Equal(41, book.LearnedCount);
        Assert.Equal(Enumerable.Range(101, 6).Concat(Enumerable.Range(111, 6)).Concat(Enumerable.Range(121, 29)), book.Learned.Select(p => p.Key));
        Assert.Equal(601, book.Learned.Sum(p => p.Value));
        Assert.Equal(new[] { 29, 1, 17, 8, 22, 12 }, new[] { 101, 102, 103, 104, 105, 106 }.Select(book.LevelOf));
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, QuickRow(book));
        Assert.Equal((45, 7), (book.Sp, book.Sfp));
        Assert.Equal(45, hero.SkillPoints);
        foreach (int id in Enumerable.Range(111, 6).Concat(Enumerable.Range(121, 29)))
        {
            Assert.Equal(-1, book.QuickSlotOf(id));
        }
        Assert.True(run.Controller.Profile.SkillsSynced);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=applied mode=main learned=41 quick=6 ext=6 unknown=0 clamped=0 dropped=0", Assert.Single(OnlineSkillFlowTests.SkillLines(run.Rig)));
    }

    [Fact]
    public void The_order_of_the_rows_on_the_wire_does_not_change_the_resulting_book()
    {
        using var forward = new Run(Snapshot(Pve), slot: 1);
        using var backward = new Run(Snapshot(Enumerable.Reverse(Pve)), slot: 1);

        SkillBook a = forward.Hero.OnlineSkillView.Skills;
        SkillBook b = backward.Hero.OnlineSkillView.Skills;
        Assert.Equal(LearnedFlat(a), LearnedFlat(b));
        Assert.Equal(QuickRow(a), QuickRow(b));
        Assert.Equal((a.Sp, a.Sfp), (b.Sp, b.Sfp));
        Assert.Equal(Counts(forward.Report), Counts(backward.Report));
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, backward.Hero.OnlineSkillView.ExtensionCells);
    }

    // ------------------------------------------------------------------ 去重:同一技能号出现两次(线上真数据里没有,合成钉死)

    [Fact]
    public void A_skill_on_both_a_page_slot_and_the_main_row_keeps_both_rows_one_level_from_the_later_row_and_its_main_row_cell()
    {
        // 页槽 160 上多一条技能 101(它同时在主行槽 0 上,等级 29),放在整棵树的最后:线上顺序里它在主行条目之后
        using var later = new Run(Snapshot(Pve.Append((160, 101, 5))), slot: 1);
        SkillBook laterBook = later.Hero.OnlineSkillView.Skills;
        Assert.Equal(new[] { 42, 41, 6, 6, 0, 0, 0, 0 }, Counts(later.Report));               // 已学行 42 条,按技能号去重后簿里 41 个
        Assert.Equal(5, laterBook.LevelOf(101));                                               // 后出现的页槽行(等级 5)覆盖主行行(等级 29)
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, QuickRow(laterBook));             // 主行格不受页槽行影响
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=42 quick=6 ext=6 unknown=0 clamped=0 dropped=0", Assert.Single(OnlineSkillFlowTests.SkillLines(later.Rig)));

        // 同一条页槽行放在整棵树的最前:线上顺序里它在主行条目之前,主行行(等级 29)后出现、胜出
        using var earlier = new Run(Snapshot(Pve.Prepend((160, 101, 5))), slot: 1);
        SkillBook earlierBook = earlier.Hero.OnlineSkillView.Skills;
        Assert.Equal(new[] { 42, 41, 6, 6, 0, 0, 0, 0 }, Counts(earlier.Report));
        Assert.Equal(29, earlierBook.LevelOf(101));
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, QuickRow(earlierBook));
    }

    [Fact]
    public void The_same_skill_on_two_main_row_cells_keeps_the_first_cell_and_counts_one_drop()
    {
        // 主行槽 3 上的技能 104 换成 101(它也在槽 0 上),树里就没有 104 了;条目还是 41 条
        (int Slot, int Id, int Level)[] rows = Pve.Select(r => r.Slot == 3 ? (3, 101, 8) : r).ToArray();
        Assert.Equal(41, rows.Length);

        using var run = new Run(Snapshot(rows), slot: 1);
        SkillBook book = run.Hero.OnlineSkillView.Skills;

        Assert.Equal(new[] { 41, 40, 5, 6, 0, 0, 0, 1 }, Counts(run.Report));                // 41 行、簿里 40 个技能号(101 两行合一)、主行占 5 格、被丢 1 格
        Assert.Equal(new[] { 101, 102, 103, 0, 105, 106 }, QuickRow(book));                    // 第一格(槽 0)留下,第二格(槽 3)空着
        Assert.Equal(8, book.LevelOf(101));                                                    // 等级取后出现的那行(槽 3 的 8 级)
        Assert.Equal(0, book.LevelOf(104));
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=41 quick=5 ext=6 unknown=0 clamped=0 dropped=1", Assert.Single(OnlineSkillFlowTests.SkillLines(run.Rig)));
    }
}
