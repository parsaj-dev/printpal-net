using PrintPal.Core.Configuration;
using PrintPal.Core.History;
using PrintPal.Core.Pipeline;

namespace PrintPal.Presentation.Services;

/// <summary>Everything the view models share: config, engine, storage and the platform services.</summary>
public sealed class AppEnvironment
{
    public AppEnvironment(AppConfig config, ConfigStore configStore, LabelPipeline pipeline, HistoryStore history,
        IFileDialogService files, IPrinterService printers, IClipboardService clipboard, IDispatcher dispatcher)
    {
        Config = config; ConfigStore = configStore; Pipeline = pipeline; History = history;
        Files = files; Printers = printers; Clipboard = clipboard; Dispatcher = dispatcher;
    }

    public AppConfig Config { get; }
    public ConfigStore ConfigStore { get; }
    public LabelPipeline Pipeline { get; }
    public HistoryStore History { get; }
    public IFileDialogService Files { get; }
    public IPrinterService Printers { get; }
    public IClipboardService Clipboard { get; }
    public IDispatcher Dispatcher { get; }

    /// <summary>Save the config; returns an error message, or null on success.</summary>
    public string? TrySaveConfig()
    {
        try { ConfigStore.Save(Config); return null; }
        catch (Exception e) { return $"Couldn't save settings: {e.Message}"; }
    }

    /// <summary>Printers installed now, plus any configured ones that aren't listed (so a setting is never lost).</summary>
    public List<string> PrinterChoices()
    {
        List<string> list;
        try { list = Printers.ListPrinters().ToList(); } catch { list = new(); }
        foreach (var name in new[] { Config.Printer, Config.ThermalPrinter, Config.PaperPrinter })
            if (!string.IsNullOrEmpty(name) && !list.Contains(name)) list.Add(name);
        return list;
    }
}
