using System;
using System.Linq;
using Dnf.NetFake;
using Dnf.Play;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// 离开副本的各条路径(自我中止路径审计表 L-xx,见交付报告)在严格假服上的特征化测试:
/// 每个测试走一条路径,断言路径走完之后服务端的用户状态。
/// <para>
/// 服务端用户状态编号:3 = 城镇,5 = 战斗场(进副本之后);连接被销毁的路径(断线、退出游戏)真服走断线清理,
/// 假服只留"最后一个状态 + 连接已关闭"。
/// </para>
/// <para>
/// <b>已知缺口</b>:除"菜单放弃回城"与"结算超时选返回城镇"之外,客户端的其余离开路径都不发 1/45,
/// 回城时服务端的用户状态仍是 5。这类测试方法名以 <c>Characterization_</c> 开头,断言的是<b>当前</b>状态(仍是 5),
/// 不是红灯、不跳过;修复任务(统一离开流程)落地后,要把这些期望从 5 翻成 3。
/// 与真服一致的路径(菜单放弃回城、结算选返回/再来/选图)与"断线类"(真服走断线清理)是普通绿色测试。
/// </para>
/// 全部放在同一个类里:同类测试在 xUnit 里串行,避免多个完整客户端栈并发拖慢慢机器。
/// </summary>
public sealed class LeaveDungeonCharacterizationTests
{
    // 服务端用户状态(严格假服 FakeUserState 的编号;这里写字面量,按"手算期望"的约定)
    private const int StateTown = 3;
    private const int StateBattleField = 5;

    private static LeavePathRigOptions SingleRoom() => new LeavePathRigOptions();

    private static void WaitSelectNotice(LeavePathRig rig, DungeonSelectNoticeKind kind, string what)
    {
        rig.PumpUntil(
            () => rig.Flow?.Stage == GameStage.DungeonSelect && rig.Flow.Select?.Notice?.Kind == kind,
            what);
    }

    // ───────────────────────── 进图阶段(L-01 .. L-07) ─────────────────────────

