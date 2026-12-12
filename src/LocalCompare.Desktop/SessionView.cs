using System.Windows;
using System.Windows.Controls;
using LocalCompare.Desktop.Controls;
using LocalCompare.Desktop.Dialogs;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.IO;
using LocalCompare.Engine.Reporting;
using Microsoft.Win32;

namespace LocalCompare.Desktop;

/// <summary>各个会话共用路径提交、状态通知、保存确认和报告出口。</summary>
public abstract class SessionView : UserControl, IDisposable
{
    private PathBar? _paths;
    private bool _confirming;
    internal MainWindow Host { get; set; } = null!;
    public CompareSession Session { get; }
    public LaunchOptions Launch { get; }
    public bool IsExternalMerge { get; internal set; }
    internal virtual MergeReceipt? SavedMerge => null;
    public bool MergeSucceeded => SavedMerge?.IsCurrent() == true;
    protected bool LeftReadOnly => Session.LeftReadOnly || Session.IsReadOnly;
    protected bool RightReadOnly => Session.RightReadOnly || Session.IsReadOnly;
    internal string Message { get; private set; } = "就绪";
    internal string Statistics { get; private set; } = "";
    internal bool Closed { get; set; }
    internal bool BusySaving { get; set; }

    protected SessionView(CompareSession session, LaunchOptions launch)
    {
        Session = session;
        Launch = launch;
    }

    protected void BindPaths(PathBar paths)
    {
        _paths = paths;
        paths.Attach(this);
    }

    internal void SyncPaths() => _paths?.Sync();

    internal Task DropPathAsync(string path, int side) =>
        _paths?.DropAsync(path, side) ?? Task.CompletedTask;

    internal Task ReloadAsync() => _paths?.SubmitAsync() ?? GuardAsync(RefreshAsync);

    protected void Dirty(bool value)
    {
        Session.HasUnsavedChanges = value;
        Host?.UpdateTab(this);
    }

    protected void Status(string message, string stats = "")
    {
        Message = message;
        Statistics = stats;
        Host?.UpdateTab(this);
    }

    protected void Remember()
    {
        if (Closed) return;
        Host?.UpdateTab(this);
        if (Session.LeftPath == null || Session.RightPath == null) return;
        try { Host?.Store.AddRecent(Session); }
        catch (Exception ex) { Status($"无法记录最近会话。{ex.Message}", Statistics); }
    }

    protected void OpenPair(string left, string right) => Host.OpenPair(left, right, this);

    protected bool Confirm(string message) => !Closed && MessageBox.Show(Host, message, "PrismDiff",
        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public async Task GuardAsync(Func<Task> action)
    {
        if (Closed) return;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!Closed) Error(ex); }
    }

    private void Error(Exception error)
    {
        Status(error.Message, Statistics);
        MessageBox.Show(Host, error.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    internal async Task<bool> RequestSaveAsync()
    {
        if (Closed || BusySaving) return false;
        BusySaving = true;
        try { return await SaveAsync(); }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Error(ex); return false; }
        finally { BusySaving = false; }
    }

    internal async Task<bool> MayDiscardAsync()
    {
        if (_confirming || BusySaving || Closed) return false;
        if (!Session.HasUnsavedChanges) return true;
        _confirming = true;
        try
        {
            Host.ActivateTab(this);
            var answer = MessageBox.Show(Host, $"是否保存「{Workspace.Title(Session)}」的更改？\n选择“否”将放弃未保存的内容。",
                "未保存的更改", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            return answer == MessageBoxResult.No ||
                (answer == MessageBoxResult.Yes && await RequestSaveAsync() && !Session.HasUnsavedChanges);
        }
        finally { _confirming = false; }
    }

    public void SaveSession()
    {
        if (Session.Type == SessionType.Home) return;
        var dialog = new SessionNameDialog(Workspace.Title(Session)) { Owner = Host };
        if (dialog.ShowDialog() != true) return;
        try
        {
            Host.Store.Save(Session with { Name = dialog.SessionName });
            Session.Name = dialog.SessionName;
            Status("已保存会话", Statistics);
        }
        catch (Exception ex) { Error(ex); }
    }

    protected async Task ExportAsync(object result)
    {
        var picker = new SaveFileDialog
        {
            FileName = "对比报告", DefaultExt = ".html", Filter = "HTML 报告|*.html|JSON 数据|*.json"
        };
        if (picker.ShowDialog(Host) != true) return;
        await GuardAsync(async () =>
        {
            var file = picker.FileName;
            if (new[] { Session.LeftPath, Session.RightPath, Session.BasePath, Session.OutputPath }
                .Any(input => Workspace.SamePath(file, input)))
                throw new IOException("报告不能覆盖会话中的文件。");
            var version = FileVersion.Capture(file);
            bool json = picker.FilterIndex == 2;
            string a = Session.LeftTitle ?? Session.LeftPath ?? "左侧";
            string b = Session.RightTitle ?? Session.RightPath ?? "右侧";
            await Task.Run(async () =>
            {
                var body = json ? ReportGenerator.GenerateJson(result) : result switch
                {
                    TextDiffResult t => ReportGenerator.GenerateHtml(t, a, b),
                    FolderDiffResult d => ReportGenerator.GenerateHtml(d, a, b),
                    TableDiffResult c => ReportGenerator.GenerateHtml(c, a, b),
                    _ => throw new InvalidOperationException("此会话不支持 HTML 报告。")
                };
                await SafeFileWriter.WriteExactIfUnchangedAsync(file, body,
                    new(new System.Text.UTF8Encoding(false), false, LineEndingKind.None), version);
            });
            Status($"已导出 {file}", Statistics);
        });
    }

    public virtual Task RefreshAsync() => Task.CompletedTask;
    public virtual Task<bool> SaveAsync() => Task.FromResult(true);
    public virtual void Navigate(int direction) { }
    public virtual void FindText() { }
    public virtual void Dispose() { }
}
