using PrintPal.Core.Imaging;
using SkiaSharp;
using static PrintPal.Core.Tests.Synth;

namespace PrintPal.Core.Tests.Imaging;

public class RasterizerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pp-rast").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void IsPdf_and_IsDocument()
    {
        Assert.True(Rasterizer.IsPdf("foo.pdf")); Assert.True(Rasterizer.IsPdf("FOO.PDF"));
        Assert.False(Rasterizer.IsPdf("foo.png"));
        Assert.True(Rasterizer.IsDocument("a.xps")); Assert.False(Rasterizer.IsDocument("a.png"));
    }

    internal static byte[] PngWithDpi(SKBitmap bmp, int dpi)
    {
        using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        var png = data.ToArray();
        uint ppm = (uint)Math.Round(dpi / 0.0254);
        var chunk = new byte[21];
        void W32(int o, uint v) { chunk[o] = (byte)(v >> 24); chunk[o + 1] = (byte)(v >> 16); chunk[o + 2] = (byte)(v >> 8); chunk[o + 3] = (byte)v; }
        W32(0, 9); "pHYs"u8.CopyTo(chunk.AsSpan(4)); W32(8, ppm); W32(12, ppm); chunk[16] = 1;
        W32(17, Crc32(chunk.AsSpan(4, 13)));
        // insert after the 8-byte signature + 25-byte IHDR chunk
        return png[..33].Concat(chunk).Concat(png[33..]).ToArray();
    }

    private static uint Crc32(ReadOnlySpan<byte> d)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in d) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
        return ~crc;
    }

    [Fact]
    public void ImageDpi_reads_png_phys()
    {
        var p = Path.Combine(_dir, "x.png");
        using var b = Blank(100, 100);
        File.WriteAllBytes(p, PngWithDpi(b, 300));
        Assert.Equal(300, Rasterizer.ImageDpi(p));
        using var decoded = SKBitmap.Decode(p); // the injected chunk must keep the file valid
        Assert.NotNull(decoded);
    }

    [Fact]
    public void ImageDpi_defaults_when_missing_or_bogus()
    {
        var p = Path.Combine(_dir, "plain.png");
        using var b = Blank(100, 100);
        using (var d = SKImage.FromBitmap(b).Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(p, d.ToArray());
        Assert.Equal(Rasterizer.DefaultImageDpi, Rasterizer.ImageDpi(p));
        var q = Path.Combine(_dir, "low.png");
        File.WriteAllBytes(q, PngWithDpi(b, 1));
        Assert.Equal(Rasterizer.DefaultImageDpi, Rasterizer.ImageDpi(q));
        Assert.Equal(Rasterizer.DefaultImageDpi, Rasterizer.ImageDpi(Path.Combine(_dir, "missing.png")));
    }

    [Fact]
    public void ReadDpi_jfif_and_bmp()
    {
        var jpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1, 0x01, 0x2C, 0x01, 0x2C, 0, 0 };
        Assert.Equal(300, Rasterizer.ReadDpi(jpg));
        var bmp = new byte[60]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.GetBytes(11811).CopyTo(bmp, 38);
        Assert.Equal(300, Math.Round(Rasterizer.ReadDpi(bmp)!.Value));
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void LoadImage_decodes_common_formats(SKEncodedImageFormat fmt)
    {
        var p = Path.Combine(_dir, "img." + fmt.ToString().ToLowerInvariant());
        using var b = WithBlock(Blank(40, 20), new(5, 5, 20, 15));
        using (var d = SKImage.FromBitmap(b).Encode(fmt, 95)) File.WriteAllBytes(p, d.ToArray());
        using var img = Rasterizer.LoadImage(p);
        Assert.Equal((40, 20), (img.Width, img.Height));
        Assert.True(GrayImage.FromBitmap(img)[10, 10] < 60);
        Assert.Equal(1, Rasterizer.PageCount(p));
    }

    [Fact]
    public void LoadImage_flattens_alpha_onto_white()
    {
        var p = Path.Combine(_dir, "a.png");
        using var b = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul)); // fully transparent
        using (var d = SKImage.FromBitmap(b).Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(p, d.ToArray());
        using var img = Rasterizer.LoadImage(p);
        Assert.Equal(255, GrayImage.FromBitmap(img)[0, 0]);
    }

    [Fact]
    public void Unsupported_image_bytes_throw_NotSupported()
    {
        var p = Path.Combine(_dir, "bad.tif");
        File.WriteAllBytes(p, new byte[] { 0x49, 0x49, 0x2A, 0, 8, 0, 0, 0, 0, 0 });
        Assert.Throws<NotSupportedException>(() => Rasterizer.LoadImage(p));
    }

    [Fact]
    public void Xps_is_not_supported()
    {
        var p = Path.Combine(_dir, "a.xps");
        File.WriteAllBytes(p, new byte[] { 1, 2, 3 });
        Assert.Throws<NotSupportedException>(() => Rasterizer.PageCount(p));
    }
}
