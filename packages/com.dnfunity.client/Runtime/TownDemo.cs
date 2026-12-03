using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dnf.Data;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// 城镇演示:运行时读取用户自备的 Script.pvf 与 ImagePacks2,用 <see cref="TownView"/> 实时播放一张城镇地图
    /// (默认网关 map/elvengard/(r)gate.map:地图图层、叠加光效、NPC,以及一个用方向键走动的鬼剑士;没有名牌与界面)。
    /// 主角只在量过出生点与镜头范围的地图上出现(目前是赛丽亚房间,证据 E-065、E-066)。
    /// 地图是副本房间(有 [pathgate pos],例如 -dnfmap map/lorien/s2.map)时改播副本房间:瓦片、视差背景、图层动画、障碍物、出口,
    /// 以及一个站在房间通行表上走动的主角(<see cref="RoomSession"/>,证据 E-067、E-068);
    /// 实时运行时房间里还有地图 [monster] 摆好的怪物,X 键出普攻(三段连招),命中扣血、受击硬直、死亡消失,屏幕上有血条与伤害数字(<see cref="RoomCombatSession"/>,证据 E-069;
    /// 伤害是占位值,怪物行为是近似,不会伤害主角)。
    /// 带 -dnfdungeon &lt;副本定义路径&gt;(例如 dungeon/act1/lorien.dgn)时玩一整座副本:迷宫里的一格一格房间,怪物清完出口打开,走进出口换到相邻的房间,
    /// 屏幕右上角有占位小地图,首领房清空后出 CLEAR(<see cref="DungeonSession"/>,证据 E-070)。-dnfbot 让自动机替你打(-dnfexplore 先逛遍所有房间),
    /// -dnfseed 与 -dnfrandomlayout 指定战斗种子与随机选房。
    /// 带 -dnfnet 时先真联网(开发版:网关登录一路跑到选角进城,凭据从仓库根本地配置读,-dnfnetroot 指仓库根,-dnfnetport 改频道端口),
    /// 进城成功后按城镇流程继续(角色本体数据先用本地占位);联网阶段与结果只打不含凭据的 DNF_NET 日志。
    /// 再带 -dnfnetdungeon &lt;副本编号&gt; &lt;模式 0 到 4&gt;(要同时带 -dnfnet)时,进城后在同一个会话上接着走联网进副本(开始游戏 → 选副本 → 收到起始地图,<see cref="OnlineDungeonRunner"/>),
    /// 阶段与结局只打 DNF_NET stage=dungeon 日志(阶段名、失败原因与计数,不含载荷内容),进城快照里的角色等级、职业、成长类型打一行 DNF_NET snapshot,
    /// 进城阶段的会话事件(信封拆开几个、列表应答怎么来的)汇总成一行 DNF_NET session;
    /// 进副本这一步有结局后才继续城镇流程;进副本成功(拿到有怪的起始地图、战斗状态机就位)之后在同一个会话上接着跑联网战斗(<see cref="OnlineDungeonCombatRunner"/>,它自己回心跳),
    /// 同时流程直接从联网房间起步(<see cref="OnlineDungeonRoom"/>,r15-dungeonhost):房间里按起始地图的怪记录数造本地怪(出生点与怪物编号取房间地图自己的 [monster],走 Play 层既有的房间战斗,不另造战斗),
    /// 本地怪死了,<see cref="HostedRoomRun"/> 里的 <see cref="RoomKillWatcher"/> 观察到后把序号(第 i 只本地怪 ↔ 起始地图第 i 条记录)排给联网战斗,
    /// 它查对应表、用记录第 3 项(服务端认的击杀编号)发击杀命令;服务端清图通知到后才发结算命令,两段结算通知收齐才回城镇(本地怪杀光不算)。
    /// 起始地图里没有怪、状态机没就位、房间造不成时退回城镇,与以前一样。
    /// 战斗的阶段与事件只打 DNF_NET stage=combat 行(阶段名、枚举名与计数,不含载荷内容与服务端编号),房间接线只打 DNF_NET stage=room 行(状态名与只数);战斗结束之后才接心跳保活、照旧跑到退出。
    /// 联网房间里的怪是本地怪:出生点与怪物编号是推断(与服务端怪表只按记录顺序对号),没有复活窗口(主角死亡不会失败,真服核对时建议带 -dnfnodamage)。
    /// 不带这个参数时联网流程与以前一字不变。
    /// 再带 -dnfnetbot(要同时带 -dnfbot、-dnfnet、-dnfnetdungeon,缺一个就只留一行 DNF_NET stage=room bot ignored 提示、当没带)时,联网房间里也由自动机打(r16-onlinebot,
    /// <see cref="FlowBot.HostedRooms"/> → <see cref="HostedRoomBot"/>:决策与离线同一份,带整段超时与无进展上限,不会无限挂机);自动机停手(或收尾时仍在打)写一行 DNF_NET stage=room bot,
    /// 联网结算选定回城时 DNF_NET stage=room return 照旧写一行。不带 -dnfnetbot 时联网房间与以前一字不变(自动机不动它)。
    /// 带 -dnfonline(没带 -dnfnet、不是离屏出图)时走联网外壳(r18-onlineshell,<see cref="OnlineShellHost"/>,宿主一侧的接线在 TownDemo.OnlineShell.cs):
    /// 先到登录界面(账号、口令、进入游戏、注册),登录成功后依次过选服务器、选频道(目前自动通过)与选角(占位),进入游戏后交给下面的城镇流程(角色本体先用本地占位);
    /// 连接配置(网关、密钥等)开发版读 -dnfnetroot 指的本地凭据,正式分发读持久数据目录下的配置文件,缺了就在登录界面提示"未配置连接"、不发任何请求;
    /// -dnfonlineuser &lt;账号&gt; 预填账号(口令只靠手输);再带 -dnfserverui 时选服务器、选频道用真界面(从频道目录服务读列表,选服务器 → 选频道 → 连接),不带就是上面的占位自动放行。不带 -dnfonline 时一切与以前一字不变;阶段日志只打 DNF_ONLINE stage= 行(不含账号、口令、地址、角色名)。
    /// 带 -dnfflow 时玩整条流程(<see cref="GameFlow"/>,证据 E-093):从选角(-dnfflowfrom char,证据 E-096:方向键移动选中、回车或空格开始游戏、Esc 或点"结束游戏"退出,点角色格子选中)、
    /// 城镇(town,默认)、副本选择(select)或副本(dungeon)开始;
    /// 城镇走城镇图册(<see cref="AtlasTownWorld"/>,证据 E-095):登录落在赛丽亚房间、走进地图边缘的出口换区域、艾尔文防线走到地下城入口区域再走进右边的出口打开世界地图,
    /// 换区域与进图停在加载画面(过场图 + 边条 + 标题);-dnflegacytown 退回只有赛丽亚房间一张图的老行为(城镇里按回车打开副本选择的占位),-dnfnosplash 去掉所有加载画面。
    /// -dnftownarea 城镇/区域(例如 1/0)不带流程,直接看城镇图册里的一块区域(主角在登录落脚点,-dnfhero 可改位置;离屏渲染一帧与命令行 town-shot 对拍)。
    /// 选择界面上下键选、左右键选难度(M33,能选到哪一档看通关记录)、回车或空格进入、Esc 回城,
    /// 副本(-dnfdungeon,默认洛兰)打完在结算菜单上选再次挑战、选择其它地下城、返回城镇,各去各的阶段。
    /// 再带 -dnfbot(-dnfexplore)时由 <see cref="FlowBot"/> 替你走完全程,结算选择依次按 -dnfflowchoices(默认 retry,select,town,用完就停);
    /// -dnftimescale N(1 到 6)把每帧的时间步放大,无人值守的检查用它缩短墙钟时间。每次阶段切换在日志里留一行 DNF_FLOW。
    /// 不分发、不复制任何原版内容:数据只在内存里解码。
    ///
    /// 数据目录(里面要有 Script.pvf 与 ImagePacks2)按下面的顺序找:
    ///   1. 命令行 -dnfdir &lt;目录&gt;;2. 环境变量 DNF_DIR;3. 上次在界面里输入并保存的路径(PlayerPrefs);
    ///   4. (仅编辑器)仓库根目录 local.env 里的 DNF_DIR;5. 应用的持久数据目录下的 DNF 文件夹(Android/iOS 把数据放这里)。
    /// 都找不到就显示一个输入框。
    ///
    /// 命令行:-dnfdir &lt;目录&gt; -dnfmap &lt;PVF 内地图路径&gt; [-dnfshot &lt;输出.png&gt; [-dnftime &lt;毫秒&gt;]] [-dnfquitafter &lt;秒&gt;]
    ///         [-dnfnohero] [-dnfhero x,y,left|right,rest|move,毫秒[,镜头x]] [-dnfautowalk 秒:动作,…]
    ///         [-dnfmonsters | -dnfnomonsters] [-dnfnodamage] [-dnfplayat &lt;秒&gt;] [-dnfnosound | -dnfsound]
    ///         [-dnfjobcombat](G-1,默认关:联网的神枪手/女枪手进副本按自己职业的角色脚本与近战普攻战斗;关着或职业不是枪手系时与以前一字不变,见 TownDemo.JobCombat.cs)
    ///         [-dnfframelog](B12,默认关:带 -dnfonline 时联网会话收发的每一帧写一行 DNF_FRAME dir=in|out cls= id= len= env= t=,只有方向、类号、包号、整帧长度、信封结果与毫秒数,没有载荷内容;每个会话最多 20000 行;不带时一字不变)
    ///         [-dnfdungeon &lt;副本定义路径&gt; [-dnfbot | -dnfexplore] [-dnfsmash] [-dnfseed &lt;整数&gt;] [-dnfrandomlayout] [-dnfafterclear &lt;秒&gt;] [-dnfdifficulty 0..4]]
    ///         [-dnfflow … -dnfraisedifficulty](M33:副本难度;流程自动机在选择界面把难度调到当前能选的最高一档)
    /// 带 -dnfshot 时只离屏渲染一帧写成 PNG 就退出(用来和 CPU 合成器逐字节对照,见 tools/unity-build-town.sh);
    /// 这时默认不画主角,带 -dnfhero 才把主角摆到指定的位置、朝向与动作进度(与 dnf render-town --scene --hero 同一写法)。
    /// 带 -dnfquitafter 时实时运行指定秒数后退出,并在日志里留一行 DNF_TOWN_DEMO ran …(用来在无窗口的环境里检查实时循环)。
    /// 带 -dnfautowalk 时不读键盘,按"开始运行后第几秒:动作"的时间表替主角按键(方向 left、right、up、down、none,可用 + 组合,再加 attack、jump 表示按一下攻击、跳跃键,a、s、d 表示按一下技能键;
    /// 见 <see cref="CombatScript"/>),用来无人值守地验证走动、撞墙、镜头跟随与挥击(例如 -dnfautowalk 0.5:left,3:none,3.2:attack)。-dnfnohero 完全不带主角。
    /// 副本房间默认带怪物(-dnfnomonsters 去掉);离屏渲染一帧时默认不带(与 CPU 合成的参照一致),带 -dnfmonsters 才画。
    /// 怪物会还手(E-086):主角有生命值、被打中会受击硬直、屏幕左下角有血条;-dnfnodamage 让主角没有生命值、打不到(与命令行 combat-check --no-damage 一致),
    /// 按时刻对拍的回归检查用它,免得还手改变事件的时刻。
    /// 带 -dnfplayat &lt;秒&gt; 与 -dnfshot 时,离屏渲染前先让房间战斗按 -dnfautowalk 的时间表以固定 1/60 秒步长确定地模拟到这一刻(此时自动带怪物与主角),
    /// 与命令行 combat-check 同一份模拟,用来把战斗中的一帧与 CPU 合成逐字节对照(见 tools/unity-build-town.sh)。
    /// 副本同理:-dnfdungeon -dnfbot -dnfplayat &lt;秒&gt; -dnfshot 先让自动机按固定 1/60 秒步长打到这一刻,与命令行 dungeon-check --bot --shots-at 对照;
    /// 再带 -dnfafterclear &lt;秒&gt; 时,副本走完(首领清空)之后主角站着不动、时间再走这么久(结算画面就这样出现),与命令行 --after-clear 同一个规则。
    /// 首领清空 3 秒后出结算菜单(再次挑战 F13、选择其它地下城 F11、返回城镇 F12,笔记本键盘用 1、2、3;或者点菜单行,触摸也行;
    /// 选定时日志里留一行 DNF_SETTLE choice=…,流程由外面接,证据 E-091)。
    /// 按键(副本房间里的主角,按原版默认键位,证据 E-072、E-076):方向键 走动(按住;同方向再按一下接着按住 = 奔跑);X 普攻(连按接下一段);C 跳跃;
    /// A S D 前三个技能快捷槽(新建的剑士是鬼斩、上挑、后跳,各有冷却);Z 是出招指令里的"技能"键、空格是"增益"键(E-140、E-141,人在战斗里操作时;指令开着)。
    /// P 暂停/继续(战斗里空格让给增益键;暂停着、城镇与选择界面里空格仍是继续、对话、确认);暂停时左右方向键按 50 毫秒步进动画时间;H 显示/隐藏文字;Esc 退出(流程模式的城镇与副本里改为打开系统菜单,见下);点击/触摸 暂停/继续(开着触屏操作层时改用右上角的暂停键)。
    /// 主角死后(副本里,证据 E-115):躺平那一刻起屏幕上方是 10 秒倒计时,攻击键 X 就是使用复活币(原地满血复活、短暂无敌),币用完、到上限或计时走完副本失败、回城镇;-dnfcoins N 指定起始复活币数(默认 5,占位:没有背包),-dnfmonsterdamage N(测试旋钮)让怪物伤害乘上 N 以便无人值守地检查死亡。
    /// 系统菜单(本项目自己的占位设计,原版 Esc 菜单的版式没有读到,<see cref="SystemMenu"/>):流程模式下在城镇与副本里按 Esc 打开,游戏暂停;上下键(或鼠标悬停)选,回车、空格、数字键或点击确定,再按 Esc 关上;副本里是 继续 / 放弃回城 / 退出游戏,城镇里是 继续 / 回选角 / 退出游戏。-dnfmenuat 秒 [-dnfmenuchoose N] 无人值守地走一遍(副本阶段开始后第几秒打开、再过一秒选第 N 项),日志里留 DNF_MENU 行。
    /// 触屏操作层(M13,<see cref="TouchOverlay"/>、<see cref="TouchControls"/>;本项目自己的设计,原版是键盘游戏):手机与平板默认开,桌面带 -dnftouch 开(鼠标左键模拟一根手指)。
    /// 左下按住拖动是浮动摇杆(八向,推到最外圈 = 奔跑),右下是 ATK(普攻)、JMP(跳跃)与 A S D 三个技能键,右上角是暂停键;只在带主角的场景里出现(选角、副本选择、加载、结算菜单不出现,点菜单照旧)。
    /// -dnftouchscript 秒:动作,… 按时间表替手指操作(见 <see cref="TouchScript"/>,例如 0.5:stick=left+run,3:stick=none,3.5:tap=attack),-dnftouchshot &lt;png&gt; [-dnftouchshotat &lt;秒&gt;] 把整个窗口(含控件)存成 PNG,
    /// -dnfnohud 去掉左上角的文字层(手机上默认就没有)。
    /// 声音(<see cref="DnfAudio"/>,证据 E-089、E-090):战斗里有挥击、命中、角色语音、地图音乐与环境声,数据取自用户自备的 audio.xml、SoundPacks 与 Music;
    /// -dnfnosound 关闭;带 -batchmode 的无人值守运行默认静音(整条链路照跑,计数器写进日志的 DNF_AUDIO 行),-dnfsound 才出声;离屏渲染一帧不开声音。
    /// 画面按窗口等比填满并居中(四周留黑边;倍数不一定是整数,像素块略有不均,精灵是点采样不糊),手机、平板与开着触屏操作层时填满安全区;
    /// -dnfscale int 改成只取整数倍(与原版 800×600 像素一一对应,对拍与截图用)。摆法的算式在 <see cref="ScreenFit"/>。
    /// </summary>
    public sealed partial class TownDemo : MonoBehaviour
    {
        public const string DefaultMap = "map/elvengard/(r)gate.map";
        public const string PrefsKey = "DnfDir";

        /// <summary>-dnfflow 没给 -dnfdungeon 时进的副本。</summary>
        public const string DefaultDungeon = "dungeon/act1/lorien.dgn";

        /// <summary>-dnfflow -dnfbot 没给 -dnfflowchoices 时结算菜单依次做的选择。</summary>
        public const string DefaultFlowChoices = "retry,select,town";

        /// <summary>-dnfflow 没给 -dnfworldmap 时副本选择界面用的世界地图(基线 S05 拍的就是洛兰这张)。</summary>
        public const string DefaultWorldMap = "worldmap/lorien.wdm";

        private enum State
        {
            Loading,
            NeedDirectory,
            Running,
            Failed,
        }

        [SerializeField] private string mapPath = DefaultMap;

        private static readonly Color StageBackground = new Color32(40, 40, 40, 255);

        private State _state = State.Loading;
        private string _message = "Starting…";
        private bool _failedOnline;        // 最近一次 Fail 发生时联网外壳在不在:在的话失败屏只画通用中文文案、不给目录输入框(M-06)
        private string _dirInput = "";
        private string _argDir;
        private string _shotPath;
        private long _shotTimeMs = 545;
        private float _quitAfterSeconds = -1f;
        private double _quitAfterSimSeconds = -1.0;
        private double _simElapsedMs;
        private int _frames;
        private float _runningSince = -1f;
        private DnfAssets _assets;
        private TownView _view;
        private IHeroSession _session;
        private bool _noHero;
        private bool _heroInput = true;
        private SkillKeys _heldSkills;            // 这一帧还按着的技能键(蓄力类技能用,E-138)
        private readonly OnlineSettlementInputGate _settleInputGate = new OnlineSettlementInputGate();
        private string _heroSpec;
        private bool? _monsters;
        private bool _noDamage;
        private ScreenFitMode _fitMode = ScreenFitMode.Fit;   // -dnfscale fit|int:桌面上逻辑屏怎么放进窗口(缺省等比填满;int 是整数倍,对拍与截图用)
        private bool _noExp;
        private int _heroLevel = 1;
        private HeroProgress _progress;
        private string _savePath;                          // -dnfsave <路径|none>(M26):存档文件;没给时有窗口的运行存在 persistentDataPath 里,无人值守(-batchmode)的运行不存档
        private bool _heroLevelGiven;                      // 命令行给了 -dnflevel:读档之后等级以命令行为准,并且没有明确的 -dnfsave 时不碰默认存档
        private FileHeroSaveStore _saveStore;
        private HeroSave _loadedSave;
        private HeroSaver _saver;
        private AvatarSession _avatars;                    // 装扮会话(r15-avatarhost):装扮栏、衣柜与存档;跟着主角进度一起造,城镇世界、背包装扮页、存档员都接它
        private string _saveError;
        private bool _noteSaveLook;
        private int _savedLevel = 1;                       // 选角界面上画的等级:存档里的(没有存档是 1)
        private ReviveCoins _coins;
        private int _coinStock = ReviveCoins.DefaultStock;
        private int _monsterDamageScale = 1;
        private readonly OverlayArt _menuArt = new OverlayArt();
        private string _fontArg;                           // -dnffont <路径[#下标]>(M29):指定画汉字的字体文件;没给时读环境变量 DNF_FONT,再按平台的候选清单找
        private bool _noFont;                              // -dnfnofont:不装汉字字体,界面保持英文占位(与 CPU 参照一致)
        private UnityGlyphFonts _fonts;
        private ItemTexts _itemTexts;
        private NpcNames _npcNames;                        // 城镇 NPC 头顶的名字(M30):装了字体与文字表之后才有,按 NPC 编号缓存
        private TownHud _townHud;                          // 城镇里的原版底栏(M30):只在有等级进度的流程里画,取不到底栏的图包时是 null
        private bool _townHudTried;
        private int _townHudSerial = -1;                   // 最近一次画出城镇底栏的阶段序号(日志只记每个阶段第一次)
        private bool _fontStatsLogged;
        private bool _menuWasOpen;
        private double _menuProbeAtSeconds = -1.0;
        private int _menuProbeChoice = 2;
        private float _stageRealStart;
        private float _menuProbeOpenedAt = -1f;
        private bool _menuProbeDone;
        private bool _menuPausedIt;
        private bool _bagWasOpen;
        private bool _overlayWasOpen;
        private double _bagProbeAtSeconds = -1.0;
        private float _bagProbeOpenedAt = -1f;
        private bool _bagProbeEquipped;
        private float _bagProbeClosedAt = -1f;
        private bool _bagProbeDone;
        private bool _shopWasOpen;
        private double _shopProbeAtSeconds = -1.0;
        private float _shopProbeOpenedAt = -1f;
        private bool _shopProbeTraded;
        private float _shopProbeClosedAt = -1f;
        private bool _shopProbeDone;
        private QuestBook _questBook;                      // 任务系统(M31):有等级进度的流程里造,整次运行一个;没有等级进度或读不出任务表时是 null
        private bool _questTried;
        private QuestHud _questHud;                        // 任务提示条与追踪(M31):按墙钟推进
        private bool _questWasOpen;
        private int _questSeenSerial = -1;                 // 最近一次记过任务标记日志的城镇阶段序号
        private int _questActionsLogged;                   // 接 + 交 + 放弃的累计次数(变了才写日志)
        private int _questEventsLogged;                    // 击杀计数 + 任务物品计数(变了才写日志)
        private int _questToastsLogged;
        private int _questMarksSerial = -1;                // 最近一次画出 NPC 头顶标记的城镇阶段序号(日志只记每个阶段第一次)
        private double _questProbeAtSeconds = -1.0;
        private float _questProbeStepAt = -1f;
        private int _questProbeStep;
        private bool _questProbeDone;
        private int _questProbeNpc = -1;
        private bool _skillWasOpen;
        private double _skillProbeAtSeconds = -1.0;
        private float _skillProbeStepAt = -1f;
        private int _skillProbeStep;
        private bool _skillProbeDone;
        private int _skillOpsLogged;                       // 技能窗口里学 + 退 + 重置 + 摆快捷栏的累计次数(变了才写日志)
        private double _potionProbeAtSeconds = -1.0;
        private float _potionProbeStepAt = -1f;
        private int _potionProbeStep;
        private bool _potionProbeDone;
        private int _bagUsesLogged;
        private int _shopSeenSerial = -1;
        private int _shopTradesLogged;
        private EquipmentStats _bagWorn;
        private int _bagWornVersion = -1;
        private TownHero _bagWornHero;
        private int _noteDeaths;
        private int _noteRevives;
        private int _noteGoldPicked = -1;
        private int _noteItemsPicked = -1;
        private int _noteObjects = -1;                     // 这一局物件的统计签名(打翻数 + 放出的 [item] 动作数 + 是否挥中过),变了写一行 DNF_OBJECT
        private bool _noteLabelsDrawn;                     // 这一局已经为"画出过地上名牌"写过 DNF_LABEL
        private bool _noteLabelsSelected;                  // 这一局已经为"画出过选中的名牌"写过 DNF_LABEL
        private bool _noteClear;                           // 这一局已经为"首领清空、结算出评分与通关经验"写过 DNF_CLEAR
        private int _platesSerial = -1;                    // 最近一次画出城镇名牌的阶段序号(日志只记每个阶段第一次)
        private double _playAtSeconds = -1.0;
        private double _afterClearSeconds;
        private SettlementChoice _loggedChoice;
        private string _dungeonPath;
        private int _difficulty;                           // -dnfdifficulty:副本难度(0 到 4),不检查通关记录(M33)
        private bool _raiseDifficulty;                     // -dnfraisedifficulty:流程自动机在选择界面把难度调到当前能选的最高一档
        private bool _flowMode;
        private bool _netMode;                              // -dnfnet:先真联网(网关登录到选角进城)再进城镇
        private string _netRoot;                            // -dnfnetroot:仓库根(读本地开发凭据);不给时从数据目录向上找
        private int _netPort = -1;                          // -dnfnetport:游戏频道端口(不给用编排默认)
        private OnlineEntryResult _netResult;               // 进城后的联网结果(持有活连接,退出时释放)
        private CancellationTokenSource _netCancel;
        private volatile int _netStage = -1;                // 后台编排的最新阶段(主线程只读它打日志)
        private bool _netDungeon;                           // -dnfnetdungeon:-dnfnet 进城之后,同一会话上接着走联网进副本
        private int _netDungeonId;                          // 联网进副本的副本编号(0 到 65535)
        private int _netDungeonMode;                        // 联网进副本的模式(0 到 4)
        private volatile bool _netDungeonDone;              // 后台进副本这一步已有结局(成功或失败),主线程据此放行城镇流程
        private const float NetDungeonWaitLimitSeconds = 90f; // 等进副本有结局的兜底上限(后台三步各有超时,合计不过半分钟)
        private const float NetMachineWaitSeconds = 2f;     // 进副本成功之后等联网战斗状态机就位的上限(它在进副本回调返回后马上由后台线程建,正常几毫秒)
        private const string NetRoomFlowFrom = "netroom";   // 流程的内部起点:联网进副本成功、直接进联网房间(不是命令行取值,-dnfflowfrom 写它无效)
        private OnlineDungeonCombatRunner _netCombat;       // -dnfnetdungeon:进副本成功后接着跑的联网战斗(为空 = 没有联网战斗)
        private OnlineDungeonResult _netEntry;              // -dnfnetdungeon:进副本这一步的结局(后台回调写、_netDungeonDone 之后主线程读;成功时带起始地图)
        private OnlineDungeonRoom _netRoom;                 // 联网副本房间的接线(进联网房间时造,见 PrepareNetRoom)
        private HostedRoomRun _netRun;                      // 造好、还没被流程取走的联网房间这一局(流程的副本工厂取一次,见 TakeNetRun)
        private bool _netRoomNoted;                         // 联网房间选定回城的那一刻已经写过 DNF_NET stage=room return
        private bool _netBot;                               // -dnfnetbot:联网房间里也让自动机打(要同时带 -dnfbot -dnfnet -dnfnetdungeon,见 HostedRoomBot.IgnoredReason)
        private bool _netBotOn;                             // -dnfnetbot 三者齐全、真正生效(进流程之前定下);默认 false:联网房间与以前一字不变
        private string _flowFrom = "town";
        private string _flowChoices = DefaultFlowChoices;
        private string _worldMapPath = DefaultWorldMap;
        private bool _legacyTown;
        private bool _noSplash;
        private TownPlace? _townArea;
        private double _timeScale = 1.0;
        private GameFlow _flow;
        private FlowBot _flowBot;
        private int _shownSerial;
        private int _loggedEvents;
        private bool _flowDoneNoted;
        private DungeonBot _bot;
        private bool _botExplore;
        private bool _learnSkills;                         // -dnflearn:开局先让主角按自动机策略把技能点花光(M35,E-127;快捷栏随之排满)
        private bool _smash;                               // -dnfsmash:自动机清房、捡完金币之后顺手打翻房间里的可破坏物件(M34,E-126)
        private bool _useBot;
        private int _seed = 1;
        private bool _randomLayout;
        private CombatScript _script = new CombatScript();
        private DnfAudio _audio;
        private bool _noSound;
        private bool _forceSound;
        private Camera _bars;
        private double _clockMs;          // 本帧显示的动画时间(毫秒)
        private double _originReal;       // t = 0 对应的 Time.realtimeSinceStartupAsDouble;动画时间按墙钟走,所以打开数据时的卡顿不会算进去
        private double _pausedAtMs;
        private bool _paused;
        private bool _hud = true;
        private bool _hudArg;                         // -dnfhud:联网外壳下强制开调试文字层(联网下默认关,F1 随时可开关)
        private bool _noHudArg;                       // -dnfnohud:明确关(优先于 -dnfhud)
        private TouchOverlay _touch;
        private bool _touchForced;                    // -dnftouch:桌面上也开触屏操作层(鼠标模拟一根手指)
        private string _touchScriptText;              // -dnftouchscript:按时间表替手指操作
        private string _touchShotPath;                // -dnftouchshot:实时运行到 -dnftouchshotat 秒时把整个窗口(含控件)截成 PNG
        private double _touchShotAtSeconds = 3.0;
        private bool _touchShotStarted;
        private int _spriteCount;
        private float _fps = 60f;
        private GUIStyle _label;
        private GUIStyle _field;
        private GUIStyle _button;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            Application.runInBackground = true;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            if (Application.isMobilePlatform)
            {
                _hud = false;                  // 手机上没有 F1 键切换文字层,默认不让调试文字盖住画面
            }
            // 黑边相机:先把整个窗口清成黑色,舞台相机只在中间等比放大后的 800×600 视口里画(见 LateUpdate)
            var go = new GameObject("DnfBars") { hideFlags = HideFlags.HideAndDontSave };
            _bars = go.AddComponent<Camera>();
            _bars.clearFlags = CameraClearFlags.SolidColor;
            _bars.backgroundColor = Color.black;
            _bars.cullingMask = 0;
            _bars.depth = -100;
            DevShotCapture.AttachIfWanted(gameObject);   // 窗口内截图:-dnfshotdir / -dnfshotauto,仅开发构建与编辑器,不带参数什么也不做(见 DevShotCapture.cs)
        }

        private IEnumerator Start()
        {
            ParseArguments();
            yield return null; // 让第一帧("Starting…")先出来,再做耗时的打开
            if (!TryResolveDirectory(out string dir))
            {
                _state = State.NeedDirectory;
                _message = "Could not find the game data folder (it must contain Script.pvf and ImagePacks2).";
                yield break;
            }
            yield return OpenAndRun(dir);
        }

        private void ParseArguments()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++)
            {
                string value = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "-dnfdir":
                        if (value != null) { _argDir = value; i++; }
                        break;
                    case "-dnfmap":
                        if (value != null) { mapPath = value; i++; }
                        break;
                    case "-dnfshot":
                        if (value != null) { _shotPath = value; i++; }
                        break;
                    case "-dnftime":
                        if (value != null && long.TryParse(value, out long t)) { _shotTimeMs = t; i++; }
                        break;
                    case "-dnfnohero":
                        _noHero = true;
                        break;
                    case "-dnfhero":
                        if (value != null) { _heroSpec = value; i++; }
                        break;
                    case "-dnfautowalk":
                        if (value != null) { _script = CombatScript.Parse(value); i++; }
                        break;
                    case "-dnfmonsters":
                        _monsters = true;
                        break;
                    case "-dnfnomonsters":
                        _monsters = false;
                        break;
                    case "-dnfnodamage":
                        _noDamage = true;
                        break;
                    case "-dnfjobcombat":
                        _jobCombat = true;   // G-1:联网枪手系主角进副本按自己职业的档案战斗(默认关;是否真的生效由 JobCombatForRun 按联网职业定)
                        break;
                    case "-dnfscale":
                        if (value != null && ScreenFit.TryParseMode(value, out ScreenFitMode fitMode)) { _fitMode = fitMode; i++; }
                        break;
                    case "-dnfnoexp":
                        _noExp = true;
                        break;
                    case "-dnflevel":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int heroLevel) && heroLevel >= 1 && heroLevel <= 85) { _heroLevel = heroLevel; _heroLevelGiven = true; i++; }
                        break;
                    case "-dnfsave":
                        if (value != null) { _savePath = value; i++; }
                        break;
                    case "-dnfcoins":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int stock) && stock >= 0 && stock <= 99) { _coinStock = stock; i++; }
                        break;
                    case "-dnfmonsterdamage":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int mds) && mds >= 1 && mds <= 100000) { _monsterDamageScale = mds; i++; }
                        break;
                    case "-dnfmenuat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double mat) && mat >= 0.0) { _menuProbeAtSeconds = mat; i++; }
                        break;
                    case "-dnfmenuchoose":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int mch) && mch >= 1 && mch <= 9) { _menuProbeChoice = mch; i++; }
                        break;
                    case "-dnfbagat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double bat) && bat >= 0.0) { _bagProbeAtSeconds = bat; i++; }
                        break;
                    case "-dnfshopat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double sat) && sat >= 0.0) { _shopProbeAtSeconds = sat; i++; }
                        break;
                    case "-dnfquestat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double qat) && qat >= 0.0) { _questProbeAtSeconds = qat; i++; }
                        break;
                    case "-dnflearn":
                        _learnSkills = true;
                        break;
                    case "-dnfskillat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double kat) && kat >= 0.0) { _skillProbeAtSeconds = kat; i++; }
                        break;
                    case "-dnfpotionat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double pat) && pat >= 0.0) { _potionProbeAtSeconds = pat; i++; }
                        break;
                    case "-dnfplayat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double pa)) { _playAtSeconds = pa; i++; }
                        break;
                    case "-dnfafterclear":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double ac)) { _afterClearSeconds = ac; i++; }
                        break;
                    case "-dnfdungeon":
                        if (value != null) { _dungeonPath = value; i++; }
                        break;
                    case "-dnfraisedifficulty":
                        _raiseDifficulty = true;
                        break;
                    case "-dnfdifficulty":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int diff) && diff >= 0 && diff < DungeonSession.DifficultyCount) { _difficulty = diff; i++; }
                        break;
                    case "-dnfbot":
                        _useBot = true;
                        break;
                    case "-dnfexplore":
                        _useBot = true;
                        _botExplore = true;
                        break;
                    case "-dnfsmash":
                        _smash = true;
                        break;
                    case "-dnfseed":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int seed)) { _seed = seed; i++; }
                        break;
                    case "-dnfrandomlayout":
                        _randomLayout = true;
                        break;
                    case "-dnfnosound":
                        _noSound = true;
                        break;
                    case "-dnfsound":
                        _forceSound = true;
                        break;
                    case "-dnfflow":
                        _flowMode = true;
                        break;
                    case "-dnfnet":
                        _netMode = true;
                        break;
                    case "-dnfonline":
                        _onlineMode = true;      // 联网外壳(登录 → 选服 → 选频道 → 选角 → 进游戏);要不要生效由 OnlineShellWanted 定
                        break;
                    case "-dnfonlineuser":
                        if (value != null) { _onlineUser = value; i++; }
                        break;
                    case "-dnfserverui":
                        _serverUi = true;        // 联网外壳的选服务器、选频道用真界面(r18-serverui);没带 -dnfonline 时没有作用
                        break;
                    case "-dnfallowcharwrite":
                        _onlineAllowCharWrite = true; // 仅开发构建生效：允许联网外壳创建/删除角色写操作(1/5、1/6)
                        break;
                    case "-dnfonlineareas":
                        if (value != null && TryParseOnlineSwitch(value, out bool areaSync)) { _onlineAreaSync = areaSync; i++; }
                        break;
                    case "-dnfnetroot":
                        if (value != null) { _netRoot = value; i++; }
                        break;
                    case "-dnfnetport":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int nport) && nport > 0 && nport < 65536) { _netPort = nport; i++; }
                        break;
                    case "-dnfdirport":
                        if (value != null && int.TryParse(value, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out int dport) && dport > 0 && dport < 65536) { _netDirPort = dport; i++; }
                        break;
                    case "-dnfnetbot":
                        _netBot = true;      // 要不要生效、缺什么,进流程之前由 ResolveNetBot 定
                        break;
                    case "-dnfnetdungeon":
                        // -dnfnetdungeon <副本编号 0..65535> <模式 0..4>:两个参数都合规才生效(解析与范围见 OnlineDungeonRunner.TryParseArguments);
                        // 写错就当没带,只留一行提示
                        if (i + 2 < args.Length && OnlineDungeonRunner.TryParseArguments(value, args[i + 2], out int ndDungeon, out int ndMode))
                        {
                            _netDungeon = true;
                            _netDungeonId = ndDungeon;
                            _netDungeonMode = ndMode;
                            i += 2;
                        }
                        else
                        {
                            Debug.Log("DNF_NET stage=dungeon ignored reason=BadArguments");
                        }
                        break;
                    case "-dnfflowfrom":
                        if (value != null && (value == "char" || value == "town" || value == "select" || value == "dungeon")) { _flowFrom = value; i++; }
                        break;
                    case "-dnfflowchoices":
                        if (value != null) { _flowChoices = value; i++; }
                        break;
                    case "-dnfworldmap":
                        if (value != null) { _worldMapPath = value; i++; }
                        break;
                    case "-dnflegacytown":
                        _legacyTown = true;
                        break;
                    case "-dnfnosplash":
                        _noSplash = true;
                        break;
                    case "-dnftownarea":
                        if (value != null) { _townArea = ParseTownArea(value); i++; }
                        break;
                    case "-dnftimescale":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double ts)) { _timeScale = Math.Max(1.0, Math.Min(6.0, ts)); i++; }
                        break;
                    case "-dnfquitafter":
                        if (value != null && float.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out float q)) { _quitAfterSeconds = q; i++; }
                        break;
                    case "-dnfquitaftersim":
                        if (value != null && TownDemoQuitPolicy.TryParseQuitAfterSim(value, out double qSim)) { _quitAfterSimSeconds = qSim; i++; }
                        break;
                    case "-dnftouch":
                        _touchForced = true;
                        break;
                    case "-dnftouchscript":
                        if (value != null) { TouchScript.Parse(value); _touchScriptText = value; _touchForced = true; i++; }   // 先解析一遍:写错了在启动时就报错
                        break;
                    case "-dnftouchshot":
                        if (value != null) { _touchShotPath = value; _touchForced = true; i++; }
                        break;
                    case "-dnftouchshotat":
                        if (value != null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double tsa)) { _touchShotAtSeconds = tsa; i++; }
                        break;
                    case "-dnfnohud":
                        _hud = false;
                        _noHudArg = true;
                        break;
                    case "-dnfhud":
                        _hudArg = true;
                        break;
                    case "-dnffont":
                        if (value != null) { _fontArg = value; i++; }
                        break;
                    case "-dnfnofont":
                        _noFont = true;
                        break;
                    case "-dnfframelog":
                        _frameLog = true;        // 逐帧诊断日志(B12,默认关;只对联网外壳 -dnfonline 有作用),见 TownDemo.OnlineShell.cs
                        break;
                }
            }
            ParseOnlineAutoArguments(args);
        }

        private static bool IsDataDirectory(string dir)
        {
            return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "Script.pvf"));
        }

        private bool TryResolveDirectory(out string dir)
        {
            string saved = PlayerPrefs.GetString(PrefsKey, "");
            string[] candidates =
            {
                _argDir,
                Environment.GetEnvironmentVariable("DNF_DIR"),
                saved,
                ReadLocalEnv(),
                Path.Combine(Application.persistentDataPath, "DNF"),
            };
            foreach (string c in candidates)
            {
                if (IsDataDirectory(c))
                {
                    dir = c;
                    return true;
                }
            }
            dir = null;
            _dirInput = !string.IsNullOrEmpty(saved) ? saved : (_argDir ?? "");
            return false;
        }

        /// <summary>编辑器里:读仓库根目录 local.env 的 DNF_DIR(该文件已被 .gitignore 排除)。播放器里不读。</summary>
        private static string ReadLocalEnv()
        {
#if UNITY_EDITOR
            try
            {
                string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "local.env"));
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("DNF_DIR=", StringComparison.Ordinal))
                        {
                            return t.Substring("DNF_DIR=".Length).Trim().Trim('"', '\'');
                        }
                    }
                }
            }
            catch (IOException)
            {
            }
