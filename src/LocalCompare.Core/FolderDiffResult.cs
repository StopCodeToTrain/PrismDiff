namespace LocalCompare.Core;

public sealed record FolderEntry(
    string FullPath, bool IsDirectory, long Size, DateTime LastWriteTimeUtc, bool IsReadOnly);

public sealed class FolderDiffNode
{
    public string RelativePath { get; }
    public string Name => Path.GetFileName(RelativePath);
    public FolderEntry? Left { get; }
    public FolderEntry? Right { get; }
    public bool IsDirectory => Left?.IsDirectory == true || Right?.IsDirectory == true;
    public FolderDiffStatus Status { get; }
    public string? Error { get; }
    public IReadOnlyList<FolderDiffNode> Children { get; }
    public bool HasExcludedEntries { get; }
    public int FileCount { get; }
    public int DirectoryCount { get; }
    public int IdenticalCount { get; }
    public int DifferenceCount { get; }
    public int LeftOnlyCount { get; }
    public int RightOnlyCount { get; }
    public int ErrorCount { get; }
    public bool HasDifferences => DifferenceCount > 0;
    public string StatusText => Status switch
    {
        FolderDiffStatus.Identical => "相同",
        FolderDiffStatus.Different => "不同",
        FolderDiffStatus.LeftOnly => "仅左侧",
        FolderDiffStatus.RightOnly => "仅右侧",
        FolderDiffStatus.NewerLeft => "左侧较新",
        FolderDiffStatus.NewerRight => "右侧较新",
        FolderDiffStatus.TypeConflict => "类型冲突",
        _ => "读取失败"
    };

    /// <summary>差异与相同项按文件、空目录及冲突项计数，父目录只汇总子项，不重复产生差异。</summary>
    public FolderDiffNode(string relativePath, FolderEntry? left, FolderEntry? right,
        FolderDiffStatus status, IReadOnlyList<FolderDiffNode> children, string? error = null,
        bool hasExcludedEntries = false)
    {
        RelativePath = relativePath;
        Left = left;
        Right = right;
        Children = children;
        Error = error;
        HasExcludedEntries = hasExcludedEntries;
        Status = status;
        if (relativePath.Length > 0)
        {
            if (IsDirectory) DirectoryCount++;
            else FileCount++;
            if (children.Count == 0)
            {
                if (status == FolderDiffStatus.Identical) IdenticalCount++;
                else if (status == FolderDiffStatus.Error) ErrorCount++;
                else DifferenceCount++;
                if (status == FolderDiffStatus.LeftOnly) LeftOnlyCount++;
                if (status == FolderDiffStatus.RightOnly) RightOnlyCount++;
            }
        }
        foreach (var child in children)
        {
            FileCount += child.FileCount;
            DirectoryCount += child.DirectoryCount;
            IdenticalCount += child.IdenticalCount;
            DifferenceCount += child.DifferenceCount;
            LeftOnlyCount += child.LeftOnlyCount;
            RightOnlyCount += child.RightOnlyCount;
            ErrorCount += child.ErrorCount;
            HasExcludedEntries |= child.HasExcludedEntries;
        }
        if (Status == FolderDiffStatus.Identical && (HasDifferences || ErrorCount > 0))
            Status = FolderDiffStatus.Different;
    }

    public bool Matches(FolderFilterMode filter) => filter switch
    {
        FolderFilterMode.All => true,
        FolderFilterMode.Differences => Status != FolderDiffStatus.Identical,
        FolderFilterMode.Identical => Status == FolderDiffStatus.Identical,
        FolderFilterMode.LeftOnly => Status == FolderDiffStatus.LeftOnly,
        FolderFilterMode.RightOnly => Status == FolderDiffStatus.RightOnly,
        FolderFilterMode.NewerLeft => Status == FolderDiffStatus.NewerLeft,
        FolderFilterMode.NewerRight => Status == FolderDiffStatus.NewerRight,
        _ => throw new ArgumentOutOfRangeException(nameof(filter))
    };
}

public sealed record FolderDiffResult(
    string LeftPath, string RightPath, FolderCompareOptions Options, FolderDiffNode Root)
{
    public bool HasDifferences => Root.HasDifferences;
    public int FileCount => Root.FileCount;
    public int DirectoryCount => Root.DirectoryCount;
    public int DifferenceCount => Root.DifferenceCount;
    public int IdenticalCount => Root.IdenticalCount;
    public int LeftOnlyCount => Root.LeftOnlyCount;
    public int RightOnlyCount => Root.RightOnlyCount;
    public int ErrorCount => Root.ErrorCount;

    /// <summary>按树形顺序遍历符合筛选条件的条目，不含根目录。筛选不改变原树和统计。</summary>
    public IEnumerable<FolderDiffNode> EnumerateNodes(FolderFilterMode? filter = null)
    {
        var pending = new Stack<FolderDiffNode>();
        pending.Push(Root);
        while (pending.TryPop(out var node))
        {
            if (node != Root && node.Matches(filter ?? Options.FilterMode)) yield return node;
            for (int i = node.Children.Count - 1; i >= 0; i--)
                pending.Push(node.Children[i]);
        }
    }
}
