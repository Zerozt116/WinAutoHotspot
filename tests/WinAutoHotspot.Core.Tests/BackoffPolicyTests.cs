using WinAutoHotspot.Core.Orchestration;
using Xunit;

namespace WinAutoHotspot.Core.Tests;

public sealed class BackoffPolicyTests
{
    [Fact]
    public void ProgressesExponentiallyAndCapsAt30Seconds()
    {
        var policy = new BackoffPolicy();

        Assert.Equal(TimeSpan.FromSeconds(2), policy.NextDelay());
        Assert.Equal(TimeSpan.FromSeconds(4), policy.NextDelay());
        Assert.Equal(TimeSpan.FromSeconds(8), policy.NextDelay());
        Assert.Equal(TimeSpan.FromSeconds(15), policy.NextDelay());
        Assert.Equal(TimeSpan.FromSeconds(30), policy.NextDelay());
        Assert.Equal(TimeSpan.FromSeconds(30), policy.NextDelay());
    }

    [Fact]
    public void ResetRestoresInitialDelay()
    {
        var policy = new BackoffPolicy();
        _ = policy.NextDelay();
        _ = policy.NextDelay();
        _ = policy.NextDelay();

        policy.Reset();

        Assert.Equal(TimeSpan.FromSeconds(2), policy.NextDelay());
    }
}
