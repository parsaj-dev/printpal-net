using PrintPal.Core.Imaging;
using ZXing;
using ZXing.Common;

namespace PrintPal.Core.Detection;

/// <summary>
/// ZXing.Net implementation. Finds several barcodes per page by decoding, erasing what was found
/// and decoding again (ZXing's GenericMultipleBarcodeReader would also work but de-duplicates by
/// text, which would lose identical labels on an N-up sheet).
/// </summary>
public sealed class ZXingBarcodeScanner : IBarcodeScanner
{
    private const int MaxBarcodes = 24;

    public static readonly BarcodeFormat[] ShippingFormats =
    {
        BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93, BarcodeFormat.ITF,
        BarcodeFormat.QR_CODE, BarcodeFormat.RSS_14, BarcodeFormat.RSS_EXPANDED,
        BarcodeFormat.DATA_MATRIX, BarcodeFormat.PDF_417, BarcodeFormat.MAXICODE,
    };

    public IReadOnlyList<Barcode> Scan(GrayImage gray, bool fallbackAllFormats)
    {
        var found = Decode(gray, ShippingFormats);
        if (found.Count > 0 || !fallbackAllFormats) return found;
        return Decode(gray, null);
    }

    private static List<Barcode> Decode(GrayImage gray, BarcodeFormat[]? formats)
    {
        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true };
        if (formats != null) hints[DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat>(formats);

        var work = new GrayImage(gray.Width, gray.Height, (byte[])gray.Data.Clone());
        var output = new List<Barcode>();
        var reader = new MultiFormatReader();
        for (int i = 0; i < MaxBarcodes; i++)
        {
            var lum = new RGBLuminanceSource(work.Data, work.Width, work.Height, RGBLuminanceSource.BitmapFormat.Gray8);
            var bitmap = new BinaryBitmap(new HybridBinarizer(lum));
            Result? r;
            try { r = reader.decode(bitmap, hints); }
            catch (Exception) { r = null; }
            finally { reader.reset(); }
            if (r == null) break;

            var bc = ToBarcode(r, gray);
            output.Add(bc);
            // Erase the found symbol so the next pass finds the next one.
            int pad = Math.Max(4, Math.Min(bc.Rect.Width, bc.Rect.Height) / 20);
            Fill(work, new PixelBox(bc.Rect.X0 - pad, bc.Rect.Y0 - pad, bc.Rect.X1 + pad, bc.Rect.Y1 + pad), 255);
        }
        return output;
    }

    private static void Fill(GrayImage g, PixelBox b, byte v)
    {
        int x0 = Math.Max(0, b.X0), x1 = Math.Min(g.Width, b.X1);
        int y0 = Math.Max(0, b.Y0), y1 = Math.Min(g.Height, b.Y1);
        for (int y = y0; y < y1; y++) Array.Fill(g.Data, v, y * g.Width + x0, Math.Max(0, x1 - x0));
    }

    private static string TypeName(BarcodeFormat f) => f switch
    {
        // zbar's symbol names, because layout fingerprints and routing are keyed on them
        BarcodeFormat.CODE_128 => "CODE128",
        BarcodeFormat.CODE_39 => "CODE39",
        BarcodeFormat.CODE_93 => "CODE93",
        BarcodeFormat.ITF => "I25",
        BarcodeFormat.QR_CODE => "QRCODE",
        BarcodeFormat.RSS_14 => "DATABAR",
        BarcodeFormat.RSS_EXPANDED => "DATABAR_EXP",
        BarcodeFormat.DATA_MATRIX => "DATAMATRIX",
        BarcodeFormat.PDF_417 => "PDF417",
        BarcodeFormat.MAXICODE => "MAXICODE",
        BarcodeFormat.EAN_13 => "EAN13",
        BarcodeFormat.EAN_8 => "EAN8",
        BarcodeFormat.UPC_A => "UPCA",
        BarcodeFormat.UPC_E => "UPCE",
        BarcodeFormat.CODABAR => "CODABAR",
        BarcodeFormat.AZTEC => "AZTEC",
        _ => f.ToString(),
    };

    private static bool Is1D(BarcodeFormat f) => f is BarcodeFormat.CODE_128 or BarcodeFormat.CODE_39
        or BarcodeFormat.CODE_93 or BarcodeFormat.ITF or BarcodeFormat.EAN_13 or BarcodeFormat.EAN_8
        or BarcodeFormat.UPC_A or BarcodeFormat.UPC_E or BarcodeFormat.CODABAR
        or BarcodeFormat.RSS_14 or BarcodeFormat.RSS_EXPANDED;

