namespace WinAutoHotspot.Core.Orchestration;

public sealed class BackoffPolicy
{
    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30)
    ];

    private int _attemptIndex;

    public TimeSpan NextDelay()
    {
        var delay = Steps[Math.Min(_attemptIndex, Steps.Length - 1)];
        if (_attemptIndex < Steps.Length - 1)
        {
            _attemptIndex++;
        }
        return delay;
    }

    public void Reset()
    {
        _attemptIndex = 0;
    }
}
