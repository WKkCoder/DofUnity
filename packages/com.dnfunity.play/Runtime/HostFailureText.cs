using System;

namespace Dnf.Play
{
    /// <summary>
    /// 宿主失败时写进玩家日志的异常说明,与联网下失败屏的通用文案(M-06)。
    /// 玩家日志只写"异常类型名 + 抛出处的类型.方法":不写异常消息(文件类异常的消息通常带本机绝对路径)、不写整段堆栈(每帧后面带源文件路径与行号)。
    /// 离线演示留下的老写法是 <c>"..." + e</c> 与 <c>e.Message</c>,联网代码自己的日志早就只写类型名,这里把宿主里剩下的也统一过来。
    /// </summary>
    public static class HostFailureText
    {
        /// <summary>堆栈为空或读不出抛出处时的占位。</summary>
        public const string UnknownSite = "unknown";

        /// <summary>联网外壳下失败屏显示的通用文案:不带异常类型与消息(详情只在玩家日志里,那里有 <see cref="Describe"/> 写的类型与抛出处)。</summary>
        public const string OnlineFailureNotice = "出错了:请关闭窗口重试,详情见玩家日志";

        /// <summary>
        /// 失败屏上画的那一行。离线演示保持原样("异常类型名: 消息",给开发者看);联网(外壳在)时换成 <see cref="OnlineFailureNotice"/>,
        /// 玩家看不懂英文异常文本,而且文件类异常的消息带本机路径,不该摆在屏幕上。
        /// </summary>
        public static string ScreenText(bool online, Exception e)
        {
            if (online)
            {
                return OnlineFailureNotice;
            }
            return e == null ? "Error" : e.GetType().Name + ": " + e.Message;
        }

        /// <summary>失败屏上要不要给"游戏数据目录"输入框:离线演示要(换个目录重开);联网下出错与数据目录无关,不要。</summary>
        public static bool OffersDirectoryPrompt(bool online)
        {
            return !online;
        }

        /// <summary>日志里写异常用的一小段:"异常类型名 at 抛出处类型.方法",例如 <c>IOException at System.IO.File.Copy</c>。<paramref name="e"/> 为 null 时是 "null"。</summary>
        public static string Describe(Exception e)
        {
            if (e == null)
            {
                return "null";
            }
            return e.GetType().Name + " at " + ThrowSite(e.StackTrace);
        }

        /// <summary>
        /// 从堆栈文本里取第一帧(最先抛出的那一帧)的"类型.方法"。认 .NET 的 <c>at A.B.C(参数) in 路径:line 12</c>、
        /// Mono 的 <c>at A.B.C (参数) [0x00012] in 路径:0</c>(含开头的 <c>(wrapper managed-to-native)</c> 说明)与没有圆括号的写法;
        /// 参数、IL 偏移、源文件路径与行号一概不要。取不到(空堆栈、整行是路径、只剩说明)时返回 <see cref="UnknownSite"/>。
        /// </summary>
        public static string ThrowSite(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace))
            {
                return UnknownSite;
            }
            int start = 0;
            while (start < stackTrace.Length)
            {
                int end = stackTrace.IndexOf('\n', start);
                if (end < 0)
                {
                    end = stackTrace.Length;
                }
                string line = stackTrace.Substring(start, end - start).Trim();
                if (line.Length > 0)
                {
                    return SiteOfFrame(line);
                }
                start = end + 1;
            }
            return UnknownSite;
        }

        private static string SiteOfFrame(string frame)
        {
            string s = frame;
            if (s.StartsWith("at ", StringComparison.Ordinal))
            {
                s = s.Substring(3).TrimStart();
            }
            if (s.StartsWith("(", StringComparison.Ordinal))
            {
                // Mono 的 "(wrapper managed-to-native) System.IO.MonoIO.Open (...)":跳过开头那段说明,方法名在后面
                int close = s.IndexOf(')');
                if (close < 0)
                {
                    return UnknownSite;
                }
                s = s.Substring(close + 1).TrimStart();
            }
            int cut = s.Length;
            cut = Math.Min(cut, IndexOrEnd(s, "(", cut));
            cut = Math.Min(cut, IndexOrEnd(s, " [0x", cut));
            cut = Math.Min(cut, IndexOrEnd(s, " in ", cut));
            s = s.Substring(0, cut).Trim();
            if (s.Length == 0 || s.IndexOf('/') >= 0 || s.IndexOf('\\') >= 0)
            {
                return UnknownSite;      // 整行是路径或只剩说明:宁可不写,也不把路径带进日志
            }
            return s;
        }

        private static int IndexOrEnd(string s, string token, int end)
        {
            int i = s.IndexOf(token, StringComparison.Ordinal);
            return i < 0 ? end : i;
        }
    }
}
