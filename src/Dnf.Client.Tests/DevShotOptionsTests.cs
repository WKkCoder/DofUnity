namespace Dnf.Client.Tests;

/// <summary>
/// 窗口内截图的命令行参数解析:只在开发构建生效、发布构建当它们不存在;目录与自动开关的组合、写错时的忽略说明、
/// 相似参数名不误匹配、解析本身不碰文件系统。
/// </summary>
public sealed class DevShotOptionsTests
{
    private const string BadDirLine = "DNF_SHOT ignored reason=bad_dir";
    private const string AutoNeedsDirLine = "DNF_SHOT ignored reason=auto_needs_dir";

    private static DevShotOptions ParseDev(out string note, params string[] args)
    {
        return DevShotOptions.Parse(args, true, out note);
    }

    // ------------------------------------------------------------------ 发布构建

    [Theory]
    [InlineData("-dnfshotdir|shots")]
    [InlineData("-dnfshotdir|shots|-dnfshotauto")]
    [InlineData("-dnfshotauto|-dnfshotdir|shots")]
    [InlineData("-dnfshotauto")]
    [InlineData("-dnfshotdir")]
    [InlineData("-dnfshotdir|-oops")]
    [InlineData("-dnfshotdir||-dnfshotauto")]
    public void Release_build_ignores_the_flags_completely_and_says_nothing(string joined)
    {
        DevShotOptions options = DevShotOptions.Parse(joined.Split('|'), false, out string note);

        Assert.Null(options);
        Assert.Null(note);
    }

    [Fact]
    public void Constants_are_the_documented_flag_names()
    {
        Assert.Equal("-dnfshotdir", DevShotOptions.DirFlag);
        Assert.Equal("-dnfshotauto", DevShotOptions.AutoFlag);
    }

    // ------------------------------------------------------------------ 没给参数

    [Fact]
    public void No_flags_means_off_and_silent()
    {
        Assert.Null(ParseDev(out string note1));
        Assert.Null(note1);

        Assert.Null(ParseDev(out string note2, "-dnfroot", "x", "-dnfshot", "a.png", "-dnfnetroot", "y"));
        Assert.Null(note2);

        Assert.Null(DevShotOptions.Parse(null, true, out string note3));
        Assert.Null(note3);

        Assert.Null(DevShotOptions.Parse(new List<string>(), true, out string note4));
        Assert.Null(note4);
    }

    // ------------------------------------------------------------------ 正常

    [Fact]
    public void Dir_alone_enables_manual_shots_only()
    {
        DevShotOptions options = ParseDev(out string note, "-dnfshotdir", "shots");

        Assert.NotNull(options);
        Assert.Null(note);
        Assert.Equal("shots", options.Directory);
        Assert.False(options.Auto);
    }

    [Fact]
    public void Dir_with_auto_enables_auto_shots_in_either_order()
    {
        DevShotOptions first = ParseDev(out string note1, "-dnfshotdir", "shots", "-dnfshotauto");
        DevShotOptions second = ParseDev(out string note2, "-dnfshotauto", "-dnfshotdir", "shots");
        DevShotOptions third = ParseDev(out string note3, "-dnfroot", "x", "-dnfshotauto", "-dnfquitafter", "5", "-dnfshotdir", "shots", "-dnfnohud");

        foreach (DevShotOptions options in new[] { first, second, third })
        {
            Assert.NotNull(options);
            Assert.Equal("shots", options.Directory);
            Assert.True(options.Auto);
        }
        Assert.Null(note1);
        Assert.Null(note2);
        Assert.Null(note3);
    }

    [Theory]
    [InlineData("out/playtest/shots-1")]
    [InlineData("out/play test/shots 1")]
    [InlineData("../up/../shots")]
    [InlineData("/abs/olute/dir")]
    [InlineData("C:\\win\\dir")]
    [InlineData("rel dir with \"quote\"")]
    [InlineData("a")]
    [InlineData("中文目录")]
    public void The_directory_is_taken_verbatim(string dir)
    {
        DevShotOptions options = ParseDev(out string note, "-dnfshotdir", dir);

        Assert.NotNull(options);
        Assert.Null(note);
        Assert.Equal(dir, options.Directory);
    }

