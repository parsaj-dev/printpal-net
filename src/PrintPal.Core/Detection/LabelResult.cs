using PrintPal.Core.Imaging;
using SkiaSharp;

namespace PrintPal.Core.Detection;

public static class Kinds
{
    public const string Label = "label";        // a shipping label (barcode-backed, or on label media)
    public const string Document = "document";  // document-media page without a shipping barcode
    public const string Blank = "blank";        // nothing to print
}

public sealed class LabelResult
{
    /// <summary>Cropped, upright label at detect DPI (preview).</summary>
    public SKBitmap Image { get; set; } = null!;
    public double Confidence { get; set; }
    public string Method { get; set; } = "";
    public int BarcodesIn { get; set; }
    public int BarcodesOut { get; set; }
    /// <summary>Crop box in source pixels, pre-rotation, margin included.</summary>
    public PixelBox Box { get; set; }
    public string Orientation { get; set; } = "UP";
    public int DetectDpi { get; set; } = 200;
    public bool IsFullPage { get; set; }
    public string Kind { get; set; } = Kinds.Label;
    public List<string> BarcodeData { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    /// <summary>Other plausible crops, best first (source px, no margin).</summary>
    public List<PixelBox> Candidates { get; set; } = new();
    public List<(PixelBox Box, string Orientation)> BarcodeBoxes { get; set; } = new();
    public List<string> BarcodeTypes { get; set; } = new();

    public bool IsLabel => Kind == Kinds.Label;
}