    private static Barcode ToBarcode(Result r, GrayImage gray)
    {
        var pts = (r.ResultPoints ?? Array.Empty<ResultPoint>()).Where(p => p != null).ToArray();
        string type = TypeName(r.BarcodeFormat);
        string data = r.Text ?? "";
        int W = gray.Width, H = gray.Height;

        if (pts.Length == 0)
            return new Barcode(new PixelBox(0, 0, W, H), "UP", type, data);

        if (Is1D(r.BarcodeFormat) && pts.Length >= 2)
        {
            var (rect, orient) = Estimate1D(gray, pts);
            return new Barcode(rect, orient, type, data);
        }

        // 2D: bounding box of the finder / corner points, grown by ~one module row of slack.
        float minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        float minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        float side = Math.Max(maxX - minX, maxY - minY);
        // QR finder centres sit 3.5 modules inside the corner: pad accordingly (~ side/ (n-7) * 3.5).
        int padPx = r.BarcodeFormat == BarcodeFormat.QR_CODE ? (int)Math.Round(side * 0.12) + 2
                  : r.BarcodeFormat == BarcodeFormat.DATA_MATRIX ? 2 : (int)Math.Round(side * 0.02) + 2;
        var box = new PixelBox(
            Math.Max(0, (int)Math.Floor(minX) - padPx), Math.Max(0, (int)Math.Floor(minY) - padPx),
            Math.Min(W, (int)Math.Ceiling(maxX) + 1 + padPx), Math.Min(H, (int)Math.Ceiling(maxY) + 1 + padPx));
        return new Barcode(box, "UP", type, data);
    }

    /// <summary>
    /// ZXing reports only a scanline for 1D symbols (first and last point). Turn it into a box by
    /// walking away from the line while rows/columns keep showing a similar number of bar
    /// transitions, then extend along the line over any adjacent bars.
    /// </summary>
    private static (PixelBox, string) Estimate1D(GrayImage g, ResultPoint[] pts)
    {
        var p0 = pts[0]; var p1 = pts[^1];
        double dx = p1.X - p0.X, dy = p1.Y - p0.Y;
        bool horizontal = Math.Abs(dx) >= Math.Abs(dy);
        // zbar orientation vocabulary; RIGHT = reads top to bottom (upright after a 90 degree CCW turn)
        string orient = horizontal ? (dx >= 0 ? "UP" : "DOWN") : (dy >= 0 ? "RIGHT" : "LEFT");

        // Work in (along, perp) coordinates so one routine serves both directions.
        int alongLen = horizontal ? g.Width : g.Height;
        int perpLen = horizontal ? g.Height : g.Width;
        Func<int, int, bool> dark = horizontal
            ? (a, p) => g.Data[p * g.Width + a] < 128
            : (a, p) => g.Data[a * g.Width + p] < 128;

        int a0 = (int)Math.Round(Math.Min(horizontal ? p0.X : p0.Y, horizontal ? p1.X : p1.Y));
        int a1 = (int)Math.Round(Math.Max(horizontal ? p0.X : p0.Y, horizontal ? p1.X : p1.Y));
        int line = (int)Math.Round((horizontal ? p0.Y + p1.Y : p0.X + p1.X) / 2.0);
        a0 = Math.Clamp(a0, 0, alongLen - 1); a1 = Math.Clamp(a1, a0, alongLen - 1);
        line = Math.Clamp(line, 0, perpLen - 1);

        int span = Math.Max(1, a1 - a0);
        // The reported points are inside the symbol (start/stop pattern centres): widen a little first.
        int widen = Math.Max(2, span / 30);
        int ea0 = Math.Max(0, a0 - widen), ea1 = Math.Min(alongLen - 1, a1 + widen);

        int Transitions(int p)
        {
            int n = 0; bool prev = dark(ea0, p);
            for (int a = ea0 + 1; a <= ea1; a++) { bool d = dark(a, p); if (d != prev) n++; prev = d; }
            return n;
        }

        int refT = Math.Max(2, Transitions(line));
        int need = Math.Max(2, (int)(refT * 0.6));
        int lo = line, hi = line, misses;
        misses = 0;
        for (int p = line - 1; p >= 0; p--)
        {
            if (Transitions(p) >= need) { lo = p; misses = 0; }
            else if (++misses > 2) break;
        }
        misses = 0;
        for (int p = line + 1; p < perpLen; p++)
        {
            if (Transitions(p) >= need) { hi = p; misses = 0; }
            else if (++misses > 2) break;
        }
        // Guarantee a sensible height even for a single-pixel-thin hit.
        if (hi - lo < 8) { lo = Math.Max(0, line - 20); hi = Math.Min(perpLen - 1, line + 20); }

        // Extend along the line while the band still contains bars (small gaps allowed).
        int gap = Math.Max(3, span / 40);
        bool BandDark(int a)
        {
            for (int p = lo; p <= hi; p++) if (dark(a, p)) return true;
            return false;
        }
        int s = ea0, e = ea1, blank = 0;
        for (int a = ea0 - 1; a >= 0; a--)
        {
            if (BandDark(a)) { s = a; blank = 0; } else if (++blank > gap) break;
        }
        blank = 0;
        for (int a = ea1 + 1; a < alongLen; a++)
        {
            if (BandDark(a)) { e = a; blank = 0; } else if (++blank > gap) break;
        }

        PixelBox box = horizontal
            ? new PixelBox(s, lo, e + 1, hi + 1)
            : new PixelBox(lo, s, hi + 1, e + 1);
        return (box, orient);
    }
}
