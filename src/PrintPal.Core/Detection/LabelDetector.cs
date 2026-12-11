using PrintPal.Core.Imaging;
using SkiaSharp;

namespace PrintPal.Core.Detection;

/// <summary>
/// Shipping-label detection and cropping: a faithful port of printpal/detect.py. Two regimes chosen
/// by physical page size: label media (the page is the label) and document media (find the dense
/// barcode-bearing block by closing the ink into regions).
/// </summary>
public sealed class LabelDetector
{
    /// <summary>Below this short-side length (inches) the whole page is treated as the label.</summary>
    public const double LabelMediaMaxShortIn = 6.5;

    private const double OneLabelMaxShortIn = 4.6;
    private const double OneLabelMaxLongIn = 6.9;
    private const double NupCellMinShortIn = 2.5;

    private readonly IBarcodeScanner _scanner;

    public LabelDetector(IBarcodeScanner? scanner = null) => _scanner = scanner ?? new ZXingBarcodeScanner();

    // -- low level helpers ------------------------------------------------------

    public static bool IsLabelMedia(int width, int height, int dpi) =>
        (double)Math.Min(width, height) / dpi <= LabelMediaMaxShortIn;

    /// <summary>Page barcode scan. On document media only shipping symbologies count.</summary>
    private IReadOnlyList<Barcode> Scan(GrayImage gray, int dpi) =>
        _scanner.Scan(gray, fallbackAllFormats: IsLabelMedia(gray.Width, gray.Height, dpi));

    public static List<string> BarcodePayloads(IEnumerable<Barcode> barcodes)
    {
        var o = new List<string>();
        foreach (var b in barcodes)
        {
            if (b.Data == null) continue;
            var d = b.Data.Trim();
            if (d.Length > 0 && !o.Contains(d)) o.Add(d);
        }
        return o;
    }

    public static (double X, double Y) BarcodeCenter(Barcode b) =>
        (b.Rect.X0 + b.Rect.Width / 2.0, b.Rect.Y0 + b.Rect.Height / 2.0);

    /// <summary>Most common orientation, weighted by barcode area.</summary>
    public static string DominantOrientation(IReadOnlyList<Barcode> barcodes)
    {
        if (barcodes.Count == 0) return "UP";
        var weight = new Dictionary<string, double>();
        string? best = null;
        foreach (var b in barcodes)
        {
            string o = string.IsNullOrEmpty(b.Orientation) ? "UP" : b.Orientation;
            double area = Math.Max(1, b.Rect.Width * b.Rect.Height);
            weight[o] = weight.GetValueOrDefault(o) + area;
        }
        foreach (var kv in weight) // first max wins, like Python's max over insertion order
            if (best == null || kv.Value > weight[best]) best = kv.Key;
        return best!;
    }

    /// <summary>PIL transpose that brings a crop upright: RIGHT -> 90 CCW, DOWN -> 180, LEFT -> 270 CCW.</summary>
    public static int RotationFor(string orientation) => orientation switch
    {
        "DOWN" => 180,
        "LEFT" => 270,
        "RIGHT" => 90,
        _ => 0,
    };

    public static SKBitmap RotateUpright(SKBitmap img, string orientation)
    {
        int deg = RotationFor(orientation);
        return deg == 0 ? img : BitmapOps.RotateCcw(img, deg);
    }

    /// <summary>Close the ink into solid regions; boxes largest area first.</summary>
    public static List<Component> Components(Mask ink, int dpi)
    {
        int close = Math.Max(6, (int)Math.Round(dpi * 0.35));
        var closed = Morphology.Close(ink, close);
        var comps = Morphology.ConnectedComponents(closed);
        return comps.OrderByDescending(c => c.Area).ToList(); // LINQ OrderBy is stable, like list.sort
    }

