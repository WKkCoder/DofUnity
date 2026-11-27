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
}
