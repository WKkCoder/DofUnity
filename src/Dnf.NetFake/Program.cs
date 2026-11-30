namespace Dnf.NetFake;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // 严格模式:默认关;--strict 或环境变量 DNF_NETFAKE_STRICT=1 打开(环境变量让 online-e2e-mac.sh --dry 不改脚本就能开)
        if (!FakeCommandLine.TryParse(args, Environment.GetEnvironmentVariable(FakeStrictOptions.EnvironmentVariableName), out FakeCommandLine commandLine))
        {
            return Usage();
        }
        if (commandLine.Help)
        {
            Usage();
            return 0;
        }

        FakeChannelScenario scenario = commandLine.ToScenario();
        if (commandLine.Strict)
        {
            scenario.Strict.Log = Console.WriteLine;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

        using var stack = new LoopbackOnlineStack(scenario);
        if (!string.IsNullOrEmpty(commandLine.DevRootDir))
        {
            stack.WriteSyntheticDevRoot(commandLine.DevRootDir);
        }

        if (commandLine.Strict)
        {
            // 先于就绪行与就绪文件:连接进来之后的严格日志行不会排到这一行前面
            // 两个故障旋钮没给就不出现:默认的严格模式启动行字节不变
            string knobs = (commandLine.EplpRejectCode.HasValue ? " eplp_reject_code=" + commandLine.EplpRejectCode.Value : string.Empty)
                + (commandLine.WithholdReturnString ? " withhold_return_string=on" : string.Empty);
            Console.WriteLine("DNF_NETFAKE strict on load_timeout_s=" + commandLine.LoadTimeoutSeconds + " keepalive_s=" + commandLine.KeepaliveSeconds + knobs);
        }

        string readyText =
            "gateway_port=" + stack.GatewayPort + "\n" +
            "dir_port=" + stack.DirectoryPort + "\n" +
            "channel_port=" + stack.ChannelPort + "\n";

        if (!string.IsNullOrEmpty(commandLine.ReadyFile))
        {
            string tmp = commandLine.ReadyFile + ".tmp";
            File.WriteAllText(tmp, readyText);
            File.Move(tmp, commandLine.ReadyFile, overwrite: true);
        }
        Console.WriteLine("DNF_NETFAKE ready fault=" + commandLine.Fault + " rooms=" + commandLine.RoomCount + " monsters=" + commandLine.MonsterCount);

        try
        {
            await Task.Delay(Timeout.Infinite, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        Console.WriteLine("DNF_NETFAKE stop cmds=" + stack.ReceivedCommands.Count + " conns=" + stack.ChannelAcceptedConnections);
        return 0;
    }

    private static int Usage()
    {
        Console.WriteLine("用法: dnf-netfake [--ready-file <路径>] [--write-dev-root <目录>] [--fault none|auth_fail|select_refused|mid_disconnect|settle_incomplete|malformed_reply] [--return-signal area|noti2] [--rooms 1..8] [--monsters 1..16] [--dungeon-id <u16>] [--channel-name <名>] [--strict] [--load-timeout-seconds <1..86400>] [--keepalive-seconds <1..86400>] [--eplp-reject-code <1..255>] [--withhold-return-string]  (严格模式也可用环境变量 DNF_NETFAKE_STRICT=1 打开;--eplp-reject-code 让结算菜单命令 1/75 被拒、回 3 字节失败应答 [0, 码, 命令],--withhold-return-string 让回城命令(1/45、执行类 1/75)被受理但不推回城通知;这两个只在严格模式生效)");
        return 64;
    }
}
