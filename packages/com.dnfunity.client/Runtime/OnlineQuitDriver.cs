using System;

namespace Dnf.Client
{
    /// <summary>
    /// 联网退出收尾的宿主侧粘合(S-03,不碰引擎):谁触发、触发后每帧做什么、日志写什么、哪一刻真正退出、退出码是多少,都在这里(有测试);
    /// 宿主 <c>TownDemo</c> 只留引擎的活:接 <c>Application.wantsToQuit</c>、冻结输入、解除暂停、叠"正在退出…"、吃掉输入事件,
    /// 以及收尾完成后走原来的直接断开(<c>PrepareOnlineDungeonForQuit</c> + <c>QuitOnlineAware</c>)。
    /// <para>
    /// 三类触发:<list type="bullet">
    /// <item><description><see cref="TryBegin"/>:程序触发(系统菜单"退出游戏"、无人值守的自动收尾、<c>-dnfquitafter</c> 到点)。收尾进行中再来一次只是继续等,不算强制
    /// (菜单的退出标志是粘性的,收尾期间每帧都会再来);已经收尾过就不再接管。</description></item>
    /// <item><description><see cref="AllowWindowQuit"/>:人触发(Cmd+Q、窗口红叉、编辑器停止播放,宿主挂在 <c>Application.wantsToQuit</c> 上),返回要不要放行 Unity 的退出。
    /// 收尾进行中再来一次就是强制:立刻放行,宿主走原来的直接断开。</description></item>
    /// <item><description><see cref="Pump"/>:宿主每帧一次(含暂停中),收尾刚结束(完成、超时)的那一帧返回 true,宿主这时关连接退出,之后不再返回 true。</description></item>
    /// </list>
    /// 控制器、时钟与日志都从构造参数来,所以测试可以喂手写的快照与逻辑时钟,宿主喂真的控制器与墙钟。
    /// </para>
    /// <para>
    /// 退出码:各来源传各自的码(菜单与窗口是 0,自动收尾带驱动器的码);收尾期间多个来源先后到时取第一个非 0 的码,失败码不会被后到的 0 盖掉。
    /// 强制放行时由 Unity 自己退出,码是默认的 0。
    /// </para>
    /// </summary>
    public sealed class OnlineQuitDriver
    {
        /// <summary>系统菜单里选了"退出游戏"。</summary>
        public const string SourceMenu = "menu";

        /// <summary>Cmd+Q、窗口红叉、编辑器停止播放(Unity 的 <c>wantsToQuit</c>)。</summary>
        public const string SourceWindow = "window";

        /// <summary>无人值守的联网自动驱动器走完(<c>FinishOnlineAuto</c>)。</summary>
        public const string SourceAuto = "auto";

        /// <summary><c>-dnfquitafter</c> 与 <c>-dnfquitaftersim</c> 到点。</summary>
        public const string SourceQuitAfter = "quitafter";

        private readonly OnlineQuitCoordinator _coordinator;
        private readonly Func<OnlineQuitSnapshot> _snapshot;
        private readonly Action<OnlineQuitStep> _execute;
        private readonly Func<long> _clock;
        private readonly Action<string> _log;
        private int _exitCode;

        /// <param name="snapshot">读当前联网状态(宿主:<see cref="OnlineQuitSnapshot.From"/>)。</param>
        /// <param name="execute">执行放弃或选回城这一步(宿主:<see cref="OnlineQuitCoordinator.Execute"/>)。</param>
        /// <param name="clock">毫秒时钟(宿主:墙钟,暂停时也走)。</param>
        /// <param name="log">写一行日志(宿主:<c>Debug.Log</c>)。</param>
        /// <param name="timeoutMs">收尾总上限,缺省 <see cref="OnlineQuitCoordinator.DefaultTimeoutMs"/>。</param>
        public OnlineQuitDriver(
            Func<OnlineQuitSnapshot> snapshot,
            Action<OnlineQuitStep> execute,
            Func<long> clock,
            Action<string> log,
            long timeoutMs = OnlineQuitCoordinator.DefaultTimeoutMs)
        {
            _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _coordinator = new OnlineQuitCoordinator(timeoutMs);
        }

