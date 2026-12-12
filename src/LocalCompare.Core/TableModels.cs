namespace LocalCompare.Core;

public sealed record TableCompareOptions
{
    public char? Delimiter { get; init; }
    public bool HasHeader { get; init; } = true;
    /// <summary>有表头时指定作为表头的记录序号（从 1 开始），其之前的注释或说明行将作为前置行保留。</summary>
    public int HeaderRow { get; init; } = 1;
    /// <summary>有表头时按名称指定，无表头时按从 1 开始的列号指定。</summary>
    public IReadOnlyList<string> KeyColumns { get; init; } = [];
    /// <summary>仅应用到非主键列。未指定时按字符串比较。</summary>
    public decimal? NumericTolerance { get; init; }
    public bool IgnoreCase { get; init; }
    public bool IgnoreWhitespace { get; init; }
    public bool SortByKey { get; init; }
}

/// <summary>原文件中记录起始的物理行号从 1 开始。跨行字段中的换行仍属于字段内容。</summary>
public sealed record TableRow(int SourceRowNumber, IReadOnlyList<string> Cells, string LineEnding = "");

public sealed record DelimitedTable(
    IReadOnlyList<string> Headers,
    IReadOnlyList<TableRow> Rows,
    char Delimiter,
    bool HasHeader,
    string LineEnding = "\r\n",
    bool EndsWithLineEnding = false,
    IReadOnlyList<TableRow>? PreambleRows = null,
    string HeaderLineEnding = "");

public enum TableDiffKind
{
    Equal, Modified, LeftOnly, RightOnly, DuplicateKey, MissingKey
}

/// <summary>两侧索引均从 0 开始。缺失的列用 null 表示。</summary>
public sealed record TableColumnDiff(string Name, int? LeftIndex, int? RightIndex, bool IsKey)
{
    public bool HasDifferences => LeftIndex is null || RightIndex is null;
}

/// <summary>缺失值为 null，与实际存在的空字符串区分。</summary>
public sealed record TableCellDiff(
    string ColumnName, string? LeftValue, string? RightValue, TableDiffKind Kind, bool WithinTolerance = false)
{
    public bool HasDifferences => Kind != TableDiffKind.Equal;
}

public sealed record TableRowDiff(
    string Key, TableRow? Left, TableRow? Right, TableDiffKind Kind, IReadOnlyList<TableCellDiff> Cells)
{
    public bool DuplicateKey => Kind == TableDiffKind.DuplicateKey;
    public bool HasDifferences => Kind != TableDiffKind.Equal;
}

public sealed record TableDiffResult(
    DelimitedTable Left,
    DelimitedTable Right,
    TableCompareOptions Options,
    IReadOnlyList<TableColumnDiff> Columns,
    IReadOnlyList<TableRowDiff> Rows)
{
    public bool HasDifferences => Columns.Any(c => c.HasDifferences) || Rows.Any(r => r.HasDifferences);
}
