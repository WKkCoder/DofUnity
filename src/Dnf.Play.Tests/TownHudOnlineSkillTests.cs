using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 城镇底栏的技能槽与 SP 数字取联网主角的服务端技能(I-2):鬼剑士画主簿、非鬼剑士有视图时画视图(真实职业的角色脚本、视图的技能簿、视图的剩余点数)、
/// 没有视图仍是 T-E 的留空。精灵是合成的纯色块(<see cref="OnlineSkillWorld.Sprites"/>:图标颜色标记 = 技能号,SP 数字颜色标记 = 60 + 数字),位置与层次的规则本身由
/// <see cref="HudArtTests"/> 管,这里只验证"画什么、取自哪本簿、哪个点数"。
/// </summary>
public class TownHudOnlineSkillTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    private static (TownHud Town, HudArt Art) Hud(GameData data)
    {
        HudArt art = HudArt.For(OnlineSkillWorld.Sprites());
        CharacterDef chr = data.GetCharacter(0);
        return (new TownHud(art, HeroSkills.Create(data, chr, 0), data, chr), art);
    }

    private static List<SceneSprite> Build(TownHud town, HeroProgress hero)
    {
        var list = new List<SceneSprite>();
        int order = 0;
        Assert.True(town.Build(list, ref order, hero));
        return list;
    }

    /// <summary>底栏上跟技能有关的精灵:技能图标、等级小字、冷却遮罩与 SP 数字。</summary>
    private static bool IsSkillPart(SceneSprite s) => s.AnimationPath.StartsWith("hud-skill", StringComparison.Ordinal) || s.AnimationPath == "hud-sp";

    private static int Checksum(byte[] rgba)
    {
        unchecked
        {
            int hash = (int)2166136261;
            foreach (byte b in rgba)
            {
                hash = (hash ^ b) * 16777619;
            }
            return hash;
        }
    }

    /// <summary>一个精灵的指纹:种类、位置、尺寸、像素内容。</summary>
    private static (string, int, int, int, int, int) Print(SceneSprite s) => (s.AnimationPath, s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height, Checksum(s.Frame.Rgba));

    private static (string, int, int, int, int, int)[] SkillParts(List<SceneSprite> list) => list.Where(IsSkillPart).Select(Print).ToArray();

    /// <summary>期望:直接让底栏画 <paramref name="states"/> 与 <paramref name="skillPoints"/>,再取技能相关的部分。</summary>
    private static (string, int, int, int, int, int)[] Expected(HudArt art, IReadOnlyList<HudSkillState> states, int skillPoints)
    {
        var list = new List<SceneSprite>();
        int order = 0;
        art.Build(list, ref order, 52, 100, 100, 50, 50, states, null, skillPoints);
        return SkillParts(list);
    }

    private static HudSkillState State(SkillBook book, int slot, int skillId) => new HudSkillState(slot, book.Catalog.Find(skillId), true, 0.0, book.LevelOf(skillId), false);

    private static OnlineSkillSyncData GunnerData() => OnlineSkillWorld.Sync(40, 1,
        new[] { R(231, 3, 0), R(232, 5, 1), R(233, 2, 2), R(241, 1, 102) },
        new[] { 231, 232, 233, 0, 0, 0 });

    // ------------------------------------------------------------------ 非鬼剑士:有视图

    [Fact]
    public void AGunnerWithAViewDrawsItsOwnSkillsAtTheServersSlotsWithTheirLevelsAndTheServersPoints()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        Assert.NotEqual(40, hero.SkillPoints);                                                // 前提:主簿的点数不是 40,取错来源会被看出来
        hero.ApplyOnlineSkills(GunnerData());

        List<SceneSprite> list = Build(town, hero);

        List<SceneSprite> icons = list.Where(s => s.AnimationPath == "hud-skill").ToList();
        Assert.Equal(new[] { 538, 568, 598 }, icons.Select(s => s.ScreenX).ToArray());       // 槽 0、1、2
        Assert.Equal(new[] { 231, 232, 233 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(6, list.Count(s => s.AnimationPath == "hud-skill-level"));              // 每槽"Lv."与数字两块
        List<SceneSprite> digits = list.Where(s => s.AnimationPath == "hud-sp").ToList();
        Assert.Equal(new[] { 64, 60 }, digits.Select(s => (int)s.Frame.Rgba[2]).ToArray());  // "40",是服务端的剩余点数

        SkillBook book = hero.OnlineSkillView.Skills;
        Assert.Equal(
            Expected(art, new[] { State(book, 0, 231), State(book, 1, 232), State(book, 2, 233) }, 40),
            SkillParts(list));
        Assert.Equal(new[] { 3, 5, 2 }, new[] { book.LevelOf(231), book.LevelOf(232), book.LevelOf(233) });
    }

    [Fact]
    public void TheBarFollowsTheViewBookWhenItsVersionChanges()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        hero.ApplyOnlineSkills(GunnerData());
        Assert.Equal(3, Build(town, hero).Count(s => s.AnimationPath == "hud-skill"));
        SkillBook book = hero.OnlineSkillView.Skills;

        // 同一本簿子变了(变化次数加一):只剩第 4 格放 234,点数改成 7
        book.Restore(
            new[] { new KeyValuePair<int, int>(231, 3), new KeyValuePair<int, int>(234, 1) },
            new[] { new KeyValuePair<int, int>(3, 234) },
            7, 0);
        List<SceneSprite> list = Build(town, hero);

        Assert.Equal(new[] { 628 }, list.Where(s => s.AnimationPath == "hud-skill").Select(s => s.ScreenX).ToArray());   // 槽 3
        Assert.Equal(new[] { 234 }, list.Where(s => s.AnimationPath == "hud-skill").Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(new[] { 67 }, list.Where(s => s.AnimationPath == "hud-sp").Select(s => (int)s.Frame.Rgba[2]).ToArray());   // "7"
        Assert.Equal(Expected(art, new[] { State(book, 3, 234) }, 7), SkillParts(list));
    }

    [Fact]
    public void TheBarFollowsAnotherViewBookEvenWhenItsVersionNumberIsTheSame()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        hero.ApplyOnlineSkills(GunnerData());
        SkillBook first = hero.OnlineSkillView.Skills;
        Assert.Equal(3, Build(town, hero).Count(s => s.AnimationPath == "hud-skill"));

        // 再应用一次服务端数据:新视图、新簿子,变化次数与旧簿子相同(都只还原过一次)
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(2, 0, new[] { R(235, 4, 0) }, new[] { 235, 0, 0, 0, 0, 0 }));
        SkillBook second = hero.OnlineSkillView.Skills;
        Assert.NotSame(first, second);
        Assert.Equal(first.Version, second.Version);
        List<SceneSprite> list = Build(town, hero);

        Assert.Equal(new[] { 235 }, list.Where(s => s.AnimationPath == "hud-skill").Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(Expected(art, new[] { State(second, 0, 235) }, 2), SkillParts(list));
    }

    [Fact]
    public void AViewWhoseJobHasNoCharacterScriptDrawsNoIconsButStillShowsTheServersPoints()
    {
        GameData data = OnlineSkillWorld.Data(gunnerCharacter: false);                        // 职业 0 的角色在,职业 2 的不在
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        hero.ApplyOnlineSkills(GunnerData());
        Assert.NotNull(hero.OnlineSkillView);                                                 // 视图本身建得起来(技能目录在)

        List<SceneSprite> list = Build(town, hero);

        Assert.DoesNotContain(list, s => s.AnimationPath == "hud-skill" || s.AnimationPath == "hud-skill-level");
        Assert.Equal(new[] { 64, 60 }, list.Where(s => s.AnimationPath == "hud-sp").Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(Expected(art, new HudSkillState[0], 40), SkillParts(list));
    }

    // ------------------------------------------------------------------ 非鬼剑士:没有视图

    [Fact]
    public void AGunnerWithoutAViewKeepsTheBlankSlotsAndTheMainBooksPoints()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);

        foreach (OnlineSkillSyncData none in new[] { OnlineSkillSyncData.NotReceived, OnlineSkillSyncData.ParseFailed })
        {
            hero.ApplyOnlineSkills(none);
            List<SceneSprite> list = Build(town, hero);

            Assert.Null(hero.OnlineSkillView);
            Assert.DoesNotContain(list, s => s.AnimationPath == "hud-skill" || s.AnimationPath == "hud-skill-level");
            Assert.Equal(Expected(art, new HudSkillState[0], hero.SkillPoints), SkillParts(list));
        }
    }

    // ------------------------------------------------------------------ 鬼剑士

    [Fact]
    public void ASlayerDrawsTheServersSkillsFromTheMainBookAndItsPoints()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, data);
        Assert.DoesNotContain(Build(town, hero), s => s.AnimationPath == "hud-skill");       // 没数据前:主簿里没有技能
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(12, 0,
            new[] { R(201, 2, 0), R(202, 4, 1), R(203, 5, 2), R(211, 1, 100) },
            new[] { 201, 202, 203, 0, 0, 0 }));

        List<SceneSprite> list = Build(town, hero);

        Assert.Null(hero.OnlineSkillView);
        Assert.Equal(new[] { 201, 202, 203 }, list.Where(s => s.AnimationPath == "hud-skill").Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(new[] { 61, 62 }, list.Where(s => s.AnimationPath == "hud-sp").Select(s => (int)s.Frame.Rgba[2]).ToArray());   // "12"
        SkillBook book = hero.Skills;
        Assert.Equal(
            Expected(art, new[] { State(book, 0, 201), State(book, 1, 202), State(book, 2, 203) }, 12),
            SkillParts(list));
    }
}
