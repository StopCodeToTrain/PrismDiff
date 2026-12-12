using LocalCompare.Core;

namespace LocalCompare.Desktop.Logic;

/// <summary>左右两侧共享同一行。展开状态与筛选独立，保留匹配项的父目录用于定位。</summary>
internal sealed class FolderTree
{
    private readonly List<FolderLine> _lines = [];

    public FolderTree(FolderDiffResult result, CancellationToken token = default)
    {
        var parents = new Stack<FolderLine>();
        foreach (var node in result.EnumerateNodes(FolderFilterMode.All))
        {
            token.ThrowIfCancellationRequested();
            int depth = node.RelativePath.Count(c => c is '/' or '\\');
            while (parents.Count > depth) parents.Pop();
            var line = new FolderLine(node, parents.Count == 0 ? null : parents.Peek(), _lines.Count);
            _lines.Add(line);
            if (node.Children.Count > 0) parents.Push(line);
        }
        Filter(result.Options.FilterMode);
    }

    public void Filter(FolderFilterMode filter)
    {
        foreach (var line in _lines)
        {
            line.Matches = line.Node.Matches(filter);
            line.HasChildren = false;
        }
        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            var line = _lines[i];
            if (line.Parent != null && (line.Matches || line.HasChildren))
                line.Parent.HasChildren = true;
        }
    }

    public List<FolderLine> Visible()
    {
        var rows = new List<FolderLine>();
        int hiddenBelow = int.MaxValue;
        foreach (var line in _lines)
        {
            if (line.Depth > hiddenBelow || (!line.Matches && !line.HasChildren)) continue;
            rows.Add(line);
            hiddenBelow = line.Expanded ? int.MaxValue : line.Depth;
        }
        return rows;
    }

    public void ExpandAll(bool expand)
    {
        foreach (var line in _lines) line.Expanded = expand;
    }

    public FolderLine? Find(FolderLine? current, int direction, string? search = null)
    {
        int i = current?.Index ?? (direction > 0 ? -1 : 0);
        for (int count = 0; count < _lines.Count; count++)
        {
            i = (i + direction + _lines.Count) % _lines.Count;
            var line = _lines[i];
            if (!line.Matches) continue;
            if (string.IsNullOrEmpty(search)
                ? line.Node.Children.Count != 0 || line.Node.Status == FolderDiffStatus.Identical
                : !line.Node.RelativePath.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            for (var ancestor = line.Parent; ancestor != null; ancestor = ancestor.Parent)
                ancestor.Expanded = true;
            return line;
        }
        return null;
    }
}

internal sealed class FolderLine(FolderDiffNode node, FolderLine? parent, int index)
{
    public FolderDiffNode Node { get; } = node;
    public FolderLine? Parent { get; } = parent;
    public int Index { get; } = index;
    public int Depth { get; } = parent == null ? 0 : parent.Depth + 1;
    public double Indent => Depth * 16;
    public bool Expanded { get; set; } = true;
    public bool HasChildren { get; set; }
    public bool Matches { get; set; }
    public string Chevron => !HasChildren ? "" : Expanded ? "▾" : "▸";
    public string LeftSize => Size(Node.Left);
    public string RightSize => Size(Node.Right);
    public string LeftTime => Time(Node.Left);
    public string RightTime => Time(Node.Right);
    public string Symbol => Node.Status switch
    {
        FolderDiffStatus.Identical => "=",
        FolderDiffStatus.LeftOnly => "→",
        FolderDiffStatus.RightOnly => "←",
        FolderDiffStatus.NewerLeft => ">",
        FolderDiffStatus.NewerRight => "<",
        FolderDiffStatus.Different => "≠",
        _ => "!"
    };
    public string Detail => Node.Error ?? (Node.Children.Count == 0 ? Node.StatusText :
        $"{Node.StatusText} · 差异 {Node.DifferenceCount:N0} · 相同 {Node.IdenticalCount:N0} · 错误 {Node.ErrorCount:N0}");

    private static string Time(FolderEntry? entry) =>
        entry == null || entry.LastWriteTimeUtc == default ? "" : entry.LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    private static string Size(FolderEntry? entry) => entry is { IsDirectory: false } ? Bytes(entry.Size) : "";

    public static string Bytes(long size) => size switch
    {
        >= 1L << 30 => $"{size / (double)(1L << 30):N2} GB",
        >= 1L << 20 => $"{size / (double)(1L << 20):N1} MB",
        >= 1024 => $"{size / 1024d:N1} KB",
        _ => $"{size:N0} B"
    };
}
