using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Table;

public sealed partial class TableDiffEngine
{
    public Task WriteAsync(string path, DelimitedTable table, CancellationToken cancellationToken = default) =>
        SafeFileWriter.WriteExactAsync(path, _parser.Serialize(table, cancellationToken: cancellationToken),
            cancellationToken: cancellationToken);

    /// <summary>行列索引从 0 开始，指向当前比较结果。复制只生成内存中的新结果，不写入磁盘。</summary>
    public TableDiffResult CopyRow(TableDiffResult result, int rowIndex, CopyDirection direction,
        CancellationToken cancellationToken = default) =>
        Copy(result, rowIndex, null, direction, cancellationToken);

    public TableDiffResult CopyCell(TableDiffResult result, int rowIndex, int columnIndex,
        CopyDirection direction, CancellationToken cancellationToken = default) =>
        Copy(result, rowIndex, columnIndex, direction, cancellationToken);

    private TableDiffResult Copy(TableDiffResult result, int rowIndex, int? columnIndex,
        CopyDirection direction, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (rowIndex < 0 || rowIndex >= result.Rows.Count)
            throw new ArgumentOutOfRangeException(nameof(rowIndex), "行号超出比较结果的范围。");
        if (columnIndex < 0 || columnIndex >= result.Columns.Count)
            throw new ArgumentOutOfRangeException(nameof(columnIndex), "列号超出比较结果的范围。");
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction), "复制方向无效。");

        bool forward = direction == CopyDirection.LeftToRight;
        var source = forward ? result.Left : result.Right;
        var target = forward ? result.Right : result.Left;
        var pair = result.Rows[rowIndex];
        var from = (forward ? pair.Left : pair.Right) ?? throw new InvalidOperationException("源侧缺少此行。");
        var to = forward ? pair.Right : pair.Left;
        var rows = target.Rows.ToList();
        var headers = target.Headers.ToList();
        if (to == null && result.Options.KeyColumns.Count == 0)
        {
            // 按行号复制到较短的表时，补齐前面的空行，保持行号对应关系。
            while (rows.Count < rowIndex) rows.Add(new TableRow(0, [""]));
        }

        var cells = to?.Cells.ToList() ?? [];
        int firstUnnamed = int.MaxValue;
        for (int i = 0; i < result.Columns.Count; i++)
        {
            var column = result.Columns[i];
            // 单元格复制新增一条记录时，同时补上定位它所需的主键。
            if (columnIndex != null && i != columnIndex && !(to == null && column.IsKey)) continue;
            int? sourceIndex = forward ? column.LeftIndex : column.RightIndex;
            int? destinationIndex = forward ? column.RightIndex : column.LeftIndex;
            if (sourceIndex is not int s || s >= from.Cells.Count)
            {
                if (columnIndex == i) throw new InvalidOperationException("源侧缺少此单元格。");
                continue;
            }

            int destination;
            if (destinationIndex is int d) destination = d;
            else if (s < source.Headers.Count)
            {
                destination = headers.Count;
                headers.Add(source.Headers[s]);
            }
            else destination = s;

            if (s >= source.Headers.Count) firstUnnamed = Math.Min(firstUnnamed, destination);
            while (cells.Count <= destination) cells.Add("");
            cells[destination] = from.Cells[s];
        }

        // 未命名的多余字段不能在添加表头时被悄悄改名，或覆盖目标已有的命名字段。
        if (firstUnnamed < headers.Count || (headers.Count > target.Headers.Count &&
            target.Rows.Any(r => r.Cells.Count > target.Headers.Count)))
            throw new InvalidOperationException("无表头字段和目标列位置冲突，请先补齐表头。");
        if (to == null) rows.Add(new TableRow(0, cells));
        else rows[rows.IndexOf(to)] = to with { Cells = cells };

        // 重新解析目标侧，让插入记录和跨行文本之后的物理行号也与写回文件保持一致。
        var edited = target with { Headers = headers, Rows = rows };
        var updated = _parser.Parse(_parser.Serialize(edited, cancellationToken: token),
            result.Options with { Delimiter = target.Delimiter }, token);
        return forward
            ? Compare(source, updated, result.Options, token)
            : Compare(updated, source, result.Options, token);
    }
}