    /// <summary>Grow a box to swallow components that sit in the same column with a small vertical gap.</summary>
    public static PixelBox GrowAligned(PixelBox box, IReadOnlyList<Component> comps, int dpi)
    {
        int gapMax = (int)Math.Round(dpi * 0.7);
        bool changed = true;
        while (changed)
        {
            changed = false;
            var (bx0, by0, bx1, by1) = (box.X0, box.Y0, box.X1, box.Y1);
            foreach (var c in comps)
            {
                if (c.X0 >= bx0 && c.Y0 >= by0 && c.X1 <= bx1 && c.Y1 <= by1) continue;
                int overlapX = Math.Min(bx1, c.X1) - Math.Max(bx0, c.X0);
                if (overlapX <= 0) continue;
                if (overlapX < 0.35 * Math.Min(bx1 - bx0, c.X1 - c.X0)) continue;
                if (overlapX < 0.5 * (c.X1 - c.X0)) continue;
                int gap = c.Y0 >= by1 ? c.Y0 - by1 : c.Y1 <= by0 ? by0 - c.Y1 : 0;
                if (gap > gapMax) continue;
                var grown = PixelBox.Union(box, c.Box);
                if (grown != box)
                {
                    box = grown;
                    (bx0, by0, bx1, by1) = (box.X0, box.Y0, box.X1, box.Y1);
                    changed = true;
                }
            }
        }
        return box;
    }

    /// <summary>Find the label's bounding box on a document-sized page.</summary>
    public static (PixelBox Box, string Method) LabelBlock(Mask ink, IReadOnlyList<PixelBox> barcodeRects, int dpi,
                                                          List<Component>? comps = null)
    {
        comps ??= Components(ink, dpi);
        if (comps.Count == 0) return (new PixelBox(0, 0, ink.Width, ink.Height), "whole-page");
        if (barcodeRects.Count == 0) return (comps[0].Box, "largest-block");

        long BcOverlap(Component c) => barcodeRects.Sum(r => PixelBox.Overlap(c.Box, r));
        Component best = comps[0];
        long bestV = BcOverlap(best);
        foreach (var c in comps.Skip(1)) { var v = BcOverlap(c); if (v > bestV) { best = c; bestV = v; } }

        var box = GrowAligned(best.Box, comps, dpi);

        foreach (var r in barcodeRects)
        {
            long rArea = (long)(r.X1 - r.X0) * (r.Y1 - r.Y0);
            if (PixelBox.Overlap(box, r) < 0.5 * rArea)
            {
                bool done = false;
                foreach (var c in comps)
                {
                    if (PixelBox.Overlap(c.Box, r) > 0)
                    {
                        box = PixelBox.Union(box, GrowAligned(c.Box, comps, dpi));
                        done = true;
                        break;
                    }
                }
                if (!done) box = PixelBox.Union(box, r);
            }
        }
        return (box, "barcode-block");
    }

    private static double Iou(PixelBox a, PixelBox b)
    {
        long inter = PixelBox.Overlap(a, b);
        if (inter == 0) return 0.0;
        return inter / (double)(a.Area + b.Area - inter);
    }

    /// <summary>Alternative crops to offer: the automatic choice, sizeable blocks, all content, the whole page.</summary>
    public static List<PixelBox> Candidates(PixelBox chosen, Mask ink, IReadOnlyList<Component>? comps, int dpi, int limit = 12)
    {
        var all = new List<PixelBox> { chosen };
        double minW = 0.8 * dpi, minH = 0.5 * dpi;
        if (comps != null)
            foreach (var c in comps)
                if (c.X1 - c.X0 >= minW && c.Y1 - c.Y0 >= minH) all.Add(c.Box);
        var bbox = ink.ContentBBox();
        if (bbox != null) all.Add(bbox.Value);
        all.Add(new PixelBox(0, 0, ink.Width, ink.Height));
        var uniq = new List<PixelBox>();
        foreach (var c in all)
            if (uniq.All(u => Iou(c, u) < 0.9)) uniq.Add(c);
        return uniq.Take(limit).ToList();
    }

    /// <summary>Upright orientation for a user-chosen box: dominant orientation of the barcodes inside it, else default.</summary>
    public static string OrientationFor(PixelBox box, IEnumerable<(PixelBox Box, string Orientation)> barcodeBoxes, string def = "UP")
    {
        var weight = new Dictionary<string, double>();
        foreach (var (b, o) in barcodeBoxes)
        {
            double cx = (b.X0 + b.X1) / 2.0, cy = (b.Y0 + b.Y1) / 2.0;
            if (box.X0 <= cx && cx < box.X1 && box.Y0 <= cy && cy < box.Y1)
                weight[o] = weight.GetValueOrDefault(o) + Math.Max(1, (b.X1 - b.X0) * (b.Y1 - b.Y0));
        }
        if (weight.Count == 0) return def;
        string? best = null;
        foreach (var kv in weight) if (best == null || kv.Value > weight[best]) best = kv.Key;
        return best!;
    }

