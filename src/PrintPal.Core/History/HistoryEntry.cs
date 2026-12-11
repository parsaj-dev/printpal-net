using SkiaSharp;

namespace PrintPal.Core.History;

public sealed record HistoryEntry(
    double CreatedAt,
    string SourceName,
    string Carrier,
    string? Tracking,
    string Kind,
    int Copies,
    string Printer,
    long? Id = null,
    int PageIndex = 0,
    int RegionIndex = 0,
    int WidthPx = 0,
    int HeightPx = 0,
    int Dpi = 300,
    /// <summary>Reprint PNG filename under the image dir.</summary>
    string? ImageName = null,
    /// <summary>Small PNG for the list, stored in the DB.</summary>
    byte[]? ThumbPng = null);

/// <summary>Where the print queue logs a finished print (HistoryStore implements it).</summary>
public interface IHistorySink
{
    long Record(HistoryEntry entry, SKBitmap printImage);
}
