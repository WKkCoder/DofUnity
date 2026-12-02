using System.Globalization;

namespace Dnf.NetFake;

/// <summary>
/// <c>dnf-netfake</c> 命令行的解析结果(从 <c>Program</c> 里拆出来,好单测选项与环境变量的解析)。
/// 解析规则与拆出之前一致;新增的只有 <c>--strict</c>、<c>--load-timeout-seconds</c>、<c>--keepalive-seconds</c>、环境变量 <c>DNF_NETFAKE_STRICT=1</c>,
/// 以及严格模式的两个故障旋钮 <c>--eplp-reject-code</c>、<c>--withhold-return-string</c>(没开严格模式时被接受但不生效,与两个时长选项一致)。
/// 另有五个<b>第一个角色的夹具选项</b> <c>--job</c>、<c>--level</c>、<c>--equip</c>、<c>--skill</c>、<c>--sp</c>:默认全关,一个都不给时输出的每个字节都与加它们之前相同;
/// 默认模式与严格模式都能用,与其余选项自由组合。
/// 再加一个严格模式的<b>翻牌等待旋钮</b> <c>--card-reveal-ms</c>(S-6;没开严格模式时同样被接受但不生效):严格模式下它缺省 4000(真服读数),
/// 所以带 <c>--strict</c> 却不给它时,1/74 之后 4 秒内的 1/75 会被静默忽略;不开严格模式时输出的每个字节都与它出现之前相同。
/// </summary>
public sealed class FakeCommandLine
{
    /// <summary>
    /// <c>-h</c>/<c>--help</c> 与参数不合法时打印的用法行(<c>Program</c> 原样输出;抽成常量好让测试钉住两个故障旋钮写进了用法)。
    /// </summary>
    public const string UsageText =
        "用法: dnf-netfake [--ready-file <路径>] [--write-dev-root <目录>] [--fault none|auth_fail|select_refused|mid_disconnect|settle_incomplete|malformed_reply] [--return-signal area|noti2] [--rooms 1..8] [--monsters 1..16] [--dungeon-id <u16>] [--channel-name <名>] [--strict] [--load-timeout-seconds <1..86400>] [--keepalive-seconds <1..86400>] [--eplp-reject-code <1..255>] [--withhold-return-string]  (严格模式也可用环境变量 DNF_NETFAKE_STRICT=1 打开;--eplp-reject-code 让结算菜单命令 1/75 被拒、回 3 字节失败应答 [0, 码, 命令],--withhold-return-string 让回城命令(1/45、执行类 1/75)被受理但不推回城通知;这两个只在严格模式生效)  [--job <0..10>] [--level <1..99>] [--equip <槽 0..21>=<物品号 1..4294967295>]... [--skill <槽 0..255>=<技能号 1..255>:<等级 0..255>]... [--sp <0..65535>]  (这五个夹具选项默认都关,只作用于第一个角色,一个都不给时与没有它们时字节一致;--equip 的槽号是宿主的装备槽编号(时装 0..9、武器 10、其余装备 11..21),--skill 的槽:0..5 主行、198..203 扩展行、6..197 只进已学列表、204 起只被计数,等级 0 占着格子但不算已学;--equip 与 --skill 都可重复,同一个槽不能给两次,--skill 至多 255 条,物品号与技能号假服不查目录;不给 --skill 就不发技能包,给了会连带一棵固定的 PvP 干扰树;--sp 是 PvE 剩余技能点,只能与 --skill 一起给)  [--card-reveal-ms <0..60000>]  (严格模式下,选牌 1/74 之后这么多毫秒内到的结算菜单命令 1/75 被静默忽略(真服的翻牌等待),缺省 4000,0 = 不等;只在严格模式生效)";

    /// <summary>--job 的最大值(职业号 0..10)。</summary>
    public const int MaxJob = 10;

    /// <summary>--level 的取值范围(1..99)。</summary>
    public const int MinLevel = 1;
    public const int MaxLevel = 99;

    /// <summary>--equip 的最大槽号(宿主的装备槽 0..21:时装 0..9、武器 10、其余 11..21;22 起宿主不认)。</summary>
    public const int MaxEquipSlot = 21;

