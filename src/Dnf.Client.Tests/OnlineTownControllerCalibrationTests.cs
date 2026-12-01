using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// 联网城镇控制器的切区校准日志(S-3 C(d)):进城行里 <c>townfallback</c> 在每次切区有了结局时的前后值。
/// 跑在内存假后端与真宿主上(<see cref="TownHostRig"/>),切区由测试直接对 <see cref="OnlineTownWorld.Through"/> 发起、用假传输推回包确认或拒绝;
/// 日志行对手写字面量。钉住:缺省关(日志与以前逐字节一样)、打开后只多写 calib 行且顺序紧跟在 <c>areachange</c> 行之后、前后值的变化规则、序号。
/// </summary>
public sealed class OnlineTownControllerCalibrationTests
{
    private const string AreaOk = "DNF_ONLINE stage=town event=areachange outcome=ok";

    /// <summary>一个进了城的场景:控制器、包好的世界、假传输与日志去处;<paramref name="village"/> 是服务端报的起始村(图册里只有 1 和 5)。</summary>
    private sealed class Scene : IDisposable
    {
        private TownPlace _from;
        private TownExit _exit;

        public Scene(byte village, bool calibration)
        {
            Rig = new TownHostRig(slot => new OnlineSelectReport(true, false, null, OnlineTownHostTests.SelectPayload(1203, village), null, null));
            Rig.EnterInGame(0);
            TownAtlas atlas = OnlineTownHostTests.BuildAtlas();
            Transport = new OnlineTownHostTests.RecordingTransport();
            Controller = OnlineTownController.Create(
                Rig.Host, atlas, areaSyncEnabled: true, log: Rig.Log, customTransport: Transport, commandTimeoutMs: 500, calibrationLog: calibration);
            Controller.WrapWorld(new OnlineTownHostTests.SyntheticWorld(atlas, Controller.StartTown));
            Place = Controller.World.Start;
            Controller.Poll(Rig.Now += 16);   // 世界要先被轮询一次才有"当前时刻"(宿主每帧都这样)
        }

        public TownHostRig Rig { get; }

        public OnlineTownController Controller { get; }

        public OnlineTownHostTests.RecordingTransport Transport { get; }

        public TownPlace Place { get; private set; }

        /// <summary>从当前区走进通往 (<paramref name="town"/>, <paramref name="area"/>) 的出口:发出 1/38,切区在途。</summary>
        public void StartMove(int town, int area)
        {
            _from = Place;
            _exit = new TownExit(new WorldRect(0, 0, 10, 10), town, area);
            Assert.Null(Controller.World.Through(_from, _exit, false));
            Assert.True(Controller.IsAreaChangePending);
        }

        /// <summary>服务端确认切区(0/23 + 0/24 里有自己、村区对得上),再让世界放行,主角落到新区。</summary>
        public void Confirm()
        {
            byte town = (byte)_exit.Town;
            byte area = (byte)_exit.Area;
            Transport.Push(new TownInboundEvent(TownInboundKind.UserArea, town, area, uniqueId: 1203));
            Transport.Push(new TownInboundEvent(TownInboundKind.AreaUsers, town, area, areaUsers: new[] { new TownInboundAreaUser(1203, 150, 295) }));
            Controller.Poll(Rig.Now += 16);
            TownPlace? released = Controller.World.Through(_from, _exit, false);
            Assert.True(released.HasValue);
            Place = released.Value;
        }

        public void Poll(long advanceMs = 16) => Controller.Poll(Rig.Now += advanceMs);

        public string[] Lines() => Rig.TownLines();

        public string[] CalibLines() => Rig.TownLines().Where(l => l.Contains(" calib ", StringComparison.Ordinal)).ToArray();

        public void Dispose()
        {
            Controller.Dispose();
            Rig.Dispose();
        }
    }

