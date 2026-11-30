using System.Globalization;

namespace Dnf.NetFake;

/// <summary>
/// <c>dnf-netfake</c> 命令行的解析结果(从 <c>Program</c> 里拆出来,好单测选项与环境变量的解析)。
/// 解析规则与拆出之前一致;新增的只有 <c>--strict</c>、<c>--load-timeout-seconds</c>、<c>--keepalive-seconds</c>、环境变量 <c>DNF_NETFAKE_STRICT=1</c>,
/// 以及严格模式的两个故障旋钮 <c>--eplp-reject-code</c>、<c>--withhold-return-string</c>(没开严格模式时被接受但不生效,与两个时长选项一致)。
/// </summary>
public sealed class FakeCommandLine
{
    /// <summary>
    /// <c>-h</c>/<c>--help</c> 与参数不合法时打印的用法行(<c>Program</c> 原样输出;抽成常量好让测试钉住两个故障旋钮写进了用法)。
    /// </summary>
    public const string UsageText =
        "用法: dnf-netfake [--ready-file <路径>] [--write-dev-root <目录>] [--fault none|auth_fail|select_refused|mid_disconnect|settle_incomplete|malformed_reply] [--return-signal area|noti2] [--rooms 1..8] [--monsters 1..16] [--dungeon-id <u16>] [--channel-name <名>] [--strict] [--load-timeout-seconds <1..86400>] [--keepalive-seconds <1..86400>] [--eplp-reject-code <1..255>] [--withhold-return-string]  (严格模式也可用环境变量 DNF_NETFAKE_STRICT=1 打开;--eplp-reject-code 让结算菜单命令 1/75 被拒、回 3 字节失败应答 [0, 码, 命令],--withhold-return-string 让回城命令(1/45、执行类 1/75)被受理但不推回城通知;这两个只在严格模式生效)";

    /// <summary>就绪文件路径(写入三个端口,供脚本读;不进日志)。</summary>
    public string ReadyFile { get; private set; }

    /// <summary>合成开发根目录(写出供开发版播放器用的合成配置)。</summary>
    public string DevRootDir { get; private set; }

    public FakeFaultMode Fault { get; private set; } = FakeFaultMode.None;
    public FakeReturnSignalMode ReturnSignal { get; private set; } = FakeReturnSignalMode.AreaPair;

    /// <summary>每间房的怪数(1 到 16)。</summary>
    public int MonsterCount { get; private set; } = 2;

    /// <summary>房间数(1 到 8)。</summary>
    public int RoomCount { get; private set; } = 1;

    public ushort DungeonId { get; private set; } = 1;
    public string ChannelName { get; private set; } = "syn01";

    /// <summary>严格模式:<c>--strict</c> 或环境变量 <c>DNF_NETFAKE_STRICT=1</c> 打开。</summary>
    public bool Strict { get; private set; }

    /// <summary>严格模式的装载超时(秒,1 到 86400,缺省 120)。</summary>
    public int LoadTimeoutSeconds { get; private set; } = 120;

    /// <summary>严格模式的保活间隔(秒,1 到 86400,缺省 300)。</summary>
    public int KeepaliveSeconds { get; private set; } = 300;

    /// <summary>严格模式的 1/75 专用拒绝码(<c>--eplp-reject-code</c>,1 到 255;没给为 null = 不拒绝)。</summary>
    public byte? EplpRejectCode { get; private set; }

    /// <summary>严格模式的"扣住回城串"旋钮(<c>--withhold-return-string</c>)。</summary>
    public bool WithholdReturnString { get; private set; }

    /// <summary>是 <c>-h</c> 或 <c>--help</c>。</summary>
    public bool Help { get; private set; }

