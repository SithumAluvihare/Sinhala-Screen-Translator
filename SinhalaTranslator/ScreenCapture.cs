using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SinhalaTranslator.Core;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace SinhalaTranslator;

/// <summary>
/// A frozen picture of every monitor, taken the moment the shortcut is pressed.
/// The selection overlay shows it, and the selected part is cut out of it for OCR,
/// so the overlay itself can never end up in the captured image.
/// </summary>
public sealed class ScreenSnapshot : IDisposable
{
    private readonly Drawing.Bitmap _bitmap;

    /// <summary>Position and size of the whole virtual screen in physical pixels.</summary>
    public PixelRect Bounds { get; }

    private ScreenSnapshot(Drawing.Bitmap bitmap, PixelRect bounds)
    {
        _bitmap = bitmap;
        Bounds = bounds;
    }

    public static ScreenSnapshot CaptureAllMonitors()
    {
        var bounds = new PixelRect(
            Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));

        var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height, DrawingImaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, new Drawing.Size(bounds.Width, bounds.Height),
                Drawing.CopyPixelOperation.SourceCopy);
        }
        return new ScreenSnapshot(bitmap, bounds);
    }

    /// <summary>The snapshot as a WPF image for the selection overlay.</summary>
    public BitmapSource ToBitmapSource()
    {
        var rect = new Drawing.Rectangle(0, 0, _bitmap.Width, _bitmap.Height);
        var data = _bitmap.LockBits(rect, DrawingImaging.ImageLockMode.ReadOnly, DrawingImaging.PixelFormat.Format32bppRgb);
        try
        {
            var source = BitmapSource.Create(
                data.Width, data.Height, 96, 96, PixelFormats.Bgr32, null,
                data.Scan0, data.Stride * data.Height, data.Stride);
            source.Freeze();
            return source;
        }
        finally
        {
            _bitmap.UnlockBits(data);
        }
    }

    /// <summary>Copies out a region given relative to the snapshot's top-left corner.</summary>
    public Drawing.Bitmap Crop(Int32Rect region)
    {
        var r = new Drawing.Rectangle(region.X, region.Y, region.Width, region.Height);
        r.Intersect(new Drawing.Rectangle(0, 0, _bitmap.Width, _bitmap.Height));
        if (r.Width <= 0 || r.Height <= 0)
            throw new ArgumentException("The selected region is outside the screen.", nameof(region));
        return _bitmap.Clone(r, DrawingImaging.PixelFormat.Format32bppRgb);
    }

    public void Dispose() => _bitmap.Dispose();
}
