namespace Dnf.Play
{
    /// <summary>系统菜单没开成(这个阶段没有菜单)之后,Esc 键宿主要做的事。</summary>
    public enum EscapeFallbackAction
    {
        /// <summary>退出整个客户端(离线演示的老行为:没有别的界面接这个键时 Esc 就是退出)。</summary>
        Quit = 0,

        /// <summary>副本选择界面里的返回(回到城镇)。</summary>
        SelectBack = 1,

        /// <summary>选角界面里的返回(结束游戏;宿主在流程里看到结果再退出)。</summary>
        CharacterSelectBack = 2,

        /// <summary>忽略这次按键。</summary>
        Ignore = 3,
    }

    /// <summary>
    /// 宿主键鼠输入的"该不该响应"判定,抽成不依赖引擎的纯函数,让它们能在没有 Unity 的测试里钉死。
    /// 只管联网外壳(<c>online</c> 为 true)与离线演示的分歧;离线演示的既有行为一律不变。
    /// </summary>
    public static class HostInputPolicy
    {
        /// <summary>
        /// 系统菜单没开成之后 Esc 做什么(<see cref="GameFlow.ToggleMenu"/> 在副本选择、选角、加载阶段返回 false,宿主才走到这里):
        /// 副本选择界面是返回,选角界面是返回,联网下的加载画面忽略(握手与过场还在走,一个 Esc 不该把整个客户端关掉),其余都是退出。
        /// 三个条件同时给是为了让调用方不用先算阶段;互相矛盾时(阶段不是副本选择却说在副本选择)按这个先后:副本选择、选角、加载。
        /// </summary>
        /// <param name="stage">流程当前的阶段。</param>
        /// <param name="online">是不是联网外壳(宿主持有外壳)。</param>
        /// <param name="inDungeonSelect">是不是在副本选择界面。</param>
        /// <param name="inCharacterSelect">是不是在选角界面。</param>
        public static EscapeFallbackAction EscapeFallback(GameStage stage, bool online, bool inDungeonSelect, bool inCharacterSelect)
        {
            if (inDungeonSelect)
            {
                return EscapeFallbackAction.SelectBack;
            }
            if (inCharacterSelect)
            {
                return EscapeFallbackAction.CharacterSelectBack;
            }
            if (online && stage == GameStage.Loading)
            {
                return EscapeFallbackAction.Ignore;
            }
            return EscapeFallbackAction.Quit;
        }
    }
}
