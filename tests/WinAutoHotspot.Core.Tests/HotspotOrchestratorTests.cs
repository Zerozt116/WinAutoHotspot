using WinAutoHotspot.Core.Abstractions;
using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Orchestration;
using Xunit;

namespace WinAutoHotspot.Core.Tests;

public sealed class HotspotOrchestratorTests
{
    private sealed class FakeTetheringService : ITetheringService
    {
        public bool IsOn { get; set; }
        public uint ClientCount { get; set; }
        public uint MaxClientCount { get; set; } = 8;
        public ApCredentials Credentials { get; set; } = new("Default-Hotspot", "12345678", HotspotBand.Auto);
        public Func<TetheringResult>? OnStart { get; set; }
        public Func<TetheringResult>? OnStop { get; set; }
        public Func<ApCredentials, TetheringResult>? OnConfigure { get; set; }
        public bool ReturnNullStatusWhenOffline { get; set; }
        public FakeNetworkMonitor? NetworkMonitor { get; set; }

        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public int ConfigureCalls { get; private set; }
        public List<string> CallLog { get; } = [];

        public Task<TetheringStatus?> GetStatusAsync(CancellationToken ct = default)
        {
            if (ReturnNullStatusWhenOffline && NetworkMonitor is { IsOnline: false })
            {
                return Task.FromResult<TetheringStatus?>(null);
            }

            return Task.FromResult<TetheringStatus?>(
                new TetheringStatus(IsOn, false, ClientCount, MaxClientCount, Credentials));
        }

        public Task<TetheringResult> StartAsync(CancellationToken ct = default)
        {
            StartCalls++;
            CallLog.Add("Start");
            var res = OnStart?.Invoke() ?? TetheringResult.Ok();
            if (res.Success)
            {
                IsOn = true;
            }
            return Task.FromResult(res);
        }

        public Task<TetheringResult> StopAsync(CancellationToken ct = default)
        {
            StopCalls++;
            CallLog.Add("Stop");
            var res = OnStop?.Invoke() ?? TetheringResult.Ok();
            if (res.Success)
            {
                IsOn = false;
            }
            return Task.FromResult(res);
        }

        public Task<TetheringResult> ConfigureAsync(ApCredentials credentials, CancellationToken ct = default)
        {
            ConfigureCalls++;
            CallLog.Add("Configure");
            var res = OnConfigure?.Invoke(credentials) ?? TetheringResult.Ok();
            if (res.Success)
            {
                Credentials = credentials;
            }
            return Task.FromResult(res);
        }

        public Task<IReadOnlySet<HotspotBand>> GetSupportedBandsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<HotspotBand>>(
                new HashSet<HotspotBand> { HotspotBand.Auto, HotspotBand.TwoPointFourGHz, HotspotBand.FiveGHz });
    }

    private sealed class FakeNetworkMonitor : INetworkMonitor
    {
        public bool IsOnline { get; set; } = true;
        public event EventHandler? NetworkAvailabilityChanged;
        public bool HasInternetAccess() => IsOnline;
        public void RaiseChanged() => NetworkAvailabilityChanged?.Invoke(this, EventArgs.Empty);
        public void Dispose() { }
    }

    private sealed class FakeAutoStartService : IAutoStartService
    {
        public bool Enabled { get; private set; }
        public string? RegisteredPath { get; private set; }
        public int SyncCalls { get; private set; }
        public bool IsEnabled() => Enabled;
        public void SetEnabled(bool enabled, string executablePath)
        {
            Enabled = enabled;
            RegisteredPath = enabled ? executablePath : null;
        }
        public void SyncPathIfEnabled(string executablePath)
        {
            SyncCalls++;
            if (Enabled)
            {
                RegisteredPath = executablePath;
            }
        }
    }

    private sealed class InMemoryConfigStore : IConfigStore
    {
        public AppConfig Stored { get; private set; }
        public int SaveCalls { get; private set; }

        public InMemoryConfigStore(AppConfig? initial = null)
        {
            Stored = initial?.Clone() ?? new AppConfig();
        }

        public AppConfig Load() => Stored.Clone();

        public void Save(AppConfig config)
        {
            SaveCalls++;
            Stored = config.Clone();
        }
    }

    private sealed class NullLogger : IAppLogger
    {
        public string LogFilePath => string.Empty;
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }

