using PrintPal.Core.Detection;
using PrintPal.Core.Imaging;
using SkiaSharp;
using ZXing;
using ZXing.Common;

namespace PrintPal.Core.Tests;

/// <summary>Scanner that returns canned barcodes regardless of the image, like the Python monkeypatched zbar.</summary>
public sealed class FakeScanner : IBarcodeScanner
{
    private readonly Func<bool, IReadOnlyList<Barcode>> _fn;
    public List<bool> Calls { get; } = new();

    public FakeScanner(params Barcode[] barcodes) : this(_ => barcodes) { }
    public FakeScanner(Func<bool, IReadOnlyList<Barcode>> fn) => _fn = fn;

    public IReadOnlyList<Barcode> Scan(GrayImage gray, bool fallbackAllFormats)
    {
        Calls.Add(fallbackAllFormats);
        return _fn(fallbackAllFormats);
    }

    public static Barcode Bc(int left, int top, int width, int height, string orientation = "UP",
                             string type = "CODE128", string data = "1Z999AA10123456784")
        => new(new PixelBox(left, top, left + width, top + height), orientation, type, data);
}

/// <summary>Synthetic pages: white bitmaps, solid blocks, text-like rows and real CODE_128 barcodes.</summary>
public static class Synth
{
    public const int Dpi = 200;

    public static SKBitmap Blank(int w, int h)
    {
        var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(b);
        c.Clear(SKColors.White);
        return b;
    }

    public static SKBitmap WithBlock(SKBitmap img, PixelBox box)
    {
        using var c = new SKCanvas(img);
        using var p = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        c.DrawRect(box.X0, box.Y0, box.Width, box.Height, p);
        return img;
    }

    /// <summary>Rows of word-like rectangles: stands in for printed text without needing fonts.</summary>
    public static void TextRows(SKCanvas c, int x, int y, int width, int rows, int rowH, int rowGap, int seed)
    {
        var rng = new Random(seed);
        using var p = new SKPaint { Color = SKColors.Black, IsAntialias = false };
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

    public static BitMatrix Code128Matrix(string data) =>
        new MultiFormatWriter().encode(data, BarcodeFormat.CODE_128, 0, 0);

    /// <summary>Draw a CODE_128 symbol (its quiet zone included) with integer module width.</summary>
    public static void DrawCode128(SKCanvas c, string data, float x, float y, float module, float height)
    {
        var m = Code128Matrix(data);
        using var p = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        int run = -1;
        for (int i = 0; i <= m.Width; i++)
        {
            bool on = i < m.Width && m[i, 0];
            if (on && run < 0) run = i;
            if (!on && run >= 0)
            {
                c.DrawRect(x + run * module, y, (i - run) * module, height, p);
                run = -1;
            }
        }
    }

    public static float Code128Width(string data, float module) => Code128Matrix(data).Width * module;

    /// <summary>A dense 4x6in label at 200 dpi (800x1200): carrier band, address blocks, a barcode, footer.</summary>
    public static SKBitmap Label4x6(string tracking = "1Z999AA1012", bool border = false)
    {
        var b = Blank(800, 1200);
        using (var c = new SKCanvas(b)) DrawLabel(c, tracking, border);
        return b;
    }

    /// <summary>Draw the 4x6 label (pixel units at 200 dpi) onto any canvas, bitmap or PDF page alike.</summary>
    public static void DrawLabel(SKCanvas c, string tracking = "1Z999AA1012", bool border = false)
    {
        {
            using var black = new SKPaint { Color = SKColors.Black };
            c.DrawRect(24, 24, 752, 100, black);                 // carrier band
            TextRows(c, 30, 144, 700, 5, 20, 14, 1);             // ship-from
            c.DrawRect(24, 330, 752, 4, black);                  // rule
            TextRows(c, 40, 350, 650, 6, 30, 20, 2);             // address block
            float mod = 3f;
            float bw = Code128Width(tracking, mod);
            DrawCode128(c, tracking, (800 - bw) / 2, 660, mod, 260);
            TextRows(c, 200, 940, 400, 2, 24, 16, 3);            // human-readable line
            TextRows(c, 30, 1040, 700, 4, 22, 14, 4);            // footer
            if (border)
            {
                using var stroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
                c.DrawRect(4, 4, 792, 1192, stroke);
            }
        }
    }

    /// <summary>Write a PDF whose pages are drawn in 200-dpi pixel units (canvas pre-scaled to points).</summary>
    public static void MakePdf(string path, int wPx, int hPx, params Action<SKCanvas>[] pages)
    {
        using var stream = File.Create(path);
        using var doc = SKDocument.CreatePdf(stream);
        foreach (var draw in pages)
        {
            using var c = doc.BeginPage(wPx * 72f / Dpi, hPx * 72f / Dpi);
            c.Scale(72f / Dpi);
            draw(c);
            doc.EndPage();
        }
        doc.Close();
    }

    public static void Place(SKBitmap page, SKBitmap sprite, int x, int y)
    {
        using var c = new SKCanvas(page);
        using var im = SKImage.FromBitmap(sprite);
        c.DrawImage(im, x, y, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    public static void Instructions(SKBitmap page, int x, int y, int width, int rows)
    {
        using var c = new SKCanvas(page);
        TextRows(c, x, y, width, rows, 26, 22, 99);
    }
}
