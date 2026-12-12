using System.Windows;
using System.Windows.Controls;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Desktop.Dialogs;

public partial class GitIntegrationDialog : Window
{
    public GitIntegrationDialog()
    {
        InitializeComponent();
        string? process = Environment.ProcessPath;
        string exe = string.Equals(Path.GetFileName(process), "PrismDiff.exe", StringComparison.OrdinalIgnoreCase)
            ? process! : Path.Combine(AppContext.BaseDirectory, "PrismDiff.exe");
        var commands = GitIntegration.ForExecutable(Path.GetFullPath(exe));
        (Git.Text, Diff.Text, Merge.Text) = (commands.Git, commands.DiffViewer, commands.MergeTool);
    }

    private void Copy(object sender, RoutedEventArgs e)
    {
        var source = (TextBox)FindName((string)((Button)sender).Tag);
        try
        {
            Clipboard.SetText(source.Text);
            Notice.Text = "已复制到剪贴板";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            source.Focus();
            source.SelectAll();
            Notice.Text = "剪贴板忙，请按 Ctrl+C 重试";
        }
    }
}
