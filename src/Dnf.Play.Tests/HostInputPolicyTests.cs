namespace Dnf.Play.Tests;

/// <summary>
/// 宿主键鼠输入的判定纯函数(<see cref="HostInputPolicy"/>):Esc 在系统菜单没开成之后做什么。
/// 期望值全是手算的字面量,不在测试里再实现一遍判定。
/// </summary>
public sealed class HostInputPolicyTests
{
    private const EscapeFallbackAction Quit = EscapeFallbackAction.Quit;
    private const EscapeFallbackAction SelectBack = EscapeFallbackAction.SelectBack;
    private const EscapeFallbackAction CharBack = EscapeFallbackAction.CharacterSelectBack;
    private const EscapeFallbackAction Ignore = EscapeFallbackAction.Ignore;

    /// <summary>
    /// 阶段(5)× 联网(2)× 在副本选择(2)× 在选角(2)= 40 种组合,每一种的期望都写成字面量。
    /// 手算规则:在副本选择 → 选择界面返回;否则在选角 → 选角返回;否则联网且在加载画面 → 忽略;否则退出。
    /// </summary>
    private static readonly (GameStage Stage, bool Online, bool InSelect, bool InCharacter, EscapeFallbackAction Expected)[] Table =
    {
        // ---- 在副本选择界面(不论阶段、联网与否、选角标志):选择界面返回,共 20 种
        (GameStage.Town, false, true, false, SelectBack),
        (GameStage.Town, false, true, true, SelectBack),
        (GameStage.Town, true, true, false, SelectBack),
        (GameStage.Town, true, true, true, SelectBack),
        (GameStage.DungeonSelect, false, true, false, SelectBack),
        (GameStage.DungeonSelect, false, true, true, SelectBack),
        (GameStage.DungeonSelect, true, true, false, SelectBack),
        (GameStage.DungeonSelect, true, true, true, SelectBack),
        (GameStage.Dungeon, false, true, false, SelectBack),
        (GameStage.Dungeon, false, true, true, SelectBack),
        (GameStage.Dungeon, true, true, false, SelectBack),
        (GameStage.Dungeon, true, true, true, SelectBack),
        (GameStage.Loading, false, true, false, SelectBack),
        (GameStage.Loading, false, true, true, SelectBack),
        (GameStage.Loading, true, true, false, SelectBack),
        (GameStage.Loading, true, true, true, SelectBack),
        (GameStage.CharacterSelect, false, true, false, SelectBack),
        (GameStage.CharacterSelect, false, true, true, SelectBack),
        (GameStage.CharacterSelect, true, true, false, SelectBack),
        (GameStage.CharacterSelect, true, true, true, SelectBack),

        // ---- 不在副本选择、在选角界面:选角返回,共 10 种
        (GameStage.Town, false, false, true, CharBack),
        (GameStage.Town, true, false, true, CharBack),
        (GameStage.DungeonSelect, false, false, true, CharBack),
        (GameStage.DungeonSelect, true, false, true, CharBack),
        (GameStage.Dungeon, false, false, true, CharBack),
        (GameStage.Dungeon, true, false, true, CharBack),
        (GameStage.Loading, false, false, true, CharBack),
        (GameStage.Loading, true, false, true, CharBack),
        (GameStage.CharacterSelect, false, false, true, CharBack),
        (GameStage.CharacterSelect, true, false, true, CharBack),

        // ---- 两个界面都不在:离线一律退出(离线演示老行为),共 5 种
        (GameStage.Town, false, false, false, Quit),
        (GameStage.DungeonSelect, false, false, false, Quit),
        (GameStage.Dungeon, false, false, false, Quit),
        (GameStage.Loading, false, false, false, Quit),
        (GameStage.CharacterSelect, false, false, false, Quit),

        // ---- 两个界面都不在:联网只有加载画面忽略,其余照旧退出,共 5 种
        (GameStage.Town, true, false, false, Quit),
        (GameStage.DungeonSelect, true, false, false, Quit),
        (GameStage.Dungeon, true, false, false, Quit),
        (GameStage.Loading, true, false, false, Ignore),
        (GameStage.CharacterSelect, true, false, false, Quit),
    };

    public static IEnumerable<object[]> Rows()
    {
        foreach ((GameStage stage, bool online, bool inSelect, bool inCharacter, EscapeFallbackAction expected) in Table)
        {
            yield return new object[] { stage, online, inSelect, inCharacter, expected };
        }
    }

