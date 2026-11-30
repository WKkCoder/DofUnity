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
}
