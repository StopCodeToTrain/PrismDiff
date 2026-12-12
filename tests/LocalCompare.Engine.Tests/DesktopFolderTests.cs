using System.Text;
using LocalCompare.Core;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Folder;

namespace LocalCompare.Engine.Tests;

public sealed class DesktopFolderTests
{
    [Fact]
    public async Task TreeFiltersKeepContextAndNavigationRevealsCollapsedMatch()
    {
        using var temp = new TestDirectory();
        var left = Directory.CreateDirectory(temp.PathOf("a")).FullName;
        var right = Directory.CreateDirectory(temp.PathOf("b")).FullName;
        Directory.CreateDirectory(Path.Combine(left, "层", "目录"));
        Directory.CreateDirectory(Path.Combine(right, "层", "目录"));
        File.WriteAllText(Path.Combine(left, "层", "目录", "only.csv"), "1");
        File.WriteAllText(Path.Combine(right, "层", "other.txt"), "2");
        File.WriteAllText(Path.Combine(left, "shared"), "3");
        File.WriteAllText(Path.Combine(right, "shared"), "3");
        var result = await new FolderDiffEngine().CompareAsync(left, right, new() { Mode = FolderCompareMode.BinaryContent });
        var tree = new FolderTree(result);
        tree.Filter(FolderFilterMode.LeftOnly);
        var rows = tree.Visible();
        Assert.Equal(new[] { "层", "目录", "only.csv" }, rows.Select(r => r.Node.Name));
        Assert.Equal(new[] { 0, 1, 2 }, rows.Select(r => r.Depth));
        Assert.False(rows[0].Matches);
        Assert.Equal("→", rows[2].Symbol);
        tree.ExpandAll(false);
        Assert.Single(tree.Visible());
        Assert.Same(rows[2], tree.Find(null, 1));
        Assert.Equal(3, tree.Visible().Count);
        tree.Filter(FolderFilterMode.All);
        Assert.Equal("other.txt", tree.Find(null, -1)?.Node.Name);
        Assert.Equal("shared", tree.Find(rows[2], 1, "SHARED")?.Node.Name);
        Assert.Equal(2, result.DifferenceCount);
    }

    [Fact]
    public async Task FilteredCellCopyWritesOnlyChosenFieldAndPreservesTargetFormat()
    {
        using var temp = new TestDirectory();
        var left = temp.PathOf("a.csv");
        var right = temp.PathOf("b.tsv");
        File.WriteAllText(left, "id,area,n,c\n1,X,ok,1\n2,Y,\"甲\n乙\",2");
        File.WriteAllText(right, "area\tid\tn\tc\r\nY\t2\told\t3\r\nX\t1\tok\t1\r\n", Encoding.Unicode);
        var options = TableDocument.ReadOptions(new(), "id， area", "0.01");
        var document = await TableDocument.LoadAsync(left, right, options, default);
        var selected = Assert.Single(document.Result.Rows.Select((r, i) => new TableLine(i, r))
            .Where(r => r.Matches(TableFilter.Differences)));
        Assert.Equal(1, selected.Index);
        Assert.Equal(2, selected.FindColumn("乙"));
        document.Copy(selected.Index, selected.FindColumn(), CopyDirection.LeftToRight, default);
        Assert.False(document.LeftDirty);
        Assert.True(document.RightDirty);
        Assert.Contains("old", File.ReadAllText(right));
        await document.SaveAsync(false, default);
        Assert.False(document.RightDirty);
        Assert.Equal("area\tid\tn\tc\r\nY\t2\t\"甲\n乙\"\t3\r\nX\t1\tok\t1\r\n", File.ReadAllText(right));
        Assert.True(File.ReadAllBytes(right).AsSpan().StartsWith(Encoding.Unicode.Preamble));
    }

    [Fact]
    public async Task MissingSideCanBeCreatedButSubsequentExternalChangesBlockSave()
    {
        using var temp = new TestDirectory();
        var left = temp.PathOf("left.csv");
        var right = temp.PathOf("right.tsv");
        File.WriteAllText(left, "id,value\n1,x\n2,z");
        var doc = await TableDocument.LoadAsync(left, right, new() { KeyColumns = ["id"] }, default);
        doc.Copy(0, null, CopyDirection.LeftToRight, default);
        Assert.False(File.Exists(right));
        await doc.SaveAsync(false, default);
        Assert.Contains("1\tx", File.ReadAllText(right));
        doc.Copy(1, null, CopyDirection.LeftToRight, default);
        File.WriteAllText(right, "external change");
        await Assert.ThrowsAsync<IOException>(() => doc.SaveAsync(false, default));
        Assert.True(doc.RightDirty);
        Assert.Equal("external change", File.ReadAllText(right));
    }
}
