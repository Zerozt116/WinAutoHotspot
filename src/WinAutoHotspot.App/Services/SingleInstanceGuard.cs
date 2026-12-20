namespace WinAutoHotspot.App.Services;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\WinAutoHotspot_SingleInstance_Mutex";
    private const string ShowEventName = @"Local\WinAutoHotspot_ShowWindow_Event";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle? _registeredWait;
    private readonly bool _ownsMutex;
    private bool _disposed;

    public bool IsPrimaryInstance => _ownsMutex;
    public event EventHandler? ShowRequested;

    public SingleInstanceGuard()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out _ownsMutex);
        _showEvent = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: ShowEventName);

        if (_ownsMutex)
        {
            _registeredWait = ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                static (state, _) =>
                {
                    if (state is SingleInstanceGuard guard && !guard._disposed)
                    {
                        guard.ShowRequested?.Invoke(guard, EventArgs.Empty);
                    }
                },
                this,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
    }

    public void SignalExistingInstance()
    {
        try
        {
            _showEvent.Set();
        }
        catch
        {
            // Ignore signaling errors during shutdown races.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _registeredWait?.Unregister(null);
        _showEvent.Dispose();
        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if already released on another thread.
            }
        }
        _mutex.Dispose();
    }
}
