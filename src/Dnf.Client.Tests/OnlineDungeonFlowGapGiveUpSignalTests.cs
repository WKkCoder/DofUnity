using System.IO.Compression;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;

namespace Dnf.Client.Tests;

/// <summary>
/// r22-giveup-signal 的宿主层核对:真服放弃之后推来的是 0/9、0/24、0/3、0/36、0/2(没有 0/23),战斗层现在把它判成"放弃回城成功"
/// (<c>GaveUp</c>,但没见过 0/23,所以用户区快照为 null)。宿主这一侧要做的事本来就合理:照样按"放弃回城"走完(计一次放弃、不是失败、离场原因 GaveUp),
/// 并且没有超时提示;返回区域的判定原先拿不到 0/23 就是 unknown,S-3 D3 之后改用 0/24 头部的村/区核对(0/24 也读不下来才是 unknown)。
/// 凑不成判据的窗口(缺 0/24 或缺 0/2)仍然是老样子:等满放弃超时、离场原因 Timeout;
/// 但 S-1 之后不再本地假装回城(原先是回城镇并亮超时提示),改为未确认收场:关连接、回登录页(日志 confirmed=false belief=in)。
/// 既有的超时用例改写后放在 <see cref="OnlineDungeonFlowGapCombatTests"/> 里。
/// </summary>
public sealed class OnlineDungeonFlowGapGiveUpSignalTests
{
    private const string P = "DNF_ONLINE stage=dungeon ";

    private static string[] Reasons(GameFlow flow)
    {
        return flow.History.Select(h => h.Reason).ToArray();
    }

