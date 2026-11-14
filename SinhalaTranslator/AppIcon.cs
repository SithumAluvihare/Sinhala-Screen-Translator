using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;

namespace SinhalaTranslator;

/// <summary>
/// Draws the app icon (a green rounded square with "සි") in code, so the project needs no image files.
/// </summary>
public static class AppIcon
{
    public static readonly Drawing.Color Brand = Drawing.Color.FromArgb(0x1B, 0x6B, 0x47);

    private static Drawing.Icon? _trayIcon;

    /// <summary>16-32 px icon for the system tray (created once, kept for the app's lifetime).</summary>
    public static Drawing.Icon TrayIcon => _trayIcon ??= CreateIcon(32);

    /// <summary>Icon for WPF windows (title bar, Alt+Tab).</summary>
    public static ImageSource WindowIcon()
    {
        using var bitmap = Render(64);
        var hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    private static Drawing.Icon CreateIcon(int size)
    {
        using var bitmap = Render(size);
        var hIcon = bitmap.GetHicon();
        try
        {
            // Clone so the icon owns its own handle and we can free the temporary one.
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            Native.DestroyIcon(hIcon);
        }
    }

    private static Drawing.Bitmap Render(int size)
    {
        var bitmap = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Drawing.Color.Transparent);

        var radius = size * 0.22f;
        using (var path = RoundedRect(new Drawing.RectangleF(0, 0, size - 1, size - 1), radius))
        using (var fill = new Drawing.SolidBrush(Brand))
            g.FillPath(fill, path);

        using var font = new Drawing.Font("Nirmala UI", size * 0.46f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var white = new Drawing.SolidBrush(Drawing.Color.White);
        using var format = new Drawing.StringFormat
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center,
        };
        g.DrawString("සි", font, white, new Drawing.RectangleF(0, size * 0.02f, size, size), format);
        return bitmap;
    }

    private static Drawing2D.GraphicsPath RoundedRect(Drawing.RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new Drawing2D.GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
