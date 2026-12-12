using LocalCompare.Core;
using LocalCompare.Engine.Binary;
using LocalCompare.Engine.Reporting;
using System.Text.Json;

namespace LocalCompare.Engine.Tests;

public class HexTests
{
    private readonly HexDiffEngine _engine = new();

    [Fact]
    public async Task MatchesKnownHashesAndNoDifferences()
    {
        using var temp = new TestDirectory();
        var path = temp.PathOf("相同");
        await File.WriteAllTextAsync(path, "abc");
        var result = await _engine.CompareAsync(path, path);
        Assert.False(result.HasDifferences);
        Assert.Empty(result.Blocks);
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", result.LeftHashes.Md5);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", result.RightHashes.Sha256);
        Assert.Equal(result.LeftHashes, await _engine.ComputeHashesAsync(path));
    }

    [Fact]
    public async Task UnequalLengthsAndNonContiguousOffsets()
    {
        using var temp = new TestDirectory();
        var a = temp.PathOf("左");
        var b = temp.PathOf("右");
        await File.WriteAllBytesAsync(a, [0, 1, 2, 3, 4, 5]);
        await File.WriteAllBytesAsync(b, [0, 2, 3, 3, 8]);
        var result = await _engine.CompareAsync(a, b, new() { BytesPerRow = 4 });
        Assert.Equal(2, result.RowCount);
        Assert.Equal(new[] { new HexDiffBlock(1, 2), new HexDiffBlock(4, 2) }, result.Blocks);
        Assert.Equal(new long[] { 1, 2, 4, 5 }, result.EnumerateDifferenceOffsets());
        var row = Assert.Single(await _engine.ReadPageAsync(result, 1, 20));
        Assert.Equal("04 05", row.LeftHex);
        Assert.Equal("08", row.RightHex);
        Assert.Equal(new long[] { 4, 5 }, row.DifferenceOffsets);
        using var json = JsonDocument.Parse(ReportGenerator.GenerateJson(result));
        Assert.Equal(4, json.RootElement.GetProperty("changes")[1].GetProperty("offset").GetInt64());
        Assert.Equal(4, json.RootElement.GetProperty("summary").GetProperty("differentByteCount").GetInt64());
    }

    [Fact]
    public async Task DirectPageWithoutIndexUsesPrintableAsciiAndMarksMissingBytes()
    {
        using var temp = new TestDirectory();
        var a = temp.PathOf("空");
        var b = temp.PathOf("字节");
        await File.WriteAllBytesAsync(a, []);
        await File.WriteAllBytesAsync(b, [65, 32, 0, 127, 254, 126]);
        var row = Assert.Single(await _engine.ReadPageAsync(a, b, 0, 1));
        Assert.Equal("A ...~", row.RightAscii);
        Assert.Equal("41 20 00 7F FE 7E", row.RightHex);
        Assert.Equal("", row.LeftAscii);
        Assert.Equal(6, row.DifferenceOffsets.Count);
        Assert.Empty(await _engine.ReadPageAsync(a, b, 1, 5));
        Assert.Equal(new HexDiffBlock(0, 6), Assert.Single((await _engine.CompareAsync(a, b)).Blocks));
    }

    [Fact]
    public async Task LargeFilesJoinChangesCrossingWindowBoundary()
    {
        using var temp = new TestDirectory();
        var a = temp.PathOf("旧.dat");
        var b = temp.PathOf("新.dat");
        const int boundary = 16 * 1024 * 1024;
        using (var file = File.Create(a)) file.SetLength(boundary + 4);
        using (var file = File.Create(b))
        {
            file.SetLength(boundary + 4);
            file.Position = boundary - 1;
            file.Write([1, 2, 3]);
        }
        var result = await _engine.CompareAsync(a, b);
        Assert.Equal(new HexDiffBlock(boundary - 1, 3), Assert.Single(result.Blocks));
        Assert.Equal(new long[] { boundary, boundary + 1 },
            Assert.Single(await _engine.ReadPageAsync(result, boundary / 16, 1)).DifferenceOffsets);
    }

    [Fact]
    public async Task GuardsInvalidWidthsAndCancellation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HexCompareOptions { BytesPerRow = 0 });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _engine.CompareAsync("a", "b", cancellationToken: new(true)));
    }
}
