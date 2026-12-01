using System.IO.Compression;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.NetFake;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-3 D3:放弃回城之后的"返回区域"核对(日志 <c>DNF_ONLINE stage=dungeon event=return area=match|mismatch|unknown</c>)。
/// 真服放弃之后不推 0/23(回城串是 0/9、0/24、0/3、0/36、0/2),以前没有 0/23 就一律 unknown;现在没有 0/23 时改用 0/24 头部的村/区核对,
/// 这样真服上这一行就是 B7"本地城镇/区域号 = 服务端村/区号"恒等映射的免费核对。
/// 期望值都是手算的:图册 <c>AtlasWith(1, 1, 2)</c> 只登记了 1 号城镇的 1、2 号区域(恒等映射),返回位置缺省 (1,1) 映射成线上 1/1。
/// </summary>
public sealed class OnlineReturnAreaClassifyTests
{
    private const string P = "DNF_ONLINE stage=dungeon ";
    private const string ReturnPrefix = P + "event=return area=";

    private static UserAreaNotice UserArea(int village, int area)
    {
        Assert.True(TownAreaPayloads.TryParseUserArea(UserAreaBytes((byte)village, (byte)area), out UserAreaNotice notice));
        return notice;
    }

    private static AreaUsersNotice AreaUsers(int village, int area)
    {
        Assert.True(TownAreaPayloads.TryParseAreaUsers(AreaUsersBytes((byte)village, (byte)area), out AreaUsersNotice notice));
        return notice;
    }

    // ───────────────────────── 纯函数:四种信号组合 × 期望位置 ─────────────────────────

    // 列:0/23 的村、区(-1 = 没有 0/23);0/24 的村、区(-1 = 没有 0/24);期望位置的城镇、区域;是否有图册;期望结果
    [Theory]
    // ① 有 0/23:与 0/24 无关,只看 0/23(与此前的行为一致)
    [InlineData(1, 1, -1, -1, 1, 1, true, "match")]
    [InlineData(1, 2, -1, -1, 1, 1, true, "mismatch")]
    [InlineData(1, 1, 9, 9, 1, 1, true, "match")]          // 0/24 对不上也不管:0/23 优先
    [InlineData(9, 9, 1, 1, 1, 1, true, "mismatch")]       // 0/24 对得上也不管:0/23 优先
    // ② 没有 0/23、有 0/24 且吻合
    [InlineData(-1, -1, 1, 1, 1, 1, true, "match")]
    [InlineData(-1, -1, 1, 2, 1, 2, true, "match")]
    [InlineData(-1, -1, 0, 0, 0, 0, false, "match")]       // 无图册:0 是合法边界
    [InlineData(-1, -1, 255, 255, 255, 255, false, "match")]   // 无图册:255 也是
    // ③ 没有 0/23、有 0/24 但对不上:村不同、区不同、都不同
    [InlineData(-1, -1, 2, 1, 1, 1, true, "mismatch")]
    [InlineData(-1, -1, 1, 2, 1, 1, true, "mismatch")]
    [InlineData(-1, -1, 2, 2, 1, 1, true, "mismatch")]
    [InlineData(-1, -1, 3, 7, 1, 1, false, "mismatch")]
    [InlineData(-1, -1, 2, 1, 1, 1, false, "mismatch")]    // 无图册:村不同、区相同——要村与区都对上才算对上(不是"区对上就行")
    [InlineData(-1, -1, 1, 2, 1, 1, false, "mismatch")]    // 无图册:村相同、区不同(不是"村对上就行")
    // ④ 两种信号都没有:unknown
    [InlineData(-1, -1, -1, -1, 1, 1, true, "unknown")]
    [InlineData(-1, -1, -1, -1, 1, 1, false, "unknown")]
    // 有信号但没有可比的期望:unknown(返回位置映射不出服务端编号:图册里没登记 1 号城镇的 9 号区域;无图册时越界不截断成 byte 去碰巧对上)
    [InlineData(-1, -1, 1, 9, 1, 9, true, "unknown")]
    [InlineData(-1, -1, 44, 1, 300, 1, false, "unknown")]   // 300 截断成 byte 是 44,与 0/24 的 44 凑巧相同,但越界必须是 unknown
    [InlineData(-1, -1, 1, 255, 1, -1, false, "unknown")]
    [InlineData(-1, -1, 1, 0, 1, 256, false, "unknown")]
    [InlineData(-1, -1, 0, 1, 256, 1, false, "unknown")]    // 城镇号 256 截断成 byte 是 0,与 0/24 的 0 凑巧相同,但上边界过一位也必须是 unknown
    [InlineData(-1, -1, 255, 1, -1, 1, false, "unknown")]
    public void The_return_area_is_judged_by_0_23_first_then_by_the_0_24_header(
        int userVillage, int userArea, int usersVillage, int usersArea, int town, int area, bool useAtlas, string expected)
    {
        UserAreaNotice ua = userVillage < 0 ? null : UserArea(userVillage, userArea);
        AreaUsersNotice au = usersVillage < 0 ? null : AreaUsers(usersVillage, usersArea);

        string actual = OnlineDungeonFlowController.ClassifyReturnArea(ua, au, new TownPlace(town, area), useAtlas ? AtlasWith(1, 1, 2) : null);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_configured_return_place_every_signal_combination_is_unknown(bool useAtlas)
    {
        TownAtlas atlas = useAtlas ? AtlasWith(1, 1, 2) : null;

        Assert.Equal("unknown", OnlineDungeonFlowController.ClassifyReturnArea(UserArea(1, 1), AreaUsers(1, 1), null, atlas));
        Assert.Equal("unknown", OnlineDungeonFlowController.ClassifyReturnArea(UserArea(1, 1), null, null, atlas));
        Assert.Equal("unknown", OnlineDungeonFlowController.ClassifyReturnArea(null, AreaUsers(1, 1), null, atlas));
        Assert.Equal("unknown", OnlineDungeonFlowController.ClassifyReturnArea(null, null, null, atlas));
    }

    [Fact]
    public void Mismatch_and_unknown_stay_distinguishable_when_only_the_0_24_is_there()
    {
        // 有信息而对不上 = mismatch;没有信息 = unknown;两者不能混
        string mismatch = OnlineDungeonFlowController.ClassifyReturnArea(null, AreaUsers(2, 2), new TownPlace(1, 1), AtlasWith(1, 1, 2));
        string unknown = OnlineDungeonFlowController.ClassifyReturnArea(null, null, new TownPlace(1, 1), AtlasWith(1, 1, 2));

        Assert.Equal("mismatch", mismatch);
        Assert.Equal("unknown", unknown);
        Assert.NotEqual(mismatch, unknown);
    }

    // ───────────────────────── 控制器:合成的"放弃串"与"带 0/23 的回城串" ─────────────────────────

    private static OnlineDungeonCombatOptions GiveUpOptions()
    {
        return new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            GiveUpTimeout = TimeSpan.FromMilliseconds(5000),
            SettlementTimeout = TimeSpan.FromSeconds(30),
        };
    }