    [Fact]
    public void A_fallback_start_flips_to_false_when_the_first_move_is_confirmed_and_stays_false_for_the_next_one()
    {
        using var scene = new Scene(village: 77, calibration: true);
        Assert.Contains(" townfallback=true ", scene.Lines()[0]);
        Assert.Equal(1, scene.Controller.StartTown);

        scene.StartMove(1, 1);
        scene.Confirm();
        scene.StartMove(1, 0);
        scene.Confirm();

        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town calib areachange seq=1 outcome=ok townfallback=true townfallbackafter=false crosstown=false",
                "DNF_ONLINE stage=town calib areachange seq=2 outcome=ok townfallback=false townfallbackafter=false crosstown=false",
            },
            scene.CalibLines());
    }

    [Fact]
    public void A_start_that_is_not_a_fallback_reads_false_before_and_after()
    {
        using var scene = new Scene(village: 5, calibration: true);
        Assert.Contains(" townfallback=false ", scene.Lines()[0]);
        Assert.Equal(5, scene.Controller.StartTown);

        scene.StartMove(5, 1);
        scene.Confirm();

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town calib areachange seq=1 outcome=ok townfallback=false townfallbackafter=false crosstown=false" },
            scene.CalibLines());
    }

    [Fact]
    public void A_move_to_another_town_is_marked_cross_town()
    {
        using var scene = new Scene(village: 77, calibration: true);

        scene.StartMove(5, 0);
        scene.Confirm();

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town calib areachange seq=1 outcome=ok townfallback=true townfallbackafter=false crosstown=true" },
            scene.CalibLines());
    }

    [Fact]
    public void A_timeout_does_not_confirm_anything_so_the_fallback_value_stays_true()
    {
        using var scene = new Scene(village: 77, calibration: true);

        scene.StartMove(1, 1);
        scene.Poll(advanceMs: 600);   // 超过 500 毫秒的切区上限

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town calib areachange seq=1 outcome=timeout townfallback=true townfallbackafter=true crosstown=false" },
            scene.CalibLines());
        Assert.Contains("DNF_ONLINE stage=town event=areachange outcome=timeout", scene.Lines());
    }

    [Theory]
    [InlineData(0x44, "forbidden")]
    [InlineData(0x10, "rejected")]
    public void A_refusal_keeps_the_fallback_value_and_uses_the_same_outcome_word_as_the_areachange_line(int errorCode, string word)
    {
        using var scene = new Scene(village: 77, calibration: true);

        scene.StartMove(1, 1);
        scene.Transport.Push(new TownInboundEvent(TownInboundKind.SetUserAreaError, errorCode: (byte)errorCode, remainingMinutes: errorCode == 0x44 ? 5 : 0));
        scene.Poll();

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town calib areachange seq=1 outcome=" + word + " townfallback=true townfallbackafter=true crosstown=false" },
            scene.CalibLines());
        Assert.Single(scene.Lines(), l => l.StartsWith("DNF_ONLINE stage=town event=areachange outcome=" + word, StringComparison.Ordinal));
    }

    [Fact]
    public void A_lost_connection_during_a_move_is_a_send_failed_outcome()
    {
        using var scene = new Scene(village: 5, calibration: true);

        scene.StartMove(5, 1);
        scene.Transport.RaiseDisconnect();
        scene.Poll();

        Assert.Equal(
            new[] { "DNF_ONLINE stage=town calib areachange seq=1 outcome=send_failed townfallback=false townfallbackafter=false crosstown=false" },
            scene.CalibLines());
        Assert.Contains("DNF_ONLINE stage=town event=areachange outcome=send_failed", scene.Lines());
    }

    [Fact]
    public void The_calibration_line_comes_right_after_the_areachange_line_and_is_written_only_once_per_outcome()
    {
        using var scene = new Scene(village: 77, calibration: true);

        scene.StartMove(1, 1);
        // 在途期间(没有结局)不写
        scene.Poll();
        scene.Poll();
        Assert.Empty(scene.CalibLines());

        scene.Confirm();
        // 结局之后再轮询很多帧也不重复写
        for (int i = 0; i < 20; i++)
        {
            scene.Poll();
        }

        string[] lines = scene.Lines();
        int ok = Array.IndexOf(lines, AreaOk);
        Assert.True(ok >= 0);
        Assert.Equal(
            "DNF_ONLINE stage=town calib areachange seq=1 outcome=ok townfallback=true townfallbackafter=false crosstown=false",
            lines[ok + 1]);
        Assert.Single(scene.CalibLines());
    }

    [Fact]
    public void Calibration_is_off_by_default_and_the_other_lines_are_the_same_either_way()
    {
        using var off = new Scene(village: 77, calibration: false);
        using var on = new Scene(village: 77, calibration: true);
        foreach (Scene scene in new[] { off, on })
        {
            scene.StartMove(1, 1);
            scene.Confirm();
            scene.StartMove(1, 0);
            scene.Poll(advanceMs: 600);   // 第二次切区超时
        }

        // 关着:一行 calib 也没有;开着:去掉 calib 行之后与关着的日志逐行相同(只多不改)
        Assert.Empty(off.CalibLines());
        Assert.Equal(2, on.CalibLines().Length);
        Assert.Equal(off.Lines(), on.Lines().Where(l => !l.Contains(" calib ", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void The_calibration_lines_carry_no_unique_id_or_failure_words()
    {
        using var scene = new Scene(village: 77, calibration: true);
        scene.StartMove(1, 1);
        scene.Confirm();
        scene.StartMove(1, 0);
        scene.Poll(advanceMs: 600);

        foreach (string line in scene.CalibLines())
        {
            Assert.DoesNotContain("1203", line);
            Assert.DoesNotContain(" event=fail", line);
            Assert.DoesNotContain(" result=fail ", line);
            Assert.DoesNotContain("Exception", line);
        }
    }
}
