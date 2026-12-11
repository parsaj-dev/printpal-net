using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Core.Stickers;
using PrintPal.Presentation.Services;
using SkiaSharp;

namespace PrintPal.Presentation.ViewModels;

/// <summary>Date stickers: a sheet of cut-apart strips, with one or two dates.</summary>
public sealed partial class StickersViewModel : ObservableObject
{
    public const int PreviewDpi = 60;
    public const int PrintDpi = 300;
    private static readonly (double W, double H) FallbackPage = (4.0, 6.0);

    private readonly AppEnvironment _env;
    private (double W, double H) _page = FallbackPage;
    private double _splitRatio = 1.0;
    private bool _loading = true;

    public StickersViewModel(AppEnvironment env)
    {
        _env = env;
        prefix = env.Config.StickerPrefix;
        cutGuides = env.Config.StickerCutGuides;
        dateA = DateTime.Today;
        dateB = DateTime.Today.AddDays(1);
        foreach (var p in env.PrinterChoices()) Printers.Add(p);
        selectedPrinter = new[] { env.Config.ThermalPrinter, env.Config.Printer }
            .FirstOrDefault(n => !string.IsNullOrEmpty(n) && Printers.Contains(n)) ?? Printers.FirstOrDefault();
        _loading = false;
        PrinterChanged();
    }

    public ObservableCollection<string> Printers { get; } = new();

    [ObservableProperty] private string prefix;
    [ObservableProperty] private bool cutGuides;
    [ObservableProperty] private DateTime dateA;
    [ObservableProperty] private DateTime dateB;
    [ObservableProperty] private bool useSecondDate;
    [ObservableProperty] private int count = 1;
    [ObservableProperty] private int countA;
    [ObservableProperty] private int copies = 1;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(PrintCommand))] private string? selectedPrinter;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(PrintCommand))] private bool isBusy;
    [ObservableProperty] private SKBitmap? preview;
    [ObservableProperty] private string pageHint = "";
    [ObservableProperty] private string splitSummary = "";
    [ObservableProperty] private string statusMessage = "";

    /// <summary>Most strips that fit the printer's page.</summary>
    public int MaxCount { get; private set; } = 1;

    public IReadOnlyList<string> Texts() => StickerSheet.StripTexts(Prefix, DateOnly.FromDateTime(DateA), Count,
        UseSecondDate ? DateOnly.FromDateTime(DateB) : null, CountA);

    partial void OnSelectedPrinterChanged(string? value) { if (!_loading) PrinterChanged(); }

    private void PrinterChanged()
    {
        _page = FallbackPage;
        try
        {
            if (!string.IsNullOrEmpty(SelectedPrinter) && _env.Printers.PageSizeInches(SelectedPrinter) is { } p
                && p.Width > 0 && p.Height > 0)
                _page = (p.Width, p.Height);
        }
        catch (Exception e) { StatusMessage = $"Couldn't read printer page size: {e.Message}"; }
        var usable = StickerSheet.UsableHeight(_page.H);
        MaxCount = StickerSheet.StickerCount(usable);
        PageHint = $"{_page.W:0.##} × {_page.H:0.##} in page → {MaxCount} strips" + (usable < _page.H ? " (tab left blank)" : "");
        OnPropertyChanged(nameof(MaxCount));
        Count = MaxCount;
        CountA = (int)Math.Round(Count * _splitRatio);
        RefreshPreview();
    }

    partial void OnPrefixChanged(string value) { SavePreferences(); RefreshPreview(); }
    partial void OnCutGuidesChanged(bool value) { SavePreferences(); RefreshPreview(); }
    partial void OnDateAChanged(DateTime value) => RefreshPreview();
    partial void OnDateBChanged(DateTime value) => RefreshPreview();
    partial void OnUseSecondDateChanged(bool value) => RefreshPreview();

    partial void OnCountChanged(int value)
    {
        var clamped = Math.Max(1, Math.Min(MaxCount, value));
        if (clamped != value) { Count = clamped; return; }
        var a = (int)Math.Round(clamped * _splitRatio);
        if (a != CountA) CountA = a; else RefreshPreview();
    }

    partial void OnCountAChanged(int value)
    {
        var clamped = Math.Max(0, Math.Min(Count, value));
        if (clamped != value) { CountA = clamped; return; }
        _splitRatio = Count == 0 ? 1.0 : clamped / (double)Count;
        RefreshPreview();
    }

    partial void OnCopiesChanged(int value)
    {
        if (value < 1) Copies = 1;
        else if (value > 99) Copies = 99;
    }

    private void SavePreferences()
    {
        if (_loading) return;
        if (Prefix == _env.Config.StickerPrefix && CutGuides == _env.Config.StickerCutGuides) return;
        _env.Config.StickerPrefix = Prefix;
        _env.Config.StickerCutGuides = CutGuides;
        if (_env.TrySaveConfig() is { } err) StatusMessage = err;
    }

    private void RefreshPreview()
    {
        if (_loading) return;
        var b = Count - CountA;
        SplitSummary = UseSecondDate
            ? $"{CountA} × {StickerSheet.FormatDate(DateOnly.FromDateTime(DateA))} · {b} × {StickerSheet.FormatDate(DateOnly.FromDateTime(DateB))}"
            : $"{Count} × {StickerSheet.FormatDate(DateOnly.FromDateTime(DateA))}";
        try
        {
            var old = Preview;
            Preview = Render(PreviewDpi);
            old?.Dispose();
        }
        catch (Exception e)
        {
            Preview = null;
            StatusMessage = $"Couldn't preview stickers: {e.Message}";
        }
    }

    private SKBitmap Render(int dpi) =>
        StickerSheet.RenderSheet(Texts(), _page.W, _page.H, dpi, CutGuides, StickerSheet.UsableHeight(_page.H));

    private bool CanPrint() => !IsBusy && !string.IsNullOrEmpty(SelectedPrinter);

    [RelayCommand(CanExecute = nameof(CanPrint))]
    private async Task PrintAsync()
    {
        if (!CanPrint()) return;
        var printer = SelectedPrinter!;
        var copies = Copies;
        IsBusy = true;
        StatusMessage = $"Printing date stickers to {printer}…";
        try
        {
            await Task.Run(() =>
            {
                using var sheet = Render(PrintDpi);
                _env.Printers.Print(sheet, printer, copies, null);
            });
            StatusMessage = $"Printed stickers to {printer}.";
        }
        catch (Exception e)
        {
            StatusMessage = $"Printing failed: {e.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