    private static OnlineDungeonCombatOptions GiveUpOptions(int giveUpTimeoutMs)
    {
        return new OnlineDungeonCombatOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            GiveUpTimeout = TimeSpan.FromMilliseconds(giveUpTimeoutMs),
            SettlementTimeout = TimeSpan.FromSeconds(30),
        };
    }

    private static string[] EnteredLogs()
    {
        // 进副本成功、单房间(2 只怪全对上)的三行起手日志(同 OnlineDungeonFlowGapCombatTests)
        return new[]
        {
            P + "event=select outcome=enter difficulty=0 max=3",
            P + "event=enter areakind=unknown entrance=true difficulty=0",
            P + "event=room status=Ready multi=off spawned=2 expected=2 rooms=1",
        };
    }

    /// <summary>能读下来的 0/24:村 3、区 7、0 条记录(宿主层不关心里面的内容)。</summary>
    private static byte[] ParseableAreaUsers()
    {
        byte[] payload = AreaUsersBytes(3, 7);
        Assert.True(TownAreaPayloads.TryParseAreaUsers(payload, out _));
        return payload;
    }

    /// <summary>25 字节、按"4 + 8n"读不下来的 0/24:声明 3 条记录要 24 字节,头之后只剩 21 字节。</summary>
    private static byte[] UnparseableAreaUsers()
    {
        byte[] payload = new NoticePayloadBuilder().U8(3).U8(7).U16(3).Raw(GatewayTestSupport.Pattern(21, 0x71, 1)).ToArray();
        Assert.Equal(25, payload.Length);
        Assert.False(TownAreaPayloads.TryParseAreaUsers(payload, out _));
        return payload;
    }

    /// <summary>包号 2、9 属于压缩包号集合:线上载荷是 zlib 流,假会话解码时会解开,所以这两个帧的载荷要先压一下。</summary>
    private static byte[] Zlib(byte[] plain)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(plain, 0, plain.Length);
        }
        return ms.ToArray();
    }

    /// <summary>真服放弃之后的五个帧,按到达顺序(主机层的假网络会话直接交付明文帧,不需要信封;载荷是可识别的合成字节)。</summary>
    private static CombatKit.ServerFrame[] RealWindow(byte[] payload24, bool without24 = false, bool without2 = false)
    {
        var frames = new List<CombatKit.ServerFrame>
        {
            new CombatKit.ServerFrame(CombatKit.Noti, 9, Zlib(GatewayTestSupport.Pattern(6, 0x31, 3))),
        };
        if (!without24)
        {
            frames.Add(new CombatKit.ServerFrame(CombatKit.Noti, TownAreaPayloads.AreaUsersPacketId, payload24));
        }
        frames.Add(new CombatKit.ServerFrame(CombatKit.Noti, 3, GatewayTestSupport.Pattern(8, 0x41, 5)));
        frames.Add(new CombatKit.ServerFrame(CombatKit.Noti, 36, GatewayTestSupport.Pattern(12, 0x51, 7)));
        if (!without2)
        {
            frames.Add(new CombatKit.ServerFrame(CombatKit.Noti, 2, Zlib(GatewayTestSupport.Pattern(46, 0x61, 1))));
        }
        return frames.ToArray();
    }

    [Theory]
    // S-3 D3 之前:没有 0/23 就没有可比的区域,一律 unknown;现在没有 0/23 时改用 0/24 头部的村/区(这里恒为 3/7)核对,读不下来才是 unknown
    // 图册版:返回位置 (1,1) 映射成线上 village/area = 1/1;3/7 对不上:mismatch
    [InlineData(true, 1, 1, false, "mismatch")]
    // 0/24 读不下来:两种信号都没有,仍是 unknown
    [InlineData(true, 1, 1, true, "unknown")]
    // 无图册版:直接比城镇号/区域号;(1,1)、(255,255) 都与 3/7 对不上:mismatch
    [InlineData(false, 1, 1, false, "mismatch")]
    [InlineData(false, 0, 0, true, "unknown")]
    [InlineData(false, 255, 255, false, "mismatch")]
    public void Giving_up_on_the_real_server_window_without_0_23_returns_to_town_classifying_the_area_by_the_0_24_header_and_no_timeout_notice(
        bool useAtlas, int town, int area, bool unparseable24, string expectedAreaTag)
    {
        // 保护:战斗层判回城成功(GaveUp,UserArea 为 null)时,宿主按"放弃回城"收尾:
        // 离场原因 GaveUp、返回区域按 0/24 头部的村/区核对(S-3 D3;读不下来才是 unknown)、计一次放弃(不是失败)、不亮超时提示、只放权一次。
        // 0/24 读不读得下来不影响回城判据:判据只看"见到过"。
        byte[] payload24 = unparseable24 ? UnparseableAreaUsers() : ParseableAreaUsers();
        using var rig = new Rig(o =>
        {
            o.ReturnPlace = new TownPlace(town, area);
            o.Atlas = useAtlas ? AtlasWith(1, 1, 2) : null;
            o.CombatOptions = GiveUpOptions(5000);
        });
        ServeRoomDungeon(rig, 2, _ => RealWindow(payload24));
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        rig.Ctrl.RequestGiveUpDungeon();
        Assert.Equal(OnlineDungeonFlowPhase.GivingUp, rig.Ctrl.Phase);
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        string[] expected = EnteredLogs().Concat(new[]
        {
            P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1 confirmed=true belief=in",
            P + "event=return area=" + expectedAreaTag,
        }).ToArray();
        Assert.Equal(expected, rig.Logs());
        Assert.Equal(GameStage.Town, rig.Flow.Stage);
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        Assert.Equal("online giveup", Reasons(rig.Flow).Last());
        Assert.Equal(1, rig.Port.LeaveExclusiveCalls);
        Assert.Equal(0, rig.Disconnects);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Fact]
    public void Giving_up_without_a_configured_return_place_on_the_real_window_is_also_unknown_and_quiet()
    {
        using var rig = new Rig(o =>
        {
            o.ReturnPlace = null;
            o.CombatOptions = GiveUpOptions(5000);
        });
        ServeRoomDungeon(rig, 2, _ => RealWindow(ParseableAreaUsers()));
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpUntil(() => rig.Flow.Stage == GameStage.Town && rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        string[] expected = EnteredLogs().Concat(new[]
        {
            P + "event=leave reason=GaveUp reported=0 dropped=0 rooms=1 confirmed=true belief=in",
            P + "event=return area=unknown",
        }).ToArray();
        Assert.Equal(expected, rig.Logs());
        Assert.Equal(1, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_window_missing_the_0_24_or_the_0_2_still_times_out_and_ends_unconfirmed(bool without24, bool without2)
    {
        // 保护:凑不成判据((0/23 且 0/24)或(0/24 且 0/2))的窗口没有被误判成回城——照旧等满放弃超时,离场原因 Timeout。
        // S-1 改写:超时不再回城镇(也不亮超时提示、不写返回区域行),改为未确认收场(confirmed=false belief=in,通知宿主关连接、回登录页)。
        int unconfirmed = 0;
        using var rig = new Rig(o =>
        {
            o.ReturnPlace = new TownPlace(ReturnTownId, ReturnAreaId);
            o.TransientNoticeDurationMs = 1;
            o.CombatOptions = GiveUpOptions(150);
            o.OnLeaveUnconfirmed = () => Interlocked.Increment(ref unconfirmed);
        });
        ServeRoomDungeon(rig, 2, _ => RealWindow(ParseableAreaUsers(), without24, without2));
        rig.Start();
        rig.ConfirmSelected();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.InDungeon);

        rig.Ctrl.RequestGiveUpDungeon();
        rig.PumpUntil(() => rig.Ctrl.Phase == OnlineDungeonFlowPhase.Idle);

        string[] expected = EnteredLogs().Concat(new[]
        {
            P + "event=leave reason=Timeout reported=0 dropped=0 rooms=1 confirmed=false belief=in",
        }).ToArray();
        Assert.Equal(expected, rig.Logs());
        Assert.Equal(1, unconfirmed);
        Assert.Equal(GameStage.Dungeon, rig.Flow.Stage);
        Assert.Equal(0, rig.Flow.GiveUps);
        Assert.Equal(0, rig.Flow.Failures);
        Assert.Null(rig.Ctrl.ActiveNotice);
    }
}
