using System.Buffers;
using System.Security.Cryptography;
using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Folder;

public sealed class FolderSyncService
{
    public SyncPlan CreatePlan(FolderDiffResult result, FolderSyncMode mode,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        return BuildPlan(result, mode, null, null, null, cancellationToken);
    }

    public Task<SyncPlan> CreatePlanAsync(FolderDiffResult result, FolderSyncMode mode,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => CreatePlan(result, mode, cancellationToken), cancellationToken);

    public SyncPlan CreateCopyPlan(FolderDiffResult result, string relativePath,
        CopyDirection direction, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        return BuildPlan(result, null, relativePath, direction, null, cancellationToken);
    }

    public SyncPlan CreateDeletePlan(FolderDiffResult result, string relativePath,
        FolderSide side, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (!Enum.IsDefined(side)) throw new ArgumentOutOfRangeException(nameof(side));
        return BuildPlan(result, null, relativePath, null, side, cancellationToken);
    }

    public Task<SyncResult> CopyAsync(FolderDiffResult result, string relativePath, CopyDirection direction,
        bool allowReadOnly = false, CancellationToken cancellationToken = default) =>
        Task.Run(() => ExecuteAsync(CreateCopyPlan(result, relativePath, direction, cancellationToken),
            allowReadOnly, cancellationToken), cancellationToken);

    public Task<SyncResult> DeleteAsync(FolderDiffResult result, string relativePath, FolderSide side,
        bool allowReadOnly = false, CancellationToken cancellationToken = default) =>
        Task.Run(() => ExecuteAsync(CreateDeletePlan(result, relativePath, side, cancellationToken),
            allowReadOnly, cancellationToken), cancellationToken);