#endif
            return null;
        }

        private IEnumerator OpenAndRun(string dir)
        {
            _state = State.Loading;
            _message = "Opening the game data…";
            yield return null;
            ResolveNetBot();
            if (OnlineShellWanted())
            {
                yield return OpenOnlineShell(dir);     // -dnfonline:联网外壳,见 TownDemo.OnlineShell.cs
                yield break;
            }
            if (_netMode)
            {
                // 真联网:-dnfnet 时先把网关登录一路跑到选角进城,成功了再按流程进城(角色本体数据先用本地占位)
                bool entered = false;
                yield return RunOnlineEntry(dir, ok => entered = ok);
                if (!entered)
                {
                    yield break; // 失败已经在 RunOnlineEntry 里报进日志与提示屏了
                }
                _flowMode = true;
                // 联网进副本成功(拿到有怪的起始地图、战斗状态机就位):流程直接从联网房间起步(StartFlow 里造不出来会退回城镇);其余照旧进城镇
                _flowFrom = NetRoomWanted ? NetRoomFlowFrom : "town";
            }
            else if (_netDungeon)
            {
                // 联网进副本要在 -dnfnet 的基础上:没带 -dnfnet 就不联网,参数只留一行提示,其它行为不变
                Debug.Log("DNF_NET stage=dungeon ignored reason=NeedsDnfnet");
            }
            try
            {
                DisposeView();
                _assets = DnfAssets.Open(dir);
                InstallFonts();
                if (_flowMode)
                {
                    StartFlow();
                    _session = _flow.Session;
                    _view = new TownView(_assets, _flow.Scene, StageBackground);
                    _shownSerial = _flow.StageSerial;
                    LogNewFlowEvents();
                }
                else
                {
                    _session = TryCreateSession();
                    _view = _session != null
                        ? new TownView(_assets, _session, StageBackground)
                        : new TownView(_assets, mapPath, TownProjection.FromE024, StageBackground);
                }
                _audio = TryCreateAudio(dir);
            }
            catch (Exception e)
            {
                Fail(e);
                yield break;
            }

            if (!string.IsNullOrEmpty(_shotPath))
            {
                SaveShotAndQuit();
                yield break;
            }

            if (_quitAfterSeconds < 0f && _quitAfterSimSeconds <= 0.0)
            {
                PlayerPrefs.SetString(PrefsKey, dir); // 无人值守的检查运行不改动用户的偏好
            }
            _clockMs = 0;
            _simElapsedMs = 0.0;
            _paused = false;
            _originReal = Time.realtimeSinceStartupAsDouble;
            _state = State.Running;
            _runningSince = Time.realtimeSinceStartup;
            CreateTouch();
            Debug.Log("DNF_TOWN_DEMO running map=" + (_session != null ? _session.MapPath : mapPath) + " npcs=" + _view.NpcCount + " layers=" + _view.LayerCount + HeroLog());
        }

        /// <summary>
        /// -dnfnet 的联网一段:先在仓库根读本地开发凭据(与探针同源,只给开发版用),再在后台线程跑
        /// 网关登录到选角进城的编排;主线程轮询阶段、更新加载屏并打日志。全过程不打印任何凭据;
        /// 成功时保留结果对象(它持有与服务端的活连接,退出时释放),失败时把失败面写进日志与提示屏。
        /// 进城后暂未接心跳回复(不回心跳服务端不会马上断开,足够手动试玩),后续单做。
        /// </summary>
        private IEnumerator RunOnlineEntry(string dataDir, Action<bool> done)
        {
            ResolveNetRoot(dataDir, out string repoRoot);
            OnlineEntrySettings settings = null;
            string problem = null;
            if (repoRoot == null || !LocalDevEntrySettings.TryLoad(repoRoot, out settings, out problem))
            {
                problem ??= "找不到仓库根(需要 -dnfnetroot,或从数据目录向上找含本地凭据文件的目录)";
                Debug.Log("DNF_NET failed stage=settings problem=" + problem);
                Fail(new InvalidOperationException("联网设置不完整:" + problem));
                done(false);
                yield break;
            }
            if (_netPort > 0) settings.ChannelPort = _netPort;

            _netCancel = new CancellationTokenSource();
            _netStage = -1;
            var entry = new OnlineTownEntry(settings);
            Task<OnlineEntryResult> task = Task.Run(() =>
                entry.RunAsync(stage => _netStage = (int)stage, _netCancel.Token));
            int reportedStage = -1;
            while (!task.IsCompleted)
            {
                int stage = _netStage;
                if (stage != reportedStage)
                {
                    reportedStage = stage;
                    Debug.Log("DNF_NET stage=" + (OnlineStage)stage);
                    _message = "联网中:" + StageText(stage) + "…";
                    _state = State.Loading;
                }
                yield return null;
            }

            if (task.IsFaulted)
            {
                Exception e = task.Exception != null ? task.Exception.GetBaseException() : new Exception("online task");
                Debug.Log("DNF_NET failed exception=" + e.GetType().Name);
                Fail(e);
                done(false);
                yield break;
            }
            if (task.IsCanceled)
            {
                Fail(new OperationCanceledException("联网已取消"));
                done(false);
                yield break;
            }

            OnlineEntryResult result = task.Result;
            if (result.Entered)
            {
                _netResult = result;
                Debug.Log($"DNF_NET entered slot={result.Slot} frames={result.FramesSeen} mismatches={result.SecondLayerMismatches}");
                _message = "已进城";
                if (_netDungeon)
                {
                    // 带 -dnfnetdungeon:会话由进副本独占(它不回心跳,不能与心跳泵同时收同一个会话),
                    // 所以这里不立刻起心跳;进副本之后由 OnlineDungeonRunner 接上同一个心跳泵,日志同文。
                    Debug.Log(OnlineNetLog.Snapshot(result.Snapshot));
                    Debug.Log(OnlineNetLog.SessionDigest(result.Session.Events));
                    yield return RunOnlineDungeon(result.Session);
                    done(true);
                    yield break;
                }
                // 进城后由保活泵独占接收:服务端每 300 秒发一次心跳通知,不回会在 1200 秒被断开(E-306)。
                OnlineHeartbeat.RunAsync(result.Session, _netCancel.Token).ContinueWith(
                    t =>
                    {
                        if (t.Status == TaskStatus.RanToCompletion)
                        {
                            Debug.Log("DNF_NET heartbeat answered=" + t.Result);
                        }
                        else if (t.IsFaulted && t.Exception != null)
                        {
                            Debug.Log("DNF_NET heartbeat ended=" + t.Exception.GetBaseException().GetType().Name);
                        }
                    },
                    TaskContinuationOptions.ExecuteSynchronously);
                done(true);
                yield break;
            }
            Debug.Log($"DNF_NET failed stage={result.Stage} failure={result.Failure} code=" +
                (result.LoginFailureCode.HasValue
                    ? result.LoginFailureCode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : ""));
            result.Dispose();
            Fail(new InvalidOperationException($"联网未进城(阶段 {result.Stage},{result.Failure})"));
            done(false);
        }

        /// <summary>
        /// -dnfnetdungeon 的联网进副本一段:在进城用的同一个会话上走"开始游戏 → 选副本 → 起始地图"(<see cref="OnlineDungeonRunner"/>),
        /// 在后台线程里跑;主线程只等这一步有结局(成功或失败都算)就放行城镇流程。协议与日志都在 OnlineDungeonRunner 里:
        /// 阶段与结局只打 DNF_NET stage=dungeon 行(阶段名、失败原因与计数,不含载荷内容)。
        /// 进副本成功之后 OnlineDungeonRunner 接着在同一个会话上跑联网战斗(<see cref="OnlineDungeonCombatRunner"/>,自己回心跳;日志行首 DNF_NET stage=combat,
        /// 与进副本的日志走同一个回调);战斗结束之后 OnlineDungeonRunner 才接上与以前同一个心跳泵(日志同文 DNF_NET heartbeat …),一直跑到退出(OnDestroy 取消)。
        /// 进副本成功(拿到有怪的起始地图)时,流程从联网房间起步:房间里按起始地图的怪记录造本地怪(<see cref="PrepareNetRoom"/>,走 Play 层既有的房间战斗),
        /// 本地怪的死亡由 <see cref="HostedRoomRun"/> 在每帧推进房间时观察并排给战斗跑器(每只一次、带服务端编号),联网结算收齐之后流程回城镇。
        /// 进副本没成功(没有起始地图)时不跑战斗、不进房间,行为与以前一字不变。
        /// </summary>
        private IEnumerator RunOnlineDungeon(GameClientSession session)
        {
            _message = "联网中:进副本…";
            _state = State.Loading;
            _netDungeonDone = false;
            _netEntry = null;
            var runner = new OnlineDungeonRunner(session);
            _netCombat = runner.UseCombat();
            int dungeonId = _netDungeonId;
            int dungeonMode = _netDungeonMode;
            CancellationToken token = _netCancel.Token;
            _ = Task.Run(() => runner.RunAsync(
                dungeonId, dungeonMode, line => Debug.Log(line), token, entered: r => { _netEntry = r; _netDungeonDone = true; }));
            float waitedSince = Time.realtimeSinceStartup;
            while (!_netDungeonDone)
            {
                if (Time.realtimeSinceStartup - waitedSince > NetDungeonWaitLimitSeconds)
                {
                    // 后台各步都有超时,正常到不了这里;兜底只防加载屏永远不走
                    Debug.Log("DNF_NET stage=dungeon failed step=host failure=WaitLimit");
                    yield break;
                }
                yield return null;
            }
            if (_netEntry != null && _netEntry.Entered && _netEntry.StartMap != null)
            {
                // 进副本成功:战斗状态机在回调返回之后马上由后台线程建好,这里最多再等两秒让它就位(造联网房间要读它的对应表)
                float machineWaitedSince = Time.realtimeSinceStartup;
                while (_netCombat.Machine == null && !_netCombat.Ended && Time.realtimeSinceStartup - machineWaitedSince < NetMachineWaitSeconds)
                {
                    yield return null;
                }
            }
        }

        /// <summary>
        /// 进联网房间的条件:带 -dnfnetdungeon、进副本成功(拿到起始地图)、起始地图里有怪、联网战斗的状态机已就位。
        /// 满足也只是"尝试进房间"(<see cref="PrepareNetRoom"/> 还可能造不成,那时退回城镇);不满足时流程与以前一字不变。
        /// </summary>
        private bool NetRoomWanted
        {
            get
            {
                return _netDungeon && _netEntry != null && _netEntry.Entered && _netEntry.StartMap != null && _netEntry.StartMap.Monsters.Count > 0
                    && _netCombat != null && _netCombat.Machine != null;
            }
        }

        /// <summary>
        /// 造联网房间这一局(<see cref="OnlineDungeonRoom"/>):先按副本编号与起始地图的地图编号找到房间地图,再用房间自己的 [monster] 当出生点模板、按起始地图的怪记录数造本地怪
        /// (走 <see cref="DemoCombat.CreateSession"/> 的出生点计划,与离线房间同一套怪物与战斗)。成功把这一局留在 <c>_netRun</c>(流程的副本工厂取走)、
        /// 返回 true,<paramref name="dungeonPath"/> 是流程里记的副本路径;造不成(找不到房间地图、房间里一只对得上记录的怪都没有、造的时候出了意外)
        /// 写一行 DNF_NET stage=room 日志、返回 false,宿主退回城镇,与没带 -dnfnetdungeon 时一样。日志行只有状态名与只数。
        /// 注意:起始地图的怪记录里除了服务端怪编号,其余各项含义没读通,所以出生点位置与怪物编号取自房间地图自己的 [monster],只数与顺序按记录——
        /// 记录与房间地图 [monster] 的逐条对应是推断,没有真服核对(见 <see cref="RoomSpawnPlan"/>)。
        /// </summary>
        private bool PrepareNetRoom(string fallbackDungeon, out string dungeonPath)
        {
            dungeonPath = fallbackDungeon;
            _netRun = null;
            try
            {
                Dictionary<int, string> dungeons = WorldMapDef.ParseList(_assets.ReadScript(DungeonRoomPool.DungeonListPath), "dungeon/");
                if (dungeons.TryGetValue(_netDungeonId, out string listed))
                {
                    dungeonPath = listed;
                }
                DungeonRoomPool pool = DungeonRoomPool.ReadFor(_assets, dungeonPath);
                string roomMap = OnlineDungeonRoom.PickRoomMap(pool.Rooms, _netEntry.StartMap.MapId, CountRoomMonsters, out bool exact);
                if (roomMap == null)
                {
                    Debug.Log(OnlineDungeonRoom.LogPrefix + " status=NoRoomMap rooms=" + pool.Rooms.Count + " fallback=town");
                    return false;
                }
                HeroProgress progress = HeroProgressForRun();
                _netRoom = new OnlineDungeonRoom(_netCombat);
                _netRun = _netRoom.CreateRun(
                    plan => DemoCombat.CreateSession(_assets, roomMap, DemoHero.StarterWeapon, _seed, !_noDamage, progress, plan),
                    DungeonSession.SettlementDelayMs, BuildNetMultiRoom(dungeonPath, pool, progress));
                Debug.Log(_netRoom.LogLine() + " mapMatched=" + exact + (_netRoom.MultiRoom ? " multi=on" : string.Empty) + (_netRun == null ? " fallback=town" : string.Empty));
                if (_netRun == null)
                {
                    return false;
                }
                _heroInput = true;
                return true;
            }
            catch (Exception e)
            {
                _netRun = null;
                Debug.Log(OnlineDungeonRoom.LogPrefix + " failed exception=" + e.GetType().Name + " fallback=town");
                return false;
            }
        }

        /// <summary>房间地图自己的 [monster] 有几项(出生点模板数);读不出来(缺脚本、不是房间地图)返回 -1。</summary>
        private int CountRoomMonsters(string mapPath)
        {
            try
            {
                return RoomMap.Read(_assets, mapPath).Monsters.Count;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        /// 联网多房间(r18-hostmulti)的材料:这个副本定义里的默认迷宫(任务迷宫不用)、造房间的工厂(<see cref="CreateNetRoomSession"/>)、地图登记与首领图的查询、日志出口。
        /// 读不出默认迷宫(或读脚本时出了意外)返回 null,联网房间走与以前一字不变的单房间路径;对位、规划与换房的全部逻辑在 <see cref="OnlineDungeonRoom"/>。
        /// </summary>
        private OnlineMultiRoomSetup BuildNetMultiRoom(string dungeonPath, DungeonRoomPool pool, HeroProgress progress)
        {
            try
            {
                var mazes = new List<DungeonMaze>();
                foreach (DungeonMaze maze in DungeonMaze.ParseAll(dungeonPath, _assets.ReadScript(dungeonPath)))
                {
                    if (maze.QuestConnection < 0)
                    {
                        mazes.Add(maze);
                    }
                }
                if (mazes.Count == 0)
                {
                    return null;
                }
                return new OnlineMultiRoomSetup(mazes, (entry, plan) => CreateNetRoomSession(entry, plan, pool, progress))
                {
                    MapAllowsExits = (mapId, exits) => pool.ById(mapId)?.HasDirection(exits) ?? true,
                    IsBossMap = mapId => pool.ById(mapId)?.IsBoss ?? false,
                    Log = line => Debug.Log(line),
                };
            }
            catch (Exception e)
            {
                Debug.Log(OnlineDungeonRoom.LogPrefix + " multi failed exception=" + e.GetType().Name + " fallback=single");
                return null;
            }
        }

        /// <summary>
        /// 联网多房间里造一间房:按这一格的出口码与服务端给的地图编号挑房间地图(<see cref="OnlineDungeonRoom.PickEntryMap"/>),出口物件按迷宫给(与离线副本同一条规则,
        /// <see cref="OnlineDungeonRoom.GateKindAt"/>),主角站在 <see cref="DemoRoom.DefaultSpawn"/>(换房时再由 <see cref="HostedRoomRun.EnterRoom"/> 摆到进来的那扇门),
        /// 房间会话与离线联网房间同一条造法(<see cref="HostedRoomCombat.CreateSession"/> 转 <c>RoomCombatSession.Create</c> 带出生点计划;
        /// 不能在宿主里直接调后者:它的签名里有宿主程序集没有引用的 Dnf.Game 的类型,Unity 编译不过)。挑不出地图返回 null。
        /// </summary>
        private RoomCombatSession CreateNetRoomSession(OnlineRoomEntry entry, Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan, DungeonRoomPool pool, HeroProgress progress)
        {
            string mapPath = OnlineDungeonRoom.PickEntryMap(pool.Rooms, entry.MapId, entry.Exits, entry.Monsters > 0, CountRoomMonsters, out _);
            if (mapPath == null)
            {
                return null;
            }
            RoomMap map = RoomMap.Read(_assets, mapPath);
            List<RoomGate> gates = DemoRoom.BuildGates(_assets, map, entry.Maze.GateSet, side => OnlineDungeonRoom.GateKindAt(entry.Maze, entry.CellX, entry.CellY, side));
            DemoRoom.DefaultSpawn(map, out double x, out double y);
            RoomSession room = DemoRoom.CreateRoom(_assets, map, gates, DemoRoom.DefaultOutfit(_assets, progress?.WeaponPath ?? DemoHero.StarterWeapon), x, y, false);
            return HostedRoomCombat.CreateSession(_assets, room, _seed, !_noDamage, progress, plan);
        }

        /// <summary>流程的副本工厂先问这里:有造好的联网房间就交出去(只交一次),否则返回 null,工厂照旧造离线副本。</summary>
        private IRunSession TakeNetRun()
        {
            HostedRoomRun run = _netRun;
            _netRun = null;
            return run;
        }

        /// <summary>
        /// 联网房间选定回城的那一刻写一行 DNF_NET stage=room return(这一局交了几只击杀、几只被拒收),无人值守的检查读它;只写一次。
        /// 在推进会话之后、流程 Poll 之前调(Poll 一应用回城,当前阶段就不是副本了)。
        /// </summary>
        private void NoteNetRoom(HostedRoomRun run)
        {
            if (_netRoomNoted || run.Choice == SettlementChoice.None)
            {
                return;
            }
            _netRoomNoted = true;
            Debug.Log(OnlineDungeonRoom.LogPrefix + " return choice=" + run.Choice + " reported=" + run.Reported + " dropped=" + run.Dropped);
        }

        /// <summary>
        /// -dnfnetbot 要不要生效(进流程之前调一次):-dnfbot、-dnfnet、-dnfnetdungeon 三者齐全才生效(<see cref="HostedRoomBot.IgnoredReason"/>);缺了写一行
        /// DNF_NET stage=room bot ignored reason=…、开关当没带。没带 -dnfnetbot 什么也不写,联网房间与以前一字不变。
        /// </summary>
        private void ResolveNetBot()
        {
            if (!_netBot)
            {
                return;
            }
            string reason = HostedRoomBot.IgnoredReason(_useBot, _netMode, _netDungeon);
            _netBotOn = reason == null;
            if (!_netBotOn)
            {
                Debug.Log(HostedRoomBot.LogPrefix + " ignored reason=" + reason);
            }
        }

        /// <summary>
        /// 联网房间自动机停手的那一刻写一行 DNF_NET stage=room bot(原因、步数、上报数等,只有状态名与只数);<paramref name="atQuit"/> 为 true 是收尾时
        /// (-dnfquitafter 先到、自动机还在打)也留一行当时的状态。"只写一次、什么时候该写"都在 <see cref="HostedRoomBot.TakeLogLine"/> 里(有测试),这里只转发;
        /// 没生效、不是联网房间时 HostedBot 恒为 null,什么也不写。
        /// </summary>
        private void NoteNetBot(bool atQuit)
        {
            string line = _netBotOn && _flowBot != null && _flowBot.HostedBot != null ? _flowBot.HostedBot.TakeLogLine(atQuit) : null;
            if (line != null)
            {
                Debug.Log(line);
            }
        }

        private static string StageText(int stage) => (OnlineStage)stage switch
        {
            OnlineStage.GatewayLogin => "网关登录",
            OnlineStage.GameServerAddress => "取游戏服地址",
            OnlineStage.ChannelConnect => "连游戏频道",
            OnlineStage.Bootstrap => "收频道启动包",
            OnlineStage.GameLogin => "游戏登录",
            OnlineStage.SelectSlot => "选角进城",
            OnlineStage.Done => "完成",
            _ => "…",
        };

        private void ResolveNetRoot(string dataDir, out string repoRoot)
        {
            repoRoot = null;
            if (!string.IsNullOrEmpty(_netRoot))
            {
                repoRoot = _netRoot;
                return;
            }
            // 从数据目录开始向上逐层找:同时有 local.env 与本地凭据文件的目录就是仓库根
            string cursor = Path.GetFullPath(dataDir);
            for (int hop = 0; hop < 6 && cursor != null; hop++)
            {
                if (File.Exists(Path.Combine(cursor, "local.env")) &&
                    File.Exists(Path.Combine(cursor, "local.secrets.env")))
                {
                    repoRoot = cursor;
                    return;
                }
                cursor = Path.GetDirectoryName(cursor);
            }
        }

        /// <summary>
        /// 汉字文字系统(M29,证据 E-121):真的在玩(-dnfflow)时才装系统字体与原版文字表,窗口里的占位英文换成中文、物品有名字与说明;
        /// 离屏出图(-dnfshot)与对拍不装,画面保持和 CPU 参照逐像素一致。找不到带汉字的字体时安静地保持英文占位(日志里 DNF_FONT none)。
        /// </summary>
        private void InstallFonts()
        {
            if (_noFont || !_flowMode || !string.IsNullOrEmpty(_shotPath))
            {
                return;
            }
            string requested = !string.IsNullOrEmpty(_fontArg) ? _fontArg : Environment.GetEnvironmentVariable("DNF_FONT");
            _fonts = UnityGlyphFonts.TryCreate(requested, out string note);
            Debug.Log("DNF_FONT " + note);
            if (_fonts == null)
            {
                return;
            }
            _fontStatsLogged = false;
            OverlayArt.SharedFonts = _fonts;
            PvfArchive pvf = _assets.Pvf;
            var library = new StrLibrary(path => pvf.TryGetEntry(path, out PvfEntry entry) ? pvf.Read(entry) : null);
            _itemTexts = new ItemTexts(library);
            WorldTexts.Shared = new WorldTexts(library);     // NPC 头顶的名字与怪物目标血条里的名字(M30)
        }

        /// <summary>
        /// 声音只在实时运行、会话会发声音提示(房间战斗、整座副本)时才开;离屏渲染一帧不开,-dnfnosound 也不开。
        /// 带 -batchmode 的无人值守运行默认静音(整条链路照跑、计数器照记),带 -dnfsound 才出声。数据目录里没有 audio.xml 时安静地没有声音。
        /// </summary>
        private DnfAudio TryCreateAudio(string dir)
        {
            if (_noSound || !string.IsNullOrEmpty(_shotPath) || (!_flowMode && !(_session is ISoundSource)))
            {
                return null;
            }
            try
            {
                DnfAudio audio = DnfAudio.Open(dir, audible: !Application.isBatchMode || _forceSound);
                Debug.Log(audio == null
                    ? "DNF_AUDIO silent: no audio.xml in the data folder"
                    : "DNF_AUDIO ready tags=" + audio.Library.Catalog.Count + " packed=" + audio.Library.PackedCount + " loose=" + audio.Library.LooseCount + " audible=" + audio.Audible);
                return audio;
            }
            catch (Exception e)
            {
                Debug.LogWarning("DNF_AUDIO disabled: " + HostFailureText.Describe(e));
                return null;
            }
        }

        /// <summary>
        /// 要不要带主角:-dnfnohero 不带;离屏渲染一帧时默认不带(与 CPU 合成的参照一致),带 -dnfhero 才画;
        /// 其余情况只在量过出生点与镜头范围的地图上带。副本房间(地图里有 [tile])总是造一场房间游戏,
        /// 不带主角时只是不画主角、不读键盘(镜头停在出生点的位置,或 -dnfhero 指定的镜头 x)。
        /// </summary>
        private IHeroSession TryCreateSession()
        {
            if (!string.IsNullOrEmpty(_dungeonPath))
            {
                return CreateDungeon(_dungeonPath, _seed, _difficulty);
            }
            if (_townArea.HasValue)
            {
                // 城镇图册里的一块区域(E-095):按登录落脚点出生的主角,房间式合成;-dnfhero 可以改主角与镜头的位置
                TownSession area = TownWorld.CreateSession(_assets, TownAtlas.Open(_assets), _townArea.Value, DemoHero.CreateOutfit(_assets));
                if (_heroSpec != null)
                {
                    ApplyHeroSpec(area, _heroSpec);
                }
                _heroInput = !_noHero;
                return area;
            }
            if (DemoRoom.IsRoomMap(_assets, mapPath))
            {
                bool shot = !string.IsNullOrEmpty(_shotPath);
                bool simulate = shot && _playAtSeconds >= 0.0;
                // 实时运行默认带怪物;离屏渲染一帧默认不带(与 CPU 合成的参照一致),要么带 -dnfmonsters,要么用 -dnfplayat 模拟一段战斗
                bool combat = _monsters ?? (!shot || simulate);
                RoomCombatSession fight = combat ? DemoCombat.CreateSession(_assets, mapPath, DemoHero.StarterWeapon, 1, !_noDamage, HeroProgressForRun()) : null;
                RoomSession room = fight != null ? fight.Room : DemoRoom.CreateSession(_assets, mapPath);
                room.HeroVisible = !_noHero && (_heroSpec != null || simulate || !shot);
                if (_heroSpec != null)
                {
                    ApplyHeroSpec(room, _heroSpec);
                }
                _heroInput = !_noHero;
                if (fight != null && simulate)
                {
                    // 与 dnf combat-check 同一份模拟:固定 1/60 秒步长,按时间表替主角按键,一直推进到不早于指定时刻的第一步
                    _script.RunUntil(fight, _playAtSeconds * 1000.0);
                }
                if (fight != null)
                {
                    return fight;
                }
                return room;
            }
            _heroInput = true;
            if (_noHero)
            {
                return null;
            }
            bool known = DemoHero.TryGetSlice(mapPath, out TownSlice slice);
            if (_heroSpec == null && (!known || !string.IsNullOrEmpty(_shotPath)))
            {
                return null;
            }
            if (!known)
            {
                slice = DemoHero.SeriaRoom; // 只借用镜头范围;位置由 -dnfhero 指定
            }
            TownSession session = DemoHero.CreateSession(_assets, mapPath, slice);
            if (_heroSpec != null)
            {
                ApplyHeroSpec(session, _heroSpec);
            }
            return session;
        }

        /// <summary>
        /// 整座副本:自动机(或 -dnfautowalk 的时间表)在离屏渲染前先按固定 1/60 秒步长确定地打到指定时刻,与命令行 dungeon-check 同一局。
        /// 流程模式下(<see cref="GameFlow"/>)自动机由 <see cref="FlowBot"/> 管,这里不留。
        /// </summary>
        private DungeonSession CreateDungeon(string path, int seed, int difficulty)
        {
            bool shot = !string.IsNullOrEmpty(_shotPath);
            DungeonSession dungeon = DungeonSession.Create(_assets, path, seed, _randomLayout, heroVitals: !_noDamage, progress: HeroProgressForRun(),
                coins: CoinsForRun(), monsterDamageScale: _monsterDamageScale, quests: _flowMode ? QuestBookForRun() : null, difficulty: difficulty);
            _heroInput = true;
            if (_useBot && !_flowMode)
            {
                _bot = new DungeonBot(_botExplore) { SmashObjects = _smash };
            }
            if (shot && _playAtSeconds >= 0.0)
            {
                DungeonBot shotBot = _bot ?? (_useBot ? new DungeonBot(_botExplore) { SmashObjects = _smash } : null);
                if (shotBot != null)
                {
                    shotBot.RunUntil(dungeon, _playAtSeconds * 1000.0, _afterClearSeconds * 1000.0);
                }
                else
                {
                    _script.RunUntil(dungeon, _playAtSeconds * 1000.0);
                }
            }
            return dungeon;
        }

        /// <summary>
        /// 主角的等级进度(证据 E-111):整次运行只造一个(流程里几局副本之间等级与经验留着);带 -dnfnoexp 或 -dnfnodamage(主角没有生命值与底栏)时没有,
        /// 与命令行 ExpCheck.ProgressFor 同一套条件,所以离屏渲染的画面与命令行逐字节对得上。-dnflevel 指定起始等级。
        /// </summary>
        private HeroProgress HeroProgressForRun()
        {
            if (_noExp || _noDamage)
            {
                return null;
            }
            if (_progress == null)
            {
                if (_onlineTown != null)
                {
                    return CreateOnlineHeroProgress();
                }
                _progress = HeroProgress.CreateForLocalHero(_assets, _heroLevel);
                CreateAvatars();
                RestoreSave();
            }
            return _progress;
        }

        /// <summary>
        /// 装扮会话(r15-avatarhost):在存档还原之前造好,读档时装扮栏跟着还原。衣柜的底座读不出来(角色脚本不在)时会话照样造,只是 Ready 为 false,背包里没有装扮页;
        /// 造的时候出了别的问题就记一行日志、这次运行没有装扮功能(存档里的装扮行在还原时会被备份成 .dropped,见 <see cref="RestoreSave"/>)。
        /// </summary>
        private void CreateAvatars()
        {
            try
            {
                _avatars = new AvatarSession(_assets, _progress);
                Debug.Log("DNF_AVATAR session ready=" + _avatars.Ready);
            }
            catch (Exception e)
            {
                _avatars = null;
                Debug.Log("DNF_AVATAR problem " + HostFailureText.Describe(e));
            }
        }

        /// <summary>
        /// 任务系统(M31,证据 E-123):整次运行只造一个(存档里进行中的任务与已完成的任务在 <see cref="HeroProgress"/> 上);要有等级进度才有。
        /// 第一次造要解析任务清单与全部任务脚本建索引,有一会儿(流程模式在进城之前就造好),日志里留一行 DNF_QUEST ready(只有个数与毫秒);
        /// 读档之后按数据核对进行中的任务(<see cref="QuestBook.Reconcile"/>:找不到的丢掉、计数对不上的重置)。读不出任务表就记一行问题、这次运行没有任务系统。
        /// </summary>
        private QuestBook QuestBookForRun()
        {
            if (_questBook != null || _questTried)
            {
                return _questBook;
            }
            _questTried = true;
            if (_assets == null || HeroProgressForRun() == null)
            {
                return null;
            }
            try
            {
                float start = Time.realtimeSinceStartup;
                QuestBook book = QuestBook.FromAssets(_assets, _progress, _seed);
                book.Warm();
                int fixedCount = book.Reconcile();
                _questBook = book;
                _questHud = new QuestHud();
                Debug.Log("DNF_QUEST ready listed=" + book.ListedCount + " active=" + _progress.QuestsActive + " cleared=" + _progress.QuestsCleared + " fixed=" + fixedCount
                    + " ms=" + (long)((Time.realtimeSinceStartup - start) * 1000f));
            }
            catch (Exception e)
            {
                Debug.Log("DNF_QUEST problem " + HostFailureText.Describe(e));
                _questBook = null;
                _questHud = null;
            }
            return _questBook;
        }

        /// <summary>任务对话窗口标题里的 NPC 名字:装了字体与文字表之后才有(没有就返回 null,窗口用占位词)。</summary>
        private string NpcDialogName(int npcId)
        {
            WorldTexts texts = WorldTexts.Shared;
            if (texts == null || _assets == null)
            {
                return null;
            }
            if (_npcNames == null)
            {
                _npcNames = NpcNames.Create(_assets, texts);
            }
            return _npcNames.DialogNameOf(npcId);
        }

        /// <summary>
        /// 存档(M26,本项目自己的设计):<c>-dnfsave 路径</c> 指定存档文件,<c>none</c> 不存;没给时有窗口的运行存在 persistentDataPath 的 hero.sav,
        /// 无人值守(-batchmode)的运行与带 -dnflevel 的测试运行不存(免得把真存档弄脏)。在选角界面之前读,选角界面上画存档里的等级。
        /// </summary>
        private void OpenSave()
        {
            if (_shell != null)
            {
                return;
            }
            string path = _savePath;
            if (path == null && !Application.isBatchMode && !_heroLevelGiven)
            {
                path = Path.Combine(Application.persistentDataPath, "hero.sav");
            }
            if (string.IsNullOrEmpty(path) || string.Equals(path, "none", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            _saveStore = new FileHeroSaveStore(path);
            _loadedSave = _saveStore.Load(out string note);
            _savedLevel = _loadedSave != null ? _loadedSave.Level : 1;
            Debug.Log("DNF_SAVE open file=" + Path.GetFileName(path) + " found=" + (_loadedSave != null) + (_loadedSave != null ? " level=" + _loadedSave.Level : string.Empty));
            if (note != null)
            {
                Debug.Log("DNF_SAVE problem " + note);
            }
        }

        /// <summary>等级进度造好之后把存档还原上去,再交给存档员看着;还原时丢了东西(物品编号在当前数据里找不到)就先把原存档备份成 .dropped,免得被少了东西的新存档覆盖。</summary>
        private void RestoreSave()
        {
            if (_saveStore == null || _progress == null)
            {
                return;
            }
            if (_loadedSave != null)
            {
                SaveApplyReport report = _progress.RestoreFromData(_loadedSave, _assets);
                if (_heroLevelGiven)
                {
                    _progress.SetLevel(_heroLevel);
                }
                Debug.Log("DNF_SAVE loaded level=" + _progress.Level + " exp=" + _progress.Exp + " gold=" + _progress.Gold + " bag=" + _progress.BagItems
                    + " equipped=" + _progress.EquippedCount + " stacks=" + report.BagStacks + " moved=" + report.Moved + " dropped=" + report.Dropped);
                int avatarDropped = 0;
                if (_avatars != null)
                {
                    // 装扮栏在背包、等级(含 -dnflevel 的覆盖)都还原好之后再还原:穿不回去的放回背包,找不到的丢掉
                    AvatarRestoreReport avatarReport = _avatars.RestoreFromData(_loadedSave);
                    avatarDropped = avatarReport.Dropped;
                    Debug.Log("DNF_AVATAR loaded worn=" + avatarReport.Worn + " moved=" + avatarReport.Moved + " dropped=" + avatarReport.Dropped);
                }
                else if (_loadedSave.Avatars.Count > 0)
                {
                    avatarDropped = _loadedSave.Avatars.Count;      // 没有装扮会话:存档里的装扮行下一次存档会被抹掉,先备份
                }
                if (report.Dropped > 0 || avatarDropped > 0)
                {
                    BackupSave(".dropped");
                }
            }
            _saver = new HeroSaver(_saveStore, _progress, _loadedSave);
            if (_avatars != null)
            {
                _saver.Capture += _avatars.Capture;                 // 每次存档前把装扮栏写进快照(只有装扮变了也会存)
            }
        }

        private void BackupSave(string suffix)
        {
            try
            {
                string backup = _saveStore.Path + suffix;
                if (File.Exists(_saveStore.Path) && !File.Exists(backup))
                {
                    File.Copy(_saveStore.Path, backup);
                    Debug.Log("DNF_SAVE backup " + Path.GetFileName(backup));
                }
            }
            catch (IOException e)
            {
                Debug.Log("DNF_SAVE problem backup failed: " + HostFailureText.Describe(e));
            }
        }

        /// <summary>
        /// 存一次档(<paramref name="reason"/> 写进日志;auto 是每帧的定时检查,别的是立刻存):内容没变不写,写了留一行 DNF_SAVE saved,写失败留一行 DNF_SAVE problem(同一个原因只写一次)。
        /// </summary>
        private void FlushSave(string reason)
        {
            if (_saver == null)
            {
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            bool wrote = reason == "auto" ? _saver.Tick(now) : _saver.Flush(now);
            if (wrote)
            {
                _saveError = null;
                Debug.Log("DNF_SAVE saved reason=" + reason + " level=" + _progress.Level + " exp=" + _progress.Exp + " gold=" + _progress.Gold + " bag=" + _progress.BagItems
                    + " equipped=" + _progress.EquippedCount + " saves=" + _saver.Saves);
            }
            else if (_saver.LastError != null && _saver.LastError != _saveError)
            {
                _saveError = _saver.LastError;
                Debug.Log("DNF_SAVE problem " + _saver.LastError);
            }
        }

        private void OnApplicationQuit()
        {
            FlushSave("quit");
            LogFontStats();
        }

        /// <summary>汉字字体用了多少:栅格化过的字形数、字号数、花的毫秒(日志里只记个数,不记文字)。每次装字体只记一回。</summary>
        private void LogFontStats()
        {
            if (_fonts == null || _fontStatsLogged)
            {
                return;
            }
            _fontStatsLogged = true;
            Debug.Log("DNF_FONT stats glyphs=" + _fonts.GlyphCount + " sizes=" + _fonts.SizeCount + " rasterMs=" + _fonts.RasterMilliseconds.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// 复活币库存(证据 E-115):整次运行一个(流程里几局副本之间币数留着;每局副本的"已用几次"在副本里重新数)。
        /// 占位:没有背包,起始库存是 <see cref="ReviveCoins.DefaultStock"/> 个,-dnfcoins N 指定(0 就是死了只能等失败回城)。
        /// </summary>
        private ReviveCoins CoinsForRun()
        {
            if (_coins == null)
            {
                _coins = new ReviveCoins(_coinStock);
            }
            return _coins;
        }

        /// <summary>x,y,left|right,rest|move,毫秒[,镜头x]:不带镜头 x 时镜头取"主角居中再夹住"。</summary>
        private static void ApplyHeroSpec(IHeroSession session, string spec)
        {
            string[] p = spec.Split(',');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if ((p.Length != 5 && p.Length != 6)
                || !double.TryParse(p[0], System.Globalization.NumberStyles.Float, inv, out double x)
                || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, inv, out double y)
                || (p[2] != "left" && p[2] != "right") || (p[3] != "rest" && p[3] != "move")
                || !long.TryParse(p[4], out long ms) || ms < 0)
            {
                throw new FormatException("-dnfhero 需要 x,y,left|right,rest|move,毫秒[,镜头x]");
            }
            session.Hero.Place(x, y, p[2] == "left", p[3] == "move" ? HeroMotion.Move : HeroMotion.Rest, ms);
            if (p.Length == 6)
            {
                if (!double.TryParse(p[5], System.Globalization.NumberStyles.Float, inv, out double cam))
                {
                    throw new FormatException("-dnfhero 的镜头 x 不是数字");
                }
                session.Camera.Place(cam);
            }
            else
            {
                session.Camera.Place(x - TownCamera.DefaultCenterX);
            }
        }

        /// <summary>日志里的英雄一段 + 流程模式下的流程一段。</summary>
        private string HeroLog()
        {
            return HeroOnlyLog() + FlowLog();
        }

        private string FlowLog()
        {
            if (_flow == null)
            {
                return string.Empty;
            }
            return " flow=" + _flow.Stage + " serial=" + _flow.StageSerial + " runs=" + _flow.Runs + " settlements=" + _flow.Settlements
                + (_flowBot != null ? " botDone=" + _flowBot.Done + " choicesMade=" + _flowBot.ChoicesMade : string.Empty)
                + " failures=" + _flow.Failures + " giveups=" + _flow.GiveUps;
        }

        private string HeroOnlyLog()
        {
            if (_session == null)
            {
                return " hero=none";
            }
            TownHero h = _session.Hero;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double minX = double.MaxValue;
            foreach (WorldRect r in h.Area)
            {
                minX = Math.Min(minX, r.X);
            }
            return " hero=(" + h.X.ToString("F1", inv) + "," + h.Y.ToString("F1", inv) + ") facing=" + (h.FacingLeft ? "left" : "right")
                + " motion=" + h.Motion + " cameraX=" + _session.Camera.IntX + " leftEdge=" + (h.Area.Count > 0 && h.X <= minX)
                + (IsRoomSession ? " room=true" : "")
                + (FightSession() is RoomCombatSession fight
                    ? " monsters=" + fight.AliveCount + "/" + fight.Monsters.Count + " hits=" + fight.Hits + " kills=" + fight.Kills + " combo=" + fight.Combo
                        + " casts=" + fight.SkillCasts + " stage=" + (h.IsAttacking ? h.AttackStage + 1 : 0)
                        + (fight.Vitals != null ? " heroHits=" + fight.HeroHits + " heroHp=" + fight.Vitals.Hp + "/" + fight.Vitals.HpMax + " heroMp=" + fight.Vitals.Mp + "/" + fight.Vitals.MpMax : string.Empty)
                        + (fight.Progress != null ? " heroLevel=" + fight.Progress.Level + " heroExp=" + fight.Progress.Exp + " levelUps=" + fight.Progress.LevelUps : string.Empty)
                    : string.Empty)
                + (_session is DungeonSession d
                    ? " dungeon=" + _dungeonPath + " cell=(" + d.CellX + "," + d.CellY + ") map=" + d.MapPath + " entered=" + d.RoomsEntered + " cleared=" + d.RoomsCleared
                        + " transitions=" + d.Transitions + " bossCleared=" + d.BossCleared + " exitReached=" + d.ExitReached
                        + " settlement=" + d.SettlementActive + " camp=" + (d.Camp != null ? d.Camp.FireLayers + "/" + d.Camp.NpcCount : "none") + " choice=" + d.Choice
                        + " monsters=" + d.Current.AliveCount + "/" + d.Current.Monsters.Count + " scripted=" + d.Current.ScriptedCount + " aware=" + d.Current.AwareCount
                        + " hits=" + d.Hits + " kills=" + d.Kills + " damage=" + d.TotalDamage
                        + (d.Vitals != null ? " heroHits=" + d.HeroHits + " heroHp=" + d.Vitals.Hp + "/" + d.Vitals.HpMax + " heroMp=" + d.Vitals.Mp + "/" + d.Vitals.MpMax : string.Empty)
                        + (d.Progress != null ? " heroLevel=" + d.Progress.Level + " heroExp=" + d.Progress.Exp + " levelUps=" + d.Progress.LevelUps : string.Empty)
                    : string.Empty);
        }

        /// <summary>副本房间(无论带不带怪物)。</summary>
        private bool IsRoomSession
        {
            get { return _session is RoomSession || _session is RoomCombatSession || _session is DungeonSession || _session is HostedRoomRun; }
        }

        /// <summary>
        /// 当前会话里的房间战斗会话:离线的房间战斗本身,或联网副本房间(<see cref="HostedRoomRun"/>)托管着的那一间(画面、底栏、日志与离线房间同一套);
        /// 其余会话(城镇、离线副本、无怪房间)返回 null。
        /// </summary>
        private RoomCombatSession FightSession()
        {
            return _session as RoomCombatSession ?? (_session as HostedRoomRun)?.Room;
        }

        private void SaveShotAndQuit()
        {
            try
            {
                _flow?.Select?.Advance(_shotTimeMs);      // 副本选择界面有自己的时钟(开场动画、横幅轮换):走到 -dnftime 那一刻再画
                _flow?.CharacterSelect?.Advance(_shotTimeMs);   // 选角界面同理(光束与头像的动画)
                var sprites = _view.ShowAt(_shotTimeMs);
                byte[] rgba = _view.Stage.Capture();
                WritePng(rgba, _shotPath);
                Debug.Log("DNF_TOWN_DEMO shot=" + _shotPath + " t=" + _shotTimeMs + " npcs=" + _view.NpcCount + " layers=" + _view.LayerCount
                    + " sprites=" + sprites.Count + HeroLog());
                Application.Quit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("DNF_TOWN_DEMO shot failed: " + HostFailureText.Describe(e));
                Application.Quit(1);
            }
        }

        private void Fail(Exception e)
        {
            bool online = _shell != null;      // DisposeView 会把外壳清掉:先记下是不是联网(M-06)
            DisposeView();
            Debug.LogError("DNF_TOWN_DEMO failed: " + HostFailureText.Describe(e));
            if (!string.IsNullOrEmpty(_shotPath))
            {
                Application.Quit(1);
                return;
            }
            _state = State.Failed;
            _failedOnline = online;
            _message = HostFailureText.ScreenText(online, e);
        }

        private void DisposeView()
        {
            DisposeOnlineDungeon();    // 先收尾正在跑的联网副本异步任务与订阅
            DisposeOnlineShell();      // -dnfonline 的外壳与它拥有的联网会话(没带时什么也不做)
            if (_audio != null)
            {
                UnityObjects.Destroy(_audio.gameObject);
                _audio = null;
            }
            _view?.Dispose();
            _view = null;
            _session = null;
            _flow = null;
            _flowBot = null;
            _assets?.Dispose();
            _assets = null;
            if (_fonts != null)
            {
                LogFontStats();
                if (ReferenceEquals(OverlayArt.SharedFonts, _fonts))
                {
                    OverlayArt.SharedFonts = null;
                }
                _fonts.Dispose();
                _fonts = null;
            }
            _itemTexts = null;
            WorldTexts.Shared = null;
            _npcNames = null;
            _townHud = null;
            _townHudTried = false;
            _questBook = null;
            _questTried = false;
            _questHud = null;
        }

        private void Update()
        {
            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f), 0.05f);
            if (_state != State.Running || _view == null)
            {
                return;
            }
            if (!PumpOnlineShell())    // -dnfonline:外壳的输入、阶段机与换画面(没带时什么也不做、返回 true);出错或退出了返回 false
            {
                return;
            }
            PumpOnlineQuit();          // 联网退出收尾(先放弃/回城再断开,S-03):暂停中也要推进,所以在暂停闸之前;没在收尾里什么也不做
            if (_onlineDungeon != null && (_onlineTown == null || _flow == null))
            {
                DisposeOnlineDungeon();
            }
            PumpTouch();
            PumpMenu();
            PumpQuests();
            _clockMs = NowMs();
            try
            {
                if (_flow != null)
                {
                    if (!_paused)
                    {
                        double deltaMs = Math.Min(Time.unscaledDeltaTime * 1000.0 * _timeScale, 100.0);
                        _simElapsedMs += deltaMs;
                        StepFlow(deltaMs);
                    }
                }
                else if (_session != null && !_paused)
                {
                    // 一帧最多推进 100 毫秒:窗口被拖动、打开数据等卡顿之后主角不会一步冲出去
                    double deltaMs = Math.Min(Time.unscaledDeltaTime * 1000.0 * _timeScale, 100.0);
                    _simElapsedMs += deltaMs;
                    StepSession(deltaMs);
                    // 声音:取走这一步发出的提示、推进调度器、执行命令(不碰画面与游戏状态)
                    _audio?.Tick(deltaMs, _session as ISoundSource);
                    UpdateSettlement();
                }
                _spriteCount = _view.ShowAt((long)_clockMs).Count;
                _frames++;
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }
            float wallElapsed = Time.realtimeSinceStartup - _runningSince;
            if (_flowBot != null && _flowBot.Done && (_quitAfterSeconds >= 0f || _quitAfterSimSeconds > 0.0) && !_flowDoneNoted)
            {
                // 无人值守的流程走完了:再留一秒让最后的日志与声音计数落定,然后照常收尾退出(-dnfquitafter 只是上限)
                _flowDoneNoted = true;
                float botSettleWall = wallElapsed + 1f;
                _quitAfterSeconds = _quitAfterSeconds >= 0f ? Mathf.Min(_quitAfterSeconds, botSettleWall) : botSettleWall;
            }
            TownDemoQuitDecision quitDecision = TownDemoQuitPolicy.EvaluateQuit(
                _flowBot != null && _flowBot.Done, _flowDoneNoted, _simElapsedMs, _quitAfterSimSeconds, wallElapsed, _quitAfterSeconds);
            if (quitDecision.ShouldQuit)
            {
                NoteNetBot(true);   // 联网房间自动机收尾时还在打(没生效或已写过就什么也不写)
                string baseRanLine = "DNF_TOWN_DEMO ran frames=" + _frames + " seconds=" + wallElapsed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                    + " clockMs=" + (long)_clockMs + " sprites=" + _spriteCount + HeroLog();
                Debug.Log(TownDemoQuitPolicy.AppendQuitLogFields(baseRanLine, _simElapsedMs, quitDecision.Trigger));
                if (_audio != null)
                {
                    Debug.Log("DNF_AUDIO " + _audio.Summary());
                }
                _quitAfterSeconds = -1f;
                _quitAfterSimSeconds = -1.0;
                if (BeginOnlineQuit(OnlineQuitDriver.SourceQuitAfter, 0))
                {
                    return;                              // 到点时还在联网副本、结算、进图握手里(S-03):先放弃/回城再断开,收尾结束后 PumpOnlineQuit 替它退出
                }
                Application.Quit(0);
            }
        }

        /// <summary>
        /// 系统菜单(Esc;<see cref="SystemMenu"/>)的宿主部分:菜单开着时游戏暂停(合上或选定后恢复,选定的项在下一次流程轮询里执行),鼠标悬停选行,
        /// 带 -dnfmenuat 时无人值守地走一遍同样的路(阶段开始后第几秒打开、再过一秒选第几项),日志里留 DNF_MENU 行。
        /// </summary>
        private void PumpMenu()
        {
            if (_flow == null)
            {
                return;
            }
            RunMenuProbe();
            RunBagProbe();
            RunShopProbe();
            RunPotionProbe();
            NoteTownShops();
            bool menuOpen = _flow.Menu.Open;
            bool bagOpen = _flow.Bag.Open;
            bool shopOpen = _flow.Shop.Open;
            bool questOpen = _flow.Quests.Open;
            bool skillOpen = _flow.Skills.Open;
            RunSkillProbe();
            if (menuOpen != _menuWasOpen)
            {
                _menuWasOpen = menuOpen;
                Debug.Log("DNF_MENU " + (menuOpen ? "open stage=" + _flow.Stage : "closed") + " paused=" + _paused);
            }
            string bagEvent = null;                      // 背包开关的日志放在暂停与恢复之后打,paused 才是开关之后的状态
            if (bagOpen != _bagWasOpen)
            {
                _bagWasOpen = bagOpen;
                bagEvent = bagOpen ? "open stage=" + _flow.Stage : "closed";
            }
            string shopEvent = null;                     // 商店窗口同理
            if (shopOpen != _shopWasOpen)
            {
                _shopWasOpen = shopOpen;
                shopEvent = shopOpen ? "open shop=" + _flow.Shop.ShopIndex + " items=" + _flow.Shop.ShopItemCount : "closed";
            }
            string questEvent = null;                    // 任务窗口同理
            if (questOpen != _questWasOpen)
            {
                _questWasOpen = questOpen;
                questEvent = questOpen ? "open mode=" + _flow.Quests.Mode + " rows=" + _flow.Quests.Rows.Count : "closed";
            }
            string skillEvent = null;                    // 技能窗口同理
            if (skillOpen != _skillWasOpen)
            {
                _skillWasOpen = skillOpen;
                skillEvent = skillOpen ? "open page=" + _flow.Skills.Page + " rows=" + _flow.Skills.Rows.Count : "closed";
            }
            bool open = menuOpen || bagOpen || shopOpen || questOpen || skillOpen; // 系统菜单、背包、商店、任务窗口与技能窗口开着都暂停游戏
            if (open != _overlayWasOpen)
            {
                _overlayWasOpen = open;
                if (open)
                {
                    _menuPausedIt = !_paused;        // 已经被空格暂停着就不碰:合上菜单也不替人恢复
                    if (_menuPausedIt)
                    {
                        TogglePause();
                    }
                }
                else if (_menuPausedIt)
                {
                    _menuPausedIt = false;
                    if (_paused)
                    {
                        TogglePause();
                    }
                }
            }
            if (HostInputPolicy.ShouldResumeAfterMenuPick(_shell != null, _paused, open, _flow.Menu.PendingAction))
            {
                // 联网:先手动暂停、再开系统菜单、选了一项——选定的项要流程轮询才执行,而暂停时不轮询,所以选定时同时解除暂停
                TogglePause();
            }
            if (bagEvent != null)
            {
                Debug.Log("DNF_BAG " + bagEvent + " paused=" + _paused
                    + " equipped=" + (_progress == null ? 0 : _progress.EquippedCount) + " bag=" + (_progress == null ? 0 : _progress.BagItems));
            }
            if (shopEvent != null)
            {
                Debug.Log("DNF_SHOP " + shopEvent + " paused=" + _paused + " gold=" + (_progress == null ? 0L : _progress.Gold)
                    + " bag=" + (_progress == null ? 0 : _progress.BagItems));
            }
            if (questEvent != null)
            {
                QuestWindow quests = _flow.Quests;
                Debug.Log("DNF_QUEST window " + questEvent + " paused=" + _paused + " opens=" + quests.Opens + " accepts=" + quests.Accepts + " turnins=" + quests.TurnIns
                    + " abandons=" + quests.Abandons + " active=" + (_progress == null ? 0 : _progress.QuestsActive));
                if (!questOpen)
                {
                    FlushSave("quest");                  // 关窗时存一次:接了、交了、放弃了都不等十秒的定时检查
                }
            }
            if (skillEvent != null && _progress != null)
            {
                SkillWindow skills = _flow.Skills;
                Debug.Log("DNF_SKILL window " + skillEvent + " paused=" + _paused + " opens=" + skills.Opens + " sp=" + _progress.SkillPoints + " ap=" + _progress.AwakeningPoints
                    + " learned=" + _progress.SkillsLearned + " level=" + _progress.Level);
                if (!skillOpen)
                {
                    FlushSave("skill");                  // 关窗时存一次:学了、退了、重置了、摆了快捷栏都不等十秒的定时检查
                }
            }
            if (menuOpen && TryGetCanvasPoint(Input.mousePosition, out int mx, out int my))
            {
                _flow.Menu.SetPointer(mx, my);
            }
        }

        /// <summary>-dnfmenuat 的无人值守探针:副本阶段开始后过了指定秒数就像按 Esc 一样打开菜单,再过一秒按数字键选一项(各只做一次)。</summary>
        private void RunMenuProbe()
        {
            if (_menuProbeAtSeconds < 0.0 || _menuProbeDone || _flow == null)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (_menuProbeOpenedAt < 0f)
            {
                if (_flow.Stage == GameStage.Dungeon && now - _stageRealStart >= _menuProbeAtSeconds && _flow.ToggleMenu())
                {
                    _menuProbeOpenedAt = now;
                    Debug.Log("DNF_MENU probe open items=" + _flow.Menu.Items.Count);
                }
            }
            else if (now - _menuProbeOpenedAt >= 1f)
            {
                _menuProbeDone = true;
                Debug.Log("DNF_MENU probe choose " + _menuProbeChoice);
                _flow.Menu.ChooseNumber(_menuProbeChoice);
            }
        }

        /// <summary>
        /// -dnfbagat 的无人值守探针(背包窗口,证据 E-118):在副本阶段开始后过了指定秒数,先往背包里放一件穿得上的武器(<see cref="HeroLook.GrantWearableWeapon"/>),
        /// 像按 I 键一样打开背包,再过一秒按回车试穿(光标走过装备页每一格),再过一秒关上;日志里留 DNF_BAG probe 行(各只做一次)。
        /// </summary>
        private void RunBagProbe()
        {
            if (_bagProbeAtSeconds < 0.0 || _bagProbeDone || _flow == null)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (_bagProbeOpenedAt < 0f)
            {
                if (_flow.Stage == GameStage.Dungeon && now - _stageRealStart >= _bagProbeAtSeconds && HeroProgressForRun() != null)
                {
                    bool granted = HeroLook.GrantWearableWeapon(_assets, _progress);
                    if (_flow.ToggleBag())
                    {
                        _bagProbeOpenedAt = now;
                        Debug.Log("DNF_BAG probe open granted=" + granted + " items=" + _progress.BagItems + " slots=" + _progress.BagSlots);
                    }
                }
            }
            else if (!_bagProbeEquipped && now - _bagProbeOpenedAt >= 1f)
            {
                _bagProbeEquipped = true;
                bool ok = _flow.Bag.TryEquipAny(_progress, out int tried);
                Debug.Log("DNF_BAG probe equip ok=" + ok + " tried=" + tried + " equipped=" + _progress.EquippedCount + " weapon=" + (_progress.WeaponPath != null)
                    + " msg=\"" + _flow.Bag.Message + "\"" + " changes=" + _flow.Bag.Changes);
            }
            else if (_bagProbeEquipped && _bagProbeClosedAt < 0f && now - _bagProbeOpenedAt >= 2f)
            {
                _bagProbeClosedAt = now;
                _flow.ToggleBag();
                Debug.Log("DNF_BAG probe closed equipped=" + _progress.EquippedCount);
            }
            else if (_bagProbeClosedAt >= 0f && now - _bagProbeClosedAt >= 1f)
            {
                // 关上背包、游戏继续跑了一秒:战斗会话应已按装备栏换了主角的武器外观
                _bagProbeDone = true;
                Debug.Log("DNF_BAG probe look matches=" + HeroLook.Matches(_flow.Session?.Hero, _progress) + " weapon=" + (_progress.WeaponPath != null));
            }
        }

        /// <summary>探针给钱包放的一笔钱(够买得起几件常见商品,只在 -dnfshopat 的无人值守运行里用)。</summary>
        private const long ShopProbeGold = 50000;

        /// <summary>
        /// -dnfshopat 的无人值守探针(NPC 商店,证据 E-119):城镇阶段开始后过了指定秒数,先给钱包放一笔钱,像走到商店 NPC 旁按空格一样打开第一家有商品的店
        /// (<see cref="ShopWindow.FirstStockedShop"/>),再过一秒无人值守地买一件、再卖回去(<see cref="ShopWindow.TryTradeAny"/>),再过一秒按 Esc 的路关上,
        /// 再过一秒收尾;日志里留 DNF_SHOP probe 行(各只做一次)。
        /// </summary>
        private void RunShopProbe()
        {
            if (_shopProbeAtSeconds < 0.0 || _shopProbeDone || _flow == null)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (_shopProbeOpenedAt < 0f)
            {
                if (_flow.Stage == GameStage.Town && now - _stageRealStart >= _shopProbeAtSeconds && HeroProgressForRun() != null)
                {
                    _progress.AddGold(ShopProbeGold);
                    int index = _flow.Shop.FirstStockedShop();
                    if (index >= 0 && _flow.OpenShop(index))
                    {
                        _shopProbeOpenedAt = now;
                        Debug.Log("DNF_SHOP probe open shop=" + index + " items=" + _flow.Shop.ShopItemCount + " tabs=" + _flow.Shop.TabCount + " gold=" + _progress.Gold);
                    }
                    else
                    {
                        _shopProbeDone = true;
                        Debug.Log("DNF_SHOP probe failed shop=" + index);
                    }
                }
            }
            else if (!_shopProbeTraded && now - _shopProbeOpenedAt >= 1f)
            {
                _shopProbeTraded = true;
                long before = _progress.Gold;
                (bool bought, bool sold) = _flow.Shop.TryTradeAny(_progress, out int tried);
                ShopWindow shop = _flow.Shop;
                Debug.Log("DNF_SHOP probe trade bought=" + bought + " sold=" + sold + " tried=" + tried + " purchases=" + shop.Purchases + " sales=" + shop.Sales
                    + " spent=" + shop.Spent + " earned=" + shop.Earned + " net=" + (_progress.Gold - before) + " bag=" + _progress.BagItems + " msg=\"" + shop.Message + "\"");
                _shopTradesLogged = shop.Purchases + shop.Sales;
            }
            else if (_shopProbeTraded && _shopProbeClosedAt < 0f && now - _shopProbeOpenedAt >= 2f)
            {
                _shopProbeClosedAt = now;
                _flow.ToggleMenu();                  // Esc 的路:开着商店时先关商店
                Debug.Log("DNF_SHOP probe closed open=" + _flow.Shop.Open);
            }
            else if (_shopProbeClosedAt >= 0f && now - _shopProbeClosedAt >= 1f)
            {
                _shopProbeDone = true;
                Debug.Log("DNF_SHOP probe done gold=" + _progress.Gold + " bag=" + _progress.BagItems);
            }
        }

        /// <summary>
        /// -dnfpotionat 的无人值守探针(消耗品,证据 E-120):副本阶段开始后过了指定秒数,先往背包放一种回血药与一种回蓝药、把主角的生命魔法压低
        /// (<see cref="ItemProbe.GrantPotions"/>、<see cref="ItemUse.Hurt"/>),过一秒像按键 1、1、2 那样连着用(同一种药连用两次,有冷却的第二次应被拒绝),
        /// 等回复发完(最多等一分钟),再过一秒再用一次;每一步日志里留 DNF_POTION probe 行,只有数与结果名,没有物品名与编号(各只做一次)。
        /// </summary>
        private void RunPotionProbe()
        {
            if (_potionProbeAtSeconds < 0.0 || _potionProbeDone || _flow == null)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            IHeroSession session = _flow.Session;
            switch (_potionProbeStep)
            {
                case 0:
                    if (_flow.Stage == GameStage.Dungeon && now - _stageRealStart >= _potionProbeAtSeconds && HeroProgressForRun() != null)
                    {
                        int kinds = ItemProbe.GrantPotions(_assets, _progress);
                        bool hurt = ItemUse.Hurt(session, 40, 30);
                        _potionProbeStep = 1;
                        _potionProbeStepAt = now;
                        Debug.Log("DNF_POTION probe grant kinds=" + kinds + " hurt=" + hurt + " " + ItemUse.Status(session));
                    }
                    break;
                case 1:
                    if (now - _potionProbeStepAt >= 1f)
                    {
                        string first = _flow.UseQuickSlot(0);
                        string again = _flow.UseQuickSlot(0);
                        string second = _flow.UseQuickSlot(1);
                        _potionProbeStep = 2;
                        _potionProbeStepAt = now;
                        Debug.Log("DNF_POTION probe use first=" + first + " again=" + again + " second=" + second + " " + ItemUse.Status(session));
                    }
                    break;
                case 2:
                    if (now - _potionProbeStepAt >= 1f && (!ItemUse.Recovering(session) || now - _potionProbeStepAt >= 60f))
                    {
                        _potionProbeStep = 3;
                        Debug.Log("DNF_POTION probe settled recovering=" + ItemUse.Recovering(session) + " waited=" + (now - _potionProbeStepAt).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                            + " " + ItemUse.Status(session));
                        _potionProbeStepAt = now;
                    }
                    break;
                case 3:
                    if (now - _potionProbeStepAt >= 1f)
                    {
                        string last = _flow.UseQuickSlot(0);
                        _potionProbeDone = true;
                        Debug.Log("DNF_POTION probe done last=" + last + " " + ItemUse.Status(session));
                    }
                    break;
            }
        }

        /// <summary>
        /// 任务系统每帧的宿主部分(M31,证据 E-123):背包变了就重新判断收集类任务凑齐没有(<see cref="QuestBook.Update"/>)、推进提示条与追踪(按墙钟,窗口暂停游戏时也照走)、
        /// 进城时记一行任务标记日志,击杀、任务物品、提示条与接交放弃的次数变了就记一行 DNF_QUEST 日志(只有个数,没有任务名与编号);带 -dnfquestat 时无人值守地走一遍任务窗口。
        /// </summary>
        private void PumpQuests()
        {
            if (_flow == null || _questBook == null || _questHud == null)
            {
                return;
            }
            RunQuestProbe();
            _questBook.Update();
            _questHud.Advance(Math.Min(Time.unscaledDeltaTime * 1000.0, 100.0), _questBook);
            NoteTownQuests();
            int events = _questBook.KillsCounted + _questBook.QuestItemsFound;
            if (events != _questEventsLogged)
            {
                _questEventsLogged = events;
                Debug.Log("DNF_QUEST event kills=" + _questBook.KillsCounted + " items=" + _questBook.QuestItemsFound + " active=" + _progress.QuestsActive
                    + " cleared=" + _progress.QuestsCleared);
            }
            if (_questHud.ToastsShown != _questToastsLogged)
            {
                _questToastsLogged = _questHud.ToastsShown;
                Debug.Log("DNF_QUEST toast shown=" + _questHud.ToastsShown + " tracked=" + _questHud.Tracked.Count);
            }
            int actions = _questBook.Accepted + _questBook.Completed + _questBook.Abandoned;
            if (actions != _questActionsLogged)
            {
                _questActionsLogged = actions;
                Debug.Log("DNF_QUEST action accepted=" + _questBook.Accepted + " completed=" + _questBook.Completed + " abandoned=" + _questBook.Abandoned
                    + " active=" + _progress.QuestsActive + " cleared=" + _progress.QuestsCleared + " level=" + _progress.Level + " gold=" + _progress.Gold + " bag=" + _progress.BagItems);
            }
        }

        /// <summary>进了一个新的城镇阶段就记一行日志:这座城镇摆着的 NPC 里头顶带任务标记的有几个、各是哪一类(只有个数)。</summary>
        private void NoteTownQuests()
        {
            if (_flow.Stage != GameStage.Town || _flow.StageSerial == _questSeenSerial)
            {
                return;
            }
            _questSeenSerial = _flow.StageSerial;
            int marked = _flow.CountQuestMarks(out int available, out int ready, out int inProgress);
            Debug.Log("DNF_QUEST town serial=" + _flow.StageSerial + " marks=" + marked + " available=" + available + " ready=" + ready + " progress=" + inProgress);
        }

        /// <summary>
        /// -dnfquestat 的无人值守探针(任务系统,证据 E-123):城镇阶段开始后过了指定秒数,找第一个头顶有感叹号的 NPC、像走到它身旁按空格一样打开任务对话(不看距离),
        /// 过一秒按回车接第一个可接的任务,再过一秒按 Esc 的路关上,再过一秒按 L 打开任务日志,再过一秒连按两次删除键放弃选中的任务(第一下预备、第二下执行)、
        /// 再按 L 关上,再过一秒收尾;日志里留 DNF_QUEST probe 行,只有个数与结果名,没有任务名与编号(各只做一次)。
        /// </summary>
        private void RunQuestProbe()
        {
            if (_questProbeAtSeconds < 0.0 || _questProbeDone)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            QuestWindow window = _flow.Quests;
            switch (_questProbeStep)
            {
                case 0:
                    if (_flow.Stage == GameStage.Town && now - _stageRealStart >= _questProbeAtSeconds)
                    {
                        _questProbeNpc = _flow.FirstNpcWithMark(QuestMark.Available);
                        if (_questProbeNpc >= 0 && _flow.OpenQuestNpc(_questProbeNpc))
                        {
                            _questProbeStep = 1;
                            _questProbeStepAt = now;
                            Debug.Log("DNF_QUEST probe open rows=" + window.Rows.Count + " selected=" + window.SelectedRow?.State + " buttons=" + window.Buttons.Count
                                + " shop=" + (window.ShopIndex >= 0) + " title=" + (window.NpcName != null));
                        }
                        else
                        {
                            _questProbeDone = true;
                            Debug.Log("DNF_QUEST probe failed npc=" + (_questProbeNpc >= 0));
                        }
                    }
                    break;
                case 1:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        bool acted = window.Activate();
                        _questProbeStep = 2;
                        _questProbeStepAt = now;
                        Debug.Log("DNF_QUEST probe accept acted=" + acted + " result=" + window.LastResult + " accepted=" + _questBook.Accepted + " active=" + _progress.QuestsActive
                            + " rows=" + window.Rows.Count + " msg=\"" + window.Message + "\"");
                    }
                    break;
                case 2:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        _flow.ToggleMenu();                  // Esc 的路:开着任务窗口时先关任务窗口
                        _questProbeStep = 3;
                        _questProbeStepAt = now;
                        Debug.Log("DNF_QUEST probe closed open=" + window.Open + " menu=" + _flow.Menu.Open);
                    }
                    break;
                case 3:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        bool opened = _flow.ToggleQuests();  // L 键
                        _questProbeStep = 4;
                        _questProbeStepAt = now;
                        Debug.Log("DNF_QUEST probe journal opened=" + opened + " mode=" + window.Mode + " rows=" + window.Rows.Count + " selected=" + window.SelectedRow?.State);
                    }
                    break;
                case 4:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        bool first = window.Abandon();       // 第一下只是确认,返回 False
                        bool second = window.Abandon();      // 第二下真的放弃,返回 True
                        _questProbeStep = 5;
                        _questProbeStepAt = now;
                        Debug.Log("DNF_QUEST probe abandon first=" + first + " second=" + second + " result=" + window.LastResult + " abandoned=" + _questBook.Abandoned
                            + " active=" + _progress.QuestsActive + " rows=" + window.Rows.Count);
                    }
                    break;
                case 5:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        _flow.ToggleQuests();
                        _questProbeStep = 6;
                        _questProbeStepAt = now;
                        Debug.Log("DNF_QUEST probe closed open=" + window.Open);
                    }
                    break;
                default:
                    if (now - _questProbeStepAt >= 1f)
                    {
                        _questProbeDone = true;
                        Debug.Log("DNF_QUEST probe done accepted=" + _questBook.Accepted + " abandoned=" + _questBook.Abandoned + " active=" + _progress.QuestsActive
                            + " toasts=" + _questHud.ToastsShown);
                    }
                    break;
            }
        }

        /// <summary>进了一个新的城镇阶段就记一行日志:这座城镇摆着几个 NPC、其中几个开商店(同时把每个 NPC 的商店编号读进缓存,走近时不再卡一下)。</summary>
        private void NoteTownShops()
        {
            if (_flow == null || _flow.Stage != GameStage.Town || _flow.StageSerial == _shopSeenSerial)
            {
                return;
            }
            _shopSeenSerial = _flow.StageSerial;
            int shopNpcs = _flow.CountShopNpcs(out int npcs);
            Debug.Log("DNF_SHOP town serial=" + _flow.StageSerial + " npcs=" + npcs + " shopnpcs=" + shopNpcs);
        }

        /// <summary>
        /// 城镇里头顶的名牌(M30,证据 E-122;挂在 <see cref="TownView.SceneOverlay"/> 上):城镇阶段、装了汉字字体与文字表时,画每个 NPC 的名字与主角的 "Lv.等级 名字"。
        /// 其余情况(没字体、不在城镇、没有等级进度)返回 null,画面与没有这一步时完全相同。
        /// </summary>
        private List<SceneSprite> BuildPlates(IReadOnlyList<SceneSprite> scene)
        {
            WorldTexts texts = WorldTexts.Shared;
            var town = _view?.Session as TownSession;
            if (texts == null || town == null || _flow == null || _progress == null || _assets == null || _flow.Stage != GameStage.Town || !_menuArt.HasFonts)
            {
                return null;
            }
            if (_npcNames == null)
            {
                _npcNames = NpcNames.Create(_assets, texts);
            }
            var plates = new List<SceneSprite>(16);
            int order = 0;
            int cameraX = town.Camera.IntX;
            int npcPlates = NamePlates.AddNpcs(plates, ref order, _menuArt, _npcNames, scene, town.Npcs, cameraX);
            bool heroPlate = NamePlates.AddHero(plates, ref order, _menuArt, _progress.Level, _progress.HeroName,
                (int)Math.Floor(town.Hero.X) - cameraX, (int)Math.Floor(town.Hero.Y) + town.GroundY);
            if (_platesSerial != _flow.StageSerial && (npcPlates > 0 || heroPlate))
            {
                _platesSerial = _flow.StageSerial;
                Debug.Log("DNF_PLATE town serial=" + _flow.StageSerial + " npcs=" + npcPlates + " hero=" + (heroPlate ? 1 : 0));
            }
            return plates;
        }

        /// <summary>城镇里挂在 <see cref="TownView.SceneOverlay"/> 上的全部精灵:先是头顶名牌,再是任务标记(标记压在名牌上面);都没有返回 null。</summary>
        private List<SceneSprite> BuildSceneOverlay(IReadOnlyList<SceneSprite> scene)
        {
            List<SceneSprite> plates = BuildPlates(scene);
            List<SceneSprite> marks = BuildNpcMarks(scene);
            if (plates == null)
            {
                return marks;
            }
            if (marks != null && marks.Count > 0)
            {
                plates.AddRange(marks);
            }
            return plates;
        }

        /// <summary>
        /// NPC 头顶的任务标记(M31,证据 E-123;本项目自己的占位设计):黄色感叹号可接、橙色问号可交、灰色问号进行中,上下轻轻浮动;
        /// 感叹号与问号用点阵字库画,没有汉字字体也看得见。只在城镇阶段、接了任务系统时画,其余返回 null。
        /// </summary>
        private List<SceneSprite> BuildNpcMarks(IReadOnlyList<SceneSprite> scene)
        {
            var town = _view?.Session as TownSession;
            if (town == null || _flow == null || _flow.QuestBook == null || _progress == null || _flow.Stage != GameStage.Town)
            {
                return null;
            }
            var marks = new List<SceneSprite>(8);
            int order = 0;
            int added = QuestHudArt.AddNpcMarks(marks, ref order, _menuArt, _flow.QuestMarkOf, scene, town.Npcs, town.Camera.IntX, _clockMs);
            if (added > 0 && _questMarksSerial != _flow.StageSerial)
            {
                _questMarksSerial = _flow.StageSerial;
                Debug.Log("DNF_QUEST marks drawn serial=" + _flow.StageSerial + " count=" + added);
            }
            return marks;
        }

        /// <summary>
        /// 叠在画面上的全部外挂精灵(挂在 <see cref="TownView.Overlay"/> 上):先是城镇底栏(只在城镇阶段、有等级进度时画;副本里的底栏是战斗会话自己画的),
        /// 再是窗口(<see cref="BuildMenuOverlay"/>),窗口压在底栏上面。
        /// </summary>
        private List<SceneSprite> BuildOverlay()
        {
            List<SceneSprite> hud = BuildTownHud();
            List<SceneSprite> quest = BuildQuestHud();
            List<SceneSprite> online = BuildOnlineTownOverlay();
            List<SceneSprite> onlineDungeon = BuildOnlineDungeonOverlay();
            List<SceneSprite> menu = BuildMenuOverlay();
            menu = WithOnlineQuitOverlay(menu);      // 联网退出收尾期间叠"正在退出…"(S-03,压在最上面);没在收尾里原样
            if (hud == null)
            {
                hud = quest;
            }
            else if (quest != null)
            {
                hud.AddRange(quest);
            }
            if (online != null && online.Count > 0)
            {
                if (hud == null)
                {
                    hud = online;
                }
                else
                {
                    hud.AddRange(online);
                }
            }
            if (onlineDungeon != null && onlineDungeon.Count > 0)
            {
                if (hud == null)
                {
                    hud = onlineDungeon;
                }
                else
                {
                    hud.AddRange(onlineDungeon);
                }
            }
            List<SceneSprite> pausedLine = BuildPausedOverlay();
            if (pausedLine != null && pausedLine.Count > 0)
            {
                if (hud == null)
                {
                    hud = pausedLine;
                }
                else
                {
                    hud.AddRange(pausedLine);
                }
            }
            if (hud == null)
            {
                return menu;
            }
            if (menu != null && menu.Count > 0)
            {
                hud.AddRange(menu);
            }
            return hud;
        }

        /// <summary>暂停着(没有窗口或系统菜单开着)时居中偏上的一行"已暂停"(没有字体表时是 PAUSED);联网与离线都画。不暂停、窗口开着、没有流程时返回 null。</summary>
        private List<SceneSprite> BuildPausedOverlay()
        {
            if (_flow == null)
            {
                return null;
            }
            bool windowOpen = _flow.Menu.Open || _flow.Bag.Open || _flow.Shop.Open || _flow.Quests.Open || _flow.Skills.Open;
            return PausedOverlay.Visible(_paused, windowOpen) ? PausedOverlay.Build(_menuArt) : null;
        }

        /// <summary>
        /// 任务提示条(上方居中)与追踪(右上角)(M31):城镇与副本阶段、任务系统在时画;窗口开着时只留提示条(追踪让位)。没有内容或不在这两个阶段返回 null。
        /// </summary>
        private List<SceneSprite> BuildQuestHud()
        {
            if (_questHud == null || _flow == null || _progress == null || (_flow.Stage != GameStage.Town && _flow.Stage != GameStage.Dungeon))
            {
                return null;
            }
            bool windows = _flow.Menu.Open || _flow.Bag.Open || _flow.Shop.Open || _flow.Quests.Open || _flow.Skills.Open;
            List<SceneSprite> sprites = QuestHudArt.Build(_questHud, _menuArt, !windows);
            return sprites.Count == 0 ? null : sprites;
        }

        /// <summary>城镇底栏(M30);不在城镇、没有等级进度、没有底栏的图时返回 null。</summary>
        private List<SceneSprite> BuildTownHud()
        {
            if (_flow == null || _progress == null || _assets == null || _flow.Stage != GameStage.Town)
            {
                return null;
            }
            if (!_townHudTried)
            {
                _townHudTried = true;
                _townHud = TownHud.TryCreate(_assets);
                Debug.Log("DNF_HUD town " + (_townHud == null ? "none" : "ready skills=" + _townHud.Skills.Slots.Count));
            }
            if (_townHud == null)
            {
                return null;
            }
            var sprites = new List<SceneSprite>(80);
            int order = 0;
            if (!_townHud.Build(sprites, ref order, _progress))
            {
                return null;
            }
            if (_townHudSerial != _flow.StageSerial)
            {
                _townHudSerial = _flow.StageSerial;
                Debug.Log("DNF_HUD town drawn serial=" + _flow.StageSerial + " level=" + _progress.Level + " sprites=" + sprites.Count);
            }
            return sprites;
        }

        /// <summary>当前要叠在画面上的窗口(商店、背包、任务窗口或系统菜单,没开返回 null;城镇里走到能说话的 NPC 旁时叠一行提示);由 <see cref="BuildOverlay"/> 叠在底栏上面。</summary>
        private List<SceneSprite> BuildMenuOverlay()
        {
            if (_flow == null)
            {
                return null;
            }
            if (_flow.Shop.Open)
            {
                return _progress == null ? null : ShopWindowArt.Build(_flow.Shop, _progress, _assets, _menuArt, _itemTexts);
            }
            if (_flow.Bag.Open)
            {
                return _progress == null ? null : BagWindowArt.Build(_flow.Bag, _progress, _assets, _menuArt, BagWornStats(), _itemTexts);
            }
            if (_flow.Quests.Open)
            {
                return QuestWindowArt.Build(_flow.Quests, _menuArt);
            }
            if (_flow.Skills.Open)
            {
                return SkillWindowArt.Build(_flow.Skills, _assets, _menuArt);
            }
            if (!_flow.Menu.Open)
            {
                if (_progress != null && !_paused && _flow.Stage == GameStage.Town)
                {
                    switch (_flow.FindNearbyTalk(out _))
                    {
                        case GameFlow.TalkKind.Quest:
                            return QuestWindowArt.BuildNearHint(_menuArt);   // "空格 对话"
                        case GameFlow.TalkKind.Shop:
                            return ShopWindowArt.BuildNearHint(_menuArt);    // "空格 商店"
                    }
                }
                return null;
            }
            return SystemMenuArt.Build(_flow.Menu, _menuArt);
        }

        /// <summary>背包窗口上显示的"穿着装备的攻击加成":按当前主角与装备栏算(装备栏变了或换了主角才重算,不是每帧读脚本)。</summary>
        private EquipmentStats BagWornStats()
        {
            TownHero hero = _flow.Session?.Hero;
            if (_bagWornVersion != _progress.EquipVersion || !ReferenceEquals(_bagWornHero, hero))
            {
                _bagWornVersion = _progress.EquipVersion;
                _bagWornHero = hero;
                // 装扮进了主角的外观,面板读外观里每一件的脚本;装扮的属性加成这个版本不做,所以装扮件按 0 算(AvatarSession.WornStats)
                _bagWorn = _avatars != null ? _avatars.WornStats(hero) : HeroPanel.WornEquipment(_assets, hero, _progress);
            }
            return _bagWorn;
        }

        /// <summary>
        /// 背包里穿脱了装备或装扮:城镇里的主角立刻换上装备栏里的武器与装扮栏里的时装(外观是会话外的共用状态,城镇会话没有自己的同步);
        /// 副本里的战斗会话下一步更新时自己同步(换外观、换武器常量、重算攻击面板),所以这里只管城镇。
        /// 装扮会话可用时由它同步(<see cref="AvatarSession.Sync"/>:武器经衣柜换底座,装扮保留),否则退回只换武器的老路(<see cref="HeroLook.Apply"/>)。
        /// </summary>
        private void SyncHeroLook()
        {
            if (_flow == null || _progress == null || _flow.Stage != GameStage.Town)
            {
                return;
            }
            TownHero hero = _flow.Session?.Hero;
            if (_avatars != null && _avatars.Ready && !_legacyTown)
            {
                _avatars.Sync(hero);
                return;
            }
            HeroLook.Apply(_assets, hero, _progress);
        }

        /// <summary>
        /// 把当前的会话推进 <paramref name="deltaMs"/> 毫秒:自动机在打副本就让它按固定心跳决策并推进,否则读键盘(或 -dnfautowalk 的时间表)替主角操作。
        /// </summary>
        private void StepSession(double deltaMs)
        {
            if (_bot != null && _session is DungeonSession botDungeon)
            {
                // 自动机按固定的 1/60 秒"心跳"决策并推进(与命令行 dungeon-check --bot 同一局):帧率抖动、卡顿只会让一帧里多补或少补几个心跳,
                // 不会改变它的路线。它的走位、出手间隔都是按心跳数写的,按可变的帧长喂给它会在怪物旁来回晃(证据 E-072 的实时运行里出现过)。
                if (botDungeon.Finished)
                {
                    // 副本走完(首领清空):主角站着不动,只让时间走,结算画面随之出现;自动机不再决策
                    botDungeon.Update(deltaMs, 0, 0);
                }
                else
                {
                    _bot.Advance(botDungeon, deltaMs);
                }
            }
            else
            {
                RecordOnlineSafePosition();
                int dirX = 0, dirY = 0;
                bool attack = false, jump = false;
                SkillKeys skills = SkillKeys.None;
                bool settlementActive = IsOnlineSettlementActive;
                if (_heroInput && !IsOnlineAreaChangePending() && !settlementActive)
                {
                    attack = ReadHeroInput(out dirX, out dirY, out jump, out skills);
                }
                else
                {
                    _heldSkills = SkillKeys.None;
                }
                bool rawCommandsEnabled = _heroInput && (_script.IsEmpty || _script.UsesCommands);
                OnlineSettlementInputDecision decision = _settleInputGate.Evaluate(
                    settlementActive,
                    dirX,
                    dirY,
                    attack,
                    jump,
                    skills,
                    _heldSkills,
                    rawCommandsEnabled);
                if (decision.ReleaseTouch)
                {
                    _touch?.Release();
                }
                if (_session is ISkillHoldSession holdSession)
                {
                    holdSession.SkillsHeld = decision.SkillsHeld;   // 蓄力类技能每步查键是否还按着(E-138)
                }
                if (_session is ICommandSession commandSession)
                {
                    // 出招指令(M47,E-140):人用键盘(或触屏)操作时开;时间表里写了 z 或 buff 的那一局也开;自动机走另一条路,不开
                    commandSession.CommandsEnabled = decision.CommandsEnabled;
                }
                if (_session is ISkillSession skillSession)
                {
                    skillSession.Update(deltaMs, decision.DirX, decision.DirY, decision.Attack, decision.Jump, decision.Skills);
                }
                else if (_session is IActionSession action)
                {
                    action.Update(deltaMs, decision.DirX, decision.DirY, decision.Attack, decision.Jump);
                }
                else
                {
                    _session.Update(deltaMs, decision.DirX, decision.DirY);
                }
            }
            if (_session is HostedRoomRun hostedRun)
            {
                NoteNetRoom(hostedRun);   // 联网房间这一局选定回城的那一刻写一行日志(其余会话恒不进这里)
            }
        }

        /// <summary>
        /// 流程模式(<see cref="GameFlow"/>)下推进一帧:流程自动机在就让它推进当前阶段并做决定,否则按人的操作推进当前阶段的会话;
        /// 然后应用阶段切换(换视图、停声音、写日志),最后给声音调度器与结算菜单的悬停更新。
        /// </summary>
        private void StepFlow(double deltaMs)
        {
            if (_flowBot != null)
            {
                // 联网房间自动机(-dnfnetbot):推进时流程的 Poll 可能已经把阶段切回城镇,所以先抓住这一局,推进完再写回城与自动机停手的日志;没生效时 botRun 恒为 null,与以前一样
                HostedRoomRun botRun = _netBotOn ? _flow.Run as HostedRoomRun : null;
                _flowBot.Advance(_flow, deltaMs);
                if (botRun != null)
                {
                    NoteNetRoom(botRun);
                    NoteNetBot(false);
                }
            }
            else
            {
                if (_session != null && !IsOnlineAutoDrivingRoom)
                {
                    StepSession(deltaMs);
                }
                _flow.Select?.Advance(deltaMs);      // 副本选择界面自己的时钟(开场动画与横幅轮换)
                _flow.CharacterSelect?.Advance(deltaMs);   // 选角界面自己的时钟(光束与头像的动画)
                _flow.Splash?.Advance(deltaMs);      // 加载画面:停够时间之后流程切到目标阶段
                PollOnlineTown();
                PollOnlineDungeon();
                PollOnlineSettlement(deltaMs);
                if (StepOnlineAutoInGame(deltaMs))
                {
                    return;
                }
                _flow.Poll();
            }
            if (_flow.StageSerial != _shownSerial)
            {
                SwitchView();
            }
            NoteRevive();
            NoteGold();
            NoteClear();
            PumpGunShotLog();                        // G-2b:联网枪手系的开枪日志(只在 -dnfjobcombat 生效的联网副本里取,别处直接返回)
            if (_progress != null && _flow.Stage != GameStage.Dungeon)
            {
                _progress.AdvanceCooldowns(deltaMs);     // 副本外(城镇、结算)药水冷却也照墙钟走,城镇底栏上的遮罩才会退;副本里由房间会话推进,不重复算
            }
            FlushSave("auto");                       // 隔十秒查一次有没有变(捡了东西、升了级),变了才写
            if (_flow.CharacterSelect != null && _flow.CharacterSelect.Outcome == CharacterSelectOutcome.Quit)
            {
                Debug.Log("DNF_FLOW quit from character select");
                Quit();                              // 选角界面上的"结束游戏"(或 Esc):流程不动,宿主退出
                return;
            }
            if (_flow.QuitRequested && DeferMenuQuit())
            {
                return;                              // 联网副本、结算、进图握手里选了"退出游戏"(S-03):先放弃/回城再断开,收尾结束后 PumpOnlineQuit 替它退出
            }
            if (_flow.QuitRequested)
            {
                Debug.Log("DNF_FLOW quit from system menu");
                PrepareOnlineDungeonForQuit();
                QuitOnlineAware();                   // 系统菜单里选了"退出游戏"
                return;
            }
            _audio?.Tick(deltaMs, _flow);          // 流程自己是声音源:选角与城镇区域的音乐、结算曲子,加上当前副本会话的提示(E-097)
            UpdateSettlement();
        }

        /// <summary>
        /// 流程换了阶段:用新阶段的内容造视图、销毁旧视图,停掉旧阶段的声音(新副本的第一个房间提示会重新起音乐)。
        /// </summary>
        private void SwitchView()
        {
            TownView previous = _view;
            _session = _flow.Session;
            if (!_noteSaveLook && _loadedSave != null && _progress != null && _flow.Stage == GameStage.Town)
            {
                // 读了存档之后第一次进城镇:主角的外观应已是存档里穿着的武器(日志留一行,无人值守的检查看它)
                _noteSaveLook = true;
                Debug.Log("DNF_SAVE look matches=" + HeroLook.Matches(_flow.Session?.Hero, _progress) + " weapon=" + (_progress.WeaponPath != null));
            }
            _view = new TownView(_assets, _flow.Scene, StageBackground);
            _view.SceneOverlay = BuildSceneOverlay;  // 城镇里头顶的名牌(M30:有字体与文字表时才画)与任务标记(M31),压在场景之上、底栏之下
            _view.Overlay = BuildOverlay;            // 城镇底栏(城镇阶段)与窗口(商店、背包、系统菜单)叠在每个阶段的画面之上(没有就不叠)
            _stageRealStart = Time.realtimeSinceStartup;
            previous?.Dispose();
            _shownSerial = _flow.StageSerial;
            FlushSave("stage");                      // 每次阶段切换(副本打完回城、结算、换区域)都存一次
            _loggedChoice = SettlementChoice.None;
            _noteDeaths = 0;
            _noteRevives = 0;
            _noteGoldPicked = -1;
            _noteItemsPicked = -1;
            _noteObjects = -1;
            _noteLabelsDrawn = false;
            _noteLabelsSelected = false;
            _noteClear = false;
            if (!_flow.LastSwitchStaysInTown)
            {
                _audio?.StopAll();                   // 城镇换区域时不停:相同的音乐标签接着放,只换环境声(E-097)
            }
            LogNewFlowEvents();
        }

        private void LogNewFlowEvents()
        {
            while (_loggedEvents < _flow.History.Count)
            {
                FlowEvent e = _flow.History[_loggedEvents++];
                Debug.Log("DNF_FLOW serial=" + e.Serial + " from=" + e.From + " to=" + e.To + " reason=\"" + e.Reason + "\" runs=" + _flow.Runs
                    + " settlements=" + _flow.Settlements + (e.To == GameStage.Dungeon ? " dungeon=" + _flow.DungeonPath : string.Empty)
                    + " failures=" + _flow.Failures + " giveups=" + _flow.GiveUps);
            }
        }

        /// <summary>副本里主角死亡或复活的次数变了就写一行 DNF_REVIVE(死了几次、复活了几次、复活币还剩几枚),无人值守的检查靠它确认复活真的发生。</summary>
        private void NoteRevive()
        {
            if (!(_flow.Run is DungeonSession dungeon) || dungeon.Revive == null)
            {
                return;
            }
            HeroRevive revive = dungeon.Revive;
            if (revive.Deaths != _noteDeaths || revive.Revives != _noteRevives)
            {
                _noteDeaths = revive.Deaths;
                _noteRevives = revive.Revives;
                Debug.Log("DNF_REVIVE deaths=" + revive.Deaths + " revives=" + revive.Revives + " coins=" + (revive.Coins == null ? 0 : revive.Coins.Count));
            }
        }

        /// <summary>
        /// 副本首领清空、结算出评分与通关经验(M32,证据 E-124)的那一刻写一行 DNF_CLEAR(评分字母与帧、评分点、用时分、基础分估计、击杀、最高连击、受击、用时、
        /// 经验有没有发出去、通关经验总数与评分加成、升了几级;只有数字与字母),无人值守的检查靠它确认通关结算真的发生(每局只写一次)。
        /// </summary>
        private void NoteClear()
        {
            if (_noteClear || _flow.Stage != GameStage.Dungeon || !(_flow.Run is DungeonSession dungeon) || dungeon.Result == null)
            {
                return;
            }
            _noteClear = true;
            DungeonResult r = dungeon.Result;
            Debug.Log("DNF_CLEAR difficulty=" + r.Difficulty + " opened=" + r.OpenedDifficulty + " rank=" + r.Letter + " frame=" + r.Frame + " ranked=" + r.HasRank + " point=" + r.RankPoint + " timebonus=" + r.TimeBonus
                + " base=" + r.BaseScore + " kills=" + r.Stats.Kills + " maxcombo=" + r.Stats.MaxCombo + " hits=" + r.Stats.HitsTaken + " clearMs=" + r.Stats.ClearMs
                + " granted=" + r.Granted + " exp=" + r.ExpTotal + " bonus=" + r.ExpRankBonus + " levels=" + r.LevelsGained);
        }

        /// <summary>
        /// 副本里捡到金币的堆数变了就写一行 DNF_GOLD(掉了几堆、捡了几堆、这一局捡到的总额与身上的金币),无人值守的检查靠它确认掉落与拾取真的发生
        /// (一局都没掉也没关系,没有变化就不写)。
        /// </summary>
        private void NoteGold()
        {
            if (!(_flow.Run is DungeonSession dungeon))
            {
                return;
            }
            int picked = dungeon.GoldPicked;
            if (_noteGoldPicked < 0)
            {
                _noteGoldPicked = 0;                 // 这一局的起点
            }
            if (picked != _noteGoldPicked)
            {
                _noteGoldPicked = picked;
                Debug.Log("DNF_GOLD dropped=" + dungeon.GoldDropped + " picked=" + picked + " earned=" + dungeon.GoldEarned
                    + " purse=" + (_progress == null ? 0L : _progress.Gold));
            }
            // 地上名牌(M30,E-122):这一局第一次画出名牌、第一次画出"选中"的名牌各写一行 DNF_LABEL
            if (!_noteLabelsDrawn && dungeon.DropLabelsDrawn > 0)
            {
                _noteLabelsDrawn = true;
                Debug.Log("DNF_LABEL drawn=" + dungeon.DropLabelsDrawn + " selected=" + dungeon.SelectedLabelFrames);
            }
            if (!_noteLabelsSelected && dungeon.SelectedLabelFrames > 0)
            {
                _noteLabelsSelected = true;
                Debug.Log("DNF_LABEL drawn=" + dungeon.DropLabelsDrawn + " selected=" + dungeon.SelectedLabelFrames);
            }
            // 物品(E-117):捡起的件数变了写一行 DNF_ITEM(掉了几件、捡了几件、背包放不下留在地上的件数、背包里一共几件占几格)
            int items = dungeon.ItemsPicked;
            if (_noteItemsPicked < 0)
            {
                _noteItemsPicked = 0;
            }
            if (items != _noteItemsPicked)
            {
                _noteItemsPicked = items;
                Debug.Log("DNF_ITEM dropped=" + dungeon.ItemsDropped + " picked=" + items + " full=" + dungeon.ItemsBagFull
                    + " bag=" + (_progress == null ? 0 : _progress.BagItems) + " slots=" + (_progress == null ? 0 : _progress.BagSlots));
            }
            // 可破坏物件(M34,E-126):打翻数、放出的 [item] 动作数变了(或第一次挥中)写一行 DNF_OBJECT;只有个数,没有物件与物品的编号、路径
            int objects = dungeon.ObjectsDestroyed + dungeon.ObjectItemActions + (dungeon.ObjectsHit > 0 ? 1 : 0);
            if (_noteObjects < 0)
            {
                _noteObjects = 0;
            }
            if (objects != _noteObjects)
            {
                _noteObjects = objects;
                Debug.Log("DNF_OBJECT breakables=" + dungeon.ObjectsBreakable + " hit=" + dungeon.ObjectsHit + " destroyed=" + dungeon.ObjectsDestroyed
                    + " itemactions=" + dungeon.ObjectItemActions + " items=" + dungeon.ObjectItemsDropped);
            }
        }

        /// <summary>流程模式的初始化:造 <see cref="GameFlow"/>(城镇、副本两种会话的工厂接上这个演示的数据与参数)并进入起始阶段;带自动机参数时再造流程自动机。</summary>
        private void StartFlow()
        {
            _settleInputGate.Reset();
            DisposeOnlineDungeon();
            OpenSave();
            // 城镇里就要按存档里穿的武器造主角,装扮会话也要在进城之前包进城镇世界,所以进度(与装扮会话)在流程之前就造好;
            // 没有存档时这里造出来的与之后第一次造出来的是同一个(HeroProgressForRun 只造一次),只是早了一点
            HeroProgressForRun();
            string dungeon = string.IsNullOrEmpty(_dungeonPath) ? DefaultDungeon : _dungeonPath;
            // 副本选择界面:读得到世界地图就画原版的世界地图界面(E-094),读不到(数据不全、-dnfworldmap none)退回占位名单
            WorldMapSet world = string.Equals(_worldMapPath, "none", StringComparison.OrdinalIgnoreCase) ? null : WorldMapCatalog.Load(_assets, _worldMapPath);
            bool realSelect = world != null && world.Entries.Count > 0;
            // 城镇:默认走城镇图册(E-095:登录在网关区域、沿出口换区域、地下城入口区域的出口通世界地图、换区域与进图有加载画面);
            // -dnflegacytown 退回只有赛丽亚房间一张图、阶段瞬间切换的老行为;-dnfnosplash 去掉所有加载画面
            TownAtlas atlas = _onlineAtlas ?? (_legacyTown ? null : TownAtlas.Open(_assets));
            int startTown = _onlineTown != null ? _onlineTown.StartTown : 1;
            ITownWorld townWorld = _legacyTown
                ? new LegacyTownWorld(() => DemoHero.CreateSession(_assets, DefaultMap, DemoHero.SeriaRoom))
                : (ITownWorld)new AtlasTownWorld(_assets, atlas, startTown, withSplashes: !_noSplash, weaponPath: () => _progress?.WeaponPath);
            townWorld = ApplyOnlineJobLook(townWorld);   // 联网非鬼剑士:主角按服务端职业的角色脚本造(T-E);离线与鬼剑士原样返回
            bool avatarsOn = !_legacyTown && _avatars != null && _avatars.Ready;   // 老城镇只有一张图、没有装扮;装扮底座读不出来也没有
            if (avatarsOn)
            {
                townWorld = new AvatarTownWorld(townWorld, _avatars);   // 进城、换区域、副本回城造出来的主角都按装扮栏穿(r15-avatarhost)
            }
            townWorld = WrapOnlineTownWorld(townWorld);
            townWorld = WrapOnlineSettlementTownWorld(townWorld);
            Func<string, SplashScene> dungeonSplash = _legacyTown || _noSplash ? (Func<string, SplashScene>)null : path => SplashCatalog.ForDungeon(_assets, path);
            // 选角界面(E-096):原版图包与鬼剑士头像;名册是本地存档占位(一个 1 级的默认鬼剑士)
            CharacterSelectScene characterScene = CharacterSelectScene.From(_assets);
            _flow = new GameFlow(
                townWorld,
                (path, run) => TakeNetRun() ?? CreateDungeon(path, _seed + run, _difficulty),   // 有造好的联网房间就先交它(只交一次);没有联网房间时 TakeNetRun 恒为 null,与以前一样
                realSelect ? (System.Collections.Generic.IEnumerable<DungeonEntry>)world.Entries : new[] { new DungeonEntry(dungeon, null) },
                realSelect ? world.Scene : null,
                dungeonSplash,
                () => new CharacterSelectScreen(CharacterRoster.Local(_progress != null ? _progress.Level : _savedLevel), characterScene),
                (path, run, difficulty) => TakeNetRun() ?? CreateDungeon(path, _seed + run, difficulty));
            _flow.DifficultyLimit = DifficultyGate.For(() => _progress, _assets);   // 选择界面左右键能选到哪一档:按主角的通关记录(M33,E-125)
            AttachOnlineDungeonFlow(world?.Def?.Path ?? (string.Equals(_worldMapPath, "none", StringComparison.OrdinalIgnoreCase) ? null : _worldMapPath), atlas, townWorld);
            _flow.Bag.UseAssets(_assets);            // 背包里穿武器前先问"画面上穿得出来吗"(HeroLook.CanShow)
            if (avatarsOn)
            {
                _flow.Bag.UseAvatars(_avatars);      // 背包的装扮页(r15-avatarhost):V 键或标题条上的页签切换,穿脱的结果立刻反映在城镇主角身上
            }
            _flow.Shop.UseAssets(_assets);           // NPC 商店(E-119):商店目录、物品目录、收购价倍率表都按需从 PVF 读
            _flow.UseShopNpcs(TownShopNpcs.FromAssets(_assets));
            QuestBook quests = QuestBookForRun();
            if (quests != null)
            {
                _flow.UseQuests(quests);             // 任务系统(M31):空格对话、L 键日志、NPC 头顶标记、副本里的击杀与清图事件
                _flow.UseNpcNames(NpcDialogName);
            }
            HeroProgress skillHero = HeroProgressForRun();
            if (skillHero != null)
            {
                _flow.Skills.Use(skillHero);         // 技能窗口(M35):K 键,城镇里学技能、退技能、重置、摆快捷栏
                if (_learnSkills)
                {
                    int sp = skillHero.SkillPoints;
                    int ap = skillHero.AwakeningPoints;
                    int levels = SkillPlanner.SpendAll(skillHero);
                    Debug.Log("DNF_SKILL planner levels=" + levels + " sp=" + sp + ">" + skillHero.SkillPoints + " ap=" + ap + ">" + skillHero.AwakeningPoints
                        + " learnedCount=" + skillHero.SkillsLearned);
                }
            }
            switch (_flowFrom)
            {
                case "char":
                    _flow.EnterCharacterSelect("start");
                    break;
                case "select":
                    _flow.EnterSelect("start");
                    break;
                case "dungeon":
                    _flow.StartDungeon(dungeon, "start", _difficulty);
                    break;
                case NetRoomFlowFrom:
                    if (PrepareNetRoom(dungeon, out string netDungeonPath))
                    {
                        _flow.StartDungeon(netDungeonPath, "net room", _difficulty);   // 副本工厂这一次交出 PrepareNetRoom 造好的联网房间
                    }
                    else
                    {
                        _flow.EnterTown("start");   // 联网房间造不成:退回城镇,与没带联网进副本时一样(原因在上面 DNF_NET stage=room 那行)
                    }
                    break;
                default:
                    _flow.EnterTown("start");
                    break;
            }
            if (_useBot && _onlineAutoDriver == null)
            {
                _flowBot = new FlowBot(_botExplore, ParseSettlementChoices(_flowChoices)) { RaiseDifficulty = _raiseDifficulty, SmashObjects = _smash, HostedRooms = _netBotOn };
            }
        }

        /// <summary>城镇/区域(例如 1/0)→ 城镇图册里的一个落脚点(登录进入);写错了就报错。</summary>
        private static TownPlace ParseTownArea(string text)
        {
            string[] p = (text ?? string.Empty).Split('/');
            if (p.Length != 2 || !int.TryParse(p[0], out int town) || !int.TryParse(p[1], out int area) || town < 0 || area < 0)
            {
                throw new FormatException("-dnftownarea 需要 城镇/区域(例如 1/0): " + text);
            }
            return new TownPlace(town, area);
        }

        /// <summary>retry、select、town(逗号分隔)→ 结算菜单上的选项;写错了就报错。</summary>
        private static System.Collections.Generic.List<SettlementChoice> ParseSettlementChoices(string text)
        {
            var list = new System.Collections.Generic.List<SettlementChoice>();
            foreach (string item in (text ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (item.Trim().ToLowerInvariant())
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
                        throw new FormatException("-dnfflowchoices 里只能写 retry、select、town: " + item);
                }
            }
            return list;
        }

        /// <summary>流程模式下正处在副本选择界面(没有主角)。</summary>
        private bool InSelect
        {
            get { return _flow != null && _flow.Stage == GameStage.DungeonSelect; }
        }

        /// <summary>流程模式下正处在选角界面(没有主角)。</summary>
        private bool InCharacterSelect
        {
            get { return _flow != null && _flow.Stage == GameStage.CharacterSelect; }
        }

        /// <summary>流程模式下正停在加载画面(没有主角,画面静止,停够时间流程自己往下走)。</summary>
        private bool InLoading
        {
            get { return _flow != null && _flow.Stage == GameStage.Loading; }
        }

        /// <summary>
        /// 空格此刻是出招指令的"增益"键(M48,E-141):在运行、没暂停、人用键盘操作(没有时间表、没有自动机)、当前是带出招指令的战斗会话(副本房间或单房间演示)时成立;
        /// 暂停着、在城镇与选择界面里空格仍是原来的用途(继续、对话、确认)。
        /// </summary>
        private bool SpaceIsBuffKey
        {
            get
            {
                return _state == State.Running && !_paused && _heroInput && _script.IsEmpty && _session is ICommandSession
                    && (_flow == null || _flow.Stage == GameStage.Dungeon);
            }
        }

        /// <summary>
        /// 方向键(或 -dnfautowalk 的时间表)当前的状态:-1/0/1;返回这一帧有没有"刚按下攻击键"(X 键,或时间表里到点的 attack),
        /// <paramref name="jump"/> 是这一帧有没有"刚按下跳跃键"(C 键,或时间表里到点的 jump)。
        /// 按原版的默认键位(clientonly/hotkeysystem.co,证据 E-072):X 普通攻击、C 跳跃、A S D F G H 是六个技能快捷槽(新建的剑士前三个是鬼斩、上挑、后跳,证据 E-076;槽里放什么由技能簿定,M35);
        /// Z 是出招指令里的"技能"键(热键表里"技能"一格的默认键;M47,E-140):和方向键、跳跃键一起按出各技能 [command] 里的键序列就放那个技能,
        /// 躺着时按倒地起身的指令就起身;空格是热键表里的"技能2"(增益键,推断,E-141):战斗里人在操作时它是出招指令里的"增益"键(跳跃力、魔法攻击力一类增益技能),
        /// 不再暂停(暂停改用 P 键或 Esc 系统菜单);城镇、选择界面里空格仍是对话、确认。
        /// </summary>
        private bool ReadHeroInput(out int dirX, out int dirY, out bool jump, out SkillKeys skills)
        {
            jump = false;
            skills = SkillKeys.None;
            _heldSkills = SkillKeys.None;
            if (!_script.IsEmpty)
            {
                bool scripted = _script.Poll((Time.realtimeSinceStartup - _runningSince) * 1000.0, out dirX, out dirY, out jump, out skills);
                _heldSkills = _script.HeldSkills;
                return scripted;
            }
            dirX = 0;
            dirY = 0;
            if (Input.GetKey(KeyCode.LeftArrow)) { dirX -= 1; }
            if (Input.GetKey(KeyCode.RightArrow)) { dirX += 1; }
            if (Input.GetKey(KeyCode.UpArrow)) { dirY -= 1; }
            if (Input.GetKey(KeyCode.DownArrow)) { dirY += 1; }
            jump = Input.GetKeyDown(KeyCode.C);
            if (Input.GetKeyDown(KeyCode.A)) { skills |= SkillKeys.A; }
            if (Input.GetKeyDown(KeyCode.S)) { skills |= SkillKeys.S; }
            if (Input.GetKeyDown(KeyCode.D)) { skills |= SkillKeys.D; }
            if (Input.GetKeyDown(KeyCode.F)) { skills |= SkillKeys.F; }
            if (Input.GetKeyDown(KeyCode.G)) { skills |= SkillKeys.G; }
            if (Input.GetKeyDown(KeyCode.H)) { skills |= SkillKeys.H; }
            if (Input.GetKey(KeyCode.A)) { _heldSkills |= SkillKeys.A; }
            if (Input.GetKey(KeyCode.S)) { _heldSkills |= SkillKeys.S; }
            if (Input.GetKey(KeyCode.D)) { _heldSkills |= SkillKeys.D; }
            if (Input.GetKey(KeyCode.F)) { _heldSkills |= SkillKeys.F; }
            if (Input.GetKey(KeyCode.G)) { _heldSkills |= SkillKeys.G; }
            if (Input.GetKey(KeyCode.H)) { _heldSkills |= SkillKeys.H; }
            if (Input.GetKeyDown(KeyCode.Z)) { skills |= SkillKeys.CommandSkill; }
            if (Input.GetKey(KeyCode.Z)) { _heldSkills |= SkillKeys.CommandSkill; }
            if (Input.GetKey(KeyCode.X)) { _heldSkills |= SkillKeys.Attack; }      // 攻击键当扳机的指令(防御姿态)要按着才维持(M66,E-164)
            if (SpaceIsBuffKey)
            {
                // 空格是出招指令里的"增益"键(M48,E-141);只在战斗里这样,城镇里空格仍是对话,暂停改用 P 键
                if (Input.GetKeyDown(KeyCode.Space)) { skills |= SkillKeys.CommandBuff; }
                if (Input.GetKey(KeyCode.Space)) { _heldSkills |= SkillKeys.CommandBuff; }
            }
            bool attack = Input.GetKeyDown(KeyCode.X);
            if (TouchActive)
            {
                // 触屏操作层(M13)与键盘并存:方向以键盘为先,没有键盘方向时用摇杆;按钮是边沿,合并
                TouchFrame f = _touch.Poll();
                if (dirX == 0) { dirX = f.DirX; }
                if (dirY == 0) { dirY = f.DirY; }
                attack |= f.Attack;
                jump |= f.Jump;
                skills |= f.Skills;
                _heldSkills |= f.SkillsHeld;
            }
            return attack;
        }

        /// <summary>
        /// 触屏操作层有没有在工作:开着(手机、-dnftouch)、在带主角的场景里(城镇或副本,不是选角、副本选择、加载画面、结算菜单)、
        /// 而且没有被键盘时间表(-dnfautowalk)接管。
        /// </summary>
        private bool TouchActive
        {
            get
            {
                return _touch != null && _state == State.Running && _session != null && _heroInput && _script.IsEmpty && _bot == null
                    && !InSelect && !InCharacterSelect && !InLoading
                    && !(_session is DungeonSession settling && settling.SettlementActive)
                    && !IsOnlineSettlementActive;
            }
        }

        private void CreateTouch()
        {
            _touch?.Dispose();
            _touch = null;
            if (!_touchForced && !Application.isMobilePlatform)
            {
                return;
            }
            // 桌面上(没有触摸屏)用鼠标左键模拟一根手指;手机与平板读真实的触摸
            _touch = new TouchOverlay(simulateWithMouse: !Application.isMobilePlatform && !Input.touchSupported, script: TouchScript.Parse(_touchScriptText));
            Debug.Log("DNF_TOUCH on screen=" + Screen.width + "x" + Screen.height + " safe=" + Screen.safeArea + " script=" + (string.IsNullOrEmpty(_touchScriptText) ? "none" : "yes")
                + " mouse=" + !Application.isMobilePlatform + " mobile=" + Application.isMobilePlatform);
        }

        /// <summary>每帧读一次触摸:场景里不该有触屏操作时松开所有手指;暂停键在暂停时也要响应;暂停时丢掉攻击、跳跃、技能键的边沿。</summary>
        private void PumpTouch()
        {
            if (_touch == null)
            {
                return;
            }
            if (!TouchActive)
            {
                _touch.Release();
                return;
            }
            _touch.Pump((Time.realtimeSinceStartup - _runningSince) * 1000.0);
            if (_touch.TakePause())
            {
                TogglePause();
            }
            if (_paused)
            {
                _touch.Release();
            }
            if (!string.IsNullOrEmpty(_touchShotPath) && !_touchShotStarted && Time.realtimeSinceStartup - _runningSince >= _touchShotAtSeconds)
            {
                _touchShotStarted = true;
                StartCoroutine(CaptureTouchShot());
            }
        }

        /// <summary>等这一帧画完,把整个窗口(含 OnGUI 画的控件)存成 PNG,用来检查控件的摆法。</summary>
        private IEnumerator CaptureTouchShot()
        {
            yield return new WaitForEndOfFrame();
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(_touchShotPath));
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllBytes(_touchShotPath, tex.EncodeToPNG());
                Debug.Log("DNF_TOUCH shot=" + _touchShotPath + " size=" + tex.width + "x" + tex.height);
            }
            finally
            {
                UnityObjects.Destroy(tex);
            }
        }

        private double NowMs()
        {
            return _paused ? _pausedAtMs : (Time.realtimeSinceStartupAsDouble - _originReal) * 1000.0;
        }

        private void TogglePause()
        {
            if (_paused)
            {
                _originReal = Time.realtimeSinceStartupAsDouble - _pausedAtMs / 1000.0;
                _paused = false;
            }
            else
            {
                _pausedAtMs = NowMs();
                _paused = true;
            }
            _audio?.SetPaused(_paused);
        }

        /// <summary>把动画时间拨动 <paramref name="deltaMs"/> 毫秒(不早于 0)。</summary>
        private void Step(double deltaMs)
        {
            double t = Math.Max(0.0, NowMs() + deltaMs);
            if (_paused)
            {
                _pausedAtMs = t;
            }
            else
            {
                _originReal = Time.realtimeSinceStartupAsDouble - t / 1000.0;
            }
            _clockMs = t;
        }

        private void LateUpdate()
        {
            if (_state != State.Running || _view == null)
            {
                return;
            }
            // 桌面默认:等比填满窗口(安全区,避开刘海),居中,四周留黑边;倍数不一定是整数,像素块略有不均(精灵是点采样,不糊)。
            // 整数倍常常只用到窗口的一小半(例:1156×904 的窗口只放 1 倍,800×600 的画面只占窗口面积的 46%),玩起来"太小"。
            // -dnfscale int 回到整数倍(窗口不到 800×600 时按比例缩小),像素与原版一一对应,对拍与截图用;这一档不看安全区。
            // 手机与平板(以及开着触屏操作层时)一律填满安全区。摆法的算式在 ScreenFit.Place,鼠标换算读的是同一个相机视口(TryGetCanvasPoint)。
            int w = Screen.width, h = Screen.height;
            if (w <= 0 || h <= 0)
            {
                return;
            }
            bool mobileFit = _touch != null || Application.isMobilePlatform;
            ScreenFitMode mode = mobileFit ? ScreenFitMode.Fit : _fitMode;
            Rect region = new Rect(0f, 0f, w, h);
            Rect safe = Screen.safeArea;
            if (mode == ScreenFitMode.Fit && safe.width > 0f && safe.height > 0f)
            {
                region = safe;
            }
            ScreenPlacement place = ScreenFit.Place(region.x, region.y, region.width, region.height, PixelScreen.Width, PixelScreen.Height, mode);
            _view.Stage.Camera.pixelRect = new Rect(place.X, place.Y, place.Width, place.Height);
        }

        private void EnsureStyles()
        {
            if (_label != null)
            {
                return;
            }
            _label = new GUIStyle(GUI.skin.label) { richText = false, wordWrap = true };
            _field = new GUIStyle(GUI.skin.textField);
            _button = new GUIStyle(GUI.skin.button);
        }

        private void ApplyFontSizes()
        {
            int size = Mathf.Clamp(Screen.height / 36, 12, 40);
            _label.fontSize = size;
            _field.fontSize = size;
            _button.fontSize = size;
        }

        private void DrawShadowed(Rect rect, string text)
        {
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(rect.x + 1, rect.y + 1, rect.width, rect.height), text, _label);
            GUI.color = Color.white;
            GUI.Label(rect, text, _label);
            GUI.color = old;
        }

        private void OnGUI()
        {
            EnsureStyles();
            ApplyFontSizes();
            Event e = Event.current;
            switch (_state)
            {
                case State.Running:
                    if (ShellOwnsScreen)
                    {
                        break;         // 联网外壳占着屏幕:输入由 PumpOnlineShell 读,这里不画调试文字、不响应按键(Esc 不能退出整个程序)
                    }
                    ConsumeOnlineQuitInput(e);   // 联网退出收尾期间吃掉键盘鼠标事件(S-03),下面的输入处理看到的是已用掉的事件;没在收尾里什么也不做
                    HandleRunningInput(e);
                    if (_hud)
                    {
                        DrawHud();
                    }
                    if (TouchActive)
                    {
                        _touch.Draw(_paused);
                    }
                    break;
                case State.NeedDirectory:
                case State.Failed:
                    if (_state == State.Failed && !HostFailureText.OffersDirectoryPrompt(_failedOnline))
                    {
                        // 联网下出错:只画通用中文文案(没有"游戏数据目录"输入框,出错与目录无关);关窗口重来
                        DrawShadowed(new Rect(20, 20, Screen.width - 40, Screen.height - 40), _message);
                    }
                    else
                    {
                        DrawDirectoryPrompt(e);
                    }
                    break;
                default:
                    DrawShadowed(new Rect(20, 20, Screen.width - 40, Screen.height - 40), _message);
                    break;
            }
        }

        /// <summary>
        /// 系统菜单开着时的输入(开着就独占:别的键都不响应):上下键选、回车/空格/数字键确定、Esc 关上、鼠标点行确定(悬停选行在 <see cref="PumpMenu"/>)。
        /// </summary>
        private void HandleMenuInput(Event e)
        {
            SystemMenu menu = _flow.Menu;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Escape:
                        _flow.ToggleMenu();
                        break;
                    case KeyCode.UpArrow:
                        menu.Move(-1);
                        break;
                    case KeyCode.DownArrow:
                        menu.Move(1);
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.Space:
                        menu.Choose();
                        break;
                    case KeyCode.Alpha1:
                    case KeyCode.Keypad1:
                        menu.ChooseNumber(1);
                        break;
                    case KeyCode.Alpha2:
                    case KeyCode.Keypad2:
                        menu.ChooseNumber(2);
                        break;
                    case KeyCode.Alpha3:
                    case KeyCode.Keypad3:
                        menu.ChooseNumber(3);
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                menu.Click(cx, cy);
            }
        }

        /// <summary>
        /// 背包窗口开着时的输入(开着就独占):方向键移动光标(格子最左一列再按左键进装备栏),Q / E 或 Tab 换页,V 在物品页与装扮页之间切换,回车或 X 穿脱,I 或 Esc 关上,鼠标点格子(再点一下穿脱)。
        /// 键位是本项目自己的占位设计(原版背包界面没有读到)。
        /// </summary>
        private void HandleBagInput(Event e)
        {
            BagWindow bag = _flow.Bag;
            bool changed = false;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Escape:
                        _flow.ToggleMenu();          // 菜单的开关键:开着背包时先把背包关上
                        break;
                    case KeyCode.I:
                        _flow.ToggleBag();
                        break;
                    case KeyCode.UpArrow:
                        bag.Move(0, -1);
                        break;
                    case KeyCode.DownArrow:
                        bag.Move(0, 1);
                        break;
                    case KeyCode.LeftArrow:
                        bag.Move(-1, 0);
                        break;
                    case KeyCode.RightArrow:
                        bag.Move(1, 0);
                        break;
                    case KeyCode.Q:
                        bag.NextTab(-1);
                        break;
                    case KeyCode.E:
                    case KeyCode.Tab:
                        bag.NextTab(1);
                        break;
                    case KeyCode.V:
                        bag.TogglePage();            // 物品页 ⇄ 装扮页(没接装扮会话时什么也不做)
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.X:
                        changed = bag.Activate(_progress);
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && _progress != null && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                int before = bag.Changes;
                bag.Click(cx, cy, _progress);
                changed = bag.Changes != before;
            }
            if (changed)
            {
                SyncHeroLook();
                Debug.Log("DNF_BAG changed equipped=" + _progress.EquippedCount + " weapon=" + (_progress.WeaponPath != null) + " msg=\"" + bag.Message + "\"");
            }
            if (bag.Uses != _bagUsesLogged)
            {
                // 在背包里用了药(M28):日志里留一行结果与主角此刻的生命魔法
                _bagUsesLogged = bag.Uses;
                Debug.Log("DNF_POTION bag use uses=" + bag.Uses + " msg=\"" + bag.Message + "\" " + ItemUse.Status(_flow.Session));
            }
        }

        /// <summary>
        /// 商店窗口开着时的输入(开着就独占):方向键移动光标(数量框开着时上下 ±1、左右 ±10),Q / E 换页,Tab 在买入与出售之间切换,回车或 X 买卖
        /// (可叠加物品先弹数量框,再按回车确认),Esc 关上(数量框开着时 Esc 只取消数量框),鼠标点模式按钮、页签、格子(再点一下已选中的格子等于回车)、数量框的按钮。
        /// 键位是本项目自己的占位设计(原版商店界面没有读到)。
        /// </summary>
        private void HandleShopInput(Event e)
        {
            ShopWindow shop = _flow.Shop;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Escape:
                        if (shop.IsPromptOpen)
                        {
                            shop.CancelPrompt();
                        }
                        else
                        {
                            _flow.ToggleMenu();      // 菜单的开关键:开着商店时先把商店关上
                        }
                        break;
                    case KeyCode.UpArrow:
                        shop.Move(0, -1);
                        break;
                    case KeyCode.DownArrow:
                        shop.Move(0, 1);
                        break;
                    case KeyCode.LeftArrow:
                        shop.Move(-1, 0);
                        break;
                    case KeyCode.RightArrow:
                        shop.Move(1, 0);
                        break;
                    case KeyCode.Q:
                        shop.NextTab(-1);
                        break;
                    case KeyCode.E:
                        shop.NextTab(1);
                        break;
                    case KeyCode.Tab:
                        shop.ToggleMode();
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.X:
                        if (_progress != null)
                        {
                            shop.Activate(_progress);
                        }
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && _progress != null && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                shop.Click(cx, cy, _progress);
            }
            int trades = shop.Purchases + shop.Sales;
            if (trades != _shopTradesLogged)
            {
                _shopTradesLogged = trades;
                Debug.Log("DNF_SHOP trade purchases=" + shop.Purchases + " sales=" + shop.Sales + " spent=" + shop.Spent + " earned=" + shop.Earned
                    + " gold=" + _progress.Gold + " bag=" + _progress.BagItems + " msg=\"" + shop.Message + "\"");
            }
        }

        /// <summary>
        /// 任务窗口开着时的输入(开着就独占;键位是本项目自己的占位设计):上下键选任务、左右键选奖励、回车或 X 接受或完成、Delete 或退格放弃(日志里;第一下预备、第二下执行)、
        /// Tab 去这个 NPC 的商店、Esc 或 L 关上;鼠标点任务行(再点一下已选中的等于回车)、奖励行与按钮。
        /// </summary>
        private void HandleQuestInput(Event e)
        {
            QuestWindow quests = _flow.Quests;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Escape:
                        _flow.ToggleMenu();          // 菜单的开关键:开着任务窗口时先把它关上
                        break;
                    case KeyCode.L:
                        _flow.ToggleQuests();
                        break;
                    case KeyCode.UpArrow:
                        quests.Move(0, -1);
                        break;
                    case KeyCode.DownArrow:
                        quests.Move(0, 1);
                        break;
                    case KeyCode.LeftArrow:
                        quests.Move(-1, 0);
                        break;
                    case KeyCode.RightArrow:
                        quests.Move(1, 0);
                        break;
                    case KeyCode.Tab:
                        _flow.QuestsToShop();
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.X:
                        quests.Activate();
                        break;
                    case KeyCode.Delete:
                    case KeyCode.Backspace:
                        quests.Abandon();
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                if (quests.Click(cx, cy, out bool wantsShop) && wantsShop)
                {
                    _flow.QuestsToShop();
                }
            }
        }

        /// <summary>
        /// -dnfskillat 的无人值守探针(技能系统,证据 E-127):城镇阶段开始后过了指定秒数像按 K 一样打开技能窗口,过一秒在四个分页里找第一个能学的技能、选中、学一级,
        /// 再过一秒退一级,再过一秒把第一个学会的主动技能放进快捷栏最后一格,再过一秒连按两次重置(第一下预备、第二下执行),再过一秒按 K 关上,再过一秒收尾;
        /// 日志里留 DNF_SKILL probe 行,只有个数、点数与结果名,没有技能名与编号(各只做一次)。
        /// </summary>
        private void RunSkillProbe()
        {
            if (_skillProbeAtSeconds < 0.0 || _skillProbeDone || _progress == null)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            SkillWindow w = _flow.Skills;
            switch (_skillProbeStep)
            {
                case 0:
                    if (_flow.Stage == GameStage.Town && now - _stageRealStart >= _skillProbeAtSeconds)
                    {
                        if (_flow.ToggleSkills())            // K 键
                        {
                            _skillProbeStep = 1;
                            _skillProbeStepAt = now;
                            Debug.Log("DNF_SKILL probe open page=" + w.Page + " rows=" + w.Rows.Count + " sp=" + _progress.SkillPoints + " ap=" + _progress.AwakeningPoints
                                + " learned=" + _progress.SkillsLearned + " level=" + _progress.Level);
                        }
                        else
                        {
                            _skillProbeDone = true;
                            Debug.Log("DNF_SKILL probe failed data=" + _progress.HasSkillData + " open=" + w.Open);
                        }
                    }
                    break;
                case 1:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        // 四个分页各有几行;第一个能学的技能(状态是 Learnable 的行)选中
                        var pages = new int[SkillWindow.PageCount];
                        int foundPage = -1;
                        int foundRow = -1;
                        for (int page = 0; page < SkillWindow.PageCount; page++)
                        {
                            w.SetPage(page);
                            pages[page] = w.Rows.Count;
                            for (int i = 0; foundRow < 0 && i < w.Rows.Count; i++)
                            {
                                if (w.Rows[i].State == SkillRowState.Learnable)
                                {
                                    foundRow = i;
                                    foundPage = page;
                                }
                            }
                        }
                        bool learned = false;
                        int levelBefore = 0;
                        int levelAfter = 0;
                        bool special = false;
                        int sp = _progress.SkillPoints;
                        int ap = _progress.AwakeningPoints;
                        if (foundRow >= 0)
                        {
                            w.SetPage(foundPage);
                            w.Select(foundRow);
                            levelBefore = w.SelectedRow.Level;
                            special = w.SelectedRow.Special;
                            learned = w.Learn();
                            levelAfter = w.SelectedRow.Level;
                        }
                        _skillProbeStep = 2;
                        _skillProbeStepAt = now;
                        Debug.Log("DNF_SKILL probe learn found=" + (foundRow >= 0) + " pages=" + pages[0] + "/" + pages[1] + "/" + pages[2] + "/" + pages[3] + " learned=" + learned
                            + " result=" + w.LastResultName + " special=" + special + " level=" + levelBefore + ">" + levelAfter
                            + " sp=" + sp + ">" + _progress.SkillPoints + " ap=" + ap + ">" + _progress.AwakeningPoints + " learnedCount=" + _progress.SkillsLearned);
                    }
                    break;
                case 2:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        int sp = _progress.SkillPoints;
                        int ap = _progress.AwakeningPoints;
                        bool refunded = w.SelectedRow != null && w.Refund();
                        _skillProbeStep = 3;
                        _skillProbeStepAt = now;
                        Debug.Log("DNF_SKILL probe refund refunded=" + refunded + " result=" + w.LastResultName + " sp=" + sp + ">" + _progress.SkillPoints
                            + " ap=" + ap + ">" + _progress.AwakeningPoints + " learnedCount=" + _progress.SkillsLearned);
                    }
                    break;
                case 3:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        // 在四个分页里找第一个学会了的主动技能(白送的也算),放进快捷栏最后一格
                        bool assigned = false;
                        for (int page = 0; page < SkillWindow.PageCount && !assigned; page++)
                        {
                            w.SetPage(page);
                            for (int i = 0; i < w.Rows.Count && !assigned; i++)
                            {
                                if (w.Rows[i].Level > 0 && w.Rows[i].Active)
                                {
                                    w.Select(i);
                                    assigned = w.Assign(SkillWindow.QuickSlotCount - 1);
                                }
                            }
                        }
                        _skillProbeStep = 4;
                        _skillProbeStepAt = now;
                        Debug.Log("DNF_SKILL probe assign ok=" + assigned + " slot=" + (SkillWindow.QuickSlotCount - 1) + " filled=" + (w.QuickAt(SkillWindow.QuickSlotCount - 1) > 0)
                            + " assigns=" + w.Assigns + " msg=\"" + w.Message + "\"");
                    }
                    break;
                case 4:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        bool first = w.Reset();              // 第一下只是预备,返回 False
                        bool second = w.Reset();             // 第二下真的重置,返回 True
                        _skillProbeStep = 5;
                        _skillProbeStepAt = now;
                        Debug.Log("DNF_SKILL probe reset first=" + first + " second=" + second + " resets=" + w.Resets + " sp=" + _progress.SkillPoints + " ap=" + _progress.AwakeningPoints
                            + " learnedCount=" + _progress.SkillsLearned);
                    }
                    break;
                case 5:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        _flow.ToggleSkills();                // K 键
                        _skillProbeStep = 6;
                        _skillProbeStepAt = now;
                        Debug.Log("DNF_SKILL probe closed open=" + w.Open);
                    }
                    break;
                default:
                    if (now - _skillProbeStepAt >= 1f)
                    {
                        _skillProbeDone = true;
                        Debug.Log("DNF_SKILL probe done learns=" + w.Learns + " refunds=" + w.Refunds + " resets=" + w.Resets + " assigns=" + w.Assigns
                            + " sp=" + _progress.SkillPoints + " learnedCount=" + _progress.SkillsLearned);
                    }
                    break;
            }
        }

        /// <summary>
        /// 技能窗口开着时的输入(开着就独占;键位是本项目自己的占位设计):上下键选技能、左右键或 Q / E 或 Tab 换分页、回车或 X 或 + 学一级、退格或 - 退一级、
        /// R 重置(第一下预备、第二下执行)、A S D F G H 把选中的主动技能放进对应的快捷栏格、Delete 把它从快捷栏拿掉、K 或 Esc 关上;鼠标点分页、技能行(再点一下已选中的学一级)、按钮与快捷栏格。
        /// </summary>
        private void HandleSkillInput(Event e)
        {
            SkillWindow skills = _flow.Skills;
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Escape:
                        _flow.ToggleMenu();          // 菜单的开关键:开着技能窗口时先把它关上
                        break;
                    case KeyCode.K:
                        _flow.ToggleSkills();
                        break;
                    case KeyCode.UpArrow:
                        skills.Move(0, -1);
                        break;
                    case KeyCode.DownArrow:
                        skills.Move(0, 1);
                        break;
                    case KeyCode.LeftArrow:
                    case KeyCode.Q:
                        skills.Move(-1, 0);
                        break;
                    case KeyCode.RightArrow:
                    case KeyCode.E:
                    case KeyCode.Tab:
                        skills.Move(1, 0);
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.X:
                    case KeyCode.Plus:
                    case KeyCode.Equals:
                    case KeyCode.KeypadPlus:
                        skills.Learn();
                        break;
                    case KeyCode.Backspace:
                    case KeyCode.Minus:
                    case KeyCode.KeypadMinus:
                        skills.Refund();
                        break;
                    case KeyCode.R:
                        skills.Reset();
                        break;
                    case KeyCode.A:
                        skills.Assign(0);
                        break;
                    case KeyCode.S:
                        skills.Assign(1);
                        break;
                    case KeyCode.D:
                        skills.Assign(2);
                        break;
                    case KeyCode.F:
                        skills.Assign(3);
                        break;
                    case KeyCode.G:
                        skills.Assign(4);
                        break;
                    case KeyCode.H:
                        skills.Assign(5);
                        break;
                    case KeyCode.Delete:
                        skills.ClearSlot();
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                skills.Click(cx, cy);
            }
            NoteSkillOps();
        }

        /// <summary>技能窗口里学、退、重置、摆快捷栏的累计次数变了就记一行 DNF_SKILL 日志(只有个数与结果名,没有技能名与编号)。</summary>
        private void NoteSkillOps()
        {
            SkillWindow skills = _flow.Skills;
            int ops = skills.Learns + skills.Refunds + skills.Resets + skills.Assigns;
            if (ops == _skillOpsLogged || _progress == null)
            {
                return;
            }
            _skillOpsLogged = ops;
            Debug.Log("DNF_SKILL changed learns=" + skills.Learns + " refunds=" + skills.Refunds + " resets=" + skills.Resets + " assigns=" + skills.Assigns
                + " sp=" + _progress.SkillPoints + " ap=" + _progress.AwakeningPoints + " learned=" + _progress.SkillsLearned + " msg=\"" + skills.Message + "\"");
        }

        private void HandleRunningInput(Event e)
        {
            if (_flow != null && _flow.Menu.Open)
            {
                HandleMenuInput(e);
                return;
            }
            if (_flow != null && _flow.Shop.Open)
            {
                HandleShopInput(e);
                return;
            }
            if (_flow != null && _flow.Bag.Open)
            {
                HandleBagInput(e);
                return;
            }
            if (_flow != null && _flow.Quests.Open)
            {
                HandleQuestInput(e);
                return;
            }
            if (_flow != null && _flow.Skills.Open)
            {
                HandleSkillInput(e);
                return;
            }
            if (e.type == EventType.KeyDown)
            {
                switch (e.keyCode)
                {
                    case KeyCode.Space:
                        if (InSelect)
                        {
                            _flow.Select.Confirm();     // 副本选择界面底栏写的是"空格 进入地下城"
                        }
                        else if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Confirm();
                        }
                        else if (!_paused && _flow != null && _flow.Stage == GameStage.Town && HeroProgressForRun() != null && _flow.TryTalk())
                        {
                            // 城镇里走到 NPC 身边按空格:有任务的开任务对话窗口,只开商店的直接开商店(本项目自己的占位键位;游戏暂停由 PumpMenu 接着处理)
                        }
                        else if (!SpaceIsBuffKey && HostInputPolicy.SpaceTogglesPause(_flow != null ? _flow.Stage : GameStage.Town, _shell != null))
                        {
                            TogglePause();              // 联网下的加载画面不暂停:握手与过场照常往下走
                        }
                        break;
                    case KeyCode.P:
                        if (!InSelect && !InCharacterSelect && !InLoading)
                        {
                            TogglePause();    // 战斗里空格让给增益键(M48,E-141),暂停用 P 键(或 Esc 系统菜单)
                        }
                        break;
                    case KeyCode.LeftArrow:
                        if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Move(-1);
                        }
                        else if (InSelect)
                        {
                            _flow.Select.MoveDifficulty(-1);     // 副本难度(M33):←→ 换难度,能选到哪一档看通关记录
                        }
                        else if ((_paused || _session == null) && !InSelect && !InLoading)
                        {
                            Step(-50.0);
                        }
                        break;
                    case KeyCode.RightArrow:
                        if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Move(1);
                        }
                        else if (InSelect)
                        {
                            _flow.Select.MoveDifficulty(1);
                        }
                        else if ((_paused || _session == null) && !InSelect && !InLoading)
                        {
                            Step(50.0);
                        }
                        break;
                    case KeyCode.UpArrow:
                        if (InSelect)
                        {
                            _flow.Select.Move(-1);
                        }
                        else if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Move(0, -1);
                        }
                        break;
                    case KeyCode.DownArrow:
                        if (InSelect)
                        {
                            _flow.Select.Move(1);
                        }
                        else if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Move(0, 1);
                        }
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                        if (InSelect)
                        {
                            _flow.Select.Confirm();
                        }
                        else if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Confirm();
                        }
                        else if (_flow != null && _flow.Stage == GameStage.Town && _flow.TownWorld is LegacyTownWorld)
                        {
                            _flow.EnterSelect("key");   // 占位(-dnflegacytown):老式城镇只有赛丽亚房间一张图,没有出口;城镇图册里的城镇走到地下城入口区域的出口就是了
                        }
                        break;
                    case KeyCode.F1:
                        _hud = !_hud;               // 文字层开关(原版键位里 H 是第六个技能槽,所以挪到 F1)
                        break;
                    case KeyCode.I:
                        if (_flow != null && HeroProgressForRun() != null)
                        {
                            _flow.ToggleBag();           // 背包窗口(城镇与副本里;没有等级进度的运行模式没有背包)
                        }
                        break;
                    case KeyCode.L:
                        if (_flow != null && HeroProgressForRun() != null)
                        {
                            _flow.ToggleQuests();        // 任务日志(城镇与副本里;没有任务系统的运行模式没有)
                        }
                        break;
                    case KeyCode.K:
                        if (_flow != null && HeroProgressForRun() != null)
                        {
                            _flow.ToggleSkills();        // 技能窗口(只在城镇里;没有等级进度的运行模式没有)
                        }
                        break;
                    case KeyCode.Escape:
                        if (_flow != null && _flow.ToggleMenu())
                        {
                            // 城镇与副本里:打开系统菜单(游戏暂停,PumpMenu 接着处理)
                        }
                        else if (InSelect)
                        {
                            _flow.Select.Back();
                        }
                        else if (InCharacterSelect)
                        {
                            _flow.CharacterSelect.Back();   // 结束游戏:宿主在 StepFlow 里看到结果就退出
                        }
                        else if (HostInputPolicy.EscapeFallback(_flow != null ? _flow.Stage : GameStage.Town, _shell != null, InSelect, InCharacterSelect)
                            == EscapeFallbackAction.Quit)
                        {
                            Quit();                         // 联网下的加载画面忽略 Esc(握手与过场还在走,不该一键关掉整个客户端);其余照旧
                        }
                        break;
                    // 副本结算菜单的热键(原版界面上写的是 F13 再次挑战、F11 选择其它地下城、F12 返回城镇,证据 E-091);
                    // 笔记本键盘没有 F13,所以数字键 1、2、3 也行(这是本演示加的,原版没有)
                    // 数字键 1 到 6 同时是物品快捷栏(M28):结算菜单显示着时 1、2、3 是结算选项,其余时候是用快捷栏第几格的药
                    case KeyCode.F13:
                        ChooseSettlement(SettlementChoice.Retry);
                        break;
                    case KeyCode.F11:
                        ChooseSettlement(SettlementChoice.SelectDungeon);
                        break;
                    case KeyCode.F12:
                        ChooseSettlement(SettlementChoice.ReturnToTown);
                        break;
                    case KeyCode.Alpha1:
                        PressNumber(0, SettlementChoice.Retry);
                        break;
                    case KeyCode.Alpha2:
                        PressNumber(1, SettlementChoice.SelectDungeon);
                        break;
                    case KeyCode.Alpha3:
                        PressNumber(2, SettlementChoice.ReturnToTown);
                        break;
                    case KeyCode.Alpha4:
                        PressNumber(3, null);
                        break;
                    case KeyCode.Alpha5:
                        PressNumber(4, null);
                        break;
                    case KeyCode.Alpha6:
                        PressNumber(5, null);
                        break;
                }
            }
            else if (e.type == EventType.MouseDown && e.button == 0)
            {
                if (_session is DungeonSession settling && settling.SettlementActive)
                {
                    // 结算时点击(触摸)只用来点菜单行;点在别处没有反应,不当成暂停
                    if (TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
                    {
                        settling.Click(cx, cy);
                    }
                }
                else if (IsOnlineSettlementActive)
                {
                    if (TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
                    {
                        TryClickOnlineSettlement(cx, cy);
                    }
                }
                else if (InSelect)
                {
                    // 副本选择界面:点卡片选中(再点一下进入)、点"返回城镇"按钮返回(触摸也走这条)
                    if (TryGetCanvasPoint(Input.mousePosition, out int sx, out int sy))
                    {
                        _flow.Select.Click(sx, sy);
                    }
                }
                else if (InCharacterSelect)
                {
                    // 选角界面:点角色的格子选中、点"游戏开始"开始、点"结束游戏"退出(触摸也走这条)
                    if (TryGetCanvasPoint(Input.mousePosition, out int cx2, out int cy2))
                    {
                        _flow.CharacterSelect.Click(cx2, cy2);
                    }
                }
                else if (HostInputPolicy.ClickTogglesPause(_shell != null, _touch != null))
                {
                    TogglePause(); // 触摸屏上没有空格键(开着触屏操作层时有自己的暂停键,点哪里都不再暂停);联网下误点不暂停(会把握手的轮询一并停住)
                }
            }
        }

        private void ChooseSettlement(SettlementChoice choice)
        {
            if (TryChooseOnlineSettlement(choice))
            {
                return;
            }
            if (_session is DungeonSession dungeon)
            {
                dungeon.Choose(choice);
            }
        }

        /// <summary>
        /// 数字键 1 到 6(<paramref name="slot"/> 是 0 到 5):结算菜单显示着时 1、2、3 选结算项(<paramref name="settlement"/>,4 到 6 没有反应);
        /// 其余时候用物品快捷栏第 <paramref name="slot"/> 格的药(M28;暂停、选择界面、载入时不响应),日志里留一行 DNF_POTION key。
        /// </summary>
        private void PressNumber(int slot, SettlementChoice? settlement)
        {
            if (IsOnlineSettlementActive)
            {
                if (settlement.HasValue)
                {
                    ChooseSettlement(settlement.Value);
                }
                return;
            }
            if (_session is DungeonSession settling && settling.SettlementActive)
            {
                if (settlement.HasValue)
                {
                    ChooseSettlement(settlement.Value);
                }
                return;
            }
            if (_paused || InSelect || InCharacterSelect || InLoading)
            {
                return;
            }
            string result = _flow != null ? _flow.UseQuickSlot(slot) : ItemUse.QuickSlot(_session, slot);
            Debug.Log("DNF_POTION key slot=" + slot + " result=" + result + " " + ItemUse.Status(_session));
        }

        /// <summary>
        /// 屏幕(窗口像素,原点在左下)上的一点换算成 800×600 画布上的坐标(原点在左上);不在舞台视口里返回 false。
        /// 舞台是等比放大、居中、留黑边的(<see cref="LateUpdate"/>,倍数不一定是整数),所以按舞台相机的视口算。
        /// </summary>
        private bool TryGetCanvasPoint(Vector3 screen, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (_view == null)
            {
                return false;
            }
            Rect r = _view.Stage.Camera.pixelRect;
            if (r.width <= 0f || r.height <= 0f)
            {
                return false;
            }
            float fx = (screen.x - r.x) / r.width * PixelScreen.Width;
            float fy = (r.yMax - screen.y) / r.height * PixelScreen.Height;
            if (fx < 0f || fy < 0f || fx >= PixelScreen.Width || fy >= PixelScreen.Height)
            {
                return false;
            }
            x = (int)fx;
            y = (int)fy;
            return true;
        }

        /// <summary>
        /// 结算菜单:鼠标(触摸)停在哪一行就让那一行亮;菜单上选定的那一刻在日志里留一行 DNF_SETTLE(无人值守的检查读它)。
        /// </summary>
        private void UpdateSettlement()
        {
            if (IsOnlineSettlementActive)
            {
                UpdateOnlineSettlementPointer();
                return;
            }
            if (!(_session is DungeonSession dungeon))
            {
                return;
            }
            if (dungeon.SettlementActive && dungeon.Choice == SettlementChoice.None && TryGetCanvasPoint(Input.mousePosition, out int cx, out int cy))
            {
                dungeon.SetPointer(cx, cy);
            }
            else
            {
                dungeon.ClearPointer();
            }
            if (dungeon.Choice != _loggedChoice)
            {
                _loggedChoice = dungeon.Choice;
                Debug.Log("DNF_SETTLE choice=" + dungeon.Choice + " clockMs=" + (long)dungeon.ClockMs);
            }
        }

        /// <summary>技能快捷槽一行文字:键、技能编号、冷却(没实现的标 n/a)。</summary>
        private static string SkillsText(HeroSkills skills)
        {
            if (skills == null || skills.Slots.Count == 0)
            {
                return string.Empty;
            }
            var sb = new System.Text.StringBuilder("skills");
            foreach (HeroSkillSlot s in skills.Slots)
            {
                sb.Append("  ").Append(s.Key.ToString()).Append(" #").Append(s.SkillId);
                if (!HeroSkills.IsImplemented(s.SkillId))
                {
                    sb.Append(" n/a");
                }
                else if (s.Ready)
                {
                    sb.Append(" ready");
                }
                else
                {
                    sb.Append(' ').Append((s.CooldownLeftMs / 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('s');
                }
            }
            return sb.Append('\n').ToString();
        }

        private void DrawHud()
        {
            float pad = 12f;
            string hero = "";
            string help;
            if (_session != null)
            {
                TownHero h = _session.Hero;
                hero = "hero (" + ((int)h.X) + ", " + ((int)h.Y) + ")  " + (h.FacingLeft ? "facing left" : "facing right") + "  " + h.Motion
                    + (h.IsAttacking && h.AttackKind == HeroAttackKind.Normal ? " stage " + (h.AttackStage + 1) : string.Empty)
                    + (h.Z > 0 ? "  z " + (int)h.Z : string.Empty)
                    + "  camera x " + _session.Camera.IntX + "\n";
                if (_session is DungeonSession dungeon)
                {
                    hero += "cell (" + dungeon.CellX + ", " + dungeon.CellY + ")   rooms entered " + dungeon.RoomsEntered + "  cleared " + dungeon.RoomsCleared
                        + "/" + (dungeon.Maze.Cols * dungeon.Maze.Rows) + "  moves " + dungeon.Transitions + (dungeon.BossCleared ? "   BOSS ROOM CLEARED" : "")
                        + (dungeon.SettlementActive
                            ? (dungeon.Choice == SettlementChoice.None ? "   SETTLEMENT: F13 or 1 = retry, F11 or 2 = select dungeon, F12 or 3 = town (or click the menu)" : "   CHOICE: " + dungeon.Choice)
                            : string.Empty)
                        + "\n"
                        + "monsters alive " + dungeon.Current.AliveCount + "/" + dungeon.Current.Monsters.Count + "  hits " + dungeon.Hits + "  kills " + dungeon.Kills
                        + "  damage " + dungeon.TotalDamage + "\n";
                }
                else if (FightSession() is RoomCombatSession fight)
                {
                    hero += "monsters alive " + fight.AliveCount + "/" + fight.Monsters.Count + "  hits " + fight.Hits + "  kills " + fight.Kills
                        + "  combo " + fight.Combo + "  damage " + fight.TotalDamage + "\n";
                    if (_session is HostedRoomRun online)
                    {
                        hero += "online room: kills reported " + online.Reported + "  refused " + online.Dropped
                            + (online.Choice != SettlementChoice.None ? "   SETTLED: back to town" : online.Finished ? "   SETTLED" : "   waiting for the server's clear and settlement") + "\n";
                    }
                }
                if (_session is DungeonSession skillDungeon)
                {
                    hero += SkillsText(skillDungeon.Current.Skills);
                }
                else if (FightSession() is RoomCombatSession skillFight)
                {
                    hero += SkillsText(skillFight.Skills);
                }
                if (_audio != null)
                {
                    hero += "audio  cues " + _audio.CueCount + "  playing " + _audio.InFlight + "  music " + (_audio.Scheduler.MusicId ?? "-")
                        + (_audio.Audible ? string.Empty : "  (muted)") + (_audio.FailedCount > 0 ? "  load failures " + _audio.FailedCount : string.Empty) + "\n";
                }
                if (_session is DungeonSession)
                {
                    help = (_bot != null ? "Auto-play bot is driving (bot input only)   " : "Arrow keys: walk (double-tap Left/Right: run)   X: attack (again to chain; while running: dash attack)   C: jump (X in the air: jump attack)   A: Hard Attack   S: Upper Slash   D: Back Step   ")
                        + "Space: pause   F1: hide text   " + (_flow != null ? "Esc: menu" : "Esc: quit") + "   (clear a room to open its gates, then walk into a gate; placeholder damage; skills cost MP; monsters hit back unless -dnfnodamage; Z not bound; X on the death screen uses a revive coin)";
                }
                else
                {
                    help = FightSession() != null
                        ? "Arrow keys: walk (double-tap Left/Right: run)   X: attack (again to chain; while running: dash attack)   C: jump (X in the air: jump attack)   A: Hard Attack   S: Upper Slash   D: Back Step   Space: pause (then Left/Right step 50 ms)   F1: hide text   Esc: quit   (placeholder damage; skills cost MP; monsters hit back unless -dnfnodamage)"
                        : "Arrow keys: walk   Space: pause (then Left/Right step 50 ms)   F1: hide text   Esc: quit   (no UI, no combat)";
                }
            }
            else
            {
                help = "Space: pause   Left/Right: step 50 ms   F1: hide text   Esc: quit   (no player character on this map)";
            }
            if (_flow != null)
            {
                hero = "flow: " + _flow.Stage + "  dungeon runs " + _flow.Runs + "  menu choices " + _flow.Settlements
                    + (_flowBot != null ? "  (autopilot" + (_flowBot.Done ? ", done)" : ")") : string.Empty) + "\n" + hero;
                if (InSelect)
                {
                    help = "Up/Down: choose a dungeon   Enter or Space: go in   Esc: back to town   Mouse: click a card (again to enter) or the town button   F1: hide text"
                        + (_flow.Select.World == null ? "   (placeholder screen)" : string.Empty);
                }
                else if (InCharacterSelect)
                {
                    help = "Arrow keys: choose a character   Enter or Space: start   Esc: quit   Mouse: click a character slot, Start or Exit   F1: hide text"
                        + (_flow.CharacterSelect.Scene == null ? "   (placeholder screen)" : string.Empty);
                }
                else if (_flow.Stage == GameStage.Loading)
                {
                    help = "Loading screen (the flow moves on by itself)   F1: hide text   Esc: quit";
                }
                else if (_flow.Stage == GameStage.Town)
                {
                    help = _flow.TownWorld is LegacyTownWorld
                        ? "Arrow keys: walk   Enter: open the dungeon map (placeholder: this legacy town has no exits)   Space: pause   F1: hide text   Esc: menu"
                        : "Arrow keys: walk (push into a map edge exit to change area; the last area's right-hand exit opens the dungeon map)   Space: pause   F1: hide text   Esc: menu";
                }
                if (_shell != null)
                {
                    // 联网下副本与加载画面的键位和离线相反(Esc 是系统菜单、加载画面不响应 Esc 与空格):换成与实际一致的说明
                    help = HostHelpText.Online(_flow.Stage) ?? help;
                }
            }
            string shownMap = _session != null ? _session.MapPath : InSelect ? "(dungeon select)" : InCharacterSelect ? "(character select)" : mapPath;
            string text = (_session is DungeonSession ? "DNF dungeon demo (Unity)   room: " : IsRoomSession ? "DNF dungeon room demo (Unity)   map: " : (InSelect || InCharacterSelect) ? "DNF game flow demo (Unity)   screen: " : "DNF town demo (Unity)   map: ") + shownMap + "\n"
                + "t = " + ((long)_clockMs) + " ms" + (_paused ? " (paused)" : "") + "    " + _fps.ToString("F0") + " FPS    sprites: " + _spriteCount
                + "    NPCs: " + _view.NpcCount + "    map layers: " + _view.LayerCount + "\n"
                + hero + help;
            DrawShadowed(new Rect(pad, pad, Screen.width - 2 * pad, Screen.height * 0.25f), text);
        }

        private void DrawDirectoryPrompt(Event e)
        {
            float w = Mathf.Min(Screen.width - 40f, 900f);
            float x = (Screen.width - w) * 0.5f;
            float line = _label.fontSize * 1.6f;
            float y = Mathf.Max(20f, Screen.height * 0.2f);
            GUI.Label(new Rect(x, y, w, line * 3.5f), _message, _label);
            y += line * 3.5f;
            GUI.Label(new Rect(x, y, w, line), "Folder that contains Script.pvf and ImagePacks2:", _label);
            y += line;
            GUI.SetNextControlName("dnfdir");
            _dirInput = GUI.TextField(new Rect(x, y, w, line), _dirInput, _field);
            y += line * 1.3f;
            bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            if (GUI.Button(new Rect(x, y, w * 0.4f, line * 1.2f), "Open", _button) || enter)
            {
                string dir = (_dirInput ?? "").Trim().Trim('"', '\'');
                if (IsDataDirectory(dir))
                {
                    StartCoroutine(OpenAndRun(dir));
                }
                else
                {
                    _state = State.NeedDirectory;
                    _message = "No Script.pvf in that folder.";
                }
            }
        }

        private static void Quit()
        {
            Quit(0);
        }

        private static void Quit(int exitCode)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(exitCode);
#endif
        }

        private void OnDestroy()
        {
            _netCancel?.Cancel();
            _netResult?.Dispose();
            _netResult = null;
            _touch?.Dispose();
            _touch = null;
            DisposeView();
            if (_bars != null)
            {
                UnityObjects.Destroy(_bars.gameObject);
            }
        }

        /// <summary>把"第一行在上"的 RGBA 缓冲写成 PNG(Unity 的纹理第 0 行在下面,所以先翻转)。</summary>
        private static void WritePng(byte[] topDown, string path)
        {
            int w = PixelScreen.Width, h = PixelScreen.Height, stride = w * 4;
            var bottomUp = new byte[topDown.Length];
            for (int y = 0; y < h; y++)
            {
                Buffer.BlockCopy(topDown, y * stride, bottomUp, (h - 1 - y) * stride, stride);
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            try
            {
                tex.SetPixelData(bottomUp, 0);
                tex.Apply(false);
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                UnityObjects.Destroy(tex);
            }
        }
    }
}
