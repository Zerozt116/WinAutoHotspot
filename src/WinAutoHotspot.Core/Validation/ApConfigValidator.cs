using System.Text;
using WinAutoHotspot.Core.Models;

namespace WinAutoHotspot.Core.Validation;

public sealed record ValidationResult(bool IsValid, string ErrorMessage)
{
    public static ValidationResult Valid() => new(true, string.Empty);
    public static ValidationResult Invalid(string message) => new(false, message);
}

public static class ApConfigValidator
{
    public const int MaxSsidUtf8Bytes = 32;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 63;

    public static int GetSsidByteCount(string? ssid)
    {
        return string.IsNullOrEmpty(ssid) ? 0 : Encoding.UTF8.GetByteCount(ssid);
    }

    public static ValidationResult Validate(ApCredentials credentials)
    {
        if (string.IsNullOrWhiteSpace(credentials.Ssid))
        {
            return ValidationResult.Invalid("热点名称不能为空。");
        }

        var ssidBytes = GetSsidByteCount(credentials.Ssid);
        if (ssidBytes > MaxSsidUtf8Bytes)
        {
            return ValidationResult.Invalid($"热点名称 UTF-8 长度不能超过 {MaxSsidUtf8Bytes} 字节（当前 {ssidBytes} 字节）。");
        }

        var passphrase = credentials.Passphrase ?? string.Empty;
        if (passphrase.Length < MinPasswordLength || passphrase.Length > MaxPasswordLength)
        {
            return ValidationResult.Invalid($"热点密码长度必须为 {MinPasswordLength}~{MaxPasswordLength} 位字符。");
        }

        foreach (var ch in passphrase)
        {
            if (ch < 0x20 || ch > 0x7E)
            {
                return ValidationResult.Invalid("热点密码只能包含可见 ASCII 英文、数字或符号。");
            }
        }

        return ValidationResult.Valid();
    }
}
