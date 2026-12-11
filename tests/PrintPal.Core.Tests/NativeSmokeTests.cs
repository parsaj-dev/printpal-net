using SkiaSharp;
using ZXing;
using ZXing.SkiaSharp;

namespace PrintPal.Core.Tests;

public class NativeSmokeTests
{
    [Fact]
    public void Skia_and_ZXing_round_trip_a_code128()
    {
        var writer = new BarcodeWriter { Format = BarcodeFormat.CODE_128, Options = { Width = 600, Height = 150, Margin = 10 } };
        using var bmp = writer.Write("1Z999AA10123456784");
        var reader = new BarcodeReader();
        var result = reader.Decode(bmp);
        Assert.NotNull(result);
        Assert.Equal("1Z999AA10123456784", result.Text);
    }
}
