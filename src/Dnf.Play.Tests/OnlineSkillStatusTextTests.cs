using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 状态条文案修正(I-5):非鬼剑士按职业显示外观(<see cref="OnlineHeroProfile.LookByJob"/>)时,旧前缀"外观按职业显示,副本战斗与技能暂按鬼剑士"里的"技能"
/// 在技能树已落到主角(<see cref="OnlineHeroProfile.SkillsSynced"/>)之后不准确——城镇底栏画的就是他自己职业的技能,只有副本战斗还是鬼剑士。
/// 技能树已落下时前缀改成"外观与城镇技能栏按职业显示,副本战斗暂按鬼剑士"(无字体 "JOB LOOK AND SKILLS / SWORDMAN COMBAT");没落下时、别的主角、
/// 没按职业显示外观的退回主角,一个字不变(那几句由 <see cref="OnlineLookTextTests"/>、<see cref="OnlineSkillSyncStateTests"/>、<see cref="OnlineTownOverlaySpriteTests"/> 等既有测试钉着)。
/// 期望的整句全是字面量。
/// </summary>
public sealed class OnlineSkillStatusTextTests
{
    private const string OldCn = "外观按职业显示，副本战斗与技能暂按鬼剑士";
    private const string NewCn = "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士";
    private const string OldEn = "JOB LOOK / SWORDMAN COMBAT";
    private const string NewEn = "JOB LOOK AND SKILLS / SWORDMAN COMBAT";

    private static OnlineHeroProfile Hero(int job, bool lookByJob, bool skills, bool gold = false, bool inventory = false, bool equips = false)
    {
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(job);
        profile.ApplyLookState(lookByJob);
        profile.ApplyItemSyncState(gold, inventory, equips);
        profile.ApplySkillSyncState(skills);
        return profile;
    }

    // ------------------------------------------------------------------ 前缀与整句

