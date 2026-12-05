using Dnf.Net.Session;

namespace Dnf.NetFake.Tests;

/// <summary>
/// 假服结算通知 0x23(<see cref="FakeWireCodec.BuildSettlementB23"/>)的"假服编码 ↔ 宿主解析"往返测试:用宿主自己的解析器
/// <see cref="SettlementNoticeBParser"/> 把假服编出来的载荷读回来。
/// 背景:早先假服把经验分项写成"16 个 i32 再接 u8 活动类型",而权威布局(证据台账 E-415,经验分项 65 字节)与宿主解析器
/// (<c>ExpKindAfter = 4</c>)都是"4 个 i32、1 个 u8 活动类型、12 个 i32"。两边总长相同,后面的字段不会错位,所以没有任何测试发现;
/// 宿主把假服的活动类型字节读成了第 16 个 i32 的最高字节,结算页的"特权附加经验"显示成一个巨大的乱数。
/// 这组测试钉住:前两项经验读回输入、其余经验分项全是 0(尤其是"特权附加经验")、活动类型是 1、金币奖励槽读回输入;
/// 另有一对反例(旧布局会被宿主读成乱数,证明这组检查本身不空转)和一条字节级对照(新旧载荷只差活动类型字节的位置)。数字全是合成值。
/// </summary>
public sealed class FakeSettlementNoticeRoundTripTests
{
    // 宿主结算页模型(OnlineSettlementSummaryBuilder)的具名经验键里,"特权附加经验"(premium_extra)是经验分项的第 15 项(下标从 0 数)。
    private const int PremiumExtraIndex = 15;

    // 假服载荷的总长:经验分项 65 + 任务物品个数 1 + 奖励槽 12(1 个有金币的 9 字节 + 3 个空槽各 1 字节)+ 接收值 4 + 保留字段 16 + 特权槽 4 + 末尾 4。
    private const int PayloadLength = 106;

    // 宿主解析器读到的长度:载荷最短 89 字节,加上"状态 1"的奖励槽多出来的 8 字节(没有任务物品、没有带物品的奖励槽)。
    private const int ParsedLength = 97;

    // 假服载荷尾部比宿主读序多出来的字节数:假服把"保留字段"写成 4 个 i32、宿主读 4 个 u8,另有末尾四个字节;宿主读完最后一个标志就停,
    // 容忍这段尾巴,所以不影响解析。这是预先存在的、与活动类型字节无关的差异,按"其余字节不变"没有改,这里钉成当前值——
    // 将来要把假服的尾部对齐到宿主读序时,要有意识地同步改这里(以及 NetFakeDefaultModeGoldenTests 的摘要)。
    private const int KnownTrailingBytes = PayloadLength - ParsedLength;

    [Fact]
    public void Round_trip_with_the_default_arguments()
    {
        // 默认参数就是假服真实运行时发出去的那一份
        AssertRoundTrip(FakeWireCodec.BuildSettlementB23(), 1200, 300, 5500);
    }

    [Theory]
    [InlineData(4321, 987, 2468)]
    [InlineData(0, 0, 0)]                           // 全零:活动类型字节是载荷里唯一非零的经验分项字节,放错位置一定露出来
    [InlineData(0x01020304, 0x05060708, 0x090A0B0C)] // 每个字节都不同:字节序或位置读错会露出来
    public void Round_trip_with_other_inputs(int baseExp, int rankBonusExp, int goldReward)
    {
        AssertRoundTrip(FakeWireCodec.BuildSettlementB23(baseExp, rankBonusExp, goldReward), baseExp, rankBonusExp, goldReward);
    }

    [Fact]
    public void Special_privilege_extra_exp_is_zero_and_never_the_kind_byte()
    {
        // 这就是原来的缺陷:活动类型字节 1 被读成"特权附加经验"的最高字节。现在必须是 0。
        Assert.True(SettlementNoticeBParser.TryParse(FakeWireCodec.BuildSettlementB23(), out SettlementNoticeB notice));
        Assert.Equal(0, notice.ExpValues[PremiumExtraIndex]);
        Assert.Equal((byte)1, notice.ExpKind);
    }

    [Fact]
    public void Payload_length_is_unchanged_by_the_layout_fix()
    {
        // 活动类型字节只是挪了位置,总长不变(旧布局也是同一个长度),所以宿主解析不会错位
        Assert.Equal(PayloadLength, FakeWireCodec.BuildSettlementB23().Length);
        Assert.Equal(PayloadLength, FakeWireCodec.BuildSettlementB23(4321, 987, 2468).Length);
        Assert.Equal(PayloadLength, LegacyPayload(1200, 300, 5500).Length);
    }

    [Fact]
    public void Legacy_layout_is_misread_by_the_host_parser()
    {
        // 反例:旧布局(16 个 i32 再接 u8)交给宿主解析器——解析仍然成功(总长一样),但活动类型字节落进了第 16 个 i32 的最高字节。
        // 这条证明上面的往返检查不是空转:真有人把布局写回旧样子,它会在"特权附加经验"与"活动类型"上同时失败。
        Assert.True(SettlementNoticeBParser.TryParse(LegacyPayload(1200, 300, 5500), out SettlementNoticeB notice));
        Assert.Equal(1200, notice.ExpValues[0]);
        Assert.Equal(300, notice.ExpValues[1]);
        Assert.Equal(0x01000000, notice.ExpValues[PremiumExtraIndex]);
        Assert.Equal((byte)0, notice.ExpKind);
    }

