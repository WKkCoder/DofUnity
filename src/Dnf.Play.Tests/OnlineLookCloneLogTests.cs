using System.Text.RegularExpressions;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// "克隆时装"的日志行(S-7:<c>DNF_ONLINE stage=town|dungeon event=lookclone part=… clear=…</c>,<see cref="OnlineTownLog.LookClone(AvatarCloneLook)"/>、
/// <see cref="OnlineTownLog.LookCloneLines(IEnumerable{AvatarCloneLook})"/>、<see cref="OnlineTownLog.DungeonLookCloneLines(IEnumerable{AvatarCloneLook})"/>、
/// <see cref="OnlineTownLog.LookLines(OnlineLookReport, IEnumerable{AvatarSkip}, IEnumerable{AvatarCloneLook})"/>):
/// 每个词的整行黄金串(手写)、没有容器没画出来的部位就一行都不多写、既有的 <c>event=look</c> 与 <c>lookwhy</c> 行逐字不变且排在前面、
/// 会话的真实数据走一遍(手算的整组行),以及"日志里只有枚举词与整数、没有清除装扮号与物品编号"的白名单与敏感特征核对。
/// </summary>
public sealed class OnlineLookCloneLogTests
{
    private const string Town = "DNF_ONLINE stage=town event=lookclone ";
    private const string Dungeon = "DNF_ONLINE stage=dungeon event=lookclone ";

    // 一行 lookclone 的白名单:部位只能是 0 到 9;词只能是六个之一(S-9:原来的 unknown 拆成 absent 与 notequip;unknown 只留给"不认识的状态取值"的防御分支,
    // 所以不在白名单里——已定义的状态绝不能落进防御分支);只有 skipped 带 why=<原因词>;全是枚举词与整数
    private static readonly Regex Allowed = new Regex(
        @"^DNF_ONLINE stage=(?:town|dungeon) event=lookclone part=[0-9] clear=(?:zero|absent|notequip|part|used"
        + @"|skipped why=(?:none|read|part|novariation|nolayers|image|skinimage|rule|wear))$",
        RegexOptions.CultureInvariant);

    private static AvatarCloneLook Look(int part, AvatarCloneState state, bool used = false, AvatarSkipReason donorReason = AvatarSkipReason.None) =>
        new AvatarCloneLook(part, state, used, donorReason);

