namespace PrintPal.Core.Configuration;

/// <summary>Default values and valid sets, ported from config.py.</summary>
public static class ConfigDefaults
{
    public const string AppName = "PrintPal";
    public const string Printer = "Label Printer";
    public const string Media = "4x6";
    public const int DetectDpi = 200;
    public const int PrintDpi = 300;
    public const double MarginInches = 0.08;
    public const int Copies = 1;
    public const bool AutoPrint = false;
    public const double AutoPrintMinConfidence = 0.85;
    public const bool SplitNup = true;
    public const bool DarkMode = false;
    public const bool SmartRouting = false;
    public const bool RunInBackground = true;
    public const bool LearnCrops = true;
    public const string ScaleMode = "fit";
    public const double ScalePercent = 100.0;
    public const double ScaleWidthIn = 4.0;
    public const double ScaleHeightIn = 6.0;
    public const bool ScaleKeepAspect = true;
    public const string Position = "center";
    public const string StickerDefaultPrefix = "TAG";

    public static readonly IReadOnlyList<string> ScaleModes = new[] { "fit", "percent", "size" };

    public static readonly IReadOnlyList<string> Positions = new[]
    {
        "top-left", "top", "top-right", "left", "center", "right",
        "bottom-left", "bottom", "bottom-right",
    };
}

/// <summary>
/// App configuration (mutable, like the Python dataclass: the UI edits it in place).
/// Call <see cref="Clamped"/> to force values into sane ranges.
/// </summary>
public sealed class AppConfig
{
    public string Printer { get; set; } = ConfigDefaults.Printer;
    /// <summary>Smart routing targets; empty falls back to <see cref="Printer"/>.</summary>
    public string ThermalPrinter { get; set; } = "";
    public string PaperPrinter { get; set; } = "";
    /// <summary>Informational only; kept for older configs.</summary>
    public string MediaSize { get; set; } = ConfigDefaults.Media;
    public int DetectDpi { get; set; } = ConfigDefaults.DetectDpi;
    public int PrintDpi { get; set; } = ConfigDefaults.PrintDpi;
    public double CropMarginInches { get; set; } = ConfigDefaults.MarginInches;
    public int Copies { get; set; } = ConfigDefaults.Copies;
    public bool AutoPrint { get; set; } = ConfigDefaults.AutoPrint;
    public double AutoPrintMinConfidence { get; set; } = ConfigDefaults.AutoPrintMinConfidence;
    public bool SplitNup { get; set; } = ConfigDefaults.SplitNup;
    public bool DarkMode { get; set; } = ConfigDefaults.DarkMode;
    public bool SmartRouting { get; set; } = ConfigDefaults.SmartRouting;
    public bool RunInBackground { get; set; } = ConfigDefaults.RunInBackground;
    public bool LearnCrops { get; set; } = ConfigDefaults.LearnCrops;
    public string ScaleMode { get; set; } = ConfigDefaults.ScaleMode;
    public double ScalePercent { get; set; } = ConfigDefaults.ScalePercent;
    public double ScaleWidthIn { get; set; } = ConfigDefaults.ScaleWidthIn;
    public double ScaleHeightIn { get; set; } = ConfigDefaults.ScaleHeightIn;
    public bool ScaleKeepAspect { get; set; } = ConfigDefaults.ScaleKeepAspect;
    public string Position { get; set; } = ConfigDefaults.Position;
    public double OffsetXIn { get; set; }
    public double OffsetYIn { get; set; }
    public string StickerPrefix { get; set; } = ConfigDefaults.StickerDefaultPrefix;
    public bool StickerCutGuides { get; set; } = true;

    /// <summary>Backwards-compatible alias for <see cref="DetectDpi"/> (the old `dpi` key).</summary>
    public int Dpi
    {
        get => DetectDpi;
        set => DetectDpi = value;
    }

    /// <summary>Force values into sane ranges (in place) and return this.</summary>
    public AppConfig Clamped()
    {
        DetectDpi = Math.Max(100, Math.Min(400, DetectDpi));
        PrintDpi = Math.Max(DetectDpi, Math.Min(600, PrintDpi));
        CropMarginInches = Clamp(CropMarginInches, 0.0, 0.5);
        Copies = Math.Max(1, Math.Min(99, Copies));
        AutoPrintMinConfidence = Clamp(AutoPrintMinConfidence, 0.5, 1.0);
        if (!ConfigDefaults.ScaleModes.Contains(ScaleMode)) ScaleMode = ConfigDefaults.ScaleMode;
        ScalePercent = Clamp(ScalePercent, 10.0, 400.0);
        ScaleWidthIn = Clamp(ScaleWidthIn, 0.5, 20.0);
        ScaleHeightIn = Clamp(ScaleHeightIn, 0.5, 20.0);
        if (!ConfigDefaults.Positions.Contains(Position)) Position = ConfigDefaults.Position;
        OffsetXIn = Clamp(OffsetXIn, -10.0, 10.0);
        OffsetYIn = Clamp(OffsetYIn, -10.0, 10.0);
        return this;
    }

    // Python's max(lo, min(hi, v)): lo wins, and a NaN input yields lo's side like Python does.
    private static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));

    /// <summary>A copy (the queue and workers take snapshots).</summary>
    public AppConfig Clone() => (AppConfig)MemberwiseClone();
}
