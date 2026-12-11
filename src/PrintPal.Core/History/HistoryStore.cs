using Microsoft.Data.Sqlite;
using PrintPal.Core.Configuration;
using SkiaSharp;

namespace PrintPal.Core.History;

/// <summary>
/// Persistent print history with one-click reprint: a SQLite database (same schema as the
/// Python app) plus the exact print-ready PNG per print. The directory is injectable.
/// </summary>
public sealed class HistoryStore : IHistorySink
{
    public const int ThumbMax = 240; // longest thumbnail side, px

    public string BaseDirectory { get; }
    public string DbPath { get; }
    public string ImageDirectory { get; }

    public HistoryStore(string? baseDirectory = null)
    {
        BaseDirectory = baseDirectory ?? ConfigStore.DefaultDirectory;
        DbPath = Path.Combine(BaseDirectory, "history.db");
        ImageDirectory = Path.Combine(BaseDirectory, "history");
        Ensure();
    }

    // A fresh, unpooled connection per call keeps this safe to use from any thread and
    // leaves no file handle behind.
    private SqliteConnection Connect()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        conn.Open();
        return conn;
    }

    private void Ensure()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(ImageDirectory);
        using var c = Connect();
        Exec(c, """
            CREATE TABLE IF NOT EXISTS prints (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_at REAL NOT NULL,
                source_name TEXT,
                carrier TEXT,
                tracking TEXT,
                kind TEXT,
                copies INTEGER,
                printer TEXT,
                page_index INTEGER,
                region_index INTEGER,
                width_px INTEGER,
                height_px INTEGER,
                dpi INTEGER,
                image_name TEXT,
                thumb_png BLOB
            )
            """);
        Exec(c, "CREATE INDEX IF NOT EXISTS idx_prints_created ON prints(created_at DESC)");
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    // -- images ---------------------------------------------------------------------------

    private static byte[] EncodePng(SKBitmap bitmap)
    {
        using var pixmap = bitmap.PeekPixels() ?? throw new InvalidOperationException("Bitmap has no pixels.");
        // Fastest zlib level: a label is mostly white, so it is nearly as small and far quicker.
        using var data = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 1))
                         ?? throw new InvalidOperationException("PNG encoding failed.");
        return data.ToArray();
    }

    private static SKBitmap ToRgb(SKBitmap src, int width, int height)
    {
        var dst = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        using var img = SKImage.FromBitmap(src);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(img, new SKRect(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        return dst;
    }

    /// <summary>Thumbnail PNG bytes, longest side at most <see cref="ThumbMax"/> (never upscaled).</summary>
    public static byte[] MakeThumb(SKBitmap image)
    {
        var scale = Math.Min(1.0, Math.Min((double)ThumbMax / image.Width, (double)ThumbMax / image.Height));
        var w = Math.Max(1, Math.Min(ThumbMax, (int)Math.Round(image.Width * scale)));
        var h = Math.Max(1, Math.Min(ThumbMax, (int)Math.Round(image.Height * scale)));
        using var thumb = ToRgb(image, w, h);
        return EncodePng(thumb);
    }

    // -- writing --------------------------------------------------------------------------

    /// <summary>Store a print: save its image + thumbnail, insert the row, return the id.</summary>
    public long Record(HistoryEntry entry, SKBitmap printImage)
    {
        var ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var imageName = $"{ms:D13}-{Guid.NewGuid():N}".Substring(0, 13 + 1 + 8) + ".png";
        using (var rgb = ToRgb(printImage, printImage.Width, printImage.Height))
            File.WriteAllBytes(Path.Combine(ImageDirectory, imageName), EncodePng(rgb));
        var thumb = MakeThumb(printImage);

        var createdAt = entry.CreatedAt != 0
            ? entry.CreatedAt
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO prints (created_at, source_name, carrier, tracking, kind,
                copies, printer, page_index, region_index, width_px, height_px,
                dpi, image_name, thumb_png)
            VALUES ($created, $source, $carrier, $tracking, $kind, $copies, $printer,
                $page, $region, $w, $h, $dpi, $image, $thumb);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$created", createdAt);
        cmd.Parameters.AddWithValue("$source", entry.SourceName);
        cmd.Parameters.AddWithValue("$carrier", entry.Carrier);
        cmd.Parameters.AddWithValue("$tracking", (object?)entry.Tracking ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", entry.Kind);
        cmd.Parameters.AddWithValue("$copies", entry.Copies);
        cmd.Parameters.AddWithValue("$printer", entry.Printer);
        cmd.Parameters.AddWithValue("$page", entry.PageIndex);
        cmd.Parameters.AddWithValue("$region", entry.RegionIndex);
        cmd.Parameters.AddWithValue("$w", printImage.Width);
        cmd.Parameters.AddWithValue("$h", printImage.Height);
        cmd.Parameters.AddWithValue("$dpi", entry.Dpi);
        cmd.Parameters.AddWithValue("$image", imageName);
        cmd.Parameters.AddWithValue("$thumb", thumb);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    // -- reading --------------------------------------------------------------------------

    private static HistoryEntry ReadEntry(SqliteDataReader r)
    {
        string? S(string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? null : r.GetString(i); }
        int I(string col) { var i = r.GetOrdinal(col); return r.IsDBNull(i) ? 0 : r.GetInt32(i); }
        var thumbOrd = r.GetOrdinal("thumb_png");
        return new HistoryEntry(
            Id: r.GetInt64(r.GetOrdinal("id")),
            CreatedAt: r.GetDouble(r.GetOrdinal("created_at")),
            SourceName: S("source_name") ?? "",
            Carrier: S("carrier") ?? "",
            Tracking: S("tracking"),
            Kind: S("kind") ?? "",
            Copies: I("copies"),
            Printer: S("printer") ?? "",
            PageIndex: I("page_index"),
            RegionIndex: I("region_index"),
            WidthPx: I("width_px"),
            HeightPx: I("height_px"),
            Dpi: I("dpi"),
            ImageName: S("image_name"),
            ThumbPng: r.IsDBNull(thumbOrd) ? null : (byte[])r.GetValue(thumbOrd));
    }

    private List<HistoryEntry> Query(string sql, params (string, object)[] args)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read()) list.Add(ReadEntry(r));
        return list;
    }

    public IReadOnlyList<HistoryEntry> Recent(int limit = 100) =>
        Query("SELECT * FROM prints ORDER BY created_at DESC, id DESC LIMIT $limit", ("$limit", limit));

    public HistoryEntry? Get(long id) =>
        Query("SELECT * FROM prints WHERE id = $id", ("$id", id)).FirstOrDefault();

    public HistoryEntry? Last() =>
        Query("SELECT * FROM prints ORDER BY created_at DESC, id DESC LIMIT 1").FirstOrDefault();

    /// <summary>The exact image that was printed, for reprint. Null if it's gone. Caller disposes.</summary>
    public SKBitmap? LoadPrintImage(HistoryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.ImageName)) return null;
        var path = Path.Combine(ImageDirectory, entry.ImageName);
        if (!File.Exists(path)) return null;
        using var decoded = SKBitmap.Decode(path);
        return decoded is null ? null : ToRgb(decoded, decoded.Width, decoded.Height);
    }

    // -- maintenance ----------------------------------------------------------------------

    private void TryDelete(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        try { File.Delete(Path.Combine(ImageDirectory, name)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Delete(long id)
    {
        TryDelete(Get(id)?.ImageName);
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM prints WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public int Count()
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM prints";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void Clear()
    {
        var names = new List<string>();
        using (var c = Connect())
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT image_name FROM prints";
                using var r = cmd.ExecuteReader();
                while (r.Read()) if (!r.IsDBNull(0)) names.Add(r.GetString(0));
            }
            Exec(c, "DELETE FROM prints");
        }
        foreach (var n in names) TryDelete(n);
    }
}
