using System.Globalization;
using LocalCompare.Core;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Table;

namespace LocalCompare.Desktop.Logic;

internal enum TableFilter { All, Differences, LeftOnly, RightOnly, Duplicate, Missing }

/// <summary>视图索引会受筛选影响，写操作始终使用原始结果中的行号。</summary>
internal sealed record TableLine(int Index, TableRowDiff Pair)
{
    public string Label => Pair.Kind switch
    {
        TableDiffKind.LeftOnly => "仅左侧",
        TableDiffKind.RightOnly => "仅右侧",
        TableDiffKind.Modified => "不同",
        TableDiffKind.DuplicateKey => "! 重复键",
        TableDiffKind.MissingKey => "! 缺少键",
        _ => "相同"
    };

    public bool Matches(TableFilter filter) => filter switch
    {
        TableFilter.Differences => Pair.HasDifferences,
        TableFilter.LeftOnly => Pair.Kind == TableDiffKind.LeftOnly,
        TableFilter.RightOnly => Pair.Kind == TableDiffKind.RightOnly,
        TableFilter.Duplicate => Pair.DuplicateKey,
        TableFilter.Missing => Pair.Kind == TableDiffKind.MissingKey,
        _ => true
    };

    public int FindColumn(string? search = null)
    {
        for (int i = 0; i < Pair.Cells.Count; i++)
        {
            var cell = Pair.Cells[i];
            if (string.IsNullOrEmpty(search) ? cell.HasDifferences :
                cell.LeftValue?.Contains(search, StringComparison.OrdinalIgnoreCase) == true ||
                cell.RightValue?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)
                return i;
        }
        return -1;
    }
}

internal sealed class TableDocument
{
    private readonly TableDiffEngine _engine = new();
    private readonly Source _left;
    private readonly Source _right;
    private sealed class Source(string path, FileVersion? version)
    {
        public string Path { get; } = path;
        public FileVersion? Version { get; set; } = version;
        public bool Dirty { get; set; }
    }

    public TableDiffResult Result { get; private set; }
    public bool LeftDirty => _left.Dirty;
    public bool RightDirty => _right.Dirty;
    public bool SameFile { get; }

    private TableDocument(Source left, Source right, TableDiffResult result)
    {
        _left = left;
        _right = right;
        SameFile = Workspace.SamePath(left.Path, right.Path);
        Result = result;
    }

    public static TableCompareOptions ReadOptions(TableCompareOptions options, string keys, string tolerance)
    {
        decimal? limit = null;
        if (!string.IsNullOrWhiteSpace(tolerance))
        {
            if (!decimal.TryParse(tolerance, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) || parsed < 0)
                throw new ArgumentException("数值容差应为非负数，例如 0.001。留空表示严格比较。");
            limit = parsed;
        }
        var columns = keys.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return options with { KeyColumns = columns, NumericTolerance = limit };
    }

    public static async Task<TableDocument> LoadAsync(string left, string right, TableCompareOptions options,
        CancellationToken token)
    {
        var parser = new DelimitedTableParser();
        async Task<(Source Source, DelimitedTable Table)> Read(string path)
        {
            var version = FileVersion.Capture(path);
            DelimitedTable table;
            try
            {
                var file = await EncodingDetector.ReadTextAsync(path, token).ConfigureAwait(false);
                table = parser.Parse(file.Text, options, token);
            }
            catch (Exception ex) when (version == null && ex is FileNotFoundException or DirectoryNotFoundException)
            {
                char delimiter = Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
                table = parser.Parse("", options with { Delimiter = options.Delimiter ?? delimiter }, token);
            }
            if (version != FileVersion.Capture(path)) throw new IOException($"读取时文件发生变化，请重新比较。{path}");
            return (new Source(path, version), table);
        }
        var a = await Read(left).ConfigureAwait(false);
        var b = await Read(right).ConfigureAwait(false);
        if (a.Source.Version == null && b.Source.Version == null)
            throw new FileNotFoundException("左右文件均不存在。");
        return new(a.Source, b.Source, new TableDiffEngine().Compare(a.Table, b.Table, options, token));
    }

    public void Copy(int index, int? column, CopyDirection direction, CancellationToken token)
    {
        if (SameFile) throw new InvalidOperationException("左右路径指向同一文件。");
        Result = column.HasValue
            ? _engine.CopyCell(Result, index, column.Value, direction, token)
            : _engine.CopyRow(Result, index, direction, token);
        (direction == CopyDirection.LeftToRight ? _right : _left).Dirty = true;
    }

    public string? MissingParent(bool left)
    {
        var source = left ? _left : _right;
        var directory = Path.GetDirectoryName(source.Path);
        return source.Version == null && !Directory.Exists(directory) ? directory : null;
    }

    public async Task SaveAsync(bool left, CancellationToken token)
    {
        var source = left ? _left : _right;
        if (!source.Dirty) return;
        var table = left ? Result.Left : Result.Right;
        var text = new DelimitedTableParser().Serialize(table, cancellationToken: token);
        await SafeFileWriter.WriteExactIfUnchangedAsync(source.Path, text, null, source.Version, token)
            .ConfigureAwait(false);
        source.Version = FileVersion.Capture(source.Path);
        source.Dirty = false;
    }
}
