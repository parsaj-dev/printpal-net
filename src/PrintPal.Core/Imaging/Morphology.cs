namespace PrintPal.Core.Imaging;

/// <summary>A connected component: half-open bbox and pixel count.</summary>
public readonly record struct Component(int X0, int Y0, int X1, int Y1, int Area)
{
    public PixelBox Box => new(X0, Y0, X1, Y1);
}

public static class Morphology
{
    /// <summary>
    /// Binary closing (dilate then erode) with a k x k rectangular kernel, anchored at k/2 like
    /// OpenCV. Separable, O(pixels) via prefix sums. Pixels outside the image are ignored (OpenCV's
    /// default morphology border), so closing never erodes ink away at the page edge.
    /// </summary>
    public static Mask Close(Mask src, int k)
    {
        var d = Pass(src, k, dilate: true);
        return Pass(d, k, dilate: false);
    }

    private static Mask Pass(Mask src, int k, bool dilate)
    {
        // horizontal then vertical
        var tmp = Line(src, k, dilate, horizontal: true);
        return Line(tmp, k, dilate, horizontal: false);
    }

    private static Mask Line(Mask src, int k, bool dilate, bool horizontal)
    {
        int w = src.Width, h = src.Height;
        var dst = new Mask(w, h);
        int a = k / 2;
        int lines = horizontal ? h : w;
        int len = horizontal ? w : h;
        var pre = new int[len + 1];
        for (int l = 0; l < lines; l++)
        {
            for (int i = 0; i < len; i++)
            {
                int idx = horizontal ? l * w + i : i * w + l;
                pre[i + 1] = pre[i] + src.Data[idx];
            }
            for (int i = 0; i < len; i++)
            {
                int lo = Math.Max(0, i - a), hi = Math.Min(len, i - a + k); // [lo, hi)
                int sum = pre[hi] - pre[lo];
                bool on = dilate ? sum > 0 : sum == hi - lo;
                if (on) dst.Data[horizontal ? l * w + i : i * w + l] = 1;
            }
        }
        return dst;
    }

    /// <summary>8-connected components of a binary mask (label 0 background). Raster order of first pixel.</summary>
    public static List<Component> ConnectedComponents(Mask m)
    {
        int w = m.Width, h = m.Height;
        var seen = new bool[w * h];
        var result = new List<Component>();
        var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (m.Data[start] == 0 || seen[start]) continue;
            int x0 = w, y0 = h, x1 = -1, y1 = -1, area = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int px = p % w, py = p / w;
                area++;
                if (px < x0) x0 = px;
                if (px > x1) x1 = px;
                if (py < y0) y0 = py;
                if (py > y1) y1 = py;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = py + dy;
                    if (ny < 0 || ny >= h) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = px + dx;
                        if (nx < 0 || nx >= w) continue;
                        int q = ny * w + nx;
                        if (m.Data[q] != 0 && !seen[q]) { seen[q] = true; stack.Push(q); }
                    }
                }
            }
            result.Add(new Component(x0, y0, x1 + 1, y1 + 1, area));
        }
        return result;
    }
}
