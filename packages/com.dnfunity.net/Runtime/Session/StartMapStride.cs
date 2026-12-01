namespace Dnf.Net.Session
{
    /// <summary>
    /// 起始地图通知(0/29)的"记录步长对账"(S-3 C(c),只服务校准日志,不参与解析成败,也不改解析器的任何行为)。
    /// <para>
    /// 依据(T-L §4):真服帧里怪记录、物品记录、尾部四元组每条都是 16 字节,载荷总长 = 固定字段 + 16 × (N + M + K) + 4 字节包尾
    /// (mapType 为 1 或 2 时固定字段 17 字节,其它值 12 字节;例:N=4、M=K=0 时 17 + 64 + 4 = 85 字节)。
    /// 所以"记录区"(<see cref="Body"/> = 总长 − 固定字段 − 包尾)应当是 16 的整数倍,且恰好等于 16 × (N + M + K)。
    /// 若服务端实际按 17 字节写怪记录,记录区会多出 N 个字节、不再是 16 的整数倍(N 不是 16 的倍数时)——这就是要在日志里看到的对账结果。
    /// </para>
    /// <para>只用长度与个数做算术:不读、不留、不输出载荷内容。</para>
    /// </summary>
    internal readonly struct StartMapStride
    {
        /// <summary>每条记录(怪、物品、尾部四元组)的字节数。</summary>
        public const int RecordBytes = 16;

        /// <summary>包尾字节数(与 <see cref="OnlineCombatLog.HealthyTrailingBytes"/> 同一个基线)。</summary>
        public const int FooterBytes = OnlineCombatLog.HealthyTrailingBytes;

        /// <summary>mapType 在载荷里的下标(u8 格X、u8 格Y、u8 flagA、i32 种子、u8 全局1、u8 全局2 共 9 字节之后)。</summary>
        public const int MapTypeIndex = 9;

        private readonly int _payloadLength;
        private readonly int _mapType;

        public StartMapStride(int payloadLength, int mapType, int monsters, int items, int quads)
        {
            _payloadLength = payloadLength;
            _mapType = mapType;
            Monsters = monsters;
            Items = items;
            Quads = quads;
        }

        /// <summary>怪记录个数 N;载荷没能完整解析时为 -1。</summary>
        public int Monsters { get; }

        /// <summary>物品记录个数 M;载荷没能完整解析时为 -1。</summary>
        public int Items { get; }

        /// <summary>尾部四元组个数 K;载荷没能完整解析时为 -1。</summary>
        public int Quads { get; }

        /// <summary>固定字段字节数:mapType 为 1 或 2 时 17(头 10、地图编号 2、N、M、全局 3、K、playerIndex 各 1),其它值 12。</summary>
        public int FixedBytes => (_mapType == 1 || _mapType == 2) ? 17 : 12;

        /// <summary>记录区字节数 = 载荷总长 − 固定字段 − 包尾;载荷比固定部分还短时为负。</summary>
        public int Body => _payloadLength - FixedBytes - FooterBytes;

        /// <summary>记录区是不是 16 的整数倍(为负时不是)。</summary>
        public bool Divisible => Body >= 0 && Body % RecordBytes == 0;

        /// <summary>记录区按 16 字节切完之后剩下的字节数(0 到 15);记录区为负时记 -1。</summary>
        public int Rest => Body >= 0 ? Body % RecordBytes : -1;

        /// <summary>从解析出的通知算:通知带着解析时的载荷长度。没有长度(合成的空地图)返回 false。</summary>
        public static bool TryFrom(StartMapNotice notice, out StartMapStride stride)
        {
            if (notice == null || notice.PayloadLength < 0)
            {
                stride = default;
                return false;
            }
            stride = new StartMapStride(notice.PayloadLength, notice.MapType, notice.Monsters.Count, notice.Items.Count, notice.Quads.Count);
            return true;
        }

        /// <summary>
        /// 从一份原始载荷算:长度够读出 mapType 就能算(载荷解析失败时个数记 -1,但长度与记录区照样算);
        /// null 或不够读 mapType 返回 false。
        /// </summary>
        public static bool TryFrom(byte[] payload, out StartMapStride stride)
        {
            if (payload == null || payload.Length <= MapTypeIndex)
            {
                stride = default;
                return false;
            }
            byte mapType = payload[MapTypeIndex];
            if (StartMapParser.TryParse(payload, out StartMapNotice notice))
            {
                stride = new StartMapStride(payload.Length, mapType, notice.Monsters.Count, notice.Items.Count, notice.Quads.Count);
            }
            else
            {
                stride = new StartMapStride(payload.Length, mapType, -1, -1, -1);
            }
            return true;
        }
    }
}
