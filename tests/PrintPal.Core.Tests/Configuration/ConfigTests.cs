using PrintPal.Core.Configuration;

namespace PrintPal.Core.Tests.Configuration;

public class ConfigTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ConfigStore _store;
    public ConfigTests() => _store = new ConfigStore(_dir.Path);
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Creates_default_on_first_load()
    {
        var cfg = _store.Load();
        Assert.True(File.Exists(_store.FilePath));
        Assert.Equal("Label Printer", cfg.Printer);
        Assert.Equal(200, cfg.DetectDpi);
        Assert.Equal(300, cfg.PrintDpi);
        Assert.Equal("TAG", cfg.StickerPrefix);
        Assert.True(cfg.StickerCutGuides);
    }

    [Fact]
    public void Roundtrip()
    {
        _store.Save(new AppConfig { Printer = "Test Printer", MediaSize = "2.25x4", DetectDpi = 150, PrintDpi = 400,
            CropMarginInches = 0.1, Copies = 3, AutoPrint = true, StickerPrefix = "Shop \"A\"", StickerCutGuides = false });
        var l = _store.Load();
        Assert.Equal("Test Printer", l.Printer);
        Assert.Equal("2.25x4", l.MediaSize);
        Assert.Equal(150, l.DetectDpi);
        Assert.Equal(400, l.PrintDpi);
        Assert.Equal(3, l.Copies);
        Assert.True(l.AutoPrint);
        Assert.Equal("Shop \"A\"", l.StickerPrefix);
        Assert.False(l.StickerCutGuides);
    }

    [Fact]
    public void Dpi_alias()
    {
        var cfg = new AppConfig { Dpi = 175 };
        Assert.Equal(175, cfg.DetectDpi);
        Assert.Equal(175, cfg.Dpi);
    }

    [Fact]
    public void Reads_legacy_dpi_key()
    {
        File.WriteAllText(_store.FilePath, "printer = \"X\"\ndpi = 175\n");
        Assert.Equal(175, _store.Load().DetectDpi);
    }

    [Fact]
    public void Clamps_out_of_range()
    {
        var cfg = new AppConfig { DetectDpi = 5, PrintDpi = 99, Copies = 999, CropMarginInches = 9.0 }.Clamped();
        Assert.True(cfg.DetectDpi >= 100);
        Assert.True(cfg.PrintDpi >= cfg.DetectDpi);
        Assert.True(cfg.Copies <= 99);
        Assert.True(cfg.CropMarginInches <= 0.5);
    }

    [Fact]
    public void Tolerates_garbage_file()
    {
        File.WriteAllText(_store.FilePath, "this is not = valid toml {{{");
        var cfg = _store.Load();
        Assert.False(string.IsNullOrEmpty(cfg.Printer));
    }

    [Fact]
    public void Bad_value_types_fall_back_to_defaults()
    {
        File.WriteAllText(_store.FilePath, "copies = \"lots\"\nprint_dpi = [1,2]\nauto_print = \"yes\"\nscale_percent = \"x\"\n");
        var cfg = _store.Load();
        Assert.Equal(1, cfg.Copies);
        Assert.Equal(300, cfg.PrintDpi);
        Assert.True(cfg.AutoPrint);
        Assert.Equal(100.0, cfg.ScalePercent);
    }

    [Fact]
    public void Printer_name_with_special_chars()
    {
        _store.Save(new AppConfig { Printer = "HP \"Office\" \\ Jet" });
        Assert.Equal("HP \"Office\" \\ Jet", _store.Load().Printer);
        _store.Save(new AppConfig { Printer = @"\\server\share" });
        Assert.Equal(@"\\server\share", _store.Load().Printer);
    }

    [Fact]
    public void New_settings_roundtrip()
    {
        _store.Save(new AppConfig { SmartRouting = true, RunInBackground = false, LearnCrops = false });
        var l = _store.Load();
        Assert.True(l.SmartRouting);
        Assert.False(l.RunInBackground);
        Assert.False(l.LearnCrops);
    }

    [Fact]
    public void New_settings_default_for_old_files()
    {
        File.WriteAllText(_store.FilePath, "printer = \"X\"\n");
        var l = _store.Load();
        Assert.False(l.SmartRouting);
        Assert.True(l.RunInBackground);
        Assert.True(l.LearnCrops);
    }

    [Fact]
    public void Layout_settings_roundtrip()
    {
        _store.Save(new AppConfig { ScaleMode = "size", ScaleWidthIn = 3.5, ScaleHeightIn = 5.0, ScaleKeepAspect = false,
            Position = "top-left", OffsetXIn = 0.1, OffsetYIn = -0.2, ScalePercent = 90 });
        var b = _store.Load();
        Assert.Equal(("size", 3.5, 5.0), (b.ScaleMode, b.ScaleWidthIn, b.ScaleHeightIn));
        Assert.False(b.ScaleKeepAspect);
        Assert.Equal("top-left", b.Position);
        Assert.Equal((0.1, -0.2, 90.0), (b.OffsetXIn, b.OffsetYIn, b.ScalePercent));
    }

    [Fact]
    public void Layout_settings_bad_values_fall_back()
    {
        var cfg = new AppConfig { ScaleMode = "huge", Position = "nowhere", ScalePercent = 5000 }.Clamped();
        Assert.Equal("fit", cfg.ScaleMode);
        Assert.Equal("center", cfg.Position);
        Assert.Equal(400, cfg.ScalePercent);
    }

    [Fact]
    public void Default_directory_ends_in_PrintPal() =>
        Assert.EndsWith("PrintPal", ConfigStore.DefaultDirectory);
}
