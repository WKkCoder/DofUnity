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

        /// <summary>
        /// 鼠标左键点在没有任何界面接住的地方(兜底分支)时要不要切换暂停。离线桌面一直是"点哪里都暂停、再点继续"(老行为,不变);
        /// 开着触屏操作层时它有自己的暂停键,点哪里都不再暂停;联网外壳下不再响应——暂停闸门在联网轮询之前,一次误点会把握手、放权的轮询一并停住。
        /// </summary>
        /// <param name="online">是不是联网外壳(宿主持有外壳)。</param>
        /// <param name="touchOverlayPresent">有没有触屏操作层。</param>
        public static bool ClickTogglesPause(bool online, bool touchOverlayPresent)
        {
            return !online && !touchOverlayPresent;
        }

        /// <summary>
        /// 空格落到"暂停"这一档(没有被选择界面、对话、增益键接走)时要不要切换暂停:联网下的加载画面不暂停——
        /// 握手与过场照常往下走,一次空格不该把它们停住;其余阶段与离线都照旧。
        /// </summary>
        /// <param name="stage">流程当前的阶段。</param>
        /// <param name="online">是不是联网外壳(宿主持有外壳)。</param>
        public static bool SpaceTogglesPause(GameStage stage, bool online)
        {
            return !(online && stage == GameStage.Loading);
        }

        /// <summary>
        /// 手动暂停着(空格、P、点鼠标)又开了系统菜单、在菜单里选定了一项之后,宿主要不要同时解除暂停。
        /// 选定的项只在流程轮询里执行,而暂停时流程不轮询:选了"继续游戏"也还停着,选了"放弃回城"或"退出"更是悬在那里。
        /// 联网外壳下解除(窗口都关上了、有选定的项、还停着);离线演示维持老行为,不解除。
        /// 菜单自己造成的暂停不归这里管(合上菜单时宿主本来就会恢复它);Esc 取消(没选定任何项)也不解除。
        /// </summary>
        /// <param name="online">是不是联网外壳(宿主持有外壳)。</param>
        /// <param name="paused">游戏现在是不是停着。</param>
        /// <param name="windowOpen">系统菜单、背包、商店、任务窗口、技能窗口有没有还开着的。</param>
        /// <param name="pending">系统菜单上选定、还没被流程取走的项。</param>
        public static bool ShouldResumeAfterMenuPick(bool online, bool paused, bool windowOpen, SystemMenuAction pending)
        {
            return online && paused && !windowOpen && pending != SystemMenuAction.None;
        }

        /// <summary>
        /// 调试文字层(左上角那一大块英文)启动时开不开。先看参数:<c>-dnfnohud</c> 明确关,优先于一切;<c>-dnfhud</c> 明确开(联网下默认关,要看就带它;F1 随时可开关);
        /// 都没写时:联网外壳下默认关(那块文字压在画面上,又讲的是离线演示的键位),离线桌面开、手机关(手机上没有 F1)。
        /// </summary>
        /// <param name="online">是不是联网外壳(宿主持有外壳)。</param>
        /// <param name="mobilePlatform">是不是手机平台。</param>
        /// <param name="noHudArg">命令行有没有 <c>-dnfnohud</c>。</param>
        /// <param name="hudArg">命令行有没有 <c>-dnfhud</c>。</param>
        public static bool HudOnAtStart(bool online, bool mobilePlatform, bool noHudArg, bool hudArg)
        {
            if (noHudArg)
            {
                return false;
            }
            if (hudArg)
            {
                return true;
            }
            if (online)
            {
                return false;
            }
            return !mobilePlatform;
        }
    }
}
