using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PrintPal.Core.Layout;
using PrintPal.Core.Pipeline;
using PrintPal.Core.Queue;
using PrintPal.Core.Shipping;
using PrintPal.Presentation.Services;

namespace PrintPal.Presentation.ViewModels;

/// <summary>A row in the queue list; a snapshot of the queue's mutable item, refreshed when it changes.</summary>
public sealed partial class QueueItemViewModel : ObservableObject
{
    public QueueItemViewModel(QueueItem item) { Item = item; Refresh(); }

    public QueueItem Item { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRetry), nameof(IsFailed))] private string status = "";
    [ObservableProperty] private string? error;
    [ObservableProperty] private string? printer;
    [ObservableProperty] private int retries;

    public string Title => Item.Title;
    public string Carrier => Item.Carrier;
    public string? Tracking => Item.Tracking;
    public string Kind => Item.Kind;
    public bool IsFailed => Status == ItemStatus.Failed;
    public bool CanRetry => Item.Label is not null && Status is ItemStatus.Failed or ItemStatus.Done;
    public string Detail => Error ?? (Tracking is null ? Carrier : $"{Carrier} {Tracking}");

    public void Refresh()
    {
        Status = Item.Status; Error = Item.Error; Printer = Item.Printer; Retries = Item.Retries;
        OnPropertyChanged(nameof(Detail));
    }
}

public sealed partial class QueueViewModel : ObservableObject
{
    private readonly AppEnvironment _env;
    private readonly PrintQueue _queue;

    public QueueViewModel(AppEnvironment env)
    {
        _env = env;
        _queue = new PrintQueue(env.Config, new PipelineLabelSource(env.Pipeline), env.Printers, env.History,
            () => PrintLayout.FromConfig(env.Config));
        _queue.ItemChanged += OnItemChanged;
    }

    public event EventHandler? Printed;

    public ObservableCollection<QueueItemViewModel> Items { get; } = new();

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(PrintAllCommand), nameof(RetryFailedCommand), nameof(ClearCommand))]
    private bool isBusy;
    [ObservableProperty] private string summary = "Queue is empty.";

    private bool Idle() => !IsBusy;

    private void OnItemChanged(QueueItem item) => _env.Dispatcher.Post(() =>
    {
        var row = Items.FirstOrDefault(r => r.Item == item);
        if (row is null) Items.Add(new QueueItemViewModel(item));
        else row.Refresh();
        UpdateSummary();
    });

    private void UpdateSummary()
    {
        var s = _queue.Summary();
        Summary = Items.Count == 0 ? "Queue is empty."
            : $"{s[ItemStatus.Queued]} queued · {s[ItemStatus.Printing]} printing · {s[ItemStatus.Done]} done · {s[ItemStatus.Failed]} failed";
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        var paths = _env.Files.PickFiles();
        if (paths.Count > 0) await AddAsync(paths);
    }

    /// <summary>Detect each file on a background task and add one row per label (or one failed row explaining why).</summary>
    public async Task AddAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        IsBusy = true;
        try { await Task.Run(() => _queue.AddMany(list)); }
        finally { IsBusy = false; }
    }

    private bool RoutingOn => Router.RoutingActive(_env.Config);

    [RelayCommand(CanExecute = nameof(Idle))]
    private async Task PrintAllAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try { await Task.Run(() => _queue.PrintAll(RoutingOn)); }
        finally { IsBusy = false; }
        Printed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    private async Task RetryFailedAsync()
    {
        var failed = Items.Where(r => r.IsFailed && r.Item.Label is not null).Select(r => r.Item).ToList();
        if (failed.Count == 0) return;
        IsBusy = true;
        try { await Task.Run(() => { foreach (var it in failed) _queue.Retry(it, RoutingOn); }); }
        finally { IsBusy = false; }
        Printed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RetryAsync(QueueItemViewModel? row)
    {
        if (row is null || row.Item.Label is null) return;
        await Task.Run(() => _queue.Retry(row.Item, RoutingOn));
        Printed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Remove(QueueItemViewModel? row)
    {
        if (row is null) return;
        _queue.Remove(row.Item);
        Items.Remove(row);
        UpdateSummary();
    }

    [RelayCommand(CanExecute = nameof(Idle))]
    private void Clear()
    {
        _queue.Clear();
        Items.Clear();
        UpdateSummary();
    }

    [RelayCommand]
    private void Cancel() => _queue.Cancel();
}
