using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dnf.Net.Frame;
using Dnf.Net.Gateway;

// 进城的"启动包之后"那一段(EnterOnSessionAsync)与它的窗口长度是内部成员,假会话测试要直接走到它们
[assembly: InternalsVisibleTo("Dnf.Net.Tests")]

namespace Dnf.Net.Session
{
    /// <summary>联网进城的进度阶段(单调前进,失败时停在出错的那一步)。</summary>
    public enum OnlineStage
    {
        /// <summary>网关登录(换令牌)。</summary>
        GatewayLogin = 0,

        /// <summary>取游戏服地址。</summary>
        GameServerAddress = 1,

        /// <summary>连游戏频道。</summary>
        ChannelConnect = 2,

        /// <summary>收频道启动包并初始化会话密码。</summary>
        Bootstrap = 3,

        /// <summary>发游戏登录命令并等成功回包。</summary>
        GameLogin = 4,

        /// <summary>逐槽选角,直到进城完成。</summary>
        SelectSlot = 5,

        /// <summary>全部走完,已进城(终局)。</summary>
        Done = 6,
    }

    /// <summary>联网进城失败的原因(与停在哪一步一起看)。</summary>
    public enum OnlineFailure
    {
        /// <summary>没有失败。</summary>
        None = 0,

        /// <summary>网关登录没拿到令牌。</summary>
        GatewayLoginFailed,

        /// <summary>没有可用的游戏服地址。</summary>
        NoGameServerAddress,

        /// <summary>连不上游戏频道。</summary>
        ConnectFailed,

        /// <summary>没收到频道启动包。</summary>
        BootstrapFailed,

        /// <summary>连接在接受阶段被服务端拒绝。</summary>
        Rejected,

        /// <summary>游戏登录回包里给的是失败码(码在 <see cref="OnlineEntryResult.LoginFailureCode"/>)。</summary>
        GameLoginRejected,

        /// <summary>游戏登录没等到回包。</summary>
        GameLoginNoReply,

        /// <summary>逐个槽试完,没有一个能进城。</summary>
        NoUsableSlot,

        /// <summary>登录请求本地检查不过(字段不合规)。</summary>
        BadLoginRequest,
    }

    /// <summary>联网进城的入参(凭据由调用方提供,本类不保存到任何地方)。</summary>
    public sealed class OnlineEntrySettings
    {
        /// <summary>网关连接参数(地址与密钥)。</summary>
        public GatewayOptions Gateway { get; set; }

        /// <summary>账号(只在进程内用)。</summary>
        public string Account { get; set; } = string.Empty;

        /// <summary>口令明文(只在进程内用;出站前按网关规格取 MD5)。</summary>
        public string Password { get; set; } = string.Empty;

        /// <summary>8 字节鼠标口令密文;为空时发全零(服务端大概率回失败,见 E-357)。</summary>
        public byte[] MouseCipher { get; set; }

        /// <summary>客户端数据版本(要与服务端参数脚本一致,填错回码 0x17,E-328)。</summary>
        public uint DataVersion { get; set; }

        /// <summary>游戏频道端口。</summary>
        public int ChannelPort { get; set; } = 30011;

        /// <summary>选频道目录服务端口(缺省 7001,即 <see cref="Dnf.Net.ChannelDirectory.ChannelServiceConstants.DefaultPort"/>)。</summary>
        public int ChannelDirectoryPort { get; set; } = Dnf.Net.ChannelDirectory.ChannelServiceConstants.DefaultPort;

        /// <summary><see cref="MaxSlots"/> 的缺省值:逐槽选角时试 0 到 5 号槽。探针的 <c>--slot</c> 开关也以它为上界(只许选缺省编排本来会试的槽)。</summary>
        public const int DefaultMaxSlots = 6;

        /// <summary>逐槽选角最多试多少个槽(从 0 起)。</summary>
        public int MaxSlots { get; set; } = DefaultMaxSlots;

        /// <summary>登录包(CMD 1/1)里的服务器组编号(1..17; 0 表示未指定,由普通频道按自身配置决定)。</summary>
        public ushort ServerGroup { get; set; }