        /// <summary>收尾进行中:宿主据此冻结输入、解除暂停、叠"正在退出…"、吃掉输入事件。</summary>
        public bool Active => _coordinator.Active;

        /// <summary>一次收尾已经走完(完成、超时或被强制):之后再触发退出一律放行。</summary>
        public bool Finished => _coordinator.Finished;

        /// <summary>收尾完成后宿主用的退出码(第一个非 0 的来源码,没有就是 0)。</summary>
        public int ExitCode => _exitCode;

        /// <summary>最近一次收尾结束的原因(日志与测试用)。</summary>
        public OnlineQuitReason Reason => _coordinator.Reason;

        /// <summary>
        /// 程序触发退出。返回 true:收尾进行中(这一次刚开始,或早就开始了),宿主这一次先别退出,等 <see cref="Pump"/> 说结束;
        /// 返回 false:不需要收尾(不在联网副本、结算、进图握手里,或已断线),或收尾早已走完,宿主照原来的直接退出走。
        /// 开始时写 begin 行与第一步的行,不需要收尾时什么也不写。
        /// </summary>
        public bool TryBegin(string source, int exitCode)
        {
            if (_coordinator.Finished)
            {
                return false;
            }
            if (_coordinator.Active)
            {
                NoteExitCode(exitCode);
                return true;
            }
            OnlineQuitSnapshot snapshot = _snapshot();
            OnlineQuitStep step = _coordinator.Request(snapshot, _clock());
            if (!_coordinator.Active)
            {
                return false;
            }
            NoteExitCode(exitCode);
            _log(OnlineQuitLog.Begin(source, snapshot.DungeonPhase));
            Act(step);
            return true;
        }

        /// <summary>
        /// 人触发退出(宿主在 <c>Application.wantsToQuit</c> 里调)。返回 true:放行 Unity 的退出;返回 false:取消这次退出,收尾刚开始。
        /// 已经收尾过:放行。收尾进行中:第二次触发,强制,写 done 行(原因 forced)并放行。否则试着开始(来源 <see cref="SourceWindow"/>),不需要收尾就放行。
        /// </summary>
        public bool AllowWindowQuit()
        {
            if (_coordinator.Finished)
            {
                return true;
            }
            if (_coordinator.Active)
            {
                Force();
                return true;
            }
            return !TryBegin(SourceWindow, 0);
        }

        /// <summary>
        /// 宿主每帧一次(暂停中也要调):推进一步。收尾刚结束(控制器回到空闲、已断线或到了总上限)的这一次返回 true 并写 done 行,宿主这时关连接退出;
        /// 没在收尾里、或还要等,返回 false。
        /// </summary>
        public bool Pump()
        {
            if (!_coordinator.Active)
            {
                return false;
            }
            OnlineQuitStep step = _coordinator.Advance(_snapshot(), _clock());
            Act(step);
            if (!OnlineQuitCoordinator.IsTerminal(step))
            {
                return false;
            }
            _log(OnlineQuitLog.Done(_coordinator.Reason, _coordinator.ElapsedMs));
            return true;
        }

        /// <summary>
        /// 收尾推进中出了意外(宿主捕获到异常):不再等,按强制结束并写 done 行,之后的退出一律放行。没在收尾里什么也不做。
        /// </summary>
        public void Abandon()
        {
            if (!_coordinator.Active)
            {
                return;
            }
            Force();
        }

        /// <summary>收尾进行中再触发一次:协调器按强制结束,不读联网状态(出了意外时也要走得通)。</summary>
        private void Force()
        {
            _coordinator.Request(default(OnlineQuitSnapshot), _clock());
            _log(OnlineQuitLog.Done(_coordinator.Reason, _coordinator.ElapsedMs));
        }

        /// <summary>放弃与选回城这两步交给宿主执行并写一行日志;等待与终止步骤什么也不做。</summary>
        private void Act(OnlineQuitStep step)
        {
            string line = OnlineQuitLog.ForStep(step);
            if (line == null)
            {
                return;
            }
            _execute(step);
            _log(line);
        }

        private void NoteExitCode(int exitCode)
        {
            if (_exitCode == 0)
            {
                _exitCode = exitCode;
            }
        }
    }
}
