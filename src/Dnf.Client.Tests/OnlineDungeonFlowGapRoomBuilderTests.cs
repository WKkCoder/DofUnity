using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// <see cref="OnlineDungeonRoomBuilder.Build"/> 对"真资源"的胶水:用一份自己造的合成资源包(只有副本目录、地图目录、一张只有表头的房间地图、
/// 一份有三个迷宫段落的副本定义),不依赖任何原版数据。整条链走到"没有可用的房间地图"为止——
/// 能观察到的是宿主日志(<c>DNF_NET stage=room</c> 行)与失败结局里的房间状态;成功路径要真实的主角资源(见各用例的注释),这里造不出来。
/// </summary>
public sealed class OnlineDungeonFlowGapRoomBuilderTests
{
    private const string GlueDungeonPath = "dungeon/test/glue.dgn";
    private const string Host = "DNF_NET stage=room ";

    /// <summary>
    /// 合成资源包:<c>map/map.lst</c> 只登记一张 <c>glue/a.map</c>(只有 [type] 表头:能登记成候选房间,但读不出任何怪、也读不成房间地图),
    /// 副本定义 <c>dungeon/test/glue.dgn</c> 里有三个 2 × 1 的迷宫段落——默认迷宫、任务连接 0、任务连接 1——起点都在 (0,0),第一步都是向右。
    /// </summary>
    private sealed class GlueAssets : IDisposable
    {
        private readonly List<string> _pool = new List<string>();

        public string Root { get; }

        public DnfAssets Assets { get; }

        private sealed class Script
        {
            private readonly GlueAssets _owner;
            private readonly List<(byte Type, int Value)> _tokens = new List<(byte, int)>();

            public Script(GlueAssets owner)
            {
                _owner = owner;
            }

            public Script Tag(string tag)
            {
                _tokens.Add(((byte)TokenType.Tag, _owner.Intern(tag)));
                return this;
            }

            public Script Str(params string[] texts)
            {
                foreach (string t in texts)
                {
                    _tokens.Add(((byte)TokenType.String, _owner.Intern(t)));
                }
                return this;
            }

            public Script Int(params int[] values)
            {
                foreach (int v in values)
                {
                    _tokens.Add(((byte)TokenType.Int, v));
                }
                return this;
            }

            public byte[] Build()
            {
                return TestData.BuildTokenScript(_tokens);
            }
        }

        private int Intern(string text)
        {
            int at = _pool.IndexOf(text);
            if (at < 0)
            {
                _pool.Add(text);
                at = _pool.Count - 1;
            }
            return at;
        }

        private Script NewScript()
        {
            return new Script(this);
        }

        public GlueAssets()
        {
            Root = Path.Combine(Path.GetTempPath(), "dnf-glue-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

            Script dungeon = NewScript();
            dungeon.Tag("[maze info]").Tag("[size]").Int(2, 1).Tag("[greed]").Str("BBEE").Tag("[start map]").Int(0, 0).Tag("[boss map]").Int(1, 0).Tag("[/maze info]");
            dungeon.Tag("[maze info]").Tag("[quest connection]").Int(0).Tag("[size]").Int(2, 1).Tag("[greed]").Str("BBEE").Tag("[start map]").Int(0, 0).Tag("[boss map]").Int(1, 0).Tag("[/maze info]");
            dungeon.Tag("[maze info]").Tag("[quest connection]").Int(1).Tag("[size]").Int(2, 1).Tag("[greed]").Str("BBEE").Tag("[start map]").Int(0, 0).Tag("[boss map]").Int(1, 0).Tag("[/maze info]");

            var scripts = new List<(string Name, byte[] Data)>
            {
                // 副本目录里没有 glue 副本:房间候选改按"目录与副本同名"的老约定(glue/ 开头的地图)去找
                ("dungeon/dungeon.lst", NewScript().Int(99).Str("Other/Other.dgn").Build()),
                ("map/map.lst", NewScript().Int(1).Str("Glue/a.map").Build()),
                ("map/glue/a.map", NewScript().Tag("[type]").Str("[normal]").Build()),
                (GlueDungeonPath, dungeon.Build()),
            };

            var strings = new List<byte[]>();
            foreach (string s in _pool)
            {
                strings.Add(Encoding.ASCII.GetBytes(s));
            }
            var files = new List<TestData.PvfFileSpec> { new TestData.PvfFileSpec("stringtable.bin", TestData.BuildStringTable(strings), 0) };
            foreach ((string name, byte[] data) in scripts)
            {
                files.Add(new TestData.PvfFileSpec(name, data, 0));
            }
            (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
            File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);
            Assets = DnfAssets.Open(Root);
        }

        public void Dispose()
        {
            Assets.Dispose();
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论
            }
        }
    }