    /// <summary>--skill 至多给几条(技能包里每棵树的条数是一个字节)。</summary>
    public const int MaxSkillEntries = 255;

    /// <summary>--card-reveal-ms 的最大值(毫秒;取值 0 到这个数,0 = 不等)。</summary>
    public const int MaxCardRevealMs = 60000;

    private readonly List<FakeEquipEntry> _equips = new();
    private readonly List<FakeSkillEntry> _skills = new();
    private bool _pveSpGiven;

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

    /// <summary>
    /// 严格模式的翻牌等待(<c>--card-reveal-ms</c>,毫秒,0 到 <see cref="MaxCardRevealMs"/>,0 = 不等;没给为 null = 用严格缺省
    /// <see cref="FakeStrictOptions.DefaultCardRevealMs"/>)。
    /// </summary>
    public int? CardRevealMs { get; private set; }

    /// <summary>夹具:第一个角色的职业(<c>--job</c>,0 到 10;没给为 null = 不改,角色保持默认职业)。</summary>
    public byte? Job { get; private set; }

    /// <summary>夹具:第一个角色的等级(<c>--level</c>,1 到 99;没给为 null = 不改)。</summary>
    public byte? Level { get; private set; }

    /// <summary>夹具:第一个角色穿着的东西(<c>--equip</c>,按给的先后;同槽至多一条)。</summary>
    public IReadOnlyList<FakeEquipEntry> Equips => _equips;

    /// <summary>夹具:第一个角色的 PvE 技能树(<c>--skill</c>,按给的先后;同槽至多一条,至多 <see cref="MaxSkillEntries"/> 条)。</summary>
    public IReadOnlyList<FakeSkillEntry> Skills => _skills;

