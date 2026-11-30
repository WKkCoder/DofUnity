using Dnf.Net.Session;
using static Dnf.Net.Tests.OnlineSwitchTestKit;

namespace Dnf.Net.Tests;

/// <summary>
/// 探针 <c>orchestrated --slot K</c> 开关:取值解析(纯函数)、与另两个开关并存时的解析、用法错误的次序与"不读配置",以及 <c>Prepare</c> 把它交还给调用方而不写进设置。
/// 与 <c>--client-version</c>、<c>--server-group</c> 同一约定:纯十进制、越界是错、缺值是错、重复是错(值相同也算),用法错误一律只打一行、退出码 64、不读本地配置。
/// 期望值全是字面量。
/// </summary>
public sealed class OnlineProbeSlotKnobTests
{
    private static string[] Args(string line)
    {
        return line.Length == 0 ? Array.Empty<string>() : line.Split(' ');
    }

    private sealed class Loader
    {
        internal int Calls;
        internal bool Succeeds = true;
        internal OnlineEntrySettings Settings = OnlineSwitchTestKit.Settings(clientVersion: 7, serverGroup: 9);

        internal bool Load(string repoRoot, out OnlineEntrySettings settings, out string problem)
        {
            Calls++;
            settings = Succeeds ? Settings : null;
            problem = Succeeds ? null : "SYNTH-PROBLEM-TEXT";
            return Succeeds;
        }
    }

    // ======== 一、取值边界(纯函数) ========

