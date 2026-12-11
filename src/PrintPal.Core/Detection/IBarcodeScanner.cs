using PrintPal.Core.Imaging;

namespace PrintPal.Core.Detection;

/// <summary>
/// One decoded barcode. <paramref name="Orientation"/> is zbar's vocabulary: UP, DOWN, LEFT, RIGHT.
/// A "RIGHT" barcode becomes upright under a 90 degree counter-clockwise turn (reads top to bottom).
/// </summary>
public sealed record Barcode(PixelBox Rect, string Orientation, string Type, string Data);

/// <summary>Barcode decoding seam. Detection tests inject fakes here instead of rendering real barcodes.</summary>
public interface IBarcodeScanner
{
    /// <summary>
    /// Decode a greyscale page. Shipping symbologies are tried first; when
    /// <paramref name="fallbackAllFormats"/> is set and nothing is found, every symbology is tried.
    /// </summary>
    IReadOnlyList<Barcode> Scan(GrayImage gray, bool fallbackAllFormats);
}
