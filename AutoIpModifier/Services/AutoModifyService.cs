using System.Collections.Concurrent;

namespace AutoIpChanger.Services;

public sealed class AutoModifyService : IAsyncDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ExecuteCooldown = TimeSpan.FromSeconds(8);

    private readonly ConcurrentQueue<bool> _pingResults = new();
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _loopTask;
    private bool _isExecuting;
    private DateTime _lastExecuteAt = DateTime.MinValue;
    private volatile bool _isApipa;

    public bool State { get; private set; }
    public bool AutoModifyOnApipa { get; set; } = true;
    internal Action<PingResult>? PingResultReceived;
    public Func<Task>? ExecuteAction { get; set; }

    public void Switch()
    {
        if (!ElevationService.IsRunningAsAdministrator())
        {
            State = false;
            _ = CloseAsync();
            App.Log("启动失败,缺少管理员权限.");
            return;
        }

        if (State)
        {
            State = false;
            _ = CloseAsync();
        }
        else
        {
            State = true;
            Open();
        }
    }

    private void Open()
    {
        _ = CloseAsync();

        App.Log("开始自动配置");
        _lastExecuteAt = DateTime.MinValue;
        _cancellationTokenSource = new CancellationTokenSource();
        _loopTask = MainLoopAsync(_cancellationTokenSource.Token);
    }

    private async Task CloseAsync()
    {
        App.Log("停止自动配置");
        if (_cancellationTokenSource == null)
        {
            return;
        }

        CancellationTokenSource cancellationTokenSource = _cancellationTokenSource;
        Task? loopTask = _loopTask;
        _cancellationTokenSource = null;
        _loopTask = null;
        cancellationTokenSource.Cancel();

        try
        {
            if (loopTask != null)
            {
                await loopTask;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cancellationTokenSource.Dispose();
        }
    }

    private async Task MainLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (ShouldExecute())
                {
                    await ExecuteAsync();
                }

                await Task.Delay(CheckInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            State = false;
            App.Log($"自动配置循环异常: {ex.Message}");
        }
    }

    private bool ShouldExecute()
    {
        if (_isExecuting || DateTime.Now - _lastExecuteAt < ExecuteCooldown)
        {
            return false;
        }

        if (AutoModifyOnApipa && _isApipa)
        {
            return true;
        }

        int total = _pingResults.Count;
        return total >= 10 && _pingResults.Count(success => !success) / (float)total > 0.3f;
    }

    private async Task ExecuteAsync()
    {
        _isExecuting = true;
        _lastExecuteAt = DateTime.Now;
        Reset();

        try
        {
            App.Log("自动配置触发修改 IP");
            if (ExecuteAction != null)
            {
                await ExecuteAction.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.Log($"自动配置执行失败: {ex.Message}");
        }
        finally
        {
            _isExecuting = false;
        }
    }

    private void PingResultReceivedFunc(PingResult result)
    {
        if (!State)
        {
            return;
        }

        if (_pingResults.Count >= 30)
        {
            _pingResults.TryDequeue(out _);
        }

        _pingResults.Enqueue(result.Success);
        _isApipa = result.IsApipa;
    }

    public AutoModifyService()
    {
        PingResultReceived = PingResultReceivedFunc;
    }

    public async ValueTask DisposeAsync()
    {
        State = false;
        await CloseAsync();
    }

    public void Reset()
    {
        _isApipa = false;
        while (_pingResults.TryDequeue(out _))
        {
        }
    }
}
