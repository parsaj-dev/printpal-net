using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Core.History;
using PrintPal.Core.Layout;
using PrintPal.Core.Shipping;
using PrintPal.Presentation.Services;
using SkiaSharp;

namespace PrintPal.Presentation.ViewModels;

public sealed class HistoryItemViewModel
{
    public HistoryItemViewModel(HistoryEntry entry)
    {
        Entry = entry;
        Thumbnail = Thumbnails.Decode(entry.ThumbPng);
    }

    public HistoryEntry Entry { get; }
    public SKBitmap? Thumbnail { get; }
    public string Title => Entry.SourceName;
    public string When => DateTimeOffset.FromUnixTimeSeconds((long)Entry.CreatedAt).ToLocalTime().ToString("g");
    public string Detail => string.Join(" · ", new[]
    {
        Entry.Carrier is { Length: > 0 } and not Carriers.Unknown ? Entry.Carrier : null,
        Entry.Tracking, $"{Entry.Copies}×", Entry.Printer,
    }.Where(s => !string.IsNullOrEmpty(s)));
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly AppEnvironment _env;

    public HistoryViewModel(AppEnvironment env) { _env = env; Refresh(); }

    public ObservableCollection<HistoryItemViewModel> Entries { get; } = new();

    [ObservableProperty] private string statusMessage = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ReprintLastCommand), nameof(ClearAllCommand))] private bool hasEntries;

    [RelayCommand]
    public void Refresh()
    {
        Entries.Clear();
        try { foreach (var e in _env.History.Recent(100)) Entries.Add(new HistoryItemViewModel(e)); }
        catch (Exception ex) { StatusMessage = $"Couldn't read history: {ex.Message}"; }
        HasEntries = Entries.Count > 0;
    }

    [RelayCommand]
    private async Task ReprintAsync(HistoryItemViewModel? item)
    {
        if (item is null) return;
        var entry = item.Entry;
        try
        {
            await Task.Run(() =>
            {
                using var image = _env.History.LoadPrintImage(entry)
                    ?? throw new FileNotFoundException("The saved image is gone.");
                var layout = entry.Kind == PageKind.Document ? null : PrintLayout.FromConfig(_env.Config);
                _env.Printers.Print(image, entry.Printer, entry.Copies, layout);
            });
            StatusMessage = $"Reprinted {entry.SourceName} to {entry.Printer}.";
        }
        catch (Exception e)
        {
            StatusMessage = $"Reprint failed: {e.Message}";
        }
    }

    /// <summary>Ctrl+R: print the most recent label again.</summary>
    [RelayCommand(CanExecute = nameof(HasEntries))]
    public async Task ReprintLastAsync()
    {
        Refresh();
        if (Entries.Count > 0) await ReprintAsync(Entries[0]);
    }

    [RelayCommand]
    private void Delete(HistoryItemViewModel? item)
    {
        if (item?.Entry.Id is not { } id) return;
        _env.History.Delete(id);
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(HasEntries))]
    private void ClearAll()
    {
        _env.History.Clear();
        Refresh();
    }
}
