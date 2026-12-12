using LocalCompare.Core;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.IO;
using System.Text;

namespace LocalCompare.Engine.Tests;

public sealed class DesktopTextTests
{
    private static TextLayout Layout(string a, string b, DisplayFilter filter, bool edit = false) =>
        TextLayout.Build(a, b, TextFiles.Default, new(Encoding.UTF8, true, LineEndingKind.LF),
            new() { DisplayFilter = filter }, edit, default);

    [Fact]
    public void FilteredRowsPreserveOriginalCoordinatesAndNeverCopyPlaceholders()
    {
        const string a = "同\r\n同\r\n末";
        const string b = "同\r\n插入\n同\r\n末";
        var view = Layout(a, b, DisplayFilter.DifferencesOnly);
        var row = Assert.Single(view.Left.Lines);
        Assert.Null(row.Number);
        Assert.Equal(1, row.Row);
        Assert.Equal("PlaceholderBrush", row.Background);
        Assert.Equal("插入", view.Right.Content);
        Assert.Equal(2, Assert.Single(view.Right.Lines).Number);
        Assert.Equal(b, string.Concat(view.Result.CopyLine(row.Row, CopyDirection.RightToLeft)));
        Assert.Equal(a, string.Concat(view.Result.CopyBlock(row.Block, CopyDirection.LeftToRight)));
        Assert.True(view.Result.HasEncodingDifference);
    }

    [Fact]
    public void EditUsesOnlySourceLinesAndMapsBackToAlignment()
    {
        var data = Layout("甲\n乙\n", "甲\n插入\n乙\n", DisplayFilter.IdenticalOnly, true);
        Assert.Equal(2, data.Left.Lines.Length);
        Assert.Equal(3, data.Right.Lines.Length);
        Assert.Equal(1, data.Left.Find(2));
        Assert.Equal(2, data.Right.Find(2));
        Assert.Equal(2, data.Left.Lines[1].Row);
        Assert.Equal(-1, Layout("", "内容", DisplayFilter.All, true).Left.Find(0));
    }

    [Fact]
    public void EqualFilterMapsDuplicateLinesAndLeavesGaps()
    {
        var data = Layout("甲\n旧\n甲", "甲\n新\n甲", DisplayFilter.IdenticalOnly);
        Assert.Equal("甲\n甲", data.Left.Content);
        Assert.Equal(new int?[] { 1, 3 }, data.Left.Lines.Select(l => l.Number));
        Assert.Equal(1, data.Right.Find(1));
    }

    [Fact]
    public void DraftDoesNotMarkConflictsResolvedOrChangeInputNumbering()
    {
        var data = TextMergeLayout.Build("行\n甲\n乙", "行\n左\n多\n乙", "行\n右\n乙", default);
        int id = Assert.Single(data.Conflicts);
        Assert.Equal(1, data.Starts[id]);
        Assert.Equal(4, data.Left.Lines[^1].Number);
        Assert.Equal(3, data.Right.Lines[^1].Number);
        Assert.Null(data.Base.Lines[2].Number);
        var draft = TextMergeDraft.Create(data.Result);
        Assert.Equal("行\n甲\n乙", draft.Preview);
        Assert.Equal(1, data.Result.UnresolvedConflictCount);
        Assert.Throws<InvalidOperationException>(() => data.Result.GetMergedText());
        data.Result.Resolve(id, MergeResolution.TakeRightThenLeft);
        var updated = TextMergeDraft.Create(data.Result);
        Assert.Equal(data.Result.GetMergedText(), updated.Preview);
        Assert.Equal(5, updated.StartLines[^1]);
    }

    [Fact]
    public void ChoosingAnotherSideKeepsIndependentEditsAndSurfacesOverlap()
    {
        var data = TextMergeLayout.Build("旧\n中\n尾", "左\n中\n尾", "右\n中\n尾", default);
        var draft = TextMergeDraft.Create(data.Result);
        data.Result.ResolveAll(MergeResolution.TakeRight);
        var next = TextMergeDraft.Create(data.Result);
        Assert.Null(draft.CarryEdits(draft.Preview, next, default));
        var independent = draft.CarryEdits("旧\n中\n修订", next, default);
        Assert.Equal("右\n中\n修订", independent!.GetMergedText());
        var overlap = draft.CarryEdits("手工\n中\n尾", next, default);
        Assert.Equal(1, overlap!.UnresolvedConflictCount);
    }

    [Fact]
    public async Task OnlyFolderSessionsCanTreatMissingFilesAsBlank()
    {
        using var dir = new TestDirectory();
        var missing = dir.PathOf("缺少的文件");
        var content = await TextFiles.ReadAsync(missing, true, default);
        Assert.Null(content.Version);
        Assert.Equal("", content.File.Text);
        await Assert.ThrowsAsync<FileNotFoundException>(() => TextFiles.ReadAsync(missing, false, default));
    }
}
