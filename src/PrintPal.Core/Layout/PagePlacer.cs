using SkiaSharp;

namespace PrintPal.Core.Layout;

/// <summary>
/// The device-pixel geometry of a label on a page: the label is drawn into the
/// integer rectangle (X, Y, W, H), taking <see cref="Source"/> (in the already-rotated
/// image's pixels) scaled to <see cref="OutWidth"/> x <see cref="OutHeight"/>
/// (smaller than W x H only when the 6000 px device cap applies).
/// </summary>
public sealed record DevicePlacement(bool Rotated, int X, int Y, int W, int H,
    SKRect Source, int OutWidth, int OutHeight);

/// <summary>Platform-independent half of printing.py: sizing, rotating and positioning a label on a page.</summary>
public static class PagePlacer
{
    /// <summary>Print at most this many device pixels per side (guards against a pathological media size).</summary>
    public const int MaxDevicePx = 6000;

    /// <summary>Assumed resolution of an image that doesn't say (only matters for actual-size printing).</summary>
    public const double FallbackImageDpi = 300;

    /// <summary>The resolution a print image was rendered at; the fallback for a missing or implausible (&lt;= 1) value.</summary>
    public static double ImageDpiOf(double? dpi) =>
        dpi is { } v && double.IsFinite(v) && v > 1 ? v : FallbackImageDpi;

    /// <summary>
    /// Lay an iw x ih image (imageDpi) out on a pageW x pageH page whose units are
    /// dpiX / dpiY per inch. Pure arithmetic shared by printing and the layout preview;
    /// the result may extend past the page (the caller clips).
    /// </summary>
    public static Placement Place(double iw, double ih, double imageDpi, double pageW, double pageH,
        double dpiX, double dpiY, PrintLayout? layout = null, bool fitRotate = true)
    {
        layout ??= new PrintLayout();
        var rotated = false;
        if (fitRotate && iw > 0 && ih > 0 && pageW > 0 && pageH > 0)
        {
            if ((iw > ih) != (pageW > pageH))
            {
                // Rotating aligns the long axes; take it if it prints meaningfully bigger.
                double Fit(double w, double h) => Math.Min(pageW / w, pageH / h);
                if (Fit(ih, iw) > Fit(iw, ih) * 1.02)
                {
                    rotated = true;
                    (iw, ih) = (ih, iw);
                }
            }
        }
        iw = Math.Max(1e-6, iw);
        ih = Math.Max(1e-6, ih);

        double w, h;
        if (layout.Mode == LayoutModes.Percent)
        {
            var k = Math.Max(1.0, Math.Min(1000.0, layout.Percent)) / 100.0 / Math.Max(1e-6, imageDpi);
            w = iw * k * dpiX;
            h = ih * k * dpiY;
        }
        else if (layout.Mode == LayoutModes.Size)
        {
            var bw = Math.Max(0.1, layout.WidthIn) * dpiX;
            var bh = Math.Max(0.1, layout.HeightIn) * dpiY;
            if (layout.KeepAspect)
            {
                var s = Math.Min(bw / iw, bh / ih);
                w = iw * s;
                h = ih * s;
            }
            else
            {
                w = bw;
                h = bh;
            }
        }
        else
        {
            var s = Math.Min(pageW / iw, pageH / ih);
            w = iw * s;
            h = ih * s;
        }

        var (ax, ay) = PrintLayout.Anchors.TryGetValue(layout.Anchor, out var a) ? a : PrintLayout.Anchors["center"];
        var x = (pageW - w) * ax + layout.OffsetXIn * dpiX;
        var y = (pageH - h) * ay + layout.OffsetYIn * dpiY;
        return new Placement(rotated, x, y, w, h);
    }

