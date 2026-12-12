using System.Text;

namespace LocalCompare.Core;

public enum MergeSectionKind { Unchanged, LeftOnly, RightOnly, Both, Conflict }

public enum MergeResolution
{
    Unresolved, TakeLeft, TakeRight, TakeLeftThenRight, TakeRightThenLeft, TakeBase, Custom
}

/// <summary>三个输入区间始终保留原始行及换行符，选择的结果独立记录。</summary>
public sealed class MergeSection(
    int index, MergeSectionKind kind, LineRange baseRange,
    IReadOnlyList<string> baseLines, IReadOnlyList<string> leftLines, IReadOnlyList<string> rightLines)
{
    public int Index { get; } = index;
    public MergeSectionKind Kind { get; } = kind;
    public LineRange BaseRange { get; } = baseRange;
    public IReadOnlyList<string> BaseLines { get; } = baseLines;
    public IReadOnlyList<string> LeftLines { get; } = leftLines;
    public IReadOnlyList<string> RightLines { get; } = rightLines;
    public string? CustomText { get; internal set; }
    public MergeResolution Resolution { get; internal set; } = kind switch
    {
        MergeSectionKind.Conflict => MergeResolution.Unresolved,
        MergeSectionKind.LeftOnly or MergeSectionKind.Both => MergeResolution.TakeLeft,
        MergeSectionKind.RightOnly => MergeResolution.TakeRight,
        _ => MergeResolution.TakeBase
    };
}

public sealed class MergeResult(IReadOnlyList<MergeSection> sections, string separator, bool isApproximate)
{
    public IReadOnlyList<MergeSection> Sections { get; } = sections;
    public bool IsApproximate { get; } = isApproximate;
    public int UnresolvedConflictCount => Sections.Count(s => s.Resolution == MergeResolution.Unresolved);

    public void Resolve(int sectionIndex, MergeResolution resolution, string? customText = null)
    {
        var section = Sections[sectionIndex];
        if (!Enum.IsDefined(resolution)) throw new ArgumentOutOfRangeException(nameof(resolution));
        if (resolution == MergeResolution.Unresolved && section.Kind != MergeSectionKind.Conflict)
            throw new InvalidOperationException("只能将冲突区块恢复为未解决状态。");
        if (resolution == MergeResolution.Custom) ArgumentNullException.ThrowIfNull(customText);
        section.CustomText = resolution == MergeResolution.Custom ? customText : null;
        section.Resolution = resolution;
    }

    public void ResolveAll(MergeResolution resolution, string? customText = null)
    {
        foreach (var section in Sections)
            if (section.Resolution == MergeResolution.Unresolved)
                Resolve(section.Index, resolution, customText);
    }

    public string GetMergedText()
    {
        if (UnresolvedConflictCount != 0)
            throw new InvalidOperationException("仍有未解决的冲突，无法生成最终合并文本。");
        var output = new StringBuilder();
        foreach (var section in Sections)
        {
            switch (section.Resolution)
            {
                case MergeResolution.TakeBase:
                    AppendLines(section.BaseLines);
                    break;
                case MergeResolution.TakeLeft:
                    AppendLines(section.LeftLines);
                    break;
                case MergeResolution.TakeRight:
                    AppendLines(section.RightLines);
                    break;
                case MergeResolution.TakeLeftThenRight:
                    AppendLines(section.LeftLines);
                    AppendLines(section.RightLines);
                    break;
                case MergeResolution.TakeRightThenLeft:
                    AppendLines(section.RightLines);
                    AppendLines(section.LeftLines);
                    break;
                case MergeResolution.Custom:
                    Append(section.CustomText!);
                    break;
            }
        }
        return output.ToString();

        void AppendLines(IReadOnlyList<string> lines)
        {
            foreach (var line in lines) Append(line);
        }

        void Append(string text)
        {
            if (text.Length == 0) return;
            if (output.Length > 0 && output[^1] is not ('\r' or '\n')) output.Append(separator);
            output.Append(text);
        }
    }
}
