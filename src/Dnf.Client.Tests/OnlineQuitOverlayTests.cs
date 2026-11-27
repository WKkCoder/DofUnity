using Dnf.Play;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网退出收尾期间的"正在退出…"提示条(<see cref="OnlineQuitOverlay"/>):用合成的方块字体(<see cref="BlockFonts"/>:字号 4,
/// 全角字(含省略号 U+2026)3×3 墨迹前进 4、窄字 2×3 前进 3,行高 4;画一行字带 1 像素描边,帧宽 = 测宽 + 2、帧高 = 行高 + 2)核对条的位置、尺寸与精灵组成。
/// 条宽 = 文字帧宽 + 56(左边色条与图标、右边留白);条水平居中于 800 宽的屏幕:x = (800 - 条宽) / 2(整数除)。
/// </summary>
public sealed class OnlineQuitOverlayTests
{
    private static (int X, int Y, int W, int H) Box(SceneSprite s) => (s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height);

    private static string[] Tags(List<SceneSprite> sprites) => sprites.Select(s => s.AnimationPath).ToArray();

    [Fact]
    public void The_message_is_chinese_with_fonts_and_an_ascii_placeholder_without()
    {
        Assert.Equal("正在退出…", OnlineQuitOverlay.Message(true));
        Assert.Equal("QUITTING...", OnlineQuitOverlay.Message(false));
    }

    [Fact]
    public void Without_art_nothing_is_drawn()
    {
        Assert.Null(OnlineQuitOverlay.Build(null, 0));
    }

    [Fact]
    public void With_fonts_the_bar_is_centred_at_the_top_and_made_of_bar_accent_spinner_and_text()
    {
        // "正在退出…":五个字都按全角算(省略号也是全角),各前进 4 = 20 → 测宽 20 → 文字帧 22×6;条宽 56 + 22 = 78;x = (800 - 78) / 2 = 361;顶边 y = 8。
        // 精灵依次是:条底 (361,8) 78×32;色条 (362,9) 4×30;等待是转圈 (361+16 = 377, 8 + (32-20)/2 = 14) 20×20;文字 (361+44 = 405, 8 + (32-6)/2 = 21) 22×6。
        var art = new OverlayArt { Fonts = new BlockFonts() };

        List<SceneSprite> sprites = OnlineQuitOverlay.Build(art, 0);

        Assert.NotNull(sprites);
        Assert.Equal(
            new[] { "onlinequit-notice-bar", "onlinequit-notice-accent", "onlinequit-notice-spinner", "onlinequit-notice" },
            Tags(sprites));
        Assert.Equal((361, 8, 78, 32), Box(sprites[0]));
        Assert.Equal((362, 9, 4, 30), Box(sprites[1]));
        Assert.Equal((377, 14, 20, 20), Box(sprites[2]));
        Assert.Equal((405, 21, 22, 6), Box(sprites[3]));
        Assert.Equal(new[] { 0, 1, 2, 3 }, sprites.Select(s => s.SortKey));
    }

    [Fact]
    public void Without_fonts_the_ascii_placeholder_is_still_drawn_in_the_same_place()
    {
        var art = new OverlayArt();   // 没有字体集:点阵字库占位

        List<SceneSprite> sprites = OnlineQuitOverlay.Build(art, 0);

        Assert.NotNull(sprites);
        Assert.Equal(
            new[] { "onlinequit-notice-bar", "onlinequit-notice-accent", "onlinequit-notice-spinner", "onlinequit-notice" },
            Tags(sprites));
        SceneSprite bar = sprites[0];
        Assert.Equal(8, bar.ScreenY);
        Assert.Equal(32, bar.Frame.Height);
        Assert.Equal((800 - bar.Frame.Width) / 2, bar.ScreenX);   // 水平居中
        Assert.InRange(bar.Frame.Width, 57, OnlineQuitOverlay.MaxWidth);
        SceneSprite text = sprites[3];
        Assert.Equal(bar.Frame.Width - 56, text.Frame.Width);       // 条宽 = 文字帧宽 + 56
        Assert.Equal(bar.ScreenX + 44, text.ScreenX);
    }

    [Fact]
    public void The_spinner_head_moves_one_step_every_eighty_milliseconds()
    {
        var art = new OverlayArt { Fonts = new BlockFonts() };

        SceneSprite at0 = OnlineQuitOverlay.Build(art, 0)![2];
        SceneSprite at79 = OnlineQuitOverlay.Build(art, 79)![2];
        SceneSprite at80 = OnlineQuitOverlay.Build(art, 80)![2];

        Assert.Equal("onlinequit-notice-spinner", at0.AnimationPath);
        Assert.Equal(at0.Frame.Rgba, at79.Frame.Rgba);       // 前 80 毫秒是同一格
        Assert.NotEqual(at0.Frame.Rgba, at80.Frame.Rgba);    // 第 80 毫秒起走到下一格
    }

    [Fact]
    public void The_bar_ends_above_the_other_online_notices_so_they_are_not_covered()
    {
        // 联网副本的"正在放弃副本并返回城镇…"在 y=48(城镇里 y=88),联网城镇的提示也在 y=48:本条 8 + 32 = 40 压不到它们
        var art = new OverlayArt { Fonts = new BlockFonts() };

        List<SceneSprite> sprites = OnlineQuitOverlay.Build(art, 0);

        SceneSprite bar = sprites[0];
        Assert.True(bar.ScreenY + bar.Frame.Height <= OnlineDungeonOverlay.DefaultNoticeY);
        Assert.True(bar.ScreenY + bar.Frame.Height <= OnlineTownOverlay.PromptY);
        Assert.True(bar.ScreenY + bar.Frame.Height <= OnlineDungeonOverlay.TownNoticeY);
    }
}
