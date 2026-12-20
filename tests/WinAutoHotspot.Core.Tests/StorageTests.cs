using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Storage;
using Xunit;

namespace WinAutoHotspot.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _tempDir;

    public StorageTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "WinAutoHotspot_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonConfigStoreReturnsDefaultsWhenFileMissing()
    {
        var path = Path.Combine(_tempDir, "config.json");
        var store = new JsonConfigStore(path);

        var config = store.Load();

        Assert.True(config.AutoStartOnBoot);
        Assert.True(config.KeepAliveEnabled);
        Assert.Equal(10, config.PollIntervalSeconds);
        Assert.Equal(HotspotBand.Auto, config.PreferredBand);
        Assert.Null(config.PendingApConfig);
    }

    [Fact]
    public void JsonConfigStoreRoundTripsAllFieldsAtomically()
    {
        var path = Path.Combine(_tempDir, "sub", "config.json");
        var store = new JsonConfigStore(path);
        var original = new AppConfig
        {
            AutoStartOnBoot = false,
            KeepAliveEnabled = true,
            PollIntervalSeconds = 15,
            PreferredBand = HotspotBand.FiveGHz,
            LastKnownSsid = "我的热点",
            MinimizeHintShown = true,
            PendingApConfig = new ApCredentials("新热点", "12345678", HotspotBand.TwoPointFourGHz)
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.False(loaded.AutoStartOnBoot);
        Assert.True(loaded.KeepAliveEnabled);
        Assert.Equal(15, loaded.PollIntervalSeconds);
        Assert.Equal(HotspotBand.FiveGHz, loaded.PreferredBand);
        Assert.Equal("我的热点", loaded.LastKnownSsid);
        Assert.True(loaded.MinimizeHintShown);
        Assert.NotNull(loaded.PendingApConfig);
        Assert.Equal("新热点", loaded.PendingApConfig!.Ssid);
        Assert.Equal("12345678", loaded.PendingApConfig.Passphrase);
        Assert.Equal(HotspotBand.TwoPointFourGHz, loaded.PendingApConfig.Band);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void JsonConfigStoreBacksUpCorruptedFileAndReturnsDefaults()
    {
        var path = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(path, "{ not valid json !!!");
        var store = new JsonConfigStore(path);

        var loaded = store.Load();

        Assert.True(loaded.AutoStartOnBoot);
        Assert.True(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public void RollingFileLoggerCreatesDirectoryAndRollsWhenExceedingMaxBytes()
    {
        var logPath = Path.Combine(_tempDir, "logs", "app.log");
        var logger = new RollingFileLogger(logPath, maxBytes: 256);

        for (var i = 0; i < 15; i++)
        {
            logger.Info($"Log entry number {i} with enough payload to trigger rotation");
        }

        Assert.True(File.Exists(logPath));
        Assert.True(File.Exists(logPath + ".1"));
        Assert.True(new FileInfo(logPath).Length <= 512);
    }
}
