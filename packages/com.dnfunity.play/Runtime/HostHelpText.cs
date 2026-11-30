namespace Dnf.Play
{
    /// <summary>
    /// 宿主调试文字层(F1 开关)里的键位说明中,联网外壳下与离线不同的几行。离线演示的说明沿用宿主里原有的句子;
    /// 联网下有两个阶段的键位与它们相反(Esc 是系统菜单而不是退出、空格在战斗里是增益键、加载画面不响应 Esc 与空格),
    /// 留着离线的说明会把人带偏,所以联网下这两个阶段换成与实际一致的短英文。
    /// </summary>
    public static class HostHelpText
    {
        /// <summary>联网下副本里的说明:方向键走、X 攻击、C 跳跃、A S D 技能、P 暂停、Esc 系统菜单。</summary>
        public const string OnlineDungeon = "Arrow keys: walk   X: attack   C: jump   A S D: skills   P: pause   Esc: menu   F1: hide text";

        /// <summary>联网下加载画面里的说明:没有可用的键(握手与过场自己往下走),只剩 F1。</summary>
        public const string OnlineLoading = "Loading screen   F1: hide text";

        /// <summary>
        /// 联网外壳下某个阶段要换成的说明;这个阶段离线的说明在联网下也对(城镇、副本选择、选角)时返回 null,宿主沿用原来的。
        /// </summary>
        public static string Online(GameStage stage)
        {
            switch (stage)
            {
                case GameStage.Dungeon:
                    return OnlineDungeon;
                case GameStage.Loading:
                    return OnlineLoading;
                default:
                    return null;
            }
        }
    }
}
