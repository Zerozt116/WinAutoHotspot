using WinAutoHotspot.Core.Abstractions;
using Windows.Networking.Connectivity;

namespace WinAutoHotspot.App.Services;

public sealed class WinNetworkMonitor : INetworkMonitor
{
    private readonly IAppLogger _logger;
    private readonly System.Threading.Timer _debounceTimer;
    private readonly object _gate = new();
    private bool _disposed;

    public event EventHandler? NetworkAvailabilityChanged;

    public WinNetworkMonitor(IAppLogger logger)
    {
        _logger = logger;
        _debounceTimer = new System.Threading.Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
        NetworkInformation.NetworkStatusChanged += OnWindowsNetworkStatusChanged;
    }

    public bool HasInternetAccess()
    {
        return GetBestInternetProfile() is not null;
    }

    internal static ConnectionProfile? GetBestInternetProfile()
    {
        try
        {
            var primary = NetworkInformation.GetInternetConnectionProfile();
            if (IsUsableProfile(primary))
            {
                return primary;
            }

            ConnectionProfile? constrainedFallback = null;
            foreach (var profile in NetworkInformation.GetConnectionProfiles())
            {
                var level = profile.GetNetworkConnectivityLevel();
                if (level == NetworkConnectivityLevel.InternetAccess)
                {
                    return profile;
                }

                if (level == NetworkConnectivityLevel.ConstrainedInternetAccess && constrainedFallback is null)
                {
                    constrainedFallback = profile;
                }
            }

            return constrainedFallback;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsUsableProfile(ConnectionProfile? profile)
    {
        if (profile is null)
        {
            return false;
        }

        var level = profile.GetNetworkConnectivityLevel();
        return level is NetworkConnectivityLevel.InternetAccess
            or NetworkConnectivityLevel.ConstrainedInternetAccess;
    }

    private void OnWindowsNetworkStatusChanged(object? sender)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // 1.5s debounce to coalesce rapid DHCP/DNS transitions
            _debounceTimer.Change(TimeSpan.FromMilliseconds(1500), Timeout.InfiniteTimeSpan);
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            NetworkAvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.Warn($"网络变化回调执行异常: {ex.Message}");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        NetworkInformation.NetworkStatusChanged -= OnWindowsNetworkStatusChanged;
        _debounceTimer.Dispose();
    }
}
