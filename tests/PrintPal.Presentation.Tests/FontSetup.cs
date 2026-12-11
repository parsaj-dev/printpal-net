using System.Runtime.CompilerServices;
using PrintPal.Core.Stickers;

namespace PrintPal.Presentation.Tests;

/// <summary>
/// Skia's Linux build has no fontconfig, so on a dev box without a font in the usual places
/// point the sticker renderer at one (Windows CI has Arial and needs none of this).
/// </summary>
internal static class FontSetup
{
    [ModuleInitializer]
    internal static void Init()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(StickerSheet.FontFileEnvVar))) return;
        try
        {
            var store = "/nix/store";
            if (!Directory.Exists(store)) return;
            foreach (var dir in Directory.EnumerateDirectories(store, "*-dejavu-fonts-*"))
            {
                var f = Path.Combine(dir, "share", "fonts", "truetype", "DejaVuSans-Bold.ttf");
                if (File.Exists(f)) { Environment.SetEnvironmentVariable(StickerSheet.FontFileEnvVar, f); return; }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
