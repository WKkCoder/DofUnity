using System;
using System.Globalization;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>退出收尾(<see cref="OnlineQuitCoordinator"/>)每一刻交给宿主的下一步。</summary>
    public enum OnlineQuitStep
    {
        /// <summary>没有在退出收尾里(还没开始,或者已经收尾完毕后再问)。宿主什么也不用做。</summary>
        None = 0,

        /// <summary>继续等:控制器还在收尾(放弃回城、停战斗、放独占收包,或结算页还在推进 1/72 到 1/74)。</summary>
        Wait = 1,

        /// <summary>发放弃(宿主调联网副本控制器的 <see cref="OnlineDungeonFlowController.RequestGiveUpDungeon"/>,即 1/45)。一次收尾至多出现一次。</summary>
        GiveUp = 2,

        /// <summary>选"返回城镇"(宿主调结算控制器的 <see cref="OnlineSettlementController.Choose"/>,与玩家点菜单同一条路,即 1/75)。一次收尾至多出现一次。</summary>
        ChooseReturnToTown = 3,

        /// <summary>收尾完成(或根本不需要收尾、已断线、被强制):宿主现在关连接并退出。原因见 <see cref="OnlineQuitCoordinator.Reason"/>。</summary>
        Done = 4,

        /// <summary>等到总上限仍没收尾完:宿主不再等,关连接并退出。</summary>
        TimedOut = 5,
    }

    /// <summary>一次退出收尾结束的原因(日志与测试用)。</summary>
    public enum OnlineQuitReason
    {
        None = 0,

        /// <summary>退出时不在联网副本、结算或进图握手里(城镇、选角、外壳):不需要先放弃,直接断开。</summary>
        NotNeeded = 1,

        /// <summary>放弃或回城选择已经生效:联网副本控制器回到了空闲。</summary>
        Returned = 2,

        /// <summary>连接已经断了:放弃与回城选择都发不出去,不等。</summary>
        Disconnected = 3,

        /// <summary>收尾期间又触发了一次退出:不再等,立刻走直接断开。</summary>
        Forced = 4,

        /// <summary>等满总上限仍没收尾完。</summary>
        Timeout = 5,
    }

    /// <summary>
    /// 退出收尾要看的一帧联网状态(来自联网副本控制器与结算控制器;没有联网副本控制器就是 <see cref="DungeonPhase"/> 为 null)。
    /// 只有四个量,协调器据此裁决,所以测试可以直接手写快照,不必起控制器。
    /// </summary>
    public readonly struct OnlineQuitSnapshot
    {
        public OnlineQuitSnapshot(bool disconnected, OnlineDungeonFlowPhase? dungeonPhase, bool settlementChoicePending, bool returnToTownEnabled)
        {
            Disconnected = disconnected;
            DungeonPhase = dungeonPhase;
            SettlementChoicePending = settlementChoicePending;
            ReturnToTownEnabled = returnToTownEnabled;
        }

        /// <summary>联网会话已断开(<see cref="OnlineDungeonFlowController.IsDisconnected"/>)。</summary>
        public bool Disconnected { get; }

        /// <summary>联网副本控制器所处阶段;没有联网副本控制器(城镇、选角、外壳,或离线)是 null。</summary>
        public OnlineDungeonFlowPhase? DungeonPhase { get; }

        /// <summary>结算控制器已经有一个选择在途(1/75 已发、或在等服务端回城):不能再选,也绝不重发。</summary>
        public bool SettlementChoicePending { get; }

        /// <summary>结算控制器此刻接受"返回城镇"(菜单就绪或降级菜单、没有在途选择、没被服务端拒绝过;推进 1/72 到 1/74 期间与 1/74 之后的翻牌等待期间是 false)。</summary>
        public bool ReturnToTownEnabled { get; }

        /// <summary>从两个控制器读当前快照(两者都可以为 null)。</summary>
        public static OnlineQuitSnapshot From(OnlineDungeonFlowController dungeon, OnlineSettlementController settlement)
        {
            bool pending = settlement != null && settlement.PendingChoice != SettlementChoice.None;
            bool enabled = settlement != null && settlement.IsChoiceEnabled(SettlementChoice.ReturnToTown);
            return new OnlineQuitSnapshot(
                dungeon != null && dungeon.IsDisconnected,
                dungeon != null ? (OnlineDungeonFlowPhase?)dungeon.Phase : null,
                pending,
                enabled);
        }
    }

    /// <summary>
    /// 联网退出收尾协调器(S-03):在联网副本、结算或进图握手中退出(系统菜单"退出游戏"、Cmd+Q、窗口红叉、编辑器停止播放、无人值守的自动收尾)时,
    /// 先让服务端看到"玩家离开",等控制器回到空闲,再断开连接;不再是直接断 TCP。
    /// <para>
    /// 纯逻辑,不碰引擎:输入是控制器阶段的快照(<see cref="OnlineQuitSnapshot"/>)与毫秒时钟,输出是下一步(<see cref="OnlineQuitStep"/>);
    /// 宿主每帧(含暂停中)调 <see cref="Advance(in OnlineQuitSnapshot, long)"/>,照步骤做事,看到 <see cref="OnlineQuitStep.Done"/> 或 <see cref="OnlineQuitStep.TimedOut"/> 就关连接退出。
    /// </para>
    /// <para>
    /// 每一帧按当前阶段重新裁决,所以阶段变化自然接得上(例如结算里已选重试 → 进图握手 → 进副本 → 再放弃):
    /// 进图握手(Entering)等握手结果,成功进了副本就放弃,失败或取消控制器自己收尾;InDungeon 发放弃(1/45);
    /// GivingUp、StoppingCombatBeforeRelease、ReleasingExclusive 已经在收尾,只等不重发;
    /// HoldingForSettlement、SettlingExit(结算页与结算后菜单)选"返回城镇",推进期间等菜单就绪,已有选择在途就等它完成。
    /// 放弃与回城选择各至多发一次(出了一次就记下,之后不论快照怎样都不再出),绝不重发 1/45 与 1/72 到 1/75。
    /// </para>
    /// <para>
    /// 总上限 <see cref="DefaultTimeoutMs"/> 毫秒,从触发那一刻起算;控制器恰好在上限那一刻回到空闲算完成不算超时;已断线立刻完成;
    /// 收尾期间再触发一次就是强制:立刻完成,宿主走原来的直接断开。本来就不需要收尾(城镇、选角、外壳)的触发一步完成,协调器不进入收尾状态。
    /// 不发 1/3 登出:没有构造器,也没验证过。
    /// </para>
    /// </summary>
    public sealed class OnlineQuitCoordinator
    {
        /// <summary>收尾总上限(毫秒):与联网战斗放弃回城的等待上限(15 秒)同量级,够真服推完整串回城通知;超过就不再等,照样断开。</summary>
        public const long DefaultTimeoutMs = 15000;

        private readonly long _timeoutMs;
        private bool _active;
        private bool _finished;
        private bool _giveUpIssued;
        private bool _chooseIssued;
        private long _startedAtMs;
        private long _elapsedMs;
        private OnlineQuitReason _reason;

        public OnlineQuitCoordinator(long timeoutMs = DefaultTimeoutMs)
        {
            if (timeoutMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timeoutMs), "总上限必须为正");
            }
            _timeoutMs = timeoutMs;
        }

        /// <summary>总上限(毫秒)。</summary>
        public long TimeoutMs => _timeoutMs;

        /// <summary>收尾进行中:已经开始、还没结束。宿主据此冻结输入、解除暂停、叠"正在退出…"。</summary>
        public bool Active => _active;

        /// <summary>一次收尾已经走完(完成、超时或被强制)。之后再触发退出一律放行。</summary>
        public bool Finished => _finished;

        /// <summary>最近一次裁决的原因:不需要收尾时是 <see cref="OnlineQuitReason.NotNeeded"/> 或 <see cref="OnlineQuitReason.Disconnected"/>;收尾结束后是它的原因;收尾进行中是 None。</summary>
        public OnlineQuitReason Reason => _reason;

        /// <summary>这次收尾已经出过放弃(1/45)这一步。</summary>
        public bool GiveUpIssued => _giveUpIssued;

        /// <summary>这次收尾已经出过"选返回城镇"这一步。</summary>
        public bool ChooseIssued => _chooseIssued;

        /// <summary>触发那一刻的时钟(毫秒);没开始是 0。</summary>
        public long StartedAtMs => _startedAtMs;

        /// <summary>从触发到最近一次裁决过了多久(毫秒);收尾结束后定格。</summary>
        public long ElapsedMs => _elapsedMs;

        /// <summary>这一步意味着宿主现在就该关连接退出(<see cref="OnlineQuitStep.Done"/> 与 <see cref="OnlineQuitStep.TimedOut"/>)。</summary>
        public static bool IsTerminal(OnlineQuitStep step)
        {
            return step == OnlineQuitStep.Done || step == OnlineQuitStep.TimedOut;
        }

        /// <summary>
        /// 退出被触发了。<list type="bullet">
        /// <item><description>已经收尾完毕:返回 <see cref="OnlineQuitStep.Done"/>(放行,幂等)。</description></item>
        /// <item><description>收尾进行中:这是第二次触发,强制,返回 <see cref="OnlineQuitStep.Done"/>(原因 <see cref="OnlineQuitReason.Forced"/>)。</description></item>
        /// <item><description>不在联网副本、结算、进图握手里(控制器空闲或不存在):返回 <see cref="OnlineQuitStep.Done"/>(原因 NotNeeded),不进入收尾状态。</description></item>
        /// <item><description>在那些阶段里但已断线:返回 <see cref="OnlineQuitStep.Done"/>(原因 Disconnected),不进入收尾状态。</description></item>
        /// <item><description>否则开始收尾,返回第一步(<see cref="OnlineQuitStep.GiveUp"/>、<see cref="OnlineQuitStep.ChooseReturnToTown"/> 或 <see cref="OnlineQuitStep.Wait"/>)。</description></item>
        /// </list>
        /// </summary>
        public OnlineQuitStep Request(in OnlineQuitSnapshot snapshot, long nowMs)
        {
            if (_finished)
            {
                return OnlineQuitStep.Done;
            }
            if (_active)
            {
                _elapsedMs = ElapsedAt(nowMs);
                return Finish(OnlineQuitReason.Forced, OnlineQuitStep.Done);
            }
            if (!NeedsWindDown(snapshot))
            {
                _reason = OnlineQuitReason.NotNeeded;
                return OnlineQuitStep.Done;
            }
            if (snapshot.Disconnected)
            {
                _reason = OnlineQuitReason.Disconnected;
                return OnlineQuitStep.Done;
            }
            _active = true;
            _startedAtMs = nowMs;
            _elapsedMs = 0;
            _reason = OnlineQuitReason.None;
            return Evaluate(snapshot, nowMs);
        }

        /// <summary>宿主每帧调一次(暂停中也要调):按当前快照给出下一步。没在收尾里返回 <see cref="OnlineQuitStep.None"/>。</summary>
        public OnlineQuitStep Advance(in OnlineQuitSnapshot snapshot, long nowMs)
        {
            return _active ? Evaluate(snapshot, nowMs) : OnlineQuitStep.None;
        }

        /// <summary>同 <see cref="Request(in OnlineQuitSnapshot, long)"/>,快照从两个控制器读,出了放弃或回城选择这一步就直接让控制器执行。</summary>
        public OnlineQuitStep Request(OnlineDungeonFlowController dungeon, OnlineSettlementController settlement, long nowMs)
        {
            OnlineQuitStep step = Request(OnlineQuitSnapshot.From(dungeon, settlement), nowMs);
            Execute(step, dungeon, settlement);
            return step;
        }

        /// <summary>同 <see cref="Advance(in OnlineQuitSnapshot, long)"/>,快照从两个控制器读,出了放弃或回城选择这一步就直接让控制器执行。</summary>
        public OnlineQuitStep Advance(OnlineDungeonFlowController dungeon, OnlineSettlementController settlement, long nowMs)
        {
            OnlineQuitStep step = Advance(OnlineQuitSnapshot.From(dungeon, settlement), nowMs);
            Execute(step, dungeon, settlement);
            return step;
        }

        /// <summary>
        /// 执行一步:<see cref="OnlineQuitStep.GiveUp"/> 调联网副本控制器的放弃,<see cref="OnlineQuitStep.ChooseReturnToTown"/> 让结算控制器选返回城镇;其余什么也不做。
        /// 控制器自己保证只有在 InDungeon、菜单就绪时才真发命令,多调也不会重发。
        /// </summary>
        public static void Execute(OnlineQuitStep step, OnlineDungeonFlowController dungeon, OnlineSettlementController settlement)
        {
            switch (step)
            {
                case OnlineQuitStep.GiveUp:
                    dungeon?.RequestGiveUpDungeon();
                    break;
                case OnlineQuitStep.ChooseReturnToTown:
                    settlement?.Choose(SettlementChoice.ReturnToTown);
                    break;
            }
        }

        /// <summary>要不要先收尾:联网副本控制器存在、且不在空闲(进图握手、副本里、放弃回城中、结算里)。</summary>
        private static bool NeedsWindDown(in OnlineQuitSnapshot snapshot)
        {
            return snapshot.DungeonPhase.HasValue && snapshot.DungeonPhase.Value != OnlineDungeonFlowPhase.Idle;
        }

        private long ElapsedAt(long nowMs)
        {
            long elapsed = nowMs - _startedAtMs;
            return elapsed < 0 ? 0 : elapsed;
        }

        private OnlineQuitStep Evaluate(in OnlineQuitSnapshot snapshot, long nowMs)
        {
            _elapsedMs = ElapsedAt(nowMs);
            if (snapshot.Disconnected)
            {
                return Finish(OnlineQuitReason.Disconnected, OnlineQuitStep.Done);
            }
            if (!NeedsWindDown(snapshot))
            {
                return Finish(OnlineQuitReason.Returned, OnlineQuitStep.Done);   // 控制器回到空闲(或已经没了):放弃与回城都已生效
            }
            if (_elapsedMs >= _timeoutMs)
            {
                return Finish(OnlineQuitReason.Timeout, OnlineQuitStep.TimedOut);
            }
            switch (snapshot.DungeonPhase.Value)
            {
                case OnlineDungeonFlowPhase.InDungeon:
                    if (!_giveUpIssued)
                    {
                        _giveUpIssued = true;
                        return OnlineQuitStep.GiveUp;
                    }
                    return OnlineQuitStep.Wait;

                case OnlineDungeonFlowPhase.HoldingForSettlement:
                case OnlineDungeonFlowPhase.SettlingExit:
                    if (!_chooseIssued && !snapshot.SettlementChoicePending && snapshot.ReturnToTownEnabled)
                    {
                        _chooseIssued = true;
                        return OnlineQuitStep.ChooseReturnToTown;
                    }
                    return OnlineQuitStep.Wait;

                default:
                    // Entering(等握手结果:成功进了副本再放弃,失败或取消控制器自己收尾)与
                    // GivingUp、StoppingCombatBeforeRelease、ReleasingExclusive(已经在收尾):只等,不重发。
                    return OnlineQuitStep.Wait;
            }
        }

        private OnlineQuitStep Finish(OnlineQuitReason reason, OnlineQuitStep step)
        {
            _active = false;
            _finished = true;
            _reason = reason;
            return step;
        }
    }

    /// <summary>
    /// 退出收尾的日志行(阶段名 <c>quit</c>,不在端到端脚本要求的阶段清单里,也不带 <c>event=fail</c> 与 <c>result=</c>):
    /// 只有来源、阶段名、原因与毫秒数,不含账号、地址、角色名、坐标或任何配置值。
    /// 城镇、选角、外壳里的退出(不需要收尾)不写这些行,端到端成功路径的日志不变。
    /// </summary>
    public static class OnlineQuitLog
    {
        public const string Prefix = "DNF_ONLINE stage=quit";

        /// <summary>开始收尾:触发来源(menu、window、auto、quitafter,见 <see cref="OnlineQuitDriver"/>)与触发那一刻联网副本控制器所处阶段。</summary>
        public static string Begin(string source, OnlineDungeonFlowPhase? phase)
        {
            return Prefix + " event=begin source=" + Token(source) + " phase=" + (phase.HasValue ? phase.Value.ToString() : "None");
        }

        /// <summary>出了放弃那一步。</summary>
        public static string GiveUp()
        {
            return Prefix + " event=giveup";
        }

        /// <summary>出了"选返回城镇"那一步。</summary>
        public static string ChooseReturnToTown()
        {
            return Prefix + " event=choose choice=ReturnToTown";
        }

        /// <summary>某一步对应的日志行;不是放弃或选回城的步骤返回 null(不写日志)。</summary>
        public static string ForStep(OnlineQuitStep step)
        {
            switch (step)
            {
                case OnlineQuitStep.GiveUp:
                    return GiveUp();
                case OnlineQuitStep.ChooseReturnToTown:
                    return ChooseReturnToTown();
                default:
                    return null;
            }
        }

        /// <summary>收尾结束:原因与从触发起过了多少毫秒。</summary>
        public static string Done(OnlineQuitReason reason, long elapsedMs)
        {
            return Prefix + " event=done reason=" + ReasonToken(reason) + " elapsedMs=" + elapsedMs.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 宿主推进收尾时捕获到异常:只写异常的类型名(不写消息,消息里可能带路径),随后宿主放弃等待、直接退出。
        /// 不是 <c>event=fail</c>,端到端脚本不会把它当成失败。
        /// </summary>
        public static string Error(string kind)
        {
            return Prefix + " event=error kind=" + Token(kind);
        }

        /// <summary>原因的日志写法。</summary>
        public static string ReasonToken(OnlineQuitReason reason)
        {
            switch (reason)
            {
                case OnlineQuitReason.NotNeeded:
                    return "not_needed";
                case OnlineQuitReason.Returned:
                    return "returned";
                case OnlineQuitReason.Disconnected:
                    return "disconnected";
                case OnlineQuitReason.Forced:
                    return "forced";
                case OnlineQuitReason.Timeout:
                    return "timeout";
                default:
                    return "none";
            }
        }

        private static string Token(string value) => string.IsNullOrEmpty(value) ? "unknown" : value;
    }

    /// <summary>
    /// 退出收尾期间宿主要守住的几条规矩,抽成纯函数以便测试:输入冻结、解除暂停、吃掉输入事件。
    /// 宿主只在收尾进行中(<see cref="OnlineQuitCoordinator.Active"/>)才改动这些;离线、城镇里的退出不经这里。
    /// </summary>
    public static class OnlineQuitGate
    {
        /// <summary>收尾期间主角不再受操作、不再开菜单。</summary>
        public static bool FreezesInput(bool quitActive)
        {
            return quitActive;
        }

        /// <summary>
        /// 收尾期间游戏若暂停着(空格、菜单、背包开着都会暂停)就要解除:StepFlow 里推进联网控制器的几处在暂停时不跑,
        /// 暂停着就永远等不到放弃或回城完成。
        /// </summary>
        public static bool ShouldReleasePause(bool quitActive, bool paused)
        {
            return quitActive && paused;
        }

        /// <summary>收尾期间 OnGUI 里的键盘、鼠标、滚轮事件都吃掉,不再交给输入处理。</summary>
        public static bool ShouldConsumeEvent(bool quitActive, bool isKey, bool isMouse, bool isScrollWheel)
        {
            return quitActive && (isKey || isMouse || isScrollWheel);
        }
    }
}
