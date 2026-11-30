using System.Globalization;

namespace Dnf.Client.Tests;

/// <summary>
/// 窗口内截图(<c>-dnfshotdir</c>)的文字规则:阶段标签清洗(含路径分隔符、超长、全非法)、从 <c>DNF_ONLINE</c> 行取阶段、
/// 截图文件名与日志行的逐字格式、失败原因归类、键位判定真值表。全是纯函数,逐字断言。
/// </summary>
public sealed class DevShotNamesTests
{
    // ------------------------------------------------------------------ SanitizeLabel

    [Theory]
    [InlineData("town", "town")]
    [InlineData("charselect", "charselect")]
    [InlineData("dungeon_2-a", "dungeon_2-a")]
    [InlineData("01234", "01234")]
    [InlineData("56789", "56789")]
    [InlineData("abcdefghijklmnopqrstuvwxyz", "abcdefghijklmnopqrstuvwxyz")]
    [InlineData("_-", "_-")]
    public void SanitizeLabel_keeps_the_allowed_characters(string raw, string expected)
    {
        Assert.Equal(expected, DevShotNames.SanitizeLabel(raw));
    }

    [Theory]
    [InlineData("Town", "town")]
    [InlineData("ABCXYZ", "abcxyz")]
    [InlineData("AZaz09", "azaz09")]
    [InlineData("MiXeD_Case-9", "mixed_case-9")]
    public void SanitizeLabel_lowercases_ascii_uppercase_letters(string raw, string expected)
    {
        Assert.Equal(expected, DevShotNames.SanitizeLabel(raw));
    }

