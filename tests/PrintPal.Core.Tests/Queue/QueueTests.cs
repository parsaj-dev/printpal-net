using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Layout;
using PrintPal.Core.Queue;
using SkiaSharp;

namespace PrintPal.Core.Tests.Queue;

public class QueueTests
{
    private sealed class FakeLabel(string barcode = "1Z999AA10123456784", string kind = "label", bool printable = true) : IPrintableLabel
    {
        public string Kind => kind;
        public bool IsPrintable => printable;
        public int PageIndex => 0;
        public int RegionIndex => 0;
        public IReadOnlyList<string> BarcodeData { get; } = new[] { barcode };
        public int PrintDpi(AppConfig c) => c.PrintDpi;
        public SKBitmap RenderPrintImage(AppConfig c, bool fullPage) => new(40, fullPage ? 80 : 60);
    }

    private sealed class FakeSource(Func<string, IReadOnlyList<IPrintableLabel>>? f = null) : ILabelSource
    {
        public IReadOnlyList<IPrintableLabel> Process(string source, AppConfig config, bool useLearnedCrops) =>
            f is null ? new[] { new FakeLabel() } : f(source);
    }

    private sealed class FakePrinter : IPrinterSink
    {
        public List<(string Printer, int Copies, (int, int) Size, PrintLayout? Layout)> Calls = new();
        public bool FailFirst;
        public Action? OnPrint;
        private int _n;
        public void Print(SKBitmap image, string printer, int copies, PrintLayout? layout)
        {
            _n++;
            if (FailFirst && _n == 1) throw new InvalidOperationException("printer offline");
            Calls.Add((printer, copies, (image.Width, image.Height), layout));
            OnPrint?.Invoke();
        }
    }

    private sealed class FakeHistory : IHistorySink
    {
        public List<HistoryEntry> Entries = new();
        public long Record(HistoryEntry e, SKBitmap img) { Entries.Add(e); return Entries.Count; }
    }

    private static PrintQueue Q(FakePrinter p, AppConfig? c = null, ILabelSource? s = null,
        IHistorySink? h = null, Func<PrintLayout?>? lay = null) =>
        new(c ?? new AppConfig(), s ?? new FakeSource(), p, h, lay);

    [Fact]
    public void Add_expands_to_label_items()
    {
        var q = Q(new FakePrinter());
        var items = q.AddMany(new[] { "/x/a.png", "/x/b.png" });
        Assert.Equal(2, items.Count);
        Assert.All(items, it => Assert.Equal(ItemStatus.Queued, it.Status));
        Assert.All(items, it => Assert.Equal(("UPS", "1Z999AA10123456784"), (it.Carrier, it.Tracking)));
        Assert.Equal("a.png", items[0].Title);
    }

    [Fact]
    public void Print_all_marks_done_and_records_history()
    {
        var printer = new FakePrinter();
        var hist = new FakeHistory();
        var q = Q(printer, h: hist);
        q.AddMany(new[] { "a.png", "b.png" });
        q.PrintAll();
        Assert.All(q.Items, it => Assert.Equal(ItemStatus.Done, it.Status));
        Assert.Equal(2, printer.Calls.Count);
        Assert.Equal(2, hist.Entries.Count);
        Assert.Equal("UPS", hist.Entries[0].Carrier);
        Assert.Equal("Label Printer", hist.Entries[0].Printer);
    }

    [Fact]
    public void Failure_then_retry()
    {
        var printer = new FakePrinter { FailFirst = true };
        var q = Q(printer);
        var items = q.AddMany(new[] { "a.png", "b.png" });
        q.PrintAll();
        Assert.Equal(new[] { ItemStatus.Done, ItemStatus.Failed }, items.Select(i => i.Status).OrderBy(s => s));
        var failed = items.Single(i => i.Status == ItemStatus.Failed);
        Assert.False(string.IsNullOrEmpty(failed.Error));
        Assert.Equal(1, failed.Retries);
        q.Retry(failed);
        Assert.Equal(ItemStatus.Done, failed.Status);
        Assert.Null(failed.Error);
    }

    [Fact]
    public void Unreadable_source_becomes_failed_item()
    {
        var q = Q(new FakePrinter(), s: new FakeSource(_ => throw new IOException("bad pdf")));
        var items = q.Add("broken.pdf");
        Assert.Single(items);
        Assert.Equal(ItemStatus.Failed, items[0].Status);
        Assert.Contains("bad pdf", items[0].Error);
    }

    [Fact]
    public void Nothing_printable_becomes_failed_item()
    {
        var q = Q(new FakePrinter(), s: new FakeSource(_ => new IPrintableLabel[] { new FakeLabel(printable: false) }));
        var item = q.Add("blank.pdf").Single();
        Assert.Equal(ItemStatus.Failed, item.Status);
        Assert.Equal("No label or document found to print.", item.Error);
        q.PrintAll(); // no label: not retried
        Assert.Equal(0, item.Retries);
    }

