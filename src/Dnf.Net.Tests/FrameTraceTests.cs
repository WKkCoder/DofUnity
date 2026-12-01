using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.Net.Tests;

/// <summary>
/// B12 逐帧诊断日志的联网层部分:行格式与词表、写手的上限与汇总与并发、会话挂钩(收、发、561 信封内层、解码失败、切帧失败)、
/// 以及"关着时与以前一字不变、开着时不改变收发结果、绝不写载荷内容"。
/// 载荷里的标记字节 0xD7 只出现在送进会话的明文里:日志里出现它的任何痕迹(十六进制、十进制)都是泄漏。
/// </summary>
public class FrameTraceTests
{
    /// <summary>每一行都必须符合的形状:只有方向、类号、包号、整帧长度、信封结果与毫秒数这六项。</summary>
    private static readonly Regex LineShape = new(@"^DNF_FRAME dir=(in|out) cls=-?[0-9]+ id=-?[0-9]+ len=[0-9]+ env=[a-z0-9]+ t=[0-9]+$");

    private static readonly byte[] Marker16 = Enumerable.Repeat((byte)0xD7, 16).ToArray();

    // ======== 一、行格式与词表 ========

    [Theory]
    [InlineData(false, 0, 24, 31, "ok", 1234L, "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1234")]
    [InlineData(true, 1, 15, 43, "ok", 0L, "DNF_FRAME dir=out cls=1 id=15 len=43 env=ok t=0")]
    [InlineData(false, -1, -1, 100000, "cuthigh", 7L, "DNF_FRAME dir=in cls=-1 id=-1 len=100000 env=cuthigh t=7")]
    [InlineData(true, 1, 561, 0, "framelarge", 99999999999L, "DNF_FRAME dir=out cls=1 id=561 len=0 env=framelarge t=99999999999")]
    public void A_frame_line_has_exactly_the_documented_fields(bool outbound, int cls, int id, int length, string env, long t, string expected)
    {
        Assert.Equal(expected, FrameTracer.Format(new FrameTraceEntry(outbound, cls, id, length, env), t));
        Assert.Matches(LineShape, expected);
    }

    [Fact]
    public void The_summary_line_has_its_documented_shape()
    {
        Assert.Equal("DNF_FRAME summary written=20000 suppressed=1234", FrameTracer.FormatSummary(20000, 1234));
    }

