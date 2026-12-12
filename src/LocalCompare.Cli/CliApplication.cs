using System.Text;
using LocalCompare.Core;
using LocalCompare.Engine.Binary;
using LocalCompare.Engine.Cli;
using LocalCompare.Engine.Folder;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Merge;
using LocalCompare.Engine.Reporting;
using LocalCompare.Engine.Table;
using LocalCompare.Engine.Text;

namespace LocalCompare.Cli;

public static class CliApplication
{
    private const string Usage = """
        用法
          PrismDiff.Cli text <左> <右> [--algo auto|myers|patience] [--ignore-ws] [--ignore-case] [--ignore-eol]
          PrismDiff.Cli folder <左> <右> [--mode timestamp|size|crc|binary|text] [--exclude <分号分隔的模式>]
          PrismDiff.Cli merge <左> <右> <基准> <输出> [--strategy fail|ours|theirs]
          PrismDiff.Cli table <左> <右> [--keys id,level] [--tolerance 0.001] [--no-header | --header-row <行号>]
          PrismDiff.Cli hex <左> <右> [--json <文件>]
        文本、目录、表格可附加 --html <文件> 或 --json <文件>。省略命令时按路径自动识别。
        退出码 0 表示相同或合并成功，1 表示存在差异或未解决冲突，2 表示参数或运行错误。
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var launch = CommandLineParser.Parse(args);
            if (launch.ShowHelp || launch.Type == SessionType.Home)
            {
                (launch.ShowHelp ? output : error).WriteLine(Usage);
                return launch.ShowHelp ? 0 : 2;
            }
            CheckPaths(launch);
            if (launch.Type == SessionType.TextMerge)
                return await MergeAsync(launch, output, error, cancellationToken);
            return await CompareAsync(launch, output, error, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("操作已取消。");
        }
        catch (Exception ex)
        {
            error.WriteLine($"执行失败。{ex.Message}");
        }
        return 2;
    }

    private static void CheckPaths(LaunchOptions launch)
    {
        var occupied = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var path in new[] { launch.LeftPath, launch.RightPath, launch.BasePath })
            if (path != null) occupied.Add(Canonical(path));
        foreach (var path in new[] { launch.OutputPath, launch.HtmlPath, launch.JsonPath })
            if (path != null && !occupied.Add(Canonical(path)))
                throw new ArgumentException("输出文件不能与输入文件或其他输出文件重合。");

        static string Canonical(string path)
        {
            string full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
            {
                if (File.Exists(full) || Directory.Exists(full)) return WindowsPaths.GetFinalPath(full);
                string? parent = Path.GetDirectoryName(full);
                if (parent != null && Directory.Exists(parent))
                    return Path.Combine(WindowsPaths.GetFinalPath(parent), Path.GetFileName(full).TrimEnd(' ', '.'));
                return full;
            }
            string root = Path.GetPathRoot(full)!;
            string current = root;
            foreach (string part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    current = info.ResolveLinkTarget(true)!.FullName;
            }
            return current;
        }
    }

    private static async Task<int> CompareAsync(LaunchOptions options, TextWriter output, TextWriter error,
        CancellationToken token)
    {
        string left = options.LeftPath!, right = options.RightPath!;
        string a = options.LeftTitle ?? left, b = options.RightTitle ?? right;
        object result;
        bool different;
        int errors = 0;
        string summary;
        Func<string>? html = null;
        switch (options.Type)
        {
            case SessionType.TextCompare:
                var text = await new TextDiffEngine().CompareFilesAsync(left, right, options.TextOptions, token);
                result = text;
                different = text.HasDifferences;
                summary = $"重要差异 {text.ImportantDifferenceCount} 块，次要差异 {text.UnimportantDifferenceCount} 块。";
                if (text.HasEncodingDifference) summary += "文件编码或 BOM 不同。";
                if (text.IsApproximate) summary += "部分区块使用近似对齐。";
                html = () => ReportGenerator.GenerateHtml(text, a, b);
                break;
            case SessionType.FolderCompare:
                var folder = await new FolderDiffEngine().CompareAsync(left, right, options.FolderOptions, cancellationToken: token);
                result = folder;
                different = folder.HasDifferences;
                errors = folder.ErrorCount;
                summary = $"文件 {folder.FileCount} 个，目录 {folder.DirectoryCount} 个，差异 {folder.DifferenceCount} 项。";
                if (errors > 0)
                {
                    var first = folder.EnumerateNodes().First(n => n.Error != null);
                    error.WriteLine($"有 {errors} 项无法比较，首项为 {first.RelativePath}。{first.Error}");
                }
                html = () => ReportGenerator.GenerateHtml(folder, a, b);
                break;
            case SessionType.TableCompare:
                var table = await new TableDiffEngine().CompareFilesAsync(left, right, options.TableOptions, token);
                result = table;
                different = table.HasDifferences;
                summary = $"差异 {table.Rows.Count(r => r.HasDifferences)} 行，结构差异 {table.Columns.Count(c => c.HasDifferences)} 列，重复主键 {table.Rows.Count(r => r.DuplicateKey)} 行。";
                html = () => ReportGenerator.GenerateHtml(table, a, b);
                break;
            case SessionType.ImageCompare:
            case SessionType.HexCompare:
                var hex = await new HexDiffEngine().CompareAsync(left, right, cancellationToken: token);
                result = hex;
                different = hex.HasDifferences;
                summary = $"按字节比较，差异 {hex.DifferentByteCount} 字节，共 {hex.Blocks.Count} 段。";
                break;
            default:
                throw new ArgumentException("不支持此比较类型。");
        }

        if (options.HtmlPath != null)
            await SafeFileWriter.WriteExactAsync(options.HtmlPath, html!(),
                new(new UTF8Encoding(false), false, LineEndingKind.None), token);
        if (options.JsonPath != null)
            await ReportGenerator.WriteJsonAsync(options.JsonPath, result, token);
        output.WriteLine((errors > 0 ? "比较不完整。" : different ? "存在差异。" : "相同。") + summary);
        return errors > 0 ? 2 : different ? 1 : 0;
    }

    private static async Task<int> MergeAsync(LaunchOptions options, TextWriter output, TextWriter error,
        CancellationToken token)
    {
        string target = options.OutputPath!;
        var expected = FileVersion.Capture(target);
        var left = await EncodingDetector.ReadTextAsync(options.LeftPath!, token);
        var right = await EncodingDetector.ReadTextAsync(options.RightPath!, token);
        var basis = await EncodingDetector.ReadTextAsync(options.BasePath!, token);
        var result = await new Diff3MergeEngine().MergeAsync(basis.Text, left.Text, right.Text, token);
        if (result.IsApproximate) error.WriteLine("部分大区块使用近似对齐。");
        if (result.UnresolvedConflictCount > 0)
        {
            if (options.Strategy == MergeStrategy.Fail)
            {
                error.WriteLine($"仍有 {result.UnresolvedConflictCount} 处冲突，未写入输出文件。");
                return 1;
            }
            result.ResolveAll(options.Strategy == MergeStrategy.Ours ? MergeResolution.TakeLeft : MergeResolution.TakeRight);
        }
        // 已有目标沿用原格式。新文件继承左侧编码和 BOM，换行直接取自合并后各行。
        var format = expected == null ? left.Format with { LineEndings = LineEndingKind.None } : null;
        await SafeFileWriter.WriteIfUnchangedAsync(target, result.GetMergedText(), format, expected, token);
        output.WriteLine($"合并完成，已写入 {target}。");
        return 0;
    }
}
