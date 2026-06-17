namespace AutoIpChanger.Services;

internal static class StartupArguments
{
    public static bool IsDebugEnabled()
    {
        return Environment.GetCommandLineArgs()
            .Skip(1)
            .Any(argument =>
                string.Equals(argument, "-debug", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(argument, "--debug", StringComparison.OrdinalIgnoreCase));
    }

    public static bool TryGetStartupIp(out uint ip)
    {
        ip = 0;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--ip", StringComparison.OrdinalIgnoreCase))
            {
                return IpAddressHelper.TryParseIp(args[i + 1], out ip);
            }
        }

        return false;
    }
}
