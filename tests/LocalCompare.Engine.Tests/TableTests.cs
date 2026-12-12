using System.Text;
using LocalCompare.Core;
using LocalCompare.Engine.Table;

namespace LocalCompare.Engine.Tests;

public sealed class TableTests
{
    private readonly DelimitedTableParser _parser = new();
    private readonly TableDiffEngine _engine = new();
    private static readonly TableCompareOptions ById = new() { KeyColumns = ["id"] };

    [Theory]
    [InlineData(',')]
    [InlineData('\t')]
    [InlineData(';')]
    public void DetectsDelimiterOutsideQuotedFields(char delimiter)
    {
        var sample = $"id{delimiter}name\n1{delimiter}\"a,b,b;b;b\tc\tc\n2\"";
        var table = _parser.Parse(sample);
        Assert.Equal(delimiter, table.Delimiter);
        Assert.Equal("a,b,b;b;b\tc\tc\n2", Assert.Single(table.Rows).Cells[1]);
    }

    [Fact]
    public void QuotesEscapesAndPhysicalLineNumbersRoundTrip()
    {
        const string text = "id,name,note,\r\n1,\"a\"\"b\",\"x\r\ny\nz\",\r2,,,\n3,\"a,b\",c,";
        var table = _parser.Parse(text);
        Assert.Equal(new[] { "1", "a\"b", "x\r\ny\nz", "" }, table.Rows[0].Cells);
        Assert.Equal(new[] { 2, 5, 6 }, table.Rows.Select(r => r.SourceRowNumber));
        Assert.Equal(text, _parser.Serialize(table));
    }

    [Fact]
    public void NoPhantomFinalRowAndEmptyFieldRoundTrips()
    {
        var options = new TableCompareOptions { HasHeader = false };
        Assert.Empty(_parser.Parse("", options).Rows);
        var table = _parser.Parse("\"\"\r\n\r\n\"\"", options);
        Assert.Equal(3, table.Rows.Count);
        var roundTrip = _parser.Parse(_parser.Serialize(table), options);
        Assert.Equal(3, roundTrip.Rows.Count);
        Assert.All(roundTrip.Rows, row => Assert.Empty(Assert.Single(row.Cells)));
    }

    [Theory]
    [InlineData("a,b\n1,\"x")]
    [InlineData("a,b\n1,\"x\"z")]
    [InlineData("a,b\n1,x\"y")]
    public void RejectsBrokenQuoting(string malformed) =>
        Assert.Throws<FormatException>(() => _parser.Parse(malformed));

    [Fact]
    public void CustomDelimiterCanBeConvertedToTsv()
    {
        var table = _parser.Parse("id|name\r1|a\tb", new() { Delimiter = '|' });
        Assert.Equal("id\tname\r1\t\"a\tb\"", _parser.Serialize(table, '\t'));
    }

    [Fact]
    public void ByPositionIncludesRaggedAndExtraRows()
    {
        var result = _engine.Compare("id,n\n1,x\n2,\n3", "id,n\n2,x\n2");
        Assert.Equal(new[] { TableDiffKind.Modified, TableDiffKind.Modified, TableDiffKind.LeftOnly },
            result.Rows.Select(r => r.Kind));
        Assert.Equal("", result.Rows[1].Cells[1].LeftValue);
        Assert.Null(result.Rows[1].Cells[1].RightValue);
        Assert.Equal(TableDiffKind.LeftOnly, result.Rows[1].Cells[1].Kind);
    }

    [Fact]
    public void AlignsColumnsAndRowsByNameAcrossFormats()
    {
        var result = _engine.Compare("id,value\n2,y\n1,x", "value\tid\nx\t1\ny\t2", ById);
        Assert.False(result.HasDifferences);
        Assert.Equal(new[] { "2", "1" }, result.Rows.Select(r => r.Key));
        Assert.Equal(1, result.Columns[0].RightIndex);
        Assert.Equal(3, result.Rows[0].Right!.SourceRowNumber);
    }

    [Fact]
    public void HeaderOnlyChangeIsDetected()
    {
        var result = _engine.Compare("id,name", "name,id,note", ById);
        Assert.True(result.HasDifferences);
        Assert.Empty(result.Rows);
        Assert.Equal("note", Assert.Single(result.Columns, c => c.HasDifferences).Name);
    }

    [Fact]
    public void HeaderlessKeysUseOneBasedColumnNumbers()
    {
        var result = _engine.Compare("x,1\ny,2", "y,2\nx,1",
            new() { HasHeader = false, KeyColumns = ["2"] });
        Assert.False(result.HasDifferences);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(1, result.Rows[0].Left!.SourceRowNumber);
    }

    [Fact]
    public void CompositeKeysCannotCollideOnDisplaySeparator()
    {
        var result = _engine.Compare("a,b,c\nx | y,z,1\nx,y | z,2", "b,a,c\ny | z,x,2\nz,x | y,1",
            new() { KeyColumns = ["a", "b"], SortByKey = true });
        Assert.False(result.HasDifferences);
        Assert.Equal("2", result.Rows[0].Cells[2].LeftValue);
    }

