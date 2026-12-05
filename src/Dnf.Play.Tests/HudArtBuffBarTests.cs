using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(件 B):增益图标栏的画法(<see cref="HudArt.BuildBuffBar"/>)。精灵是合成的"行号编码"色块(像素 (x, y) = (R = y, G = x, B = 标记色)),
/// 验证的是版式规则:每格的位置与层次、遮罩的行数、发数小字的位置与右对齐、缺图标时的占位方块与匿名号、最多画几格。
/// 位置、格子大小、字体全是本工程自己的设计,没有与原版界面对照过,所以这里钉的是"本工程的设计值",不是原版的量。
/// </summary>
public class HudArtBuffBarTests
{
    private const string Image = BuffBarModelTests.IconImage;
    private const string Key = "sprite/character/gunner/test/bufficon.img";

    /// <summary>图标帧 n 的标记色 = 100 + n。</summary>
    private static HudArt Art(Action<HudArtTests.FakeSprites> setup = null)
    {
        HudArtTests.FakeSprites sprites = HudArtTests.Hud();
        for (int f = 0; f < 20; f++)
        {
            sprites.Frames[(Key, f)] = HudArtTests.Coded(28, 28, (byte)(100 + f));
        }
        setup?.Invoke(sprites);
        return HudArt.TryCreate(sprites)!;
    }

    private static List<SceneSprite> Draw(HudArt art, IReadOnlyList<BuffBarEntry> entries, int start = 0, int? end = null)
    {
        var list = new List<SceneSprite>();
        int order = start;
        art.BuildBuffBar(list, ref order, entries);
        Assert.Equal(end ?? start + list.Count, order);                 // 每加一个精灵,order 恰好 +1
        return list;
    }

    private static BuffBarEntry Timed(double fraction, int frame = 0, string label = "S21", string image = Image, int skillId = 900)
    {
        return new BuffBarEntry(BuffBarKind.Timed, skillId, 0, image, frame, label, fraction, 0, false);
    }

    private static BuffBarEntry Ammo(int shots, bool fading = false, double fraction = 1.0, int frame = 0, string label = "S04", string image = Image, int skillId = 901)
    {
        return new BuffBarEntry(BuffBarKind.Ammo, skillId, 0, image, frame, label, fraction, shots, fading);
    }

    private static string[] Tags(IEnumerable<SceneSprite> list) => list.Select(s => s.AnimationPath).ToArray();

    private static SceneSprite Only(IEnumerable<SceneSprite> list, string tag) => list.Single(s => s.AnimationPath == tag);

    private static (int R, int G, int B, int A) Pixel(SpriteFrame f, int x, int y)
    {
        int o = (y * f.Width + x) * 4;
        return (f.Rgba[o], f.Rgba[o + 1], f.Rgba[o + 2], f.Rgba[o + 3]);
    }

    // ------------------------------------------------------------------ 空与单格

    [Fact]
    public void Nothing_to_draw_adds_nothing_and_leaves_the_order_alone()
    {
        HudArt art = Art();

        Assert.Empty(Draw(art, null, 7));
        Assert.Empty(Draw(art, Array.Empty<BuffBarEntry>(), 7));
    }

