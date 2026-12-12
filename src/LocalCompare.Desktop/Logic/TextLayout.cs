using LocalCompare.Core;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Text;
using System.Text;

namespace LocalCompare.Desktop.Logic;

// 显示行指向原始 Rows。筛选和空白占位均不能改变复制操作的下标。
internal readonly record struct TextDisplayRow(int Row, int? Number, int Block,
    string? Background, IReadOnlyList<InlineSpan>? Spans = null);

internal sealed record TextColumn(string Content, TextDisplayRow[] Lines)
{
    public int Find(int row)
    {
        int first = 0, end = Lines.Length;
        while (first < end)
        {
            int middle = (first + end) / 2;
            if (Lines[middle].Row < row) first = middle + 1;
            else end = middle;
        }
        return Math.Min(first, Lines.Length - 1);
    }
}

internal sealed record TextLayout(TextDiffResult Result, TextColumn Left, TextColumn Right, bool Editing)
{
    public static TextLayout Build(string left, string right, TextFileFormat leftFormat,
        TextFileFormat rightFormat, TextCompareOptions options, bool editing, CancellationToken token)
    {
        var diff = new TextDiffEngine().Compare(left, right, options, token);
        var result = new TextDiffResult(diff.Rows, diff.Blocks, diff.VisibleRows, diff.IsApproximate)
        {
            LeftEncoding = Info(leftFormat), RightEncoding = Info(rightFormat)
        };
        var rows = editing ? result.Rows : result.VisibleRows;
        var first = new List<TextDisplayRow>(rows.Count);
        var second = new List<TextDisplayRow>(rows.Count);
        var a = new StringBuilder();
        var b = new StringBuilder();
        int index = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            // 每对源行号（含单侧空引用）唯一，重复文本也可精确定位。
            while (result.Rows[index].LeftLine != row.LeftLine || result.Rows[index].RightLine != row.RightLine)
                index++;
            Add(first, a, row.LeftLine, row.LeftRaw, row.LeftSpans, "LeftBackground", row);
            Add(second, b, row.RightLine, row.RightRaw, row.RightSpans, "RightBackground", row);
            index++;
        }
        return new(result, new(a.ToString(), first.ToArray()), new(b.ToString(), second.ToArray()), editing);

        static TextEncodingInfo Info(TextFileFormat format) =>
            new(format.Encoding.CodePage, format.Encoding.WebName, format.HasBom);

        void Add(List<TextDisplayRow> lines, StringBuilder text, int? number, string? raw,
            IReadOnlyList<InlineSpan> spans, string color, AlignedRow row)
        {
            if (editing && number is null) return;
            if (!editing)
            {
                if (lines.Count > 0) text.Append('\n');
                if (raw != null) text.Append(raw, 0, raw.Length - TextLines.Ending(raw).Length);
            }
            string? background = raw == null ? "PlaceholderBrush" : row.Kind switch
            {
                DiffKind.Equal => null, DiffKind.UnimportantDiff => "SameBackground", _ => color
            };
            lines.Add(new(index, number + 1, row.BlockId, background, spans));
        }
    }
}

internal static class TextFiles
{
    public static readonly TextFileFormat Default = new(new UTF8Encoding(false, true), false, LineEndingKind.None);

    public static string Describe(TextFileFormat format) =>
        format.Encoding.WebName.ToUpperInvariant() + (format.HasBom ? " BOM" : "") + "  |  " +
        (format.LineEndings switch
        {
            LineEndingKind.Mixed => "混合换行", LineEndingKind.None => "无换行", _ => format.LineEndings.ToString()
        });

    public static async Task<(TextFile File, FileVersion? Version)> ReadAsync(string? path,
        bool allowMissing, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(path)) return (new("", Default, false), null);
        var version = FileVersion.Capture(path);
        if (version == null && allowMissing && !Directory.Exists(path)) return (new("", Default, false), null);
        var file = await EncodingDetector.ReadTextAsync(path, token).ConfigureAwait(false);
        if (FileVersion.Capture(path) != version) throw new IOException($"读取期间文件已改变，请刷新。{path}");
        return (file, version);
    }
}
