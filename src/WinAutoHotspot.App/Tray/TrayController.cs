using WinAutoHotspot.Core.Models;

namespace WinAutoHotspot.App.Tray;

public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly TrayIconFactory _iconFactory;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _toggleItem;
    private string? _lastNotifiedErrorCode;
    private bool _disposed;

    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ToggleHotspotRequested;
    public event EventHandler? OpenLogRequested;
    public event EventHandler? ExitRequested;

    public TrayController(TrayIconFactory iconFactory)
    {
        _iconFactory = iconFactory;

        _statusItem = new ToolStripMenuItem("状态：初始化中...") { Enabled = false };
        _toggleItem = new ToolStripMenuItem("立即开启热点");
        _toggleItem.Click += (_, _) => ToggleHotspotRequested?.Invoke(this, EventArgs.Empty);

        var openSettingsItem = new ToolStripMenuItem("打开设置窗口");
        openSettingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        var openLogItem = new ToolStripMenuItem("查看运行日志");
        openLogItem.Click += (_, _) => OpenLogRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new ToolStripMenuItem("退出程序");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleItem);
        menu.Items.Add(openSettingsItem);
        menu.Items.Add(openLogItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _iconFactory.GetIcon(HotspotState.Stopped),
            Text = "WinAutoHotspot - 初始化中",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateSnapshot(HotspotSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Icon = _iconFactory.GetIcon(snapshot.State);

        var tooltip = snapshot.State switch
        {
            HotspotState.Running => $"WinAutoHotspot - 热点已开启 ({snapshot.ClientCount} 台设备)",
            HotspotState.WaitingForNetwork => "WinAutoHotspot - 等待电脑联网中",
            HotspotState.Transitioning => $"WinAutoHotspot - {snapshot.StatusTitle}",
            HotspotState.Error => $"WinAutoHotspot - {snapshot.StatusTitle}",
            _ => "WinAutoHotspot - 热点已关闭"
        };
        _notifyIcon.Text = TruncateTooltip(tooltip);

        _statusItem.Text = snapshot.State == HotspotState.Running
            ? $"状态：热点已开启 ({snapshot.ClientCount} 台设备)"
            : $"状态：{snapshot.StatusTitle}";

        _toggleItem.Enabled = snapshot.State != HotspotState.Transitioning;
        _toggleItem.Text = snapshot.State == HotspotState.Running ? "关闭热点" : "立即开启热点";

        // Deduplicated error balloon notification
        if (snapshot.State == HotspotState.Error && !string.IsNullOrWhiteSpace(snapshot.ErrorCode))
        {
            if (!string.Equals(_lastNotifiedErrorCode, snapshot.ErrorCode, StringComparison.Ordinal))
            {
                _lastNotifiedErrorCode = snapshot.ErrorCode;
                ShowBalloon("热点开启遇到问题", snapshot.StatusDetail, ToolTipIcon.Warning);
            }
        }
        else if (snapshot.State is HotspotState.Running or HotspotState.Stopped)
        {
            _lastNotifiedErrorCode = null;
        }
    }

    public void ShowMinimizeHint()
    {
        ShowBalloon("WinAutoHotspot", "已最小化到系统托盘，热点守护继续在后台运行", ToolTipIcon.Info);
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3500, title, message, icon);
    }

    private static string TruncateTooltip(string text, int maxLength = 60)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text;
        }

        return text[..(maxLength - 1)] + "…";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
    }
}
