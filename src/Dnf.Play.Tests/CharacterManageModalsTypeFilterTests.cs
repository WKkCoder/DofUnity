using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// M-05 补缺:创建角色的名字框与删除角色的确认框,键盘输入过滤与登录页是同一类问题——两处原先各自内联了旧条件(只拒控制字符与 DEL),
/// macOS 上方向键、功能键(F1、F10 等)混进输入字符串的私用区字符(U+E000..U+F8FF,从 U+F700 起)会写进角色名、再随创建/删除请求发往服务器。
/// 现在两个框共用 <see cref="CharacterNameInput.AcceptsChar"/>:控制字符、DEL、私用区拒;<b>代理项(U+D800..U+DFFF)照收</b>(成对的是补充平面的字符,
/// 删除确认名可能要输入它们;孤立的由名字检查报编码无效——见 <c>CharacterManageModalsLogicTests</c> 里既有的那条孤立代理项测试,本类不改它)。
/// 登录页的过滤(<see cref="LoginScreen.AcceptsChar"/>)不变:代理项与私用区都拒。
/// 每个边界两侧各取一个字符,期望全是手算的字面量;另有混合串、字数上限、退格、成对代理项、经外壳流程到达后端的字符串各一条。
/// </summary>
public sealed class CharacterManageModalsTypeFilterTests
{
    private static CharacterCreateModal NewCreate() => new CharacterCreateModal(null, null, new SizedFonts());

    private static CharacterDeleteModal NewDelete() => new CharacterDeleteModal(2, "HeroA", "职业0", 25, new SizedFonts());

