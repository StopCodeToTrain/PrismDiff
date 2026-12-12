using LocalCompare.Core;
using LocalCompare.Engine.Folder;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Tests;

public sealed class FolderTests : IDisposable
{
    private static readonly DateTime Epoch = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly TestDirectory _temp = new();
    private readonly FolderDiffEngine _engine = new();
    private readonly FolderSyncService _sync = new();
    private readonly string _left;
    private readonly string _right;

    public FolderTests()
    {
        _left = Directory.CreateDirectory(_temp.PathOf("左 目录")).FullName;
        _right = Directory.CreateDirectory(_temp.PathOf("右 目录")).FullName;
    }

    public void Dispose() => _temp.Dispose();

    private static string Put(string root, string relative, string content, int seconds = 0)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, Epoch.AddSeconds(seconds));
        return path;
    }

    private Task<FolderDiffResult> Compare(FolderCompareMode mode = FolderCompareMode.BinaryContent) =>
        _engine.CompareAsync(_left, _right, new() { Mode = mode });

    [Fact]
    public async Task NestedDifferencesPropagateWithoutDoubleCountingParents()
    {
        Put(_left, "资源 1/项目/原文.txt", "旧");
        Put(_right, "资源 1/项目/原文.txt", "新");
        Put(_left, "资源 1/项目/同.txt", "同");
        Put(_right, "资源 1/项目/同.txt", "同");
        Put(_left, "资源 1/项目/仅左", "A");
        Directory.CreateDirectory(Path.Combine(_right, "空目录"));
        var result = await Compare();
        Assert.True(result.HasDifferences);
        Assert.Equal(3, result.DifferenceCount);
        Assert.Equal(1, result.IdenticalCount);
        Assert.Equal(3, result.FileCount);
        Assert.Equal(3, result.DirectoryCount);
        Assert.Equal(1, result.LeftOnlyCount);
        Assert.Equal(1, result.RightOnlyCount);
        var folder = result.Root.Children.Single(n => n.Name == "资源 1");
        Assert.Equal(2, folder.DifferenceCount);
        Assert.Equal(FolderDiffStatus.Different, Assert.Single(folder.Children).Status);
        Assert.Equal("仅左", Assert.Single(result.EnumerateNodes(FolderFilterMode.LeftOnly)).Name);
        Assert.Equal("同.txt", Assert.Single(result.EnumerateNodes(FolderFilterMode.Identical)).Name);
    }

    [Theory]
    [InlineData(FolderCompareMode.TimestampAndSize, false)]
    [InlineData(FolderCompareMode.SizeOnly, false)]
    [InlineData(FolderCompareMode.Crc32, true)]
    [InlineData(FolderCompareMode.BinaryContent, true)]
    [InlineData(FolderCompareMode.TextRules, true)]
    public async Task EqualMetadataIsNotSufficientInContentModes(FolderCompareMode mode, bool different)
    {
        var common = new string('A', 130_000);
        Put(_left, "x", common + "a");
        Put(_right, "x", common + "b");
        var result = await Compare(mode);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(different, result.HasDifferences);
        Assert.Equal(different ? 0 : 1, result.IdenticalCount);
    }

    [Fact]
    public async Task TimestampToleranceIsInclusiveAndSizeStillMatters()
    {
        Put(_left, "within", "a", 2);
        Put(_right, "within", "b");
        Put(_left, "size", "abc");
        Put(_right, "size", "ab");
        Put(_left, "older", "x");
        Put(_right, "older", "x", 3);
        var result = await _engine.CompareAsync(_left, _right, new() { TimestampToleranceSeconds = 2 });
        Assert.Equal("within", Assert.Single(result.EnumerateNodes(FolderFilterMode.Identical)).Name);
        Assert.Equal("older", Assert.Single(result.EnumerateNodes(FolderFilterMode.NewerRight)).Name);
        Assert.Equal(2, result.DifferenceCount);
    }

    [Fact]
    public async Task TextRulesApplyEvenWhenSizesDiffer()
    {
        Put(_left, "a", "Hello World\r\n");
        Put(_right, "a", "helloworld\n");
        var result = await _engine.CompareAsync(_left, _right, new()
        {
            Mode = FolderCompareMode.TextRules,
            TextOptions = new() { IgnoreCase = true, IgnoreWhitespace = true, IgnoreLineEndings = true }
        });
        Assert.Equal(1, result.IdenticalCount);
        Assert.False(result.HasDifferences);
    }

    [Fact]
    public async Task BinaryInputInTextModeReportsErrorAndContinues()
    {
        Put(_left, "bad", "\0abc");
        Put(_right, "bad", "text");
        Put(_left, "good", "ok");
        Put(_right, "good", "ok");
        var result = await Compare(FolderCompareMode.TextRules);
        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(1, result.IdenticalCount);
        Assert.Equal(FolderDiffStatus.Error, Assert.Single(result.EnumerateNodes(FolderFilterMode.Differences)).Status);
    }

    [Fact]
    public async Task DefaultAndCustomExclusionsMatchNamesAndRelativePaths()
    {
        Put(_left, ".git/config", "x");
        Put(_right, "obj/cache.o", "x");
        Put(_left, "sub/node_modules/a", "x");
        Put(_right, "sub/other/b.TMP", "x");
        Put(_left, "sub/cache1", "x");
        Put(_left, "sub/cache12", "x");
        var opts = new FolderCompareOptions();
        var result = await _engine.CompareAsync(_left, _right, opts with
        {
            ExcludePatterns = opts.ExcludePatterns + ";sub/**/other;cache?"
        });
        Assert.Equal("cache12", Assert.Single(result.EnumerateNodes().Where(n => !n.IsDirectory)).Name);
        Assert.True(result.Root.HasExcludedEntries);
        Assert.Empty((await _engine.CompareAsync(_left, _right,
            new() { IncludeSubfolders = false })).Root.Children);
    }

    [Fact]
    public async Task ErrorInChildDoesNotHideOtherDifferencesOrPermitMirrorDeletion()
    {
        string file = Put(_left, "d/locked", "x");
        Put(_right, "d/locked", "y");
        Put(_left, "other", "z");
        using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var result = await Compare();
        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(1, result.DifferenceCount);
        var plan = _sync.CreatePlan(result, FolderSyncMode.MirrorLeftToRight);
        Assert.Equal(1, plan.ConflictCount);
        Assert.Equal(0, plan.DeleteCount);
        Assert.Equal(0, plan.ReplaceCount);
        Assert.Equal(1, plan.CopyCount);
    }

    private sealed class Reporter : IProgress<FolderScanProgress>
    {
        public FolderScanProgress? Latest { get; private set; }
        public void Report(FolderScanProgress value) => Latest = value;
    }

    [Fact]
    public async Task ScanHonorsCancellationAndReportsFinalCounts()
    {
        Put(_left, "a", "x");
        Put(_right, "a", "x");
        Put(_left, "b", "z");
        var progress = new Reporter();
        await _engine.CompareAsync(_left, _right, progress: progress);
        Assert.Equal(new FolderScanProgress(3, 2, ""), progress.Latest);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _engine.CompareAsync(_left, _right, cancellationToken: new(true)));
    }

    [Fact]
    public async Task TypeConflictNeverExpandsOrMutatesSubtree()
    {
        Put(_left, "same", "x");
        string keep = Put(_right, "same/keep", "y");
        var result = await Compare();
        Assert.Equal(FolderDiffStatus.TypeConflict, Assert.Single(result.EnumerateNodes()).Status);
        var plan = _sync.CreatePlan(result, FolderSyncMode.MirrorLeftToRight);
        Assert.Equal(SyncActionType.Conflict, Assert.Single(plan.Actions).Type);
        Assert.Equal(1, (await _sync.ExecuteAsync(plan)).ConflictCount);
        Assert.Equal("y", File.ReadAllText(keep));
    }

    [Theory]
    [InlineData(FolderSyncMode.MirrorLeftToRight)]
    [InlineData(FolderSyncMode.MirrorRightToLeft)]
    public async Task MirrorPreviewsExactCreationsReplacementsAndDeletions(FolderSyncMode mode)
    {
        string source = mode == FolderSyncMode.MirrorLeftToRight ? _left : _right;
        string target = mode == FolderSyncMode.MirrorLeftToRight ? _right : _left;
        Put(source, "new/x", "123");
        Put(source, "a", "one", 15);
        string replace = Put(target, "a", "two");
        string remove = Put(target, "extra/old", "3");
        var plan = await _sync.CreatePlanAsync(await Compare(), mode);
        Assert.True(File.Exists(remove));
        Assert.Equal("two", File.ReadAllText(replace));
        Assert.Equal(1, plan.CreateDirectoryCount);
        Assert.Equal(1, plan.CopyCount);
        Assert.Equal(1, plan.ReplaceCount);
        Assert.Equal(2, plan.DeleteCount);
        Assert.Equal(6, plan.TransferBytes);
        var report = await _sync.ExecuteAsync(plan);
        Assert.Equal(plan.Actions.Count, report.SucceededCount);
        Assert.False(Directory.Exists(Path.GetDirectoryName(remove)));
        Assert.Equal("one", File.ReadAllText(replace));
        Assert.Equal(Epoch.AddSeconds(15), File.GetLastWriteTimeUtc(replace));
        Assert.False((await Compare()).HasDifferences);
    }

    [Fact]
    public async Task UpdateBothCopiesOrphansAndNewerFilesButPreservesTies()
    {
        Put(_left, "a", "a1", 10);
        Put(_right, "a", "a0");
        Put(_left, "b", "b0");
        Put(_right, "b", "b1", 10);
        Put(_left, "c", "c");
        Put(_right, "d", "d");
        Put(_left, "tie", "left");
        Put(_right, "tie", "right");
        var plan = _sync.CreatePlan(await Compare(), FolderSyncMode.UpdateBoth);
        Assert.Equal(0, plan.DeleteCount);
        Assert.Equal(2, plan.ReplaceCount);
        Assert.Equal(2, plan.CopyCount);
        var report = await _sync.ExecuteAsync(plan);
        Assert.Equal(1, report.ConflictCount);
        Assert.Equal(4, report.SucceededCount);
        Assert.Equal("a1", File.ReadAllText(Path.Combine(_right, "a")));
        Assert.Equal("b1", File.ReadAllText(Path.Combine(_left, "b")));
        Assert.Equal("tie", Assert.Single((await Compare()).EnumerateNodes(FolderFilterMode.Differences)).Name);
    }

    [Fact]
    public async Task FilteredMirrorPreservesHiddenAndExcludedEntries()
    {
        Put(_left, "add", "a");
        string hidden = Put(_right, "extra", "b");
        string excluded = Put(_right, "sub/bin/cache", "c");
        var result = await _engine.CompareAsync(_left, _right, new() { FilterMode = FolderFilterMode.LeftOnly });
        var plan = _sync.CreatePlan(result, FolderSyncMode.MirrorLeftToRight);
        Assert.Equal("add", Assert.Single(plan.Actions).RelativePath);
        Assert.True((await _sync.ExecuteAsync(plan)).Succeeded);
        Assert.True(File.Exists(hidden));
        plan = _sync.CreatePlan(await Compare(), FolderSyncMode.MirrorLeftToRight);
        Assert.Equal(1, plan.SkipCount);
        Assert.Equal(1, plan.DeleteCount);
        Assert.True((await _sync.ExecuteAsync(plan)).Succeeded);
        Assert.True(File.Exists(excluded));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SameSizeSameTimeChangesAfterPreviewBlockOverwrite(bool changeSource)
    {
        Put(_left, "a", "123");
        string target = Put(_right, "a", "456");
        var plan = _sync.CreatePlan(await Compare(), FolderSyncMode.MirrorLeftToRight);
        Put(changeSource ? _left : _right, "a", "789");
        Assert.Equal(1, (await _sync.ExecuteAsync(plan)).FailedCount);
        Assert.Equal(changeSource ? "456" : "789", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(_right));
    }

    [Fact]
    public async Task MirrorRechecksAbsenceAndDoesNotRecursivelyRemoveNewFiles()
    {
        string old = Put(_right, "dir/orphan", "old");
        var plan = _sync.CreatePlan(await Compare(), FolderSyncMode.MirrorLeftToRight);
        Put(_left, "dir/orphan", "appeared");
        Assert.Equal(2, (await _sync.ExecuteAsync(plan)).FailedCount);
        Assert.Equal("old", File.ReadAllText(old));
        var delete = _sync.CreateDeletePlan(await Compare(), "dir", FolderSide.Right);
        string added = Put(_right, "dir/new", "new");
        var report = await _sync.ExecuteAsync(delete);
        Assert.Equal(1, report.FailedCount);
        Assert.Equal("new", File.ReadAllText(added));
    }

    [Fact]
    public async Task SingleFileAndDirectoryOperationsRespectSelectionAndReadOnly()
    {
        Put(_left, "dir/a", "left");
        Put(_left, "dir/other", "other");
        string readOnly = Put(_right, "dir/a", "right");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        try
        {
            var plan = _sync.CreateCopyPlan(await Compare(), "dir/a", CopyDirection.LeftToRight);
            Assert.Equal(1, (await _sync.ExecuteAsync(plan)).FailedCount);
            Assert.Equal("right", File.ReadAllText(readOnly));
            Assert.True((await _sync.ExecuteAsync(plan, allowReadOnly: true)).Succeeded);
            Assert.Equal("left", File.ReadAllText(readOnly));
            Assert.True(File.GetAttributes(readOnly).HasFlag(FileAttributes.ReadOnly));
            Assert.False(File.Exists(Path.Combine(_right, "dir/other")));
            Assert.True((await _sync.DeleteAsync(await Compare(), "dir/a", FolderSide.Right, true)).Succeeded);
            Assert.False(File.Exists(readOnly));
        }
        finally
        {
            if (File.Exists(readOnly)) File.SetAttributes(readOnly, FileAttributes.Normal);
        }
        Assert.Equal(2, (await _sync.CopyAsync(await Compare(), "dir", CopyDirection.LeftToRight)).SucceededCount);
        Assert.Equal(3, (await _sync.DeleteAsync(await Compare(), "dir", FolderSide.Right)).SucceededCount);
        Assert.False(Directory.Exists(Path.Combine(_right, "dir")));
    }

    [Fact]
    public async Task NestedRootsSameRootsAndInvalidSelectionsAreRejected()
    {
        var same = await _engine.CompareAsync(_left, Path.Combine(_left, "."));
        Assert.Throws<InvalidOperationException>(() => _sync.CreatePlan(same, FolderSyncMode.UpdateBoth));
        if (OperatingSystem.IsWindows() && !_left.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var alias = await _engine.CompareAsync(_left, @"\\?\" + _left);
            Assert.Throws<InvalidOperationException>(() => _sync.CreatePlan(alias, FolderSyncMode.MirrorLeftToRight));
        }
        string sub = Directory.CreateDirectory(Path.Combine(_left, "nested")).FullName;
        var nested = await _engine.CompareAsync(_left, sub);
        Assert.Throws<InvalidOperationException>(() => _sync.CreatePlan(nested, FolderSyncMode.MirrorRightToLeft));
        var result = await Compare();
        Assert.Throws<ArgumentException>(() => _sync.CreateDeletePlan(result, "../", FolderSide.Left));
        Assert.Throws<ArgumentException>(() => _sync.CreateDeletePlan(result, ".", FolderSide.Left));
    }

    [Fact]
    public void FinalPathResolvesExistingFileAndParentConsistently()
    {
        string file = Put(_left, "abc.txt", "字");
        Assert.Equal(Path.Combine(WindowsPaths.GetFinalPath(_left), "abc.txt"), WindowsPaths.GetFinalPath(file));
    }

    [Fact]
    public async Task ParentChangedToLinkOrNonDirectoryBlocksNestedWrite()
    {
        Put(_left, "sub/file", "text");
        var plan = _sync.CreatePlan(await Compare(), FolderSyncMode.MirrorLeftToRight);
        var path = Path.Combine(_right, "sub");
        var outside = Directory.CreateDirectory(_temp.PathOf("外部")).FullName;
        try
        {
            Directory.CreateSymbolicLink(path, outside);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() &&
            (ex is UnauthorizedAccessException || ex is IOException && (ex.HResult & 0xffff) == 1314))
        {
            // 无符号链接权限的 Windows 环境仍检查父目录被替换为普通文件的情形。
            Put(_right, "sub", "blocked");
        }
        try
        {
            Assert.Equal(2, (await _sync.ExecuteAsync(plan)).FailedCount);
            Assert.Empty(Directory.GetFileSystemEntries(outside));
            if (Directory.Exists(path))
            {
                Assert.Equal(1, (await Compare()).ErrorCount);
                await Assert.ThrowsAsync<IOException>(() => _engine.CompareAsync(_left, path));
            }
            else Assert.Equal("blocked", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path);
        }
    }

    [Fact]
    public async Task CancellationReportsEveryUnexecutedStep()
    {
        Put(_left, "a", "x");
        string keep = Put(_right, "b", "y");
        var plan = _sync.CreatePlan(await Compare(), FolderSyncMode.MirrorLeftToRight);
        var result = await _sync.ExecuteAsync(plan, cancellationToken: new(true));
        Assert.Equal(2, result.CancelledCount);
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(Path.Combine(_right, "a")));
    }
}