    [Theory]
    [InlineData("0", true, 0)]                        // 下界
    [InlineData("1", true, 1)]
    [InlineData("5", true, 5)]                        // 上界 = DefaultMaxSlots - 1
    [InlineData("6", false, 0)]                       // 上界加 1
    [InlineData("7", false, 0)]
    [InlineData("255", false, 0)]                     // 线上槽号字节的最大值也不收:探针只许选缺省编排本来会试的槽
    [InlineData("999999999", false, 0)]               // 9 位,远超上界
    [InlineData("0000005", true, 5)]                  // 前导零:与十进制数值相同
    [InlineData("000000005", true, 5)]                // 9 位:刚好在文本长度上限内
    [InlineData("0000000005", false, 0)]              // 10 位:超过文本长度上限
    [InlineData("-1", false, 0)]                      // 不认负号
    [InlineData("+1", false, 0)]                      // 不认正号
    [InlineData(" 1", false, 0)]                      // 不认空白
    [InlineData("1 ", false, 0)]
    [InlineData("0x1", false, 0)]                     // 不认十六进制
    [InlineData("1e0", false, 0)]
    [InlineData("1.0", false, 0)]
    [InlineData("１", false, 0)]                       // 全角数字不是十进制数字
    [InlineData("abc", false, 0)]
    [InlineData("", false, 0)]
    [InlineData(null, false, 0)]
    public void Slot_accepts_only_zero_to_five(string text, bool ok, int expected)
    {
        Assert.Equal(ok, OnlineProbeKnobParser.TryParseSlot(text, out int value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void The_slot_upper_bound_is_the_default_MaxSlots_minus_one()
    {
        Assert.Equal(6, OnlineEntrySettings.DefaultMaxSlots);
        Assert.Equal(OnlineEntrySettings.DefaultMaxSlots, new OnlineEntrySettings().MaxSlots);
        Assert.True(OnlineProbeKnobParser.TryParseSlot((OnlineEntrySettings.DefaultMaxSlots - 1).ToString(), out _));
        Assert.False(OnlineProbeKnobParser.TryParseSlot(OnlineEntrySettings.DefaultMaxSlots.ToString(), out _));
    }

    // ======== 二、orchestrated 命令行里的 --slot ========

    [Theory]
    [InlineData("")]
    [InlineData("synth-root")]
    [InlineData("synth-root --stay 5")]
    [InlineData("--stay 5 --try-dungeon 1 2 3 4")]
    [InlineData("--client-version 3 --server-group 4")]
    public void Without_slot_the_slot_stays_unset(string line)
    {
        Assert.True(OnlineOrchestratedKnobs.TryParse(Args(line), out OnlineOrchestratedKnobs knobs, out OnlineProbeArgumentProblem problem));

        Assert.Equal(OnlineProbeArgumentProblem.None, problem);
        Assert.Null(knobs.Slot);
    }

    [Theory]
    [InlineData("--slot 3", 3)]
    [InlineData("--slot 0", 0)]                                              // 显式 0:有值,只选 0 号槽
    [InlineData("--slot 5", 5)]
    [InlineData("synth-root --slot 2 --stay 7", 2)]
    [InlineData("--stay 7 --slot 4", 4)]
    [InlineData("--client-version 42435 --slot 1 --server-group 5", 1)]      // 三个开关任意次序
    [InlineData("--slot 1 --server-group 5 --client-version 42435", 1)]
    public void Slot_is_read_next_to_the_other_options(string line, int expected)
    {
        Assert.True(OnlineOrchestratedKnobs.TryParse(Args(line), out OnlineOrchestratedKnobs knobs, out OnlineProbeArgumentProblem problem));

        Assert.Equal(OnlineProbeArgumentProblem.None, problem);
        Assert.NotNull(knobs.Slot);
        Assert.Equal(expected, knobs.Slot);
    }

    [Fact]
    public void Slot_does_not_disturb_the_other_two_knobs()
    {
        Assert.True(OnlineOrchestratedKnobs.TryParse(Args("--client-version 42435 --slot 4 --server-group 17"), out OnlineOrchestratedKnobs knobs, out _));

        Assert.Equal(42435u, knobs.ClientVersion);        // 0xA5C3
        Assert.Equal((ushort)17, knobs.ServerGroup);
        Assert.Equal(4, knobs.Slot);

        Assert.True(OnlineOrchestratedKnobs.TryParse(Args("--client-version 1 --server-group 2"), out knobs, out _));
        Assert.Equal(1u, knobs.ClientVersion);
        Assert.Equal((ushort)2, knobs.ServerGroup);
        Assert.Null(knobs.Slot);
    }

    [Theory]
    [InlineData("--slot", OnlineProbeArgumentProblem.BadSlot)]                                   // 缺值
    [InlineData("--slot abc", OnlineProbeArgumentProblem.BadSlot)]                               // 非数字
    [InlineData("--slot 6", OnlineProbeArgumentProblem.BadSlot)]                                 // 上界加 1
    [InlineData("--slot -1", OnlineProbeArgumentProblem.BadSlot)]
    [InlineData("--slot --client-version 3", OnlineProbeArgumentProblem.BadSlot)]                // 值被写成了下一个选项
    [InlineData("--client-version 3 --slot", OnlineProbeArgumentProblem.BadSlot)]                // 末尾缺值
    [InlineData("--client-version 1 --server-group 2 --slot 9", OnlineProbeArgumentProblem.BadSlot)]  // 前面两个合规不能掩盖它
    [InlineData("--slot 1 --slot 1", OnlineProbeArgumentProblem.DuplicateOption)]                // 值相同也算重复
    [InlineData("--slot 1 --slot 2", OnlineProbeArgumentProblem.DuplicateOption)]
    [InlineData("--slot 0 --client-version 7 --slot 0", OnlineProbeArgumentProblem.DuplicateOption)]
    [InlineData("--slot 1 --client-version abc", OnlineProbeArgumentProblem.BadClientVersion)]   // --slot 合规不能掩盖后面的错
    [InlineData("--slot 1 --server-group 99", OnlineProbeArgumentProblem.BadServerGroup)]
    public void Orchestrated_rejects_bad_slot_values_and_duplicates(string line, OnlineProbeArgumentProblem expected)
    {
        Assert.False(OnlineOrchestratedKnobs.TryParse(Args(line), out OnlineOrchestratedKnobs knobs, out OnlineProbeArgumentProblem problem));

        Assert.Equal(expected, problem);
        Assert.Null(knobs);
    }

    [Fact]
    public void Applying_the_knobs_never_writes_the_slot_into_the_settings()
    {
        OnlineEntrySettings settings = OnlineSwitchTestKit.Settings(clientVersion: 7, serverGroup: 9);
        settings.MaxSlots = 4;
        Assert.True(OnlineOrchestratedKnobs.TryParse(Args("--slot 2"), out OnlineOrchestratedKnobs knobs, out _));

        knobs.ApplyTo(settings);

        Assert.Equal(4, settings.MaxSlots);                // 槽号是进城调用的参数,不改逐槽试的槽数
        Assert.Equal(7u, settings.ClientVersion);
        Assert.Equal((ushort)9, settings.ServerGroup);
    }

    // ======== 三、Prepare:用法错误、不读配置、把槽号交还 ========

    [Theory]
    [InlineData("--slot 3", 3)]
    [InlineData("--slot 0", 0)]
    [InlineData("synth-root --slot 5 --stay 9", 5)]
    public void Prepare_hands_the_slot_back_and_leaves_the_loaded_settings_alone(string line, int expectedSlot)
    {
        var loader = new Loader();
        var lines = new List<string>();

        int code = OnlineOrchestratedSetup.Prepare(Args(line), DefaultRoot, loader.Load, lines.Add, out OnlineEntrySettings settings, out int? slot);

        Assert.Equal(0, code);
        Assert.Empty(lines);
        Assert.Same(loader.Settings, settings);
        Assert.Equal(expectedSlot, slot);
        Assert.Equal(7u, settings.ClientVersion);          // 没给的两个开关不动
        Assert.Equal((ushort)9, settings.ServerGroup);
        Assert.Equal(OnlineEntrySettings.DefaultMaxSlots, settings.MaxSlots);
        Assert.Equal(1, loader.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("synth-root --stay 5")]
    [InlineData("--client-version 3 --server-group 4")]
    public void Prepare_without_slot_returns_a_null_slot(string line)
    {
        var loader = new Loader();

        int code = OnlineOrchestratedSetup.Prepare(Args(line), DefaultRoot, loader.Load, _ => { }, out OnlineEntrySettings settings, out int? slot);

        Assert.Equal(0, code);
        Assert.NotNull(settings);
        Assert.Null(slot);
    }

    [Theory]
    [InlineData("--slot")]
    [InlineData("--slot abc")]
    [InlineData("--slot 6")]
    [InlineData("--slot -1")]
    [InlineData("--slot 1 --slot 1")]
    [InlineData("synth-root --client-version 3 --slot 7 --stay 3")]
    public void Prepare_prints_one_usage_line_exits_64_and_never_touches_the_loader_for_a_bad_slot(string line)
    {
        var loader = new Loader { Succeeds = false };      // 就算会失败也不该被调用:用法错误优先于装配失败
        var lines = new List<string>();

        int code = OnlineOrchestratedSetup.Prepare(Args(line), DefaultRoot, loader.Load, lines.Add, out OnlineEntrySettings settings, out int? slot);

        Assert.Equal(64, code);
        Assert.Equal(new[] { OnlineOrchestratedSetup.UsageLine }, lines);
        Assert.Equal(0, loader.Calls);
        Assert.Null(settings);
        Assert.Null(slot);
    }

    [Fact]
    public void Prepare_reports_a_settings_failure_with_exit_2_and_no_slot()
    {
        var loader = new Loader { Succeeds = false };
        var lines = new List<string>();

        int code = OnlineOrchestratedSetup.Prepare(Args("--slot 2"), DefaultRoot, loader.Load, lines.Add, out OnlineEntrySettings settings, out int? slot);

        Assert.Equal(2, code);
        Assert.Equal(new[] { "装配失败: SYNTH-PROBLEM-TEXT" }, lines);
        Assert.Null(settings);
        Assert.Null(slot);
        Assert.Equal(1, loader.Calls);
    }

    [Fact]
    public void The_five_argument_Prepare_still_works_and_applies_the_other_knobs_next_to_a_slot()
    {
        var loader = new Loader();
        var lines = new List<string>();

        int code = OnlineOrchestratedSetup.Prepare(Args("--slot 2 --server-group 17"), DefaultRoot, loader.Load, lines.Add, out OnlineEntrySettings settings);

        Assert.Equal(0, code);
        Assert.Empty(lines);
        Assert.Equal((ushort)17, settings.ServerGroup);
        Assert.Equal(7u, settings.ClientVersion);
    }

    [Fact]
    public void The_five_argument_Prepare_also_rejects_a_bad_slot_with_the_usage_line()
    {
        var loader = new Loader();
        var lines = new List<string>();

        int code = OnlineOrchestratedSetup.Prepare(Args("--slot 6"), DefaultRoot, loader.Load, lines.Add, out OnlineEntrySettings settings);

        Assert.Equal(64, code);
        Assert.Equal(new[] { OnlineOrchestratedSetup.UsageLine }, lines);
        Assert.Equal(0, loader.Calls);
        Assert.Null(settings);
    }

    [Fact]
    public void The_usage_line_names_the_slot_knob_and_keeps_the_old_ones()
    {
        Assert.Contains("--slot <0.." + (OnlineEntrySettings.DefaultMaxSlots - 1) + ">", OnlineOrchestratedSetup.UsageLine);
        Assert.Contains("--client-version <u32>", OnlineOrchestratedSetup.UsageLine);
        Assert.Contains("--server-group <0..17>", OnlineOrchestratedSetup.UsageLine);
        Assert.Contains("--stay N", OnlineOrchestratedSetup.UsageLine);
        Assert.Contains("orchestrated [仓库根]", OnlineOrchestratedSetup.UsageLine);
    }

    [Fact]
    public void The_switch_command_does_not_know_the_slot_option()
    {
        Assert.False(OnlineSwitchArguments.TryParse(Args("--to-index 0 --slot 1"), out OnlineSwitchArguments parsed, out OnlineProbeArgumentProblem problem));

        Assert.Null(parsed);
        Assert.Equal(OnlineProbeArgumentProblem.UnknownArgument, problem);
    }
}
