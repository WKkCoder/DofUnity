using System;
using System.Collections.Generic;

namespace Dnf.Client
{
    /// <summary>截图核心给宿主的结论:这一刻该做什么。</summary>
    public enum DevShotAction
    {
        /// <summary>什么也不做。</summary>
        None = 0,

        /// <summary>截一张,文件名与阶段标签在 <see cref="DevShotDecision"/> 里。</summary>
        Capture,

        /// <summary>刚到上限,只打一行 <see cref="DevShotLog.LimitLine"/>(同一种上限整个运行只报一次,之后是 <see cref="None"/>)。</summary>
        Limit,
    }

    /// <summary>一次判定的结果。<c>default</c> 就是"什么也不做"。</summary>
    public readonly struct DevShotDecision
    {
        public DevShotDecision(DevShotAction action, string fileName, string stageLabel, bool isAuto)
        {
            Action = action;
            FileName = fileName;
            StageLabel = stageLabel;
            IsAuto = isAuto;
        }

        public DevShotAction Action { get; }

        /// <summary>要写的文件名(不含目录);只有 <see cref="DevShotAction.Capture"/> 时有值。</summary>
        public string FileName { get; }

        /// <summary>这张图的阶段标签(已清洗);只有 <see cref="DevShotAction.Capture"/> 时有值。</summary>
        public string StageLabel { get; }

        /// <summary>是不是自动截图触发的。</summary>
        public bool IsAuto { get; }
    }

    /// <summary>
    /// 一次运行里的截图配额:总数最多 <see cref="MaxTotal"/> 张(手动加自动),其中自动的最多 <see cref="MaxAuto"/> 张。
    /// 序号就是"这是本次运行第几张",从 1 起。
    /// </summary>
    public sealed class DevShotBudget
    {
        /// <summary>每次运行手动加自动的总上限。</summary>
        public const int MaxTotal = 300;

        /// <summary>每次运行自动截图的上限。</summary>
        public const int MaxAuto = 100;

        /// <summary>已经占用的张数(手动加自动)。</summary>
        public int Total { get; private set; }

        /// <summary>已经占用的自动张数。</summary>
        public int AutoCount { get; private set; }

        /// <summary>
        /// 申请一张的配额。总数或(自动时)自动数已到上限就返回 false 且不占用;成功时 <paramref name="serial"/> 是这张的序号(1 起)。
        /// </summary>
        public bool TryReserve(bool auto, out int serial)
        {
            serial = 0;
            if (Total >= MaxTotal)
            {
                return false;
            }
            if (auto && AutoCount >= MaxAuto)
            {
                return false;
            }
            Total++;
            if (auto)
            {
                AutoCount++;
            }
            serial = Total;
            return true;
        }
    }

    /// <summary>
    /// 自动截图的"新阶段"判定与频控。时间用毫秒单调时钟(宿主给)。规则:
    /// 最新阶段与"上一张自动截图的阶段"不同 = 新阶段,从第一次观察到起等 <see cref="SettleDelayMs"/> 毫秒再拍(等界面画出来);
    /// 同一个阶段标签距它上一张自动截图不足 <see cref="SameLabelWindowMs"/> 毫秒就不拍(阶段来回抖动时不刷屏),等窗口过去再拍;
    /// 等待期间阶段又变了就重新计时,变回已经拍过的阶段就取消等待;还没见过任何阶段(<c>null</c>)不拍。
    /// 另有可选的定时截图(<see cref="PollPeriodic"/>):间隔由构造参数给,0 就是不开。
    /// </summary>
    public sealed class DevShotAutoPlanner
    {
        /// <summary>新阶段出现后等多久再拍(毫秒)。</summary>
        public const long SettleDelayMs = 500;

        /// <summary>同一个阶段标签两张自动截图之间至少隔多久(毫秒)。</summary>
        public const long SameLabelWindowMs = 2000;

        private readonly Dictionary<string, long> _lastShotAtMs = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly long _periodicMs;
        private string _lastShotStage;
        private string _pendingStage;
        private long _pendingSinceMs;
        private bool _periodicArmed;
        private long _periodicSinceMs;

        public DevShotAutoPlanner()
            : this(0)
        {
        }

        /// <param name="periodicMs">定时截图的间隔(毫秒);0 或负数表示不开定时。</param>
        public DevShotAutoPlanner(long periodicMs)
        {
            _periodicMs = periodicMs > 0 ? periodicMs : 0;
        }