    public static IEnumerable<object[]> Goldens()
    {
        yield return new object[] { Look(0, AvatarCloneState.NotCloned), "part=0 clear=zero" };
        yield return new object[] { Look(9, AvatarCloneState.NotCloned), "part=9 clear=zero" };
        yield return new object[] { Look(7, AvatarCloneState.Absent), "part=7 clear=absent" };
        yield return new object[] { Look(0, AvatarCloneState.Absent), "part=0 clear=absent" };
        yield return new object[] { Look(5, AvatarCloneState.NotEquipment), "part=5 clear=notequip" };
        yield return new object[] { Look(9, AvatarCloneState.NotEquipment), "part=9 clear=notequip" };
        yield return new object[] { Look(3, AvatarCloneState.WrongPart), "part=3 clear=part" };
        yield return new object[] { Look(3, AvatarCloneState.Resolved, used: true), "part=3 clear=used" };
        yield return new object[] { Look(8, AvatarCloneState.Resolved, used: true), "part=8 clear=used" };
        yield return new object[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.ReadFailed), "part=3 clear=skipped why=read" };
        yield return new object[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.WrongPart), "part=3 clear=skipped why=part" };
        yield return new object[] { Look(0, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.NoVariation), "part=0 clear=skipped why=novariation" };
        yield return new object[] { Look(7, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.NoLayers), "part=7 clear=skipped why=nolayers" };
        yield return new object[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingImage), "part=3 clear=skipped why=image" };
        yield return new object[] { Look(8, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.MissingSkinImage), "part=8 clear=skipped why=skinimage" };
        yield return new object[] { Look(3, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected), "part=3 clear=skipped why=rule" };
        yield return new object[] { Look(8, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.WearRefused), "part=8 clear=skipped why=wear" };
        yield return new object[] { Look(4, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.None), "part=4 clear=skipped why=none" };
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryWordHasItsExactTownLine(AvatarCloneLook clone, string tail)
    {
        Assert.Equal(Town + tail, OnlineTownLog.LookClone(clone));
        Assert.Matches(Allowed, Town + tail);
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryWordHasTheSameLineInTheDungeonWithOnlyTheStageChanged(AvatarCloneLook clone, string tail)
    {
        Assert.Equal(new[] { Dungeon + tail }, OnlineTownLog.DungeonLookCloneLines(new[] { clone }));
        Assert.Matches(Allowed, Dungeon + tail);
    }

    [Fact]
    public void AnUndefinedStateIsWrittenAsUnknownAndNeverAsAnythingElse()
    {
        Assert.Equal(Town + "part=2 clear=unknown", OnlineTownLog.LookClone(Look(2, (AvatarCloneState)99)));
        Assert.Equal(Town + "part=2 clear=unknown", OnlineTownLog.LookClone(Look(2, (AvatarCloneState)(-1), used: true)));
        Assert.Equal(Town + "part=2 clear=unknown", OnlineTownLog.LookClone(Look(2, (AvatarCloneState)5)));           // 紧跟在最大的已定义值(4)后面的那个数也是未定义
    }

    [Fact]
    public void EveryDefinedStateHasItsOwnWordAndNoneOfThemFallsIntoTheUnknownBranch()
    {
        // S-9:枚举里已经没有 Unknown;每个已定义的状态都有自己的词,互不相同,也没有一个落进"不认识"的防御词
        var words = new Dictionary<AvatarCloneState, string>();
        foreach (AvatarCloneState state in Enum.GetValues(typeof(AvatarCloneState)))
        {
            string line = OnlineTownLog.LookClone(Look(1, state));
            Assert.DoesNotContain("clear=unknown", line);
            words[state] = line;
        }

        Assert.Equal(5, words.Count);
        Assert.Equal(5, words.Values.Distinct().Count());
        Assert.False(Enum.IsDefined(typeof(AvatarCloneState), "Unknown"));                    // 成员已删,不是改了个名字
        Assert.Equal(new[] { "NotCloned", "Absent", "WrongPart", "Resolved", "NotEquipment" }, Enum.GetNames(typeof(AvatarCloneState)));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Enum.GetValues(typeof(AvatarCloneState)).Cast<AvatarCloneState>().Select(s => (int)s).ToArray());
    }

    // ------------------------------------------------------------------ 成组写出

    [Fact]
    public void TheLinesFollowTheGivenOrder()
    {
        var clones = new[]
        {
            Look(7, AvatarCloneState.Absent),
            Look(0, AvatarCloneState.Resolved, used: true),
            Look(4, AvatarCloneState.Resolved, used: false, donorReason: AvatarSkipReason.RuleRejected),
        };

        Assert.Equal(
            new[]
            {
                Town + "part=7 clear=absent",
                Town + "part=0 clear=used",
                Town + "part=4 clear=skipped why=rule",
            },
            OnlineTownLog.LookCloneLines(clones));
        Assert.Equal(
            new[]
            {
                Dungeon + "part=7 clear=absent",
                Dungeon + "part=0 clear=used",
                Dungeon + "part=4 clear=skipped why=rule",
            },
            OnlineTownLog.DungeonLookCloneLines(clones));
    }

    [Fact]
    public void NothingToReportMeansNoLinesAtAll()
    {
        Assert.Empty(OnlineTownLog.LookCloneLines(null));
        Assert.Empty(OnlineTownLog.LookCloneLines(Array.Empty<AvatarCloneLook>()));
        Assert.Empty(OnlineTownLog.DungeonLookCloneLines(null));
        Assert.Empty(OnlineTownLog.DungeonLookCloneLines(Array.Empty<AvatarCloneLook>()));
    }

    [Fact]
    public void AllTenPartsGiveTenLinesAndNoMore()
    {
        var clones = new List<AvatarCloneLook>();
        for (int part = 0; part < 10; part++)
        {
            clones.Add(Look(part, AvatarCloneState.NotCloned));
        }

        IReadOnlyList<string> lines = OnlineTownLog.LookCloneLines(clones);

        Assert.Equal(10, lines.Count);
        Assert.Equal(Town + "part=0 clear=zero", lines[0]);
        Assert.Equal(Town + "part=9 clear=zero", lines[9]);
        Assert.All(lines, line => Assert.Matches(Allowed, line));
    }

    // ------------------------------------------------------------------ 既有的 event=look 与 lookwhy 行

    [Fact]
    public void TheLookAndLookwhyLinesComeFirstAndAreByteIdenticalToTheOldOnesWhateverFollows()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Shown, 10, 1);             // 真服那一行:枪手,武器画出来了,下发 10 件时装只画出 1 件
        var why = new[] { new AvatarSkip(0, AvatarSkipReason.NoVariation), new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) };
        var clones = new[] { Look(0, AvatarCloneState.NotCloned), Look(3, AvatarCloneState.Absent) };

        IReadOnlyList<string> lines = OnlineTownLog.LookLines(report, why, clones);

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=look job=2 weapon=shown avatars=10 shown=1 skipped=9",
                "DNF_ONLINE stage=town event=lookwhy part=0 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=3 reason=image layers=1 missing=1",
                Town + "part=0 clear=zero",
                Town + "part=3 clear=absent",
            },
            lines);
        Assert.Equal(OnlineTownLog.LookLines(report, why), lines.Take(3));              // 两个参数的老写法 = 新写法的前三行
        Assert.Equal(OnlineTownLog.Look(report), lines[0]);
    }

    [Fact]
    public void WithoutCloneItemsTheThreeArgumentFormIsByteIdenticalToTheTwoArgumentOne()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Shown, 2, 2);
        var why = new[] { new AvatarSkip(7, AvatarSkipReason.NoLayers) };

        Assert.Equal(OnlineTownLog.LookLines(report, why), OnlineTownLog.LookLines(report, why, null));
        Assert.Equal(OnlineTownLog.LookLines(report, why), OnlineTownLog.LookLines(report, why, Array.Empty<AvatarCloneLook>()));
        Assert.Equal(
            new[] { "DNF_ONLINE stage=town event=look job=2 weapon=shown avatars=2 shown=2 skipped=0" },
            OnlineTownLog.LookLines(report, null, null));
    }

    // ------------------------------------------------------------------ 会话的真实数据走一遍

    private sealed class Scenario : IDisposable
    {
        public Scenario()
        {
            World = new CloneWorld();
            Progress = World.NewOnlineHero(2);
            Session = AvatarSession.ForJob(World.Assets, Progress, JobLook.For(2), () => World.BareBase);
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            Hero = new TownHero(World.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        public CloneWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        public void Apply(params OnlineItemSlotEntry[] avatars)
        {
            Progress.ApplyOnlineItems(LookWorld.Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));
            Session.Sync(Hero);
        }

        public IReadOnlyList<string> Lines() => OnlineTownLog.LookLines(Session.LookReport.Value, Session.LookWhy, Session.LookClone);

        public void Dispose()
        {
            World.Dispose();
        }
    }

    private static void ApplyEveryKind(Scenario s)
    {
        s.Apply(
            s.World.Slot(CloneWorld.ContainerHat, s.World.Points(WardrobeFixture.HatOtherJob)),     // 部位 0:被指向的帽子读不出(没变体)
            s.World.Slot(CloneWorld.ContainerCoat, s.World.Points(WardrobeFixture.CoatOne)),        // 部位 3:改画上衣一
            s.World.Slot(CloneWorld.ContainerPants, uint.MaxValue),                                  // 部位 4:全 1
            s.World.Slot(CloneWorld.ContainerShoes, CloneWorld.UnknownCode),                         // 部位 5:目录里没有
            s.World.Slot(CloneWorld.ContainerBelt, s.World.Points(WardrobeFixture.Shoes)));         // 部位 7:指向的是鞋(部位 5)
    }

    [Fact]
    public void ARealSessionWithEveryWordWritesTheHandComputedLines()
    {
        using var s = new Scenario();
        ApplyEveryKind(s);

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=look job=2 weapon=none avatars=5 shown=1 skipped=4",
                "DNF_ONLINE stage=town event=lookwhy part=0 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=4 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=5 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=7 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookclone part=0 clear=skipped why=novariation",
                "DNF_ONLINE stage=town event=lookclone part=3 clear=used",
                "DNF_ONLINE stage=town event=lookclone part=4 clear=zero",
                "DNF_ONLINE stage=town event=lookclone part=5 clear=absent",
                "DNF_ONLINE stage=town event=lookclone part=7 clear=part",
            },
            s.Lines());
    }

    /// <summary>S-9:号码在目录里查到了、但是一瓶药水(不是装备)写 <c>notequip</c>;目录里没有的(包括大于 int 最大值的)写 <c>absent</c>;两个词不混。</summary>
    [Fact]
    public void ARealSessionWritesNotequipForAStackableAndAbsentForANumberTheCatalogLacks()
    {
        using var s = new Scenario();
        s.Apply(
            s.World.Slot(CloneWorld.ContainerPants, (uint)int.MaxValue + 1u),                      // 部位 4:比 int 最大值还大,不去查,算没有
            s.World.Slot(CloneWorld.ContainerShoes, (uint)LookWorld.PotionCode),                   // 部位 5:目录里有,是一瓶药水
            s.World.Slot(CloneWorld.ContainerBelt, CloneWorld.UnknownCode));                       // 部位 7:目录里没有

        IReadOnlyList<string> lines = OnlineTownLog.LookCloneLines(s.Session.LookClone);

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=lookclone part=4 clear=absent",
                "DNF_ONLINE stage=town event=lookclone part=5 clear=notequip",
                "DNF_ONLINE stage=town event=lookclone part=7 clear=absent",
            },
            lines);
        foreach (string line in lines)
        {
            Assert.Matches(Allowed, line);
            Assert.DoesNotContain(LookWorld.PotionCode.ToString(), line);                          // 号码本身一个数字都不写
            Assert.DoesNotContain(CloneWorld.UnknownCode.ToString(), line);
            Assert.DoesNotContain(((uint)int.MaxValue + 1u).ToString(), line);
        }
    }

    [Fact]
    public void ARealSessionWhereEveryFashionIsDrawableWritesNoCloneLines()
    {
        using var s = new Scenario();
        s.Apply(s.World.Slot(WardrobeFixture.Hat), s.World.Slot(WardrobeFixture.CoatOne, s.World.Points(WardrobeFixture.CoatTwo)));

        Assert.Empty(OnlineTownLog.LookCloneLines(s.Session.LookClone));
        Assert.Equal(
            new[] { "DNF_ONLINE stage=town event=look job=2 weapon=none avatars=2 shown=2 skipped=0" },
            s.Lines());
    }

    // ------------------------------------------------------------------ 敏感信息与白名单

    [Fact]
    public void TheLinesOfARealSessionCarryNoClearNumberItemCodePathLayerNameOrRoleName()
    {
        using var s = new Scenario();
        ApplyEveryKind(s);

        string[] lines = s.Lines().Where(l => l.Contains(" event=lookclone ")).ToArray();
        Assert.Equal(5, lines.Length);

        // 夹具里每件装备的物品编号、脚本路径与文件名、层名、图片路径与文件名,以及这次用到的几个清除装扮号(十进制与十六进制写法)与角色名、几个路径里的词:一个都不能出现在日志里
        var forbidden = new List<string>
        {
            "Hero900", "equipment", ".equ", ".img", "character", "sprite", "wardtest", "9301", "0x",
            CloneWorld.UnknownCode.ToString(), CloneWorld.UnknownCode.ToString("X"), uint.MaxValue.ToString(), uint.MaxValue.ToString("X"), uint.MaxValue.ToString("x"),
        };
        foreach (WardrobeFixture.Equ equ in CloneWorld.All)
        {
            forbidden.Add(s.World.CodeOf(equ).ToString());
            forbidden.Add(s.World.CodeOf(equ).ToString("X"));
            forbidden.Add(equ.Path);
            forbidden.Add(equ.FullPath);
            forbidden.Add(System.IO.Path.GetFileNameWithoutExtension(equ.Path));
            foreach (WardrobeFixture.Layer layer in equ.Layers)
            {
                forbidden.Add(layer.Name);
                forbidden.Add(layer.Art.Path);
                forbidden.Add(System.IO.Path.GetFileName(layer.Art.Path));
            }
        }

        foreach (string line in lines)
        {
            Assert.Matches(Allowed, line);
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, line);
            }
            foreach (string marker in OnlineLookWhyLogTests.FailMarkers)
            {
                Assert.DoesNotContain(marker, line);
            }
        }
    }

    [Fact]
    public void NoWordOrFieldOfAnyLineLooksLikeAFailureToTheLogValidator()
    {
        foreach (AvatarCloneState state in Enum.GetValues(typeof(AvatarCloneState)))
        {
            foreach (AvatarSkipReason reason in Enum.GetValues(typeof(AvatarSkipReason)))
            {
                foreach (bool used in new[] { false, true })
                {
                    foreach (int part in new[] { 0, 9 })
                    {
                        string line = OnlineTownLog.LookClone(Look(part, state, used, reason));
                        Assert.Matches(Allowed, line);
                        foreach (string marker in OnlineLookWhyLogTests.FailMarkers)
                        {
                            Assert.DoesNotContain(marker, line);
                        }
                        Assert.DoesNotContain("fail", line);
                    }
                }
            }
        }
    }
}
