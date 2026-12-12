using System.Text;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Text;

namespace LocalCompare.Engine.Tests;

public class IoTests
{
    [Theory]
    [InlineData(65001, false)]
    [InlineData(65001, true)]
    [InlineData(1200, true)]
    [InlineData(1201, true)]
    [InlineData(12000, true)]
    [InlineData(12001, true)]
    public async Task UnicodeSignaturesRoundTripWithoutAppendingANewline(int codePage, bool bom)
    {
        using var temp = new TestDirectory();
        string path = temp.PathOf("编码 测试.txt");
        var encoding = Encoding.GetEncoding(codePage);
        byte[] prefix = bom ? encoding.GetPreamble() : [];
        byte[] original = [.. prefix, .. encoding.GetBytes("中文🌍\r\n第二行")];
        await File.WriteAllBytesAsync(path, original);
        var file = await EncodingDetector.ReadAsync(path);
        Assert.False(file.IsBinary);
        Assert.Equal(codePage, file.Format.Encoding.CodePage);
        Assert.Equal(bom, file.Format.HasBom);
        Assert.Equal(LineEndingKind.CRLF, file.Format.LineEndings);
        Assert.Equal("中文🌍\r\n第二行", file.Text);
        await SafeFileWriter.WriteAsync(path, "中文🌍\n第二行");
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task BomOnlyDifferenceIsAvailableIndependentlyOfContent()
    {
        using var temp = new TestDirectory();
        string left = temp.PathOf("无签名"), right = temp.PathOf("有签名");
        await File.WriteAllTextAsync(left, "甲\n");
        await File.WriteAllTextAsync(right, "甲\n", Encoding.UTF8);
        var result = await new TextDiffEngine().CompareFilesAsync(left, right);
        Assert.True(result.HasEncodingDifference);
        Assert.False(result.LeftEncoding!.HasBom);
        Assert.True(result.RightEncoding!.HasBom);
        Assert.Empty(result.Blocks);
    }

    [Fact]
    public async Task GbkBytesAreDecodedAndWrittenWithoutUtf8Conversion()
    {
        using var temp = new TestDirectory();
        string path = temp.PathOf("本地.txt");
        // GBK 编码的“中文”和一个 CR 换行。
        byte[] original = [0xd6, 0xd0, 0xce, 0xc4, 13];
        await File.WriteAllBytesAsync(path, original);
        var file = await EncodingDetector.ReadAsync(path);
        Assert.Equal("中文\r", file.Text);
        Assert.Equal(54936, file.Format.Encoding.CodePage);
        await SafeFileWriter.WriteAsync(path, "中文\n");
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public void Gb18030FourByteSequenceIsNotTreatedAsBinary()
    {
        var file = EncodingDetector.Detect([0x90, 0x30, 0x81, 0x30]);
        Assert.False(file.IsBinary);
        Assert.Equal("\U00010000", file.Text);
    }

    [Theory]
    [InlineData("", LineEndingKind.None)]
    [InlineData("1\n2", LineEndingKind.LF)]
    [InlineData("1\r2", LineEndingKind.CR)]
    [InlineData("\r\n\r\n", LineEndingKind.CRLF)]
    [InlineData("1\r2\n3\r\n", LineEndingKind.Mixed)]
    public void DetectsLineSeparators(string text, LineEndingKind kind) =>
        Assert.Equal(kind, EncodingDetector.DetectLineEndings(text));

    [Fact]
    public void RejectsNulHighControlRatioAndBrokenUnicode()
    {
        Assert.True(EncodingDetector.IsBinary("a\0b"u8));
        Assert.True(EncodingDetector.IsBinary([1, 2, 3, 4, 5]));
        Assert.True(EncodingDetector.IsBinary([0xef, 0xbb, 0xbf, 0xc0, 0xaf]));
        Assert.False(EncodingDetector.IsBinary("a\tb\r\n"u8));
        Assert.False(EncodingDetector.IsBinary([]));
    }

    [Fact]
    public async Task MixedLineEndingsAndExplicitConversions()
    {
        using var temp = new TestDirectory();
        string path = temp.PathOf("混合.txt");
        await File.WriteAllTextAsync(path, "a\r\nb\nc\rd");
        await SafeFileWriter.WriteAsync(path, "甲\n乙\n丙\n丁");
        Assert.Equal("甲\r\n乙\n丙\r丁", await File.ReadAllTextAsync(path));
        await SafeFileWriter.WriteAsync(path, "1\n2\r3\r\n4");
        Assert.Equal("1\r\n2\n3\r4", await File.ReadAllTextAsync(path));
        await SafeFileWriter.WriteAsync(path, "a\r\nb\rc\n", new(new UTF8Encoding(false), true, LineEndingKind.LF));
        Assert.Equal(new byte[] { 239, 187, 191, 97, 10, 98, 10, 99, 10 }, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task EncodingFailureCancellationAndStaleFileDoNotTruncate()
    {
        using var temp = new TestDirectory();
        string path = temp.PathOf("保留.txt");
        await File.WriteAllTextAsync(path, "保留");
        await Assert.ThrowsAsync<EncoderFallbackException>(() =>
            SafeFileWriter.WriteAsync(path, "无法编码", new(Encoding.ASCII, false, LineEndingKind.None)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SafeFileWriter.WriteAsync(path, "取消", cancellationToken: new(true)));
        await Assert.ThrowsAsync<IOException>(() =>
            SafeFileWriter.WriteIfUnchangedAsync(path, "过期", null, new FileVersion(1, default)));
        Assert.Equal("保留", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Theory]
    [InlineData("a.CSV", FileType.Table)]
    [InlineData("b.tsv", FileType.Table)]
    [InlineData("c.Png", FileType.Image)]
    [InlineData("d.tiff", FileType.Image)]
    [InlineData("e.webp", FileType.Image)]
    [InlineData("f.cs", FileType.Text)]
    public void ClassifiesExtensions(string path, FileType type) =>
        Assert.Equal(type, FileTypeClassifier.Classify(path));

    [Fact]
    public void FileContentsOverrideMisleadingTextExtensions()
    {
        using var temp = new TestDirectory();
        string path = temp.PathOf("伪装.csv");
        File.WriteAllBytes(path, [1, 0, 2]);
        Assert.Equal(FileType.Hex, FileTypeClassifier.Classify(path));
        File.WriteAllBytes(path, [137, 80, 78, 71, 13, 10, 26, 10]);
        Assert.Equal(FileType.Image, FileTypeClassifier.Classify(path));
    }
}
