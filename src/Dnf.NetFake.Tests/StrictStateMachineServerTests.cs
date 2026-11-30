using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>严格模式规则 1 与规则 7(状态查询):用户状态机、静默忽略、状态迁移,在真 TCP 上跑。</summary>
public sealed class StrictStateMachineServerTests
{
    private static readonly byte[] SetAreaPayload = TownAreaPayloads.BuildSetUserArea(1, 0, 400, 300);

    [Fact]
    public async Task The_user_state_walks_connect_login_town_dungeon_and_back_to_town()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.ConnectAsync();
        await rig.WaitEventAsync("connection_accepted");
        Assert.Equal(0, rig.Server.GetUserState(0));

        int loginTarget = client.OuterFrames + 8;
        await client.LoginAsync();
        Assert.True(await client.WaitOuterFramesAsync(loginTarget));
        Assert.Equal(2, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(8, null, 12);
        Assert.Equal(2, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(4, null, 64);
        Assert.Equal(3, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(15, null, 1);
        Assert.Equal(5, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 2);
        Assert.Equal(5, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(45, null, 5);
        Assert.Equal(3, rig.Server.GetUserState(0));
        Assert.Equal(3, rig.Server.LastUserState);
    }

    [Fact]
    public async Task Start_game_is_accepted_only_in_town_and_moves_the_state_to_5()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.LoginAsync();   // 状态 2:登录了但还没选角

        await rig.AssertIgnoredAsync(client, 15, null, "start_game_ignored");
        Assert.Equal(2, rig.Server.GetUserState(0));

        await client.SendAndWaitAsync(8, null, 12);
        await client.SendAndWaitAsync(4, null, 64);
        Assert.Equal(3, rig.Server.GetUserState(0));
        await client.SendAndWaitAsync(15, null, 1);
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task A_second_start_game_in_the_battle_field_state_is_silently_ignored()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        await client.SendAndWaitAsync(15, null, 1);

        await rig.AssertIgnoredAsync(client, 15, null, "start_game_ignored");

        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Start_game_before_any_login_is_silently_ignored()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.ConnectAsync();

        await rig.AssertIgnoredAsync(client, 15, null, "start_game_ignored");

        Assert.Equal(0, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Select_dungeon_in_town_is_silently_ignored_and_the_connection_stays_usable()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        await rig.AssertIgnoredAsync(client, 16, StrictRig.SelectDungeonPayload(), "select_dungeon_ignored");
        Assert.Equal(3, rig.Server.GetUserState(0));

        // 之后照常进副本
        await rig.EnterDungeonAsync(client);
        Assert.Equal(5, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Select_dungeon_is_accepted_in_state_13_as_well_and_leaves_the_state_alone()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        await client.SendAndWaitAsync(15, null, 1);
        rig.Server.SetUserState(0, 13);

        await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 2);

        Assert.Equal(13, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Select_dungeon_is_ignored_in_every_state_the_ledger_does_not_list()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        int index = 0;
        foreach (int state in new[] { 0, 2, 3, 4, 6, 10, 12, 14 })
        {
            rig.Server.SetUserState(index, state);
            await rig.AssertIgnoredAsync(client, 16, StrictRig.SelectDungeonPayload(), "select_dungeon_ignored");
            Assert.Equal(state, rig.Server.GetUserState(index));
        }
    }

    [Fact]
    public async Task Set_area_is_processed_in_town_and_ignored_in_every_other_state()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        await client.SendAndWaitAsync(38, SetAreaPayload, 2);   // 城镇:照常回 0/23 与 0/24

        foreach (int state in new[] { 0, 2, 4, 5, 10, 12, 13 })
        {
            rig.Server.SetUserState(0, state);
            await rig.AssertIgnoredAsync(client, 38, SetAreaPayload, "set_area_ignored");
        }
        rig.Server.SetUserState(0, 3);
        await client.SendAndWaitAsync(38, SetAreaPayload, 2);
    }

    [Fact]
    public async Task Give_up_in_town_is_silently_ignored()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        await rig.AssertIgnoredAsync(client, 45, null, "give_up_ignored");

        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Give_up_is_accepted_in_states_5_a_c_and_d_and_returns_the_user_to_town()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        foreach (int state in new[] { 5, 10, 12, 13 })
        {
            await client.SendAndWaitAsync(15, null, 1);
            await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 2);
            rig.Server.SetUserState(0, state);

            await client.SendAndWaitAsync(45, null, 5);

            Assert.Equal(3, rig.Server.GetUserState(0));
        }
    }

    [Fact]
    public async Task Give_up_is_ignored_in_every_state_the_ledger_does_not_list()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();
        foreach (int state in new[] { 0, 2, 3, 4, 6, 7, 9, 11, 14 })
        {
            rig.Server.SetUserState(0, state);
            await rig.AssertIgnoredAsync(client, 45, null, "give_up_ignored");
            Assert.Equal(state, rig.Server.GetUserState(0));
        }
    }