        /// <summary>
        /// 客户端版本号,台账 E-441;写进登录请求的 <see cref="LoginRequest.ClientParam"/>(数据版本之后的那个 u32)。
        /// 缺省 0(真服已确认接受 0,台账 E-444),此时发出的登录帧与没有这个设置项时逐字节相同。
        /// </summary>
        public uint ClientVersion { get; set; }

        /// <summary>
        /// 物品类型判定回调(可选,缺省 null):进城后解析物品下行包(<see cref="ItemSyncParser"/>)时,条目后半段有没有装扮块取决于物品类型,
        /// 而线上不带类型,要由宿主按物品号告知(联网端拿不到离线物品目录时只能由宿主接进来)。缺省 null 时不传回调,行为与没有这个设置项时完全一致:
        /// 宠物栏与身上装备增量里需要类型的条目会计入 <see cref="ItemSyncSnapshot.FramesKindUnresolved"/> 并整包拒绝。
        /// 回调必须无副作用、不抛异常(见 <see cref="IItemKindResolver"/>);同一个回调对象会被 <see cref="CloneWithoutCredentials"/> 的副本共用。
        /// </summary>
        public IItemKindResolver ItemKindResolver { get; set; }

        /// <summary>
        /// 复制一份入参,账号与口令留空(给只存"模板"、登录时才由界面输入凭据的宿主用);鼠标口令密文复制成新数组,其余设置项原样带上。
        /// 以前宿主各自抄一张固定的字段表,E-441 加客户端版本号时漏抄了两处,版本号在到达会话之前就丢了(E-453);
        /// 现在统一走这里,测试用反射钉住:<see cref="OnlineEntrySettings"/> 新增任何公开设置项而这里没抄,测试就失败。
        /// </summary>
        public OnlineEntrySettings CloneWithoutCredentials()
        {
            return new OnlineEntrySettings
            {
                Gateway = Gateway,
                MouseCipher = MouseCipher == null ? null : (byte[])MouseCipher.Clone(),
                DataVersion = DataVersion,
                ChannelPort = ChannelPort,
                ChannelDirectoryPort = ChannelDirectoryPort,
                MaxSlots = MaxSlots,
                ServerGroup = ServerGroup,
                ClientVersion = ClientVersion,
                ItemKindResolver = ItemKindResolver,
            };
        }
    }

    /// <summary>
    /// 一次游戏登录尝试的"实际发出了什么"记录,由 <see cref="OnlineTownEntry.TryGameLogin"/> 在登录请求交给会话发出之后填写;
    /// 只有两个小整数,不含令牌、账号或载荷。没发出请求(本地检查不过、写出失败)时保持缺省:<see cref="Sent"/> 为 false,<see cref="ServerGroup"/> 为 0。
    /// </summary>
    internal sealed class GameLoginTrace
    {
        /// <summary>登录请求是否已成功写出(<see cref="GameClientSession.SendAsync"/> 返回 Ok)。</summary>
        internal bool Sent { get; set; }

        /// <summary>已写出的那份登录请求里实际写进去的服务器组(没写出为 0)。</summary>
        internal ushort ServerGroup { get; set; }
    }

    /// <summary>联网进城的结局。成功时 <see cref="Session"/> 与连接归调用方,记得释放本结果对象。</summary>
    public sealed class OnlineEntryResult : IDisposable
    {
        private IDisposable _connection;

        internal OnlineEntryResult(OnlineStage stage, OnlineFailure failure, byte? loginFailureCode, int slot,
            GameClientSession session, IDisposable connection, int framesSeen, int secondLayerMismatches,
            TownEntrySnapshot snapshot = null, DungeonPermissionSnapshot dungeonPermissions = null,
            SelectCharacterResult selectCharacter = null)
            : this(stage, failure, loginFailureCode, slot, session, connection, framesSeen, secondLayerMismatches,
                snapshot, dungeonPermissions, selectCharacter, null)
        {
        }

