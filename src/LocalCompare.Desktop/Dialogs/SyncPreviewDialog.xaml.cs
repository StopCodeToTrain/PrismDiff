using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LocalCompare.Core;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Folder;

namespace LocalCompare.Desktop.Dialogs;

public partial class SyncPreviewDialog : Window
{
    private readonly FolderSyncService _service = new();
    private readonly FolderDiffResult _result;
    private readonly CopyDirection? _copy;
    private readonly string? _selection;
    private readonly bool _leftReadOnly;
    private readonly bool _rightReadOnly;
    private CancellationTokenSource? _pending;
    private SyncPlan? _plan;
    public bool Executed { get; private set; }

    public SyncPreviewDialog(FolderDiffResult result, bool leftReadOnly, bool rightReadOnly,
        CopyDirection? copy, string? selection)
    {
        _result = result;
        _copy = copy;
        _selection = selection;
        _leftReadOnly = leftReadOnly;
        _rightReadOnly = rightReadOnly;
        InitializeComponent();
        LeftRoot.ToolTip = LeftRoot.Text = $"左侧　{result.LeftPath}";
        RightRoot.ToolTip = RightRoot.Text = $"右侧　{result.RightPath}";
        var filter = result.Options.FilterMode switch
        {
            FolderFilterMode.All => "全部", FolderFilterMode.Differences => "差异",
            FolderFilterMode.Identical => "相同", FolderFilterMode.LeftOnly => "仅左侧",
            FolderFilterMode.RightOnly => "仅右侧", FolderFilterMode.NewerLeft => "左侧较新",
            _ => "右侧较新"
        };
        Heading.Text = copy == null ? $"同步预览 · {filter}" : $"复制预览 · {filter} · {selection}";
        MirrorRight.IsEnabled = !rightReadOnly;
        MirrorLeft.IsEnabled = !leftReadOnly;
        Update.IsEnabled = !leftReadOnly && !rightReadOnly;
        Modes.Visibility = copy == null ? Visibility.Visible : Visibility.Collapsed;
        Modes.SelectedIndex = (int)(rightReadOnly ? FolderSyncMode.MirrorRightToLeft
            : leftReadOnly ? FolderSyncMode.MirrorLeftToRight : FolderSyncMode.UpdateBoth);
        Loaded += async (_, _) => await BuildPreview();
    }

