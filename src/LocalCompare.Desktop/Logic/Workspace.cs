using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Desktop.Logic;

internal static class Workspace
{
    public static string Caption(SessionType type) => type switch
    {
        SessionType.FolderCompare => "文件夹对比",
        SessionType.TextCompare => "文本对比",
        SessionType.TextMerge => "三方合并",
        SessionType.TableCompare => "表格 / CSV 对比",
        SessionType.HexCompare => "十六进制对比",
        SessionType.ImageCompare => "图片对比",
        _ => "主页"
    };

    public static CompareSession Create(LaunchOptions args) => new()
    {
        Type = args.Type, LeftPath = Full(args.LeftPath), RightPath = Full(args.RightPath),
        BasePath = Full(args.BasePath), OutputPath = Full(args.OutputPath),
        LeftTitle = args.LeftTitle, RightTitle = args.RightTitle,
        BaseTitle = args.BaseTitle, OutputTitle = args.OutputTitle,
        IsReadOnly = args.ReadOnly, LeftReadOnly = args.LeftReadOnly, RightReadOnly = args.RightReadOnly,
        TextOptions = args.TextOptions, FolderOptions = args.FolderOptions, TableOptions = args.TableOptions
    };

    public static LaunchOptions Reopen(CompareSession s) => new()
    {
        Type = s.Type, LeftPath = s.LeftPath, RightPath = s.RightPath,
        BasePath = s.BasePath, OutputPath = s.OutputPath,
        LeftTitle = s.LeftTitle, RightTitle = s.RightTitle, BaseTitle = s.BaseTitle, OutputTitle = s.OutputTitle,
        LeftReadOnly = s.IsReadOnly || s.LeftReadOnly, RightReadOnly = s.IsReadOnly || s.RightReadOnly,
        TextOptions = s.TextOptions, FolderOptions = s.FolderOptions, TableOptions = s.TableOptions
    };

    public static string? Full(string? value) => string.IsNullOrWhiteSpace(value) ? null
        : Path.GetFullPath(value.Trim().Trim('"'));

    public static string Title(CompareSession session)
    {
        if (!string.IsNullOrWhiteSpace(session.Name)) return session.Name;
        if (session.Type == SessionType.TextMerge && session.OutputPath is { } output)
            return session.OutputTitle ?? Path.GetFileName(output);
        string? left = session.LeftTitle ?? Leaf(session.LeftPath);
        string? right = session.RightTitle ?? Leaf(session.RightPath);
        return left != null && right != null && left != right ? $"{left} ↔ {right}"
            : left ?? right ?? Caption(session.Type);

        static string? Leaf(string? path) => path == null ? null :
            Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;
    }

    public static int ExitCode(bool launchedForMerge, bool savedAndResolved) =>
        launchedForMerge && !savedAndResolved ? 1 : 0;

    public static bool SamePath(string? left, string? right) =>
        left != null && right != null &&
        string.Equals(Canonical(left), Canonical(right), StringComparison.OrdinalIgnoreCase);

    private static string Canonical(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) return WindowsPaths.GetFinalPath(path);
        var full = Path.GetFullPath(path);
        if (Path.GetDirectoryName(full) is { } parent && Directory.Exists(parent))
            return Path.Combine(WindowsPaths.GetFinalPath(parent), Path.GetFileName(full).TrimEnd(' ', '.'));
        return full;
    }
}
