using System.Buffers;
using System.Buffers.Binary;
using LocalCompare.Core;
using LocalCompare.Engine.Text;

namespace LocalCompare.Engine.Folder;

internal static class FolderContentComparer
{
    private const int BufferSize = 64 * 1024;
    private static readonly uint[][] CrcTables = CreateSlicingTables();

    internal static async ValueTask<FolderDiffStatus> CompareAsync(FolderEntry left, FolderEntry right,
        FolderCompareOptions options, CancellationToken token)
    {
        double delta = (left.LastWriteTimeUtc - right.LastWriteTimeUtc).TotalSeconds;
        bool sameTime = Math.Abs(delta) <= options.TimestampToleranceSeconds;
        bool sameSize = left.Size == right.Size;
        bool equal = options.Mode switch
        {
            FolderCompareMode.TimestampAndSize => sameSize && sameTime,
            FolderCompareMode.SizeOnly => sameSize,
            FolderCompareMode.BinaryContent or FolderCompareMode.Crc32 when !sameSize => false,
            _ => await CompareContentAsync(left, right, options, token).ConfigureAwait(false)
        };
        if (equal) return FolderDiffStatus.Identical;
        if (sameTime) return FolderDiffStatus.Different;
        return delta > 0 ? FolderDiffStatus.NewerLeft : FolderDiffStatus.NewerRight;
    }

    private static async Task<bool> CompareContentAsync(FolderEntry left, FolderEntry right,
        FolderCompareOptions options, CancellationToken token)
    {
        FolderPaths.CheckDirectories(Path.GetDirectoryName(left.FullPath));
        FolderPaths.CheckDirectories(Path.GetDirectoryName(right.FullPath));
        FolderPaths.CheckVersion(left.FullPath, left);
        FolderPaths.CheckVersion(right.FullPath, right);
        bool equal = options.Mode == FolderCompareMode.TextRules
            ? !(await new TextDiffEngine().CompareFilesAsync(left.FullPath, right.FullPath,
                options.TextOptions, token).ConfigureAwait(false)).HasDifferences
            : CompareBytes(left.FullPath, right.FullPath, options.Mode, token);
        FolderPaths.CheckVersion(left.FullPath, left);
        FolderPaths.CheckVersion(right.FullPath, right);
        return equal;
    }

    private static bool CompareBytes(
        string left, string right, FolderCompareMode mode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // 使用 bufferSize=0 避免每个 FileStream 额外分配 64KB 堆缓冲，直接复用 ArrayPool 缓冲。
        using var first = new FileStream(left, FileMode.Open, FileAccess.Read, FileShare.Read, 0, FileOptions.SequentialScan);
        using var second = new FileStream(right, FileMode.Open, FileAccess.Read, FileShare.Read, 0, FileOptions.SequentialScan);
        byte[] a = ArrayPool<byte>.Shared.Rent(BufferSize);
        byte[] b = ArrayPool<byte>.Shared.Rent(BufferSize);
        uint leftCrc = uint.MaxValue, rightCrc = uint.MaxValue;
        try
        {
            var spanA = a.AsSpan(0, BufferSize);
            var spanB = b.AsSpan(0, BufferSize);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int n = ReadChunk(first, spanA);
                int m = ReadChunk(second, spanB);
                if (n != m) return false;
                if (n == 0) return ~leftCrc == ~rightCrc;
                if (mode == FolderCompareMode.Crc32)
                {
                    leftCrc = UpdateCrc(leftCrc, spanA[..n]);
                    rightCrc = UpdateCrc(rightCrc, spanB[..n]);
                }
                else if (!spanA[..n].SequenceEqual(spanB[..n])) return false;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<byte>.Shared.Return(b);
        }
    }

    private static int ReadChunk(FileStream stream, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer[total..]);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    // Slicing-by-8 IEEE 802.3 CRC32 查表，吞吐较逐字节查表提升约 4 倍且结果完全一致。
    private static uint[][] CreateSlicingTables()
    {
        var tables = new uint[8][];
        for (int t = 0; t < 8; t++) tables[t] = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
            tables[0][i] = value;
        }
        for (int t = 1; t < 8; t++)
        {
            for (int i = 0; i < 256; i++)
            {
                uint prev = tables[t - 1][i];
                tables[t][i] = (prev >> 8) ^ tables[0][prev & 0xff];
            }
        }
        return tables;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        var t0 = CrcTables[0];
        var t1 = CrcTables[1];
        var t2 = CrcTables[2];
        var t3 = CrcTables[3];
        var t4 = CrcTables[4];
        var t5 = CrcTables[5];
        var t6 = CrcTables[6];
        var t7 = CrcTables[7];

        int i = 0;
        int end8 = bytes.Length - 7;
        for (; i < end8; i += 8)
        {
            uint lo = crc ^ BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(i, 4));
            uint hi = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(i + 4, 4));
            crc = t7[lo & 0xff]
                ^ t6[(lo >> 8) & 0xff]
                ^ t5[(lo >> 16) & 0xff]
                ^ t4[lo >> 24]
                ^ t3[hi & 0xff]
                ^ t2[(hi >> 8) & 0xff]
                ^ t1[(hi >> 16) & 0xff]
                ^ t0[hi >> 24];
        }
        for (; i < bytes.Length; i++)
            crc = t0[(crc ^ bytes[i]) & 0xff] ^ (crc >> 8);
        return crc;
    }
}
