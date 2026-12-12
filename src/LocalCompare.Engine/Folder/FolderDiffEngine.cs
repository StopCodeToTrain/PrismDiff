using System.Text.RegularExpressions;
using LocalCompare.Core;

namespace LocalCompare.Engine.Folder;

public sealed class FolderDiffEngine
{
    public async Task<FolderDiffResult> CompareAsync(string leftPath, string rightPath,
        FolderCompareOptions? options = null, IProgress<FolderScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new();
        if (!Enum.IsDefined(options.Mode) || !Enum.IsDefined(options.FilterMode)
            || !double.IsFinite(options.TimestampToleranceSeconds) || options.TimestampToleranceSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "比较模式、筛选条件或时间容差无效。");

        var patterns = ParseExclusions(options.ExcludePatterns);
        var counter = new ScanCounter(progress);
        Task<ScanItem> ScanAsync(string path) => Task.Run(
            () => Scan(path, options.IncludeSubfolders, patterns, counter, cancellationToken), cancellationToken);
        var sides = await Task.WhenAll(ScanAsync(leftPath), ScanAsync(rightPath)).ConfigureAwait(false);
        var root = await MatchAsync(sides[0], sides[1], options, counter, cancellationToken).ConfigureAwait(false);
        counter.Complete();
        cancellationToken.ThrowIfCancellationRequested();
        return new(sides[0].Entry.FullPath, sides[1].Entry.FullPath, options, root);
    }

    // 仅有名称的规则匹配任一层，含分隔符的规则相对根目录。双星号可跨目录。
    private static Regex[] ParseExclusions(string patterns)
    {
        return patterns.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(pattern =>
            {
                string glob = pattern.Replace('\\', '/').Trim('/');
                string prefix = glob.Contains('/') ? "" : "(?:.*/)?";
                string expression = Regex.Escape(glob)
                    .Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*")
                    .Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
                return new Regex(@"\A" + prefix + expression + @"\z",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
            }).ToArray();
    }

    private sealed class ScanItem(FolderEntry entry)
    {
        internal FolderEntry Entry { get; } = entry;
        internal Dictionary<string, ScanItem>? Children;
        internal string? Error;
        internal bool HasExclusions;
    }

    private static ScanItem Scan(string path, bool recursive, Regex[] patterns, ScanCounter counter,
        CancellationToken token)
    {
        var root = new DirectoryInfo(FolderPaths.GetRoot(path));
        var result = new ScanItem(FolderPaths.Snapshot(root));
        var pending = new Stack<(DirectoryInfo Folder, ScanItem Item, string Relative)>();
        pending.Push((root, result, ""));
        var enumeration = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 };
        while (pending.TryPop(out var current))
        {
            token.ThrowIfCancellationRequested();
            if (current.Item.Error is not null) continue;
            try
            {
                FolderPaths.CheckDirectories(current.Folder.FullName);
                foreach (var info in current.Folder.EnumerateFileSystemInfos("*", enumeration))
                {
                    token.ThrowIfCancellationRequested();
                    string relative = Path.Combine(current.Relative, info.Name);
                    string normalized = relative.Replace(Path.DirectorySeparatorChar, '/');
                    if ((!recursive && info is DirectoryInfo) || patterns.Any(p => p.IsMatch(normalized)))
                    {
                        current.Item.HasExclusions = true;
                        continue;
                    }
                    ScanItem child;
                    try
                    {
                        bool link = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                        child = link
                            ? new ScanItem(new(info.FullName, info is DirectoryInfo, 0, default, false))
                                { Error = "已阻止跟随链接或重解析点。" }
                            : new ScanItem(FolderPaths.Snapshot(info));
                    }
                    catch (Exception ex) when (FolderPaths.IsFileError(ex))
                    {
                        child = new(new(info.FullName, info is DirectoryInfo, 0, default, false)) { Error = ex.Message };
                    }
                    var children = current.Item.Children ??= new(FolderPaths.Comparer);
                    if (!children.TryAdd(info.Name, child))
                        children[info.Name].Error = "目录含仅大小写不同的重名项，无法安全配对。";
                    else if (info is DirectoryInfo directory && child.Error is null)
                        pending.Push((directory, child, relative));
                    counter.Scanned(relative);
                }
            }
            catch (Exception ex) when (current.Item != result && FolderPaths.IsFileError(ex))
            {
                // 局部枚举失败时，整个子树都不能用于推断另一侧有哪些文件可删。
                current.Item.Error = ex.Message;
                current.Item.Children = null;
            }
        }
        return result;
    }