    /// <summary>Scale a detection-DPI box to another DPI, optionally clamped.</summary>
    public static PixelBox ScaleBox(PixelBox box, int fromDpi, int toDpi, int? clipW = null, int? clipH = null)
    {
        double s = (double)toDpi / fromDpi;
        int R(double v) => (int)Math.Round(v * s);
        int x0 = Math.Max(0, R(box.X0)), y0 = Math.Max(0, R(box.Y0));
        int x1 = R(box.X1), y1 = R(box.Y1);
        if (clipW != null) x1 = Math.Min(clipW.Value, x1);
        if (clipH != null) y1 = Math.Min(clipH.Value, y1);
        return new PixelBox(x0, y0, x1, y1);
    }

    // -- FindLabel ----------------------------------------------------------------

    public LabelResult FindLabel(SKBitmap img, int dpi = 200, double marginInches = 0.08)
        => FindLabelCore(img, dpi, marginInches, null, null);

    private LabelResult FindLabelCore(SKBitmap img, int dpi, double marginInches, GrayImage? grayIn,
                                      IReadOnlyList<Barcode>? barcodesIn)
    {
        var gray = grayIn ?? GrayImage.FromBitmap(img);
        var ink = gray.InkMask();
        int W = ink.Width, H = ink.Height;
        long pageArea = (long)W * H;

        var content = ink.ContentBBox();
        if (content == null)
        {
            return new LabelResult
            {
                Image = img, Confidence = 0.0, Method = "no-content", BarcodesIn = 0, BarcodesOut = 0,
                Box = new PixelBox(0, 0, W, H), DetectDpi = dpi, Kind = Kinds.Blank,
                Warnings = { "This page looks blank -- no content to print." },
            };
        }

        bool isLabelMedia = IsLabelMedia(W, H, dpi);
        IReadOnlyList<Barcode> barcodes = barcodesIn ?? Scan(gray, dpi);
        bool fromUpscale = false;
        if (barcodes.Count == 0 && !isLabelMedia)
        {
            // Dense codes on a big sheet sometimes need more resolution: one retry at 1.5x.
            var big = gray.Resize(1.5);
            var retry = _scanner.Scan(big, false);
            if (retry.Count > 0)
            {
                barcodes = retry.Select(d =>
                {
                    int l = (int)(d.Rect.X0 / 1.5), t = (int)(d.Rect.Y0 / 1.5);
                    int w = (int)(d.Rect.Width / 1.5), h = (int)(d.Rect.Height / 1.5);
                    return d with { Rect = new PixelBox(l, t, l + w, t + h) };
                }).ToList();
                fromUpscale = true;
            }
        }

        var warnings = new List<string>();
        var brects = barcodes.Select(b => b.Rect).ToList();

        List<Component>? comps = null;
        PixelBox box;
        string method, kind;
        double confidence;
        bool isFullPage;
        if (isLabelMedia)
        {
            kind = Kinds.Label;
            isFullPage = true;
            if (barcodes.Count > 0)
            {
                box = content.Value;
                method = "label-media";
                confidence = 0.92;
            }
            else
            {
                box = new PixelBox(0, 0, W, H);
                method = "label-media-no-barcode";
                confidence = 0.4;
                warnings.Add("No barcode found on this label -- printing the whole page.");
            }
        }
        else
        {
            isFullPage = false;
            kind = barcodes.Count > 0 ? Kinds.Label : Kinds.Document;
            comps = Components(ink, dpi);
            (box, method) = LabelBlock(ink, brects, dpi, comps);
            if (barcodes.Count > 0) confidence = 0.9;
            else
            {
                confidence = 0.3;
                warnings.Add("No barcode found. Cropped to the largest block of content -- please check the preview.");
            }
            if (box.Area >= pageArea * 0.9 && barcodes.Count > 0)
            {
                confidence = Math.Min(confidence, 0.55);
                warnings.Add("The label fills most of the page -- the crop may include extra text. Check the preview.");
            }
        }

        string orientation = DominantOrientation(barcodes);
        var candidates = Candidates(box, ink, comps, dpi);

        int margin = (int)Math.Round(dpi * Math.Max(0.0, marginInches));
        int x0 = Math.Max(0, box.X0 - margin), y0 = Math.Max(0, box.Y0 - margin);
        int x1 = Math.Min(W, box.X1 + margin), y1 = Math.Min(H, box.Y1 + margin);
        box = new PixelBox(x0, y0, x1, y1);

        var crop = BitmapOps.Crop(img, box);
        var upright = RotateUpright(crop, orientation);

        int barcodesOut;
        if (barcodes.Count == 0) barcodesOut = 0;
        else if (isLabelMedia) barcodesOut = barcodes.Count;
        else if (fromUpscale) barcodesOut = _scanner.Scan(gray.Crop(box), true).Count;
        else barcodesOut = brects.Count(r => r.X0 >= x0 && r.Y0 >= y0 && r.X1 <= x1 && r.Y1 <= y1);

        if (barcodes.Count > 0)
        {
            if (barcodesOut == 0)
            {
                confidence = Math.Max(0.1, confidence - 0.45);
                warnings.Add("Barcodes did not re-scan in the crop -- verify before printing.");
            }
            else if (barcodesOut < barcodes.Count)
                confidence = Math.Max(0.35, confidence - 0.15);
        }

        return new LabelResult
        {
            Image = upright,
            Confidence = Math.Round(confidence, 2),
            Method = method,
            BarcodesIn = barcodes.Count,
            BarcodesOut = barcodesOut,
            Box = box,
            Orientation = orientation,
            DetectDpi = dpi,
            IsFullPage = isFullPage,
            Kind = kind,
            BarcodeData = BarcodePayloads(barcodes),
            Warnings = warnings,
            Candidates = candidates,
            BarcodeBoxes = barcodes.Select(b => (b.Rect, string.IsNullOrEmpty(b.Orientation) ? "UP" : b.Orientation)).ToList(),
            BarcodeTypes = barcodes.Select(b => b.Type ?? "").ToList(),
        };
    }

