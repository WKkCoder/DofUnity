using System;

namespace Dnf.Play
{
    /// <summary>
    /// 宿主对"服务端是否把本用户放在副本里"的信念。只由宿主自己的观察推出,不读服务端状态:
    /// 服务端的 1/45(放弃回城)只在用户处在副本态时受理,别的状态下静默忽略,所以宿主在每一条"本端决定离开"的路径上
    /// 都要先弄清"服务端可能还把我放在副本里吗",再决定发不发 1/45、等多久、等不到怎么收场。
    /// </summary>
    public enum ServerDungeonBelief
    {
        /// <summary>服务端不会把用户放在副本里:这一局还没发过 1/15、1/15 被服务端明确拒绝,或已确认回城。</summary>
        None = 0,

        /// <summary>
        /// 1/15 已发出而结果未知:超时有两种成因(服务端没收到处理,或受理了但回包丢了),宿主分不出。
        /// 发 1/15 的那一刻就置它;被服务端明确拒绝才退回 <see cref="None"/>。
        /// </summary>
        Maybe = 1,

        /// <summary>收到过 0/27 及之后的进图通知(或进图成功):服务端已经把用户放进了副本。1/16 被拒也是它(0/27 已到)。</summary>
        In = 2,
    }

    /// <summary>"本端决定离开副本"的来源;决定等待窗口。退出游戏走自己的预算(<c>OnlineQuitCoordinator</c>),不在这张表里。</summary>
    public enum DungeonLeaveOrigin
    {
        /// <summary>玩家在系统菜单里点了"放弃回城":窗口就是战斗跑器的放弃上限(缺省 15 秒)。</summary>
        UserGiveUp = 0,

        /// <summary>宿主自己中止(进图失败、起始房造不出、换房出错、战斗跑器收场……):取短窗口。</summary>
        AutoAbort = 1,

        /// <summary>结算菜单里 1/75 没回应、被拒或发不出去之后的回退:取短窗口。</summary>
        SettlementFallback = 2,
    }

    /// <summary>一次离开要不要发命令。</summary>
    public enum DungeonLeaveAction
    {
        /// <summary>连接已断:不发任何命令,走既有的断线收场(服务端靠断线清理)。</summary>
        DisconnectEnding = 0,

        /// <summary>信念为 <see cref="ServerDungeonBelief.None"/>:不发 1/45,直接落点。</summary>
        LandDirectly = 1,

        /// <summary>发一次 1/45(绝不重发),在窗口内等回城判据。</summary>
        SendAndAwait = 2,
    }

    /// <summary>窗口到点还没等到回城判据时怎么办(只对 <see cref="DungeonLeaveAction.SendAndAwait"/> 有意义)。</summary>
    public enum DungeonLeaveTimeoutAction
    {
        /// <summary>不适用(没发命令)。</summary>
        NotApplicable = 0,

        /// <summary>
        /// 信念 <see cref="ServerDungeonBelief.Maybe"/>:当作"服务端本来就不在副本里"(1/45 在非副本态被静默忽略,永远等不到回包),
        /// 正常落点,<b>不弹"超时"提示、也不算失败</b>。
        /// </summary>
        LandAsNotInDungeon = 1,

        /// <summary>信念 <see cref="ServerDungeonBelief.In"/>:真异常,不在本地假装已回城——关连接、回登录页并提示。</summary>
        Unconfirmed = 2,
    }

    /// <summary>一次离开最终怎么收场。</summary>
    public enum DungeonLeaveEnding
    {
        /// <summary>断线收场(连接已断,既有的回登录页流程)。</summary>
        Disconnect = 0,

        /// <summary>正常落点(进图失败回选图、中止或放弃回城镇)。</summary>
        Land = 1,

        /// <summary>未确认收场:关连接、回登录页、提示"服务端未确认离开副本"。</summary>
        Unconfirmed = 2,
    }

    /// <summary>两个等待窗口。<see cref="UserGiveUp"/> 通常取自战斗跑器的放弃上限,<see cref="Short"/> 是自动中止与结算回退用的短窗口(测试里注入很小的值)。</summary>
    public readonly struct DungeonLeaveWindows
    {
        /// <summary>用户放弃的缺省窗口(与 <c>OnlineDungeonCombatOptions.GiveUpTimeout</c> 的缺省一致)。</summary>
        public static readonly TimeSpan DefaultUserGiveUp = TimeSpan.FromSeconds(15);

        /// <summary>自动中止与结算回退的缺省短窗口(真服实测 1/45 之后 0.1 秒内回城串到齐,E-476/E-479;留足余量)。</summary>
        public static readonly TimeSpan DefaultShort = TimeSpan.FromSeconds(5);

        public DungeonLeaveWindows(TimeSpan userGiveUp, TimeSpan shortWindow)
        {
            UserGiveUp = userGiveUp;
            Short = shortWindow;
        }

        /// <summary>两个缺省值。</summary>
        public static DungeonLeaveWindows Default => new DungeonLeaveWindows(DefaultUserGiveUp, DefaultShort);

        public TimeSpan UserGiveUp { get; }

        public TimeSpan Short { get; }
    }

