using System.Text.RegularExpressions;
using Dnf.Render;
using static Dnf.Play.Tests.OnlineDungeonScreenGapKit;

namespace Dnf.Play.Tests;

/// <summary>
/// S-2:联网每局上限的三条提示(<see cref="DungeonSelectNoticeKind.RunCapSoon"/> / <see cref="DungeonSelectNoticeKind.BoundedLeaving"/> /
/// <see cref="DungeonSelectNoticeKind.BoundedReturned"/>)——数值、色调、两种字体模式下的文案与提示条形状。
/// 它们什么时候出现由控制器决定(Client 测试 <c>OnlineDungeonRunCapTests</c>);这里只管 Play 层这三个提示种类本身。
/// 排版手算规则同 <c>OnlineDungeonGiveUpHintNoticeTests</c>:点阵字帧宽 = (字数*6-1)+2、高 9;条宽 = 56 + 字帧宽,x = (800-条宽)/2。
/// </summary>
public class OnlineRunBoundNoticeTests
{
    private static (int X, int Y, int W, int H) Box(SceneSprite s) => (s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height);

    private static readonly string[] InfoBarTags =
    {
        "onlinedungeon-notice-bar", "onlinedungeon-notice-accent", "onlinedungeon-notice-icon", "onlinedungeon-notice",
    };

    [Fact]
    public void The_new_kinds_are_appended_after_the_existing_ones_without_moving_any_value()
    {
        Assert.Equal(11, (int)DungeonSelectNoticeKind.GiveUpUnavailable);
        Assert.Equal(12, (int)DungeonSelectNoticeKind.RunCapSoon);
        Assert.Equal(13, (int)DungeonSelectNoticeKind.BoundedLeaving);
        Assert.Equal(14, (int)DungeonSelectNoticeKind.BoundedReturned);
    }

    [Theory]
    [InlineData(DungeonSelectNoticeKind.RunCapSoon, ShellTone.Info, "本局即将到达时限，将自动返回城镇", "RUN TIME LIMIT SOON")]
    [InlineData(DungeonSelectNoticeKind.BoundedLeaving, ShellTone.Wait, "已达本局上限，正在返回城镇…", "RUN LIMIT REACHED. RETURNING...")]
    [InlineData(DungeonSelectNoticeKind.BoundedReturned, ShellTone.Info, "已达本局上限，已返回城镇", "RUN LIMIT REACHED")]
    public void Each_kind_has_its_own_tone_and_text_in_both_font_modes(DungeonSelectNoticeKind kind, ShellTone tone, string withFonts, string withoutFonts)
    {
        var notice = new DungeonSelectNotice(kind);

        Assert.Equal(tone, notice.Tone);      // 信息 / 等待语气:都不是错误,联网自动机不会把它们当失败
        Assert.Equal(withFonts, notice.Message(hasFonts: true));
        Assert.Equal(withoutFonts, notice.Message(hasFonts: false));
    }

    [Theory]
    [InlineData(DungeonSelectNoticeKind.RunCapSoon)]
    [InlineData(DungeonSelectNoticeKind.BoundedLeaving)]
    [InlineData(DungeonSelectNoticeKind.BoundedReturned)]
    public void The_no_font_text_only_uses_glyphs_the_dot_matrix_font_has(DungeonSelectNoticeKind kind)
    {
        Assert.Matches(new Regex("^[A-Z0-9 .]+$"), new DungeonSelectNotice(kind).Message(hasFonts: false));
    }

    [Fact]
    public void Without_fonts_the_time_limit_hint_is_a_centered_info_bar_at_the_default_height()
    {
        // "RUN TIME LIMIT SOON" 共 3+1+4+1+5+1+4 = 19 个字符 → 点阵字帧宽 (19*6-1)+2 = 115、高 9 → 条宽 56+115 = 171,x = (800-171)/2 = 314;
        // 条底 (314,48) 171×32、色条 (315,49) 4×30、图标 (314+16 = 330,54) 20×20、文字 (314+44 = 358, 48+(32-9)/2 = 59) 115×9
        var art = new OverlayArt();
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(art, new DungeonSelectNotice(DungeonSelectNoticeKind.RunCapSoon), 0);

        Assert.NotNull(bar);
        Assert.Equal(InfoBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((314, 48, 171, 32), Box(bar[0]));
        Assert.Equal((315, 49, 4, 30), Box(bar[1]));
        Assert.Equal((330, 54, 20, 20), Box(bar[2]));
        Assert.Equal((358, 59, 115, 9), Box(bar[3]));
        Assert.Equal(new ShellPaint(art).Icon(ShellTone.Info, 20).Rgba, bar[2].Frame.Rgba);
    }

    [Fact]
    public void Without_fonts_the_returned_notice_is_a_centered_info_bar_at_the_default_height()
    {
        // "RUN LIMIT REACHED" 共 3+1+5+1+7 = 17 个字符 → 字帧宽 (17*6-1)+2 = 103 → 条宽 159,x = (800-159)/2 = 320;
        // 条底 (320,48) 159×32、色条 (321,49) 4×30、图标 (336,54) 20×20、文字 (364,59) 103×9
        var art = new OverlayArt();
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(art, new DungeonSelectNotice(DungeonSelectNoticeKind.BoundedReturned), 0);

        Assert.NotNull(bar);
        Assert.Equal(InfoBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((320, 48, 159, 32), Box(bar[0]));
        Assert.Equal((321, 49, 4, 30), Box(bar[1]));
        Assert.Equal((336, 54, 20, 20), Box(bar[2]));
        Assert.Equal((364, 59, 103, 9), Box(bar[3]));
    }

    [Fact]
    public void The_leaving_notice_is_drawn_like_the_giving_up_notice_with_its_own_text_width()
    {
        // 等待语气:图标是转圈,与"正在放弃…"同一种形状(同一组精灵层次);只有字帧宽随文案变:
        // "RUN LIMIT REACHED. RETURNING..." 共 18+1+9+3 = 31 个字符 → 字帧宽 (31*6-1)+2 = 187 → 条宽 243,x = (800-243)/2 = 278
        var art = new OverlayArt();
        List<SceneSprite> giving = OnlineDungeonOverlay.Build(art, new DungeonSelectNotice(DungeonSelectNoticeKind.GivingUp), 0);
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(art, new DungeonSelectNotice(DungeonSelectNoticeKind.BoundedLeaving), 0);

        Assert.NotNull(bar);
        Assert.Equal(giving.Select(s => s.AnimationPath).ToArray(), bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((278, 48, 243, 32), Box(bar[0]));
        Assert.Equal((278 + 44, 59, 187, 9), Box(bar[^1]));
    }

    [Fact]
    public void With_fonts_the_three_notices_draw_the_chinese_lines()
    {
        var fonts = new ProbeFonts();
        foreach (DungeonSelectNoticeKind kind in new[]
                 {
                     DungeonSelectNoticeKind.RunCapSoon, DungeonSelectNoticeKind.BoundedLeaving, DungeonSelectNoticeKind.BoundedReturned,
                 })
        {
            List<SceneSprite> bar = OnlineDungeonOverlay.Build(new OverlayArt { Fonts = fonts }, new DungeonSelectNotice(kind), 0);

            Assert.NotNull(bar);
            Assert.True(bar.Count >= 4, kind.ToString());
        }
        Assert.Contains(14, fonts.Requested);
    }
}
