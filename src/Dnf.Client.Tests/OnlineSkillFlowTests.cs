using System.Reflection;
using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Client.Tests;

/// <summary>
/// 一份合成的 PVF 资源(I-2 数据流测试用):职业 0 有主动技能 201 到 204(203 最高 5 级,其余 10 级)与被动 211(最高 5 级)、212(最高 3 级),
/// 职业 2 有主动技能 231 到 233(233 最高 6 级)与被动 241(最高 5 级)。技能号全是编的(≤ 255,能进技能下行包的 u8),与原版无关。
/// 角色列表里只有职业 0 的角色脚本(与 <see cref="OnlineItemSyncAdapterTests.SyntheticBindAssets"/> 一样),所以职业 2 的主角能建技能视图,但底栏没有他的角色脚本(底栏测试在 Play 层)。
/// 也可以传自己的目录(<c>(职业号, 目录名, 技能们)</c>,技能是 <c>(技能号, 是否主动, 最高级)</c>),真服形状测试用它造四十多个技能的目录。
/// </summary>
internal sealed class SyntheticSkillAssets : IDisposable
{
    private static readonly (int Job, string Folder, (int Id, bool Active, int Max)[] Skills)[] DefaultCatalogs =
    {
        (0, "swordman", new[] { (201, true, 10), (202, true, 10), (203, true, 5), (204, true, 10), (211, false, 5), (212, false, 3) }),
        (2, "gunner", new[] { (231, true, 10), (232, true, 10), (233, true, 6), (241, false, 5) }),
    };

    private readonly string _root;
    private readonly List<string> _strings = new List<string>();
    private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly List<TestData.PvfFileSpec> _files = new List<TestData.PvfFileSpec>();

    public SyntheticSkillAssets(bool skillLists = true)
        : this(skillLists ? DefaultCatalogs : null)
    {
    }

    public SyntheticSkillAssets(IReadOnlyList<(int Job, string Folder, (int Id, bool Active, int Max)[] Skills)> catalogs)
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-clientskills-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        AddTokens(ExpTable.Path, thresholds.Select(t => ((byte)TokenType.Int, t)).ToArray());
        AddTokens(GameData.CharacterListPath,
            ((byte)TokenType.Int, EquipRules.SwordmanJob),
            ((byte)TokenType.String, Intern("swordman/test.chr")));
        AddTokens("character/swordman/test.chr",
            ((byte)TokenType.Tag, Intern("[job]")),
            ((byte)TokenType.String, Intern("[swordman]")));
        if (catalogs != null && catalogs.Count > 0)
        {
            var master = new List<(byte Type, int Value)>();
            foreach (var catalog in catalogs)
            {
                master.Add(((byte)TokenType.Int, catalog.Job));
                master.Add(((byte)TokenType.String, Intern(catalog.Folder + ".lst")));
            }
            AddTokens(GameData.SkillListPath, master.ToArray());
            foreach (var catalog in catalogs)
            {
                AddSkillList("skill/" + catalog.Folder + ".lst", catalog.Folder, catalog.Skills.Select(skill => skill.Id).ToArray());
                foreach (var skill in catalog.Skills)
                {
                    AddSkill("skill/" + catalog.Folder + "/s" + skill.Id + ".skl", skill.Active, skill.Max);
                }
            }
        }