    /// <summary>L-01:1/15 被服务端拒绝 → 进图失败回选图;服务端什么都没做,状态仍是城镇,没有缺口。</summary>
    [Fact]
    public void L01_entry_rejected_at_1_15_keeps_server_in_town()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.RejectedCommands[15] = 3);
        using var rig = new LeavePathRig(scenario, SingleRoom());

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Rejected, "1/15 被拒后回到选图界面并提示被拒");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.Server.StrictEventCount("fault_rejected"));
        Assert.Equal(0, rig.CommandCount(16));
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>
    /// L-02:1/15 已被受理(服务端 3 → 5)、1/16 被拒 → 宿主回选图;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-02),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L02_entry_rejected_at_1_16_leaves_server_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.RejectedCommands[16] = 3);
        using var rig = new LeavePathRig(scenario, SingleRoom());

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Rejected, "1/16 被拒后回到选图界面并提示被拒");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-02),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(15));
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("fault_rejected"));
    }

    /// <summary>
    /// L-03:1/15 发出去没有任何回应(超时) → 宿主回选图;服务端没收到/没处理,状态仍是城镇。
    /// (真服上"1/15 石沉大海"的一个典型成因恰恰是服务端用户状态不是 3,见 L-32;没有真服出现频率的数据,这是推断。)
    /// </summary>
    [Fact]
    public void L03_entry_without_any_reply_to_1_15_times_out_and_server_stays_in_town()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(15));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { LoadingNoticeTimeoutMs = 500 });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "1/15 无回应超时后回到选图界面");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.Server.StrictEventCount("fault_silenced"));
        Assert.Equal(0, rig.CommandCount(16));
        // S-1:1/15 发出后没等到 0/27,服务端有没有受理不知道(信念 Maybe)——控制器发一次 1/45 把可能已受理的进图撤回;
        // 严格假服务端在状态 3(城镇)收到 1/45 一律静默忽略,所以服务端状态仍是城镇,宿主也照常回选图(这条不是失败)。
        Assert.Equal(1, rig.CommandCount(45));
    }

    /// <summary>
    /// L-04:1/15 已受理(3 → 5)、1/16 没有回应(超时) → 宿主回选图;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-04),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L04_entry_without_any_reply_to_1_16_leaves_server_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(16));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { DungeonInfoTimeoutMs = 500 });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "1/16 无回应超时后回到选图界面");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-04),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(15));
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>
    /// L-05:进图成功,但宿主造不出起始房(房间工厂返回 null)→ 回选图;不发 1/45、也从没发过 1/40,服务端留在 5。
    /// 已知缺口(审计表 L-05),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L05_start_room_factory_returns_nothing_leaves_server_in_battle_field_state()
    {
        using var rig = new LeavePathRig(
            LeavePathRig.StrictScenario(),
            new LeavePathRigOptions { Build = LeaveRoomBuild.SingleFactoryReturnsNull });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.RoomFailed, "起始房造不出来后回到选图界面并提示房间失败");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-05),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(0, rig.CommandCount(40));             // 起始房没造出来,"装载完成"从没发过
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_armed_start_room"));
    }

    /// <summary>
    /// L-06:进图成功,但起始房里一只怪都刷不出来(NothingSpawned)→ 回选图;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-06),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L06_start_room_without_any_monster_leaves_server_in_battle_field_state()
    {
        using var rig = new LeavePathRig(
            LeavePathRig.StrictScenario(),
            new LeavePathRigOptions { Build = LeaveRoomBuild.SingleNothingSpawned });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.RoomFailed, "起始房刷不出怪后回到选图界面并提示房间失败");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-06),修复任务要翻成 StateTown
        Assert.Equal(0, rig.CommandCount(40));
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>
    /// L-07:等 1/16 回应时连接被服务端关掉 → 宿主走断线清理回登录页;不发 1/45(发不出去)。
    /// 断线类:真服在连接断开时清理用户(副本、队伍),不是缺口;假服只留"最后一个状态 5 + 连接已关闭"。
    /// </summary>
    [Fact]
    public void L07_connection_closed_while_waiting_for_1_16_returns_to_login_with_the_connection_gone()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(16));
        using var rig = new LeavePathRig(scenario, SingleRoom());

        rig.PumpUntil(() => rig.CommandCount(16) >= 1, "1/16 已发出、正在等回应");
        rig.Server.CloseAllClients();
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "断线后回到登录页");

        Assert.True(rig.ServerConnectionClosed);
        Assert.Equal(StateBattleField, rig.ServerState);   // 连接已销毁;真服走断线清理,这里只留最后状态
        Assert.Equal(0, rig.CommandCount(45));
    }

    // ───────────────────────── 在副本里(L-08 .. L-14) ─────────────────────────

    /// <summary>L-08:玩家菜单"放弃回城" → 发 1/45 → 等回城信号 → 才本地回城;服务端 5 → 3,与真服一致。</summary>
    [Fact]
    public void L08_menu_give_up_sends_1_45_waits_for_return_signal_and_server_goes_back_to_town()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;
        Assert.Equal(StateBattleField, rig.ServerState);

        int giveUpsBefore = rig.Flow.GiveUps;
        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);                  // 第 2 行 = 放弃回城
        rig.PumpUntil(() => rig.InTown && rig.Flow.GiveUps == giveUpsBefore + 1, "放弃回城后回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=GaveUp "));
    }

    /// <summary>
    /// L-09:放弃回城的 1/45 没有得到回城串(等 1/45 超时)→ 宿主在超时后照样本地回城(提示"超时");服务端留在 5。
    /// 已知缺口(审计表 L-09,"未确认的离开仍当作已回城"),修复任务要把期望翻成"连接被重连、服务端状态已清理"。
    /// </summary>
    [Fact]
    public void Characterization_L09_give_up_without_return_signal_times_out_and_returns_locally_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(45));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { GiveUpTimeoutMs = 800 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        int giveUpsBefore = rig.Flow.GiveUps;
        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);
        rig.PumpUntil(() => rig.InTown && rig.Flow.GiveUps == giveUpsBefore + 1, "放弃回城超时后本地回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-09),修复任务要翻成"已重连 / 状态已清理"
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("fault_silenced"));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=Timeout "));
    }

    /// <summary>
    /// L-11:整段战斗上限到点(战斗阶段里没等到通关通知,探针叫 NoClearNotice)→ 宿主放弃整局回城;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-11),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L11_overall_timeout_in_the_fight_returns_to_town_with_server_still_in_battle_field_state()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), new LeavePathRigOptions { OverallTimeoutMs = 1200 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;                           // 不打怪,让整段战斗上限先到
        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "整段上限到点后放弃整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-11),修复任务要翻成 StateTown
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=Timeout "));
    }

    /// <summary>
    /// L-12:战斗中连接被服务端关掉(杀怪时断线)→ 宿主走断线清理回登录页;不发 1/45(发不出去)。
    /// 断线类:真服走断线清理,不是缺口;假服只留"最后一个状态 5 + 连接已关闭"。
    /// </summary>
    [Fact]
    public void L12_connection_closed_mid_fight_returns_to_login_with_the_connection_gone()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Fault = FakeFaultMode.MidDisconnect);
        using var rig = new LeavePathRig(scenario, SingleRoom());

        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login && rig.Flow != null && rig.ServerConnectionClosed,
            "杀怪时被断线后回到登录页");

        Assert.True(rig.ServerConnectionClosed);
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));
        // 副本控制器的"leave reason=Disconnected"日志写不写,取决于外壳与控制器谁先看到断线(外壳先回登录页就不再轮询控制器),这里不断言。
    }

    /// <summary>
    /// L-10:结算通知迟迟不来(SettleIncomplete:只回 0x22 不回 0x23,结算上限到点)→ 结算菜单降级、只开放"返回城镇";
    /// 选它时发一次 1/45(不是 1/75)并等回城信号,服务端 5 → 3,与真服一致。
    /// </summary>
    [Fact]
    public void L10_settlement_notice_timeout_then_return_to_town_sends_1_45_and_server_goes_back_to_town()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Fault = FakeFaultMode.SettleIncomplete);
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { SettlementTimeoutMs = 700 })
        {
            HoldSettlementMenu = true,
        };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.ReturnToTown),
            "结算通知超时后菜单只开放返回城镇");
        rig.DriveGame = false;
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));

        Assert.True(rig.SettlementController.Choose(SettlementChoice.ReturnToTown));
        rig.PumpUntil(() => rig.InTown, "选返回城镇后回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(0, rig.CommandCount(75));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=confirmed "));
    }

    /// <summary>
    /// L-13:换房请求一直被服务端拒绝(19/20/…)直到额度用完(每间房 3 次)→ 宿主中止整局(MoveRefused)回城;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-13),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L13_move_refused_until_the_budget_is_gone_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.RejectedCommands[48] = 20;
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房被拒到额度后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-13),修复任务要翻成 StateTown
        Assert.Equal(3, rig.CommandCount(48));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=MoveRefused "));
    }

    /// <summary>
    /// L-14:换房请求发出去一直没有结果(MoveTimeout:1/48 没有回应、新房间通知也不来)→ 宿主中止整局回城;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-14),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L14_move_without_any_answer_times_out_and_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(48);
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, MoveWaitLimitMs = 1500 });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房等不到结果后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-14),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=MoveTimeout "));
    }

    /// <summary>
    /// L-17:换房成功,但宿主造不出第二间房(房间工厂返回 null,RoomBuild)→ 宿主中止整局回城;不发 1/45,服务端留在 5(已经换到第二间)。
    /// 已知缺口(审计表 L-17),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L17_second_room_factory_returns_nothing_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s));
        using var rig = new LeavePathRig(
            scenario,
            new LeavePathRigOptions { MultiRoom = true, Build = LeaveRoomBuild.SecondRoomFactoryReturnsNull });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "第二间房造不出来后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-17),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=RoomBuild "));
    }

    /// <summary>
    /// L-18:换房成功,但第二间房里本地怪一只都造不出来、比服务端怪表少(RoomMismatch)→ 宿主中止整局回城;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-18),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L18_second_room_with_fewer_local_monsters_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s, secondMonsters: new[] { 9200, 9201 }));
        using var rig = new LeavePathRig(
            scenario,
            new LeavePathRigOptions { MultiRoom = true, Build = LeaveRoomBuild.SecondRoomFewerMonsters });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "第二间房对不上怪表后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-18),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=RoomMismatch "));
    }

    /// <summary>
    /// L-19:换房成功后发了 1/40,装载完成通知(0/30)一直不来(1/40 被静默)→ 装载握手等满上限,宿主中止整局回城;
    /// 不发 1/45,服务端留在 5。收场的归类取决于流程控制器先看到哪一个(战斗跑器 Timeout 或房间 LoadTimeout),两种都接受。
    /// 已知缺口(审计表 L-19),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L19_room_loaded_notice_never_comes_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(40);
        });
        using var rig = new LeavePathRig(
            scenario,
            new LeavePathRigOptions { MultiRoom = true, RoomHandshakeTimeoutMs = 800 });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "装载握手等满上限后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-19),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(40));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(
            rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=LoadTimeout ")
            || rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=Timeout "),
            rig.Diagnostics());
    }

    /// <summary>
    /// L-20:击杀命令 1/42 全被静默 → 服务端怪表一直没被确认清完,宿主排好的换房请求被联网层留在队里(闸门 RoomNotCleared)、一条 1/48 都没发出去;
    /// 换房等待上限到点,宿主中止整局(RoomNotCleared)回城;不发 1/45,服务端留在 5。
    /// 已知缺口(审计表 L-20),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L20_move_held_back_because_the_room_is_never_confirmed_cleared_returns_to_town_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(42);
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, MoveWaitLimitMs = 1500 });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房等不到清房确认,等待上限到点后中止整局并回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-20),修复任务要翻成 StateTown
        Assert.Equal(0, rig.CommandCount(48));             // 换房请求一直被联网层拦在本地,没发出去
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=RoomNotCleared "), rig.Diagnostics());
    }

    // ───────────────────────── 结算(L-15、L-21 .. L-27) ─────────────────────────

    /// <summary>L-15:结算菜单选"返回城镇" → 发 1/75 → 等回城信号(日志 confirmed)→ 回城;服务端 5 → 3,与真服一致。</summary>
    [Fact]
    public void L15_settlement_return_to_town_sends_1_75_and_server_goes_back_to_town()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());

        rig.PumpUntil(() => rig.Driver.Finished, "自动驾驶走完一局并回城");
        Assert.True(rig.Driver.Succeeded, rig.Diagnostics());

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=confirmed "));
    }

    /// <summary>
    /// L-21:结算菜单选"再来一次" → 发 1/75(命令 0)→ 等回城信号(服务端 5 → 3)→ 再发 1/15、1/16 重新进图(3 → 5);
    /// 第二局结算后返回城镇,服务端最终是 3。与真服一致。
    /// </summary>
    [Fact]
    public void L21_settlement_retry_goes_through_town_state_and_enters_again_then_returns()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom()) { HoldSettlementMenu = true };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.Retry),
            "第一局结算菜单可选再来一次");
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.True(rig.SettlementController.Choose(SettlementChoice.Retry));
        rig.HoldSettlementMenu = false;                  // 第二局结算后让自动驾驶选返回城镇

        rig.PumpUntil(() => rig.Driver.Finished, "第二局结算后回到城镇");
        Assert.True(rig.Driver.Succeeded, rig.Diagnostics());

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(2, rig.CommandCount(15));
        Assert.Equal(2, rig.CommandCount(16));
        Assert.Equal(2, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(2, rig.Server.StrictEventCount("settle_return"));
    }

    /// <summary>L-22:结算菜单选"选择其他副本" → 发 1/75(命令 1)→ 等回城信号 → 回选图界面;服务端 5 → 3,与真服一致。</summary>
    [Fact]
    public void L22_settlement_select_other_dungeon_returns_to_select_screen_with_server_in_town()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom()) { HoldSettlementMenu = true };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.SelectDungeon),
            "结算菜单可选选择其他副本");
        rig.DriveGame = false;                           // 回到选图界面后不让自动驾驶再进图
        Assert.True(rig.SettlementController.Choose(SettlementChoice.SelectDungeon));
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.DungeonSelect, "选择其他副本后回到选图界面");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
    }

    /// <summary>L-23:结算菜单倒计时到点没人选 → 自动选"返回城镇",走与 L-15 同一条 1/75;服务端 5 → 3,与真服一致。</summary>
    [Fact]
    public void L23_settlement_menu_countdown_expiry_returns_to_town_through_1_75()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), new LeavePathRigOptions { MenuCountdownMs = 800 })
        {
            HoldSettlementMenu = true,
        };

        rig.PumpUntil(() => rig.SettlementController != null && rig.SettlementController.IsActive, "结算菜单出现");
        rig.DriveGame = false;
        rig.PumpUntil(() => rig.InTown, "倒计时到点后自动返回城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=choose choice=ReturnToTown source=timeout"));
    }

    /// <summary>
    /// L-24:结算菜单选"返回城镇",1/75 一直没有回应(EPLP 回复超时)→ 回退路径:不发 1/45、不等回城串,直接本地回城;服务端留在 5。
    /// (真服对 1/75 的拒绝回复是 3 字节 [0, 错误码, 命令],假服的通用拒绝旋钮只回 2 字节,宿主不认,同样落到这条超时路径,所以审计表 L-25 并入这里。)
    /// 已知缺口(审计表 L-24),修复任务要把期望翻成 3。
    /// </summary>
    [Fact]
    public void Characterization_L24_settlement_1_75_without_reply_returns_locally_with_server_still_in_battle_field_state()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(75));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { EplpReplyTimeoutMs = 700 })
        {
            HoldSettlementMenu = true,
        };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.ReturnToTown),
            "结算菜单可选返回城镇");
        rig.DriveGame = false;
        Assert.True(rig.SettlementController.Choose(SettlementChoice.ReturnToTown));
        rig.PumpUntil(() => rig.InTown, "1/75 无回应超时后本地回到城镇");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-24),修复任务要翻成 StateTown
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=eplp_timeout "));
    }

    /// <summary>
    /// L-27:停在结算菜单上时连接被服务端关掉 → 结算控制器按断线处理,外壳回登录页;不发 1/45(发不出去)。
    /// 断线类:真服走断线清理,不是缺口;假服只留"最后一个状态 5 + 连接已关闭"。
    /// </summary>
    [Fact]
    public void L27_connection_closed_in_the_settlement_menu_returns_to_login_with_the_connection_gone()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom()) { HoldSettlementMenu = true };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.ReturnToTown),
            "结算菜单可选返回城镇");
        rig.DriveGame = false;
        rig.Server.CloseAllClients();
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "断线后回到登录页");

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(0, rig.CommandCount(75));
    }

    // ───────────────────────── 城镇与退出(L-28 .. L-32) ─────────────────────────

    /// <summary>
    /// L-28:城镇系统菜单"回选角" → 关闭到频道的连接、外壳重连取回角色表;旧连接在城镇态(3)被丢弃,新连接从头开始,没有脏状态可继承。
    /// 与真服一致(没有进过副本,服务端本来就在城镇)。
    /// </summary>
    [Fact]
    public void L28_return_to_character_select_from_town_drops_the_old_connection_in_town_state()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());
        rig.DriveGame = false;                           // 不进副本
        rig.PumpUntil(() => rig.InTown, "进城镇");
        Assert.Equal(StateTown, rig.ServerState);

        rig.TownController.ReturnToCharacterSelect();
        rig.PumpUntil(() => rig.ServerConnectionClosed && rig.Shell.Flow.Stage == OnlineShellStage.CharacterSelect, "旧连接关闭、外壳回到选角");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>L-29:城镇系统菜单"退出游戏" → 外壳关闭连接(不发 1/3);旧连接在城镇态(3)被丢弃。与真服一致(没有进过副本)。</summary>
    [Fact]
    public void L29_quit_from_town_closes_the_connection_in_town_state()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());
        rig.DriveGame = false;
        rig.PumpUntil(() => rig.InTown, "进城镇");

        rig.QuitLikeTheHost();

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>
    /// L-30:在副本里选"退出游戏":宿主不发 1/45,直接关连接;连接被销毁时服务端用户停在 5。
    /// 已知缺口(审计表 L-30):<b>T-I(退出游戏先放弃再断线)合并后这一行会被翻转</b>——那时会先发 1/45、等回城信号再断线,
    /// 服务端状态变成 3,本测试的期望要从 5 翻成 3(T-I 的报告:re/m72/gap/T-I-quit-giveup.md)。
    /// </summary>
    [Fact]
    public void Characterization_L30_quit_from_dungeon_closes_the_connection_with_server_still_in_battle_field_state()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        rig.QuitLikeTheHost();

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口(L-30),T-I 合并后要翻成 StateTown
        Assert.Equal(0, rig.CommandCount(45));
    }

    /// <summary>
    /// L-31:服务端先踢人(起始房的装载超时到点:120 秒里宿主始终没发 1/40,服务端把用户送回城镇并推回城串),宿主此时还在战斗里。
    /// 宿主在战斗阶段不把这串帧当成"被踢回城"——它留在副本里,与服务端(已在 3)对不上;玩家之后选"放弃回城",
    /// 1/45 在状态 3 被服务端静默忽略,宿主等满放弃上限后本地回城,这时两边才重新一致(靠超时兜底,不是靠确认)。
    /// 已知缺口(审计表 L-31),修复任务要让宿主在战斗里认出这串帧并直接回城(翻成"无需等放弃超时")。
    /// </summary>
    [Fact]
    public void Characterization_L31_server_load_timeout_kick_is_not_noticed_by_the_fighting_client_until_a_give_up_times_out()
    {
        var clock = new FakeManualScheduler();
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.Scheduler = clock);
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { GiveUpTimeoutMs = 800 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;                           // 不打怪,停在战斗里
        Assert.Equal(StateBattleField, rig.ServerState);

        clock.Advance(TimeSpan.FromSeconds(121));        // 装载超时(缺省 120 秒)到点:服务端踢回城
        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.Server.StrictEventCount("load_timeout_kick_start_room"));

        rig.PumpFor(1500);                               // 回城串早已到达,宿主仍不动
        Assert.True(rig.InDungeon, rig.Diagnostics());   // 已知缺口(L-31):修复任务要翻成"宿主已回城"
        Assert.Equal(StateTown, rig.ServerState);

        int giveUpsBefore = rig.Flow.GiveUps;
        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);                   // 第 2 行 = 放弃回城
        rig.PumpUntil(() => rig.InTown && rig.Flow.GiveUps == giveUpsBefore + 1, "放弃回城超时后本地回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up_ignored"));
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=dungeon event=leave reason=Timeout "));
    }

    /// <summary>
    /// L-32:L-04 之类的路径把服务端留在 5 之后,玩家在选图界面再点一次进图 → 1/15 被服务端按状态门静默忽略(不回、不断线),
    /// 宿主只能等超时:这就是"脏状态连锁"。(后果行,不是独立的离开路径;修复了前面的缺口,这一行也就不会再出现。)
    /// 已知缺口,修复任务要把期望翻成"第二次 1/15 被受理(服务端 3 → 5)"。
    /// </summary>
    [Fact]
    public void Characterization_L32_entering_again_after_an_unreleased_leave_is_ignored_by_the_server_and_times_out()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(16));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { DungeonInfoTimeoutMs = 500, LoadingNoticeTimeoutMs = 500 });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "1/16 无回应超时后回到选图界面(服务端留在 5)");
        rig.DriveGame = false;
        Assert.Equal(StateBattleField, rig.ServerState);

        scenario.SilentCommands.Remove(16);              // 服务端恢复正常;玩家再点一次进图
        rig.Flow.Select.Confirm();
        rig.PumpUntil(() => rig.CommandCount(15) >= 2 && rig.Server.StrictEventCount("start_game_ignored") >= 1, "第二次 1/15 到达并被状态门忽略");
        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "第二次 1/15 无回应超时后回到选图界面");

        Assert.Equal(StateBattleField, rig.ServerState);   // 已知缺口,修复任务要翻成"第二次进图成功"
        Assert.Equal(2, rig.CommandCount(15));
        Assert.Equal(1, rig.CommandCount(16));             // 第二次根本没走到 1/16
        Assert.Equal(1, rig.Server.StrictEventCount("start_game_ignored"));
        Assert.Equal(0, rig.CommandCount(45));
    }
}
