using System.Buffers;
using System.Globalization;
using LocalCompare.Core;

namespace LocalCompare.Engine.Text;

public sealed record InlineDiffResult(
    IReadOnlyList<InlineSpan> LeftSpans, IReadOnlyList<InlineSpan> RightSpans, bool IsApproximate);

public static class InlineDiff
{
    private const int MaxLength = 8192;

    public static InlineDiffResult Compare(string left, string right, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (left == right) return new([], [], false);
        if (left.Length > MaxLength || right.Length > MaxLength)
            return new(Entire(left), Entire(right), true);

        // 先裁剪安全可打印 ASCII 公共前后缀（不切断组合字符、CRLF 或代理对），大幅降低长行行内分词与 Diff 开销。
        int prefix = 0;
        int minLen = Math.Min(left.Length, right.Length);
        while (prefix < minLen && left[prefix] == right[prefix] && left[prefix] is >= ' ' and < '\u007f')
        {
            if ((prefix + 1 < left.Length && left[prefix + 1] is < ' ' or >= '\u007f') ||
                (prefix + 1 < right.Length && right[prefix + 1] is < ' ' or >= '\u007f'))
                break;
            prefix++;
        }
        int suffix = 0;
        while (left.Length - suffix > prefix && right.Length - suffix > prefix)
        {
            char lc = left[left.Length - 1 - suffix];
            char rc = right[right.Length - 1 - suffix];
            if (lc != rc || lc is < ' ' or >= '\u007f') break;
            suffix++;
        }

        int leftSubLen = left.Length - prefix - suffix;
        int rightSubLen = right.Length - prefix - suffix;
        if (leftSubLen == 0 || rightSubLen == 0)
        {
            IReadOnlyList<InlineSpan> ls = leftSubLen == 0 ? [] : [new InlineSpan(prefix, leftSubLen)];
            IReadOnlyList<InlineSpan> rs = rightSubLen == 0 ? [] : [new InlineSpan(prefix, rightSubLen)];
            return new(ls, rs, false);
        }

        // 不含组合字符、代理对或 CRLF 的常见 BMP 文本走零逐字字符串分配快路径。
        var leftSlice = left.AsSpan(prefix, leftSubLen);
        var rightSlice = right.AsSpan(prefix, rightSubLen);
        if (IsSimpleBmp(leftSlice) && IsSimpleBmp(rightSlice))
            return CompareSimpleBmp(leftSlice, rightSlice, prefix, cancellationToken);

        string subLeft = prefix == 0 && suffix == 0 ? left : left.Substring(prefix, leftSubLen);
        string subRight = prefix == 0 && suffix == 0 ? right : right.Substring(prefix, rightSubLen);
        var x = Tokenize(subLeft);
        var y = Tokenize(subRight);
        var script = MyersDiff.Compute(x.Tokens, y.Tokens, DiffAlgorithm.Myers, cancellationToken, 200_000);
        var l = new List<InlineSpan>();
        var r = new List<InlineSpan>();
        bool approximate = script.IsApproximate;
        foreach (var change in script.Edits)
        {
            int a = x.Starts[change.Left.Start], b = x.Starts[change.Left.End];
            int c = y.Starts[change.Right.Start], d = y.Starts[change.Right.End];
            // 仅细分词元有变化的范围。组合字符及表情始终作为完整文本元素处理。
            var detail = MyersDiff.Compute(x.Elements[a..b], y.Elements[c..d], DiffAlgorithm.Myers,
                cancellationToken, 200_000);
            approximate |= detail.IsApproximate;
            foreach (var edit in detail.Edits)
            {
                AddSpan(l, x.Offsets, a, edit.Left, prefix);
                AddSpan(r, y.Offsets, c, edit.Right, prefix);
            }
        }
        return new InlineDiffResult(l, r, approximate);
    }

