using SkiaSharp;

namespace PrintPal.Core.Imaging;

/// <summary>Colour-bitmap helpers matching the PIL operations the Python code uses.</summary>
public static class BitmapOps
{
    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);

    /// <summary>Copy to an opaque RGBA bitmap, flattening transparency onto white.</summary>
    public static SKBitmap ToRgb(SKBitmap src)
    {
        var dst = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.White);
        using var im = SKImage.FromBitmap(src);
        c.DrawImage(im, 0, 0, Nearest);
        return dst;
    }

    public static SKBitmap Crop(SKBitmap src, PixelBox box)
    {
        int x0 = Math.Clamp(box.X0, 0, src.Width), x1 = Math.Clamp(box.X1, x0, src.Width);
        int y0 = Math.Clamp(box.Y0, 0, src.Height), y1 = Math.Clamp(box.Y1, y0, src.Height);
        var dst = new SKBitmap(new SKImageInfo(Math.Max(1, x1 - x0), Math.Max(1, y1 - y0), SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.White);
        using var im = SKImage.FromBitmap(src);
        c.DrawImage(im, new SKRect(x0, y0, x1, y1), new SKRect(0, 0, x1 - x0, y1 - y0), Nearest);
        return dst;
    }

    /// <summary>Rotate counter-clockwise by a multiple of 90 degrees (lossless, PIL ROTATE_90 etc.).</summary>
    public static SKBitmap RotateCcw(SKBitmap src, int degrees)
    {
        degrees = ((degrees % 360) + 360) % 360;
        if (degrees == 0) return src;
        int w = src.Width, h = src.Height;
        bool swap = degrees != 180;
        var dst = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.White);
        switch (degrees)
        {
            case 90: c.Translate(0, w); c.RotateDegrees(-90); break;
            case 180: c.Translate(w, h); c.RotateDegrees(180); break;
            case 270: c.Translate(h, 0); c.RotateDegrees(90); break;
            default: throw new ArgumentException("degrees must be a multiple of 90");
        }
        using var im = SKImage.FromBitmap(src);
        c.DrawImage(im, 0, 0, Nearest);
        return dst;
    }

    /// <summary>Rotate clockwise (the app's manual-rotation direction).</summary>
    public static SKBitmap RotateCw(SKBitmap src, int degrees) => RotateCcw(src, -degrees);
}
