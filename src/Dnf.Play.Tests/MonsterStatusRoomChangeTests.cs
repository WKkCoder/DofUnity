using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:换房间时怪物身上的受控状态清空(宿主调 <see cref="RoomCombatSession.ClearMonsterStatuses"/>)。两个换房间的入口各有一个钩子:
/// (1) 整座副本的会话(<see cref="DungeonSession"/>)走进出口换房间时,清掉离开的那间房里所有怪物身上的状态——房间的会话会被留着、走回去还能见到那些怪物,
/// 不清的话它们会带着旧状态(冰冻还剩多久)再出现;出口只在清房后才开,清房只数"主角打得到的怪",所以留在身后活着的只有永远打不到的那一类(占位怪、机关);
/// (2) 联机/托管的一局(<see cref="HostedRoomRun"/>)换房间(<c>EnterRoom</c>)时清掉旧房间里的状态(旧房间的会话被整个换掉,但观察者与对象还可能被别处引用)。
/// 新房间的怪物不受影响(没有状态集合)。
/// </summary>
public class MonsterStatusRoomChangeTests
{
    private static readonly ActiveStatusTable Tab = Table();

    private const int Long = 600000;

    private static void RunMs(DungeonSession s, int ms, int dirX = 0, int dirY = 0, bool attackFirst = false)
    {
        for (int t = 0; t < ms; t += 10)
        {
            s.Update(10, dirX, dirY, attackFirst && t == 0);
        }
    }

    [Fact]
    public void WalkingThroughAGateClearsTheStatusOfTheMonstersLeftBehindAndTheRoomKeepsThemClean()
    {
        // 起点格:一只打得到的弱怪(序号 0,被打死后清房)加一只永远打不到的"鬼"(序号 1,不挡清房,留在身后活着);鬼被冰冻 10 分钟
        using var d = new DungeonSessionTests.Dungeon(DungeonSessionTests.RingLayout(),
            (cx, cy) => cx == 0 && cy == 0 ? new[] { (340, 100), (700, 100) } : DungeonSessionTests.None(),
            mobPathOf: (cx, cy, i) => i == 1 ? AvatarFixture.BlobGhostMobPath : AvatarFixture.BlobMobPath);
        DungeonSession s = d.Session;
        RoomCombatSession start = s.Current;
        MonsterActor ghost = start.Monsters[1];
        Assert.False(ghost.CanEverBeHit);                                              // 夹具自检:它不挡清房
        Assert.Equal(ActiveStatusApply.Applied, ghost.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: Long), Tab, 0.0));

        RunMs(s, 1000, 0, 0, true);                                                    // 打死弱怪,清房
        Assert.True(s.IsCleared(0, 0));
        Assert.True(ghost.IsAlive);
        Assert.True(ghost.ControlLocked);                                              // 还没出门:状态还在(它走过了 1000 毫秒的墙钟)
        Assert.Equal((double)Long - 1000, ghost.ControlRemainingMs, 6);

        int guard = 0;
        while (s.CellX == 0 && guard++ < 2000)
        {
            s.Update(10, 1, 0, false);                                                 // 走进右出口
        }
        Assert.Equal((1, 1), (s.CellX, s.Transitions));
        Assert.False(ghost.ControlLocked);                                             // 换房间:清空
        Assert.Empty(ghost.Status.Active);
        Assert.Same(start, d.Rooms[(0, 0)]);                                           // 旧房间的会话还留着(走回去还会用)
    }

    [Fact]
    public void ARoomThatIsNotLeftKeepsItsMonsterStatuses()
    {
        using var d = new DungeonSessionTests.Dungeon(DungeonSessionTests.RingLayout(),
            (cx, cy) => cx == 0 && cy == 0 ? new[] { (340, 100), (700, 100) } : DungeonSessionTests.None(),
            mobPathOf: (cx, cy, i) => i == 1 ? AvatarFixture.BlobGhostMobPath : AvatarFixture.BlobMobPath);
        DungeonSession s = d.Session;
        MonsterActor ghost = s.Current.Monsters[1];
        ghost.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: Long), Tab, 0.0);
        RunMs(s, 3000, 0, 0, true);                                                    // 清了房、站着不出门
        Assert.True(s.IsCleared(0, 0));
        Assert.Equal(0, s.Transitions);
        Assert.True(ghost.ControlLocked);                                              // 只有换房间才清
    }

    [Fact]
    public void AHostedRunEnteringTheNextRoomClearsTheStatusesInTheRoomItLeaves()
    {
        using var rig = new HostedRoomMultiRunTests.Rig(2);
        RoomCombatSession old = rig.Run.Room;
        old.Monsters[0].ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: Long), Tab, 0.0);
        old.Monsters[1].ApplyStatus(Entry(ActiveStatusKind.Stun, duration: Long), Tab, 0.0);
        Assert.True(old.Monsters[0].ControlLocked);

        RoomCombatSession next = rig.NewRoom(1, new[] { GateSide.Left });
        rig.Run.EnterRoom(next, 1, 905, GateSide.Left, null);

        Assert.NotSame(old, rig.Run.Room);                                             // 前提:换了房间
        Assert.False(old.Monsters[0].ControlLocked);
        Assert.False(old.Monsters[1].ControlLocked);
        Assert.Empty(old.Monsters[0].Status.Active);
        Assert.Empty(old.Monsters[1].Status.Active);
        Assert.Null(next.Monsters[0].Status);                                          // 新房间的怪物没有被碰
    }

    [Fact]
    public void AHostedRunKeepsTheStatusesAsLongAsItDoesNotChangeRoom()
    {
        using var rig = new HostedRoomMultiRunTests.Rig(1);
        MonsterActor m = rig.Run.Room.Monsters[0];
        m.ApplyStatus(Entry(ActiveStatusKind.Freeze, duration: Long), Tab, 0.0);
        rig.Step(50);
        Assert.True(m.ControlLocked);
    }
}