    private static bool IsSimpleBmp(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch is >= ' ' and < '\u007f' or '\t') continue;
            if (ch is >= '\u4e00' and <= '\u9fff' or >= '\u3000' and <= '\u303f' or >= '\uff00' and <= '\uffef') continue;
            return false;
        }
        return true;
    }

    private static InlineDiffResult CompareSimpleBmp(ReadOnlySpan<char> left, ReadOnlySpan<char> right,
        int baseOffset, CancellationToken token)
    {
        // 先按词元边界切分并做词元级 Myers，再对差异词元直接按 char 码点做 Myers，避免逐字符 string 分配。
        int[] lStarts = ArrayPool<int>.Shared.Rent(left.Length + 1);
        int[] rStarts = ArrayPool<int>.Shared.Rent(right.Length + 1);
        int[] lTokIds = ArrayPool<int>.Shared.Rent(left.Length);
        int[] rTokIds = ArrayPool<int>.Shared.Rent(right.Length);
        int[] lChars = ArrayPool<int>.Shared.Rent(left.Length);
        int[] rChars = ArrayPool<int>.Shared.Rent(right.Length);
        try
        {
            int lTokCount = TokenizeSimple(left, lStarts);
            int rTokCount = TokenizeSimple(right, rStarts);

            // 简单词元表：仅对当前差异片段内的词元编码，用无冲突 FNV + 等值确认或小字典。
            var tokMap = new Dictionary<string, int>(Math.Min(lTokCount + rTokCount, 256), StringComparer.Ordinal);
            int nextId = 0;
            for (int i = 0; i < lTokCount; i++)
            {
                int s = lStarts[i], len = lStarts[i + 1] - s;
                if (len == 1) { lTokIds[i] = left[s]; continue; }
                string key = left.Slice(s, len).ToString();
                if (!tokMap.TryGetValue(key, out int id))
                {
                    id = 0x10000 + nextId++;
                    tokMap.Add(key, id);
                }
                lTokIds[i] = id;
            }
            for (int i = 0; i < rTokCount; i++)
            {
                int s = rStarts[i], len = rStarts[i + 1] - s;
                if (len == 1) { rTokIds[i] = right[s]; continue; }
                string key = right.Slice(s, len).ToString();
                if (!tokMap.TryGetValue(key, out int id))
                {
                    id = 0x10000 + nextId++;
                    tokMap.Add(key, id);
                }
                rTokIds[i] = id;
            }

            var script = MyersDiff.ComputeIds(lTokIds.AsSpan(0, lTokCount), rTokIds.AsSpan(0, rTokCount), token, 200_000);
            var l = new List<InlineSpan>(script.Edits.Count);
            var r = new List<InlineSpan>(script.Edits.Count);
            bool approximate = script.IsApproximate;
            foreach (var change in script.Edits)
            {
                int a = lStarts[change.Left.Start], b = lStarts[change.Left.End];
                int c = rStarts[change.Right.Start], d = rStarts[change.Right.End];
                int ln = b - a, rn = d - c;
                if (ln == 0)
                {
                    r.Add(new InlineSpan(baseOffset + c, rn));
                    continue;
                }
                if (rn == 0)
                {
                    l.Add(new InlineSpan(baseOffset + a, ln));
                    continue;
                }
                for (int i = 0; i < ln; i++) lChars[i] = left[a + i];
                for (int i = 0; i < rn; i++) rChars[i] = right[c + i];
                var detail = MyersDiff.ComputeIds(lChars.AsSpan(0, ln), rChars.AsSpan(0, rn), token, 200_000);
                approximate |= detail.IsApproximate;
                foreach (var edit in detail.Edits)
                {
                    if (edit.Left.Count > 0) l.Add(new InlineSpan(baseOffset + a + edit.Left.Start, edit.Left.Count));
                    if (edit.Right.Count > 0) r.Add(new InlineSpan(baseOffset + c + edit.Right.Start, edit.Right.Count));
                }
            }
            return new InlineDiffResult(l, r, approximate);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(lStarts);
            ArrayPool<int>.Shared.Return(rStarts);
            ArrayPool<int>.Shared.Return(lTokIds);
            ArrayPool<int>.Shared.Return(rTokIds);
            ArrayPool<int>.Shared.Return(lChars);
            ArrayPool<int>.Shared.Return(rChars);
        }
    }

    private static int TokenizeSimple(ReadOnlySpan<char> text, int[] starts)
    {
        int count = 0;
        int previous = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            int category = char.IsLetterOrDigit(ch) || ch == '_' ? 1 : char.IsWhiteSpace(ch) ? 2 : 0;
            if (category == 0 || category != previous) starts[count++] = i;
            previous = category;
        }
        starts[count] = text.Length;
        return count;
    }

    internal static IReadOnlyList<InlineSpan> Entire(string text) =>
        text.Length == 0 ? [] : [new InlineSpan(0, text.Length)];

    private static void AddSpan(List<InlineSpan> spans, int[] offsets, int start, LineRange range, int baseOffset)
    {
        if (range.Count == 0) return;
        int first = offsets[start + range.Start];
        spans.Add(new InlineSpan(baseOffset + first, offsets[start + range.End] - first));
    }

    private sealed record Parts(string[] Elements, int[] Offsets, List<string> Tokens, List<int> Starts);

    private static Parts Tokenize(string text)
    {
        var offsets = StringInfo.ParseCombiningCharacters(text);
        var elements = new string[offsets.Length];
        Array.Resize(ref offsets, elements.Length + 1);
        offsets[^1] = text.Length;
        var tokens = new List<string>();
        var starts = new List<int>();
        int previous = -1;
        for (int i = 0; i < elements.Length; i++)
        {
            elements[i] = text[offsets[i]..offsets[i + 1]];
            char ch = elements[i][0];
            int category = char.IsLetterOrDigit(ch) || ch == '_' ? 1 : char.IsWhiteSpace(ch) ? 2 : 0;
            if (category == 0 || category != previous) starts.Add(i);
            previous = category;
        }
        starts.Add(elements.Length);
        for (int i = 1; i < starts.Count; i++)
            tokens.Add(text[offsets[starts[i - 1]]..offsets[starts[i]]]);
        return new Parts(elements, offsets, tokens, starts);
    }
}