    private static SyncPlan BuildPlan(FolderDiffResult result, FolderSyncMode? mode, string? selection,
        CopyDirection? copy, FolderSide? delete, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string left = FolderPaths.GetRoot(result.LeftPath), right = FolderPaths.GetRoot(result.RightPath);
        string resolvedLeft = WindowsPaths.GetFinalPath(left), resolvedRight = WindowsPaths.GetFinalPath(right);
        if (FolderPaths.Contains(left, right) || FolderPaths.Contains(right, left) ||
            FolderPaths.Contains(resolvedLeft, resolvedRight) || FolderPaths.Contains(resolvedRight, resolvedLeft))
            throw new InvalidOperationException("同步目录不能相同或相互嵌套。");
        var steps = new List<SyncStep>();
        var deletions = new List<SyncStep>();
        var protectedDirectories = new HashSet<string>(FolderPaths.Comparer);
        selection = selection?.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        bool found = selection is null;
        // 先访问子项，以便在预览时就排除含有隐藏项的待删目录。
        foreach (var node in result.EnumerateNodes(FolderFilterMode.All).Reverse())
        {
            token.ThrowIfCancellationRequested();
            string relative = node.RelativePath;
            if (selection != null && !FolderPaths.Comparer.Equals(selection, relative) &&
                !relative.StartsWith(selection + Path.DirectorySeparatorChar,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;
            if (FolderPaths.Comparer.Equals(relative, selection)) found = true;
            string parent = Path.GetDirectoryName(relative) ?? "";
            if (!node.Matches(result.Options.FilterMode))
            {
                protectedDirectories.Add(parent);
                continue;
            }

            if (node.Status is FolderDiffStatus.TypeConflict or FolderDiffStatus.Error)
            {
                steps.Add(Notice(node, SyncActionType.Conflict, node.Error ?? "文件和目录类型冲突。"));
                protectedDirectories.Add(parent);
                continue;
            }
            if (mode != null && node.Status == FolderDiffStatus.Identical) continue;
            if (mode == FolderSyncMode.UpdateBoth && !node.IsDirectory && node.Status == FolderDiffStatus.Different)
            {
                steps.Add(Notice(node, SyncActionType.Conflict, "文件不同，但在时间容差内无法判断哪侧较新。"));
                continue;
            }
            bool toRight = mode switch
            {
                FolderSyncMode.MirrorLeftToRight => true,
                FolderSyncMode.MirrorRightToLeft => false,
                FolderSyncMode.UpdateBoth => node.Status is FolderDiffStatus.NewerLeft or FolderDiffStatus.LeftOnly,
                _ => copy == CopyDirection.LeftToRight || delete == FolderSide.Right
            };
            var source = toRight ? node.Left : node.Right;
            var target = toRight ? node.Right : node.Left;
            if (delete != null && target == null || copy != null && source == null)
            {
                if (FolderPaths.Comparer.Equals(relative, selection))
                    steps.Add(Notice(node, SyncActionType.Conflict, "指定侧不存在所选项目。"));
                continue;
            }
            bool deleting = delete != null || source is null;
            if (!deleting && node.IsDirectory && target != null) continue;
            if (deleting && node.IsDirectory && (node.HasExcludedEntries || protectedDirectories.Contains(relative)))
            {
                protectedDirectories.Add(parent);
                steps.Add(Notice(node, SyncActionType.Skip, "保留含排除项、隐藏项或异常项的目录。"));
                continue;
            }
            try
            {
                string from = FolderPaths.ChildPath(toRight ? left : right, relative);
                string to = FolderPaths.ChildPath(toRight ? right : left, relative);
                if (delete is null) VerifyPath(from, source);
                VerifyPath(to, target);
                string? targetHash = Hash(target, token);
                if (deleting)
                {
                    var type = toRight ? SyncActionType.DeleteRight : SyncActionType.DeleteLeft;
                    var action = new SyncAction(type, relative, null, to, node.IsDirectory, 0);
                    deletions.Add(new(action, null, target, null, targetHash, delete == null ? from : null));
                }
                else
                {
                    var type = node.IsDirectory ? SyncActionType.CreateDirectory
                        : target is null ? toRight ? SyncActionType.CopyLeftToRight : SyncActionType.CopyRightToLeft
                        : toRight ? SyncActionType.ReplaceRight : SyncActionType.ReplaceLeft;
                    var action = new SyncAction(type, relative, from, to, node.IsDirectory, source!.Size);
                    steps.Add(new(action, source, target, Hash(source, token), targetHash));
                }
            }
            catch (Exception ex) when (FolderPaths.IsFileError(ex))
            {
                protectedDirectories.Add(parent);
                steps.Add(Notice(node, SyncActionType.Conflict, ex.Message));
            }
        }
        if (!found) throw new ArgumentException("请选择本次比较中的文件或子目录。", nameof(selection));
        steps.Reverse();
        steps.AddRange(deletions);
        return new(left, right, resolvedLeft, resolvedRight, steps);
    }

    private static SyncStep Notice(FolderDiffNode node, SyncActionType type, string reason) =>
        new(new(type, node.RelativePath, null, null, node.IsDirectory, 0, reason));

    private static void VerifyPath(string path, FolderEntry? expected)
    {
        FolderPaths.CheckDirectories(Path.GetDirectoryName(path), allowMissing: expected is null);
        FolderPaths.CheckVersion(path, expected);
    }

    // 预览时记住内容摘要，不能仅凭相同的长度和时间戳认定可覆盖。
    private static string? Hash(FolderEntry? entry, CancellationToken token)
    {
        if (entry is null || entry.IsDirectory) return null;
        using var stream = File.OpenRead(entry.FullPath);
        return ReadAndHash(stream, null, token);
    }

    private static string ReadAndHash(Stream source, Stream? destination, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(bytes);
                if (count == 0) return Convert.ToHexString(hash.GetHashAndReset());
                hash.AppendData(bytes, 0, count);
                destination?.Write(bytes, 0, count);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(bytes); }
    }

    public Task<SyncResult> ExecuteAsync(SyncPlan plan, bool allowReadOnly = false,
        CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var results = new List<SyncActionResult>();
        bool rootsVerified = false;
        foreach (var step in plan.Steps)
        {
            var action = step.Action;
            if (action.Type == SyncActionType.Conflict)
                results.Add(new(action, SyncActionStatus.Conflict, action.Reason));
            else if (action.Type == SyncActionType.Skip)
                results.Add(new(action, SyncActionStatus.Skipped, action.Reason));
            else if (cancellationToken.IsCancellationRequested)
                results.Add(new(action, SyncActionStatus.Cancelled, "已取消。"));
            else
            {
                try
                {
                    FolderPaths.CheckDirectories(plan.LeftPath);
                    FolderPaths.CheckDirectories(plan.RightPath);
                    if (!rootsVerified)
                    {
                        if (!FolderPaths.Comparer.Equals(plan.ResolvedLeft, WindowsPaths.GetFinalPath(plan.LeftPath)) ||
                            !FolderPaths.Comparer.Equals(plan.ResolvedRight, WindowsPaths.GetFinalPath(plan.RightPath)))
                            throw new IOException("同步根目录的实际位置已变更，请重新比较。");
                        rootsVerified = true;
                    }
                    await ExecuteStepAsync(step, allowReadOnly, cancellationToken).ConfigureAwait(false);
                    results.Add(new(action, SyncActionStatus.Succeeded));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    results.Add(new(action, SyncActionStatus.Cancelled, "已取消。"));
                }
                catch (Exception ex) when (FolderPaths.IsFileError(ex))
                {
                    results.Add(new(action, SyncActionStatus.Failed, ex.Message));
                }
            }
        }
        return new SyncResult(results.AsReadOnly());
    });

