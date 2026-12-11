using PrintPal.Core.Detection;
using PrintPal.Core.Imaging;
using SkiaSharp;

namespace PrintPal.Core.Pipeline;

/// <summary>The few settings the pipeline needs (the app's Config maps onto this).</summary>
public sealed record PipelineOptions
{
    public int DetectDpi { get; init; } = 200;
    public int PrintDpi { get; init; } = 300;
    public double CropMarginInches { get; init; } = 0.08;
    public bool SplitNup { get; init; } = true;
}

/// <summary>One detected label on one page. Keeps the cheap preview; renders print resolution on demand.</summary>
public sealed class ProcessedLabel
{
    private readonly object _lock = new();
    private SKBitmap? _printCache, _pageCache;
    private (PixelBox Box, string Orientation, SKBitmap Image, string Method, double Confidence, bool Full, List<string> Warnings)? _auto;

    public ProcessedLabel(string sourcePath, int pageIndex, int pageCount, LabelResult result,
                          int regionIndex = 0, int regionCount = 1)
    {
        SourcePath = sourcePath; PageIndex = pageIndex; PageCount = pageCount; Result = result;
        RegionIndex = regionIndex; RegionCount = regionCount;
    }

    public string SourcePath { get; }
    public int PageIndex { get; }
    public int PageCount { get; }
    public LabelResult Result { get; }
    public int RegionIndex { get; }
    public int RegionCount { get; }
    /// <summary>Extra clockwise degrees (0/90/180/270).</summary>
    public int ManualRotation { get; private set; }

    public double Confidence => Result.Confidence;
    public List<string> Warnings => Result.Warnings;
    public bool IsPrintable => Result.Kind != Kinds.Blank;
    public string Kind => Result.Kind;
    public bool IsLabel => Result.IsLabel;
    public PixelBox AutoBox => _auto?.Box ?? Result.Box;

    /// <summary>Upright cropped label at detect DPI with any manual turn applied. Cheap.</summary>
    public SKBitmap PreviewImage => ApplyManual(Result.Image, ManualRotation);

    internal static SKBitmap ApplyManual(SKBitmap img, int degreesCw)
    {
        degreesCw = ((degreesCw % 360) + 360) % 360;
        return degreesCw == 0 ? img : BitmapOps.RotateCw(img, degreesCw);
    }

    public void RotateCw() => SetRotation(ManualRotation + 90);
    public void RotateCcw() => SetRotation(ManualRotation - 90);
    public void ResetRotation() => SetRotation(0);

    private void SetRotation(int degrees)
    {
        lock (_lock)
        {
            ManualRotation = ((degrees % 360) + 360) % 360;
            _printCache = null; _pageCache = null;
        }
    }

    public void ResetRenderCache()
    {
        lock (_lock) { _printCache = null; _pageCache = null; }
    }

    /// <summary>The whole source page at the detection DPI (the coordinate space of Result.Box).</summary>
    public SKBitmap PageImage() => Rasterizer.IsDocument(SourcePath)
        ? Rasterizer.RasterizePdf(SourcePath, Result.DetectDpi, PageIndex)
        : Rasterizer.LoadImage(SourcePath);

    /// <summary>Resolution of RenderPrintImage: documents render at print DPI, image files keep their own.</summary>
    public int PrintDpi(PipelineOptions options) =>
        Rasterizer.IsDocument(SourcePath) ? options.PrintDpi : Result.DetectDpi;

    /// <summary>High-resolution upright label for the spooler, cached. <paramref name="fullPage"/> renders the whole page.</summary>
    public SKBitmap RenderPrintImage(PipelineOptions options, bool fullPage = false)
    {
        lock (_lock)
        {
            if (fullPage)
                return _pageCache ??= ApplyManual(RenderPage(options), ManualRotation);
            return _printCache ??= ApplyManual(RenderCrop(options), ManualRotation);
        }
    }

    private SKBitmap RenderCrop(PipelineOptions options)
    {
        if (Rasterizer.IsDocument(SourcePath))
        {
            var region = Rasterizer.RasterizePdfRegion(SourcePath, Result.Box, Result.DetectDpi, options.PrintDpi, PageIndex);
            return LabelDetector.RotateUpright(region, Result.Orientation);
        }
        return Result.Image; // image files were detected at native resolution
    }

