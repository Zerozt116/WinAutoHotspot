using WinAutoHotspot.Core.Abstractions;
using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Validation;

namespace WinAutoHotspot.Core.Orchestration;

public sealed class HotspotOrchestrator : IDisposable
{
    private static readonly TimeSpan NetworkWaitPollInterval = TimeSpan.FromSeconds(3);

    private readonly ITetheringService _tetheringService;
    private readonly INetworkMonitor _networkMonitor;
    private readonly IAutoStartService _autoStartService;
    private readonly IConfigStore _configStore;
    private readonly IAppLogger _logger;
    private readonly string _executablePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly BackoffPolicy _backoff = new();

    private AppConfig _config;
    private HotspotSnapshot _snapshot;
    private bool _isManualStopPaused;
    private bool _isDesiredRunning;
    private bool _isTransientError;
    private DateTimeOffset _nextActionAt = DateTimeOffset.MinValue;
    private bool _disposed;

    public HotspotSnapshot CurrentSnapshot => _snapshot;
    public AppConfig CurrentConfig => _config.Clone();
    public event EventHandler<HotspotSnapshot>? SnapshotChanged;

    public HotspotOrchestrator(
        ITetheringService tetheringService,
        INetworkMonitor networkMonitor,
        IAutoStartService autoStartService,
        IConfigStore configStore,
        IAppLogger logger,
        string executablePath)
    {
        _tetheringService = tetheringService;
        _networkMonitor = networkMonitor;
        _autoStartService = autoStartService;
        _configStore = configStore;
        _logger = logger;
        _executablePath = executablePath;

        _config = _configStore.Load();
        _snapshot = new HotspotSnapshot(
            HotspotState.Stopped,
            "正在初始化...",
            "请稍候...",
            0,
            8,
            null,
            false);
    }