    private sealed class Pair(string path, ScanItem? left, ScanItem? right)
    {
        internal string Path { get; } = path;
        internal ScanItem? Left { get; } = left;
        internal ScanItem? Right { get; } = right;
        internal string? Error = left?.Error ?? right?.Error;
        internal FolderDiffStatus Status;
        internal List<Pair>? Children;
        internal FolderDiffNode? Result;
    }

    private static async Task<FolderDiffNode> MatchAsync(ScanItem left, ScanItem right,
        FolderCompareOptions options, ScanCounter counter, CancellationToken token)
    {
        // 按层配对，再逆序汇总，不使用递归调用栈。
        var pairs = new List<Pair> { new("", left, right) };
        var files = new List<Pair>();
        for (int i = 0; i < pairs.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var pair = pairs[i];
            var a = pair.Left;
            var b = pair.Right;
            if (pair.Error is not null) pair.Status = FolderDiffStatus.Error;
            else if (a != null && b != null && a.Entry.IsDirectory != b.Entry.IsDirectory)
                pair.Status = FolderDiffStatus.TypeConflict;
            else
            {
                pair.Status = a is null ? FolderDiffStatus.RightOnly :
                    b is null ? FolderDiffStatus.LeftOnly : FolderDiffStatus.Identical;
                if ((a ?? b)!.Entry.IsDirectory)
                {
                    IEnumerable<string> names = a?.Children?.Keys.AsEnumerable() ?? [];
                    foreach (string name in names.Union(b?.Children?.Keys.AsEnumerable() ?? [], FolderPaths.Comparer))
                    {
                        token.ThrowIfCancellationRequested();
                        var child = new Pair(Path.Combine(pair.Path, name),
                            a?.Children?.GetValueOrDefault(name), b?.Children?.GetValueOrDefault(name));
                        (pair.Children ??= []).Add(child);
                        pairs.Add(child);
                    }
                }
                else if (a is not null && b is not null)
                {
                    files.Add(pair);
                    continue;
                }
            }
            if (i > 0) counter.Compared(pair.Path);
        }

        var parallel = new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = options.Mode == FolderCompareMode.TextRules
                ? Math.Clamp(Environment.ProcessorCount / 2, 2, 4)
                : Math.Clamp(Environment.ProcessorCount, 4, 8)
        };
        await Parallel.ForEachAsync(files, parallel, async (pair, ct) =>
        {
            try
            {
                pair.Status = await FolderContentComparer.CompareAsync(pair.Left!.Entry,
                    pair.Right!.Entry, options, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (FolderPaths.IsFileError(ex))
            {
                pair.Status = FolderDiffStatus.Error;
                pair.Error = ex.Message;
            }
            counter.Compared(pair.Path);
        }).ConfigureAwait(false);

        for (int i = pairs.Count - 1; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            var pair = pairs[i];
            var children = pair.Children?.Select(p => p.Result!)
                .OrderByDescending(n => n.IsDirectory).ThenBy(n => n.Name, FolderPaths.Comparer).ToArray();
            pair.Result = new(pair.Path, pair.Left?.Entry, pair.Right?.Entry, pair.Status,
                children is null ? [] : Array.AsReadOnly(children), pair.Error,
                pair.Left?.HasExclusions == true || pair.Right?.HasExclusions == true);
        }
        return pairs[0].Result!;
    }

    private sealed class ScanCounter(IProgress<FolderScanProgress>? progress)
    {
        private readonly object _gate = new();
        private int _scanned, _compared;
        private long _next;

        internal void Scanned(string path) => Report(path, true);
        internal void Compared(string path) => Report(path, false);
        internal void Complete() => progress?.Report(new(_scanned, _compared, ""));

        private void Report(string path, bool scan)
        {
            if (progress is null) return;
            lock (_gate)
            {
                if (scan) _scanned++;
                else _compared++;
                long now = Environment.TickCount64;
                if (now < _next) return;
                _next = now + 75;
                progress.Report(new(_scanned, _compared, path));
            }
        }
    }
}