    private static byte[] Zlib(byte[] plain)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(plain, 0, plain.Length);
        }
        return ms.ToArray();
    }

    /// <summary>真服放弃之后的五个帧(没有 0/23):0/9、0/24、0/3、0/36、0/2;载荷是可识别的合成字节,0/24 用传进来的。</summary>
    private static CombatKit.ServerFrame[] GiveUpString(byte[] payload24)
    {
        return new[]
        {
            new CombatKit.ServerFrame(CombatKit.Noti, 9, Zlib(GatewayTestSupport.Pattern(6, 0x31, 3))),
            new CombatKit.ServerFrame(CombatKit.Noti, TownAreaPayloads.AreaUsersPacketId, payload24),
            new CombatKit.ServerFrame(CombatKit.Noti, 3, GatewayTestSupport.Pattern(8, 0x41, 5)),
            new CombatKit.ServerFrame(CombatKit.Noti, 36, GatewayTestSupport.Pattern(12, 0x51, 7)),
            new CombatKit.ServerFrame(CombatKit.Noti, 2, Zlib(GatewayTestSupport.Pattern(46, 0x61, 1))),
        };
    }

    /// <summary>带 0/23 的回城串:0/23、0/24(两者内容可以各给各的)。</summary>
    private static CombatKit.ServerFrame[] StringWith0_23(byte[] payload23, byte[] payload24)
    {
        return new[]
        {
            new CombatKit.ServerFrame(CombatKit.Noti, TownAreaPayloads.UserAreaPacketId, payload23),
            new CombatKit.ServerFrame(CombatKit.Noti, TownAreaPayloads.AreaUsersPacketId, payload24),
        };
    }

    /// <summary>进了单房间副本、玩家放弃回城、服务端回 <paramref name="reply"/>;返回日志里的"返回区域"行(必须恰好一条)。</summary>
    private static string GiveUpAndReadReturnLine(CombatKit.ServerFrame[] reply)
    {
        using var rig = new Rig(o =>
        {
            o.ReturnPlace = new TownPlace(1, 1);
            o.Atlas = AtlasWith(1, 1, 2);
            o.CombatOptions = GiveUpOptions();
        });
        ServeRoomDungeon(rig, 2, _ => reply);
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        string[] logs = rig.Logs();
        Assert.Contains(P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1 confirmed=true belief=in", logs);
        string[] returns = logs.Where(l => l.StartsWith(ReturnPrefix, StringComparison.Ordinal)).ToArray();
        return Assert.Single(returns);
    }

    [Theory]
    [InlineData(1, 1, "match")]        // 0/24 头部 1/1 = 返回位置 (1,1) 的线上编号 1/1:恒等映射成立
    [InlineData(1, 2, "mismatch")]     // 区不同
    [InlineData(2, 1, "mismatch")]     // 村不同
    public void The_real_give_up_string_without_0_23_is_judged_by_the_0_24_header(int village, int area, string expected)
    {
        string line = GiveUpAndReadReturnLine(GiveUpString(AreaUsersBytes((byte)village, (byte)area)));

        Assert.Equal(ReturnPrefix + expected, line);
    }

    [Fact]
    public void The_real_give_up_string_with_an_unreadable_0_24_is_still_unknown()
    {
        // 25 字节、声明 3 条记录却只有 21 字节:读不下来;回城判据靠"见过 0/24 与 0/2"成立,但没有任何可比的区域信息
        byte[] unreadable = new NoticePayloadBuilder().U8(1).U8(1).U16(3).Raw(GatewayTestSupport.Pattern(21, 0x71, 1)).ToArray();
        Assert.False(TownAreaPayloads.TryParseAreaUsers(unreadable, out _));

        string line = GiveUpAndReadReturnLine(GiveUpString(unreadable));

        Assert.Equal(ReturnPrefix + "unknown", line);
    }

    /// <summary>
    /// 控制器造战斗跑器时把战斗选项克隆一份,校准开关(S-3 C)跟着克隆过去:开着,放弃回城的网络日志里有回城串校准行(五个包都见到、按次序);
    /// 关着(缺省)一行 calib 也没有。毫秒是真秒表读数,不断言具体值,只断言行的形状。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_flow_hands_the_calibration_switch_to_the_combat_it_runs(bool calibration)
    {
        var net = new List<string>();
        using var rig = new Rig(o =>
        {
            o.ReturnPlace = new TownPlace(1, 1);
            o.Atlas = AtlasWith(1, 1, 2);
            o.CombatOptions = GiveUpOptions();
            o.CombatOptions.CalibrationLog = calibration;
            o.NetLog = line =>
            {
                lock (net)
                {
                    net.Add(line);
                }
            };
        });
        ServeRoomDungeon(rig, 2, _ => GiveUpString(AreaUsersBytes(1, 1)));
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        string[] calib;
        lock (net)
        {
            calib = net.Where(l => l.StartsWith("DNF_NET stage=combat calib ", StringComparison.Ordinal)).ToArray();
        }
        if (calibration)
        {
            string line = Assert.Single(calib, l => l.StartsWith("DNF_NET stage=combat calib return ", StringComparison.Ordinal));
            Assert.Matches(@"^DNF_NET stage=combat calib return seen=5 complete=true inorder=true order=9>24>3>36>2 ms9=[0-9]+ ms24=[0-9]+ ms3=[0-9]+ ms36=[0-9]+ ms2=[0-9]+$", line);
        }
        else
        {
            Assert.Empty(calib);
        }
    }

    [Theory]
    [InlineData(1, 1, 9, 9, "match")]      // 0/23 对得上,0/24 对不上:以 0/23 为准
    [InlineData(9, 9, 1, 1, "mismatch")]   // 0/23 对不上,0/24 对得上:以 0/23 为准
    [InlineData(1, 1, 1, 1, "match")]
    public void A_return_string_with_0_23_is_judged_by_the_0_23_alone(int userVillage, int userArea, int usersVillage, int usersArea, string expected)
    {
        string line = GiveUpAndReadReturnLine(StringWith0_23(
            UserAreaBytes((byte)userVillage, (byte)userArea),
            AreaUsersBytes((byte)usersVillage, (byte)usersArea)));

        Assert.Equal(ReturnPrefix + expected, line);
    }

    // ───────────────────────── 严格假服端到端:真回环 TCP,放弃串没有 0/23 ─────────────────────────

    [Fact]
    public void On_the_strict_fake_server_the_give_up_string_has_no_0_23_and_the_area_still_matches_through_the_0_24_header()
    {
        // 严格假服的放弃回城应答是 0/9、0/24、0/3、0/36、0/2(没有 0/23);0/24 头部是假服的城镇 1 / 区域 0,
        // 与测试台配的返回位置 (1,0) 的线上编号 1/0 一致(恒等映射):以前这里写 area=unknown,现在是 match。
        using var rig = new LeavePathRig(LeavePathRig.StrictScenario(), new LeavePathRigOptions());

        rig.PumpUntil(() => rig.InDungeon, "进入联网副本并处在战斗阶段");
        rig.DriveGame = false;
        int giveUpsBefore = rig.Flow.GiveUps;
        Assert.True(rig.Flow.ToggleMenu());
        rig.Flow.Menu.ChooseNumber(2);                  // 第 2 行 = 放弃回城
        rig.PumpUntil(() => rig.InTown && rig.Flow.GiveUps == giveUpsBefore + 1, "放弃回城后回到城镇");

        Assert.Equal(3, rig.ServerState);               // 服务端回到城镇
        Assert.Equal(1, rig.Server.StrictEventCount("give_up"));
        Assert.True(rig.LogContains(ReturnPrefix + "match"), rig.Diagnostics());
        Assert.False(rig.LogContains(ReturnPrefix + "unknown"), rig.Diagnostics());
    }
}
