using System.Collections.Generic;
using System.Globalization;

namespace Dnf.Client
{
    /// <summary>
    /// 窗口内截图的命令行参数(<c>-dnfshotdir &lt;目录&gt;</c>、<c>-dnfshotauto</c>、<c>-dnfshotevery &lt;秒&gt;</c>)。只在开发构建与编辑器里生效(与 <c>-dnfnetroot</c> 同一个条件),
    /// 发布构建一律当它们不存在:不建目录、不响应按键、不打日志。纯逻辑,不读不写文件系统,有单测(DevShotOptionsTests)。
    /// </summary>
    public sealed class DevShotOptions
    {
        /// <summary>给出截图目录的参数,后面跟目录。</summary>
        public const string DirFlag = "-dnfshotdir";

        /// <summary>自动截图开关,必须和 <see cref="DirFlag"/> 一起给。</summary>
        public const string AutoFlag = "-dnfshotauto";

        /// <summary>
        /// 定时自动截图,后面跟间隔秒数(<see cref="MaxEverySeconds"/> 以内的正整数);给了它就等于开了自动(新阶段截图照常,再加定时的),
        /// 同样必须和 <see cref="DirFlag"/> 一起给。新阶段截图在阶段出现约 0.5 秒后拍,常常还停在加载界面;定时截图用来拍加载完之后的城镇与副本画面。
        /// </summary>
        public const string EveryFlag = "-dnfshotevery";

        /// <summary>定时间隔的上限(秒)。</summary>
        public const int MaxEverySeconds = 3600;

        private DevShotOptions(string directory, bool auto, int everySeconds)
        {
            Directory = directory;
            Auto = auto;
            EverySeconds = everySeconds;
        }

        /// <summary>截图目录,原样取自命令行(不规范化、不创建)。</summary>
        public string Directory { get; }

        /// <summary>是否自动截图(新阶段出现约 0.5 秒后自动拍一张;给了 <see cref="EveryFlag"/> 时也是 true)。</summary>
        public bool Auto { get; }

        /// <summary>定时截图的间隔秒数;0 表示没开定时。</summary>
        public int EverySeconds { get; }

        /// <summary>
        /// 解析命令行。<paramref name="devBuild"/> 为 false(发布构建)时直接返回 null 且 <paramref name="note"/> 为 null。
        /// 返回 null 表示截图不开;<paramref name="note"/> 非 null 时是一行要打到日志里的说明(参数写错被忽略的原因,只此一行)。
        /// 规则:<c>-dnfshotdir</c> 后面必须跟一个不以 <c>-</c> 开头的非空目录,否则整体忽略(<c>bad_dir</c>);
        /// 出现多次时以最后一次为准,但只要有一次写坏就整体忽略;<c>-dnfshotauto</c> 与 <c>-dnfshotevery</c> 没有有效目录时忽略(<c>auto_needs_dir</c>)。
        /// <c>-dnfshotevery</c> 后面必须是 1 到 <see cref="MaxEverySeconds"/> 的纯数字,否则整体忽略(<c>bad_every</c>;目录写坏的 <c>bad_dir</c> 优先报)。
        /// </summary>
        public static DevShotOptions Parse(IReadOnlyList<string> args, bool devBuild, out string note)
        {
            note = null;
            if (!devBuild || args == null)
            {
                return null;
            }
            string dir = null;
            bool badDir = false;
            bool auto = false;
            int every = 0;
            bool badEvery = false;
            for (int i = 0; i < args.Count; i++)
            {
                string token = args[i];
                if (token == DirFlag)
                {
                    string value = i + 1 < args.Count ? args[i + 1] : null;
                    if (IsUsableDirectory(value))
                    {
                        dir = value;                   // 目录值不会以 - 开头,下一轮读到它也不会被当成参数名,不用特意跳过
                    }
                    else
                    {
                        badDir = true;
                    }
                }
                else if (token == AutoFlag)
                {
                    auto = true;
                }
                else if (token == EveryFlag)
                {
                    string value = i + 1 < args.Count ? args[i + 1] : null;
                    if (TryParseEvery(value, out int seconds))
                    {
                        every = seconds;
                    }
                    else
                    {
                        badEvery = true;
                    }
                }
            }
            if (badDir)
            {
                note = DevShotLog.Ignored("bad_dir");
                return null;
            }
            if (badEvery)
            {
                note = DevShotLog.Ignored("bad_every");
                return null;
            }
            if (dir == null)
            {
                if (auto || every > 0)
                {
                    note = DevShotLog.Ignored("auto_needs_dir");
                }
                return null;
            }
            return new DevShotOptions(dir, auto || every > 0, every);
        }

        private static bool TryParseEvery(string value, out int seconds)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
                && seconds >= 1 && seconds <= MaxEverySeconds;
        }

        private static bool IsUsableDirectory(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value[0] != '-';
        }
    }
}