        internal OnlineEntryResult(OnlineStage stage, OnlineFailure failure, byte? loginFailureCode, int slot,
            GameClientSession session, IDisposable connection, int framesSeen, int secondLayerMismatches,
            TownEntrySnapshot snapshot, DungeonPermissionSnapshot dungeonPermissions,
            SelectCharacterResult selectCharacter, ItemSyncSnapshot itemSync)
            : this(stage, failure, loginFailureCode, slot, session, connection, framesSeen, secondLayerMismatches,
                snapshot, dungeonPermissions, selectCharacter, itemSync, null)
        {
        }

        internal OnlineEntryResult(OnlineStage stage, OnlineFailure failure, byte? loginFailureCode, int slot,
            GameClientSession session, IDisposable connection, int framesSeen, int secondLayerMismatches,
            TownEntrySnapshot snapshot, DungeonPermissionSnapshot dungeonPermissions,
            SelectCharacterResult selectCharacter, ItemSyncSnapshot itemSync, SkillSyncSnapshot skillSync)
        {
            Stage = stage;
            Failure = failure;
            LoginFailureCode = loginFailureCode;
            Slot = slot;
            Session = session;
            _connection = connection;
            FramesSeen = framesSeen;
            SecondLayerMismatches = secondLayerMismatches;
            Snapshot = snapshot;
            DungeonPermissions = dungeonPermissions;
            SelectCharacter = selectCharacter;
            ItemSync = itemSync;
            SkillSync = skillSync;
        }

        /// <summary>停在的阶段(成功为 <see cref="OnlineStage.Done"/>)。</summary>
        public OnlineStage Stage { get; }

        /// <summary>失败原因(成功为 <see cref="OnlineFailure.None"/>)。</summary>
        public OnlineFailure Failure { get; }

        /// <summary>是否已经进城。</summary>
        public bool Entered => Stage == OnlineStage.Done;

        /// <summary>游戏登录的失败码(仅 <see cref="OnlineFailure.GameLoginRejected"/> 时有)。</summary>
        public byte? LoginFailureCode { get; }

        /// <summary>进城用的槽位(没成功为 -1)。</summary>
        public int Slot { get; }

        /// <summary>已进城的会话(没成功为 null);结果对象释放时随之关闭。</summary>
        public GameClientSession Session { get; }

        /// <summary>全程解出的入站帧数。</summary>
        public int FramesSeen { get; }

        /// <summary>第二层校验不符的帧数。</summary>
        public int SecondLayerMismatches { get; }

        /// <summary>
        /// 进城回程明文帧的只读快照(没进城为 null;进城后永不为 null,字段缺口见 <see cref="TownEntrySnapshot"/>)。
        /// 喂给解析器的帧是进城时收到的这几个窗口里的帧,各一遍:登录回包窗口(最多 8 帧)、登录后拉角色列表的窗口(最多 12 帧;应答若被封进信封,会话层拆开后的内层帧也在其中)、
        /// 进城那一槽的选角窗口(最多 64 帧)、紧随其后的尾窗口。没进城的槽(先试了别的槽被拒)的选角窗口、尾窗口之后才到的帧、进副本阶段的帧都不在其中。
        /// 只是附加信息:不影响阶段与失败判定。
        /// </summary>
        public TownEntrySnapshot Snapshot { get; }

        /// <summary>
        /// 进城回程里副本许可通知(类 0、包号 5)合并出的许可档位表(没进城、或进城窗口里一个 (0,5) 帧也没有为 null;含义与"没有条目"的区别见 <see cref="DungeonPermissionSnapshot"/>)。
        /// 喂给合并的帧与 <see cref="Snapshot"/> 是同一批(窗口范围见 <see cref="Snapshot"/>,各一遍;应答被封进信封的,会话层拆开后的内层帧在其中),进副本阶段的帧不在其中。
        /// 只是附加信息:不影响阶段与失败判定;入口(<see cref="OnlineDungeonEntry"/>)目前不看它,要不要据此把关由后续线决定。
        /// </summary>
        public DungeonPermissionSnapshot DungeonPermissions { get; }

