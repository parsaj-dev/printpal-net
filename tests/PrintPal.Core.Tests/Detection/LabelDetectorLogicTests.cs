using PrintPal.Core.Detection;
using PrintPal.Core.Imaging;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;
using static PrintPal.Core.Tests.FakeScanner;

namespace PrintPal.Core.Tests.Detection;

/// <summary>Ports of the logic tests in tests/test_detect.py, with injected fake barcodes.</summary>
public class LabelDetectorLogicTests
{
    private static LabelDetector With(params Barcode[] b) => new(new FakeScanner(b));
    private static bool Near(PixelBox a, PixelBox b, int tol = 2) =>
        Math.Abs(a.X0 - b.X0) <= tol && Math.Abs(a.Y0 - b.Y0) <= tol && Math.Abs(a.X1 - b.X1) <= tol && Math.Abs(a.Y1 - b.Y1) <= tol;

    // -- geometry ---------------------------------------------------------
    [Fact]
    public void ContentBBox_blank() => Assert.Null(new Mask(10, 10).ContentBBox());

    [Fact]
    public void ContentBBox_tight()
    {
        var m = new Mask(100, 100);
        for (int y = 20; y < 40; y++) for (int x = 30; x < 70; x++) m[x, y] = 1;
        Assert.Equal(new PixelBox(30, 20, 70, 40), m.ContentBBox());
    }

    [Fact]
    public void Overlap_and_union()
    {
        Assert.Equal(25, PixelBox.Overlap(new(0, 0, 10, 10), new(5, 5, 20, 20)));
        Assert.Equal(0, PixelBox.Overlap(new(0, 0, 10, 10), new(20, 20, 30, 30)));
        Assert.Equal(new PixelBox(0, 0, 10, 12), PixelBox.Union(new(0, 0, 5, 5), new(3, 3, 10, 12)));
    }

    [Fact]
    public void ScaleBox_scales_and_clamps()
    {
        Assert.Equal(new PixelBox(15, 30, 45, 60), LabelDetector.ScaleBox(new(10, 20, 30, 40), 200, 300));
        Assert.Equal(new PixelBox(15, 30, 100, 100), LabelDetector.ScaleBox(new(10, 20, 300, 400), 200, 300, 100, 100));
    }

    // -- orientation ------------------------------------------------------
    [Fact]
    public void Dominant_orientation_is_by_area()
    {
        var bcs = new[] { Bc(0, 0, 10, 10, "UP"), Bc(0, 0, 200, 50, "RIGHT") };
        Assert.Equal("RIGHT", LabelDetector.DominantOrientation(bcs));
        Assert.Equal("UP", LabelDetector.DominantOrientation(Array.Empty<Barcode>()));
    }

    [Fact]
    public void RotateUpright_swaps_dims()
    {
        using var img = Blank(100, 40);
        using var r = LabelDetector.RotateUpright(img, "RIGHT");
        Assert.Equal((40, 100), (r.Width, r.Height));
        Assert.Equal((100, 40), (LabelDetector.RotateUpright(img, "UP").Width, 40));
    }

    [Theory]
    [InlineData("UP", 0)]
    [InlineData("RIGHT", 90)]
    [InlineData("DOWN", 180)]
    [InlineData("LEFT", 270)]
    public void Rotation_mapping(string o, int deg) => Assert.Equal(deg, LabelDetector.RotationFor(o));

    [Fact]
    public void OrientationFor_uses_barcodes_inside()
    {
        var bcs = new List<(PixelBox, string)> { (new(10, 10, 110, 40), "DOWN"), (new(500, 500, 600, 530), "LEFT") };
        Assert.Equal("DOWN", LabelDetector.OrientationFor(new(0, 0, 200, 200), bcs));
        Assert.Equal("LEFT", LabelDetector.OrientationFor(new(400, 400, 700, 700), bcs));
        Assert.Equal("UP", LabelDetector.OrientationFor(new(300, 0, 400, 100), bcs));
    }

