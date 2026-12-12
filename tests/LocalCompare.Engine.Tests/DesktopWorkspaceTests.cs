using LocalCompare.Core;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Cli;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Tests;

public sealed class DesktopWorkspaceTests
{
    [Fact]
    public void NamedSessionRetainsSingleSidedProtectionAndTitles()
    {
        using var files = new TestDirectory();
        var args = CommandLineParser.Parse("text", files.PathOf("左 a.txt"), files.PathOf("右 b.txt"),
            "/title1=基准 A", "/title2=本地 B", "/lro", "--algo", "patience", "--ignore-ws");
        var session = Workspace.Create(args);
        Assert.Equal("基准 A ↔ 本地 B", Workspace.Title(session));
        var store = new SessionStore(files.PathOf("sessions.json"));
        store.Save(session);
        var restored = Workspace.Reopen(Assert.Single(store.SavedSessions).Session);
        Assert.True(restored.LeftReadOnly);
        Assert.False(restored.RightReadOnly);
        Assert.Equal(args.TextOptions, restored.TextOptions);
        Assert.Equal(args.LeftTitle, restored.LeftTitle);
        Assert.Equal(args.RightTitle, restored.RightTitle);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)]
    public void OnlyExternalMergeCanSignalMergeFailure(bool external, bool saved, int code) =>
        Assert.Equal(code, Workspace.ExitCode(external, saved));

    [Fact]
    public void UnresolvedDraftOtherTargetOrUnsavedEditsCannotSignalSuccess()
    {
        using var files = new TestDirectory();
        var output = files.PathOf("合并.txt");
        File.WriteAllText(output, "草稿");
        var version = FileVersion.Capture(output);
        Assert.Null(MergeReceipt.Accept(output, output, version, 1, false));
        Assert.Null(MergeReceipt.Accept(output, output, version, 0, true));
        Assert.Null(MergeReceipt.Accept(output, files.PathOf("其他.txt"), version, 0, false));
        Assert.Null(MergeReceipt.Accept(output, null, version, 0, false));
        Assert.Null(MergeReceipt.Accept(output, output, null, 0, false));
    }

    [Fact]
    public void EditingOutputAfterClosingMergeTabInvalidatesSuccess()
    {
        using var files = new TestDirectory();
        var output = files.PathOf("result.txt");
        File.WriteAllText(output, "已合并");
        var receipt = MergeReceipt.Accept(output, output, FileVersion.Capture(output), 0, false);
        Assert.NotNull(receipt);
        Assert.True(receipt.IsCurrent());
        File.AppendAllText(output, "另一个标签页又修改了输出");
        Assert.False(receipt.IsCurrent());
    }

    [Fact]
    public void ToolsMapMineTheirsAncestorAndOutputInParserOrder()
    {
        var commands = GitIntegration.ForExecutable(@"C:\工具 目录\PrismDiff.exe");
        Assert.Contains("\"C:/工具 目录/PrismDiff.exe\" diff --wait --read-only", commands.Git);
        Assert.Contains("\"$LOCAL\" \"$REMOTE\" \"$BASE\" \"$MERGED\"", commands.Git);
        Assert.Contains("mergetool.prismdiff.trustExitCode true", commands.Git);
        var merge = CommandLineParser.Parse(commands.MergeTool.Split("\" ")[1].Split(' '));
        Assert.Equal(SessionType.TextMerge, merge.Type);
        Assert.Equal(("%mine", "%theirs", "%base", "%merged"),
            (merge.LeftPath, merge.RightPath, merge.BasePath, merge.OutputPath));
        Assert.Equal(("%yname", "%tname", "%bname", "%mname"),
            (merge.LeftTitle, merge.RightTitle, merge.BaseTitle, merge.OutputTitle));
        var diff = CommandLineParser.Parse(commands.DiffViewer.Split("\" ")[1].Split(' '));
        Assert.True(diff.LeftReadOnly);
        Assert.False(diff.RightReadOnly);
        Assert.Equal(("%base", "%mine"), (diff.LeftPath, diff.RightPath));
    }

    [Fact]
    public void MergePathsAndTitlesSurviveReopen()
    {
        var args = CommandLineParser.Parse("a", "b", "c", "d", "/title3=祖先", "/title4=最终文件", "/ro");
        var session = Workspace.Create(args);
        var reopened = Workspace.Reopen(session);
        Assert.True(reopened.ReadOnly);
        Assert.Equal("祖先", reopened.BaseTitle);
        Assert.Equal("最终文件", Workspace.Title(session));
        Assert.Equal(Path.GetFullPath("d"), reopened.OutputPath);
        Assert.True(Workspace.SamePath("d", reopened.OutputPath));
        Assert.False(Workspace.SamePath(null, reopened.OutputPath));
    }

    [Fact]
    public void SettingsUseLightFallbackAndReplaceOneFile()
    {
        using var files = new TestDirectory();
        var path = files.PathOf("ui-settings.json");
        Assert.False(UiSettings.Load(path).Dark);
        new UiSettings(true).Save(path);
        Assert.True(UiSettings.Load(path).Dark);
        new UiSettings(false).Save(path);
        Assert.False(UiSettings.Load(path).Dark);
        File.WriteAllText(path, "{");
        Assert.False(UiSettings.Load(path).Dark);
        Assert.Equal("{", File.ReadAllText(path));
    }
}
