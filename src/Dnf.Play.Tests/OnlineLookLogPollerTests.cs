using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// S-9:城镇宿主"这一帧写哪几行外观日志"的判定(<see cref="OnlineLookLogPoller"/>)。宿主文件(<c>TownDemo.OnlineTown.cs</c>)依赖 Unity、命令行测试跑不了,
/// 所以判定抽成了这个纯逻辑小类,宿主只管调它、把返回的行逐行 <c>Debug.Log</c>。这里用真实的装扮会话(合成夹具 <see cref="CloneWorld"/>)走全部分支:
/// ① 第一次有对账 → look + lookwhy + 当前 lookclone;② 种子阶段之后详细视图到了(对账没变、克隆表变了)→ 只补写 lookclone(整张当前表,不重复 look 与 lookwhy);
/// ③ 对账与克隆表一起变 → 整组(逐字节同三参数 <see cref="OnlineTownLog.LookLines(OnlineLookReport, IEnumerable{AvatarSkip}, IEnumerable{AvatarCloneLook})"/>),而且之后不再补写;
/// ④ 什么也没变 → 什么也不写,而且零分配;⑤ 克隆表变回空表 → 不写,之后同样的非空表再出现仍然写;⑥ 重置(进副本、回城重建会话)之后从头写;⑦ 没有对账(离线、没同步过、会话为 null)→ 什么也不写。
/// 期望的行都是手写的整行串;号码、编号、路径全是合成夹具里编的。
/// </summary>
public class OnlineLookLogPollerTests
{
    private const string Look = "DNF_ONLINE stage=town event=look ";
    private const string Why = "DNF_ONLINE stage=town event=lookwhy ";
    private const string Clone = "DNF_ONLINE stage=town event=lookclone ";

    /// <summary>副本里的那种"多问一关":拒绝指定路径(小写)的时装;城镇的会话没有它。用来造"容器读得出来、只是被规则拒绝"(不是克隆容器的症状,克隆记录会被清掉)。</summary>
    private sealed class RejectPaths : IAvatarLookRule
    {
        private readonly HashSet<string> _rejected;

        public RejectPaths(params string[] paths)
        {
            _rejected = new HashSet<string>(paths);
        }

        public bool AllowsWeapon(AvatarItem weapon) => true;

        public bool AllowsAvatar(AvatarItem avatar, int part) => !_rejected.Contains(avatar.EquPath.ToLowerInvariant());
    }

    private sealed class Rig : IDisposable
    {
        public Rig(IAvatarLookRule rule = null)
        {
            World = new CloneWorld();
            Rule = rule;
            Progress = World.NewOnlineHero(2);
            Session = NewSession();
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            Hero = new TownHero(World.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        public CloneWorld World { get; }

        private IAvatarLookRule Rule { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        /// <summary>同一个主角进度上再造一个全新的装扮会话(回城重建会话)。</summary>
        public AvatarSession NewSession()
        {
            return Rule == null
                ? AvatarSession.ForJob(World.Assets, Progress, JobLook.For(2), () => World.BareBase)
                : AvatarSession.ForJob(World.Assets, Progress, JobLook.For(2), () => World.BareBase, Rule);
        }

        /// <summary>服务端同步:时装槽(0 到 9)这几条,然后会话对账。</summary>
        public void Apply(params OnlineItemSlotEntry[] avatars)
        {
            Progress.ApplyOnlineItems(LookWorld.Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));
            Session.Sync(Hero);
        }

        public void Dispose()
        {
            World.Dispose();
        }
    }

    // ------------------------------------------------------------------ ① 第一次

    [Fact]
    public void WhenTheFirstReportAppearsTheWholeGroupIsWrittenWithTheCurrentCloneLines()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        Assert.Empty(poller.Poll(rig.Session));                                            // 还没有对账:什么也不写

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));                               // 上衣容器,没有号

