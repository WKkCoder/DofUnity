using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角按职业显示外观(T-E)之后,界面与日志里的说法:档案上的两个能力标志(<see cref="OnlineHeroProfile.LookSupported"/>、<see cref="OnlineHeroProfile.CombatSupported"/>)
/// 与宿主置位的 <see cref="OnlineHeroProfile.LookByJob"/>、城镇左上角状态条的新说法、副本里的"战斗暂按鬼剑士"提示条与对应的脱敏日志行。
/// 旧说法("暂按鬼剑士显示")在宿主还没置位时一个字不变,那几句由 <see cref="OnlineTownTypesTests"/> 与 <see cref="OnlineTownOverlaySpriteTests"/> 钉着,这里只补新增的。
/// </summary>
public sealed class OnlineLookTextTests
{
    private const string LookPrefixCn = "外观按职业显示，副本战斗与技能暂按鬼剑士";

    private static OnlineHeroProfile Profile(int job) =>
        new OnlineHeroProfile(0, 9201, 9202, job, 0, 0, 0, 20, "测试角色1", "测试职业", 0, null, default, null);

    private static OnlineHeroProfile ByJob(int job)
    {
        OnlineHeroProfile profile = Profile(job);
        profile.ApplyLookState(true);
        return profile;
    }

    /// <summary><see cref="SizedFonts"/> 在 14 号字上的排版宽度:全角字 14、其余 7。</summary>
    private static int Measure(string text) => text.Sum(c => GlyphText.IsWide(c) ? 14 : 7);

    // ------------------------------------------------------------------ 档案标志

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void EveryJobOfTheTableHasALookAndOnlyTheSwordmanFightsAsItself(int job)
    {
        OnlineHeroProfile profile = Profile(job);

        Assert.True(profile.LookSupported);
        Assert.Equal(job == 0, profile.CombatSupported);
        Assert.Equal(job != 0, profile.JobFallback);
        Assert.Equal(!profile.JobFallback, profile.CombatSupported);                     // 战斗只有鬼剑士,与"退回"互为反面
        Assert.False(profile.LookByJob);                                                 // 宿主没置位之前一律是 false
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(99)]
    [InlineData(255)]
    public void AJobOutsideTheTableHasNeitherALookNorCombat(int job)
    {
        OnlineHeroProfile profile = Profile(job);

        Assert.False(profile.LookSupported);
        Assert.False(profile.CombatSupported);
        Assert.True(profile.JobFallback);
    }

    [Fact]
    public void TheHostTurnsTheLookByJobStateOnAndOffWithoutTouchingTheOtherFlags()
    {
        OnlineHeroProfile profile = Profile(2);

        profile.ApplyLookState(true);
        Assert.True(profile.LookByJob);
        Assert.True(profile.JobFallback);
        Assert.True(profile.LookSupported);
        Assert.False(profile.CombatSupported);

        profile.ApplyLookState(false);
        Assert.False(profile.LookByJob);
        Assert.True(profile.JobFallback);
    }

    // ------------------------------------------------------------------ 说法

    [Fact]
    public void TheJobFallbackMessageSaysTheLookIsShownByJobOnceTheHostConfirmedIt()
    {
        OnlineHeroProfile gunner = Profile(2);
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示", gunner.JobFallbackMessage(true));   // 宿主没置位:旧说法
        Assert.Equal("ONLY SWORDMAN LOOK/SKILLS SUPPORTED; FALLBACK ACTIVE", gunner.JobFallbackMessage(false));

        gunner.ApplyLookState(true);
        Assert.Equal(LookPrefixCn, gunner.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", gunner.JobFallbackMessage(false));
        Assert.DoesNotContain("暂按鬼剑士显示", gunner.JobFallbackMessage(true));        // 不再说"暂按鬼剑士显示"

        gunner.ApplyLookState(false);                                                    // 退回时说法也退回
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示", gunner.JobFallbackMessage(true));

        OnlineHeroProfile swordman = ByJob(0);                                           // 鬼剑士没有退回,不说任何话
        Assert.Null(swordman.JobFallbackMessage(true));
        Assert.Null(swordman.JobFallbackMessage(false));
    }

    [Fact]
    public void TheLookByJobPhrasesAreExactAndTheEnglishOnesFitTheBar()
    {
        Assert.Equal(LookPrefixCn, OnlineTownOverlay.LookByJobPrefix(true));
        Assert.Equal("JOB LOOK / SWORDMAN COMBAT", OnlineTownOverlay.LookByJobPrefix(false));
        Assert.Equal(LookPrefixCn, OnlineTownOverlay.LookByJobMessage(true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false));
    }

    [Fact]
    public void TheStatusBadgeKeepsTheOldTextForAFallbackHeroUntilTheLookIsByJob()
    {
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 道具/装备/金币未同步", OnlineTownOverlay.StatusBadgeText(Profile(2), true));
        Assert.Equal("SWORDMAN FALLBACK / ITEMS EQUIPS GOLD UNSYNCED", OnlineTownOverlay.StatusBadgeText(Profile(2), false));
    }

    [Fact]
    public void TheStatusBadgeOfAHeroShownByJobSaysLookByJobAndCombatAsSwordman()
    {
        OnlineHeroProfile profile = ByJob(2);

        Assert.Equal(LookPrefixCn + " · 道具/装备/金币未同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal("JOB LOOK / SWORDMAN COMBAT / ITEMS EQUIPS GOLD UNSYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));
        Assert.DoesNotContain("暂按鬼剑士显示", OnlineTownOverlay.StatusBadgeText(profile, true));

        profile.ApplyItemSyncState(goldSynced: true, inventorySynced: false, equipsSynced: true);   // 同步了一部分:只说还没同步的
        Assert.Equal(LookPrefixCn + " · 道具/技能未同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal("JOB LOOK / SWORDMAN COMBAT / ITEMS SKILLS UNSYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));

