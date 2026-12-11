using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using PrintPal.Core.Layout;
using PrintPal.Presentation.Services;
using SkiaSharp;

namespace PrintPal.App.Services;

/// <summary>Prints through the Windows spooler with System.Drawing.Printing.</summary>
public sealed class WindowsPrinterService : IPrinterService
{
    public IReadOnlyList<string> ListPrinters() =>
        PrinterSettings.InstalledPrinters.Cast<string>().ToList();

    public string? DefaultPrinter()
    {
        var s = new PrinterSettings();
        return s.IsValid && s.IsDefaultPrinter ? s.PrinterName : null;
    }

    public (double Width, double Height)? PageSizeInches(string printer)
    {
        var s = new PrinterSettings { PrinterName = printer };
        if (!s.IsValid) return null;
        var size = s.DefaultPageSettings.PaperSize; // hundredths of an inch
        return size.Width > 0 && size.Height > 0 ? (size.Width / 100.0, size.Height / 100.0) : null;
    }

    public void Print(SKBitmap image, string printer, int copies, PrintLayout? layout)
    {
        var settings = new PrinterSettings { PrinterName = printer };
        if (!settings.IsValid) throw new InvalidOperationException($"Printer \"{printer}\" is not available.");

        // Pre-render nothing: PrintPage places the bitmap using the page geometry the driver reports.
        using var png = SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Png, 100);
        using var source = new MemoryStream(png.ToArray());
        using var gdiImage = new Bitmap(source);

        var remaining = Math.Max(1, copies);
        using var doc = new PrintDocument { PrinterSettings = settings, DocumentName = "PrintPal label" };
        doc.PrintController = new StandardPrintController(); // no "printing page n" dialog
        doc.OriginAtMargins = false;
        doc.PrintPage += (_, e) =>
        {
            DrawPage(e, image, gdiImage, layout);
            // Send each copy as its own page: drivers differ in how they honour PrinterSettings.Copies.
            e.HasMorePages = --remaining > 0;
        };
        doc.Print();
    }

    private static void DrawPage(PrintPageEventArgs e, SKBitmap image, Bitmap gdiImage, PrintLayout? layout)
    {
        var g = e.Graphics!;
        g.PageUnit = GraphicsUnit.Pixel;
        double dpiX = g.DpiX, dpiY = g.DpiY;

        // Everything below is in device pixels. PageBounds is the physical sheet (1/100 in);
        // the graphics origin sits at the printable area's corner, i.e. the hard margins in.
        var page = e.PageBounds;
        int pageW = (int)Math.Round(page.Width / 100.0 * dpiX);
        int pageH = (int)Math.Round(page.Height / 100.0 * dpiY);
        double hardX = e.PageSettings.HardMarginX / 100.0 * dpiX;
        double hardY = e.PageSettings.HardMarginY / 100.0 * dpiY;

        var p = PagePlacer.Compute(image.Width, image.Height, null, pageW, pageH, true, layout, (dpiX, dpiY));

        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.HighQuality;

        // Source rectangle (in the possibly-rotated image) -> device rectangle on the physical page.
        using var drawn = p.Rotated ? Rotated(gdiImage) : null;
        var src = new RectangleF(p.Source.Left, p.Source.Top, p.Source.Width, p.Source.Height);
        var dest = new RectangleF((float)(p.X - hardX), (float)(p.Y - hardY), p.W, p.H);
        g.DrawImage(drawn ?? gdiImage, dest, src, GraphicsUnit.Pixel);
    }

    /// <summary>Counter-clockwise quarter turn, matching PagePlacer's rotation of a landscape label onto a portrait page.</summary>
    private static Bitmap Rotated(Bitmap src)
    {
        var copy = (Bitmap)src.Clone();
        copy.RotateFlip(RotateFlipType.Rotate270FlipNone);
        return copy;
    }
}