    [Fact]
    public void DuplicatesArePairedByOccurrenceWithoutReorderingOrDroppingRows()
    {
        var result = _engine.Compare("id,n\n1,a\n2,b\n1,c\n2,d", "id,n\n1,a\n1,e\n2,b\n1,f", ById);
        Assert.Equal(new[] { "1", "2", "1", "2", "1" }, result.Rows.Select(r => r.Key));
        Assert.All(result.Rows, row => Assert.True(row.DuplicateKey));
        Assert.Equal("e", result.Rows[2].Cells[1].RightValue);
        Assert.Null(result.Rows[3].Right);
        Assert.Null(result.Rows[4].Left);
        Assert.True(result.HasDifferences);
    }

    [Fact]
    public void MissingAndAmbiguousKeysAreReported()
    {
        Assert.Equal(TableDiffKind.MissingKey, Assert.Single(_engine.Compare("id,v\n,x", "id,v\n,x", ById).Rows).Kind);
        Assert.Throws<ArgumentException>(() => _engine.Compare("id,v", "other,v", ById));
        Assert.Throws<ArgumentException>(() => _engine.Compare("id,id", "id,id", ById));
    }

    [Fact]
    public void KeyNormalizationDoesNotApplyNumericTolerance()
    {
        var result = _engine.Compare("ID,v\n001,1\n F o O ,one", "id,v\n1,1\nfoo, ONE",
            ById with { IgnoreCase = true, IgnoreWhitespace = true, NumericTolerance = 1m });
        Assert.Equal(new[] { TableDiffKind.LeftOnly, TableDiffKind.Equal, TableDiffKind.RightOnly },
            result.Rows.Select(r => r.Kind));
    }

