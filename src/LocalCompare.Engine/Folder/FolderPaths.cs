using LocalCompare.Core;

namespace LocalCompare.Engine.Folder;

internal static class FolderPaths
{
    internal static readonly StringComparer Comparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static string GetRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        CheckDirectories(root);
        return root;
    }

    // 检查路径的每一层，包括用户选择的根目录上方的联接点。
    internal static void CheckDirectories(string? path, bool allowMissing = false)
    {
        while (path is not null)
        {
            var attributes = Attributes(path);
            if (attributes is null)
            {
                if (!allowMissing) throw new DirectoryNotFoundException($"目录不存在：{path}");
            }
            else if ((attributes & FileAttributes.Directory) == 0)
                throw new IOException($"路径不是目录：{path}");
            path = Path.GetDirectoryName(path);
        }
    }

    internal static FileAttributes? Attributes(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"禁止跟随链接或重解析点：{path}");
            return attributes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static FolderEntry Snapshot(FileSystemInfo info)
    {
        if (info.Attributes == (FileAttributes)(-1)) throw new IOException($"项目已不存在：{info.FullName}");
        return new FolderEntry(info.FullName, info is DirectoryInfo,
            info is FileInfo file ? file.Length : 0, info.LastWriteTimeUtc,
            (info.Attributes & FileAttributes.ReadOnly) != 0);
    }

    internal static void CheckVersion(string path, FolderEntry? expected)
    {
        var info = new FileInfo(path);
        var attributes = info.Attributes;
        if (attributes == (FileAttributes)(-1))
        {
            if (expected is null) return;
            throw new IOException($"项目已发生变化，请重新比较：{path}");
        }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"禁止跟随链接或重解析点：{path}");
        if (expected is null || !Comparer.Equals(path, expected.FullPath)
            || expected.IsDirectory != ((attributes & FileAttributes.Directory) != 0)
            || expected.IsReadOnly != ((attributes & FileAttributes.ReadOnly) != 0)
            || (!expected.IsDirectory && (info.Length != expected.Size || info.LastWriteTimeUtc != expected.LastWriteTimeUtc)))
            throw new IOException($"项目已发生变化，请重新比较：{path}");
    }

    internal static bool Contains(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static string ChildPath(string root, string relative)
    {
        string full = Path.GetFullPath(relative, root);
        if (!Comparer.Equals(Path.GetRelativePath(root, full), relative) ||
            !Contains(root, full) || Comparer.Equals(root, full))
            throw new IOException($"相对路径越出比较范围：{relative}");
        return full;
    }

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException
            or NotSupportedException or System.Security.SecurityException or ArgumentException;
}
