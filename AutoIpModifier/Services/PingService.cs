using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AutoIpChanger.Services;

internal sealed record PingResult(
    bool Success,
    long? LatencyMilliseconds,
    string RawLine,
    DateTime Timestamp,
    bool IsApipa = false)
{
    public bool Success { get; } = Success;
    public long? LatencyMilliseconds { get; } = LatencyMilliseconds;
    public string RawLine { get; } = RawLine;
    public DateTime Timestamp { get; } = Timestamp;
    public bool IsApipa { get; } = IsApipa;
}

internal sealed class ContinuousPingSession : IAsyncDisposable
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private Process? _process;
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _readTask;
    private bool _isApipa;

    public bool IsRunning => _process is { HasExited: false };

    public Task StartAsync(
        string sourceIp,
        string targetIp,
        int timeoutMilliseconds,
        Action<PingResult> onResult,
        Action<string> onRawLine)
    {
        if (_process != null)
        {
            throw new InvalidOperationException("Ping session is already running.");
        }

        _cancellationTokenSource = new CancellationTokenSource();
        _isApipa = sourceIp?.StartsWith("169.") ?? false;
        var process = new Process();
        process.StartInfo.FileName = "ping.exe";
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.CreateNoWindow = true;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        string argumentsText = $"-t -w {timeoutMilliseconds} -S {sourceIp} {targetIp}";
        process.StartInfo.Arguments = argumentsText;

        process.Start();
        _process = process;
        App.Log($"持续 ping 已启动: source={sourceIp}, target={targetIp}, timeout={timeoutMilliseconds}ms");

        CancellationToken cancellationToken = _cancellationTokenSource.Token;
        _readTask = Task.WhenAll(
            ReadOutputAsync(process, cancellationToken, onResult, onRawLine),
            ReadErrorAsync(process, cancellationToken, onRawLine));

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        Process? process = _process;
        _cancellationTokenSource?.Cancel();

        try
        {
            if (process is { HasExited: false })
            {
                try
                {
                    process.Kill();
                }
                catch (InvalidOperationException)
                {
                }

                bool exited = process.WaitForExit((int)StopTimeout.TotalMilliseconds);
                if (!exited)
                {
                    App.Log("等待持续 ping 进程退出超时");
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Exception ex)
        {
            App.Log($"停止持续 ping 进程失败: {ex.Message}");
        }

        if (_readTask != null)
        {
            try
            {
                bool completed = await Task.WhenAny(_readTask, Task.Delay(StopTimeout)) == _readTask;
                if (!completed)
                {
                    App.Log("等待持续 ping 输出读取结束超时");
                }
            }
            catch (Exception ex)
            {
                App.Log($"等待持续 ping 读取结束失败: {ex.Message}");
            }
        }

        _process?.Dispose();
        _process = null;
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;
        _readTask = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    private async Task ReadOutputAsync(
        Process process,
        CancellationToken cancellationToken,
        Action<PingResult> onResult,
        Action<string> onRawLine)
    {
        while (!cancellationToken.IsCancellationRequested && !process.HasExited)
        {
            string? line = await process.StandardOutput.ReadLineAsync();
            if (line == null)
            {
                break;
            }

            onRawLine(line);
            PingResult? result = TryParseResultLine(line);
            if (result != null)
            {
                onResult(result);
            }
        }
    }

    private static async Task ReadErrorAsync(
        Process process,
        CancellationToken cancellationToken,
        Action<string> onRawLine)
    {
        while (!cancellationToken.IsCancellationRequested && !process.HasExited)
        {
            string? line = await process.StandardError.ReadLineAsync();
            if (line == null)
            {
                break;
            }

            onRawLine(line);
        }
    }

    private PingResult? TryParseResultLine(string line)
    {
        string trimmedLine = line.Trim();
        if (trimmedLine.Length == 0)
        {
            return null;
        }

        Match match = Regex.Match(trimmedLine, @"(?:time|时间)[=<]\s*(\d+)\s*ms|(\d+)\s*ms", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            string value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            if (long.TryParse(value, out long milliseconds))
            {
                return new PingResult(true, milliseconds, line, DateTime.Now, _isApipa);
            }
        }

        if (IsLossLine(trimmedLine))
        {
            return new PingResult(false, null, line, DateTime.Now, _isApipa);
        }

        return null;
    }

    private static bool IsLossLine(string line)
    {
        string lowerLine = line.ToLowerInvariant();
        return lowerLine.Contains("timed out") ||
               lowerLine.Contains("unreachable") ||
               lowerLine.Contains("failure") ||
               lowerLine.Contains("could not find host") ||
               lowerLine.Contains("超时") ||
               lowerLine.Contains("无法访问") ||
               lowerLine.Contains("一般故障");
    }
}
