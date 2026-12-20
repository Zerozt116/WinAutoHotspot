using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using WinAutoHotspot.Core.Models;

namespace WinAutoHotspot.App.Tray;

public sealed class TrayIconFactory : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Dictionary<HotspotState, (Icon Icon, IntPtr Handle)> _cache = new();
    private bool _disposed;

    public TrayIconFactory()
    {
        _cache[HotspotState.Running] = CreateHotspotIcon(Color.FromArgb(22, 163, 74));           // Green #16A34A
        _cache[HotspotState.WaitingForNetwork] = CreateHotspotIcon(Color.FromArgb(217, 119, 6)); // Amber #D97706
        _cache[HotspotState.Transitioning] = CreateHotspotIcon(Color.FromArgb(217, 119, 6));     // Amber #D97706
        _cache[HotspotState.Stopped] = CreateHotspotIcon(Color.FromArgb(107, 114, 128));         // Gray #6B7280
        _cache[HotspotState.Error] = CreateHotspotIcon(Color.FromArgb(220, 38, 38));             // Red #DC2626
    }

    public Icon GetIcon(HotspotState state)
    {
        return _cache.TryGetValue(state, out var entry)
            ? entry.Icon
            : _cache[HotspotState.Stopped].Icon;
    }

    private static (Icon Icon, IntPtr Handle) CreateHotspotIcon(Color badgeColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Filled rounded circle badge
        using (var bgBrush = new SolidBrush(badgeColor))
        {
            g.FillEllipse(bgBrush, 1, 1, 30, 30);
        }

        // White Wi-Fi arcs + center dot
        using var arcPen = new Pen(Color.White, 2.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        // Outer arc
        g.DrawArc(arcPen, 6, 8, 20, 20, 225, 90);
        // Inner arc
        g.DrawArc(arcPen, 10.5f, 12.5f, 11, 11, 225, 90);
        // Center dot
        using (var dotBrush = new SolidBrush(Color.White))
        {
            g.FillEllipse(dotBrush, 13.8f, 20.5f, 4.4f, 4.4f);
        }

        var hIcon = bmp.GetHicon();
        var icon = Icon.FromHandle(hIcon);
        return (icon, hIcon);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var entry in _cache.Values)
        {
            entry.Icon.Dispose();
            DestroyIcon(entry.Handle);
        }
        _cache.Clear();
    }
}
