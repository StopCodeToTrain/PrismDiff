namespace LocalCompare.Core;

public sealed record HexCompareOptions
{
    private int _bytesPerRow = 16;
    public int BytesPerRow
    {
        get => _bytesPerRow;
        init => _bytesPerRow = value is >= 1 and <= 4096 ? value :
            throw new ArgumentOutOfRangeException(nameof(BytesPerRow), "每行字节数应在 1 至 4096 之间。");
    }
}

public readonly record struct HexDiffBlock(long Offset, long Length);
public sealed record FileHashes(string Md5, string Sha256);
public sealed record HexRow(long Offset, string LeftHex, string RightHex, string LeftAscii,
    string RightAscii, IReadOnlyList<long> DifferenceOffsets);

public sealed record HexDiffResult(string LeftPath, string RightPath, long LeftLength, long RightLength,
    FileHashes LeftHashes, FileHashes RightHashes, IReadOnlyList<HexDiffBlock> Blocks, HexCompareOptions Options)
{
    public bool HasDifferences => Blocks.Count != 0;
    public long DifferentByteCount => Blocks.Sum(b => b.Length);
    public long RowCount
    {
        get
        {
            long length = Math.Max(LeftLength, RightLength);
            return length == 0 ? 0 : (length - 1) / Options.BytesPerRow + 1;
        }
    }

    public IEnumerable<long> EnumerateDifferenceOffsets()
    {
        foreach (var block in Blocks)
            for (long i = 0; i < block.Length; i++)
                yield return block.Offset + i;
    }
}
