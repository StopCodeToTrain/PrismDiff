namespace LocalCompare.Desktop.Logic;

/// <summary>左上角对齐、无行填充的 BGRA32 像素，缺失的整张图片以 null 表示。</summary>
internal sealed class PixelFrame
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }

    public PixelFrame(int width, int height, byte[] bgra)
    {
        if (bgra.Length != CheckSize(width, height) * 4)
            throw new ArgumentException("像素数据长度与分辨率不一致。", nameof(bgra));
        Width = width;
        Height = height;
        Bgra = bgra;
    }

    // 8K 图片可以完整比较。先限制解码和差异画布，避免极长、极宽的异形图耗尽内存。
    public static int CheckSize(int width, int height)
    {
        const int maxPixels = 64 * 1024 * 1024;
        if (width <= 0 || height <= 0 || (long)width * height > maxPixels)
            throw new ArgumentOutOfRangeException(nameof(width), $"图片或对齐画布过大（{width} × {height}），最多支持 {maxPixels:N0} 像素。");
        return width * height;
    }
}

/// <summary>缓存每像素最大通道差及直方图。拖动容差只查询直方图，热图按需生成。</summary>
internal sealed class PixelComparison
{
    private readonly byte[] _delta;
    private readonly int[] _histogram = new int[256];
    private readonly byte[] _gray;
    private readonly int _leftWidth, _rightWidth, _leftHeight, _rightHeight;
    private readonly int _overlapWidth;
    private readonly int _overlapHeight;
    private readonly int _missing;
    public int Width { get; }
    public int Height { get; }
    public int Total { get; }

    public PixelComparison(PixelFrame? left, PixelFrame? right, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        _leftWidth = left?.Width ?? 0;
        _leftHeight = left?.Height ?? 0;
        _rightWidth = right?.Width ?? 0;
        _rightHeight = right?.Height ?? 0;
        Width = Math.Max(_leftWidth, _rightWidth);
        Height = Math.Max(_leftHeight, _rightHeight);
        _delta = new byte[PixelFrame.CheckSize(Width, Height)];
        _overlapWidth = Math.Min(_leftWidth, _rightWidth);
        _overlapHeight = Math.Min(_leftHeight, _rightHeight);
        // 统计两图并集，既不裁掉单边区域，也不计入两侧都没有的空角。
        int overlap = _overlapWidth * _overlapHeight;
        _gray = new byte[overlap];
        Total = (left?.Bgra.Length ?? 0) / 4 + (right?.Bgra.Length ?? 0) / 4 - overlap;
        _missing = Total - overlap;
        if (left is null || right is null) return;

        for (int y = 0; y < _overlapHeight; y++)
        {
            token.ThrowIfCancellationRequested();
            int a = y * left.Width * 4, b = y * right.Width * 4;
            for (int x = 0; x < _overlapWidth; x++, a += 4, b += 4)
            {
                if ((x & 0x3fff) == 0) token.ThrowIfCancellationRequested();
                int d = 0;
                for (int c = 0; c < 4; c++)
                    d = Math.Max(d, Math.Abs(left.Bgra[a + c] - right.Bgra[b + c]));
                _delta[y * Width + x] = (byte)d;
                _histogram[d]++;
                // 只留下热图所需的明度，不额外持有两张原图的 BGRA 副本。
                var src = left.Bgra;
                _gray[y * _overlapWidth + x] = (byte)(29 + (src[a] + 2 * src[a + 1] + src[a + 2]) * src[a + 3] / (16 * 255));
            }
        }
    }

    public int CountAbove(byte tolerance)
    {
        int count = _missing;
        for (int i = tolerance + 1; i < _histogram.Length; i++) count += _histogram[i];
        return count;
    }

    public byte[] Heatmap(byte tolerance, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        byte[] pixels = new byte[_delta.Length * 4];
        for (int y = 0; y < Height; y++)
        {
            token.ThrowIfCancellationRequested();
            int width = Math.Max(y < _leftHeight ? _leftWidth : 0, y < _rightHeight ? _rightWidth : 0);
            for (int x = 0; x < width; x++)
            {
                if ((x & 0x3fff) == 0) token.ThrowIfCancellationRequested();
                int p = y * Width + x, i = p * 4;
                int d = _delta[p];
                pixels[i + 3] = 255;
                if (x >= _overlapWidth || y >= _overlapHeight)
                {
                    // 紫色标记只有一侧存在的区域，两侧均为空的角落保持透明。
                    pixels[i] = 228;
                    pixels[i + 1] = 99;
                    pixels[i + 2] = 179;
                }
                else if (d > tolerance)
                {
                    // 可见差异从琥珀色过渡到红色。
                    pixels[i] = 42;
                    pixels[i + 1] = (byte)(196 - d * 155 / 255);
                    pixels[i + 2] = 255;
                }
                else
                {
                    // 以左图明度作为暗底，便于在热图中定位。
                    byte gray = _gray[y * _overlapWidth + x];
                    pixels[i] = (byte)(gray + 12);
                    pixels[i + 1] = (byte)(gray + 5);
                    pixels[i + 2] = gray;
                }
            }
        }
        return pixels;
    }
}
