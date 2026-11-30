using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 城镇底栏的扩展技能栏(I-5):联网主角有服务端的扩展行数据、并且至少一格的技能号在所属技能簿里认得时,主行上方多画一排;
/// 否则整份精灵序列与没有这个功能时逐个相同。精灵是合成的纯色块(<see cref="OnlineSkillWorld.Sprites"/> 加上 <see cref="HudArtExtensionTests.AddExtensionFrames"/>:
/// 图标颜色标记 = 技能号,背景 70,字母 = 码值);位置与层次的规则本身由 <see cref="HudArtExtensionTests"/> 管,这里验证"画不画、画什么、取自哪本簿、什么时候重排"。
/// </summary>
public class TownHudExtensionRowTests
{
    private static OnlineSkillRow R(int id, int level, int slot = 0) => OnlineSkillWorld.Row(id, level, slot);

    private static (TownHud Town, HudArt Art) Hud(GameData data)
    {
        HudArtTests.FakeSprites sprites = OnlineSkillWorld.Sprites();
        HudArtExtensionTests.AddExtensionFrames(sprites);
        HudArt art = HudArt.For(sprites);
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

    private static bool IsExtension(SceneSprite s) => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal);

    private static List<SceneSprite> Of(List<SceneSprite> list, string tag) => list.Where(s => s.AnimationPath == tag).ToList();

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

    private static (string, int, int, int, int, int)[] Prints(IEnumerable<SceneSprite> list) => list.Select(Print).ToArray();

    private static HudSkillState State(SkillBook book, int slot, int skillId) => new HudSkillState(slot, book.Catalog.Find(skillId), true, 0.0, book.LevelOf(skillId), false);

    /// <summary>期望:让同一个底栏直接画这些扩展行状态,取其中的扩展行精灵。</summary>
    private static (string, int, int, int, int, int)[] ExpectedExtension(HudArt art, IReadOnlyList<HudSkillState> states)
    {
        var list = new List<SceneSprite>();
        int order = 0;
        art.Build(list, ref order, 52, 100, 100, 50, 50, new HudSkillState[0], null, null, null, states);
        return Prints(list.Where(IsExtension));
    }

    private static OnlineSkillSyncData GunnerData(int[] extension) => OnlineSkillWorld.Sync(40, 1,
        new[] { R(231, 3, 0), R(232, 5, 1), R(233, 2, 2), R(234, 4, 198), R(235, 6, 200) },
        new[] { 231, 232, 233, 0, 0, 0 },
        extension);

    // ------------------------------------------------------------------ 画

    [Fact]
    public void AnOnlineGunnerWithKnownExtensionSkillsGetsTheSecondRowDrawnFromItsViewBook()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        hero.ApplyOnlineSkills(GunnerData(new[] { 234, 0, 235, 0, 0, 999 }));         // 999 在枪手的目录里没有

        List<SceneSprite> list = Build(town, hero);

        Assert.Equal(6, Of(list, "hud-ext-slot").Count);
        Assert.Equal(6, Of(list, "hud-ext-key").Count);
        List<SceneSprite> icons = Of(list, "hud-ext-skill");
        Assert.Equal(new[] { 538, 598 }, icons.Select(s => s.ScreenX).ToArray());      // 格 0 与格 2
        Assert.All(icons, s => Assert.Equal(520, s.ScreenY));
        Assert.Equal(new[] { 234, 235 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(4, Of(list, "hud-ext-skill-level").Count);                        // 两个技能各 "Lv." 与数字两块

        // 与"让底栏直接画这两个状态"逐个相同(等级取视图簿:234 学到 4 级、235 学到 6 级)
        SkillBook book = hero.OnlineSkillView.Skills;
        Assert.Equal(new[] { 4, 6 }, new[] { book.LevelOf(234), book.LevelOf(235) });
        Assert.Equal(ExpectedExtension(art, new[] { State(book, 0, 234), State(book, 2, 235) }), Prints(list.Where(IsExtension)));

        // 主行不受影响:仍是视图簿快捷栏的 231 232 233,在 y = 558
        List<SceneSprite> main = Of(list, "hud-skill");
        Assert.Equal(new[] { 231, 232, 233 }, main.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.All(main, s => Assert.Equal(558, s.ScreenY));
    }

    [Fact]
    public void AnOnlineSlayerGetsTheSecondRowFromItsMainBookToo()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, data);
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(12, 0,
            new[] { R(201, 2, 0), R(204, 2, 198), R(205, 1, 199), R(206, 7, 203) },
            new[] { 201, 0, 0, 0, 0, 0 },
            new[] { 204, 205, 0, 0, 0, 206 }));

        List<SceneSprite> list = Build(town, hero);