    public async Task InitializeAsync(bool launchedViaAutoStart, DateTimeOffset? now = null, CancellationToken ct = default)
    {
        var currentTime = now ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _config = _configStore.Load();
            SyncAutoStartRegistryOnInit();

            var shouldAutoStart = launchedViaAutoStart || _config.AutoStartOnBoot;
            if (shouldAutoStart)
            {
                _isDesiredRunning = true;
                _isManualStopPaused = false;
                await EnsureStartedInternalAsync(currentTime, ct).ConfigureAwait(false);
            }
            else
            {
                await RefreshStatusWithoutAutoStartInternalAsync(currentTime, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RunBackgroundLoopAsync(CancellationToken ct = default)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            await TickAsync(DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        }
    }

    public async Task TickAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_isManualStopPaused)
            {
                return;
            }

            switch (_snapshot.State)
            {
                case HotspotState.WaitingForNetwork:
                    if (now >= _nextActionAt)
                    {
                        await EnsureStartedInternalAsync(now, ct).ConfigureAwait(false);
                    }
                    break;

                case HotspotState.Error:
                    if (_isTransientError && _isDesiredRunning && now >= _nextActionAt)
                    {
                        await EnsureStartedInternalAsync(now, ct).ConfigureAwait(false);
                    }
                    break;

                case HotspotState.Running:
                    if (now >= _nextActionAt)
                    {
                        await PollRunningStatusInternalAsync(now, ct).ConfigureAwait(false);
                    }
                    break;

                case HotspotState.Stopped:
                    if (_isDesiredRunning && _config.KeepAliveEnabled && now >= _nextActionAt)
                    {
                        await EnsureStartedInternalAsync(now, ct).ConfigureAwait(false);
                    }
                    break;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task StartManualAsync(CancellationToken ct = default) =>
        StartManualAsync(null, ct);

    public async Task StartManualAsync(DateTimeOffset? now, CancellationToken ct = default)
    {
        var currentTime = now ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _logger.Info("用户手动点击开启热点。");
            _isManualStopPaused = false;
            _isDesiredRunning = true;
            _isTransientError = false;
            _backoff.Reset();

            await EnsureStartedInternalAsync(currentTime, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task StopManualAsync(CancellationToken ct = default) =>
        StopManualAsync(null, ct);

    public async Task StopManualAsync(DateTimeOffset? now, CancellationToken ct = default)
    {
        var currentTime = now ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _logger.Info("用户手动点击关闭热点，暂停常开守护直到下次开启或重启。");
            _isManualStopPaused = true;
            _isDesiredRunning = false;
            _isTransientError = false;
            _backoff.Reset();

            PublishSnapshot(new HotspotSnapshot(
                HotspotState.Transitioning,
                "正在关闭热点...",
                "请稍候...",
                _snapshot.ClientCount,
                _snapshot.MaxClientCount,
                _snapshot.Credentials,
                true));

            var stopResult = await _tetheringService.StopAsync(ct).ConfigureAwait(false);
            var status = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);

            if (stopResult.Success || status is null || !status.IsOn)
            {
                PublishSnapshot(new HotspotSnapshot(
                    HotspotState.Stopped,
                    "热点已关闭",
                    "已手动关闭（暂停自动重开）",
                    0,
                    status?.MaxClientCount ?? _snapshot.MaxClientCount,
                    status?.Credentials ?? _snapshot.Credentials,
                    true));
            }
            else
            {
                PublishSnapshot(new HotspotSnapshot(
                    HotspotState.Error,
                    "关闭热点失败",
                    stopResult.UserMessage,
                    status.ClientCount,
                    status.MaxClientCount,
                    status.Credentials,
                    true,
                    stopResult.ErrorCode));
            }

            _nextActionAt = currentTime.AddSeconds(_config.PollIntervalSeconds);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<TetheringResult> UpdateCredentialsAsync(ApCredentials credentials, CancellationToken ct = default) =>
        UpdateCredentialsAsync(credentials, null, ct);

    public async Task<TetheringResult> UpdateCredentialsAsync(
        ApCredentials credentials,
        DateTimeOffset? now,
        CancellationToken ct = default)
    {
        var validation = ApConfigValidator.Validate(credentials);
        if (!validation.IsValid)
        {
            return TetheringResult.DeterministicError("ValidationFailed", validation.ErrorMessage);
        }

        var currentTime = now ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wasRunning = _snapshot.State == HotspotState.Running;
            var prevSnapshot = _snapshot;

            PublishSnapshot(new HotspotSnapshot(
                HotspotState.Transitioning,
                "正在应用热点配置...",
                wasRunning ? "正在重启热点使新名称和密码生效..." : "正在写入系统配置...",
                _snapshot.ClientCount,
                _snapshot.MaxClientCount,
                _snapshot.Credentials,
                _isManualStopPaused));

            if (!_networkMonitor.HasInternetAccess())
            {
                // Try direct configure if a local profile exists; if unavailable, queue as PendingApConfig.
                var offlineTry = await _tetheringService.ConfigureAsync(credentials, ct).ConfigureAwait(false);
                if (!offlineTry.Success)
                {
                    _config.PendingApConfig = credentials;
                    _config.LastKnownSsid = credentials.Ssid;
                    _config.PreferredBand = credentials.Band;
                    _configStore.Save(_config);
                    _logger.Info($"当前离线，已暂存热点配置（SSID={credentials.Ssid}），联网后将自动应用。");

                    PublishSnapshot(prevSnapshot with { Credentials = credentials });
                    return new TetheringResult(true, false, string.Empty, "当前未联网，配置已暂存，联网开启热点时将自动生效。");
                }
            }

            if (wasRunning)
            {
                var stopRes = await _tetheringService.StopAsync(ct).ConfigureAwait(false);
                if (!stopRes.Success)
                {
                    PublishSnapshot(prevSnapshot);
                    return stopRes;
                }
            }

            var configRes = await _tetheringService.ConfigureAsync(credentials, ct).ConfigureAwait(false);
            if (!configRes.Success)
            {
                if (wasRunning)
                {
                    await EnsureStartedInternalAsync(currentTime, ct).ConfigureAwait(false);
                }
                else
                {
                    PublishSnapshot(prevSnapshot);
                }
                return configRes;
            }

            _config.LastKnownSsid = credentials.Ssid;
            _config.PreferredBand = credentials.Band;
            _config.PendingApConfig = null;
            _configStore.Save(_config);
            _logger.Info($"热点配置已更新（SSID={credentials.Ssid}, Band={credentials.Band}）。");

            if (wasRunning)
            {
                await EnsureStartedInternalAsync(currentTime, ct).ConfigureAwait(false);
            }
            else
            {
                var status = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);
                PublishSnapshot(prevSnapshot with
                {
                    Credentials = status?.Credentials ?? credentials
                });
            }

            return new TetheringResult(true, false, string.Empty, "热点配置已保存并生效。");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetAutoStartAsync(bool enabled, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _config.AutoStartOnBoot = enabled;
            _configStore.Save(_config);
            _autoStartService.SetEnabled(enabled, _executablePath);
            _logger.Info($"用户切换开机自启开关: {enabled}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetKeepAliveAsync(bool enabled, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _config.KeepAliveEnabled = enabled;
            _configStore.Save(_config);
            _logger.Info($"用户切换常开守护开关: {enabled}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkMinimizeHintShownAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_config.MinimizeHintShown)
            {
                _config.MinimizeHintShown = true;
                _configStore.Save(_config);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task OnNetworkChangedAsync(DateTimeOffset? now = null, CancellationToken ct = default)
    {
        return HandleExternalRecoveryTriggerAsync("网络状态变化", now ?? DateTimeOffset.UtcNow, ct);
    }

    public Task OnPowerResumedAsync(DateTimeOffset? now = null, CancellationToken ct = default)
    {
        return HandleExternalRecoveryTriggerAsync("系统睡眠/休眠唤醒", now ?? DateTimeOffset.UtcNow, ct);
    }

    private async Task HandleExternalRecoveryTriggerAsync(string reason, DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_isManualStopPaused)
            {
                return;
            }

            if (!_isDesiredRunning && !_config.KeepAliveEnabled)
            {
                return;
            }

            _logger.Info($"触发恢复检测（原因：{reason}）。");
            _backoff.Reset();
            await EnsureStartedInternalAsync(now, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void SyncAutoStartRegistryOnInit()
    {
        if (!_config.AutoStartOnBoot || string.IsNullOrWhiteSpace(_executablePath))
        {
            return;
        }

        if (!_autoStartService.IsEnabled())
        {
            _autoStartService.SetEnabled(true, _executablePath);
        }
        else
        {
            _autoStartService.SyncPathIfEnabled(_executablePath);
        }
    }

    private async Task RefreshStatusWithoutAutoStartInternalAsync(DateTimeOffset now, CancellationToken ct)
    {
        var status = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);
        if (status is { IsOn: true })
        {
            _isDesiredRunning = true;
            UpdateLastKnownSsid(status.Credentials);
            PublishSnapshot(BuildRunningSnapshot(status));
        }
        else
        {
            PublishSnapshot(new HotspotSnapshot(
                HotspotState.Stopped,
                "热点已关闭",
                "点击下方按钮即可开启移动热点",
                0,
                status?.MaxClientCount ?? 8,
                status?.Credentials ?? _config.PendingApConfig,
                _isManualStopPaused));
        }

        _nextActionAt = now.AddSeconds(_config.PollIntervalSeconds);
    }

    private async Task PollRunningStatusInternalAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!_networkMonitor.HasInternetAccess())
        {
            if (_config.KeepAliveEnabled)
            {
                _logger.Warn("巡检发现外网已断开，转入等待网络就绪状态。");
                PublishSnapshot(new HotspotSnapshot(
                    HotspotState.WaitingForNetwork,
                    "等待电脑联网中...",
                    "检测到外网断开，网络恢复后将自动重开热点",
                    0,
                    _snapshot.MaxClientCount,
                    _snapshot.Credentials,
                    false));
                _nextActionAt = now.Add(NetworkWaitPollInterval);
                return;
            }
        }

        var status = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);
        if (status is { IsOn: true })
        {
            UpdateLastKnownSsid(status.Credentials);
            PublishSnapshot(BuildRunningSnapshot(status));
            _nextActionAt = now.AddSeconds(_config.PollIntervalSeconds);
            return;
        }

        if (status is { IsInTransition: true })
        {
            _nextActionAt = now.AddSeconds(2);
            return;
        }

        if (_config.KeepAliveEnabled && !_isManualStopPaused)
        {
            _logger.Warn("检测到热点已断开（可能由系统无连接节能策略关闭），常开守护正在自动重新拉起...");
            await EnsureStartedInternalAsync(now, ct).ConfigureAwait(false);
        }
        else
        {
            _isDesiredRunning = false;
            PublishSnapshot(new HotspotSnapshot(
                HotspotState.Stopped,
                "热点已关闭",
                "热点已在系统中关闭",
                0,
                status?.MaxClientCount ?? _snapshot.MaxClientCount,
                status?.Credentials ?? _snapshot.Credentials,
                _isManualStopPaused));
            _nextActionAt = now.AddSeconds(_config.PollIntervalSeconds);
        }
    }

    private async Task EnsureStartedInternalAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!_networkMonitor.HasInternetAccess())
        {
            _isTransientError = false;
            PublishSnapshot(new HotspotSnapshot(
                HotspotState.WaitingForNetwork,
                "等待电脑联网中...",
                "联网后将自动开启移动热点",
                0,
                _snapshot.MaxClientCount,
                _snapshot.Credentials ?? _config.PendingApConfig,
                false));
            _nextActionAt = now.Add(NetworkWaitPollInterval);
            return;
        }

        // Apply any offline queued credential updates before starting hotspot
        if (_config.PendingApConfig is not null)
        {
            var applyRes = await _tetheringService.ConfigureAsync(_config.PendingApConfig, ct).ConfigureAwait(false);
            if (applyRes.Success)
            {
                _logger.Info($"已自动应用离线暂存的热点配置（SSID={_config.PendingApConfig.Ssid}）。");
                _config.LastKnownSsid = _config.PendingApConfig.Ssid;
                _config.PreferredBand = _config.PendingApConfig.Band;
                _config.PendingApConfig = null;
                _configStore.Save(_config);
            }
        }

        var currentStatus = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);
        if (currentStatus is { IsOn: true })
        {
            _backoff.Reset();
            _isTransientError = false;
            UpdateLastKnownSsid(currentStatus.Credentials);
            PublishSnapshot(BuildRunningSnapshot(currentStatus));
            _nextActionAt = now.AddSeconds(_config.PollIntervalSeconds);
            return;
        }

        PublishSnapshot(new HotspotSnapshot(
            HotspotState.Transitioning,
            "正在开启热点...",
            "正在调用系统移动热点服务...",
            0,
            currentStatus?.MaxClientCount ?? _snapshot.MaxClientCount,
            currentStatus?.Credentials ?? _snapshot.Credentials,
            false));

        var startResult = await _tetheringService.StartAsync(ct).ConfigureAwait(false);
        if (startResult.Success)
        {
            _backoff.Reset();
            _isTransientError = false;
            var afterStatus = await _tetheringService.GetStatusAsync(ct).ConfigureAwait(false);
            UpdateLastKnownSsid(afterStatus?.Credentials);
            _logger.Info("移动热点开启成功。");

            PublishSnapshot(afterStatus is not null
                ? BuildRunningSnapshot(afterStatus)
                : new HotspotSnapshot(
                    HotspotState.Running,
                    "热点已开启",
                    "已连接设备：0 / 8 台",
                    0,
                    8,
                    _snapshot.Credentials,
                    false));

            _nextActionAt = now.AddSeconds(_config.PollIntervalSeconds);
            return;
        }

        _isTransientError = startResult.IsTransientFailure;
        string detail;
        if (startResult.IsTransientFailure)
        {
            var delay = _backoff.NextDelay();
            _nextActionAt = now.Add(delay);
            detail = $"{startResult.UserMessage}（{(int)delay.TotalSeconds} 秒后重试）";
            _logger.Warn($"热点开启瞬态失败 [{startResult.ErrorCode}]：{startResult.UserMessage}，{(int)delay.TotalSeconds}s 后重试。");
        }
        else
        {
            _nextActionAt = DateTimeOffset.MaxValue;
            detail = startResult.UserMessage;
            _logger.Error($"热点开启确定性失败 [{startResult.ErrorCode}]：{startResult.UserMessage}");
        }

        PublishSnapshot(new HotspotSnapshot(
            HotspotState.Error,
            "热点开启失败",
            detail,
            0,
            currentStatus?.MaxClientCount ?? _snapshot.MaxClientCount,
            currentStatus?.Credentials ?? _snapshot.Credentials,
            false,
            startResult.ErrorCode));
    }

    private HotspotSnapshot BuildRunningSnapshot(TetheringStatus status)
    {
        var bandText = (status.Credentials?.Band ?? HotspotBand.Auto) switch
        {
            HotspotBand.TwoPointFourGHz => "2.4 GHz",
            HotspotBand.FiveGHz => "5 GHz",
            _ => "自动"
        };

        return new HotspotSnapshot(
            HotspotState.Running,
            "热点已开启",
            $"已连接设备：{status.ClientCount} / {status.MaxClientCount} 台    频段：{bandText}",
            status.ClientCount,
            status.MaxClientCount,
            status.Credentials,
            false);
    }

    private void UpdateLastKnownSsid(ApCredentials? credentials)
    {
        if (credentials is null || string.IsNullOrWhiteSpace(credentials.Ssid))
        {
            return;
        }

        if (!string.Equals(_config.LastKnownSsid, credentials.Ssid, StringComparison.Ordinal))
        {
            _config.LastKnownSsid = credentials.Ssid;
            _configStore.Save(_config);
        }
    }

    private void PublishSnapshot(HotspotSnapshot snapshot)
    {
        _snapshot = snapshot;
        SnapshotChanged?.Invoke(this, snapshot);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}
