using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace mazal.LenovoChargingLimit;

internal sealed class TrayIcons : IDisposable
{
    private readonly Dictionary<(TrayState, Color, int), Icon> _cache = new();
    private Color _ink;

    public TrayIcons() => RefreshTheme();

    public void RefreshTheme()
    {
        // The taskbar follows the system theme, which can differ from the app theme.
        _ink = SystemColors.Window.GetBrightness() > 0.5f ? Color.Black : Color.White;
        if (SystemInformation.HighContrast)
            return;

        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            if (Registry.GetValue(key, "SystemUsesLightTheme", null) is int light)
                _ink = light == 0 ? Color.White : Color.Black;
            else
                _ink = Color.White;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Keep the system color fallback.
        }
    }

    public Icon Get(TrayState state)
    {
        int size = SystemInformation.SmallIconSize.Width;
        var key = (state, _ink, size);
        if (!_cache.TryGetValue(key, out var icon))
            _cache[key] = icon = Draw(state, _ink, size);
        return icon;
    }

    // Draw in a 16 x 16 coordinate system. Keep straight edges aligned at 100% scale.
    internal static Icon Draw(TrayState state, Color ink, int size)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(ink))
        using (var pen = new Pen(ink, 1.5f))
        {
            g.ScaleTransform(size / 16f, size / 16f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawRoundedRectangle(pen, new RectangleF(0.75f, 2.75f, 12.5f, 10.5f), new SizeF(2, 2));
            g.FillRectangle(brush, 15, 6, 1, 4);

            switch (state)
            {
                case TrayState.Charging:
                    g.FillPolygon(brush, new PointF[] {
                        new(8.7f, 4), new(3.8f, 8.8f), new(6.5f, 8.8f),
                        new(5.3f, 12), new(10.2f, 7.2f), new(7.5f, 7.2f)
                    });
                    break;
                case TrayState.Paused:
                    brush.Color = ink == Color.White ? Color.FromArgb(74, 222, 128) : Color.FromArgb(0, 130, 62);
                    g.FillRectangle(brush, 4, 5, 2, 6);
                    g.FillRectangle(brush, 8, 5, 2, 6);
                    break;
                case TrayState.Full:
                    pen.Width = 1.8f;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[] { new(3.5f, 7.5f), new(6, 10), new(10.5f, 5.5f) });
                    break;
                case TrayState.Error:
                    g.FillRectangle(brush, 6, 4, 2, 5);
                    g.FillRectangle(brush, 6, 10, 2, 2);
                    break;
            }
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        foreach (var icon in _cache.Values)
            icon.Dispose();
        _cache.Clear();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
