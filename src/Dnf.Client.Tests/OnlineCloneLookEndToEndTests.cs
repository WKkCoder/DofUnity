using System.Text;
using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;
using SynthItemWire = Dnf.Client.Tests.OnlineItemSyncAdapterTests.SynthItemWire;

namespace Dnf.Client.Tests;

/// <summary>
/// S-7(假设 H 待真服验证)的端到端:服务端下发的<b>线上字节</b>一路走到城镇日志。
/// 合成的自身视图包(详细装备记录带"清除装扮"u32)→ <see cref="ItemSyncParser"/> → <see cref="OnlineItemSyncAdapter.ToPlayData"/>
/// → <see cref="HeroProgress.ApplyOnlineItems"/>(<see cref="HeroProgress.OnlineAvatarClones"/>)→ <see cref="AvatarSession.ForJob(DnfAssets, HeroProgress, JobLook, Func{AvatarOutfit})"/>
/// → <see cref="OnlineTownLog.LookLines(OnlineLookReport, IEnumerable{AvatarSkip}, IEnumerable{AvatarCloneLook})"/>,
/// 钉住:克隆容器(只有装备类型、没有动画职业块的透明底座)的清除装扮号指向上衣时,主角穿上那件上衣,城镇日志写 <c>lookclone part=3 clear=used</c>;
/// 没有号的容器写 <c>zero</c>、号指向目录里没有的东西写 <c>absent</c>(S-9 起,原来的 <c>unknown</c> 拆成 <c>absent</c> 与 <c>notequip</c>);线上只有"增量形"(没有清除装扮字段)时一律是 <c>zero</c>。
/// 物品、号码、路径全是合成数据里编的,与真实数据和真实账号无关。联网整局的副本一侧见 <see cref="OnlineJobLookLoopbackTests"/> 的 S-7 部分
/// (那里的装备数据直接应用到联网主角:假服务端的编码器总是把清除装扮号写成 0)。
/// </summary>
public sealed class OnlineCloneLookEndToEndTests
{
    private const string TownLook = "DNF_ONLINE stage=town event=look ";
    private const string TownWhy = "DNF_ONLINE stage=town event=lookwhy ";
    private const string TownClone = "DNF_ONLINE stage=town event=lookclone ";

    /// <summary>容器与夹具里的物品都按"时装"归类(线上物品类型由物品目录给,这里等价地按编号判)。</summary>
    private sealed class Kinds : IItemKindResolver
    {
        private readonly HashSet<uint> _avatars;

        public Kinds(GunnerShapedFixture fx)
        {
            _avatars = new HashSet<uint>(GunnerCloneKit.All.Select(b => (uint)b.Code).Concat(fx.LookItems.Where(i => i.Part < 10).Select(i => (uint)i.Code)));
        }

        public ResolvedItemKind Resolve(uint itemId) => _avatars.Contains(itemId) ? ResolvedItemKind.Avatar : ResolvedItemKind.Unknown;
    }

    /// <summary>自己的详细装备记录(用户信息自身视图里的一条):时装类的线上形状(宝珠块 + 扩展块),<paramref name="clear"/> 是线上"清除装扮"那个 u32。</summary>
    private static SynthItemWire.ItemSpec Detail(int slot, long itemId, long clear) =>
        new() { Slot = slot, ItemId = itemId, Data = 10, ClearAvatar = clear, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() };

    /// <summary>身上装备增量里的一条时装(增量形,没有清除装扮字段)。</summary>
    private static SynthItemWire.ItemSpec Increment(int slot, long itemId) =>
        new() { Slot = slot, ItemId = itemId, Data = 10, SocketBlock = SynthItemWire.Socket(), ExpansionBlock = SynthItemWire.Expansion() };

    private static DecodedFrame Frame(int packetId, byte[] payload) => SynthItemWire.FrameOf(PacketClass.Noti, packetId, payload);