    [Fact]
    public void Parsing_does_not_create_or_touch_the_directory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "dnfshot-optest-" + Guid.NewGuid().ToString("N"));

        DevShotOptions options = ParseDev(out _, "-dnfshotdir", dir, "-dnfshotauto");

        Assert.NotNull(options);
        Assert.Equal(dir, options.Directory);
        Assert.False(Directory.Exists(dir));
        Assert.False(File.Exists(dir));
    }

    // ------------------------------------------------------------------ 写错

    [Fact]
    public void Auto_without_a_dir_is_ignored_with_one_explanatory_line()
    {
        Assert.Null(ParseDev(out string note1, "-dnfshotauto"));
        Assert.Equal(AutoNeedsDirLine, note1);

        Assert.Null(ParseDev(out string note2, "-dnfroot", "x", "-dnfshotauto", "-dnfnohud"));
        Assert.Equal(AutoNeedsDirLine, note2);
    }

    [Theory]
    [InlineData("-dnfshotdir")]
    [InlineData("-dnfroot|x|-dnfshotdir")]
    [InlineData("-dnfshotdir|-dnfshotauto")]
    [InlineData("-dnfshotdir|-oops")]
    [InlineData("-dnfshotdir|-")]
    [InlineData("-dnfshotdir||-dnfshotauto")]
    [InlineData("-dnfshotdir| |-dnfshotauto")]
    [InlineData("-dnfshotdir|\t")]
    [InlineData("-dnfshotauto|-dnfshotdir")]
    public void A_missing_or_flag_like_directory_value_disables_everything_with_one_line(string joined)
    {
        DevShotOptions options = DevShotOptions.Parse(joined.Split('|'), true, out string note);

        Assert.Null(options);
        Assert.Equal(BadDirLine, note);
    }

    [Fact]
    public void Null_directory_value_counts_as_missing()
    {
        DevShotOptions options = DevShotOptions.Parse(new string[] { "-dnfshotdir", null }, true, out string note);

        Assert.Null(options);
        Assert.Equal(BadDirLine, note);
    }

    // ------------------------------------------------------------------ 重复出现

    [Fact]
    public void Repeated_dir_flag_takes_the_last_one_but_any_broken_occurrence_disables_everything()
    {
        DevShotOptions last = ParseDev(out string note1, "-dnfshotdir", "a", "-dnfshotdir", "b");
        Assert.NotNull(last);
        Assert.Equal("b", last.Directory);
        Assert.Null(note1);

        Assert.Null(ParseDev(out string note2, "-dnfshotdir", "a", "-dnfshotdir"));
        Assert.Equal(BadDirLine, note2);

        Assert.Null(ParseDev(out string note3, "-dnfshotdir", "-dnfshotdir", "b"));
        Assert.Equal(BadDirLine, note3);
    }

    [Fact]
    public void Repeated_auto_flag_is_harmless()
    {
        DevShotOptions options = ParseDev(out string note, "-dnfshotauto", "-dnfshotdir", "d", "-dnfshotauto");

        Assert.NotNull(options);
        Assert.Null(note);
        Assert.True(options.Auto);
    }

    // ------------------------------------------------------------------ 相似参数不误匹配

    [Theory]
    [InlineData("-dnfshot|a.png")]
    [InlineData("-dnfshotdirx|shots")]
    [InlineData("-dnfshotdi|shots")]
    [InlineData("-DNFSHOTDIR|shots")]
    [InlineData("--dnfshotdir|shots")]
    [InlineData("dnfshotdir|shots")]
    [InlineData("-dnfshotautox")]
    [InlineData("-DNFSHOTAUTO")]
    [InlineData("-dnfshotauto=1")]
    [InlineData("-dnfshotdir=shots")]
    [InlineData("-dnftouchshot|a.png|-dnftouchshotat|2")]
    public void Similar_looking_arguments_are_not_ours(string joined)
    {
        DevShotOptions options = DevShotOptions.Parse(joined.Split('|'), true, out string note);

        Assert.Null(options);
        Assert.Null(note);
    }
}
