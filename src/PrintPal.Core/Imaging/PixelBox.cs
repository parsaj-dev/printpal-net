namespace PrintPal.Core.Imaging;

/// <summary>Half-open pixel rectangle [X0,X1) x [Y0,Y1), like the Python (x0,y0,x1,y1) boxes.</summary>
public readonly record struct PixelBox(int X0, int Y0, int X1, int Y1)
{
    public int Width => X1 - X0;
    public int Height => Y1 - Y0;
    public long Area => (long)Width * Height;

    public static PixelBox Union(PixelBox a, PixelBox b) =>
        new(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));

    /// <summary>Overlapping area in pixels (0 when disjoint).</summary>
    public static long Overlap(PixelBox a, PixelBox b)
    {
        int x0 = Math.Max(a.X0, b.X0), y0 = Math.Max(a.Y0, b.Y0);
        int x1 = Math.Min(a.X1, b.X1), y1 = Math.Min(a.Y1, b.Y1);
        if (x1 <= x0 || y1 <= y0) return 0;
        return (long)(x1 - x0) * (y1 - y0);
    }

    public PixelBox Offset(int dx, int dy) => new(X0 + dx, Y0 + dy, X1 + dx, Y1 + dy);
}
