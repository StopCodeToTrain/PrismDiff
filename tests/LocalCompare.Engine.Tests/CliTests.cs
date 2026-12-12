using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LocalCompare.Cli;

namespace LocalCompare.Engine.Tests;

public class CliTests : IDisposable
{
    private readonly TestDirectory _temp = new();
    private string PathOf(string name) => _temp.PathOf(name);

    private string Input(string name, string content)
    {
        string path = PathOf(name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<(int Code, string Output, string Error)> Run(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true
        };
        start.ArgumentList.Add(typeof(CliApplication).Assembly.Location);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(); throw; }
        return (process.ExitCode, await output, await error);
    }

    [Fact]
    public async Task TextReportsSupportChinesePathsAndIgnoreRules()
    {
        var a = Input("左 侧.txt", "a b\r\n");
        var b = Input("右 侧.txt", "AB\n");
        var html = PathOf("审查 报告.html");
        var json = PathOf("结构 报告.json");
        var diff = await Run("text", a, b, "--algo", "myers", "--html", html, "--json", json);
        Assert.Equal(1, diff.Code);
        Assert.Empty(diff.Error);
        Assert.Contains("存在差异", diff.Output);
        Assert.Contains("左 侧.txt", await File.ReadAllTextAsync(html));
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        Assert.True(report.RootElement.GetProperty("hasDifferences").GetBoolean());
        var equal = await Run("text", a, b, "--algo", "patience", "--ignore-ws", "--ignore-case", "--ignore-eol");
        Assert.Equal(0, equal.Code);
        Assert.Contains("次要差异 1 块", equal.Output);
    }

    [Theory]
    [InlineData("fail", 1, "保留原文件")]
    [InlineData("ours", 0, "左侧")]
    [InlineData("theirs", 0, "右侧")]
    public async Task MergeStrategiesOnlyAffectConflicts(string strategy, int code, string expected)
    {
        var target = Input("合并 结果.txt", "保留原文件");
        var result = await Run("merge", Input("l", "左侧"), Input("r", "右侧"), Input("b", "原文"),
            target, "--strategy", strategy);
        Assert.Equal(code, result.Code);
        Assert.Equal(expected, await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task NamedGitMergeCreatesResultWithOriginalBom()
    {
        var left = PathOf("工作 副本");
        await File.WriteAllTextAsync(left, "甲\n乙\n", Encoding.Unicode);
        var target = PathOf("输出 文件");
        var result = await Run("merge", "--wait", "--left", left, "--base", Input("祖先", "甲\n乙\n"),
            "--right", Input("新版", "甲\n丙\n"), "--out", target);
        Assert.Equal(0, result.Code);
        Assert.Equal("甲\n丙\n", await File.ReadAllTextAsync(target));
        Assert.True((await File.ReadAllBytesAsync(target)).AsSpan().StartsWith(Encoding.Unicode.Preamble));
    }

    [Fact]
    public async Task TortoiseMergeFailsClosedAndLeavesMissingOutputAbsent()
    {
        var output = PathOf("未解决");
        var result = await Run(Input("l", "左"), Input("r", "右"), Input("b", "原"), output,
            "/title1=我方", "/title2=对方", "/title3=基准", "/title4=输出", "/wait");
        Assert.Equal(1, result.Code);
        Assert.Contains("冲突", result.Error);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task FolderAndTableCommandsHonorExclusionsAndCompositeKeys()
    {
        var a = Directory.CreateDirectory(PathOf("目录 甲")).FullName;
        var b = Directory.CreateDirectory(PathOf("目录 乙")).FullName;
        await File.WriteAllTextAsync(Path.Combine(a, "skip.log"), "跳过");
        var result = await Run("folder", a, b, "--mode", "crc", "--exclude", "*.log", "--html", PathOf("tree.html"));
        Assert.Equal(0, result.Code);
        Assert.DoesNotContain("skip.log", await File.ReadAllTextAsync(PathOf("tree.html")));
        result = await Run("table", Input("a.csv", "id,level,n\n1,A,1.00\n1,B,3"),
            Input("b.csv", "id,level,n\n1,B,3\n1,A,1.0001"), "--keys", "id,level", "--tolerance", "0.001");
        Assert.Equal(0, result.Code);
    }

    [Fact]
    public async Task HexPrintsStructuredOffsets()
    {
        var json = PathOf("差异.json");
        var result = await Run("hex", Input("a", "a\0b"), Input("b", "a\0c"), "--json", json);
        Assert.Equal(1, result.Code);
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        Assert.Equal(2, doc.RootElement.GetProperty("changes")[0].GetProperty("offset").GetInt64());
    }

    [Fact]
    public async Task ErrorsReturnTwoAndNeverOverwriteInputs()
    {
        var a = Input("原始.txt", "原文");
        var b = Input("另一个.txt", "不同");
        Assert.Equal(2, (await Run("text", a, b, "--json", a)).Code);
        if (OperatingSystem.IsWindows() && !a.StartsWith(@"\\", StringComparison.Ordinal))
            Assert.Equal(2, (await Run("text", a, b, "--html", @"\\?\" + a)).Code);
        Assert.Equal(2, (await Run("merge", a, b, a, a, "--strategy", "theirs")).Code);
        Assert.Equal(2, (await Run("text", a, PathOf("缺失"))).Code);
        Assert.Equal(2, (await Run("text", a, b, "--algo", "错误")).Code);
        Assert.Equal("原文", await File.ReadAllTextAsync(a));
    }

    public void Dispose() => _temp.Dispose();
}
