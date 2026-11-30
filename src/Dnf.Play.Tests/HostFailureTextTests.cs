using System.Runtime.CompilerServices;

namespace Dnf.Play.Tests;

/// <summary>
/// M-06:宿主写进玩家日志的异常说明只含"异常类型名 + 抛出处的类型.方法"——没有异常消息(文件类异常的消息常带本机绝对路径)、没有堆栈里的源文件路径与行号。
/// 堆栈文本是手写的几种常见写法(.NET、Mono、Mono 的 wrapper 帧、没有圆括号的写法、CRLF 与空行),期望值手算;另有一条用真异常走一遍。
/// </summary>
public sealed class HostFailureTextTests
{
    /// <summary>每行:一段堆栈文本与第一帧里该留下的"类型.方法";路径、参数、IL 偏移、行号都不该出现。</summary>
    [Theory]
    // .NET:"at 类型.方法(参数) in 路径:line 行号"
    [InlineData("   at Dnf.Play.Foo.Bar(String x) in /srv/work/proj/Foo.cs:line 12\n   at Dnf.Play.Baz.Qux() in /srv/work/proj/Baz.cs:line 3", "Dnf.Play.Foo.Bar")]
    // Mono 带调试信息:圆括号前有空格,后面是 IL 偏移与路径
    [InlineData("  at Dnf.Client.TownDemo.Open (System.String dir) [0x00012] in /srv/build/unity/TownDemo.cs:123 \n  at X.Y () [0x00000] in <hash>:0", "Dnf.Client.TownDemo.Open")]
    // Mono 没有调试信息:路径位置是一串十六进制
    [InlineData("  at Dnf.Client.TownDemo.Open (System.String dir) [0x00012] in <0123456789abcdef0123456789abcdef>:0", "Dnf.Client.TownDemo.Open")]
    // 异步状态机与嵌套类型:'+' 与 '<>' 原样保留
    [InlineData("  at Dnf.Client.TownDemo+<OpenAndRun>d__58.MoveNext () [0x00000] in <hash>:0", "Dnf.Client.TownDemo+<OpenAndRun>d__58.MoveNext")]
    // Mono 的 wrapper 帧:跳过开头的说明,方法名在后面(文件类异常最先抛出的常是这种帧)
    [InlineData("  at (wrapper managed-to-native) System.IO.MonoIO.Open (System.String path) [0x00000] in <hash>:0\n  at System.IO.FileStream..ctor () [0x00000] in <hash>:0", "System.IO.MonoIO.Open")]
    // 开头有空行、行尾是 CRLF
    [InlineData("\r\n\r\n   at A.B.C () in x.cs:1\r\n   at D.E.F () in y.cs:2\r\n", "A.B.C")]
    // 没有圆括号:到 IL 偏移或 " in " 为止
    [InlineData("at A.B.C [0x0001] in /p/C.cs:1", "A.B.C")]
    [InlineData("at A.B.D in /p/D.cs:1", "A.B.D")]
    // 没有 "at " 前缀(Unity 日志风格)
    [InlineData("Dnf.Client.TownDemo:Fail (System.Exception) (at /srv/x/TownDemo.cs:1554)", "Dnf.Client.TownDemo:Fail")]
    // 第一帧没有圆括号、后面一帧有:只在第一行里找(只用 \n 分行,后一帧的圆括号不能算成第一帧的)
    [InlineData("at Foo.Bar\n   at Baz.Qux(System.String x)", "Foo.Bar")]
    // 同上,而且开头就是换行(第 0 位是换行、第一行是空的):空行跳过,取第一个非空行
    [InlineData("\nat Foo.Bar\n   at Baz.Qux(System.String x)", "Foo.Bar")]
    public void The_throw_site_is_the_type_and_method_of_the_first_frame_without_arguments_or_paths(string stackTrace, string expected)
    {
        Assert.Equal(expected, HostFailureText.ThrowSite(stackTrace));
    }