    [Fact]
    public async Task The_room_builder_plans_with_the_default_mazes_only_and_logs_why_it_fell_back_to_the_single_room_path()
    {
        // 保护:联网房间装配只拿"默认迷宫"(没写任务连接的段落)去对起始房间——任务连接 0、1 的迷宫段落不参与,
        // 所以日志里"对上的迷宫数"是 1 而不是 3 / 2;
        // 需要怪的起始房间(这里服务端的怪表有 1 只怪)挑不到"有怪的"房间地图就老实报"没有房间",而不是硬去造一个没有怪的房间;
        // 退回单房间路径后又挑不到房间地图,于是把"没有房间地图"这一行写进宿主日志(而不是吞掉),整个装配以 NoRoom 失败收场,
        // 失败结局里带着房间对象,能看到迷宫对上了、但没有进多房间。
        // 成功路径(造出真房间)要真实的主角资源(角色脚本与起手武器),合成资源包造不出来,见 NOTES。
        using var glue = new GlueAssets();
        var plans = new[]
        {
            new FakeMultiRoomServer.RoomPlan(0, 0, CombatKit.Sequential(1)),
            new FakeMultiRoomServer.RoomPlan(1, 0, CombatKit.Sequential(1, RoomKit.SecondBaseId)),
        };
        var server = new FakeMultiRoomServer(plans) { MazeWidth = 2 };
        var session = new CombatFakeSession { Respond = (cls, id, payload) => server.Handle(cls, id, payload) };
        var runner = new OnlineDungeonCombatRunner(session, null, CombatKit.Options(overallSeconds: 60));
        StartMapNotice map = RoomKit.Map(plans[0].Ids, plans[0].CellX, plans[0].CellY, 905);
        using var cancel = new CancellationTokenSource();
        Task<OnlineDungeonCombatResult> background = Task.Run(() => runner.RunAsync(map, _ => { }, cancel.Token));
        try
        {
            await CombatKit.WaitUntil(() => runner.Machine != null, "战斗状态机建好");
            var context = new OnlineDungeonRoomBuildContext(7, GlueDungeonPath, 0, map, runner);
            var lines = new List<string>();

            OnlineDungeonRoomBuildResult result = OnlineDungeonRoomBuilder.Build(context, glue.Assets, null, 1, false, 0.0, lines.Add);

            Assert.Equal(new[]
            {
                Host + "align status=Aligned mazes=1 plan=Step exit=Right",
                Host + "align status=NoRoom fallback=single",
                Host + "status=NoRoomMap rooms=1 fallback=select",
            }, lines);
            Assert.False(result.Succeeded);
            Assert.Equal(OnlineRoomStatus.NoRoom, result.Status);
            Assert.NotNull(result.Room);
            Assert.Null(result.Run);
            Assert.Equal(HostedMazeStatus.Aligned, result.Room.Alignment);
            Assert.False(result.Room.MultiRoom);
        }
        finally
        {
            cancel.Cancel();
            await background;
        }
    }

    // ---- S-3 校准日志 C(a)(b):起始格在不在候选迷宫里、起始地图号在不在地图池里 ----

    /// <summary>
    /// 与上一个用例同一套合成环境(地图池只有一张编号 1 的 <c>glue/a.map</c>,默认迷宫 2 × 1、起点 (0,0)),起始地图通知报 (<paramref name="cellX"/>, <paramref name="cellY"/>) 与 <paramref name="mapId"/>;
    /// <paramref name="calibration"/> 为 null 时不传校准参数(走缺省),否则按给的值传。返回建房日志与结局。
    /// <paramref name="noMapId"/> 为真时起始地图通知换成地图类型 0 的(没有地图号,也没有怪),<paramref name="mapId"/> 此时不用。
    /// </summary>
    private static async Task<(List<string> Lines, OnlineDungeonRoomBuildResult Result)> BuildWithStart(
        GlueAssets glue, string dungeonPath, int cellX, int cellY, int mapId, bool? calibration, bool noMapId = false)
    {
        var plans = new[]
        {
            new FakeMultiRoomServer.RoomPlan(cellX, cellY, CombatKit.Sequential(1)),
            new FakeMultiRoomServer.RoomPlan(1, 0, CombatKit.Sequential(1, RoomKit.SecondBaseId)),
        };
        var server = new FakeMultiRoomServer(plans) { MazeWidth = 2 };
        var session = new CombatFakeSession { Respond = (cls, id, payload) => server.Handle(cls, id, payload) };
        var runner = new OnlineDungeonCombatRunner(session, null, CombatKit.Options(overallSeconds: 60));
        StartMapNotice map = noMapId ? MapWithoutMapId(cellX, cellY) : RoomKit.Map(plans[0].Ids, plans[0].CellX, plans[0].CellY, mapId);
        using var cancel = new CancellationTokenSource();
        Task<OnlineDungeonCombatResult> background = Task.Run(() => runner.RunAsync(map, _ => { }, cancel.Token));
        try
        {
            await CombatKit.WaitUntil(() => runner.Machine != null, "战斗状态机建好");
            var context = new OnlineDungeonRoomBuildContext(7, dungeonPath, 0, map, runner);
            var lines = new List<string>();
            OnlineDungeonRoomBuildResult result = calibration.HasValue
                ? OnlineDungeonRoomBuilder.Build(context, glue.Assets, null, 1, false, 0.0, lines.Add, JobCombatGate.None, calibration.Value)
                : OnlineDungeonRoomBuilder.Build(context, glue.Assets, null, 1, false, 0.0, lines.Add);
            return (lines, result);
        }
        finally
        {
            cancel.Cancel();
            await background;
        }
    }

