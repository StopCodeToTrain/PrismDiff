using System.Text;
using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Text;

public sealed class TextDiffEngine
{
    public async Task<TextDiffResult> CompareFilesAsync(string leftPath, string rightPath,
        TextCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        var leftTask = EncodingDetector.ReadTextAsync(leftPath, cancellationToken);
        var rightTask = EncodingDetector.ReadTextAsync(rightPath, cancellationToken);
        await Task.WhenAll(leftTask, rightTask).ConfigureAwait(false);
        var left = leftTask.Result;
        var right = rightTask.Result;
        return await Task.Run(() => CompareCore(left.Text, right.Text, options, cancellationToken,
            Info(left.Format), Info(right.Format)), cancellationToken).ConfigureAwait(false);

        static TextEncodingInfo Info(TextFileFormat format) =>
            new(format.Encoding.CodePage, format.Encoding.WebName, format.HasBom);
    }

    public Task<TextDiffResult> CompareAsync(string leftText, string rightText,
        TextCompareOptions? options = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Compare(leftText, rightText, options, cancellationToken), cancellationToken);

    public TextDiffResult Compare(string leftText, string rightText,
        TextCompareOptions? options = null, CancellationToken cancellationToken = default) =>
        CompareCore(leftText, rightText, options, cancellationToken, null, null);

    private static TextDiffResult CompareCore(string leftText, string rightText, TextCompareOptions? options,
        CancellationToken cancellationToken, TextEncodingInfo? leftEncoding, TextEncodingInfo? rightEncoding)
    {
        options ??= new TextCompareOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.ContextLines);
        if (!Enum.IsDefined(options.Algorithm) || !Enum.IsDefined(options.DisplayFilter))
            throw new ArgumentException("未知的比较算法或显示筛选条件。", nameof(options));
        var left = TextLines.Split(leftText, cancellationToken);
        var right = TextLines.Split(rightText, cancellationToken);
        var l = Keys(left, right, options, cancellationToken);
        var r = Keys(right, left, options, cancellationToken);
        var script = MyersDiff.Compute(l, r, options.Algorithm, cancellationToken);
        var rows = new List<AlignedRow>(Math.Max(left.Length, right.Length));
        var blocks = new List<DiffBlock>();
        bool approximate = script.IsApproximate;
        int inlineBudget = 2_000_000;
        int x = 0, y = 0, from = 0, leftStart = 0, rightStart = 0;
        int consumed = 0;
        foreach (var edit in script.Edits)
        {
            while (consumed < edit.Left.Start)
            {
                AddPair(true, true, true);
                consumed++;
            }
            approximate |= LineMatcher.UsesPositionalFallback(edit);
            foreach (var pair in LineMatcher.Match(l, r, edit, cancellationToken))
                AddPair(pair.Left.HasValue, pair.Right.HasValue,
                    pair.Left is int i && pair.Right is int j && l[i] == r[j]);
            consumed = edit.Left.End;
        }
        for (; consumed < l.Count; consumed++) AddPair(true, true, true);
        AddPair(false, false, true);
        FinishBlock();
        var visible = Filter(rows, options, cancellationToken);
        return new TextDiffResult(rows, blocks, visible, approximate)
        {
            LeftEncoding = leftEncoding, RightEncoding = rightEncoding
        };

        // 先对齐有效行，再把被忽略的空行放回原位，避免空行干扰最长公共子序列。
        void AddPair(bool hasLeft, bool hasRight, bool equivalent)
        {
            if (options.IgnoreBlankLines)
            {
                while (true)
                {
                    bool skipLeft = (hasLeft || !hasRight) && x < left.Length && string.IsNullOrWhiteSpace(left[x]);
                    bool skipRight = (hasRight || !hasLeft) && y < right.Length && string.IsNullOrWhiteSpace(right[y]);
                    if (!skipLeft && !skipRight) break;
                    AddRow(skipLeft, skipRight, true);
                }
            }
            if (hasLeft || hasRight) AddRow(hasLeft, hasRight, equivalent);
        }

