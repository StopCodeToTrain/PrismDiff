using System.Text.Json.Serialization;

namespace LocalCompare.Core;

public enum SessionType { Home, FolderCompare, TextCompare, TextMerge, TableCompare, HexCompare, ImageCompare }
public enum CopyDirection { LeftToRight, RightToLeft }
public enum ImageCompareMode { SideBySide, DiffHeatmap, Swipe, Blend }
public enum MergeStrategy { Fail, Ours, Theirs }

public sealed record ImageCompareOptions
{
    public byte Tolerance { get; init; }
    public ImageCompareMode Mode { get; init; }
}

public sealed record CompareSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public SessionType Type { get; init; }
    public string Name { get; set; } = "";
    public string? LeftPath { get; set; }
    public string? RightPath { get; set; }
    public string? BasePath { get; set; }
    public string? OutputPath { get; set; }
    public Guid? ParentSessionId { get; set; }
    public string? RuleProfileId { get; set; }
    public bool IsReadOnly { get; set; }
    public bool LeftReadOnly { get; set; }
    public bool RightReadOnly { get; set; }
    public string? LeftTitle { get; set; }
    public string? RightTitle { get; set; }
    public string? BaseTitle { get; set; }
    public string? OutputTitle { get; set; }
    [JsonIgnore] public bool HasUnsavedChanges { get; set; }
    public TextCompareOptions TextOptions { get; set; } = new();
    public FolderCompareOptions FolderOptions { get; set; } = new();
    public TableCompareOptions TableOptions { get; set; } = new();
    public HexCompareOptions HexOptions { get; set; } = new();
    public ImageCompareOptions ImageOptions { get; set; } = new();
}

public sealed record SavedSession(CompareSession Session, DateTimeOffset LastUsedUtc, bool IsPinned = false)
{
    [JsonIgnore] public Guid Id => Session.Id;
}

public sealed record LaunchOptions
{
    public SessionType Type { get; init; }
    public string? LeftPath { get; init; }
    public string? RightPath { get; init; }
    public string? BasePath { get; init; }
    public string? OutputPath { get; init; }
    public string? LeftTitle { get; init; }
    public string? RightTitle { get; init; }
    public string? BaseTitle { get; init; }
    public string? OutputTitle { get; init; }
    public bool Solo { get; init; }
    public bool Wait { get; init; }
    public bool LeftReadOnly { get; init; }
    public bool RightReadOnly { get; init; }
    public bool ReadOnly => LeftReadOnly && RightReadOnly;
    public bool ShowHelp { get; init; }
    public TextCompareOptions TextOptions { get; init; } = new();
    public FolderCompareOptions FolderOptions { get; init; } = new();
    public TableCompareOptions TableOptions { get; init; } = new();
    public MergeStrategy Strategy { get; init; }
    public string? HtmlPath { get; init; }
    public string? JsonPath { get; init; }
}
