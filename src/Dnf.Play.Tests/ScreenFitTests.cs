namespace Dnf.Play.Tests;

/// <summary>
/// 逻辑屏在窗口里的放大与摆放(<see cref="ScreenFit"/>)的逐项测试。期望值全部是手算的字面量(取二进制里能精确表示的倍数:0.5、0.75、1、1.25、1.5、2、3),
/// 不调产品代码算期望;一条用例钉一个分支。
/// </summary>
public sealed class ScreenFitTests
{
    private const int W = 800;
    private const int H = 600;

    private static ScreenPlacement Place(float x, float y, float w, float h, ScreenFitMode mode)
    {
        return ScreenFit.Place(x, y, w, h, W, H, mode);
    }

    private static void Expect(ScreenPlacement p, float x, float y, float width, float height, float scale)
    {
        Assert.Equal(x, p.X);
        Assert.Equal(y, p.Y);
        Assert.Equal(width, p.Width);
        Assert.Equal(height, p.Height);
        Assert.Equal(scale, p.Scale);
    }

    [Fact]
    public void Fit_exact_multiple_fills_the_region()
    {
        Expect(Place(0, 0, 1600, 1200, ScreenFitMode.Fit), 0, 0, 1600, 1200, 2f);
    }

    [Fact]
    public void Fit_uses_a_fractional_scale_where_the_integer_one_would_leave_the_region_half_empty()
    {
        // 1200×900 窗口:整数倍只能放 1 倍(800×600),填满是 1.5 倍
        Expect(Place(0, 0, 1200, 900, ScreenFitMode.Fit), 0, 0, 1200, 900, 1.5f);
    }

    [Fact]
    public void Fit_is_limited_by_the_narrower_axis_and_centers_on_the_other()
    {
        // 1000×900:宽向 1.25、高向 1.5,取 1.25 → 1000×750,竖向居中留 75
        Expect(Place(0, 0, 1000, 900, ScreenFitMode.Fit), 0, 75, 1000, 750, 1.25f);
        // 1600×1500:宽向 2、高向 2.5,取 2 → 1600×1200,竖向居中留 150
        Expect(Place(0, 0, 1600, 1500, ScreenFitMode.Fit), 0, 150, 1600, 1200, 2f);
        // 800×1200 的竖屏:宽向 1、高向 2,取 1 → 800×600
        Expect(Place(0, 0, 800, 1200, ScreenFitMode.Fit), 0, 300, 800, 600, 1f);
    }

    [Fact]
    public void Fit_shrinks_below_one_when_the_region_is_smaller_than_the_logical_screen()
    {
        Expect(Place(0, 0, 400, 300, ScreenFitMode.Fit), 0, 0, 400, 300, 0.5f);
        // 600×600:宽向 0.75、高向 1,取 0.75 → 600×450,竖向居中留 75
        Expect(Place(0, 0, 600, 600, ScreenFitMode.Fit), 0, 75, 600, 450, 0.75f);
    }

    [Fact]
    public void Integer_floors_the_scale_and_centers_with_black_borders()
    {
        // 1200×900:1.5 → 1 倍,水平留 400、竖直留 300,各一半
        Expect(Place(0, 0, 1200, 900, ScreenFitMode.Integer), 200, 150, 800, 600, 1f);
        // 2400×1900:宽向 3、高向 3.1667,取 3 → 2400×1800,竖向居中留 100,各 50
        Expect(Place(0, 0, 2400, 1900, ScreenFitMode.Integer), 0, 50, 2400, 1800, 3f);
    }

    [Fact]
    public void Integer_keeps_the_exact_multiple_untouched()
    {
        Expect(Place(0, 0, 1600, 1200, ScreenFitMode.Integer), 0, 0, 1600, 1200, 2f);
        Expect(Place(0, 0, 800, 600, ScreenFitMode.Integer), 0, 0, 800, 600, 1f);
    }

