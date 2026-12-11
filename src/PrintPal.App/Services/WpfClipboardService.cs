using System.IO;
using System.Windows;
using PrintPal.Presentation.Services;

namespace PrintPal.App.Services;

/// <summary>Files copied in Explorer, or a pasted path / file:// URL. Call on the UI thread.</summary>
public sealed class WpfClipboardService : IClipboardService
{
    public IReadOnlyList<string> GetFilePaths()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
                return Clipboard.GetFileDropList().Cast<string>().Where(File.Exists).ToList();

            if (Clipboard.ContainsText() && TryAsPath(Clipboard.GetText(), out var path))
                return new[] { path };
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // another process holds the clipboard; treat as empty
        }
        return Array.Empty<string>();
    }

    private static bool TryAsPath(string text, out string path)
    {
        path = text.Trim().Trim('"');
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile)
            path = uri.LocalPath;
        return path.Length > 0 && File.Exists(path);
    }
}