    /// <summary>
    /// 统一离开副本过程的决策(纯函数,不碰网络与时钟):输入"信念、连接是否还活着、来源",输出"发不发 1/45、等多久、等不到怎么办"。
    /// 宿主里所有"本端决定离开"的路径(玩家放弃、进图失败、起始房造不出、房间或战斗中止、结算回退)都先过这里,不再各走各的。
    /// <list type="table">
    /// <item><term>连接已断(任何信念)</term><description>不发任何命令,断线收场,日志 <c>confirmed=na</c></description></item>
    /// <item><term>None + 活着</term><description>不发 1/45,直接落点,<c>confirmed=na</c></description></item>
    /// <item><term>Maybe + 活着</term><description>发一次;短窗口;确认 → 落点(<c>confirmed=true</c>);超时 → 当"本来就不在副本"落点(<c>confirmed=false</c>,无提示、非失败)</description></item>
    /// <item><term>In + 活着</term><description>发一次;<see cref="DungeonLeaveOrigin.UserGiveUp"/> 取放弃窗口,其余取短窗口;确认 → 落点;超时 → 未确认收场(<c>confirmed=false</c>)</description></item>
    /// </list>
    /// </summary>
    public readonly struct DungeonLeavePlan
    {
        private DungeonLeavePlan(ServerDungeonBelief belief, DungeonLeaveOrigin origin, DungeonLeaveAction action, TimeSpan window, DungeonLeaveTimeoutAction onTimeout)
        {
            Belief = belief;
            Origin = origin;
            Action = action;
            Window = window;
            OnTimeout = onTimeout;
        }

        /// <summary>决策时的信念(日志 <c>belief=</c> 字段用它)。</summary>
        public ServerDungeonBelief Belief { get; }

        public DungeonLeaveOrigin Origin { get; }

        public DungeonLeaveAction Action { get; }

        /// <summary>等回城判据的窗口;不发命令时为零。</summary>
        public TimeSpan Window { get; }

        public DungeonLeaveTimeoutAction OnTimeout { get; }

        /// <summary>要不要发 1/45。</summary>
        public bool Sends => Action == DungeonLeaveAction.SendAndAwait;

        /// <summary>用缺省窗口(15 秒 / 5 秒)决策。</summary>
        public static DungeonLeavePlan Decide(ServerDungeonBelief belief, bool connectionAlive, DungeonLeaveOrigin origin)
        {
            return Decide(belief, connectionAlive, origin, DungeonLeaveWindows.Default);
        }

        public static DungeonLeavePlan Decide(ServerDungeonBelief belief, bool connectionAlive, DungeonLeaveOrigin origin, DungeonLeaveWindows windows)
        {
            if (!connectionAlive)
            {
                return new DungeonLeavePlan(belief, origin, DungeonLeaveAction.DisconnectEnding, TimeSpan.Zero, DungeonLeaveTimeoutAction.NotApplicable);
            }
            if (belief == ServerDungeonBelief.None)
            {
                return new DungeonLeavePlan(belief, origin, DungeonLeaveAction.LandDirectly, TimeSpan.Zero, DungeonLeaveTimeoutAction.NotApplicable);
            }
            if (belief == ServerDungeonBelief.Maybe)
            {
                return new DungeonLeavePlan(belief, origin, DungeonLeaveAction.SendAndAwait, windows.Short, DungeonLeaveTimeoutAction.LandAsNotInDungeon);
            }
            TimeSpan window = origin == DungeonLeaveOrigin.UserGiveUp ? windows.UserGiveUp : windows.Short;
            return new DungeonLeavePlan(belief, origin, DungeonLeaveAction.SendAndAwait, window, DungeonLeaveTimeoutAction.Unconfirmed);
        }

        /// <summary>等待结束之后的收场:确认了或没发命令的落点;没确认时按 <see cref="OnTimeout"/>。断线永远是断线收场。</summary>
        public DungeonLeaveEnding Resolve(bool confirmed)
        {
            switch (Action)
            {
                case DungeonLeaveAction.DisconnectEnding:
                    return DungeonLeaveEnding.Disconnect;
                case DungeonLeaveAction.LandDirectly:
                    return DungeonLeaveEnding.Land;
                default:
                    if (confirmed)
                    {
                        return DungeonLeaveEnding.Land;
                    }
                    return OnTimeout == DungeonLeaveTimeoutAction.Unconfirmed ? DungeonLeaveEnding.Unconfirmed : DungeonLeaveEnding.Land;
            }
        }

        /// <summary>日志 <c>confirmed=</c> 字段:没发命令(断线、信念 None)是 <c>na</c>;发了命令按是否等到回城判据写 <c>true</c> 或 <c>false</c>。</summary>
        public string ConfirmedToken(bool confirmed)
        {
            if (Action != DungeonLeaveAction.SendAndAwait)
            {
                return DungeonLeaveTokens.ConfirmedNotApplicable;
            }
            return confirmed ? DungeonLeaveTokens.ConfirmedTrue : DungeonLeaveTokens.ConfirmedFalse;
        }
    }

    /// <summary>离开日志里新增字段的取值(全小写)。</summary>
    public static class DungeonLeaveTokens
    {
        public const string ConfirmedTrue = "true";
        public const string ConfirmedFalse = "false";
        public const string ConfirmedNotApplicable = "na";

        /// <summary>日志 <c>belief=</c> 字段:<c>none</c> / <c>maybe</c> / <c>in</c>。</summary>
        public static string Belief(ServerDungeonBelief belief)
        {
            switch (belief)
            {
                case ServerDungeonBelief.Maybe:
                    return "maybe";
                case ServerDungeonBelief.In:
                    return "in";
                default:
                    return "none";
            }
        }
    }
}
