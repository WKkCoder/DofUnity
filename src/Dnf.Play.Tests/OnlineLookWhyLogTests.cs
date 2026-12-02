using System.Text.RegularExpressions;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 外观对账"跳过原因"的日志行(S-4:<c>DNF_ONLINE stage=town event=lookwhy …</c>,<see cref="OnlineTownLog.LookWhy(AvatarSkip)"/>、
/// <see cref="OnlineTownLog.LookWhyLines(IEnumerable{AvatarSkip})"/>、<see cref="OnlineTownLog.LookLines"/>):每个原因的整行黄金串(手写)、没有跳过就不多写一行、
/// 既有的 <c>event=look</c> 行逐字不变且排在最前、会话的真实数据走一遍(手算的六行)、以及"日志里只有枚举词与整数"的白名单与敏感特征核对。
/// 日志行的字段与取值规则见 <see cref="AvatarSkipTests"/>(后半段的黄金串),这里钉整行(含前缀)与成组写出的规则。
/// </summary>
public sealed class OnlineLookWhyLogTests
{
    private const int Weapon = AvatarSkip.WeaponPart;
    private const string TownWhy = "DNF_ONLINE stage=town event=lookwhy ";

    // 一行 lookwhy 的白名单:部位只能是 0 到 9 或 weapon;原因词之后只允许它自己的那种追加字段;全是枚举词与整数
    internal static readonly Regex Allowed = new Regex(
        @"^DNF_ONLINE stage=(?:town|dungeon) event=lookwhy part=(?:[0-9]|weapon) reason=(?:read|rule|wear|skinimage"
        + @"|part actual=-?[0-9]+"
        + @"|novariation varjobs=(?:none|[0-9]+(?:,[0-9]+)*)"
        + @"|(?:image|nolayers) layers=[0-9]+ missing=[0-9]+)$",
        RegexOptions.CultureInvariant);

    // 联网验收脚本的日志校验把这些当失败,新行一个也不能带
    internal static readonly string[] FailMarkers = { " event=fail", " result=fail ", "Exception:", "Exception at" };

    public static IEnumerable<object[]> Goldens()
    {
        yield return new object[] { new AvatarSkip(1, AvatarSkipReason.ReadFailed), TownWhy + "part=1 reason=read" };
        yield return new object[] { new AvatarSkip(2, AvatarSkipReason.WrongPart, 1, 0, 0), TownWhy + "part=2 reason=part actual=0" };
        yield return new object[] { new AvatarSkip(2, AvatarSkipReason.WrongPart, 0, 0, -1), TownWhy + "part=2 reason=part actual=-1" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.WrongPart, 1, 0, 9), TownWhy + "part=weapon reason=part actual=9" };
        yield return new object[] { new AvatarSkip(8, AvatarSkipReason.NoVariation), TownWhy + "part=8 reason=novariation varjobs=none" };
        yield return new object[] { new AvatarSkip(3, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 2 }), TownWhy + "part=3 reason=novariation varjobs=2" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, new[] { 0, 2, 5, 10 }), TownWhy + "part=weapon reason=novariation varjobs=0,2,5,10" };
        yield return new object[] { new AvatarSkip(0, AvatarSkipReason.NoLayers), TownWhy + "part=0 reason=nolayers layers=0 missing=0" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.NoLayers), TownWhy + "part=weapon reason=nolayers layers=0 missing=0" };
        yield return new object[] { new AvatarSkip(3, AvatarSkipReason.MissingImage, 3, 2), TownWhy + "part=3 reason=image layers=3 missing=2" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 1, 1), TownWhy + "part=weapon reason=image layers=1 missing=1" };
        yield return new object[] { new AvatarSkip(8, AvatarSkipReason.MissingSkinImage, 0), TownWhy + "part=8 reason=skinimage" };
        yield return new object[] { new AvatarSkip(5, AvatarSkipReason.RuleRejected, 2), TownWhy + "part=5 reason=rule" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.RuleRejected, 1), TownWhy + "part=weapon reason=rule" };
        yield return new object[] { new AvatarSkip(6, AvatarSkipReason.WearRefused, 2), TownWhy + "part=6 reason=wear" };
        yield return new object[] { new AvatarSkip(Weapon, AvatarSkipReason.WearRefused), TownWhy + "part=weapon reason=wear" };
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryReasonHasItsExactTownLine(AvatarSkip skip, string line)
    {
        Assert.Equal(line, OnlineTownLog.LookWhy(skip));
        Assert.Matches(Allowed, line);
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryReasonHasTheSameLineInTheDungeonWithOnlyTheStageChanged(AvatarSkip skip, string townLine)
    {
        string expected = "DNF_ONLINE stage=dungeon event=lookwhy " + townLine.Substring(TownWhy.Length);

        Assert.Equal(new[] { expected }, OnlineTownLog.DungeonLookWhyLines(new[] { skip }));
        Assert.Matches(Allowed, expected);
    }

    [Fact]
    public void TheDungeonLinesFollowTheGivenOrderLeaveOutWhatWasNotSkippedAndAcceptNull()
    {
        var why = new[]
        {
            new AvatarSkip(Weapon, AvatarSkipReason.RuleRejected, 2),
            default,
            new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1),
        };

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=dungeon event=lookwhy part=weapon reason=rule",
                "DNF_ONLINE stage=dungeon event=lookwhy part=3 reason=image layers=1 missing=1",
            },
            OnlineTownLog.DungeonLookWhyLines(why));
        Assert.Empty(OnlineTownLog.DungeonLookWhyLines(null));
        Assert.Empty(OnlineTownLog.DungeonLookWhyLines(Array.Empty<AvatarSkip>()));
    }

    // ------------------------------------------------------------------ 成组写出

    [Fact]
    public void TheLinesFollowTheGivenOrderAndLeaveOutWhatWasNotSkipped()
    {
        var why = new[]
        {
            new AvatarSkip(7, AvatarSkipReason.NoLayers),
            default,                                                                     // 没跳过的不写
            new AvatarSkip(0, AvatarSkipReason.WearRefused),
            new AvatarSkip(Weapon, AvatarSkipReason.MissingImage, 2, 2),
        };

        Assert.Equal(
            new[]
            {
                TownWhy + "part=7 reason=nolayers layers=0 missing=0",
                TownWhy + "part=0 reason=wear",
                TownWhy + "part=weapon reason=image layers=2 missing=2",
            },
            OnlineTownLog.LookWhyLines(why));
    }

    [Fact]
    public void NothingSkippedMeansNoLinesAtAll()
    {
        Assert.Empty(OnlineTownLog.LookWhyLines(null));
        Assert.Empty(OnlineTownLog.LookWhyLines(Array.Empty<AvatarSkip>()));
        Assert.Empty(OnlineTownLog.LookWhyLines(new[] { default(AvatarSkip), new AvatarSkip(4, AvatarSkipReason.None, 2, 1) }));
    }

    [Fact]
    public void AllTenPartsAndTheWeaponGiveElevenLinesAndNoMore()
    {
        var why = new List<AvatarSkip>();
        for (int part = 0; part < 10; part++)
        {
            why.Add(new AvatarSkip(part, AvatarSkipReason.MissingImage, 2, 1));
        }
        why.Add(new AvatarSkip(Weapon, AvatarSkipReason.NoLayers));

        IReadOnlyList<string> lines = OnlineTownLog.LookWhyLines(why);

        Assert.Equal(11, lines.Count);
        Assert.Equal(TownWhy + "part=0 reason=image layers=2 missing=1", lines[0]);
        Assert.Equal(TownWhy + "part=9 reason=image layers=2 missing=1", lines[9]);
        Assert.Equal(TownWhy + "part=weapon reason=nolayers layers=0 missing=0", lines[10]);
        Assert.All(lines, line => Assert.Matches(Allowed, line));
    }

    // ------------------------------------------------------------------ 既有的 event=look 行

    [Fact]
    public void TheLookLineComesFirstAndIsByteIdenticalToTheOldOneWhateverFollows()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Shown, 10, 1);             // 真服那一行:枪手,武器画出来了,下发 10 件时装只画出 1 件

        IReadOnlyList<string> lines = OnlineTownLog.LookLines(report, new[] { new AvatarSkip(0, AvatarSkipReason.NoVariation), new AvatarSkip(3, AvatarSkipReason.MissingImage, 1, 1) });

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=look job=2 weapon=shown avatars=10 shown=1 skipped=9",
                TownWhy + "part=0 reason=novariation varjobs=none",
                TownWhy + "part=3 reason=image layers=1 missing=1",
            },
            lines);
        Assert.Equal(OnlineTownLog.Look(report), lines[0]);
    }

    [Fact]
    public void WithoutAnySkipOnlyTheLookLineIsWritten()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Shown, 2, 2);
        string[] expected = { "DNF_ONLINE stage=town event=look job=2 weapon=shown avatars=2 shown=2 skipped=0" };

        Assert.Equal(expected, OnlineTownLog.LookLines(report, Array.Empty<AvatarSkip>()));
        Assert.Equal(expected, OnlineTownLog.LookLines(report, null));
        Assert.Equal(expected, OnlineTownLog.LookLines(report, new[] { default(AvatarSkip) }));
    }

    // ------------------------------------------------------------------ 会话的真实数据走一遍

    private sealed class Scenario : IDisposable
    {
        public Scenario()
        {
            World = new LookWorld();
            Progress = World.NewOnlineHero(2);
            Session = AvatarSession.ForJob(World.Assets, Progress, JobLook.For(2), () => World.BareBase);
            AniFile ani = AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), Array.Empty<TestData.AniFrameSpec>()));
            Hero = new TownHero(World.Base, ani, "rest.ani", ani, "move.ani", new List<WorldRect>(), 0, 0, false);
        }

        public LookWorld World { get; }

        public HeroProgress Progress { get; }

        public AvatarSession Session { get; }

        public TownHero Hero { get; }

        public void Apply(WardrobeFixture.Equ weapon, params WardrobeFixture.Equ[] avatars)
        {
            var worn = new List<OnlineItemSlotEntry>();
            if (weapon != null)
            {
                worn.Add(World.Slot(weapon));
            }
            Progress.ApplyOnlineItems(LookWorld.Sync(worn, avatars.Select(a => World.Slot(a)).ToList()));
            Session.Sync(Hero);
        }

        public void Dispose()
        {
            World.Dispose();
        }
    }

    [Fact]
    public void ARealSessionWithEveryKindOfSkipWritesTheHandComputedLines()
    {
        using var s = new Scenario();
        s.Apply(
            LookFixture.WeaponNoImage,
            WardrobeFixture.HatOtherJob, WardrobeFixture.Face, WardrobeFixture.CoatNoImage, WardrobeFixture.BeltNoLayer, WardrobeFixture.SkinNoImage, WardrobeFixture.Aurora);

        IReadOnlyList<string> lines = OnlineTownLog.LookLines(s.Session.LookReport.Value, s.Session.LookWhy);

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=look job=2 weapon=skipped avatars=6 shown=1 skipped=5",
                "DNF_ONLINE stage=town event=lookwhy part=0 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=3 reason=image layers=1 missing=1",
                "DNF_ONLINE stage=town event=lookwhy part=7 reason=nolayers layers=0 missing=0",
                "DNF_ONLINE stage=town event=lookwhy part=8 reason=skinimage",
                "DNF_ONLINE stage=town event=lookwhy part=9 reason=novariation varjobs=none",
                "DNF_ONLINE stage=town event=lookwhy part=weapon reason=image layers=1 missing=1",
            },
            lines);
    }

    [Fact]
    public void ARealSessionWithNothingSkippedWritesOnlyTheLookLine()
    {
        using var s = new Scenario();
        s.Apply(WardrobeFixture.WeaponOther, WardrobeFixture.Hat, WardrobeFixture.CoatOne);

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town event=look job=2 weapon=shown avatars=2 shown=2 skipped=0" },
            OnlineTownLog.LookLines(s.Session.LookReport.Value, s.Session.LookWhy));
    }

    // ------------------------------------------------------------------ 敏感信息与白名单

    [Fact]
    public void TheLinesOfARealSessionCarryNoItemCodePathLayerNameOrRoleName()
    {
        using var s = new Scenario();
        s.Apply(
            LookFixture.WeaponHalfImage,
            WardrobeFixture.HatOtherJob, WardrobeFixture.Face, WardrobeFixture.CoatHalfImage, WardrobeFixture.BeltNoLayer, WardrobeFixture.SkinNoImage, WardrobeFixture.Aurora);

        string[] lines = OnlineTownLog.LookLines(s.Session.LookReport.Value, s.Session.LookWhy).Skip(1).ToArray();   // 第一行是 event=look,另有黄金串钉着
        Assert.Equal(6, lines.Length);

        // 夹具里每件装备的物品编号、脚本路径与文件名、层名、图片路径与文件名,加上角色名与几个路径里的词:一个都不能出现在日志里
        var forbidden = new List<string> { "Hero900", "equipment", ".equ", ".img", "character", "sprite", "wardtest", "9301" };
        foreach (WardrobeFixture.Equ equ in LookFixture.AllEqu)
        {
            forbidden.Add(s.World.CodeOf(equ).ToString());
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
            foreach (string marker in FailMarkers)
            {
                Assert.DoesNotContain(marker, line);
            }
        }
    }

    [Fact]
    public void NoReasonWordOrFieldOfAnyLineLooksLikeAFailureToTheLogValidator()
    {
        foreach (AvatarSkipReason reason in Enum.GetValues(typeof(AvatarSkipReason)))
        {
            if (reason == AvatarSkipReason.None)
            {
                continue;
            }
            foreach (int part in new[] { 0, 9, Weapon })
            {
                string line = OnlineTownLog.LookWhy(new AvatarSkip(part, reason, 3, 2, 5, new[] { 2, 4 }));
                Assert.Matches(Allowed, line);
                foreach (string marker in FailMarkers)
                {
                    Assert.DoesNotContain(marker, line);
                }
                Assert.DoesNotContain("fail", line);
            }
        }
    }
}