    // 地图类型 0 的起始地图通知:没有地图体,所以没有地图号(MapId 为 null),也没有怪、物品;载荷 16 字节(固定 12 + 包尾 4)
    private static StartMapNotice MapWithoutMapId(int cellX, int cellY)
    {
        byte[] payload = new NoticePayloadBuilder().U8(cellX).U8(cellY).U8(0).I32(90001).U8(1).U8(2).U8(0).U8(0).U8(0).Raw(new byte[4]).ToArray();
        Assert.True(StartMapParser.TryParse(payload, out StartMapNotice notice));
        Assert.Null(notice.MapId);
        return notice;
    }

    [Fact]
    public async Task Calibration_start_line_writes_a_dash_for_the_pool_fact_when_the_start_notice_has_no_map_id()
    {
        // 钉住建房接线(不只是格式化函数):起始地图通知没有地图号 → mapInPool 写 "-",不是 false("没有号可查"与"号不在池里"是两回事)。
        // 地图类型 0 的通知没有怪:造房在"没有怪"(NoMonsters)处就收场,根本没做对位,所以格这一项也是 "-";
        // 候选迷宫(默认迷宫 1 个)与地图池(1 张)照常数。整个建房日志只有这一行。
        using var glue = new GlueAssets();
        (List<string> lines, OnlineDungeonRoomBuildResult result) = await BuildWithStart(glue, GlueDungeonPath, 0, 0, 0, true, noMapId: true);

        Assert.Equal(new[] { Host + "calib start cellInMaze=- mapInPool=- mazes=1 rooms=1" }, lines);
        Assert.Equal(OnlineRoomStatus.NoMonsters, result.Status);
    }

    [Fact]
    public async Task Calibration_start_line_says_the_cell_is_in_the_maze_even_when_the_map_is_not_in_the_pool()
    {
        // 钉住:起始格 (0,0) 是默认迷宫的起点格(对位 Aligned)→ cellInMaze=true;地图号 905 不在地图池(池里只有编号 1)→ mapInPool=false:
        // 两项互相独立,不是一个蕴含另一个;候选迷宫只数默认迷宫(1 个)。这一行写在原有三行之后、原有三行一字不变。
        using var glue = new GlueAssets();
        (List<string> lines, OnlineDungeonRoomBuildResult result) = await BuildWithStart(glue, GlueDungeonPath, 0, 0, 905, true);

        Assert.Equal(new[]
        {
            Host + "align status=Aligned mazes=1 plan=Step exit=Right",
            Host + "align status=NoRoom fallback=single",
            Host + "status=NoRoomMap rooms=1 fallback=select",
            Host + "calib start cellInMaze=true mapInPool=false mazes=1 rooms=1",
        }, lines);
        Assert.Equal(OnlineRoomStatus.NoRoom, result.Status);
    }

    [Fact]
    public async Task Calibration_start_line_counts_a_map_mismatch_as_the_cell_being_in_the_maze()
    {
        // 钉住:地图号 1 登记在地图池里(mapInPool=true),但池里这张图的出口码与迷宫格要求的对不上 → 对位 MapMismatch;
        // MapMismatch 是"格对上了、地图没对上",所以 cellInMaze 仍是 true(不是 false)。
        using var glue = new GlueAssets();
        (List<string> lines, _) = await BuildWithStart(glue, GlueDungeonPath, 0, 0, 1, true);

        Assert.Equal(new[]
        {
            Host + "align status=MapMismatch mazes=0 fallback=single",
            Host + "status=NoRoomMap rooms=1 fallback=select",
            Host + "calib start cellInMaze=true mapInPool=true mazes=1 rooms=1",
        }, lines);
    }

