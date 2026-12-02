using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-2:驱动器每局上限的判定函数 <see cref="OnlineAutoDriver.EvaluateBound"/> 的逐状态表:
/// 真 <see cref="HostedRoomRun"/>(合成房间夹具、可有出口),手动杀怪并推进几步,看在每种房间状态下判出什么。
/// 判定的取舍都在这里钉住:击杀数 = 已上报 + 已丢弃;击杀上限比起始房优先;起始房只在第一间房、怪全没了(消失)时算清完;
/// 最后一间(没有下一间出口)的怪全死、局已经结束或被放弃时一律不抢收场。
/// </summary>
public sealed class OnlineAutoBoundVerdictTests : IDisposable
{
    private readonly HostedGatedRoomFixture _fixture = new HostedGatedRoomFixture();

    public void Dispose()
    {
        _fixture.Dispose();
    }

    private RoomCombatSession Room(int monsters, bool withExit)
    {
        return _fixture.Create(Templates(monsters), plan => Templates(monsters), withExit ? new[] { GateSide.Right } : Array.Empty<GateSide>());
    }

    /// <summary>造一局:<paramref name="monsters"/> 只怪、可选的右侧出口(有出口 = 后面还有下一间房)。</summary>
    private HostedRoomRun Run(int monsters, bool withExit, Func<int, bool> reportKill = null, Func<bool> finished = null)
    {
        var run = new HostedRoomRun(Room(monsters, withExit), reportKill ?? (_ => true), finished ?? (() => false));
        if (withExit)
        {
            run.SetExit(GateSide.Right);
        }
        return run;
    }

