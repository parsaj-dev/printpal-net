using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Layout;
using PrintPal.Core.Pipeline;
using PrintPal.Core.Shipping;
using PrintPal.Presentation.Services;
using SkiaSharp;

namespace PrintPal.Presentation.ViewModels;

/// <summary>One detected label in the thumbnail rail.</summary>
public sealed partial class LabelItemViewModel : ObservableObject
{
    public LabelItemViewModel(ProcessedLabel label)
    {
        Label = label;
        var ship = CarrierParser.Parse(label.Result.BarcodeData);
        Carrier = ship.Carrier;
        Tracking = ship.Tracking;
        Thumbnail = Thumbnails.Make(label.PreviewImage, 160);
        var name = Path.GetFileName(label.SourcePath);
        Title = label.PageCount > 1 ? $"{name} - page {label.PageIndex + 1}" : name;
        if (label.RegionCount > 1) Title += $" ({label.RegionIndex + 1}/{label.RegionCount})";
    }

    public ProcessedLabel Label { get; }
    public string Title { get; }
    public string Carrier { get; }
    public string? Tracking { get; }
    public SKBitmap Thumbnail { get; }
    public string Kind => Label.Kind;
    public double Confidence => Label.Result.Confidence;
    public string ConfidenceText => $"{Math.Round(Confidence * 100):0}%";
    public IReadOnlyList<string> Warnings => Label.Warnings;
}

public sealed partial class LabelViewModel : ObservableObject
{
    private readonly AppEnvironment _env;
    private int _generation;

    public LabelViewModel(AppEnvironment env)
    {
        _env = env;
        copies = env.Config.Copies;
        smartRouting = env.Config.SmartRouting;
        ReloadPrinters();
    }

    /// <summary>Raised after something was printed (so History can refresh).</summary>
    public event EventHandler? Printed;

