using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Core.Configuration;
using PrintPal.Presentation.Services;

namespace PrintPal.Presentation.ViewModels;

/// <summary>Edits a working copy of the config; Save validates it, applies it to the live config and writes the file.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppEnvironment _env;

    public SettingsViewModel(AppEnvironment env)
    {
        _env = env;
        PrinterChoices = env.PrinterChoices();
        Load();
    }

    /// <summary>Raised after Save applied the new settings (the other tabs reload printers etc.).</summary>
    public event EventHandler? Saved;

    public IReadOnlyList<string> PrinterChoices { get; }
    public IReadOnlyList<string> ScaleModes => ConfigDefaults.ScaleModes;
    public IReadOnlyList<string> Positions => ConfigDefaults.Positions;

    [ObservableProperty] private string printer = "";
    [ObservableProperty] private string thermalPrinter = "";
    [ObservableProperty] private string paperPrinter = "";
    [ObservableProperty] private bool smartRouting;
    [ObservableProperty] private int copies;
    [ObservableProperty] private bool autoPrint;
    [ObservableProperty] private double autoPrintMinConfidence;
    [ObservableProperty] private bool splitNup;
    [ObservableProperty] private int detectDpi;
    [ObservableProperty] private int printDpi;
    [ObservableProperty] private double cropMarginInches;
    [ObservableProperty] private string scaleMode = "fit";
    [ObservableProperty] private double scalePercent;
    [ObservableProperty] private double scaleWidthIn;
    [ObservableProperty] private double scaleHeightIn;
    [ObservableProperty] private bool scaleKeepAspect;
    [ObservableProperty] private string position = "center";
    [ObservableProperty] private double offsetXIn;
    [ObservableProperty] private double offsetYIn;
    [ObservableProperty] private bool darkMode;
    [ObservableProperty] private string statusMessage = "";

    [RelayCommand]
    public void Load()
    {
        var c = _env.Config;
        Printer = c.Printer; ThermalPrinter = c.ThermalPrinter; PaperPrinter = c.PaperPrinter;
        SmartRouting = c.SmartRouting; Copies = c.Copies; AutoPrint = c.AutoPrint;
        AutoPrintMinConfidence = c.AutoPrintMinConfidence; SplitNup = c.SplitNup;
        DetectDpi = c.DetectDpi; PrintDpi = c.PrintDpi; CropMarginInches = c.CropMarginInches;
        ScaleMode = c.ScaleMode; ScalePercent = c.ScalePercent; ScaleWidthIn = c.ScaleWidthIn;
        ScaleHeightIn = c.ScaleHeightIn; ScaleKeepAspect = c.ScaleKeepAspect; Position = c.Position;
        OffsetXIn = c.OffsetXIn; OffsetYIn = c.OffsetYIn; DarkMode = c.DarkMode;
        StatusMessage = "";
    }

    [RelayCommand]
    private void Save()
    {
        var c = _env.Config;
        c.Printer = Printer ?? ""; c.ThermalPrinter = ThermalPrinter ?? ""; c.PaperPrinter = PaperPrinter ?? "";
        c.SmartRouting = SmartRouting; c.Copies = Copies; c.AutoPrint = AutoPrint;
        c.AutoPrintMinConfidence = AutoPrintMinConfidence; c.SplitNup = SplitNup;
        c.DetectDpi = DetectDpi; c.PrintDpi = PrintDpi; c.CropMarginInches = CropMarginInches;
        c.ScaleMode = ScaleMode; c.ScalePercent = ScalePercent; c.ScaleWidthIn = ScaleWidthIn;
        c.ScaleHeightIn = ScaleHeightIn; c.ScaleKeepAspect = ScaleKeepAspect; c.Position = Position;
        c.OffsetXIn = OffsetXIn; c.OffsetYIn = OffsetYIn; c.DarkMode = DarkMode;
        c.Clamped();
        Load(); // show what was actually kept after clamping
        if (_env.TrySaveConfig() is { } err) { StatusMessage = err; return; }
        StatusMessage = "Settings saved.";
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        var d = new AppConfig();
        Printer = d.Printer; ThermalPrinter = ""; PaperPrinter = ""; SmartRouting = d.SmartRouting;
        Copies = d.Copies; AutoPrint = d.AutoPrint; AutoPrintMinConfidence = d.AutoPrintMinConfidence;
        SplitNup = d.SplitNup; DetectDpi = d.DetectDpi; PrintDpi = d.PrintDpi; CropMarginInches = d.CropMarginInches;
        ScaleMode = d.ScaleMode; ScalePercent = d.ScalePercent; ScaleWidthIn = d.ScaleWidthIn;
        ScaleHeightIn = d.ScaleHeightIn; ScaleKeepAspect = d.ScaleKeepAspect; Position = d.Position;
        OffsetXIn = 0; OffsetYIn = 0; DarkMode = d.DarkMode;
        StatusMessage = "Defaults loaded: press Save to keep them.";
    }
}
