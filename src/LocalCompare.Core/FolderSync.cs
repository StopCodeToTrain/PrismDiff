namespace LocalCompare.Core;

public enum FolderSide { Left, Right }
public enum FolderSyncMode { MirrorLeftToRight, MirrorRightToLeft, UpdateBoth }
public enum SyncActionType
{
    CreateDirectory, CopyLeftToRight, CopyRightToLeft, ReplaceLeft, ReplaceRight,
    DeleteLeft, DeleteRight, Skip, Conflict
}

public sealed record SyncAction(
    SyncActionType Type, string RelativePath, string? SourcePath, string? TargetPath,
    bool IsDirectory, long Bytes, string? Reason = null)
{
    public bool IsDelete => Type is SyncActionType.DeleteLeft or SyncActionType.DeleteRight;
    public bool IsReplace => Type is SyncActionType.ReplaceLeft or SyncActionType.ReplaceRight;
}

public enum SyncActionStatus { Succeeded, Failed, Skipped, Conflict, Cancelled }

public sealed record SyncActionResult(SyncAction Action, SyncActionStatus Status, string? Message = null);

public sealed class SyncResult(IReadOnlyList<SyncActionResult> results)
{
    public IReadOnlyList<SyncActionResult> Results { get; } = results;
    public int SucceededCount { get; } = results.Count(x => x.Status == SyncActionStatus.Succeeded);
    public int FailedCount { get; } = results.Count(x => x.Status == SyncActionStatus.Failed);
    public int ConflictCount { get; } = results.Count(x => x.Status == SyncActionStatus.Conflict);
    public int SkippedCount { get; } = results.Count(x => x.Status == SyncActionStatus.Skipped);
    public int CancelledCount { get; } = results.Count(x => x.Status == SyncActionStatus.Cancelled);
    public bool Succeeded => FailedCount == 0 && ConflictCount == 0 && CancelledCount == 0;
}
