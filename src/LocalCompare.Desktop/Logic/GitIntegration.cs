namespace LocalCompare.Desktop.Logic;

internal sealed record GitIntegration(string Git, string DiffViewer, string MergeTool)
{
    public static GitIntegration ForExecutable(string path)
    {
        // 外层引号由 Git Bash 解析，内层命令由 Git 在调用工具时解析。
        string exe = path.Replace('\\', '/').Replace("$", "\\$").Replace("`", "\\`").Replace("'", "'\\''");
        string git = $"""
            git config --global diff.tool prismdiff
            git config --global difftool.prismdiff.cmd '"{exe}" diff --wait --read-only -- "$LOCAL" "$REMOTE"'
            git config --global merge.tool prismdiff
            git config --global mergetool.prismdiff.cmd '"{exe}" --merge --wait -- "$LOCAL" "$REMOTE" "$BASE" "$MERGED"'
            git config --global mergetool.prismdiff.trustExitCode true
            """;
        return new(git,
            $"\"{path}\" diff --wait --left-readonly --left %base --right %mine --left-title %bname --right-title %yname",
            $"\"{path}\" --merge --wait --left %mine --right %theirs --base %base --out %merged --left-title %yname --right-title %tname --base-title %bname --output-title %mname");
    }
}