    private static async Task ExecuteStepAsync(SyncStep step, bool allowReadOnly, CancellationToken token)
    {
        var action = step.Action;
        string target = action.TargetPath!;
        if (action.SourcePath != null) VerifyPath(action.SourcePath, step.Source);
        VerifyPath(target, step.Target);
        if (step.Target?.IsReadOnly == true && !allowReadOnly)
            throw new UnauthorizedAccessException($"目标为只读，未更改：{target}");

        if (action.Type == SyncActionType.CreateDirectory)
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(target);
            return;
        }

        FileAttributes? original = null;
        void PrepareTarget()
        {
            VerifyPath(target, step.Target);
            if (Hash(step.Target, token) != step.TargetHash)
                throw new IOException($"预览后目标内容已变化：{target}");
            if (step.ExpectedAbsentPath != null) VerifyPath(step.ExpectedAbsentPath, null);
            token.ThrowIfCancellationRequested();
            if (step.Target?.IsReadOnly == true)
            {
                original = File.GetAttributes(target);
                File.SetAttributes(target, original.Value & ~FileAttributes.ReadOnly);
            }
        }

        try
        {
            if (action.IsDelete)
            {
                PrepareTarget();
                // 目录只能在所有已预览的子项均删除后移除，预览后新增的文件不会被递归删除。
                if (action.IsDirectory) Directory.Delete(target, recursive: false);
                else File.Delete(target);
                original = null;
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            FileVersion? expected = step.Target is null ? null : new(step.Target.Size, step.Target.LastWriteTimeUtc);
            await SafeFileWriter.WriteAtomicAsync(target, expected, (output, ct) =>
            {
                using var source = File.OpenRead(action.SourcePath!);
                if (ReadAndHash(source, output, ct) != step.SourceHash)
                    throw new IOException($"预览后源文件内容已变化：{action.SourcePath}");
                VerifyPath(action.SourcePath!, step.Source);
                PrepareTarget();
                return Task.CompletedTask;
            }, token).ConfigureAwait(false);
            File.SetLastWriteTimeUtc(target, step.Source!.LastWriteTimeUtc);
        }
        finally
        {
            if (original is not null && FolderPaths.Attributes(target) is not null)
                File.SetAttributes(target, original.Value);
        }
    }
}
