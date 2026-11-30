using System;
using System.Linq;
using Dnf.NetFake;
using Dnf.Play;
using Xunit;

namespace Dnf.Client.Tests;

/// <summary>
/// 离开副本的各条路径(自我中止路径审计表 L-xx,见交付报告)在严格假服上的端到端测试(真回环 TCP、真外壳、真控制器):
/// 每个测试走一条路径,断言路径走完之后服务端的用户状态与宿主的落点。
/// <para>
/// 服务端用户状态编号:3 = 城镇,5 = 战斗场(进副本之后);连接被销毁的路径(断线)真服走断线清理,
/// 假服只留"最后一个状态 + 连接已关闭"。
/// </para>
/// <para>
/// <b>S-1(统一离开过程)之后</b>:本端决定离开的路径(进图失败、起始房造不出、换房被拒或没回应、房间装载握手超时、战斗跑器收场、
/// 结算 1/75 无回应或被拒、退出游戏)都走同一条"发 1/45 → 有限等待回城串 → 落点"链:确认到回城串才落点,服务端 5 → 3,
/// 再点一次进图成功(3 → 5);发了 1/45 却等不到回城串(信念"在副本")不再本地假装已回城,关连接回登录页(L-09、L-26)。
/// 这些路径在 S-1 之前把服务端留在 5,方法名以 <c>Characterization_</c> 开头、断言的是当时的缺口状态;本类里已不再有这类测试。
/// 与真服一致的路径(菜单放弃回城、结算选返回/再来/选图)、断线类(真服走断线清理)与城镇里的退出(L-28、L-29)是原样的绿色测试。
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

    /// <summary>
    /// 找副本离开日志行(<c>DNF_ONLINE stage=dungeon event=leave reason=&lt;reason&gt; …</c>),断言它以
    /// <c> confirmed=… belief=…</c> 两个字段收尾(S-1 加的字段;前面的 reported/dropped/rooms 数值不固定,不断言)。
    /// </summary>
    private static void AssertLeaveLine(LeavePathRig rig, string reason, string confirmed, string belief)
    {
        AssertLeaveLineOneOf(rig, new[] { reason }, confirmed, belief);
    }

    /// <summary>同 <see cref="AssertLeaveLine"/>,收场原因允许几种(L-19:先看到战斗跑器 Timeout 还是房间 LoadTimeout 取决于时序)。</summary>
    private static void AssertLeaveLineOneOf(LeavePathRig rig, string[] reasons, string confirmed, string belief)
    {
        string line = null;
        foreach (string reason in reasons)
        {
            line = rig.LogLineWithPrefix("DNF_ONLINE stage=dungeon event=leave reason=" + reason + " ");
            if (line != null)
            {
                break;
            }
        }
        Assert.True(line != null, "没有离开日志行(reason 之一:" + string.Join("/", reasons) + ")\n" + rig.Diagnostics());
        Assert.EndsWith(" confirmed=" + confirmed + " belief=" + belief, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// 再点一次进图:S-1 之前的缺口让服务端留在 5,第二次 1/15 会被状态门静默忽略;现在服务端已回到 3,必须被受理。
    /// 断言 1/15 一共 <paramref name="expectedStartGames"/> 次、没有一次被忽略,宿主进了战斗阶段、服务端 3 → 5。
    /// 调用前要先把"让进图失败的旋钮"撤掉。
    /// </summary>
    private static void AssertCanEnterAgain(LeavePathRig rig, int expectedStartGames)
    {
        rig.DriveGame = false;
        if (rig.Flow.Stage == GameStage.Town)
        {
            rig.Flow.EnterSelect("gate");
        }
        rig.Flow.Select.Confirm();
        rig.PumpUntil(() => rig.InDungeon, "再点一次进图成功并进入战斗阶段");

        Assert.Equal(StateBattleField, rig.ServerState);   // 3 → 5
        Assert.Equal(expectedStartGames, rig.CommandCount(15));
        Assert.Equal(0, rig.Server.StrictEventCount("start_game_ignored"));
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
    /// L-02:1/15 已被受理(服务端 3 → 5)、1/16 被拒 → 控制器发一次 1/45(信念 In:0/27 已到),等到回城串才回选图;
    /// 服务端 5 → 3,连接还在,再点一次进图成功。(S-1 之前不发 1/45,服务端留在 5。)
    /// </summary>
    [Fact]
    public void L02_entry_rejected_at_1_16_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.RejectedCommands[16] = 3);
        using var rig = new LeavePathRig(scenario, SingleRoom());

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Rejected, "1/16 被拒后回到选图界面并提示被拒");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.ServerConnectionClosed);
        Assert.Equal(1, rig.CommandCount(15));
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("fault_rejected"));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "Rejected", "true", "in");

        // 选择屏本局内会把被 1/16 拒绝过的副本灰显(既有行为,与服务端状态无关);要再点一次进图,先撤掉拒绝旋钮、清掉灰显标记
        Assert.True(rig.Flow.Select.IsSelectedDisabled);
        scenario.RejectedCommands.Remove(16);
        rig.PermissionTable.ClearServerRejections();
        AssertCanEnterAgain(rig, 2);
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
    /// L-04:1/15 已受理(3 → 5)、1/16 没有回应(超时)→ 控制器发一次 1/45(信念 In),回城串到了才回选图;服务端 5 → 3,再点一次进图成功。
    /// 与 L-03 的区别:L-03 没等到 0/27,服务端有没有受理不知道(信念 Maybe),1/45 在城镇状态被服务端忽略、超时当作"服务端本来就不在副本",
    /// 服务端状态本来就是 3;L-04 已经收到 0/27(信念 In),1/45 真的把服务端从 5 拉回 3。
    /// </summary>
    [Fact]
    public void L04_entry_without_any_reply_to_1_16_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(16));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { DungeonInfoTimeoutMs = 500 });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "1/16 无回应超时后回到选图界面");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(15));
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "Timeout", "true", "in");

        scenario.SilentCommands.Remove(16);
        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-05:进图成功,但宿主造不出起始房(房间工厂返回 null)→ 控制器发一次 1/45(信念 In),回城串到了才回选图;
    /// 服务端 5 → 3、起始房的装载计时被撤掉(从没发过 1/40),再点一次进图成功。
    /// </summary>
    [Fact]
    public void L05_start_room_factory_returns_nothing_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        var options = new LeavePathRigOptions { Build = LeaveRoomBuild.SingleFactoryReturnsNull };
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), options);

        WaitSelectNotice(rig, DungeonSelectNoticeKind.RoomFailed, "起始房造不出来后回到选图界面并提示房间失败");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(16));
        Assert.Equal(0, rig.CommandCount(40));             // 起始房没造出来,"装载完成"从没发过
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_armed_start_room"));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_dropped_start_room"));   // 离开时服务端撤掉了起始房的装载计时
        AssertLeaveLine(rig, "RoomBuildFailed", "true", "in");

        options.Build = LeaveRoomBuild.Normal;
        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-06:进图成功,但起始房里一只怪都刷不出来(NothingSpawned)→ 控制器发一次 1/45(信念 In),回城串到了才回选图;
    /// 服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L06_start_room_without_any_monster_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        var options = new LeavePathRigOptions { Build = LeaveRoomBuild.SingleNothingSpawned };
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), options);

        WaitSelectNotice(rig, DungeonSelectNoticeKind.RoomFailed, "起始房刷不出怪后回到选图界面并提示房间失败");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(40));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("load_timer_dropped_start_room"));
        AssertLeaveLine(rig, "RoomBuildFailed", "true", "in");

        options.Build = LeaveRoomBuild.Normal;
        AssertCanEnterAgain(rig, 2);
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
    /// L-09:放弃回城的 1/45 没有得到回城串(等 1/45 超时;信念 In)→ 不再在本地假装已回城:关连接、回登录页、提示"离开未确认",
    /// 放弃回城不记为完成(S-1 之前:超时后照样本地回城,服务端留在 5)。服务端靠连接断开走清理(假服只留最后状态)。
    /// </summary>
    [Fact]
    public void L09_give_up_without_return_signal_ends_unconfirmed_closes_the_connection_and_shows_the_login_page()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(45));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { GiveUpTimeoutMs = 800 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        int giveUpsBefore = rig.Flow.GiveUps;
        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);                  // 第 2 行 = 放弃回城
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "等不到回城串,放弃上限到点后关连接回登录页");

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Shell.Flow.Notice.Kind);
        Assert.False(rig.InTown);                          // 没有本地回城落点
        Assert.Equal(giveUpsBefore, rig.Flow.GiveUps);     // 放弃回城没有被记成"已完成"
        Assert.Equal(StateBattleField, rig.ServerState);   // 连接已销毁;真服靠断线清理,假服只留最后状态
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("fault_silenced"));
        AssertLeaveLine(rig, "Timeout", "false", "in");
    }

    /// <summary>
    /// L-11:整段战斗上限到点(战斗阶段里没等到通关通知,探针叫 NoClearNotice)→ 控制器发一次 1/45(信念 In),回城串到了才放弃整局回城;
    /// 服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L11_overall_timeout_in_the_fight_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), new LeavePathRigOptions { OverallTimeoutMs = 1200 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;                           // 不打怪,让整段战斗上限先到
        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "整段上限到点后放弃整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "Timeout", "true", "in");

        AssertCanEnterAgain(rig, 2);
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
    /// L-13:换房请求一直被服务端拒绝(19/20/…)直到额度用完(每间房 3 次)→ 宿主中止整局(MoveRefused):控制器发一次 1/45(信念 In),
    /// 回城串到了才回城;服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L13_move_refused_until_the_budget_is_gone_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.RejectedCommands[48] = 20;
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房被拒到额度后中止整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(3, rig.CommandCount(48));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "MoveRefused", "true", "in");

        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-14:换房请求发出去一直没有结果(MoveTimeout:1/48 没有回应、新房间通知也不来)→ 宿主中止整局:控制器发一次 1/45(信念 In),
    /// 回城串到了才回城;服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L14_move_without_any_answer_times_out_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(48);
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, MoveWaitLimitMs = 1500 });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房等不到结果后中止整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "MoveTimeout", "true", "in");

        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-17:换房成功,但宿主造不出第二间房(房间工厂返回 null,RoomBuild)→ 宿主中止整局:控制器发一次 1/45(信念 In;服务端已换到第二间),
    /// 回城串到了才回城;服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L17_second_room_factory_returns_nothing_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s));
        var options = new LeavePathRigOptions { MultiRoom = true, Build = LeaveRoomBuild.SecondRoomFactoryReturnsNull };
        using var rig = new LeavePathRig(scenario, options);

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "第二间房造不出来后中止整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "RoomBuild", "true", "in");

        options.Build = LeaveRoomBuild.Normal;
        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-18:换房成功,但第二间房里本地怪比服务端怪表少(RoomMismatch)→ 宿主中止整局:控制器发一次 1/45(信念 In),
    /// 回城串到了才回城;服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L18_second_room_with_fewer_local_monsters_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => LeavePathRig.UseTwoRooms(s, secondMonsters: new[] { 9200, 9201 }));
        var options = new LeavePathRigOptions { MultiRoom = true, Build = LeaveRoomBuild.SecondRoomFewerMonsters };
        using var rig = new LeavePathRig(scenario, options);

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "第二间房对不上怪表后中止整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(48));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "RoomMismatch", "true", "in");

        options.Build = LeaveRoomBuild.Normal;
        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-19:换房成功后发了 1/40,装载完成通知(0/30)一直不来(1/40 被静默)→ 装载握手等满上限,宿主中止整局:控制器发一次 1/45(信念 In),
    /// 回城串到了才回城;服务端 5 → 3(装载计时也被撤掉),再点一次进图成功。
    /// 收场的归类取决于流程控制器先看到哪一个(战斗跑器 Timeout 或房间 LoadTimeout),两种都接受。
    /// </summary>
    [Fact]
    public void L19_room_loaded_notice_never_comes_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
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

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(40));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLineOneOf(rig, new[] { "LoadTimeout", "Timeout" }, "true", "in");

        scenario.SilentCommands.Remove(40);
        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-20:击杀命令 1/42 全被静默 → 服务端怪表一直没被确认清完,宿主排好的换房请求被联网层留在队里(闸门 RoomNotCleared)、一条 1/48 都没发出去;
    /// 换房等待上限到点,宿主中止整局(RoomNotCleared):控制器发一次 1/45(信念 In),回城串到了才回城;服务端 5 → 3,再点一次进图成功。
    /// </summary>
    [Fact]
    public void L20_move_held_back_because_the_room_is_never_confirmed_cleared_sends_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s =>
        {
            LeavePathRig.UseTwoRooms(s);
            s.SilentCommands.Add(42);
        });
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { MultiRoom = true, MoveWaitLimitMs = 1500 });

        rig.PumpUntil(() => rig.InTown && rig.Flow.Failures >= 1, "换房等不到清房确认,等待上限到点后中止整局并回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(48));             // 换房请求一直被联网层拦在本地,没发出去
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        AssertLeaveLine(rig, "RoomNotCleared", "true", "in");

        scenario.SilentCommands.Remove(42);
        AssertCanEnterAgain(rig, 2);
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
    /// L-24:结算菜单选"返回城镇",1/75 一直没有回应(EPLP 回复超时)→ 统一离开回退(信念 In):发一次 1/45、等回城串,
    /// 回城串到了才回城;服务端 5 → 3,再点一次进图成功。(S-1 之前:不发 1/45、不等回城串,直接本地回城,服务端留在 5。)
    /// </summary>
    [Fact]
    public void L24_settlement_1_75_without_reply_falls_back_to_1_45_and_server_goes_back_to_town_and_entry_works_again()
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
        rig.PumpUntil(() => rig.InTown, "1/75 无回应超时、回退发 1/45 并等到回城串后回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.ServerConnectionClosed);
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogContains("DNF_ONLINE stage=settle event=leave reason=eplp_timeout confirmed=true belief=in"), rig.Diagnostics());
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=confirmed "), rig.Diagnostics());

        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-25:结算菜单选"返回城镇",1/75 被服务端拒绝(严格假服的 <c>--eplp-reject-code</c> 旋钮:3 字节失败回复 [0, 错误码, 命令],用户状态不变)→
    /// 统一离开回退(信念 In):发一次 1/45、等回城串,回城串到了才回城;服务端 5 → 3(是 1/45 拉回的,不是 1/75),再点一次进图成功。
    /// (S-1 之前:拒绝后直接本地回城,服务端留在 5。)
    /// </summary>
    [Fact]
    public void L25_settlement_1_75_rejected_falls_back_to_1_45_and_server_goes_back_to_town_and_entry_works_again()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.EplpRejectCode = 8);
        using var rig = new LeavePathRig(scenario, SingleRoom()) { HoldSettlementMenu = true };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.ReturnToTown),
            "结算菜单可选返回城镇");
        rig.DriveGame = false;
        Assert.True(rig.SettlementController.Choose(SettlementChoice.ReturnToTown));
        rig.PumpUntil(() => rig.InTown, "1/75 被拒后回退发 1/45,等到回城串后回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.ServerConnectionClosed);
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("eplp_rejected"));
        Assert.Equal(0, rig.Server.StrictEventCount("settle_return"));   // 1/75 没被受理:服务端是被 1/45 拉回城镇的
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogContains("DNF_ONLINE stage=settle event=leave reason=eplp_rejected confirmed=true belief=in"), rig.Diagnostics());
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=settle event=town reason=confirmed "), rig.Diagnostics());

        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-26:结算菜单选"返回城镇",1/75 被受理(成功应答已到、服务端已回到城镇),但回城串被扣住(严格假服的 <c>--withhold-return-string</c> 旋钮)→
    /// 回城串等待上限到点:宿主无法确认,不在本地假装已回城,关连接、回登录页、提示"离开未确认";1/75 本身就是离开命令,不再追发 1/45。
    /// (S-1 之前:超时后照样本地回城。)
    /// </summary>
    [Fact]
    public void L26_settlement_return_string_withheld_ends_unconfirmed_and_closes_the_connection()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.WithholdReturnString = true);
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { TownReturnWaitTimeoutMs = 600 })
        {
            HoldSettlementMenu = true,
        };

        rig.PumpUntil(
            () => rig.SettlementController != null && rig.SettlementController.IsChoiceEnabled(SettlementChoice.ReturnToTown),
            "结算菜单可选返回城镇");
        rig.DriveGame = false;
        Assert.True(rig.SettlementController.Choose(SettlementChoice.ReturnToTown));
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "回城串等不到,超时后关连接回登录页");

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Shell.Flow.Notice.Kind);
        Assert.False(rig.InTown);                          // 没有本地回城落点
        Assert.Equal(StateTown, rig.ServerState);          // 服务端其实已回到城镇(1/75 被受理),只是回城串被扣住,宿主无从得知
        Assert.Equal(1, rig.CommandCount(75));
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("settle_return"));
        Assert.Equal(1, rig.Server.StrictEventCount("return_withheld"));
        Assert.True(rig.LogContains("DNF_ONLINE stage=settle event=leave reason=return_wait_timeout confirmed=false belief=in"), rig.Diagnostics());
    }

    /// <summary>
    /// L-26 的副本里一支:放弃回城的 1/45 已被服务端处理(状态回到 3),但回城串被扣住 → 放弃上限到点,宿主无法确认(信念 In),
    /// 不在本地假装已回城,关连接回登录页并提示"离开未确认"。
    /// </summary>
    [Fact]
    public void L26_give_up_return_string_withheld_ends_unconfirmed_even_though_the_server_did_go_back_to_town()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.Strict.WithholdReturnString = true);
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { GiveUpTimeoutMs = 800 });

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);                  // 第 2 行 = 放弃回城
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "回城串等不到,放弃上限到点后关连接回登录页");

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(OnlineNoticeKind.LeaveUnconfirmed, rig.Shell.Flow.Notice.Kind);
        Assert.False(rig.InTown);
        Assert.Equal(StateTown, rig.ServerState);          // 服务端已处理 1/45,只是没推回城串
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.Equal(1, rig.Server.StrictEventCount("return_withheld"));
        AssertLeaveLine(rig, "Timeout", "false", "in");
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
    /// L-30:在副本里选"退出游戏":宿主先让退出协调器(T-I2)放弃回城——发一次 1/45、等到回城串、控制器回到空闲——再关连接;
    /// 服务端 5 → 3,连接随后关闭。(S-1 之前:直接关连接,服务端留在 5。)
    /// 这里经 <see cref="OnlineQuitDriver"/> 走与 <c>TownDemo.OnlineQuit</c> 同一条调用链。
    /// </summary>
    [Fact]
    public void L30_quit_from_dungeon_gives_up_first_then_closes_the_connection_with_server_in_town()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;

        rig.QuitLikeTheHost();

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(1, rig.CommandCount(45));
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogContains("DNF_ONLINE stage=quit event=begin source=menu phase=InDungeon"), rig.Diagnostics());
        Assert.True(rig.LogContains("DNF_ONLINE stage=quit event=giveup"), rig.Diagnostics());
        Assert.True(rig.LogHasPrefix("DNF_ONLINE stage=quit event=done reason=returned "), rig.Diagnostics());
        AssertLeaveLine(rig, "GaveUp", "true", "in");
    }

    /// <summary>
    /// L-30 的对照:连接已经断了(服务端关掉连接、外壳已回登录页)再选"退出游戏":放弃与回城都发不出去,退出协调器一步完成,
    /// 不发 1/45、不写 giveup 行;服务端留在断线那一刻的状态(真服走断线清理)。
    /// </summary>
    [Fact]
    public void L30_control_quit_after_the_connection_already_died_sends_no_1_45()
    {
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), SingleRoom());

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;
        rig.Server.CloseAllClients();
        rig.PumpUntil(() => rig.Shell.Flow.Stage == OnlineShellStage.Login, "断线后回到登录页");

        rig.QuitLikeTheHost();

        Assert.True(rig.WaitServerConnectionClosed());
        Assert.Equal(StateBattleField, rig.ServerState);
        Assert.Equal(0, rig.CommandCount(45));
        Assert.Equal(0, rig.Server.StrictEventCount("give_up"));
        Assert.False(rig.LogContains("DNF_ONLINE stage=quit event=giveup"), rig.Diagnostics());
    }

    /// <summary>
    /// L-31:服务端先踢人(起始房的装载超时到点:120 秒里宿主始终没发 1/40,服务端把用户送回城镇并推回城串),宿主此时还在战斗里。
    /// 宿主在战斗阶段(本端没发过 1/45)看到完整回城串,认出是服务端先把玩家送回了城镇:不发 1/45、不等任何超时,直接回城镇
    /// (日志 reason=ServerKicked confirmed=true);再点一次进图成功。(S-1 之前宿主留在副本里,要玩家再放弃、等放弃超时才与服务端重新一致。)
    /// </summary>
    [Fact]
    public void L31_server_load_timeout_kick_is_recognised_by_the_fighting_client_and_it_returns_to_town_without_1_45()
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

        rig.PumpUntil(() => rig.InTown, "宿主在战斗里认出回城串并直接回到城镇");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.False(rig.ServerConnectionClosed);
        Assert.Equal(0, rig.CommandCount(45));           // 没发 1/45,也没等放弃超时
        Assert.Equal(0, rig.Server.StrictEventCount("give_up_ignored"));
        AssertLeaveLine(rig, "ServerKicked", "true", "in");

        AssertCanEnterAgain(rig, 2);
    }

    /// <summary>
    /// L-32:L-04 之类的路径把服务端留在 5 之后,玩家在选图界面再点一次进图 → 1/15 被服务端按状态门静默忽略(不回、不断线),宿主只能等超时,
    /// 这就是"脏状态连锁"。S-1 之后失败的进图都会先把服务端拉回城镇:连续两次失败,每次 1/15 都被受理(没有一次被忽略)、一直走到 1/16;
    /// 服务端恢复正常后第三次照样进得去。
    /// </summary>
    [Fact]
    public void L32_repeated_failed_entries_never_leave_a_dirty_state_and_the_next_entry_succeeds()
    {
        FakeChannelScenario scenario = LeavePathRig.StrictScenario(s => s.SilentCommands.Add(16));
        using var rig = new LeavePathRig(scenario, new LeavePathRigOptions { DungeonInfoTimeoutMs = 500, LoadingNoticeTimeoutMs = 500 });

        WaitSelectNotice(rig, DungeonSelectNoticeKind.Timeout, "第一次 1/16 无回应超时后回到选图界面");
        rig.DriveGame = false;
        Assert.Equal(StateTown, rig.ServerState);

        rig.Flow.Select.Confirm();                       // 服务端仍不回 1/16:第二次照样失败
        rig.PumpUntil(
            () => rig.CommandCount(45) >= 2
                && rig.Flow.Stage == GameStage.DungeonSelect
                && rig.DungeonController.Phase == OnlineDungeonFlowPhase.Idle,
            "第二次进图失败、1/45 发出并回到选图界面");

        Assert.Equal(StateTown, rig.ServerState);
        Assert.Equal(2, rig.CommandCount(15));
        Assert.Equal(2, rig.CommandCount(16));           // 第二次 1/15 被受理(没被状态门忽略),一直走到了 1/16
        Assert.Equal(0, rig.Server.StrictEventCount("start_game_ignored"));
        Assert.Equal(2, rig.Server.StrictEventCount("give_up"));

        scenario.SilentCommands.Remove(16);              // 服务端恢复正常
        AssertCanEnterAgain(rig, 3);
    }
}
