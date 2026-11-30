namespace Dnf.Net.Session
{
    /// <summary>
    /// "与样本逐项相同 / 不同"的比较结果(见 <see cref="HotkeyDefaults.Compare"/>)。不可变。
    /// </summary>
    public sealed class HotkeyDefaultsComparison
    {
        internal HotkeyDefaultsComparison(int compared, int same, int different)
        {
            Compared = compared;
            Same = same;
            Different = different;
        }

        /// <summary>参与比较的功能号个数(有证据的默认键位的个数;没有 0/452 时为 0)。</summary>
        public int Compared { get; }

        /// <summary>键码 id 与样本相同的功能号个数。</summary>
        public int Same { get; }

        /// <summary>键码 id 与样本不同的功能号个数(玩家改过键,或该功能号这次读作空 / 未绑定)。</summary>
        public int Different { get; }
    }

    /// <summary>
    /// 样本里的快捷键表(与客户端默认逐项一致,T-D 报告 §3.3)中<b>有明确证据</b>的那部分,以及它与一份真表的逐项比较。
    /// <para>
    /// 只收报告里能逐项写出键码 id 的 20 个功能号:技能(6,默认 Z)、技能 2(7,默认空格)、技能快捷键 1..6(20..25,默认 A S D F G H)、
    /// 扩展技能快捷键 1..6(26..31,默认 Q W E R T Y)、物品快捷键 1..6(32..37,默认 1 2 3 4 5 6)。样本里共有 57 个有默认键的功能号,
    /// 其余的(移动、窗口热键等,报告只写了其中几个的默认键)没有逐项的键码 id 证据,不收;所以"逐项相同"只比这 20 个,不代表整张表相同。
    /// 另外样本里读作未绑定(0x86)的功能号恰好 <see cref="SampleUnboundCount"/> = 37 个,探针另报真表里的个数,由读的人比对。
    /// </para>
    /// <para>
    /// 用途:真服取证时只出"相同 / 不同的项数"(玩家改过键是正常情况,差异本身就是"改键语义"的样本),不出任何键码 id 清单。
    /// </para>
    /// </summary>
    public static class HotkeyDefaults
    {
        /// <summary>有证据的功能号个数。</summary>
        public const int KnownFunctionCount = 20;

        /// <summary>样本里读作"无效 / 未绑定"的功能号个数(94 项中 57 项有默认键,其余 37 项)。</summary>
        public const int SampleUnboundCount = 37;

        private static readonly int[] s_functions =
        {
            6, 7,
            20, 21, 22, 23, 24, 25,
            26, 27, 28, 29, 30, 31,
            32, 33, 34, 35, 36, 37,
        };

        // 与 s_functions 一一对应:Z、空格;A S D F G H;Q W E R T Y;1..6。
        private static readonly int[] s_keyIds =
        {
            Letter('Z'), HotkeyKeyId.Space,
            Letter('A'), Letter('S'), Letter('D'), Letter('F'), Letter('G'), Letter('H'),
            Letter('Q'), Letter('W'), Letter('E'), Letter('R'), Letter('T'), Letter('Y'),
            HotkeyKeyId.Digit0 + 1, HotkeyKeyId.Digit0 + 2, HotkeyKeyId.Digit0 + 3,
            HotkeyKeyId.Digit0 + 4, HotkeyKeyId.Digit0 + 5, HotkeyKeyId.Digit0 + 6,
        };

        private static int Letter(char letter)
        {
            return HotkeyKeyId.LetterA + (letter - 'A');
        }

        /// <summary>某个功能号在样本里的键码 id;没有逐项证据的功能号返回 -1。</summary>
        public static int KeyIdOf(int function)
        {
            for (int i = 0; i < s_functions.Length; i++)
            {
                if (s_functions[i] == function)
                {
                    return s_keyIds[i];
                }
            }
            return -1;
        }

        /// <summary>
        /// 一份真表与样本逐项比较(只比有证据的 <see cref="KnownFunctionCount"/> 个功能号):键码 id("读作"之后的值)相同的数 + 不同的数 = 参与比较的数。
        /// <paramref name="bindings"/> 为 null(没收到 0/452)时三个数都是 0。
        /// </summary>
        public static HotkeyDefaultsComparison Compare(HotkeyBindings bindings)
        {
            if (bindings == null)
            {
                return new HotkeyDefaultsComparison(0, 0, 0);
            }

            int same = 0;
            int different = 0;
            for (int i = 0; i < s_functions.Length; i++)
            {
                if (bindings.KeyIdOf(s_functions[i]) == s_keyIds[i])
                {
                    same++;
                }
                else
                {
                    different++;
                }
            }
            return new HotkeyDefaultsComparison(s_functions.Length, same, different);
        }
    }
}
