using PrintPal.Core.Layout;
using SkiaSharp;

namespace PrintPal.Core.Tests.Layout;

public class LayoutTests
{
    private const int PW = 1200, PH = 1800; // a 4x6 page at 300 dpi

    private static SKBitmap Img(int w, int h) => new(w, h);
    private static SKBitmap Label(double wIn, double hIn, int dpi = 300) => new((int)(wIn * dpi), (int)(hIn * dpi));

    private static void AssertPlaced(PagePlacer.PlacedImage pl, double x, double y, double w, double h)
    {
        Assert.Equal(x, pl.X, 6); Assert.Equal(y, pl.Y, 6); Assert.Equal(w, pl.W, 6); Assert.Equal(h, pl.H, 6);
    }

    [Fact]
    public void Portrait_into_portrait_centers()
    {
        using var r = Wrap(PagePlacer.PrepareForPage(Img(1176, 1800), PW, PH));
        var (img, ox, oy) = r;
        Assert.Equal((1176, 1800), (img.Width, img.Height));
        Assert.Equal((12, 0), (ox, oy));
    }

    [Fact]
    public void Preserves_aspect()
    {
        using var r = Wrap(PagePlacer.PrepareForPage(Img(600, 1200), PW, PH));
        var (img, ox, _) = r;
        Assert.Equal((900, 1800), (img.Width, img.Height));
        Assert.Equal(150, ox);
    }

    [Fact]
    public void Fit_rotate_fills_media()
    {
        using var r = Wrap(PagePlacer.PrepareForPage(Img(1800, 1176), PW, PH, fitRotate: true));
        var (img, _, _) = r;
        Assert.True(img.Height > img.Width);
        Assert.Equal((1176, 1800), (img.Width, img.Height));
    }

    [Fact]
    public void Rotation_is_counter_clockwise()
    {
        // A red pixel in the top-right corner of a landscape image ends up top-left after a CCW turn.
        using var src = new SKBitmap(1800, 1176);
        src.Erase(SKColors.White);
        for (var y = 0; y < 40; y++) for (var x = 1760; x < 1800; x++) src.SetPixel(x, y, SKColors.Red);
        using var r = Wrap(PagePlacer.PrepareForPage(src, PW, PH, fitRotate: true));
        var (img, _, _) = r;
        Assert.True(img.GetPixel(10, 10).Red > 200 && img.GetPixel(10, 10).Green < 60);
        Assert.True(img.GetPixel(img.Width - 10, 10).Green > 200);
    }

    [Fact]
    public void No_fit_rotate_keeps_orientation()
    {
        using var r = Wrap(PagePlacer.PrepareForPage(Img(1800, 1176), PW, PH, fitRotate: false));
        var (img, _, oy) = r;
        Assert.True(img.Width > img.Height);
        Assert.True(oy > 0);
    }

    [Fact]
    public void Zero_page_is_safe()
    {
        using var r = Wrap(PagePlacer.PrepareForPage(Img(100, 100), 0, 0));
        var (img, _, _) = r;
        Assert.Equal((100, 100), (img.Width, img.Height));
    }