    [Theory]
    [InlineData(1200, 300, 5500)]
    [InlineData(4321, 987, 2468)]
    public void Fixed_payload_differs_from_the_legacy_payload_only_in_the_position_of_the_kind_byte(int baseExp, int rankBonusExp, int goldReward)
    {
        // 字节级对照:除了活动类型字节(现在在偏移 16,原来在偏移 64)以外,每个字节都和旧写法一样——
        // 任务物品个数、奖励槽、接收值、保留字段、特权槽、末尾四个字节都没动。
        byte[] fixedPayload = FakeWireCodec.BuildSettlementB23(baseExp, rankBonusExp, goldReward);
        byte[] legacy = LegacyPayload(baseExp, rankBonusExp, goldReward);

        Assert.Equal(legacy.Length, fixedPayload.Length);
        var differing = new List<int>();
        for (int i = 0; i < fixedPayload.Length; i++)
        {
            if (fixedPayload[i] != legacy[i])
            {
                differing.Add(i);
            }
        }

        Assert.Equal(new[] { 16, 64 }, differing.ToArray());
        Assert.Equal((byte)1, fixedPayload[16]);
        Assert.Equal((byte)0, fixedPayload[64]);
        Assert.Equal((byte)0, legacy[16]);
        Assert.Equal((byte)1, legacy[64]);
    }

    private static void AssertRoundTrip(byte[] payload, int baseExp, int rankBonusExp, int goldReward)
    {
        Assert.True(SettlementNoticeBParser.TryParse(payload, out SettlementNoticeB notice), "宿主解析器读不了假服的结算通知");

        // 经验分项:前两项读回输入,其余 14 项全是 0
        Assert.Equal(SettlementNoticeB.ExpValueCount, notice.ExpValues.Count);
        Assert.Equal(baseExp, notice.ExpValues[0]);
        Assert.Equal(rankBonusExp, notice.ExpValues[1]);
        Assert.Equal(baseExp, notice.BaseExp);
        Assert.Equal(rankBonusExp, notice.RankBonusExp);
        for (int i = 2; i < notice.ExpValues.Count; i++)
        {
            Assert.True(notice.ExpValues[i] == 0, "经验分项第 " + i + " 项应当是 0,实际是 " + notice.ExpValues[i]);
        }

        Assert.Equal(0, notice.ExpValues[PremiumExtraIndex]); // 结算页上的"特权附加经验"
        Assert.Equal((byte)1, notice.ExpKind);                // 活动类型

        // 任务物品个数 0;4 个奖励槽里只有槽 0 有金币,读回输入
        Assert.Empty(notice.QuestItems);
        Assert.Equal(SettlementNoticeB.RewardSlotCount, notice.Rewards.Count);
        Assert.Equal((byte)1, notice.Rewards[0].Status);
        Assert.Equal(0, notice.Rewards[0].Reserved);
        Assert.Equal(goldReward, notice.Rewards[0].Value);
        Assert.False(notice.Rewards[0].HasItem);
        for (int i = 1; i < notice.Rewards.Count; i++)
        {
            Assert.Equal((byte)0, notice.Rewards[i].Status);
            Assert.Equal(0, notice.Rewards[i].Value);
        }

        // 接收值、保留字节、特权槽、比例与三个标志都是 0 / 空
        Assert.Equal(0, notice.ReceiverValue);
        Assert.Equal(4, notice.ReservedBytes.Count);
        Assert.All(notice.ReservedBytes, b => Assert.Equal((byte)0, b));
        Assert.Equal(SettlementNoticeB.RewardSlotCount, notice.PremiumRewards.Count);
        Assert.All(notice.PremiumRewards, r => Assert.Equal((byte)0, r.Status));
        Assert.Equal(0, notice.Percent);
        Assert.False(notice.IsReturnUserParty);
        Assert.False(notice.IsEventCharacParty);
        Assert.False(notice.HasDeadUserPenalty);

        // 解析器读到的长度与尾巴:读完全部字段(89 + 状态 1 奖励槽的 8 = 97 字节),剩下的就是假服已知的那段尾巴
        Assert.Equal(PayloadLength, payload.Length);
        Assert.Equal(ParsedLength, payload.Length - notice.TrailingByteCount);
        Assert.Equal(KnownTrailingBytes, notice.TrailingByteCount);
    }

    /// <summary>
    /// 旧写法(已修掉的缺陷)的载荷:16 个 i32 之后才写 u8 活动类型,其余部分与现行写法一字不差。
    /// 用手写的小端写入器拼,不借用假服自己的构造器(免得两边同错而互相掩盖)。
    /// </summary>
    private static byte[] LegacyPayload(int baseExp, int rankBonusExp, int goldReward)
    {
        var w = new LittleEndianWriter();
        w.I32(baseExp).I32(rankBonusExp);
        for (int i = 2; i < 16; i++)
        {
            w.I32(0);
        }

        w.U8(1).U8(0);                 // 活动类型(旧位置:第 16 个 i32 之后)、任务物品个数
        w.U8(1).I32(0).I32(goldReward); // 奖励槽 0:状态 1、保留位、金币
        w.U8(0).U8(0).U8(0);           // 奖励槽 1..3
        w.I32(0);                      // 接收值
        w.I32(0).I32(0).I32(0).I32(0); // 保留字段
        w.U8(0).U8(0).U8(0).U8(0);     // 4 个特权槽
        w.U8(85).U8(1).U8(0).U8(1);    // 末尾四个字节
        return w.ToArray();
    }

    private sealed class LittleEndianWriter
    {
        private readonly List<byte> _bytes = new List<byte>();

        public LittleEndianWriter U8(int value)
        {
            _bytes.Add((byte)value);
            return this;
        }

        public LittleEndianWriter I32(int value)
        {
            _bytes.Add((byte)value);
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)(value >> 16));
            _bytes.Add((byte)(value >> 24));
            return this;
        }

        public byte[] ToArray()
        {
            return _bytes.ToArray();
        }
    }
}
