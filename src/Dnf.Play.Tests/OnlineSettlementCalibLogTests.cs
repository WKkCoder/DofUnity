using System.Text.RegularExpressions;

namespace Dnf.Play.Tests;

/// <summary>
/// 结算阶段"校准行"(<see cref="OnlineSettlementLog.CalibReveal"/>、<see cref="OnlineSettlementLog.CalibEplp"/>,S-6)的逐字格式:
/// 统一前缀 <c>DNF_ONLINE stage=settle calib</c>、没有 <c>event=</c> 字段(e2e 校验器不把它当失败也不当阶段事件)、字段按序输出、
/// 只含计数、毫秒与枚举词,绝不含经验/金币/用时数值、物品号、副本号、角色名、IP、端口或路径。期望整行是手写的字面量。
/// </summary>
public sealed class OnlineSettlementCalibLogTests
{
    private const string C = "DNF_ONLINE stage=settle calib";

    private static readonly Regex RevealShape = new Regex(
        @"^DNF_ONLINE stage=settle calib reveal wait_ms=\d+ noti14=\d+ noti260=\d+ first_push_ms=(\d+|none)$", RegexOptions.CultureInvariant);

    private static readonly Regex EplpShape = new Regex(
        @"^DNF_ONLINE stage=settle calib eplp reply=[a-z]+ since_menu_ms=\d+ since_send_ms=\d+$", RegexOptions.CultureInvariant);

    [Fact]
    public void The_calibration_prefix_is_the_settle_prefix_plus_calib()
    {
        // 保护:校准行统一前缀就是结算前缀加 " calib"(没有 event= 字段)。
        Assert.Equal("DNF_ONLINE stage=settle", OnlineSettlementLog.Prefix);
        Assert.Equal(C, OnlineSettlementLog.CalibPrefix);
    }

    [Theory]
    [InlineData(5000L, 2, 1, 3950L, C + " reveal wait_ms=5000 noti14=2 noti260=1 first_push_ms=3950")]
    [InlineData(5000L, 0, 0, -1L, C + " reveal wait_ms=5000 noti14=0 noti260=0 first_push_ms=none")]
    [InlineData(5000L, 1, 0, 0L, C + " reveal wait_ms=5000 noti14=1 noti260=0 first_push_ms=0")]
    [InlineData(4000L, 12, 345, 123456L, C + " reveal wait_ms=4000 noti14=12 noti260=345 first_push_ms=123456")]
    [InlineData(0L, 0, 0, -1L, C + " reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none")]
    [InlineData(-1L, 0, 0, -1L, C + " reveal wait_ms=0 noti14=0 noti260=0 first_push_ms=none")]
    [InlineData(-9000L, 3, 4, -5L, C + " reveal wait_ms=0 noti14=3 noti260=4 first_push_ms=none")]
    [InlineData(60000L, 0, 1, 59999L, C + " reveal wait_ms=60000 noti14=0 noti260=1 first_push_ms=59999")]
    public void Reveal_line_lists_wait_noti14_noti260_and_first_push_in_order(long waitMs, int noti14, int noti260, long firstPushMs, string expected)
    {
        // 保护:翻牌校准行字段顺序固定(等待毫秒、NOTI/14 个数、NOTI/260 个数、第一条推送的毫秒);
        // 等待毫秒负数记 0;第一条推送还没收到(负数)写 none,0 毫秒是数字 0。
        Assert.Equal(expected, OnlineSettlementLog.CalibReveal(waitMs, noti14, noti260, firstPushMs));
    }

    [Theory]
    [InlineData("ok", 118L, 50L, C + " eplp reply=ok since_menu_ms=118 since_send_ms=50")]
    [InlineData("rejected", 100L, 32L, C + " eplp reply=rejected since_menu_ms=100 since_send_ms=32")]
    [InlineData("timeout", 368L, 300L, C + " eplp reply=timeout since_menu_ms=368 since_send_ms=300")]
    [InlineData("ok", 0L, 0L, C + " eplp reply=ok since_menu_ms=0 since_send_ms=0")]
    [InlineData("ok", -5L, -7L, C + " eplp reply=ok since_menu_ms=0 since_send_ms=0")]
    [InlineData(null, 7L, 8L, C + " eplp reply=unknown since_menu_ms=7 since_send_ms=8")]
    [InlineData("", 7L, 8L, C + " eplp reply=unknown since_menu_ms=7 since_send_ms=8")]
    [InlineData("ok", 5032L, 4L, C + " eplp reply=ok since_menu_ms=5032 since_send_ms=4")]
    public void Eplp_line_lists_reply_since_menu_and_since_send_in_order(string reply, long sinceMenuMs, long sinceSendMs, string expected)
    {
        // 保护:1/75 校准行字段顺序固定(回复词、距菜单就绪、距 1/75 发出);毫秒负数记 0;回复词空值写 unknown。
        Assert.Equal(expected, OnlineSettlementLog.CalibEplp(reply, sinceMenuMs, sinceSendMs));
    }

    [Fact]
    public void Calibration_lines_never_carry_an_event_field_or_a_failure_marker()
    {
        // 保护:校准行没有 event= 字段,也不含 e2e 校验器当失败的任何字样(" event=fail"、" result=fail "、"Exception:"、"Exception at"),
        // 不管字段取什么值;而且整行只由前缀、固定字段名、数字与枚举词组成(正则逐字核对,放不进任何数值之外的内容)。
        string[] lines =
        {
            OnlineSettlementLog.CalibReveal(5000, 2, 1, 3950),
            OnlineSettlementLog.CalibReveal(0, 0, 0, -1),
            OnlineSettlementLog.CalibReveal(-1, int.MaxValue, int.MaxValue, long.MaxValue),
            OnlineSettlementLog.CalibEplp("ok", 118, 50),
            OnlineSettlementLog.CalibEplp("rejected", 0, 0),
            OnlineSettlementLog.CalibEplp("timeout", long.MaxValue, long.MaxValue),
        };
        foreach (string line in lines)
        {
            Assert.StartsWith(OnlineSettlementLog.CalibPrefix + " ", line, StringComparison.Ordinal);
            Assert.DoesNotContain(" event=", line, StringComparison.Ordinal);
            Assert.DoesNotContain(" result=fail ", line, StringComparison.Ordinal);
            Assert.DoesNotContain("Exception:", line, StringComparison.Ordinal);
            Assert.DoesNotContain("Exception at", line, StringComparison.Ordinal);
            Assert.True(RevealShape.IsMatch(line) || EplpShape.IsMatch(line), line);
        }
    }

    [Fact]
    public void Large_values_are_written_as_plain_digits_without_separators()
    {
        // 保护:大数一律是纯数字(没有千分位或其他分隔符),整行仍符合固定形状。
        string reveal = OnlineSettlementLog.CalibReveal(5000, 1234, 5678, 1234567);
        string eplp = OnlineSettlementLog.CalibEplp("ok", 1234567, 8901);

        Assert.Equal(C + " reveal wait_ms=5000 noti14=1234 noti260=5678 first_push_ms=1234567", reveal);
        Assert.Equal(C + " eplp reply=ok since_menu_ms=1234567 since_send_ms=8901", eplp);
    }
}
