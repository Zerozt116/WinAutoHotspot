using Microsoft.Win32;
using WinAutoHotspot.Core.Abstractions;

namespace WinAutoHotspot.App.Services;

public sealed class PowerResumeMonitor : IDisposable
{
    private readonly IAppLogger _logger;
    private readonly Func<CancellationToken, Task> _onResumedAsync;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public PowerResumeMonitor(IAppLogger logger, Func<CancellationToken, Task> onResumedAsync)
    {
        _logger = logger;
        _onResumedAsync = onResumedAsync;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _disposed)
        {
            return;
        }

        _logger.Info("检测到系统从睡眠/休眠唤醒，3 秒后检查并恢复热点状态...");
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), _cts.Token).ConfigureAwait(false);
                await _onResumedAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // App shutting down.
            }
            catch (Exception ex)
            {
                _logger.Error("睡眠唤醒恢复热点异常。", ex);
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _cts.Cancel();
        _cts.Dispose();
    }
}
