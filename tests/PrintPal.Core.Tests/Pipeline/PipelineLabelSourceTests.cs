using PrintPal.Core.Configuration;
using PrintPal.Core.Layout;
using PrintPal.Core.Pipeline;
using PrintPal.Core.Queue;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Core.Tests.Pipeline;

public class PipelineLabelSourceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pp-src").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private sealed class Sink : IPrinterSink
    {
        public List<(string Printer, int Copies, int W, int H, PrintLayout? Layout)> Calls = new();
        public void Print(SKBitmap image, string printer, int copies, PrintLayout? layout) =>
            Calls.Add((printer, copies, image.Width, image.Height, layout));
    }

    private string LabelPdf()
    {
        var p = Path.Combine(_dir, "sheet.pdf");
        MakePdf(p, 1700, 2200, c => { c.Translate(100, 100); DrawLabel(c, "1Z999AA10123456784"); });
        return p;
    }

    [Fact]
    public void Queue_runs_the_real_pipeline_end_to_end_and_retries_the_same_label()
    {
        var sink = new Sink();
        var cfg = new AppConfig { Printer = "Thermal", Copies = 2 };
        var q = new PrintQueue(cfg, new PipelineLabelSource(), sink, layoutFn: () => PrintLayout.FromConfig(cfg));

        var item = Assert.Single(q.Add(LabelPdf()));
        Assert.Equal("UPS", item.Carrier);
        Assert.Equal("1Z999AA10123456784", item.Tracking);
        Assert.Equal("label", item.Kind);

        q.PrintAll();
        Assert.Equal("done", item.Status);
        var call = Assert.Single(sink.Calls);
        Assert.Equal(("Thermal", 2), (call.Printer, call.Copies));
        Assert.InRange(call.W, 1, 1300);
        Assert.NotNull(call.Layout);

        // The queue disposed its copy; the cached render must survive a second print.
        q.Retry(item);
        Assert.Equal(2, sink.Calls.Count);
        Assert.Equal((call.W, call.H), (sink.Calls[1].W, sink.Calls[1].H));
    }

    [Fact]
    public void Unreadable_file_becomes_a_failed_item()
    {
        var bad = Path.Combine(_dir, "bad.pdf");
        File.WriteAllText(bad, "not a pdf");
        var q = new PrintQueue(new AppConfig(), new PipelineLabelSource(), new Sink());
        var item = Assert.Single(q.Add(bad));
        Assert.Equal("failed", item.Status);
    }
}
