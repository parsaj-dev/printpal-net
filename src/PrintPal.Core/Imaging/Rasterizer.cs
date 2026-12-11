using System.Drawing;
using PDFtoImage;
using SkiaSharp;

namespace PrintPal.Core.Imaging;

/// <summary>
/// PDF and image loading. PDFs go through PDFium (PDFtoImage); images through Skia's decoders
/// (PNG/JPEG/BMP/GIF/WebP; TIFF is NOT supported by Skia). XPS/OXPS (which MuPDF reads in the
/// Python app) are out of scope here and throw <see cref="NotSupportedException"/>.
/// </summary>
public static class Rasterizer
{
    /// <summary>Assumed resolution of an image with no usable DPI metadata (thermal printer native).</summary>
    public const int DefaultImageDpi = 203;

    private static readonly string[] DocumentExt = { ".pdf", ".xps", ".oxps" };

    public static bool IsPdf(string path) => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a page-based document (PDF, XPS, OXPS) rendered at a chosen DPI.</summary>
    public static bool IsDocument(string path) => DocumentExt.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static byte[] ReadPdf(string path)
    {
        if (!IsPdf(path))
            throw new NotSupportedException("XPS/OXPS documents are not supported by the .NET port yet: " + path);
        return File.ReadAllBytes(path);
    }

    public static int PageCount(string path) => IsDocument(path) ? Conversion.GetPageCount(ReadPdf(path)) : 1;

    /// <summary>Page size in inches (after any /Rotate), PDFium reports points.</summary>
    public static (double Width, double Height) PageSizeInches(string path, int page = 0)
    {
        var bytes = ReadPdf(path);
        CheckPage(bytes, page);
        var sz = Conversion.GetPageSize(bytes, page);
        return (sz.Width / 72.0, sz.Height / 72.0);
    }

    private static int CheckPage(byte[] pdf, int page)
    {
        int n = Conversion.GetPageCount(pdf);
        if (page < 0 || page >= n)
            throw new ArgumentException($"Page {page} does not exist (file has {n} pages)");
        return n;
    }

    public static SKBitmap RasterizePdf(string path, int dpi = 200, int page = 0)
    {
        var bytes = ReadPdf(path);
        CheckPage(bytes, page);
        return RenderPage(bytes, page, dpi);
    }

    private static SKBitmap RenderPage(byte[] bytes, int page, int dpi)
    {
        using var raw = Conversion.ToImage(bytes, page, options: new RenderOptions(Dpi: dpi));
        return BitmapOps.ToRgb(raw);
    }

    /// <summary>
    /// Render only a region of a PDF page at <paramref name="outputDpi"/>. <paramref name="clipBox"/> is
    /// in detect-DPI pixels. Uses PDFium's render bounds, so a Letter sheet is never rasterised at print
    /// DPI just to keep a 4x6 corner.
    /// </summary>
    public static SKBitmap RasterizePdfRegion(string path, PixelBox clipBox, int detectDpi, int outputDpi, int page = 0)
    {
        var bytes = ReadPdf(path);
        CheckPage(bytes, page);
        double scale = 72.0 / detectDpi;
        var bounds = new RectangleF((float)(clipBox.X0 * scale), (float)(clipBox.Y0 * scale),
                                    (float)(clipBox.Width * scale), (float)(clipBox.Height * scale));
        using var raw = Conversion.ToImage(bytes, page,
            options: new RenderOptions(Dpi: outputDpi, Bounds: bounds, DpiRelativeToBounds: true));
        return BitmapOps.ToRgb(raw);
    }

    /// <summary>Every page (up to <paramref name="limit"/>) as (index, total, image); parses the file once.
    /// Images yield a single page.</summary>
    public static IEnumerable<(int Index, int Total, SKBitmap Image)> IterPages(string path, int dpi = 200, int? limit = null)
    {
        if (!IsDocument(path))
        {
            yield return (0, 1, LoadImageFile(path));
            yield break;
        }
        var bytes = ReadPdf(path);
        int total = Conversion.GetPageCount(bytes);
        int n = limit is > 0 ? Math.Min(total, limit.Value) : total;
        for (int i = 0; i < n; i++) yield return (i, total, RenderPage(bytes, i, dpi));
    }

    public static SKBitmap LoadImage(string path, int dpi = 200, int page = 0) =>
        IsDocument(path) ? RasterizePdf(path, dpi, page) : LoadImageFile(path);

    private static SKBitmap LoadImageFile(string path)
    {
        using var raw = SKBitmap.Decode(path);
        if (raw == null)
            throw new NotSupportedException("Could not decode image (unsupported format, e.g. TIFF): " + path);
        return BitmapOps.ToRgb(raw);
    }

    /// <summary>
    /// Best-effort pixels-per-inch of an image file: PNG pHYs, JPEG JFIF density, BMP header.
    /// Falls back to <see cref="DefaultImageDpi"/> when absent or implausible (&lt; 72). JPEG/TIFF EXIF
    /// resolution tags and GIF/WebP are not read.
    /// </summary>
    public static int ImageDpi(string path)
    {
        double? dpi = null;
        try { dpi = ReadDpi(File.ReadAllBytes(path)); } catch { dpi = null; }
        if (dpi is double v && v >= 72) return (int)Math.Round(v);
        return DefaultImageDpi;
    }

    public static double? ReadDpi(byte[] b)
    {
        if (b.Length > 33 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
        {
            int p = 8;
            while (p + 12 <= b.Length)
            {
                uint len = BE32(b, p);
                string type = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
                if (type == "pHYs" && len >= 9)
                {
                    uint ppx = BE32(b, p + 8);
                    return b[p + 16] == 1 && ppx > 0 ? ppx * 0.0254 : null;
                }
                if (type == "IDAT" || type == "IEND") break;
                p += 12 + (int)len;
            }
            return null;
        }
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            int p = 2;
            while (p + 4 <= b.Length && b[p] == 0xFF)
            {
                int marker = b[p + 1];
                int len = (b[p + 2] << 8) | b[p + 3];
                if (marker == 0xE0 && len >= 16 && b[p + 4] == 'J' && b[p + 5] == 'F')
                {
                    int units = b[p + 11];
                    int xd = (b[p + 12] << 8) | b[p + 13];
                    if (xd == 0) return null;
                    return units == 1 ? xd : units == 2 ? xd * 2.54 : null;
                }
                if (marker == 0xDA) break;
                p += 2 + len;
            }
            return null;
        }
        if (b.Length > 46 && b[0] == 'B' && b[1] == 'M')
        {
            int ppm = BitConverter.ToInt32(b, 38);
            return ppm > 0 ? ppm * 0.0254 : null;
        }
        return null;
    }

    private static uint BE32(byte[] b, int o) => (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
}
