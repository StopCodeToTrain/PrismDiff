using LocalCompare.Core;
using LocalCompare.Engine.Cli;

namespace LocalCompare.Engine.Tests;

public class CommandLineTests
{
    [Fact]
    public void TortoiseGitPositionalMergeKeepsTitleAndPathOrdering()
    {
        var args = CommandLineParser.Parse(@"C:\我 方\1.txt", @"D:\他方\2.txt", "基准", "输出",
            "/title1=本地 版本", "/title2=远端", "/TITLE3=基准=原始", "/title4=最终", "/solo", "/wait", "/lro");
        Assert.Equal(SessionType.TextMerge, args.Type);
        Assert.Equal(@"C:\我 方\1.txt", args.LeftPath);
        Assert.Equal(@"D:\他方\2.txt", args.RightPath);
        Assert.Equal("基准", args.BasePath);
        Assert.Equal("输出", args.OutputPath);
        Assert.Equal("本地 版本", args.LeftTitle);
        Assert.Equal("远端", args.RightTitle);
        Assert.Equal("基准=原始", args.BaseTitle);
        Assert.Equal("最终", args.OutputTitle);
        Assert.True(args.Solo && args.Wait && args.LeftReadOnly);
        Assert.False(args.RightReadOnly);
    }

    [Fact]
    public void AlternativeTitleNamesAndReadOnlyFlags()
    {
        var args = CommandLineParser.Parse("--merge", "l", "r", "b", "o", "/lefttitle=甲", "/righttitle=乙",
            "/centertitle=丙", "/outputtitle=丁", "/rro");
        Assert.Equal("甲", args.LeftTitle);
        Assert.Equal("乙", args.RightTitle);
        Assert.Equal("丙", args.BaseTitle);
        Assert.Equal("丁", args.OutputTitle);
        Assert.True(args.RightReadOnly);
        Assert.False(args.LeftReadOnly);
        Assert.True(CommandLineParser.Parse("a", "b", "/ro").ReadOnly);
        Assert.True(CommandLineParser.Parse("a", "b", "/leftreadonly").LeftReadOnly);
    }

    [Fact]
    public void GitNamedPathsUseBaseIndependentlyOfOrder()
    {
        var args = CommandLineParser.Parse("merge", "--wait", "--left", "LOCAL",
            "--base", "BASE", "--right", "REMOTE", "--out", "MERGED", "--strategy", "theirs");
        Assert.Equal("LOCAL", args.LeftPath);
        Assert.Equal("BASE", args.BasePath);
        Assert.Equal("REMOTE", args.RightPath);
        Assert.Equal("MERGED", args.OutputPath);
        Assert.Equal(MergeStrategy.Theirs, args.Strategy);
        Assert.True(args.Wait);
        var diff = CommandLineParser.Parse("diff", "--wait", "--read-only", "--left", "before.cs", "--right", "after.cs");
        Assert.Equal(SessionType.TextCompare, diff.Type);
        Assert.True(diff.ReadOnly);
    }

    [Fact]
    public void HomeAndPairAutoDetection()
    {
        using var temp = new TestDirectory();
        var root = Directory.CreateDirectory(temp.PathOf("自动 识别")).FullName;
        Assert.Equal(SessionType.Home, CommandLineParser.Parse().Type);
        Assert.Equal(SessionType.FolderCompare, CommandLineParser.Parse(root, root).Type);
        Assert.Equal(SessionType.TableCompare, CommandLineParser.Parse("甲.csv", "乙.tsv").Type);
        Assert.Equal(SessionType.ImageCompare, CommandLineParser.Parse("甲.gif", "乙.webp").Type);
        var path = temp.PathOf("无扩展名");
        File.WriteAllBytes(path, [0, 2, 3]);
        Assert.Equal(SessionType.HexCompare, CommandLineParser.Parse(path, path).Type);
    }

    [Theory]
    [InlineData("timestamp", FolderCompareMode.TimestampAndSize)]
    [InlineData("size", FolderCompareMode.SizeOnly)]
    [InlineData("crc", FolderCompareMode.Crc32)]
    [InlineData("binary", FolderCompareMode.BinaryContent)]
    [InlineData("text", FolderCompareMode.TextRules)]
    public void FolderModeAndPatterns(string name, FolderCompareMode mode)
    {
        var value = CommandLineParser.Parse("folder", "a", "b", "--mode", name, "--exclude", "obj;*.bak");
        Assert.Equal(mode, value.FolderOptions.Mode);
        Assert.Equal("obj;*.bak", value.FolderOptions.ExcludePatterns);
    }

    [Theory]
    [InlineData("merge a b c")]
    [InlineData("diff a b c d")]
    [InlineData("text a b --algo fast")]
    [InlineData("folder a b --mode unknown")]
    [InlineData("table a b --tolerance -1")]
    [InlineData("table a b --tolerance 1,2")]
    [InlineData("table a b --keys id,,key")]
    [InlineData("hex a b --html file")]
    [InlineData("text a b --json --ignore-case")]
    [InlineData("text a b --unknown")]
    [InlineData("merge a b c d --strategy bogus")]
    public void InvalidArgumentsAreRejected(string command) =>
        Assert.Throws<ArgumentException>(() => CommandLineParser.Parse(command.Split(' ')));
}
