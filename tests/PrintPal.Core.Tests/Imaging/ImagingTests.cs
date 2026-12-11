using PrintPal.Core.Imaging;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Core.Tests.Imaging;

public class ImagingTests
{
    private static Mask Random(int w, int h, int seed, double p)
    {
        var rng = new Random(seed);
        var m = new Mask(w, h);
        for (int i = 0; i < m.Data.Length; i++) m.Data[i] = rng.NextDouble() < p ? (byte)1 : (byte)0;
        return m;
    }

    private static Mask NaiveClose(Mask s, int k)
    {
        int a = k / 2;
        Mask Op(Mask src, bool dil)
        {
            var d = new Mask(src.Width, src.Height);
            for (int y = 0; y < src.Height; y++)
                for (int x = 0; x < src.Width; x++)
                {
                    bool any = false, all = true;
                    for (int j = 0; j < k; j++)
                        for (int i = 0; i < k; i++)
                        {
                            int sx = x + i - a, sy = y + j - a;
                            if (sx < 0 || sy < 0 || sx >= src.Width || sy >= src.Height) continue;
                            if (src[sx, sy] != 0) any = true; else all = false;
                        }
                    d[x, y] = (byte)((dil ? any : all) ? 1 : 0);
                }
            return d;
        }
        return Op(Op(s, true), false);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(9)]
    public void Close_matches_naive_reference(int k)
    {
        var m = Random(70, 55, k, 0.04);
        Assert.Equal(NaiveClose(m, k).Data, Morphology.Close(m, k).Data);
    }

    [Fact]
    public void Close_bridges_small_gaps_but_not_large()
    {
        var m = new Mask(200, 40);
        for (int y = 10; y < 30; y++) { for (int x = 10; x < 50; x++) m[x, y] = 1; for (int x = 60; x < 100; x++) m[x, y] = 1; for (int x = 150; x < 190; x++) m[x, y] = 1; }
        var comps = Morphology.ConnectedComponents(Morphology.Close(m, 17));
        Assert.Equal(2, comps.Count);
        Assert.Equal(new Component(10, 10, 100, 30, 90 * 20), comps[0]);
    }

    [Fact]
    public void Components_are_eight_connected()
    {
        var m = new Mask(5, 5);
        m[0, 0] = 1; m[1, 1] = 1; m[2, 2] = 1; m[4, 4] = 1;
        var c = Morphology.ConnectedComponents(m);
        Assert.Equal(2, c.Count);
        Assert.Equal(new Component(0, 0, 3, 3, 3), c[0]);
        Assert.Equal(new Component(4, 4, 5, 5, 1), c[1]);
    }

    [Fact]
    public void Closing_a_letter_page_at_200dpi_is_fast()
    {
        var m = Random(1700, 2200, 7, 0.02);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Morphology.Close(m, 70);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Gray_from_bitmap_uses_601_luma_and_white_flattening()
    {
        using var b = Blank(4, 1);
        b.SetPixel(0, 0, new SKColor(255, 0, 0));
        b.SetPixel(1, 0, new SKColor(0, 255, 0));
        b.SetPixel(2, 0, new SKColor(0, 0, 255));
        var g = GrayImage.FromBitmap(b);
        Assert.InRange((int)g[0, 0], 75, 77);
        Assert.InRange((int)g[1, 0], 149, 151);
        Assert.InRange((int)g[2, 0], 28, 30);
        Assert.Equal(255, g[3, 0]);
        // fully transparent pixels read as white
        using var t = new SKBitmap(new SKImageInfo(2, 1, SKColorType.Rgba8888, SKAlphaType.Premul));
        Assert.Equal(255, GrayImage.FromBitmap(t)[0, 0]);
    }

    [Fact]
    public void Ink_threshold_is_below_200()
    {
        var g = new GrayImage(3, 1, new byte[] { 199, 200, 0 });
        Assert.Equal(new byte[] { 1, 0, 1 }, g.InkMask().Data);
        Assert.Equal(new PixelBox(0, 0, 3, 1), g.ContentBBox());
    }

    private static GrayImage Ramp() => new(3, 2, new byte[] { 1, 2, 3, 4, 5, 6 });

    [Fact]
    public void Gray_rotate_matches_PIL_conventions()
    {
        // PIL ROTATE_90 is counter-clockwise
        var r90 = Ramp().RotateCcw(90);
        Assert.Equal((2, 3), (r90.Width, r90.Height));
        Assert.Equal(new byte[] { 3, 6, 2, 5, 1, 4 }, r90.Data);
        Assert.Equal(new byte[] { 6, 5, 4, 3, 2, 1 }, Ramp().RotateCcw(180).Data);
        Assert.Equal(new byte[] { 4, 1, 5, 2, 6, 3 }, Ramp().RotateCcw(270).Data);
        Assert.Equal(Ramp().Data, Ramp().RotateCcw(90).RotateCcw(270).Data);
    }

    [Fact]
    public void Gray_crop_clamps()
    {
        var c = Ramp().Crop(new PixelBox(1, 0, 10, 10));
        Assert.Equal((2, 2), (c.Width, c.Height));
        Assert.Equal(new byte[] { 2, 3, 5, 6 }, c.Data);
    }

    [Fact]
    public void Bitmap_rotate_agrees_with_gray_rotate()
    {
        using var b = Blank(3, 2);
        byte[] v = { 10, 20, 30, 40, 50, 60 };
        for (int i = 0; i < 6; i++) b.SetPixel(i % 3, i / 3, new SKColor(v[i], v[i], v[i]));
        foreach (int deg in new[] { 90, 180, 270 })
        {
            using var rb = BitmapOps.RotateCcw(b, deg);
            var expected = new GrayImage(3, 2, v).RotateCcw(deg);
            Assert.Equal(expected.Data, GrayImage.FromBitmap(rb).Data);
        }
        using var cw = BitmapOps.RotateCw(b, 90);
        Assert.Equal(new GrayImage(3, 2, v).RotateCcw(270).Data, GrayImage.FromBitmap(cw).Data);
    }

    [Fact]
    public void Bitmap_crop_extracts_region()
    {
        using var b = Blank(10, 10);
        b.SetPixel(4, 5, SKColors.Black);
        using var c = BitmapOps.Crop(b, new PixelBox(3, 4, 7, 8));
        Assert.Equal((4, 4), (c.Width, c.Height));
        Assert.Equal(SKColors.Black, c.GetPixel(1, 1));
    }
}
