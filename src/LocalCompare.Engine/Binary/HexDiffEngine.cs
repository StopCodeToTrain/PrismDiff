using System.Security.Cryptography;
using LocalCompare.Core;

namespace LocalCompare.Engine.Binary;

/// <summary>偏移量始终为绝对字节位置。索引只保留连续差异区间，视图可独立按页加载。</summary>
public sealed class HexDiffEngine
{
    private const int Window = 128 * 1024;

    public async Task<HexDiffResult> CompareAsync(string leftPath, string rightPath,
        HexCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var left = Open(leftPath);
        using var right = Open(rightPath);
        using var leftHashes = new Hashes();
        using var rightHashes = new Hashes();
        var blocks = new List<HexDiffBlock>();
        byte[] a = new byte[Window], b = new byte[Window];
        long length = Math.Max(left.Length, right.Length);
        for (long offset = 0; offset < length; offset += Window)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int n = await ReadAsync(left, a, cancellationToken).ConfigureAwait(false);
            int m = await ReadAsync(right, b, cancellationToken).ConfigureAwait(false);
            leftHashes.Append(a, n);
            rightHashes.Append(b, m);
            Index(a.AsSpan(0, n), b.AsSpan(0, m), offset, blocks);
        }
        return new(left.Name, right.Name, left.Length, right.Length,
            leftHashes.Get(), rightHashes.Get(), blocks, options ?? new());
    }

    private static void Index(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, long offset, List<HexDiffBlock> blocks)
    {
        if (a.SequenceEqual(b)) return;
        int common = Math.Min(a.Length, b.Length), max = Math.Max(a.Length, b.Length);
        int i = 0;
        while (i < max)
        {
            while (i < common && a[i] == b[i]) i++;
            if (i == max) break;
            int start = i;
            while (i < common && a[i] != b[i]) i++;
            if (i == common) i = max;
            // 一个连续差异可能跨越多个窗口，尾部缺失也属于同一个区间。
            if (blocks.Count > 0 && blocks[^1].Offset + blocks[^1].Length == offset + start)
                blocks[^1] = new(blocks[^1].Offset, blocks[^1].Length + i - start);
            else
                blocks.Add(new(offset + start, i - start));
        }
    }

    public async Task<FileHashes> ComputeHashesAsync(string path, CancellationToken cancellationToken = default)
    {
        using var file = Open(path);
        using var hashes = new Hashes();
        var buffer = new byte[Window];
        int n;
        while ((n = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
            hashes.Append(buffer, n);
        return hashes.Get();
    }

    public Task<IReadOnlyList<HexRow>> ReadPageAsync(HexDiffResult result, long startRow, int rowCount,
        CancellationToken cancellationToken = default) =>
        ReadPageAsync(result.LeftPath, result.RightPath, startRow, rowCount, result.Options, cancellationToken);

    public async Task<IReadOnlyList<HexRow>> ReadPageAsync(string leftPath, string rightPath, long startRow,
        int rowCount, HexCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(startRow);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);
        int width = options?.BytesPerRow ?? 16;
        long offset = checked(startRow * width);
        using var left = Open(leftPath);
        using var right = Open(rightPath);
        long available = Math.Max(left.Length, right.Length) - offset;
        if (available <= 0 || rowCount == 0) return [];
        int size = checked((int)Math.Min(available, (long)rowCount * width));
        if (size > 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(rowCount), "每页不能超过 1 MiB。");
        var a = new byte[size];
        var b = new byte[size];
        left.Position = right.Position = offset;
        int n = await ReadAsync(left, a, cancellationToken).ConfigureAwait(false);
        int m = await ReadAsync(right, b, cancellationToken).ConfigureAwait(false);
        var rows = new List<HexRow>();
        for (int i = 0; i < size; i += width)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int aCount = Math.Clamp(n - i, 0, width), bCount = Math.Clamp(m - i, 0, width);
            var changes = new List<long>();
            for (int j = 0; j < Math.Max(aCount, bCount); j++)
                if (j >= aCount || j >= bCount || a[i + j] != b[i + j]) changes.Add(offset + i + j);
            var l = Format(a.AsSpan(i, aCount));
            var r = Format(b.AsSpan(i, bCount));
            rows.Add(new(offset + i, l.Hex, r.Hex, l.Ascii, r.Ascii, changes));
        }
        return rows;
    }

    private static (string Hex, string Ascii) Format(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return ("", "");
        const string digits = "0123456789ABCDEF";
        char[] hex = new char[bytes.Length * 3 - 1], ascii = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            byte value = bytes[i];
            if (i > 0) hex[i * 3 - 1] = ' ';
            hex[i * 3] = digits[value >> 4];
            hex[i * 3 + 1] = digits[value & 15];
            ascii[i] = value is >= 32 and <= 126 ? (char)value : '.';
        }
        return (new string(hex), new string(ascii));
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        4096, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task<int> ReadAsync(FileStream file, byte[] buffer, CancellationToken token)
    {
        int count = (int)Math.Clamp(file.Length - file.Position, 0L, buffer.Length);
        await file.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        return count;
    }

    private sealed class Hashes : IDisposable
    {
        private readonly IncrementalHash _md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        private readonly IncrementalHash _sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public void Append(byte[] bytes, int count)
        {
            _md5.AppendData(bytes, 0, count);
            _sha256.AppendData(bytes, 0, count);
        }

        public FileHashes Get() => new(Convert.ToHexString(_md5.GetHashAndReset()).ToLowerInvariant(),
            Convert.ToHexString(_sha256.GetHashAndReset()).ToLowerInvariant());

        public void Dispose()
        {
            _md5.Dispose();
            _sha256.Dispose();
        }
    }
}
