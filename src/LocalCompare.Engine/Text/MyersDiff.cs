using System.Buffers;
using LocalCompare.Core;

namespace LocalCompare.Engine.Text;

/// <summary>把左侧区间删除并插入右侧区间。任一侧长度允许为零。</summary>
public readonly record struct TextEdit(LineRange Left, LineRange Right);
public sealed record EditScript(IReadOnlyList<TextEdit> Edits, bool IsApproximate);

public static class MyersDiff
{
    public static EditScript Compare(IReadOnlyList<string> left, IReadOnlyList<string> right,
        CancellationToken cancellationToken = default) =>
        Compute(left, right, DiffAlgorithm.Myers, cancellationToken);

    internal static EditScript Compute(IReadOnlyList<string> left, IReadOnlyList<string> right,
        DiffAlgorithm algorithm, CancellationToken token, int budget = 16_000_000)
    {
        token.ThrowIfCancellationRequested();
        int start = 0;
        int leftEnd = left.Count;
        int rightEnd = right.Count;

        // 先裁剪首尾公共行，大部分改动集中在局部的大文件可直接跳过整行哈希映射。
        while (start < leftEnd && start < rightEnd && left[start] == right[start])
        {
            if ((start & 4095) == 0) token.ThrowIfCancellationRequested();
            start++;
        }
        while (start < leftEnd && start < rightEnd && left[leftEnd - 1] == right[rightEnd - 1])
        {
            if ((leftEnd & 4095) == 0) token.ThrowIfCancellationRequested();
            leftEnd--;
            rightEnd--;
        }
        if (start == leftEnd && start == rightEnd) return new EditScript([], false);
        if (start == leftEnd || start == rightEnd)
            return new EditScript([new TextEdit(new LineRange(start, leftEnd - start), new LineRange(start, rightEnd - start))], false);

        int n0 = leftEnd - start;
        int m0 = rightEnd - start;

        // 将剩余区间的唯一行映射为密集整数 ID，避免 Myers/Patience 内层循环反复做字符串比较与哈希。
        int[] leftIds = ArrayPool<int>.Shared.Rent(n0);
        int[] rightIds = ArrayPool<int>.Shared.Rent(m0);
        int maxLimit = (n0 + m0 + 1) / 2;
        int bufLen = 2 * maxLimit + 3;
        int[] forward = ArrayPool<int>.Shared.Rent(bufLen);
        int[] backward = ArrayPool<int>.Shared.Rent(bufLen);
        PatienceDiff.AnchorScratch? patienceScratch = null;

        try
        {
            var idMap = new Dictionary<string, int>(Math.Min(n0 + m0, 65536), StringComparer.Ordinal);
            int nextId = 0;
            for (int i = 0; i < n0; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                string line = left[start + i];
                if (!idMap.TryGetValue(line, out int id))
                {
                    id = nextId++;
                    idMap.Add(line, id);
                }
                leftIds[i] = id;
            }
            for (int j = 0; j < m0; j++)
            {
                if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
                string line = right[start + j];
                if (!idMap.TryGetValue(line, out int id))
                {
                    id = nextId++;
                    idMap.Add(line, id);
                }
                rightIds[j] = id;
            }

            if (algorithm != DiffAlgorithm.Myers)
                patienceScratch = new PatienceDiff.AnchorScratch(nextId);

            return RunCore(leftIds, n0, rightIds, m0, start, algorithm, forward, backward, patienceScratch, ref budget, token);
        }
        finally
        {
            patienceScratch?.Dispose();
            ArrayPool<int>.Shared.Return(leftIds);
            ArrayPool<int>.Shared.Return(rightIds);
            ArrayPool<int>.Shared.Return(forward);
            ArrayPool<int>.Shared.Return(backward);
        }
    }

    internal static EditScript ComputeIds(ReadOnlySpan<int> left, ReadOnlySpan<int> right,
        CancellationToken token, int budget = 200_000)
    {
        token.ThrowIfCancellationRequested();
        int start = 0;
        int leftEnd = left.Length;
        int rightEnd = right.Length;
        while (start < leftEnd && start < rightEnd && left[start] == right[start]) start++;
        while (start < leftEnd && start < rightEnd && left[leftEnd - 1] == right[rightEnd - 1])
        {
            leftEnd--;
            rightEnd--;
        }
        if (start == leftEnd && start == rightEnd) return new EditScript([], false);
        if (start == leftEnd || start == rightEnd)
            return new EditScript([new TextEdit(new LineRange(start, leftEnd - start), new LineRange(start, rightEnd - start))], false);

        int n0 = leftEnd - start;
        int m0 = rightEnd - start;
        int[] lBuf = ArrayPool<int>.Shared.Rent(n0);
        int[] rBuf = ArrayPool<int>.Shared.Rent(m0);
        int maxLimit = (n0 + m0 + 1) / 2;
        int bufLen = 2 * maxLimit + 3;
        int[] forward = ArrayPool<int>.Shared.Rent(bufLen);
        int[] backward = ArrayPool<int>.Shared.Rent(bufLen);
        try
        {
            left.Slice(start, n0).CopyTo(lBuf);
            right.Slice(start, m0).CopyTo(rBuf);
            return RunCore(lBuf, n0, rBuf, m0, start, DiffAlgorithm.Myers, forward, backward, null, ref budget, token);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(lBuf);
            ArrayPool<int>.Shared.Return(rBuf);
            ArrayPool<int>.Shared.Return(forward);
            ArrayPool<int>.Shared.Return(backward);
        }
    }

