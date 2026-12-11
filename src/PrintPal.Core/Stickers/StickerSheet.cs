using SkiaSharp;

namespace PrintPal.Core.Stickers;

/// <summary>Lay out a thermal label sheet of cut-apart date stickers.</summary>
public static class StickerSheet
{
    public const double StripPitchIn = 0.26;

    // A FedEx doc-tab label is 4 x 6.75 in: a 4x6 label plus a 0.75 in tab. Printers
    // for it shift everything down by the tab, so only the top 6 in lands on the label.
    public const double DocTabPageMinIn = 6.6;
    public const double DocTabPageMaxIn = 6.9;
    public const double DocTabLabelIn = 6.0;

    /// <summary>The part of the page, from the top, that stickers may use.</summary>
    public static double UsableHeight(double pageHeightIn) =>
        pageHeightIn >= DocTabPageMinIn && pageHeightIn <= DocTabPageMaxIn ? DocTabLabelIn : pageHeightIn;

    public static int StickerCount(double pageHeightIn) =>
        Math.Max(1, (int)Math.Floor(pageHeightIn / StripPitchIn + 1e-6));

    /// <summary>MM/DD.</summary>
    public static string FormatDate(DateOnly d) => $"{d.Month:00}/{d.Day:00}";

    public static IReadOnlyList<string> StripTexts(string prefix, DateOnly dateA, int n,
        DateOnly? dateB = null, int? countA = null)
    {
        prefix = prefix.Trim();
        string Text(DateOnly d) => prefix.Length > 0 ? $"{prefix} {FormatDate(d)}" : FormatDate(d);

        if (dateB is null) return Enumerable.Repeat(Text(dateA), Math.Max(0, n)).ToList();
        var split = countA is null ? n : Math.Max(0, Math.Min(n, countA.Value));
        return Enumerable.Repeat(Text(dateA), split)
            .Concat(Enumerable.Repeat(Text(dateB.Value), Math.Max(0, n - split)))
            .ToList();
    }

    /// <summary>Environment variable naming a bold font file to use when no system Arial is found.</summary>
    public const string FontFileEnvVar = "PRINTPAL_FONT_FILE";

    private static readonly string[] FallbackFontFiles =
    {
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
    };

    private static bool Usable(SKTypeface? face)
    {
        if (face is null) return false;
        using var font = new SKFont(face, 12);
        return font.GetGlyphs("S")[0] != 0;
    }

    // Arial Bold, like the Python app; then a font file (env override / common Linux paths, since
    // Skia's Linux build has no fontconfig); finally Skia's default typeface.
    private static SKTypeface LoadTypeface()
    {
        var arial = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold);
        if (Usable(arial)) return arial!;
        arial?.Dispose();

        var candidates = new List<string>();
        var env = Environment.GetEnvironmentVariable(FontFileEnvVar);
        if (!string.IsNullOrEmpty(env)) candidates.Add(env);
        candidates.AddRange(FallbackFontFiles);
        foreach (var path in candidates.Where(File.Exists))
        {
            var face = SKTypeface.FromFile(path);
            if (Usable(face)) return face!;
            face?.Dispose();
        }
        return SKTypeface.Default;
    }

    private static (SKFont Font, SKRect Bounds)? FitText(SKTypeface face, string text, double maxW, double maxH, int maxSize)
    {
        int low = 1, high = maxSize;
        (SKFont, SKRect)? best = null;
        while (low <= high)
        {
            var size = (low + high) / 2;
            var font = new SKFont(face, size) { Edging = SKFontEdging.Antialias, Subpixel = false };
            font.MeasureText(text, out var b);
            if (b.Right - b.Left <= maxW && b.Bottom - b.Top <= maxH)
            {
                best?.Item1.Dispose();
                best = (font, b);
                low = size + 1;
            }
            else
            {
                font.Dispose();
                high = size - 1;
            }
        }
        return best;
    }

    /// <summary>
    /// The whole page as an opaque 8-bit greyscale bitmap (white background); the strips fill
    /// its top <paramref name="contentHeightIn"/> (default: all). The bitmap carries no DPI
    /// metadata: it is <paramref name="dpi"/> pixels per inch.
    /// </summary>
    public static SKBitmap RenderSheet(IReadOnlyList<string> texts, double pageWidthIn, double pageHeightIn,
        int dpi = 300, bool cutGuides = true, double? contentHeightIn = null)
    {
        var width = (int)Math.Round(pageWidthIn * dpi);
        var pageHeight = (int)Math.Round(pageHeightIn * dpi);
        // Draw in an opaque 32-bit surface (Skia can't reliably rasterise onto Gray8), then
        // convert to 8-bit greyscale at the end.
        var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, width), Math.Max(1, pageHeight),
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        var height = contentHeightIn is null
            ? pageHeight : Math.Min(pageHeight, (int)Math.Round(contentHeightIn.Value * dpi));
        if (texts.Count == 0 || width == 0 || height == 0) return ToGray(bitmap);

        var rowHeight = (double)height / texts.Count;
        using var face = LoadTypeface();
        var fitted = new Dictionary<string, (SKFont Font, SKRect Bounds)?>();
        try
        {
            foreach (var text in texts.Distinct().Where(t => t.Length > 0))
                fitted[text] = FitText(face, text, width * 0.92, rowHeight * 0.70,
                    Math.Max(1, (int)Math.Round(rowHeight * 2)));

            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var i = 0; i < texts.Count; i++)
            {
                if (!fitted.TryGetValue(texts[i], out var fit) || fit is null) continue;
                var (font, b) = fit.Value;
                var x = (width - b.Left - b.Right) / 2.0;
                var y = (i + 0.5) * rowHeight - (b.Top + b.Bottom) / 2.0;
                canvas.DrawText(texts[i], (float)Math.Round(x), (float)Math.Round(y), SKTextAlign.Left, font, paint);
            }
        }
        finally
        {
            foreach (var f in fitted.Values) f?.Font.Dispose();
        }

        if (cutGuides)
        {
            var dash = Math.Max(2, (int)Math.Round(dpi * 0.04));
            using var line = new SKPaint { Color = SKColors.Black, IsAntialias = false, Style = SKPaintStyle.Fill };
            for (var i = 1; i < texts.Count; i++)
            {
                var y = (int)Math.Round(i * rowHeight);
                if (y > 0 && y < height - 1)
                    for (var x = 0; x < width; x += dash * 2)
                        canvas.DrawRect(x, y, Math.Min(dash, width - x), 1, line);
            }
        }
        return ToGray(bitmap);
    }

    private static SKBitmap ToGray(SKBitmap color)
    {
        using (color)
        {
            var gray = new SKBitmap(new SKImageInfo(color.Width, color.Height, SKColorType.Gray8, SKAlphaType.Opaque));
            return color.CopyTo(gray, SKColorType.Gray8) ? gray : throw new InvalidOperationException("Greyscale conversion failed.");
        }
    }
}
