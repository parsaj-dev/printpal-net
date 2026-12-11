using Microsoft.Win32;
using PrintPal.Presentation.Services;

namespace PrintPal.App.Services;

public sealed class WpfFileDialogService : IFileDialogService
{
    public IReadOnlyList<string> PickFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open shipping label",
            Multiselect = true,
            Filter = "Labels and documents|*.pdf;*.xps;*.oxps;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.gif;*.webp|All files|*.*",
        };
        return dlg.ShowDialog() == true ? dlg.FileNames : Array.Empty<string>();
    }

    public string? PickSavePng(string suggestedName)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save label as PNG",
            FileName = suggestedName,
            DefaultExt = ".png",
            Filter = "PNG image|*.png",
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
