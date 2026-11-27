using Dnf.Render;
using static Dnf.Play.Tests.OnlineDungeonScreenGapKit;

namespace Dnf.Play.Tests;

/// <summary>
/// M-08:系统菜单选了"放弃回城"、联网副本却不在能放弃的阶段时的那条短提示(<see cref="DungeonSelectNoticeKind.GiveUpUnavailable"/>)——文案、语气与提示条的形状。
/// 它什么时候出现、在哪个阶段出现由控制器决定(Client 测试 <c>OnlineDungeonGiveUpHintTests</c> 覆盖);这里只管 Play 层这一个提示种类本身。
/// 排版手算规则同 <c>OnlineDungeonScreenGapOverlayTests</c>:点阵字帧宽 = (字数*6-1)+2、高 9;探针字体帧宽 = 各字前进之和 + 2(全角字 4)、高 = 字号 + 2;条宽 = 56 + 字帧宽,x = (800-条宽)/2。
/// </summary>
public class OnlineDungeonGiveUpHintNoticeTests
{
    private static (int X, int Y, int W, int H) Box(SceneSprite s) => (s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height);

    private static readonly string[] InfoBarTags =
    {
        "onlinedungeon-notice-bar", "onlinedungeon-notice-accent", "onlinedungeon-notice-icon", "onlinedungeon-notice",
    };

    [Fact]
    public void The_hint_is_an_info_notice_with_its_own_text_in_both_font_modes()
    {
        var notice = new DungeonSelectNotice(DungeonSelectNoticeKind.GiveUpUnavailable);

        Assert.Equal(ShellTone.Info, notice.Tone);                 // 信息语气:不是错误,联网自动机不会把它当失败
        Assert.Equal("当前阶段不能放弃回城", notice.Message(hasFonts: true));
        Assert.Equal("CANNOT GIVE UP NOW", notice.Message(hasFonts: false));
    }

    [Fact]
    public void Without_fonts_the_hint_bar_is_a_centered_info_bar_with_an_icon_at_the_default_height()
    {
        // "CANNOT GIVE UP NOW" 共 6+1+4+1+2+1+3 = 18 个字符 → 点阵字帧宽 (18*6-1)+2 = 109、高 9 → 条宽 56+109 = 165,x = (800-165)/2 = 317;
        // 信息语气画图标(不是转圈):条底 (317,48) 165×32、色条 (318,49) 4×30、图标 (317+16 = 333,54) 20×20、文字 (317+44 = 361, 48+(32-9)/2 = 59) 109×9
        var art = new OverlayArt();
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(art, new DungeonSelectNotice(DungeonSelectNoticeKind.GiveUpUnavailable), 0);

        Assert.NotNull(bar);
        Assert.Equal(InfoBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((317, 48, 165, 32), Box(bar[0]));
        Assert.Equal((318, 49, 4, 30), Box(bar[1]));
        Assert.Equal((333, 54, 20, 20), Box(bar[2]));
        Assert.Equal((361, 59, 109, 9), Box(bar[3]));
        Assert.Equal(new ShellPaint(art).Icon(ShellTone.Info, 20).Rgba, bar[2].Frame.Rgba);
    }

    [Fact]
    public void With_fonts_the_hint_bar_draws_the_chinese_line()
    {
        // 探针字体:"当前阶段不能放弃回城" = 10 个全角字 × 前进 4 = 40 → 帧宽 42;文字字号 14 → 帧高 16;
        // 条宽 56+42 = 98,x = (800-98)/2 = 351;图标 (351+16 = 367,54);文字 (351+44 = 395, 48+(32-16)/2 = 56) 42×16
        var fonts = new ProbeFonts();
        List<SceneSprite> bar = OnlineDungeonOverlay.Build(new OverlayArt { Fonts = fonts }, new DungeonSelectNotice(DungeonSelectNoticeKind.GiveUpUnavailable), 0);

        Assert.NotNull(bar);
        Assert.Equal(InfoBarTags, bar.Select(s => s.AnimationPath).ToArray());
        Assert.Equal((351, 48, 98, 32), Box(bar[0]));
        Assert.Equal((367, 54, 20, 20), Box(bar[2]));
        Assert.Equal((395, 56, 42, 16), Box(bar[3]));
        Assert.Contains(14, fonts.Requested);
    }
}