    [Fact]
    public async Task Calibration_start_line_says_the_cell_is_not_in_the_maze_when_it_is_not_a_start_cell()
    {
        // 钉住:起始格 (1,0) 在 2 × 1 的迷宫里、但不是 [start map] 里的起点格 → 对位 CellMismatch → cellInMaze=false;
        // 地图号 1 在池里 → mapInPool=true(这一项不受格影响)。
        using var glue = new GlueAssets();
        (List<string> lines, _) = await BuildWithStart(glue, GlueDungeonPath, 1, 0, 1, true);

        Assert.Equal(new[]
        {
            Host + "align status=CellMismatch mazes=0 fallback=single",
            Host + "status=NoRoomMap rooms=1 fallback=select",
            Host + "calib start cellInMaze=false mapInPool=true mazes=1 rooms=1",
        }, lines);
    }

    [Fact]
    public async Task Calibration_start_line_writes_a_dash_for_the_cell_when_there_is_no_candidate_maze()
    {
        // 钉住:副本定义读不到 → 没有候选迷宫、没做对位 → cellInMaze 写 "-"(不是 false:"不在迷宫里"和"没有迷宫可比"是两回事);
        // 地图池也是空的(0 张),地图号不在里面 → mapInPool=false。
        using var glue = new GlueAssets();
        (List<string> lines, _) = await BuildWithStart(glue, "dungeon/test/absent.dgn", 0, 0, 905, true);

        Assert.Equal(Host + "calib start cellInMaze=- mapInPool=false mazes=0 rooms=0", lines[^1]);
        Assert.DoesNotContain(lines, l => l.Contains("align status=Aligned", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Calibration_start_line_is_absent_unless_asked_for()
    {
        // 钉住:缺省(不传)与显式 false 的建房日志相同,都没有 calib 行:原有日志一字不变。
        using var glue = new GlueAssets();
        (List<string> omitted, _) = await BuildWithStart(glue, GlueDungeonPath, 0, 0, 905, null);
        (List<string> off, _) = await BuildWithStart(glue, GlueDungeonPath, 0, 0, 905, false);

        Assert.Equal(new[]
        {
            Host + "align status=Aligned mazes=1 plan=Step exit=Right",
            Host + "align status=NoRoom fallback=single",
            Host + "status=NoRoomMap rooms=1 fallback=select",
        }, omitted);
        Assert.Equal(omitted, off);
    }

    [Theory]
    [InlineData(HostedMazeStatus.Aligned, true, 1, 16, "cellInMaze=true mapInPool=true mazes=1 rooms=16")]
    [InlineData(HostedMazeStatus.MapMismatch, true, 2, 16, "cellInMaze=true mapInPool=true mazes=2 rooms=16")]
    [InlineData(HostedMazeStatus.CellMismatch, false, 1, 16, "cellInMaze=false mapInPool=false mazes=1 rooms=16")]
    [InlineData(HostedMazeStatus.CellMismatch, true, 3, 0, "cellInMaze=false mapInPool=true mazes=3 rooms=0")]
    [InlineData(HostedMazeStatus.NoMaze, false, 0, 0, "cellInMaze=- mapInPool=false mazes=0 rooms=0")]
    public void Calibration_start_line_formats_the_two_facts_and_the_counts(HostedMazeStatus alignment, bool mapInPool, int mazes, int rooms, string expectedTail)
    {
        Assert.Equal(Host + "calib start " + expectedTail, OnlineDungeonRoom.StartCalibrationLine(alignment, mapInPool, mazes, rooms));
    }

    [Fact]
    public void Calibration_start_line_writes_a_dash_when_the_notice_has_no_map_id()
    {
        // 通知没有地图号(mapType 0)→ mapInPool 写 "-";没有迷宫时格也是 "-"。
        Assert.Equal(Host + "calib start cellInMaze=true mapInPool=- mazes=1 rooms=16", OnlineDungeonRoom.StartCalibrationLine(HostedMazeStatus.Aligned, null, 1, 16));
        Assert.Equal(Host + "calib start cellInMaze=- mapInPool=- mazes=0 rooms=0", OnlineDungeonRoom.StartCalibrationLine(HostedMazeStatus.NoMaze, null, 0, 0));
    }
}
