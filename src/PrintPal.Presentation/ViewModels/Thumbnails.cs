using SkiaSharp;

namespace PrintPal.Presentation.ViewModels;

public static class Thumbnails
{
    /// <summary>A copy of <paramref name="src"/> scaled down so its longest side is at most <paramref name="max"/> px.</summary>
    public static SKBitmap Make(SKBitmap src, int max)
    {
        var k = Math.Min(1.0, max / (double)Math.Max(src.Width, src.Height));
        var w = Math.Max(1, (int)Math.Round(src.Width * k));
        var h = Math.Max(1, (int)Math.Round(src.Height * k));
        var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        using var img = SKImage.FromBitmap(src);
        canvas.DrawImage(img, new SKRect(0, 0, src.Width, src.Height), new SKRect(0, 0, w, h),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
        return dst;
    }

    public static SKBitmap? Decode(byte[]? png) => png is { Length: > 0 } ? SKBitmap.Decode(png) : null;
}
