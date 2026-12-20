using System.Runtime.InteropServices;
using WinAutoHotspot.Core.Abstractions;
using WinAutoHotspot.Core.Models;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace WinAutoHotspot.App.Services;

public sealed class WinRtTetheringService : ITetheringService
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(25);
    private readonly IAppLogger _logger;

    public WinRtTetheringService(IAppLogger logger)
    {
        _logger = logger;
    }

    public Task<TetheringStatus?> GetStatusAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        try
        {
            var manager = TryCreateManager(out _);
            if (manager is null)
            {
                return Task.FromResult<TetheringStatus?>(null);
            }

            var opState = manager.TetheringOperationalState;
            var isOn = opState == TetheringOperationalState.On;
            var isInTransition = opState == TetheringOperationalState.InTransition;
            var apConfig = manager.GetCurrentAccessPointConfiguration();
            var credentials = new ApCredentials(
                apConfig.Ssid ?? string.Empty,
                apConfig.Passphrase ?? string.Empty,
                MapFromWinRtBand(TryReadBand(apConfig)));

            return Task.FromResult<TetheringStatus?>(
                new TetheringStatus(
                    isOn,
                    isInTransition,
                    manager.ClientCount,
                    manager.MaxClientCount,
                    credentials));
        }
        catch (Exception ex)
        {
            _logger.Warn($"读取系统热点状态失败: {ex.Message}");
            return Task.FromResult<TetheringStatus?>(null);
        }
    }

    public async Task<TetheringResult> StartAsync(CancellationToken ct = default)
    {
        try
        {
            var profile = WinNetworkMonitor.GetBestInternetProfile();
            if (profile is null)
            {
                return TetheringResult.TransientError("NoInternetProfile", "电脑当前尚未联网，等待网络就绪...");
            }

            var capability = NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile);
            if (capability != TetheringCapability.Enabled)
            {
                return TranslateCapabilityFailure(capability);
            }

            var manager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
            if (manager.TetheringOperationalState == TetheringOperationalState.On)
            {
                return TetheringResult.Ok();
            }

            var result = await manager.StartTetheringAsync().AsTask().WaitAsync(OperationTimeout, ct).ConfigureAwait(false);
            return TranslateOperationResult(result, isStart: true);
        }
        catch (TimeoutException)
        {
            return TetheringResult.TransientError("Timeout", "开启热点超时（无线网卡响应缓慢），稍后自动重试");
        }
        catch (COMException ex)
        {
            _logger.Error($"StartTetheringAsync COM 异常 (0x{ex.HResult:X8})", ex);
            return TetheringResult.TransientError($"COM_0x{ex.HResult:X8}", "系统热点服务暂时异常，正在自动重试");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("开启热点发生未预期异常。", ex);
            return TetheringResult.TransientError("Exception", $"开启热点失败：{ex.Message}");
        }
    }

    public async Task<TetheringResult> StopAsync(CancellationToken ct = default)
    {
        try
        {
            var manager = TryCreateManager(out _);
            if (manager is null)
            {
                return TetheringResult.Ok();
            }

            if (manager.TetheringOperationalState == TetheringOperationalState.Off)
            {
                return TetheringResult.Ok();
            }

            var result = await manager.StopTetheringAsync().AsTask().WaitAsync(OperationTimeout, ct).ConfigureAwait(false);
            return TranslateOperationResult(result, isStart: false);
        }
        catch (TimeoutException)
        {
            return TetheringResult.TransientError("Timeout", "关闭热点超时，请稍后重试");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("关闭热点发生异常。", ex);
            return TetheringResult.TransientError("Exception", $"关闭热点失败：{ex.Message}");
        }
    }

    public async Task<TetheringResult> ConfigureAsync(ApCredentials credentials, CancellationToken ct = default)
    {
        try
        {
            var manager = TryCreateManager(out _);
            if (manager is null)
            {
                return TetheringResult.TransientError("NoProfile", "电脑当前未联网，暂无法直接写入系统配置");
            }

            var apConfig = manager.GetCurrentAccessPointConfiguration();
            apConfig.Ssid = credentials.Ssid;
            apConfig.Passphrase = credentials.Passphrase;

            var targetBand = MapToWinRtBand(credentials.Band);
            TryApplyBand(apConfig, targetBand);

            await manager.ConfigureAccessPointAsync(apConfig).AsTask().WaitAsync(OperationTimeout, ct).ConfigureAwait(false);
            return TetheringResult.Ok();
        }
        catch (TimeoutException)
        {
            return TetheringResult.TransientError("Timeout", "写入热点配置超时，请稍后重试");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("写入系统热点配置失败。", ex);
            return TetheringResult.TransientError("ConfigureFailed", $"保存热点配置失败：{ex.Message}");
        }
    }

    public Task<IReadOnlySet<HotspotBand>> GetSupportedBandsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var supported = new HashSet<HotspotBand> { HotspotBand.Auto };
        try
        {
            var manager = TryCreateManager(out _);
            if (manager is not null)
            {
                var apConfig = manager.GetCurrentAccessPointConfiguration();
                if (IsBandSupportedSafe(apConfig, TetheringWiFiBand.TwoPointFourGigahertz))
                {
                    supported.Add(HotspotBand.TwoPointFourGHz);
                }

                if (IsBandSupportedSafe(apConfig, TetheringWiFiBand.FiveGigahertz))
                {
                    supported.Add(HotspotBand.FiveGHz);
                }
            }
        }
        catch
        {
            // Fallback to Auto only when driver does not expose band capability.
        }

        return Task.FromResult<IReadOnlySet<HotspotBand>>(supported);
    }

    private static NetworkOperatorTetheringManager? TryCreateManager(out ConnectionProfile? profile)
    {
        profile = WinNetworkMonitor.GetBestInternetProfile();
        if (profile is null)
        {
            foreach (var candidate in NetworkInformation.GetConnectionProfiles())
            {
                profile = candidate;
                break;
            }
        }

        if (profile is null)
        {
            return null;
        }

        return NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
    }

    private static TetheringWiFiBand TryReadBand(NetworkOperatorTetheringAccessPointConfiguration apConfig)
    {
        try
        {
            return apConfig.Band;
        }
        catch
        {
            return TetheringWiFiBand.Auto;
        }
    }

    private static bool IsBandSupportedSafe(NetworkOperatorTetheringAccessPointConfiguration apConfig, TetheringWiFiBand band)
    {
        try
        {
            return apConfig.IsBandSupported(band);
        }
        catch
        {
            return false;
        }
    }

    private static void TryApplyBand(NetworkOperatorTetheringAccessPointConfiguration apConfig, TetheringWiFiBand targetBand)
    {
        try
        {
            if (targetBand == TetheringWiFiBand.Auto || apConfig.IsBandSupported(targetBand))
            {
                apConfig.Band = targetBand;
            }
        }
        catch
        {
            // Older drivers may not support changing band; ignore safely and keep SSID/Passphrase update.
        }
    }

    private static HotspotBand MapFromWinRtBand(TetheringWiFiBand band) => band switch
    {
        TetheringWiFiBand.TwoPointFourGigahertz => HotspotBand.TwoPointFourGHz,
        TetheringWiFiBand.FiveGigahertz => HotspotBand.FiveGHz,
        _ => HotspotBand.Auto
    };

    private static TetheringWiFiBand MapToWinRtBand(HotspotBand band) => band switch
    {
        HotspotBand.TwoPointFourGHz => TetheringWiFiBand.TwoPointFourGigahertz,
        HotspotBand.FiveGHz => TetheringWiFiBand.FiveGigahertz,
        _ => TetheringWiFiBand.Auto
    };

    private static TetheringResult TranslateCapabilityFailure(TetheringCapability capability) => capability switch
    {
        TetheringCapability.DisabledByHardwareLimitation => TetheringResult.DeterministicError(
            nameof(TetheringCapability.DisabledByHardwareLimitation),
            "当前电脑没有可用无线网卡，或网卡驱动不支持移动热点"),
        TetheringCapability.DisabledByGroupPolicy => TetheringResult.DeterministicError(
            nameof(TetheringCapability.DisabledByGroupPolicy),
            "系统组策略已禁用移动热点功能"),
        TetheringCapability.DisabledByOperator or
        TetheringCapability.DisabledBySku or
        TetheringCapability.DisabledBySystemCapability or
        TetheringCapability.DisabledByRequiredAppNotInstalled => TetheringResult.DeterministicError(
            capability.ToString(),
            "当前 Windows 版本或网络策略限制开启移动热点"),
        _ => TetheringResult.TransientError(
            capability.ToString(),
            "暂时无法检测移动热点硬件能力，稍后自动重试")
    };

    private static TetheringResult TranslateOperationResult(NetworkOperatorTetheringOperationResult result, bool isStart)
    {
        if (result.Status == TetheringOperationStatus.Success)
        {
            return TetheringResult.Ok();
        }

        var action = isStart ? "开启" : "关闭";
        return result.Status switch
        {
            TetheringOperationStatus.WiFiDeviceOff => TetheringResult.DeterministicError(
                nameof(TetheringOperationStatus.WiFiDeviceOff),
                "电脑 Wi-Fi 开关已关闭（或处于飞行模式），请先打开 Wi-Fi"),
            TetheringOperationStatus.BluetoothDeviceOff => TetheringResult.DeterministicError(
                nameof(TetheringOperationStatus.BluetoothDeviceOff),
                "系统蓝牙/无线共享组件未启用，无法开启热点"),
            TetheringOperationStatus.NetworkLimitedConnectivity => TetheringResult.TransientError(
                nameof(TetheringOperationStatus.NetworkLimitedConnectivity),
                "当前网络连接受限，暂无法共享为热点，正在等待恢复"),
            TetheringOperationStatus.OperationInProgress => TetheringResult.TransientError(
                nameof(TetheringOperationStatus.OperationInProgress),
                "系统正在切换热点状态，稍后自动重试"),
            TetheringOperationStatus.EntitlementCheckTimeout or
            TetheringOperationStatus.EntitlementCheckFailure => TetheringResult.TransientError(
                result.Status.ToString(),
                "系统网络共享状态校验超时，正在自动重试"),
            _ => TetheringResult.TransientError(
                result.Status.ToString(),
                string.IsNullOrWhiteSpace(result.AdditionalErrorMessage)
                    ? $"热点{action}失败（系统返回 {result.Status}），正在自动重试"
                    : $"热点{action}失败：{result.AdditionalErrorMessage}")
        };
    }
}
