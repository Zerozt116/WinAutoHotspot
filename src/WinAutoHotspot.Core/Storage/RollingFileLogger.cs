using System.Text;
using WinAutoHotspot.Core.Abstractions;

namespace WinAutoHotspot.Core.Storage;

public sealed class RollingFileLogger : IAppLogger
{
    private readonly long _maxBytes;
    private readonly object _gate = new();

    public string LogFilePath { get; }

    public RollingFileLogger(string logFilePath, long maxBytes = 1024 * 1024)
    {
        LogFilePath = logFilePath;
        _maxBytes = Math.Max(128, maxBytes);
    }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        lock (_gate)
        {
            try
            {
                var dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length >= _maxBytes)
                {
                    var backupPath = LogFilePath + ".1";
                    File.Move(LogFilePath, backupPath, overwrite: true);
                }

                var sb = new StringBuilder();
                sb.Append('[').Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("] ");
                sb.Append('[').Append(level).Append("] ");
                sb.AppendLine(message);
                if (exception is not null)
                {
                    sb.AppendLine(exception.ToString());
                }

                File.AppendAllText(LogFilePath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash the application.
            }
        }
    }
}
