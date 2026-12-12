namespace LocalCompare.Core;

public enum DiffKind { Equal, Insert, Delete, Modify, UnimportantDiff }

/// <summary>从零开始的左闭右开区间。</summary>
public readonly record struct LineRange(int Start, int Count)
{
    public int End => Start + Count;
}

/// <summary>用于文本控件的 UTF-16 偏移和长度，端点均在完整文本元素边界上。</summary>
public readonly record struct InlineSpan(int Start, int Length);

/// <summary>行号从零开始，空引用代表仅用于对齐的占位。相同行的块编号为 -1。</summary>
public readonly record struct AlignedRow(
    int? LeftLine, int? RightLine, string? LeftRaw, string? RightRaw,
    DiffKind Kind, int BlockId, IReadOnlyList<InlineSpan> LeftSpans, IReadOnlyList<InlineSpan> RightSpans)
{
    public string? LeftText => LeftRaw is null ? null : TextLines.Content(LeftRaw);
    public string? RightText => RightRaw is null ? null : TextLines.Content(RightRaw);
    public string LeftEnding => TextLines.Ending(LeftRaw);
    public string RightEnding => TextLines.Ending(RightRaw);
}

public sealed record DiffBlock(int Id, LineRange Left, LineRange Right, DiffKind Kind, LineRange Rows);

/// <summary>文件级的编码差异独立于内容差异，不影响行对齐或复制。</summary>
public sealed record TextEncodingInfo(int CodePage, string WebName, bool HasBom);

public sealed class TextDiffResult(
    IReadOnlyList<AlignedRow> rows, IReadOnlyList<DiffBlock> blocks,
    IReadOnlyList<AlignedRow> visibleRows, bool isApproximate)
{
    public IReadOnlyList<AlignedRow> Rows { get; } = rows;
    public IReadOnlyList<AlignedRow> VisibleRows { get; } = visibleRows;
    public IReadOnlyList<DiffBlock> Blocks { get; } = blocks;
    public bool IsApproximate { get; } = isApproximate;
    public int ImportantDifferenceCount { get; } = blocks.Count(b => b.Kind != DiffKind.UnimportantDiff);
    public int UnimportantDifferenceCount => Blocks.Count - ImportantDifferenceCount;
    public bool HasDifferences => ImportantDifferenceCount > 0;
    public TextEncodingInfo? LeftEncoding { get; init; }
    public TextEncodingInfo? RightEncoding { get; init; }
    public bool HasEncodingDifference => LeftEncoding != RightEncoding;

    public IReadOnlyList<string> CopyBlock(int blockId, CopyDirection direction) =>
        Copy(Blocks[blockId].Rows, direction);

    /// <summary>参数为未过滤的 Rows 下标。返回的行保留换行符，可直接使用 string.Concat 还原。</summary>
    public IReadOnlyList<string> CopyLine(int rowIndex, CopyDirection direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowIndex, Rows.Count);
        return Copy(new LineRange(rowIndex, 1), direction);
    }

    public IReadOnlyList<string> CopyAll(CopyDirection direction) =>
        Copy(new LineRange(0, Rows.Count), direction);

    private IReadOnlyList<string> Copy(LineRange range, CopyDirection direction)
    {
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        var output = new List<string>();
        string separator = "";
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            bool copy = i >= range.Start && i < range.End;
            bool fromLeft = copy == (direction == CopyDirection.LeftToRight);
            var line = fromLeft ? row.LeftRaw : row.RightRaw;
            if (line is null) continue;
            if (separator.Length == 0) separator = TextLines.Ending(line);
            if (separator.Length == 0) separator = fromLeft ? row.RightEnding : row.LeftEnding;
            // 只在原本无换行的末行被移到正文中时补分隔符。
            if (output.Count > 0 && TextLines.Ending(output[^1]).Length == 0)
                output[^1] += separator.Length == 0 ? Environment.NewLine : separator;
            output.Add(line);
        }
        return output;
    }
}
