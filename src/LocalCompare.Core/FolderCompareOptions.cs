namespace LocalCompare.Core;

public enum FolderCompareMode { TimestampAndSize, SizeOnly, Crc32, BinaryContent, TextRules }
public enum FolderFilterMode { All, Differences, Identical, LeftOnly, RightOnly, NewerLeft, NewerRight }
public enum FolderDiffStatus { Identical, Different, LeftOnly, RightOnly, NewerLeft, NewerRight, TypeConflict, Error }

public sealed record FolderCompareOptions
{
    public FolderCompareMode Mode { get; init; } = FolderCompareMode.TimestampAndSize;
    public double TimestampToleranceSeconds { get; init; } = 2;
    public string ExcludePatterns { get; init; } = ".git;bin;obj;node_modules;.vs";
    public bool IncludeSubfolders { get; init; } = true;
    public FolderFilterMode FilterMode { get; init; }
    public TextCompareOptions TextOptions { get; init; } = new();
}

/// <summary>扫描数按两侧各自的条目累计，比较数按配对后的相对路径累计。</summary>
public sealed record FolderScanProgress(int ScannedCount, int ComparedCount, string CurrentPath);
