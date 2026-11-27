using System.Collections.Generic;

namespace Dnf.Client
{
    /// <summary>
    /// 窗口内截图的命令行参数(<c>-dnfshotdir &lt;目录&gt;</c>、<c>-dnfshotauto</c>)。只在开发构建与编辑器里生效(与 <c>-dnfnetroot</c> 同一个条件),
    /// 发布构建一律当它们不存在:不建目录、不响应按键、不打日志。纯逻辑,不读不写文件系统,有单测(DevShotOptionsTests)。
    /// </summary>
    public sealed class DevShotOptions
    {
        /// <summary>给出截图目录的参数,后面跟目录。</summary>
        public const string DirFlag = "-dnfshotdir";

        /// <summary>自动截图开关,必须和 <see cref="DirFlag"/> 一起给。</summary>
        public const string AutoFlag = "-dnfshotauto";

        private DevShotOptions(string directory, bool auto)
        {
            Directory = directory;
            Auto = auto;
        }

        /// <summary>截图目录,原样取自命令行(不规范化、不创建)。</summary>
        public string Directory { get; }

        /// <summary>是否自动截图(新阶段出现约 0.5 秒后自动拍一张)。</summary>
        public bool Auto { get; }

        /// <summary>
        /// 解析命令行。<paramref name="devBuild"/> 为 false(发布构建)时直接返回 null 且 <paramref name="note"/> 为 null。
        /// 返回 null 表示截图不开;<paramref name="note"/> 非 null 时是一行要打到日志里的说明(参数写错被忽略的原因,只此一行)。
        /// 规则:<c>-dnfshotdir</c> 后面必须跟一个不以 <c>-</c> 开头的非空目录,否则整体忽略(<c>bad_dir</c>);
        /// 出现多次时以最后一次为准,但只要有一次写坏就整体忽略;<c>-dnfshotauto</c> 没有有效目录时忽略(<c>auto_needs_dir</c>)。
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
            }
            if (badDir)
            {
                note = DevShotLog.Ignored("bad_dir");
                return null;
            }
            if (dir == null)
            {
                if (auto)
                {
                    note = DevShotLog.Ignored("auto_needs_dir");
                }
                return null;
            }
            return new DevShotOptions(dir, auto);
        }

        private static bool IsUsableDirectory(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value[0] != '-';
        }
    }
}
