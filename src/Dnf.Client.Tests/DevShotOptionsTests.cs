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

    // ------------------------------------------------------------------ 定时截图 -dnfshotevery

    private const string BadEveryLine = "DNF_SHOT ignored reason=bad_every";

    [Fact]
    public void The_every_flag_has_its_documented_name_and_ceiling()
    {
        Assert.Equal("-dnfshotevery", DevShotOptions.EveryFlag);
        Assert.Equal(3600, DevShotOptions.MaxEverySeconds);
    }

    [Fact]
    public void Without_the_every_flag_the_period_is_zero()
    {
        Assert.Equal(0, ParseDev(out _, "-dnfshotdir", "shots").EverySeconds);
        Assert.Equal(0, ParseDev(out _, "-dnfshotdir", "shots", "-dnfshotauto").EverySeconds);
    }

    [Fact]
    public void Every_with_a_dir_turns_auto_on_by_itself_and_carries_the_seconds_in_any_order()
    {
        DevShotOptions first = ParseDev(out string note1, "-dnfshotdir", "shots", "-dnfshotevery", "5");
        DevShotOptions second = ParseDev(out string note2, "-dnfshotevery", "5", "-dnfshotdir", "shots");
        DevShotOptions third = ParseDev(out string note3, "-dnfroot", "x", "-dnfshotevery", "5", "-dnfquitafter", "5", "-dnfshotdir", "shots", "-dnfshotauto");

        foreach (DevShotOptions options in new[] { first, second, third })
        {
            Assert.NotNull(options);
            Assert.Equal("shots", options.Directory);
            Assert.True(options.Auto);
            Assert.Equal(5, options.EverySeconds);
        }
        Assert.Null(note1);
        Assert.Null(note2);
        Assert.Null(note3);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("8", 8)]
    [InlineData("60", 60)]
    [InlineData("3600", 3600)]
    [InlineData("007", 7)]
    public void Every_accepts_plain_digits_from_one_to_the_ceiling(string value, int expected)
    {
        DevShotOptions options = ParseDev(out string note, "-dnfshotdir", "d", "-dnfshotevery", value);

        Assert.NotNull(options);
        Assert.Null(note);
        Assert.Equal(expected, options.EverySeconds);
    }

    [Theory]
    [InlineData("-dnfshotdir|d|-dnfshotevery")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|0")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|00")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|-1")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|+5")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|3601")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|99999999999")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|5.5")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|5s")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|abc")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|")]
    [InlineData("-dnfshotdir|d|-dnfshotevery| 5")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|5 ")]
    [InlineData("-dnfshotdir|d|-dnfshotevery|-dnfshotauto")]
    [InlineData("-dnfshotevery|x|-dnfshotdir|d")]
    public void A_missing_or_unusable_every_value_disables_everything_with_one_line(string joined)
    {
        DevShotOptions options = DevShotOptions.Parse(joined.Split('|'), true, out string note);

        Assert.Null(options);
        Assert.Equal(BadEveryLine, note);
    }

    [Fact]
    public void Null_every_value_counts_as_missing()
    {
        DevShotOptions options = DevShotOptions.Parse(new string[] { "-dnfshotdir", "d", "-dnfshotevery", null }, true, out string note);

        Assert.Null(options);
        Assert.Equal(BadEveryLine, note);
    }

    [Fact]
    public void Every_without_a_dir_is_ignored_with_the_same_explanatory_line_as_auto()
    {
        Assert.Null(ParseDev(out string note1, "-dnfshotevery", "5"));
        Assert.Equal(AutoNeedsDirLine, note1);

        Assert.Null(ParseDev(out string note2, "-dnfroot", "x", "-dnfshotevery", "5", "-dnfnohud"));
        Assert.Equal(AutoNeedsDirLine, note2);
    }

    [Fact]
    public void A_broken_dir_is_reported_before_a_broken_every()
    {
        Assert.Null(ParseDev(out string note, "-dnfshotdir", "-dnfshotevery", "abc"));
        Assert.Equal(BadDirLine, note);
    }

    [Fact]
    public void A_broken_every_is_reported_even_without_a_dir()
    {
        Assert.Null(ParseDev(out string note, "-dnfshotevery", "abc"));
        Assert.Equal(BadEveryLine, note);
    }

    [Fact]
    public void Repeated_every_flag_takes_the_last_one_but_any_broken_occurrence_disables_everything()
    {
        DevShotOptions last = ParseDev(out string note1, "-dnfshotdir", "d", "-dnfshotevery", "5", "-dnfshotevery", "9");
        Assert.NotNull(last);
        Assert.Equal(9, last.EverySeconds);
        Assert.Null(note1);

        Assert.Null(ParseDev(out string note2, "-dnfshotdir", "d", "-dnfshotevery", "5", "-dnfshotevery", "0"));
        Assert.Equal(BadEveryLine, note2);

        Assert.Null(ParseDev(out string note3, "-dnfshotdir", "d", "-dnfshotevery", "x", "-dnfshotevery", "5"));
        Assert.Equal(BadEveryLine, note3);
    }

    [Fact]
    public void Release_build_ignores_the_every_flag_completely_and_says_nothing()
    {
        DevShotOptions options = DevShotOptions.Parse(new[] { "-dnfshotdir", "shots", "-dnfshotevery", "5" }, false, out string note);

        Assert.Null(options);
        Assert.Null(note);
    }

    [Theory]
    [InlineData("-dnfshotevery5")]
    [InlineData("-dnfshotevery=5")]
    [InlineData("-dnfshotevery5|-dnfshotdir|d")]
    [InlineData("-dnfshotdir|d|-dnfshotevery=5")]
    [InlineData("-dnfshoteveryx|5|-dnfshotdir|d")]
    [InlineData("-DNFSHOTEVERY|5|-dnfshotdir|d")]
    [InlineData("--dnfshotevery|5|-dnfshotdir|d")]
    [InlineData("dnfshotevery|5|-dnfshotdir|d")]
    public void Similar_looking_every_arguments_are_not_ours(string joined)
    {
        DevShotOptions options = DevShotOptions.Parse(joined.Split('|'), true, out string note);

        // 带了目录的那几条:只有目录生效,定时没开;没带目录的:整体不认
        if (joined.Contains("-dnfshotdir"))
        {
            Assert.NotNull(options);
            Assert.Equal(0, options.EverySeconds);
            Assert.False(options.Auto);
        }
        else
        {
            Assert.Null(options);
        }
        Assert.Null(note);
    }
}