        byte[][] rawStrings = _strings.Select(s => Encoding.Latin1.GetBytes(s)).ToArray();
        _files.Add(new TestData.PvfFileSpec(GameData.StringTablePath, TestData.BuildStringTable(rawStrings), 0));
        (byte[] pvf, int _) = TestData.BuildPvf(_files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);
        Assets = DnfAssets.Open(_root);
    }

    public DnfAssets Assets { get; }

    private void AddSkillList(string path, string folder, int[] ids)
    {
        var tokens = new List<(byte Type, int Value)>();
        foreach (int id in ids)
        {
            tokens.Add(((byte)TokenType.Int, id));
            tokens.Add(((byte)TokenType.String, Intern(folder + "/s" + id + ".skl")));
        }
        AddTokens(path, tokens.ToArray());
    }

    private void AddSkill(string path, bool active, int maxLevel)
    {
        AddTokens(path,
            ((byte)TokenType.Tag, Intern("[type]")), ((byte)TokenType.String, Intern(active ? "[active]" : "[passive]")),
            ((byte)TokenType.Tag, Intern("[maximum level]")), ((byte)TokenType.Int, maxLevel));
    }

    private int Intern(string text)
    {
        if (!_index.TryGetValue(text, out int idx))
        {
            idx = _strings.Count;
            _strings.Add(text);
            _index[text] = idx;
        }
        return idx;
    }

    private void AddTokens(string path, params (byte Type, int Value)[] tokens)
    {
        _files.Add(new TestData.PvfFileSpec(path, TestData.BuildTokenScript(tokens), 0));
    }

    public void Dispose()
    {
        Assets.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// 联网技能同步的数据流(I-2):进城选角回报里的技能快照 → 后端 → 宿主 → 城镇控制器(初始同步数据、落到主角、同步标志、一行日志)→ 主角进度。
/// 技能下行包用合成字节夹具(<see cref="SynthSkillWire"/>)造,经产品的聚合解析器得到快照;期望值手算。
/// 城镇宿主测试台(<see cref="TownHostRig"/>)的角色列表:槽 0 是等级 55 的职业 0,槽 1 是等级 32 的职业 2。
/// </summary>
public sealed class OnlineSkillFlowTests
{
    // 测试台默认没有真会话,所以进城行写 mode=offline、areasync=off(与 OnlineTownControllerTests 里同一情形的字面量一致)
    private const string EnterLine =
        "DNF_ONLINE stage=town event=enter mode=offline unsynced=inventory,equips,gold jobfallback=false townfallback=false areasync=off perms=none snap=none slot=na level=na job=na grow=na";

    // 职业 0 的服务端技能树:主行 201/202/203(203 的 9 级超过上限 5)、页上被动 211、目录里没有的 250、扩展行首格 204、槽号越界的 205
    private static SkillSyncSnapshot SlayerSnapshot() => SynthSkillWire.SnapshotOf(60,
        SynthSkillWire.Entry(0, 201, 3), SynthSkillWire.Entry(1, 202, 2), SynthSkillWire.Entry(2, 203, 9),
        SynthSkillWire.Entry(102, 211, 2), SynthSkillWire.Entry(103, 250, 1),
        SynthSkillWire.Entry(198, 204, 1), SynthSkillWire.Entry(204, 205, 1));

    // 职业 2 的服务端技能树:主行 231、232 与第六格 233(233 的 6 级刚好是上限),页上被动 241
    private static SkillSyncSnapshot GunnerSnapshot() => SynthSkillWire.SnapshotOf(40,
        SynthSkillWire.Entry(0, 231, 4), SynthSkillWire.Entry(1, 232, 1), SynthSkillWire.Entry(5, 233, 6),
        SynthSkillWire.Entry(100, 241, 2));

    internal static TownHostRig Rig(SkillSyncSnapshot skills, int slot = 0)
    {
        var rig = new TownHostRig(_ =>
            new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, null, skills));
        rig.EnterInGame(slot);
        return rig;
    }

    internal static OnlineTownController Controller(TownHostRig rig) =>
        OnlineTownController.Create(rig.Host, OnlineTownHostTests.BuildAtlas(), log: rig.Log);

    internal static string[] SkillLines(TownHostRig rig) => rig.TownLines().Where(l => l.Contains(" event=skills")).ToArray();

    private static OnlineSelectCharacterResult SelectResultWithSkills(
        bool entered, bool mayTryAnotherSlot, int slot, SelectCharacterResult selectCharacter, SkillSyncSnapshot skillSync)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object entry = Activator.CreateInstance(typeof(OnlineEntryResult), Any, null, new object[]
        {
            entered ? OnlineStage.Done : OnlineStage.SelectSlot,
            entered ? OnlineFailure.None : OnlineFailure.NoUsableSlot,
            (byte?)null,
            entered ? slot : -1,
            null,
            null,
            0,
            0,
            null,
            null,
            selectCharacter,
            null,
            skillSync,
        }, null);
        object result = Activator.CreateInstance(typeof(OnlineSelectCharacterResult), Any, null,
            new object[] { slot, mayTryAnotherSlot, entry }, null);
        Assert.NotNull(result);
        return (OnlineSelectCharacterResult)result;
    }

    // ------------------------------------------------------------------ 后端、宿主

    [Fact]
    public async Task Shell_backend_and_host_propagate_the_skill_snapshot_on_select_and_clear_it_on_failure_and_reconnect()
    {
        SkillSyncSnapshot snap = SlayerSnapshot();
        using var rig = new TownHostRig(slot =>
            slot == 0
                ? new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, null, snap)
                : new OnlineSelectReport(false, true, null));

        rig.EnterInGame(0);

        Assert.Same(snap, rig.Backend.SkillSync);
        Assert.Same(snap, rig.Host.SkillSync);

        // 回选角:宿主不再带着上一次的技能快照
        rig.Host.ReturnToCharacterSelect();
        rig.Until(() => rig.Host.Stage == OnlineShellStage.CharacterSelect);
        Assert.Null(rig.Host.SkillSync);

        // 失败的选角:后端也是 null
        OnlineSelectOutcome failedSelect = await rig.Backend.SelectCharacterAsync(1, CancellationToken.None);
        Assert.False(failedSelect.Entered);
        Assert.Null(rig.Backend.SkillSync);
    }

    [Fact]
    public async Task A_failed_select_clears_the_snapshot_a_previous_select_left_even_without_reconnecting()
    {
        SkillSyncSnapshot snap = SlayerSnapshot();
        using var rig = new TownHostRig(slot =>
            slot == 0
                ? new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, null, snap)
                : new OnlineSelectReport(false, true, null));
        rig.EnterInGame(0);
        Assert.Same(snap, rig.Backend.SkillSync);

        OnlineSelectOutcome failedSelect = await rig.Backend.SelectCharacterAsync(1, CancellationToken.None);   // 没有回选角、也没有重连:清掉旧快照的只能是失败分支自己

        Assert.False(failedSelect.Entered);
        Assert.Null(rig.Backend.SkillSync);
    }

    [Fact]
    public void The_real_session_ports_report_mapping_passes_the_skill_snapshot_through_and_leaves_it_null_without_entering()
    {
        SkillSyncSnapshot snap = SlayerSnapshot();
        SelectCharacterResult payload = OnlineTownHostTests.SelectPayload(1203, 1);

        OnlineSelectReport entered = RealOnlineSessionPort.ToReport(SelectResultWithSkills(true, false, 0, payload, snap));
        OnlineSelectReport refused = RealOnlineSessionPort.ToReport(SelectResultWithSkills(false, true, 0, null, null));

        Assert.True(entered.Entered);
        Assert.Same(snap, entered.SkillSync);
        Assert.Null(entered.ItemSync);                                                         // 物品快照这条映射不受影响
        Assert.False(refused.Entered);
        Assert.Null(refused.SkillSync);
    }

    [Fact]
    public void Reports_built_with_the_older_constructors_carry_no_skill_snapshot()
    {
        var seven = new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, 1), null, null, null);
        var three = new OnlineSelectReport(true, false, null);

        Assert.Null(seven.SkillSync);
        Assert.Null(three.SkillSync);
    }

    // ------------------------------------------------------------------ 控制器的初始数据

    [Fact]
    public void The_controller_builds_the_initial_skill_data_from_the_hosts_snapshot()
    {
        using TownHostRig rig = Rig(SlayerSnapshot());
        using OnlineTownController controller = Controller(rig);

        OnlineSkillSyncData data = controller.BuildInitialSkillSyncData();

        Assert.True(data.HasData);
        Assert.Equal(60, data.Sp);
        Assert.Equal(6, data.Learned.Count);                                                   // 槽 0、1、2、102、103、198;槽 204 越界不算
        Assert.Equal(new[] { 201, 202, 203, 0, 0, 0 }, data.QuickCells);
        Assert.Equal(new[] { 204, 0, 0, 0, 0, 0 }, data.ExtensionCells);
        Assert.Equal(1, data.SlotOutOfRangeCount);
    }

    [Fact]
    public void Without_a_skill_snapshot_the_initial_data_is_not_received_and_a_broken_one_is_parse_failed()
    {
        using TownHostRig none = Rig(null);
        using OnlineTownController noneController = Controller(none);
        using TownHostRig broken = Rig(SynthSkillWire.Snapshot(SynthSkillWire.BrokenBody()));
        using OnlineTownController brokenController = Controller(broken);

        Assert.Equal(OnlineSkillSyncOutcome.NotReceived, noneController.BuildInitialSkillSyncData().Outcome);
        Assert.Equal(OnlineSkillSyncOutcome.ParseFailed, brokenController.BuildInitialSkillSyncData().Outcome);
    }

    // ------------------------------------------------------------------ 落到主角、同步标志、日志

    [Fact]
    public void Binding_with_apply_initial_puts_the_servers_skills_on_a_slayers_main_book_sets_the_flag_and_logs_once()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(SlayerSnapshot());
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        Assert.False(controller.Profile.SkillsSynced);
        Assert.Equal(0, progress.Skills.LearnedCount);                                         // 前提:合成角色没有白送技能

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress);

        Assert.True(report.Applied);
        Assert.Equal(OnlineSkillApplyMode.Main, report.Mode);
        Assert.Equal(new[] { 3, 2, 5, 0, 2, 0 }, new[] { progress.Skills.LevelOf(201), progress.Skills.LevelOf(202), progress.Skills.LevelOf(203), progress.Skills.LevelOf(212), progress.Skills.LevelOf(211), progress.Skills.LevelOf(205) });
        Assert.Equal(1, progress.Skills.LevelOf(204));
        Assert.Equal(new[] { 201, 202, 203, 0, 0, 0 }, Enumerable.Range(0, SkillBook.QuickSlots).Select(progress.Skills.QuickAt).ToArray());
        Assert.Equal(60, progress.SkillPoints);
        Assert.Equal(5, progress.Skills.LearnedCount);                                         // 201 202 203 204 211;250 不认识
        Assert.Same(report, progress.OnlineSkillReport);
        Assert.True(controller.Profile.SkillsSynced);

        Assert.Equal(new[] { EnterLine, "DNF_ONLINE stage=town event=skills outcome=applied mode=main learned=6 quick=3 ext=1 unknown=1 clamped=1 dropped=0" }, rig.TownLines());

        // 再绑一次:状态不变,日志不重复
        controller.BindOnlineSkills(progress);
        Assert.Single(SkillLines(rig));
        Assert.True(controller.Profile.SkillsSynced);
    }

    [Fact]
    public void Binding_without_apply_initial_reads_what_create_for_online_hero_already_applied()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(SlayerSnapshot());
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile, null, controller.BuildInitialSkillSyncData());
        OnlineSkillSyncReport applied = progress.OnlineSkillReport;
        Assert.NotNull(applied);                                                               // 前提:建主角时已经落下了

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress, applyInitial: false);

        Assert.Same(applied, report);
        Assert.True(controller.Profile.SkillsSynced);
        Assert.Equal(new[] { EnterLine, "DNF_ONLINE stage=town event=skills outcome=applied mode=main learned=6 quick=3 ext=1 unknown=1 clamped=1 dropped=0" }, rig.TownLines());
        Assert.Equal(new[] { 3, 2, 5, 1, 2 }, new[] { progress.Skills.LevelOf(201), progress.Skills.LevelOf(202), progress.Skills.LevelOf(203), progress.Skills.LevelOf(204), progress.Skills.LevelOf(211) });
    }

    [Fact]
    public void A_non_slayers_skills_land_on_its_view_and_the_main_book_is_left_alone()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(GunnerSnapshot(), slot: 1);
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        Assert.True(progress.IsJobFallback);
        int mainVersion = progress.Skills.Version;

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress);

        Assert.True(report.Applied);
        Assert.Equal(OnlineSkillApplyMode.View, report.Mode);
        OnlineSkillView view = progress.OnlineSkillView;
        Assert.NotNull(view);
        Assert.Equal(2, view.Job);
        Assert.Equal(new[] { 4, 1, 6, 2 }, new[] { view.Skills.LevelOf(231), view.Skills.LevelOf(232), view.Skills.LevelOf(233), view.Skills.LevelOf(241) });
        Assert.Equal(new[] { 231, 232, 0, 0, 0, 233 }, Enumerable.Range(0, SkillBook.QuickSlots).Select(view.Skills.QuickAt).ToArray());
        Assert.Equal(40, view.Skills.Sp);
        Assert.Equal(mainVersion, progress.Skills.Version);                                    // 主簿(副本战斗用)一点没动
        Assert.Equal(0, progress.Skills.LearnedCount);
        Assert.True(controller.Profile.SkillsSynced);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=applied mode=view learned=4 quick=3 ext=0 unknown=0 clamped=0 dropped=0", Assert.Single(SkillLines(rig)));
    }

    [Fact]
    public void Without_a_skill_snapshot_nothing_is_applied_the_flag_stays_false_and_the_log_says_not_received()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(null);
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile, null, controller.BuildInitialSkillSyncData());
        int version = progress.Skills.Version;

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress, applyInitial: false);

        Assert.Same(OnlineSkillSyncReport.NotApplied, report);
        Assert.False(controller.Profile.SkillsSynced);
        Assert.Equal(version, progress.Skills.Version);
        Assert.Null(progress.OnlineSkillReport);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=notreceived mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0", Assert.Single(SkillLines(rig)));
        controller.Profile.ApplyItemSyncState(true, true, false);
        Assert.Equal("联机城镇 · 装备/技能未同步", OnlineTownOverlay.StatusBadgeText(controller.Profile, hasFonts: true));   // 技能仍列在未同步里
    }

    [Fact]
    public void An_unreadable_skill_packet_leaves_the_hero_alone_the_flag_false_and_the_log_says_parse_failed()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(SynthSkillWire.Snapshot(SynthSkillWire.BrokenBody()));
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        int version = progress.Skills.Version;

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress);

        Assert.False(report.Applied);
        Assert.False(controller.Profile.SkillsSynced);
        Assert.Equal(version, progress.Skills.Version);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=parsefailed mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0", Assert.Single(SkillLines(rig)));
    }

    [Fact]
    public void Parsed_data_with_no_skill_catalog_for_the_job_is_not_applied_and_the_flag_stays_false()
    {
        using var assets = new SyntheticSkillAssets(skillLists: false);
        using TownHostRig rig = Rig(SlayerSnapshot());
        using OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);

        OnlineSkillSyncReport report = controller.BindOnlineSkills(progress);

        Assert.False(report.Applied);
        Assert.False(controller.Profile.SkillsSynced);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=notapplied mode=none learned=6 quick=0 ext=1 unknown=0 clamped=0 dropped=0", Assert.Single(SkillLines(rig)));
    }

    [Fact]
    public void A_report_left_over_from_other_data_does_not_set_the_flag_when_this_controllers_snapshot_has_none()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(null);
        using OnlineTownController controller = Controller(rig);
        // 这个主角带着别的数据落过技能(假设宿主换了快照);当前控制器手里的快照是"没收到"
        OnlineSkillSyncData other = OnlineSkillSyncAdapter.ToPlayData(SlayerSnapshot());
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile, null, other);
        Assert.NotNull(progress.OnlineSkillReport);

        controller.BindOnlineSkills(progress, applyInitial: false);

        Assert.False(controller.Profile.SkillsSynced);
        Assert.Equal("DNF_ONLINE stage=town event=skills outcome=notreceived mode=none learned=0 quick=0 ext=0 unknown=0 clamped=0 dropped=0", Assert.Single(SkillLines(rig)));
    }

    // ------------------------------------------------------------------ 边界

    [Fact]
    public void A_disposed_controller_returns_null_and_neither_logs_nor_sets_the_flag_and_a_null_progress_is_an_argument_error()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(SlayerSnapshot());
        OnlineTownController controller = Controller(rig);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile);
        Assert.Throws<ArgumentNullException>(() => controller.BindOnlineSkills(null));

        controller.Dispose();

        Assert.Null(controller.BindOnlineSkills(progress));
        Assert.False(controller.Profile.SkillsSynced);
        Assert.Empty(SkillLines(rig));
        Assert.Equal(0, progress.Skills.LearnedCount);
    }

    [Fact]
    public void The_town_entry_log_line_is_unchanged_and_written_before_the_skills_line()
    {
        using var assets = new SyntheticSkillAssets();
        using TownHostRig rig = Rig(SlayerSnapshot());
        using OnlineTownController controller = Controller(rig);

        Assert.Equal(new[] { EnterLine }, rig.TownLines());                                    // 进城行写在创建控制器时,此刻技能还没同步,清单和以前一模一样

        controller.BindOnlineSkills(HeroProgress.CreateForOnlineHero(assets.Assets, controller.Profile));

        Assert.Equal(EnterLine, rig.TownLines()[0]);
        Assert.Equal(2, rig.TownLines().Length);
    }
}