    /// <summary>
    /// 解析命令行。参数不合法返回 false(调用方打印用法、退出码 64);<c>-h</c>/<c>--help</c> 返回 true 且 <see cref="Help"/> 为真。
    /// </summary>
    /// <param name="args">命令行参数。</param>
    /// <param name="strictEnvironmentValue"><c>DNF_NETFAKE_STRICT</c> 环境变量的取值(没设为 null)。</param>
    /// <param name="result">解析结果;失败为 null。</param>
    public static bool TryParse(string[] args, string strictEnvironmentValue, out FakeCommandLine result)
    {
        result = null;
        var cl = new FakeCommandLine
        {
            Strict = FakeStrictOptions.IsEnabledByEnvironmentValue(strictEnvironmentValue),
        };

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string next = i + 1 < args.Length ? args[i + 1] : null;
            switch (a)
            {
                case "--ready-file":
                    if (next == null) return false;
                    cl.ReadyFile = next;
                    i++;
                    break;
                case "--write-dev-root":
                    if (next == null) return false;
                    cl.DevRootDir = next;
                    i++;
                    break;
                case "--fault":
                    if (next == null || !TryParseFault(next, out FakeFaultMode fault)) return false;
                    cl.Fault = fault;
                    i++;
                    break;
                case "--return-signal":
                    if (next == "noti2") cl.ReturnSignal = FakeReturnSignalMode.Noti2;
                    else if (next == "area") cl.ReturnSignal = FakeReturnSignalMode.AreaPair;
                    else return false;
                    i++;
                    break;
                case "--monsters":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int monsters) || monsters < 1 || monsters > 16) return false;
                        cl.MonsterCount = monsters;
                        i++;
                        break;
                    }
                case "--rooms":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int rooms) || rooms < 1 || rooms > 8) return false;
                        cl.RoomCount = rooms;
                        i++;
                        break;
                    }
                case "--dungeon-id":
                    {
                        if (next == null || !ushort.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out ushort dungeonId)) return false;
                        cl.DungeonId = dungeonId;
                        i++;
                        break;
                    }
                case "--channel-name":
                    if (string.IsNullOrEmpty(next)) return false;
                    cl.ChannelName = next;
                    i++;
                    break;
                case "--strict":
                    cl.Strict = true;
                    break;
                case "--load-timeout-seconds":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) || seconds < 1 || seconds > 86400) return false;
                        cl.LoadTimeoutSeconds = seconds;
                        i++;
                        break;
                    }
                case "--keepalive-seconds":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) || seconds < 1 || seconds > 86400) return false;
                        cl.KeepaliveSeconds = seconds;
                        i++;
                        break;
                    }
                case "--eplp-reject-code":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int code) || code < 1 || code > 255) return false;
                        cl.EplpRejectCode = (byte)code;
                        i++;
                        break;
                    }
                case "--withhold-return-string":
                    cl.WithholdReturnString = true;
                    break;
                case "-h":
                case "--help":
                    cl.Help = true;
                    result = cl;
                    return true;
                default:
                    return false;
            }
        }

        result = cl;
        return true;
    }

    /// <summary>
    /// 严格模式的启动行(<c>Program</c> 先于就绪行打印):装载超时与保活间隔之后,<b>只有给了的故障旋钮</b>才追加
    /// <c> eplp_reject_code=&lt;码&gt;</c> 与 <c> withhold_return_string=on</c>——两个旋钮都没给时,这一行与加旋钮之前字节一致。
    /// </summary>
    public string StrictStartLine()
    {
        string knobs = (EplpRejectCode.HasValue ? " eplp_reject_code=" + EplpRejectCode.Value : string.Empty)
            + (WithholdReturnString ? " withhold_return_string=on" : string.Empty);
        return "DNF_NETFAKE strict on load_timeout_s=" + LoadTimeoutSeconds + " keepalive_s=" + KeepaliveSeconds + knobs;
    }

    /// <summary>
    /// 按命令行造剧本:房间沿 X 轴排成一行(第 r 间格 (r, 0)、地图号 905+r、怪编号 9100+100r+m),开副本权限含 <see cref="DungeonId"/>;
    /// 严格模式只置开关与两个时长(日志去处由调用方设)。
    /// </summary>
    public FakeChannelScenario ToScenario()
    {
        var scenario = new FakeChannelScenario
        {
            Fault = Fault,
            ReturnSignal = ReturnSignal,
            ChannelName = ChannelName,
        };
        if (Strict)
        {
            scenario.Strict.Enabled = true;
            scenario.Strict.LoadTimeout = TimeSpan.FromSeconds(LoadTimeoutSeconds);
            scenario.Strict.KeepaliveInterval = TimeSpan.FromSeconds(KeepaliveSeconds);
            scenario.Strict.EplpRejectCode = EplpRejectCode;
            scenario.Strict.WithholdReturnString = WithholdReturnString;
        }
        if (!scenario.Permissions.Exists(p => p.DungeonId == DungeonId))
        {
            scenario.Permissions.Add((DungeonId, 3));
        }
        scenario.Rooms.Clear();
        for (int r = 0; r < RoomCount; r++)
        {
            int[] mobs = new int[MonsterCount];
            for (int m = 0; m < MonsterCount; m++)
            {
                mobs[m] = 9100 + (r * 100) + m;
            }
            scenario.Rooms.Add(new FakeRoomSpec
            {
                CellX = (byte)r,
                CellY = 0,
                MapId = (ushort)(905 + r),
                MonsterServerIds = mobs,
            });
        }
        return scenario;
    }

    private static bool TryParseFault(string s, out FakeFaultMode fault)
    {
        switch (s)
        {
            case "none": fault = FakeFaultMode.None; return true;
            case "auth_fail": fault = FakeFaultMode.AuthFail; return true;
            case "select_refused": fault = FakeFaultMode.SelectRefused; return true;
            case "mid_disconnect": fault = FakeFaultMode.MidDisconnect; return true;
            case "settle_incomplete": fault = FakeFaultMode.SettleIncomplete; return true;
            case "malformed_reply": fault = FakeFaultMode.MalformedReply; return true;
            default: fault = FakeFaultMode.None; return false;
        }
    }
}