    /// <summary>夹具:PvE 剩余技能点(<c>--sp</c>,0 到 65535;没给为 0;只有同时给了 <c>--skill</c> 才合法)。</summary>
    public ushort PveRemainSp { get; private set; }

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
                case "--card-reveal-ms":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int revealMs) || revealMs < 0 || revealMs > MaxCardRevealMs) return false;
                        cl.CardRevealMs = revealMs;
                        i++;
                        break;
                    }
                case "--job":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int job) || job < 0 || job > MaxJob) return false;
                        cl.Job = (byte)job;
                        i++;
                        break;
                    }
                case "--level":
                    {
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out int level) || level < MinLevel || level > MaxLevel) return false;
                        cl.Level = (byte)level;
                        i++;
                        break;
                    }
                case "--equip":
                    {
                        if (next == null || !TryParseEquip(next, out FakeEquipEntry equip)) return false;
                        if (cl._equips.Exists(e => e.Slot == equip.Slot)) return false;
                        cl._equips.Add(equip);
                        i++;
                        break;
                    }
                case "--skill":
                    {
                        if (next == null || !TryParseSkill(next, out FakeSkillEntry skill)) return false;
                        if (cl._skills.Count >= MaxSkillEntries || cl._skills.Exists(s => s.Slot == skill.Slot)) return false;
                        cl._skills.Add(skill);
                        i++;
                        break;
                    }
                case "--sp":
                    {
                        if (next == null || !ushort.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out ushort sp)) return false;
                        cl.PveRemainSp = sp;
                        cl._pveSpGiven = true;
                        i++;
                        break;
                    }
                case "-h":
                case "--help":
                    cl.Help = true;
                    result = cl;
                    return true;
                default:
                    return false;
            }
        }

        // --sp 没有 --skill 就没有地方可写(不发技能包):静默无效不如直接报错;放在循环之后,与两个选项的先后无关
        if (cl._pveSpGiven && cl._skills.Count == 0) return false;

        result = cl;
        return true;
    }

    /// <summary>
    /// 解析 <c>--equip</c> 的值 <c>&lt;槽&gt;=&lt;物品号&gt;</c>:槽 0 到 <see cref="MaxEquipSlot"/>,物品号 1 到 4294967295(0 在线上表示空槽,不收);
    /// 只收纯数字(与其余选项一致,拒绝正负号与空白)。
    /// </summary>
    private static bool TryParseEquip(string text, out FakeEquipEntry entry)
    {
        entry = default;
        int eq = text.IndexOf('=');
        if (eq < 0) return false;
        if (!int.TryParse(text.Substring(0, eq), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) || slot < 0 || slot > MaxEquipSlot) return false;
        if (!uint.TryParse(text.Substring(eq + 1), NumberStyles.None, CultureInfo.InvariantCulture, out uint itemId) || itemId == 0) return false;
        entry = new FakeEquipEntry((byte)slot, itemId);
        return true;
    }

    /// <summary>
    /// 解析 <c>--skill</c> 的值 <c>&lt;槽&gt;=&lt;技能号&gt;:&lt;等级&gt;</c>:槽 0 到 255,技能号 1 到 255(0 在线上表示该槽空,不收),等级 0 到 255;只收纯数字。
    /// </summary>
    private static bool TryParseSkill(string text, out FakeSkillEntry entry)
    {
        entry = default;
        int eq = text.IndexOf('=');
        if (eq < 0) return false;
        string rest = text.Substring(eq + 1);
        int colon = rest.IndexOf(':');
        if (colon < 0) return false;
        if (!int.TryParse(text.Substring(0, eq), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) || slot < 0 || slot > 255) return false;
        if (!int.TryParse(rest.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int skillId) || skillId < 1 || skillId > 255) return false;
        if (!int.TryParse(rest.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int level) || level < 0 || level > 255) return false;
        entry = new FakeSkillEntry((byte)slot, (byte)skillId, (byte)level);
        return true;
    }

    /// <summary>
    /// 严格模式的启动行(<c>Program</c> 先于就绪行打印):装载超时与保活间隔之后,<b>只有给了的旋钮</b>才追加
    /// <c> eplp_reject_code=&lt;码&gt;</c>、<c> withhold_return_string=on</c> 与 <c> card_reveal_ms=&lt;毫秒&gt;</c>(按这个先后)——
    /// 三个旋钮都没给时,这一行与加旋钮之前字节一致(没给 <c>--card-reveal-ms</c> 时生效的是严格缺省 4000,不写进这一行)。
    /// </summary>
    public string StrictStartLine()
    {
        string knobs = (EplpRejectCode.HasValue ? " eplp_reject_code=" + EplpRejectCode.Value : string.Empty)
            + (WithholdReturnString ? " withhold_return_string=on" : string.Empty)
            + (CardRevealMs.HasValue ? " card_reveal_ms=" + CardRevealMs.Value : string.Empty);
        return "DNF_NETFAKE strict on load_timeout_s=" + LoadTimeoutSeconds + " keepalive_s=" + KeepaliveSeconds + knobs;
    }

    /// <summary>
    /// 按命令行造剧本:房间沿 X 轴排成一行(第 r 间格 (r, 0)、地图号 905+r、怪编号 9100+100r+m),开副本权限含 <see cref="DungeonId"/>;
    /// 严格模式只置开关、两个时长与三个旋钮(两个故障旋钮、翻牌等待;日志去处由调用方设)。夹具选项只落到第一个角色(<c>Characters[0]</c>)上,没给的字段保持剧本默认值。
    /// </summary>
    public FakeChannelScenario ToScenario()
    {
        var scenario = new FakeChannelScenario
        {
            Fault = Fault,
            ReturnSignal = ReturnSignal,
            ChannelName = ChannelName,
        };
        FakeCharacterDef first = scenario.Characters[0];
        if (Job.HasValue) first.Job = Job.Value;
        if (Level.HasValue) first.Level = Level.Value;
        first.Equips.AddRange(_equips);
        first.Skills.AddRange(_skills);
        first.PveRemainSp = PveRemainSp;
        if (Strict)
        {
            scenario.Strict.Enabled = true;
            scenario.Strict.LoadTimeout = TimeSpan.FromSeconds(LoadTimeoutSeconds);
            scenario.Strict.KeepaliveInterval = TimeSpan.FromSeconds(KeepaliveSeconds);
            scenario.Strict.EplpRejectCode = EplpRejectCode;
            scenario.Strict.WithholdReturnString = WithholdReturnString;
            if (CardRevealMs.HasValue)
            {
                scenario.Strict.CardRevealMs = CardRevealMs.Value;      // 没给就留严格缺省(FakeStrictOptions.DefaultCardRevealMs)
            }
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
