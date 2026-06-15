using System.Drawing;
using System.Drawing.Drawing2D;
using CommitmentsAssistant.Domain;

namespace CommitmentsAssistant.App.Tray;

/// <summary>
/// Generates simple state-coloured tray icons at runtime, so no binary .ico assets are
/// required. Each <see cref="TrayStatus"/> maps to a distinct colour and glyph.
/// </summary>
public sealed class TrayIconFactory : IDisposable
{
    private readonly Dictionary<TrayStatus, Icon> _cache = new();

    public Icon Get(TrayStatus status)
    {
        if (_cache.TryGetValue(status, out var cached)) return cached;
        var icon = Create(status);
        _cache[status] = icon;
        return icon;
    }

    private static Icon Create(TrayStatus status)
    {
        var (fill, glyph) = status switch
        {
            TrayStatus.Normal => (Color.FromArgb(0x2E, 0x7D, 0x32), '✓'),
            TrayStatus.Paused => (Color.FromArgb(0x75, 0x75, 0x75), '⏸'),
            TrayStatus.AuthenticationRequired => (Color.FromArgb(0xF9, 0xA8, 0x25), '!'),
            TrayStatus.Processing => (Color.FromArgb(0x15, 0x65, 0xC0), '…'),
            TrayStatus.Error => (Color.FromArgb(0xC6, 0x28, 0x28), '×'),
            _ => (Color.FromArgb(0x2E, 0x7D, 0x32), '✓')
        };

        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(fill);
            g.FillEllipse(brush, 1, 1, size - 2, size - 2);
            using var pen = new Pen(Color.FromArgb(60, Color.White), 1.5f);
            g.DrawEllipse(pen, 1, 1, size - 3, size - 3);
            using var font = new Font("Segoe UI Symbol", 15, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph.ToString(), font, textBrush, new RectangleF(0, 0, size, size), sf);
        }

        var hicon = bmp.GetHicon();
        // Clone so we can destroy the GDI handle immediately.
        using var temp = Icon.FromHandle(hicon);
        var result = (Icon)temp.Clone();
        NativeMethods.DestroyIcon(hicon);
        return result;
    }

    public void Dispose()
    {
        foreach (var icon in _cache.Values) icon.Dispose();
        _cache.Clear();
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr handle);
    }
}
