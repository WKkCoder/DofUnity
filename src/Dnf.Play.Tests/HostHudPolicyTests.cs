namespace Dnf.Play.Tests;

/// <summary>
/// 宿主调试文字层(F1 开关)在联网外壳下的默认与说明文字(M-01):
/// 联网下默认关、<c>-dnfhud</c> 强制开、<c>-dnfnohud</c> 优先关;联网下副本与加载画面的键位说明不能再写与实际相反的键。
/// </summary>
public sealed class HostHudPolicyTests
{
    /// <summary>
    /// 联网 × 手机 × -dnfnohud × -dnfhud 的 16 种组合,期望全部手算。规则:有 -dnfnohud 一律关;否则有 -dnfhud 一律开;
    /// 否则联网关;否则(离线)桌面开、手机关。
    /// </summary>
    [Theory]
    // ---- 离线桌面
    [InlineData(false, false, false, false, true)]     // 什么参数都没有:开(离线老行为)
    [InlineData(false, false, false, true, true)]
    [InlineData(false, false, true, false, false)]     // -dnfnohud:关(离线老行为)
    [InlineData(false, false, true, true, false)]      // 两个都写:-dnfnohud 优先
    // ---- 离线手机
    [InlineData(false, true, false, false, false)]     // 手机默认关(没有 F1)
    [InlineData(false, true, false, true, true)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, true, true, true, false)]
    // ---- 联网桌面
    [InlineData(true, false, false, false, false)]     // 联网默认关(M-01)
    [InlineData(true, false, false, true, true)]       // -dnfhud 强制开(M-01)
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, true, true, false)]       // -dnfnohud 优先
    // ---- 联网手机
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, true, true, false)]
    public void The_hud_default_depends_on_online_mobile_and_the_two_arguments(bool online, bool mobile, bool noHudArg, bool hudArg, bool expected)
    {
        Assert.Equal(expected, HostInputPolicy.HudOnAtStart(online, mobile, noHudArg, hudArg));
    }

    [Theory]
    [InlineData(GameStage.Town)]
    [InlineData(GameStage.DungeonSelect)]
    [InlineData(GameStage.CharacterSelect)]
    public void Stages_whose_offline_help_is_still_right_online_keep_it(GameStage stage)
    {
        Assert.Null(HostHelpText.Online(stage));
    }

    [Fact]
    public void The_online_dungeon_help_names_the_real_keys()
    {
        Assert.Equal(
            "Arrow keys: walk   X: attack   C: jump   A S D: skills   P: pause   Esc: menu   F1: hide text",
            HostHelpText.Online(GameStage.Dungeon));
    }

    [Fact]
    public void The_online_loading_help_promises_no_keys_that_do_nothing()
    {
        Assert.Equal("Loading screen   F1: hide text", HostHelpText.Online(GameStage.Loading));
    }

    [Theory]
    [InlineData(GameStage.Dungeon)]
    [InlineData(GameStage.Loading)]
    public void The_online_help_never_says_the_opposite_of_what_the_keys_do(GameStage stage)
    {
        string help = HostHelpText.Online(stage);

        Assert.NotNull(help);
        Assert.DoesNotContain("Esc: quit", help);                       // 联网下 Esc 在副本里是系统菜单、在加载画面里被忽略
        Assert.DoesNotContain("Space: pause", help);                    // 战斗里空格是增益键、联网加载画面里空格不暂停
        Assert.DoesNotContain("the flow moves on by itself", help);     // 握手没完成时它不会自己往下走
        Assert.Contains("F1: hide text", help);
    }
}
