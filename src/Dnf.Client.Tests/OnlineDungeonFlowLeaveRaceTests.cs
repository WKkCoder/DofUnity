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
/// 正常情况下请求总会被发出去;下面这些路径要等跑器在请求被发出去之前就收场了才会走到——公开面造不出这个先后,所以用例自己造。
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
}
