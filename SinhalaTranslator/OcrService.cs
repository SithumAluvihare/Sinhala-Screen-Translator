using SinhalaTranslator.Core;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;

namespace SinhalaTranslator;

/// <summary>
/// Reads English text from an image with the OCR engine built into Windows (free and offline).
/// Needs the English language (with its "optical character recognition" feature) installed in Windows.
/// </summary>
public sealed class OcrService
{
    private readonly OcrEngine? _engine;

    public OcrService() => _engine = CreateEnglishEngine();

    public bool IsAvailable => _engine is not null;

    private static OcrEngine? CreateEnglishEngine()
    {
        foreach (var tag in new[] { "en-US", "en-GB", "en" })
        {
            try
            {
                var language = new Language(tag);
                if (OcrEngine.IsLanguageSupported(language) && OcrEngine.TryCreateFromLanguage(language) is { } engine)
                    return engine;
            }
            catch (ArgumentException)
            {
                // Tag not recognised on this system; try the next one.
            }
        }

        var anyEnglish = OcrEngine.AvailableRecognizerLanguages
            .FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        return anyEnglish is null ? null : OcrEngine.TryCreateFromLanguage(anyEnglish);
    }

    public async Task<string> RecognizeAsync(Drawing.Bitmap image)
    {
        if (_engine is null)
            throw new InvalidOperationException("English OCR isn't installed in Windows.");
        if (image.Width < 8 || image.Height < 8)
            return string.Empty;

        // Small text is read much more reliably after enlarging it.
        var scale = Math.Min(2.0, (double)OcrEngine.MaxImageDimension / Math.Max(image.Width, image.Height));
        var softwareBitmap = await Task.Run(() => ToSoftwareBitmap(image, scale));

        OcrResult result;
        using (softwareBitmap)
            result = await _engine.RecognizeAsync(softwareBitmap);

        var lines = new List<RecognizedLine>();
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            var top = line.Words.Min(w => w.BoundingRect.Y);
            var bottom = line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            lines.Add(new RecognizedLine(line.Text, top, bottom - top));
        }
        lines.Sort((a, b) => a.Top.CompareTo(b.Top));
        return OcrTextJoiner.Join(lines);
    }

    private static SoftwareBitmap ToSoftwareBitmap(Drawing.Bitmap source, double scale)
    {
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));

        using var resized = new Drawing.Bitmap(width, height, DrawingImaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(resized))
        {
            g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
            g.SmoothingMode = Drawing2D.SmoothingMode.HighQuality;
            g.DrawImage(source, new Drawing.Rectangle(0, 0, width, height));
        }

        var data = resized.LockBits(new Drawing.Rectangle(0, 0, width, height),
            DrawingImaging.ImageLockMode.ReadOnly, DrawingImaging.PixelFormat.Format32bppRgb);
        var pixels = new byte[width * height * 4];
        try
        {
            for (var row = 0; row < height; row++)
            {
                System.Runtime.InteropServices.Marshal.Copy(
                    data.Scan0 + row * data.Stride, pixels, row * width * 4, width * 4);
            }
        }
        finally
        {
            resized.UnlockBits(data);
        }

        // Screen captures have no real alpha channel; make every pixel opaque.
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

        var writer = new DataWriter();
        writer.WriteBytes(pixels);
        var buffer = writer.DetachBuffer();
        return SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
    }
}