    // -- regimes ----------------------------------------------------------
    [Fact]
    public void Blank_page_has_no_content_and_is_blank()
    {
        var r = new LabelDetector(new FakeScanner()).FindLabel(Blank(400, 400), 200);
        Assert.Equal(0.0, r.Confidence);
        Assert.Equal("no-content", r.Method);
        Assert.Equal(Kinds.Blank, r.Kind);
    }

    [Fact]
    public void LabelMedia_full_page_label_with_barcode()
    {
        var img = WithBlock(Blank(800, 1200), new(40, 40, 760, 1160));
        var r = With(Bc(100, 500, 400, 80)).FindLabel(img, 200);
        Assert.True(r.IsFullPage);
        Assert.Equal("label-media", r.Method);
        Assert.True(r.Confidence >= 0.85);
        Assert.True(r.Box.X0 >= 0 && r.Box.X1 <= 800);
        Assert.True(r.IsLabel);
    }

    [Fact]
    public void LabelMedia_without_barcode_keeps_whole_page()
    {
        var img = WithBlock(Blank(800, 1200), new(40, 40, 400, 300));
        var r = With().FindLabel(img, 200);
        Assert.True(r.IsFullPage);
        Assert.Equal("label-media-no-barcode", r.Method);
        Assert.Equal(new PixelBox(0, 0, 800, 1200), r.Box);
        Assert.True(r.Confidence < 0.6);
        Assert.Equal(0.4, r.Confidence);
        Assert.Contains("No barcode found on this label -- printing the whole page.", r.Warnings);
    }

    private static SKBitmap Sheet()
    {
        var img = Blank(1700, 2200);
        WithBlock(img, new(300, 120, 1400, 780));     // label block
        WithBlock(img, new(250, 1200, 1450, 2050));   // instructions
        return img;
    }

    [Fact]
    public void DocumentMedia_barcode_block_excludes_instructions()
    {
        var r = With(Bc(500, 300, 500, 120)).FindLabel(Sheet(), 200);
        Assert.False(r.IsFullPage);
        Assert.Equal("barcode-block", r.Method);
        Assert.True(r.Box.Y1 < 1000, $"crop reached into instructions: {r.Box}");
        Assert.True(r.Box.Y0 < 300 && r.Box.X1 > 1000);
        Assert.Equal(0.9, r.Confidence);
        Assert.Equal(1, r.BarcodesOut);
    }

    [Fact]
    public void DocumentMedia_far_apart_barcodes_are_unioned()
    {
        var img = Blank(1700, 2200);
        WithBlock(img, new(200, 150, 700, 800));
        WithBlock(img, new(1000, 150, 1500, 800));
        var r = With(Bc(250, 300, 300, 100), Bc(1050, 300, 300, 100)).FindLabel(img, 200);
        Assert.True(r.Box.X0 < 300 && r.Box.X1 > 1400, $"union failed: {r.Box}");
    }

    [Fact]
    public void DocumentMedia_no_barcode_falls_back_low_confidence()
    {
        var r = With().FindLabel(Sheet(), 200);
        Assert.True(r.Confidence <= 0.4);
        Assert.Equal(0.3, r.Confidence);
        Assert.Equal("largest-block", r.Method);
        Assert.NotEmpty(r.Warnings);
    }

    [Theory]
    [InlineData("RIGHT")]
    [InlineData("LEFT")]
    [InlineData("DOWN")]
    public void Orientation_is_applied_to_the_crop(string o)
    {
        var img = WithBlock(Blank(800, 1200), new(40, 40, 760, 1160));
        var r = With(Bc(100, 500, 400, 80, o)).FindLabel(img, 200);
        Assert.Equal(o, r.Orientation);
        if (o == "DOWN") Assert.True(r.Image.Height > r.Image.Width);
        else Assert.True(r.Image.Width > r.Image.Height);
    }

    // -- kind -------------------------------------------------------------
    [Fact]
    public void Kind_document_with_barcode_is_label()
    {
        var img = WithBlock(Blank(1700, 2200), new(300, 120, 1400, 780));
        Assert.Equal(Kinds.Label, With(Bc(500, 300, 500, 120)).FindLabel(img, 200).Kind);
    }