    // -- N-up ---------------------------------------------------------------------

    public static List<List<double>> Cluster1D(IEnumerable<double> values, double gap)
    {
        var sv = values.OrderBy(v => v).ToList();
        var clusters = new List<List<double>> { new() { sv[0] } };
        foreach (var v in sv.Skip(1))
        {
            if (v - clusters[^1][^1] > gap) clusters.Add(new List<double> { v });
            else clusters[^1].Add(v);
        }
        return clusters;
    }

    /// <summary>Midpoint of the widest all-zero run in profile[lo:hi], or null if shorter than minRun.</summary>
    public static int? WidestZeroMid(IReadOnlyList<int> profile, int lo, int hi, int minRun)
    {
        lo = Math.Max(0, lo);
        hi = Math.Min(profile.Count, hi);
        int? bestMid = null; int bestLen = 0; int? runStart = null;
        for (int i = lo; i < hi; i++)
        {
            if (profile[i] == 0) { runStart ??= i; }
            else
            {
                if (runStart != null && i - runStart.Value > bestLen)
                { bestLen = i - runStart.Value; bestMid = (runStart.Value + i) / 2; }
                runStart = null;
            }
        }
        if (runStart != null && hi - runStart.Value > bestLen)
        { bestLen = hi - runStart.Value; bestMid = (runStart.Value + hi) / 2; }
        return bestLen >= minRun ? bestMid : null;
    }

    public static List<int> AxisBounds(IReadOnlyList<double> centers, IReadOnlyList<int> profile, int dpi, int pageLen,
                                       double clusterGapIn = 1.6, double minGutterIn = 0.1)
    {
        if (centers.Count < 2) return new List<int> { 0, pageLen };
        var clusters = Cluster1D(centers, clusterGapIn * dpi);
        if (clusters.Count < 2) return new List<int> { 0, pageLen };
        int minGutter = Math.Max(3, (int)Math.Round(minGutterIn * dpi));
        var bounds = new List<int> { 0 };
        for (int k = 0; k < clusters.Count - 1; k++)
        {
            int lo = (int)clusters[k].Max(), hi = (int)clusters[k + 1].Min();
            var mid = WidestZeroMid(profile, lo, hi, minGutter);
            if (mid != null) bounds.Add(mid.Value);
        }
        bounds.Add(pageLen);
        return bounds.Distinct().OrderBy(v => v).ToList();
    }

