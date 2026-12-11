using PrintPal.Core.Detection;
using PrintPal.Core.Imaging;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Core.Tests.Detection;

/// <summary>Real CODE_128 barcodes through ZXing: scanner behaviour and end-to-end detection on synthetic pages.</summary>
public class ZXingScannerTests
{
    private const string Track = "1Z999AA1012";
    private static readonly ZXingBarcodeScanner Scanner = new();
    private static readonly LabelDetector Detector = new();

    private static GrayImage G(SKBitmap b) => GrayImage.FromBitmap(b);

    [Fact]
    public void Decodes_an_upright_code128_with_a_sensible_box()
    {
        using var label = Label4x6(Track);
        var found = Scanner.Scan(G(label), true);
        var bc = Assert.Single(found);
        Assert.Equal(Track, bc.Data);
        Assert.Equal("CODE128", bc.Type);
        Assert.Equal("UP", bc.Orientation);
        // drawn at y 660..920, x centred; the estimated box should be near that
        Assert.InRange(bc.Rect.Y0, 640, 700);
        Assert.InRange(bc.Rect.Y1, 880, 940);
        float bw = Code128Width(Track, 3f);
        float left = (800 - bw) / 2 + 10 * 3; // quiet zone is 10 modules
        Assert.InRange(bc.Rect.X0, left - 15, left + 15);
        Assert.InRange(bc.Rect.Width, bw - 90 - 30, bw - 60 + 30);
    }

