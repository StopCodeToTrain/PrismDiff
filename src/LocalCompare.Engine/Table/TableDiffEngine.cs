using System.Globalization;
using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Table;

public sealed partial class TableDiffEngine
{
    private readonly DelimitedTableParser _parser = new();

    public async Task<TableDiffResult> CompareFilesAsync(string leftPath, string rightPath,
        TableCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        async Task<DelimitedTable> ReadTable(string path)
        {
            var file = await EncodingDetector.ReadTextAsync(path, cancellationToken).ConfigureAwait(false);
            return _parser.Parse(file.Text, options, cancellationToken);
        }

        var leftTask = Task.Run(() => ReadTable(leftPath), cancellationToken);
        var rightTask = Task.Run(() => ReadTable(rightPath), cancellationToken);
        await Task.WhenAll(leftTask, rightTask).ConfigureAwait(false);
        return Compare(leftTask.Result, rightTask.Result, options, cancellationToken);
    }

    public TableDiffResult Compare(string left, string right, TableCompareOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Compare(_parser.Parse(left, options, cancellationToken), _parser.Parse(right, options, cancellationToken),
            options, cancellationToken);

    public TableDiffResult Compare(DelimitedTable left, DelimitedTable right,
        TableCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new() { HasHeader = left.HasHeader };
        if (options.NumericTolerance is < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "数值容差不能为负数。");
        if (options.HasHeader != left.HasHeader || options.HasHeader != right.HasHeader)
            throw new ArgumentException("两侧表格和比较选项的表头设置必须一致。");

        var columns = AlignColumns(left, right, options, out var keys);
        var rows = new List<TableRowDiff>();
        foreach (var pair in AlignRows(left, right, keys, options, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cells = new TableCellDiff[columns.Length];
            for (int i = 0; i < columns.Length; i++)
            {
                var column = columns[i];
                string? a = Value(pair.Left, column.LeftIndex);
                string? b = Value(pair.Right, column.RightIndex);
                cells[i] = CompareCell(column, a, b, options);
            }

            var kind = pair.Group switch
            {
                { Pairs.Count: > 1 } => TableDiffKind.DuplicateKey,
                { } group when group.Key.Any(string.IsNullOrWhiteSpace) => TableDiffKind.MissingKey,
                _ when pair.Left == null => TableDiffKind.RightOnly,
                _ when pair.Right == null => TableDiffKind.LeftOnly,
                _ when cells.Any(c => c.HasDifferences) => TableDiffKind.Modified,
                _ => TableDiffKind.Equal
            };
            string label = pair.Group is null
                ? (rows.Count + 1).ToString(CultureInfo.InvariantCulture)
                : string.Join(" | ", keys.Select(k => pair.Left != null
                    ? Value(pair.Left, k.LeftIndex) : Value(pair.Right, k.RightIndex)));
            rows.Add(new TableRowDiff(label, pair.Left, pair.Right, kind, cells));
        }
        return new TableDiffResult(left, right, options, columns, rows);
    }

    private static string? Value(TableRow? row, int? index) =>
        row != null && index is int i && i < row.Cells.Count ? row.Cells[i] : null;

    private static string Normalize(string text, TableCompareOptions options)
    {
        if (options.IgnoreWhitespace && text.Any(char.IsWhiteSpace))
            text = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        return options.IgnoreCase ? text.ToUpperInvariant() : text;
    }

    private static TableCellDiff CompareCell(TableColumnDiff column, string? a, string? b,
        TableCompareOptions options)
    {
        if (a == b) return new(column.Name, a, b, TableDiffKind.Equal);
        if (a == null) return new(column.Name, a, b, TableDiffKind.RightOnly);
        if (b == null) return new(column.Name, a, b, TableDiffKind.LeftOnly);

        string x = Normalize(a, options), y = Normalize(b, options);
        if (x == y) return new(column.Name, a, b, TableDiffKind.Equal);
        if (!column.IsKey && options.NumericTolerance is decimal tolerance &&
            decimal.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) &&
            decimal.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            // 异号大数相减可能溢出。先保证较小数位于可加减范围内。
            if (m < n) (m, n) = (n, m);
            if (n < 0 ? m <= n + tolerance : m - n <= tolerance)
                return new(column.Name, a, b, TableDiffKind.Equal, WithinTolerance: true);
        }
        return new(column.Name, a, b, TableDiffKind.Modified);
    }

    // 重名列按出现次序匹配。超出表头宽度的字段只和相同位置的无名字段对齐。
    private readonly record struct ColumnId(string? Header, int Number);

    private static TableColumnDiff[] AlignColumns(DelimitedTable left, DelimitedTable right,
        TableCompareOptions options, out TableColumnDiff[] keys)
    {
        Dictionary<ColumnId, int> Index(DelimitedTable table)
        {
            var index = new Dictionary<ColumnId, int>();
            var counts = new Dictionary<string, int>();
            var width = table.Rows.Select(r => r.Cells.Count).Append(table.Headers.Count).Max();
            for (int i = 0; i < width; i++)
            {
                if (i >= table.Headers.Count) index.Add(new(null, i + 1), i);
                else
                {
                    string name = Normalize(table.Headers[i], options);
                    counts[name] = counts.GetValueOrDefault(name) + 1;
                    index.Add(new(name, counts[name]), i);
                }
            }
            return index;
        }

        var a = Index(left);
        var b = Index(right);
        var columns = a.Keys.Union(b.Keys).Select(id =>
        {
            int? x = a.TryGetValue(id, out var i) ? i : null;
            int? y = b.TryGetValue(id, out var j) ? j : null;
            string name = id.Header == null ? id.Number.ToString(CultureInfo.InvariantCulture) :
                x.HasValue ? left.Headers[i] : right.Headers[j];
            return new TableColumnDiff(name, x, y, false);
        }).ToArray();

        keys = new TableColumnDiff[options.KeyColumns.Count];
        for (int k = 0; k < keys.Length; k++)
        {
            string requested = options.KeyColumns[k];
            string name = Normalize(requested, options);
            var matches = columns.Select((c, i) => (c, i)).Where(t => Normalize(t.c.Name, options) == name).ToArray();
            if (matches.Length == 0 || (matches[0].c.LeftIndex == null && a.Count > 0) ||
                (matches[0].c.RightIndex == null && b.Count > 0))
                throw new ArgumentException($"找不到主键列“{requested}”。");
            if (matches.Length != 1 || matches[0].c.IsKey)
                throw new ArgumentException($"主键列“{requested}”重复，请指定唯一的列名。");
            int index = matches[0].i;
            keys[k] = columns[index] = columns[index] with { IsKey = true };
        }
        return columns;
    }

    private sealed class RowPair
    {
        public KeyGroup? Group { get; init; }
        public TableRow? Left { get; set; }
        public TableRow? Right { get; set; }
    }

    private sealed class KeyGroup(string?[] key)
    {
        public string?[] Key { get; } = key;
        public List<RowPair> Pairs { get; } = [];
        public int RightCount { get; set; }
    }

    private static IEnumerable<RowPair> AlignRows(DelimitedTable left, DelimitedTable right,
        TableColumnDiff[] keys, TableCompareOptions options, CancellationToken token)
    {
        if (keys.Length == 0)
            return Enumerable.Range(0, Math.Max(left.Rows.Count, right.Rows.Count)).Select(i => new RowPair
            {
                Left = i < left.Rows.Count ? left.Rows[i] : null,
                Right = i < right.Rows.Count ? right.Rows[i] : null
            });

        // 每一组的第 n 条左记录只和第 n 条右记录配对。默认按左表顺序，右侧多出的行排在末尾。
        var comparer = new KeyComparer();
        var groups = new Dictionary<string?[], KeyGroup>(comparer);
        var pairs = new List<RowPair>();
        void AddRows(DelimitedTable table, bool isLeft)
        {
            foreach (var row in table.Rows)
            {
                token.ThrowIfCancellationRequested();
                var key = new string?[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    var value = Value(row, isLeft ? keys[i].LeftIndex : keys[i].RightIndex);
                    key[i] = value == null ? null : Normalize(value, options);
                }
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new(key));
                int occurrence = isLeft ? group.Pairs.Count : group.RightCount++;
                if (occurrence == group.Pairs.Count)
                {
                    var pair = new RowPair { Group = group };
                    group.Pairs.Add(pair);
                    pairs.Add(pair);
                }
                if (isLeft) group.Pairs[occurrence].Left = row;
                else group.Pairs[occurrence].Right = row;
            }
        }
        AddRows(left, true);
        AddRows(right, false);
        return options.SortByKey ? pairs.OrderBy(p => p.Group!.Key, comparer) : pairs;
    }

    // 比较各字段而非拼接后的展示文本，避免字段本身含分隔符时出现键碰撞。
    private sealed class KeyComparer : IEqualityComparer<string?[]>, IComparer<string?[]>
    {
        public bool Equals(string?[]? x, string?[]? y) => Compare(x, y) == 0;

        public int Compare(string?[]? x, string?[]? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                int result = string.CompareOrdinal(x[i], y[i]);
                if (result != 0) return result;
            }
            return x.Length.CompareTo(y.Length);
        }

        public int GetHashCode(string?[] values)
        {
            var hash = new HashCode();
            foreach (var field in values) hash.Add(field, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
}
