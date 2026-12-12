namespace LocalCompare.Core;

public enum DiffAlgorithm { Auto, Myers, Patience }
public enum DisplayFilter { All, DifferencesOnly, IdenticalOnly }

public sealed record TextCompareOptions
{
    public DiffAlgorithm Algorithm { get; init; } = DiffAlgorithm.Auto;
    public bool IgnoreWhitespace { get; init; }
    public bool IgnoreLeadingTrailingWhitespace { get; init; }
    public bool IgnoreCase { get; init; }
    public bool IgnoreBlankLines { get; init; }
    public bool IgnoreLineEndings { get; init; }
    public int ContextLines { get; init; }
    public DisplayFilter DisplayFilter { get; init; } = DisplayFilter.All;
}
