using System.Buffers;
using LocalCompare.Core;

namespace LocalCompare.Engine.Text;

public static class PatienceDiff
{
    public static EditScript Compare(IReadOnlyList<string> left, IReadOnlyList<string> right,
        CancellationToken cancellationToken = default) =>
        MyersDiff.Compute(left, right, DiffAlgorithm.Patience, cancellationToken);

    internal sealed class AnchorScratch : IDisposable
    {
        internal int[] Stamp { get; }
        internal int[] LeftPos { get; }
        internal int[] RightPos { get; }
        internal int CurrentStamp;

        internal AnchorScratch(int uniqueCount)
        {
            Stamp = ArrayPool<int>.Shared.Rent(uniqueCount);
            LeftPos = ArrayPool<int>.Shared.Rent(uniqueCount);
            RightPos = ArrayPool<int>.Shared.Rent(uniqueCount);
            Array.Clear(Stamp, 0, uniqueCount);
            CurrentStamp = 0;
        }

        public void Dispose()
        {
            ArrayPool<int>.Shared.Return(Stamp);
            ArrayPool<int>.Shared.Return(LeftPos);
            ArrayPool<int>.Shared.Return(RightPos);
        }
    }

    internal static List<(int Left, int Right)> FindAnchors(
        int[] left, int a, int b, int[] right, int c, int d,
        AnchorScratch scratch, CancellationToken token)
    {
        int stamp = ++scratch.CurrentStamp;
        var seen = scratch.Stamp;
        var leftPos = scratch.LeftPos;
        var rightPos = scratch.RightPos;

        for (int i = a; i < b; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int id = left[i];
            if (seen[id] != stamp)
            {
                seen[id] = stamp;
                leftPos[id] = i;
                rightPos[id] = -1;
            }
            else
            {
                leftPos[id] = -1;
            }
        }
        for (int j = c; j < d; j++)
        {
            if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
            int id = right[j];
            if (seen[id] == stamp && leftPos[id] >= 0)
                rightPos[id] = rightPos[id] < 0 ? j : -2;
        }

        // 按左侧顺序处理唯一行，保留右侧各长度递增子序列中最小的末尾行号。
        var candidates = new List<(int Left, int Right, int Previous)>();
        var tails = new List<int>();
        for (int i = a; i < b; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int id = left[i];
            if (seen[id] != stamp || leftPos[id] < 0) continue;
            int rPos = rightPos[id];
            if (rPos < 0) continue;
            int lo = 0, hi = tails.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (candidates[tails[mid]].Right < rPos) lo = mid + 1;
                else hi = mid;
            }
            candidates.Add((i, rPos, lo > 0 ? tails[lo - 1] : -1));
            if (lo == tails.Count) tails.Add(candidates.Count - 1);
            else tails[lo] = candidates.Count - 1;
        }
        var anchors = new List<(int Left, int Right)>(tails.Count);
        for (int i = tails.Count == 0 ? -1 : tails[^1]; i >= 0; i = candidates[i].Previous)
            anchors.Add((candidates[i].Left, candidates[i].Right));
        anchors.Reverse();
        return anchors;
    }
}
