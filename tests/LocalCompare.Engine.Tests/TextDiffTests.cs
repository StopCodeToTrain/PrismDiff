using LocalCompare.Core;
using LocalCompare.Engine.Text;

namespace LocalCompare.Engine.Tests;

public sealed class TextDiffTests
{
    private readonly TextDiffEngine engine = new();

    [Theory]
    [InlineData("", 0)]
    [InlineData("一致", 1)]
    [InlineData("首行\r\n\r末行\n", 3)]
    [InlineData("重复\n重复\n重复", 3)]
    public void IdenticalInputsPreserveAllRawLines(string text, int count)
    {
        var result = engine.Compare(text, text);
        Assert.False(result.HasDifferences);
        Assert.Empty(result.Blocks);
        Assert.Equal(count, result.Rows.Count);
        Assert.Equal(text, string.Concat(result.Rows.Select(row => row.LeftRaw)));
    }

    [Theory]
    [InlineData("", "新增", DiffKind.Insert, 0, 0, 1)]
    [InlineData("删除", "", DiffKind.Delete, 0, 1, 0)]
    [InlineData("前\n后", "前\n中\n后", DiffKind.Insert, 1, 0, 1)]
    [InlineData("前\n中\n后", "前\n后", DiffKind.Delete, 1, 1, 0)]
    [InlineData("前\n甲\n后", "前\n乙\n后", DiffKind.Modify, 1, 1, 1)]
    [InlineData("末行", "末行\n", DiffKind.Modify, 0, 1, 1)]
    public void SingleBlockCanBeCopiedEitherWay(string left, string right, DiffKind kind, int start, int n, int m)
    {
        var result = engine.Compare(left, right);
        Assert.True(result.HasDifferences);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(kind, block.Kind);
        Assert.Equal(new LineRange(start, n), block.Left);
        Assert.Equal(new LineRange(start, m), block.Right);
        Assert.Equal(right, string.Concat(result.CopyBlock(block.Id, CopyDirection.RightToLeft)));
        Assert.Equal(left, string.Concat(result.CopyBlock(block.Id, CopyDirection.LeftToRight)));
    }

    [Fact]
    public void CopyOneLineNeverPersistsPlaceholdersOrUnselectedChanges()
    {
        var result = engine.Compare("甲\n乙\n丙", "甲\n新1\n新2\n乙\n末");
        Assert.Equal("甲\n新2\n乙\n丙", string.Concat(result.CopyLine(2, CopyDirection.RightToLeft)));
        Assert.Equal("甲\n新1\n乙\n末", string.Concat(result.CopyLine(2, CopyDirection.LeftToRight)));
        Assert.Equal("甲\n新1\n新2\n乙\n丙", string.Concat(result.CopyBlock(0, CopyDirection.RightToLeft)));
    }

    [Theory]
    [InlineData("大 元\t", "大元", nameof(TextCompareOptions.IgnoreWhitespace))]
    [InlineData("  大 元\t", "大 元", nameof(TextCompareOptions.IgnoreLeadingTrailingWhitespace))]
    [InlineData("AbC", "aBc", nameof(TextCompareOptions.IgnoreCase))]
    [InlineData("甲\r\n乙\r", "甲\n乙", nameof(TextCompareOptions.IgnoreLineEndings))]
    [InlineData("\n  \n", "", nameof(TextCompareOptions.IgnoreBlankLines))]
    [InlineData("甲\n \n乙", "甲\n乙", nameof(TextCompareOptions.IgnoreBlankLines))]
    [InlineData("甲", "甲\r\n\r\n", nameof(TextCompareOptions.IgnoreBlankLines))]
    [InlineData("甲\n乙\n \t", "甲\n乙", nameof(TextCompareOptions.IgnoreBlankLines))]
    public void IgnoredChangesAreStillAvailableForReviewAndCopy(string left, string right, string option)
    {
        var options = new TextCompareOptions
        {
            IgnoreWhitespace = option == nameof(TextCompareOptions.IgnoreWhitespace),
            IgnoreLeadingTrailingWhitespace = option == nameof(TextCompareOptions.IgnoreLeadingTrailingWhitespace),
            IgnoreCase = option == nameof(TextCompareOptions.IgnoreCase),
            IgnoreLineEndings = option == nameof(TextCompareOptions.IgnoreLineEndings),
            IgnoreBlankLines = option == nameof(TextCompareOptions.IgnoreBlankLines)
        };
        Assert.True(engine.Compare(left, right).HasDifferences);
        var result = engine.Compare(left, right, options);
        Assert.False(result.HasDifferences);
        Assert.Equal(1, result.UnimportantDifferenceCount);
        Assert.Equal(DiffKind.UnimportantDiff, Assert.Single(result.Blocks).Kind);
        Assert.Equal(right, string.Concat(result.CopyBlock(0, CopyDirection.RightToLeft)));
    }

