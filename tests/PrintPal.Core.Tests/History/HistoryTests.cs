using PrintPal.Core.History;
using SkiaSharp;

namespace PrintPal.Core.Tests.History;

public class HistoryTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static SKBitmap Img(int w = 400, int h = 600, byte r = 10, byte g = 20, byte b = 30)
    {
        var bmp = new SKBitmap(w, h);
        bmp.Erase(new SKColor(r, g, b));
        return bmp;
    }

    private static HistoryEntry Entry(double? created = null, string? tracking = "1Z999AA10123456784") =>
        new(created ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(), "label.pdf", "UPS", tracking, "label", 1,
            "Label Printer", Dpi: 300);

    [Fact]
    public void Record_and_read_back()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        var id = h.Record(Entry(), img);
        Assert.True(id > 0);
        Assert.Equal(1, h.Count());
        var got = h.Get(id)!;
        Assert.Equal(("UPS", "1Z999AA10123456784"), (got.Carrier, got.Tracking));
        Assert.Equal((400, 600), (got.WidthPx, got.HeightPx));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, got.ThumbPng!.Take(8));
    }

    [Fact]
    public void Recent_is_newest_first()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        h.Record(Entry(100.0, "A"), img);
        h.Record(Entry(200.0, "B"), img);
        Assert.Equal(new[] { "B", "A" }, h.Recent().Select(e => e.Tracking));
        Assert.Equal("B", h.Last()!.Tracking);
        Assert.Single(h.Recent(1));
    }

    [Fact]
    public void Same_timestamp_ties_break_by_newest_id()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        h.Record(Entry(100.0, "A"), img);
        h.Record(Entry(100.0, "B"), img);
        Assert.Equal("B", h.Last()!.Tracking);
    }

    [Fact]
    public void Zero_created_at_means_now()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        var got = h.Get(h.Record(Entry(0.0), img))!;
        Assert.True(got.CreatedAt > 1_600_000_000);
    }

    [Fact]
    public void Null_tracking_round_trips()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        Assert.Null(h.Get(h.Record(Entry(tracking: null), img))!.Tracking);
    }

    [Fact]
    public void Reprint_image_round_trips()
    {
        var h = new HistoryStore(_dir);
        using var img = Img(320, 480, 200, 100, 50);
        var entry = h.Get(h.Record(Entry(), img))!;
        using var back = h.LoadPrintImage(entry)!;
        Assert.Equal((320, 480), (back.Width, back.Height));
        var px = back.GetPixel(5, 5);
        Assert.Equal((200, 100, 50), (px.Red, px.Green, px.Blue));
    }

    [Fact]
    public void Thumbnail_is_bounded()
    {
        var h = new HistoryStore(_dir);
        using var img = Img(1200, 1800);
        using var thumb = SKBitmap.Decode(h.Get(h.Record(Entry(), img))!.ThumbPng!);
        Assert.True(Math.Max(thumb.Width, thumb.Height) <= 240);
        Assert.Equal(240, Math.Max(thumb.Width, thumb.Height));
        using var small = Img(100, 50);
        using var t2 = SKBitmap.Decode(HistoryStore.MakeThumb(small));
        Assert.Equal((100, 50), (t2.Width, t2.Height)); // never upscaled
    }

    [Fact]
    public void Delete_removes_row_and_image()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        var id = h.Record(Entry(), img);
        var name = h.Get(id)!.ImageName!;
        Assert.True(File.Exists(Path.Combine(_dir, "history", name)));
        h.Delete(id);
        Assert.Null(h.Get(id));
        Assert.Equal(0, h.Count());
        Assert.False(File.Exists(Path.Combine(_dir, "history", name)));
    }

    [Fact]
    public void Missing_image_returns_null()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        var entry = h.Get(h.Record(Entry(), img))!;
        File.Delete(Path.Combine(_dir, "history", entry.ImageName!));
        Assert.Null(h.LoadPrintImage(entry));
    }

    [Fact]
    public void Clear_removes_everything_and_reopen_keeps_data()
    {
        var h = new HistoryStore(_dir);
        using var img = Img();
        h.Record(Entry(), img);
        h.Record(Entry(), img);
        Assert.Equal(2, new HistoryStore(_dir).Count()); // same schema, reopened
        h.Clear();
        Assert.Equal(0, h.Count());
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "history")));
    }
}
