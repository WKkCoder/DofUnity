using System.Diagnostics;
using System.Globalization;
using Dnf.Game;
using Dnf.Net.Session;
using Dnf.NetFake;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// 回环假服夹具 F-1 的宿主一侧(进程内,不起 Unity,不读任何游戏数据):夹具选项(<c>--job/--level/--equip/--skill/--sp</c>)原样走一遍
/// <see cref="FakeCommandLine"/> → 剧本 → <see cref="LoopbackOnlineStack"/>(默认与 <c>--strict</c> 各一),真实的外壳(<see cref="OnlineShellHost"/>)与自动机
/// (<see cref="OnlineAutoDriver"/>)登录、选角、进城,再用真实的城镇控制器(<see cref="OnlineTownController"/>)按宿主进城的那几句把服务端数据落到联网主角上
/// (<c>BuildInitialItemSyncData</c> / <c>BindOnlineItems</c>、<c>BuildInitialSkillSyncData</c> / <c>BindOnlineSkills</c>、<c>AvatarSession.ForJob</c> + <c>Sync</c>),
/// 钉住三处:
/// <list type="number">
/// <item>档案 <see cref="OnlineHeroProfile"/>:职业、等级、进城快照核对、角色列表紧凑记录给出的外观起点、装备同步与技能同步两个标志(绑定前没置位、绑定后置位);</item>
/// <item>技能 <see cref="OnlineSkillSyncAdapter.ToPlayData"/>:主行六格、扩展行六格、已学条目、剩余点数(PvP 干扰树一个都没混进来),与槽位分区(等级 0 占格不算已学、页槽只进已学、≥ 204 只计数);</item>
/// <item>外观 <see cref="OnlineLookReport"/>:武器去向、时装件数与真画出来的件数,以及"认不得的号 / 号对但槽不对 / 号对但画不出来"各自怎么被跳过并计数。</item>
/// </list>
/// 物品号取自合成夹具(<see cref="GunnerShapedFixture"/> 的合成物品目录),技能号取自合成技能世界(<see cref="DungeonSkillWorld"/> 的枪手形目录),与原版数据无关。
/// 没带任何夹具选项的整局(没有技能数据、没有装备数据)也在这里钉一次:宿主看到的与改动之前一样。
/// </summary>
public sealed class OnlineFixtureLoopbackTests
{
    /// <summary>自动机的副本编号(只为构造选项;本组测试停在进城,不进副本)。</summary>
    private const int DungeonId = 901;

    /// <summary>从登录到进城的墙钟上限(毫秒)。</summary>
    private const int RunTimeoutMs = 20_000;

    private const int FixtureLevel = 70;

    /// <summary>夹具给的 PvE 剩余技能点(PvP 干扰块里是它加 1)。</summary>
    private const int FixtureSp = 47;

    /// <summary>合成物品目录里没有的号(目录的号从 970001 起、到 970026 止)。</summary>
    private const uint UnknownItemCode = 970900;

    // 夹具的 PvE 树(槽号升序,与服务端发出的顺序一致):主行 0..5、两个不在两行上的已学技能(页槽 6、12)、扩展行 198..203;
    // 技能号都在合成技能世界的枪手形目录里,等级都不超过目录的上限 30
    private static readonly (int Slot, int Skill, int Level)[] Tree =
    {
        (0, 169, 1), (1, 102, 17), (2, 175, 8), (3, 104, 3), (4, 190, 22), (5, 106, 12),
        (6, 121, 4), (12, 122, 2),
        (198, 111, 5), (199, 176, 14), (200, 113, 3), (201, 180, 26), (202, 115, 9), (203, 116, 20),
    };

    private static readonly int[] MainIds = { 169, 102, 175, 104, 190, 106 };
    private static readonly int[] ExtensionIds = { 111, 176, 113, 180, 115, 116 };

    // ------------------------------------------------------------------ 台子:从命令行文字到"进了城的宿主"

    private sealed class EntryRig : IDisposable
    {
        public readonly LoopbackOnlineStack Stack;
        public readonly OnlineShellHost Shell;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();

        private readonly object _lock = new object();

        public OnlineTownController Town { get; private set; }