    [Fact]
    public async Task A_failed_character_selection_leaves_the_state_at_2()
    {
        using var rig = new StrictRig(s => s.Fault = FakeFaultMode.SelectRefused);
        FakeProtocolClient client = await rig.LoginAsync();
        await client.SendAndWaitAsync(8, null, 12);

        await client.SendAndWaitAsync(4, null, 64);

        Assert.Equal(2, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Settlement_return_puts_the_user_back_in_town_but_the_secret_shop_and_ui_sync_do_not()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);

        // 神秘商店(命令 3)与"仅界面同步"(标志 2)都不回城
        await client.SendAndWaitAsync(75, new byte[] { 1, 3 }, 3);
        Assert.Equal(5, rig.Server.GetUserState(0));
        await client.SendAndWaitAsync(75, new byte[] { 2, 2 }, 1);
        Assert.Equal(5, rig.Server.GetUserState(0));

        // 执行回城(命令 2):状态回 3,并推回城信号
        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
        await rig.WaitEventAsync("settle_return");
    }

    [Fact]
    public async Task Settlement_retry_and_select_other_dungeon_also_return_to_town()
    {
        using var rig = new StrictRig(StrictRig.Corridor(1));
        FakeProtocolClient client = await rig.DungeonAsync();
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);

        await client.SendAndWaitAsync(75, new byte[] { 1, 0 }, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));

        // 重来:回城后再发开始游戏与选副本
        await rig.EnterDungeonAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 }, clearNoticeAtEnd: true);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        await client.SendAndWaitAsync(75, new byte[] { 1, 1 }, 3);
        Assert.Equal(3, rig.Server.GetUserState(0));
    }

    [Fact]
    public async Task Kills_and_settlement_outside_a_dungeon_are_silently_ignored()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.TownAsync();

        await rig.AssertIgnoredAsync(client, 42, OnlineCombatPayloads.BuildKill(9100), "kill_ignored");
        await rig.AssertIgnoredAsync(client, 49, OnlineCombatPayloads.BuildSettlement(), "settle_ignored");
        await rig.AssertIgnoredAsync(client, 40, OnlineCombatPayloads.BuildRoomLoaded(), "room_loaded_ignored");
    }

    [Fact]
    public async Task Default_mode_has_no_state_machine_and_exposes_no_state()
    {
        using var rig = new StrictRig(strict: false);
        FakeProtocolClient client = await rig.ConnectAsync();

        // 没登录就发选副本:默认模式照回 0/28 与 0/29
        await client.SendAndWaitAsync(16, StrictRig.SelectDungeonPayload(), 2);

        Assert.False(rig.Server.StrictEnabled);
        Assert.Equal(-1, rig.Server.GetUserState(0));
        Assert.Equal(-1, rig.Server.LastUserState);
        Assert.Empty(rig.Server.StrictLog);
        Assert.Equal(0, rig.Server.StrictEventCount("connection_accepted"));
    }

    [Fact]
    public async Task The_state_of_a_closed_connection_is_kept_and_the_connection_reports_closed()
    {
        using var rig = new StrictRig();
        FakeProtocolClient client = await rig.DungeonAsync();
        Assert.False(rig.Server.IsConnectionClosed(0));

        client.Dispose();
        await rig.WaitEventAsync("connection_closed");

        Assert.True(rig.Server.IsConnectionClosed(0));
        Assert.Equal(5, rig.Server.GetUserState(0));   // 断线时还在战斗场态:服务端走断线路径,不靠 1/45
        Assert.Equal(-1, rig.Server.GetUserState(7));
        Assert.False(rig.Server.IsConnectionClosed(7));
    }

    [Fact]
    public async Task Each_connection_has_its_own_state()
    {
        using var rig = new StrictRig();
        FakeProtocolClient a = await rig.TownAsync("player_01");
        FakeProtocolClient b = await rig.TownAsync("player_02");

        await a.SendAndWaitAsync(15, null, 1);

        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(3, rig.Server.GetUserState(1));
        Assert.Equal(3, rig.Server.LastUserState);
    }
}
