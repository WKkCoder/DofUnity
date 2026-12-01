using System;
using System.Threading;
using System.Threading.Tasks;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Client
{
    /// <summary>
    /// 客户端宿主里“在线进城”的总编排者(连接 <see cref="OnlineShellHost"/>、<see cref="OnlineTownCommandCoordinator"/> 与 <see cref="OnlineTownWorld"/>):
    /// <list type="bullet">
    /// <item>从选中角色(<see cref="OnlineCharacterEntry"/>)、<c>SelectCharacterLoadInfo</c> 与 <c>TownEntrySnapshot</c> 建立 <see cref="OnlineHeroProfile"/> 与起始城镇;</item>
    /// <item>把 <see cref="ITownWorld"/> 包成 <see cref="OnlineTownWorld"/> 处理 <c>1/38</c> 切区、回退与可配置开关;</item>
    /// <item>监听 <c>0/199</c> 踢下线与断线事件,退回登录页而不死循环自动重试;</item>
    /// <item>处理系统菜单"回选角"(重连当前频道拉新名单)与"退出游戏"(先退订,再由外壳关闭到频道的连接后退出;不发 <c>1/3</c>,真服怎么看待这种收尾是未验证的),确保所有事件退订成对。</item>
    /// </list>
    /// </summary>
    public sealed class OnlineTownController : IDisposable
    {
        private sealed class NullTownTransport : ITownCommandTransport
        {
            public event Action<TownInboundEvent> InboundReceived { add { } remove { } }
            public event Action Disconnected { add { } remove { } }

            public Task SendSetUserAreaAsync(byte targetVillage, byte targetArea, ushort x, ushort y,
                ushort srcVillage, ushort srcArea, byte flags, CancellationToken cancellationToken)
            {
                return Task.CompletedTask;
            }

            public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            public void Dispose() { }
        }

        private readonly OnlineShellHost _host;
        private readonly TownAtlas _atlas;
        private readonly OnlineTownCommandCoordinator _coordinator;
        private readonly Action<string> _log;
        private OnlineItemLiveSync _itemLiveSync;
        private bool _skillLogged;
        private HeroProgress _boundProgress;
        private Action _onEquipsChanged;
        private bool _exiting;
        private bool _disconnectLogged;
        private bool _disposed;
        private readonly bool _calibration;      // S-3 C(d):切区校准日志(缺省关)
        private bool _townFallbackLive;          // 进城行 townfallback 的当前值:进城时算出来的,第一次切区被确认后变 false
        private int _areaChangeSeq;

        private OnlineTownController(
            OnlineShellHost host,
            TownAtlas atlas,
            OnlineHeroProfile profile,
            int startTown,
            OnlineTownCommandCoordinator coordinator,
            Action<string> log,
            bool townFallback,
            bool calibration)
        {
            _host = host;
            _atlas = atlas;
            Profile = profile;
            StartTown = startTown;
            _coordinator = coordinator;
            _log = log;
            _townFallbackLive = townFallback;
            _calibration = calibration;
        }

        public OnlineHeroProfile Profile { get; }
        public int StartTown { get; }
        public OnlineTownCommandCoordinator Coordinator => _coordinator;
        public OnlineTownWorld World { get; private set; }
        public bool IsAreaChangePending => World != null && World.IsAreaChangePending;
        public OnlineTownPrompt CurrentPrompt => World?.CurrentPrompt;
        public bool DisconnectLogged => _disconnectLogged;

        /// <summary>
        /// 按当前处于 <c>InGame</c> 的宿主创建在线城镇控制器并写一条脱敏进城日志。
        /// <paramref name="calibrationLog"/>(S-3 C(d),缺省 false = 关,日志与以前逐字节一样):为 true 时,每次切区有了结局,
        /// 在原来的 <c>areachange</c> 行之后多写一行 <see cref="OnlineTownLog.AreaChangeCalibration"/>(进城行 <c>townfallback</c> 在这次切区前后的值)。纯观测。
        /// </summary>
        public static OnlineTownController Create(
            OnlineShellHost host,
            TownAtlas atlas,
            ICharacterTitles titles = null,
            bool areaSyncEnabled = true,
            Action<string> log = null,
            ITownCommandTransport customTransport = null,
            long commandTimeoutMs = OnlineTownCommandCoordinator.DefaultTimeoutMs,
            bool calibrationLog = false)
        {
            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }
            if (atlas == null)
            {
                throw new ArgumentNullException(nameof(atlas));
            }
            OnlineCharacterEntry entry = host.Flow.SelectedCharacter
                ?? throw new InvalidOperationException("当前没有已选中的联网角色");
            int selectedSlot = host.Flow.SelectedSlot;
            SelectCharacterLoadInfo load = host.SelectCharacter?.Load;
            TownEntrySnapshot snap = host.Snapshot;
            DungeonPermissionSnapshot perms = host.DungeonPermissions;

            OnlineTownSnapshotCheck snapCheck = OnlineHeroProfile.CompareSnapshot(
                entry,
                selectedSlot,
                snap != null,
                snap?.Slot,
                snap?.Level,
                snap?.Job,
                snap?.GrowType);

            bool hasRealTransport = customTransport != null || host.Session != null;
            OnlineHeroProfile profile = OnlineHeroProfile.FromEntry(
                entry,
                selectedSlot,
                titles,
                load != null ? (ushort?)load.UniqueId : null,
                load != null ? (int?)load.Village : null,
                snapCheck,
                perms?.Entries != null ? (int?)perms.Entries.Count : null,
                isSyncedSession: hasRealTransport);

            int startTown = OnlineTownAreaRules.ResolveStartTown(atlas, profile.ServerVillage, out bool townFallback);
            ITownCommandTransport transport = customTransport
                ?? (host.Session != null ? (ITownCommandTransport)new OnlineTownSessionTransport(host.Session) : new NullTownTransport());

            bool effectiveAreaSync = areaSyncEnabled && hasRealTransport;
            var coordinator = new OnlineTownCommandCoordinator(transport, profile.ServerUniqueId, effectiveAreaSync, commandTimeoutMs);

            log?.Invoke(OnlineTownLog.Enter(profile, townFallback, coordinator.AreaSyncEnabled));
            return new OnlineTownController(host, atlas, profile, startTown, coordinator, log, townFallback, calibrationLog);
        }

        /// <summary>包住离线建造好的 <see cref="ITownWorld"/>,保持底层 <see cref="TownSession"/> 不被二次包装。</summary>
        public ITownWorld WrapWorld(ITownWorld inner)
        {
            World = new OnlineTownWorld(inner, _atlas, _coordinator, _log);
            return World;
        }

        /// <summary>每帧移动前记录主角安全位置。</summary>
        public void RecordBeforeStep()
        {
            World?.RecordSafePosition();
        }

        /// <summary>把进城物品快照转成 Play 层中立同步数据(无快照时返回各标志为 false 的空数据)。</summary>
        public OnlineItemSyncData BuildInitialItemSyncData()
        {
            return OnlineItemSyncAdapter.ToPlayData(_host.ItemSync, Profile.ServerUniqueId);
        }

        /// <summary>把进城技能快照(0/19)转成 Play 层中立同步数据(没收到、读不通时返回没有数据的空包)。</summary>
        public OnlineSkillSyncData BuildInitialSkillSyncData()
        {
            return OnlineSkillSyncAdapter.ToPlayData(_host.SkillSync);
        }

        /// <summary>
        /// 记下进城技能树落到联网主角的结果(I-2):更新 <see cref="Profile"/> 的技能同步标志(只有真的落下了才置位,没收到、读不通、没有可落的技能目录都保持 false),
        /// 并写一行 <c>event=skills</c> 日志(这个控制器只写一次)。<paramref name="applyInitial"/> 为 true 时先把进城技能数据应用到 <paramref name="progress"/>;
        /// 为 false 时认为已经应用过(<c>HeroProgress.CreateForOnlineHero</c> 带着技能数据建主角时就是这样),只读 <see cref="HeroProgress.OnlineSkillReport"/>。
        /// 不接实时增量(技能的升降级更新这一轮没做)。返回这次的对账报告(没落下为全零的 <see cref="OnlineSkillSyncReport.NotApplied"/>);控制器已释放时返回 null。
        /// </summary>
        public OnlineSkillSyncReport BindOnlineSkills(HeroProgress progress, bool applyInitial = true)
        {
            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }
            if (_disposed)
            {
                return null;
            }
            OnlineSkillSyncData data = BuildInitialSkillSyncData();
            OnlineSkillSyncReport report = applyInitial
                ? progress.ApplyOnlineSkills(data)
                : progress.OnlineSkillReport ?? OnlineSkillSyncReport.NotApplied;
            Profile.ApplySkillSyncState(data.HasData && report.Applied);
            if (!_skillLogged)
            {
                _skillLogged = true;
                _log?.Invoke(OnlineSkillTownLog.Line(data.Outcome, report));
            }
            return report;
        }

        /// <summary>
        /// 绑定联网主角进度与 Stage 2 实时物品增量同步(<see cref="OnlineItemLiveSync"/>):
        /// 以进城快照播种影子槽表、按需立即应用到 <paramref name="progress"/>、更新 <see cref="Profile"/> 同步标志,
        /// 并订阅会话帧事件(回调只入队,主线程在 <see cref="Poll"/> 中消费)。
        /// </summary>
        public OnlineItemSyncReport BindOnlineItems(
            HeroProgress progress,
            DnfAssets assets = null,
            Action onEquipsChanged = null,
            bool applyInitial = true)
        {
            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }
            if (_disposed)
            {
                return null;
            }
            _itemLiveSync?.Dispose();
            _itemLiveSync = new OnlineItemLiveSync(_host.Session, _host.ItemSync, Profile.ServerUniqueId, assets);
            _boundProgress = progress;
            _onEquipsChanged = onEquipsChanged;
            if (applyInitial)
            {
                OnlineItemSyncReport report = _itemLiveSync.ApplyCurrent(progress, Profile);
                if (report.EquipsApplied > 0 || report.AvatarsApplied > 0)
                {
                    _onEquipsChanged?.Invoke();
                }
                return report;
            }
            OnlineItemSyncData initialData = _itemLiveSync.ProjectData();
            Profile.ApplyItemSyncState(initialData.HasGold, initialData.HasBagData, initialData.HasEquipData);
            return null;
        }

        /// <summary>每帧在流程 <c>Poll</c> 前推进在线切区状态机、主线程消费实时物品增量并处理 <c>0/199</c> 踢下线/掉线通知。</summary>
        public void Poll(long nowMs)
        {
            if (_disposed)
            {
                return;
            }
            if (World != null)
            {
                AreaChangeResult areaResult = World.Poll(nowMs);
                if (_calibration)
                {
                    LogAreaChangeCalibration(areaResult);
                }
            }
            else
            {
                _coordinator.Poll(nowMs);
            }
            if (!_exiting && _itemLiveSync != null && _boundProgress != null)
            {
                int beforeEquipVersion = _boundProgress.EquipVersion;
                int beforeAvatarVersion = _boundProgress.OnlineAvatarVersion;
                OnlineItemSyncReport liveReport = _itemLiveSync.DrainAndApply(_boundProgress, Profile);
                if (liveReport != null
                    && (_boundProgress.EquipVersion != beforeEquipVersion || _boundProgress.OnlineAvatarVersion != beforeAvatarVersion))
                {
                    _onEquipsChanged?.Invoke();
                }
            }
            if ((_coordinator.IsKicked || _coordinator.IsLost) && !_exiting && !_disconnectLogged)
            {
                _disconnectLogged = true;
                ShellDisconnectCause cause = SettleDisconnectCause(nowMs);
                _log?.Invoke(_coordinator.IsKicked
                    ? OnlineTownLog.Disconnect("kicked", _coordinator.KickReasonCode)
                    : OnlineTownLog.Disconnect("connection_lost"));
                _host.Flow.NotifyDisconnected(cause);
            }
        }

        /// <summary>
        /// 一次切区有了结局就写一行校准日志(S-3 C(d)):进城行 <c>townfallback</c> 在这次切区前后的值。
        /// 前后值只有一条规则:切区被确认(<c>0/23</c> 与 <c>0/24</c> 里的村区与我们发的目标对上了),说明服务端按本地区号把我们放进了图册里的一块区,
        /// 此后命令里的来源区与服务端一致,值变 false;被拒、被禁、超时、发送失败都不确认服务端把我们放在了哪,值不变。
        /// 不是"有了结局"的状态(没有在途、在途中)不写。
        /// </summary>
        private void LogAreaChangeCalibration(AreaChangeResult result)
        {
            bool before = _townFallbackLive;
            bool after = result.Status == AreaChangeStatus.Confirmed ? false : before;
            string line = OnlineTownLog.AreaChangeCalibration(_areaChangeSeq + 1, result, before, after);
            if (line == null)
            {
                return;
            }
            _areaChangeSeq++;
            _townFallbackLive = after;
            _log?.Invoke(line);
        }

        /// <summary>
        /// 当外壳抢先一步切回登录页(例如 TCP 先断触发了 <c>OnlineShellHost.Tick</c>),清收并写断线日志;
        /// 清收时读到被踢(<c>0/199</c>)的话,把登录页上已经挂着的"连接断开"提示改成"账号在别处登录"。
        /// </summary>
        public void FlushDisconnectBeforeDispose(long nowMs)
        {
            if (_disposed || _exiting || _disconnectLogged)
            {
                return;
            }
            _coordinator.Poll(nowMs);
            _disconnectLogged = true;
            ShellDisconnectCause cause = SettleDisconnectCause(nowMs);
            _log?.Invoke(_coordinator.IsKicked
                ? OnlineTownLog.Disconnect("kicked", _coordinator.KickReasonCode)
                : OnlineTownLog.Disconnect("connection_lost"));
            _host.Flow.RefineDisconnectNotice(cause);
        }

        /// <summary>
        /// 断线时分清"被踢"与"掉线"。服务端先推 <c>0/199</c> 再关连接,主线程第一次看到的常常是"连接断了"的标志与排在队里的 <c>0/199</c> 同时在:
        /// 通道先处理断线标志、那条 <c>0/199</c> 要再收一次才读到,所以连接已断而还没读到踢线时再收一次,把断线之前就到了的 <c>0/199</c> 记成"被踢"。
        /// 原因码 8 是保活连续超时(服务端 <c>TimerCheckConn</c>,台账 E-420):对玩家只是连接断了,不是被别处登录挤掉,仍按掉线提示;其它原因码按被踢。
        /// </summary>
        private ShellDisconnectCause SettleDisconnectCause(long nowMs)
        {
            if (_coordinator.IsLost && !_coordinator.IsKicked)
            {
                _coordinator.Poll(nowMs);
            }
            if (_coordinator.IsKicked && _coordinator.KickReasonCode != SessionLifecyclePayloads.HeartbeatTimeoutReason)
            {
                return ShellDisconnectCause.Kicked;
            }
            return ShellDisconnectCause.Lost;
        }

        /// <summary>系统菜单选择了"回选角":立即退订城镇通道,让外壳重连当前频道并取回新角色表。</summary>
        public void ReturnToCharacterSelect()
        {
            if (_disposed || _exiting)
            {
                return;
            }
            _exiting = true;
            _log?.Invoke(OnlineTownLog.Exit("charselect", "requested"));
            Dispose();
            _host.ReturnToCharacterSelect();
        }

        /// <summary>
        /// 系统菜单选择了"退出游戏":先退订城镇通道,再由外壳关闭到频道的连接(<see cref="OnlineShellHost.DisconnectForQuitAsync"/> 只是调
        /// <see cref="OnlineClientSession.DisconnectAsync"/>,关掉这一条 TCP、网关登录保留)。<b>不发 <c>1/3</c></b>(联网层也没有 <c>1/3</c> 的构造器),
        /// 真服会不会把这样的收尾当异常掉线是未验证的。只执行一次;回选角之后再调是空操作;退出过程抛异常时写 <c>exit quit error</c> 日志,不外抛。
        /// </summary>
        public async Task QuitGameAsync(CancellationToken cancellationToken = default)
        {
            if (_exiting)
            {
                return;
            }
            _exiting = true;
            _log?.Invoke(OnlineTownLog.Exit("quit", "requested"));
            Dispose();
            try
            {
                await _host.DisconnectForQuitAsync(cancellationToken).ConfigureAwait(false);
                _log?.Invoke(OnlineTownLog.Exit("quit", "done"));
            }
            catch (Exception)
            {
                _log?.Invoke(OnlineTownLog.Exit("quit", "error"));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _itemLiveSync?.Dispose();
            _itemLiveSync = null;
            _boundProgress = null;
            _onEquipsChanged = null;
            _coordinator.Dispose();
        }
    }
}
