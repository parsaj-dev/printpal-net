using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Layout;
using PrintPal.Core.Pipeline;
using PrintPal.Presentation.Services;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Presentation.Tests;

public sealed class FakeFiles : IFileDialogService
{
    public List<string> Picks = new();
    public string? SavePath;
    public IReadOnlyList<string> PickFiles() => Picks;
    public string? PickSavePng(string suggestedName) => SavePath;
}

public sealed class FakeClipboard : IClipboardService
{
    public List<string> Paths = new();
    public IReadOnlyList<string> GetFilePaths() => Paths;
}

public sealed class FakePrinters : IPrinterService
{
    public record Call(string Printer, int Copies, int W, int H, PrintLayout? Layout);
    public List<string> Installed = new() { "Thermal", "Laser" };
    public string? Default = "Thermal";
    public Dictionary<string, (double, double)> Pages = new();
    public List<Call> Calls = new();
    public int FailNext;

    public IReadOnlyList<string> ListPrinters() => Installed;
    public string? DefaultPrinter() => Default;
    public (double Width, double Height)? PageSizeInches(string printer) => Pages.TryGetValue(printer, out var p) ? p : null;

    public void Print(SKBitmap image, string printer, int copies, PrintLayout? layout)
    {
        if (FailNext > 0) { FailNext--; throw new InvalidOperationException("printer offline"); }
        lock (Calls) Calls.Add(new Call(printer, copies, image.Width, image.Height, layout));
    }
}

/// <summary>A throwaway app: temp config/history dirs, the real pipeline, fake platform services.</summary>
public sealed class TestApp : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("pp-vm").FullName;
    public FakeFiles Files { get; } = new();
    public FakeClipboard Clipboard { get; } = new();
    public FakePrinters Printers { get; } = new();
    public AppConfig Config { get; } = new() { Printer = "Thermal" };
    public AppEnvironment Env { get; }

    public TestApp()
    {
        Env = new AppEnvironment(Config, new ConfigStore(Path.Combine(Dir, "cfg")), new LabelPipeline(),
            new HistoryStore(Path.Combine(Dir, "hist")), Files, Printers, Clipboard, new ImmediateDispatcher());
    }

    /// <summary>A Letter PDF with one 4x6 UPS label on it.</summary>
    public string LabelPdf(string name = "label.pdf", string tracking = "1Z999AA10123456784")
    {
        var p = Path.Combine(Dir, name);
        MakePdf(p, 1700, 2200, c => { c.Translate(100, 100); DrawLabel(c, tracking); });
        return p;
    }

    /// <summary>A Letter PDF of plain text and no barcode: a packing slip / document.</summary>
    public string SlipPdf(string name = "slip.pdf")
    {
        var p = Path.Combine(Dir, name);
        MakePdf(p, 1700, 2200, c => TextRows(c, 100, 100, 1400, 30, 26, 22, 7));
        return p;
    }

    public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
}
