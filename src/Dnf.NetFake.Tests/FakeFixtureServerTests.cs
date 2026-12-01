using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 第一个角色的夹具接进服务端之后的整窗对比:登录、角色列表、选角三个窗口(8 + 12 + 64 = 84 帧),
/// 有夹具与没夹具逐帧比,除了第一个角色的字段(职业、等级、紧凑装备)与新增的帧之外一字不差;新帧顶替填充帧,窗口总数不变。
/// 默认模式与严格模式都比;故障旋钮与结算回城信号的组合也在这里。数据全是合成的。
/// </summary>
public sealed class FakeFixtureServerTests
{
    private const uint ItemA = 970001;
    private const uint ItemB = 970002;
    private const uint ItemC = 970003;

    // 三个窗口在 Frames 里的位置:登录 0..7,角色列表 8..19,选角 20..83(没有启动包,它不进 Frames)
    private const int ListFrame = 8;
    private const int SelectFirst = 20;
    private const int WindowFrames = 84;

    private static readonly byte[] Padding = Array.Empty<byte>();

    private static FakeEquipEntry E(int slot, uint item) => new((byte)slot, item);

    private static FakeSkillEntry K(int slot, int skill, int level) => new((byte)slot, (byte)skill, (byte)level);

    /// <summary>每一种夹具组合:怎么设到第一个角色上、角色列表里该读到什么、窗口里该多出哪些帧(包号,按先后)。</summary>
    private static (Action<FakeChannelScenario> Apply, byte Job, byte Level, (byte Slot, uint Item)[] Compact, ushort[] NewFrames) Kind(string kind)
    {
        switch (kind)
        {
            case "full":
                return (s =>
                {
                    FakeCharacterDef first = s.Characters[0];
                    first.Job = 2;
                    first.Level = 70;
                    first.Equips.AddRange(new[] { E(10, ItemA), E(3, ItemB), E(14, ItemC) });
                    first.Skills.AddRange(new[] { K(0, 91, 5), K(198, 92, 1), K(6, 93, 0) });
                    first.PveRemainSp = 12;
                }, 2, 70, new (byte, uint)[] { (3, ItemB), (10, ItemA) }, new ushort[] { 19, 2 });
            case "job_level":
                return (s =>
                {
                    s.Characters[0].Job = 5;
                    s.Characters[0].Level = 99;
                }, 5, 99, Array.Empty<(byte, uint)>(), Array.Empty<ushort>());
            case "equips":
                return (s => s.Characters[0].Equips.AddRange(new[] { E(10, ItemA), E(0, ItemB) }),
                    0, 15, new (byte, uint)[] { (0, ItemB), (10, ItemA) }, new ushort[] { 2 });
            case "skills":
                return (s =>
                {
                    s.Characters[0].Skills.Add(K(0, 91, 5));
                    s.Characters[0].PveRemainSp = 3;
                }, 0, 15, Array.Empty<(byte, uint)>(), new ushort[] { 19 });
            case "high_slot_equips":
                // 槽 12..21 只出现在自己的视图里:角色列表里的紧凑表仍是空的
                return (s => s.Characters[0].Equips.AddRange(new[] { E(21, ItemA), E(12, ItemB) }),
                    0, 15, Array.Empty<(byte, uint)>(), new ushort[] { 2 });
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static async Task<List<DecodedFrame>> EntryFramesAsync(Action<FakeChannelScenario> apply, bool strict)
    {
        if (strict)
        {
            using var rig = new StrictRig(apply);
            FakeProtocolClient strictClient = await rig.TownAsync();
            Assert.Equal(0, await strictClient.ReadForAsync(250));
            return strictClient.Frames.ToList();
        }

        var scenario = new FakeChannelScenario();
        apply?.Invoke(scenario);
        using var server = new FakeGameChannelServer(scenario);
        using FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(server.Port);
        await client.LoginAsync();
        Assert.True(await client.WaitOuterFramesAsync(1 + 8));
        await client.SendAndWaitAsync(8, null, 12);
        await client.SendAndWaitAsync(4, null, 64);
        Assert.Equal(0, await client.ReadForAsync(250));
        return client.Frames.ToList();
    }

    private static void AssertSameFrame(DecodedFrame expected, DecodedFrame actual, string where)
    {
        Assert.True(expected.Header.Class == actual.Header.Class && expected.Header.PacketId == actual.Header.PacketId,
            where + ":帧头不同 " + expected.Header.Class + "/" + expected.Header.PacketId + " vs " + actual.Header.Class + "/" + actual.Header.PacketId);
        Assert.True(expected.Payload.AsSpan().SequenceEqual(actual.Payload), where + ":载荷不同(包 " + expected.Header.PacketId + ")");
    }

    private static UserInfoEntry ListEntry(DecodedFrame frame)
    {
        Assert.True(UserInfoParser.TryParse(frame.Payload, out UserInfoNotice notice, out UserInfoParseStatus status), "角色列表应当读得通: " + status);
        return Assert.Single(notice.Entries);
    }

    /// <summary>两份角色列表:除第一个角色的职业、等级、紧凑装备外每个字段相同;并且夹具那份读到期望的值。</summary>
    private static void AssertListDiffersOnlyInTheFixtureFields(DecodedFrame plain, DecodedFrame fixture, byte job, byte level, (byte Slot, uint Item)[] compact, string where)
    {
        Assert.True(UserInfoParser.TryParse(plain.Payload, out UserInfoNotice a));
        Assert.True(UserInfoParser.TryParse(fixture.Payload, out UserInfoNotice b));
        Assert.Equal((a.A, a.B, a.C, a.D), (b.A, b.B, b.C, b.D));
        Assert.Equal(a.Entries.Count, b.Entries.Count);
        Assert.Equal(a.TrailingByteCount, b.TrailingByteCount);
        UserInfoEntry x = Assert.Single(a.Entries);
        UserInfoEntry y = Assert.Single(b.Entries);
        Assert.Equal(x.Uid, y.Uid);
        Assert.Equal(x.NameBytes, y.NameBytes);
        Assert.Equal((x.X1, x.GrowTypeByte, x.D, x.Status), (y.X1, y.GrowTypeByte, y.D, y.Status));
        Assert.Equal((x.G, x.H, x.I, x.J, x.Premium, x.K), (y.G, y.H, y.I, y.J, y.Premium, y.K));
        Assert.Equal((x.A2, x.B2, x.C2, x.D2), (y.A2, y.B2, y.C2, y.D2));
        // 夹具那份:职业、等级、紧凑装备(槽 ≤ 11、升序)
        Assert.True(job == y.Job && level == y.Level, where + ":职业或等级不对 " + y.Job + "/" + y.Level);
        Assert.Equal(compact, y.Equips.Select(e => (e.Slot, e.ItemId)));
        // 没夹具那份:默认职业 0、等级 15、没有装备
        Assert.Equal((byte)0, x.Job);
        Assert.Equal((byte)15, x.Level);
        Assert.Empty(x.Equips);
    }

    /// <summary>
    /// 整窗关系:总数不变;登录窗口逐帧相同;角色列表窗口只有第一帧(0/2)按夹具字段不同;
    /// 选角窗口里 1/4 回包、许可表、背包、0/124、全部填充帧逐帧相同,多出来的帧恰是 <paramref name="newFrames"/>,位置紧贴 0/124 之前,顶替的是尾部的填充帧。
    /// </summary>
    private static void AssertWindowRelation(List<DecodedFrame> plain, List<DecodedFrame> fixture, byte job, byte level, (byte Slot, uint Item)[] compact, ushort[] newFrames)
    {
        Assert.Equal(WindowFrames, plain.Count);
        Assert.Equal(WindowFrames, fixture.Count);

        // 先钉住没夹具窗口的形状:1/4 回包、0/2 列表、0/5 许可、0/13 背包、0/124 进城完成,之后全是 0/900 填充
        int[] plainIds = plain.Skip(SelectFirst).Select(f => (int)f.Header.PacketId).ToArray();
        Assert.Equal(new[] { 4, 2, 5, 13, 124 }, plainIds.Take(5));
        Assert.All(plainIds.Skip(5), id => Assert.Equal(900, id));
        Assert.Equal(64, plainIds.Length);

        // 登录窗口与角色列表窗口的填充帧
        for (int i = 0; i < ListFrame; i++)
        {
            AssertSameFrame(plain[i], fixture[i], "登录窗口第 " + i + " 帧");
        }
        AssertListDiffersOnlyInTheFixtureFields(plain[ListFrame], fixture[ListFrame], job, level, compact, "角色列表窗口");
        for (int i = ListFrame + 1; i < SelectFirst; i++)
        {
            AssertSameFrame(plain[i], fixture[i], "角色列表窗口第 " + (i - ListFrame) + " 帧");
        }

        // 选角窗口:回包(任务表,不放装备)字节不变,0/2 列表按夹具字段不同,许可表、背包不变
        AssertSameFrame(plain[SelectFirst], fixture[SelectFirst], "选角回包 1/4");
        AssertListDiffersOnlyInTheFixtureFields(plain[SelectFirst + 1], fixture[SelectFirst + 1], job, level, compact, "选角窗口里的角色列表");
        AssertSameFrame(plain[SelectFirst + 2], fixture[SelectFirst + 2], "许可表 0/5");
        AssertSameFrame(plain[SelectFirst + 3], fixture[SelectFirst + 3], "背包 0/13");

        // 新帧:紧贴 0/124 之前,包号按先后
        int firstNew = SelectFirst + 4;
        for (int k = 0; k < newFrames.Length; k++)
        {
            Assert.Equal(0, (int)fixture[firstNew + k].Header.Class);
            Assert.Equal((int)newFrames[k], fixture[firstNew + k].Header.PacketId);
        }

        // 去掉新帧之后,其余全部与没夹具逐帧相同;没夹具那份尾部被顶替掉的恰是填充帧
        List<DecodedFrame> rest = fixture.Take(firstNew).Concat(fixture.Skip(firstNew + newFrames.Length)).ToList();
        Assert.Equal(WindowFrames - newFrames.Length, rest.Count);
        for (int i = firstNew; i < rest.Count; i++)
        {
            AssertSameFrame(plain[i], rest[i], "新帧之后第 " + (i - firstNew) + " 帧");
        }
        for (int i = rest.Count; i < WindowFrames; i++)
        {
            Assert.Equal(900, plain[i].Header.PacketId);
        }
    }

    [Theory]
    [InlineData("full", false)]
    [InlineData("job_level", false)]
    [InlineData("equips", false)]
    [InlineData("skills", false)]
    [InlineData("high_slot_equips", false)]
    [InlineData("full", true)]
    [InlineData("job_level", true)]
    [InlineData("equips", true)]
    [InlineData("skills", true)]
    [InlineData("high_slot_equips", true)]
    public async Task A_fixture_changes_only_the_first_character_fields_and_adds_only_its_own_frames_in_place_of_padding(string kind, bool strict)
    {
        (Action<FakeChannelScenario> apply, byte job, byte level, (byte Slot, uint Item)[] compact, ushort[] newFrames) = Kind(kind);

        List<DecodedFrame> plain = await EntryFramesAsync(null, strict);
        List<DecodedFrame> fixture = await EntryFramesAsync(apply, strict);

        AssertWindowRelation(plain, fixture, job, level, compact, newFrames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_the_full_fixture_the_new_frames_parse_back_to_the_configured_tree_and_equipment(bool strict)
    {
        (Action<FakeChannelScenario> apply, _, _, _, _) = Kind("full");

        List<DecodedFrame> frames = await EntryFramesAsync(apply, strict);
        DecodedFrame skills = frames[SelectFirst + 4];
        DecodedFrame view = frames[SelectFirst + 5];

        Assert.Equal(19, skills.Header.PacketId);
        Assert.True(SkillInfoParser.TryParse(skills.Payload, out SkillInfoNotice notice, out _));
        Assert.Equal((ushort)12, notice.PveRemainSp);
        Assert.Equal(new (int, int, int)[] { (0, 91, 5), (6, 93, 0), (198, 92, 1) }, notice.Pve.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));
        Assert.Equal(3, notice.Pvp.Entries.Count);
        Assert.False(notice.TreesEqual);

        Assert.Equal(2, view.Header.PacketId);
        Assert.True(UserInfoViewParser.TryParse(view.Payload, out UserInfoViewNotice self, out UserInfoViewStatus status), "自己的视图应当读得通: " + status);
        Assert.True(self.IsSelfView);
        Assert.Equal(new (int, uint)[] { (3, ItemB), (10, ItemA), (14, ItemC) }, self.DetailedEquips.Select(e => ((int)e.Slot, e.ItemId)));
        Assert.Equal(124, frames[SelectFirst + 6].Header.PacketId);
    }

    [Fact]
    public async Task The_select_reply_with_its_twenty_quest_slots_stays_byte_identical_under_any_fixture()
    {
        // 选角回包里 20 个 {0xFFFF, 0} 是进行中任务表而不是装备槽:夹具不往里放东西
        List<DecodedFrame> plain = await EntryFramesAsync(null, false);
        List<DecodedFrame> fixture = await EntryFramesAsync(Kind("full").Apply, false);

        Assert.Equal(4, plain[SelectFirst].Header.PacketId);
        Assert.Equal(plain[SelectFirst].Payload, fixture[SelectFirst].Payload);
        Assert.Equal(FakeWireCodec.BuildSelectCharacterOk(901, 1), plain[SelectFirst].Payload.Take(FakeWireCodec.BuildSelectCharacterOk(901, 1).Length).ToArray());
    }

    [Theory]
    [InlineData(FakeFaultMode.None)]
    [InlineData(FakeFaultMode.MidDisconnect)]
    [InlineData(FakeFaultMode.SettleIncomplete)]
    [InlineData(FakeFaultMode.MalformedReply)]
    public async Task The_faults_that_strike_after_the_select_window_leave_the_fixture_frames_in_place(FakeFaultMode fault)
    {
        (Action<FakeChannelScenario> apply, byte job, byte level, (byte Slot, uint Item)[] compact, ushort[] newFrames) = Kind("full");

        List<DecodedFrame> plain = await EntryFramesAsync(s => s.Fault = fault, false);
        List<DecodedFrame> fixture = await EntryFramesAsync(s =>
        {
            s.Fault = fault;
            apply(s);
        }, false);

        AssertWindowRelation(plain, fixture, job, level, compact, newFrames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_select_refused_fault_sends_no_fixture_frame_but_the_character_list_still_carries_the_fixture_fields(bool strict)
    {
        (Action<FakeChannelScenario> apply, byte job, byte level, (byte Slot, uint Item)[] compact, _) = Kind("full");

        List<DecodedFrame> frames = await RefusedFramesAsync(apply, strict);

        // 角色列表窗口(选角之前)照样带第一个角色的职业、等级与紧凑装备
        UserInfoEntry entry = ListEntry(frames[ListFrame]);
        Assert.Equal(job, entry.Job);
        Assert.Equal(level, entry.Level);
        Assert.Equal(compact, entry.Equips.Select(e => (e.Slot, e.ItemId)));
        // 选角被拒的窗口:1/4 失败回包 + 63 个填充帧,没有 0/19、没有自己的视图
        int[] ids = frames.Skip(SelectFirst).Select(f => (int)f.Header.PacketId).ToArray();
        Assert.Equal(64, ids.Length);
        Assert.Equal(4, ids[0]);
        Assert.All(ids.Skip(1), id => Assert.Equal(900, id));
        Assert.DoesNotContain(frames.Skip(SelectFirst), f => f.Header.PacketId == 19);
        Assert.DoesNotContain(frames.Skip(SelectFirst), f => f.Header.PacketId == 2);
    }

    private static async Task<List<DecodedFrame>> RefusedFramesAsync(Action<FakeChannelScenario> apply, bool strict)
    {
        if (strict)
        {
            using var rig = new StrictRig(s =>
            {
                s.Fault = FakeFaultMode.SelectRefused;
                apply(s);
            });
            FakeProtocolClient strictClient = await rig.LoginAsync();
            await strictClient.SendAndWaitAsync(8, null, 12);
            await strictClient.SendAndWaitAsync(4, null, 64);
            Assert.Equal(0, await strictClient.ReadForAsync(250));
            return strictClient.Frames.ToList();
        }

        var scenario = new FakeChannelScenario { Fault = FakeFaultMode.SelectRefused };
        apply(scenario);
        using var server = new FakeGameChannelServer(scenario);
        using FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(server.Port);
        await client.LoginAsync();
        Assert.True(await client.WaitOuterFramesAsync(1 + 8));
        await client.SendAndWaitAsync(8, null, 12);
        await client.SendAndWaitAsync(4, null, 64);
        Assert.Equal(0, await client.ReadForAsync(250));
        return client.Frames.ToList();
    }

    [Fact]
    public async Task A_scenario_without_any_character_still_gets_the_plain_entry_window_and_no_fixture_frame()
    {
        List<DecodedFrame> frames = await EntryFramesAsync(s => s.Characters.Clear(), false);

        Assert.Equal(WindowFrames, frames.Count);
        int[] ids = frames.Skip(SelectFirst).Select(f => (int)f.Header.PacketId).ToArray();
        Assert.Equal(new[] { 4, 2, 5, 13, 124 }, ids.Take(5));
        Assert.All(ids.Skip(5), id => Assert.Equal(900, id));
        Assert.True(UserInfoParser.TryParse(frames[SelectFirst + 1].Payload, out UserInfoNotice notice));
        Assert.Empty(notice.Entries);
    }

    [Fact]
    public async Task The_fixture_frames_belong_to_the_first_character_even_when_the_scenario_lists_a_second_one()
    {
        // 命令行造的剧本只有一个角色;这里直接用场景接口再加一个,看窗口里的夹具帧认的是第一个角色(选角处理一律用第一个角色的号)
        // 夹具在第一个角色上、第二个角色什么也没给:窗口里照样有第一个角色的 0/19 与自己的视图,角色列表两条,第二条保持默认字段
        List<DecodedFrame> onFirst = await EntryFramesAsync(s =>
        {
            Kind("full").Apply(s);
            s.Characters.Add(new FakeCharacterDef { Uid = 902, Name = "Hero902", Job = 1 });
        }, false);

        Assert.Equal(WindowFrames, onFirst.Count);
        Assert.Equal(new[] { 4, 2, 5, 13, 19, 2, 124 }, onFirst.Skip(SelectFirst).Take(7).Select(f => (int)f.Header.PacketId));
        Assert.True(SkillInfoParser.TryParse(onFirst[SelectFirst + 4].Payload, out SkillInfoNotice skills, out _));
        Assert.Equal(new (int, int, int)[] { (0, 91, 5), (6, 93, 0), (198, 92, 1) }, skills.Pve.Entries.Select(e => ((int)e.Slot, (int)e.SkillId, (int)e.Level)));
        Assert.True(UserInfoViewParser.TryParse(onFirst[SelectFirst + 5].Payload, out UserInfoViewNotice view, out _));
        Assert.Equal(new (int, uint)[] { (3, ItemB), (10, ItemA), (14, ItemC) }, view.DetailedEquips.Select(e => ((int)e.Slot, e.ItemId)));
        Assert.True(UserInfoParser.TryParse(onFirst[SelectFirst + 1].Payload, out UserInfoNotice list));
        Assert.Equal(2, list.Entries.Count);
        Assert.Equal(new[] { (byte)2, (byte)1 }, list.Entries.Select(e => e.Job));
        Assert.Equal(new[] { (byte)70, (byte)15 }, list.Entries.Select(e => e.Level));
        Assert.Equal(new (byte, uint)[] { (3, ItemB), (10, ItemA) }, list.Entries[0].Equips.Select(e => (e.Slot, e.ItemId)));
        Assert.Empty(list.Entries[1].Equips);

        // 夹具只在第二个角色上:第一个角色没有任何夹具字段,窗口里就没有新帧(第二个角色的字段只出现在角色列表的第二条里)
        List<DecodedFrame> onSecond = await EntryFramesAsync(s =>
        {
            var second = new FakeCharacterDef { Uid = 902, Name = "Hero902", Job = 1 };
            second.Equips.Add(E(10, ItemA));
            second.Skills.Add(K(0, 91, 5));
            s.Characters.Add(second);
        }, false);

        Assert.Equal(WindowFrames, onSecond.Count);
        int[] ids = onSecond.Skip(SelectFirst).Select(f => (int)f.Header.PacketId).ToArray();
        Assert.Equal(new[] { 4, 2, 5, 13, 124 }, ids.Take(5));
        Assert.All(ids.Skip(5), id => Assert.Equal(900, id));
        Assert.True(UserInfoParser.TryParse(onSecond[SelectFirst + 1].Payload, out UserInfoNotice listSecond));
        Assert.Equal(2, listSecond.Entries.Count);
        Assert.Empty(listSecond.Entries[0].Equips);
        Assert.Equal(new (byte, uint)[] { (10, ItemA) }, listSecond.Entries[1].Equips.Select(e => (e.Slot, e.ItemId)));
    }

    [Fact]
    public async Task The_noti2_return_resends_the_character_list_with_the_same_first_character_fixture_fields()
    {
        (Action<FakeChannelScenario> apply, byte job, byte level, (byte Slot, uint Item)[] compact, _) = Kind("full");
        var scenario = new FakeChannelScenario { ReturnSignal = FakeReturnSignalMode.Noti2 };
        apply(scenario);
        using var server = new FakeGameChannelServer(scenario);
        using FakeProtocolClient client = await FakeProtocolClient.ConnectAsync(server.Port);
        await client.LoginAsync();
        Assert.True(await client.WaitOuterFramesAsync(1 + 8));
        await client.SendAndWaitAsync(8, null, 12);
        await client.SendAndWaitAsync(4, null, 64);
        await client.SendAndWaitAsync(15, null, 1);
        await client.SendAndWaitAsync(16, null, 2);
        await client.SendAndWaitAsync(42, OnlineCombatPayloads.BuildKill(9100), 1);
        await client.SendAndWaitAsync(42, OnlineCombatPayloads.BuildKill(9101), 2);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        await client.SendAndWaitAsync(72, null, 1);
        await client.SendAndWaitAsync(73, null, 1);
        await client.SendAsync(74);
        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 2);

        // 回城用的 0/2 模式 2 是最后一个能读成角色列表的 0/2 帧(自己的视图是模式 1,不会被当成列表)
        List<UserInfoEntry> lists = new();
        foreach (DecodedFrame f in client.FramesOf(PacketClass.Noti, 2))
        {
            if (UserInfoParser.TryParse(f.Payload, out UserInfoNotice n, out _))
            {
                lists.Add(Assert.Single(n.Entries));
            }
        }
        Assert.Equal(3, lists.Count);          // 角色列表窗口一份、选角窗口一份、回城一份
        UserInfoEntry returned = lists[lists.Count - 1];
        Assert.Equal(job, returned.Job);
        Assert.Equal(level, returned.Level);
        Assert.Equal(compact, returned.Equips.Select(e => (e.Slot, e.ItemId)));
    }

    // ---------------------------------------------------------------- 严格模式整局

    private static async Task<(List<string> Trace, string[] Log)> StrictTourAsync(Action<FakeChannelScenario> apply)
    {
        var trace = new List<string>();
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(2)(s);
            apply?.Invoke(s);
        });

        void Mark(string step, FakeProtocolClient c) => trace.Add(step + " outer=" + c.OuterFrames + " state=" + rig.Server.GetUserState(0));

        FakeProtocolClient client = await rig.TownAsync();
        Mark("town", client);
        await client.SendAndWaitAsync(38, TownAreaPayloads.BuildSetUserArea(1, 0, 400, 300), 2);
        Mark("area", client);
        await rig.EnterDungeonAsync(client);
        Mark("dungeon", client);
        await rig.SendRoomLoadedAsync(client);
        await rig.KillAllAsync(client, new[] { 9100, 9101 });
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(1, 0), 1);
        await rig.KillAllAsync(client, new[] { 9200, 9201 }, clearNoticeAtEnd: true);
        Mark("cleared", client);
        await client.SendAndWaitAsync(49, OnlineCombatPayloads.BuildSettlement(), 2);
        await client.SendAndWaitAsync(75, new byte[] { 1, 2 }, 3);
        Mark("settled", client);
        await rig.EnterDungeonAsync(client);
        await client.SendAndWaitAsync(45, null, 5);
        Mark("gave_up", client);
        Assert.Equal(0, await client.ReadForAsync(120));
        return (trace, rig.Server.StrictLog.ToArray());
    }

    [Fact]
    public async Task Strict_mode_with_the_full_fixture_walks_the_same_states_and_logs_the_same_events_as_without_it()
    {
        (List<string> plainTrace, string[] plainLog) = await StrictTourAsync(null);
        (List<string> fixtureTrace, string[] fixtureLog) = await StrictTourAsync(Kind("full").Apply);

        // 每一步之后的外层帧数与用户状态逐步相同(新帧顶替填充帧,总数没变),日志逐行相同(没有新事件名)
        Assert.Equal(plainTrace, fixtureTrace);
        Assert.Equal(plainLog, fixtureLog);
        Assert.Contains("town outer=85 state=3", plainTrace);
        Assert.Contains("DNF_NETFAKE strict event=select_character from=2 state=3", fixtureLog);
        Assert.DoesNotContain(fixtureLog, line => line.Contains("fixture", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_strict_state_gate_still_holds_with_the_full_fixture()
    {
        using var rig = new StrictRig(s =>
        {
            StrictRig.Corridor(2)(s);
            Kind("full").Apply(s);
        });
        FakeProtocolClient client = await rig.TownAsync();

        // 城镇(状态 3)里:换房命令回拒绝码 19,选副本命令被静默忽略;然后正常开始游戏进副本(状态 5)
        Assert.Equal(3, rig.Server.GetUserState(0));
        await client.SendAndWaitAsync(48, StrictRig.MovePayload(0, 0), 1);
        await rig.AssertIgnoredAsync(client, 16, StrictRig.SelectDungeonPayload(), "select_dungeon_ignored");
        await rig.EnterDungeonAsync(client);
        Assert.Equal(5, rig.Server.GetUserState(0));
        Assert.Equal(1, rig.Server.StrictEventCount("move_room_refused_19"));
        Assert.Equal(1, rig.Server.StrictEventCount("select_dungeon_ignored"));
    }
}
