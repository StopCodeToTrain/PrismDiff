using System.IO;

namespace LocalCompare.Desktop.Views;

/// <summary>目录比较允许一侧文件缺失。单独保留此状态，避免把缺失文件当作空文件。</summary>
internal sealed record MediaFile(string Path, long? Length, DateTime ModifiedUtc)
{
    public static MediaFile Inspect(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new("", null, default);
        var file = new FileInfo(path);
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                throw new IOException($"请选择文件，不能直接比较目录“{path}”。");
            return new(file.FullName, file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(file.FullName, null, default);
        }
    }

    public static (MediaFile Left, MediaFile Right) Pair(string? left, string? right)
    {
        var a = Inspect(left);
        var b = Inspect(right);
        if (a.Length is null && b.Length is null)
            throw new FileNotFoundException("找不到两侧文件，请检查路径。");
        return (a, b);
    }

    public void CheckForChanges()
    {
        if (Inspect(Path) != this)
            throw new IOException($"文件“{Path}”已变化，请按 F5 重新比较。");
    }

    public string Size => Length.HasValue ? $"{Length:N0} 字节" : "文件不存在";
}