    /// <summary>Detect every label on a page, splitting N-up sheets into one result per label.</summary>
    public List<LabelResult> FindLabels(SKBitmap img, int dpi = 200, double marginInches = 0.08, bool splitNup = true)
    {
        var gray = GrayImage.FromBitmap(img);
        var ink = gray.InkMask();
        int W = ink.Width, H = ink.Height;
        if (ink.ContentBBox() == null)
            return new List<LabelResult> { FindLabelCore(img, dpi, marginInches, gray, Array.Empty<Barcode>()) };

        var barcodes = Scan(gray, dpi);
        List<LabelResult> Single() => new() { FindLabelCore(img, dpi, marginInches, gray, barcodes) };

        if (!splitNup || barcodes.Count < 2) return Single();

        var centers = barcodes.Select(BarcodeCenter).ToList();
        var xb = AxisBounds(centers.Select(c => c.X).ToList(), ink.ColumnSums(), dpi, W);
        var yb = AxisBounds(centers.Select(c => c.Y).ToList(), ink.RowSums(), dpi, H);
        if (xb.Count <= 2 && yb.Count <= 2) return Single();

        var results = new List<LabelResult>();
        for (int j = 0; j < yb.Count - 1; j++)
        {
            for (int i = 0; i < xb.Count - 1; i++)
            {
                int cx0 = xb[i], cy0 = yb[j], cx1 = xb[i + 1], cy1 = yb[j + 1];
                var inside = new List<Barcode>();
                for (int k = 0; k < barcodes.Count; k++)
                {
                    var (cx, cy) = centers[k];
                    if (cx0 <= cx && cx < cx1 && cy0 <= cy && cy < cy1)
                        inside.Add(barcodes[k] with { Rect = barcodes[k].Rect.Offset(-cx0, -cy0) });
                }
                if (inside.Count == 0) continue;
                var cellBox = new PixelBox(cx0, cy0, cx1, cy1);
                using var cell = BitmapOps.Crop(img, cellBox);
                var r = FindLabelCore(cell, dpi, marginInches, gray.Crop(cellBox), inside);
                if (r.Kind == Kinds.Blank) continue;
                r.Box = r.Box.Offset(cx0, cy0);
                r.Candidates = r.Candidates.Select(c => c.Offset(cx0, cy0)).ToList();
                r.BarcodeBoxes = r.BarcodeBoxes.Select(b => (b.Box.Offset(cx0, cy0), b.Orientation)).ToList();
                results.Add(r);
            }
        }

        return IsRealNup(results, dpi, marginInches) ? results : Single();
    }

    /// <summary>Is a proposed N-up split real, or one label cut into sections?</summary>
    public static bool IsRealNup(IReadOnlyList<LabelResult> results, int dpi, double marginInches)
    {
        var labels = results.Where(r => r.IsLabel).ToList();
        if (labels.Count < 2) return false;
        int pad = 2 * (int)Math.Round(dpi * Math.Max(0.0, marginInches));
        foreach (var r in labels)
        {
            int w = r.Box.Width - pad, h = r.Box.Height - pad;
            if ((double)Math.Min(w, h) / dpi < NupCellMinShortIn) return false;
        }
        int ux0 = labels.Min(r => r.Box.X0), uy0 = labels.Min(r => r.Box.Y0);
        int ux1 = labels.Max(r => r.Box.X1), uy1 = labels.Max(r => r.Box.Y1);
        double a = (ux1 - ux0 - pad) / (double)dpi, b = (uy1 - uy0 - pad) / (double)dpi;
        double sh = Math.Min(a, b), lg = Math.Max(a, b);
        return !(sh <= OneLabelMaxShortIn && lg <= OneLabelMaxLongIn);
    }
}
