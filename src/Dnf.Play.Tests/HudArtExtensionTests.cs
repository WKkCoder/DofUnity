using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 扩展技能栏(<see cref="HudArt.Build"/> 的 <c>extension</c> 参数:服务端槽 198..203,热键 Q W E R T Y)。精灵是合成的"行号编码"色块,
/// 坐标全是手算的:第 n 格的左上角 (538 + 30n, 520);字母帧自带偏移(6 宽 (22,21)、7 宽 (21,21),与真实的 keyshortcut.img 一致),
/// 所以 Q E R 落在 (560 + 30n, 541),W、T、Y 的块左上角比这个规律少 1 像素。
/// </summary>
public class HudArtExtensionTests
{
    private const string IconImage = "Character/Test/SkillIcon.img";           // .skl 里的写法;图包里的名字是 sprite/ + 小写
    private const string IconKey = "sprite/character/test/skillicon.img";

    private static readonly char[] Letters = { 'Q', 'W', 'E', 'R', 'T', 'Y' };

    /// <summary>
    /// 底栏全套图,外加:扩展背景与六个字母帧(<see cref="AddExtensionFrames"/>)、
    /// 六个亮图标(帧 20 + n,标记色 100 + n)与六个灰图标(帧 30 + n,标记色 110 + n)。
    /// </summary>
    private static HudArtTests.FakeSprites Sprites(bool backdrop = true, bool letters = true)
    {
        HudArtTests.FakeSprites f = HudArtTests.Hud();
        AddExtensionFrames(f, backdrop, letters);
        for (int n = 0; n < 6; n++)
        {
            f.Frames[(IconKey, 20 + n)] = HudArtTests.Coded(28, 28, (byte)(100 + n));
            f.Frames[(IconKey, 30 + n)] = HudArtTests.Coded(28, 28, (byte)(110 + n));
        }
        return f;
    }

    /// <summary>给图集补上扩展行用的图:背景(标记色 70)与六个字母帧(标记色 = 字母的码值;Q E R 6×7 偏移 (22,21),W T Y 7×7 偏移 (21,21))。</summary>
    internal static void AddExtensionFrames(HudArtTests.FakeSprites f, bool backdrop = true, bool letters = true)
    {
        if (backdrop)
        {
            f.Frames[(HudArt.ExtensionSlotImage, HudArt.ExtensionSlotFrame)] = HudArtTests.Coded(28, 28, 70);
        }
        if (letters)
        {
            f.Frames[(HudArt.KeyShortcutImage, 71)] = HudArtTests.Coded(6, 7, (byte)'Q', 22, 21);
            f.Frames[(HudArt.KeyShortcutImage, 77)] = HudArtTests.Coded(7, 7, (byte)'W', 21, 21);
            f.Frames[(HudArt.KeyShortcutImage, 59)] = HudArtTests.Coded(6, 7, (byte)'E', 22, 21);
            f.Frames[(HudArt.KeyShortcutImage, 72)] = HudArtTests.Coded(6, 7, (byte)'R', 22, 21);
            f.Frames[(HudArt.KeyShortcutImage, 74)] = HudArtTests.Coded(7, 7, (byte)'T', 21, 21);
            f.Frames[(HudArt.KeyShortcutImage, 79)] = HudArtTests.Coded(7, 7, (byte)'Y', 21, 21);
        }
    }

    private static SkillDef Def(int n) => HudArtTests.SkillWithIcon(900 + n, IconImage, 20 + n, 30 + n);

    private static HudSkillState[] All(double cooldown = 0.0, int level = 0, bool usable = true) =>
        Enumerable.Range(0, 6).Select(n => new HudSkillState(n, Def(n), usable, cooldown, level)).ToArray();

    private static List<SceneSprite> Build(HudArt hud, IReadOnlyList<HudSkillState> extension, IReadOnlyList<HudSkillState> skills = null)
    {
        var list = new List<SceneSprite>();
        int order = 0;
        hud.Build(list, ref order, 7, 100, 100, 50, 50, skills, extension: extension);
        return list;
    }

    private static List<SceneSprite> Of(List<SceneSprite> sprites, string tag) => sprites.Where(s => s.AnimationPath == tag).ToList();

