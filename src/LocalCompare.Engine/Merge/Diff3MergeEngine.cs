using LocalCompare.Core;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Text;

namespace LocalCompare.Engine.Merge;

public sealed class Diff3MergeEngine
{
    public async Task<MergeResult> MergeFilesAsync(string basePath, string leftPath, string rightPath,
        CancellationToken cancellationToken = default)
    {
        var original = await EncodingDetector.ReadTextAsync(basePath, cancellationToken).ConfigureAwait(false);
        var left = await EncodingDetector.ReadTextAsync(leftPath, cancellationToken).ConfigureAwait(false);
        var right = await EncodingDetector.ReadTextAsync(rightPath, cancellationToken).ConfigureAwait(false);
        return await MergeAsync(original.Text, left.Text, right.Text, cancellationToken).ConfigureAwait(false);
    }

    public Task<MergeResult> MergeAsync(string baseText, string leftText, string rightText,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Merge(baseText, leftText, rightText, cancellationToken), cancellationToken);

    public MergeResult Merge(string baseText, string leftText, string rightText,
        CancellationToken cancellationToken = default)
    {
        var original = TextLines.Split(baseText, cancellationToken);
        var left = TextLines.Split(leftText, cancellationToken);
        var right = TextLines.Split(rightText, cancellationToken);
        // 始终比较实际文本，避免把审阅时忽略的空白、大小写或换行改动静默丢弃。
        var l = MyersDiff.Compute(original, left, DiffAlgorithm.Auto, cancellationToken);
        var r = MyersDiff.Compute(original, right, DiffAlgorithm.Auto, cancellationToken);
        var sections = new List<MergeSection>();
        int bi = 0, li = 0, ri = 0;
        int i = 0, j = 0;
        while (i < l.Edits.Count || j < r.Edits.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = Next();
            int start = next.Edit.Left.Start;
            if (bi < start) Emit(start, 0, 0, true);
            int end = start, leftDelta = 0, rightDelta = 0;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (edit, onLeft) = next;
                end = Math.Max(end, edit.Left.End);
                int delta = edit.Right.Count - edit.Left.Count;
                if (onLeft)
                {
                    i++;
                    leftDelta += delta;
                }
                else
                {
                    j++;
                    rightDelta += delta;
                }
                if (i == l.Edits.Count && j == r.Edits.Count) break;
                next = Next();
                // 半开区间首尾相接时可独立采纳。同一位置的两个插入需放在一起判断。
            } while (next.Edit.Left.Start < end ||
                     (end == start && next.Edit.Left == new LineRange(start, 0)));
            Emit(end, leftDelta, rightDelta, false);
        }
        if (bi < original.Length) Emit(original.Length, 0, 0, true);
        string separator = original.Concat(left).Concat(right).Select(TextLines.Ending)
            .FirstOrDefault(s => s.Length > 0) ?? Environment.NewLine;
        return new MergeResult(sections, separator, l.IsApproximate || r.IsApproximate);

        (TextEdit Edit, bool OnLeft) Next()
        {
            if (i == l.Edits.Count) return (r.Edits[j], false);
            if (j == r.Edits.Count) return (l.Edits[i], true);
            var a = l.Edits[i];
            var b = r.Edits[j];
            // 插入排在同一坐标处的替换或删除之前。
            return a.Left.Start < b.Left.Start || (a.Left.Start == b.Left.Start && a.Left.Count <= b.Left.Count)
                ? (a, true) : (b, false);
        }

        void Emit(int end, int leftDelta, int rightDelta, bool unchanged)
        {
            int length = end - bi;
            var basis = new ArraySegment<string>(original, bi, length);
            var first = new ArraySegment<string>(left, li, length + leftDelta);
            var second = new ArraySegment<string>(right, ri, length + rightDelta);
            var kind = unchanged ? MergeSectionKind.Unchanged :
                first.AsSpan().SequenceEqual(second.AsSpan()) ? MergeSectionKind.Both :
                first.AsSpan().SequenceEqual(basis.AsSpan()) ? MergeSectionKind.RightOnly :
                second.AsSpan().SequenceEqual(basis.AsSpan()) ? MergeSectionKind.LeftOnly :
                MergeSectionKind.Conflict;
            sections.Add(new MergeSection(sections.Count, kind, new LineRange(bi, length), basis, first, second));
            bi = end;
            li += first.Count;
            ri += second.Count;
        }
    }
}
