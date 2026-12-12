using LocalCompare.Core;

namespace LocalCompare.Engine.Folder;

internal sealed record SyncStep(SyncAction Action, FolderEntry? Source = null, FolderEntry? Target = null,
    string? SourceHash = null, string? TargetHash = null, string? ExpectedAbsentPath = null);

/// <summary>预览和内部版本快照一同生成，执行时只接受服务生成的计划。</summary>
public sealed class SyncPlan
{
    internal IReadOnlyList<SyncStep> Steps { get; }
    internal string ResolvedLeft { get; }
    internal string ResolvedRight { get; }
    public string LeftPath { get; }
    public string RightPath { get; }
    public IReadOnlyList<SyncAction> Actions { get; }
    public int CreateDirectoryCount => Actions.Count(a => a.Type == SyncActionType.CreateDirectory);
    public int CopyCount => Actions.Count(a => a.Type is SyncActionType.CopyLeftToRight or SyncActionType.CopyRightToLeft);
    public int ReplaceCount => Actions.Count(a => a.IsReplace);
    public int DeleteCount => Actions.Count(a => a.IsDelete);
    public int ConflictCount => Actions.Count(a => a.Type == SyncActionType.Conflict);
    public int SkipCount => Actions.Count(a => a.Type == SyncActionType.Skip);
    public long TransferBytes => Actions.Sum(a => a.Bytes);

    internal SyncPlan(string leftPath, string rightPath, string resolvedLeft, string resolvedRight,
        List<SyncStep> steps)
    {
        LeftPath = leftPath;
        RightPath = rightPath;
        ResolvedLeft = resolvedLeft;
        ResolvedRight = resolvedRight;
        Steps = steps.AsReadOnly();
        Actions = Array.AsReadOnly(steps.Select(s => s.Action).ToArray());
    }
}