        Assert.Null(hero.OnlineSkillView);
        List<SceneSprite> icons = Of(list, "hud-ext-skill");
        Assert.Equal(new[] { 538, 568, 688 }, icons.Select(s => s.ScreenX).ToArray());   // 格 0、1、5
        Assert.Equal(new[] { 204, 205, 206 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(6, Of(list, "hud-ext-slot").Count);
        Assert.Equal(6, Of(list, "hud-ext-key").Count);
        SkillBook book = hero.Skills;
        Assert.Equal(ExpectedExtension(art, new[] { State(book, 0, 204), State(book, 1, 205), State(book, 5, 206) }), Prints(list.Where(IsExtension)));
        Assert.Equal(new[] { 201 }, Of(list, "hud-skill").Select(s => (int)s.Frame.Rgba[2]).ToArray());
    }

    // ------------------------------------------------------------------ 不画:整份序列逐个同以前

    [Fact]
    public void WithoutAnyKnownExtensionSkillTheWholeSequenceIsIdenticalToOneWithoutExtensionData()
    {
        foreach (int job in new[] { OnlineSkillWorld.SlayerJob, OnlineSkillWorld.GunnerJob })
        {
            GameData data = OnlineSkillWorld.Data();
            int a = job == OnlineSkillWorld.SlayerJob ? 201 : 231;
            OnlineSkillRow[] rows = { R(a, 3, 0), R(a + 1, 2, 1) };
            int[] quick = { a, a + 1, 0, 0, 0, 0 };

            (TownHud plainTown, _) = Hud(data);
            HeroProgress plain = OnlineSkillWorld.Hero(job, data);
            plain.ApplyOnlineSkills(OnlineSkillWorld.Sync(5, 0, rows, quick));                                           // 扩展行六个空格
            List<SceneSprite> baseline = Build(plainTown, plain);

            foreach (int[] extension in new[]
                     {
                         new[] { 900, 901, 902, 903, 904, 905 },                                                        // 都是目录里没有的号
                         new[] { 0, 0, 0, 0, 0, 999 },                                                                  // 空格加一个陌生号
                         new[] { job == OnlineSkillWorld.SlayerJob ? 231 : 201, 0, 0, 0, 0, 0 },                        // 另一个职业的技能号
                     })
            {
                (TownHud town, _) = Hud(data);
                HeroProgress hero = OnlineSkillWorld.Hero(job, data);
                hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(5, 0, rows, quick, extension));
                List<SceneSprite> list = Build(town, hero);

                Assert.DoesNotContain(list, IsExtension);                                                               // 连背景与字母都不画
                Assert.Equal(Prints(baseline), Prints(list));
                Assert.Equal(baseline.Select(s => s.SortKey).ToArray(), list.Select(s => s.SortKey).ToArray());
            }
        }
    }

    [Fact]
    public void WithoutServerSkillDataOrWithoutAViewThereIsNoExtensionRow()
    {
        GameData data = OnlineSkillWorld.Data();

        // 没收到 / 读不通:不动,没有扩展行
        foreach (OnlineSkillSyncData none in new[] { OnlineSkillSyncData.NotReceived, OnlineSkillSyncData.ParseFailed })
        {
            foreach (int job in new[] { OnlineSkillWorld.SlayerJob, OnlineSkillWorld.GunnerJob })
            {
                (TownHud town, _) = Hud(data);
                HeroProgress hero = OnlineSkillWorld.Hero(job, data);
                hero.ApplyOnlineSkills(none);
                Assert.DoesNotContain(Build(town, hero), IsExtension);
                Assert.Equal(0, town.ExtensionRebuildCount);                              // 没有扩展行数据就什么也不排(主簿在,也不拿它去排)
            }
        }

        // 非鬼剑士的职业没有技能列表:数据落不下去(没有视图),也就没有扩展行
        GameData noGunnerList = OnlineSkillWorld.Data(gunnerSkills: false);
        (TownHud townNoList, _) = Hud(noGunnerList);
        HeroProgress noView = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, noGunnerList);
        noView.ApplyOnlineSkills(GunnerData(new[] { 234, 0, 0, 0, 0, 0 }));
        Assert.Null(noView.OnlineSkillView);
        Assert.DoesNotContain(Build(townNoList, noView), IsExtension);

