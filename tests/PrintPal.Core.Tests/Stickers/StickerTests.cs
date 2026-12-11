using PrintPal.Core.Stickers;
using SkiaSharp;

namespace PrintPal.Core.Tests.Stickers;

public class StickerTests
{
    private static readonly DateOnly A = new(2026, 12, 4), B = new(2026, 12, 5);

    [Theory]
    [InlineData(6.0, 23)]
    [InlineData(6.75, 25)]
    [InlineData(0.01, 1)]
    public void Sticker_count(double h, int expected) => Assert.Equal(expected, StickerSheet.StickerCount(h));

    [Fact]
    public void Format_date()
    {
        Assert.Equal("12/04", StickerSheet.FormatDate(A));
        Assert.Equal("01/09", StickerSheet.FormatDate(new DateOnly(2026, 1, 9)));
    }

    [Fact]
    public void Strip_texts_one_date()
    {
        Assert.Equal(Enumerable.Repeat("TAG 12/04", 3), StickerSheet.StripTexts("  TAG  ", A, 3));
        Assert.Equal(new[] { "12/04" }, StickerSheet.StripTexts("  ", A, 1));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(2, 2)] [InlineData(8, 3)] [InlineData(-1, 0)] [InlineData(null, 3)]
    public void Strip_texts_two_dates(int? countA, int expectedA)
    {
        var expected = Enumerable.Repeat("TAG 12/04", expectedA).Concat(Enumerable.Repeat("TAG 12/05", 3 - expectedA));
        Assert.Equal(expected, StickerSheet.StripTexts("TAG", A, 3, B, countA));
    }

    private static (byte Min, byte Max) Extrema(SKBitmap bmp, int x0, int y0, int x1, int y1)
    {
        byte min = 255, max = 0;
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var v = bmp.GetPixel(x, y).Red;
                min = Math.Min(min, v); max = Math.Max(max, v);
            }
        return (min, max);
    }

    [Fact]
    public void Render_sheet()
    {
        var texts = StickerSheet.StripTexts("TAG", A, 3, B, 1);
        using var plain = StickerSheet.RenderSheet(texts, 4, 6.75, dpi: 60, cutGuides: false);
        using var guided = StickerSheet.RenderSheet(texts, 4, 6.75, dpi: 60);
        Assert.Equal((240, 405), (plain.Width, plain.Height));
        Assert.Equal((240, 405), (guided.Width, guided.Height));
        Assert.Equal(SKColorType.Gray8, plain.ColorType);

        foreach (var top in new[] { 0, 135, 270 })
            Assert.Equal(((byte)0, (byte)255), Extrema(plain, 0, top, 240, top + 135));
        foreach (var y in new[] { 135, 270 })
        {
            Assert.Equal(((byte)255, (byte)255), Extrema(plain, 0, y, 240, y + 1));
            Assert.Equal(((byte)0, (byte)255), Extrema(guided, 0, y, 240, y + 1));
        }
        foreach (var y in new[] { 0, 404 })
            Assert.Equal(((byte)255, (byte)255), Extrema(guided, 0, y, 240, y + 1));
    }

    [Fact]
    public void Doctab_page_uses_top_six_inches()
    {
        Assert.Equal(6.0, StickerSheet.UsableHeight(6.75));
        Assert.Equal(6.0, StickerSheet.UsableHeight(6.0));
        Assert.Equal(8.0, StickerSheet.UsableHeight(8.0));
        Assert.Equal(23, StickerSheet.StickerCount(StickerSheet.UsableHeight(6.75)));
        using var img = StickerSheet.RenderSheet(Enumerable.Repeat("TAG 12/04", 23).ToList(), 4, 6.75, 60, contentHeightIn: 6.0);
        Assert.Equal((240, 405), (img.Width, img.Height));
        Assert.Equal(((byte)255, (byte)255), Extrema(img, 0, 361, 240, 405));
        Assert.True(Extrema(img, 0, 0, 240, 360).Min < 128);
    }
}