    [Fact]
    public void Numbers_are_written_in_the_invariant_culture()
    {
        CultureInfo saved = CultureInfo.CurrentCulture;
        try
        {
            // 瑞典语(ICU 下)的负号是 U+2212,千分位是不换行空格:按当前区域写数字,负号与大数都会露馅
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            Assert.Equal("DNF_FRAME dir=in cls=-1 id=-1 len=100000 env=cutlow t=12345678",
                FrameTracer.Format(new FrameTraceEntry(false, -1, -1, 100000, "cutlow"), 12345678));
            Assert.Equal("DNF_FRAME summary written=20000 suppressed=1234567", FrameTracer.FormatSummary(20000, 1234567));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    public static IEnumerable<object[]> FrameStatusWords()
    {
        yield return new object[] { FrameStatus.Ok, "ok" };
        yield return new object[] { FrameStatus.TruncatedHeader, "trunc" };
        yield return new object[] { FrameStatus.LengthMismatch, "badlen" };
        yield return new object[] { FrameStatus.ChecksumMismatch, "badcrc" };
        yield return new object[] { FrameStatus.NoCipher, "nocipher" };
        yield return new object[] { FrameStatus.CipherFailed, "badcipher" };
        yield return new object[] { FrameStatus.InflateFailed, "badinflate" };
        yield return new object[] { FrameStatus.PayloadTooLarge, "toolarge" };
        yield return new object[] { FrameStatus.EncryptFailed, "badenc" };
        yield return new object[] { FrameStatus.FrameTooLarge, "framelarge" };
    }

    [Theory]
    [MemberData(nameof(FrameStatusWords))]
    public void Every_frame_status_has_its_own_word(FrameStatus status, string word)
    {
        Assert.Equal(word, FrameEnvelopeToken.From(status));
    }

    [Fact]
    public void The_frame_status_table_covers_every_status_with_distinct_words()
    {
        object[][] rows = FrameStatusWords().ToArray();
        Assert.Equal(Enum.GetValues(typeof(FrameStatus)).Length, rows.Length);
        Assert.Equal(rows.Length, rows.Select(r => (string)r[1]).Distinct().Count());
        Assert.Equal(Enum.GetValues(typeof(FrameStatus)).Cast<FrameStatus>().OrderBy(s => s), rows.Select(r => (FrameStatus)r[0]).OrderBy(s => s));
    }

    public static IEnumerable<object[]> AntibotWords()
    {
        yield return new object[] { AntibotEnvelopeStatus.Ok, "ok" };
        yield return new object[] { AntibotEnvelopeStatus.NullPayload, "abnull" };
        yield return new object[] { AntibotEnvelopeStatus.TooShort, "abshort" };
        yield return new object[] { AntibotEnvelopeStatus.LengthPrefixMismatch, "ablenpfx" };
        yield return new object[] { AntibotEnvelopeStatus.BadHeaderLength, "abhdr" };
        yield return new object[] { AntibotEnvelopeStatus.TotalOutOfRange, "abtotal" };
        yield return new object[] { AntibotEnvelopeStatus.Truncated, "abtrunc" };
        yield return new object[] { AntibotEnvelopeStatus.BadAlgorithm, "abalgo" };
        yield return new object[] { AntibotEnvelopeStatus.CipherFailed, "abcipher" };
        yield return new object[] { AntibotEnvelopeStatus.CrcMismatch, "abcrc" };
        yield return new object[] { AntibotEnvelopeStatus.BadAlgorithmPacket, "abpkt" };
        yield return new object[] { AntibotEnvelopeStatus.InnerTooShort, "abinshort" };
        yield return new object[] { AntibotEnvelopeStatus.InnerLengthMismatch, "abinlen" };
    }

    [Theory]
    [MemberData(nameof(AntibotWords))]
    public void Every_envelope_unwrap_status_has_its_own_word(AntibotEnvelopeStatus status, string word)
    {
        Assert.Equal(word, FrameEnvelopeToken.From(status));
    }

    [Fact]
    public void The_envelope_status_table_covers_every_status_with_distinct_words()
    {
        object[][] rows = AntibotWords().ToArray();
        Assert.Equal(Enum.GetValues(typeof(AntibotEnvelopeStatus)).Length, rows.Length);
        Assert.Equal(rows.Length, rows.Select(r => (string)r[1]).Distinct().Count());
    }

    [Fact]
    public void Cut_errors_have_their_own_words_and_none_is_not_a_cut_error()
    {
        Assert.Equal("cutlow", FrameEnvelopeToken.From(FrameError.LengthBelowMinimum));
        Assert.Equal("cuthigh", FrameEnvelopeToken.From(FrameError.LengthAboveMaximum));
        Assert.Equal("other", FrameEnvelopeToken.From(FrameError.None));
        Assert.Equal(3, Enum.GetValues(typeof(FrameError)).Length);
    }

    [Fact]
    public void A_status_the_table_does_not_know_yet_is_written_as_other_not_dropped()
    {
        Assert.Equal("other", FrameEnvelopeToken.From((FrameStatus)99));
        Assert.Equal("other", FrameEnvelopeToken.From((FrameError)99));
        Assert.Equal("other", FrameEnvelopeToken.From((AntibotEnvelopeStatus)99));
        Assert.Equal("other", new FrameTraceEntry(false, 0, 1, 15, null).Envelope);
    }

    [Fact]
    public void The_fixed_words_are_pinned()
    {
        Assert.Equal("ok", FrameEnvelopeToken.Ok);
        Assert.Equal("bad2", FrameEnvelopeToken.SecondLayerMismatch);
        Assert.Equal("trunc", FrameEnvelopeToken.Truncated);
        Assert.Equal("badlen", FrameEnvelopeToken.BadLength);
        Assert.Equal("badcrc", FrameEnvelopeToken.BadChecksum);
        Assert.Equal("nocipher", FrameEnvelopeToken.NoCipher);
        Assert.Equal("badcipher", FrameEnvelopeToken.BadCipher);
        Assert.Equal("badinflate", FrameEnvelopeToken.BadInflate);
        Assert.Equal("toolarge", FrameEnvelopeToken.TooLarge);
        Assert.Equal("badenc", FrameEnvelopeToken.BadEncrypt);
        Assert.Equal("framelarge", FrameEnvelopeToken.FrameTooLarge);
        Assert.Equal("cutlow", FrameEnvelopeToken.CutBelowMinimum);
        Assert.Equal("cuthigh", FrameEnvelopeToken.CutAboveMaximum);
        Assert.Equal("other", FrameEnvelopeToken.Other);
    }

    /// <summary>记录里只有方向、类号、包号、长度与信封结果五项,连一个字节数组或片段的成员都没有:想把载荷塞进去,得先改这条测试。</summary>
    [Fact]
    public void A_trace_entry_has_no_member_that_could_carry_payload_bytes()
    {
        string[] properties = typeof(FrameTraceEntry).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "Envelope", "Length", "Outbound", "PacketClass", "PacketId" }, properties);

        FieldInfo[] fields = typeof(FrameTraceEntry).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.Equal(5, fields.Length);
        Assert.All(fields, f => Assert.Contains(f.FieldType, new[] { typeof(bool), typeof(int), typeof(string) }));
    }

    // ======== 二、写手:上限、汇总、收尾、并发 ========

    private static FrameTraceEntry Entry(int id, int length = 31)
    {
        return new FrameTraceEntry(false, 0, id, length, "ok");
    }

    [Fact]
    public void The_default_line_cap_is_twenty_thousand_and_the_clock_starts_near_zero()
    {
        Assert.Equal(20000, FrameTracer.DefaultLineCap);

        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add);
        tracer.Record(Entry(24));

