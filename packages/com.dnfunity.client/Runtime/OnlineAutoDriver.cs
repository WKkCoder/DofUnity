using System;
using System.Collections.Generic;
using System.Globalization;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>
    /// 联网全流程无人值守驱动参数(<c>-dnfonlineauto</c>,r20-e2e)。
    /// 不含任何凭据(账号与口令沿用既有 <c>-dnfnetroot</c> / <c>dnf-online.conf</c>),<see cref="ToString"/> 不回显敏感信息。
    /// </summary>
    public sealed class OnlineAutoOptions
    {
        /// <summary>最短清图时间上限(秒)。</summary>
        public const int MaxMinClearTimeSeconds = 3600;

        /// <summary>最大副本模式值(0..4)。</summary>
        public const int MaxDungeonMode = 4;

        /// <summary>角色门的等级上限可设的最小值(S-2)。</summary>
        public const int MinLevelLimit = 1;

        /// <summary>角色门的等级上限可设的最大值(S-2)。</summary>
        public const int MaxLevelLimit = 99;

        /// <summary>击杀上限可设的最小值(S-2)。</summary>
        public const int MinKillLimit = 1;

        /// <summary>击杀上限可设的最大值(S-2)。</summary>
        public const int MaxKillLimit = 9999;

        /// <summary>只进城模式缺省停留的秒数(S-2;<c>-dnfonlineauto-townsec</c> 没给时用它)。</summary>
        public const int DefaultTownStaySeconds = 3;

        /// <summary>只进城停留秒数可设的最小值(0 = 进城即收场,S-2)。</summary>
        public const int MinTownSeconds = 0;

        /// <summary>只进城停留秒数可设的最大值(S-2)。</summary>
        public const int MaxTownSeconds = 300;

        /// <summary>选角界面停留秒数可设的最小值(0 = 不停留,S-5)。</summary>
        public const int MinSelectSeconds = 0;

        /// <summary>选角界面停留秒数可设的最大值(S-5)。远小于服务端 300 秒一次的心跳间隔;外壳 60 秒的请求超时只管在途请求,空闲的选角页不触发它,所以停满 60 秒也碰不到。</summary>
        public const int MaxSelectSeconds = 60;

        /// <summary>按键时间表文本的长度上限(字符,V2a;<c>-dnfonlineauto-keys</c>)。</summary>
        public const int MaxKeyScriptLength = 512;

        /// <summary>按键时间表的项数上限(V2a)。</summary>
        public const int MaxKeyScriptItems = 64;

        /// <summary>按键时间表里每一项时刻的上限(秒,V2a;下限 0)。</summary>
        public const int MaxKeyScriptSeconds = 3600;

        private readonly SettlementChoice[] _settlementChoices;

        public OnlineAutoOptions(
            int characterSlot = 0,
            int? dungeonId = null,
            int dungeonMode = 0,
            IReadOnlyList<SettlementChoice> settlementChoices = null,
            int minClearTimeSeconds = 0,
            int? maxLevel = null,
            bool requireSlayer = false,
            int? killLimit = null,
            bool startRoomOnly = false,
            bool townOnly = false,
            int? townSeconds = null,
            bool townReselect = false,
            int? selectSeconds = null,
            string keyScript = null)
        {
            if (characterSlot < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(characterSlot), characterSlot, "角色槽位不能为负数");
            }
            if (dungeonId.HasValue && (dungeonId.Value < 0 || dungeonId.Value > ushort.MaxValue))
            {
                throw new ArgumentOutOfRangeException(nameof(dungeonId), dungeonId, "副本编号必须在 0..65535");
            }
            if (dungeonMode < 0 || dungeonMode > MaxDungeonMode)
            {
                throw new ArgumentOutOfRangeException(nameof(dungeonMode), dungeonMode, "副本模式必须在 0..4");
            }
            if (minClearTimeSeconds < 0 || minClearTimeSeconds > MaxMinClearTimeSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(minClearTimeSeconds), minClearTimeSeconds, "最短清图时间必须在 0..3600 秒");
            }
            if (maxLevel.HasValue && (maxLevel.Value < MinLevelLimit || maxLevel.Value > MaxLevelLimit))
            {
                throw new ArgumentOutOfRangeException(nameof(maxLevel), maxLevel, "等级上限必须在 1..99");
            }
            if (killLimit.HasValue && (killLimit.Value < MinKillLimit || killLimit.Value > MaxKillLimit))
            {
                throw new ArgumentOutOfRangeException(nameof(killLimit), killLimit, "击杀上限必须在 1..9999");
            }
            if (townSeconds.HasValue && (townSeconds.Value < MinTownSeconds || townSeconds.Value > MaxTownSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(townSeconds), townSeconds, "只进城停留秒数必须在 0..300");
            }
            if (selectSeconds.HasValue && (selectSeconds.Value < MinSelectSeconds || selectSeconds.Value > MaxSelectSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(selectSeconds), selectSeconds, "选角停留秒数必须在 0..60");
            }
            if (!townOnly && (townSeconds.HasValue || townReselect))
            {
                throw new ArgumentException("停留秒数与回选角只能和只进城同用", nameof(townOnly));
            }
            if (townOnly && (killLimit.HasValue || startRoomOnly))
            {
                throw new ArgumentException("只进城不进副本,不能和击杀上限、只清起始房同用", nameof(townOnly));
            }
            int keyItems = 0;
            if (keyScript != null && !TryValidateKeyScript(keyScript, out keyItems))
            {
                throw new ArgumentException("按键时间表不合法(格式、动作、长度、项数或时刻越界)", nameof(keyScript));
            }
            if (townOnly && keyScript != null)
            {
                throw new ArgumentException("只进城不进副本,不能和按键时间表同用", nameof(townOnly));
            }
            KeyScriptText = keyScript;
            KeyScriptItems = keyItems;
            CharacterSlot = characterSlot;
            DungeonId = dungeonId;
            DungeonMode = dungeonMode;
            MinClearTimeSeconds = minClearTimeSeconds;
            MaxLevel = maxLevel;
            RequireSlayer = requireSlayer;
            KillLimit = killLimit;
            StartRoomOnly = startRoomOnly;
            TownOnly = townOnly;
            TownSeconds = townSeconds;
            TownReselect = townReselect;
            SelectSeconds = selectSeconds;
            if (settlementChoices == null || settlementChoices.Count == 0)
            {
                _settlementChoices = new[] { SettlementChoice.ReturnToTown };
            }
            else
            {
                _settlementChoices = new SettlementChoice[settlementChoices.Count];
                for (int i = 0; i < settlementChoices.Count; i++)
                {
                    SettlementChoice c = settlementChoices[i];
                    if (c != SettlementChoice.Retry && c != SettlementChoice.SelectDungeon && c != SettlementChoice.ReturnToTown)
                    {
                        throw new ArgumentOutOfRangeException(nameof(settlementChoices), c, "结算选项只支持 retry/select/town");
                    }
                    _settlementChoices[i] = c;
                }
            }
        }

        public int CharacterSlot { get; }
        public int? DungeonId { get; }
        public int DungeonMode { get; }
        public int MinClearTimeSeconds { get; }
        public IReadOnlyList<SettlementChoice> SettlementChoices => _settlementChoices;

        /// <summary>角色门的等级上限(1..99);null = 不限。选角时角色等级大于它就不进游戏(S-2)。</summary>
        public int? MaxLevel { get; }

        /// <summary>角色门:只许鬼剑士(职业为 <see cref="OnlineHeroProfile.SwordmanJobId"/>)进游戏(S-2)。</summary>
        public bool RequireSlayer { get; }

        /// <summary>角色门是否启用(设了等级上限或要求鬼剑士)。</summary>
        public bool GateEnabled => MaxLevel.HasValue || RequireSlayer;

        /// <summary>击杀上限(1..9999);null = 不限。本局击杀数(<c>HostedRoomRun.Reported + Dropped</c>)到了它就走有界离开回城(S-2)。</summary>
        public int? KillLimit { get; }

        /// <summary>只清起始房(S-2):起始房怪全灭、还没换过房就走有界离开回城;与击杀上限并用谁先到谁走。</summary>
        public bool StartRoomOnly { get; }

        /// <summary>驱动器自己的每局上限(击杀数、只清起始房)是否启用;每局时长上限在进副本控制器里,不在这里。</summary>
        public bool BoundsEnabled => KillLimit.HasValue || StartRoomOnly;

        /// <summary>只进城(S-2):进游戏落到城镇后停留固定时长就成功收场,不选图、不进副本。与击杀上限、只清起始房互斥。</summary>
        public bool TownOnly { get; }

        /// <summary>只进城停留的秒数(0..300);null = 用 <see cref="DefaultTownStaySeconds"/>。只在 <see cref="TownOnly"/> 时能设。</summary>
        public int? TownSeconds { get; }

        /// <summary>只进城的停留时长(毫秒)。</summary>
        public long TownStayMs => (TownSeconds ?? DefaultTownStaySeconds) * 1000L;

        /// <summary>只进城:停留结束后经"回选角"入口回到选角界面再成功收场(不再选角、不再按回车)。只在 <see cref="TownOnly"/> 时能设。</summary>
        public bool TownReselect { get; }

        /// <summary>
        /// 选角界面停留的秒数(0..60,S-5;<c>-dnfonlineauto-selectsec</c>);null = 没给,与 0 一样不停留。
        /// 目标角色的光标已经就位之后再停这么久才按回车,让一次真服登录顺带留下选角画面的截图。与所有别的开关(只进城、角色门、回选角……)都能并用。
        /// </summary>
        public int? SelectSeconds { get; }

        /// <summary>选角界面的停留时长(毫秒);没给时为 0(不停留)。</summary>
        public long SelectDwellMs => (SelectSeconds ?? 0) * 1000L;

        /// <summary>
        /// 按键时间表的文本(V2a;<c>-dnfonlineauto-keys</c>);null = 没给(缺省关,机器人的行为与日志一字不变)。语法就是 <see cref="CombatScript"/> 的("秒:动作,秒:动作",例如
        /// <c>5:none,5.2:a,6.4:jump,6.7:attack,8:none</c>),动作限 none、left、right、up、down、attack、jump、技能键 a s d f g h、按住 holda holds holdd holdf holdg holdh、按住攻击键 holdx(用 + 连起来);出招指令的键 z、buff、holdz 不收。
        /// 文本只在这里存着、供进副本时每个机器人解析一份新的(<see cref="CombatScript"/> 读键带状态,一份只能给一个机器人用一局);<see cref="ToString"/> 与回执都不回显它,只给项数。
        /// </summary>
        public string KeyScriptText { get; }

        /// <summary>按键时间表的项数(V2a);没给时为 0。回执 <c>DNF_ONLINE_AUTO keys items=&lt;n&gt;</c> 写的就是它。</summary>
        public int KeyScriptItems { get; }

        /// <summary>有没有给按键时间表(V2a)。</summary>
        public bool HasKeyScript => KeyScriptText != null;

        /// <summary>为一个新的房间机器人解析一份按键时间表(V2a);没给时间表返回 null。每次调用都是新的一份(读键的"已按过"标记各自独立)。</summary>
        public CombatScript CreateKeyScript()
        {
            return KeyScriptText == null ? null : CombatScript.Parse(KeyScriptText);
        }

        /// <summary>
        /// 按键时间表的合法性(V2a):非空、长度 ≤ <see cref="MaxKeyScriptLength"/>、<see cref="CombatScript.Parse"/> 通得过(动作词都认识)、
        /// 没有出招指令的键(z、buff、holdz:先自己按 + 拆词挡在 Parse 之前)、项数在 1..<see cref="MaxKeyScriptItems"/>、每一项时刻在 0..<see cref="MaxKeyScriptSeconds"/> 秒
        /// (NaN 与无穷大都算越界)。holdx 会让时间表的 <see cref="CombatScript.UsesCommands"/> 为真,但机器人从不打开出招指令,所以不因此拒绝。
        /// </summary>
        private static bool TryValidateKeyScript(string text, out int items)
        {
            items = 0;
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxKeyScriptLength)
            {
                return false;
            }
            foreach (string item in text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = item.IndexOf(':');
                if (colon < 0)
                {
                    continue;      // 格式不对,交给 Parse 去拒
                }
                foreach (string word in item.Substring(colon + 1).Split('+'))
                {
                    if (word == "z" || word == "buff" || word == "holdz")
                    {
                        return false;
                    }
                }
            }
            CombatScript script;
            try
            {
                script = CombatScript.Parse(text);
            }
            catch (FormatException)
            {
                return false;
            }
            if (script.Count < 1 || script.Count > MaxKeyScriptItems)
            {
                return false;
            }
            if (!(script.FirstMs >= 0.0) || !(script.LastMs <= MaxKeyScriptSeconds * 1000.0))
            {
                return false;
            }
            items = script.Count;
            return true;
        }

        public override string ToString()
        {
            string text = "OnlineAutoOptions(char=" + CharacterSlot
                + ",dungeon=" + (DungeonId.HasValue ? DungeonId.Value.ToString(CultureInfo.InvariantCulture) : "auto")
                + ",mode=" + DungeonMode
                + ",settleCount=" + _settlementChoices.Length
                + ",minClearSec=" + MinClearTimeSeconds;
            if (MaxLevel.HasValue)
            {
                text += ",maxLevel=" + MaxLevel.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (RequireSlayer)
            {
                text += ",requireSlayer=true";
            }
            if (KillLimit.HasValue)
            {
                text += ",killLimit=" + KillLimit.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (StartRoomOnly)
            {
                text += ",startRoomOnly=true";
            }
            if (TownOnly)
            {
                text += ",townOnly=true";
            }
            if (TownSeconds.HasValue)
            {
                text += ",townSec=" + TownSeconds.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (TownReselect)
            {
                text += ",townReselect=true";
            }
            if (SelectSeconds.HasValue)
            {
                text += ",selectSec=" + SelectSeconds.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (HasKeyScript)
            {
                text += ",keyItems=" + KeyScriptItems.ToString(CultureInfo.InvariantCulture);      // 只写项数,不回显时间表的内容
            }
            return text + ")";
        }

        /// <summary>
        /// 解析命令行参数里的 <c>-dnfonlineauto*</c> 开关。
        /// 未带 <c>-dnfonlineauto</c> 返回 true 且 <paramref name="options"/> 为 null；
        /// 带了但未同带 <c>-dnfonline</c> 返回 true、<paramref name="options"/> 为 null 且 <paramref name="ignoredReason"/> 为 <c>"NeedsDnfonline"</c>；
        /// 参数格式非法返回 false 且给出脱敏错误原因 <paramref name="error"/>。
        /// </summary>
        public static bool TryParse(
            IReadOnlyList<string> args,
            bool onlineMode,
            out OnlineAutoOptions options,
            out string ignoredReason,
            out string error)
        {
            options = null;
            ignoredReason = null;
            error = null;
            if (args == null)
            {
                return true;
            }

            bool requested = false;
            int charSlot = 0;
            int? dungeonId = null;
            int dungeonMode = 0;
            int minClearSec = 0;
            List<SettlementChoice> settleChoices = null;
            int? maxLevel = null;
            bool requireSlayer = false;
            int? killLimit = null;
            bool startRoomOnly = false;
            bool townOnly = false;
            int? townSeconds = null;
            bool townReselect = false;
            int? selectSeconds = null;
            string keyScript = null;

            for (int i = 0; i < args.Count; i++)
            {
                string token = args[i];
                if (token == null)
                {
                    continue;
                }
                string next = i + 1 < args.Count ? args[i + 1] : null;
                switch (token)
                {
                    case "-dnfonlineauto":
                        requested = true;
                        break;
                    case "-dnfonlineauto-char":
                        if (next == null || !TryParseNonNegativeInt(next, out charSlot))
                        {
                            error = "BadCharSlot";
                            return false;
                        }
                        i++;
                        break;
                    case "-dnfonlineauto-dungeon":
                        if (i + 2 >= args.Count
                            || !TryParseNonNegativeInt(args[i + 1], out int dId)
                            || dId > ushort.MaxValue
                            || !TryParseNonNegativeInt(args[i + 2], out int dMode)
                            || dMode > MaxDungeonMode)
                        {
                            error = "BadDungeon";
                            return false;
                        }
                        dungeonId = dId;
                        dungeonMode = dMode;
                        i += 2;
                        break;
                    case "-dnfonlineauto-settle":
                        if (string.IsNullOrEmpty(next) || !TryParseSettleList(next, out settleChoices))
                        {
                            error = "BadSettleChoices";
                            return false;
                        }
                        i++;
                        break;
                    case "-dnfonlineauto-mincleartime":
                        if (next == null || !TryParseNonNegativeInt(next, out minClearSec) || minClearSec > MaxMinClearTimeSeconds)
                        {
                            error = "BadMinClearTime";
                            return false;
                        }
                        i++;
                        break;
                    case "-dnfonlineauto-maxlevel":
                        if (next == null || !TryParseNonNegativeInt(next, out int gateLevel) || gateLevel < MinLevelLimit || gateLevel > MaxLevelLimit)
                        {
                            error = "BadMaxLevel";
                            return false;
                        }
                        maxLevel = gateLevel;
                        i++;
                        break;
                    case "-dnfonlineauto-requireslayer":
                        requireSlayer = true;
                        break;
                    case "-dnfonlineauto-killlimit":
                        if (next == null || !TryParseNonNegativeInt(next, out int boundKills) || boundKills < MinKillLimit || boundKills > MaxKillLimit)
                        {
                            error = "BadKillLimit";
                            return false;
                        }
                        killLimit = boundKills;
                        i++;
                        break;
                    case "-dnfonlineauto-startroomonly":
                        startRoomOnly = true;
                        break;
                    case "-dnfonlineauto-townonly":
                        townOnly = true;
                        break;
                    case "-dnfonlineauto-townsec":
                        if (next == null || !TryParseNonNegativeInt(next, out int stay) || stay < MinTownSeconds || stay > MaxTownSeconds)
                        {
                            error = "BadTownSeconds";
                            return false;
                        }
                        townSeconds = stay;
                        i++;
                        break;
                    case "-dnfonlineauto-townreselect":
                        townReselect = true;
                        break;
                    case "-dnfonlineauto-selectsec":
                        if (next == null || !TryParseNonNegativeInt(next, out int dwell) || dwell < MinSelectSeconds || dwell > MaxSelectSeconds)
                        {
                            error = "BadSelectSeconds";
                            return false;
                        }
                        selectSeconds = dwell;
                        i++;
                        break;
                    case "-dnfonlineauto-keys":
                        // V2a 按键时间表:缺参数、空串、格式不对、含出招指令的键、过长、项数或时刻越界都是 BadKeys(不能悄悄当没写)
                        if (next == null || !TryValidateKeyScript(next, out _))
                        {
                            error = "BadKeys";
                            return false;
                        }
                        keyScript = next;
                        i++;
                        break;
                }
            }

            // 组合冲突(S-2 只进城):停留秒数与回选角只在只进城里有意义;只进城不进副本,不能和击杀上限、只清起始房、按键时间表同用。
            // 与别的安全开关一样不分是否联网、有没有 -dnfonlineauto 都当错误(不能悄悄当没写)。
            if ((!townOnly && (townSeconds.HasValue || townReselect)) || (townOnly && (killLimit.HasValue || startRoomOnly || keyScript != null)))
            {
                error = "BadCombo";
                return false;
            }

            if (!requested)
            {
                return true;
            }
            if (!onlineMode)
            {
                ignoredReason = "NeedsDnfonline";
                return true;
            }

            options = new OnlineAutoOptions(charSlot, dungeonId, dungeonMode, settleChoices, minClearSec, maxLevel, requireSlayer, killLimit, startRoomOnly,
                townOnly, townSeconds, townReselect, selectSeconds, keyScript);
            return true;
        }

        private static bool TryParseNonNegativeInt(string text, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text) || text.Length > 9)
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseSettleList(string text, out List<SettlementChoice> list)
        {
            list = new List<SettlementChoice>();
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                switch (p)
                {
                    case "retry":
                        list.Add(SettlementChoice.Retry);
                        break;
                    case "select":
                        list.Add(SettlementChoice.SelectDungeon);
                        break;
                    case "town":
                        list.Add(SettlementChoice.ReturnToTown);
                        break;
                    default:
                        list = null;
                        return false;
                }
            }
            return list.Count > 0;
        }
    }

    /// <summary>
    /// 联网全流程无人值守状态机(r20-e2e):
    /// 严格经由 <see cref="OnlineShellFlow"/>、<see cref="GameFlow"/>、<see cref="DungeonSelectScreen"/>、
    /// <see cref="HostedRoomBot"/> 与 <see cref="OnlineSettlementController"/> 的公开入口推进全流程,不造旁路;
    /// 任何阶段出错或断线立即停手并给出非 0 退出码,绝不自动重试。
    /// </summary>
    public sealed class OnlineAutoDriver
    {
        /// <summary>退出码:全流程成功收场。</summary>
        public const int ExitCodeOk = 0;

        /// <summary>退出码:某一步失败(登录、选服、选角、进图、战斗、结算、断线等)。</summary>
        public const int ExitCodeFailed = 1;

        /// <summary>
        /// 退出码:角色门拒绝(S-2)。不是失败:选角页上要进的角色没通过门(职业或等级),驱动器没按回车、没进游戏、没动账号数据。
        /// 脚本 <c>tools/online-e2e-mac.sh</c> 认这个码,自己另给一个专用码并打印拒绝原因。
        /// </summary>
        public const int ExitCodeGateRejected = 3;

        /// <summary>
        /// 只进城 + 回选角(S-2)时,请求回选角之后最多等外壳回到选角界面多久(毫秒,驱动器的 <c>elapsedMs</c> 时钟)。
        /// 等不到按失败收场(<c>stage=reselect</c>),不重试。
        /// </summary>
        public const long ReselectWaitMs = 30000;

        private readonly OnlineAutoOptions _options;
        private readonly Action<string> _log;

        private bool _loginSubmitted;
        private bool _serverSubmitted;
        private bool _channelSubmitted;
        private bool _charSubmitted;
        private int _charCursor;
        private long _selectDwellStartMs = -1;     // S-5 选角停留:光标第一次到位那一帧的时刻(驱动器的 elapsedMs,只记第一次);-1 = 还没起算
        private int _lastShellStageSerial = -1;
        private bool _enteredGameOnce;
        private bool _expectedTownReturn = true;
        private bool _selectRequestedFromTown;
        private bool _selectConfirmed;
        private bool _settlementChosenForCurrentActive;
        private bool _awaitingFinalTown;
        private int _settleIndex;
        private int _completedSettlements;
        private int _retryCycles;
        private HostedRoomRun _activeRun;
        private HostedRoomBot _roomBot;
        private bool _resultLogged;
        private DungeonBound _bound;   // S-2:驱动器自己(击杀数 / 起始房)已经请求过的有界离开;请求之后房间冻结,等控制器确认回城
        private long _townEnteredMs = -1;          // S-2 只进城:第一次看到城镇阶段的时刻(驱动器的 elapsedMs);-1 = 还没进城
        private bool _reselectRequested;           // S-2 只进城 + 回选角:已经请求过回选角(只请求一次,不重试)
        private long _reselectRequestedMs;

        public OnlineAutoDriver(OnlineAutoOptions options, Action<string> log = null)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _log = log;
            Stage = "init";
        }

        public OnlineAutoOptions Options => _options;
        public string Stage { get; private set; }
        public bool Finished { get; private set; }
        public bool Succeeded { get; private set; }

        /// <summary>被角色门拒绝而收场(S-2)。此时 <see cref="Finished"/> 为真、<see cref="Succeeded"/> 为假,退出码是 <see cref="ExitCodeGateRejected"/>。</summary>
        public bool GateRejected { get; private set; }

        /// <summary>角色门的判定结果;没被拒绝时为 <see cref="OnlineAutoGateVerdict.Pass"/>。</summary>
        public OnlineAutoGateVerdict GateVerdict { get; private set; }

        /// <summary>进程退出码:成功 0、失败 1、门拒绝 3(<see cref="ExitCodeGateRejected"/>);还没收场为 0。</summary>
        public int ExitCode => !Finished ? ExitCodeOk : GateRejected ? ExitCodeGateRejected : Succeeded ? ExitCodeOk : ExitCodeFailed;
        public int CompletedSettlements => _completedSettlements;
        public int RetryCycles => _retryCycles;
        public string ResultLine { get; private set; }
        public HostedRoomBot ActiveRoomBot => _roomBot;

        /// <summary>外壳占屏时(或每帧在 Tick 外壳之后)推进登录 → 选服 → 选频道 → 选角。</summary>
        public void StepShell(OnlineShellFlow flow, long elapsedMs)
        {
            if (Finished || flow == null)
            {
                return;
            }
            if (ReselectTimedOut(elapsedMs))
            {
                return;
            }
            if (flow.Stage == OnlineShellStage.InGame)
            {
                _enteredGameOnce = true;
                return;
            }
            if (_enteredGameOnce && flow.Stage == OnlineShellStage.Login)
            {
                // 进游戏后掉线退回登录页:立即失败收尾,绝不自动重连
                Fail("disconnect", elapsedMs);
                return;
            }

            if (flow.Notice != null && flow.Notice.IsError)
            {
                // 回选角期间的失败(重连被拒、取回角色表出错)一律记 stage=reselect,让人一眼看出是这一段(没真服验证过的那一段)出的事
                Fail(_reselectRequested ? "reselect" : StageCode(flow.Stage), elapsedMs);
                return;
            }

            if (_reselectRequested)
            {
                // S-2 只进城 + 回选角:已经请求回选角。外壳重连当前频道、取回角色表期间不重复提交任何一步;
                // 回到选角界面就成功收场——只是确认"回选角这条路走通了",不再选角、不再按回车(第二次进选角不会提交任何角色)。
                switch (flow.Stage)
                {
                    case OnlineShellStage.CharacterSelect:
                        Stage = "reselect";
                        CompleteSuccess(elapsedMs);
                        return;
                    case OnlineShellStage.ChannelSelect:
                    case OnlineShellStage.Loading:
                        Stage = "reselect";
                        return;
                }
            }

            if (_lastShellStageSerial != flow.StageSerial)
            {
                _lastShellStageSerial = flow.StageSerial;
                if (flow.Stage == OnlineShellStage.CharacterSelect)
                {
                    _charCursor = 0;
                }
            }

            switch (flow.Stage)
            {
                case OnlineShellStage.Login:
                    Stage = "login";
                    if (!flow.Busy && flow.Login.PendingAction == LoginAction.None)
                    {
                        if (_loginSubmitted)
                        {
                            Fail("login", elapsedMs);
                            return;
                        }
                        _loginSubmitted = true;
                        flow.Key(OnlineShellKey.Enter);
                    }
                    break;

                case OnlineShellStage.ServerSelect:
                    Stage = "server";
                    if (!flow.Busy)
                    {
                        if (flow.ServerScreen != null)
                        {
                            if (flow.ServerScreen.Notice != null && flow.ServerScreen.Notice.IsError)
                            {
                                Fail("server", elapsedMs);
                                return;
                            }
                            if (flow.ServerScreen.Phase == PickerPhase.Failed || flow.ServerScreen.Phase == PickerPhase.Empty)
                            {
                                Fail("server", elapsedMs);
                                return;
                            }
                            if (flow.ServerScreen.Phase == PickerPhase.Ready)
                            {
                                if (!flow.ServerScreen.CanStart)
                                {
                                    Fail("server", elapsedMs);
                                    return;
                                }
                                if (!_serverSubmitted)
                                {
                                    _serverSubmitted = true;
                                    flow.Key(OnlineShellKey.Enter);
                                }
                            }
                        }
                        else if (!_serverSubmitted)
                        {
                            _serverSubmitted = true;
                            flow.ChooseServer();
                        }
                    }
                    break;

                case OnlineShellStage.ChannelSelect:
                    Stage = "channel";
                    if (!flow.Busy)
                    {
                        if (flow.ChannelScreen != null)
                        {
                            if (flow.ChannelScreen.Notice != null && flow.ChannelScreen.Notice.IsError)
                            {
                                Fail("channel", elapsedMs);
                                return;
                            }
                            if (flow.ChannelScreen.Phase == PickerPhase.Failed || flow.ChannelScreen.Phase == PickerPhase.Empty)
                            {
                                Fail("channel", elapsedMs);
                                return;
                            }
                            if (flow.ChannelScreen.Phase == PickerPhase.Ready && flow.ChannelScreen.Busy == ChannelBusy.None)
                            {
                                if (!flow.ChannelScreen.CanStart)
                                {
                                    Fail("channel", elapsedMs);
                                    return;
                                }
                                if (!_channelSubmitted)
                                {
                                    _channelSubmitted = true;
                                    flow.Key(OnlineShellKey.Enter);
                                }
                            }
                        }
                        else if (_channelSubmitted)
                        {
                            Fail("channel", elapsedMs);
                        }
                    }
                    break;

                case OnlineShellStage.CharacterSelect:
                    Stage = "charselect";
                    if (!flow.Busy && !_charSubmitted)
                    {
                        IReadOnlyList<OnlineCharacterEntry> entries = flow.Characters?.Entries;
                        if (entries == null || entries.Count == 0)
                        {
                            Fail("charselect", elapsedMs);
                            return;
                        }
                        int target = PickCharacterSlot(entries);
                        if (target < 0)
                        {
                            Fail("charselect", elapsedMs);
                            return;
                        }
                        if (_options.GateEnabled && !PassesGate(entries[target], elapsedMs))
                        {
                            return;                                  // 门拒绝:没按过回车,收场已记
                        }
                        if (_charCursor != target)
                        {
                            StepCharCursorTowards(flow, target);
                            return;
                        }
                        // S-5 选角停留(-dnfonlineauto-selectsec N;没给或 0 = 不停留,下面照旧立刻按回车,日志一行不多):
                        // 顺序固定——列表就绪(上面:不忙、条目非空) → 选目标 → 角色门(拒绝当场收场,不等) → 光标走到目标(每帧一步) →
                        // 光标到位的那一帧起算停留(只记第一次;用驱动器自己的 elapsedMs,不读墙钟) → 已停留 >= N 秒才按回车。停留期间什么键都不按。
                        // 恰好 N 秒那一帧就按,差 1 毫秒不按。外壳在停留中又变忙时整个分支被上面的 !flow.Busy 跳过:
                        // 计时起点不动,闲下来的第一帧再判断到没到点。日志:begin 在到位帧写一次,end 与回车同一帧、写在回车之前。
                        if (_options.SelectDwellMs > 0)
                        {
                            if (_selectDwellStartMs < 0)
                            {
                                _selectDwellStartMs = elapsedMs;
                                _log?.Invoke("DNF_ONLINE_AUTO selectdwell=begin sec=" + _options.SelectSeconds.Value.ToString(CultureInfo.InvariantCulture));
                            }
                            if (elapsedMs - _selectDwellStartMs < _options.SelectDwellMs)
                            {
                                return;
                            }
                            _log?.Invoke("DNF_ONLINE_AUTO selectdwell=end");
                        }
                        _charSubmitted = true;
                        flow.Key(OnlineShellKey.Enter);
                    }
                    break;

                case OnlineShellStage.Loading:
                    Stage = "loading";
                    break;
            }
        }

        /// <summary>进入游戏后每帧推进:进世界地图选图 → 房间自动机打怪(含最短清图时间) → 结算菜单按序列选择 → 最终回城成功收场。</summary>
        public void StepGame(
            GameFlow flow,
            OnlineDungeonFlowController dungeonController,
            OnlineSettlementController settlementController,
            double deltaMs,
            long elapsedMs)
        {
            if (Finished || flow == null)
            {
                return;
            }
            if (ReselectTimedOut(elapsedMs))
            {
                return;
            }
            if (dungeonController != null && dungeonController.Phase == OnlineDungeonFlowPhase.Entering)
            {
                // 进图五步(含 Retry 自动再进同一副本)在途期间静待进入新副本,避免把旧局收尾或过渡态误判为异常返城
                Stage = "loading";
                ResetRoomBot();
                return;
            }

            switch (flow.Stage)
            {
                case GameStage.Town:
                    Stage = "town";
                    ResetRoomBot();
                    _selectConfirmed = false;
                    _settlementChosenForCurrentActive = false;
                    if (dungeonController != null && dungeonController.ActiveNotice != null && dungeonController.ActiveNotice.Tone == ShellTone.Error)
                    {
                        Fail("town", elapsedMs);
                        return;
                    }
                    if (_options.TownOnly)
                    {
                        StepTownOnly(flow, elapsedMs);
                        return;
                    }
                    if (dungeonController != null && dungeonController.LandedBound != DungeonBound.None)
                    {
                        // S-2:有界收场(时限 / 击杀数 / 起始房清完)经统一离开过程确认回了城镇:预期内的结束,按成功收场(只有确认回城才会置 LandedBound)
                        _log?.Invoke("DNF_ONLINE_AUTO bound=" + OnlineRunBounds.Token(dungeonController.LandedBound));
                        CompleteSuccess(elapsedMs);
                        return;
                    }
                    if (_awaitingFinalTown)
                    {
                        CompleteSuccess(elapsedMs);
                        return;
                    }
                    if (!_expectedTownReturn)
                    {
                        Fail("dungeon", elapsedMs);
                        return;
                    }
                    if (!_selectRequestedFromTown)
                    {
                        _selectRequestedFromTown = true;
                        flow.EnterSelect("online auto");
                    }
                    break;

                case GameStage.DungeonSelect:
                    Stage = "select";
                    ResetRoomBot();
                    _settlementChosenForCurrentActive = false;
                    if (flow.Select == null)
                    {
                        return;
                    }
                    if (flow.Select.Notice != null && flow.Select.Notice.Tone == ShellTone.Error)
                    {
                        Fail("select", elapsedMs);
                        return;
                    }
                    if (flow.Select.Busy || _selectConfirmed)
                    {
                        return;
                    }
                    int targetIndex = FindDungeonEntryIndex(flow.Select, dungeonController != null ? dungeonController.Policy : null);
                    if (targetIndex < 0)
                    {
                        Fail("select", elapsedMs);
                        return;
                    }
                    if (flow.Select.Index != targetIndex)
                    {
                        StepSelectTowards(flow.Select, targetIndex);
                        return;
                    }
                    int desiredDiff = Math.Min(_options.DungeonMode, flow.Select.MaxDifficulty);
                    if (flow.Select.Difficulty != desiredDiff)
                    {
                        flow.Select.MoveDifficulty(desiredDiff > flow.Select.Difficulty ? 1 : -1);
                        return;
                    }
                    if (flow.Select.IsSelectedDisabled)
                    {
                        Fail("select", elapsedMs);
                        return;
                    }
                    _selectConfirmed = true;
                    flow.Select.Confirm();
                    break;

                case GameStage.Loading:
                    Stage = "loading";
                    break;

                case GameStage.CharacterSelect:
                    // S-2 只进城 + 回选角:游戏流程已经停在选角阶段,等宿主把外壳带回选角界面(宿主每帧的 PumpOnlineShell 做这一步)。
                    // 回到选角界面的成功判定与等待上限在 StepShell / ReselectTimedOut。没请求过回选角时什么也不动(缺省行为与以前一字不变)。
                    if (_reselectRequested)
                    {
                        Stage = "reselect";
                    }
                    break;

                case GameStage.Dungeon:
                    _selectRequestedFromTown = false;
                    _selectConfirmed = false;
                    if (settlementController != null && settlementController.IsActive)
                    {
                        Stage = "settle";
                        StepSettlement(settlementController, elapsedMs);
                    }
                    else
                    {
                        Stage = "dungeon";
                        _expectedTownReturn = false;
                        _settlementChosenForCurrentActive = false;
                        StepDungeonCombat(flow.Run as HostedRoomRun, dungeonController, deltaMs, elapsedMs);
                    }
                    break;
            }
        }

        /// <summary>
        /// 只进城(S-2)的城镇阶段:第一次看到城镇的那一刻起计停留时长(用传进来的 <c>elapsedMs</c>,不读系统时钟,测试可注入),
        /// 停够就成功收场;带 <see cref="OnlineAutoOptions.TownReselect"/> 则改为经 <see cref="GameFlow.EnterCharacterSelect"/>
        /// (系统菜单"回选角"的同一个入口)请求回选角一次,然后等外壳回到选角界面(<see cref="StepShell"/>)或等到上限失败(<see cref="ReselectTimedOut"/>)。
        /// 全程不选图、不进副本。
        /// </summary>
        private void StepTownOnly(GameFlow flow, long elapsedMs)
        {
            if (_townEnteredMs < 0)
            {
                _townEnteredMs = elapsedMs;
            }
            if (_reselectRequested || elapsedMs - _townEnteredMs < _options.TownStayMs)
            {
                return;
            }
            if (!_options.TownReselect)
            {
                CompleteSuccess(elapsedMs);
                return;
            }
            _reselectRequested = true;
            _reselectRequestedMs = elapsedMs;
            Stage = "reselect";
            try
            {
                flow.EnterCharacterSelect("online auto");
            }
            catch (InvalidOperationException)
            {
                Fail("reselect", elapsedMs);          // 这个流程没有选角界面:回选角走不通,按失败收场而不是抛出去
            }
        }

        /// <summary>请求回选角之后等得太久(<see cref="ReselectWaitMs"/>)按失败收场;StepShell 与 StepGame 每次进来都先查,哪一边还在被宿主调用都能到点。</summary>
        private bool ReselectTimedOut(long elapsedMs)
        {
            if (!_reselectRequested || elapsedMs - _reselectRequestedMs < ReselectWaitMs)
            {
                return false;
            }
            Fail("reselect", elapsedMs);
            return true;
        }

        private void StepDungeonCombat(HostedRoomRun run, OnlineDungeonFlowController dungeonController, double deltaMs, long elapsedMs)
        {
            if (run == null)
            {
                return;
            }
            if (!ReferenceEquals(_activeRun, run))
            {
                _activeRun = run;
                _bound = DungeonBound.None;
                double minClearMs = _options.MinClearTimeSeconds * 1000.0;
                double totalLimitMs = Math.Max(HostedRoomBot.DefaultTotalLimitMs, minClearMs + 120000.0);
                _roomBot = new HostedRoomBot(totalLimitMs, HostedRoomBot.DefaultNoProgressLimitMs)
                {
                    MinClearTimeMs = minClearMs,
                };
                if (_options.HasKeyScript)
                {
                    // V2a:按键时间表(缺省关)。每个房间的机器人各解析一份新的(读键带状态),时间表从该机器人的第 0 拍起算;回执只写项数,不写内容。
                    _roomBot.KeyScript = _options.CreateKeyScript();
                    _log?.Invoke("DNF_ONLINE_AUTO keys items=" + _options.KeyScriptItems.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (_bound != DungeonBound.None || (dungeonController != null && dungeonController.RequestedBound != DungeonBound.None))
            {
                // S-2:有界离开已经请求(本驱动器的击杀数 / 起始房,或控制器的每局时限):房间冻结,不再推进房间自动机也不再让房间走时间——
                // 再打下去可能打完最后一间走通关结算、或主角倒下走失败收场,都会和在途的离开抢收场。等控制器确认回城(城镇里看 LandedBound)或按未确认收场。
                return;
            }
            _roomBot.Advance(run, deltaMs);
            if (_roomBot.Stopped && _roomBot.Reason != HostedBotStop.Settled)
            {
                Fail("dungeon", elapsedMs);
                return;
            }
            if (_options.BoundsEnabled && dungeonController != null)
            {
                DungeonBound bound = EvaluateBound(run);
                if (bound != DungeonBound.None && dungeonController.RequestBoundedLeave(bound))
                {
                    _bound = bound;
                }
            }
        }

        /// <summary>
        /// 每局上限的判定(S-2,击杀数与起始房;时长在控制器里):击杀上限先于起始房(同一帧都到按击杀上限),
        /// 都没到返回 <see cref="DungeonBound.None"/>。局已经结束(通关、放弃、失败)或"最后一间的怪已经全死"(没有下一间出口,服务端的通关结算随后就到)
        /// 时不再抢在它前面发离开,走自然收场。击杀数 = <c>Reported + Dropped</c>(整局累计、每只出生点怪只算一次、不含召唤物)。
        /// </summary>
        internal DungeonBound EvaluateBound(HostedRoomRun run)
        {
            if (run.Finished || run.Aborted || run.Failed)
            {
                return DungeonBound.None;
            }
            if (!run.ExitSide.HasValue && run.Room.AliveCount <= 0)
            {
                return DungeonBound.None;      // 最后一间(或单房间)的怪已经全死:通关结算随后就到,不抢在它前面发离开
            }
            if (_options.KillLimit.HasValue && run.Reported + run.Dropped >= _options.KillLimit.Value)
            {
                return DungeonBound.KillLimit;
            }
            if (_options.StartRoomOnly && run.RoomsEntered == 1 && run.RoomCleared)
            {
                return DungeonBound.StartRoomDone;
            }
            return DungeonBound.None;
        }

        private void StepSettlement(OnlineSettlementController settle, long elapsedMs)
        {
            if (settle.Phase == OnlineSettlementPhase.MenuDegraded
                || (settle.Summary != null && settle.Summary.IsTimedOut)
                || (settle.CurrentNotice != null && IsSettlementErrorNotice(settle.CurrentNotice.Kind)))
            {
                Fail("settle", elapsedMs);
                return;
            }
            if (_settlementChosenForCurrentActive || settle.Phase != OnlineSettlementPhase.MenuReady)
            {
                return;
            }

            SettlementChoice choice = NextSettlementChoice();
            if (settle.Choose(choice))
            {
                _settlementChosenForCurrentActive = true;
                _completedSettlements++;
                if (choice == SettlementChoice.Retry)
                {
                    _retryCycles++;
                    _expectedTownReturn = false;
                }
                else if (choice == SettlementChoice.SelectDungeon)
                {
                    _expectedTownReturn = false;
                }
                else if (choice == SettlementChoice.ReturnToTown)
                {
                    _expectedTownReturn = true;
                    if (_settleIndex >= _options.SettlementChoices.Count)
                    {
                        _awaitingFinalTown = true;
                    }
                }
            }
            else
            {
                Fail("settle", elapsedMs);
            }
        }

        private SettlementChoice NextSettlementChoice()
        {
            if (_settleIndex < _options.SettlementChoices.Count)
            {
                SettlementChoice c = _options.SettlementChoices[_settleIndex];
                _settleIndex++;
                return c;
            }
            return SettlementChoice.ReturnToTown;
        }

        private static bool IsSettlementErrorNotice(OnlineSettlementNoticeKind kind)
        {
            switch (kind)
            {
                case OnlineSettlementNoticeKind.AdvanceNoReply:
                case OnlineSettlementNoticeKind.SettlementTimeout:
                case OnlineSettlementNoticeKind.EplpRejectedNotLeader:
                case OnlineSettlementNoticeKind.EplpRejectedSecretShopOpen:
                case OnlineSettlementNoticeKind.EplpRejectedInvalidCommand:
                case OnlineSettlementNoticeKind.EplpRejectedOther:
                case OnlineSettlementNoticeKind.EplpTimeout:
                case OnlineSettlementNoticeKind.SendFailed:
                case OnlineSettlementNoticeKind.Disconnected:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 角色门(S-2):对最终要进的那个角色(已含 <see cref="PickCharacterSlot"/> 的回退)判定一次。
        /// 不合格 → 记一条脱敏日志(只有原因短码、职业字节与等级)、写 <c>gate-reject</c> 结果行、收场并返回 false;调用方不得再按回车。
        /// </summary>
        private bool PassesGate(OnlineCharacterEntry entry, long elapsedMs)
        {
            OnlineAutoGateVerdict verdict = OnlineAutoGate.Evaluate(entry.Job, entry.Level, _options);
            if (verdict == OnlineAutoGateVerdict.Pass)
            {
                return true;
            }
            GateRejected = true;
            GateVerdict = verdict;
            Stage = "charselect";
            Succeeded = false;
            Finished = true;
            _log?.Invoke("DNF_ONLINE_AUTO gate=reject reason=" + OnlineAutoGate.Reason(verdict)
                + " job=" + entry.Job.ToString(CultureInfo.InvariantCulture)
                + " level=" + entry.Level.ToString(CultureInfo.InvariantCulture));
            EmitResult("gate-reject", Stage, elapsedMs);
            return false;
        }

        private int PickCharacterSlot(IReadOnlyList<OnlineCharacterEntry> entries)
        {
            int count = entries.Count;
            if (_options.CharacterSlot < count && OnlineCharacterRoster.BlockOf(entries[_options.CharacterSlot]) == CharacterBlock.None)
            {
                return _options.CharacterSlot;
            }
            for (int i = 0; i < count; i++)
            {
                if (OnlineCharacterRoster.BlockOf(entries[i]) == CharacterBlock.None)
                {
                    return i;
                }
            }
            return -1;
        }

        private void StepCharCursorTowards(OnlineShellFlow flow, int target)
        {
            // 在 6 列网格上从 (0,0) 出发:先对齐列(第 0 行列 0..dstCol 必存在),再向下对齐行(每一步都在 count 内)
            CharacterRoster.Cell(_charCursor, out int curCol, out int curRow);
            CharacterRoster.Cell(target, out int dstCol, out int dstRow);
            if (curCol < dstCol)
            {
                _charCursor++;
                flow.Key(OnlineShellKey.Right);
            }
            else if (curCol > dstCol)
            {
                _charCursor--;
                flow.Key(OnlineShellKey.Left);
            }
            else if (curRow < dstRow)
            {
                _charCursor += CharacterRoster.Columns;
                flow.Key(OnlineShellKey.Down);
            }
            else if (curRow > dstRow)
            {
                _charCursor -= CharacterRoster.Columns;
                flow.Key(OnlineShellKey.Up);
            }
        }

        private int FindDungeonEntryIndex(DungeonSelectScreen select, OnlineDungeonSelectPolicy policy)
        {
            if (_options.DungeonId.HasValue && policy != null)
            {
                for (int i = 0; i < select.Entries.Count; i++)
                {
                    DungeonEntry e = select.Entries[i];
                    if (policy.ResolveDungeonId(e) == _options.DungeonId.Value && !select.StatusOf(e).Disabled)
                    {
                        return i;
                    }
                }
                return -1;
            }
            for (int i = 0; i < select.Entries.Count; i++)
            {
                if (!select.StatusOf(select.Entries[i]).Disabled)
                {
                    return i;
                }
            }
            return -1;
        }

        private static void StepSelectTowards(DungeonSelectScreen select, int targetIndex)
        {
            int distFwd = StepsTo(select, targetIndex, 1);
            int distBwd = StepsTo(select, targetIndex, -1);
            if (distFwd > 0 && (distBwd < 0 || distFwd <= distBwd))
            {
                select.Move(1);
            }
            else if (distBwd > 0)
            {
                select.Move(-1);
            }
        }

        private static int StepsTo(DungeonSelectScreen select, int targetIndex, int dir)
        {
            int start = select.Index;
            int steps = 0;
            int limit = select.Entries.Count + 1;
            int cur = start;
            for (int i = 0; i < limit; i++)
            {
                select.Move(dir);
                steps++;
                if (select.Index == targetIndex)
                {
                    RestoreIndex(select, start);
                    return steps;
                }
                if (select.Index == cur)
                {
                    break;
                }
                cur = select.Index;
            }
            RestoreIndex(select, start);
            return -1;
        }

        private static void RestoreIndex(DungeonSelectScreen select, int target)
        {
            int limit = select.Entries.Count + 2;
            for (int i = 0; i < limit && select.Index != target; i++)
            {
                int prev = select.Index;
                select.Move(-1);
                if (select.Index == prev)
                {
                    break;
                }
            }
            for (int i = 0; i < limit && select.Index != target; i++)
            {
                int prev = select.Index;
                select.Move(1);
                if (select.Index == prev)
                {
                    break;
                }
            }
        }

        private void ResetRoomBot()
        {
            _activeRun = null;
            _roomBot = null;
        }

        private void CompleteSuccess(long elapsedMs)
        {
            Stage = "done";
            Succeeded = true;
            Finished = true;
            EmitResult("ok", "done", elapsedMs);
        }

        public void Fail(string stage, long elapsedMs)
        {
            if (Finished)
            {
                return;
            }
            Stage = string.IsNullOrEmpty(stage) ? "unknown" : stage;
            Succeeded = false;
            Finished = true;
            EmitResult("fail", Stage, elapsedMs);
        }

        private void EmitResult(string result, string stage, long elapsedMs)
        {
            if (_resultLogged)
            {
                return;
            }
            _resultLogged = true;
            long clampedMs = elapsedMs < 0 ? 0 : elapsedMs;
            ResultLine = "DNF_ONLINE result=" + result + " stage=" + stage + " elapsedMs=" + clampedMs.ToString(CultureInfo.InvariantCulture);
            _log?.Invoke(ResultLine);
        }

        private static string StageCode(OnlineShellStage stage)
        {
            return OnlineShellStages.Code(stage);
        }
    }
}
