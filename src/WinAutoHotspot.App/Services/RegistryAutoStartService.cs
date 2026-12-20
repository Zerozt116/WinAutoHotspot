using Microsoft.Win32;
using WinAutoHotspot.Core.Abstractions;

namespace WinAutoHotspot.App.Services;

public sealed class RegistryAutoStartService : IAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WinAutoHotspot";

    private readonly IAppLogger _logger;

    public RegistryAutoStartService(IAppLogger logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            _logger.Warn($"读取开机自启注册表失败: {ex.Message}");
            return false;
        }
    }

    public void SetEnabled(bool enabled, string executablePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                _logger.Warn("无法打开当前用户的注册表 Run 键。");
                return;
            }

            if (enabled)
            {
                var command = BuildCommand(executablePath);
                key.SetValue(ValueName, command, RegistryValueKind.String);
                _logger.Info($"已写入开机自启注册表项: {command}");
            }
            else
            {
                if (key.GetValue(ValueName) is not null)
                {
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                    _logger.Info("已移除开机自启注册表项。");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("更新开机自启注册表项失败。", ex);
        }
    }

    public void SyncPathIfEnabled(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            var existing = key?.GetValue(ValueName) as string;
            if (string.IsNullOrWhiteSpace(existing))
            {
                return;
            }

            var expected = BuildCommand(executablePath);
            if (!string.Equals(existing, expected, StringComparison.OrdinalIgnoreCase))
            {
                key!.SetValue(ValueName, expected, RegistryValueKind.String);
                _logger.Info($"检测到程序路径变更，已自动修复开机自启路径: {expected}");
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"同步开机自启路径失败: {ex.Message}");
        }
    }

    private static string BuildCommand(string executablePath) => $"\"{executablePath}\" --autostart";
}
