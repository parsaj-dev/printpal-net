using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Layout;
using PrintPal.Core.Shipping;
using SkiaSharp;

namespace PrintPal.Core.Queue;

public static class ItemStatus
{
    public const string Queued = "queued";
    public const string Printing = "printing";
    public const string Done = "done";
    public const string Failed = "failed";
}

/// <summary>One detected label or document, as the queue sees it (the pipeline's label implements this).</summary>
public interface IPrintableLabel
{
    string Kind { get; }
    bool IsPrintable { get; }
    int PageIndex { get; }
    int RegionIndex { get; }
    IReadOnlyList<string> BarcodeData { get; }
    int PrintDpi(AppConfig config);
    /// <summary>The print-ready image; the queue disposes it after printing.</summary>
    SKBitmap RenderPrintImage(AppConfig config, bool fullPage);
}

/// <summary>Turns a source file into labels (detection); injected so the queue is testable headless.</summary>
public interface ILabelSource
{
    IReadOnlyList<IPrintableLabel> Process(string source, AppConfig config, bool useLearnedCrops);
}

/// <summary>Sends an image to a printer. <paramref name="layout"/> is null for a plain fill-the-page print.</summary>
public interface IPrinterSink
{
    void Print(SKBitmap image, string printer, int copies, PrintLayout? layout);
}

/// <summary>A queue entry. Mutated only by the queue (under its lock); read it from the ItemChanged handler or via Snapshot().</summary>
public sealed class QueueItem
{
    public int Id { get; init; }
    public string Source { get; init; } = "";
    public string Title { get; init; } = "";
    public IPrintableLabel? Label { get; init; }
    public string Carrier { get; internal set; } = Carriers.Unknown;
    public string? Tracking { get; internal set; }
    public string Kind { get; internal set; } = PageKind.Label;
    public string Status { get; internal set; } = ItemStatus.Queued;
    public string? Error { get; internal set; }
    public int Retries { get; internal set; }
    /// <summary>Where it was (or will be) printed.</summary>
    public string? Printer { get; internal set; }

    public bool IsDone => Status == ItemStatus.Done;
}

/// <summary>A flat, per-label print queue with retry and optional history logging.</summary>
public sealed class PrintQueue
{
    private readonly object _lock = new();
    private readonly List<QueueItem> _items = new();
    private int _nextId = 1;
    private volatile bool _cancel;

    private readonly AppConfig _config;
    private readonly ILabelSource _source;
    private readonly IPrinterSink _printer;
    private readonly IHistorySink? _history;
    private readonly Func<PrintLayout?>? _layoutFn;

    /// <summary>Raised (on the calling thread, outside the lock) whenever an item is added or changes status.</summary>
    public event Action<QueueItem>? ItemChanged;

    /// <param name="layoutFn">The print size and position for labels, read at print time. Full-page documents always fill the page.</param>
    public PrintQueue(AppConfig config, ILabelSource source, IPrinterSink printer,
        IHistorySink? history = null, Func<PrintLayout?>? layoutFn = null)
    {
        _config = config;
        _source = source;
        _printer = printer;
        _history = history;
        _layoutFn = layoutFn;
    }

    /// <summary>A copy of the current items, safe to enumerate from any thread.</summary>
    public IReadOnlyList<QueueItem> Items
    {
        get { lock (_lock) return _items.ToArray(); }
    }

    // -- building the queue ---------------------------------------------------------------

    /// <summary>
    /// Detect <paramref name="source"/> and enqueue one item per label it contains. Detection
    /// failures (or nothing printable) enqueue a single FAILED item so the user sees why.
    /// </summary>
    public IReadOnlyList<QueueItem> Add(string source, string? title = null, Action<QueueItem>? onChange = null)
    {
        if (string.IsNullOrEmpty(title))
        {
            title = Path.GetFileName(source);
            if (string.IsNullOrEmpty(title)) title = source;
        }

        IReadOnlyList<IPrintableLabel> labels;
        try
        {
            labels = _source.Process(source, _config, _config.LearnCrops);
        }
        catch (Exception e)
        {
            return new[] { AddItem(new QueueItem
            {
                Id = NewId(), Source = source, Title = title,
                Status = ItemStatus.Failed, Error = $"Could not read: {e.Message}",
            }, onChange) };
        }

        var printable = labels.Where(l => l.IsPrintable).ToList();
        if (printable.Count == 0)
        {
            return new[] { AddItem(new QueueItem
            {
                Id = NewId(), Source = source, Title = title,
                Status = ItemStatus.Failed, Error = "No label or document found to print.",
            }, onChange) };
        }

        var created = new List<QueueItem>();
        foreach (var lab in printable)
        {
            var ship = CarrierParser.Parse(lab.BarcodeData);
            created.Add(AddItem(new QueueItem
            {
                Id = NewId(), Source = source, Title = title, Label = lab,
                Carrier = ship.Carrier, Tracking = ship.Tracking, Kind = lab.Kind,
            }, onChange));
        }
        return created;
    }