    [Fact]
    public void ThePhrasesAreExactAndTheShortFormsKeepTheOldWording()
    {
        Assert.Equal(NewCn, OnlineTownOverlay.LookByJobPrefix(true, true));
        Assert.Equal(NewEn, OnlineTownOverlay.LookByJobPrefix(false, true));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true, false));
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false, false));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true));
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false));

        Assert.Equal(NewCn, OnlineTownOverlay.LookByJobMessage(true, true));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false, true));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobMessage(true, false));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false, false));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobMessage(true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false));
    }

    [Fact]
    public void TheJobFallbackMessageFollowsTheSkillFlagOnlyWhileTheLookIsByJob()
    {
        OnlineHeroProfile both = Hero(2, lookByJob: true, skills: true);
        Assert.Equal(NewCn, both.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT AS SWORDMAN FOR NOW", both.JobFallbackMessage(false));

        OnlineHeroProfile lookOnly = Hero(2, lookByJob: true, skills: false);
        Assert.Equal(OldCn, lookOnly.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", lookOnly.JobFallbackMessage(false));

        // 没按职业显示外观(退回鬼剑士外观):技能树落没落下都是退回的老说法
        OnlineHeroProfile skillsOnly = Hero(2, lookByJob: false, skills: true);
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示", skillsOnly.JobFallbackMessage(true));
        Assert.Equal("ONLY SWORDMAN LOOK/SKILLS SUPPORTED; FALLBACK ACTIVE", skillsOnly.JobFallbackMessage(false));

        Assert.Null(Hero(0, lookByJob: true, skills: true).JobFallbackMessage(true));        // 鬼剑士没有退回
    }

    // ------------------------------------------------------------------ 状态条整句

    [Theory]
    [InlineData(false, false, false, true, NewCn + " · 道具/装备/金币未同步")]
    [InlineData(false, false, false, false, NewEn + " / ITEMS EQUIPS GOLD UNSYNCED")]
    [InlineData(true, true, true, true, NewCn + " · 全部已同步")]
    [InlineData(true, true, true, false, NewEn + " / ALL SYNCED")]
    [InlineData(true, false, true, true, NewCn + " · 道具未同步")]
    [InlineData(true, false, true, false, NewEn + " / ITEMS UNSYNCED")]
    [InlineData(false, true, true, true, NewCn + " · 金币未同步")]
    [InlineData(false, true, true, false, NewEn + " / GOLD UNSYNCED")]
    [InlineData(true, true, false, true, NewCn + " · 装备未同步")]
    [InlineData(true, true, false, false, NewEn + " / EQUIPS UNSYNCED")]
    public void AJobLookHeroWhoseSkillsAreSyncedSaysTownSkillsAreByJob(bool gold, bool inventory, bool equips, bool hasFonts, string expected)
    {
        // 参数次序:金币、背包、装备
        OnlineHeroProfile profile = Hero(2, lookByJob: true, skills: true, gold, inventory, equips);

        Assert.Equal(expected, OnlineTownOverlay.StatusBadgeText(profile, hasFonts));
    }

    [Theory]
    [InlineData(false, false, false, true, OldCn + " · 道具/装备/金币未同步")]
    [InlineData(false, false, false, false, OldEn + " / ITEMS EQUIPS GOLD UNSYNCED")]
    [InlineData(true, true, true, true, OldCn + " · 技能未同步")]
    [InlineData(true, true, true, false, OldEn + " / SKILLS UNSYNCED")]
    [InlineData(true, false, true, true, OldCn + " · 道具/技能未同步")]
    [InlineData(true, false, true, false, OldEn + " / ITEMS SKILLS UNSYNCED")]
    public void AJobLookHeroWhoseSkillsAreNotSyncedKeepsTheOldWordingToTheLetter(bool gold, bool inventory, bool equips, bool hasFonts, string expected)
    {
        OnlineHeroProfile profile = Hero(2, lookByJob: true, skills: false, gold, inventory, equips);

        Assert.Equal(expected, OnlineTownOverlay.StatusBadgeText(profile, hasFonts));
    }

    [Fact]
    public void OtherHeroesAreNotAffectedByTheSkillFlag()
    {
        // 没按职业显示外观的退回主角:技能树落下了也还是老说法(外观确实是鬼剑士的)
        OnlineHeroProfile fallback = Hero(2, lookByJob: false, skills: true, gold: true, inventory: true, equips: true);
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 全部已同步", OnlineTownOverlay.StatusBadgeText(fallback, true));
        Assert.Equal("SWORDMAN FALLBACK / ALL SYNCED", OnlineTownOverlay.StatusBadgeText(fallback, false));

        // 鬼剑士:按不按职业显示、技能同不同步都不出现任何"按职业"的话
        foreach (bool lookByJob in new[] { false, true })
        {
            OnlineHeroProfile slayer = Hero(0, lookByJob, skills: true, gold: true, inventory: true, equips: true);
            Assert.Equal("联机城镇 · 全部已同步", OnlineTownOverlay.StatusBadgeText(slayer, true));
            Assert.Equal("ONLINE TOWN / ALL SYNCED", OnlineTownOverlay.StatusBadgeText(slayer, false));
        }
    }

    // ------------------------------------------------------------------ 排版:整句画得下

    /// <summary><see cref="SizedFonts"/> 在 <paramref name="px"/> 号字上的排版宽度:全角字 px、其余 px / 2。</summary>
    private static int Measure(string text, int px) => text.Sum(c => GlyphText.IsWide(c) ? px : px / 2);

    private static (SceneSprite Bar, SceneSprite Label) Badge(OverlayArt art, OnlineHeroProfile profile)
    {
        List<SceneSprite> sprites = OnlineTownOverlay.Build(art, profile, null, 1000);
        return (sprites.Single(s => s.AnimationPath == "onlinetown-status-bar"), sprites.Single(s => s.AnimationPath == "onlinetown-status"));
    }

    [Fact]
    public void TheLongestNewChineseBadgeIsStillShownInFullJustOnePixelSmaller()
    {
        // 新前缀比旧的多 4 个全角字:三样物品都没同步时整句在 14 号字上是 483 像素,超过条里能放文字的 464,字号缩小一号(13)后 446 放得下,不截断
        var fonts = new SizedFonts();
        OnlineHeroProfile profile = Hero(2, lookByJob: true, skills: true);
        string text = OnlineTownOverlay.StatusBadgeText(profile, true);
        Assert.Equal(NewCn + " · 道具/装备/金币未同步", text);
        Assert.Equal(483, Measure(text, 14));                                           // 手算:32 个全角字 × 14 + 5 个半角字 × 7
        Assert.Equal(446, Measure(text, 13));                                           // 32 × 13 + 5 × 6

        (SceneSprite bar, SceneSprite label) = Badge(new OverlayArt { Fonts = fonts }, profile);

        Assert.Equal(446 + 2, label.Frame.Width);                                       // 整句一个字没少(宽 = 排版宽 + 描边 2)
        Assert.Equal(56 + 446 + 2, bar.Frame.Width);
        Assert.True(bar.Frame.Width <= OnlineTownOverlay.MaxBadgeWidth);
        Assert.Equal(13, fonts.Requested.Min());                                        // 只缩了一号
    }

    [Fact]
    public void TheNewChineseBadgeOfAFullySyncedHeroFitsAtFullSize()
    {
        var fonts = new SizedFonts();
        OnlineHeroProfile profile = Hero(2, lookByJob: true, skills: true, gold: true, inventory: true, equips: true);
        string text = OnlineTownOverlay.StatusBadgeText(profile, true);
        Assert.Equal(NewCn + " · 全部已同步", text);
        Assert.Equal(413, Measure(text, 14));                                           // 28 × 14 + 3 × 7

        (SceneSprite bar, SceneSprite label) = Badge(new OverlayArt { Fonts = fonts }, profile);

        Assert.Equal(413 + 2, label.Frame.Width);
        Assert.Equal(56 + 413 + 2, bar.Frame.Width);
        Assert.DoesNotContain(fonts.Requested, px => px < 14);                          // 没缩小
    }

    [Fact]
    public void TheNewEnglishBadgeIsLaidOutInFullWithoutFonts()
    {
        // 无字体时的英文句子(点阵字库):最长的一句(三样物品都没同步)也不被截断
        var art = new OverlayArt();
        Assert.False(art.HasFonts);
        OnlineHeroProfile profile = Hero(2, lookByJob: true, skills: true);
        string text = OnlineTownOverlay.StatusBadgeText(profile, false);
        Assert.Equal(NewEn + " / ITEMS EQUIPS GOLD UNSYNCED", text);

        SpriteFrame whole = new ShellPaint(art).Line(text, 14, ShellPaint.Ink, ShellPaint.Navy);
        (SceneSprite bar, SceneSprite label) = Badge(art, profile);

        Assert.Equal(whole.Width, label.Frame.Width);                                   // 与不限宽时排出的同宽:没被截断、没被缩
        Assert.Equal(56 + whole.Width, bar.Frame.Width);
        Assert.True(bar.Frame.Width <= OnlineTownOverlay.MaxBadgeWidth);
    }
}