    [Fact]
    public void DecimalToleranceIsInclusiveOptionalAndOverflowSafe()
    {
        string left = $"id,v\n1,1.00\n2,1\n3,1\n4,{decimal.MaxValue}";
        string right = $"id,v\n1,1.0001\n2,1.001\n3,1.0011\n4,{decimal.MinValue}";
        var result = _engine.Compare(left, right, ById with { NumericTolerance = 0.001m });
        Assert.Equal(new[] { false, false, true, true }, result.Rows.Select(r => r.HasDifferences));
        Assert.True(result.Rows[0].Cells[1].WithinTolerance);
        Assert.True(_engine.Compare("id,v\n1,1", "id,v\n1,1.0", ById).HasDifferences);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _engine.Compare(left, right, ById with { NumericTolerance = -1m }));
    }

    [Fact]
    public void CopyCellPreservesOtherFieldsAndOriginalComparison()
    {
        var original = _engine.Compare("id,a,b\n1,\"x\ny\",2\n2,x,3", "b,id,a\n9,1,z\n3,2,x", ById);
        var edited = _engine.CopyCell(original, 0, 1, CopyDirection.LeftToRight);
        Assert.Equal("z", original.Right.Rows[0].Cells[2]);
        Assert.Equal(new[] { "9", "1", "x\ny" }, edited.Right.Rows[0].Cells);
        Assert.Equal(4, edited.Right.Rows[1].SourceRowNumber);
        Assert.True(edited.HasDifferences);
    }

    [Fact]
    public void CopyRowFromRightPreservesTargetOnlyColumnAndAddsNewColumn()
    {
        var result = _engine.Compare("id,a,keep\n1,x,z", "b,a,id\n2,y,1", ById);
        var edited = _engine.CopyRow(result, 0, CopyDirection.RightToLeft);
        Assert.Equal("id,a,keep,b\n1,y,z,2", _parser.Serialize(edited.Left));
    }

    [Fact]
    public void CopyDoesNotOverwriteUnnamedFieldsOrOriginalRecords()
    {
        var result = _engine.Compare("id,name\n1,a,x", "id,keep\n1,b", ById);
        Assert.Throws<InvalidOperationException>(() => _engine.CopyRow(result, 0, CopyDirection.LeftToRight));
        Assert.Throws<InvalidOperationException>(() => _engine.CopyRow(result, 0, CopyDirection.RightToLeft));
        Assert.Equal("id,name\n1,a,x", _parser.Serialize(result.Left));
        Assert.Equal("id,keep\n1,b", _parser.Serialize(result.Right));
    }

    [Fact]
    public void CopyByRecordNumberIntoEmptyTablePreservesAlignment()
    {
        var result = _engine.Compare("id,name\n1,a\n2,b\n3,c", "");
        var edited = _engine.CopyRow(result, 2, CopyDirection.LeftToRight);
        Assert.Equal(result.Left.Headers, edited.Right.Headers);
        Assert.False(edited.Rows[2].HasDifferences);
        Assert.Equal(3, edited.Right.Rows.Count);
    }

    [Fact]
    public void CopyCellIntoMissingRowIncludesCompositeKey()
    {
        var result = _engine.Compare("id,area,n\n1,CN,a", "area,n,id\n1,b,2",
            new() { KeyColumns = ["id", "area"] });
        var edited = _engine.CopyCell(result, 0, 2, CopyDirection.LeftToRight);
        Assert.Equal(new[] { "CN", "a", "1" }, edited.Right.Rows[1].Cells);
        Assert.False(edited.Rows[0].HasDifferences);
        Assert.Throws<InvalidOperationException>(() => _engine.CopyRow(result, 0, CopyDirection.RightToLeft));
    }

    [Fact]
    public async Task FileCopyAndWritePreserveTargetBomAndFieldLineBreaks()
    {
        using var temp = new TestDirectory();
        var left = temp.PathOf("left.csv");
        var right = temp.PathOf("right.tsv");
        await File.WriteAllTextAsync(left, "id,n\n1,\"甲\n乙\"");
        await File.WriteAllTextAsync(right, "n\tid\r\n原\t1\r\n", Encoding.Unicode);
        var result = await _engine.CompareFilesAsync(left, right, ById);
        var edited = _engine.CopyRow(result, 0, CopyDirection.LeftToRight);
        await _engine.WriteAsync(right, edited.Right);
        var expected = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("n\tid\r\n\"甲\n乙\"\t1\r\n"));
        Assert.Equal(expected, await File.ReadAllBytesAsync(right));
        Assert.False((await _engine.CompareFilesAsync(left, right, ById)).HasDifferences);
    }

    [Fact]
    public void ReversedTenThousandRowsMatchReferenceCounts()
    {
        var left = new StringBuilder("id,area,n,price,name\n");
        var right = new StringBuilder("id,area,n,price,name\n");
        for (int i = 1; i <= 10_000; i++) left.Append($"{i:D5},CN,5,10.00,\"x,y\"\n");
        for (int i = 10_001; i >= 1; i--)
        {
            if (i == 75) continue;
            right.Append($"{i:D5},CN,{(i == 8000 ? 6 : 5)},{(i == 42 ? "10.01" : "10.00")},\"x,y\"\n");
        }
        var result = _engine.Compare(left.ToString(), right.ToString(),
            new() { KeyColumns = ["id", "area"], NumericTolerance = 0.01m });
        Assert.Equal(9998, result.Rows.Count(r => !r.HasDifferences));
        Assert.Single(result.Rows, r => r.Cells.Any(c => c.WithinTolerance));
        Assert.Single(result.Rows, r => r.Kind == TableDiffKind.Modified);
        Assert.Single(result.Rows, r => r.Kind == TableDiffKind.LeftOnly);
        Assert.Single(result.Rows, r => r.Kind == TableDiffKind.RightOnly);
    }

    [Fact]
    public void HeaderRowPreservesCommentPreambleAndSupportsCopyRoundTrip()
    {
        string left = "\"# products.csv\",,\r\n\"# 商品表\",,\r\nitem_id,name,price\r\n1,苹果,10\r\n2,香蕉,20\r\n";
        string right = "\"# products.csv\",,\r\n\"# 商品表\",,\r\nitem_id,name,price\r\n1,苹果,15\r\n2,香蕉,20\r\n";
        var options = new TableCompareOptions { HasHeader = true, HeaderRow = 3, KeyColumns = ["item_id"] };
        var result = _engine.Compare(left, right, options);
        Assert.Equal(2, result.Left.PreambleRows?.Count);
        Assert.Equal(new[] { "item_id", "name", "price" }, result.Left.Headers);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(TableDiffKind.Modified, result.Rows[0].Kind);
        Assert.Equal(TableDiffKind.Equal, result.Rows[1].Kind);

        var edited = _engine.CopyRow(result, 0, CopyDirection.LeftToRight);
        Assert.False(edited.HasDifferences);
        Assert.Equal("# products.csv,,\r\n# 商品表,,\r\nitem_id,name,price\r\n1,苹果,10\r\n2,香蕉,20\r\n",
            _parser.Serialize(edited.Right));
    }

    [Fact]
    public void CommandLineParsesTableNoHeaderAndHeaderRow()
    {
        var noHeader = LocalCompare.Engine.Cli.CommandLineParser.Parse("table", "a.csv", "b.csv", "--no-header", "--keys", "1");
        Assert.False(noHeader.TableOptions.HasHeader);
        Assert.Equal(["1"], noHeader.TableOptions.KeyColumns);

        var customHeader = LocalCompare.Engine.Cli.CommandLineParser.Parse("table", "a.csv", "b.csv", "--header-row", "3", "--keys", "item_id");
        Assert.True(customHeader.TableOptions.HasHeader);
        Assert.Equal(3, customHeader.TableOptions.HeaderRow);
        Assert.Equal(["item_id"], customHeader.TableOptions.KeyColumns);

        Assert.Throws<ArgumentException>(() =>
            LocalCompare.Engine.Cli.CommandLineParser.Parse("table", "a.csv", "b.csv", "--no-header", "--header-row", "8"));
        Assert.Throws<ArgumentException>(() =>
            LocalCompare.Engine.Cli.CommandLineParser.Parse("table", "a.csv", "b.csv", "--header-row", "0"));
    }
}