        IReadOnlyList<string> lines = poller.Poll(rig.Session);

        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=1 shown=0 skipped=1",
                Why + "part=3 reason=novariation varjobs=none",
                Clone + "part=3 clear=zero",
            },
            lines);
        Assert.Empty(poller.Poll(rig.Session));                                            // 写过了,再问不写
    }

    [Fact]
    public void WithoutCloneContainersTheFirstGroupIsTheOldLookLineAlone()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat));
        Assert.Equal(new[] { Look + "job=2 weapon=none avatars=1 shown=1 skipped=0" }, poller.Poll(rig.Session));

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat), rig.World.Slot(WardrobeFixture.CoatOne));
        Assert.Equal(new[] { Look + "job=2 weapon=none avatars=2 shown=2 skipped=0" }, poller.Poll(rig.Session));   // 对账变了:照旧只写 look
        Assert.Empty(poller.Poll(rig.Session));
    }

    // ------------------------------------------------------------------ ② 种子阶段之后详细视图到了

    [Fact]
    public void WhenOnlyTheCloneTableChangesOnlyTheCloneLinesAreAppendedAndTheLookAndLookwhyAreNotRepeated()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));                               // 种子阶段:容器,没有号
        Assert.Equal(3, poller.Poll(rig.Session).Count);
        OnlineLookReport? seedReport = rig.Session.LookReport;

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));       // 详细视图到了:号码有了,目录里没有

        Assert.Equal(seedReport, rig.Session.LookReport);                                  // 对账一个字都没变
        IReadOnlyList<string> lines = poller.Poll(rig.Session);
        Assert.Equal(new[] { Clone + "part=3 clear=absent" }, lines);
        Assert.Empty(poller.Poll(rig.Session));
        Assert.Empty(poller.Poll(rig.Session));
    }

    [Fact]
    public void TheAppendedCloneLinesAreTheWholeCurrentTableOnePerPartIncludingPartsThatDidNotChange()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(CloneWorld.ContainerShoes));
        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=2 shown=0 skipped=2",
                Why + "part=3 reason=novariation varjobs=none",
                Why + "part=5 reason=novariation varjobs=none",
                Clone + "part=3 clear=absent",
                Clone + "part=5 clear=zero",
            },
            poller.Poll(rig.Session));

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(CloneWorld.ContainerShoes, (uint)LookWorld.PotionCode));   // 只有部位 5 变了

        Assert.Equal(
            new[]
            {
                Clone + "part=3 clear=absent",                                             // 没变的部位 3 也再写一遍:整张当前表
                Clone + "part=5 clear=notequip",
            },
            poller.Poll(rig.Session));
    }

    [Fact]
    public void SeveralChangesBetweenTwoPollsAreWrittenOnceAsTheLatestTable()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        Assert.Equal(3, poller.Poll(rig.Session).Count);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));                  // zero → absent
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, (uint)LookWorld.PotionCode));              // absent → notequip
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.Shoes)));  // notequip → part

        Assert.Equal(new[] { Clone + "part=3 clear=part" }, poller.Poll(rig.Session));                // 中间几步不补写,只写最后这张表
        Assert.Empty(poller.Poll(rig.Session));
    }

    // ------------------------------------------------------------------ ③ 对账与克隆表一起变

    [Fact]
    public void WhenTheReportAndTheCloneTableBothChangeTheWholeGroupIsWrittenOnceAndNothingIsAppendedAfterwards()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Equal(3, poller.Poll(rig.Session).Count);

        // 上衣容器改指向穿得出来的上衣(画上了),再加一个读不出的鞋容器:对账变了(下发 2 件、画上 1 件),克隆表也变了(部位 3 变成 used,多了部位 5)
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, rig.World.Points(WardrobeFixture.CoatOne)), rig.World.Slot(CloneWorld.ContainerShoes, CloneWorld.UnknownCode));

        IReadOnlyList<string> lines = poller.Poll(rig.Session);

        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=2 shown=1 skipped=1",
                Why + "part=5 reason=novariation varjobs=none",
                Clone + "part=3 clear=used",
                Clone + "part=5 clear=absent",
            },
            lines);
        Assert.Equal(OnlineTownLog.LookLines(rig.Session.LookReport.Value, rig.Session.LookWhy, rig.Session.LookClone), lines);   // 与三参数的老写法逐字节相同
        Assert.Empty(poller.Poll(rig.Session));                                            // 整组里已经带了当前的克隆表:不会再补写一遍
    }

    [Fact]
    public void AChangeOfTheReportAloneWritesTheWholeGroupAgainCloneLinesIncludedLikeBefore()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Equal(3, poller.Poll(rig.Session).Count);
        int version = rig.Session.LookCloneVersion;

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(WardrobeFixture.Hat));   // 多一件自己画得出来的帽子:对账变了,克隆表没变

        Assert.Equal(version, rig.Session.LookCloneVersion);
        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=2 shown=1 skipped=1",
                Why + "part=3 reason=novariation varjobs=none",
                Clone + "part=3 clear=absent",
            },
            poller.Poll(rig.Session));
        Assert.Empty(poller.Poll(rig.Session));
    }

    // ------------------------------------------------------------------ ④ 什么也没变

    [Fact]
    public void WhenNothingChangedNothingIsWrittenHoweverOftenItIsAskedOrTheSameDataIsApplied()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(WardrobeFixture.Hat));
        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=2 shown=1 skipped=1",
                Why + "part=3 reason=novariation varjobs=none",                            // 帽子自己画得出来:只有上衣容器有原因与克隆行
                Clone + "part=3 clear=absent",
            },
            poller.Poll(rig.Session));

        for (int i = 0; i < 3; i++)
        {
            Assert.Empty(poller.Poll(rig.Session));
            rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(WardrobeFixture.Hat));    // 同一份数据再应用:清单没变
            Assert.Empty(poller.Poll(rig.Session));
            rig.Session.Sync(rig.Hero);
            Assert.Empty(poller.Poll(rig.Session));
        }
    }

    [Fact]
    public void ChangingTheClearNumberToAnotherOneWithTheSameResultWritesNothing()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Equal(3, poller.Poll(rig.Session).Count);

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode + 1));              // 号码变了、清单重对账了,可记录的内容(absent)没变

        Assert.Empty(poller.Poll(rig.Session));
    }

    /// <summary>
    /// 当前线程连调 <paramref name="calls"/> 次 <paramref name="action"/> 分配的字节数:先预热(即时编译与静态初始化的分配不计入),再量若干轮,取最少的一轮
    /// (同 <c>JobCombatLookCombatTests.BestAllocated</c> 的做法)。真有"每次调用都分配"时每一轮都会分配;运行时偶发的一次性分配(机器忙、整套测试并行时才会
    /// 落进某一轮,实测一次 328 字节)不会被算进来。<paramref name="total"/> 是所有调用返回值之和(调用方断言它是 0,证明量的确实是"没有要写的"那条路)。
    /// </summary>
    private static long BestAllocated(Func<int> action, int calls, out int total)
    {
        int sum = 0;
        for (int i = 0; i < 200; i++)                                                      // 预热(即时编译)
        {
            sum += action();
        }

        long best = long.MaxValue;
        for (int round = 0; round < 8; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < calls; i++)
            {
                sum += action();
            }
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        total = sum;
        return best;
    }

    /// <summary>宿主每帧都问一次:没有要写的时候不能分配内存(返回同一个空表、不去读每次调用都新建一张表的 LookWhy 与 LookClone)。</summary>
    [Fact]
    public void PollingWithNothingToWriteAllocatesNothing()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode), rig.World.Slot(CloneWorld.ContainerShoes));
        Assert.Equal(5, poller.Poll(rig.Session).Count);

        long allocated = BestAllocated(() => poller.Poll(rig.Session).Count, 3000, out int total);

        Assert.Equal(0, total);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void PollingAnUnsyncedSessionAllocatesNothingEither()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();

        long allocated = BestAllocated(() => poller.Poll(rig.Session).Count + poller.Poll(null).Count, 3000, out int total);

        Assert.Equal(0, total);
        Assert.Equal(0L, allocated);
    }

    // ------------------------------------------------------------------ ⑤ 克隆表变回空表

    [Fact]
    public void WhenTheCloneTableBecomesEmptyNothingIsWrittenAndTheSameTableLaterIsWrittenAgain()
    {
        // 帽子容器读不出(克隆记录);同一个部位换成"读得出来、只是被规则拒绝"的帽子:对账没变(下发 1 件、画上 0 件),克隆记录被清掉
        var rule = new RejectPaths(WardrobeFixture.Hat.FullPath.ToLowerInvariant());
        using var rig = new Rig(rule);
        var poller = new OnlineLookLogPoller();

        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat));
        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=1 shown=0 skipped=1",
                Why + "part=0 reason=novariation varjobs=none",
                Clone + "part=0 clear=zero",
            },
            poller.Poll(rig.Session));
        OnlineLookReport? report = rig.Session.LookReport;
        int version = rig.Session.LookCloneVersion;

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat));                                    // 容器换成读得出来、被规则拒绝的帽子
        Assert.Equal(report, rig.Session.LookReport);
        Assert.Empty(rig.Session.LookClone);
        Assert.Equal(version + 1, rig.Session.LookCloneVersion);                           // 表确实变了(变空)
        Assert.Empty(poller.Poll(rig.Session));                                            // 变空那一次什么也不写(已知局限)
        Assert.Empty(poller.Poll(rig.Session));

        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat));                                // 同样的非空表再出现
        Assert.Equal(report, rig.Session.LookReport);
        Assert.Equal(new[] { Clone + "part=0 clear=zero" }, poller.Poll(rig.Session));    // 仍然写(之前变空时记下的已写过的计数没有挡住它)
        Assert.Empty(poller.Poll(rig.Session));
    }

    /// <summary>变空那一次读过表、记下已处理的计数之后,宿主还会每帧继续问:后面每一帧都不能再去读(分配)那张表。</summary>
    [Fact]
    public void PollingAfterTheCloneTableBecameEmptyAllocatesNothingEither()
    {
        var rule = new RejectPaths(WardrobeFixture.Hat.FullPath.ToLowerInvariant());
        using var rig = new Rig(rule);
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerHat));
        Assert.Equal(3, poller.Poll(rig.Session).Count);

        rig.Apply(rig.World.Slot(WardrobeFixture.Hat));                                    // 表变回空
        Assert.Empty(rig.Session.LookClone);
        Assert.Empty(poller.Poll(rig.Session));                                            // 变空那一次:读一次表,什么也不写

        long allocated = BestAllocated(() => poller.Poll(rig.Session).Count, 3000, out int total);

        Assert.Equal(0, total);
        Assert.Equal(0L, allocated);
    }

    // ------------------------------------------------------------------ ⑥ 重置之后从头写

    [Fact]
    public void AfterAResetTheWholeGroupIsWrittenFromScratchEvenForTheSameSessionAndTheSameData()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        Assert.Equal(3, poller.Poll(rig.Session).Count);
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        Assert.Single(poller.Poll(rig.Session));
        Assert.Empty(poller.Poll(rig.Session));

        poller.Reset();

        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=1 shown=0 skipped=1",
                Why + "part=3 reason=novariation varjobs=none",
                Clone + "part=3 clear=absent",                                             // 现在的表,不是第一次写的那张
            },
            poller.Poll(rig.Session));
        Assert.Empty(poller.Poll(rig.Session));
    }

    [Fact]
    public void AfterAResetARebuiltSessionWritesItsWholeGroupEvenWhenItsCounterIsLowerThanTheOneLogged()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, CloneWorld.UnknownCode));
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat, (uint)LookWorld.PotionCode));
        Assert.Equal(3, poller.Poll(rig.Session).Count);                                   // 旧会话的计数已经是 3
        Assert.Equal(3, rig.Session.LookCloneVersion);

        poller.Reset();
        AvatarSession rebuilt = rig.NewSession();                                          // 回城重建:全新的会话,计数从 0 开始
        Assert.Empty(poller.Poll(rebuilt));                                                // 还没同步过:没有对账,不写
        rebuilt.Sync(rig.Hero);
        Assert.Equal(1, rebuilt.LookCloneVersion);

        Assert.Equal(
            new[]
            {
                Look + "job=2 weapon=none avatars=1 shown=0 skipped=1",
                Why + "part=3 reason=novariation varjobs=none",
                Clone + "part=3 clear=notequip",
            },
            poller.Poll(rebuilt));
        Assert.Empty(poller.Poll(rebuilt));
    }

    [Fact]
    public void AResetBeforeAnythingWasWrittenChangesNothing()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        poller.Reset();
        Assert.Empty(poller.Poll(rig.Session));

        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        poller.Reset();
        Assert.Equal(3, poller.Poll(rig.Session).Count);
        Assert.Empty(poller.Poll(rig.Session));
    }

    // ------------------------------------------------------------------ ⑦ 没有对账

    [Fact]
    public void WithoutAReportNothingIsWrittenForANullSessionAnUnsyncedOneOrAnOfflineOne()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();

        Assert.Empty(poller.Poll(null));
        Assert.Empty(poller.Poll(rig.Session));                                            // 联网主角,还没同步过

        // 离线主角:Sync 之后也没有对账
        HeroProgress offline = ExpTests.Progress(level: 5);
        var offlineSession = new AvatarSession(rig.World.Assets, offline, () => rig.World.Base);
        offlineSession.Sync(rig.Hero);
        Assert.Null(offlineSession.LookReport);
        Assert.Empty(poller.Poll(offlineSession));

        // 这些都没有碰状态:之后第一次有对账照样写整组
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        Assert.Equal(3, poller.Poll(rig.Session).Count);
    }

    [Fact]
    public void ANullSessionDoesNotDisturbWhatWasAlreadyWritten()
    {
        using var rig = new Rig();
        var poller = new OnlineLookLogPoller();
        rig.Apply(rig.World.Slot(CloneWorld.ContainerCoat));
        Assert.Equal(3, poller.Poll(rig.Session).Count);

        Assert.Empty(poller.Poll(null));

        Assert.Empty(poller.Poll(rig.Session));                                            // 没有因为中间问过一次 null 而重写
    }
}
