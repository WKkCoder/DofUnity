using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 暂停时叠在画面上的一行"已暂停"(<see cref="PausedOverlay"/>,S-02c):有字体表时中文,没有时英文占位 PAUSED;居中、偏上、不压在联机状态条与提示条上。
/// </summary>
public sealed class PausedOverlayTests
{
    [Fact]
    public void Without_an_art_there_is_nothing_to_draw()
    {
        Assert.Null(PausedOverlay.Build(null));
    }

    [Theory]
    [InlineData(false, false, false)]   // 没停着、没窗口
    [InlineData(false, true, false)]    // 没停着、窗口开着
    [InlineData(true, false, true)]     // 停着、没窗口:画
    [InlineData(true, true, false)]     // 停着、窗口开着(窗口自己已经说明了情况):不画
    public void The_line_shows_only_while_paused_with_no_window_open(bool paused, bool windowOpen, bool expected)
    {
        Assert.Equal(expected, PausedOverlay.Visible(paused, windowOpen));
    }

    [Fact]
    public void The_text_is_chinese_with_fonts_and_the_english_placeholder_without()
    {
        Assert.Equal("已暂停", PausedOverlay.Text(hasFonts: true));
        Assert.Equal("PAUSED", PausedOverlay.Text(hasFonts: false));
    }

    [Fact]
    public void With_fonts_the_line_is_drawn_in_chinese_through_the_font_set_and_never_asks_for_the_placeholder()
    {
        var fonts = new RecordingFonts();
        List<SceneSprite> sprites = PausedOverlay.Build(new OverlayArt { Fonts = fonts });

        Assert.NotNull(sprites);
        SceneSprite line = Assert.Single(sprites);
        Assert.Equal(PausedOverlay.Tag, line.AnimationPath);
        Assert.True(fonts.Asked("已暂停"));
        Assert.False(fonts.Asked("PAUSED"));
        Assert.True(line.Frame.Width > 0 && line.Frame.Height > 0);
    }

    [Fact]
    public void Without_fonts_the_line_falls_back_to_the_english_placeholder_in_the_bitmap_font()
    {
        List<SceneSprite> sprites = PausedOverlay.Build(new OverlayArt());

        Assert.NotNull(sprites);
        SceneSprite line = Assert.Single(sprites);
        Assert.Equal(PausedOverlay.Tag, line.AnimationPath);
        Assert.All("PAUSED", c => Assert.True(OverlayArt.HasGlyph(c), "点阵字库里没有 '" + c + "'"));
        Assert.True(line.Frame.Width > 0 && line.Frame.Height > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_line_is_centered_on_the_800_wide_canvas_and_stays_inside_it(bool withFonts)
    {
        OverlayArt art = withFonts ? new OverlayArt { Fonts = new RecordingFonts() } : new OverlayArt();
        SceneSprite line = Assert.Single(PausedOverlay.Build(art));

        Assert.Equal((800 - line.Frame.Width) / 2, line.ScreenX);
        Assert.Equal(PausedOverlay.Y, line.ScreenY);
        Assert.True(line.ScreenX >= 0);
        Assert.True(line.ScreenX + line.Frame.Width <= 800);
        Assert.True(line.ScreenY + line.Frame.Height <= 600);
    }

    [Fact]
    public void The_line_sits_below_the_online_status_badge_and_the_notice_bars_so_nothing_overlaps()
    {
        // 联机状态条 y = 10 起、提示条 y = 48 到 80(城镇里副本提示 88 到 120):"已暂停"整行都在它们之下。
        int lowestBarBottom = OnlineDungeonOverlay.TownNoticeY + OnlineShellArt.NoticeBarHeight;
        Assert.Equal(120, lowestBarBottom);
        Assert.True(PausedOverlay.Y >= lowestBarBottom);
        Assert.Equal(150, PausedOverlay.Y);
    }

    /// <summary>
    /// 字号与落点的具体数:有字体表时这一行向字体集只要 28 像素的字。用"字宽跟字号走"的合成字体集(<see cref="SizedFonts"/>)手算成品:
    /// 三个全角字各前进 28 像素,排版宽 84,加两边各 1 像素描边是 86,笔画再向右加粗 1 像素是 87;行高 28 + 2 = 30,加描边 2 是 32。
    /// 水平居中在 (800 - 87) / 2 = 356,顶边 150。字号改成别的数(14 或 56)这些数都会跟着变。
    /// </summary>
    [Fact]
    public void With_fonts_the_line_asks_for_28_pixel_glyphs_and_lands_at_the_computed_spot()
    {
        var fonts = new SizedFonts();

        SceneSprite line = Assert.Single(PausedOverlay.Build(new OverlayArt { Fonts = fonts }));

        Assert.Equal(new[] { 28 }, fonts.Requested);
        Assert.Equal(87, line.Frame.Width);
        Assert.Equal(32, line.Frame.Height);
        Assert.Equal(356, line.ScreenX);
        Assert.Equal(150, line.ScreenY);
    }

    /// <summary>
    /// 没有字体表时画的是点阵字库里的 PAUSED:字号 28 取 3 倍放大,6 个字符每个 5 格加字间 1 格,宽 (6 × 6 - 1) × 3 + 2 = 107、高 7 × 3 + 2 = 23,
    /// 居中在 (800 - 107) / 2 = 346。文字要是仍按"有字体表"取成中文,点阵字库没有这三个字、会画成三个问号(宽只有 (3 × 6 - 1) × 3 + 2 = 53)。
    /// </summary>
    [Fact]
    public void Without_fonts_the_placeholder_is_six_block_letters_at_three_times_scale_centred_on_the_canvas()
    {
        SceneSprite line = Assert.Single(PausedOverlay.Build(new OverlayArt()));

        Assert.Equal(107, line.Frame.Width);
        Assert.Equal(23, line.Frame.Height);
        Assert.Equal(346, line.ScreenX);
        Assert.Equal(150, line.ScreenY);
    }

    /// <summary>精灵标签是调试与测试认这一行用的稳定名字,不随别的常量走。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sprite_is_tagged_paused(bool withFonts)
    {
        OverlayArt art = withFonts ? new OverlayArt { Fonts = new SizedFonts() } : new OverlayArt();

        SceneSprite line = Assert.Single(PausedOverlay.Build(art));

        Assert.Equal("paused", line.AnimationPath);
        Assert.Equal("paused", PausedOverlay.Tag);
    }
}