    private static (HotspotOrchestrator Orchestrator, FakeTetheringService Tethering, FakeNetworkMonitor Network, FakeAutoStartService AutoStart, InMemoryConfigStore Store) CreateSut(
        AppConfig? config = null,
        bool isOnline = true)
    {
        var network = new FakeNetworkMonitor { IsOnline = isOnline };
        var tethering = new FakeTetheringService { NetworkMonitor = network, ReturnNullStatusWhenOffline = true };
        var autoStart = new FakeAutoStartService();
        var store = new InMemoryConfigStore(config);
        var orch = new HotspotOrchestrator(
            tethering,
            network,
            autoStart,
            store,
            new NullLogger(),
            executablePath: @"C:\Tools\WinAutoHotspot.exe");
        return (orch, tethering, network, autoStart, store);
    }

    [Fact]
    public async Task BootWithoutInternetWaitsForNetworkThenAutoStartsWhenOnline()
    {
        var (orch, tethering, network, _, _) = CreateSut(isOnline: false);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await orch.InitializeAsync(launchedViaAutoStart: true, now: t0);

        Assert.Equal(HotspotState.WaitingForNetwork, orch.CurrentSnapshot.State);
        Assert.Null(orch.CurrentSnapshot.ErrorCode);
        Assert.Equal(0, tethering.StartCalls);

        network.IsOnline = true;
        tethering.ClientCount = 2;
        await orch.OnNetworkChangedAsync(t0.AddSeconds(5));

        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(1, tethering.StartCalls);
        Assert.Equal(2u, orch.CurrentSnapshot.ClientCount);
    }

    [Fact]
    public async Task KeepAliveRestartsHotspotAfterIdleShutoff()
    {
        var (orch, tethering, _, _, _) = CreateSut(isOnline: true);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await orch.InitializeAsync(launchedViaAutoStart: false, now: t0);
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(1, tethering.StartCalls);

        // Simulate Windows 5-minute idle shutoff
        tethering.IsOn = false;

        await orch.TickAsync(t0.AddSeconds(10));

        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(2, tethering.StartCalls);
    }

    [Fact]
    public async Task ManualStopPausesKeepAliveUntilManualStart()
    {
        var (orch, tethering, _, _, _) = CreateSut(isOnline: true);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await orch.InitializeAsync(launchedViaAutoStart: false, now: t0);
        await orch.StopManualAsync(t0.AddSeconds(2));

        Assert.Equal(HotspotState.Stopped, orch.CurrentSnapshot.State);
        Assert.True(orch.CurrentSnapshot.IsManualStopPaused);
        var startsBefore = tethering.StartCalls;

        await orch.TickAsync(t0.AddSeconds(15));
        await orch.TickAsync(t0.AddSeconds(30));
        await orch.OnNetworkChangedAsync(t0.AddSeconds(35));
        await orch.OnPowerResumedAsync(t0.AddSeconds(40));

        Assert.Equal(startsBefore, tethering.StartCalls);
        Assert.Equal(HotspotState.Stopped, orch.CurrentSnapshot.State);

        // Manual start resumes keep-alive
        await orch.StartManualAsync(t0.AddSeconds(45));
        Assert.False(orch.CurrentSnapshot.IsManualStopPaused);
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);