        /// <summary>
        /// 选角回包(类 1、包号 4)的解析结果:已进城时是进城那个槽的回包窗口里第一个读得通的成功回包,窗口里没有时再看紧随其后的尾窗口
        /// (进城是靠别的帧判出来的、回包晚到或回包读不通时,两个窗口里都没有读得通的成功回包则为 null);
        /// 没进城时是最后一个给出失败回包的槽的解析结果(没有为 null;失败码的映射在 <see cref="SelectCharacterResult.Failure"/>),这时 <see cref="Slot"/> 是 -1,
        /// 不要用 <see cref="Slot"/> 去对应它。只是附加信息:选角的流程与 <see cref="Stage"/>、<see cref="Failure"/> 的判定仍由 <see cref="SlotJudge"/> 定,不受它影响。
        /// </summary>
        public SelectCharacterResult SelectCharacter { get; }

        /// <summary>
        /// 进城回程里物品下行包归约出的只读快照(没进城为 null;进城后永不为 null,没有任何物品帧时为空快照)。
        /// 喂给解析器的帧与 <see cref="Snapshot"/> 是同一批(窗口范围见 <see cref="Snapshot"/>,各一遍),进副本阶段的帧不在其中。
        /// 解析时用的物品类型回调取自 <see cref="OnlineEntrySettings.ItemKindResolver"/>,缺省 null(不传):宠物栏与身上装备增量里需要判定的条目会计入
        /// <see cref="ItemSyncSnapshot.FramesKindUnresolved"/>,这是探测阶段的预期行为,不是错误。
        /// 只是附加信息:不影响阶段与失败判定。
        /// </summary>
        public ItemSyncSnapshot ItemSync { get; }

        /// <summary>
        /// 进城回程里技能下行包(类 0、包号 19)的只读快照(没进城、或用不带这个参数的旧构造器造出来的结果为 null;进城后永不为 null)。
        /// 这批帧里一个 0/19 也没有时是 <see cref="SkillSyncOutcome.NotReceived"/> 的空快照,收到了但读不通时是 <see cref="SkillSyncOutcome.ParseFailed"/>,
        /// 两者用 <see cref="SkillSyncSnapshot.Outcome"/> 区分;同一批帧里最后一个读通的 0/19 为准。
        /// 喂给解析器的帧与 <see cref="Snapshot"/>、<see cref="ItemSync"/> 是同一批(窗口范围见 <see cref="Snapshot"/>:登录窗口、角色列表窗口、进城那一槽的选角窗口、尾窗口),
        /// 没进城的槽的窗口帧、尾窗口之后才到的帧与进副本阶段的帧不在其中。
        /// 只是附加信息:不影响阶段与失败判定。
        /// </summary>
        public SkillSyncSnapshot SkillSync { get; }

        /// <summary>关闭连接与会话。</summary>
        public void Dispose()
        {
            _connection?.Dispose();
            _connection = null;
        }
    }

    /// <summary>
    /// 联网进城编排：网关登录 → 取游戏服地址 → 连频道收启动包 → 游戏登录 →（顺带请求一次角色列表，应答可能被封进信封，不依赖它选角，
    /// 但它的帧会留给进城快照回填角色的等级、职业与成长类型）→ 逐槽选角 → 等到进城完成(E-357、E-358、E-359)。
    /// 全程没有落盘与打印;凭据只在进程内。
    /// </summary>
    public sealed class OnlineTownEntry
    {
        internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
        internal static readonly TimeSpan BootstrapTimeout = TimeSpan.FromSeconds(15);

        private readonly OnlineEntrySettings _settings;
        private readonly OnlineClientSessionHooks _runHooks;

        /// <summary>按入参创建编排。</summary>
        public OnlineTownEntry(OnlineEntrySettings settings)
            : this(settings, null)
        {
        }

        internal OnlineTownEntry(OnlineEntrySettings settings, OnlineClientSessionHooks runHooks)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _runHooks = runHooks;
        }