    private static bool IsExtension(SceneSprite s) => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal);

    private static List<(SpriteFrame Frame, int X, int Y, string Tag, int Alpha, int Rank)> Signature(IEnumerable<SceneSprite> sprites) =>
        sprites.Select(s => (s.Frame, s.ScreenX, s.ScreenY, s.AnimationPath, s.TintAlpha, s.LayerRank)).ToList();

    private static int Alpha(SpriteFrame f, int x, int y) => f.Rgba[(y * f.Width + x) * 4 + 3];

    // ------------------------------------------------------------------ 布局

    [Fact]
    public void SixStatesDrawSixBackdropsSixIconsAndSixLettersAtTheHandCalculatedPlaces()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        List<SceneSprite> list = Build(hud, All());

        // 背景:格 n 的左上角 (538 + 30n, 520),像素块 28×28(帧 0 自带偏移 0)
        List<SceneSprite> backdrops = Of(list, "hud-ext-slot");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, backdrops.Select(s => s.ScreenX).ToArray());
        Assert.All(backdrops, s =>
        {
            Assert.Equal(520, s.ScreenY);
            Assert.Equal(70, s.Frame.Rgba[2]);
            Assert.Equal((28, 28), (s.Frame.Width, s.Frame.Height));
        });

        // 图标:与背景同一批坐标,第 n 格是亮图标 100 + n
        List<SceneSprite> icons = Of(list, "hud-ext-skill");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, icons.Select(s => s.ScreenX).ToArray());
        Assert.All(icons, s => Assert.Equal(520, s.ScreenY));
        Assert.Equal(new[] { 100, 101, 102, 103, 104, 105 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());

        // 字母:块左上角 = 格的左上角 + 字形帧的偏移:Q 538 + 22、W 568 + 21、E 598 + 22、R 628 + 22、T 658 + 21、Y 688 + 21;y = 520 + 21
        List<SceneSprite> keys = Of(list, "hud-ext-key");
        Assert.Equal(new[] { 560, 589, 620, 650, 679, 709 }, keys.Select(s => s.ScreenX).ToArray());
        Assert.All(keys, s => Assert.Equal(541, s.ScreenY));
        Assert.Equal("QWERTY", new string(keys.Select(s => (char)s.Frame.Rgba[2]).ToArray()));

        // 没给主行就没有主行的精灵;全部在界面层
        Assert.DoesNotContain(list, s => s.AnimationPath == "hud-skill" || s.AnimationPath == "hud-skill-level" || s.AnimationPath == "hud-skill-cooldown");
        Assert.All(list, s => Assert.Equal(OverlayArt.UiRank, s.LayerRank));
    }

    [Fact]
    public void TheLetterFramesAreTheKeyshortcutFramesForTheVirtualKeyCodeMinusTen()
    {
        // keyshortcut.img 的帧号 = 键码 id,字母 A..Z 是 55..80,即虚拟键码(字母就是它的大写 ASCII 码)减 10
        Assert.Equal(Letters.Select(c => c - 10).ToArray(), HudArt.ExtensionKeyFrames);
        Assert.Equal(new[] { 71, 77, 59, 72, 74, 79 }, HudArt.ExtensionKeyFrames);
    }

    [Fact]
    public void ThePackKeysAndFrameNumbersAreTheOnesReadFromTheRealPack()
    {
        // 其它测试都用 HudArt 的常量搭假图包:常量写错了它们会跟着错。这里全用字面量搭,钉死读真实图包得到的结构——
        // 背景是 sprite/interface/exskillquickslot.img 的帧 0(唯一一帧);字母在 sprite/interface/keyshortcut.img,帧号 = 虚拟键码 − 10。
        HudArtTests.FakeSprites f = HudArtTests.Hud();
        f.Frames[("sprite/interface/exskillquickslot.img", 0)] = HudArtTests.Coded(28, 28, 70);
        foreach ((int frame, char letter, int width, int offsetX) in new[] { (71, 'Q', 6, 22), (77, 'W', 7, 21), (59, 'E', 6, 22), (72, 'R', 6, 22), (74, 'T', 7, 21), (79, 'Y', 7, 21) })
        {
            f.Frames[("sprite/interface/keyshortcut.img", frame)] = HudArtTests.Coded(width, 7, (byte)letter, offsetX, 21);
        }
        List<SceneSprite> list = Build(HudArt.TryCreate(f)!, new List<HudSkillState>());

        List<SceneSprite> backdrops = Of(list, "hud-ext-slot");
        Assert.Equal(6, backdrops.Count);
        Assert.All(backdrops, s => Assert.Equal(70, s.Frame.Rgba[2]));                   // 取到的是图包里的那一帧(缺图时的替身没有这个标记色)
        Assert.Equal("QWERTY", new string(Of(list, "hud-ext-key").Select(s => (char)s.Frame.Rgba[2]).ToArray()));
    }

    [Fact]
    public void ThreeStatesStillDrawAllSixBackdropsAndAllSixLettersButOnlyThreeIcons()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        var states = new[] { new HudSkillState(0, Def(0), true), new HudSkillState(2, Def(2), true), new HudSkillState(5, Def(5), true) };
        List<SceneSprite> list = Build(hud, states);

        Assert.Equal(6, Of(list, "hud-ext-slot").Count);
        Assert.Equal(6, Of(list, "hud-ext-key").Count);
        List<SceneSprite> icons = Of(list, "hud-ext-skill");
        Assert.Equal(new[] { 538, 598, 688 }, icons.Select(s => s.ScreenX).ToArray());
        Assert.Equal(new[] { 100, 102, 105 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
    }

    [Fact]
    public void AnEmptyButNonNullListIsStillAnExtensionRowWithBackdropsAndLettersButNoIcons()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        List<SceneSprite> list = Build(hud, new List<HudSkillState>());
        Assert.Equal(6, Of(list, "hud-ext-slot").Count);
        Assert.Equal(6, Of(list, "hud-ext-key").Count);
        Assert.Empty(Of(list, "hud-ext-skill"));
    }

    [Fact]
    public void StatesWithAnOutOfRangeSlotNoDefinitionOrNoIconAreIgnoredButTheBackdropsStay()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        var noIcon = new SkillDef(6, "skill/test/none.skl", new[] { new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, "[active]") }) });
        var states = new[]
        {
            new HudSkillState(-1, Def(0), true), new HudSkillState(HudArt.ExtensionSlotCount, Def(1), true),
            new HudSkillState(2, null!, true), new HudSkillState(3, noIcon, true),
        };
        List<SceneSprite> list = Build(hud, states);
        Assert.Empty(Of(list, "hud-ext-skill"));
        Assert.Equal(6, Of(list, "hud-ext-slot").Count);

        // 边界上的 0 与 5 要画
        List<SceneSprite> edge = Build(hud, new[] { new HudSkillState(0, Def(0), true), new HudSkillState(5, Def(5), true) });
        Assert.Equal(new[] { 538, 688 }, Of(edge, "hud-ext-skill").Select(s => s.ScreenX).ToArray());
    }

    // ------------------------------------------------------------------ 层次与"不给就逐个相同"

    [Fact]
    public void TheExtensionRowIsLayeredBackdropThenIconThenLevelThenShadeThenLetterAndAfterTheBarAndTheMainRow()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        var main = new[] { new HudSkillState(0, Def(0), true, 0.0, 1) };
        var ext = new[] { new HudSkillState(3, Def(3), true, 0.5, 4) };
        List<SceneSprite> list = Build(hud, ext, main);

        int Index(string tag, int nth = 0) => list.IndexOf(Of(list, tag)[nth]);

        Assert.Equal("hud-bar", list[0].AnimationPath);
        Assert.True(Index("hud-ext-slot", 0) > Index("hud-info"));              // 全在底栏与菜单按钮之后
        Assert.True(Index("hud-ext-slot", 5) < Index("hud-skill"));             // 六块背景都在所有技能图标之前
        Assert.True(Index("hud-skill") < Index("hud-ext-skill"));               // 扩展行的图标接在主行图标之后
        Assert.True(Index("hud-ext-skill") < Index("hud-ext-skill-level", 0));
        Assert.True(Index("hud-ext-skill-level", 0) < Index("hud-ext-skill-level", 1));
        Assert.True(Index("hud-ext-skill-level", 1) < Index("hud-ext-skill-cooldown"));
        Assert.True(Index("hud-ext-skill-cooldown") < Index("hud-key", 0));     // 遮罩在所有热键字母之下
        Assert.True(Index("hud-key", 5) < Index("hud-ext-key", 0));             // 扩展行字母排在主行字母之后
        Assert.Equal("hud-ext-key", list[^1].AnimationPath);                    // 最后一个就是 Y

        for (int i = 1; i < list.Count; i++)
        {
            Assert.True(list[i].SortKey > list[i - 1].SortKey);
        }
        Assert.Equal((6, 1, 2, 1, 6), (Of(list, "hud-ext-slot").Count, Of(list, "hud-ext-skill").Count, Of(list, "hud-ext-skill-level").Count,
            Of(list, "hud-ext-skill-cooldown").Count, Of(list, "hud-ext-key").Count));
    }

    [Fact]
    public void WithoutAnExtensionTheSequenceIsUnchangedAndWithOneOnlyExtensionSpritesAreInserted()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        var main = new[] { new HudSkillState(0, Def(0), true, 0.0, 12), new HudSkillState(1, Def(1), false, 0.25, 3, true), new HudSkillState(4, Def(4), true) };

        // 不带这个参数(没有扩展行之前的调用写法)与显式传 null:逐个相同(同一个帧对象、坐标、标签、整体不透明度、层次大类、排序键)
        var omitted = new List<SceneSprite>();
        int order = 0;
        hud.Build(omitted, ref order, 7, 100, 100, 50, 50, main);
        List<SceneSprite> explicitNull = Build(hud, null, main);
        Assert.Equal(Signature(omitted), Signature(explicitNull));
        Assert.Equal(omitted.Select(s => s.SortKey).ToArray(), explicitNull.Select(s => s.SortKey).ToArray());
        Assert.Equal(omitted.Count, explicitNull.Count);
        Assert.DoesNotContain(omitted, IsExtension);

        // 给了扩展行:去掉扩展精灵,剩下的与没给时逐个相同(排序键会顺延,不比)
        List<SceneSprite> withExtension = Build(hud, All(0.5, 5), main);
        Assert.Contains(withExtension, IsExtension);
        Assert.Equal(Signature(omitted), Signature(withExtension.Where(s => !IsExtension(s))));
    }

    // ------------------------------------------------------------------ Lv.N 小字与冷却遮罩

    [Fact]
    public void LevelLabelAndCooldownShadeAreDrawnLikeTheMainRowFromTheExtensionCellOrigin()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        // 第 2 格(左上角 (598, 520)):灰图标(放不了)、灰小字、冷却一半、等级 3
        var state = new HudSkillState(2, Def(2), false, 0.5, 3, true);
        List<SceneSprite> ext = Build(hud, new[] { state });

        SceneSprite icon = Of(ext, "hud-ext-skill").Single();
        Assert.Equal((598, 520, 112), (icon.ScreenX, icon.ScreenY, (int)icon.Frame.Rgba[2]));      // 灰图标 110 + 2

        // "Lv." 帧(11×7)放在 (598 + 10 - 1, 520 + 1 - 1);数字 "3"(填充 3 宽,帧 5 宽)放在 (598 + 26 - 3, 520)
        List<SceneSprite> labels = Of(ext, "hud-ext-skill-level");
        Assert.Equal(2, labels.Count);
        Assert.Equal((607, 520, 11, 7), (labels[0].ScreenX, labels[0].ScreenY, labels[0].Frame.Width, labels[0].Frame.Height));
        Assert.Equal((621, 520, 5, 7), (labels[1].ScreenX, labels[1].ScreenY, labels[1].Frame.Width, labels[1].Frame.Height));
        Assert.Equal((132, 132, 132, 255), (labels[0].Frame.Rgba[(1 * 11 + 1) * 4], labels[0].Frame.Rgba[(1 * 11 + 1) * 4 + 1], labels[0].Frame.Rgba[(1 * 11 + 1) * 4 + 2],
            labels[0].Frame.Rgba[(1 * 11 + 1) * 4 + 3]));                                          // 灰小字的填充

        // 遮罩:冷却一半 = 28 × 0.5 = 14 行,从格顶往下盖,整体不透明度 128
        SceneSprite shade = Of(ext, "hud-ext-skill-cooldown").Single();
        Assert.Equal((598, 520, 28, 14, 128), (shade.ScreenX, shade.ScreenY, shade.Frame.Width, shade.Frame.Height, shade.TintAlpha));

        // 与主行对照:同一个状态,小字与遮罩是同一批帧对象,只是 y 差 38(558 − 520)
        List<SceneSprite> main = Build(hud, null, new[] { state });
        Assert.Same(Of(main, "hud-skill-level")[0].Frame, labels[0].Frame);
        Assert.Same(Of(main, "hud-skill-level")[1].Frame, labels[1].Frame);
        Assert.Same(Of(main, "hud-skill-cooldown").Single().Frame, shade.Frame);
        Assert.Equal((598, 558), (Of(main, "hud-skill").Single().ScreenX, Of(main, "hud-skill").Single().ScreenY));
        Assert.Equal((607, 558), (Of(main, "hud-skill-level")[0].ScreenX, Of(main, "hud-skill-level")[0].ScreenY));

        // 亮的状态用亮图标与金色小字;等级 0 与没在冷却的不画小字和遮罩
        List<SceneSprite> lit = Build(hud, new[] { new HudSkillState(2, Def(2), true, 0.0, 0) });
        Assert.Equal(102, Of(lit, "hud-ext-skill").Single().Frame.Rgba[2]);
        Assert.Empty(Of(lit, "hud-ext-skill-level"));
        Assert.Empty(Of(lit, "hud-ext-skill-cooldown"));
    }

    // ------------------------------------------------------------------ 图包缺东西

    [Fact]
    public void WithoutTheBackdropFrameTheSixCellsGetAReplicaWithTheRealAlphaStructureAndEverythingElseStillDraws()
    {
        HudArt hud = HudArt.TryCreate(Sprites(backdrop: false))!;
        List<SceneSprite> list = Build(hud, new[] { new HudSkillState(1, Def(1), true) });

        List<SceneSprite> backdrops = Of(list, "hud-ext-slot");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, backdrops.Select(s => s.ScreenX).ToArray());
        Assert.All(backdrops, s => Assert.Equal(520, s.ScreenY));

        // 六格共用同一个替身对象,再建一次也是同一个(GPU 端按帧对象缓存贴图)
        SpriteFrame f = backdrops[0].Frame;
        Assert.All(backdrops, s => Assert.Same(f, s.Frame));
        Assert.Same(f, Of(Build(hud, All()), "hud-ext-slot")[3].Frame);
        Assert.Equal((28, 28, 0, 0, 28, 28), (f.Width, f.Height, f.OffsetX, f.OffsetY, f.CanvasWidth, f.CanvasHeight));

        // 不透明度的结构照真实那一帧:四角透明;外圈一圈 0x99;内圈四个内角 0x88;其余内部 0x66
        Assert.Equal(new[] { 0, 0, 0, 0 }, new[] { Alpha(f, 0, 0), Alpha(f, 27, 0), Alpha(f, 0, 27), Alpha(f, 27, 27) });
        Assert.Equal(new[] { 0x99, 0x99, 0x99, 0x99, 0x99, 0x99, 0x99, 0x99 },
            new[] { Alpha(f, 1, 0), Alpha(f, 14, 0), Alpha(f, 26, 0), Alpha(f, 0, 1), Alpha(f, 0, 26), Alpha(f, 27, 14), Alpha(f, 14, 27), Alpha(f, 26, 27) });
        Assert.Equal(new[] { 0x88, 0x88, 0x88, 0x88 }, new[] { Alpha(f, 1, 1), Alpha(f, 26, 1), Alpha(f, 1, 26), Alpha(f, 26, 26) });
        Assert.Equal(new[] { 0x66, 0x66, 0x66, 0x66, 0x66, 0x66 },
            new[] { Alpha(f, 2, 1), Alpha(f, 1, 2), Alpha(f, 2, 2), Alpha(f, 13, 13), Alpha(f, 25, 26), Alpha(f, 26, 25) });

        // 个数与颜色:672 + 4 个内部,104 个外圈,4 个透明角;颜色纯黑
        var counts = new Dictionary<int, int>();
        for (int y = 0; y < 28; y++)
        {
            for (int x = 0; x < 28; x++)
            {
                int a = Alpha(f, x, y);
                counts[a] = counts.TryGetValue(a, out int c) ? c + 1 : 1;
                Assert.Equal((0, 0, 0), (f.Rgba[(y * 28 + x) * 4], f.Rgba[(y * 28 + x) * 4 + 1], f.Rgba[(y * 28 + x) * 4 + 2]));
            }
        }
        Assert.Equal(4, counts.Count);
        Assert.Equal((4, 104, 4, 672), (counts[0], counts[0x99], counts[0x88], counts[0x66]));

        // 缺背景不影响图标与字母
        Assert.Single(Of(list, "hud-ext-skill"));
        Assert.Equal(6, Of(list, "hud-ext-key").Count);
    }

    [Fact]
    public void ARealBackdropFrameIsUsedAsIsAndItsOffsetIsAddedToTheCellOrigin()
    {
        HudArtTests.FakeSprites sprites = Sprites(backdrop: false);
        sprites.Frames[(HudArt.ExtensionSlotImage, HudArt.ExtensionSlotFrame)] = HudArtTests.Coded(28, 28, 71, 2, 3);
        HudArt hud = HudArt.TryCreate(sprites)!;
        List<SceneSprite> backdrops = Of(Build(hud, All()), "hud-ext-slot");
        Assert.Equal(new[] { 540, 570, 600, 630, 660, 690 }, backdrops.Select(s => s.ScreenX).ToArray());   // 格原点 + 帧偏移 2
        Assert.All(backdrops, s => Assert.Equal(523, s.ScreenY));                                           // 520 + 3
        Assert.All(backdrops, s => Assert.Equal(71, s.Frame.Rgba[2]));                                      // 图包里的帧,不是替身
    }

    [Fact]
    public void AMissingLetterFrameMeansThatLetterIsNotDrawnAndNoOtherGlyphTakesItsPlace()
    {
        HudArtTests.FakeSprites sprites = Sprites();
        sprites.Frames.Remove((HudArt.KeyShortcutImage, 77));            // W
        sprites.Frames.Remove((HudArt.KeyShortcutImage, 79));            // Y
        List<SceneSprite> keys = Of(Build(HudArt.TryCreate(sprites)!, All()), "hud-ext-key");
        Assert.Equal("QERT", new string(keys.Select(s => (char)s.Frame.Rgba[2]).ToArray()));
        Assert.Equal(new[] { 560, 620, 650, 679 }, keys.Select(s => s.ScreenX).ToArray());

        // 一个字母帧都没有:不画字母,背景、图标与主行字母照画
        HudArt bare = HudArt.TryCreate(Sprites(letters: false))!;
        List<SceneSprite> list = Build(bare, All(), new[] { new HudSkillState(0, Def(0), true) });
        Assert.Empty(Of(list, "hud-ext-key"));
        Assert.Equal(6, Of(list, "hud-ext-slot").Count);
        Assert.Equal(6, Of(list, "hud-ext-skill").Count);
        Assert.Equal(6, Of(list, "hud-key").Count);
    }

    [Fact]
    public void TheSameFramesAreReusedAcrossBuildsSoTheGpuTextureCacheDoesNotGrow()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        List<SceneSprite> a = Build(hud, All());
        List<SceneSprite> b = Build(hud, All());
        Assert.Same(Of(a, "hud-ext-slot")[0].Frame, Of(b, "hud-ext-slot")[5].Frame);
        for (int i = 0; i < 6; i++)
        {
            Assert.Same(Of(a, "hud-ext-key")[i].Frame, Of(b, "hud-ext-key")[i].Frame);
            Assert.Same(Of(a, "hud-ext-skill")[i].Frame, Of(b, "hud-ext-skill")[i].Frame);
        }
    }

    // ------------------------------------------------------------------ 不盖别的东西

    [Fact]
    public void TheExtensionRowStaysInsideItsSixCellsAndClearOfTheOrbsTheMenuAndTheMainRow()
    {
        HudArt hud = HudArt.TryCreate(Sprites())!;
        List<SceneSprite> list = Build(hud, All(0.5, 12, false), All(0.5, 12));

        List<SceneSprite> ext = list.Where(IsExtension).ToList();
        List<SceneSprite> rest = list.Where(s => !IsExtension(s) && s.AnimationPath != "hud-bar").ToList();   // 整条底栏大部分是透明的,不参与
        Assert.NotEmpty(ext);
        Assert.Contains(rest, s => s.AnimationPath == "hud-hp");
        Assert.Contains(rest, s => s.AnimationPath == "hud-mp");
        Assert.Contains(rest, s => s.AnimationPath == "hud-menu");
        Assert.Contains(rest, s => s.AnimationPath == "hud-skill");

        foreach (SceneSprite e in ext)
        {
            Assert.InRange(e.ScreenX, 538, 716 - e.Frame.Width);       // 六格的外框 538..715
            Assert.InRange(e.ScreenY, 520, 548 - e.Frame.Height);      // 格高 28:520..547
            foreach (SceneSprite r in rest)
            {
                bool overlap = e.ScreenX < r.ScreenX + r.Frame.Width && r.ScreenX < e.ScreenX + e.Frame.Width
                    && e.ScreenY < r.ScreenY + r.Frame.Height && r.ScreenY < e.ScreenY + e.Frame.Height;
                Assert.False(overlap, e.AnimationPath + " 与 " + r.AnimationPath + " 重叠");
            }
        }
    }
}
