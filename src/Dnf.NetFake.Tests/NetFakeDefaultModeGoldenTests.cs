using System.Security.Cryptography;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 默认模式(没开严格模式)的假游戏频道服,线上字节与基线逐字节一致。
/// 做法:用一串固定的命令脚本(每条脚本一个场景)对假服务端走一遍真 TCP,把客户端收到的整条字节流(含启动包)做 SHA-256,
/// 与基线提交上同一份脚本跑出来的摘要比对。摘要是在改动严格模式之前、对基线代码跑出来的(帧里没有时间、随机数,同一脚本每次字节都一样),
/// 所以这些摘要能证明"严格模式的改动没有改变默认模式发出的任何一个字节"。
/// 想改默认模式的线上形状,就得有意识地改这里的摘要。
/// </summary>
public sealed class NetFakeDefaultModeGoldenTests
{
    private sealed class Step
    {
        public Step(ushort id, byte[] payload, int outerFrames)
        {
            Id = id;
            Payload = payload;
            OuterFrames = outerFrames;
        }

        public ushort Id { get; }
        public byte[] Payload { get; }

        /// <summary>这条命令之后服务端应当推来的外层帧数(信封内层的副本不算)。</summary>
        public int OuterFrames { get; }
    }

    private static Step S(ushort id, int frames, byte[] payload = null) => new Step(id, payload ?? Array.Empty<byte>(), frames);

    private static readonly Step Login = new Step(1, null, 8);              // 登录成功 + 7 个填充帧
    private static readonly Step CharList = S(8, 12);                       // 角色列表 + 11 个填充帧
    private static readonly Step SelectChar = S(4, 64);                     // 选角成功 5 帧 + 59 个填充帧
    private static readonly Step Start = S(15, 1);                          // 0/27(信封)
    private static readonly Step Select = S(16, 2);                         // 0/28 与 0/29(都在信封里)
    private static Step Kill(ushort mob, int frames) => S(42, frames, OnlineCombatPayloads.BuildKill(mob));
    private static Step Settle(int frames) => S(49, frames, OnlineCombatPayloads.BuildSettlement());   // 0x22 + 0x23
    private static readonly Step S72 = S(72, 1);
    private static readonly Step S73 = S(73, 1);
    private static readonly Step S74 = S(74, 0);
    private static Step S75(byte flag, byte cmd, int frames) => S(75, frames, new[] { flag, cmd });
    private static Step Move(int x, int y, int frames) => S(48, frames, OnlineCombatPayloads.BuildMoveRoom(x, y));
    private static Step Loaded(int frames) => S(40, frames, OnlineCombatPayloads.BuildRoomLoaded());
    private static readonly Step GiveUp = S(45, 2);                         // 0/23 + 0/24

    private static Step Area(byte village, byte area, ushort x, ushort y) =>
        S(38, 2, TownAreaPayloads.BuildSetUserArea(village, area, x, y));

