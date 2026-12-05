using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 状态条文案(I-6,条目 7;H1-a 把过时的说法改准):联网枪手(职业 2、5)的副本战斗已经按职业档案来打、副本底栏也画他自己的技能,所以状态条上"副本战斗暂按鬼剑士"在"开关开着"时不准确——
/// 神枪手线 M1 至 M4W 之后,穿着枪、子弹配方读得出时地面与空中都按原版规则开枪(流程 §192、§194、§198、§203 至 §206),只有没穿枪或配方读不出这一种边角情况才仍是近战普攻。
/// <c>-dnfjobcombat</c> 开着(宿主用 <see cref="JobCombatGate.Select"/> 判断,结果不是 <see cref="JobCombatGate.None"/> 就调 <see cref="OnlineHeroProfile.ApplyJobCombatState"/>)、
/// 外观按职业显示(<see cref="OnlineHeroProfile.LookByJob"/>)、技能树已落下(<see cref="OnlineHeroProfile.SkillsSynced"/>)三者同时成立时,前缀改成
/// "外观与城镇技能栏按职业显示,副本战斗按枪手射击"(无字体 "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT");其余一切组合与以前一个字不差
/// (开关关、技能没落下、别的职业、鬼剑士、外观退回的主角;那几句由 <see cref="OnlineSkillStatusTextTests"/> 等既有测试钉着,这里再按"开关 × 职业 × 同步状态"整张表对一遍)。
/// 期望的整句全是字面量。
/// </summary>
public sealed class OnlineJobCombatStatusTextTests
{
    private const string GunnerShotCn = "外观与城镇技能栏按职业显示，副本战斗按枪手射击";
    private const string GunnerShotEn = "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT";
    private const string SlayerCombatCn = "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士";
    private const string SlayerCombatEn = "JOB LOOK AND SKILLS / SWORDMAN COMBAT";
    private const string OldCn = "外观按职业显示，副本战斗与技能暂按鬼剑士";
    private const string OldEn = "JOB LOOK / SWORDMAN COMBAT";

    /// <summary>与宿主一致地造主角档案:外观是否按职业、技能树是否落下、全部物品已同步;"这一局按职业档案战斗"取 <see cref="JobCombatGate.Select"/>(宿主那一句)。</summary>
    private static OnlineHeroProfile Hero(int job, bool switchOn, bool lookByJob, bool skills, bool items = true)
    {
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(job);
        profile.ApplyLookState(lookByJob);
        profile.ApplyItemSyncState(items, items, items);
        profile.ApplySkillSyncState(skills);
        profile.ApplyJobCombatState(JobCombatGate.Select(switchOn, job) != JobCombatGate.None);
        return profile;
    }

    // ------------------------------------------------------------------ 新说法只在三者同时成立时出现

    [Theory]
    [InlineData(2, true)]
    [InlineData(5, true)]
    [InlineData(0, false)]
    [InlineData(3, false)]
    public void The_host_flag_is_set_exactly_for_the_gunner_jobs_when_the_switch_is_on(int job, bool expected)
    {
        Assert.Equal(expected, Hero(job, switchOn: true, lookByJob: true, skills: true).JobCombat);
        Assert.False(Hero(job, switchOn: false, lookByJob: true, skills: true).JobCombat);
    }

