using System.Diagnostics;
using System.Reflection;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-1 统一离开副本过程里"战斗跑器自己先收场"的几条窄路径。放弃请求是排给战斗跑器的,跑器下一圈循环的第一步才发出 1/45,
/// 正常情况下请求总会被发出去;下面这些路径要等跑器在请求被发出去之前就收场了才会走到——公开面造不出这个先后,所以用例自己造:
/// 把战斗跑器钉在一条击杀命令的发送里(<see cref="KillStall"/>:假服务端在收到击杀命令时卡住发送线程)。此刻跑器本圈的放弃检查已经过了、
/// 终局判断还没到;卡着的时候再触发离开,请求就排在了"检查之后、终局判断之前",跑器放开后在下一圈检查之前就收了场,请求从没被发出去。
/// 反射只碰两处私有成员,都有先例(<c>OnlineDungeonFlowGapR4WhiteBoxTests</c>):战斗跑器手里的 <c>_options</c>
/// (战斗循环每圈读的就是这一个对象,把它的整局超时改成 1 毫秒,下一次收场判断就是 Timeout,不靠真实时钟走到);
/// 控制器的 <c>_combatTask</c>(只用来等"战斗任务已经收场",不改它)。
/// 所有等待都是等某个状态成立(自旋到条件满足,上限 10 秒),不靠固定睡眠排顺序。
/// </summary>
public sealed class OnlineDungeonFlowLeaveRaceTests
{
    private static OnlineDungeonCombatOptions FightOptions(int giveUpTimeoutMs = 5000, bool stopOnServerReturn = false)
    {
        return new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            GiveUpTimeout = TimeSpan.FromMilliseconds(giveUpTimeoutMs),
            SettlementTimeout = TimeSpan.FromSeconds(30),
            StopOnServerReturn = stopOnServerReturn,
        };
    }

    private static int GiveUpCommands(Rig rig)
    {
        return rig.Port.Commands.Count(c => c.Class == PacketClass.Cmd && c.PacketId == SessionLifecyclePayloads.GiveUpGamePacketId);
    }

    /// <summary>战斗跑器手里的选项对象(与战斗循环读的是同一个);把整局超时改成 <paramref name="value"/>,循环下一次收场判断就按它算。</summary>
    private static void SetFightOverallTimeout(OnlineDungeonCombatRunner runner, TimeSpan value)
    {
        FieldInfo field = typeof(OnlineDungeonCombatRunner).GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(OnlineDungeonCombatRunner).FullName, "_options");
        ((OnlineDungeonCombatOptions)field.GetValue(runner)).OverallTimeout = value;
    }

    /// <summary>等控制器手里的战斗任务收场(不轮询控制器,所以控制器此刻还不知道它收了场)。</summary>
    private static void WaitForTheFightTaskToEnd(Rig rig)
    {
        FieldInfo field = typeof(OnlineDungeonFlowController).GetField("_combatTask", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(OnlineDungeonFlowController).FullName, "_combatTask");
        var task = (Task)field.GetValue(rig.Ctrl);
        Assert.NotNull(task);
        Assert.True(task.Wait(TimeSpan.FromSeconds(10)), "战斗任务没有收场");
    }

    /// <summary>
    /// 假服务端在收到击杀命令(类 1、包号 42)时卡住发送线程:<see cref="WaitUntilStalled"/> 等到战斗跑器真的卡在里面,
    /// <see cref="Release"/> 放它走(<c>fail</c> 为真时让这次发送抛异常,战斗跑器以 Faulted 收场)。其余命令一概不碰。
    /// 接在 <c>ServeRoomDungeon</c> 的 <c>onCommand</c> 探针上:探针在发送线程上同步运行,发送线程就是战斗跑器的循环线程。
    /// </summary>
    private sealed class KillStall
    {
        private readonly ManualResetEventSlim _entered = new ManualResetEventSlim(false);
        private readonly ManualResetEventSlim _go = new ManualResetEventSlim(false);
        private volatile bool _fail;

        public void OnCommand(PacketClass packetClass, int packetId)
        {
            if (packetClass != PacketClass.Cmd || packetId != OnlineDungeonCombat.KillPacketId)
            {
                return;
            }
            _entered.Set();
            _go.Wait(TimeSpan.FromSeconds(10));
            if (_fail)
            {
                throw new InvalidOperationException("injected send fault");
            }
        }

        public bool WaitUntilStalled() => _entered.Wait(TimeSpan.FromSeconds(10));

        /// <summary>只有第一次放行生效(之后再调不改变已经定下的放行方式),所以测试可以在 finally 里无条件再放一次,保证失败时不留卡着的线程。</summary>
        public void Release(bool fail = false)
        {
            if (_go.IsSet)
            {
                return;
            }
            _fail = fail;
            _go.Set();
        }
    }

    // ---------- 战斗跑器已经自己收场,控制器还没轮询到,玩家点了放弃 ----------

    [Fact]
    public void A_give_up_after_the_fight_ended_on_its_own_starts_the_leave_only_run_at_once_and_the_hosts_fight_limit_does_not_cut_it_short()
    {
        // 保护:战斗任务已经收场(这里是跑器自己的整局超时)而控制器还没轮询到,玩家点放弃:
        //  1) 不往已经收场的跑器身上放放弃请求(放了也无人处理),而是当场起一个只离开的跑器——1/45 在 RequestGiveUpDungeon 返回之后、
        //     不需要任何一次轮询就发出去(下面自旋等它,不轮询控制器);
        //  2) 只离开的跑器不继承宿主的整局超时(那是整场战斗的上限):假服务端"想了 400 毫秒"才回回城串
        //     (发送本身卡 400 毫秒,回城串在发送返回之后才进收件箱),宿主的整局超时配成 100 毫秒,仍要等到回城串、确认落点。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions();
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        ServeRoomDungeon(rig, onGiveUp: _ =>
        {
            Thread.Sleep(400);
            return ReturnStringFrames();
        });
        EnterDungeon(rig);

        SetFightOverallTimeout(rig.LastContext.CombatRunner, TimeSpan.FromMilliseconds(1));
        WaitForTheFightTaskToEnd(rig);
        rig.Options.CombatOptions.OverallTimeout = TimeSpan.FromMilliseconds(100);   // 之后新起的只离开跑器从宿主选项克隆,看它会不会被这个上限截断

        rig.Ctrl.RequestGiveUpDungeon();
        Assert.True(SpinWait.SpinUntil(() => GiveUpCommands(rig) == 1, TimeSpan.FromSeconds(10)), "放弃之后没有当场发出 1/45");
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, GiveUpCommands(rig));
        Assert.Contains(P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
        Assert.Equal(0, unconfirmed);
        Assert.Equal(0, rig.Disconnects);
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
    }

    // ---------- 放弃请求排给了战斗跑器,跑器却在发出 1/45 之前就收了场(兜底补发) ----------

    [Fact]
    public void A_player_give_up_the_fight_never_got_to_send_is_resent_once_with_the_players_window_and_an_unanswered_one_is_not_confirmed()
    {
        // 保护:玩家放弃的请求已经排给战斗跑器,跑器却在发出 1/45 之前出了意外(这里是一次发送抛错 → Faulted),控制器兜底补发:
        //  1) 补发恰好一次 1/45——战斗跑器那份结果既不算"已确认回城",也不算断线;
        //  2) 补发的只离开跑器等回城串的窗口是离开计划里的窗口(玩家放弃配的 200 毫秒),不是 5 秒的短窗口缺省:服务端对 1/45 一声不吭,
        //     窗口到点就未确认收场(通知宿主"离开未确认"、"离开"行记 confirmed=false),整个过程远不到 5 秒。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(giveUpTimeoutMs: 200);
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        var stall = new KillStall();
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp, onCommand: stall.OnCommand);
        EnterDungeon(rig);
        try
        {
            Assert.True(rig.LastContext.CombatRunner.PostKill(0, 0));
            Assert.True(stall.WaitUntilStalled(), "战斗跑器没有卡在击杀命令的发送里");
            rig.Ctrl.RequestGiveUpDungeon();
            Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

            var watch = Stopwatch.StartNew();
            stall.Release(fail: true);
            rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);
            watch.Stop();

            Assert.Equal(1, GiveUpCommands(rig));
            Assert.Equal(1, unconfirmed);
            Assert.Contains(P + "event=leave reason=Timeout reported=0 dropped=0 rooms=1 confirmed=false belief=in", rig.Logs());   // 原因取只离开跑器的结局(窗口到点 = Timeout)
            Assert.Equal(0, rig.Disconnects);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), "补发的窗口用了 " + watch.ElapsedMilliseconds + " 毫秒,不是玩家放弃的 200 毫秒");
        }
        finally
        {
            stall.Release();
        }
    }

    [Fact]
    public void A_net_log_line_that_reenters_the_poll_while_the_fallback_run_is_starting_cannot_make_the_controller_start_a_second_fallback_run()
    {
        // 保护:兜底补发的"已补发过"标志拦的是同一次放弃里的第二次补发。只离开跑器是在控制器线程上同步起手的:
        // 它第一条日志(Begin)在 RunLeaveOnlyAsync 返回之前、从控制器线程上就写出去了,此刻控制器还没拿到 _leaveTask——
        // 宿主的网络日志回调若恰好在这一行里重入轮询(阶段仍是"放弃中"、战斗任务仍是已收场且没发过 1/45),
        // 内层轮询看到的状态与外层刚才看到的一模一样,只有"已补发过"的标志能挡住它再起第二个只离开跑器。
        // 标志在位:内层不再补发,只造了进图的跑器与这一个只离开的跑器(共两次);标志不在位:内层再造一个(第三次造跑器)。
        // 重入只在放弃之后、在控制器线程上写出的第一行网络日志里触发一次(战斗跑器与进图任务的日志在别的线程上,不理)。
        int controllerThread = Environment.CurrentManagedThreadId;
        int armed = 0;
        int reentries = 0;
        int unconfirmed = 0;
        Rig rig = null;
        rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(giveUpTimeoutMs: 200);
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
            o.NetLog = _ =>
            {
                if (Volatile.Read(ref armed) == 1
                    && Environment.CurrentManagedThreadId == controllerThread
                    && Interlocked.Exchange(ref reentries, 1) == 0)
                {
                    rig.Ctrl.Poll(rig.NowMs);
                }
            };
        });
        using var owned = rig;
        var stall = new KillStall();
        ServeRoomDungeon(rig, onGiveUp: SilentGiveUp, onCommand: stall.OnCommand);
        EnterDungeon(rig);
        try
        {
            Assert.True(rig.LastContext.CombatRunner.PostKill(0, 0));
            Assert.True(stall.WaitUntilStalled(), "战斗跑器没有卡在击杀命令的发送里");
            rig.Ctrl.RequestGiveUpDungeon();
            Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

            Volatile.Write(ref armed, 1);
            stall.Release(fail: true);
            rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

            Assert.Equal(1, Volatile.Read(ref reentries));
            Assert.Equal(2, rig.Port.CreateRunnerCalls);   // 进图的跑器 + 唯一一个只离开跑器
            Assert.True(GiveUpCommands(rig) <= 1, "1/45 发了 " + GiveUpCommands(rig) + " 条");
            Assert.Equal(1, unconfirmed);
            Assert.Equal(0, rig.Disconnects);
        }
        finally
        {
            stall.Release();
        }
    }

    [Fact]
    public void An_auto_abort_whose_fight_ended_on_its_own_before_sending_is_resent_once_and_still_lands_as_an_abort_and_not_as_the_fights_timeout()
    {
        // 保护:房间中止触发的离开(来源 AutoAbort),放弃请求排给战斗跑器后,跑器在发出 1/45 之前先因整局超时收了场(结局 Timeout):
        //  1) 兜底补发恰好一次 1/45(场景台的假服务端照常回回城串,确认落点);
        //  2) 战斗跑器那份 Timeout 结果不是这一局的结局——只有玩家放弃才沿用"战斗跑器自己的结局就是这一局的结局"的旧口径;
        //     中止收场的提示仍是"中止"(Aborted),不是战斗的"超时"(Timeout)。离开行与失败行的原因也仍是房间中止的原因 MoveTimeout。
        using var rig = new Rig();
        var stall = new KillStall();
        ServeRoomDungeon(rig, onCommand: stall.OnCommand);
        EnterDungeon(rig);
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(rig.Flow.Run);
        try
        {
            Assert.True(rig.LastContext.CombatRunner.PostKill(0, 0));
            Assert.True(stall.WaitUntilStalled(), "战斗跑器没有卡在击杀命令的发送里");
            run.Abort(HostedAbort.MoveTimeout);
            rig.Poll();
            Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

            SetFightOverallTimeout(rig.LastContext.CombatRunner, TimeSpan.FromMilliseconds(1));
            stall.Release();
            rig.PumpUntilIdle();

            Assert.Equal(1, GiveUpCommands(rig));
            Assert.Contains(P + "event=leave reason=MoveTimeout reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
            Assert.Contains(P + "event=fail reason=MoveTimeout step=Combat", rig.Logs());
            Assert.Equal(DungeonSelectNoticeKind.Aborted, rig.Ctrl.ActiveNotice?.Kind);
            Assert.Equal(GameStage.Town, rig.Flow.Stage);
            Assert.Equal(0, rig.Disconnects);
        }
        finally
        {
            stall.Release();
        }
    }

    [Fact]
    public void The_fallback_resend_is_available_again_in_the_next_run_after_an_earlier_run_has_used_it()
    {
        // 保护:"战斗跑器没来得及发 1/45 就收场、控制器补发一次"的额度按"一局"算,随这一局的收尾一起复位:
        // 同一个控制器上连着两局,第一局用掉了补发,第二局遇到同样的情形(玩家放弃排在战斗跑器收场之前)仍要补发一次。
        // 每局各卡一次击杀命令的发送(每局一个 KillStall:放弃请求排在卡住之后、放开时发送抛错,战斗跑器以 Faulted 收场、没发过 1/45);
        // 假服务端对补发的 1/45 照常回回城串,所以两局都是"补发 → 回城串 → 确认落点":一共两条 1/45(各局一条)、
        // 两行 confirmed=true 的离开记录、两次放弃回城。额度没复位的话,第二局不再补发,1/45 一条也没发就按"发了没等到"收场。
        var stalls = new[] { new KillStall(), new KillStall() };
        int run = 0;
        using var rig = new Rig(o => o.CombatOptions = FightOptions());
        ServeRoomDungeon(rig, onCommand: (cls, id) => stalls[Volatile.Read(ref run)].OnCommand(cls, id));
        try
        {
            for (int i = 0; i < 2; i++)
            {
                Volatile.Write(ref run, i);
                EnterDungeon(rig);
                Assert.True(rig.LastContext.CombatRunner.PostKill(0, 0));
                Assert.True(stalls[i].WaitUntilStalled(), "第 " + (i + 1) + " 局战斗跑器没有卡在击杀命令的发送里");
                rig.Ctrl.RequestGiveUpDungeon();
                Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

                stalls[i].Release(fail: true);
                rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

                Assert.Equal(i + 1, GiveUpCommands(rig));
                Assert.Equal(i + 1, rig.Logs().Count(l => l == P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1 confirmed=true belief=in"));
                Assert.Equal(i + 1, rig.Flow.GiveUps);
                Assert.Equal(GameStage.Town, rig.Flow.Stage);
            }
            Assert.Equal(0, rig.Disconnects);
        }
        finally
        {
            stalls[0].Release();
            stalls[1].Release();
        }
    }

    // ---------- 服务端先踢人,放弃请求排在了战斗跑器终局判断之前 ----------

    [Fact]
    public void A_player_give_up_queued_just_after_the_server_sent_the_player_home_counts_as_confirmed_and_sends_no_1_45()
    {
        // 保护:战斗里读到了完整回城串(服务端先把玩家踢回城镇,战斗跑器随后以 ServerReturned 收场),而玩家的放弃请求恰好排在跑器终局判断之前
        // (跑器卡在一条击杀命令的发送里,此时回城串已经读完、放弃检查已经过了):请求从没被发出去。控制器把 ServerReturned 当作确认——
        // 服务端已经放了人,不补发 1/45(补发了服务端也不会回,白等一个窗口再报"离开未确认"),直接按放弃落点,"离开"行原因 ServerReturned、confirmed=true。
        // 排顺序的办法(战斗跑器一圈只读一帧,回城串是两帧):先放第一帧(0/23)让跑器自己读走;再装上收帧闸门,
        // 等跑器停在闸门上(它这一圈的发送与终局判断都已经过了、第二帧还没读);此时把击杀排进队列、放第二帧(0/24)、放行——
        // 跑器读完回城串(判定"服务端先踢人"),下一圈的第二步发出击杀并卡住,放弃请求只能排在卡住之后。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.CombatOptions = FightOptions(stopOnServerReturn: true);
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        var stall = new KillStall();
        ServeRoomDungeon(rig, onCommand: stall.OnCommand);
        EnterDungeon(rig);
        OnlineDungeonCombatRunner runner = rig.LastContext.CombatRunner;
        ScriptedNetSession net = rig.Port.CurrentNet;
        CombatKit.ServerFrame[] returnString = ReturnStringFrames();
        try
        {
            int passthroughBefore = runner.Machine.PassthroughCount;
            net.Enqueue(returnString[0]);
            Assert.True(SpinWait.SpinUntil(() => runner.Machine.PassthroughCount > passthroughBefore, TimeSpan.FromSeconds(10)), "战斗跑器没有读走回城串的第一帧");

            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            net.ReceiveGate = gate;
            Assert.True(net.WaitForReceiveGate(10000), "战斗跑器没有停在收帧闸门上");
            Assert.True(runner.PostKill(0, 0));
            net.Enqueue(returnString[1]);
            gate.SetResult(true);

            Assert.True(stall.WaitUntilStalled(), "战斗跑器没有卡在击杀命令的发送里");
            rig.Ctrl.RequestGiveUpDungeon();
            Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);

            stall.Release();
            rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

            Assert.Equal(0, GiveUpCommands(rig));
            Assert.Contains(P + "event=leave reason=ServerReturned reported=0 dropped=0 rooms=1 confirmed=true belief=in", rig.Logs());
            Assert.Equal(0, unconfirmed);
            Assert.Equal(0, rig.Disconnects);
            Assert.Equal(1, rig.Flow.GiveUps);
        }
        finally
        {
            stall.Release();
        }
    }

    // ---------- 退出前的取消并有限等待:只离开的跑器也要等到 ----------

    [Fact]
    public void Preparing_to_quit_waits_for_a_leave_only_run_that_is_stuck_where_the_cancellation_does_not_reach()
    {
        // 保护:退出前"取消并有限等待"要把只离开的跑器与进图任务、战斗任务、放权任务一并等到(上限 QuitWaitTimeoutMs),
        // 不能取消完就回来、把它丢在身后。造法:1/16 被拒(信念 In,此时没有战斗跑器)→ 控制器直接起只离开的跑器;
        // 短窗口配得很长,它只会因为取消才收尾;再把它的收帧停在不看取消令牌的闸门上
        // (取消令牌被取消时,等信号量的收帧会就地完成,不装闸门就看不出"等没等")。
        // 退出开始等待之后,另一个线程过 500 毫秒才放行闸门;退出返回时只离开的任务必须已经收尾——
        // 没等它的话,退出取消完就回来,任务还停在闸门上。反射只读控制器的 _leaveTask(与上面读 _combatTask 同一个先例),不改它。
        using var rig = new Rig(o =>
        {
            o.QuitWaitTimeoutMs = 10000;
            o.LeaveShortWindow = TimeSpan.FromSeconds(30);
        });
        rig.Port.SetResponder((cls, id, _) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                return LoadingFrames();
            }
            return cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId
                ? new[] { new CombatKit.ServerFrame(CombatKit.Cmd, (ushort)OnlineDungeonEntry.SelectDungeonPacketId, new byte[] { 0, 14 }) }
                : Array.Empty<CombatKit.ServerFrame>();   // 1/45 一声不吭
        });
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpControllerUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.GivingUp && rig.Port.CreateRunnerCalls == 2);

        FieldInfo field = typeof(OnlineDungeonFlowController).GetField("_leaveTask", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(OnlineDungeonFlowController).FullName, "_leaveTask");
        var leaveTask = (Task)field.GetValue(rig.Ctrl);
        Assert.NotNull(leaveTask);
        ScriptedNetSession net = rig.Port.CurrentNet;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            net.ReceiveGate = gate;
            Assert.True(net.WaitForReceiveGate(10000), "只离开的跑器没有停在收帧闸门上");
            Assert.False(leaveTask.IsCompleted);
            using var releaser = new System.Threading.Timer(_ => gate.TrySetResult(true), null, 500, Timeout.Infinite);

            rig.Ctrl.PrepareForQuit();

            Assert.True(leaveTask.IsCompleted, "退出没有等只离开的任务收尾就返回了");
        }
        finally
        {
            gate.TrySetResult(true);
        }
    }
}
