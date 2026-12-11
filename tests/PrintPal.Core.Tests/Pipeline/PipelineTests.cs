using PrintPal.Core.Detection;
using PrintPal.Core.Imaging;
using PrintPal.Core.Pipeline;
using SkiaSharp;
using static PrintPal.Core.Tests.FakeScanner;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Core.Tests.Pipeline;

public class PipelineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pp-pipe").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly PipelineOptions Opts = new();
    private static LabelPipeline Fake(params Barcode[] b) => new(new FakeScanner(b));

    private string SavePng(SKBitmap b, string name, int? dpi = null)
    {
        var p = Path.Combine(_dir, name);
        if (dpi != null) File.WriteAllBytes(p, Imaging.RasterizerTests.PngWithDpi(b, dpi.Value));
        else using (var d = SKImage.FromBitmap(b).Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(p, d.ToArray());
        return p;
    }

    private string LabelPng(string name = "label.png", int w = 800, int h = 1200)
    {
        using var b = WithBlock(Blank(w, h), new(40, 40, w - 40, h - 40));
        return SavePng(b, name);
    }

    [Fact]
    public void Process_image_file()
    {
        var labs = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng(), Opts);
        var lab = Assert.Single(labs);
        Assert.True(lab.IsPrintable);
        Assert.Equal(1, lab.PageCount);
        Assert.Equal(0, lab.PageIndex);
    }

    [Fact]
    public void Manual_rotation_changes_preview()
    {
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng(), Opts)[0];
        var before = (lab.PreviewImage.Width, lab.PreviewImage.Height);
        lab.RotateCw();
        Assert.Equal((before.Height, before.Width), (lab.PreviewImage.Width, lab.PreviewImage.Height));
        Assert.Equal(90, lab.ManualRotation);
        lab.RotateCcw();
        Assert.Equal(0, lab.ManualRotation);
        lab.RotateCcw();
        Assert.Equal(270, lab.ManualRotation);
    }

    [Fact]
    public void Render_print_image_for_image_source_is_cached()
    {
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng(), Opts)[0];
        var printed = lab.RenderPrintImage(Opts);
        Assert.True(printed.Width > 0 && printed.Height > 0);
        Assert.Same(printed, lab.RenderPrintImage(Opts));
        Assert.Equal(lab.Result.DetectDpi, lab.PrintDpi(Opts));
    }

    [Fact]
    public void Render_print_image_applies_rotation()
    {
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng(), Opts)[0];
        var upright = lab.RenderPrintImage(Opts);
        lab.RotateCw();
        var rotated = lab.RenderPrintImage(Opts);
        Assert.Equal((upright.Height, upright.Width), (rotated.Width, rotated.Height));
    }

    [Fact]
    public void Image_dpi_metadata_drives_dimensions()
    {
        using var b = WithBlock(Blank(1200, 1800), new(60, 60, 1140, 1740));
        var p = SavePng(b, "l300.png", 300);
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(p, Opts)[0];
        Assert.Equal(300, lab.Result.DetectDpi);
        Assert.Equal(4, (int)Math.Round(lab.PreviewImage.Width / 300.0));
        Assert.Equal(6, (int)Math.Round(lab.PreviewImage.Height / 300.0));
    }

    [Fact]
    public void Image_without_dpi_uses_default()
    {
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng(), Opts)[0];
        Assert.Equal(Rasterizer.DefaultImageDpi, lab.Result.DetectDpi);
    }

    [Fact]
    public void Packing_slip_is_not_counted_as_label()
    {
        using var b = WithBlock(Blank(1700, 2200), new(250, 200, 1450, 1400));
        var p = SavePng(b, "slip.png", 200);
        var lab = Fake().ProcessFile(p, Opts)[0];
        Assert.True(lab.IsPrintable);
        Assert.False(lab.IsLabel);
        Assert.Equal(Kinds.Document, lab.Kind);
    }

    [Fact]
    public void Full_page_render_is_the_whole_source()
    {
        var lab = Fake().ProcessFile(LabelPng("big.png", 1700, 2200), Opts)[0];
        var full = lab.RenderPrintImage(Opts, fullPage: true);
        Assert.Equal((1700, 2200), (full.Width, full.Height));
        Assert.Same(full, lab.RenderPrintImage(Opts, fullPage: true));
        lab.RotateCw();
        var turned = lab.RenderPrintImage(Opts, fullPage: true);
        Assert.Equal((2200, 1700), (turned.Width, turned.Height));
    }

    [Fact]
    public void ApplyBox_recrops_and_resets_then_restores()
    {
        var lab = Fake(Bc(100, 500, 400, 80)).ProcessFile(LabelPng("page.png", 1700, 2200), Opts)[0];
        var autoBox = lab.Result.Box;
        using var page = lab.PageImage();
        lab.RotateCw();
        lab.ApplyBox(new PixelBox(50, 60, 850, 1260), page, marginPx: 10);
        Assert.Equal(new PixelBox(40, 50, 860, 1270), lab.Result.Box);
        Assert.Equal((820, 1220), (lab.PreviewImage.Width, lab.PreviewImage.Height));
        Assert.Equal("manual", lab.Result.Method);
        Assert.Equal(0, lab.ManualRotation);
        Assert.Throws<ArgumentException>(() => lab.ApplyBox(new PixelBox(5, 5, 6, 6), page));
        lab.RestoreAuto();
        Assert.Equal(autoBox, lab.Result.Box);
    }

    [Fact]
    public void Real_scanner_end_to_end_on_a_png_letter_page()
    {
        using var page = Blank(1700, 2200);
        using (var l = Label4x6()) Place(page, l, 100, 100);
        Instructions(page, 100, 1560, 1400, 9);
        var p = SavePng(page, "letter.png", 200);
        var lab = new LabelPipeline().ProcessFile(p, Opts).Single();
        Assert.True(lab.IsLabel);
        Assert.True(lab.Result.Box.Y1 < 1500);
        Assert.Equal(new[] { "1Z999AA1012" }, lab.Result.BarcodeData);
    }

    // -- PDF ------------------------------------------------------------------

    private string LabelOnLetterPdf(string name = "sheet.pdf", string tracking = "1Z999AA1012")
    {
        var p = Path.Combine(_dir, name);
        MakePdf(p, 1700, 2200, c =>
        {
            c.Translate(100, 100);
            DrawLabel(c, tracking);
            c.Translate(0, 1460);
            TextRows(c, 0, 0, 1400, 9, 26, 22, 99);
        });
        return p;
    }

    [Fact]
    public void Pdf_page_count_and_size()
    {
        var p = LabelOnLetterPdf();
        Assert.Equal(1, Rasterizer.PageCount(p));
        var (w, h) = Rasterizer.PageSizeInches(p);
        Assert.Equal(8.5, w, 0.01);   // 1700/200
        Assert.Equal(11.0, h, 0.01);
        using var img = Rasterizer.RasterizePdf(p, 200);
        Assert.InRange(img.Width, 1699, 1701);
        Assert.InRange(img.Height, 2199, 2201);
        Assert.Throws<ArgumentException>(() => Rasterizer.RasterizePdf(p, 200, page: 5));
    }

    [Fact]
    public void Process_pdf_letter_sheet_crops_label_and_renders_at_print_dpi()
    {
        var p = LabelOnLetterPdf();
        var lab = new LabelPipeline().ProcessFile(p, Opts).Single();
        Assert.True(lab.IsLabel);
        Assert.Equal(new[] { "1Z999AA1012" }, lab.Result.BarcodeData);
        Assert.True(lab.Result.Box.Y1 < 1500, lab.Result.Box.ToString());
        Assert.True(lab.Result.Box.X1 < 1000, lab.Result.Box.ToString());

        Assert.Equal(300, lab.PrintDpi(Opts));
        var print = lab.RenderPrintImage(Opts);
        // region render is the box scaled to 300 dpi (within rounding)
        Assert.InRange(print.Width, lab.Result.Box.Width * 1.5 - 3, lab.Result.Box.Width * 1.5 + 3);
        Assert.InRange(print.Height, lab.Result.Box.Height * 1.5 - 3, lab.Result.Box.Height * 1.5 + 3);
        var again = new ZXingBarcodeScanner().Scan(GrayImage.FromBitmap(print), true);
        Assert.Equal("1Z999AA1012", Assert.Single(again).Data);

        var page = lab.RenderPrintImage(Opts, fullPage: true);
        Assert.InRange(page.Width, 2549, 2551);
    }

    [Fact]
    public void Multi_page_pdf_yields_labels_and_slip()
    {
        var p = Path.Combine(_dir, "multi.pdf");
        MakePdf(p, 1700, 2200,
            c => { c.Translate(100, 100); DrawLabel(c, "1Z999AA1012"); },
            c => TextRows(c, 150, 200, 1400, 30, 26, 22, 5),
            c => { c.Translate(100, 100); DrawLabel(c, "1Z999BB2023"); });
        var labs = new LabelPipeline().ProcessFile(p, Opts);
        Assert.Equal(3, labs.Count);
        Assert.Equal(new[] { 0, 1, 2 }, labs.Select(l => l.PageIndex));
        Assert.All(labs, l => Assert.Equal(3, l.PageCount));
        Assert.Equal(new[] { Kinds.Label, Kinds.Document, Kinds.Label }, labs.Select(l => l.Kind));
    }

    [Fact]
    public void Pdf_two_up_page_splits_with_region_indexes()
    {
        var p = Path.Combine(_dir, "twoup.pdf");
        MakePdf(p, 1700, 2200, c =>
        {
            c.Save(); c.Translate(30, 100); DrawLabel(c, "1Z999AA1012"); c.Restore();
            c.Save(); c.Translate(870, 100); DrawLabel(c, "1Z999BB2023"); c.Restore();
        });
        var labs = new LabelPipeline().ProcessFile(p, Opts);
        Assert.Equal(2, labs.Count);
        Assert.Equal(new[] { 0, 1 }, labs.Select(l => l.RegionIndex));
        Assert.All(labs, l => Assert.Equal(2, l.RegionCount));
        var second = labs[1].RenderPrintImage(Opts);
        Assert.Equal("1Z999BB2023", Assert.Single(new ZXingBarcodeScanner().Scan(GrayImage.FromBitmap(second), true)).Data);
    }

    [Fact]
    public void Blank_pdf_returns_blank_pages_so_the_caller_can_explain()
    {
        var p = Path.Combine(_dir, "blank.pdf");
        MakePdf(p, 1700, 2200, c => { });
        var labs = new LabelPipeline().ProcessFile(p, Opts);
        var lab = Assert.Single(labs);
        Assert.False(lab.IsPrintable);
        Assert.Equal(Kinds.Blank, lab.Kind);
    }

    [Fact]
    public void Pdf_with_more_than_max_pages_is_capped_with_a_warning()
    {
        var p = Path.Combine(_dir, "many.pdf");
        MakePdf(p, 850, 1100, Enumerable.Repeat<Action<SKCanvas>>(c => { }, LabelPipeline.MaxPages + 2).ToArray());
        var labs = new LabelPipeline().ProcessFile(p, new PipelineOptions { DetectDpi = 100 });
        Assert.Equal(LabelPipeline.MaxPages, labs.Count);
        Assert.All(labs, l => Assert.Contains(l.Warnings, w => w.Contains("only the first 50 were scanned")));
    }

    [Fact]
    public void Progress_is_reported_per_page()
    {
        var p = Path.Combine(_dir, "two.pdf");
        MakePdf(p, 850, 1100, c => { }, c => { });
        var msgs = new List<(string, int, int)>();
        new LabelPipeline().ProcessFile(p, new PipelineOptions { DetectDpi = 100 }, (m, i, n) => msgs.Add((m, i, n)));
        Assert.Equal(2, msgs.Count);
        Assert.Equal(("Finding label on page 2…", 1, 2), msgs[1]);
    }

    [Fact]
    public void Rotate90_pdf_region_render_matches_the_rotated_page()
    {
        // A portrait Letter sheet carrying /Rotate 90: PDFium shows it landscape. The detection box
        // (in rotated-page pixels) must render the same content from the region render.
        var src = LabelOnLetterPdf("unrotated.pdf");
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(src));
        int i = text.IndexOf("/Type /Page\n", StringComparison.Ordinal);
        Assert.True(i >= 0, "page object not found in Skia PDF");
        text = text.Insert(i, "/Rotate 90\n");
        var p = Path.Combine(_dir, "rot.pdf");
        File.WriteAllBytes(p, System.Text.Encoding.Latin1.GetBytes(text));

        var (w, h) = Rasterizer.PageSizeInches(p);
        Assert.True(w > h, $"expected landscape, got {w}x{h}");
        var lab = new LabelPipeline().ProcessFile(p, Opts).Single();
        Assert.True(lab.IsLabel);
        Assert.Equal(new[] { "1Z999AA1012" }, lab.Result.BarcodeData);
        var print = lab.RenderPrintImage(Opts);
        var again = new ZXingBarcodeScanner().Scan(GrayImage.FromBitmap(print), true);
        Assert.Equal("UP", Assert.Single(again).Orientation);
        Assert.Equal("1Z999AA1012", again[0].Data);
    }
}