        public EntryRig(FakeChannelScenario scenario)
        {
            Stack = new LoopbackOnlineStack(scenario);

            OnlineEntrySettings settings = Stack.CreateEntrySettings();
            var setup = new OnlineShellSetup(
                settings,
                OnlineShellConfigSource.LocalDev,
                null,
                Stack.ChannelPort,
                LoopbackOnlineStack.DefaultAccount,
                LoopbackOnlineStack.DefaultPassword);

            Shell = OnlineShellHost.Create(setup, art: null, log: AddLog, serverUi: false);
            Driver = new OnlineAutoDriver(
                new OnlineAutoOptions(
                    characterSlot: 0,
                    dungeonId: DungeonId,
                    dungeonMode: 0,
                    settlementChoices: new[] { SettlementChoice.ReturnToTown }),
                AddLog);
        }

        private void AddLog(string line)
        {
            if (line == null)
            {
                return;
            }
            lock (_lock)
            {
                Logs.Add(line);
            }
        }

        private string Describe()
        {
            string[] logs;
            lock (_lock)
            {
                logs = Logs.ToArray();
            }
            return "外壳阶段=" + Shell.Flow.Stage + ",自动机=" + Driver.Stage + ",日志=" + string.Join(" | ", logs);
        }

        /// <summary>
        /// 与整局测试台同一套推进(外壳每帧 <c>Tick</c>、自动机 <c>StepShell</c>),但看到"开始游戏"就停:造城镇控制器(<c>OnlineTownController.Create</c>,宿主进城的第一句),
        /// 不进副本。进不了城(自动机提前结束、超时)就带着日志失败。
        /// </summary>
        public void RunToTown(int timeoutMs = RunTimeoutMs)
        {
            var sw = Stopwatch.StartNew();
            long lastMs = 0;
            while (Town == null && sw.ElapsedMilliseconds < timeoutMs)
            {
                long nowMs = sw.ElapsedMilliseconds;
                double deltaMs = Math.Min(Math.Max(nowMs - lastMs, 1.0), 50.0);
                lastMs = nowMs;

                Shell.Tick(default(OnlineShellFrameInput), deltaMs, nowMs);
                Driver.StepShell(Shell.Flow, nowMs);
                Assert.False(Driver.Finished, "自动机在进城之前就结束了(" + Describe() + ")");

                if (Shell.TakeViewChange() == OnlineShellViewChange.StartGame)
                {
                    Town = OnlineTownController.Create(
                        Shell,
                        OnlineTownHostTests.BuildAtlas(),
                        titles: null,
                        areaSyncEnabled: true,
                        log: AddLog);
                }
                Thread.Sleep(5);
            }
            Assert.True(Town != null, "没有在 " + timeoutMs + " 毫秒内进城(" + Describe() + ")");
        }

        public void Dispose()
        {
            Town?.Dispose();
            Shell.Dispose();
            Stack.Dispose();
        }
    }

    // ------------------------------------------------------------------ 造数据的小工具

