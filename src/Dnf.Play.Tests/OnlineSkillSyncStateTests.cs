using System.Text.RegularExpressions;

namespace Dnf.Play.Tests;

/// <summary>
/// 技能同步标志(I-2):<see cref="OnlineHeroProfile.SkillsSynced"/> 默认 false,宿主在技能树真的落下之后置位;置位后状态条与进城日志的"未同步"清单里去掉"技能",
/// 没置位(没收到、读不通、没有可落的目录)原样保留。物品/装备/金币标志互不影响。期望的整句文案全是字面量。
/// </summary>
public class OnlineSkillSyncStateTests
{
    private static OnlineHeroProfile Synced(int job, bool gold, bool inventory, bool equips, bool skills)
    {
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(job);
        profile.ApplyItemSyncState(gold, inventory, equips);
        profile.ApplySkillSyncState(skills);
        return profile;
    }

    private static string UnsyncedList(OnlineHeroProfile profile)
    {
        string line = OnlineTownLog.Enter(profile, townFallback: false, areaSyncEnabled: true);
        return Regex.Match(line, @"unsynced=(\S+)").Groups[1].Value;
    }

    [Fact]
    public void TheSkillFlagStartsFalseIsSetByTheHostAndIsIndependentOfTheItemFlags()
    {
        OnlineHeroProfile profile = OnlineSkillWorld.Profile(0);
        Assert.False(profile.SkillsSynced);

        profile.ApplySkillSyncState(true);
        Assert.True(profile.SkillsSynced);
        Assert.False(profile.GoldSynced || profile.InventorySynced || profile.EquipsSynced);   // 物品标志没被带动

        profile.ApplyItemSyncState(true, true, true);
        Assert.True(profile.SkillsSynced);                                                    // 物品同步状态的更新不碰技能标志
        profile.ApplyItemSyncState(false, false, false);
        Assert.True(profile.SkillsSynced);

        profile.ApplySkillSyncState(false);
        Assert.False(profile.SkillsSynced);
        profile.ApplyItemSyncState(true, true, true);
        Assert.False(profile.SkillsSynced);
    }

    [Theory]
    [InlineData(0, true, true, true, true, "联机城镇 · 全部已同步")]
    [InlineData(0, true, true, true, false, "ONLINE TOWN / ALL SYNCED")]
    [InlineData(2, true, true, true, true, "当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 全部已同步")]
    [InlineData(2, true, true, true, false, "SWORDMAN FALLBACK / ALL SYNCED")]
    [InlineData(0, true, false, false, true, "联机城镇 · 道具/装备未同步")]
    [InlineData(0, true, false, false, false, "ONLINE TOWN / ITEMS EQUIPS UNSYNCED")]
    [InlineData(0, false, true, false, true, "联机城镇 · 装备/金币未同步")]
    [InlineData(0, false, true, false, false, "ONLINE TOWN / EQUIPS GOLD UNSYNCED")]
    public void AfterTheSkillsAreSyncedTheBadgeNoLongerListsThem(int job, bool gold, bool inventory, bool equips, bool hasFonts, string expected)
    {
        // 参数次序:职业、金币、背包、装备;技能一律已同步
        OnlineHeroProfile profile = Synced(job, gold, inventory, equips, skills: true);

        Assert.Equal(expected, OnlineTownOverlay.StatusBadgeText(profile, hasFonts));
    }

    [Theory]
    [InlineData(0, true, false, false, true, "联机城镇 · 道具/装备/技能未同步")]
    [InlineData(0, true, false, false, false, "ONLINE TOWN / ITEMS EQUIPS SKILLS UNSYNCED")]
    [InlineData(2, true, true, true, true, "当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 技能未同步")]
    [InlineData(2, true, true, true, false, "SWORDMAN FALLBACK / SKILLS UNSYNCED")]
    public void WhileTheSkillsAreNotSyncedTheBadgeStillListsThem(int job, bool gold, bool inventory, bool equips, bool hasFonts, string expected)
    {
        OnlineHeroProfile profile = Synced(job, gold, inventory, equips, skills: false);

        Assert.Equal(expected, OnlineTownOverlay.StatusBadgeText(profile, hasFonts));
    }

    [Fact]
    public void ABadgeOfAJobLookHeroKeepsItsPrefixAndJustDropsTheSkillsFromTheList()
    {
        OnlineHeroProfile profile = Synced(2, true, true, true, skills: true);
        profile.ApplyLookState(true);

        Assert.Equal("外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士 · 全部已同步", OnlineTownOverlay.StatusBadgeText(profile, true));
        Assert.Equal("JOB LOOK AND SKILLS / SWORDMAN COMBAT / ALL SYNCED", OnlineTownOverlay.StatusBadgeText(profile, false));
    }

    [Fact]
    public void WhenNothingElseIsSyncedYetTheBadgeKeepsItsLegacyWordingWhateverTheSkillFlagSays()
    {
        // 既有的措辞:道具、装备、金币三个都没同步时只说这三样,不提技能(技能同步在进城时一次落地,道具金币一般同时到);这里钉住它没被技能标志改动
        Assert.Equal("联机城镇 · 道具/装备/金币暂未同步", OnlineTownOverlay.StatusBadgeText(Synced(0, false, false, false, skills: true), true));
        Assert.Equal("ONLINE TOWN / ITEMS EQUIPS GOLD UNSYNCED", OnlineTownOverlay.StatusBadgeText(Synced(0, false, false, false, skills: true), false));
        Assert.Equal("当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 道具/装备/金币未同步", OnlineTownOverlay.StatusBadgeText(Synced(2, false, false, false, skills: true), true));
    }

    [Theory]
    [InlineData(true, true, true, true, "none")]
    [InlineData(true, true, true, false, "skills")]
    [InlineData(true, false, false, true, "inventory,equips")]
    [InlineData(true, false, false, false, "inventory,equips,skills")]
    [InlineData(false, true, true, true, "gold")]
    [InlineData(false, true, true, false, "gold,skills")]
    [InlineData(false, false, false, true, "inventory,equips,gold")]     // 三样物品都没同步:既有写法本来就不列技能
    [InlineData(false, false, false, false, "inventory,equips,gold")]
    public void TheEnterLogsUnsyncedListDropsSkillsOnlyWhenTheyAreSynced(bool gold, bool inventory, bool equips, bool skills, string expected)
    {
        Assert.Equal(expected, UnsyncedList(Synced(0, gold, inventory, equips, skills)));
    }
}