    private static EditScript RunCore(
        int[] leftIds, int n0, int[] rightIds, int m0, int start,
        DiffAlgorithm algorithm, int[] forward, int[] backward,
        PatienceDiff.AnchorScratch? patienceScratch, ref int budget, CancellationToken token)
    {
        var edits = new List<TextEdit>();
        bool approximate = false;
        int remainingBudget = budget;
        Visit(0, n0, 0, m0, 0);
        budget = remainingBudget;
        return new EditScript(edits, approximate);

        void Add(int a, int b, int c, int d)
        {
            if (a == b && c == d) return;
            int la = start + a, lb = start + b, rc = start + c, rd = start + d;
            if (edits.Count > 0 && edits[^1].Left.End == la && edits[^1].Right.End == rc)
            {
                la = edits[^1].Left.Start;
                rc = edits[^1].Right.Start;
                edits.RemoveAt(edits.Count - 1);
            }
            edits.Add(new TextEdit(new LineRange(la, lb - la), new LineRange(rc, rd - rc)));
        }

        void Visit(int a, int b, int c, int d, int depth)
        {
            token.ThrowIfCancellationRequested();
            while (a < b && c < d && leftIds[a] == rightIds[c])
            {
                if ((a & 4095) == 0) token.ThrowIfCancellationRequested();
                a++;
                c++;
            }
            while (a < b && c < d && leftIds[b - 1] == rightIds[d - 1])
            {
                if ((b & 4095) == 0) token.ThrowIfCancellationRequested();
                b--;
                d--;
            }
            if (a == b || c == d)
            {
                Add(a, b, c, d);
                return;
            }

            // 仅剩一行时直接找匹配，避免极不对称区间的额外开销。
            if (b - a == 1 || d - c == 1)
            {
                for (int i = a; i < b; i++)
                for (int j = c; j < d; j++)
                {
                    if (((i + j) & 4095) == 0) token.ThrowIfCancellationRequested();
                    if (leftIds[i] != rightIds[j]) continue;
                    Add(a, i, c, j);
                    Add(i + 1, b, j + 1, d);
                    return;
                }
                Add(a, b, c, d);
                return;
            }

            if (depth < 32 && patienceScratch is not null && (algorithm == DiffAlgorithm.Patience ||
                (algorithm == DiffAlgorithm.Auto && (b - a) + (d - c) >= 256)))
            {
                var anchors = PatienceDiff.FindAnchors(leftIds, a, b, rightIds, c, d, patienceScratch, token);
                if (anchors.Count > 0)
                {
                    foreach (var (x, y) in anchors)
                    {
                        Visit(a, x, c, y, depth + 1);
                        a = x + 1;
                        c = y + 1;
                    }
                    Visit(a, b, c, d, depth + 1);
                    return;
                }
            }

            var split = FindSplit(leftIds, a, b, rightIds, c, d, forward, backward, ref remainingBudget, token);
            if (split is null)
            {
                // 超预算时仍精确保留两边原文，允许整块复制。
                approximate = true;
                Add(a, b, c, d);
                return;
            }
            var (midLeft, midRight) = split.Value;
            Visit(a, midLeft, c, midRight, depth + 1);
            Visit(midLeft, b, midRight, d, depth + 1);
        }
    }

    // 同时从两端沿编辑图的对角线推进，首个相交点平分最短编辑路径。
    // 复用同一对池化数组且仅访问当前步长区间，消除递归中的重复堆分配和全数组清零。
    private static (int Left, int Right)? FindSplit(
        int[] left, int a, int b, int[] right, int c, int d,
        int[] forward, int[] backward, ref int budget, CancellationToken token)
    {
        int n = b - a, m = d - c, delta = n - m;
        int limit = (n + m + 1) / 2;
        if (budget <= 0) return null;
        int offset = limit + 1;
        forward[offset + 1] = 0;
        backward[offset + 1] = 0;
        bool odd = (delta & 1) != 0;
        for (int distance = 0; distance <= limit; distance++)
        {
            token.ThrowIfCancellationRequested();
            for (int direction = 0; direction < 2; direction++)
            {
                bool reverse = direction == 1;
                var here = reverse ? backward : forward;
                var other = reverse ? forward : backward;
                int first = Math.Max(-distance, distance - 2 * m);
                int last = Math.Min(distance, 2 * n - distance);
                int reach = reverse ? distance : distance - 1;
                int otherFirst = Math.Max(-reach, reach - 2 * m);
                int otherLast = Math.Min(reach, 2 * n - reach);
                for (int k = first; k <= last; k += 2)
                {
                    if (--budget < 0) return null;
                    int at = offset + k;
                    int x = k == -distance || (k != distance && here[at - 1] < here[at + 1])
                        ? here[at + 1] : here[at - 1] + 1;
                    int y = x - k;
                    if (reverse)
                    {
                        while (x < n && y < m && left[b - x - 1] == right[d - y - 1])
                        {
                            if ((x & 4095) == 0) token.ThrowIfCancellationRequested();
                            x++;
                            y++;
                        }
                    }
                    else
                    {
                        while (x < n && y < m && left[a + x] == right[c + y])
                        {
                            if ((x & 4095) == 0) token.ThrowIfCancellationRequested();
                            x++;
                            y++;
                        }
                    }
                    here[at] = x;
                    if (odd == reverse) continue;
                    int opposite = delta - k;
                    if (opposite < otherFirst || opposite > otherLast) continue;
                    int back = other[offset + opposite];
                    if (x + back < n) continue;
                    return reverse ? (b - x, d - y) : (a + x, c + y);
                }
            }
        }
        throw new InvalidOperationException("无法找到编辑路径。");
    }
}
