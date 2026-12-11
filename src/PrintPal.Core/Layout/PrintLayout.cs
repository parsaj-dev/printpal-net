using System.Globalization;
using PrintPal.Core.Configuration;

namespace PrintPal.Core.Layout;

public static class LayoutModes
{
    public const string Fit = "fit";
    public const string Percent = "percent";
    public const string Size = "size";
    public static readonly IReadOnlyList<string> All = new[] { Fit, Percent, Size };
}

/// <summary>
/// How a label is sized and placed on the printer's page. Width/height are as the label
/// lands on the paper (after any auto-rotation). With KeepAspect the label fits inside the
/// box, otherwise it is stretched to exactly that size. Offsets nudge it from its anchor
/// (positive = right / down).
/// </summary>
public sealed record PrintLayout(
    string Mode = LayoutModes.Fit,
    double Percent = 100.0,
    double WidthIn = 4.0,
    double HeightIn = 6.0,
    bool KeepAspect = true,
    string Anchor = "center",
    double OffsetXIn = 0.0,
    double OffsetYIn = 0.0)
{
    /// <summary>Where the label sits when it doesn't fill the page: (horizontal, vertical) fractions of free space.</summary>
    public static readonly IReadOnlyDictionary<string, (double X, double Y)> Anchors =
        new Dictionary<string, (double, double)>
        {
            ["top-left"] = (0.0, 0.0), ["top"] = (0.5, 0.0), ["top-right"] = (1.0, 0.0),
            ["left"] = (0.0, 0.5), ["center"] = (0.5, 0.5), ["right"] = (1.0, 0.5),
            ["bottom-left"] = (0.0, 1.0), ["bottom"] = (0.5, 1.0), ["bottom-right"] = (1.0, 1.0),
        };

    public static PrintLayout FromConfig(AppConfig c) => new(
        c.ScaleMode, c.ScalePercent, c.ScaleWidthIn, c.ScaleHeightIn, c.ScaleKeepAspect,
        c.Position, c.OffsetXIn, c.OffsetYIn);

    /// <summary>Short button text, e.g. "Fit", "85%", "4 × 6 in".</summary>
    public string Describe() => Mode switch
    {
        LayoutModes.Percent => $"{G(Percent)}%",
        LayoutModes.Size => $"{G(WidthIn)} × {G(HeightIn)} in",
        _ => "Fit",
    };

    // Python's {:g}: up to 6 significant digits, no trailing zeros.
    private static string G(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
}

/// <summary>Where a label lands on the page, in page units: rotated 90 degrees or not, and its (possibly off-page) rectangle.</summary>
public readonly record struct Placement(bool Rotated, double X, double Y, double W, double H);
