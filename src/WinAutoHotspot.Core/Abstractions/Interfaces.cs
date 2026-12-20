using WinAutoHotspot.Core.Models;

namespace WinAutoHotspot.Core.Abstractions;

public interface ITetheringService
{
    Task<TetheringStatus?> GetStatusAsync(CancellationToken ct = default);
    Task<TetheringResult> StartAsync(CancellationToken ct = default);
    Task<TetheringResult> StopAsync(CancellationToken ct = default);
    Task<TetheringResult> ConfigureAsync(ApCredentials credentials, CancellationToken ct = default);
    Task<IReadOnlySet<HotspotBand>> GetSupportedBandsAsync(CancellationToken ct = default);
}

public interface INetworkMonitor : IDisposable
{
    bool HasInternetAccess();
    event EventHandler? NetworkAvailabilityChanged;
}

public interface IAutoStartService
{
    bool IsEnabled();
    void SetEnabled(bool enabled, string executablePath);
    void SyncPathIfEnabled(string executablePath);
}

public interface IConfigStore
{
    AppConfig Load();
    void Save(AppConfig config);
}

public interface IAppLogger
{
    string LogFilePath { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}