    /// <summary>这位职业的合成外观数据:角色脚本、职业标签与装备根目录是职业档案给的名字(同 <c>OnlineJobLookLoopbackTests</c>)。</summary>
    private static GunnerShapedFixture LookDataFor(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);
        return new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, job);
    }

    /// <summary>命令行文字 → 假服剧本,走的就是 <c>dnf-netfake</c> 自己的那一条路(解析被拒绝就失败)。</summary>
    private static FakeChannelScenario ScenarioFrom(IEnumerable<string> args)
    {
        string[] argv = args.ToArray();
        Assert.True(FakeCommandLine.TryParse(argv, null, out FakeCommandLine parsed), "命令行没有被接受:" + string.Join(" ", argv));
        return parsed.ToScenario();
    }

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>基本选项:职业、等级;<paramref name="strict"/> 时加 <c>--strict</c>。</summary>
    private static List<string> BaseArgs(int job, bool strict = false)
    {
        var args = new List<string> { "--job", Num(job), "--level", Num(FixtureLevel) };
        if (strict)
        {
            args.Add("--strict");
        }
        return args;
    }

    /// <summary>每件装备一条 <c>--equip &lt;槽&gt;=&lt;物品号&gt;</c>,槽号就是装备部位(时装 0..9、武器 10、装备栏 10..21)。</summary>
    private static void AddEquips(List<string> args, params GunnerShapedFixture.LookItem[] items)
    {
        foreach (GunnerShapedFixture.LookItem item in items)
        {
            AddEquip(args, item.Part, (uint)item.Code);
        }
    }

    private static void AddEquip(List<string> args, int slot, uint itemCode)
    {
        args.Add("--equip");
        args.Add(Num(slot) + "=" + Num(itemCode));
    }

    private static void AddSkills(List<string> args, IEnumerable<(int Slot, int Skill, int Level)> rows)
    {
        foreach ((int slot, int skill, int level) in rows)
        {
            args.Add("--skill");
            args.Add(Num(slot) + "=" + Num(skill) + ":" + Num(level));
        }
    }

    private static (int Slot, uint Code) Slotted(GunnerShapedFixture.LookItem item) => (item.Part, (uint)item.Code);

    private static IEnumerable<(int Slot, uint Code)> Slots(IEnumerable<OnlineItemSlotEntry> entries)
    {
        return entries.Select(e => ((int)e.Slot, e.ItemCode));
    }

    private static string[] ItemPaths(AvatarOutfit outfit) => outfit.Items.Select(i => i.EquPath.ToLowerInvariant()).ToArray();

    // ------------------------------------------------------------------ ① + ② + ③:枪手夹具整条链路

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void A_gunner_fixture_reaches_the_host_as_profile_equipment_look_and_skill_tree(int job, bool strict)
    {
        using GunnerShapedFixture look = LookDataFor(job);
        using var skillWorld = new DungeonSkillWorld();

        // 命令行:职业、等级、枪(槽 10)、帽子(槽 0)、上衣(槽 3)、戒指(槽 19,只在自己的详细视图里,角色列表的紧凑记录写不到这么大的槽)、技能树、PvE 剩余点
        List<string> args = BaseArgs(job, strict);
        AddEquips(args, look.GunA, look.CapA, look.CoatA, look.RingA);
        AddSkills(args, Tree);
        args.Add("--sp");
        args.Add(Num(FixtureSp));

        using var rig = new EntryRig(ScenarioFrom(args));
        rig.RunToTown();
        OnlineHeroProfile profile = rig.Town.Profile;

        // ① 档案:职业、等级、进城快照与角色列表对得上;外观起点 = 角色列表紧凑记录里槽 ≤ 10 的(帽子 0、上衣 3、枪 10),戒指(槽 19)不在里面
        Assert.Equal(job, profile.Job);
        Assert.Equal(FixtureLevel, profile.Level);
        Assert.True(profile.JobFallback);
        Assert.True(profile.LookSupported);
        Assert.False(profile.CombatSupported);
        Assert.Equal(OnlineSnapshotMatch.Matched, profile.SnapshotCheck.JobMatch);
        Assert.Equal(OnlineSnapshotMatch.Matched, profile.SnapshotCheck.LevelMatch);
        Assert.Equal(3, profile.AppearanceEquipCount);
        Assert.Equal(new[] { Slotted(look.CapA), Slotted(look.CoatA), Slotted(look.GunA) }, Slots(profile.AppearanceSeed));
        Assert.False(profile.EquipsSynced);   // 还没绑定,两个同步标志都没置位
        Assert.False(profile.SkillsSynced);

        // 装备:自己的详细视图(0/2 模式 1)经适配器——槽 0..9 是时装、10..21 是身上装备,各自按槽号升序
        OnlineItemSyncData items = rig.Town.BuildInitialItemSyncData();
        Assert.True(items.HasEquipData);
        Assert.Equal(new[] { Slotted(look.GunA), Slotted(look.RingA) }, Slots(items.WornEquips));
        Assert.Equal(new[] { Slotted(look.CapA), Slotted(look.CoatA) }, Slots(items.WornAvatars));

        HeroProgress lookHero = HeroProgress.CreateOnline(look.BuildLookGameData(), null, profile);
        OnlineItemSyncReport itemReport = rig.Town.BindOnlineItems(lookHero, assets: null, onEquipsChanged: null, applyInitial: true);
        Assert.True(itemReport.EquipsSynced);
        Assert.Equal((2, 2, 0, 0), (itemReport.EquipsApplied, itemReport.AvatarsApplied, itemReport.UnknownItemCount, itemReport.InvalidEquipSlotCount));
        Assert.True(profile.EquipsSynced);
        Assert.False(profile.SkillsSynced);

        // ③ 外观:枪在手、帽子与上衣在身,全都画得出来
        AvatarSession session = AvatarSession.ForJob(look.Assets, lookHero, JobLook.For(job));
        Assert.True(session.Ready);
        TownHero townHero = look.CreateHero();
        session.Sync(townHero);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 2, 2), session.LookReport);
        Assert.True(HeroLook.SameEquipPath(look.GunA.EquPath, HeroLook.WeaponPathOf(townHero.Outfit)));
        string[] worn = ItemPaths(townHero.Outfit);
        Assert.Contains(look.CapA.EquPath.ToLowerInvariant(), worn);
        Assert.Contains(look.CoatA.EquPath.ToLowerInvariant(), worn);

        // ② 技能:PvE 树经适配器——主行六格、扩展行六格、十四条已学、剩余点 47;PvP 干扰树(技能号 255/254/253,剩余点 48,特殊点 3)一个都没混进来
        OnlineSkillSyncData sync = rig.Town.BuildInitialSkillSyncData();
        Assert.Equal(OnlineSkillSyncOutcome.Parsed, sync.Outcome);
        Assert.True(sync.HasData);
        Assert.Equal(FixtureSp, sync.Sp);
        Assert.Equal(0, sync.Sfp);
        Assert.Equal(MainIds, sync.QuickCells);
        Assert.Equal(ExtensionIds, sync.ExtensionCells);
        Assert.Equal(Tree, sync.Learned.Select(r => (r.Slot, r.SkillId, r.Level)));
        Assert.Equal(14, sync.Learned.Count);
        Assert.Equal(0, sync.SlotOutOfRangeCount);
        Assert.DoesNotContain(sync.Learned, r => r.SkillId >= 253);

        // 技能落到主角:非鬼剑士落进"技能视图"(只用于城镇底栏),主行与扩展行摆放、等级、剩余点都按服务端的来
        HeroProgress skillHero = HeroProgress.CreateOnline(skillWorld.Data, null, profile);
        OnlineSkillSyncReport skillReport = rig.Town.BindOnlineSkills(skillHero);
        Assert.True(skillReport.Applied);
        Assert.Equal(OnlineSkillApplyMode.View, skillReport.Mode);
        Assert.Equal(
            (14, 14, 6, 6, 0, 0, 0, 0),
            (skillReport.LearnedRows, skillReport.BookLearned, skillReport.QuickFilled, skillReport.ExtensionFilled,
                skillReport.UnknownSkillCount, skillReport.SlotOutOfRangeCount, skillReport.LevelClampedCount, skillReport.QuickDroppedCount));
        Assert.True(profile.SkillsSynced);
        Assert.True(profile.EquipsSynced);
        SkillBook book = skillHero.OnlineSkillView.Skills;
        Assert.Equal(FixtureSp, book.Sp);
        Assert.Equal(MainIds, Enumerable.Range(0, 6).Select(book.QuickAt));
        Assert.Equal(ExtensionIds, skillHero.OnlineExtensionCells);
        Assert.Equal(new[] { 1, 17, 8, 3, 22, 12 }, MainIds.Select(book.LevelOf));
        Assert.Equal(new[] { 4, 2 }, new[] { 121, 122 }.Select(book.LevelOf));
    }

    // ------------------------------------------------------------------ ③ 反例:认不得 / 槽不对 / 画不出来的时装,整件跳过并各自计数

    [Fact]
    public void An_unknown_misplaced_or_undrawable_avatar_is_skipped_and_counted_while_the_rest_still_shows()
    {
        using GunnerShapedFixture look = LookDataFor(JobCombatProfile.GunnerJob);

        // 枪(槽 10)、帽子(槽 0)、上衣(槽 3)是好的;槽 4 放一个目录里没有的号(认不得);槽 5 放头发(号认得、槽不对:头发的部位是 1);
        // 槽 6 放胸饰(号认得、槽也对,图片没放进图包:画不出来)
        List<string> args = BaseArgs(JobCombatProfile.GunnerJob);
        AddEquips(args, look.GunA, look.CapA, look.CoatA);
        AddEquip(args, 4, UnknownItemCode);
        AddEquip(args, 5, (uint)look.HairB.Code);
        AddEquips(args, look.BreastNoImage);

        using var rig = new EntryRig(ScenarioFrom(args));
        rig.RunToTown();
        OnlineHeroProfile profile = rig.Town.Profile;

        // 服务端确实把六件都发下来了(自己的详细视图:五件时装 0、3、4、5、6 + 一把枪)
        OnlineItemSyncData items = rig.Town.BuildInitialItemSyncData();
        Assert.True(items.HasEquipData);
        Assert.Equal(new[] { Slotted(look.GunA) }, Slots(items.WornEquips));
        Assert.Equal(
            new (int, uint)[] { Slotted(look.CapA), Slotted(look.CoatA), (4, UnknownItemCode), (5, (uint)look.HairB.Code), Slotted(look.BreastNoImage) },
            Slots(items.WornAvatars));

        HeroProgress lookHero = HeroProgress.CreateOnline(look.BuildLookGameData(), null, profile);
        OnlineItemSyncReport report = rig.Town.BindOnlineItems(lookHero, assets: null, onEquipsChanged: null, applyInitial: true);
        // 认得又放得对的三件时装(帽子、上衣、胸饰)记成外观清单;认不得的 1 件进 UnknownItemCount,槽不对的 1 件进 InvalidEquipSlotCount
        Assert.Equal((1, 3, 1, 1), (report.EquipsApplied, report.AvatarsApplied, report.UnknownItemCount, report.InvalidEquipSlotCount));
        Assert.True(profile.EquipsSynced);

        // 外观对账:要三件、画出两件(胸饰画不出来 → 跳过 1 件);武器画出来了
        AvatarSession session = AvatarSession.ForJob(look.Assets, lookHero, JobLook.For(JobCombatProfile.GunnerJob));
        Assert.True(session.Ready);
        TownHero townHero = look.CreateHero();
        session.Sync(townHero);
        OnlineLookReport lookReport = session.LookReport.Value;
        Assert.Equal(new OnlineLookReport(JobCombatProfile.GunnerJob, OnlineWeaponLook.Shown, 3, 2), lookReport);
        Assert.Equal(1, lookReport.AvatarsSkipped);
        Assert.True(HeroLook.SameEquipPath(look.GunA.EquPath, HeroLook.WeaponPathOf(townHero.Outfit)));
        string[] worn = ItemPaths(townHero.Outfit);
        Assert.Contains(look.CapA.EquPath.ToLowerInvariant(), worn);
        Assert.Contains(look.CoatA.EquPath.ToLowerInvariant(), worn);
        Assert.DoesNotContain(look.BreastNoImage.EquPath.ToLowerInvariant(), worn);
        Assert.DoesNotContain(look.HairB.EquPath.ToLowerInvariant(), worn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_weapon_the_host_does_not_know_or_cannot_draw_is_not_shown_and_the_avatars_still_are(bool knownButNoArt)
    {
        using GunnerShapedFixture look = LookDataFor(JobCombatProfile.GunnerJob);

        // false:武器号目录里没有(认不得,不穿);true:武器号认得、图片没放进图包(穿上了,画不出来,整件跳过)
        uint weaponCode = knownButNoArt ? (uint)look.GunNoImage.Code : UnknownItemCode;
        List<string> args = BaseArgs(JobCombatProfile.GunnerJob);
        AddEquip(args, 10, weaponCode);
        AddEquips(args, look.CapA);

        using var rig = new EntryRig(ScenarioFrom(args));
        rig.RunToTown();
        OnlineHeroProfile profile = rig.Town.Profile;

        HeroProgress lookHero = HeroProgress.CreateOnline(look.BuildLookGameData(), null, profile);
        OnlineItemSyncReport report = rig.Town.BindOnlineItems(lookHero, assets: null, onEquipsChanged: null, applyInitial: true);
        Assert.Equal(
            knownButNoArt ? (1, 1, 0) : (0, 1, 1),
            (report.EquipsApplied, report.AvatarsApplied, report.UnknownItemCount));
        Assert.Equal(knownButNoArt, lookHero.WornWeaponPath != null);

        AvatarSession session = AvatarSession.ForJob(look.Assets, lookHero, JobLook.For(JobCombatProfile.GunnerJob));
        Assert.True(session.Ready);
        TownHero townHero = look.CreateHero();
        session.Sync(townHero);
        Assert.Equal<OnlineLookReport?>(
            new OnlineLookReport(JobCombatProfile.GunnerJob, knownButNoArt ? OnlineWeaponLook.Skipped : OnlineWeaponLook.None, 1, 1),
            session.LookReport);
        Assert.Null(HeroLook.WeaponPathOf(townHero.Outfit));
        Assert.Contains(look.CapA.EquPath.ToLowerInvariant(), ItemPaths(townHero.Outfit));
    }

    // ------------------------------------------------------------------ ② 槽位分区:主行 / 扩展行 / 只进已学 / 只计数,等级 0 占格不算已学

    [Fact]
    public void The_skill_slot_partition_arrives_as_main_row_extension_row_learned_only_and_counted_only()
    {
        // 槽 0..5 主行、198..203 扩展行、6..197 页槽(只进已学)、≥ 204 越界(只计数);槽 3 的等级 0 占着格子但不算已学
        (int Slot, int Skill, int Level)[] tree =
        {
            (0, 169, 1),     // 主行第一格
            (3, 104, 0),     // 主行第四格,等级 0:占格、不算已学
            (5, 190, 22),    // 主行最后一格
            (6, 121, 4),     // 页槽头一个:只进已学
            (197, 122, 2),   // 页槽最后一个:只进已学
            (198, 111, 5),   // 扩展行第一格
            (203, 116, 20),  // 扩展行最后一格
            (204, 105, 3),   // 越界头一个:只计数
            (255, 106, 2),   // 槽号的上限:只计数
        };
        List<string> args = BaseArgs(JobCombatProfile.GunnerJob);
        AddSkills(args, tree);
        args.Add("--sp");
        args.Add("5");

        using var rig = new EntryRig(ScenarioFrom(args));
        rig.RunToTown();

        OnlineSkillSyncData sync = rig.Town.BuildInitialSkillSyncData();
        Assert.True(sync.HasData);
        Assert.Equal(5, sync.Sp);
        Assert.Equal(new[] { 169, 0, 0, 104, 0, 190 }, sync.QuickCells);
        Assert.Equal(new[] { 111, 0, 0, 0, 0, 116 }, sync.ExtensionCells);
        Assert.Equal(
            new[] { (0, 169, 1), (5, 190, 22), (6, 121, 4), (197, 122, 2), (198, 111, 5), (203, 116, 20) },
            sync.Learned.Select(r => (r.Slot, r.SkillId, r.Level)));
        Assert.Equal(2, sync.SlotOutOfRangeCount);
        // PvP 干扰树固定占着槽 0、6、198(技能号 255、254、253:PvE 树没用过这三个号),宿主没读它:这三个位置上都是 PvE 树的技能,已学里没有那三个号
        Assert.Equal(169, sync.QuickCells[0]);
        Assert.Equal(111, sync.ExtensionCells[0]);
        Assert.Equal(121, sync.Learned.Single(r => r.Slot == 6).SkillId);
        Assert.DoesNotContain(sync.Learned, r => r.SkillId >= 253);
    }

    // ------------------------------------------------------------------ 没给技能与装备选项:宿主看到的与改动之前一样

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_equip_and_skill_options_the_host_gets_only_the_job_and_level(bool strict)
    {
        using var skillWorld = new DungeonSkillWorld();
        using var rig = new EntryRig(ScenarioFrom(BaseArgs(JobCombatProfile.GunnerJob, strict)));
        rig.RunToTown();
        OnlineHeroProfile profile = rig.Town.Profile;

        Assert.Equal(JobCombatProfile.GunnerJob, profile.Job);
        Assert.Equal(FixtureLevel, profile.Level);
        Assert.Equal(OnlineSnapshotMatch.Matched, profile.SnapshotCheck.JobMatch);
        Assert.Equal(OnlineSnapshotMatch.Matched, profile.SnapshotCheck.LevelMatch);
        Assert.Equal(0, profile.AppearanceEquipCount);
        Assert.Empty(profile.AppearanceSeed);

        // 没有 --skill 就没有 0/19:宿主看到"没收到",没有数据、不置标志
        OnlineSkillSyncData sync = rig.Town.BuildInitialSkillSyncData();
        Assert.Equal(OnlineSkillSyncOutcome.NotReceived, sync.Outcome);
        Assert.False(sync.HasData);
        HeroProgress hero = HeroProgress.CreateOnline(skillWorld.Data, null, profile);
        OnlineSkillSyncReport skillReport = rig.Town.BindOnlineSkills(hero);
        Assert.False(skillReport.Applied);
        Assert.False(profile.SkillsSynced);
        Assert.Null(hero.OnlineSkillView);

        // 没有 --equip 就没有自己的详细视图:宿主没有装备数据
        OnlineItemSyncData items = rig.Town.BuildInitialItemSyncData();
        Assert.False(items.HasEquipData);
        Assert.Empty(items.WornEquips);
        Assert.Empty(items.WornAvatars);
        OnlineItemSyncReport itemReport = rig.Town.BindOnlineItems(hero, assets: null, onEquipsChanged: null, applyInitial: true);
        Assert.False(itemReport.EquipsSynced);
        Assert.False(profile.EquipsSynced);
        Assert.Null(hero.WornWeaponPath);
        Assert.Empty(hero.OnlineAvatarItems);
    }
}
