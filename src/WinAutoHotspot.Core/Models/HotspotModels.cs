namespace WinAutoHotspot.Core.Models;

public enum HotspotState
{
    Stopped,
    WaitingForNetwork,
    Transitioning,
    Running,
    Error
}

public enum HotspotBand
{
    Auto,
    TwoPointFourGHz,
    FiveGHz
}

public sealed record ApCredentials(
    string Ssid,
    string Passphrase,
    HotspotBand Band = HotspotBand.Auto);

public sealed record TetheringStatus(
    bool IsOn,
    bool IsInTransition,
    uint ClientCount,
    uint MaxClientCount,
    ApCredentials? Credentials);

public sealed record TetheringResult(
    bool Success,
    bool IsTransientFailure,
    string ErrorCode,
    string UserMessage)
{
    public static TetheringResult Ok() => new(true, false, string.Empty, string.Empty);

    public static TetheringResult TransientError(string errorCode, string userMessage) =>
        new(false, true, errorCode, userMessage);

    public static TetheringResult DeterministicError(string errorCode, string userMessage) =>
        new(false, false, errorCode, userMessage);
}

public sealed record HotspotSnapshot(
    HotspotState State,
    string StatusTitle,
    string StatusDetail,
    uint ClientCount,
    uint MaxClientCount,
    ApCredentials? Credentials,
    bool IsManualStopPaused,
    string? ErrorCode = null);

public sealed class AppConfig
{
    public bool AutoStartOnBoot { get; set; } = true;
    public bool KeepAliveEnabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 10;
    public HotspotBand PreferredBand { get; set; } = HotspotBand.Auto;
    public string LastKnownSsid { get; set; } = string.Empty;
    public bool MinimizeHintShown { get; set; } = false;
    public ApCredentials? PendingApConfig { get; set; }

    public AppConfig Clone() => new()
    {
        AutoStartOnBoot = AutoStartOnBoot,
        KeepAliveEnabled = KeepAliveEnabled,
        PollIntervalSeconds = PollIntervalSeconds,
        PreferredBand = PreferredBand,
        LastKnownSsid = LastKnownSsid,
        MinimizeHintShown = MinimizeHintShown,
        PendingApConfig = PendingApConfig is null
            ? null
            : new ApCredentials(PendingApConfig.Ssid, PendingApConfig.Passphrase, PendingApConfig.Band)
    };
}