    [Theory]
    [InlineData("../../etc/passwd", "etcpasswd")]
    [InlineData("..\\..\\windows\\system32", "windowssystem32")]
    [InlineData("a/b\\c", "abc")]
    [InlineData("a b\tc\nd\re", "abcde")]
    [InlineData("a.b.png", "abpng")]
    [InlineData("stage=x", "stagex")]
    [InlineData("a:b;c,d", "abcd")]
    [InlineData("a\u0000b\u007fc", "abc")]
    [InlineData("镇a城", "a")]
    [InlineData("İstanbul", "stanbul")]
    [InlineData("a@b[c`d{e", "abcde")]
    [InlineData("a/b:c", "abc")]
    public void SanitizeLabel_drops_everything_outside_the_allowed_set(string raw, string expected)
    {
        Assert.Equal(expected, DevShotNames.SanitizeLabel(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("/")]
    [InlineData("\\")]
    [InlineData("!!!")]
    [InlineData("你好")]
    [InlineData("@[`{/:")]
    public void SanitizeLabel_falls_back_to_app_when_nothing_is_left(string raw)
    {
        Assert.Equal("app", DevShotNames.SanitizeLabel(raw));
    }

    [Fact]
    public void SanitizeLabel_caps_the_length_at_32_kept_characters()
    {
        Assert.Equal(32, DevShotNames.MaxLabelLength);

        string s31 = new string('a', 31);
        string s32 = new string('b', 32);
        Assert.Equal(s31, DevShotNames.SanitizeLabel(s31));
        Assert.Equal(s32, DevShotNames.SanitizeLabel(s32));
        Assert.Equal(s32, DevShotNames.SanitizeLabel(new string('b', 33)));
        Assert.Equal(new string('c', 32), DevShotNames.SanitizeLabel(new string('c', 5000)));

        // 截断数的是"保留下来的"字符:前面再多非法字符也不占名额,大写转小写后照常计数
        Assert.Equal(new string('e', 32), DevShotNames.SanitizeLabel(new string('/', 100) + new string('e', 40)));
        Assert.Equal(new string('f', 32), DevShotNames.SanitizeLabel(new string('F', 40)));
        Assert.Equal("ab" + new string('c', 30), DevShotNames.SanitizeLabel("a/b" + new string('c', 50)));
    }

    [Fact]
    public void SanitizeLabel_result_is_always_a_safe_file_name_part_and_idempotent()
    {
        var rng = new Random(1234);
        for (int n = 0; n < 3000; n++)
        {
            int len = rng.Next(0, 80);
            var chars = new char[len];
            for (int i = 0; i < len; i++)
            {
                chars[i] = (char)(rng.Next(2) == 0 ? rng.Next(0, 128) : rng.Next(0, 0x3000));
            }
            string label = DevShotNames.SanitizeLabel(new string(chars));
            Assert.Matches("^[a-z0-9_-]{1,32}$", label);
            Assert.Equal(label, DevShotNames.SanitizeLabel(label));
        }
    }

    // ------------------------------------------------------------------ TryExtractStage

    [Theory]
    [InlineData("DNF_ONLINE stage=login event=enter reason=none", "login")]
    [InlineData("DNF_ONLINE stage=town event=enter channel=3", "town")]
    [InlineData("DNF_ONLINE stage=dungeon", "dungeon")]
    [InlineData("DNF_ONLINE stage=settle", "settle")]
    [InlineData("DNF_ONLINE result=fail stage=args elapsedMs=0", "args")]
    [InlineData("DNF_ONLINE result=ok stage=done elapsedMs=123", "done")]
    [InlineData("DNF_ONLINE event=ready members=2 stage=charselect", "charselect")]
    [InlineData("DNF_ONLINE   stage=loading", "loading")]
    [InlineData("DNF_ONLINE stage=ingame\r", "ingame")]
    [InlineData("DNF_ONLINE stage=server\tevent=x", "server")]
    [InlineData("DNF_ONLINE stage=channel\nmore", "channel")]
    [InlineData("DNF_ONLINE stage=Town_2", "town_2")]
    public void TryExtractStage_reads_the_value_after_stage_in_online_lines(string line, string expected)
    {
        Assert.True(DevShotNames.TryExtractStage(line, out string label));
        Assert.Equal(expected, label);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("DNF_ONLINE")]
    [InlineData("DNF_ONLINE ")]
    [InlineData("DNF_ONLINEstage=town")]
    [InlineData("DNF_ONLINEX stage=town")]
    [InlineData("dnf_online stage=town")]
    [InlineData(" DNF_ONLINE stage=town")]
    [InlineData("DNF_NET stage=town")]
    [InlineData("DNF_SHOT saved=x stage=town")]
    [InlineData("hello stage=town")]
    [InlineData("DNF_ONLINE event=x reason=y")]
    [InlineData("DNF_ONLINE substage=town")]
    [InlineData("DNF_ONLINE xstage=town")]
    [InlineData("DNF_ONLINE a=b substage=town")]
    [InlineData("DNF_ONLINE STAGE=town")]
    [InlineData("DNF_ONLINE stage:town")]
    [InlineData("DNF_ONLINE stag=town")]
    public void TryExtractStage_ignores_lines_without_a_usable_stage(string line)
    {
        Assert.False(DevShotNames.TryExtractStage(line, out string label));
        Assert.Null(label);
    }

    [Theory]
    [InlineData("DNF_ONLINE a=b substage=x stage=y", "y")]
    [InlineData("DNF_ONLINE xstage=a ystage=b stage=c", "c")]
    [InlineData("DNF_ONLINE stage=first stage=second", "first")]
    public void TryExtractStage_skips_stage_glued_to_other_text_and_takes_the_first_real_one(string line, string expected)
    {
        Assert.True(DevShotNames.TryExtractStage(line, out string label));
        Assert.Equal(expected, label);
    }

    [Theory]
    [InlineData("DNF_ONLINE stage=", "app")]
    [InlineData("DNF_ONLINE stage= event=x", "app")]
    [InlineData("DNF_ONLINE stage=!!! event=x", "app")]
    [InlineData("DNF_ONLINE stage=../../x", "x")]
    [InlineData("DNF_ONLINE stage=To/wn", "town")]
    [InlineData("DNF_ONLINE stage=..\\..\\boot.ini", "bootini")]
    public void TryExtractStage_sanitizes_the_value_and_empty_means_app(string line, string expected)
    {
        Assert.True(DevShotNames.TryExtractStage(line, out string label));
        Assert.Equal(expected, label);
    }

    [Fact]
    public void TryExtractStage_truncates_an_over_long_value()
    {
        Assert.True(DevShotNames.TryExtractStage("DNF_ONLINE stage=" + new string('a', 100) + " event=x", out string label));
        Assert.Equal(new string('a', 32), label);

        Assert.True(DevShotNames.TryExtractStage("DNF_ONLINE stage=" + new string('b', 32), out label));
        Assert.Equal(new string('b', 32), label);
    }

    // ------------------------------------------------------------------ FileName

    [Fact]
    public void FileName_has_the_documented_shape()
    {
        Assert.Equal("shot-0001-town-090503.png", DevShotNames.FileName(1, "town", new DateTime(2026, 11, 27, 9, 5, 3)));
        Assert.Equal("shot-0300-charselect-235959.png", DevShotNames.FileName(300, "charselect", new DateTime(2026, 1, 2, 23, 59, 59)));
        Assert.Equal("shot-0012-app-000000.png", DevShotNames.FileName(12, "app", new DateTime(2026, 1, 2, 0, 0, 0)));
        Assert.Equal("shot-0099-ingame-130509.png", DevShotNames.FileName(99, "ingame", new DateTime(2026, 6, 7, 13, 5, 9)));
    }

    [Fact]
    public void FileName_pads_the_serial_to_four_digits_and_never_truncates_it()
    {
        var t = new DateTime(2026, 1, 2, 3, 4, 5);
        Assert.Equal("shot-0000-app-030405.png", DevShotNames.FileName(0, "app", t));
        Assert.Equal("shot-0009-app-030405.png", DevShotNames.FileName(9, "app", t));
        Assert.Equal("shot-0010-app-030405.png", DevShotNames.FileName(10, "app", t));
        Assert.Equal("shot-0999-app-030405.png", DevShotNames.FileName(999, "app", t));
        Assert.Equal("shot-1000-app-030405.png", DevShotNames.FileName(1000, "app", t));
        Assert.Equal("shot-12345-app-030405.png", DevShotNames.FileName(12345, "app", t));
    }

    [Fact]
    public void FileName_sanitizes_the_label_again_so_a_path_can_never_get_in()
    {
        var t = new DateTime(2026, 1, 2, 3, 4, 5);
        Assert.Equal("shot-0001-etcpasswd-030405.png", DevShotNames.FileName(1, "../../etc/passwd", t));
        Assert.Equal("shot-0001-ab-030405.png", DevShotNames.FileName(1, "A/B", t));
        Assert.Equal("shot-0001-app-030405.png", DevShotNames.FileName(1, null, t));
        Assert.Equal("shot-0001-app-030405.png", DevShotNames.FileName(1, "", t));
        Assert.Equal("shot-0001-" + new string('x', 32) + "-030405.png", DevShotNames.FileName(1, new string('x', 80), t));
    }

    [Fact]
    public void FileName_ignores_the_date_part_and_the_current_culture()
    {
        CultureInfo saved = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "ar-SA", "th-TH", "fa-IR", "de-DE", "ja-JP" })
            {
                if (!TryUseCulture(name))
                {
                    continue;
                }
                Assert.Equal("shot-0007-town-072103.png", DevShotNames.FileName(7, "town", new DateTime(2031, 12, 31, 7, 21, 3)));
                Assert.Equal("shot-0007-town-072103.png", DevShotNames.FileName(7, "town", new DateTime(1999, 1, 1, 7, 21, 3)));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    /// <summary>把当前线程的文化切到 <paramref name="name"/>;本机没有这个文化(例如全球化不变模式)就返回 false,调用方跳过。</summary>
    private static bool TryUseCulture(string name)
    {
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(name);
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    [Fact]
    public void FileName_is_always_a_bare_png_file_name_for_hostile_labels()
    {
        var rng = new Random(99);
        var t = new DateTime(2026, 5, 6, 7, 8, 9);
        for (int n = 0; n < 2000; n++)
        {
            int len = rng.Next(0, 60);
            var chars = new char[len];
            for (int i = 0; i < len; i++)
            {
                chars[i] = (char)(rng.Next(2) == 0 ? rng.Next(0, 128) : rng.Next(0, 0x3000));
            }
            string name = DevShotNames.FileName(rng.Next(1, 301), new string(chars), t);
            Assert.Matches("^shot-[0-9]{4}-[a-z0-9_-]{1,32}-070809\\.png$", name);
            Assert.Equal(name, Path.GetFileName(name));
        }
    }

    // ------------------------------------------------------------------ DevShotLog

    [Fact]
    public void Log_saved_line_has_the_documented_shape()
    {
        Assert.Equal(
            "DNF_SHOT saved=shot-0001-town-090503.png w=1200 h=900 stage=town",
            DevShotLog.Saved("shot-0001-town-090503.png", 1200, 900, "town"));
        Assert.Equal("DNF_SHOT saved=a.png w=0 h=1 stage=app", DevShotLog.Saved("a.png", 0, 1, null));
        Assert.Equal("DNF_SHOT saved=a.png w=2560 h=1440 stage=ab", DevShotLog.Saved("a.png", 2560, 1440, "A/B"));
    }

    [Fact]
    public void Log_saved_line_formats_numbers_with_the_invariant_culture()
    {
        CultureInfo saved = CultureInfo.CurrentCulture;
        try
        {
            if (TryUseCulture("ar-SA"))
            {
                Assert.Equal("DNF_SHOT saved=a.png w=1920 h=1080 stage=x", DevShotLog.Saved("a.png", 1920, 1080, "x"));
                Assert.Equal("DNF_SHOT on auto=on keys=F10,Ctrl+Shift+O max=300 autoMax=100", DevShotLog.Enabled(true));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void Log_fail_and_ignored_lines_carry_only_a_short_reason_token()
    {
        Assert.Equal("DNF_SHOT result=fail reason=capture_failed", DevShotLog.Fail(DevShotLog.ReasonCaptureFailed));
        Assert.Equal("DNF_SHOT result=fail reason=encode_failed", DevShotLog.Fail(DevShotLog.ReasonEncodeFailed));
        Assert.Equal("DNF_SHOT result=fail reason=dir_unwritable", DevShotLog.Fail(DevShotLog.ReasonDirUnwritable));
        Assert.Equal("DNF_SHOT result=fail reason=bad_path", DevShotLog.Fail(DevShotLog.ReasonBadPath));
        Assert.Equal("DNF_SHOT result=fail reason=write_failed", DevShotLog.Fail(DevShotLog.ReasonWriteFailed));
        Assert.Equal("DNF_SHOT result=fail reason=error", DevShotLog.Fail(DevShotLog.ReasonError));
        Assert.Equal("DNF_SHOT result=fail reason=unknown", DevShotLog.Fail(null));
        Assert.Equal("DNF_SHOT result=fail reason=unknown", DevShotLog.Fail(""));
        Assert.Equal("DNF_SHOT result=fail reason=unknown", DevShotLog.Fail("!!! //"));
        Assert.Equal("DNF_SHOT result=fail reason=nospacesorpaths", DevShotLog.Fail("No Spaces or /paths"));
        Assert.Equal("DNF_SHOT result=fail reason=" + new string('a', 40), DevShotLog.Fail(new string('A', 200)));
        Assert.Equal("DNF_SHOT result=fail reason=" + new string('b', 40), DevShotLog.Fail(new string('b', 40)));
        Assert.Equal("DNF_SHOT result=fail reason=a_9", DevShotLog.Fail("a-_9"));
        Assert.Equal("DNF_SHOT ignored reason=bad_dir", DevShotLog.Ignored("bad_dir"));
        Assert.Equal("DNF_SHOT ignored reason=auto_needs_dir", DevShotLog.Ignored("auto_needs_dir"));
        Assert.Equal("DNF_SHOT ignored reason=unknown", DevShotLog.Ignored(null));
    }

    [Fact]
    public void Log_limit_line_and_enabled_line_are_fixed()
    {
        Assert.Equal("DNF_SHOT limit", DevShotLog.LimitLine);
        Assert.Equal("DNF_SHOT ", DevShotLog.Prefix);
        Assert.Equal("DNF_SHOT on auto=on keys=F10,Ctrl+Shift+O max=300 autoMax=100", DevShotLog.Enabled(true));
        Assert.Equal("DNF_SHOT on auto=off keys=F10,Ctrl+Shift+O max=300 autoMax=100", DevShotLog.Enabled(false));
    }

    [Fact]
    public void Log_lines_never_contain_a_directory_separator_for_names_and_labels_from_the_naming_rules()
    {
        string name = DevShotNames.FileName(5, "../../x/y", new DateTime(2026, 1, 2, 3, 4, 5));
        string line = DevShotLog.Saved(name, 800, 600, "../../x/y");
        Assert.DoesNotContain('/', line);
        Assert.DoesNotContain('\\', line);
        Assert.Equal("DNF_SHOT saved=shot-0005-xy-030405.png w=800 h=600 stage=xy", line);
    }

    [Fact]
    public void Log_failure_reason_follows_the_exception_type_and_never_leaks_the_message()
    {
        Assert.Equal("dir_unwritable", DevShotLog.WriteFailureReason(new UnauthorizedAccessException("secret location")));
        Assert.Equal("dir_unwritable", DevShotLog.WriteFailureReason(new DirectoryNotFoundException("secret location")));
        Assert.Equal("bad_path", DevShotLog.WriteFailureReason(new PathTooLongException("secret location")));
        Assert.Equal("bad_path", DevShotLog.WriteFailureReason(new ArgumentException("secret location")));
        Assert.Equal("bad_path", DevShotLog.WriteFailureReason(new ArgumentNullException("secret location")));
        Assert.Equal("bad_path", DevShotLog.WriteFailureReason(new NotSupportedException("secret location")));
        Assert.Equal("write_failed", DevShotLog.WriteFailureReason(new IOException("secret location")));
        Assert.Equal("write_failed", DevShotLog.WriteFailureReason(new FileNotFoundException("secret location")));
        Assert.Equal("write_failed", DevShotLog.WriteFailureReason(new EndOfStreamException("secret location")));
        Assert.Equal("error", DevShotLog.WriteFailureReason(new InvalidOperationException("secret location")));
        Assert.Equal("error", DevShotLog.WriteFailureReason(new Exception("secret location")));
        Assert.Equal("error", DevShotLog.WriteFailureReason(null));
    }

    // ------------------------------------------------------------------ DevShotHotkeys

    [Fact]
    public void Hotkeys_trigger_on_f10_alone_or_on_ctrl_shift_o_together()
    {
        Assert.Equal("F10,Ctrl+Shift+O", DevShotHotkeys.Description);
        for (int bits = 0; bits < 16; bits++)
        {
            bool f10 = (bits & 1) != 0;
            bool ctrl = (bits & 2) != 0;
            bool shift = (bits & 4) != 0;
            bool o = (bits & 8) != 0;
            bool expected = f10 || (ctrl && shift && o);
            Assert.Equal(expected, DevShotHotkeys.IsTriggered(f10, ctrl, shift, o));
        }
    }

    [Fact]
    public void Hotkeys_combo_needs_all_three_keys_and_o_alone_does_nothing()
    {
        Assert.False(DevShotHotkeys.IsTriggered(false, false, false, true));
        Assert.False(DevShotHotkeys.IsTriggered(false, true, false, true));
        Assert.False(DevShotHotkeys.IsTriggered(false, false, true, true));
        Assert.False(DevShotHotkeys.IsTriggered(false, true, true, false));
        Assert.True(DevShotHotkeys.IsTriggered(false, true, true, true));
        Assert.True(DevShotHotkeys.IsTriggered(true, false, false, false));
    }

    // ------------------------------------------------------------------ 启动说明行

    [Fact]
    public void The_enabled_line_without_a_period_is_exactly_the_old_one()
    {
        Assert.Equal("DNF_SHOT on auto=off keys=F10,Ctrl+Shift+O max=300 autoMax=100", DevShotLog.Enabled(false));
        Assert.Equal("DNF_SHOT on auto=on keys=F10,Ctrl+Shift+O max=300 autoMax=100", DevShotLog.Enabled(true));
        Assert.Equal(DevShotLog.Enabled(true), DevShotLog.Enabled(true, 0));
        Assert.Equal(DevShotLog.Enabled(true), DevShotLog.Enabled(true, -3));
    }

    [Fact]
    public void The_enabled_line_with_a_period_ends_with_the_seconds()
    {
        Assert.Equal("DNF_SHOT on auto=on keys=F10,Ctrl+Shift+O max=300 autoMax=100 every=5", DevShotLog.Enabled(true, 5));
        Assert.Equal("DNF_SHOT on auto=on keys=F10,Ctrl+Shift+O max=300 autoMax=100 every=3600", DevShotLog.Enabled(true, 3600));
    }
}