        // 离线主角:没有扩展行数据
        (TownHud townOffline, _) = Hud(data);
        Assert.DoesNotContain(Build(townOffline, ExpTests.Progress(10)), IsExtension);
        Assert.Equal(0, townOffline.ExtensionRebuildCount);
        Assert.Equal(0, townNoList.ExtensionRebuildCount);
    }

    [Fact]
    public void ANonSlayerNeverRecognisesExtensionSkillsAgainstTheFallbackMainBook()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, _) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        Assert.NotNull(hero.Skills.Catalog.Find(201));                                  // 前提:退回用的主簿是鬼剑士的目录,认得 201

        // 扩展行放的是 201(鬼剑士的号):枪手的视图簿不认得,不能拿主簿来认
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0, new[] { R(231, 1, 0) }, new[] { 231, 0, 0, 0, 0, 0 }, new[] { 201, 202, 0, 0, 0, 0 }));
        Assert.NotNull(hero.OnlineSkillView);
        Assert.DoesNotContain(Build(town, hero), IsExtension);

        // 反过来:鬼剑士的扩展行里放枪手的号,主簿不认得
        (TownHud slayerTown, _) = Hud(data);
        HeroProgress slayer = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, data);
        slayer.ApplyOnlineSkills(OnlineSkillWorld.Sync(0, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 231, 232, 0, 0, 0, 0 }));
        Assert.DoesNotContain(Build(slayerTown, slayer), IsExtension);
    }

    // ------------------------------------------------------------------ 刷新

    [Fact]
    public void TheStatesAreRebuiltOnlyWhenTheBookItsVersionOrTheDataChanges()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, HudArt art) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, data);
        OnlineSkillSyncData first = GunnerData(new[] { 234, 235, 0, 0, 0, 0 });
        hero.ApplyOnlineSkills(first);
        Assert.Equal(0, town.ExtensionRebuildCount);

        // 第一次画排一次;同样的输入再画多少次都不再排
        Assert.Equal(2, Of(Build(town, hero), "hud-ext-skill").Count);
        Assert.Equal(1, town.ExtensionRebuildCount);
        Build(town, hero);
        Build(town, hero);
        Assert.Equal(1, town.ExtensionRebuildCount);

        // 只有簿子换了(重新应用同一份数据对象:新视图、新簿子,变化次数与旧的相同,扩展行数据是同一个对象):也要重排,画出的东西不变
        SkillBook oldBook = hero.OnlineSkillView.Skills;
        IReadOnlyList<int> oldCells = hero.OnlineExtensionCells;
        List<SceneSprite> before = Build(town, hero);
        hero.ApplyOnlineSkills(first);
        SkillBook book = hero.OnlineSkillView.Skills;
        Assert.NotSame(oldBook, book);
        Assert.Equal(oldBook.Version, book.Version);
        Assert.Same(oldCells, hero.OnlineExtensionCells);
        List<SceneSprite> again = Build(town, hero);
        Assert.Equal(2, town.ExtensionRebuildCount);
        Assert.Equal(Prints(before.Where(IsExtension)), Prints(again.Where(IsExtension)));
        Assert.Equal(ExpectedExtension(art, new[] { State(book, 0, 234), State(book, 1, 235) }), Prints(again.Where(IsExtension)));

        // 只有簿子的变化次数变了(同一本簿子、同一份数据):重排,而且画出新的等级——235 退成没学会(等级 0,不画小字)
        book.Restore(new[] { new KeyValuePair<int, int>(234, 9) }, null, 0, 0);
        List<SceneSprite> restored = Build(town, hero);
        Assert.Equal(3, town.ExtensionRebuildCount);
        Assert.Equal(2, Of(restored, "hud-ext-skill").Count);                         // 235 还认得,仍在格里
        Assert.Equal(2, Of(restored, "hud-ext-skill-level").Count);                   // 但只剩 234 有等级小字
        Assert.Equal(ExpectedExtension(art, new[] { State(book, 0, 234), State(book, 1, 235) }), Prints(restored.Where(IsExtension)));
        Build(town, hero);
        Assert.Equal(3, town.ExtensionRebuildCount);

        // 换一份扩展行数据:重排,画新的格
        hero.ApplyOnlineSkills(GunnerData(new[] { 0, 0, 0, 0, 0, 235 }));
        List<SceneSprite> changed = Build(town, hero);
        Assert.Equal(4, town.ExtensionRebuildCount);
        Assert.Equal(new[] { 688 }, Of(changed, "hud-ext-skill").Select(s => s.ScreenX).ToArray());
    }

    [Fact]
    public void ASlayerRebuildsTheSecondRowWhenAnotherSyncChangesTheSameBookAndGoesBlankWhenNothingIsKnownAnymore()
    {
        GameData data = OnlineSkillWorld.Data();
        (TownHud town, _) = Hud(data);
        HeroProgress hero = OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob, data);
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(1, 0, new[] { R(201, 1, 0), R(204, 2, 198) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 204, 0, 0, 0, 0, 0 }));
        SkillBook book = hero.Skills;
        Assert.Equal(new[] { 538 }, Of(Build(town, hero), "hud-ext-skill").Select(s => s.ScreenX).ToArray());

        // 同一本主簿被重新还原(变化次数加一),扩展行换了一格
        int version = book.Version;
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(1, 0, new[] { R(201, 1, 0), R(205, 3, 199) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 0, 0, 205, 0, 0, 0 }));
        Assert.Same(book, hero.Skills);
        Assert.True(book.Version > version);
        List<SceneSprite> list = Build(town, hero);
        Assert.Equal(new[] { 598 }, Of(list, "hud-ext-skill").Select(s => s.ScreenX).ToArray());
        Assert.Equal(205, Of(list, "hud-ext-skill").Single().Frame.Rgba[2]);
        Assert.Equal(2, town.ExtensionRebuildCount);

        // 再换成目录里谁都不认得的号:扩展行整个消失(背景与字母也不画)
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(1, 0, new[] { R(201, 1, 0) }, new[] { 201, 0, 0, 0, 0, 0 }, new[] { 900, 0, 0, 0, 0, 0 }));
        Assert.DoesNotContain(Build(town, hero), IsExtension);
        Assert.Equal(3, town.ExtensionRebuildCount);
        Build(town, hero);
        Assert.Equal(3, town.ExtensionRebuildCount);                                 // 没有可画的格也缓存,不逐帧重排
    }
}