    [Fact]
    public void Routing_directs_labels_and_documents()
    {
        var printer = new FakePrinter();
        var cfg = new AppConfig { ThermalPrinter = "Thermal", PaperPrinter = "Office" };
        var q = Q(printer, cfg, new FakeSource(_ => new IPrintableLabel[] { new FakeLabel(), new FakeLabel("x", "document") }));
        q.Add("a.pdf");
        q.PrintAll(routingEnabled: true);
        Assert.Equal("Thermal", printer.Calls[0].Printer);
        Assert.Equal("Office", printer.Calls[1].Printer);
        Assert.Equal((40, 80), printer.Calls[1].Size); // full page rendered for the paper printer
    }

    [Fact]
    public void Layout_applies_to_labels_not_full_page_documents()
    {
        var printer = new FakePrinter();
        var cfg = new AppConfig { ThermalPrinter = "Z", PaperPrinter = "P" };
        var lay = new PrintLayout(Mode: LayoutModes.Percent);
        var q = Q(printer, cfg, new FakeSource(_ => new IPrintableLabel[] { new FakeLabel(), new FakeLabel("x", "document") }), lay: () => lay);
        q.Add("a.pdf");
        q.PrintAll(true);
        Assert.Same(lay, printer.Calls[0].Layout);
        Assert.Null(printer.Calls[1].Layout);
    }

    [Fact]
    public void ItemChanged_event_and_per_call_callbacks_fire()
    {
        var seen = new List<string>();
        var q = Q(new FakePrinter());
        q.ItemChanged += it => seen.Add(it.Status);
        q.Add("a.png");
        q.PrintAll();
        Assert.Equal(new[] { ItemStatus.Queued, ItemStatus.Printing, ItemStatus.Done }, seen);
    }

    [Fact]
    public void Per_call_on_change()
    {
        var seen = new List<string>();
        var q = Q(new FakePrinter());
        q.Add("a.png", onChange: it => seen.Add(it.Status));
        q.PrintAll(onChange: it => seen.Add(it.Status));
        Assert.Equal(new[] { "queued", "printing", "done" }, seen);
    }

    [Fact]
    public void A_throwing_observer_does_not_break_printing()
    {
        var q = Q(new FakePrinter());
        q.ItemChanged += _ => throw new InvalidOperationException();
        q.Add("a.png");
        q.PrintAll();
        Assert.Equal(ItemStatus.Done, q.Items[0].Status);
    }

    [Fact]
    public void Cancel_stops_after_current_item()
    {
        var printer = new FakePrinter();
        var q = Q(printer);
        printer.OnPrint = q.Cancel;
        q.AddMany(new[] { "a.png", "b.png" });
        q.PrintAll();
        Assert.Equal(new[] { ItemStatus.Done, ItemStatus.Queued }, q.Items.Select(i => i.Status));
    }

    [Fact]
    public void Remove_and_clear()
    {
        var q = Q(new FakePrinter());
        var a = q.Add("a.png").Single();
        q.Add("b.png");
        q.Remove(a);
        q.Remove(a); // already gone: no error
        Assert.Single(q.Items);
        q.Clear();
        Assert.Empty(q.Items);
    }

    [Fact]
    public void Item_removed_mid_batch_is_skipped()
    {
        var printer = new FakePrinter();
        var q = Q(printer);
        var items = q.AddMany(new[] { "a.png", "b.png" });
        printer.OnPrint = () => q.Remove(items[1]);
        q.PrintAll();
        Assert.Single(printer.Calls);
    }

    [Fact]
    public void Summary_counts_statuses()
    {
        var q = Q(new FakePrinter { FailFirst = true });
        q.AddMany(new[] { "a.png", "b.png", "c.png" });
        q.PrintAll();
        var s = q.Summary();
        Assert.Equal((2, 1, 0, 0), (s[ItemStatus.Done], s[ItemStatus.Failed], s[ItemStatus.Queued], s[ItemStatus.Printing]));
    }

    [Fact]
    public void History_failure_is_not_fatal()
    {
        var q = Q(new FakePrinter(), h: new ThrowingHistory());
        q.Add("a.png");
        q.PrintAll();
        Assert.Equal(ItemStatus.Done, q.Items[0].Status);
    }

    private sealed class ThrowingHistory : IHistorySink
    {
        public long Record(HistoryEntry e, SKBitmap i) => throw new IOException("disk full");
    }

    [Fact]
    public async Task Observed_from_other_thread_is_safe()
    {
        var q = Q(new FakePrinter());
        q.AddMany(Enumerable.Range(0, 50).Select(i => $"{i}.png"));
        var t = Task.Run(() => { for (var i = 0; i < 500; i++) { _ = q.Items.Count; _ = q.Summary(); } });
        q.PrintAll();
        await t;
        Assert.Equal(50, q.Summary()[ItemStatus.Done]);
    }
}
