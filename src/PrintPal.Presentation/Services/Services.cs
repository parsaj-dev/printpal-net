using PrintPal.Core.Layout;
using PrintPal.Core.Queue;
using SkiaSharp;

namespace PrintPal.Presentation.Services;

public interface IFileDialogService
{
    /// <summary>Ask for one or more label files; empty when cancelled.</summary>
    IReadOnlyList<string> PickFiles();
    /// <summary>Ask where to save a PNG; null when cancelled.</summary>
    string? PickSavePng(string suggestedName);
}

/// <summary>Lists printers and prints. It is the queue's sink too, so one implementation serves everything.</summary>
public interface IPrinterService : IPrinterSink
{
    IReadOnlyList<string> ListPrinters();
    string? DefaultPrinter();
    /// <summary>The printer's page size in inches (width, height), or null if unknown.</summary>
    (double Width, double Height)? PageSizeInches(string printer);
}

public interface IClipboardService
{
    /// <summary>File paths on the clipboard (copied files, or a path/file URL in text); empty if none.</summary>
    IReadOnlyList<string> GetFilePaths();
}

/// <summary>Marshals work back to the UI thread.</summary>
public interface IDispatcher
{
    void Post(Action action);
}

/// <summary>Runs inline; used by tests and anywhere no UI thread exists.</summary>
public sealed class ImmediateDispatcher : IDispatcher
{
    public void Post(Action action) => action();
}