    [Theory]
    // 开关 × 职业 × 技能树是否落下,外观按职业显示、物品全同步;有字体与无字体各一句
    [InlineData(true, 2, true, "外观与城镇技能栏按职业显示，副本战斗按枪手射击 · 全部已同步", "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT / ALL SYNCED")]
    [InlineData(true, 5, true, "外观与城镇技能栏按职业显示，副本战斗按枪手射击 · 全部已同步", "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT / ALL SYNCED")]
    [InlineData(true, 2, false, "外观按职业显示，副本战斗与技能暂按鬼剑士 · 技能未同步", "JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED")]
    [InlineData(true, 5, false, "外观按职业显示，副本战斗与技能暂按鬼剑士 · 技能未同步", "JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED")]
    [InlineData(false, 2, true, "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士 · 全部已同步", "JOB LOOK AND SKILLS / SWORDMAN COMBAT / ALL SYNCED")]
    [InlineData(false, 5, true, "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士 · 全部已同步", "JOB LOOK AND SKILLS / SWORDMAN COMBAT / ALL SYNCED")]
    [InlineData(false, 2, false, "外观按职业显示，副本战斗与技能暂按鬼剑士 · 技能未同步", "JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED")]
    [InlineData(false, 5, false, "外观按职业显示，副本战斗与技能暂按鬼剑士 · 技能未同步", "JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED")]
    // 不是枪手系的职业:开关开着也没有职业档案,文案与以前一样("暂按鬼剑士")
    [InlineData(true, 3, true, "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士 · 全部已同步", "JOB LOOK AND SKILLS / SWORDMAN COMBAT / ALL SYNCED")]
    [InlineData(true, 3, false, "外观按职业显示，副本战斗与技能暂按鬼剑士 · 技能未同步", "JOB LOOK / SWORDMAN COMBAT / SKILLS UNSYNCED")]
    [InlineData(false, 3, true, "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士 · 全部已同步", "JOB LOOK AND SKILLS / SWORDMAN COMBAT / ALL SYNCED")]
    // 鬼剑士:没有"按职业"的说法
    [InlineData(true, 0, true, "联机城镇 · 全部已同步", "ONLINE TOWN / ALL SYNCED")]
    [InlineData(true, 0, false, "联机城镇 · 技能未同步", "ONLINE TOWN / SKILLS UNSYNCED")]
    [InlineData(false, 0, true, "联机城镇 · 全部已同步", "ONLINE TOWN / ALL SYNCED")]
    public void The_status_text_follows_the_switch_the_job_and_the_skill_sync_state_exactly(bool switchOn, int job, bool skills, string withFonts, string withoutFonts)
    {
        OnlineHeroProfile profile = Hero(job, switchOn, lookByJob: true, skills);

        Assert.Equal(withFonts, OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal(withoutFonts, OnlineTownOverlay.StatusBadgeText(profile, false));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void A_hero_whose_look_fell_back_to_the_slayer_keeps_the_fallback_wording_even_with_the_switch_on(int job)
    {
        // 外观没能按职业造出来(退回鬼剑士外观):副本战斗虽然会按职业档案,状态条仍是"退回"的老说法
        OnlineHeroProfile profile = Hero(job, switchOn: true, lookByJob: false, skills: true);

        Assert.True(profile.JobCombat);
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 全部已同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal("SWORDMAN FALLBACK / ALL SYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));
    }

    [Fact]
    public void The_new_wording_also_shows_which_items_are_not_synced_and_never_mentions_skills_then()
    {
        // 技能树已落下,物品只同步了金币:未同步的是道具与装备(没有"技能")
        OnlineHeroProfile profile = Hero(2, switchOn: true, lookByJob: true, skills: true, items: false);
        profile.ApplyItemSyncState(goldSynced: true, inventorySynced: false, equipsSynced: false);

        Assert.Equal(GunnerShotCn + " · 道具/装备未同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal(GunnerShotEn + " / ITEMS EQUIPS UNSYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));
    }

    // ------------------------------------------------------------------ 前缀与整句的各种形式

    [Fact]
    public void The_short_forms_and_the_flag_less_forms_keep_the_old_wording_to_the_letter()
    {
        // 一个与两个参数的形式、没置位的主角:一字不变(既有测试钉着的几句,这里连同新三参形式一起列全)
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true));
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false));
        Assert.Equal(SlayerCombatCn, OnlineTownOverlay.LookByJobPrefix(true, true));
        Assert.Equal(SlayerCombatEn, OnlineTownOverlay.LookByJobPrefix(false, true));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true, false));
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false, false));

        Assert.Equal(GunnerShotCn, OnlineTownOverlay.LookByJobPrefix(true, true, true));
        Assert.Equal(GunnerShotEn, OnlineTownOverlay.LookByJobPrefix(false, true, true));
        Assert.Equal(SlayerCombatCn, OnlineTownOverlay.LookByJobPrefix(true, true, false));
        Assert.Equal(SlayerCombatEn, OnlineTownOverlay.LookByJobPrefix(false, true, false));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true, false, true));          // 技能树没落下:按职业档案战斗也说老话
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false, false, true));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobPrefix(true, false, false));
        Assert.Equal(OldEn, OnlineTownOverlay.LookByJobPrefix(false, false, false));

        Assert.Equal(GunnerShotCn, OnlineTownOverlay.LookByJobMessage(true, true, true));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT USES GUNNER SHOOTING", OnlineTownOverlay.LookByJobMessage(false, true, true));
        Assert.Equal(SlayerCombatCn, OnlineTownOverlay.LookByJobMessage(true, true, false));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false, true, false));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobMessage(true, false, true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false, false, true));
        Assert.Equal(OldCn, OnlineTownOverlay.LookByJobMessage(true, false, false));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", OnlineTownOverlay.LookByJobMessage(false, false, false));
    }

    [Fact]
    public void The_job_fallback_message_follows_the_job_combat_flag_only_with_the_look_by_job_and_the_synced_skills()
    {
        OnlineHeroProfile both = Hero(2, switchOn: true, lookByJob: true, skills: true);
        Assert.Equal(GunnerShotCn, both.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT USES GUNNER SHOOTING", both.JobFallbackMessage(false));

        OnlineHeroProfile off = Hero(2, switchOn: false, lookByJob: true, skills: true);
        Assert.Equal(SlayerCombatCn, off.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT AS SWORDMAN FOR NOW", off.JobFallbackMessage(false));

        OnlineHeroProfile lookOnly = Hero(2, switchOn: true, lookByJob: true, skills: false);
        Assert.Equal(OldCn, lookOnly.JobFallbackMessage(true));
        Assert.Equal("JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW", lookOnly.JobFallbackMessage(false));

        OnlineHeroProfile fellBack = Hero(2, switchOn: true, lookByJob: false, skills: true);
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示", fellBack.JobFallbackMessage(true));
        Assert.Equal("ONLY SWORDMAN LOOK/SKILLS SUPPORTED; FALLBACK ACTIVE", fellBack.JobFallbackMessage(false));

        Assert.Null(Hero(0, switchOn: true, lookByJob: true, skills: true).JobFallbackMessage(true));        // 鬼剑士没有退回
    }

    [Fact]
    public void The_flag_defaults_to_off_and_only_the_text_reads_it()
    {
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(2);
        Assert.False(profile.JobCombat);

        profile.ApplyJobCombatState(true);
        Assert.True(profile.JobCombat);
        Assert.False(profile.LookByJob);                       // 别的标志不动
        Assert.False(profile.SkillsSynced);
        Assert.False(profile.GoldSynced);

        profile.ApplyJobCombatState(false);
        Assert.False(profile.JobCombat);
    }

    // ------------------------------------------------------------------ 排版:整句画得下

    private sealed class Fonts
    {
        // 与既有的 OnlineSkillStatusTextTests 同一套量法:全角字 px、其余 px / 2
        public static int Measure(string text, int px) => text.Sum(c => GlyphText.IsWide(c) ? px : px / 2);
    }

    private static (SceneSprite Bar, SceneSprite Label) Badge(OverlayArt art, OnlineHeroProfile profile)
    {
        List<SceneSprite> sprites = OnlineTownOverlay.Build(art, profile, null, 1000);
        return (sprites.Single(s => s.AnimationPath == "onlinetown-status-bar"), sprites.Single(s => s.AnimationPath == "onlinetown-status"));
    }

    [Fact]
    public void The_longest_new_chinese_badge_is_shown_in_full_one_pixel_smaller_just_like_the_old_one()
    {
        // 新前缀与旧前缀一样是 9 个全角字(副本战斗按枪手射击 / 副本战斗暂按鬼剑士),三样物品都没同步时整句同样是 483 像素(14 号字)、13 号字 446 像素
        var fonts = new SizedFonts();
        OnlineHeroProfile profile = Hero(2, switchOn: true, lookByJob: true, skills: true, items: false);
        string text = OnlineTownOverlay.StatusBadgeText(profile, true);
        Assert.Equal(GunnerShotCn + " · 道具/装备/金币未同步", text);
        Assert.Equal(483, Fonts.Measure(text, 14));                                    // 手算:32 个全角字 × 14 + 5 个半角字 × 7
        Assert.Equal(446, Fonts.Measure(text, 13));                                    // 32 × 13 + 5 × 6

        (SceneSprite bar, SceneSprite label) = Badge(new OverlayArt { Fonts = fonts }, profile);

        Assert.Equal(446 + 2, label.Frame.Width);                                      // 整句一个字没少(宽 = 排版宽 + 描边 2)
        Assert.Equal(56 + 446 + 2, bar.Frame.Width);
        Assert.True(bar.Frame.Width <= OnlineTownOverlay.MaxBadgeWidth);
        Assert.Equal(13, fonts.Requested.Min());                                       // 只缩了一号
    }

    [Fact]
    public void The_new_chinese_badge_of_a_fully_synced_hero_fits_at_full_size()
    {
        var fonts = new SizedFonts();
        OnlineHeroProfile profile = Hero(2, switchOn: true, lookByJob: true, skills: true);
        string text = OnlineTownOverlay.StatusBadgeText(profile, true);
        Assert.Equal(GunnerShotCn + " · 全部已同步", text);
        Assert.Equal(413, Fonts.Measure(text, 14));                                    // 28 × 14 + 3 × 7

        (SceneSprite bar, SceneSprite label) = Badge(new OverlayArt { Fonts = fonts }, profile);

        Assert.Equal(413 + 2, label.Frame.Width);
        Assert.Equal(56 + 413 + 2, bar.Frame.Width);
        Assert.DoesNotContain(fonts.Requested, px => px < 14);                         // 没缩小
    }

    [Fact]
    public void The_new_english_badge_is_laid_out_in_full_without_fonts_and_fits_the_bar()
    {
        // 无字体时的英文句子(点阵字库):最长的一句(三样物品都没同步)也不被截断、放得进状态条
        var art = new OverlayArt();
        Assert.False(art.HasFonts);
        OnlineHeroProfile profile = Hero(2, switchOn: true, lookByJob: true, skills: true, items: false);
        string text = OnlineTownOverlay.StatusBadgeText(profile, false);
        Assert.Equal(GunnerShotEn + " / ITEMS EQUIPS GOLD UNSYNCED", text);

        SpriteFrame whole = new ShellPaint(art).Line(text, 14, ShellPaint.Ink, ShellPaint.Navy);
        (SceneSprite bar, SceneSprite label) = Badge(art, profile);

        Assert.Equal(whole.Width, label.Frame.Width);                                  // 与不限宽时排出的同宽:没被截断、没被缩
        Assert.Equal(56 + whole.Width, bar.Frame.Width);
        Assert.True(bar.Frame.Width <= OnlineTownOverlay.MaxBadgeWidth, "条宽 " + bar.Frame.Width + " 超过 " + OnlineTownOverlay.MaxBadgeWidth);
    }
}
