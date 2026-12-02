using System;
using System.Collections.Generic;
using System.Globalization;

namespace Dnf.Client
{
    /// <summary>
    /// 每局"有界收场"的种类(S-2):到了本端自己定的上限就走统一离开入口(1/45)回城,这是预期内的结束,不是失败。
    /// 日志里的原因短码见 <see cref="OnlineRunBounds.Token"/>。数值固定(只追加,不挪)。
    /// </summary>
    public enum DungeonBound
    {
        /// <summary>没有有界收场。</summary>
        None = 0,

        /// <summary>整局时长到了上限(<c>-dnfonlinemaxdungeonseconds</c>)。</summary>
        RunCap = 1,

        /// <summary>击杀数到了上限(<c>-dnfonlineauto-killlimit</c>)。</summary>
        KillLimit = 2,

        /// <summary>起始房清完(<c>-dnfonlineauto-startroomonly</c>)。</summary>
        StartRoomDone = 3,
    }

    /// <summary>
    /// 联网每局上限与相关参数的命名常量和解析(S-2)。数字都放在这里,别处不写字面量。
    /// </summary>
    public static class OnlineRunBounds
    {
        /// <summary>带 <c>-dnfonlineauto</c> 且没给 <c>-dnfonlinemaxdungeonseconds</c> 时的缺省每局时限(秒);手动游玩缺省不限。</summary>
        public const int DefaultAutoMaxDungeonSeconds = 90;

        /// <summary><c>-dnfonlinemaxdungeonseconds</c> 的最小值(秒)。</summary>
        public const int MinMaxDungeonSeconds = 1;

        /// <summary><c>-dnfonlinemaxdungeonseconds</c> 的最大值(秒)。</summary>
        public const int MaxMaxDungeonSeconds = 3600;

        /// <summary>到上限前多少秒在在线状态行出一次提示(上限不超过它就不出)。</summary>
        public const int RunCapHintLeadSeconds = 60;

        /// <summary>主机参数名:每局时限(秒)。</summary>
        public const string MaxDungeonSecondsFlag = "-dnfonlinemaxdungeonseconds";

        /// <summary>解析 <see cref="MaxDungeonSecondsFlag"/> 失败时的脱敏错误码。</summary>
        public const string BadMaxDungeonSecondsError = "BadMaxDungeonSeconds";

        /// <summary>有界收场的日志短码:<c>run-cap</c> / <c>kill-limit</c> / <c>start-room-done</c>;<see cref="DungeonBound.None"/> 为 <c>none</c>。</summary>
        public static string Token(DungeonBound bound)
        {
            switch (bound)
            {
                case DungeonBound.RunCap:
                    return "run-cap";
                case DungeonBound.KillLimit:
                    return "kill-limit";
                case DungeonBound.StartRoomDone:
                    return "start-room-done";
                default:
                    return "none";
            }
        }

        /// <summary>
        /// 解析命令行里的 <c>-dnfonlinemaxdungeonseconds &lt;1..3600&gt;</c>。没带 → true 且 <paramref name="seconds"/> = 0(= 没指定);
        /// 值缺失、不是纯数字、超出 1..3600 → false 且给出脱敏错误码 <see cref="BadMaxDungeonSecondsError"/>。重复出现以最后一个为准。
        /// </summary>
        public static bool TryParseMaxDungeonSeconds(IReadOnlyList<string> args, out int seconds, out string error)
        {
            seconds = 0;
            error = null;
            if (args == null)
            {
                return true;
            }
            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] != MaxDungeonSecondsFlag)
                {
                    continue;
                }
                string next = i + 1 < args.Count ? args[i + 1] : null;
                if (!TryParseDigits(next, out int value) || value < MinMaxDungeonSeconds || value > MaxMaxDungeonSeconds)
                {
                    seconds = 0;
                    error = BadMaxDungeonSecondsError;
                    return false;
                }
                seconds = value;
                i++;
            }
            return true;
        }

        /// <summary>
        /// 算出控制器的每局时限:显式给了(&gt; 0)就用它;没给时,无人值守(<paramref name="autoDriving"/>)用缺省
        /// <see cref="DefaultAutoMaxDungeonSeconds"/>,手动游玩为 null(不限)。
        /// </summary>
        public static TimeSpan? ResolveMaxDungeonDuration(int explicitSeconds, bool autoDriving)
        {
            if (explicitSeconds > 0)
            {
                return TimeSpan.FromSeconds(explicitSeconds);
            }
            return autoDriving ? TimeSpan.FromSeconds(DefaultAutoMaxDungeonSeconds) : (TimeSpan?)null;
        }

        private static bool TryParseDigits(string text, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text) || text.Length > 9)
            {
                return false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                {
                    return false;
                }
            }
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }
    }
}