    [Fact]
    public void Percent_100_is_actual_size()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(3, 4), PW, PH, 300, layout: new PrintLayout(Mode: LayoutModes.Percent));
        AssertPlaced(pl, 150, 300, 900, 1200);
        Assert.Equal((900, 1200), (pl.Image.Width, pl.Image.Height));
    }

    [Fact]
    public void Percent_uses_image_dpi()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(3, 4, 200), PW, PH, 200,
            layout: new PrintLayout(Mode: LayoutModes.Percent, Percent: 50));
        Assert.Equal((450, 600), (pl.W, pl.H));
    }

    [Fact]
    public void Missing_image_dpi_falls_back_to_300()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(3, 4), PW, PH, null, layout: new PrintLayout(Mode: LayoutModes.Percent));
        Assert.Equal((900, 1200), (pl.W, pl.H));
        Assert.Equal(300, PagePlacer.ImageDpiOf(1));
        Assert.Equal(300, PagePlacer.ImageDpiOf(0));
        Assert.Equal(150, PagePlacer.ImageDpiOf(150));
    }

    [Fact]
    public void Size_keep_aspect_fits_inside_box()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(4, 6), PW, PH, 300,
            layout: new PrintLayout(Mode: LayoutModes.Size, WidthIn: 2, HeightIn: 2));
        Assert.Equal((400, 600), (pl.W, pl.H));
    }

    [Fact]
    public void Size_stretch()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(4, 6), PW, PH, 300,
            layout: new PrintLayout(Mode: LayoutModes.Size, WidthIn: 3, HeightIn: 3, KeepAspect: false));
        Assert.Equal((900, 900), (pl.W, pl.H));
    }

    [Fact]
    public void Anchor_and_nudge()
    {
        using var a = PagePlacer.PlaceOnPage(Label(2, 2), PW, PH, 300,
            layout: new PrintLayout(Mode: LayoutModes.Percent, Anchor: "bottom-right", OffsetXIn: -0.5));
        Assert.Equal((1200 - 600 - 150, 1800 - 600), (a.X, a.Y));
        using var b = PagePlacer.PlaceOnPage(Label(2, 2), PW, PH, 300,
            layout: new PrintLayout(Mode: LayoutModes.Percent, Anchor: "top-left", OffsetYIn: 0.25));
        Assert.Equal((0, 75), (b.X, b.Y));
    }

    [Fact]
    public void Unknown_anchor_centers()
    {
        var p = PagePlacer.Place(600, 600, 300, 1200, 1800, 300, 300,
            new PrintLayout(Mode: LayoutModes.Percent, Anchor: "nowhere"));
        Assert.Equal((300.0, 600.0), (p.X, p.Y));
    }

    [Fact]
    public void Fit_anchor_top()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(4, 4), PW, PH, 300, layout: new PrintLayout(Anchor: "top"));
        Assert.Equal((0, 0, 1200, 1200), (pl.X, pl.Y, pl.W, pl.H));
    }

    [Fact]
    public void Oversize_is_clipped_to_page()
    {
        using var pl = PagePlacer.PlaceOnPage(Label(4, 6), PW, PH, 300,
            layout: new PrintLayout(Mode: LayoutModes.Percent, Percent: 200));
        Assert.Equal((0, 0, 1200, 1800), (pl.X, pl.Y, pl.W, pl.H));
        Assert.Equal((1200, 1800), (pl.Image.Width, pl.Image.Height));
    }

    [Fact]
    public void Entirely_off_page_throws() =>
        Assert.Throws<ArgumentException>(() => PagePlacer.Compute(600, 600, 300, PW, PH,
            layout: new PrintLayout(Mode: LayoutModes.Percent, OffsetXIn: 9)));

    [Fact]
    public void Huge_page_keeps_aspect_under_cap()
    {
        var g = PagePlacer.Compute(850, 1100, 100, 10200, 13200);
        Assert.Equal((10200, 13200), (g.W, g.H));
        Assert.True(Math.Max(g.OutWidth, g.OutHeight) <= PagePlacer.MaxDevicePx);
        Assert.True(Math.Abs((double)g.OutWidth / g.OutHeight - 10200.0 / 13200) < 0.01);
    }

    [Fact]
    public void Describe()
    {
        Assert.Equal("Fit", new PrintLayout().Describe());
        Assert.Equal("85%", new PrintLayout(Mode: LayoutModes.Percent, Percent: 85).Describe());
        Assert.Equal("4 × 6 in", new PrintLayout(Mode: LayoutModes.Size, WidthIn: 4, HeightIn: 6).Describe());
    }

    [Fact]
    public void From_config_copies_settings()
    {
        var c = new PrintPal.Core.Configuration.AppConfig { ScaleMode = "size", Position = "top", OffsetXIn = 0.5 };
        var l = PrintLayout.FromConfig(c);
        Assert.Equal(("size", "top", 0.5), (l.Mode, l.Anchor, l.OffsetXIn));
    }

    // Deconstruct helper so a (bitmap, x, y) tuple is disposed with `using var`.
    private static Disp Wrap((SKBitmap Image, int X, int Y) t) => new(t.Image, t.X, t.Y);
    private sealed record Disp(SKBitmap Img, int X, int Y) : IDisposable
    {
        public void Deconstruct(out SKBitmap img, out int x, out int y) { img = Img; x = X; y = Y; }
        public void Dispose() => Img.Dispose();
    }
}
