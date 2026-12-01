using System;
using System.Diagnostics;
using System.Globalization;
using Dnf.Net.Frame;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 逐帧诊断记录里的"信封结果"(B12 的 <c>env=</c> 字段)。取值只有下面这些固定的小写词,不含任何载荷内容:
    /// 帧层(帧头、解密、校验)的结果、第二层校验、切帧错误,以及 561 号反作弊信封能不能拆开。
    /// </summary>
    public static class FrameEnvelopeToken
    {
        /// <summary>帧头、解密、校验都通过(561 信封帧还要拆得开)。</summary>
        public const string Ok = "ok";

        /// <summary>帧本身通过,第二层校验不符(只记录、不拒收,帧照常交付)。</summary>
        public const string SecondLayerMismatch = "bad2";

        /// <summary>字节数不足一个帧头。</summary>
        public const string Truncated = "trunc";

        /// <summary>头里的整帧长度与字节数不等。</summary>
        public const string BadLength = "badlen";

        /// <summary>校验值与密文不符。</summary>
        public const string BadChecksum = "badcrc";

        /// <summary>需要会话密码但还没有(启动包之前)。</summary>
        public const string NoCipher = "nocipher";

        /// <summary>会话解密失败。</summary>
        public const string BadCipher = "badcipher";

        /// <summary>压缩包的载荷不是合法的 zlib 数据。</summary>
        public const string BadInflate = "badinflate";

        /// <summary>解压后超过单包缓冲上限。</summary>
        public const string TooLarge = "toolarge";

        /// <summary>发送:会话加密失败。</summary>
        public const string BadEncrypt = "badenc";

        /// <summary>发送:整帧长度超出布局允许的上限。</summary>
        public const string FrameTooLarge = "framelarge";

        /// <summary>切帧:头里的整帧长度小于布局下限。</summary>
        public const string CutBelowMinimum = "cutlow";

        /// <summary>切帧:头里的整帧长度大于布局上限。</summary>
        public const string CutAboveMaximum = "cuthigh";

        /// <summary>枚举里出现了这里还没有登记的新值(防御:不抛异常、不丢行)。</summary>
        public const string Other = "other";

        /// <summary>帧层状态到词。</summary>
        public static string From(FrameStatus status)
        {
            switch (status)
            {
                case FrameStatus.Ok: return Ok;
                case FrameStatus.TruncatedHeader: return Truncated;
                case FrameStatus.LengthMismatch: return BadLength;
                case FrameStatus.ChecksumMismatch: return BadChecksum;
                case FrameStatus.NoCipher: return NoCipher;
                case FrameStatus.CipherFailed: return BadCipher;
                case FrameStatus.InflateFailed: return BadInflate;
                case FrameStatus.PayloadTooLarge: return TooLarge;
                case FrameStatus.EncryptFailed: return BadEncrypt;
                case FrameStatus.FrameTooLarge: return FrameTooLarge;
                default: return Other;
            }
        }

        /// <summary>切帧错误到词。</summary>
        public static string From(FrameError error)
        {
            switch (error)
            {
                case FrameError.LengthBelowMinimum: return CutBelowMinimum;
                case FrameError.LengthAboveMaximum: return CutAboveMaximum;
                default: return Other;
            }
        }

        /// <summary>561 信封拆包结果到词(成功是 <see cref="Ok"/>,失败都以 ab 开头)。</summary>
        public static string From(AntibotEnvelopeStatus status)
        {
            switch (status)
            {
                case AntibotEnvelopeStatus.Ok: return Ok;
                case AntibotEnvelopeStatus.NullPayload: return "abnull";
                case AntibotEnvelopeStatus.TooShort: return "abshort";
                case AntibotEnvelopeStatus.LengthPrefixMismatch: return "ablenpfx";
                case AntibotEnvelopeStatus.BadHeaderLength: return "abhdr";
                case AntibotEnvelopeStatus.TotalOutOfRange: return "abtotal";
                case AntibotEnvelopeStatus.Truncated: return "abtrunc";
                case AntibotEnvelopeStatus.BadAlgorithm: return "abalgo";
                case AntibotEnvelopeStatus.CipherFailed: return "abcipher";
                case AntibotEnvelopeStatus.CrcMismatch: return "abcrc";
                case AntibotEnvelopeStatus.BadAlgorithmPacket: return "abpkt";
                case AntibotEnvelopeStatus.InnerTooShort: return "abinshort";
                case AntibotEnvelopeStatus.InnerLengthMismatch: return "abinlen";
                default: return Other;
            }
        }
    }

    /// <summary>
    /// 一帧的逐帧诊断记录(B12):方向、类号、包号、整帧长度与信封结果。没有载荷,也没有载荷的任何字节;
    /// 类号、包号取不到时(切帧失败)是 -1,此时长度是切帧失败的那个帧头里写的整帧长度,发送编码失败时长度是 0。
    /// </summary>
    public readonly struct FrameTraceEntry
    {
        /// <summary>创建记录。</summary>
        public FrameTraceEntry(bool outbound, int packetClass, int packetId, int length, string envelope)
        {
            Outbound = outbound;
            PacketClass = packetClass;
            PacketId = packetId;
            Length = length;
            Envelope = envelope ?? FrameEnvelopeToken.Other;
        }

        /// <summary>true 为客户端发出(<c>out</c>),false 为服务端发来(<c>in</c>)。</summary>
        public bool Outbound { get; }

        /// <summary>类号(0 = 通知,1 = 命令);取不到是 -1。</summary>
        public int PacketClass { get; }

        /// <summary>包号;取不到是 -1。</summary>
        public int PacketId { get; }

        /// <summary>整帧字节数(含头)。</summary>
        public int Length { get; }

        /// <summary>信封结果,取值见 <see cref="FrameEnvelopeToken"/>。</summary>
        public string Envelope { get; }
    }

    /// <summary>
    /// 逐帧诊断日志的写手(B12,<c>-dnfframelog</c>):把 <see cref="FrameTraceEntry"/> 排成一行 <c>DNF_FRAME dir=in cls=0 id=24 len=31 env=ok t=1234</c> 交给 <paramref name="sink"/>。
    /// <list type="bullet">
    /// <item>一个会话一个写手;<c>t</c> 是自写手创建起的毫秒数。每行只有方向、类号、包号、整帧长度、信封结果与毫秒数,绝不含载荷内容(连头几个字节也没有)。</item>
    /// <item>每个会话最多写 <see cref="DefaultLineCap"/> 行;超出的帧只计数,会话收尾(<see cref="Complete"/>)时写唯一一行汇总 <c>DNF_FRAME summary written=&lt;n&gt; suppressed=&lt;m&gt;</c>(没有超出就不写)。</item>
    /// <item>线程安全:收、发可能在不同线程上同时调用 <see cref="Record"/>;行序、计数与"一帧只写一次"都在同一把锁里保证。</item>
    /// <item>不依赖 Unity 与客户端层:去处由调用方给(宿主接 <c>Debug.Log</c>)。</item>
    /// </list>
    /// </summary>
    public sealed class FrameTracer
    {
        /// <summary>每个会话最多写的帧行数(汇总行不算)。</summary>
        public const int DefaultLineCap = 20000;

        private readonly object _gate = new object();
        private readonly Action<string> _sink;
        private readonly int _lineCap;
        private readonly Func<long> _elapsedMs;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _written;
        private long _suppressed;
        private bool _completed;

        /// <summary>创建写手。<paramref name="elapsedMs"/> 只给测试换时钟;缺省用单调时钟,从创建起算。</summary>
        public FrameTracer(Action<string> sink, int lineCap = DefaultLineCap, Func<long> elapsedMs = null)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _lineCap = lineCap < 0 ? 0 : lineCap;
            _elapsedMs = elapsedMs;
        }

        /// <summary>已写出的帧行数(汇总行不算)。</summary>
        public long Written
        {
            get { lock (_gate) { return _written; } }
        }

        /// <summary>因为超过上限而没写的帧数。</summary>
        public long Suppressed
        {
            get { lock (_gate) { return _suppressed; } }
        }

        /// <summary>记一帧:没超上限就写一行,超了只计数;收尾之后的帧一概忽略。可在任意线程上调用。</summary>
        public void Record(FrameTraceEntry entry)
        {
            lock (_gate)
            {
                if (_completed)
                {
                    return;
                }
                if (_written >= _lineCap)
                {
                    _suppressed++;
                    return;
                }
                _written++;
                _sink(Format(entry, _elapsedMs != null ? _elapsedMs() : _clock.ElapsedMilliseconds));
            }
        }

        /// <summary>会话收尾:超过上限时写唯一一行汇总。可重复调用,只有第一次有效;之后的帧不再写。</summary>
        public void Complete()
        {
            lock (_gate)
            {
                if (_completed)
                {
                    return;
                }
                _completed = true;
                if (_suppressed > 0)
                {
                    _sink(FormatSummary(_written, _suppressed));
                }
            }
        }

        /// <summary>一帧的日志行(整数一律按不变区域格式)。</summary>
        internal static string Format(FrameTraceEntry entry, long elapsedMs)
        {
            return "DNF_FRAME dir=" + (entry.Outbound ? "out" : "in")
                + " cls=" + entry.PacketClass.ToString(CultureInfo.InvariantCulture)
                + " id=" + entry.PacketId.ToString(CultureInfo.InvariantCulture)
                + " len=" + entry.Length.ToString(CultureInfo.InvariantCulture)
                + " env=" + entry.Envelope
                + " t=" + elapsedMs.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>汇总行。</summary>
        internal static string FormatSummary(long written, long suppressed)
        {
            return "DNF_FRAME summary written=" + written.ToString(CultureInfo.InvariantCulture)
                + " suppressed=" + suppressed.ToString(CultureInfo.InvariantCulture);
        }
    }
}
