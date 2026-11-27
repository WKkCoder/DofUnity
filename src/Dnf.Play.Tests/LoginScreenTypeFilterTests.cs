namespace Dnf.Play.Tests;

/// <summary>
/// M-05:登录界面的键盘输入过滤。控制字符(含 DEL)之外,代理项(U+D800..U+DFFF)与私用区(U+E000..U+F8FF)也不进输入框——
/// macOS 上方向键、功能键以私用区字符(U+F700 起)混进输入字符串,输入法组字与表情会给出代理项。两段在码表里紧挨着,按一个闭区间 U+D800..U+F8FF 判;
/// 每个边界两侧各取一个字符,把区间的上下沿都钉死。不做粘贴、全选、光标(这一批不在范围内)。
/// </summary>
public sealed class LoginScreenTypeFilterTests
{
    /// <summary>每行一个字符:码点与它能不能进输入框。边界:0x1F|0x20、0x7E|0x7F、0xD7FF|0xD800、0xDFFF|0xE000(区间内部相接)、0xF8FF|0xF900。</summary>
    [Theory]
    // ---- 控制字符与 ASCII
    [InlineData(0x0000, false)]
    [InlineData(0x0009, false)]       // 制表
    [InlineData(0x000D, false)]       // 回车
    [InlineData(0x001B, false)]       // 转义
    [InlineData(0x001F, false)]       // 控制字符的最后一个
    [InlineData(0x0020, true)]        // 空格:可打印的第一个
    [InlineData(0x0041, true)]        // 'A'
    [InlineData(0x007E, true)]        // '~'
    [InlineData(0x007F, false)]       // DEL
    // ---- 非 ASCII 照旧放行
    [InlineData(0x00E9, true)]        // 'é'
    [InlineData(0x540D, true)]        // '名'
    [InlineData(0xD7FF, true)]        // 代理项区间之前的最后一个
    // ---- 代理项
    [InlineData(0xD800, false)]       // 高代理项第一个
    [InlineData(0xDBFF, false)]       // 高代理项最后一个
    [InlineData(0xDC00, false)]       // 低代理项第一个
    [InlineData(0xDFFF, false)]       // 低代理项最后一个
    // ---- 私用区
    [InlineData(0xE000, false)]       // 私用区第一个(紧接着代理项)
    [InlineData(0xF700, false)]       // macOS 方向键(上)
    [InlineData(0xF728, false)]       // macOS Delete 键
    [InlineData(0xF8FF, false)]       // 私用区最后一个
    // ---- 私用区之后
    [InlineData(0xF900, true)]        // 私用区之后的第一个(CJK 兼容表意字)
    [InlineData(0xFF21, true)]        // 全角 'Ａ'
    public void A_single_character_goes_into_the_box_only_when_it_is_printable_and_not_a_surrogate_or_private_use_character(int codePoint, bool accepted)
    {
        char c = (char)codePoint;

        Assert.Equal(accepted, LoginScreen.AcceptsChar(c));

        var screen = new LoginScreen();
        screen.Type(c.ToString());
        Assert.Equal(accepted ? c.ToString() : string.Empty, screen.Username);
    }

    /// <summary>一帧里混着方向键(U+F700)、表情(一对代理项)与私用区首字符:只有正常字符留下,顺序不变。</summary>
    [Fact]
    public void A_mixed_input_string_keeps_only_the_ordinary_characters_in_order()
    {
        var screen = new LoginScreen();

        screen.Type("ab\uF700c\uD83D\uDE00d\uE000e\uF8FFf");

        Assert.Equal("abcdef", screen.Username);
    }

    /// <summary>密码框(与新密码框)走同一个过滤:方向键的私用区字符进不了口令。</summary>
    [Fact]
    public void The_password_fields_filter_the_same_way()
    {
        var screen = new LoginScreen();
        screen.Type("user");
        screen.Tab();
        screen.Type("p\uF701w\uD83D\uDE00d");
        Assert.Equal(LoginField.Password, screen.Focus);
        Assert.Equal("pwd", screen.Password);

        screen.SetMode(LoginMode.ChangePassword);
        screen.Tab();
        screen.Type("n\uF702ew");
        Assert.Equal(LoginField.NewPassword, screen.Focus);
        Assert.Equal("new", screen.NewPassword);
        Assert.Equal("user", screen.Username);
    }

    /// <summary>退格照常删字;被丢掉的字符不占字数上限(31 个字符 + 一个私用区字符 + 'b' = 32 个,刚好满)。</summary>
    [Fact]
    public void Dropped_characters_do_not_take_a_slot_and_backspace_still_works()
    {
        var screen = new LoginScreen();

        screen.Type(new string('a', 31) + "\uF700" + "b" + "\uF700" + "c");
        Assert.Equal(new string('a', 31) + "b", screen.Username);          // 上限 32:'c' 被上限挡掉,私用区字符既不占位也不影响

        screen.Type("\uF700\b");                                           // 私用区字符被丢掉,随后的退格删掉 'b'
        Assert.Equal(new string('a', 31), screen.Username);
    }
}