    /// <summary>
    /// 每行:码点与它能不能进输入框。边界:0x1F|0x20、0x7E|0x7F、0xD7FF|0xD800、0xDFFF|0xE000(代理项照收、私用区拒,正好在这里换手)、0xF8FF|0xF900。
    /// </summary>
    public static IEnumerable<object[]> Rows() => new[]
    {
        new object[] { 0x0000, false },
        new object[] { 0x0009, false },       // 制表
        new object[] { 0x000D, false },       // 回车
        new object[] { 0x001B, false },       // 转义
        new object[] { 0x001F, false },       // 控制字符的最后一个
        new object[] { 0x0020, true },        // 空格:可打印的第一个
        new object[] { 0x0041, true },        // 'A'
        new object[] { 0x007E, true },        // '~'
        new object[] { 0x007F, false },       // DEL
        new object[] { 0x00E9, true },        // 'é'
        new object[] { 0x540D, true },        // '名'
        new object[] { 0xD7FF, true },        // 代理项区间之前的最后一个
        new object[] { 0xD800, true },        // 高代理项第一个:照收
        new object[] { 0xDBFF, true },        // 高代理项最后一个:照收
        new object[] { 0xDC00, true },        // 低代理项第一个:照收
        new object[] { 0xDFFF, true },        // 低代理项最后一个:照收
        new object[] { 0xE000, false },       // 私用区第一个(紧接着代理项):拒
        new object[] { 0xF700, false },       // macOS 方向键(上)
        new object[] { 0xF728, false },       // macOS Delete 键
        new object[] { 0xF8FF, false },       // 私用区最后一个
        new object[] { 0xF900, true },        // 私用区之后的第一个(CJK 兼容表意字)
        new object[] { 0xFF21, true },        // 全角 'Ａ'
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void The_shared_predicate_rejects_control_and_private_use_characters_and_takes_everything_else(int codePoint, bool accepted)
    {
        Assert.Equal(accepted, CharacterNameInput.AcceptsChar((char)codePoint));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void The_create_name_box_takes_a_single_character_only_when_it_is_printable_and_not_a_private_use_character(int codePoint, bool accepted)
    {
        char c = (char)codePoint;
        CharacterCreateModal modal = NewCreate();

        modal.Type(c.ToString());

        Assert.Equal(accepted ? c.ToString() : string.Empty, modal.Name);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void The_delete_confirmation_box_takes_a_single_character_only_when_it_is_printable_and_not_a_private_use_character(int codePoint, bool accepted)
    {
        char c = (char)codePoint;
        CharacterDeleteModal modal = NewDelete();

        modal.Type(c.ToString());

        Assert.Equal(accepted ? c.ToString() : string.Empty, modal.ConfirmName);
    }

    /// <summary>
    /// 一帧里混着方向键(U+F700、U+F701)、一对代理项(U+D83D U+DE00)与私用区首尾字符(U+E000、U+F8FF):私用区的被丢掉,
    /// 代理项与其余字符按原来的顺序全部留下;随后追加的空格与中文照常。创建框 "ab·c😀d·e·f" → "abc😀def"(8 个 UTF-16 字符,含那对代理项的两个),再追加 " 勇者" 共 11 个。
    /// </summary>
    [Fact]
    public void A_mixed_input_string_drops_only_the_private_use_characters_in_both_boxes()
    {
        CharacterCreateModal create = NewCreate();
        create.Type("ab\uF700c\uD83D\uDE00d\uE000e\uF8FFf");
        Assert.Equal("abc\uD83D\uDE00def", create.Name);
        create.Type(" 勇者");
        Assert.Equal("abc\uD83D\uDE00def 勇者", create.Name);

        CharacterDeleteModal delete = NewDelete();
        delete.Type("He\uF701ro\uD83D\uDE00A\uF8FF");
        Assert.Equal("Hero\uD83D\uDE00A", delete.ConfirmName);
        delete.Type(" 勇者");
        Assert.Equal("Hero\uD83D\uDE00A 勇者", delete.ConfirmName);
    }

    /// <summary>
    /// 被丢掉的字符不占字数上限(创建框上限 32、删除确认框上限 64:上限之内的位置只让给通过过滤的字符),退格照常删字。
    /// 创建框:31 个 'a' + 私用区字符 + 'b' + 私用区字符 + 'c' → 31 个 'a' 加 'b',刚好 32 个,'c' 被上限挡掉;
    /// 再来"私用区字符 + 退格":私用区字符被丢,退格删掉 'b' → 只剩 31 个 'a'。删除框同理,上限 64。
    /// </summary>
    [Fact]
    public void Dropped_characters_do_not_take_a_slot_and_backspace_still_works_in_both_boxes()
    {
        CharacterCreateModal create = NewCreate();
        create.Type(new string('a', 31) + "\uF700" + "b" + "\uF700" + "c");
        Assert.Equal(new string('a', 31) + "b", create.Name);
        create.Type("\uF700\b");
        Assert.Equal(new string('a', 31), create.Name);

        CharacterDeleteModal delete = NewDelete();
        delete.Type(new string('a', 63) + "\uF700" + "b" + "\uF700" + "c");
        Assert.Equal(new string('a', 63) + "b", delete.ConfirmName);
        delete.Type("\uF700\b");
        Assert.Equal(new string('a', 63), delete.ConfirmName);
    }

    /// <summary>
    /// 成对的代理项(补充平面字符,这里是 U+1F600)照收,是否能用留给校验:创建名 "abc😀" 是 3 + 4 = 7 个 UTF-8 字节,名字检查报
    /// "不支持超出基本多文种平面的字符";删除确认名 "Hero😀" 是 4 + 4 = 8 个字节,目标角色就叫这个名字时确认成立。
    /// </summary>
    [Fact]
    public void A_surrogate_pair_is_taken_in_both_boxes_and_left_to_the_name_checks()
    {
        CharacterCreateModal create = NewCreate();
        create.Type("abc\uD83D\uDE00");
        Assert.Equal("abc\uD83D\uDE00", create.Name);
        Assert.Equal(7, create.NameByteCount);
        Assert.Equal(OnlineCharacterNameError.NonBmpCharacter, create.NameError);

        var delete = new CharacterDeleteModal(2, "Hero\uD83D\uDE00", "职业0", 25, new SizedFonts());
        Assert.False(delete.IsNameMatched);
        delete.Type("Hero\uD83D\uDE00");
        Assert.Equal("Hero\uD83D\uDE00", delete.ConfirmName);
        Assert.True(delete.IsNameMatched);
    }

    // ------------------------------------------------------------------ 经外壳流程:到达后端的字符串

    /// <summary>外壳 + 假后端 + 合成时间,走到选角界面(名册由调用者给)。</summary>
    private sealed class FlowRig
    {
        public readonly FakeOnlineBackend Backend = new FakeOnlineBackend { AllowCharacterWrite = true };
        public readonly OnlineShellFlow Flow;
        private long _now = 1000;

        public FlowRig(params (string Name, byte Job, byte Level)[] roster)
        {
            Backend.SeedManagedRoster(roster);
            var options = new OnlineShellOptions
            {
                CharacterSelect = new OnlineCharacterSelectOptions(),
                CharacterManage = Backend,
                Fonts = new SizedFonts(),
                Art = new CharacterSelectScene(new ShellFakeSprites()),
            };
            Flow = new OnlineShellFlow(Backend, options);
            Flow.Type("player_01");
            Flow.Key(OnlineShellKey.Tab);
            Flow.Type("synthetic-pw");
            Flow.Key(OnlineShellKey.Enter);
            Pump(4);
            Assert.Equal(OnlineShellStage.CharacterSelect, Flow.Stage);
        }

        public void Pump(int times)
        {
            for (int i = 0; i < times; i++)
            {
                Flow.Poll(_now);
            }
        }

        public void ClickButton(CharacterSelectButton button)
        {
            HitRect rect = CharacterSelectArt.ButtonRect(button);
            Flow.Click(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Pump(1);
        }
    }

    /// <summary>
    /// 创建:一帧输入 "名·字·甲乙"(两个私用区字符夹在汉字之间)→ 名字框里只有 "名字甲乙"(4 个汉字 = 12 字节,合规),回车后后端收到的就是这四个字。
    /// 没有补缺时后端收到的是带两个私用区字符的 6 个字符(18 字节),服务器会拿到看不见的垃圾字符。
    /// </summary>
    [Fact]
    public void The_create_request_reaches_the_backend_without_private_use_characters()
    {
        var rig = new FlowRig(("HeroA", 0, 10));
        rig.ClickButton(CharacterSelectButton.Create);
        Assert.NotNull(rig.Flow.CreateModal);

        rig.Flow.Type("名\uF700字\uF8FF甲乙");
        Assert.Equal("名字甲乙", rig.Flow.CreateModal.Name);
        rig.Flow.Key(OnlineShellKey.Enter);
        rig.Pump(3);

        Assert.Equal(1, rig.Backend.CreateCalls);
        Assert.Equal("名字甲乙", rig.Backend.LastCreateName);
    }

    /// <summary>
    /// 删除:目标角色叫 "HeroA";一帧输入 "Hero·A·"(方向键、功能键的私用区字符夹在中间与结尾)→ 确认框里是 "HeroA",匹配,回车后后端收到的确认名就是 "HeroA"。
    /// 没有补缺时确认框里是 "Hero\uF701A\uF700",不匹配,请求根本发不出去(玩家以为输对了却删不掉)。
    /// </summary>
    [Fact]
    public void A_delete_confirmation_typed_with_stray_private_use_characters_still_matches_and_reaches_the_backend_clean()
    {
        var rig = new FlowRig(("HeroA", 0, 10));
        rig.ClickButton(CharacterSelectButton.Delete);
        Assert.NotNull(rig.Flow.DeleteModal);

        rig.Flow.Type("Hero\uF701A\uF700");
        Assert.Equal("HeroA", rig.Flow.DeleteModal.ConfirmName);
        rig.Flow.Key(OnlineShellKey.Enter);
        rig.Pump(3);

        Assert.Equal(1, rig.Backend.DeleteCalls);
        Assert.Equal("HeroA", rig.Backend.LastDeleteConfirmName);
    }
}