        /// <summary>
        /// 每帧问一次:以 <paramref name="stage"/> 为最新阶段、<paramref name="nowMs"/> 为现在,该不该拍。
        /// 返回 true 后宿主占到配额再对同一个阶段调 <see cref="Commit"/>;没占到就不要调(之后也不会再问)。
        /// </summary>
        public bool Poll(string stage, long nowMs)
        {
            if (stage == null)
            {
                return false;
            }
            if (string.Equals(stage, _lastShotStage, StringComparison.Ordinal))
            {
                _pendingStage = null;
                return false;
            }
            if (!string.Equals(stage, _pendingStage, StringComparison.Ordinal))
            {
                _pendingStage = stage;
                _pendingSinceMs = nowMs;
                return false;
            }
            if (nowMs - _pendingSinceMs < SettleDelayMs)
            {
                return false;
            }
            if (_lastShotAtMs.TryGetValue(stage, out long lastMs) && nowMs - lastMs < SameLabelWindowMs)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 定时截图:开了定时(间隔大于 0)、已经见过阶段,且距"定时器起点"满一个间隔才返回 true。
        /// 起点是第一次见到阶段的那一刻;之后每次 <see cref="Commit"/>(新阶段截图或定时截图)都重新起算,所以定时截图不会紧挨着阶段截图,
        /// 也不受"同标签 2 秒窗口"约束(用户明确要的就是每隔这么久一张)。同样,返回 true 后宿主占到配额再调 <see cref="Commit"/>。
        /// </summary>
        public bool PollPeriodic(string stage, long nowMs)
        {
            if (_periodicMs <= 0 || stage == null)
            {
                return false;
            }
            if (!_periodicArmed)
            {
                _periodicArmed = true;
                _periodicSinceMs = nowMs;
                return false;
            }
            return nowMs - _periodicSinceMs >= _periodicMs;
        }

        /// <summary>记下"在 <paramref name="nowMs"/> 对阶段 <paramref name="stage"/> 拍了一张自动截图"(也重新起算定时)。</summary>
        public void Commit(string stage, long nowMs)
        {
            if (stage == null)
            {
                return;
            }
            _lastShotStage = stage;
            _lastShotAtMs[stage] = nowMs;           // 等待中的标记不用清:下一次 Poll 发现阶段等于"上一张的阶段"时会清掉
            _periodicArmed = true;
            _periodicSinceMs = nowMs;
        }
    }

    /// <summary>
    /// 窗口内截图的核心:持有最新阶段、配额与自动判定,把"按了键"和"每帧轮询"翻成 <see cref="DevShotDecision"/>。
    /// 不碰引擎(时间由宿主给),所以能单测;宿主(DevShotCapture)只负责读键、等帧尾、抓屏、编码、写盘、打日志。
    /// <see cref="ObserveLogLine"/> 可以在任意线程调(日志回调线程),另外两个只在主线程调。
    /// </summary>
    public sealed class DevShotCore
    {
        private readonly bool _auto;
        private readonly DevShotBudget _budget = new DevShotBudget();
        private readonly DevShotAutoPlanner _planner;
        private volatile string _stage;
        private bool _autoStopped;
        private bool _totalLimitReported;

        public DevShotCore(bool auto)
            : this(auto, 0)
        {
        }

        /// <param name="everySeconds">定时截图的间隔(秒);0 表示不开定时(只有 <paramref name="auto"/> 为 true 时才会自动拍)。</param>
        public DevShotCore(bool auto, int everySeconds)
        {
            _auto = auto;
            _planner = new DevShotAutoPlanner(everySeconds > 0 ? everySeconds * 1000L : 0L);
        }

        /// <summary>当前阶段标签:最近一条带 <c>stage=</c> 的联网日志里的值;还没见过就是 <see cref="DevShotNames.AppLabel"/>。</summary>
        public string StageLabel
        {
            get { return _stage ?? DevShotNames.AppLabel; }
        }

        /// <summary>已占用的总张数(手动加自动)。</summary>
        public int Taken
        {
            get { return _budget.Total; }
        }

        /// <summary>已占用的自动张数。</summary>
        public int AutoTaken
        {
            get { return _budget.AutoCount; }
        }

        /// <summary>看一行日志:是带 <c>stage=</c> 的联网行就更新最新阶段,别的行一律不动它。线程安全(只写一个引用)。</summary>
        public void ObserveLogLine(string line)
        {
            if (DevShotNames.TryExtractStage(line, out string label))
            {
                _stage = label;
            }
        }

        /// <summary>
        /// 按了截图键。配额够就给出 <see cref="DevShotAction.Capture"/>;总数到上限时第一次给 <see cref="DevShotAction.Limit"/>(打一行),
        /// 之后再按都当没按(什么也不做,不再打日志)。
        /// </summary>
        public DevShotDecision RequestManual(DateTime now)
        {
            if (!_budget.TryReserve(false, out int serial))
            {
                return ReportTotalLimitOnce(false);
            }
            string label = StageLabel;
            return new DevShotDecision(DevShotAction.Capture, DevShotNames.FileName(serial, label, now), label, false);
        }

        /// <summary>
        /// 每帧轮询自动截图。没开自动、没到点、或已经因为上限停掉都返回"什么也不做";
        /// 到点但配额用完时从此停止自动,并(这一种上限还没报过的话)返回一次 <see cref="DevShotAction.Limit"/>。
        /// </summary>
        public DevShotDecision PollAuto(long nowMs, DateTime now)
        {
            if (!_auto || _autoStopped)
            {
                return default;
            }
            string stage = _stage;
            if (!_planner.Poll(stage, nowMs) && !_planner.PollPeriodic(stage, nowMs))
            {
                return default;
            }
            if (!_budget.TryReserve(true, out int serial))
            {
                _autoStopped = true;
                if (_budget.Total >= DevShotBudget.MaxTotal)
                {
                    return ReportTotalLimitOnce(true);                      // 总数用完:和手动共用同一次报告
                }
                return new DevShotDecision(DevShotAction.Limit, null, null, true);   // 自动数用完:停自动后不会再走到这里,只报这一次
            }
            _planner.Commit(stage, nowMs);
            return new DevShotDecision(DevShotAction.Capture, DevShotNames.FileName(serial, stage, now), stage, true);
        }

        /// <summary>总数上限的报告整个运行只给一次(手动与自动共用),之后一律当什么也没发生。</summary>
        private DevShotDecision ReportTotalLimitOnce(bool isAuto)
        {
            if (_totalLimitReported)
            {
                return default;
            }
            _totalLimitReported = true;
            return new DevShotDecision(DevShotAction.Limit, null, null, isAuto);
        }
    }
}
