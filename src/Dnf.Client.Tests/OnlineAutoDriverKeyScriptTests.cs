using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineDungeonFlowGapKit;
using static Dnf.Client.Tests.OnlineDungeonFlowGapR4Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// V2a:无人值守驱动 <see cref="OnlineAutoDriver"/> 怎么把选项里的按键时间表(<c>-dnfonlineauto-keys</c>,缺省关)交给它造的房间自动机,
/// 以及回执 <c>DNF_ONLINE_AUTO keys items=&lt;n&gt;</c>(每造一个机器人打一次、只写项数)。
/// 真 <see cref="GameFlow"/> + 真 <see cref="OnlineDungeonFlowController"/>(探针端口、逻辑时钟)+ 真联网房间局(<see cref="HostedRoomRun"/>)+ 真 <see cref="HostedRoomBot"/>,
/// 每帧的调用顺序与宿主一致(进副本控制器 → 驱动 → 流程),与 <c>OnlineAutoDriverBoundTests</c> 同一套接线;全部是合成数据,不联网。
/// 选项怎么解析、护栏怎么拒在 <c>OnlineAutoOptionsKeysTests</c>;机器人在窗口里怎么听时间表在 <c>HostedRoomBotKeyScriptTests</c>。
/// </summary>
public sealed class OnlineAutoDriverKeyScriptTests
{
    private const long FrameMs = 20;
    private const string Receipt = "DNF_ONLINE_AUTO keys items=";
    private const string Schedule = "5:none,5.2:a,6.4:jump,6.8:attack,8:none";

    private sealed class KeyRig : IDisposable
    {
        private readonly object _sync = new object();
        private readonly List<string> _lines = new List<string>();

        public Rig4 Rig { get; }
        public OnlineAutoDriver Driver { get; }

        public KeyRig(OnlineAutoOptions options)
        {
            // 与 OnlineAutoDriverBoundTests.BoundRig 同:回城窗口按真实时间算,放宽到 20 秒只去掉满载机器上的偶发假失败;本文件的用例都不走到回城
            Rig = new Rig4(o => { o.LeaveShortWindow = TimeSpan.FromSeconds(20); });
            Driver = new OnlineAutoDriver(options, line =>
            {
                lock (_sync)
                {
                    _lines.Add(line);
                }
            });
            ServeRoomDungeon(Rig, 3);
            Rig.Flow.EnterTown("boot");
        }

        /// <summary>驱动自己写出的日志行(按写入顺序)。</summary>
        public string[] Lines
        {
            get
            {
                lock (_sync)
                {
                    return _lines.ToArray();
                }
            }
        }

        public void Frame()
        {
            Rig.NowMs += FrameMs;
            Rig.Ctrl.Poll(Rig.NowMs);
            Driver.StepGame(Rig.Flow, Rig.Ctrl, null, FrameMs, Rig.NowMs);
            if (!Driver.Finished)
            {
                Rig.Flow.Poll();
            }
        }

        /// <summary>推进到驱动造出房间自动机的那一帧(停在那一帧之后,房间自动机刚走过第一帧)。</summary>
        public HostedRoomBot PumpUntilBotBuilt()
        {
            for (int i = 0; i < 4000; i++)
            {
                if (Driver.ActiveRoomBot != null)
                {
                    return Driver.ActiveRoomBot;
                }
                Frame();
                if (Driver.ActiveRoomBot != null)
                {
                    return Driver.ActiveRoomBot;
                }
                Thread.Sleep(2);
            }
            Assert.Fail("等待“驱动造出房间自动机”超时:flow=" + Rig.Flow.Stage + " phase=" + Rig.Ctrl.Phase + " driverStage=" + Driver.Stage + " finished=" + Driver.Finished
                + " lines=[" + string.Join(" | ", Lines) + "] ctrl=[" + string.Join(" | ", Rig.Logs()) + "]");
            return null;
        }

        public void Dispose()
        {
            Rig.Dispose();
        }
    }

    private static string[] ReceiptLines(KeyRig h)
    {
        return h.Lines.Where(l => l.StartsWith("DNF_ONLINE_AUTO keys", StringComparison.Ordinal)).ToArray();
    }