    private static GunnerShapedFixture RoomDataFor(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);
        return new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, GunnerCloneKit.Gear(profile.EquipRoot), false, job);
    }

    /// <summary>线上字节 → 联网主角的进度(同步包已经应用,物品目录是带容器的那份)。</summary>
    private static HeroProgress ProgressFrom(GunnerShapedFixture fx, int job, params DecodedFrame[] frames)
    {
        ItemSyncSnapshot snapshot = ItemSyncParser.Parse(frames, new Kinds(fx));
        Assert.Equal(0, snapshot.FramesMalformed);
        HeroProgress progress = HeroProgress.CreateOnline(GunnerCloneKit.BuildGameData(fx), null, GunnerCloneKit.OnlineProfile(job));
        Assert.NotNull(progress);
        progress.RestrictCombatWeapon(_ => false);
        progress.ApplyOnlineItems(OnlineItemSyncAdapter.ToPlayData(snapshot));
        return progress;
    }

    /// <summary>城镇宿主写的那批行(<c>TownDemo.OnlineTown</c> 的 <c>LogOnlineLookIfChanged</c> 调的就是这个三参数的 <c>LookLines</c>),以及主角穿着的装备脚本路径。</summary>
    private static (IReadOnlyList<string> Lines, string[] Items) TownLines(GunnerShapedFixture fx, int job, HeroProgress progress)
    {
        AvatarSession town = AvatarSession.ForJob(fx.Assets, progress, JobLook.For(job));
        Assert.True(town.Ready);
        TownHero hero = fx.CreateHero();
        town.Sync(hero);
        Assert.NotNull(town.LookReport);
        IReadOnlyList<string> lines = OnlineTownLog.LookLines(town.LookReport.Value, town.LookWhy, town.LookClone);
        return (lines, hero.Outfit.Items.Select(i => i.EquPath.ToLowerInvariant()).ToArray());
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_clone_container_in_the_self_view_is_drawn_as_the_item_its_number_points_to_and_the_town_log_says_so(int job)
    {
        using GunnerShapedFixture fx = RoomDataFor(job);
        // 自身视图里三件时装的详细记录:帽子容器(槽 0,没有号)、上衣容器(槽 3,号 = 上衣 CoatA 的物品编号)、胸饰容器(槽 6,号是目录里没有的编号)
        byte[] selfView = SynthItemWire.SelfViewPacket(
            1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(),
            new[]
            {
                Detail(0, GunnerCloneKit.Cap.Code, 0),
                Detail(3, GunnerCloneKit.Coat.Code, fx.CoatA.Code),
                Detail(6, GunnerCloneKit.Breast.Code, GunnerCloneKit.UnknownCode),
            });

        HeroProgress progress = ProgressFrom(fx, job, Frame(UserInfoViewParser.PacketId, selfView));

        // 进度里:上衣容器解析成"被指向的那件",另两个分别是没有号、查不到
        Assert.Equal(
            new[] { AvatarCloneState.NotCloned, AvatarCloneState.Resolved, AvatarCloneState.Absent },
            progress.OnlineAvatarClones.Select(c => c.State).ToArray());
        Assert.Equal(new[] { 0, 3, 6 }, progress.OnlineAvatarClones.Select(c => c.Part).ToArray());

        (IReadOnlyList<string> lines, string[] items) = TownLines(fx, job, progress);

        // 日志:look 一行(三个容器、画上一个)→ lookwhy 两行(帽子、胸饰容器自己"没有变体";上衣画上了,没有)→ lookclone 三行(部位升序)
        Assert.Equal(
            new[]
            {
                TownLook + "job=" + job + " weapon=none avatars=3 shown=1 skipped=2",
                TownWhy + "part=0 reason=novariation varjobs=none",
                TownWhy + "part=6 reason=novariation varjobs=none",
                TownClone + "part=0 clear=zero",
                TownClone + "part=3 clear=used",
                TownClone + "part=6 clear=absent",
            },
            lines);

        // 穿上的是上衣 CoatA(被指向的那件),不是容器
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), items);
        Assert.DoesNotContain(items, p => p.Contains("clone", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void When_the_wire_only_has_the_increment_shape_the_numbers_are_missing_and_every_container_says_zero(int job)
    {
        using GunnerShapedFixture fx = RoomDataFor(job);
        // 身上装备增量形没有清除装扮字段:同样的两个容器,没有任何号可解析
        byte[] update = SynthItemWire.UpdatePacket((int)ItemSpace.BodyEquip, Increment(3, GunnerCloneKit.Coat.Code), Increment(7, GunnerCloneKit.Waist.Code));

        HeroProgress progress = ProgressFrom(fx, job, Frame(ItemUpdateParser.PacketId, update));
        (IReadOnlyList<string> lines, string[] items) = TownLines(fx, job, progress);

        Assert.Equal(
            new[]
            {
                TownLook + "job=" + job + " weapon=none avatars=2 shown=0 skipped=2",
                TownWhy + "part=3 reason=novariation varjobs=none",
                TownWhy + "part=7 reason=novariation varjobs=none",
                TownClone + "part=3 clear=zero",
                TownClone + "part=7 clear=zero",
            },
            lines);
        Assert.DoesNotContain(fx.CoatA.EquPath.ToLowerInvariant(), items);
    }

    // ------------------------------------------------------------------ S-9:种子在前、详细视图在后

    /// <summary>角色列表里选中角色的紧凑装备记录(进城前就有,不带清除装扮号)做成的联网主角档案:外观的起点(种子)。</summary>
    private static OnlineHeroProfile SeedProfile(int job, params OnlineCharacterEquip[] compact)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("Hero900"), 0, (byte)job, 0, 20, 0, 0, compact, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    private static OnlineCharacterEquip Compact(GunnerCloneKit.Box box) => new OnlineCharacterEquip((byte)box.Part, (uint)box.Code, 0, 0, 0, 0);

    /// <summary>以紧凑记录起步的联网主角进度(同步包还没到;物品目录是带容器的那份)。</summary>
    private static HeroProgress SeededProgress(GunnerShapedFixture fx, int job, params OnlineCharacterEquip[] compact)
    {
        HeroProgress progress = HeroProgress.CreateOnline(GunnerCloneKit.BuildGameData(fx), null, SeedProfile(job, compact));
        Assert.NotNull(progress);
        progress.RestrictCombatWeapon(_ => false);
        return progress;
    }

    /// <summary>线上字节 → 已有的联网主角进度(自身视图、增量都走这一条)。</summary>
    private static void ApplyFrames(GunnerShapedFixture fx, HeroProgress progress, params DecodedFrame[] frames)
    {
        ItemSyncSnapshot snapshot = ItemSyncParser.Parse(frames, new Kinds(fx));
        Assert.Equal(0, snapshot.FramesMalformed);
        progress.ApplyOnlineItems(OnlineItemSyncAdapter.ToPlayData(snapshot));
    }

    private static byte[] SelfView(params SynthItemWire.ItemSpec[] details) =>
        SynthItemWire.SelfViewPacket(1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(), details);

    /// <summary>
    /// 进城的头一组日志来自角色列表的紧凑记录(种子阶段,没有清除装扮号):上衣容器写 <c>clear=zero</c>。之后自己的详细装备视图到了、带了一个目录里没有的号,
    /// 外观与服务端数据的对账一个字都没变(下发 1 件、画上 0 件),而克隆记录变了——宿主判定对象(<see cref="OnlineLookLogPoller"/>,<c>TownDemo.OnlineTown</c> 每帧调的就是它)
    /// 这时只补写一行 <c>clear=absent</c>,不重复 look 与 lookwhy;之后同一份视图再来、再问都不写。S-9 以前这一行不会写,日志里只剩过期的 <c>zero</c>。
    /// </summary>
    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void When_the_seed_comes_first_and_the_detailed_view_later_the_poller_writes_zero_then_appends_absent(int job)
    {
        using GunnerShapedFixture fx = RoomDataFor(job);
        HeroProgress progress = SeededProgress(fx, job, Compact(GunnerCloneKit.Coat));
        AvatarSession town = AvatarSession.ForJob(fx.Assets, progress, JobLook.For(job));
        Assert.True(town.Ready);
        TownHero hero = fx.CreateHero();
        var poller = new OnlineLookLogPoller();

        // 种子阶段:同步一次,第一组
        town.Sync(hero);
        Assert.Equal(
            new[]
            {
                TownLook + "job=" + job + " weapon=none avatars=1 shown=0 skipped=1",
                TownWhy + "part=3 reason=novariation varjobs=none",
                TownClone + "part=3 clear=zero",
            },
            poller.Poll(town));
        Assert.Empty(poller.Poll(town));
        OnlineLookReport? seedReport = town.LookReport;
        Assert.Equal(new[] { AvatarCloneState.NotCloned }, progress.OnlineAvatarClones.Select(c => c.State).ToArray());

        // 详细视图到了:同一个上衣容器,带着目录里没有的号
        byte[] detailed = SelfView(Detail(3, GunnerCloneKit.Coat.Code, GunnerCloneKit.UnknownCode));
        ApplyFrames(fx, progress, Frame(UserInfoViewParser.PacketId, detailed));
        town.Sync(hero);

        Assert.Equal(seedReport, town.LookReport);                                          // 对账没变
        Assert.Equal(new[] { AvatarCloneState.Absent }, progress.OnlineAvatarClones.Select(c => c.State).ToArray());
        Assert.Equal(new[] { TownClone + "part=3 clear=absent" }, poller.Poll(town));      // 只补写这一行
        Assert.Empty(poller.Poll(town));

        // 同一份详细视图再来一遍:什么也不变,什么也不写
        ApplyFrames(fx, progress, Frame(UserInfoViewParser.PacketId, detailed));
        town.Sync(hero);
        Assert.Empty(poller.Poll(town));
    }

    /// <summary>补写的是整张当前表:两个容器里只有一个的记录变了,没变的那个(没有号,<c>zero</c>)也跟着再写一遍,每个部位一行。</summary>
    [Fact]
    public void The_appended_lines_are_the_whole_current_table_including_the_part_that_did_not_change()
    {
        const int job = JobCombatProfile.GunnerJob;
        using GunnerShapedFixture fx = RoomDataFor(job);
        HeroProgress progress = SeededProgress(fx, job, Compact(GunnerCloneKit.Cap), Compact(GunnerCloneKit.Coat));
        AvatarSession town = AvatarSession.ForJob(fx.Assets, progress, JobLook.For(job));
        TownHero hero = fx.CreateHero();
        var poller = new OnlineLookLogPoller();

        town.Sync(hero);
        Assert.Equal(
            new[]
            {
                TownLook + "job=" + job + " weapon=none avatars=2 shown=0 skipped=2",
                TownWhy + "part=0 reason=novariation varjobs=none",
                TownWhy + "part=3 reason=novariation varjobs=none",
                TownClone + "part=0 clear=zero",
                TownClone + "part=3 clear=zero",
            },
            poller.Poll(town));

        ApplyFrames(fx, progress, Frame(UserInfoViewParser.PacketId, SelfView(
            Detail(0, GunnerCloneKit.Cap.Code, 0),                                          // 帽子容器:详细视图里仍然没有号
            Detail(3, GunnerCloneKit.Coat.Code, GunnerCloneKit.UnknownCode))));             // 上衣容器:号有了,目录里没有
        town.Sync(hero);

        Assert.Equal(
            new[]
            {
                TownClone + "part=0 clear=zero",
                TownClone + "part=3 clear=absent",
            },
            poller.Poll(town));
        Assert.Empty(poller.Poll(town));
    }

    /// <summary>详细视图里的号指向一件画得出来的上衣:主角穿上它,对账变了(画上 1 件),所以写整组(look、没有 lookwhy、lookclone <c>used</c>),而且之后不再补写。</summary>
    [Fact]
    public void When_the_detailed_view_points_the_container_at_a_drawable_item_the_report_changes_and_the_whole_group_is_written_once()
    {
        const int job = JobCombatProfile.GunnerJob;
        using GunnerShapedFixture fx = RoomDataFor(job);
        HeroProgress progress = SeededProgress(fx, job, Compact(GunnerCloneKit.Coat));
        AvatarSession town = AvatarSession.ForJob(fx.Assets, progress, JobLook.For(job));
        TownHero hero = fx.CreateHero();
        var poller = new OnlineLookLogPoller();
        town.Sync(hero);
        Assert.Equal(3, poller.Poll(town).Count);                                           // 种子阶段的第一组

        ApplyFrames(fx, progress, Frame(UserInfoViewParser.PacketId, SelfView(Detail(3, GunnerCloneKit.Coat.Code, fx.CoatA.Code))));
        town.Sync(hero);

        IReadOnlyList<string> lines = poller.Poll(town);
        Assert.Equal(
            new[]
            {
                TownLook + "job=" + job + " weapon=none avatars=1 shown=1 skipped=0",
                TownClone + "part=3 clear=used",
            },
            lines);
        Assert.Equal(OnlineTownLog.LookLines(town.LookReport.Value, town.LookWhy, town.LookClone), lines);   // 与宿主原来直接写的三参数老写法逐字节相同
        Assert.Empty(poller.Poll(town));
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), hero.Outfit.Items.Select(i => i.EquPath.ToLowerInvariant()).ToArray());
    }

    [Fact]
    public void A_wire_without_clone_containers_writes_the_old_lines_and_no_lookclone()
    {
        const int job = JobCombatProfile.GunnerJob;
        using GunnerShapedFixture fx = RoomDataFor(job);
        // 一件直接能画的上衣(CoatA)与一顶直接能画的帽子(CapA),都带着一个(无意义的)清除装扮号:容器自己画得出来,号不看
        byte[] selfView = SynthItemWire.SelfViewPacket(
            1, 0, 0, Array.Empty<byte>(), 0, Array.Empty<byte>(),
            new[]
            {
                Detail(0, fx.CapA.Code, fx.CoatA.Code),
                Detail(3, fx.CoatA.Code, fx.CapA.Code),
            });

        HeroProgress progress = ProgressFrom(fx, job, Frame(UserInfoViewParser.PacketId, selfView));
        (IReadOnlyList<string> lines, string[] items) = TownLines(fx, job, progress);

        Assert.Equal(new[] { TownLook + "job=" + job + " weapon=none avatars=2 shown=2 skipped=0" }, lines);
        Assert.Contains(fx.CapA.EquPath.ToLowerInvariant(), items);
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), items);
    }
}