    /// <summary>取不到抛出处:空堆栈、全是空白、整行是路径、只剩 wrapper 说明——写 unknown,绝不把路径带进日志。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n \r\n  ")]
    [InlineData("at /srv/work/proj/Foo.cs:12")]
    [InlineData("at D:\\work\\proj\\Foo.cs:12")]
    [InlineData("(wrapper managed-to-native)")]
    [InlineData("(wrapper managed-to-native")]
    public void An_unreadable_stack_gives_the_unknown_marker(string stackTrace)
    {
        Assert.Equal("unknown", HostFailureText.ThrowSite(stackTrace));
        Assert.Equal(HostFailureText.UnknownSite, HostFailureText.ThrowSite(stackTrace));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowWithAPathInTheMessage()
    {
        throw new IOException("Could not find file '/srv/data/secret dir/hero.sav'");
    }

    /// <summary>
    /// 真异常走一遍:消息里的路径、堆栈里的源文件路径与行号都不出现,只剩"类型名 at 抛出处"。
    /// 抛出处是辅助方法(标了不内联,所以第一帧一定是它)。
    /// </summary>
    [Fact]
    public void Describing_a_real_exception_keeps_only_the_type_name_and_the_throwing_method()
    {
        Exception caught = Assert.Throws<IOException>(ThrowWithAPathInTheMessage);

        string text = HostFailureText.Describe(caught);

        Assert.Equal("IOException at Dnf.Play.Tests.HostFailureTextTests.ThrowWithAPathInTheMessage", text);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("hero.sav", text);
        Assert.DoesNotContain("/", text);
        Assert.DoesNotContain("\\", text);
        Assert.DoesNotContain(".cs", text);
        Assert.DoesNotContain("line", text);
    }

    [Fact]
    public void An_exception_that_was_never_thrown_has_no_site()
    {
        Assert.Equal("InvalidOperationException at unknown", HostFailureText.Describe(new InvalidOperationException("never thrown, no stack")));
    }

    [Fact]
    public void A_null_exception_is_described_as_null()
    {
        Assert.Equal("null", HostFailureText.Describe(null));
    }

    // ------------------------------------------------------------------ 失败屏(M-06b)

    [Fact]
    public void The_online_failure_notice_is_a_fixed_chinese_text()
    {
        Assert.Equal("出错了:请关闭窗口重试,详情见玩家日志", HostFailureText.OnlineFailureNotice);
    }

    /// <summary>联网外壳在时,失败屏只画通用中文文案:没有异常类型名、没有英文消息,更没有消息里的路径。</summary>
    [Fact]
    public void Online_the_failure_screen_shows_only_the_generic_chinese_notice()
    {
        var e = new IOException("Could not find file '/srv/data/hero.sav'");

        string text = HostFailureText.ScreenText(true, e);

        Assert.Equal("出错了:请关闭窗口重试,详情见玩家日志", text);
        Assert.DoesNotContain("IOException", text);
        Assert.DoesNotContain("Could not find", text);
        Assert.DoesNotContain("hero.sav", text);
    }

    /// <summary>离线演示的失败屏保持原样:"异常类型名: 消息"(给开发者看)。</summary>
    [Fact]
    public void Offline_the_failure_screen_keeps_the_original_type_and_message_text()
    {
        var e = new InvalidOperationException("Script.pvf is missing");

        Assert.Equal("InvalidOperationException: Script.pvf is missing", HostFailureText.ScreenText(false, e));
    }

    [Fact]
    public void A_null_exception_still_gives_a_screen_text_offline()
    {
        Assert.Equal("Error", HostFailureText.ScreenText(false, null));
        Assert.Equal("出错了:请关闭窗口重试,详情见玩家日志", HostFailureText.ScreenText(true, null));
    }

    [Fact]
    public void Only_the_offline_failure_screen_offers_the_game_data_directory_prompt()
    {
        Assert.True(HostFailureText.OffersDirectoryPrompt(false));
        Assert.False(HostFailureText.OffersDirectoryPrompt(true));
    }
}