        profile.ApplyItemSyncState(goldSynced: true, inventorySynced: true, equipsSynced: true);    // 技能本来就没同步
        Assert.Equal(LookPrefixCn + " · 技能未同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal("JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));
    }

    [Fact]
    public void TheLookByJobStateNeverChangesTheStatusBadgeOfASwordman()
    {
        string plainCn = OnlineTownOverlay.StatusBadgeText(Profile(0), true);
        string plainEn = OnlineTownOverlay.StatusBadgeText(Profile(0), false);

        Assert.Equal("联机城镇 · 道具/装备/金币暂未同步", plainCn);
        Assert.Equal(plainCn, OnlineTownOverlay.StatusBadgeText(ByJob(0), true));
        Assert.Equal(plainEn, OnlineTownOverlay.StatusBadgeText(ByJob(0), false));

        OnlineHeroProfile synced = ByJob(0);
        synced.ApplyItemSyncState(goldSynced: true, inventorySynced: false, equipsSynced: true);
        Assert.Equal("联机城镇 · 道具/技能未同步", OnlineTownOverlay.StatusBadgeText(synced, true));
    }

    [Fact]
    public void TheNewStatusBadgeIsLaidOutInFullWithinTheBarWidth()
    {
        var fonts = new SizedFonts();
        OnlineHeroProfile profile = ByJob(2);
        string text = OnlineTownOverlay.StatusBadgeText(profile, true);

        List<SceneSprite> sprites = OnlineTownOverlay.Build(new OverlayArt { Fonts = fonts }, profile, null, 1000);

        SceneSprite bar = sprites.Single(s => s.AnimationPath == "onlinetown-status-bar");
        SceneSprite label = sprites.Single(s => s.AnimationPath == "onlinetown-status");
        Assert.Equal(Measure(text) + 2, label.Frame.Width);                              // 一个字没少:没被截断,也没缩小字号
        Assert.Equal(56 + Measure(text) + 2, bar.Frame.Width);
        Assert.True(bar.Frame.Width <= OnlineTownOverlay.MaxBadgeWidth);
        Assert.DoesNotContain(fonts.Requested, px => px < 14);
    }

    // ------------------------------------------------------------------ 副本里的提示条

    [Fact]
    public void TheCombatNoticeSaysCombatIsSwordmanForNow()
    {
        Assert.Equal("战斗暂按鬼剑士", OnlineCombatNotice.Text(true));
        Assert.Equal("COMBAT AS SWORDMAN FOR NOW", OnlineCombatNotice.Text(false));
    }

    [Fact]
    public void TheCombatNoticeIsOnlyDrawnForAHeroWhoDoesNotFightAsItself()
    {
        OverlayArt art = new OverlayArt { Fonts = new SizedFonts() };

        Assert.Null(OnlineCombatNotice.Build(null, Profile(2), 0));
        Assert.Null(OnlineCombatNotice.Build(art, null, 0));
        Assert.Null(OnlineCombatNotice.Build(art, Profile(0), 0));                       // 鬼剑士:不画
        Assert.Null(OnlineCombatNotice.Build(art, ByJob(0), 0));
        Assert.NotNull(OnlineCombatNotice.Build(art, Profile(2), 0));                    // 非鬼剑士:不管外观是不是按职业,战斗都是鬼剑士的
        Assert.NotNull(OnlineCombatNotice.Build(art, ByJob(2), 0));
        Assert.NotNull(OnlineCombatNotice.Build(art, Profile(11), 0));
    }

    [Fact]
    public void TheCombatNoticeSitsInTheSameCornerAsTheTownBadgeWithItsExactSize()
    {
        List<SceneSprite> sprites = OnlineCombatNotice.Build(new OverlayArt { Fonts = new SizedFonts() }, ByJob(2), 1000);
        int text = Measure("战斗暂按鬼剑士") + 2;                                        // 7 个全角字:98 + 描边 2 = 100

        Assert.Equal(4, sprites.Count);
        Assert.Equal(new[] { "onlinecombat-notice-bar", "onlinecombat-notice-accent", "onlinecombat-notice-icon", "onlinecombat-notice" }, sprites.Select(s => s.AnimationPath));
        Assert.Equal((OnlineTownOverlay.BadgeX, OnlineTownOverlay.BadgeY), (sprites[0].ScreenX, sprites[0].ScreenY));
        Assert.Equal((56 + text, 32), (sprites[0].Frame.Width, sprites[0].Frame.Height));
        Assert.Equal((56, 17, text, 18), (sprites[3].ScreenX, sprites[3].ScreenY, sprites[3].Frame.Width, sprites[3].Frame.Height));
        Assert.Equal(new[] { 0, 1, 2, 3 }, sprites.Select(s => s.SortKey));
    }

    [Fact]
    public void TheCombatNoticeIsAlsoDrawnWithoutFontsAndNeverWiderThanItsLimit()
    {
        List<SceneSprite> plain = OnlineCombatNotice.Build(new OverlayArt(), Profile(2), 1000);

        Assert.NotNull(plain);
        Assert.Contains(plain, s => s.AnimationPath == "onlinecombat-notice-icon");
        Assert.All(plain, s => Assert.True(s.Frame.Width <= OnlineCombatNotice.MaxWidth));
        Assert.Equal(360, OnlineCombatNotice.MaxWidth);
    }

    // ------------------------------------------------------------------ 日志

    [Fact]
    public void TheLookLineCarriesOnlyTheReportCounts()
    {
        var report = new OnlineLookReport(2, OnlineWeaponLook.Skipped, 4, 3);

        Assert.Equal("DNF_ONLINE stage=town event=look job=2 weapon=skipped avatars=4 shown=3 skipped=1", OnlineTownLog.Look(report));
    }

    [Theory]
    [InlineData("unsupported_job", "DNF_ONLINE stage=town event=look outcome=unavailable job=11 reason=unsupported_job")]
    [InlineData("base_unavailable", "DNF_ONLINE stage=town event=look outcome=unavailable job=11 reason=base_unavailable")]
    [InlineData("", "DNF_ONLINE stage=town event=look outcome=unavailable job=11 reason=unknown")]
    [InlineData(null, "DNF_ONLINE stage=town event=look outcome=unavailable job=11 reason=unknown")]
    public void TheUnavailableLineNamesTheJobAndAnEnumeratedReason(string reason, string expected)
    {
        Assert.Equal(expected, OnlineTownLog.LookUnavailable(11, reason));
    }

    [Fact]
    public void TheCombatFallbackLineTellsWhichLookTheTownUsedAndRepeatsTheNoticeText()
    {
        Assert.Equal(
            "DNF_ONLINE stage=dungeon event=combatfallback job=2 combat=swordman look=swordman note=战斗暂按鬼剑士",
            OnlineTownLog.CombatFallback(Profile(2)));
        Assert.Equal(
            "DNF_ONLINE stage=dungeon event=combatfallback job=2 combat=swordman look=job note=战斗暂按鬼剑士",
            OnlineTownLog.CombatFallback(ByJob(2)));
        Assert.Equal(
            "DNF_ONLINE stage=dungeon event=combatfallback job=0 combat=swordman look=swordman note=战斗暂按鬼剑士",
            OnlineTownLog.CombatFallback(null));
    }

    [Fact]
    public void NoneOfTheNewLogLinesCarriesTheNameOrTheIds()
    {
        OnlineHeroProfile profile = ByJob(5);
        string[] lines =
        {
            OnlineTownLog.Look(new OnlineLookReport(5, OnlineWeaponLook.Shown, 1, 1)),
            OnlineTownLog.LookUnavailable(5, "base_unavailable"),
            OnlineTownLog.CombatFallback(profile),
        };

        foreach (string line in lines)
        {
            Assert.StartsWith("DNF_ONLINE stage=", line);
            Assert.DoesNotContain("测试角色1", line);
            Assert.DoesNotContain("9201", line);
            Assert.DoesNotContain("9202", line);
        }
    }
}