    [Theory]
    [InlineData(0, "UP")]
    [InlineData(90, "RIGHT")]   // rotated clockwise: the code now reads top to bottom
    [InlineData(180, "DOWN")]
    [InlineData(270, "LEFT")]
    public void Orientation_follows_the_reading_direction(int cwDegrees, string expected)
    {
        using var label = Label4x6(Track);
        using var turned = BitmapOps.RotateCw(label, cwDegrees);
        var bc = Assert.Single(Scanner.Scan(G(turned), true));
        Assert.Equal(expected, bc.Orientation);
        Assert.Equal(Track, bc.Data);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Rotated_label_on_a_letter_page_comes_out_upright(int cwDegrees)
    {
        using var label = Label4x6(Track);
        using var turned = BitmapOps.RotateCw(label, cwDegrees);
        using var page = Blank(1700, 2200);
        Place(page, turned, 100, 100);
        Instructions(page, 100, 1650, 1400, 8);

        var r = Detector.FindLabel(page, Dpi);
        Assert.Equal(Kinds.Label, r.Kind);
        Assert.Equal(cwDegrees == 90 ? "RIGHT" : cwDegrees == 180 ? "DOWN" : "LEFT", r.Orientation);
        // upright result is portrait 4x6 again and its barcode re-decodes as UP
        Assert.True(r.Image.Height > r.Image.Width, $"{r.Image.Width}x{r.Image.Height}");
        var again = Assert.Single(Scanner.Scan(G(r.Image), true));
        Assert.Equal("UP", again.Orientation);
        Assert.Equal(Track, again.Data);
    }

    [Fact]
    public void Letter_page_label_is_cropped_and_instructions_are_excluded()
    {
        using var page = Blank(1700, 2200);
        using (var label = Label4x6(Track)) Place(page, label, 100, 100);
        Instructions(page, 100, 1560, 1400, 9);   // 1.3in of whitespace below the label

        var r = Detector.FindLabel(page, Dpi);
        Assert.Equal(Kinds.Label, r.Kind);
        Assert.Equal("barcode-block", r.Method);
        Assert.False(r.IsFullPage);
        Assert.Equal(new[] { Track }, r.BarcodeData);
        Assert.True(r.Confidence >= 0.85, r.Confidence.ToString());
        Assert.Equal(1, r.BarcodesIn); Assert.Equal(1, r.BarcodesOut);
        // contains every label mark (band at y=124.., footer to ~1290), excludes instructions (y >= 1560)
        Assert.True(r.Box.X0 <= 124 && r.Box.X1 >= 876, r.Box.ToString());
        Assert.True(r.Box.Y0 <= 124 && r.Box.Y1 >= 1280, r.Box.ToString());
        Assert.True(r.Box.Y1 < 1500, $"instructions leaked into crop: {r.Box}");
        Assert.True(r.Box.X1 < 1000 && r.Box.X0 > 50);
    }

    [Fact]
    public void Letter_page_with_bordered_label_is_cropped()
    {
        using var page = Blank(1700, 2200);
        using (var label = Label4x6(Track, border: true)) Place(page, label, 450, 100);
        Instructions(page, 100, 1560, 1400, 9);
        var r = Detector.FindLabel(page, Dpi, 0);
        Assert.True(Math.Abs(r.Box.X0 - 450) <= 3 && Math.Abs(r.Box.Y0 - 100) <= 3 && Math.Abs(r.Box.X1 - 1250) <= 3 && Math.Abs(r.Box.Y1 - 1300) <= 3, r.Box.ToString());
    }

    [Fact]
    public void Two_up_page_splits_into_two_labels()
    {
        using var page = Blank(1700, 2200);
        using (var a = Label4x6("1Z999AA1012")) Place(page, a, 30, 100);
        using (var b = Label4x6("1Z999BB2023")) Place(page, b, 870, 100);
        var rs = Detector.FindLabels(page, Dpi);
        Assert.Equal(2, rs.Count);
        Assert.All(rs, r => Assert.Equal(Kinds.Label, r.Kind));
        Assert.Equal(new[] { "1Z999AA1012" }, rs[0].BarcodeData);
        Assert.Equal(new[] { "1Z999BB2023" }, rs[1].BarcodeData);
        Assert.True(rs[0].Box.X1 < 850 && rs[1].Box.X0 > 850, $"{rs[0].Box} {rs[1].Box}");
        Assert.All(rs, r => Assert.InRange(r.Box.Width, 780, 840));
        Assert.All(rs, r => Assert.True(r.Image.Height > r.Image.Width));
    }

    [Fact]
    public void Two_up_page_of_identical_labels_still_splits()
    {
        using var page = Blank(1700, 2200);
        using (var a = Label4x6(Track)) { Place(page, a, 30, 100); Place(page, a, 870, 100); }
        Assert.Equal(2, Detector.FindLabels(page, Dpi).Count);
    }

    [Fact]
    public void Four_up_page_splits_into_four()
    {
        using var page = Blank(1700, 2600);
        using (var a = Label4x6("1Z999AA1012"))
        using (var b = Label4x6("1Z999BB2023"))
        using (var c = Label4x6("1Z999CC3034"))
        using (var d = Label4x6("1Z999DD4045"))
        {
            Place(page, a, 30, 40); Place(page, b, 870, 40);
            Place(page, c, 30, 1340); Place(page, d, 870, 1340);
        }
        Assert.Equal(4, Detector.FindLabels(page, Dpi).Count);
    }

    [Fact]
    public void Blank_page_is_blank()
    {
        using var page = Blank(1700, 2200);
        var rs = Detector.FindLabels(page, Dpi);
        Assert.Equal(Kinds.Blank, Assert.Single(rs).Kind);
    }

    [Fact]
    public void Letter_page_with_text_but_no_barcode_is_a_document()
    {
        using var page = Blank(1700, 2200);
        Instructions(page, 150, 200, 1400, 30);
        var r = Assert.Single(Detector.FindLabels(page, Dpi));
        Assert.Equal(Kinds.Document, r.Kind);
        Assert.False(r.IsLabel);
        Assert.Equal(0, r.BarcodesIn);
        Assert.Equal(0.3, r.Confidence);
    }

    [Fact]
    public void Bare_label_media_page_is_a_full_page_label()
    {
        using var label = Label4x6(Track);
        var r = Detector.FindLabel(label, Dpi);
        Assert.Equal("label-media", r.Method);
        Assert.True(r.IsFullPage);
        Assert.Equal(0.92, r.Confidence);
        Assert.Equal(new[] { Track }, r.BarcodeData);
    }

    [Fact]
    public void Several_barcodes_are_all_found()
    {
        using var page = Blank(800, 1200);
        using (var c = new SKCanvas(page))
        {
            DrawCode128(c, "1Z999AA1012", 100, 100, 3, 200);
            DrawCode128(c, "ABC12345", 100, 500, 3, 200);
            DrawCode128(c, "ABC12345", 100, 900, 3, 200);   // duplicate payload must not be dropped
        }
        var found = Scanner.Scan(G(page), true);
        Assert.Equal(3, found.Count);
        Assert.Equal(2, found.Count(f => f.Data == "ABC12345"));
    }

    [Fact]
    public void Qr_code_is_read_with_a_box_around_it()
    {
        var qr = new ZXing.QrCode.QRCodeWriter().encode("HELLO-QR-1234", ZXing.BarcodeFormat.QR_CODE, 0, 0);
        using var page = Blank(600, 600);
        using (var c = new SKCanvas(page))
        using (var p = new SKPaint { Color = SKColors.Black })
            for (int y = 0; y < qr.Height; y++)
                for (int x = 0; x < qr.Width; x++)
                    if (qr[x, y]) c.DrawRect(200 + x * 6, 150 + y * 6, 6, 6, p);
        var bc = Assert.Single(Scanner.Scan(G(page), true));
        Assert.Equal("QRCODE", bc.Type);
        Assert.Equal("HELLO-QR-1234", bc.Data);
        var cx = (bc.Rect.X0 + bc.Rect.X1) / 2; var cy = (bc.Rect.Y0 + bc.Rect.Y1) / 2;
        Assert.InRange(cx, 200 + qr.Width * 3 - 40, 200 + qr.Width * 3 + 40);
        Assert.InRange(cy, 150 + qr.Height * 3 - 40, 150 + qr.Height * 3 + 40);
    }
}