    private static void Step(HostedRoomRun run, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            run.Update(20, 0, 0, false, false);
        }
    }

    /// <summary>杀掉前 <paramref name="count"/> 只活怪,推一步让观察者把击杀交出去(此刻怪只是死了,还没消失)。</summary>
    private static void Kill(HostedRoomRun run, int count)
    {
        foreach (MonsterActor monster in run.Room.Monsters.Where(m => m.IsAlive).Take(count).ToArray())
        {
            HostedRoomFixture.Kill(monster);
        }
        Step(run);
    }

    /// <summary>推进到房间里的怪都消失(出口这时才算开,<see cref="HostedRoomRun.RoomCleared"/> 为真)。</summary>
    private static void WaitCleared(HostedRoomRun run)
    {
        for (int i = 0; i < 2000 && !run.RoomCleared; i++)
        {
            Step(run);
        }
        Assert.True(run.RoomCleared, "房间里的怪应当会消失");
    }

    private static DungeonBound Verdict(OnlineAutoOptions options, HostedRoomRun run)
    {
        return new OnlineAutoDriver(options).EvaluateBound(run);
    }

    // ---------- 击杀上限 ----------

    [Fact]
    public void Nothing_is_bound_before_any_kill()
    {
        HostedRoomRun run = Run(4, withExit: true);

        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(killLimit: 1, startRoomOnly: true), run));
    }

    [Fact]
    public void The_kill_limit_is_inclusive()
    {
        HostedRoomRun run = Run(5, withExit: true);
        var options = new OnlineAutoOptions(killLimit: 3);

        Kill(run, 2);
        Assert.Equal(2, run.Reported);
        Assert.Equal(DungeonBound.None, Verdict(options, run));

        Kill(run, 1);
        Assert.Equal(3, run.Reported);
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));

        Kill(run, 1);
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));
    }

    [Fact]
    public void The_count_adds_the_refused_kills_to_the_accepted_ones()
    {
        int calls = 0;
        HostedRoomRun run = Run(5, withExit: true, reportKill: _ => Interlocked.Increment(ref calls) % 2 == 0);   // 拒、收、拒、收……
        var options = new OnlineAutoOptions(killLimit: 3);

        Kill(run, 2);
        Assert.Equal((1, 1), (run.Reported, run.Dropped));
        Assert.Equal(DungeonBound.None, Verdict(options, run));

        Kill(run, 1);
        Assert.Equal((1, 2), (run.Reported, run.Dropped));          // 已上报只有 1,加上丢弃的 2 才到 3
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));
    }

    [Fact]
    public void A_kill_limit_that_is_reached_while_monsters_are_still_alive_in_the_last_room_leaves()
    {
        // 没有下一间出口、但还有活怪:通关结算还远,到了上限就走。
        HostedRoomRun run = Run(3, withExit: false);

        Kill(run, 1);

        Assert.Equal(DungeonBound.KillLimit, Verdict(new OnlineAutoOptions(killLimit: 1), run));
    }

    [Fact]
    public void The_last_room_with_every_monster_dead_is_left_to_the_clear_notice()
    {
        // 没有下一间出口、怪全死了(死亡动画还没放完,怪还没消失):通关结算随后就到,不抢在它前面离开。
        HostedRoomRun run = Run(2, withExit: false);

        Kill(run, 2);

        Assert.Equal(0, run.Room.AliveCount);
        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(killLimit: 2), run));
        WaitCleared(run);
        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(killLimit: 2, startRoomOnly: true), run));
    }

    [Fact]
    public void Every_monster_dead_in_a_room_with_a_next_room_still_counts_against_the_kill_limit()
    {
        HostedRoomRun run = Run(2, withExit: true);

        Kill(run, 2);

        Assert.Equal(DungeonBound.KillLimit, Verdict(new OnlineAutoOptions(killLimit: 2), run));
    }

    // ---------- 只清起始房 ----------

    [Fact]
    public void The_start_room_counts_as_cleared_only_when_every_monster_is_gone()
    {
        HostedRoomRun run = Run(3, withExit: true);
        var options = new OnlineAutoOptions(startRoomOnly: true);

        Kill(run, 2);
        Assert.Equal(DungeonBound.None, Verdict(options, run));     // 还剩一只活的

        Kill(run, 1);
        Assert.False(run.RoomCleared);                              // 三只都死了,但最后一只的死亡动画还没放完
        Assert.Equal(DungeonBound.None, Verdict(options, run));

        WaitCleared(run);
        Assert.Equal(1, run.RoomsEntered);
        Assert.Equal(DungeonBound.StartRoomDone, Verdict(options, run));
    }

    [Fact]
    public void A_cleared_room_after_a_room_change_is_no_longer_the_start_room()
    {
        HostedRoomRun run = Run(2, withExit: true);
        Kill(run, 2);
        WaitCleared(run);
        run.EnterRoom(Room(2, withExit: true), roomIndex: 1, mapId: 0, entry: GateSide.Left, exit: GateSide.Right);   // 换到第二间房
        Kill(run, 2);
        WaitCleared(run);

        Assert.Equal(2, run.RoomsEntered);
        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(startRoomOnly: true), run));
    }

    [Fact]
    public void Without_the_flag_a_cleared_start_room_is_not_a_bound()
    {
        HostedRoomRun run = Run(2, withExit: true);
        Kill(run, 2);
        WaitCleared(run);

        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(killLimit: 9999), run));
        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(), run));
    }

    // ---------- 两个上限并用 ----------

    [Fact]
    public void When_both_are_reached_together_the_kill_limit_wins()
    {
        HostedRoomRun run = Run(2, withExit: true);
        Kill(run, 2);
        WaitCleared(run);

        Assert.Equal(DungeonBound.KillLimit, Verdict(new OnlineAutoOptions(killLimit: 2, startRoomOnly: true), run));
    }

    [Fact]
    public void When_the_kill_limit_is_not_yet_reached_the_cleared_start_room_decides()
    {
        HostedRoomRun run = Run(2, withExit: true);
        Kill(run, 2);
        WaitCleared(run);

        Assert.Equal(DungeonBound.StartRoomDone, Verdict(new OnlineAutoOptions(killLimit: 3, startRoomOnly: true), run));
    }

    [Fact]
    public void When_the_kill_limit_comes_first_it_decides_before_the_room_is_cleared()
    {
        HostedRoomRun run = Run(4, withExit: true);
        Kill(run, 2);

        Assert.Equal(DungeonBound.KillLimit, Verdict(new OnlineAutoOptions(killLimit: 2, startRoomOnly: true), run));
    }

    // ---------- 局已经结束或被放弃 ----------

    [Fact]
    public void A_run_that_has_finished_is_left_alone()
    {
        bool finished = false;
        HostedRoomRun run = Run(3, withExit: true, finished: () => finished);
        Kill(run, 2);
        var options = new OnlineAutoOptions(killLimit: 1, startRoomOnly: true);
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));

        finished = true;
        Step(run);

        Assert.True(run.Finished);
        Assert.Equal(DungeonBound.None, Verdict(options, run));
    }

    [Fact]
    public void A_run_the_host_gave_up_on_is_left_alone()
    {
        HostedRoomRun run = Run(3, withExit: true);
        Kill(run, 2);
        var options = new OnlineAutoOptions(killLimit: 1);
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));

        run.Abort(HostedAbort.NetEnded);

        Assert.True(run.Aborted);
        Assert.Equal(DungeonBound.None, Verdict(options, run));
    }

    [Fact]
    public void A_run_that_failed_on_its_own_is_left_alone_too()
    {
        // 主角倒下又没有币复活、失败计时走完:局失败(Failed 为真)但不是被放弃(Aborted 为假),房间自己的失败收场会回城,不抢它。
        HostedRoomRun run = Run(3, withExit: true);
        Kill(run, 2);
        var options = new OnlineAutoOptions(killLimit: 1);
        Assert.Equal(DungeonBound.KillLimit, Verdict(options, run));

        var revive = new HeroRevive(null, new ReviveCoins(0));
        run.Room.Revive = revive;
        revive.Begin();
        revive.Tick(HeroRevive.CountdownMs);

        Assert.True(run.Failed);
        Assert.False(run.Aborted);
        Assert.Equal(DungeonBound.None, Verdict(options, run));
    }

    [Fact]
    public void Without_any_bound_option_nothing_is_ever_decided()
    {
        HostedRoomRun run = Run(2, withExit: true);
        Kill(run, 2);
        WaitCleared(run);

        Assert.False(new OnlineAutoOptions().BoundsEnabled);
        Assert.Equal(DungeonBound.None, Verdict(new OnlineAutoOptions(), run));
    }
}
