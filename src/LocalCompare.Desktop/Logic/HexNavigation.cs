using System.Globalization;
using LocalCompare.Core;

namespace LocalCompare.Desktop.Logic;

internal static class HexNavigation
{
    // 已按绝对偏移排序，可在任意滚动位置继续向前或向后寻找差异。
    public static int FindBlock(IReadOnlyList<HexDiffBlock> blocks, long offset, int direction)
    {
        if (blocks.Count == 0) return -1;
        int low = 0, high = blocks.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (blocks[mid].Offset < offset || (direction > 0 && blocks[mid].Offset == offset))
                low = mid + 1;
            else
                high = mid;
        }
        return direction > 0
            ? low == blocks.Count ? 0 : low
            : low == 0 ? blocks.Count - 1 : low - 1;
    }

    public static bool TryParseOffset(string input, long length, out long offset)
    {
        string text = input.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        return long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out offset)
            && offset >= 0 && offset < length;
    }
}
