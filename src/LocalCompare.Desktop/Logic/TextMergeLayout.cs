using LocalCompare.Core;
using LocalCompare.Engine.Merge;
using System.Text;

namespace LocalCompare.Desktop.Logic;

internal sealed record TextMergeLayout(MergeResult Result, TextColumn Left, TextColumn Base, TextColumn Right,
    int[] Conflicts, int[] Starts)
{
    public static TextMergeLayout Build(string basis, string left, string right, CancellationToken token)
    {
        var result = new Diff3MergeEngine().Merge(basis, left, right, token);
        var starts = new int[result.Sections.Count];
        var conflicts = new List<int>();
        var a = new ColumnBuilder();
        var b = new ColumnBuilder();
        var c = new ColumnBuilder();
        int row = 0;
        foreach (var section in result.Sections)
        {
            starts[section.Index] = row;
            bool conflict = section.Kind == MergeSectionKind.Conflict;
            if (conflict) conflicts.Add(section.Index);
            int length = Math.Max(section.LeftLines.Count, Math.Max(section.BaseLines.Count, section.RightLines.Count));
            for (int i = 0; i < length; i++, row++)
            {
                token.ThrowIfCancellationRequested();
                Add(a, section.LeftLines, section.Kind != MergeSectionKind.RightOnly ? "LeftBackground" : null);
                Add(b, section.BaseLines, "DiffBackground");
                Add(c, section.RightLines, section.Kind != MergeSectionKind.LeftOnly ? "RightBackground" : null);

                void Add(ColumnBuilder builder, IReadOnlyList<string> lines, string? color)
                {
                    string? background = section.Kind switch
                    {
                        MergeSectionKind.Unchanged => null, MergeSectionKind.Conflict => "ConflictBackground",
                        _ => color
                    };
                    builder.Append(row, section.Index, i < lines.Count ? lines[i] : null, background);
                }
            }
        }
        return new(result, a.Finish(), b.Finish(), c.Finish(), conflicts.ToArray(), starts);
    }

    private sealed class ColumnBuilder
    {
        private readonly List<TextDisplayRow> lines = [];
        private readonly StringBuilder text = new();
        private int number;
        public void Append(int row, int section, string? raw, string? background)
        {
            if (row != 0) text.Append('\n');
            if (raw != null) text.Append(raw, 0, raw.Length - TextLines.Ending(raw).Length);
            lines.Add(new(row, raw == null ? null : ++number, section, raw == null ? "PlaceholderBrush" : background));
        }
        public TextColumn Finish() => new(text.ToString(), lines.ToArray());
    }
}

internal sealed record TextMergeDraft(string Preview, int[] StartLines)
{
    // 预览未解决区块时临时使用共同祖先。输出拼接及末行修复仍由引擎负责。
    public static TextMergeDraft Create(MergeResult result)
    {
        var lines = new int[result.Sections.Count];
        var pending = new List<int>();
        int line = 1;
        try
        {
            foreach (var s in result.Sections)
            {
                lines[s.Index] = line;
                if (s.Resolution == MergeResolution.Unresolved)
                {
                    pending.Add(s.Index);
                    result.Resolve(s.Index, MergeResolution.TakeBase);
                }
                line += s.Resolution switch
                {
                    MergeResolution.TakeLeft => s.LeftLines.Count,
                    MergeResolution.TakeRight => s.RightLines.Count,
                    MergeResolution.TakeBase => s.BaseLines.Count,
                    MergeResolution.Custom => TextLines.Split(s.CustomText!).Length,
                    _ => s.LeftLines.Count + s.RightLines.Count
                };
            }
            return new(result.GetMergedText(), lines);
        }
        finally
        {
            foreach (int index in pending) result.Resolve(index, MergeResolution.Unresolved);
        }
    }

    // 将用户在输出区的手工改动与新采纳的内容再次进行三方合并，防止覆盖无关编辑。
    public MergeResult? CarryEdits(string edited, TextMergeDraft next, CancellationToken token) =>
        Preview == edited ? null : new Diff3MergeEngine().Merge(Preview, edited, next.Preview, token);
}
