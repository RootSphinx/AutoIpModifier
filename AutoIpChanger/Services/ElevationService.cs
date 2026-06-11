using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace AutoIpChanger.Services;

internal enum ElevationResult
{
    Started,
    Cancelled,
    Failed
}

internal static class ElevationService
{
    public static bool IsRunningAsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        WindowsPrincipal principal = new(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ElevationResult RestartAsAdministrator(string ipText, bool preserveDebugConsole, out string error)
    {
        error = string.Empty;
        string? executablePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            error = "无法获取当前程序路径。";
            return ElevationResult.Failed;
        }

        try
        {
            using var process = new Process();
            process.StartInfo.FileName = executablePath;
            process.StartInfo.UseShellExecute = true;
            process.StartInfo.Verb = "runas";
            process.StartInfo.Arguments = preserveDebugConsole
                ? $"-debug --ip {ipText}"
                : $"--ip {ipText}";

            App.Log($"请求管理员权限重启: {executablePath} {process.StartInfo.Arguments}");
            return process.Start() ? ElevationResult.Started : ElevationResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ElevationResult.Cancelled;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return ElevationResult.Failed;
        }
    }
}
