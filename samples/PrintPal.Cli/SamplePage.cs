using SkiaSharp;
using ZXing;

namespace PrintPal.Cli;

/// <summary>
/// Draws a made-up Letter page: a shipping label in the top half and instruction text below,
/// the layout carriers email as a PDF. Nothing on it is real. Text is drawn as word-shaped
/// blocks so the page needs no fonts.
/// </summary>
internal static class SamplePage
{
    private const int Dpi = 200;
    public const string Tracking = "1Z999AA10123456784"; // the carrier's published example number

    public static void WritePdf(string path)
    {
        const int w = 1700, h = 2200; // 8.5 x 11 in at 200 dpi
        using var stream = File.Create(path);
        using var doc = SKDocument.CreatePdf(stream);
        using var c = doc.BeginPage(w * 72f / Dpi, h * 72f / Dpi);
        c.Scale(72f / Dpi);
        c.Save();
        c.Translate(120, 100);
        DrawLabel(c);
        c.Restore();
        TextRows(c, 140, 1480, 1400, 10, 26, 22, seed: 99); // "fold here, tape to the box" text
        doc.EndPage();
        doc.Close();
    }

    private static void DrawLabel(SKCanvas c)
    {
        using var black = new SKPaint { Color = SKColors.Black };
        using var stroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        c.DrawRect(4, 4, 792, 1192, stroke);
        c.DrawRect(24, 24, 752, 100, black);          // carrier band
        TextRows(c, 30, 144, 700, 5, 20, 14, seed: 1); // ship-from
        c.DrawRect(24, 330, 752, 4, black);
        TextRows(c, 40, 350, 650, 6, 30, 20, seed: 2); // address block
        const float module = 3f;
        var matrix = new MultiFormatWriter().encode(Tracking, BarcodeFormat.CODE_128, 0, 0);
        float x = (800 - matrix.Width * module) / 2;
        for (int i = 0; i < matrix.Width; i++)
            if (matrix[i, 0]) c.DrawRect(x + i * module, 660, module, 260, black);
        TextRows(c, 200, 940, 400, 2, 24, 16, seed: 3);
        TextRows(c, 30, 1040, 700, 4, 22, 14, seed: 4);
    }

    private static void TextRows(SKCanvas c, int x, int y, int width, int rows, int rowH, int rowGap, int seed)
    {
        var rng = new Random(seed);
        using var p = new SKPaint { Color = SKColors.Black };
        for (int r = 0; r < rows; r++)
        {
            int cx = x, cy = y + r * (rowH + rowGap);
            int lineW = (int)(width * (0.6 + 0.4 * rng.NextDouble()));
            while (cx < x + lineW)
            {
                int ww = Math.Min(rng.Next(24, 100), x + lineW - cx);
                c.DrawRect(cx, cy, ww, rowH, p);
                cx += ww + 14;
            }
        }
    }
}
