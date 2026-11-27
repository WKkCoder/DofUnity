using System.Net.Sockets;
using System.Text;
using Dnf.Net.Frame;
using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 把读到的字节原样记下来的流包装(只记服务端到客户端方向):测试拿它对假服务端发出的整条字节流做摘要。
/// </summary>
internal sealed class RecordingStream : Stream
{
    private readonly Stream _inner;
    private readonly MemoryStream _recorded = new();
    private readonly object _gate = new();

    public RecordingStream(Stream inner)
    {
        _inner = inner;
    }

    public byte[] Recorded
    {
        get
        {
            lock (_gate)
            {
                return _recorded.ToArray();
            }
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = _inner.Read(buffer, offset, count);
        Record(buffer, offset, n);
        return n;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        int n = await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
        Record(buffer, offset, n);
        return n;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int n = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (n > 0)
        {
            lock (_gate)
            {
                _recorded.Write(buffer.Span.Slice(0, n));
            }
        }
        return n;
    }

    private void Record(byte[] buffer, int offset, int n)
    {
        if (n <= 0)
        {
            return;
        }
        lock (_gate)
        {
            _recorded.Write(buffer, offset, n);
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => _inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => _inner.WriteAsync(buffer, cancellationToken);

    public override void Flush() => _inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>
/// 测试用的原始协议客户端:真 <see cref="GameClientSession"/>(真 14 槽密码、真第二层校验)跑在回环 TCP 上,
/// 给假服务端发命令、按"外层帧数"等回应,并把服务端发来的整条字节流记下来。
/// </summary>
internal sealed class FakeProtocolClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly RecordingStream _stream;
    private readonly List<DecodedFrame> _frames = new();

    private FakeProtocolClient(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = new RecordingStream(tcp.GetStream());
        Session = new GameClientSession(_stream, null, () => 0x5A);
    }

    public GameClientSession Session { get; }

    /// <summary>服务端到客户端方向收到的全部原始字节(含启动包)。</summary>
    public byte[] RecordedBytes => _stream.Recorded;

    public static async Task<FakeProtocolClient> ConnectAsync(int port)
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(System.Net.IPAddress.Loopback, port).ConfigureAwait(false);
        var client = new FakeProtocolClient(tcp);
        bool ok = await client.Session.ReceiveBootstrapAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.True(ok, "没有收到假服务端的启动包");
        return client;
    }

    /// <summary>已解出的帧(含信封内层的副本),按到达顺序;载荷是解密、解压之后的明文(会话加密补的零仍在末尾)。</summary>
    public IReadOnlyList<DecodedFrame> Frames => _frames;

    /// <summary>某个类与包号的全部帧(含信封内层副本)。</summary>
    public List<DecodedFrame> FramesOf(PacketClass packetClass, int packetId)
    {
        var list = new List<DecodedFrame>();
        foreach (DecodedFrame frame in _frames)
        {
            if (frame.Header.Class == packetClass && frame.Header.PacketId == packetId)
            {
                list.Add(frame);
            }
        }
        return list;
    }

    private async Task PumpAsync(int windowMs)
    {
        List<DecodedFrame> got = await Session.ReceiveAsync(TimeSpan.FromMilliseconds(windowMs)).ConfigureAwait(false);
        _frames.AddRange(got);
    }

    /// <summary>已收到的"外层帧"数(信封内层的副本不算)。</summary>
    public int OuterFrames
    {
        get
        {
            int n = 0;
            foreach (SessionEvent e in Session.Events)
            {
                if (!e.Outbound && !e.Note.StartsWith("信封内层", StringComparison.Ordinal))
                {
                    n++;
                }
            }
            return n;
        }
    }

    /// <summary>服务端发来的事件(脱敏记录),按到达顺序,含信封内层副本。</summary>
    public SessionEvent[] Inbound
    {
        get
        {
            var list = new List<SessionEvent>();
            foreach (SessionEvent e in Session.Events)
            {
                if (!e.Outbound)
                {
                    list.Add(e);
                }
            }
            return list.ToArray();
        }
    }

    /// <summary>发一条命令(类 1)。</summary>
    public async Task SendAsync(ushort packetId, byte[] payload = null)
    {
        FrameStatus status = await Session.SendAsync(PacketClass.Cmd, packetId, payload ?? Array.Empty<byte>()).ConfigureAwait(false);
        Assert.Equal(FrameStatus.Ok, status);
    }

    /// <summary>发一条命令,并等服务端推来 <paramref name="expectedNewOuterFrames"/> 个新的外层帧(超时断言失败)。</summary>
    public async Task SendAndWaitAsync(ushort packetId, byte[] payload, int expectedNewOuterFrames, int timeoutMs = 5000)
    {
        int target = OuterFrames + expectedNewOuterFrames;
        await SendAsync(packetId, payload).ConfigureAwait(false);
        Assert.True(await WaitOuterFramesAsync(target, timeoutMs).ConfigureAwait(false),
            "命令 1/" + packetId + " 之后没等到 " + expectedNewOuterFrames + " 个新外层帧(实际新增 " + (OuterFrames - (target - expectedNewOuterFrames)) + ")");
    }

    /// <summary>登录命令:用户名决定"同账号"(假服务端在严格模式下按它认重复登录)。</summary>
    public Task LoginAsync(string userName = "player_01")
    {
        var request = new LoginRequest
        {
            PatchTime = 0,
            Token = Encoding.ASCII.GetBytes("synthetic-token"),
            UserName = Encoding.ASCII.GetBytes(userName),
            PasswordBlock = Encoding.ASCII.GetBytes("synthetic-pw"),
            LoginMode = 0,
            MouseCipher = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            DataVersion = 7,
            ClientParam = 0,
            ServerGroup = 0,
            LocalAddress = 0,
        };
        return SendAsync(LoginRequest.PacketId, request.Build());
    }

    /// <summary>读帧,直到外层帧总数达到 <paramref name="totalOuterFrames"/>(含启动包),或超时返回 false。</summary>
    public async Task<bool> WaitOuterFramesAsync(int totalOuterFrames, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (OuterFrames < totalOuterFrames && watch.ElapsedMilliseconds < timeoutMs && !Session.PeerClosed)
        {
            await PumpAsync(40).ConfigureAwait(false);
        }
        return OuterFrames >= totalOuterFrames;
    }

    /// <summary>读帧一小段时间;返回这段时间里新增的外层帧数(用来断言"静默忽略":什么都没来)。</summary>
    public async Task<int> ReadForAsync(int windowMs)
    {
        int before = OuterFrames;
        await PumpAsync(windowMs).ConfigureAwait(false);
        return OuterFrames - before;
    }

    /// <summary>等对端关闭连接(读到流结束),或超时返回 false。</summary>
    public async Task<bool> WaitPeerClosedAsync(int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!Session.PeerClosed && watch.ElapsedMilliseconds < timeoutMs)
        {
            await PumpAsync(40).ConfigureAwait(false);
        }
        return Session.PeerClosed;
    }

    public void Dispose()
    {
        try
        {
            _tcp.Dispose();
        }
        catch
        {
        }
    }
}
