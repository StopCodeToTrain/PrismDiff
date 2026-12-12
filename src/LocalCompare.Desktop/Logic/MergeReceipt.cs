using LocalCompare.Engine.IO;

namespace LocalCompare.Desktop.Logic;

/// <summary>合并页可能先于主窗口关闭。只保存输出路径和写入后的版本，不保留编辑器。</summary>
internal sealed record MergeReceipt(string Output, FileVersion Version)
{
    public static MergeReceipt? Accept(string? requested, string? saved, FileVersion? version,
        int unresolved, bool dirty)
    {
        if (unresolved != 0 || dirty || saved == null || version == null ||
            !string.Equals(requested, saved, StringComparison.OrdinalIgnoreCase)) return null;
        return new(saved, version.Value);
    }

    public bool IsCurrent()
    {
        try { return Version == FileVersion.Capture(Output); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