    private SKBitmap RenderPage(PipelineOptions options) => Rasterizer.IsDocument(SourcePath)
        ? Rasterizer.RasterizePdf(SourcePath, options.PrintDpi, PageIndex)
        : Rasterizer.LoadImage(SourcePath);

    /// <summary>Use <paramref name="box"/> (page px at detect DPI) as the crop instead of the detected one.</summary>
    public void ApplyBox(PixelBox box, SKBitmap page, int marginPx = 0, string method = "manual",
                         double confidence = 1.0, IEnumerable<string>? warnings = null)
    {
        int W = page.Width, H = page.Height;
        int x0 = Math.Max(0, box.X0 - marginPx), y0 = Math.Max(0, box.Y0 - marginPx);
        int x1 = Math.Min(W, box.X1 + marginPx), y1 = Math.Min(H, box.Y1 + marginPx);
        if (x1 - x0 < 4 || y1 - y0 < 4) throw new ArgumentException("That area is too small to print.");
        box = new PixelBox(x0, y0, x1, y1);
        var r = Result;
        bool full = box == new PixelBox(0, 0, W, H);
        string orientation = full ? "UP" : LabelDetector.OrientationFor(box, r.BarcodeBoxes, "UP");
        lock (_lock)
        {
            _auto ??= (r.Box, r.Orientation, r.Image, r.Method, r.Confidence, r.IsFullPage, new List<string>(r.Warnings));
            r.Box = box;
            r.Orientation = orientation;
            r.Image = LabelDetector.RotateUpright(BitmapOps.Crop(page, box), orientation);
            r.Method = method;
            r.Confidence = confidence;
            r.IsFullPage = full;
            r.Warnings = warnings?.ToList() ?? new List<string>();
            ManualRotation = 0;
            _printCache = null; _pageCache = null;
        }
    }

    /// <summary>Go back to the automatic crop exactly as detection produced it.</summary>
    public void RestoreAuto()
    {
        lock (_lock)
        {
            if (_auto is not { } a) return;
            var r = Result;
            (r.Box, r.Orientation, r.Image, r.Method, r.Confidence, r.IsFullPage) = (a.Box, a.Orientation, a.Image, a.Method, a.Confidence, a.Full);
            r.Warnings = new List<string>(a.Warnings);
            _auto = null;
            ManualRotation = 0;
            _printCache = null; _pageCache = null;
        }
    }
}

public sealed class LabelPipeline
{
    /// <summary>Guard against someone copying a giant multi-hundred-page PDF by mistake.</summary>
    public const int MaxPages = 50;

    private readonly LabelDetector _detector;

    public LabelPipeline(IBarcodeScanner? scanner = null) => _detector = new LabelDetector(scanner);

    /// <summary>Detect every printable label in a file (blank pages only if every page is blank).</summary>
    public List<ProcessedLabel> ProcessFile(string path, PipelineOptions? options = null,
                                            Action<string, int, int>? progress = null)
    {
        options ??= new PipelineOptions();
        int total = 1;
        var labels = new List<ProcessedLabel>();
        bool isDoc = Rasterizer.IsDocument(path);
        int imageDpi = isDoc ? options.DetectDpi : Rasterizer.ImageDpi(path);

        foreach (var (i, tot, img) in Rasterizer.IterPages(path, options.DetectDpi, MaxPages))
        {
            total = tot;
            int capped = Math.Min(total, MaxPages);
            progress?.Invoke($"Finding label{(capped == 1 ? "" : $" on page {i + 1}")}…", i, capped);
            var found = _detector.FindLabels(img, imageDpi, options.CropMarginInches, options.SplitNup);
            for (int k = 0; k < found.Count; k++)
                labels.Add(new ProcessedLabel(path, i, capped, found[k], k, found.Count));
        }

        if (total > MaxPages)
            foreach (var lab in labels)
                lab.Result.Warnings.Add($"This file has {total} pages; only the first {MaxPages} were scanned.");

        var printable = labels.Where(l => l.IsPrintable).ToList();
        return printable.Count > 0 ? printable : labels;
    }
}