        void AddRow(bool hasLeft, bool hasRight, bool equivalent)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? a = hasLeft ? left[x] : null;
            string? b = hasRight ? right[y] : null;
            var kind = a == b ? DiffKind.Equal : equivalent ? DiffKind.UnimportantDiff :
                a is null ? DiffKind.Insert : b is null ? DiffKind.Delete : DiffKind.Modify;
            if (kind == DiffKind.Equal || (from < rows.Count &&
                (kind == DiffKind.UnimportantDiff) != (rows[from].Kind == DiffKind.UnimportantDiff)))
                FinishBlock();
            IReadOnlyList<InlineSpan> first = [], second = [];
            if (kind != DiffKind.Equal && a is not null && b is not null)
            {
                string firstText = TextLines.Content(a), secondText = TextLines.Content(b);
                if (firstText != secondText)
                {
                    if (inlineBudget > 0)
                    {
                        var detail = InlineDiff.Compare(firstText, secondText, cancellationToken);
                        first = detail.LeftSpans;
                        second = detail.RightSpans;
                        approximate |= detail.IsApproximate;
                        inlineBudget -= Math.Max(64, firstText.Length + secondText.Length);
                    }
                    else
                    {
                        first = InlineDiff.Entire(firstText);
                        second = InlineDiff.Entire(secondText);
                        approximate = true;
                    }
                }
            }
            rows.Add(new AlignedRow(hasLeft ? x++ : null, hasRight ? y++ : null, a, b, kind,
                kind == DiffKind.Equal ? -1 : blocks.Count, first, second));
            if (kind == DiffKind.Equal)
            {
                from = rows.Count;
                leftStart = x;
                rightStart = y;
            }
        }

        void FinishBlock()
        {
            if (from == rows.Count) return;
            var kind = rows[from].Kind == DiffKind.UnimportantDiff ? DiffKind.UnimportantDiff :
                x == leftStart ? DiffKind.Insert : y == rightStart ? DiffKind.Delete : DiffKind.Modify;
            blocks.Add(new DiffBlock(blocks.Count, new(leftStart, x - leftStart), new(rightStart, y - rightStart),
                kind, new(from, rows.Count - from)));
            from = rows.Count;
            leftStart = x;
            rightStart = y;
        }
    }

    private static IReadOnlyList<string> Keys(string[] lines, string[] opposite, TextCompareOptions options,
        CancellationToken token)
    {
        if (!(options.IgnoreWhitespace || options.IgnoreLeadingTrailingWhitespace || options.IgnoreCase ||
              options.IgnoreBlankLines || options.IgnoreLineEndings)) return lines;

        var keys = new List<string>(lines.Length);
        foreach (string line in lines)
        {
            token.ThrowIfCancellationRequested();
            if (options.IgnoreBlankLines && string.IsNullOrWhiteSpace(line)) continue;
            string text = Normalize(TextLines.Content(line));
            keys.Add(options.IgnoreLineEndings ? text : text + TextLines.Ending(line));
        }

        // 无换行的末行后追加空白行时，连接它们的换行仅由这次追加产生。
        // 仅改变末尾换行、或两个已有换行符的样式不同，仍按换行规则比较。
        if (options.IgnoreBlankLines && !options.IgnoreLineEndings && keys.Count > 0 &&
            string.IsNullOrWhiteSpace(lines[^1]) && opposite.Length > 0 &&
            !string.IsNullOrWhiteSpace(opposite[^1]) && TextLines.Ending(opposite[^1]).Length == 0)
        {
            string body = TextLines.Content(keys[^1]);
            if (body == Normalize(opposite[^1])) keys[^1] = body;
        }
        return keys;

        string Normalize(string text)
        {
            if (options.IgnoreWhitespace)
            {
                var builder = new StringBuilder(text.Length);
                for (int i = 0; i < text.Length; i++)
                {
                    if ((i & 8191) == 0) token.ThrowIfCancellationRequested();
                    if (!char.IsWhiteSpace(text[i])) builder.Append(text[i]);
                }
                text = builder.ToString();
            }
            else if (options.IgnoreLeadingTrailingWhitespace) text = text.Trim();
            return options.IgnoreCase ? text.ToUpperInvariant() : text;
        }
    }

    private static IReadOnlyList<AlignedRow> Filter(List<AlignedRow> rows, TextCompareOptions options, CancellationToken token)
    {
        if (options.DisplayFilter == DisplayFilter.All) return rows;
        var visible = new List<AlignedRow>();
        int next = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (options.DisplayFilter == DisplayFilter.IdenticalOnly)
            {
                if (rows[i].Kind == DiffKind.Equal) visible.Add(rows[i]);
            }
            else if (rows[i].Kind != DiffKind.Equal)
            {
                int stop = i + Math.Min(options.ContextLines, rows.Count - 1 - i);
                next = Math.Max(next, i - options.ContextLines);
                while (next <= stop) visible.Add(rows[next++]);
            }
        }
        return visible;
    }
}
