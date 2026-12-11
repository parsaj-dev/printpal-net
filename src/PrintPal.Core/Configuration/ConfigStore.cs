using System.Globalization;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace PrintPal.Core.Configuration;

/// <summary>
/// Loads and saves <see cref="AppConfig"/> as TOML. Reading is tolerant: unknown keys
/// are ignored and bad values fall back to defaults.
/// </summary>
public sealed class ConfigStore
{
    public const string FileName = "config.toml";

    /// <summary>%APPDATA%\PrintPal (falls back to ~/AppData/Roaming/PrintPal like the Python app).</summary>
    public static string DefaultDirectory
    {
        get
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(appData))
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
            return Path.Combine(appData, ConfigDefaults.AppName);
        }
    }

    public string DirectoryPath { get; }
    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public ConfigStore(string? directory = null)
    {
        DirectoryPath = directory ?? DefaultDirectory;
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(DirectoryPath);
        config.Clamped();
        var lines = new[]
        {
            "# PrintPal configuration -- safe to edit by hand.",
            $"printer = {Q(config.Printer)}",
            $"thermal_printer = {Q(config.ThermalPrinter)}",
            $"paper_printer = {Q(config.PaperPrinter)}",
            $"media_size = {Q(config.MediaSize)}",
            $"detect_dpi = {config.DetectDpi}",
            $"print_dpi = {config.PrintDpi}",
            $"crop_margin_inches = {F(config.CropMarginInches)}",
            $"copies = {config.Copies}",
            $"auto_print = {B(config.AutoPrint)}",
            $"auto_print_min_confidence = {F(config.AutoPrintMinConfidence)}",
            $"split_nup = {B(config.SplitNup)}",
            $"dark_mode = {B(config.DarkMode)}",
            $"smart_routing = {B(config.SmartRouting)}",
            $"run_in_background = {B(config.RunInBackground)}",
            $"learn_crops = {B(config.LearnCrops)}",
            $"scale_mode = {Q(config.ScaleMode)}",
            $"scale_percent = {F(config.ScalePercent)}",
            $"scale_width_in = {F(config.ScaleWidthIn)}",
            $"scale_height_in = {F(config.ScaleHeightIn)}",
            $"scale_keep_aspect = {B(config.ScaleKeepAspect)}",
            $"position = {Q(config.Position)}",
            $"offset_x_in = {F(config.OffsetXIn)}",
            $"offset_y_in = {F(config.OffsetYIn)}",
            $"sticker_prefix = {Q(config.StickerPrefix)}",
            $"sticker_cut_guides = {B(config.StickerCutGuides)}",
        };
        // Write-then-replace so a crash never leaves a truncated config behind.
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public AppConfig Load()
    {
        if (!File.Exists(FilePath))
        {
            var fresh = new AppConfig();
            try { Save(fresh); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return fresh;
        }

        TomlTable data;
        try
        {
            data = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(FilePath, Encoding.UTF8))
                   ?? new TomlTable();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TomlException
                                      or InvalidOperationException or ArgumentException or FormatException)
        {
            return new AppConfig();
        }

        object? Get(string key) => data.TryGetValue(key, out var v) ? v : null;
        bool Has(string key) => data.ContainsKey(key);

        // `dpi` is the historical key for the detection resolution.
        var detectRaw = Has("detect_dpi") ? Get("detect_dpi") : Has("dpi") ? Get("dpi") : null;
        var detectDpi = Has("detect_dpi") || Has("dpi")
            ? AsInt(detectRaw, ConfigDefaults.DetectDpi) : ConfigDefaults.DetectDpi;

        return new AppConfig
        {
            Printer = AsStr(Get("printer"), ConfigDefaults.Printer),
            ThermalPrinter = AsStr(Get("thermal_printer"), ""),
            PaperPrinter = AsStr(Get("paper_printer"), ""),
            MediaSize = AsStr(Get("media_size"), ConfigDefaults.Media),
            DetectDpi = detectDpi,
            PrintDpi = AsInt(Get("print_dpi"), ConfigDefaults.PrintDpi),
            CropMarginInches = AsFloat(Get("crop_margin_inches"), ConfigDefaults.MarginInches),
            Copies = AsInt(Get("copies"), ConfigDefaults.Copies),
            AutoPrint = AsBool(Get("auto_print"), ConfigDefaults.AutoPrint),
            AutoPrintMinConfidence = AsFloat(Get("auto_print_min_confidence"), ConfigDefaults.AutoPrintMinConfidence),
            SplitNup = AsBool(Get("split_nup"), ConfigDefaults.SplitNup),
            DarkMode = AsBool(Get("dark_mode"), ConfigDefaults.DarkMode),
            SmartRouting = AsBool(Get("smart_routing"), ConfigDefaults.SmartRouting),
            RunInBackground = AsBool(Get("run_in_background"), ConfigDefaults.RunInBackground),
            LearnCrops = AsBool(Get("learn_crops"), ConfigDefaults.LearnCrops),
            ScaleMode = AsStr(Get("scale_mode"), ConfigDefaults.ScaleMode),
            ScalePercent = AsFloat(Get("scale_percent"), ConfigDefaults.ScalePercent),
            ScaleWidthIn = AsFloat(Get("scale_width_in"), ConfigDefaults.ScaleWidthIn),
            ScaleHeightIn = AsFloat(Get("scale_height_in"), ConfigDefaults.ScaleHeightIn),
            ScaleKeepAspect = AsBool(Get("scale_keep_aspect"), ConfigDefaults.ScaleKeepAspect),
            Position = AsStr(Get("position"), ConfigDefaults.Position),
            OffsetXIn = AsFloat(Get("offset_x_in"), 0.0),
            OffsetYIn = AsFloat(Get("offset_y_in"), 0.0),
            StickerPrefix = AsStr(Get("sticker_prefix"), ConfigDefaults.StickerDefaultPrefix),
            StickerCutGuides = AsBool(Get("sticker_cut_guides"), true),
        }.Clamped();
    }

    // -- coercion helpers (mirror int()/float()/bool-ish/str() with a fallback) ---------

    internal static int AsInt(object? value, int fallback)
    {
        switch (value)
        {
            case bool b: return b ? 1 : 0;
            case long l: return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, l));
            case int i: return i;
            case double d:
                if (double.IsNaN(d) || double.IsInfinity(d)) return fallback;
                return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, Math.Truncate(d)));
            case string s:
                return long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p)
                    ? (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, p)) : fallback;
            default: return fallback;
        }
    }

    internal static double AsFloat(object? value, double fallback)
    {
        switch (value)
        {
            case bool b: return b ? 1.0 : 0.0;
            case long l: return l;
            case int i: return i;
            case double d: return d;
            case string s:
                return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p)
                    ? p : fallback;
            default: return fallback;
        }
    }

    internal static bool AsBool(object? value, bool fallback)
    {
        if (value is bool b) return b;
        if (value is string s)
            return s.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
        return fallback;
    }

    internal static string AsStr(object? value, string fallback) => value switch
    {
        null => fallback,
        string s => s,
        bool b => b ? "True" : "False",
        long or int => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        double d => F(d),
        _ => fallback, // arrays/tables/dates: no sensible text, use the default
    };

    private static string Q(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static string B(bool v) => v ? "true" : "false";

    /// <summary>A float literal that is always a TOML float (Python's repr(float)).</summary>
    private static string F(double v)
    {
        var s = v.ToString("R", CultureInfo.InvariantCulture);
        return s.Contains('.') || s.Contains('E') || s.Contains('N') || s.Contains('I') ? s : s + ".0";
    }
}
