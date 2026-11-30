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
            // 两个故障旋钮没给就不出现:默认的严格模式启动行字节不变(见 FakeCommandLine.StrictStartLine)
            Console.WriteLine(commandLine.StrictStartLine());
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
        Console.WriteLine(FakeCommandLine.UsageText);
        return 64;
    }
}
