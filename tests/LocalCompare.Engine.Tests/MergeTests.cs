using LocalCompare.Core;
using LocalCompare.Engine.Merge;

namespace LocalCompare.Engine.Tests;

public sealed class MergeTests
{
    private readonly Diff3MergeEngine engine = new();

    [Theory]
    [InlineData("", "", "", "")]
    [InlineData("甲", "乙", "甲", "乙")]
    [InlineData("甲", "甲", "乙", "乙")]
    [InlineData("甲", "乙", "乙", "乙")]
    [InlineData("", "首行\n", "首行\n", "首行\n")]
    [InlineData("删除", "", "", "")]
    [InlineData("首\n中\n末", "左\n中\n末", "首\n中\n右", "左\n中\n右")]
    [InlineData("甲\n乙", "左\n乙", "甲\n右", "左\n右")]
    [InlineData("甲\n乙", "甲\n新增\n乙", "甲\n修改", "甲\n新增\n修改")]
    [InlineData("甲\n乙", "甲\n新增\n乙", "修改\n乙", "修改\n新增\n乙")]
    [InlineData("甲\r\n乙\n", "甲\r\n乙\n末", "甲\r\n", "甲\r\n末")]
    [InlineData("甲\r\n乙\n", "甲\n乙\n", "甲\r\n 乙\n", "甲\n 乙\n")]
    public void CompatibleChangesAreAppliedExactly(string basis, string left, string right, string expected)
    {
        var result = engine.Merge(basis, left, right);
        Assert.Equal(0, result.UnresolvedConflictCount);
        Assert.Equal(expected, result.GetMergedText());
    }

    [Theory]
    [InlineData("甲", "乙", "丙", "甲", "乙", "丙")]
    [InlineData("甲\n乙", "乙", "丙\n乙", "甲\n", "", "丙\n")]
    [InlineData("甲\n乙", "甲\n左\n乙", "甲\n右\n乙", "", "左\n", "右\n")]
    [InlineData("", "甲", "乙", "", "甲", "乙")]
    [InlineData("a\nb\nc\nd\n", "a\n替换\nd\n", "a\nb\n插入\nc\nd\n", "b\nc\n", "替换\n", "b\n插入\nc\n")]
    [InlineData("a\nb\nc\nd\ne", "甲\nc\n乙", "a\n丙\ne", "a\nb\nc\nd\ne", "甲\nc\n乙", "a\n丙\ne")]
    public void ConflictsRetainAllOriginalLines(string basis, string left, string right,
        string originalChunk, string leftChunk, string rightChunk)
    {
        var result = engine.Merge(basis, left, right);
        Assert.Equal(1, result.UnresolvedConflictCount);
        var conflict = Assert.Single(result.Sections, section => section.Kind == MergeSectionKind.Conflict);
        Assert.Equal(originalChunk, string.Concat(conflict.BaseLines));
        Assert.Equal(leftChunk, string.Concat(conflict.LeftLines));
        Assert.Equal(rightChunk, string.Concat(conflict.RightLines));
        Assert.Throws<InvalidOperationException>(() => result.GetMergedText());
    }

    [Theory]
    [InlineData(MergeResolution.TakeLeft, "左")]
    [InlineData(MergeResolution.TakeRight, "右")]
    [InlineData(MergeResolution.TakeBase, "原")]
    [InlineData(MergeResolution.TakeLeftThenRight, "左\n右")]
    [InlineData(MergeResolution.TakeRightThenLeft, "右\n左")]
    [InlineData(MergeResolution.Custom, "自定义\r\n内容")]
    public void ResolveOneConflictAndUndo(MergeResolution resolution, string expected)
    {
        var result = engine.Merge("首\n原", "首\n左", "首\n右");
        result.Resolve(1, resolution, "自定义\r\n内容");
        Assert.Equal(0, result.UnresolvedConflictCount);
        Assert.Equal("首\n" + expected, result.GetMergedText());
        result.Resolve(1, MergeResolution.Unresolved);
        Assert.Equal(1, result.UnresolvedConflictCount);
        Assert.Null(result.Sections[1].CustomText);
    }

    [Fact]
    public void ResolveAllOnlyAffectsRemainingConflicts()
    {
        var result = engine.Merge("甲\n中\n乙\n尾\n旧", "左1\n中\n左2\n尾\n新", "右1\n中\n右2\n尾\n旧");
        Assert.Equal(2, result.UnresolvedConflictCount);
        result.Resolve(0, MergeResolution.Custom, "手工");
        Assert.Equal(1, result.UnresolvedConflictCount);
        result.ResolveAll(MergeResolution.TakeRight);
        Assert.Equal("手工\n中\n右2\n尾\n新", result.GetMergedText());
    }

    [Fact]
    public void EmptyCustomTextDeletesSectionAndNullIsRejected()
    {
        var result = engine.Merge("原", "左", "右");
        Assert.Throws<ArgumentNullException>(() => result.Resolve(0, MergeResolution.Custom));
        Assert.Equal(1, result.UnresolvedConflictCount);
        result.ResolveAll(MergeResolution.Custom, "");
        Assert.Equal("", result.GetMergedText());
    }

    [Fact]
    public void NoInputSeparatorUsesPlatformNewlineOnlyBetweenCombinedSides()
    {
        var result = engine.Merge("原", "左", "右");
        result.ResolveAll(MergeResolution.TakeRightThenLeft);
        Assert.Equal($"右{Environment.NewLine}左", result.GetMergedText());
    }

    [Fact]
    public void RandomizedSectionsRecoverEveryInputInOrder()
    {
        var random = new Random(1407);
        for (int trial = 0; trial < 300; trial++)
        {
            var basis = Generate();
            var left = Generate();
            var right = Generate();
            var result = engine.Merge(basis, left, right);
            Assert.Equal(basis, string.Concat(result.Sections.SelectMany(s => s.BaseLines)));
            Assert.Equal(left, string.Concat(result.Sections.SelectMany(s => s.LeftLines)));
            Assert.Equal(right, string.Concat(result.Sections.SelectMany(s => s.RightLines)));
            Assert.Equal(left, engine.Merge(basis, left, basis).GetMergedText());
            Assert.Equal(right, engine.Merge(basis, right, right).GetMergedText());
        }

        string Generate() => string.Concat(Enumerable.Range(0, random.Next(16)).Select(_ => $"{random.Next(4)}\n"));
    }

    [Fact]
    public async Task AsyncMergeCanReadThreeFilesAndCancelBeforeWork()
    {
        using var temp = new TestDirectory();
        string a = temp.PathOf("祖先.txt"), b = temp.PathOf("左.txt"), c = temp.PathOf("右.txt");
        await File.WriteAllTextAsync(a, "原\r\n");
        await File.WriteAllTextAsync(b, "左\r\n");
        await File.WriteAllTextAsync(c, "右\r\n");
        var result = await engine.MergeFilesAsync(a, b, c);
        result.ResolveAll(MergeResolution.TakeLeftThenRight);
        Assert.Equal("左\r\n右\r\n", result.GetMergedText());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.MergeAsync("原", "甲", "乙", new CancellationToken(true)));
    }
}