    [Theory]
    [InlineData("末", "末\n")]
    [InlineData("末\n", "末\r\n\r\n")]
    public void IgnoringBlankLinesAloneDoesNotHideIndependentEndingChanges(string left, string right)
    {
        var result = engine.Compare(left, right, new TextCompareOptions { IgnoreBlankLines = true });
        Assert.True(result.HasDifferences);
    }

    [Fact]
    public void CopyingUnterminatedLineKeepsTheTargetSeparatorBeforeUnselectedLine()
    {
        var result = engine.Compare("名称甲", "名称乙\n末");
        Assert.Equal("名称甲\n末", string.Concat(result.CopyLine(0, CopyDirection.LeftToRight)));
    }

    [Fact]
    public void RepeatedRegionsKeepStablePrefixAndSuffixWithoutLosingInsertedRow()
    {
        var repeated = string.Concat(Enumerable.Repeat("{\n}\n", 1000));
        var result = engine.Compare(repeated + repeated, repeated + "新增\n" + repeated);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(new LineRange(2000, 0), block.Left);
        Assert.Equal(new LineRange(2000, 1), block.Right);
        Assert.False(result.IsApproximate);
    }

    [Fact]
    public void LargeReplacementUsesBoundedPairingAndStillCopiesWholeBlock()
    {
        var left = string.Concat(Enumerable.Repeat("甲\n", 210));
        var right = string.Concat(Enumerable.Repeat("乙\n", 210));
        var result = engine.Compare(left, right);
        Assert.True(result.IsApproximate);
        Assert.Equal(right, string.Concat(result.CopyBlock(0, CopyDirection.RightToLeft)));
    }

    [Fact]
    public void InteriorWhitespaceAndContentChangesStayImportant()
    {
        var result = engine.Compare("  ABC\na b\n", "abc\nab\n",
            new TextCompareOptions { IgnoreCase = true, IgnoreLeadingTrailingWhitespace = true });
        Assert.Equal(1, result.ImportantDifferenceCount);
        Assert.Equal(1, result.UnimportantDifferenceCount);
        Assert.Equal(DiffKind.UnimportantDiff, result.Rows[0].Kind);
        Assert.Equal(DiffKind.Modify, result.Rows[1].Kind);
    }