    [Fact]
    public void A_full_timed_cell_is_the_backdrop_then_the_icon_at_the_cell_origin_with_no_shade()
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, frame: 3) }, 50);

        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon" }, Tags(list));
        Assert.Equal(new[] { 50, 51 }, list.Select(s => s.SortKey).ToArray());
        Assert.All(list, s => Assert.Equal((HudArt.BuffBarX, HudArt.BuffBarY), (s.ScreenX, s.ScreenY)));
        Assert.Equal((6, 8), (HudArt.BuffBarX, HudArt.BuffBarY));
        Assert.Equal(103, list[1].Frame.Rgba[2]);                       // 帧 3 的标记色
        Assert.Equal((28, 28), (list[1].Frame.Width, list[1].Frame.Height));
    }

    [Fact]
    public void The_backdrop_is_the_slot_art_when_the_pack_has_it_and_the_same_stand_in_for_every_cell_when_not()
    {
        HudArt withArt = Art(s => s.Frames[(HudArt.ExtensionSlotImage, HudArt.ExtensionSlotFrame)] = HudArtTests.Coded(28, 28, 70));
        Assert.Equal(70, Only(Draw(withArt, new[] { Timed(1.0) }), "hud-buff-slot").Frame.Rgba[2]);

        HudArt without = Art();
        List<SceneSprite> list = Draw(without, new[] { Timed(1.0), Timed(1.0, skillId: 901) });
        List<SceneSprite> slots = list.Where(s => s.AnimationPath == "hud-buff-slot").ToList();
        Assert.Equal(2, slots.Count);
        Assert.Same(slots[0].Frame, slots[1].Frame);
        SpriteFrame stand = slots[0].Frame;
        Assert.Equal(new[] { 0, HudArt.ExtensionBackdropEdgeAlpha, HudArt.ExtensionBackdropInnerCornerAlpha, HudArt.ExtensionBackdropInnerAlpha },
            new[] { Pixel(stand, 0, 0).A, Pixel(stand, 5, 0).A, Pixel(stand, 1, 1).A, Pixel(stand, 14, 14).A });
    }

    [Fact]
    public void The_slot_art_backdrop_carries_its_own_offset_like_the_extension_slots_do()
    {
        HudArt art = Art(s => s.Frames[(HudArt.ExtensionSlotImage, HudArt.ExtensionSlotFrame)] = HudArtTests.Coded(28, 28, 70, 3, 2));

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, frame: 0) });

        SceneSprite slot = Only(list, "hud-buff-slot");
        Assert.Equal((6 + 3, 8 + 2), (slot.ScreenX, slot.ScreenY));                    // 背景图自带的偏移照加(与扩展槽的背景同一个口径)
        Assert.Equal((6, 8), (Only(list, "hud-buff-icon").ScreenX, Only(list, "hud-buff-icon").ScreenY));   // 图标不受背景偏移影响
    }

    [Fact]
    public void The_icon_block_lands_on_the_cell_origin_whatever_offset_the_frame_carries()
    {
        HudArt art = Art(s => s.Frames[(Key, 0)] = HudArtTests.Coded(28, 28, 100, 3, 2));

        SceneSprite icon = Only(Draw(art, new[] { Timed(1.0, frame: 0) }), "hud-buff-icon");

        Assert.Equal((6, 8), (icon.ScreenX, icon.ScreenY));
    }

    // ------------------------------------------------------------------ 多格

    [Fact]
    public void Cells_run_left_to_right_one_pitch_apart_on_the_same_row()
    {
        HudArt art = Art();
        BuffBarEntry[] entries = { Timed(1.0, frame: 0, skillId: 1), Timed(1.0, frame: 1, skillId: 2), Ammo(3, frame: 2) };

        List<SceneSprite> list = Draw(art, entries);

        List<SceneSprite> icons = list.Where(s => s.AnimationPath == "hud-buff-icon").ToList();
        Assert.Equal(new[] { 6, 38, 70 }, icons.Select(s => s.ScreenX).ToArray());
        Assert.All(icons, s => Assert.Equal(8, s.ScreenY));
        Assert.Equal(new[] { 100, 101, 102 }, icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(new[] { 6, 38, 70 }, list.Where(s => s.AnimationPath == "hud-buff-slot").Select(s => s.ScreenX).ToArray());
        Assert.Equal((6, 38, 70, 262), (HudArt.BuffCellX(0), HudArt.BuffCellX(1), HudArt.BuffCellX(2), HudArt.BuffCellX(8)));
        Assert.Equal(32, HudArt.BuffCellPitch);
        // 每一格的精灵连在一起,先画的格先出现
        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon", "hud-buff-slot", "hud-buff-icon", "hud-buff-slot", "hud-buff-icon", "hud-buff-count" }, Tags(list));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    [InlineData(10, 9)]
    [InlineData(14, 9)]
    public void At_most_nine_cells_are_drawn_and_they_are_the_first_ones(int given, int drawn)
    {
        HudArt art = Art();
        BuffBarEntry[] entries = Enumerable.Range(0, given).Select(i => Timed(1.0, frame: i, skillId: 800 + i)).ToArray();

        List<SceneSprite> icons = Draw(art, entries).Where(s => s.AnimationPath == "hud-buff-icon").ToList();

        Assert.Equal(9, HudArt.BuffBarMaxCells);
        Assert.Equal(drawn, icons.Count);
        Assert.Equal(Enumerable.Range(0, drawn).Select(i => 100 + i).ToArray(), icons.Select(s => (int)s.Frame.Rgba[2]).ToArray());
        Assert.Equal(6 + 32 * (drawn - 1), icons[drawn - 1].ScreenX);
    }

    // ------------------------------------------------------------------ 遮罩

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.9999, 0)]
    [InlineData(0.97, 0)]
    [InlineData(0.96, 1)]
    [InlineData(0.75, 7)]
    [InlineData(0.5, 14)]
    [InlineData(0.25, 21)]
    [InlineData(0.0001, 27)]
    [InlineData(0.0, 28)]
    [InlineData(-0.5, 28)]
    [InlineData(1.5, 0)]
    [InlineData(double.NaN, 0)]
    public void The_shade_covers_the_top_part_that_is_gone_and_the_lit_part_is_the_fraction_left(double fraction, int rows)
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(fraction) });

        List<SceneSprite> shades = list.Where(s => s.AnimationPath == "hud-buff-shade").ToList();
        if (rows == 0)
        {
            Assert.Empty(shades);
            return;
        }
        SceneSprite shade = Assert.Single(shades);
        Assert.Equal(rows, shade.Frame.Height);
        Assert.Equal(28, shade.Frame.Width);
        Assert.Equal((6, 8), (shade.ScreenX, shade.ScreenY));                    // 从格子上沿往下盖
        Assert.Equal(HudArt.CooldownShadeAlpha, shade.TintAlpha);
        Assert.Equal((byte)8, shade.Frame.Rgba[0]);
        Assert.Equal(list.Count - 1, list.IndexOf(shade));                      // 盖在图标之后
        Assert.Equal(rows, HudArt.CooldownRows(1.0 - fraction));                // 与技能槽的冷却遮罩同一个取整
    }

    [Fact]
    public void A_shade_sits_on_its_own_cell_and_each_cell_has_its_own()
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(0.5, skillId: 1), Timed(1.0, skillId: 2), Timed(0.25, skillId: 3) });

        List<SceneSprite> shades = list.Where(s => s.AnimationPath == "hud-buff-shade").ToList();
        Assert.Equal(new[] { 6, 70 }, shades.Select(s => s.ScreenX).ToArray());
        Assert.Equal(new[] { 14, 21 }, shades.Select(s => s.Frame.Height).ToArray());
    }

    // ------------------------------------------------------------------ 弹药制:发数小字

    [Theory]
    [InlineData(7, 5, 29)]
    [InlineData(12, 8, 26)]
    [InlineData(100, 12, 22)]
    public void The_shots_are_white_with_a_black_edge_right_aligned_at_the_item_count_spot(int shots, int width, int x)
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Ammo(shots) });

        SceneSprite count = Only(list, "hud-buff-count");
        Assert.Equal((width, 7), (count.Frame.Width, count.Frame.Height));
        Assert.Equal((x, 8 + HudArt.ItemCountTop), (count.ScreenX, count.ScreenY));
        Assert.Equal(6 + 28, count.ScreenX + count.Frame.Width);                // 右边缘都在格子的右沿
        // 画出来的像素只有白(填充)与黑(描边)两种,都不透明,两种都有
        var colors = new HashSet<(int, int, int, int)>();
        for (int py = 0; py < count.Frame.Height; py++)
        {
            for (int px = 0; px < count.Frame.Width; px++)
            {
                (int r, int g, int b, int a) = Pixel(count.Frame, px, py);
                if (a != 0)
                {
                    colors.Add((r, g, b, a));
                }
            }
        }
        Assert.Equal(new HashSet<(int, int, int, int)> { (255, 255, 255, 255), (0, 0, 0, 255) }, colors);
        Assert.DoesNotContain(list, s => s.AnimationPath == "hud-buff-shade");   // 没打光:比例 1,不盖遮罩
    }

    [Fact]
    public void The_count_is_drawn_per_cell_at_that_cells_own_place_and_only_for_ammo()
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, skillId: 1), Ammo(7) });

        SceneSprite count = Only(list, "hud-buff-count");
        Assert.Equal((38 + 26 + 2 - 5, 8 + 2), (count.ScreenX, count.ScreenY));
        Assert.DoesNotContain(Draw(art, new[] { Timed(0.5) }), s => s.AnimationPath == "hud-buff-count");
    }

    [Fact]
    public void A_fading_ammo_cell_still_shows_zero_and_shades_as_the_window_runs_down()
    {
        HudArt art = Art();

        List<SceneSprite> half = Draw(art, new[] { Ammo(0, fading: true, fraction: 0.5) });
        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon", "hud-buff-count", "hud-buff-shade" }, Tags(half));     // 数字在遮罩之下、遮罩最后
        Assert.Equal(14, Only(half, "hud-buff-shade").Frame.Height);
        Assert.Equal(5, Only(half, "hud-buff-count").Frame.Width);                                                    // "0" 一位数

        List<SceneSprite> start = Draw(art, new[] { Ammo(0, fading: true, fraction: 1.0) });
        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon", "hud-buff-count" }, Tags(start));

        List<SceneSprite> end = Draw(art, new[] { Ammo(0, fading: true, fraction: 1.0 / 1200.0) });
        Assert.Equal(27, Only(end, "hud-buff-shade").Frame.Height);
    }

    // ------------------------------------------------------------------ 缺图标

    public static IEnumerable<object[]> MissingIcons()
    {
        yield return new object[] { null, -1 };                                            // 技能没有 [icon]
        yield return new object[] { Image, -1 };                                           // 帧号 -1
        yield return new object[] { Image, 50 };                                           // 图包里有这个图、没有这一帧
        yield return new object[] { "Character/Gunner/Test/Other.img", 0 };                // 图包里没有这个图
        yield return new object[] { "Character/Gunner/Test/Empty.img", 0 };                // 帧是 0 × 0
        yield return new object[] { "Character/Gunner/Test/ZeroWide.img", 0 };             // 帧宽 0、高 28:只有一个方向为空也算没图
        yield return new object[] { "Character/Gunner/Test/ZeroTall.img", 0 };             // 帧宽 28、高 0
    }

    private static HudArt ArtWithEmptyFrame()
    {
        return Art(s =>
        {
            s.Frames[("sprite/character/gunner/test/empty.img", 0)] = new SpriteFrame(0, 0, 0, 0, 28, 28, Array.Empty<byte>());
            s.Frames[("sprite/character/gunner/test/zerowide.img", 0)] = new SpriteFrame(0, 28, 0, 0, 28, 28, Array.Empty<byte>());
            s.Frames[("sprite/character/gunner/test/zerotall.img", 0)] = new SpriteFrame(28, 0, 0, 0, 28, 28, Array.Empty<byte>());
        });
    }

    [Theory]
    [MemberData(nameof(MissingIcons))]
    public void A_missing_icon_is_a_placeholder_square_with_the_anonymous_label_centered_and_never_an_exception(string image, int frame)
    {
        HudArt art = ArtWithEmptyFrame();

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, frame: frame, label: "S21", image: image) });

        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-placeholder", "hud-buff-label" }, Tags(list));
        SceneSprite square = Only(list, "hud-buff-placeholder");
        Assert.Equal((6, 8, 28, 28), (square.ScreenX, square.ScreenY, square.Frame.Width, square.Frame.Height));
        SceneSprite label = Only(list, "hud-buff-label");
        // "S21":S 4 宽、2 3 宽、1 2 宽,字间 1 列,共 4 + 1 + 3 + 1 + 2 = 11 列,帧再加一圈描边 = 13 × 7;居中在 28 × 28 里:x = 6 + (28 − 13) / 2,y = 8 + (28 − 7) / 2
        Assert.Equal((13, 7), (label.Frame.Width, label.Frame.Height));
        Assert.Equal((6 + 7, 8 + 10), (label.ScreenX, label.ScreenY));
    }

    [Theory]
    [InlineData("S", 6, 6 + 11)]
    [InlineData("21", 8, 6 + 10)]
    [InlineData("S04", 14, 6 + 7)]
    public void The_label_is_centered_by_its_own_width(string label, int width, int x)
    {
        HudArt art = Art();

        SceneSprite drawn = Only(Draw(art, new[] { Timed(1.0, label: label, image: null) }), "hud-buff-label");

        Assert.Equal((width, x), (drawn.Frame.Width, drawn.ScreenX));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void A_label_with_no_drawable_letters_leaves_the_square_blank(string label)
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, label: label, image: null) });

        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-placeholder" }, Tags(list));
    }

    [Fact]
    public void A_default_entry_draws_a_blank_placeholder_with_a_full_shade_and_does_not_throw()
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { default(BuffBarEntry) });

        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-placeholder", "hud-buff-shade" }, Tags(list));
        Assert.Equal(28, Only(list, "hud-buff-shade").Frame.Height);
    }

    [Fact]
    public void The_placeholder_is_a_dark_square_with_an_opaque_light_border_and_one_shared_object()
    {
        HudArt art = Art();

        List<SceneSprite> list = Draw(art, new[] { Timed(1.0, image: null, skillId: 1), Ammo(2, image: null) });

        List<SceneSprite> squares = list.Where(s => s.AnimationPath == "hud-buff-placeholder").ToList();
        Assert.Equal(2, squares.Count);
        Assert.Same(squares[0].Frame, squares[1].Frame);
        SpriteFrame f = squares[0].Frame;
        foreach ((int x, int y) in new[] { (0, 0), (27, 0), (0, 27), (27, 27), (13, 0), (13, 27), (0, 13), (27, 13) })
        {
            Assert.Equal((0x90, 0x90, 0x90, 255), Pixel(f, x, y));
        }
        foreach ((int x, int y) in new[] { (1, 1), (26, 26), (14, 14), (1, 26), (26, 1) })
        {
            Assert.Equal((0x30, 0x30, 0x30, 0xC0), Pixel(f, x, y));
        }
        Assert.Equal(0xC0, HudArt.BuffPlaceholderFillAlpha);
        Assert.Equal((0x909090u, 0x303030u), (HudArt.BuffPlaceholderBorderRgb, HudArt.BuffPlaceholderFillRgb));
    }

    [Fact]
    public void The_letter_s_has_its_own_four_wide_shape_and_is_not_the_digit_five()
    {
        HudArt art = Art();
        string[] glyph = { ".###", "#...", ".##.", "...#", "###." };

        SpriteFrame s = Only(Draw(art, new[] { Timed(1.0, label: "S", image: null) }), "hud-buff-label").Frame;
        SpriteFrame five = Only(Draw(art, new[] { Timed(1.0, label: "5", image: null) }), "hud-buff-label").Frame;

        Assert.Equal((6, 7), (s.Width, s.Height));
        Assert.Equal((5, 7), (five.Width, five.Height));
        for (int y = 0; y < 5; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                // 字形里的 "#" 是填充色(浅灰);别的格子是黑色描边或透明,不会是填充色
                Assert.Equal(glyph[y][x] == '#', Pixel(s, 1 + x, 1 + y) == (0xE0, 0xE0, 0xE0, 255));
            }
        }
        Assert.Equal((0, 0, 0, 255), Pixel(s, 1, 0));                             // 第一行笔画 (帧里 (2, 1)) 上面一格:黑边
        Assert.Equal(0, Pixel(s, 0, 0).A);                                        // 离任何笔画都差一格:透明
        Assert.Equal(0xE0E0E0u, HudArt.BuffPlaceholderTextRgb);
        Assert.Equal(0x000000u, HudArt.BuffPlaceholderTextOutlineRgb);
    }

    // ------------------------------------------------------------------ 位置不碰邻居

    [Fact]
    public void The_bar_row_stays_clear_of_the_monster_hp_window_the_target_bar_and_the_hero_bars()
    {
        int top = HudArt.BuffBarY;
        int bottom = HudArt.BuffBarY + HudArt.SkillIconSize;
        int right = HudArt.BuffCellX(HudArt.BuffBarMaxCells - 1) + HudArt.SkillIconSize;

        Assert.True(top >= 0);
        Assert.True(bottom <= MonsterHpWindow.FaceY);                                                       // 怪物血条窗的头像从 y = 100 起
        Assert.True(bottom <= RoomCombatSession.TargetBarY - OverlayArt.TextHeight(2) - 2);                  // 占位的目标条加它上面那行字
        Assert.True(bottom <= 48);                                                                          // 联网提示居中在 y = 48 附近
        Assert.True(bottom < RoomCombatSession.HeroBarY);                                                   // 占位的主角血条
        Assert.True(bottom < HudArt.BarY);                                                                  // 底栏
        Assert.True(right <= 400);                                                                          // 不伸到屏幕中间
    }
}