    private static FakeChannelScenario TwoRooms(Action<FakeChannelScenario> tweak = null)
    {
        var scenario = new FakeChannelScenario();
        scenario.Rooms.Clear();
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 0, CellY = 0, MapId = 905, MonsterServerIds = new[] { 9100 } });
        scenario.Rooms.Add(new FakeRoomSpec { CellX = 1, CellY = 0, MapId = 906, MonsterServerIds = new[] { 9200 } });
        tweak?.Invoke(scenario);
        return scenario;
    }

    private static async Task SendStepAsync(FakeProtocolClient client, Step step)
    {
        if (step.Id == 1)
        {
            await client.LoginAsync();
        }
        else
        {
            await client.SendAsync(step.Id, step.Payload);
        }
    }

    private static string Describe(FakeProtocolClient client)
    {
        byte[] bytes = client.RecordedBytes;
        return "outer=" + client.OuterFrames + " bytes=" + bytes.Length + " sha256=" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static async Task<string> RunAsync(FakeChannelScenario scenario, params Step[] steps)
    {
        using var server = new FakeGameChannelServer(scenario);
        using FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(server.Port);
        int expected = 1; // 启动包
        foreach (Step step in steps)
        {
            await SendStepAsync(client, step);
            expected += step.OuterFrames;
            Assert.True(await client.WaitOuterFramesAsync(expected), "命令 1/" + step.Id + " 之后没等到预期的 " + expected + " 个外层帧(实际 " + client.OuterFrames + ")");
        }
        // 再静默一小段,确认没有多出来的帧;摘要覆盖整条字节流
        Assert.Equal(0, await client.ReadForAsync(250));
        return Describe(client);
    }

    private static void AssertGolden(string baseline, string actual)
    {
        Assert.True(baseline == actual, "默认模式的线上字节与基线不一致。\n基线: " + baseline + "\n实际: " + actual);
    }

    // —— 摘要由基线代码生成;任何一条不一致都说明默认模式的线上字节变了 ——

    [Fact]
    public async Task Single_room_full_run_with_area_pair_return_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario(),
            Login, CharList, SelectChar, Area(1, 0, 400, 300), Start, Select,
            Kill(9100, 1), Kill(9101, 2), Settle(2), S72, S73, S74, S75(1, 2, 3));
        AssertGolden(Golden.SingleRoomAreaPair, actual);
    }

    [Fact]
    public async Task Single_room_full_run_with_noti2_return_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario { ReturnSignal = FakeReturnSignalMode.Noti2 },
            Login, CharList, SelectChar, Start, Select,
            Kill(9100, 1), Kill(9101, 2), Settle(2), S72, S73, S74, S75(1, 2, 2));
        AssertGolden(Golden.SingleRoomNoti2, actual);
    }

    [Fact]
    public async Task Two_room_run_with_move_and_loaded_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(TwoRooms(),
            Login, CharList, SelectChar, Start, Select,
            Kill(9100, 1), Move(1, 0, 1), Loaded(1), Kill(9200, 2), Settle(2));
        AssertGolden(Golden.TwoRoomMove, actual);
    }

    [Fact]
    public async Task Move_without_next_room_replies_code_19_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario(),
            Login, CharList, SelectChar, Start, Select, Move(1, 0, 1));
        AssertGolden(Golden.MoveRefused19, actual);
    }

    [Fact]
    public async Task Give_up_replies_user_area_and_area_users_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario(),
            Login, CharList, SelectChar, Start, Select, GiveUp);
        AssertGolden(Golden.GiveUp, actual);
    }

    [Fact]
    public async Task Give_up_outside_a_dungeon_still_replies_in_default_mode_byte_identical_to_baseline()
    {
        // 默认模式没有状态机:镇上直接发放弃也照回 0/23 + 0/24;换区命令的载荷长短不一照回
        string actual = await RunAsync(new FakeChannelScenario(),
            Login, CharList, SelectChar, GiveUp, Area(2, 1, 111, 222), S(38, 2, new byte[] { 3 }));
        AssertGolden(Golden.GiveUpInTown, actual);
    }

    [Fact]
    public async Task Commands_in_any_state_are_processed_in_default_mode_byte_identical_to_baseline()
    {
        // 默认模式不看用户状态:没登录就发 1/40、1/42、1/48、1/45、1/38、1/15、1/16(1/40 与 1/42 在没有副本时还会带出清图通知),
        // 心跳回应与未知命令照旧不回包
        string actual = await RunAsync(new FakeChannelScenario(),
            Loaded(2), Kill(77, 1), Move(1, 0, 1), GiveUp, Area(1, 0, 400, 300), Start, Select, Loaded(1),
            S(0, 0, new byte[8]), S(99, 0), S(7, 0));
        AssertGolden(Golden.AnyState, actual);
    }

    [Fact]
    public async Task Fault_select_refused_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario { Fault = FakeFaultMode.SelectRefused },
            Login, CharList, S(4, 64));
        AssertGolden(Golden.SelectRefused, actual);
    }

    [Fact]
    public async Task Fault_settle_incomplete_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario { Fault = FakeFaultMode.SettleIncomplete },
            Login, CharList, SelectChar, Start, Select, Kill(9100, 1), Kill(9101, 2), Settle(1));
        AssertGolden(Golden.SettleIncomplete, actual);
    }

    [Fact]
    public async Task Fault_malformed_reply_is_byte_identical_to_baseline()
    {
        string actual = await RunAsync(new FakeChannelScenario { Fault = FakeFaultMode.MalformedReply },
            Login, CharList, SelectChar, Start, Select, Kill(9100, 1), Kill(9101, 2), Settle(2), S72);
        AssertGolden(Golden.MalformedReply, actual);
    }

    [Fact]
    public async Task Fault_mid_disconnect_closes_on_first_kill_and_bytes_are_identical_to_baseline()
    {
        var scenario = new FakeChannelScenario { Fault = FakeFaultMode.MidDisconnect };
        using var server = new FakeGameChannelServer(scenario);
        using FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(server.Port);
        int expected = 1;
        foreach (Step step in new[] { Login, CharList, SelectChar, Start, Select })
        {
            await SendStepAsync(client, step);
            expected += step.OuterFrames;
            Assert.True(await client.WaitOuterFramesAsync(expected));
        }
        await client.SendAsync(42, OnlineCombatPayloads.BuildKill(9100));
        Assert.True(await client.WaitPeerClosedAsync(), "收到第一条击杀后假服务端应当断开连接");
        AssertGolden(Golden.MidDisconnect, Describe(client));
    }

    [Fact]
    public async Task Multi_room_clear_notice_after_last_room_kill_is_byte_identical_to_baseline()
    {
        // 先换房,再在最后一间杀怪(清图通知跟在击杀确认之后),装载完成命令不再重发清图通知,之后再换房回 19
        string actual = await RunAsync(TwoRooms(),
            Login, CharList, SelectChar, Start, Select,
            Kill(9100, 1), Move(1, 0, 1), Kill(9200, 2), Loaded(1), Move(1, 0, 1));
        AssertGolden(Golden.ClearThenLoaded, actual);
    }

    /// <summary>
    /// 基线摘要(outer=外层帧数 bytes=字节数 sha256=整条字节流摘要)。
    /// 例外:带完整结算(<c>Settle(2)</c>,即 0x22 加 0x23)的四个场景(SingleRoomAreaPair、SingleRoomNoti2、TwoRoomMove、MalformedReply)的摘要,
    /// 在 V1-F1 修正结算通知 0x23 的经验分项字节顺序(活动类型字节从第 16 个 i32 之后挪到第 4 个 i32 之后,总长不变)之后重新生成,
    /// 它们的外层帧数与字节数与原基线一致;其余场景(没有 0x23)的摘要仍是原基线值,一字未动。
    /// </summary>
    private static class Golden
    {
        public const string SingleRoomAreaPair =
            "outer=100 bytes=2758 sha256=28a1fc95498b5e37a4b2c1dd4fe4fffaea75b796e97738755eff0ccb12ec3c83";
        public const string SingleRoomNoti2 =
            "outer=97 bytes=2713 sha256=fe88e689927e070c9578f9e1a4d22e1269db92ff9471afceb6444e92d01a2f53";
        public const string TwoRoomMove =
            "outer=95 bytes=2649 sha256=cca34df350196e17e59ab82368fefa443adfab2289946fc1c68271c8949e1479";
        public const string MoveRefused19 =
            "outer=89 bytes=2353 sha256=6a386feae2026b6574a680fa4a8879d17ccc20b486d21f27809ed3bbab750fde";
        public const string GiveUp =
            "outer=90 bytes=2392 sha256=f1df769e4b0894b73a84485d9ee164ae7bb260517c3106f79a559a36e9ca6cc3";
        public const string GiveUpInTown =
            "outer=91 bytes=2263 sha256=1cb03199f5b34562835c442aaf72eabb06b96c6708e477456ca0e910700e4217";
        public const string AnyState =
            "outer=13 bytes=869 sha256=cb3038259516479e5be31af0995dca929fc85335eff6cfdfd7f4bf5714367b45";
        public const string SelectRefused =
            "outer=85 bytes=1757 sha256=bc7c5bcfb66cccecc5503a978d2a5318dadea4132c59120191e5ebfb35908d31";
        public const string SettleIncomplete =
            "outer=92 bytes=2422 sha256=e8b7bbc65bc119b4c5a9a66f7c8c170c5963f0f01c82f308028ae671610b0072";
        public const string MalformedReply =
            "outer=94 bytes=2564 sha256=1589ce7ec4b0bc311f0310b3dfcea8c302569cd1b50a940597fbf6016676387c";
        public const string MidDisconnect =
            "outer=88 bytes=2330 sha256=0e36bec19cd0e03547a71f2898125e4bb22c730cee9bc6f4db1433870edd41e6";
        public const string ClearThenLoaded =
            "outer=94 bytes=2514 sha256=eace9383104767a1b992b6c345283bfa9e9ecd2b8c29b1255b7de34639337ece";
    }
}