    [Fact]
    public void Kind_document_without_barcode_is_document()
    {
        var img = WithBlock(Blank(1700, 2200), new(250, 200, 1450, 1400));
        var r = With().FindLabel(img, 200);
        Assert.Equal(Kinds.Document, r.Kind);
        Assert.False(r.IsLabel);
    }

    // -- grow aligned -----------------------------------------------------
    [Fact]
    public void Stacked_label_blocks_reattach()
    {
        var img = Blank(1700, 2200);
        WithBlock(img, new(300, 150, 1400, 400));
        WithBlock(img, new(300, 520, 1400, 820));
        WithBlock(img, new(300, 1300, 1400, 2050));
        var r = With(Bc(500, 600, 500, 120)).FindLabel(img, 200);
        Assert.True(r.Box.Y0 < 400, $"top block not reattached: {r.Box}");
        Assert.True(r.Box.Y1 < 1000, $"instructions leaked into crop: {r.Box}");
    }

    [Fact]
    public void Offset_column_is_not_grabbed()
    {
        var img = Blank(1700, 2200);
        WithBlock(img, new(200, 300, 700, 700));
        WithBlock(img, new(820, 300, 1500, 700));
        var r = With(Bc(300, 400, 300, 120)).FindLabel(img, 200);
        Assert.True(r.Box.X1 < 800, $"grabbed the neighbouring column: {r.Box}");
    }

    [Fact]
    public void Full_width_block_below_is_not_joined()
    {
        var img = Blank(1653, 2339);
        WithBlock(img, new(960, 300, 1450, 1050));
        WithBlock(img, new(230, 150, 760, 980));
        WithBlock(img, new(0, 1150, 1653, 1570));
        var r = With(Bc(1005, 305, 400, 120)).FindLabel(img, 200, 0);
        Assert.True(Near(r.Box, new(960, 300, 1450, 1050)), r.Box.ToString());
        Assert.Contains(r.Candidates, c => Near(c, new(0, 1150, 1653, 1570)));
        Assert.Contains(new PixelBox(0, 0, 1653, 2339), r.Candidates);
    }

    // -- payloads ---------------------------------------------------------
    [Fact]
    public void Decoded_data_is_captured()
    {
        var img = WithBlock(Blank(800, 1200), new(40, 40, 760, 1160));
        var r = With(Bc(100, 500, 400, 80, data: "1Z12345")).FindLabel(img, 200);
        Assert.Equal(new[] { "1Z12345" }, r.BarcodeData);
        Assert.Equal(new[] { "CODE128" }, r.BarcodeTypes);
    }

    [Fact]
    public void Payloads_dedupe_and_trim()
    {
        var bcs = new[] { Bc(0, 0, 10, 10, data: "ABC"), Bc(0, 0, 10, 10, data: "ABC"), Bc(0, 0, 10, 10, data: " XYZ "), Bc(0, 0, 1, 1, data: "") };
        Assert.Equal(new[] { "ABC", "XYZ" }, LabelDetector.BarcodePayloads(bcs));
    }

    // -- n-up helpers -----------------------------------------------------
    [Fact]
    public void Cluster1D_splits_on_gap()
    {
        var c = LabelDetector.Cluster1D(new double[] { 10, 20, 900, 910 }, 100);
        Assert.Equal(2, c.Count);
        Assert.Equal(new double[] { 10, 20 }, c[0]);
        Assert.Equal(new double[] { 900, 910 }, c[1]);
        Assert.Single(LabelDetector.Cluster1D(new double[] { 10, 30, 50 }, 100));
    }

    [Fact]
    public void WidestZeroMid()
    {
        var prof = Enumerable.Repeat(1, 1000).ToArray();
        for (int i = 400; i < 500; i++) prof[i] = 0;
        Assert.Equal(450, LabelDetector.WidestZeroMid(prof, 300, 700, 50));
        Assert.Null(LabelDetector.WidestZeroMid(prof, 300, 700, 200));
    }