    public ObservableCollection<LabelItemViewModel> Labels { get; } = new();
    public ObservableCollection<string> Printers { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(PreviewImage), nameof(ConfidenceText),
        nameof(Confidence), nameof(Warnings), nameof(HasWarnings), nameof(Kind), nameof(Carrier), nameof(Tracking),
        nameof(RoutingDescription))]
    [NotifyCanExecuteChangedFor(nameof(PrintCommand), nameof(SavePngCommand), nameof(RotateCommand), nameof(CloseCommand))]
    private LabelItemViewModel? selectedLabel;

    [ObservableProperty] private string? selectedPrinter;
    [ObservableProperty] private int copies;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RoutingDescription))] private bool smartRouting;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(PrintCommand), nameof(PrintAllCommand))] private bool isBusy;
    [ObservableProperty] private string statusMessage = "Open a label (Ctrl+O) or paste one (Ctrl+V).";

    public bool HasLabels => Labels.Count > 0;
    public bool HasSelection => SelectedLabel is not null;
    public SKBitmap? PreviewImage => SelectedLabel?.Label.PreviewImage;
    public double Confidence => SelectedLabel?.Confidence ?? 0;
    public string ConfidenceText => SelectedLabel?.ConfidenceText ?? "";
    public IReadOnlyList<string> Warnings => SelectedLabel?.Warnings ?? Array.Empty<string>();
    public bool HasWarnings => Warnings.Count > 0;
    public string Kind => SelectedLabel?.Kind ?? "";
    public string Carrier => SelectedLabel?.Carrier ?? "";
    public string? Tracking => SelectedLabel?.Tracking;

    /// <summary>Smart routing can only do something when the thermal and paper printers differ.</summary>
    public bool RoutingAvailable => Router.RoutingAvailable(_env.Config);

    /// <summary>Where the selected label would print, e.g. "thermal (label) -> Thermal".</summary>
    public string RoutingDescription
    {
        get
        {
            if (SelectedLabel is null) return "";
            var d = Decision(SelectedLabel);
            return $"{d.Reason} → {d.Printer}";
        }
    }

    public void ReloadPrinters()
    {
        Printers.Clear();
        foreach (var p in _env.PrinterChoices()) Printers.Add(p);
        var cfg = _env.Config.Printer;
        SelectedPrinter = Printers.Contains(cfg) ? cfg
            : _env.Printers.DefaultPrinter() is { } d && Printers.Contains(d) ? d
            : Printers.FirstOrDefault();
    }

    private bool RoutingOn => SmartRouting && Router.RoutingAvailable(_env.Config);

    private RoutingDecision Decision(LabelItemViewModel item)
    {
        var cfg = _env.Config.Clone();
        if (!string.IsNullOrEmpty(SelectedPrinter)) cfg.Printer = SelectedPrinter;
        return Router.PrinterFor(item.Kind, cfg, RoutingOn);
    }

    partial void OnSelectedPrinterChanged(string? value)
    {
        if (string.IsNullOrEmpty(value) || value == _env.Config.Printer) return;
        _env.Config.Printer = value;
        _env.TrySaveConfig();
        OnPropertyChanged(nameof(RoutingDescription));
    }

    partial void OnCopiesChanged(int value)
    {
        var clamped = Math.Max(1, Math.Min(99, value));
        if (clamped != value) { Copies = clamped; return; }
        _env.Config.Copies = clamped;
    }

    partial void OnSmartRoutingChanged(bool value)
    {
        _env.Config.SmartRouting = value;
        _env.TrySaveConfig();
    }

    // -- opening ------------------------------------------------------------------------------

    [RelayCommand]
    private async Task OpenFilesAsync()
    {
        var paths = _env.Files.PickFiles();
        if (paths.Count > 0) await OpenAsync(paths[0]);
    }

    [RelayCommand]
    private async Task PasteAsync()
    {
        var paths = _env.Clipboard.GetFilePaths();
        if (paths.Count == 0) { StatusMessage = "Nothing to paste: copy a label file first."; return; }
        await OpenAsync(paths[0]);
    }

    /// <summary>Run the pipeline on a background task and show the labels it finds.</summary>
    public async Task OpenAsync(string path)
    {
        var gen = ++_generation;
        IsBusy = true;
        StatusMessage = $"Reading {Path.GetFileName(path)}…";
        try
        {
            var options = PipelineLabelSource.OptionsFrom(_env.Config);
            var items = await Task.Run(() =>
                _env.Pipeline.ProcessFile(path, options).Select(l => new LabelItemViewModel(l)).ToList());
            if (gen != _generation) return; // a newer open superseded this one
            Labels.Clear();
            foreach (var it in items) Labels.Add(it);
            OnPropertyChanged(nameof(HasLabels));
            SelectedLabel = Labels.FirstOrDefault();
            StatusMessage = SelectedLabel is null ? "No label found."
                : SelectedLabel.Label.IsPrintable
                    ? $"Found {Labels.Count} label{(Labels.Count == 1 ? "" : "s")} in {Path.GetFileName(path)}."
                    : "That file looks blank: nothing to print.";
        }
        catch (Exception e)
        {
            if (gen != _generation) return;
            StatusMessage = $"Could not read {Path.GetFileName(path)}: {e.Message}";
        }
        finally
        {
            if (gen == _generation) IsBusy = false;
        }

        if (gen == _generation && _env.Config.AutoPrint && Labels.Count == 1 && SelectedLabel is { } only
            && only.Label.IsPrintable && only.Confidence >= _env.Config.AutoPrintMinConfidence && CanPrint())
            await PrintAsync();
    }

    // -- selection / rotate / close -----------------------------------------------------------

    partial void OnSelectedLabelChanged(LabelItemViewModel? value) => OnPropertyChanged(nameof(HasLabels));

    [RelayCommand]
    private void SelectNext() => Step(1);

    [RelayCommand]
    private void SelectPrevious() => Step(-1);

    private void Step(int delta)
    {
        if (Labels.Count == 0) return;
        var i = SelectedLabel is null ? 0 : Labels.IndexOf(SelectedLabel);
        SelectedLabel = Labels[Math.Max(0, Math.Min(Labels.Count - 1, i + delta))];
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rotate()
    {
        SelectedLabel!.Label.RotateCw();
        OnPropertyChanged(nameof(PreviewImage));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Close()
    {
        _generation++;
        Labels.Clear();
        SelectedLabel = null;
        IsBusy = false;
        OnPropertyChanged(nameof(HasLabels));
        StatusMessage = "Open a label (Ctrl+O) or paste one (Ctrl+V).";
    }

    // -- printing -----------------------------------------------------------------------------

    private bool CanPrint() => !IsBusy && SelectedLabel is { Label.IsPrintable: true } && !string.IsNullOrEmpty(SelectedPrinter);

    [RelayCommand(CanExecute = nameof(CanPrint))]
    private Task PrintAsync() => CanPrint() ? PrintItemsAsync(new[] { SelectedLabel! }) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanPrintAll))]
    private Task PrintAllAsync() => CanPrintAll() ? PrintItemsAsync(Labels.Where(l => l.Label.IsPrintable).ToList()) : Task.CompletedTask;

    private bool CanPrintAll() => !IsBusy && Labels.Any(l => l.Label.IsPrintable) && !string.IsNullOrEmpty(SelectedPrinter);

    private async Task PrintItemsAsync(IReadOnlyList<LabelItemViewModel> items)
    {
        IsBusy = true;
        var copies = Copies;
        var ok = 0;
        string? error = null;
        try
        {
            foreach (var item in items)
            {
                var decision = Decision(item);
                StatusMessage = $"Printing {item.Title} to {decision.Printer}…";
                var cfg = _env.Config.Clone();
                try
                {
                    await Task.Run(() => PrintOne(item, decision, cfg, copies));
                    ok++;
                }
                catch (Exception e)
                {
                    error = $"Print failed for {item.Title}: {e.Message}";
                    break;
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
        StatusMessage = error ?? (ok == 1 ? $"Printed to {Decision(items[0]).Printer}." : $"Printed {ok} labels.");
        if (ok > 0) Printed?.Invoke(this, EventArgs.Empty);
    }

    private void PrintOne(LabelItemViewModel item, RoutingDecision decision, AppConfig cfg, int copies)
    {
        var options = PipelineLabelSource.OptionsFrom(cfg);
        var image = item.Label.RenderPrintImage(options, decision.FullPage); // cached by the label: do not dispose
        var layout = decision.FullPage ? null : PrintLayout.FromConfig(cfg);
        _env.Printers.Print(image, decision.Printer, copies, layout);
        try
        {
            _env.History.Record(new HistoryEntry(0.0, item.Title, item.Carrier, item.Tracking, item.Kind, copies,
                decision.Printer, PageIndex: item.Label.PageIndex, RegionIndex: item.Label.RegionIndex,
                Dpi: item.Label.PrintDpi(options)), image);
        }
        catch { /* history is best-effort */ }
    }

    // -- save ---------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task SavePngAsync()
    {
        var item = SelectedLabel!;
        var target = _env.Files.PickSavePng(Path.GetFileNameWithoutExtension(item.Label.SourcePath) + ".png");
        if (target is null) return;
        try
        {
            var options = PipelineLabelSource.OptionsFrom(_env.Config);
            await Task.Run(() =>
            {
                var image = item.Label.RenderPrintImage(options);
                using var data = SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Png, 100);
                using var fs = File.Create(target);
                data.SaveTo(fs);
            });
            StatusMessage = $"Saved {target}.";
        }
        catch (Exception e)
        {
            StatusMessage = $"Couldn't save: {e.Message}";
        }
    }
}
