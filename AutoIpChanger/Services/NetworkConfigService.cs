using System.Diagnostics;

namespace AutoIpChanger.Services;

internal static class NetworkConfigService
{
    public static async Task<(bool Success, string Output)> SetStaticNetworkAsync(
        string interfaceName,
        string ip,
        string subnetMask,
        string gateway,
        string dns1,
        string dns2)
    {
        var outputs = new List<string>();

        var addressResult = await RunNetshAsync(
            "interface",
            "ip",
            "set",
            "address",
            $"name={interfaceName}",
            "static",
            ip,
            subnetMask,
            gateway);
        outputs.Add($"set address: {addressResult.Output}");
        App.Log($"netsh set address success={addressResult.Success}: {addressResult.Output}");
        if (!addressResult.Success)
        {
            return (false, string.Join(Environment.NewLine, outputs));
        }

        var dns1Result = await RunNetshAsync(
            "interface",
            "ip",
            "set",
            "dns",
            $"name={interfaceName}",
            "static",
            $"addr={dns1}");
        outputs.Add($"set dns: {dns1Result.Output}");
        App.Log($"netsh set dns success={dns1Result.Success}: {dns1Result.Output}");
        if (!dns1Result.Success)
        {
            return (false, string.Join(Environment.NewLine, outputs));
        }

        if (!string.Equals(dns2, "0.0.0.0", StringComparison.Ordinal))
        {
            var dns2Result = await RunNetshAsync(
                "interface",
                "ip",
                "add",
                "dns",
                $"name={interfaceName}",
                $"addr={dns2}",
                "index=2");
            outputs.Add($"add dns: {dns2Result.Output}");
            App.Log($"netsh add dns success={dns2Result.Success}: {dns2Result.Output}");
            if (!dns2Result.Success)
            {
                return (false, string.Join(Environment.NewLine, outputs));
            }
        }

        return (true, string.Join(Environment.NewLine, outputs));
    }

    private static async Task<(bool Success, string Output)> RunNetshAsync(params string[] arguments)
    {
        try
        {
            using var process = new Process();
            process.StartInfo.FileName = "netsh.exe";
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;

            foreach (string argument in arguments)
            {
                process.StartInfo.ArgumentList.Add(argument);
            }

            App.Log($"执行 netsh {string.Join(" ", arguments)}");
            process.Start();
            string output = await process.StandardOutput.ReadToEndAsync();
            string error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            string text = (output + Environment.NewLine + error).Trim();
            return (process.ExitCode == 0, text);
        }
        catch (Exception ex)
        {
            App.Log($"执行 netsh 异常: {ex.Message}");
            return (false, ex.Message);
        }
    }
}
