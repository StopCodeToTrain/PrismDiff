using System.Text.Json;
using LocalCompare.Core;
using LocalCompare.Engine.Folder;
using LocalCompare.Engine.Reporting;
using LocalCompare.Engine.Table;
using LocalCompare.Engine.Text;

namespace LocalCompare.Engine.Tests;

public class ReportTests
{
    [Fact]
    public void TextHtmlHighlightsBothSidesEscapesContentAndShowsLineEndings()
    {
        var result = new TextDiffEngine().Compare("<script>cat</script>\r\n", "<script>cut</script>\n");
        string html = ReportGenerator.GenerateHtml(result, "<img src=x>", "新文件");
        Assert.Contains("<mark>a</mark>", html);
        Assert.Contains("<mark>u</mark>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("&lt;img src=x&gt;", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("CRLF", html);
        Assert.Contains("<style>", html);
        Assert.DoesNotContain("https://", html);
    }

    [Fact]
    public void TextJsonDistinguishesMinorChangesAndOmitsUnchangedLines()
    {
        var result = new TextDiffEngine().Compare("不输出\nFoo", "不输出\nfoo", new() { IgnoreCase = true });
        using var report = JsonDocument.Parse(ReportGenerator.GenerateJson(result));
        var root = report.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.False(root.GetProperty("hasDifferences").GetBoolean());
        var change = Assert.Single(root.GetProperty("changes").EnumerateArray());
        Assert.Equal("UnimportantDiff", change.GetProperty("kind").GetString());
        Assert.Equal("Foo", change.GetProperty("leftText").GetString());
    }

    [Fact]
    public void TableReportsExposeCellValuesAndColumnChanges()
    {
        var result = new TableDiffEngine().Compare("id,价格\n1,<旧>", "id,价格,说明\n1,新,测试",
            new TableCompareOptions { KeyColumns = ["id"] });
        string html = ReportGenerator.GenerateHtml(result);
        Assert.Contains("缺列", html);
        Assert.Contains("&lt;旧&gt;", html);
        using var json = JsonDocument.Parse(ReportGenerator.GenerateJson(result));
        var cells = json.RootElement.GetProperty("changes")[0].GetProperty("cells");
        Assert.Equal(2, cells.GetArrayLength());
        Assert.Equal("价格", cells[0].GetProperty("columnName").GetString());
        Assert.Equal("新", cells[0].GetProperty("rightValue").GetString());
    }

    [Fact]
    public async Task FolderReportsIncludeHierarchyAndAggregateOnlyLeafDifferences()
    {
        using var temp = new TestDirectory();
        var left = Directory.CreateDirectory(temp.PathOf("左")).FullName;
        var right = Directory.CreateDirectory(temp.PathOf("右")).FullName;
        Directory.CreateDirectory(Path.Combine(left, "子目录"));
        await File.WriteAllTextAsync(Path.Combine(left, "子目录", "a&b"), "内容");
        var result = await new FolderDiffEngine().CompareAsync(left, right);
        var html = ReportGenerator.GenerateHtml(result);
        Assert.Contains("子目录/", html);
        Assert.Contains("a&amp;b", html);
        Assert.Contains("仅左侧", html);
        using var json = JsonDocument.Parse(ReportGenerator.GenerateJson(result));
        Assert.Equal(1, json.RootElement.GetProperty("summary").GetProperty("differenceCount").GetInt32());
        Assert.Equal(Path.Combine("子目录", "a&b"),
            json.RootElement.GetProperty("changes")[1].GetProperty("relativePath").GetString());
    }
}
