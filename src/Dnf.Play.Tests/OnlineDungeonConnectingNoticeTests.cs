using Dnf.Render;
using static Dnf.Play.Tests.OnlineDungeonScreenGapKit;

namespace Dnf.Play.Tests;

/// <summary>
/// M-03:进副本握手慢时叠在加载画面上的"正在连接副本…"(<see cref="DungeonSelectNoticeKind.Connecting"/>)——文案、语气与提示条的形状。
/// 它什么时候出现由控制器决定(Client 测试 <c>OnlineDungeonConnectingNoticeTests</c> 覆盖);这里只管 Play 层这一个提示种类本身。
/// 排版手算规则同 <c>OnlineDungeonScreenGapOverlayTests</c>:点阵字帧宽 = (字数*6-1)+2、高 9;探针字体帧宽 = 各字前进之和 + 2(窄字 3、全角字与省略号 4)、高 = 字号 + 2。
/// </summary>
public class OnlineDungeonConnectingNoticeTests
{
    private static (int X, int Y, int W, int H) Box(SceneSprite s) => (s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height);

    private static readonly string[] WaitBarTags =
    {
        "onlinedungeon-notice-bar", "onlinedungeon-notice-accent", "onlinedungeon-notice-spinner", "onlinedungeon-notice",
    };

    [Fact]
    public void The_connecting_notice_is_a_wait_notice_with_its_own_text_in_both_font_modes()
    {
        var notice = new DungeonSelectNotice(DungeonSelectNoticeKind.Connecting);

        Assert.Equal(ShellTone.Wait, notice.Tone);
        Assert.Equal("正在连接副本…", notice.Message(hasFonts: true));
        Assert.Equal("CONNECTING TO DUNGEON...", notice.Message(hasFonts: false));
    }

    [Fact]
    public void Without_fonts_the_connecting_bar_is_a_centered_spinner_bar_at_the_default_height()
    {
        // "CONNECTING TO DUNGEON..." 共 10+1+2+1+7+3 = 24 个字符 → 点阵字帧宽 (24*6-1)+2 = 145、高 9 → 条宽 56+145 = 201,x = (800-201)/2 = 299;
        // 等待语气画转圈(不是图标):条底 (299,48) 201×32、色条 (300,49) 4×30、转圈 (299+16 = 315,54) 20×20、文字 (299+44 = 343, 48+(32-9)/2 = 59) 145×9
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(new OverlayArt(), new DungeonSelectNotice(DungeonSelectNoticeKind.Connecting), 0);

        Assert.NotNull(bar);
        Assert.Equal(WaitBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((299, 48, 201, 32), Box(bar[0]));
        Assert.Equal((300, 49, 4, 30), Box(bar[1]));
        Assert.Equal((315, 54, 20, 20), Box(bar[2]));
        Assert.Equal((343, 59, 145, 9), Box(bar[3]));
    }

    [Fact]
    public void With_fonts_the_connecting_bar_draws_the_chinese_line()
    {
        // 探针字体:"正在连接副本…" = 6 个全角字 + 省略号(也按全角)= 7 × 前进 4 = 28 → 帧宽 30;文字字号 14 → 帧高 16;
        // 条宽 56+30 = 86,x = (800-86)/2 = 357;转圈 (357+16 = 373,54);文字 (357+44 = 401, 48+(32-16)/2 = 56) 30×16
        var fonts = new ProbeFonts();
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(new OverlayArt { Fonts = fonts }, new DungeonSelectNotice(DungeonSelectNoticeKind.Connecting), 0);

        Assert.NotNull(bar);
        Assert.Equal(WaitBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((357, 48, 86, 32), Box(bar[0]));
        Assert.Equal((373, 54, 20, 20), Box(bar[2]));
        Assert.Equal((401, 56, 30, 16), Box(bar[3]));
        Assert.Contains(14, fonts.Requested);
    }
}