        tethering.IsOn = false;
        await orch.TickAsync(t0.AddSeconds(60));
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(startsBefore + 2, tethering.StartCalls);
    }

    [Fact]
    public async Task PowerResumeRecoversDroppedHotspot()
    {
        var (orch, tethering, _, _, _) = CreateSut(isOnline: true);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await orch.InitializeAsync(launchedViaAutoStart: false, now: t0);
        tethering.IsOn = false;

        await orch.OnPowerResumedAsync(t0.AddSeconds(5));

        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(2, tethering.StartCalls);
    }

    [Fact]
    public async Task TransientFailureUsesExponentialBackoffAndResetsOnSuccess()
    {
        var (orch, tethering, _, _, _) = CreateSut(isOnline: true);
        var failCount = 0;
        tethering.OnStart = () =>
        {
            failCount++;
            return failCount <= 2
                ? TetheringResult.TransientError("OperationInProgress", "系统正在切换热点状态，稍后自动重试")
                : TetheringResult.Ok();
        };

        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        await orch.InitializeAsync(launchedViaAutoStart: true, now: t0);

        Assert.Equal(HotspotState.Error, orch.CurrentSnapshot.State);
        Assert.Equal(1, tethering.StartCalls);

        // +1s: still inside 2s backoff window
        await orch.TickAsync(t0.AddSeconds(1));
        Assert.Equal(1, tethering.StartCalls);

        // +2s: second attempt fires and fails, scheduling +4s backoff
        await orch.TickAsync(t0.AddSeconds(2));
        Assert.Equal(2, tethering.StartCalls);
        Assert.Equal(HotspotState.Error, orch.CurrentSnapshot.State);

        // +5s (only 3s since t0+2s): should not retry yet
        await orch.TickAsync(t0.AddSeconds(5));
        Assert.Equal(2, tethering.StartCalls);

        // +6s (4s since t0+2s): third attempt succeeds
        await orch.TickAsync(t0.AddSeconds(6));
        Assert.Equal(3, tethering.StartCalls);
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
    }

    [Fact]
    public async Task DeterministicFailurePausesPollingRetriesUntilNetworkOrManualTrigger()
    {
        var (orch, tethering, _, _, _) = CreateSut(isOnline: true);
        var wifiOff = true;
        tethering.OnStart = () => wifiOff
            ? TetheringResult.DeterministicError("WiFiDeviceOff", "电脑 Wi-Fi 开关已关闭（或处于飞行模式），请先打开 Wi-Fi")
            : TetheringResult.Ok();

        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        await orch.InitializeAsync(launchedViaAutoStart: true, now: t0);

        Assert.Equal(HotspotState.Error, orch.CurrentSnapshot.State);
        Assert.Equal("WiFiDeviceOff", orch.CurrentSnapshot.ErrorCode);
        Assert.Equal(1, tethering.StartCalls);

        // Even 120s later, deterministic failure does not spam StartAsync
        await orch.TickAsync(t0.AddSeconds(120));
        Assert.Equal(1, tethering.StartCalls);

        // User turns Wi-Fi back on -> NetworkChanged triggers recovery
        wifiOff = false;
        await orch.OnNetworkChangedAsync(t0.AddSeconds(125));
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
        Assert.Equal(2, tethering.StartCalls);
    }

    [Fact]
    public async Task LiveCredentialUpdateStopsConfiguresAndRestartsHotspot()
    {
        var (orch, tethering, _, _, store) = CreateSut(isOnline: true);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        await orch.InitializeAsync(launchedViaAutoStart: false, now: t0);
        tethering.CallLog.Clear();

        var updated = new ApCredentials("书房热点", "NewPass1234", HotspotBand.FiveGHz);
        var result = await orch.UpdateCredentialsAsync(updated, t0.AddSeconds(3));

        Assert.True(result.Success);
        Assert.Equal(["Stop", "Configure", "Start"], tethering.CallLog);
        Assert.Equal("书房热点", tethering.Credentials.Ssid);
        Assert.Equal("书房热点", store.Stored.LastKnownSsid);
        Assert.Null(store.Stored.PendingApConfig);
    }

    [Fact]
    public async Task OfflineCredentialUpdateQueuesPendingConfigAndAppliesWhenOnline()
    {
        var (orch, tethering, network, _, store) = CreateSut(isOnline: false);
        tethering.OnConfigure = _ => network.IsOnline
            ? TetheringResult.Ok()
            : TetheringResult.TransientError("NoProfile", "电脑当前未联网");

        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        await orch.InitializeAsync(launchedViaAutoStart: true, now: t0);

        var pending = new ApCredentials("离线热点名", "OfflinePass88", HotspotBand.Auto);
        var updateResult = await orch.UpdateCredentialsAsync(pending, t0.AddSeconds(2));

        Assert.True(updateResult.Success);
        Assert.NotNull(store.Stored.PendingApConfig);
        Assert.Equal("离线热点名", store.Stored.PendingApConfig!.Ssid);

        // Network comes online -> applies pending config before starting
        network.IsOnline = true;
        tethering.CallLog.Clear();
        await orch.OnNetworkChangedAsync(t0.AddSeconds(10));

        Assert.Equal(["Configure", "Start"], tethering.CallLog);
        Assert.Equal("离线热点名", tethering.Credentials.Ssid);
        Assert.Null(store.Stored.PendingApConfig);
        Assert.Equal(HotspotState.Running, orch.CurrentSnapshot.State);
    }

    [Fact]
    public async Task AutoStartSyncsPathOnInitAndTogglesRegistry()
    {
        var (orch, _, _, autoStart, store) = CreateSut(isOnline: true);
        var t0 = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await orch.InitializeAsync(launchedViaAutoStart: false, now: t0);

        Assert.True(autoStart.Enabled);
        Assert.Equal(@"C:\Tools\WinAutoHotspot.exe", autoStart.RegisteredPath);

        await orch.SetAutoStartAsync(false);

        Assert.False(autoStart.Enabled);
        Assert.False(store.Stored.AutoStartOnBoot);
    }
}
