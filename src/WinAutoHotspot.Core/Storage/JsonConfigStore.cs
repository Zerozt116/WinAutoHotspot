using System.Text.Json;
using System.Text.Json.Serialization;
using WinAutoHotspot.Core.Abstractions;
using WinAutoHotspot.Core.Models;

namespace WinAutoHotspot.Core.Storage;

public sealed class JsonConfigStore : IConfigStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly object _gate = new();

    public JsonConfigStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_filePath))
            {
                return new AppConfig();
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, SerializerOptions);
                return Normalize(loaded ?? new AppConfig());
            }
            catch
            {
                TryBackupCorruptedFile();
                return new AppConfig();
            }
        }
    }

    public void Save(AppConfig config)
    {
        lock (_gate)
        {
            var normalized = Normalize(config.Clone());
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmpPath = _filePath + ".tmp";
            var json = JsonSerializer.Serialize(normalized, SerializerOptions);
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
    }

    private static AppConfig Normalize(AppConfig config)
    {
        if (config.PollIntervalSeconds < 3)
        {
            config.PollIntervalSeconds = 10;
        }
        config.LastKnownSsid ??= string.Empty;
        return config;
    }

    private void TryBackupCorruptedFile()
    {
        try
        {
            var backupPath = _filePath + ".corrupt";
            File.Copy(_filePath, backupPath, overwrite: true);
        }
        catch
        {
            // Best-effort backup.
        }
    }
}