    [Fact]
    public void The_escape_table_lists_every_one_of_the_forty_combinations_exactly_once()
    {
        Assert.Equal(5 * 2 * 2 * 2, Table.Length);
        Assert.Equal(40, Table.Select(r => (r.Stage, r.Online, r.InSelect, r.InCharacter)).Distinct().Count());
        foreach (GameStage stage in Enum.GetValues<GameStage>())
        {
            Assert.Equal(8, Table.Count(r => r.Stage == stage));
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Escape_fallback_matches_the_hand_computed_table(GameStage stage, bool online, bool inSelect, bool inCharacter, EscapeFallbackAction expected)
    {
        Assert.Equal(expected, HostInputPolicy.EscapeFallback(stage, online, inSelect, inCharacter));
    }

    [Fact]
    public void Online_loading_screen_ignores_escape_instead_of_quitting_the_whole_client()
    {
        // 联网握手与过场还在走:一个 Esc 不该把整个客户端关掉(S-01)。
        Assert.Equal(Ignore, HostInputPolicy.EscapeFallback(GameStage.Loading, online: true, inDungeonSelect: false, inCharacterSelect: false));
    }

    [Fact]
    public void Offline_loading_screen_still_quits_on_escape_as_the_offline_demo_always_did()
    {
        Assert.Equal(Quit, HostInputPolicy.EscapeFallback(GameStage.Loading, online: false, inDungeonSelect: false, inCharacterSelect: false));
    }

    [Fact]
    public void Online_stages_other_than_loading_keep_their_escape_behaviour()
    {
        Assert.Equal(Quit, HostInputPolicy.EscapeFallback(GameStage.Town, online: true, inDungeonSelect: false, inCharacterSelect: false));
        Assert.Equal(Quit, HostInputPolicy.EscapeFallback(GameStage.Dungeon, online: true, inDungeonSelect: false, inCharacterSelect: false));
        Assert.Equal(SelectBack, HostInputPolicy.EscapeFallback(GameStage.DungeonSelect, online: true, inDungeonSelect: true, inCharacterSelect: false));
        Assert.Equal(CharBack, HostInputPolicy.EscapeFallback(GameStage.CharacterSelect, online: true, inDungeonSelect: false, inCharacterSelect: true));
    }

    // ------------------------------------------------------------------ 鼠标左键兜底分支要不要暂停(S-02a)

    /// <summary>联网 × 有没有触屏操作层:只有"离线桌面、没有触屏层"这一种会暂停(离线老行为);联网一律不暂停。</summary>
    [Theory]
    [InlineData(false, false, true)]    // 离线桌面:点哪里都暂停(老行为,不变)
    [InlineData(false, true, false)]    // 离线、开着触屏层:触屏层有自己的暂停键
    [InlineData(true, false, false)]    // 联网桌面:误点不暂停(S-02a)
    [InlineData(true, true, false)]     // 联网、开着触屏层:同样不暂停
    public void A_click_in_the_fallback_branch_pauses_only_on_the_offline_desktop(bool online, bool touchOverlayPresent, bool expected)
    {
        Assert.Equal(expected, HostInputPolicy.ClickTogglesPause(online, touchOverlayPresent));
    }

    // ------------------------------------------------------------------ 空格落到"暂停"这一档要不要暂停(S-02b)

    /// <summary>阶段 × 联网:只有"联网下的加载画面"不暂停,其余 9 种都照旧暂停。</summary>
    [Theory]
    [InlineData(GameStage.Town, false, true)]
    [InlineData(GameStage.Town, true, true)]
    [InlineData(GameStage.DungeonSelect, false, true)]
    [InlineData(GameStage.DungeonSelect, true, true)]
    [InlineData(GameStage.Dungeon, false, true)]
    [InlineData(GameStage.Dungeon, true, true)]
    [InlineData(GameStage.Loading, false, true)]    // 离线加载画面里空格照旧暂停
    [InlineData(GameStage.Loading, true, false)]    // 联网加载画面:握手与过场照常往下走(S-02b)
    [InlineData(GameStage.CharacterSelect, false, true)]
    [InlineData(GameStage.CharacterSelect, true, true)]
    public void Space_in_the_pause_slot_pauses_everywhere_except_the_online_loading_screen(GameStage stage, bool online, bool expected)
    {
        Assert.Equal(expected, HostInputPolicy.SpaceTogglesPause(stage, online));
    }

    // ------------------------------------------------------------------ 手动暂停后在系统菜单里选了一项,要不要同时解除暂停(S-02d)

    private const SystemMenuAction None = SystemMenuAction.None;
    private const SystemMenuAction Resume = SystemMenuAction.Resume;
    private const SystemMenuAction GiveUp = SystemMenuAction.ReturnToTown;
    private const SystemMenuAction CharSelect = SystemMenuAction.CharacterSelect;
    private const SystemMenuAction QuitGame = SystemMenuAction.Quit;

    /// <summary>
    /// 联网 × 停着 × 窗口还开着 × 选定的项:5 种选定状态各 8 种前三项的组合,共 40 行手算。
    /// 规则:联网、停着、窗口都关了、而且确有选定的项(不是"没选")才解除,每组 8 行里只有"联网、停着、窗口关"这一行是 true(选定项不是 None 时)。
    /// </summary>
    private static readonly (bool Online, bool Paused, bool WindowOpen, SystemMenuAction Pending, bool Expected)[] ResumeTable =
    {
        // ---- 没有选定的项(Esc 取消或根本没开过菜单):8 行全是 false
        (false, false, false, None, false),
        (false, false, true, None, false),
        (false, true, false, None, false),
        (false, true, true, None, false),
        (true, false, false, None, false),
        (true, false, true, None, false),
        (true, true, false, None, false),
        (true, true, true, None, false),

        // ---- 选了"继续游戏"
        (false, false, false, Resume, false),
        (false, false, true, Resume, false),
        (false, true, false, Resume, false),     // 离线:老行为,手动暂停后选继续也还停着
        (false, true, true, Resume, false),
        (true, false, false, Resume, false),     // 没停着:没什么可解除
        (true, false, true, Resume, false),
        (true, true, false, Resume, true),       // 联网、停着、窗口关了:解除(S-02d)
        (true, true, true, Resume, false),       // 窗口还开着:等它们关上

        // ---- 选了"放弃回城":选定的项要流程轮询才执行,同样要解除
        (false, false, false, GiveUp, false),
        (false, false, true, GiveUp, false),
        (false, true, false, GiveUp, false),
        (false, true, true, GiveUp, false),
        (true, false, false, GiveUp, false),
        (true, false, true, GiveUp, false),
        (true, true, false, GiveUp, true),
        (true, true, true, GiveUp, false),

        // ---- 选了"回选角"
        (false, false, false, CharSelect, false),
        (false, false, true, CharSelect, false),
        (false, true, false, CharSelect, false),
        (false, true, true, CharSelect, false),
        (true, false, false, CharSelect, false),
        (true, false, true, CharSelect, false),
        (true, true, false, CharSelect, true),
        (true, true, true, CharSelect, false),

        // ---- 选了"退出游戏"
        (false, false, false, QuitGame, false),
        (false, false, true, QuitGame, false),
        (false, true, false, QuitGame, false),
        (false, true, true, QuitGame, false),
        (true, false, false, QuitGame, false),
        (true, false, true, QuitGame, false),
        (true, true, false, QuitGame, true),
        (true, true, true, QuitGame, false),
    };

    public static IEnumerable<object[]> ResumeRows()
    {
        foreach ((bool online, bool paused, bool windowOpen, SystemMenuAction pending, bool expected) in ResumeTable)
        {
            yield return new object[] { online, paused, windowOpen, pending, expected };
        }
    }

    [Fact]
    public void The_resume_table_lists_every_one_of_the_forty_combinations_exactly_once()
    {
        Assert.Equal(2 * 2 * 2 * 5, ResumeTable.Length);
        Assert.Equal(40, ResumeTable.Select(r => (r.Online, r.Paused, r.WindowOpen, r.Pending)).Distinct().Count());
        Assert.Equal(4, ResumeTable.Count(r => r.Expected));
    }

    [Theory]
    [MemberData(nameof(ResumeRows))]
    public void Picking_a_menu_item_while_manually_paused_resumes_only_online_and_only_once_every_window_is_closed(
        bool online, bool paused, bool windowOpen, SystemMenuAction pending, bool expected)
    {
        Assert.Equal(expected, HostInputPolicy.ShouldResumeAfterMenuPick(online, paused, windowOpen, pending));
    }
}
