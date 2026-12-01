using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// S-3 D5:按设计只有一间房的副本(单格迷宫)在起始房对位时写 <c>align status=SingleRoom</c>(不带 <c>fallback</c> 字样),
/// 真正的退回仍写 <c>fallback=single</c>。判据是纯函数 <see cref="OnlineDungeonRoom.IsSingleRoomByDesign"/>:
/// 候选迷宫(至少一个、非空的全是 1×1)、服务端的起始格是 (0,0)、结局是"这一格被判成空格"(CellMismatch)或"对上了、规划是最后一间或走不通"。
/// 内存里的整局场景在 <c>OnlineDungeonRoomMultiTests</c> 末尾;这里是判据的表。
/// </summary>
public sealed class OnlineDungeonRoomSingleRoomTests
{
    private const int R = ExitBits.Right;
    private const int L = ExitBits.Left;
    private const int D = ExitBits.Down;
    private const int U = ExitBits.Up;

    private static DungeonMaze Maze(int cols, int rows, int[] exits, (int X, int Y)[] boss)
    {
        return new DungeonMaze(
            "dungeon/test/s.dgn",
            cols,
            rows,
            exits,
            second: null,
            startCells: new[] { new CellRect(0, 0, 0, 0) },
            bossCells: boss.Select(c => new CellRect(c.X, c.Y, c.X, c.Y)).ToList(),
            gateSet: null);
    }

    /// <summary>塔类:1×1,首领格就是这一格(规划 = Last)。</summary>
    private static DungeonMaze Tower() => Maze(1, 1, new[] { R }, new[] { (0, 0) });

    /// <summary>进阶祭坛:1×1,没有首领格(规划 = Unreachable)。</summary>
    private static DungeonMaze Altar() => Maze(1, 1, new[] { R }, Array.Empty<(int, int)>());

    /// <summary>活动本、村庄袭击:1×1,出口码是空格(对位 = CellMismatch)。</summary>
    private static DungeonMaze EmptyCell() => Maze(1, 1, new[] { 0 }, Array.Empty<(int, int)>());

    private static DungeonMaze TwoByTwo() => Maze(2, 2, new[] { R, L | D, 0, U }, new[] { (1, 1) });

    private static DungeonMaze OneByTwo() => Maze(1, 2, new[] { D, U }, new[] { (0, 1) });

    private static DungeonMaze TwoByOne() => Maze(2, 1, new[] { R, L }, new[] { (1, 0) });

    private readonly record struct Case(string Name, DungeonMaze[] Mazes, int CellX, int CellY, HostedMazeStatus Status, HostedMazeNext? Plan, bool Expected);

    [Fact]
    public void The_single_room_by_design_criterion_holds_for_every_row_of_the_table()
    {
        var cases = new[]
        {
            // —— 按设计只有一间房(T-L §2.3 的三类单格迷宫) ——
            new Case("塔类:1×1、对上、最后一间", new[] { Tower() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, true),
            new Case("进阶祭坛:1×1、对上、没有首领格走不通", new[] { Altar() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Unreachable, true),
            new Case("活动本:1×1、出口码是空格", new[] { EmptyCell() }, 0, 0, HostedMazeStatus.CellMismatch, null, true),
            new Case("两个候选都是 1×1、都是空格", new[] { EmptyCell(), EmptyCell() }, 0, 0, HostedMazeStatus.CellMismatch, null, true),
            new Case("候选清单里夹着 null:null 不算", new[] { null, Tower() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, true),

            // —— 不是按设计只有一间房:保持 fallback=single ——
            new Case("1×1 但候选意见不一(Ambiguous)", new[] { Tower(), Altar() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Ambiguous, false),
            new Case("1×1 对上了却规划出一步(单格迷宫里不会有,函数也不把它说成单房间)", new[] { Tower() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Step, false),
            new Case("1×1 但地图出口码对不上(MapMismatch)", new[] { Tower() }, 0, 0, HostedMazeStatus.MapMismatch, null, false),
            new Case("没有候选迷宫(NoMaze)", Array.Empty<DungeonMaze>(), 0, 0, HostedMazeStatus.NoMaze, null, false),
            new Case("候选清单是 null", null, 0, 0, HostedMazeStatus.NoMaze, null, false),
            new Case("候选清单里只有 null", new DungeonMaze[] { null }, 0, 0, HostedMazeStatus.CellMismatch, null, false),
            new Case("服务端的起始格在单格迷宫之外:横坐标 1", new[] { EmptyCell() }, 1, 0, HostedMazeStatus.CellMismatch, null, false),
            new Case("服务端的起始格在单格迷宫之外:纵坐标 1", new[] { EmptyCell() }, 0, 1, HostedMazeStatus.CellMismatch, null, false),
            new Case("2×2 迷宫:格对不上", new[] { TwoByTwo() }, 1, 0, HostedMazeStatus.CellMismatch, null, false),
            new Case("2×2 迷宫:对上了、最后一间", new[] { TwoByTwo() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, false),
            new Case("2×2 迷宫:对上了、走不通", new[] { TwoByTwo() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Unreachable, false),
            new Case("1×2 迷宫(不是单格)", new[] { OneByTwo() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, false),
            new Case("2×1 迷宫(不是单格)", new[] { TwoByOne() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, false),
            new Case("候选里有单格也有多格", new[] { Tower(), TwoByOne() }, 0, 0, HostedMazeStatus.Aligned, HostedMazeNext.Last, false),
            new Case("候选里有多格也有单格(次序反过来)", new[] { TwoByOne(), EmptyCell() }, 0, 0, HostedMazeStatus.CellMismatch, null, false),
        };

        foreach (Case c in cases)
        {
            bool actual = OnlineDungeonRoom.IsSingleRoomByDesign(c.Mazes, c.CellX, c.CellY, c.Status, c.Plan);
            Assert.True(actual == c.Expected, c.Name + ":期望 " + c.Expected + ",实际 " + actual);
        }
    }

    [Fact]
    public void The_single_room_log_text_is_exactly_align_status_SingleRoom_without_the_word_fallback()
    {
        Assert.Equal("align status=SingleRoom", OnlineDungeonRoom.SingleRoomText);
        Assert.DoesNotContain("fallback", OnlineDungeonRoom.SingleRoomText);
    }
}