    private async void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && _pending == null && !Executed) await BuildPreview();
    }

    private async Task BuildPreview()
    {
        using var work = new CancellationTokenSource();
        _pending = work;
        Modes.IsEnabled = Execute.IsEnabled = false;
        _plan = null;
        Actions.ItemsSource = null;
        Summary.Text = "正在检查文件并生成预览…";
        ReadOnly.IsChecked = ConfirmWrites.IsChecked = false;
        ReadOnly.Visibility = ConfirmWrites.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        try
        {
            var mode = (FolderSyncMode)Modes.SelectedIndex;
            bool writesLeft = _copy == null ? mode != FolderSyncMode.MirrorLeftToRight : _copy == CopyDirection.RightToLeft;
            bool writesRight = _copy == null ? mode != FolderSyncMode.MirrorRightToLeft : _copy == CopyDirection.LeftToRight;
            if ((_leftReadOnly && writesLeft) || (_rightReadOnly && writesRight))
                throw new InvalidOperationException("所选方向的目标侧为只读。");
            var plan = _copy is { } copy
                ? await Task.Run(() => _service.CreateCopyPlan(_result, _selection!, copy, work.Token), work.Token)
                : await _service.CreatePlanAsync(_result, mode, work.Token);
            var rows = await Task.Run(() =>
            {
                var readOnly = _result.EnumerateNodes(FolderFilterMode.All)
                    .SelectMany(n => new[] { n.Left, n.Right }).Where(e => e?.IsReadOnly == true)
                    .Select(e => e!.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return plan.Actions.Select(a => new ActionLine(a, a.TargetPath != null && readOnly.Contains(a.TargetPath))).ToArray();
            }, work.Token);
            work.Token.ThrowIfCancellationRequested();
            Actions.ItemsSource = rows;
            _plan = plan;
            Summary.Text = $"新建目录 {plan.CreateDirectoryCount:N0}　复制 {plan.CopyCount:N0}　覆盖 {plan.ReplaceCount:N0}　删除 {plan.DeleteCount:N0}" +
                $"　冲突 {plan.ConflictCount:N0}　跳过 {plan.SkipCount:N0}　传输 {FolderLine.Bytes(plan.TransferBytes)}";
            int protectedCount = rows.Count(r => r.Protected);
            if (protectedCount > 0)
            {
                ReadOnly.Content = $"允许修改 {protectedCount:N0} 个只读目标";
                ReadOnly.Visibility = Visibility.Visible;
            }
            if (plan.DeleteCount + plan.ReplaceCount > 0)
            {
                ConfirmWrites.Content = $"确定覆盖 {plan.ReplaceCount:N0} 项、永久删除 {plan.DeleteCount:N0} 项";
                ConfirmWrites.Visibility = Visibility.Visible;
            }
            EnableExecute();
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { Summary.Text = "已取消预览"; }
        catch (Exception ex) { Summary.Text = $"预览失败　{ex.Message}"; }
        finally
        {
            _pending = null;
            Modes.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
        }
    }

    private void ConfirmClick(object sender, RoutedEventArgs e) => EnableExecute();
    private void EnableExecute() => Execute.IsEnabled = _plan != null &&
        _plan.Actions.Count > _plan.SkipCount + _plan.ConflictCount &&
        (ConfirmWrites.Visibility != Visibility.Visible || ConfirmWrites.IsChecked == true);

    private async void ExecuteClick(object sender, RoutedEventArgs e)
    {
        if (_pending != null || _plan == null || !Execute.IsEnabled || Executed) return;
        using var work = new CancellationTokenSource();
        _pending = work;
        Executed = true;
        Execute.Visibility = ReadOnly.Visibility = ConfirmWrites.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Modes.IsEnabled = false;
        Summary.Text = "正在执行同步…";
        Dismiss.Content = "停止同步";
        try
        {
            // 执行用户刚才核对过的快照，禁止重新生成计划后直接执行。
            var result = await _service.ExecuteAsync(_plan, ReadOnly.IsChecked == true, work.Token);
            Actions.ItemsSource = result.Results.Select(r => new ActionLine(r.Action, false, r))
                .OrderByDescending(r => r.HasIssue).ToArray();
            Summary.Text = $"成功 {result.SucceededCount:N0}　失败 {result.FailedCount:N0}　跳过 {result.SkippedCount:N0}" +
                $"　冲突 {result.ConflictCount:N0}　取消 {result.CancelledCount:N0}";
        }
        catch (Exception ex) { Summary.Text = $"同步中断　{ex.Message}"; }
        finally
        {
            Title = Heading.Text = "同步结果";
            _pending = null;
            Dismiss.Content = "关闭";
            Progress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnClosingDialog(object? sender, CancelEventArgs e)
    {
        _pending?.Cancel();
        if (_pending != null && Executed) { e.Cancel = true; Summary.Text = "正在停止同步…"; }
    }
    private void DismissClick(object sender, RoutedEventArgs e) => Close();

    private sealed record ActionLine(SyncAction Action, bool Protected, SyncActionResult? Result = null)
    {
        public string Path => Action.TargetPath ?? Action.RelativePath;
        public string Size => Action.IsDirectory || Action.SourcePath == null ? "" : FolderLine.Bytes(Action.Bytes);
        public string Label => Action.Type switch
        {
            SyncActionType.CreateDirectory => "新建目录",
            SyncActionType.CopyLeftToRight => "复制到右侧 →",
            SyncActionType.CopyRightToLeft => "← 复制到左侧",
            SyncActionType.ReplaceLeft => "覆盖左侧",
            SyncActionType.ReplaceRight => "覆盖右侧",
            SyncActionType.DeleteLeft => "删除左侧",
            SyncActionType.DeleteRight => "删除右侧",
            SyncActionType.Skip => "跳过",
            _ => "冲突"
        };
        public bool HasIssue => Result?.Status == SyncActionStatus.Failed || Action.Type == SyncActionType.Conflict;
        public string Status => Result?.Status switch
        {
            SyncActionStatus.Failed => "失败", SyncActionStatus.Succeeded => "成功",
            SyncActionStatus.Conflict => "冲突", SyncActionStatus.Skipped => "已跳过",
            SyncActionStatus.Cancelled => "已取消",
            _ => Action.TargetPath == null ? "不执行" : Protected ? "只读" : "待执行"
        };
        public string Detail => Result?.Message ?? Action.Reason ?? Action.SourcePath ?? "";
    }
}