        string line = Assert.Single(lines.Lines);
        Assert.Matches(new Regex(@"^DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=[0-9]+$"), line);
        Assert.True(long.Parse(line.Substring(line.LastIndexOf("t=", StringComparison.Ordinal) + 2), CultureInfo.InvariantCulture) < 5000);
    }

    [Fact]
    public void A_null_sink_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new FrameTracer(null));
    }

    [Fact]
    public void Lines_carry_the_milliseconds_the_clock_reports_at_the_moment_of_writing()
    {
        var lines = new HostTestKit.LogSink();
        long now = 10;
        var tracer = new FrameTracer(lines.Add, elapsedMs: () => now);
        tracer.Record(Entry(1));
        now = 250;
        tracer.Record(Entry(2));

        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=1 len=31 env=ok t=10",
            "DNF_FRAME dir=in cls=0 id=2 len=31 env=ok t=250",
        }, lines.Lines);
    }

    [Fact]
    public void Beyond_the_cap_frames_are_only_counted_and_one_summary_is_written_at_completion()
    {
        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add, lineCap: 3, elapsedMs: () => 0);
        for (int i = 1; i <= 5; i++)
        {
            tracer.Record(Entry(i));
        }

        Assert.Equal(3, tracer.Written);
        Assert.Equal(2, tracer.Suppressed);
        Assert.Equal(3, lines.Lines.Length);                          // 汇总只在收尾时写,不是一超限就写

        tracer.Complete();

        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=1 len=31 env=ok t=0",
            "DNF_FRAME dir=in cls=0 id=2 len=31 env=ok t=0",
            "DNF_FRAME dir=in cls=0 id=3 len=31 env=ok t=0",
            "DNF_FRAME summary written=3 suppressed=2",
        }, lines.Lines);
    }

    [Fact]
    public void The_summary_is_written_once_and_later_frames_are_ignored()
    {
        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add, lineCap: 1, elapsedMs: () => 0);
        tracer.Record(Entry(1));
        tracer.Record(Entry(2));
        tracer.Complete();
        tracer.Complete();
        tracer.Record(Entry(3));
        tracer.Record(Entry(4));
        tracer.Complete();

        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=1 len=31 env=ok t=0",
            "DNF_FRAME summary written=1 suppressed=1",
        }, lines.Lines);
        Assert.Equal(1, tracer.Written);
        Assert.Equal(1, tracer.Suppressed);
    }

    [Fact]
    public void No_summary_is_written_when_nothing_was_suppressed_even_at_exactly_the_cap()
    {
        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add, lineCap: 2, elapsedMs: () => 0);
        tracer.Record(Entry(1));
        tracer.Record(Entry(2));
        tracer.Complete();

        Assert.Equal(2, lines.Lines.Length);
        Assert.DoesNotContain(lines.Lines, l => l.Contains("summary"));
    }

    [Fact]
    public void A_frame_after_completion_is_ignored_even_without_a_summary()
    {
        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add, lineCap: 5, elapsedMs: () => 0);
        tracer.Complete();
        tracer.Record(Entry(1));

        Assert.Empty(lines.Lines);
        Assert.Equal(0, tracer.Written);
        Assert.Equal(0, tracer.Suppressed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public void A_zero_or_negative_cap_writes_no_frame_line_and_counts_everything(int cap)
    {
        var lines = new HostTestKit.LogSink();
        var tracer = new FrameTracer(lines.Add, cap, () => 0);
        tracer.Record(Entry(1));
        tracer.Record(Entry(2));
        tracer.Complete();

        Assert.Equal(new[] { "DNF_FRAME summary written=0 suppressed=2" }, lines.Lines);
    }

    /// <summary>
    /// 收、发在不同线程上同时记:计数一个不丢、写出的行一行不重不漏、写的过程不重叠(去处同一时刻只有一个线程在写,行序与计数一致)。
    /// 去处里故意让出时间片,把没加锁时的重叠窗口撑大。
    /// </summary>
    [Fact]
    public async Task Concurrent_recording_counts_exactly_and_never_writes_a_frame_twice()
    {
        const int threads = 8;
        const int perThread = 500;
        const int cap = 3000;
        var written = new List<string>();
        int inside = 0;
        int overlapped = 0;
        var tracer = new FrameTracer(line =>
        {
            if (Interlocked.Increment(ref inside) != 1)
            {
                Interlocked.Exchange(ref overlapped, 1);
            }
            Thread.Yield();
            written.Add(line);                                          // 故意不加锁:写手要保证同一时刻只有一个线程进来
            Interlocked.Decrement(ref inside);
        }, cap, () => 0);

        var start = new ManualResetEventSlim(false);
        Task[] workers = Enumerable.Range(0, threads).Select(thread => Task.Run(() =>
        {
            start.Wait();
            for (int i = 0; i < perThread; i++)
            {
                tracer.Record(new FrameTraceEntry(thread % 2 == 0, 0, thread, i, "ok"));   // (包号, 长度) = (线程, 序号):每帧一个独一无二的行
            }
        })).ToArray();
        start.Set();
        await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(60));
        tracer.Complete();

        Assert.Equal(0, Volatile.Read(ref overlapped));
        Assert.Equal(cap, tracer.Written);
        Assert.Equal(threads * perThread - cap, tracer.Suppressed);
        Assert.Equal(cap + 1, written.Count);
        Assert.Equal("DNF_FRAME summary written=3000 suppressed=1000", written[^1]);
        string[] frameLines = written.Take(cap).ToArray();
        Assert.Equal(cap, frameLines.Distinct().Count());
        Assert.All(frameLines, l => Assert.Matches(LineShape, l));
    }

    // ======== 三、会话挂钩:同一段回放,关着与开着 ========

    private static byte[] Direct24() => DungeonEntryWire.Notice(24, Marker16);

    private static byte[] Enveloped24() => HostTestKit.RealEnvelope(0, 24, Marker16);

    private static byte[] BadChecksum30()
    {
        byte[] frame = DungeonEntryWire.Notice(30, Marker16);
        frame[frame.Length - 1] ^= 0x01;
        return frame;
    }

    private static byte[] GarbageEnvelope() => DungeonEntryWire.Envelope(GatewayTestSupport.Pattern(40, 0x55));

    /// <summary>
    /// 与刚收完启动包的会话同步的第二层发送方:接收方此刻的状态是启动包第二校验值里的 r1,所以先对一个空密文封一次,让它的 r1 取这个值;
    /// 之后的随机字节恒为 0x41(状态也随之恒为 0x41,与接收方逐帧同步)。
    /// </summary>
    private static SecondLayerSender SenderAfterBootstrap()
    {
        uint word = BitConverter.ToUInt32(DungeonEntryWire.BootstrapFrame(), 11);
        PacketIntegrity.Unscatter((ushort)(word >> 16), out byte r1, out _);
        var warmUp = new Queue<byte>(new[] { r1, (byte)0, (byte)0 });
        var sender = new SecondLayerSender(() => warmUp.Count > 0 ? warmUp.Dequeue() : (byte)0x41);
        sender.Seal(Array.Empty<byte>(), 0, false);
        return sender;
    }

    /// <summary>给一个合成帧换上能过第二层的第二校验值(低字节仍是校验值的低字节,所以第一层照样过)。</summary>
    private static byte[] WithSecondLayer(SecondLayerSender sender, byte[] frame)
    {
        byte[] copy = (byte[])frame.Clone();
        uint word = sender.Seal(copy.AsSpan(15), (byte)BitConverter.ToUInt32(copy, 7), false);
        DungeonEntryWire.PutU32(copy, 11, word);
        return copy;
    }

    /// <summary>
    /// 标准回放:启动包、发一条命令 1/15、直接来的 0/24(第二层相符)、封着 0/24 的真信封(外层 561 第二层相符,加内层)、校验被改坏的 0/30、拆不开的信封。
    /// <paramref name="attach"/> 在会话建好之后、任何收发之前调用(关着时传 null)。
    /// </summary>
    private static async Task<(GameClientSession Session, DungeonEntryPipe Pipe, List<DecodedFrame> Frames)> RunReplay(Action<GameClientSession> attach)
    {
        var pipe = new DungeonEntryPipe();
        var session = new GameClientSession(pipe, s => new SliceXorCipher(s));
        attach?.Invoke(session);
        pipe.Push(DungeonEntryWire.BootstrapFrame());
        Assert.True(await session.ReceiveBootstrapAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(FrameStatus.Ok, await session.SendAsync(PacketClass.Cmd, 15, Marker16));
        SecondLayerSender sender = SenderAfterBootstrap();
        pipe.Push(DungeonEntryWire.Join(
            WithSecondLayer(sender, Direct24()), WithSecondLayer(sender, Enveloped24()), BadChecksum30(), GarbageEnvelope()));
        pipe.CloseServer();
        List<DecodedFrame> frames = await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromSeconds(2)), 10);
        return (session, pipe, frames);
    }

    private static string[] EventLines(GameClientSession session) => session.Events.Select(e => e.ToString()).ToArray();

    private static string[] FrameDigest(List<DecodedFrame> frames)
    {
        return frames.Select(f => (int)f.Header.Class + "/" + f.Header.PacketId + ":" + Convert.ToHexString(f.Payload)).ToArray();
    }

    /// <summary>标准回放里 7 个帧事件、各自的整帧长度都是手算的:启动包 15+382、命令 13+16、直接帧 15+16、信封帧 15+(21+48)、内层 15+16、改坏的帧 15+16、垃圾信封 15+40。</summary>
    private static string[] ExpectedReplayEvents()
    {
        return new[]
        {
            "S→C NOTI/1 整帧 397 字节,载荷 382 字节(Bootstrap,第二层相符)",
            "C→S CMD/15 整帧 29 字节,载荷 16 字节",
            "S→C NOTI/24 整帧 31 字节,载荷 16 字节(Session,第二层相符)",
            "S→C NOTI/561 整帧 84 字节,载荷 69 字节(Plain,第二层相符)",
            "S→C NOTI/24 整帧 31 字节,载荷 16 字节(信封内层)",
            "S→C NOTI/30 整帧 31 字节,载荷 0 字节(解码失败:ChecksumMismatch)",
            "S→C NOTI/561 整帧 55 字节,载荷 40 字节(Plain,第二层不符)",
            "S→C NOTI/561 整帧 55 字节,载荷 0 字节(信封拆包失败:LengthPrefixMismatch)",
        };
    }

    private static string[] ExpectedReplayLines()
    {
        return new[]
        {
            "DNF_FRAME dir=in cls=0 id=1 len=397 env=ok t=0",
            "DNF_FRAME dir=out cls=1 id=15 len=29 env=ok t=1",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=2",
            "DNF_FRAME dir=in cls=0 id=561 len=84 env=ok t=3",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=4",
            "DNF_FRAME dir=in cls=0 id=30 len=31 env=badcrc t=5",
            "DNF_FRAME dir=in cls=0 id=561 len=55 env=ablenpfx t=6",
        };
    }

    private static Action<GameClientSession> TraceInto(HostTestKit.LogSink lines)
    {
        long tick = 0;
        return session => session.FrameTrace = new FrameTracer(lines.Add, elapsedMs: () => tick++).Record;
    }

    [Fact]
    public void A_new_session_has_no_trace_callback()
    {
        using var stream = new MemoryStream();
        Assert.Null(new GameClientSession(stream).FrameTrace);
    }

    /// <summary>关着(回调为空)时的事件记录与交付的帧:钉成字面量,这是"关着时与加这个功能之前一字不变"的基准。</summary>
    [Fact]
    public async Task With_the_trace_off_the_replay_produces_exactly_the_events_and_frames_it_always_did()
    {
        (GameClientSession session, _, List<DecodedFrame> frames) = await RunReplay(null);

        Assert.Equal(ExpectedReplayEvents(), EventLines(session));
        Assert.Equal(new[]
        {
            "0/24:" + Convert.ToHexString(Marker16),
            "0/561:" + Convert.ToHexString(frames[1].Payload),
            "0/24:" + Convert.ToHexString(Marker16),
            "0/561:" + Convert.ToHexString(GatewayTestSupport.Pattern(40, 0x55)),
        }, FrameDigest(frames));
        Assert.Equal(FrameStatus.ChecksumMismatch, session.LastDecodeStatus);
        Assert.Equal(FrameError.None, session.LastFrameError);
        Assert.Equal(1, session.SecondLayerMismatches);
    }

    [Fact]
    public async Task With_the_trace_on_each_frame_writes_exactly_one_line_in_arrival_order()
    {
        var lines = new HostTestKit.LogSink();

        await RunReplay(TraceInto(lines));

        Assert.Equal(ExpectedReplayLines(), lines.Lines);
    }

    /// <summary>开着与关着的差别只有多出来的日志行:事件记录、交付的帧、最近的失败状态、第二层不符次数一个字都不变。</summary>
    [Fact]
    public async Task Turning_the_trace_on_changes_nothing_the_session_reports_or_delivers()
    {
        (GameClientSession off, _, List<DecodedFrame> offFrames) = await RunReplay(null);
        (GameClientSession on, _, List<DecodedFrame> onFrames) = await RunReplay(TraceInto(new HostTestKit.LogSink()));

        Assert.Equal(EventLines(off), EventLines(on));
        Assert.Equal(FrameDigest(offFrames), FrameDigest(onFrames));
        Assert.Equal(off.LastDecodeStatus, on.LastDecodeStatus);
        Assert.Equal(off.LastFrameError, on.LastFrameError);
        Assert.Equal(off.SecondLayerMismatches, on.SecondLayerMismatches);
    }

    [Fact]
    public async Task A_trace_callback_that_throws_does_not_disturb_the_session()
    {
        (GameClientSession off, _, List<DecodedFrame> offFrames) = await RunReplay(null);
        int calls = 0;

        (GameClientSession on, _, List<DecodedFrame> onFrames) = await RunReplay(
            s => s.FrameTrace = _ => { calls++; throw new InvalidOperationException("诊断回调坏了"); });

        Assert.Equal(7, calls);
        Assert.Equal(EventLines(off), EventLines(on));
        Assert.Equal(FrameDigest(offFrames), FrameDigest(onFrames));
    }

    /// <summary>回调抛什么异常都不影响收发(不只是 InvalidOperationException):每种异常各跑一遍标准回放,事件记录与交付的帧与关着时一致。</summary>
    [Fact]
    public async Task A_trace_callback_that_throws_any_kind_of_exception_does_not_disturb_the_session()
    {
        (GameClientSession off, _, List<DecodedFrame> offFrames) = await RunReplay(null);
        var kinds = new Func<Exception>[]
        {
            () => new ArgumentException("诊断回调坏了"),
            () => new NotSupportedException("诊断回调坏了"),
            () => new FormatException("诊断回调坏了"),
            () => new IOException("诊断回调坏了"),
        };

        foreach (Func<Exception> kind in kinds)
        {
            int calls = 0;

            (GameClientSession on, _, List<DecodedFrame> onFrames) = await RunReplay(
                s => s.FrameTrace = _ => { calls++; throw kind(); });

            Assert.Equal(7, calls);
            Assert.Equal(EventLines(off), EventLines(on));
            Assert.Equal(FrameDigest(offFrames), FrameDigest(onFrames));
        }
    }

    [Fact]
    public async Task No_payload_byte_ever_reaches_a_line_and_every_line_has_only_the_six_fields()
    {
        var lines = new HostTestKit.LogSink();

        await RunReplay(TraceInto(lines));

        Assert.Equal(7, lines.Lines.Length);
        Assert.All(lines.Lines, l =>
        {
            Assert.Matches(LineShape, l);
            Assert.DoesNotContain("D7", l, StringComparison.OrdinalIgnoreCase);     // 载荷标记字节 0xD7 的十六进制
            Assert.DoesNotContain("215", l, StringComparison.Ordinal);              // 与它的十进制
        });
    }

    [Fact]
    public async Task A_frame_that_cannot_be_encoded_is_written_once_with_length_zero()
    {
        var lines = new HostTestKit.LogSink();
        var pipe = new DungeonEntryPipe();
        var session = new GameClientSession(pipe, s => new SliceXorCipher(s));
        pipe.Push(DungeonEntryWire.BootstrapFrame());
        Assert.True(await session.ReceiveBootstrapAsync(TimeSpan.FromSeconds(5)));
        TraceInto(lines)(session);

        FrameStatus status = await session.SendAsync(PacketClass.Cmd, 15, new byte[2000]);          // 超过客户端到服务端整帧上限 0x578

        Assert.Equal(FrameStatus.FrameTooLarge, status);
        Assert.Equal(new[] { "DNF_FRAME dir=out cls=1 id=15 len=0 env=framelarge t=0" }, lines.Lines);
        Assert.Empty(pipe.ClientFrames);
    }

    [Fact]
    public async Task A_frame_that_arrives_before_the_bootstrap_is_written_with_the_missing_cipher()
    {
        var lines = new HostTestKit.LogSink();
        var pipe = new DungeonEntryPipe();
        var session = new GameClientSession(pipe, s => new SliceXorCipher(s));
        TraceInto(lines)(session);
        pipe.Push(Direct24());

        await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromMilliseconds(300), 1), 10);

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=24 len=31 env=nocipher t=0" }, lines.Lines);
        Assert.Equal(FrameStatus.NoCipher, session.LastDecodeStatus);
    }

    /// <summary>启动包之后再灌这些帧、收完,返回启动包那一行之后的日志行(启动包是第一行)、会话与日志去处。</summary>
    private static async Task<(string[] Lines, GameClientSession Session, HostTestKit.LogSink Sink)> TraceAfterBootstrapKeepingSink(params byte[][] frames)
    {
        var lines = new HostTestKit.LogSink();
        var pipe = new DungeonEntryPipe();
        var session = new GameClientSession(pipe, s => new SliceXorCipher(s));
        TraceInto(lines)(session);
        pipe.Push(DungeonEntryWire.BootstrapFrame());
        Assert.True(await session.ReceiveBootstrapAsync(TimeSpan.FromSeconds(5)));
        pipe.Push(DungeonEntryWire.Join(frames));
        pipe.CloseServer();
        await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromSeconds(2)), 10);
        return (lines.Lines.Skip(1).ToArray(), session, lines);
    }

    private static async Task<(string[] Lines, GameClientSession Session)> TraceAfterBootstrap(params byte[][] frames)
    {
        (string[] lines, GameClientSession session, _) = await TraceAfterBootstrapKeepingSink(frames);
        return (lines, session);
    }

    [Fact]
    public async Task A_frame_whose_cipher_cannot_be_opened_is_written_as_a_cipher_failure()
    {
        (string[] lines, _) = await TraceAfterBootstrap(DungeonEntryWire.Frame(0, 24, new byte[5]));

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=24 len=20 env=badcipher t=1" }, lines);
    }

    [Fact]
    public async Task A_compressed_frame_with_a_bad_zlib_stream_is_written_as_an_inflate_failure()
    {
        byte[] garbage = new byte[32];
        Array.Fill(garbage, (byte)0xFF);
        garbage[0] = 0x78;
        garbage[1] = 0x9C;

        (string[] lines, _) = await TraceAfterBootstrap(DungeonEntryWire.Notice(2, garbage));

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=2 len=47 env=badinflate t=1" }, lines);
    }

    /// <summary>第二层不符(帧本身照常交付)写 bad2,相符写 ok;与事件备注里的 ",第二层不符"、",第二层相符" 一一对应。</summary>
    [Fact]
    public async Task A_second_layer_mismatch_is_written_as_bad2_and_a_match_as_ok()
    {
        SecondLayerSender sender = SenderAfterBootstrap();
        (string[] sealedLines, GameClientSession sealedSession) = await TraceAfterBootstrap(WithSecondLayer(sender, Direct24()));
        (string[] plainLines, GameClientSession plainSession) = await TraceAfterBootstrap(Direct24());

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1" }, sealedLines);
        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=24 len=31 env=bad2 t=1" }, plainLines);
        Assert.Contains(",第二层相符", sealedSession.Events[1].Note);
        Assert.Contains(",第二层不符", plainSession.Events[1].Note);
    }

    // ---- 切帧失败:行排在它前面已切出的帧之后,只写一次 ----

    private static byte[] HeaderWithLength(uint length)
    {
        byte[] header = new byte[15];
        header[1] = 7;
        DungeonEntryWire.PutU32(header, 3, length);
        return header;
    }

    [Theory]
    [InlineData(5u, "cutlow")]
    [InlineData(14u, "cutlow")]
    [InlineData(95001u, "cuthigh")]
    [InlineData(100000u, "cuthigh")]
    public async Task A_cut_failure_is_written_after_the_frames_cut_before_it_and_only_once(uint length, string word)
    {
        SecondLayerSender sender = SenderAfterBootstrap();
        (string[] lines, GameClientSession session, HostTestKit.LogSink sink) =
            await TraceAfterBootstrapKeepingSink(WithSecondLayer(sender, Direct24()), HeaderWithLength(length));

        string[] expected =
        {
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1",
            "DNF_FRAME dir=in cls=-1 id=-1 len=" + length + " env=" + word + " t=2",
        };
        Assert.Equal(expected, lines);
        Assert.NotEqual(FrameError.None, session.LastFrameError);

        await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromMilliseconds(100)), 10);     // 再收一次:不重复写
        await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromMilliseconds(100)), 10);
        Assert.Equal(3, sink.Lines.Length);
        Assert.Equal(expected, sink.Lines.Skip(1).ToArray());
    }

    [Fact]
    public async Task A_cut_failure_with_nothing_queued_before_it_is_written_right_away()
    {
        (string[] lines, _) = await TraceAfterBootstrap(HeaderWithLength(5));

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=-1 id=-1 len=5 env=cutlow t=1" }, lines);
    }

    /// <summary>
    /// 调用方一次只取 1 帧(stopAfterFrames=1)、出错帧之前切出了两帧:第一次调用只解码第一帧,第二帧还在队里,切帧失败那一行不能抢在它前面写;
    /// 第二次调用解码第二帧、队列空了,那一行才写——行序与到达顺序一致,且只写一次。
    /// </summary>
    [Fact]
    public async Task A_cut_failure_waits_for_every_frame_cut_before_it_even_when_the_caller_takes_one_frame_at_a_time()
    {
        var lines = new HostTestKit.LogSink();
        var pipe = new DungeonEntryPipe();
        var session = new GameClientSession(pipe, s => new SliceXorCipher(s));
        TraceInto(lines)(session);
        pipe.Push(DungeonEntryWire.BootstrapFrame());
        Assert.True(await session.ReceiveBootstrapAsync(TimeSpan.FromSeconds(5)));
        SecondLayerSender sender = SenderAfterBootstrap();
        pipe.Push(DungeonEntryWire.Join(WithSecondLayer(sender, Direct24()), WithSecondLayer(sender, Direct24()), HeaderWithLength(5)));

        List<DecodedFrame> first = await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromSeconds(2), 1), 10);

        Assert.Single(first);
        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=1 len=397 env=ok t=0",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1",
        }, lines.Lines);                                                            // 第二帧还没解码:切帧失败那一行还没写
        Assert.NotEqual(FrameError.None, session.LastFrameError);

        List<DecodedFrame> second = await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromSeconds(2), 1), 10);

        Assert.Single(second);
        string[] expected =
        {
            "DNF_FRAME dir=in cls=0 id=1 len=397 env=ok t=0",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=2",
            "DNF_FRAME dir=in cls=-1 id=-1 len=5 env=cutlow t=3",
        };
        Assert.Equal(expected, lines.Lines);
        await GatewayTestSupport.Bounded(session.ReceiveAsync(TimeSpan.FromMilliseconds(100)), 10);       // 再收一次:不重复写
        Assert.Equal(expected, lines.Lines);
    }

    // ---- 561 信封:信封帧一行,拆出的内层帧另算一行(排在后面) ----

    private static byte[] SealedEnvelopeFrame(byte[] envelopePayload)
    {
        return WithSecondLayer(SenderAfterBootstrap(), DungeonEntryWire.Envelope(envelopePayload));
    }

    [Fact]
    public async Task An_envelope_that_opens_is_one_line_and_its_inner_frame_is_the_next_line()
    {
        (string[] lines, _) = await TraceAfterBootstrap(WithSecondLayer(SenderAfterBootstrap(), Enveloped24()));

        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=561 len=84 env=ok t=1",
            "DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=2",
        }, lines);
    }

    [Fact]
    public async Task An_inner_frame_with_a_good_compressed_body_is_written_as_ok()
    {
        byte[] list = HostTestKit.ListPayload();
        byte[] envelope = HostTestKit.RealEnvelope(0, 2, UserInfoTestData.Zlib(list));

        (string[] lines, GameClientSession session) = await TraceAfterBootstrap(WithSecondLayer(SenderAfterBootstrap(), envelope));

        // 内层帧的整帧长度是它自己压缩态的长度(15 字节头 + 压缩体),不是解压后的长度
        Assert.Equal(2, lines.Length);
        Assert.Matches(new Regex(@"^DNF_FRAME dir=in cls=0 id=561 len=[0-9]+ env=ok t=1$"), lines[0]);
        string innerLength = Regex.Match(lines[1], @"^DNF_FRAME dir=in cls=0 id=2 len=([0-9]+) env=ok t=2$").Groups[1].Value;
        Assert.Equal(session.Events[^1].FrameLength.ToString(CultureInfo.InvariantCulture), innerLength);
        Assert.Equal("信封内层", session.Events[^1].Note);
        Assert.Equal(list.Length, session.Events[^1].PayloadLength);          // 交付的是解压后的明文:解压确实发生了
        Assert.NotEqual(list.Length, session.Events[^1].FrameLength - 15);
    }

    [Fact]
    public async Task An_inner_frame_with_a_bad_compressed_body_is_written_as_an_inflate_failure_while_the_envelope_line_stays_ok()
    {
        byte[] garbage = new byte[32];
        Array.Fill(garbage, (byte)0xFF);
        garbage[0] = 0x78;
        garbage[1] = 0x9C;
        byte[] envelope = HostTestKit.RealEnvelope(0, 2, garbage);

        (string[] lines, GameClientSession session) = await TraceAfterBootstrap(WithSecondLayer(SenderAfterBootstrap(), envelope));

        Assert.Equal(2, lines.Length);
        Assert.Contains(" id=561 ", lines[0]);
        Assert.EndsWith(" env=ok t=1", lines[0]);
        Assert.Contains(" id=2 ", lines[1]);
        Assert.EndsWith(" env=badinflate t=2", lines[1]);
        Assert.Contains("内层解压失败:InflateFailed", session.Events[1].Note);
    }

    [Fact]
    public async Task An_inner_frame_shorter_than_a_header_is_written_as_truncated()
    {
        byte[] inner = new byte[10];
        inner[1] = 0x84;                                            // 包号 900(小端 0x0384)
        inner[2] = 0x03;
        DungeonEntryWire.PutU32(inner, 3, 10);
        byte[] plain = AntibotTestSupport.Concat(AntibotTestSupport.AlgorithmPacket(8), inner);
        byte[] envelope = AntibotTestSupport.ValidEnvelope(16, AntibotTestSupport.SeqA, plain);

        (string[] lines, _) = await TraceAfterBootstrap(WithSecondLayer(SenderAfterBootstrap(), DungeonEntryWire.Envelope(envelope)));

        Assert.Equal(new[]
        {
            "DNF_FRAME dir=in cls=0 id=561 len=" + (15 + envelope.Length) + " env=ok t=1",
            "DNF_FRAME dir=in cls=0 id=900 len=10 env=trunc t=2",
        }, lines);
    }

    [Fact]
    public async Task An_envelope_that_cannot_be_opened_carries_the_reason_and_has_no_inner_line()
    {
        byte[] plain = AntibotTestSupport.Concat(AntibotTestSupport.AlgorithmPacket(8), DungeonEntryWire.Inner(0, 24, Marker16));
        var wrongCrc = new AntibotTestSupport.Spec { CipherAlgo = 16, AlgoField = 16, Plain = plain, Crc = AntibotTestSupport.Crc32(plain) + 1 };
        byte[] tooShort = new byte[10];

        (string[] crc, _) = await TraceAfterBootstrap(SealedEnvelopeFrame(wrongCrc.ToBytes()));
        (string[] shortOne, _) = await TraceAfterBootstrap(SealedEnvelopeFrame(tooShort));

        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=561 len=84 env=abcrc t=1" }, crc);
        Assert.Equal(new[] { "DNF_FRAME dir=in cls=0 id=561 len=25 env=abshort t=1" }, shortOne);
    }

    // ======== 四、联网会话:挂到每条频道连接上,释放时写汇总 ========

    private static (bool Outbound, int Cls, int Id) Parse(string line)
    {
        Match m = Regex.Match(line, @"^DNF_FRAME dir=(in|out) cls=(-?[0-9]+) id=(-?[0-9]+) len=([0-9]+) env=([a-z0-9]+) t=([0-9]+)$");
        Assert.True(m.Success, line);
        return (m.Groups[1].Value == "out", int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_session_traces_every_frame_of_every_channel_connection_it_makes()
    {
        var rig = new OnlineFlowRig();
        var lines = new HostTestKit.LogSink();
        OnlineClientSession client = rig.CreateSession();
        client.EnableFrameTrace(lines.Add);
        Assert.True((await client.LoginAsync(OnlineFlowRig.Account, OnlineFlowRig.Password)).IsSuccess);
        Assert.True((await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 5)).IsSuccess);
        SessionEvent[] first = client.GameSession.Events.ToArray();
        Assert.True((await GatewayTestSupport.Bounded(client.SwitchChannelAsync(9020), 5)).IsSuccess);
        SessionEvent[] second = client.GameSession.Events.ToArray();

        Assert.Equal(2, rig.Channels.Count);
        (bool, int, int)[] expected = first.Concat(second).Select(e => (e.Outbound, (int)e.PacketClass, e.PacketId)).ToArray();
        Assert.Equal(expected, lines.Lines.Select(Parse).ToArray());
        Assert.Equal(first.Length + second.Length, lines.Lines.Length);
        Assert.Matches(new Regex(@"^DNF_FRAME dir=in cls=0 id=1 len=397 env=ok t=[0-9]+$"), lines.Lines[0]);       // 第一行是启动包
        client.Dispose();
    }

    [Fact]
    public async Task Without_enabling_the_trace_a_session_writes_nothing_and_the_link_has_no_callback()
    {
        var rig = new OnlineFlowRig();
        (OnlineClientSession client, _) = await rig.Connected();

        Assert.Null(client.GameSession.FrameTrace);
        client.Dispose();
    }

    [Fact]
    public async Task Enabling_the_trace_after_the_connection_exists_attaches_it_to_that_connection()
    {
        var rig = new OnlineFlowRig();
        var lines = new HostTestKit.LogSink();
        (OnlineClientSession client, _) = await rig.Connected();
        int before = client.GameSession.Events.Count;

        client.EnableFrameTrace(lines.Add);
        OnlineSelectCharacterResult selected = await GatewayTestSupport.Bounded(client.SelectCharacterAsync(0), 5);

        Assert.True(selected.Entered);
        Assert.NotEmpty(lines.Lines);
        Assert.Equal(client.GameSession.Events.Count - before, lines.Lines.Length);
        client.Dispose();
    }

    [Fact]
    public async Task Enabling_twice_keeps_the_first_sink_and_never_writes_a_frame_twice()
    {
        var rig = new OnlineFlowRig();
        var first = new HostTestKit.LogSink();
        var second = new HostTestKit.LogSink();
        OnlineClientSession client = rig.CreateSession();
        client.EnableFrameTrace(first.Add);
        client.EnableFrameTrace(second.Add);
        Assert.True((await client.LoginAsync(OnlineFlowRig.Account, OnlineFlowRig.Password)).IsSuccess);
        Assert.True((await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 5)).IsSuccess);

        Assert.Equal(client.GameSession.Events.Count, first.Lines.Length);
        Assert.Empty(second.Lines);
        client.Dispose();
    }

    [Fact]
    public void Enabling_with_no_sink_is_rejected()
    {
        var rig = new OnlineFlowRig();
        using OnlineClientSession client = rig.CreateSession();

        Assert.Throws<ArgumentNullException>(() => client.EnableFrameTrace(null));
    }

    /// <summary>已经开着的时候再传空去处也一样被拒(不是悄悄当作"保持原样"),并且原来的去处照常收帧。</summary>
    [Fact]
    public async Task Enabling_again_with_no_sink_is_rejected_too_and_the_first_sink_keeps_receiving()
    {
        var rig = new OnlineFlowRig();
        var first = new HostTestKit.LogSink();
        OnlineClientSession client = rig.CreateSession();
        client.EnableFrameTrace(first.Add);

        Assert.Throws<ArgumentNullException>(() => client.EnableFrameTrace(null));

        Assert.True((await client.LoginAsync(OnlineFlowRig.Account, OnlineFlowRig.Password)).IsSuccess);
        Assert.True((await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 5)).IsSuccess);
        Assert.Equal(client.GameSession.Events.Count, first.Lines.Length);
        Assert.NotEmpty(first.Lines);
        client.Dispose();
    }

    /// <summary>会话的逐帧行数上限缺省就是逐帧记录器的缺省(20000),不是别的数。</summary>
    [Fact]
    public void The_session_line_cap_defaults_to_the_tracer_default_of_twenty_thousand()
    {
        Assert.Equal(20000, FrameTracer.DefaultLineCap);
        Assert.Equal(20000, new OnlineClientSessionHooks().FrameTraceLineCap);
    }

    /// <summary>会话释放时才写汇总:超过上限的帧数与写出的行数加起来恰好是会话事件条数(直接帧一帧一条事件)。</summary>
    [Fact]
    public async Task Disposing_the_session_writes_the_single_summary_when_the_cap_was_exceeded()
    {
        var rig = new OnlineFlowRig();
        rig.Hooks.FrameTraceLineCap = 2;
        var lines = new HostTestKit.LogSink();
        OnlineClientSession client = rig.CreateSession();
        client.EnableFrameTrace(lines.Add);
        Assert.True((await client.LoginAsync(OnlineFlowRig.Account, OnlineFlowRig.Password)).IsSuccess);
        Assert.True((await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 5)).IsSuccess);
        int frames = client.GameSession.Events.Count;
        Assert.True(frames > 2);
        Assert.Equal(2, lines.Lines.Length);

        client.Dispose();
        client.Dispose();

        Assert.Equal(3, lines.Lines.Length);
        Assert.Equal("DNF_FRAME summary written=2 suppressed=" + (frames - 2), lines.Lines[2]);
    }

    [Fact]
    public async Task Disposing_writes_no_summary_when_the_cap_was_not_exceeded()
    {
        var rig = new OnlineFlowRig();
        var lines = new HostTestKit.LogSink();
        OnlineClientSession client = rig.CreateSession();
        client.EnableFrameTrace(lines.Add);
        Assert.True((await client.LoginAsync(OnlineFlowRig.Account, OnlineFlowRig.Password)).IsSuccess);
        Assert.True((await GatewayTestSupport.Bounded(client.ConnectAsync(9010), 5)).IsSuccess);

        client.Dispose();

        Assert.DoesNotContain(lines.Lines, l => l.Contains("summary"));
    }
}