        /// <summary>
        /// 选角要试的槽号区间 [<paramref name="first"/>, <paramref name="end"/>):缺省(<paramref name="onlySlot"/> 为 null)是 0 到
        /// <see cref="OnlineEntrySettings.MaxSlots"/> 减 1,与以前完全一样;给了就只有这一个槽(与 <c>MaxSlots</c> 无关,试不进去就是失败,不顺延到别的槽)。
        /// 槽号在线上是一个字节,所以给了就必须在 0 到 255 之间,否则抛 <see cref="ArgumentOutOfRangeException"/>(在发出任何网络请求之前)。
        /// </summary>
        private void ResolveSlotRange(int? onlySlot, out int first, out int end)
        {
            if (!onlySlot.HasValue)
            {
                first = 0;
                end = _settings.MaxSlots;
                return;
            }
            int slot = onlySlot.Value;
            if (slot < 0 || slot > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(onlySlot), "只试一个槽时槽号必须在 0 到 255 之间(选角命令里的槽号是一个字节)");
            }
            first = slot;
            end = slot + 1;
        }

        /// <summary>
        /// 跑完整条链;中途失败返回带原因的结果,取消时抛 <see cref="OperationCanceledException"/>。
        /// <paramref name="onlySlot"/> 缺省为 null:按 0 到 <see cref="OnlineEntrySettings.MaxSlots"/> 减 1 逐槽试到第一个能进的(以前的行为,逐字节不变);
        /// 给了就只选这一个槽(0 到 255,越界抛 <see cref="ArgumentOutOfRangeException"/>,不发任何网络请求;与 <c>MaxSlots</c> 无关,这个槽进不去就是失败,不顺延到别的槽)。
        /// </summary>
        public async Task<OnlineEntryResult> RunAsync(Action<OnlineStage> onStage = null, CancellationToken cancellationToken = default, int? onlySlot = null)
        {
            ResolveSlotRange(onlySlot, out int firstSlot, out int endSlot);
            OnlineClientSessionHooks hooks = _runHooks ?? new OnlineClientSessionHooks();
            hooks.AutoHeartbeat = false;
            hooks.InlineCallbacks = true;
            hooks.ValidateSlot = false;
            var client = new OnlineClientSession(_settings, onStage, null, hooks);
            try
            {
                OnlineLoginResult login = await client.LoginAsync(_settings.Account, _settings.Password, cancellationToken).ConfigureAwait(false);
                if (!login.IsSuccess)
                {
                    return client.Detach(Fail(login.Stage, login.Failure, null, -1, 0, null, null, 0));
                }
                OnlineConnectResult connected = await client.ConnectAsync(_settings.ChannelPort, cancellationToken).ConfigureAwait(false);
                if (!connected.IsSuccess)
                {
                    return client.Detach(connected.EntryResult);
                }

                client.EnsureSelectionStage();
                SelectCharacterResult lastFailureResult = null;
                for (int slot = firstSlot; slot < endSlot; slot++)
                {
                    OnlineSelectCharacterResult selected = await client.SelectCharacterAsync(slot, cancellationToken).ConfigureAwait(false);
                    if (selected.Entered)
                    {
                        return client.Detach(selected.EntryResult);
                    }
                    if (selected.SelectCharacter != null)
                    {
                        lastFailureResult = selected.SelectCharacter;
                    }
                    if (!selected.MayTryAnotherSlot)
                    {
                        break;
                    }
                }
                return client.Detach(client.NoUsableSlot(lastFailureResult));
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 收到启动包之后的后半段:游戏登录 → 顺带拉一次角色列表 → 逐槽选角 → 进城后做快照。
        /// 从 <see cref="RunAsync"/> 里拆出来,只为让假会话(内存里的管道)能走到真代码;<see cref="RunAsync"/> 把网关、取地址、
        /// 连频道、收启动包接在它前面,行为与拆出来之前一致。<paramref name="connection"/> 是与会话同生死的连接
        /// (真链路是 <see cref="TcpClient"/>,测试里可以是任何 <see cref="IDisposable"/>),成功或失败的结果对象都接管它的释放。
        /// <paramref name="onlySlot"/> 的含义同 <see cref="RunAsync"/>:缺省 null 是逐槽试(行为不变),给了就只选这一个槽;
        /// 槽号越界在碰会话与连接之前就抛 <see cref="ArgumentOutOfRangeException"/>(连接仍归调用方)。
        /// </summary>
        internal async Task<OnlineEntryResult> EnterOnSessionAsync(GameClientSession session, string token, uint localAddress,
            IDisposable connection, Action<OnlineStage> onStage, OnlineTownWindows windows, CancellationToken cancellationToken,
            int? onlySlot = null)
        {
            ResolveSlotRange(onlySlot, out int firstSlot, out int endSlot);
            OnlineTownWindows w = windows ?? OnlineTownWindows.Default;

            onStage?.Invoke(OnlineStage.GameLogin);
            var earlyFrames = new List<DecodedFrame>();
            OnlineEntryResult loginFailure = await TryGameLogin(session, token, localAddress, connection, w, earlyFrames, cancellationToken).ConfigureAwait(false);
            if (loginFailure != null)
            {
                return loginFailure;
            }

            onStage?.Invoke(OnlineStage.SelectSlot);
            SelectCharacterResult lastFailureResult = null;
            for (int slot = firstSlot; slot < endSlot; slot++)
            {
                OnlineTownSelection selection = await SelectOnSessionAsync(session, slot, earlyFrames, connection, w, cancellationToken).ConfigureAwait(false);
                if (selection.Result.Entered)
                {
                    return selection.Result;
                }
                if (selection.Result.SelectCharacter != null)
                {
                    lastFailureResult = selection.Result.SelectCharacter;
                }
                if (!selection.CanRetry)
                {
                    break;
                }
            }
            return Fail(OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1, session.Events.Count, null, connection, session.SecondLayerMismatches, lastFailureResult);
        }

        /// <summary>单个槽的选角阶段；完整进城与分阶段会话共用这一段，保证命令、窗口与快照口径一致。</summary>
        internal async Task<OnlineTownSelection> SelectOnSessionAsync(GameClientSession session, int slot,
            List<DecodedFrame> earlyFrames, IDisposable connection, OnlineTownWindows windows, CancellationToken cancellationToken)
        {
            FrameStatus sent = await session.SendAsync(PacketClass.Cmd, (ushort)SlotJudge.SelectPacketId,
                new byte[] { (byte)slot }, cancellationToken).ConfigureAwait(false);
            if (sent != FrameStatus.Ok)
            {
                return new OnlineTownSelection(Fail(OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1,
                    session.Events.Count, null, connection, session.SecondLayerMismatches), false);
            }
            List<DecodedFrame> window = await session.ReceiveAsync(windows.Slot, stopAfterFrames: 64, cancellationToken).ConfigureAwait(false);
            SlotOutcome outcome = SlotJudge.Judge(window);
            if (outcome.Kind != SlotOutcomeKind.Entered)
            {
                SelectCharacterResult failure = outcome.Kind == SlotOutcomeKind.Failed ? outcome.SelectResult : null;
                return new OnlineTownSelection(Fail(OnlineStage.SelectSlot, OnlineFailure.NoUsableSlot, null, -1,
                    session.Events.Count, null, connection, session.SecondLayerMismatches, failure), true);
            }

            List<DecodedFrame> tail = await session.ReceiveAsync(windows.Tail, cancellationToken: cancellationToken).ConfigureAwait(false);
            var entryFrames = new List<DecodedFrame>(earlyFrames.Count + window.Count + tail.Count);
            entryFrames.AddRange(earlyFrames);
            entryFrames.AddRange(window);
            entryFrames.AddRange(tail);
            TownEntrySnapshot snapshot = TownEntryParser.Parse(entryFrames, slot);
            DungeonPermissionSnapshot permissions = DungeonPermissionParser.Collect(entryFrames);
            SelectCharacterResult selectResult = outcome.SelectResult ?? FirstSelectSuccess(tail);
            // 物品类型回调取自设置(缺省 null,即不传):不传时宠物栏与身上装备增量里需要类型判定的条目会计入 FramesKindUnresolved,这是探测阶段的预期行为;
            // 空列表或没有物品帧时产生空的 ItemSyncSnapshot(Fail 路径传 null)。
            ItemSyncSnapshot itemSync = ItemSyncParser.Parse(entryFrames, _settings.ItemKindResolver);
            // 技能下行包(0/19)与物品包同一批帧;没有 0/19 时是 NotReceived 的空快照,不是 null(Fail 路径才是 null)。
            SkillSyncSnapshot skillSync = SkillSyncParser.Parse(entryFrames);
            return new OnlineTownSelection(new OnlineEntryResult(OnlineStage.Done, OnlineFailure.None, null, slot,
                session, connection, session.Events.Count, session.SecondLayerMismatches, snapshot, permissions, selectResult, itemSync, skillSync), false);
        }

        /// <summary>本机出口地址按小端 u32 取(登录请求里要带);不是 IPv4 或取不到就是 0。</summary>
        internal static uint LocalAddressOf(TcpClient tcp)
        {
            if (tcp.Client.LocalEndPoint is IPEndPoint local && local.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = local.Address.GetAddressBytes();
                return (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24));
            }
            return 0;
        }

        /// <summary>
        /// 游戏登录一步:成功返回 null;失败返回现成的结果对象(连接由结果接管释放)。
        /// 登录回包窗口里收到的全部帧,以及登录成功后顺带拉的那次角色列表的窗口里收到的全部帧,按到达顺序追加进 <paramref name="earlyFrames"/>
        /// (调用方进城后交给 <see cref="TownEntryParser"/>;登录失败时结果对象不带快照,追加的内容不会被用到)。
        /// </summary>
        internal async Task<OnlineEntryResult> TryGameLogin(GameClientSession session, string token, uint localAddress,
            IDisposable connection, OnlineTownWindows windows, List<DecodedFrame> earlyFrames, CancellationToken cancellationToken,
            ushort? serverGroupOverride = null, GameLoginTrace trace = null)
        {
            byte[] mouseCipher = _settings.MouseCipher != null && _settings.MouseCipher.Length == LoginRequest.MouseCipherBytes
                ? _settings.MouseCipher
                : new byte[LoginRequest.MouseCipherBytes];
            var request = new LoginRequest
            {
                PatchTime = 0,
                Token = Encoding.ASCII.GetBytes(token),
                UserName = Encoding.ASCII.GetBytes(_settings.Account),
                PasswordBlock = Encoding.ASCII.GetBytes(Md5HexLower(_settings.Password)),
                LoginMode = 0,
                MouseCipher = mouseCipher,
                DataVersion = _settings.DataVersion,
                ClientParam = _settings.ClientVersion,
                ServerGroup = serverGroupOverride ?? _settings.ServerGroup,
                LocalAddress = localAddress,
            };
            if (request.Validate() != LoginRequestProblem.None)
            {
                return Fail(OnlineStage.GameLogin, OnlineFailure.BadLoginRequest, null, -1, session.Events.Count, null, connection, 0);
            }

            FrameStatus sent = await session.SendAsync(PacketClass.Cmd, LoginRequest.PacketId, request.Build(), cancellationToken).ConfigureAwait(false);
            if (trace != null && sent == FrameStatus.Ok)
            {
                // 只有请求真的写出去了才记:服务器组取请求体里最终写进去的值(含按目录解出的),不是设置里的原值
                trace.Sent = true;
                trace.ServerGroup = request.ServerGroup;
            }
            if (sent != FrameStatus.Ok)
            {
                return Fail(OnlineStage.GameLogin, OnlineFailure.GameLoginNoReply, null, -1, session.Events.Count, null, connection, 0);
            }

            List<DecodedFrame> window = await session.ReceiveAsync(windows.Login, stopAfterFrames: 8, cancellationToken).ConfigureAwait(false);
            earlyFrames.AddRange(window);
            DecodedFrame reply = window.Find(f => f.Header.Class == PacketClass.Cmd && f.Header.PacketId == LoginRequest.PacketId && f.Payload.Length >= 1);
            if (reply == null)
            {
                return Fail(OnlineStage.GameLogin, OnlineFailure.GameLoginNoReply, null, -1, session.Events.Count, null, connection, 0);
            }
            byte? failureCode = LoginReplyParse.FailureCode(reply.Payload);
            if (reply.Payload[0] != 1 || failureCode.HasValue)
            {
                return Fail(OnlineStage.GameLogin, OnlineFailure.GameLoginRejected, failureCode, -1, session.Events.Count, null, connection, 0);
            }

            // 顺带发一次角色列表请求(类型 2):应答现在可能被封进 561 信封(E-358)。不依赖它选角(没有应答也照常往下走),
            // 但窗口里的帧留给调用方(早先是收了就丢),进城后交给 TownEntryParser 回填快照的等级、职业与成长类型。
            if (LoginReplyParse.TryGetAccountId(reply.Payload, out int accountId))
            {
                var listRequest = new byte[3];
                listRequest[0] = (byte)(accountId & 0xff);
                listRequest[1] = (byte)((accountId >> 8) & 0xff);
                listRequest[2] = 2;
                await session.SendAsync(PacketClass.Cmd, 8, listRequest, cancellationToken).ConfigureAwait(false);
                earlyFrames.AddRange(await session.ReceiveAsync(windows.CharacterList, stopAfterFrames: 12, cancellationToken).ConfigureAwait(false));
            }
            return null;
        }

        internal GatewayClient CreateGateway()
        {
            // 游戏服与网关都在自有网络上,这里关掉系统代理直连(与探针同一做法)。
            var transport = new HttpGatewayTransport(
                new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, UseProxy = false },
                _settings.Gateway.Timeout);
            return new GatewayClient(_settings.Gateway, transport);
        }

        private static string Md5HexLower(string text)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2"));
                }
                return sb.ToString();
            }
        }

        internal static OnlineEntryResult Fail(OnlineStage stage, OnlineFailure failure, byte? code, int slot, int framesSeen, GameClientSession session, IDisposable connection, int mismatches,
            SelectCharacterResult selectCharacter = null)
        {
            return new OnlineEntryResult(stage, failure, code, slot, session, connection, framesSeen, mismatches, null, null, selectCharacter, null);
        }

        // 一批帧里第一个读得通的选角成功回包(类 1、包号 4)的解析结果,没有为 null。只在选角窗口里没找到时,拿来看尾窗口。
        private static SelectCharacterResult FirstSelectSuccess(IReadOnlyList<DecodedFrame> frames)
        {
            foreach (DecodedFrame frame in frames)
            {
                if (frame.Header.Class == PacketClass.Cmd
                    && frame.Header.PacketId == SelectCharacterResultParser.PacketId
                    && SelectCharacterResultParser.TryParse(frame.Payload, out SelectCharacterResult parsed)
                    && parsed.IsSuccess)
                {
                    return parsed;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// 联网进城里"启动包之后"各收帧窗口的长度:登录、角色列表、选角、尾窗口。线上用 <see cref="Default"/>(实测定下的一组:8、2、10、3 秒);
    /// 合成测试换一组很短的,免得每个用例白等十几秒。窗口只决定"最多等多久",收帧数的上限(登录 8、列表 12、选角 64)不变。
    /// </summary>
    internal sealed class OnlineTownWindows
    {
        /// <summary>线上用的一组。</summary>
        public static readonly OnlineTownWindows Default = new OnlineTownWindows(
            TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(3));

        public OnlineTownWindows(TimeSpan login, TimeSpan characterList, TimeSpan slot, TimeSpan tail)
        {
            Login = login;
            CharacterList = characterList;
            Slot = slot;
            Tail = tail;
        }

        /// <summary>等游戏登录回包的窗口。</summary>
        public TimeSpan Login { get; }

        /// <summary>发出角色列表请求后收应答的窗口。</summary>
        public TimeSpan CharacterList { get; }

        /// <summary>发出选角命令后收回程的窗口。</summary>
        public TimeSpan Slot { get; }

        /// <summary>判定进城后再收尾巴的窗口。</summary>
        public TimeSpan Tail { get; }
    }
}