    [Fact]
    public void A_schedule_in_the_options_reaches_the_room_bot_and_the_receipt_names_only_the_count()
    {
        using var h = new KeyRig(new OnlineAutoOptions(keyScript: Schedule));

        HostedRoomBot bot = h.PumpUntilBotBuilt();

        // 机器人带着的就是选项里的那份时间表(解析出来的新一份:项数与头尾时刻都对得上)
        Assert.NotNull(bot.KeyScript);
        Assert.Equal(5, bot.KeyScript.Count);
        Assert.Equal(5000.0, bot.KeyScript.FirstMs);
        Assert.Equal(8000.0, bot.KeyScript.LastMs);
        Assert.NotSame(h.Driver.Options.CreateKeyScript(), bot.KeyScript);

        // 回执:恰好一行,只写项数
        Assert.Equal(new[] { Receipt + "5" }, ReceiptLines(h));
        foreach (string line in h.Lines)
        {
            Assert.DoesNotContain("jump", line, StringComparison.Ordinal);
            Assert.DoesNotContain("5.2", line, StringComparison.Ordinal);
            Assert.DoesNotContain(Schedule, line, StringComparison.Ordinal);
        }

        // 回执是造机器人时打的,不是每帧打:再走几帧(时间表第 5 秒才开始,这几帧里机器人自己站着),还是同一个机器人、还是那一行
        FrameSome(h, 10);
        Assert.Same(bot, h.Driver.ActiveRoomBot);
        Assert.Equal(new[] { Receipt + "5" }, ReceiptLines(h));
        Assert.Same(bot.KeyScript, h.Driver.ActiveRoomBot.KeyScript);
    }

    [Fact]
    public void The_schedule_is_already_in_force_on_the_bots_very_first_beat()
    {
        // 时间表第 0 秒的 attack 落在机器人的第 0 拍:造机器人那一帧里先挂时间表、再推进房间自动机,所以这一帧结束时主角已经在挥击。
        // (这套接线里的主角没有跳跃动作,拿不到 jump 的效果,所以用挥击来认;没有时间表时机器人要到第 30 拍之后才出手,见下一条的对照)
        using var h = new KeyRig(new OnlineAutoOptions(keyScript: "0:attack,0.2:none"));

        HostedRoomBot bot = h.PumpUntilBotBuilt();

        HostedRoomRun run = Assert.IsType<HostedRoomRun>(h.Rig.Flow.Run);
        Assert.True(bot.Steps >= 1 && bot.Steps <= 3, "造机器人那一帧只走了开头的几拍:" + bot.Steps);
        Assert.True(run.Room.Hero.IsAttacking, "第 0 拍的 attack 应当已经生效");
        Assert.Equal(new[] { Receipt + "2" }, ReceiptLines(h));
    }

    [Fact]
    public void Without_a_schedule_the_bot_carries_none_and_no_receipt_is_printed()
    {
        using var h = new KeyRig(new OnlineAutoOptions());

        HostedRoomBot bot = h.PumpUntilBotBuilt();
        FrameSome(h, 10);

        Assert.Same(bot, h.Driver.ActiveRoomBot);
        Assert.Null(bot.KeyScript);
        Assert.Empty(ReceiptLines(h));
        Assert.DoesNotContain(h.Lines, l => l.Contains("keys", StringComparison.Ordinal));
        HostedRoomRun run = Assert.IsType<HostedRoomRun>(h.Rig.Flow.Run);
        Assert.Equal(SkillKeys.None, run.SkillsHeld);
    }

    [Fact]
    public void Without_a_schedule_the_hero_is_not_swinging_on_the_first_frame()
    {
        // 与上面第 0 拍挥击的用例成对:同一套接线、没有时间表,造机器人那一帧结束时主角没有在挥击(排除"接线本身就让主角在第 0 拍出手")
        using var h = new KeyRig(new OnlineAutoOptions());

        HostedRoomBot bot = h.PumpUntilBotBuilt();

        HostedRoomRun run = Assert.IsType<HostedRoomRun>(h.Rig.Flow.Run);
        Assert.True(bot.Steps >= 1);
        Assert.False(run.Room.Hero.IsAttacking);
    }

    /// <summary>再走几帧(不多走:这一局的怪几十帧就打完、流程会离开副本)。</summary>
    private static void FrameSome(KeyRig h, int frames)
    {
        for (int i = 0; i < frames && !h.Driver.Finished; i++)
        {
            h.Frame();
            Thread.Sleep(2);
        }
    }
}
