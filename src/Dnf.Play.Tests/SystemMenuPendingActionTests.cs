namespace Dnf.Play.Tests;

/// <summary>
/// 系统菜单的只读"选定项"(<see cref="SystemMenu.PendingAction"/>):宿主据此知道菜单刚选定了一项(流程要等下一次轮询才取走它),
/// 用来在手动暂停之后选定菜单项时同时解除暂停(S-02d)。
/// </summary>
public sealed class SystemMenuPendingActionTests
{
    [Fact]
    public void Nothing_is_pending_before_the_menu_is_used()
    {
        var menu = new SystemMenu();

        Assert.Equal(SystemMenuAction.None, menu.PendingAction);
    }

    [Fact]
    public void Picking_a_row_makes_it_pending_without_taking_it_and_taking_it_clears_it()
    {
        var menu = new SystemMenu();
        Assert.True(menu.Show(GameStage.Dungeon));

        menu.ChooseNumber(2);       // 副本里第二行:放弃回城

        Assert.False(menu.Open);
        Assert.Equal(SystemMenuAction.ReturnToTown, menu.PendingAction);
        Assert.Equal(SystemMenuAction.ReturnToTown, menu.PendingAction);   // 只读:看几次都在
        Assert.Equal(SystemMenuAction.ReturnToTown, menu.TakeAction());
        Assert.Equal(SystemMenuAction.None, menu.PendingAction);
        Assert.Equal(SystemMenuAction.None, menu.TakeAction());
    }

    [Theory]
    [InlineData(1, SystemMenuAction.Resume)]
    [InlineData(2, SystemMenuAction.CharacterSelect)]
    [InlineData(3, SystemMenuAction.Quit)]
    public void Every_row_of_the_town_menu_becomes_the_pending_action(int number, SystemMenuAction expected)
    {
        var menu = new SystemMenu();
        Assert.True(menu.Show(GameStage.Town));

        menu.ChooseNumber(number);

        Assert.Equal(expected, menu.PendingAction);
    }

    [Fact]
    public void Closing_the_menu_without_choosing_leaves_nothing_pending()
    {
        var menu = new SystemMenu();
        Assert.True(menu.Show(GameStage.Town));

        menu.Close();

        Assert.False(menu.Open);
        Assert.Equal(SystemMenuAction.None, menu.PendingAction);
    }

    [Fact]
    public void Closing_the_menu_drops_a_pending_pick_and_showing_it_again_starts_clean()
    {
        var menu = new SystemMenu();
        Assert.True(menu.Show(GameStage.Dungeon));
        menu.ChooseNumber(3);
        Assert.Equal(SystemMenuAction.Quit, menu.PendingAction);

        menu.Close();
        Assert.Equal(SystemMenuAction.None, menu.PendingAction);

        menu.ChooseNumber(1);       // 没开着:什么也选不上
        Assert.Equal(SystemMenuAction.None, menu.PendingAction);

        Assert.True(menu.Show(GameStage.Dungeon));
        Assert.Equal(SystemMenuAction.None, menu.PendingAction);
    }

    [Fact]
    public void Reopening_the_menu_discards_an_untaken_pick()
    {
        var menu = new SystemMenu();
        Assert.True(menu.Show(GameStage.Town));
        menu.ChooseNumber(3);
        Assert.Equal(SystemMenuAction.Quit, menu.PendingAction);

        Assert.True(menu.Show(GameStage.Town));

        Assert.Equal(SystemMenuAction.None, menu.PendingAction);
    }
}
