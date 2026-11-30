using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Dnf.Client
{
    /// <summary>
    /// 窗口内截图(命令行 <c>-dnfshotdir</c>,仅开发构建与编辑器;Unity 一侧是 <c>DevShotCapture</c>)的文字规则:
    /// 阶段标签的清洗、从 <c>DNF_ONLINE</c> 日志行取 <c>stage=</c>、截图文件名。纯函数,不碰引擎、不碰文件系统,有单测(DevShotNamesTests)。
    /// </summary>
    public static class DevShotNames
    {
        /// <summary>取不到阶段时用的标签:还没见过带 <c>stage=</c> 的联网日志,或取值清洗后一个字符都不剩。</summary>
        public const string AppLabel = "app";

        /// <summary>阶段标签最多保留的字符数,超出的截掉,免得一条异常长的日志取值把文件名撑爆。</summary>
        public const int MaxLabelLength = 32;

        /// <summary>联网阶段日志行的行首(含后面那个空格)。别的前缀(例如 <c>DNF_NET</c>)的行里就算有 <c>stage=</c> 也不算。</summary>
        public const string OnlineLinePrefix = "DNF_ONLINE ";

        private const string StageKey = "stage=";

        /// <summary>
        /// 把任意文字清洗成能放进文件名的阶段标签:大写先转小写,只保留 <c>[a-z0-9_-]</c>(路径分隔符、点、空格、非 ASCII 全部丢掉),
        /// 最多留 <see cref="MaxLabelLength"/> 个字符;空串、<c>null</c> 或清洗后什么都没剩就返回 <see cref="AppLabel"/>。
        /// </summary>
        public static string SanitizeLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return AppLabel;
            }
            var sb = new StringBuilder(Math.Min(raw.Length, MaxLabelLength));
            for (int i = 0; i < raw.Length && sb.Length < MaxLabelLength; i++)
            {
                char c = raw[i];
                if (c >= 'A' && c <= 'Z')
                {
                    c = (char)(c - 'A' + 'a');
                }
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
            }
            return sb.Length == 0 ? AppLabel : sb.ToString();
        }

        /// <summary>
        /// 从一行日志里取阶段标签:只认以 <see cref="OnlineLinePrefix"/> 开头的行,取其中第一个"前面是空白"的 <c>stage=</c>,
        /// 值到下一个空白(或行尾)为止,再按 <see cref="SanitizeLabel"/> 清洗(值为空或清洗后为空得到 <see cref="AppLabel"/>)。
        /// 不是联网行、或行里没有 <c>stage=</c> 就返回 false(调用方沿用上一次的阶段)。
        /// </summary>
        public static bool TryExtractStage(string line, out string label)
        {
            label = null;
            if (line == null || !line.StartsWith(OnlineLinePrefix, StringComparison.Ordinal))
            {
                return false;
            }
            int from = OnlineLinePrefix.Length;        // 紧跟在行首空格后面的 stage= 也行:它的"前一个字符"就是行首那个空格
            while (true)
            {
                int at = line.IndexOf(StageKey, from, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }
                if (char.IsWhiteSpace(line[at - 1]))
                {
                    int start = at + StageKey.Length;
                    int end = start;
                    while (end < line.Length && !char.IsWhiteSpace(line[end]))
                    {
                        end++;
                    }
                    label = SanitizeLabel(line.Substring(start, end - start));
                    return true;
                }
                from = at + 1;                         // "substage=x" 这类粘在别的字上的不算,接着往后找
            }
        }

        /// <summary>
        /// 截图文件名:<c>shot-&lt;序号4位&gt;-&lt;阶段标签&gt;-&lt;时分秒&gt;.png</c>。序号不足 4 位补零(超过 4 位照实写),
        /// 阶段标签再清洗一遍,时分秒取 24 小时制;全部用不变文化,不受系统区域设置影响。结果里没有目录。
        /// </summary>
        public static string FileName(int serial, string stageLabel, DateTime time)
        {
            return "shot-" + serial.ToString("D4", CultureInfo.InvariantCulture)
                + "-" + SanitizeLabel(stageLabel)
                + "-" + time.ToString("HHmmss", CultureInfo.InvariantCulture) + ".png";
        }
    }

    /// <summary>
    /// 窗口内截图的日志行格式(行首都是 <c>DNF_SHOT </c>)。行里只有文件名、尺寸、阶段标签和短英文原因,不带目录、不带异常信息,
    /// 所以日志与对话里贴出来都不会泄露本机路径。
    /// </summary>
    public static class DevShotLog
    {
        /// <summary>日志行行首。</summary>
        public const string Prefix = "DNF_SHOT ";

        /// <summary>超过上限时只打这一行(整行固定)。</summary>
        public const string LimitLine = "DNF_SHOT limit";

        /// <summary>抓屏没有拿到图。</summary>
        public const string ReasonCaptureFailed = "capture_failed";

        /// <summary>PNG 编码没有结果。</summary>
        public const string ReasonEncodeFailed = "encode_failed";

        /// <summary>目录没有写权限或根本不存在。</summary>
        public const string ReasonDirUnwritable = "dir_unwritable";

        /// <summary>路径本身不合法(含非法字符、太长、格式不支持)。</summary>
        public const string ReasonBadPath = "bad_path";

        /// <summary>写文件时的其它 IO 失败(磁盘满、被占用等)。</summary>
        public const string ReasonWriteFailed = "write_failed";

        /// <summary>其它没分类的异常。</summary>
        public const string ReasonError = "error";

        private const int MaxReasonLength = 40;

        /// <summary>成功:<c>DNF_SHOT saved=&lt;文件名&gt; w=&lt;宽&gt; h=&lt;高&gt; stage=&lt;标签&gt;</c>。</summary>
        public static string Saved(string fileName, int width, int height, string stageLabel)
        {
            return Prefix + "saved=" + fileName
                + " w=" + width.ToString(CultureInfo.InvariantCulture)
                + " h=" + height.ToString(CultureInfo.InvariantCulture)
                + " stage=" + DevShotNames.SanitizeLabel(stageLabel);
        }

        /// <summary>失败:<c>DNF_SHOT result=fail reason=&lt;短英文&gt;</c>。</summary>
        public static string Fail(string reason)
        {
            return Prefix + "result=fail reason=" + SanitizeReason(reason);
        }

        /// <summary>参数写错被忽略:<c>DNF_SHOT ignored reason=&lt;短英文&gt;</c>。</summary>
        public static string Ignored(string reason)
        {
            return Prefix + "ignored reason=" + SanitizeReason(reason);
        }

        /// <summary>启动时一行,说明截图已开(不含目录)。</summary>
        public static string Enabled(bool auto)
        {
            return Enabled(auto, 0);
        }

        /// <summary>同上;开了定时截图时行尾多一段 <c>every=&lt;秒&gt;</c>,没开就和不带定时的那行完全一样。</summary>
        public static string Enabled(bool auto, int everySeconds)
        {
            return Prefix + "on auto=" + (auto ? "on" : "off")
                + " keys=" + DevShotHotkeys.Description
                + " max=" + DevShotBudget.MaxTotal.ToString(CultureInfo.InvariantCulture)
                + " autoMax=" + DevShotBudget.MaxAuto.ToString(CultureInfo.InvariantCulture)
                + (everySeconds > 0 ? " every=" + everySeconds.ToString(CultureInfo.InvariantCulture) : string.Empty);
        }

        /// <summary>
        /// 把写目录、写文件时抛出的异常归成短原因:只看异常类型,绝不把异常消息带出来(消息里常有完整路径)。
        /// </summary>
        public static string WriteFailureReason(Exception e)
        {
            if (e is UnauthorizedAccessException || e is DirectoryNotFoundException)
            {
                return ReasonDirUnwritable;
            }
            if (e is PathTooLongException || e is ArgumentException || e is NotSupportedException)
            {
                return ReasonBadPath;
            }
            if (e is IOException)
            {
                return ReasonWriteFailed;
            }
            return ReasonError;
        }

        /// <summary>原因只留小写字母、数字、下划线,最多 40 个字符;一个都不剩得到 <c>unknown</c>。</summary>
        private static string SanitizeReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
            {
                return "unknown";
            }
            var sb = new StringBuilder();
            for (int i = 0; i < reason.Length && sb.Length < MaxReasonLength; i++)
            {
                char c = reason[i];
                if (c >= 'A' && c <= 'Z')
                {
                    c = (char)(c - 'A' + 'a');
                }
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')
                {
                    sb.Append(c);
                }
            }
            return sb.Length == 0 ? "unknown" : sb.ToString();
        }
    }

    /// <summary>
    /// 截图键位。F12 与 S 已被游戏占用(F12=结算页"返回城镇",S=技能键且不看修饰键),所以改用 F10 与 Ctrl+Shift+O;
    /// 游戏里没有任何地方读 F10、O,也不读 Ctrl。Mac 的功能键默认是媒体键,要按 Fn+F10,所以另给一个不依赖功能键的组合键。
    /// </summary>
    public static class DevShotHotkeys
    {
        /// <summary>日志与文档里写的键位说明。</summary>
        public const string Description = "F10,Ctrl+Shift+O";

        /// <summary>
        /// 这一帧要不要截图:F10 刚按下,或 Ctrl 与 Shift 都按着时 O 刚按下。
        /// 组合键要求 O 是"刚按下"这一帧(边沿),按住不放不会连拍。
        /// </summary>
        public static bool IsTriggered(bool functionKeyDown, bool ctrlHeld, bool shiftHeld, bool comboKeyDown)
        {
            return functionKeyDown || (ctrlHeld && shiftHeld && comboKeyDown);
        }
    }
}