    public IReadOnlyList<QueueItem> AddMany(IEnumerable<string> sources, Action<QueueItem>? onChange = null)
    {
        var all = new List<QueueItem>();
        foreach (var s in sources) all.AddRange(Add(s, null, onChange));
        return all;
    }

    private int NewId()
    {
        lock (_lock) return _nextId++;
    }

    private QueueItem AddItem(QueueItem item, Action<QueueItem>? onChange)
    {
        lock (_lock) _items.Add(item);
        Changed(item, onChange);
        return item;
    }

    /// <summary>Drop an item from the queue (a no-op if it is already gone).</summary>
    public void Remove(QueueItem item)
    {
        lock (_lock) _items.Remove(item);
    }

    public void Clear()
    {
        lock (_lock) _items.Clear();
    }

    // -- printing -------------------------------------------------------------------------

    /// <summary>Items that print_all would process: queued or failed, and with a label.</summary>
    public IReadOnlyList<QueueItem> Pending()
    {
        lock (_lock)
            return _items.Where(it => it.Status is ItemStatus.Queued or ItemStatus.Failed && it.Label is not null).ToArray();
    }

    /// <summary>Stop a running <see cref="PrintAll"/> after the item currently printing.</summary>
    public void Cancel() => _cancel = true;

    /// <summary>Print every queued (and retry-eligible failed) item, in order. Blocks; run it on a worker thread.</summary>
    public void PrintAll(bool routingEnabled = false, Action<QueueItem>? onChange = null)
    {
        _cancel = false;
        foreach (var item in Pending())
        {
            if (_cancel) break;
            lock (_lock)
                if (!_items.Contains(item)) continue; // removed by the user while the batch ran
            PrintItem(item, routingEnabled, onChange);
        }
    }

    public void Retry(QueueItem item, bool routingEnabled = false, Action<QueueItem>? onChange = null)
    {
        if (item.Label is null) return;
        PrintItem(item, routingEnabled, onChange);
    }

    private void PrintItem(QueueItem item, bool routingEnabled, Action<QueueItem>? onChange)
    {
        lock (_lock)
        {
            item.Status = ItemStatus.Printing;
            item.Error = null;
        }
        Changed(item, onChange);

        SKBitmap? image = null;
        try
        {
            var decision = Router.PrinterFor(item.Kind, _config, routingEnabled);
            image = item.Label!.RenderPrintImage(_config, decision.FullPage);
            lock (_lock) item.Printer = decision.Printer;
            var layout = _layoutFn is not null && !decision.FullPage ? _layoutFn() : null;
            _printer.Print(image, decision.Printer, _config.Copies, layout);
            RecordHistory(item, image);
            lock (_lock) item.Status = ItemStatus.Done;
        }
        catch (Exception e) // a bad label must not stop the batch
        {
            lock (_lock)
            {
                item.Status = ItemStatus.Failed;
                item.Error = e.Message;
                item.Retries++;
            }
        }
        finally
        {
            image?.Dispose();
        }
        Changed(item, onChange);
    }

    private void RecordHistory(QueueItem item, SKBitmap image)
    {
        if (_history is null) return;
        try
        {
            var lab = item.Label;
            var entry = new HistoryEntry(
                CreatedAt: 0.0, SourceName: item.Title, Carrier: item.Carrier,
                Tracking: item.Tracking, Kind: item.Kind, Copies: _config.Copies,
                Printer: item.Printer ?? _config.Printer,
                PageIndex: lab?.PageIndex ?? 0, RegionIndex: lab?.RegionIndex ?? 0,
                Dpi: lab?.PrintDpi(_config) ?? _config.PrintDpi);
            _history.Record(entry, image);
        }
        catch
        {
            // history is best-effort, never fatal
        }
    }

    private void Changed(QueueItem item, Action<QueueItem>? onChange)
    {
        var handler = ItemChanged;
        if (handler is not null)
            foreach (Action<QueueItem> fn in handler.GetInvocationList())
                try { fn(item); } catch { /* a bad observer must not break printing */ }
        if (onChange is not null)
            try { onChange(item); } catch { }
    }

    // -- summary --------------------------------------------------------------------------

    public IReadOnlyDictionary<string, int> Summary()
    {
        var d = new Dictionary<string, int>
        {
            [ItemStatus.Queued] = 0, [ItemStatus.Printing] = 0, [ItemStatus.Done] = 0, [ItemStatus.Failed] = 0,
        };
        lock (_lock)
            foreach (var it in _items) d[it.Status] = d.GetValueOrDefault(it.Status) + 1;
        return d;
    }
}