    [Fact]
    public void AxisBounds_two_columns()
    {
        var prof = Enumerable.Repeat(1, 1600).ToArray();
        for (int i = 780; i < 820; i++) prof[i] = 0;
        var b = LabelDetector.AxisBounds(new[] { 400.0, 1200.0 }, prof, 200, 1600);
        Assert.Equal(0, b[0]); Assert.Equal(1600, b[^1]);
        Assert.Contains(b, v => v >= 790 && v <= 810);
    }

    [Fact]
    public void AxisBounds_single_cluster_does_not_split()
    {
        var prof = Enumerable.Repeat(1, 1600).ToArray();
        Assert.Equal(new[] { 0, 1600 }, LabelDetector.AxisBounds(new[] { 400.0, 500.0 }, prof, 200, 1600));
    }

    [Fact]
    public void FindLabels_splits_a_fake_two_up_page()
    {
        var img = Blank(1700, 1300);
        WithBlock(img, new(40, 50, 800, 1250));
        WithBlock(img, new(900, 50, 1660, 1250));
        var d = With(Bc(100, 500, 400, 80, data: "A"), Bc(960, 500, 400, 80, data: "B"));
        var rs = d.FindLabels(img, 200);
        Assert.Equal(2, rs.Count);
        Assert.Equal(new[] { "A" }, rs[0].BarcodeData);
        Assert.Equal(new[] { "B" }, rs[1].BarcodeData);
        Assert.True(rs[1].Box.X0 >= 850, rs[1].Box.ToString()); // back in page coordinates
        Assert.False(d.FindLabels(img, 200, splitNup: false).Count == 2);
    }

    [Fact]
    public void FindLabels_does_not_split_one_label_with_two_barcodes()
    {
        // A 4x6 label with a reference code up top and a tracking code below a rule: not N-up.
        var img = Blank(1700, 2200);
        WithBlock(img, new(100, 100, 900, 700));
        WithBlock(img, new(100, 760, 900, 1300));
        var d = With(Bc(150, 200, 400, 100), Bc(150, 900, 400, 100));
        Assert.Single(d.FindLabels(img, 200));
    }

    // -- retail barcodes --------------------------------------------------
    [Fact]
    public void Document_media_skips_retail_fallback()
    {
        var fake = new FakeScanner(fb => fb ? new[] { Bc(400, 400, 300, 90, type: "EAN13") } : Array.Empty<Barcode>());
        var img = WithBlock(Blank(1700, 2200), new(250, 200, 1450, 1400));
        var r = new LabelDetector(fake).FindLabels(img, 200)[0];
        Assert.Equal(Kinds.Document, r.Kind);
        Assert.All(fake.Calls, c => Assert.False(c));
    }

    [Fact]
    public void Label_media_still_uses_fallback()
    {
        var fake = new FakeScanner(fb => fb ? new[] { Bc(400, 400, 300, 90, type: "EAN13") } : Array.Empty<Barcode>());
        var img = WithBlock(Blank(800, 1200), new(40, 40, 760, 1160));
        var r = new LabelDetector(fake).FindLabels(img, 200)[0];
        Assert.Equal(Kinds.Label, r.Kind);
        Assert.Equal(1, r.BarcodesIn);
        Assert.Contains(true, fake.Calls);
    }

    [Fact]
    public void Upscale_retry_runs_on_document_media_and_rescales_rects()
    {
        // first scan (page) finds nothing; the 1.5x retry (3x4 page size ratio) finds a barcode
        int n = 0;
        var fake = new FakeScanner(_ => ++n == 1 ? Array.Empty<Barcode>() : new[] { Bc(750, 450, 750, 180) });
        var img = WithBlock(Blank(1700, 2200), new(300, 120, 1400, 780));
        var r = new LabelDetector(fake).FindLabel(img, 200);
        Assert.Equal(1, r.BarcodesIn);
        Assert.Equal(new PixelBox(500, 300, 1000, 420), r.BarcodeBoxes[0].Box);
        Assert.Equal(Kinds.Label, r.Kind);
        Assert.True(n >= 3); // page scan, upscaled scan, honest re-scan of the crop
    }
}