    /// <summary>
    /// The target rectangle for an image on a (pageW x pageH) device page, clipped to the page,
    /// plus the matching source crop. Throws <see cref="ArgumentException"/> if the label lands
    /// entirely off the page. A non-positive page yields the image's own size at (0, 0).
    /// </summary>
    public static DevicePlacement Compute(int imageWidth, int imageHeight, double? imageDpi, int pageW, int pageH,
        bool fitRotate = true, PrintLayout? layout = null, (double X, double Y)? deviceDpi = null)
    {
        if (pageW <= 0 || pageH <= 0)
            return new DevicePlacement(false, 0, 0, imageWidth, imageHeight,
                new SKRect(0, 0, imageWidth, imageHeight), imageWidth, imageHeight);

        var (dpiX, dpiY) = deviceDpi ?? (300.0, 300.0);
        var p = Place(imageWidth, imageHeight, ImageDpiOf(imageDpi), pageW, pageH, dpiX, dpiY, layout, fitRotate);
        double iw = imageWidth, ih = imageHeight;
        if (p.Rotated) (iw, ih) = (ih, iw);

        // Clip the label's device rectangle to the page.
        double vx0 = Math.Max(0.0, p.X), vy0 = Math.Max(0.0, p.Y);
        double vx1 = Math.Min(pageW, p.X + p.W), vy1 = Math.Min(pageH, p.Y + p.H);
        if (vx1 - vx0 < 1 || vy1 - vy0 < 1)
            throw new ArgumentException("The label is positioned entirely off the page -- " +
                                        "check the size and position settings.");
        var dx0 = (int)Math.Round(vx0);
        var dy0 = (int)Math.Round(vy0);
        var dw = Math.Max(1, (int)Math.Round(vx1) - dx0);
        var dh = Math.Max(1, (int)Math.Round(vy1) - dy0);

        // The matching part of the source image.
        double sx = iw / p.W, sy = ih / p.H;
        var src = new SKRect((float)((vx0 - p.X) * sx), (float)((vy0 - p.Y) * sy),
                             (float)((vx1 - p.X) * sx), (float)((vy1 - p.Y) * sy));

        // Cap the bitmap uniformly (keeps the aspect); the printer stretches the rest.
        var cap = Math.Min(1.0, MaxDevicePx / (double)Math.Max(dw, dh));
        var outW = Math.Max(1, (int)Math.Round(dw * cap));
        var outH = Math.Max(1, (int)Math.Round(dh * cap));
        return new DevicePlacement(p.Rotated, dx0, dy0, dw, dh, src, outW, outH);
    }

    /// <summary>A label ready to blit: <see cref="Image"/> drawn into the device rectangle (X, Y, W, H). Dispose it.</summary>
    public sealed record PlacedImage(SKBitmap Image, int X, int Y, int W, int H) : IDisposable
    {
        public void Dispose() => Image.Dispose();
    }

    /// <summary>Size, rotate and position <paramref name="image"/> on a device page; only the part that lands on the page is resampled.</summary>
    public static PlacedImage PlaceOnPage(SKBitmap image, int pageW, int pageH, double? imageDpi = null,
        bool fitRotate = true, PrintLayout? layout = null, (double X, double Y)? deviceDpi = null)
    {
        var g = Compute(image.Width, image.Height, imageDpi, pageW, pageH, fitRotate, layout, deviceDpi);
        if (pageW <= 0 || pageH <= 0)
            return new PlacedImage(ToOpaque(image), 0, 0, image.Width, image.Height);

        SKBitmap? rotated = null;
        try
        {
            if (g.Rotated) rotated = Rotate90Ccw(image);
            var source = rotated ?? image;
            var result = new SKBitmap(new SKImageInfo(g.OutWidth, g.OutHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(result);
            canvas.Clear(SKColors.White);
            using var img = SKImage.FromBitmap(source);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(img, g.Source, new SKRect(0, 0, g.OutWidth, g.OutHeight),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            return new PlacedImage(result, g.X, g.Y, g.W, g.H);
        }
        finally
        {
            rotated?.Dispose();
        }
    }

    /// <summary>Scale an image onto a device rectangle: (resized RGB image, offsetX, offsetY).</summary>
    public static (SKBitmap Image, int X, int Y) PrepareForPage(SKBitmap image, int pageW, int pageH,
        double? imageDpi = null, bool fitRotate = true, PrintLayout? layout = null, (double X, double Y)? deviceDpi = null)
    {
        var pl = PlaceOnPage(image, pageW, pageH, imageDpi, fitRotate, layout, deviceDpi);
        return (pl.Image, pl.X, pl.Y);
    }

    private static SKBitmap Rotate90Ccw(SKBitmap src)
    {
        var dst = new SKBitmap(new SKImageInfo(src.Height, src.Width, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        canvas.Translate(0, src.Width);
        canvas.RotateDegrees(-90);
        using var img = SKImage.FromBitmap(src);
        canvas.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), null);
        return dst;
    }

    private static SKBitmap ToOpaque(SKBitmap src)
    {
        var dst = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        using var img = SKImage.FromBitmap(src);
        canvas.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), null);
        return dst;
    }
}
