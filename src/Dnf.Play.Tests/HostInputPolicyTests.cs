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
}
