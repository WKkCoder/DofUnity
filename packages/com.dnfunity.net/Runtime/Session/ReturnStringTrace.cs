using System;

namespace Dnf.Net.Session
{
    /// <summary>
    /// 放弃回城(1/45)之后"回城串"到达情况的记录(S-3 C(f),只服务校准日志,不参与任何裁决)。
    /// 真服实测:本端发出 1/45 后,服务端依次推 0/9、0/24、0/3、0/36、0/2 五个包(其中 0/9 与 0/2 走 561 信封,内层压缩、会话另附一份明文副本;不推 0/23)。
    /// 本类只记"这五个包号各自第一次到达的相对毫秒"与"它们到达的先后次序",其余包号一概忽略;只含包号与毫秒,绝不保存载荷。
    /// 线程:只在跑器的循环线程上使用,不加锁。
    /// </summary>
    internal sealed class ReturnStringTrace
    {
        /// <summary>回城串里的包号数(0/9、0/24、0/3、0/36、0/2)。</summary>
        public const int Length = 5;

        // 服务端推送的规范次序(T-L §4(e));下标就是 IdAt / MsAt 的参数
        private static readonly int[] Canonical = { 9, 24, 3, 36, 2 };

        private readonly long[] _ms = { -1, -1, -1, -1, -1 };
        private readonly int[] _arrival = new int[Length];     // 按首次到达先后存的规范下标
        private int _seen;

        /// <summary>规范次序里第 index 个(从 0 起)包号:9、24、3、36、2。</summary>
        public static int IdAt(int index)
        {
            return Canonical[index];
        }

        /// <summary>已经见到的不同包号个数(0 到 <see cref="Length"/>)。</summary>
        public int Seen => _seen;

        /// <summary>五个包号是否都见到过。</summary>
        public bool Complete => _seen == Length;

        /// <summary>
        /// 见到的那些包号是否按规范次序首次到达(没见到的不算;见到 0 个或 1 个时为 true)。
        /// </summary>
        public bool InOrder
        {
            get
            {
                for (int i = 1; i < _seen; i++)
                {
                    if (_arrival[i] < _arrival[i - 1])
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        /// <summary>规范次序第 index 个包号首次到达的相对毫秒;没见到是 -1。</summary>
        public long MsAt(int index)
        {
            return _ms[index];
        }

        /// <summary>按首次到达的先后,第 n 个(从 0 起,小于 <see cref="Seen"/>)到达的包号。</summary>
        public int ArrivedIdAt(int n)
        {
            return Canonical[_arrival[n]];
        }

        /// <summary>记一个到达的包号(类 0 的包由调用方筛过);属于回城串且是第一次见才记,其他包号与重复到达都忽略。</summary>
        public void Observe(int packetId, long ms)
        {
            for (int i = 0; i < Length; i++)
            {
                if (Canonical[i] != packetId)
                {
                    continue;
                }
                if (_ms[i] < 0)
                {
                    _ms[i] = ms < 0 ? 0 : ms;
                    _arrival[_seen++] = i;
                }
                return;
            }
        }
    }
}