    [Fact]
    public void FilterKeepsFullRowCoordinatesAndDeduplicatesContext()
    {
        const string left = "0\n1\n2\n3\n4\n5\n6";
        const string right = "0\n1\na\n3\nb\n5\n6";
        var options = new TextCompareOptions { DisplayFilter = DisplayFilter.DifferencesOnly, ContextLines = 1 };
        var result = engine.Compare(left, right, options);
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, result.VisibleRows.Select(r => r.LeftLine));
        Assert.Equal(7, result.Rows.Count);
        var identical = engine.Compare(left, right, options with { DisplayFilter = DisplayFilter.IdenticalOnly });
        Assert.Equal(new int?[] { 0, 1, 3, 5, 6 }, identical.VisibleRows.Select(r => r.LeftLine));
    }

    [Fact]
    public void SimilarityFindsInsertedRowInsideReplacement()
    {
        var result = engine.Compare("int count = 10;\nint price = 100;",
            "int totalCount = 10;\nreturn;\nint unitPrice = 100;");
        Assert.Equal(new int?[] { 0, null, 1 }, result.Rows.Select(r => r.LeftLine));
        Assert.Equal(DiffKind.Insert, result.Rows[1].Kind);
        Assert.Equal(DiffKind.Modify, Assert.Single(result.Blocks).Kind);
    }

    [Theory]
    [InlineData("价格 = 105", "价格 = 125", 6, 1, 1)]
    [InlineData("甲👨‍👩‍👧乙", "甲🙂乙", 1, 8, 2)]
    [InlineData("xe\u0301y", "xéy", 1, 2, 1)]
    public void InlineSpansRespectTextElementBoundaries(string left, string right, int start, int a, int b)
    {
        var row = Assert.Single(engine.Compare(left, right).Rows);
        Assert.Equal(new InlineSpan(start, a), Assert.Single(row.LeftSpans));
        Assert.Equal(new InlineSpan(start, b), Assert.Single(row.RightSpans));
    }

    [Fact]
    public void InlineInsertAndRemoveUseOffsetsOfRespectiveSides()
    {
        var result = InlineDiff.Compare("ab / xyz", "a1b / xz");
        Assert.Equal(new InlineSpan(6, 1), Assert.Single(result.LeftSpans));
        Assert.Equal(new InlineSpan(1, 1), Assert.Single(result.RightSpans));
    }

    [Fact]
    public void LongLinesUseBoundedDetailAndRetainRawText()
    {
        string left = new('甲', 100_000);
        string right = left + "尾";
        var result = engine.Compare(left, right);
        Assert.True(result.IsApproximate);
        Assert.Equal(new InlineSpan(0, right.Length), Assert.Single(result.Rows[0].RightSpans));
        Assert.Equal(right, Assert.Single(result.CopyBlock(0, CopyDirection.RightToLeft)));
    }

    [Fact]
    public void PatienceUsesUniqueAnchorsAndFallsBackWithinRepeatedRegions()
    {
        string[] left = ["头", "x", "x", "锚点", "y", "y", "y", "尾"];
        string[] right = ["右头", "y", "y", "y", "锚点", "x", "x", "右尾"];
        var script = PatienceDiff.Compare(left, right);
        Assert.Equal(2, script.Edits.Count);
        Assert.Equal(3, script.Edits[0].Left.End);
        Assert.Equal(4, script.Edits[0].Right.End);
        string[] a = ["x", "x", "y", "y"];
        string[] b = ["y", "y", "x", "x"];
        Assert.Equal(MyersDiff.Compare(a, b).Edits, PatienceDiff.Compare(a, b).Edits);
    }

    [Fact]
    public void MyersDistanceMatchesIndependentDynamicProgramming()
    {
        var random = new Random(159);
        for (int trial = 0; trial < 500; trial++)
        {
            string[] a = Generate(), b = Generate();
            var script = MyersDiff.Compare(a, b);
            var costs = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++)
            for (int j = 0; j <= b.Length; j++)
                costs[i, j] = i == 0 || j == 0 ? i + j : a[i - 1] == b[j - 1]
                    ? costs[i - 1, j - 1] : 1 + Math.Min(costs[i - 1, j], costs[i, j - 1]);
            Assert.False(script.IsApproximate);
            Assert.Equal(costs[a.Length, b.Length], script.Edits.Sum(e => e.Left.Count + e.Right.Count));
        }

        string[] Generate() => Enumerable.Range(0, random.Next(24)).Select(_ => random.Next(4).ToString()).ToArray();
    }

    [Theory]
    [InlineData(DiffAlgorithm.Myers, false)]
    [InlineData(DiffAlgorithm.Patience, false)]
    [InlineData(DiffAlgorithm.Auto, true)]
    public void ApplyingDiffBlocksAlwaysReconstructsTarget(DiffAlgorithm algorithm, bool ignore)
    {
        var random = new Random(741);
        string[] values = ["", "甲", "乙", " 甲 ", "A", "a", "🙂"];
        string[] endings = ["\n", "\r", "\r\n"];
        var options = new TextCompareOptions
        {
            Algorithm = algorithm, IgnoreBlankLines = ignore, IgnoreCase = ignore,
            IgnoreWhitespace = ignore, IgnoreLineEndings = ignore
        };
        for (int trial = 0; trial < 200; trial++)
        {
            string left = Generate(), right = Generate();
            var result = engine.Compare(left, right, options);
            var actual = TextLines.Split(left).ToList();
            var target = TextLines.Split(right);
            foreach (var block in result.Blocks.Reverse())
            {
                actual.RemoveRange(block.Left.Start, block.Left.Count);
                actual.InsertRange(block.Left.Start, target[block.Right.Start..block.Right.End]);
            }
            Assert.Equal(right, string.Concat(actual));
            Assert.Equal(left, string.Concat(result.CopyAll(CopyDirection.LeftToRight)));
            Assert.Equal(right, string.Concat(result.CopyAll(CopyDirection.RightToLeft)));
        }
        string Generate() => string.Concat(Enumerable.Range(0, random.Next(20))
            .Select(_ => values[random.Next(values.Length)] + endings[random.Next(endings.Length)])) +
            values[random.Next(values.Length)];
    }

    [Fact]
    public async Task AsyncComparisonHonorsCancellationAndRejectsBinary()
    {
        var token = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.CompareAsync("a", "b", cancellationToken: token));
        using var temp = new TestDirectory();
        var a = temp.PathOf("中文甲.txt");
        var b = temp.PathOf("中文乙.txt");
        await File.WriteAllTextAsync(a, "甲\r\n");
        await File.WriteAllTextAsync(b, "甲\n");
        var result = await engine.CompareFilesAsync(a, b, new TextCompareOptions { IgnoreLineEndings = true });
        Assert.False(result.HasDifferences);
        Assert.Equal("\r\n", result.Rows[0].LeftEnding);
        await File.WriteAllBytesAsync(b, [0, 1, 0]);
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.CompareFilesAsync(a, b));
    }
}
