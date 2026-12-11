using SkiaSharp;

namespace PrintPal.Core.Imaging;

/// <summary>Binary ink mask (1 = ink), row-major.</summary>
public sealed class Mask
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public Mask(int width, int height, byte[]? data = null)
    {
        Width = width; Height = height;
        Data = data ?? new byte[width * height];
    }

    public byte this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    /// <summary>Tight bounding box of all ink, or null when blank.</summary>
    public PixelBox? ContentBBox()
    {
        int minX = Width, minY = Height, maxX = -1, maxY = -1;
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++)
            {
                if (Data[row + x] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                maxY = y;
            }
        }
        if (maxX < 0) return null;
        return new PixelBox(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>Ink count per column (page "profile" for N-up gutters).</summary>
    public int[] ColumnSums()
    {
        var s = new int[Width];
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++) s[x] += Data[row + x];
        }
        return s;
    }

    public int[] RowSums()
    {
        var s = new int[Height];
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width, acc = 0;
            for (int x = 0; x < Width; x++) acc += Data[row + x];
            s[y] = acc;
        }
        return s;
    }
}

/// <summary>Simple 8-bit greyscale image, row-major, no stride padding.</summary>
public sealed class GrayImage
{
    /// <summary>Pixels darker than this count as content (matches Python _INK_THRESHOLD).</summary>
    public const int InkThreshold = 200;

    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public GrayImage(int width, int height, byte[]? data = null)
    {
        Width = width; Height = height;
        Data = data ?? new byte[width * height];
        if (Data.Length != width * height) throw new ArgumentException("data length mismatch");
    }

    public byte this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public static GrayImage FromBitmap(SKBitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        SKBitmap? tmp = null;
        var src = bmp;
        if (bmp.ColorType != SKColorType.Rgba8888 || bmp.AlphaType == SKAlphaType.Unpremul)
        {
            tmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var c = new SKCanvas(tmp);
            c.Clear(SKColors.White);
            using var im = SKImage.FromBitmap(bmp);
            c.DrawImage(im, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            src = tmp;
        }
        try
        {
            var span = src.GetPixelSpan();
            int stride = src.RowBytes;
            var g = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int o = y * stride, d = y * w;
                for (int x = 0; x < w; x++, o += 4)
                {
                    // premultiplied: composite over white by adding (255 - a)
                    int add = 255 - span[o + 3];
                    int r = Math.Min(255, span[o] + add), gg = Math.Min(255, span[o + 1] + add), b = Math.Min(255, span[o + 2] + add);
                    // ITU-R 601 luma, same weights as PIL "L"
                    g[d + x] = (byte)((r * 299 + gg * 587 + b * 114 + 500) / 1000);
                }
            }
            return new GrayImage(w, h, g);
        }
        finally { tmp?.Dispose(); }
    }

    public SKBitmap ToBitmap()
    {
        var bmp = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var span = bmp.GetPixelSpan();
        int stride = bmp.RowBytes;
        for (int y = 0; y < Height; y++)
        {
            int o = y * stride, d = y * Width;
            for (int x = 0; x < Width; x++, o += 4)
            {
                byte v = Data[d + x];
                span[o] = v; span[o + 1] = v; span[o + 2] = v; span[o + 3] = 255;
            }
        }
        return bmp;
    }

    public Mask InkMask()
    {
        var m = new Mask(Width, Height);
        for (int i = 0; i < Data.Length; i++) m.Data[i] = Data[i] < InkThreshold ? (byte)1 : (byte)0;
        return m;
    }

    public PixelBox? ContentBBox() => InkMask().ContentBBox();

    /// <summary>Crop to a box (clamped to the image).</summary>
    public GrayImage Crop(PixelBox box)
    {
        int x0 = Math.Clamp(box.X0, 0, Width), x1 = Math.Clamp(box.X1, x0, Width);
        int y0 = Math.Clamp(box.Y0, 0, Height), y1 = Math.Clamp(box.Y1, y0, Height);
        int w = x1 - x0, h = y1 - y0;
        var d = new byte[w * h];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(Data, (y0 + y) * Width + x0, d, y * w, w);
        return new GrayImage(w, h, d);
    }

    /// <summary>Rotate counter-clockwise by 90/180/270 (PIL's ROTATE_90 convention).</summary>
    public GrayImage RotateCcw(int degrees)
    {
        degrees = ((degrees % 360) + 360) % 360;
        switch (degrees)
        {
            case 0: return this;
            case 180:
            {
                var r = new byte[Data.Length];
                for (int i = 0; i < Data.Length; i++) r[Data.Length - 1 - i] = Data[i];
                return new GrayImage(Width, Height, r);
            }
            case 90: // new (x', y') = (y, W-1-x); new size H x W
            {
                var r = new byte[Data.Length];
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                        r[(Width - 1 - x) * Height + y] = Data[y * Width + x];
                return new GrayImage(Height, Width, r);
            }
            case 270: // clockwise 90: (x', y') = (H-1-y, x)
            {
                var r = new byte[Data.Length];
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                        r[x * Height + (Height - 1 - y)] = Data[y * Width + x];
                return new GrayImage(Height, Width, r);
            }
            default: throw new ArgumentException("degrees must be a multiple of 90");
        }
    }

    /// <summary>Scale with Skia (cubic), used for the 1.5x retry.</summary>
    public GrayImage Resize(double scale)
    {
        int nw = Math.Max(1, (int)Math.Round(Width * scale)), nh = Math.Max(1, (int)Math.Round(Height * scale));
        using var src = ToBitmap();
        using var dst = new SKBitmap(new SKImageInfo(nw, nh, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var c = new SKCanvas(dst))
        using (var img = SKImage.FromBitmap(src))
        using (var paint = new SKPaint())
        {
            c.DrawImage(img, new SKRect(0, 0, nw, nh), new SKSamplingOptions(SKCubicResampler.CatmullRom), paint);
        }
        return FromBitmap(dst);
    }
}