    [Fact]
    public void Integer_does_not_floor_below_one_but_shrinks_proportionally()
    {
        Expect(Place(0, 0, 400, 300, ScreenFitMode.Integer), 0, 0, 400, 300, 0.5f);
        Expect(Place(0, 0, 600, 600, ScreenFitMode.Integer), 0, 75, 600, 450, 0.75f);
    }

    [Fact]
    public void The_region_origin_is_added_to_the_centered_start()
    {
        // 安全区不从 (0,0) 起(例如刘海在上):起点要加上区域起点
        Expect(Place(10, 20, 1600, 1200, ScreenFitMode.Fit), 10, 20, 1600, 1200, 2f);
        Expect(Place(10, 20, 1200, 900, ScreenFitMode.Integer), 210, 170, 800, 600, 1f);
    }

    [Fact]
    public void The_start_is_floored_to_a_whole_pixel_not_rounded()
    {
        // 起点 0.6 向下取整是 0(四舍五入会得 1)
        Expect(Place(0.6f, 0.6f, 1600, 1200, ScreenFitMode.Fit), 0, 0, 1600, 1200, 2f);
        // 居中余量 0.5:竖向 (601 − 600) / 2 = 0.5 → 0
        Expect(Place(0, 0, 800, 601, ScreenFitMode.Fit), 0, 0, 800, 600, 1f);
    }

    [Theory]
    [InlineData(0f, 100f)]
    [InlineData(100f, 0f)]
    [InlineData(-5f, 100f)]
    [InlineData(100f, -5f)]
    [InlineData(float.NaN, 100f)]
    [InlineData(100f, float.NaN)]
    public void A_region_without_area_gives_an_empty_placement_at_the_region_origin(float width, float height)
    {
        foreach (ScreenFitMode mode in new[] { ScreenFitMode.Fit, ScreenFitMode.Integer })
        {
            Expect(Place(5, 6, width, height, mode), 5, 6, 0, 0, 0f);
        }
    }

    [Theory]
    [InlineData(0, 600)]
    [InlineData(-1, 600)]
    [InlineData(800, 0)]
    [InlineData(800, -1)]
    public void A_non_positive_logical_size_is_rejected(int logicalWidth, int logicalHeight)
    {
        ArgumentOutOfRangeException e = Assert.Throws<ArgumentOutOfRangeException>(
            () => ScreenFit.Place(0, 0, 1600, 1200, logicalWidth, logicalHeight, ScreenFitMode.Fit));
        Assert.Equal(logicalWidth <= 0 ? "logicalWidth" : "logicalHeight", e.ParamName);
    }

    [Theory]
    [InlineData("fit", ScreenFitMode.Fit)]
    [InlineData("FIT", ScreenFitMode.Fit)]
    [InlineData("Fit", ScreenFitMode.Fit)]
    [InlineData("int", ScreenFitMode.Integer)]
    [InlineData("INT", ScreenFitMode.Integer)]
    [InlineData("integer", ScreenFitMode.Integer)]
    [InlineData("Integer", ScreenFitMode.Integer)]
    public void TryParseMode_accepts_the_known_words_ignoring_case(string text, ScreenFitMode expected)
    {
        Assert.True(ScreenFit.TryParseMode(text, out ScreenFitMode mode));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" fit")]
    [InlineData("int ")]
    [InlineData("pixel")]
    [InlineData("1")]
    [InlineData("fill")]
    public void TryParseMode_rejects_anything_else_and_leaves_the_default(string text)
    {
        Assert.False(ScreenFit.TryParseMode(text, out ScreenFitMode mode));
        Assert.Equal(ScreenFitMode.Fit, mode);
    }

    [Fact]
    public void The_default_mode_value_is_fit()
    {
        Assert.Equal(0, (int)ScreenFitMode.Fit);
        Assert.Equal(1, (int)ScreenFitMode.Integer);
        Assert.Equal(ScreenFitMode.Fit, default(ScreenFitMode));
    }
}
