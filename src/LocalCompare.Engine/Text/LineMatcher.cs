using LocalCompare.Core;

namespace LocalCompare.Engine.Text;

public readonly record struct LinePair(int? Left, int? Right);

public static class LineMatcher
{
    private const int MaxCandidates = 40_000;
    private const double MinSimilarity = 0.45;

    internal static bool UsesPositionalFallback(TextEdit edit) =>
        edit.Left.Count > 0 && edit.Right.Count > 0 &&
        ((long)edit.Left.Count * edit.Right.Count > MaxCandidates || edit.Left.Count + edit.Right.Count > 1024);

    public static IEnumerable<LinePair> Match(
        IReadOnlyList<string> left, IReadOnlyList<string> right, TextEdit edit,
        CancellationToken cancellationToken = default)
    {
        int a = edit.Left.Start, b = edit.Right.Start;
        int n = edit.Left.Count, m = edit.Right.Count;
        // 大块按位置对应，避免构造无界的配对矩阵。
        if (n == 0 || m == 0 || (n == 1 && m == 1) || UsesPositionalFallback(edit))
        {
            for (int i = 0; i < Math.Max(n, m); i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new LinePair(i < n ? a + i : null, i < m ? b + i : null);
            }
            yield break;
        }

        var l = BuildProfiles(left, edit.Left, cancellationToken);
        var r = BuildProfiles(right, edit.Right, cancellationToken);
        var scores = new double[n + 1, m + 1];
        var paired = new bool[n, m];
        // 自后往前求最大总相似度，回溯时保留双方行序。
        for (int i = n - 1; i >= 0; i--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int j = m - 1; j >= 0; j--)
            {
                double similarity = Similarity(l[i], r[j]);
                double skip = Math.Max(scores[i + 1, j], scores[i, j + 1]);
                double take = scores[i + 1, j + 1] + similarity;
                paired[i, j] = similarity >= MinSimilarity && take >= skip;
                scores[i, j] = paired[i, j] ? take : skip;
            }
        }

        int x = 0, y = 0;
        while (x < n || y < m)
        {
            if (x < n && y < m && paired[x, y]) yield return new LinePair(a + x++, b + y++);
            else if (y == m || (x < n && scores[x + 1, y] >= scores[x, y + 1]))
                yield return new LinePair(a + x++, null);
            else yield return new LinePair(null, b + y++);
        }
    }

    private sealed record Profile(Dictionary<int, int> Pairs, int Count);

    private static Profile[] BuildProfiles(IReadOnlyList<string> lines, LineRange range, CancellationToken token)
    {
        var profiles = new Profile[range.Count];
        for (int i = 0; i < profiles.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var text = lines[range.Start + i];
            var content = text.AsSpan(0, text.Length - TextLines.Ending(text).Length).Trim();
            var pairs = new Dictionary<int, int>();
            int length = Math.Min(content.Length, 256);
            // 两端增加边界，使单字符行及行首、行尾也能参与匹配。
            int previous = 0;
            for (int j = 0; j <= length; j++)
            {
                int current = j < length ? char.ToUpperInvariant(content[j]) : 0;
                int key = (previous << 16) | current;
                pairs[key] = pairs.GetValueOrDefault(key) + 1;
                previous = current;
            }
            profiles[i] = new Profile(pairs, length + 1);
        }
        return profiles;
    }

    private static double Similarity(Profile left, Profile right)
    {
        if (left.Count > right.Count) (left, right) = (right, left);
        int common = 0;
        foreach (var (pair, count) in left.Pairs)
            common += Math.Min(count, right.Pairs.GetValueOrDefault(pair));
        return 2.0 * common / (left.Count + right.Count);
    }
}
