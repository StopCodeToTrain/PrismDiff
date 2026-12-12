using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LocalCompare.Core;
using LocalCompare.Desktop.Dialogs;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Folder;

namespace LocalCompare.Desktop.Views;

public partial class FolderCompareView : SessionView
{
    private FolderDiffResult? _result;
    private FolderTree? _tree;
    private CancellationTokenSource? _scan;
    private bool _ready;
    private FolderLine? Selection => Tree.SelectedItem as FolderLine;
    private FolderFilterMode Filter => (FolderFilterMode)FilterBox.SelectedIndex;

    public FolderCompareView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        var options = session.FolderOptions;
        ModeBox.SelectedIndex = (int)options.Mode;
        FilterBox.SelectedIndex = (int)options.FilterMode;
        Tolerance.Text = options.TimestampToleranceSeconds.ToString(CultureInfo.CurrentCulture);
        Recursive.IsChecked = options.IncludeSubfolders;
        Exclusions.Text = options.ExcludePatterns;
        IgnoreCase.IsChecked = options.TextOptions.IgnoreCase;
        IgnoreSpaces.IsChecked = options.TextOptions.IgnoreWhitespace;
        TrimSpaces.IsChecked = options.TextOptions.IgnoreLeadingTrailingWhitespace;
        IgnoreBlank.IsChecked = options.TextOptions.IgnoreBlankLines;
        IgnoreEol.IsChecked = options.TextOptions.IgnoreLineEndings;
        _ready = true;
        UpdateActions();
    }

    private FolderCompareOptions Options()
    {
        if (!double.TryParse(Tolerance.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double seconds)
            || !double.IsFinite(seconds) || seconds < 0)
            throw new ArgumentException("时间容差应为非负秒数。");
        return Session.FolderOptions with
        {
            Mode = (FolderCompareMode)ModeBox.SelectedIndex,
            TimestampToleranceSeconds = seconds,
            ExcludePatterns = Exclusions.Text,
            IncludeSubfolders = Recursive.IsChecked == true,
            FilterMode = Filter,
            TextOptions = Session.FolderOptions.TextOptions with
            {
                IgnoreCase = IgnoreCase.IsChecked == true,
                IgnoreWhitespace = IgnoreSpaces.IsChecked == true,
                IgnoreLeadingTrailingWhitespace = TrimSpaces.IsChecked == true,
                IgnoreBlankLines = IgnoreBlank.IsChecked == true,
                IgnoreLineEndings = IgnoreEol.IsChecked == true
            }
        };
    }

    public override Task RefreshAsync() => GuardAsync(async () =>
    {
        if (_scan != null || !_ready) return;
        var selected = Selection?.Node.RelativePath;
        _tree = null;
        _result = null;
        Tree.ItemsSource = null;
        Empty.Visibility = Visibility.Visible;
        Empty.Text = "请选择左右目录";
        UpdateActions();
        var left = Session.LeftPath;
        var right = Session.RightPath;
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return;
        Empty.Text = "未完成比较";
        var options = Options();
        Session.FolderOptions = options;
        using var scan = new CancellationTokenSource();
        _scan = scan;
        Tools.IsEnabled = Paths.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        Empty.Visibility = Visibility.Collapsed;
        Status(ProgressText.Text = "正在扫描目录…");
        try
        {
            var progress = new Progress<FolderScanProgress>(p =>
            {
                if (_scan == scan)
                    ProgressText.Text = $"已扫描 {p.ScannedCount:N0} 项　已比较 {p.ComparedCount:N0} 项　{p.CurrentPath}";
            });
            var result = await new FolderDiffEngine().CompareAsync(left, right, options, progress, scan.Token);
            var tree = await Task.Run(() => new FolderTree(result, scan.Token), scan.Token);
            scan.Token.ThrowIfCancellationRequested();
            _result = result;
            _tree = tree;
            ShowTree(selected);
            Remember();
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        {
            if (_ready) Status(Empty.Text = "扫描已取消");
        }
        finally
        {
            _scan = null;
            ProgressPanel.Visibility = Visibility.Collapsed;
            if (_tree == null) Empty.Visibility = Visibility.Visible;
            Tools.IsEnabled = Paths.IsEnabled = true;
            UpdateActions();
        }
    });

    private void ShowTree(string? selected)
    {
        if (_tree == null || _result == null) return;
        var rows = _tree.Visible();
        Tree.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = "没有符合条件的项目";
        if (selected != null && rows.FirstOrDefault(r => r.Node.RelativePath == selected) is { } row)
        {
            Tree.SelectedItem = row;
            Tree.ScrollIntoView(row);
        }
        Status($"文件 {_result.FileCount:N0}　目录 {_result.DirectoryCount:N0}",
            $"差异 {_result.DifferenceCount:N0}　相同 {_result.IdenticalCount:N0}　错误 {_result.ErrorCount:N0}");
        UpdateActions();
    }

    private void UpdateActions()
    {
        if (!_ready) return;
        TextRules.Visibility = ModeBox.SelectedIndex == (int)FolderCompareMode.TextRules ? Visibility.Visible : Visibility.Collapsed;
        bool valid = false;
        try { valid = _result != null && _result.Options == Options(); }
        catch (ArgumentException) { }
        Apply.IsEnabled = !valid;
        ExportButton.IsEnabled = valid;
        Sync.IsEnabled = valid && (!LeftReadOnly || !RightReadOnly);
        var node = Selection?.Node;
        bool canCopy = valid && node != null && node.Status is not (FolderDiffStatus.TypeConflict or FolderDiffStatus.Error);
        ToLeft.IsEnabled = MenuCopyLeft.IsEnabled = canCopy && !LeftReadOnly && node!.Right != null;
        ToRight.IsEnabled = MenuCopyRight.IsEnabled = canCopy && !RightReadOnly && node!.Left != null;
        PathLeft.IsEnabled = RevealLeft.IsEnabled = node?.Left != null;
        PathRight.IsEnabled = RevealRight.IsEnabled = node?.Right != null;
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || FilterBox.SelectedIndex < 0) return;
        Session.FolderOptions = Session.FolderOptions with { FilterMode = Filter };
        if (_result == null) return;
        _result = _result with { Options = _result.Options with { FilterMode = Filter } };
        _tree!.Filter(Filter);
        ShowTree(Selection?.Node.RelativePath);
    }

    private void RowChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private void RuleChanged(object sender, RoutedEventArgs e) => UpdateActions();
    private async void ApplyClick(object sender, RoutedEventArgs e) => await ReloadAsync();
    private async void RuleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await ReloadAsync(); }
    }
    private void CancelClick(object sender, RoutedEventArgs e) => _scan?.Cancel();
    private void ExpandClick(object sender, RoutedEventArgs e) { _tree?.ExpandAll(true); ShowTree(Selection?.Node.RelativePath); }
    private void CollapseClick(object sender, RoutedEventArgs e) { _tree?.ExpandAll(false); ShowTree(Selection?.Node.RelativePath); }
    private void ToggleFolder(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is FolderLine row) Toggle(row);
    }
    private void Toggle(FolderLine row)
    {
        if (!row.HasChildren) return;
        row.Expanded = !row.Expanded;
        ShowTree(row.Node.RelativePath);
    }

    private void RowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Tree, source) is DataGridRow { Item: FolderLine row })
            Open(row);
    }
    private void TreeKeyDown(object sender, KeyEventArgs e)
    {
        if (Selection is not { } row) return;
        if (e.Key == Key.Enter) Open(row);
        else if (e.Key == Key.Left && row.Expanded || e.Key == Key.Right && !row.Expanded) Toggle(row);
        else return;
        e.Handled = true;
    }
    private void Open(FolderLine row)
    {
        if (_result == null) return;
        var node = row.Node;
        if (node.Status is FolderDiffStatus.TypeConflict or FolderDiffStatus.Error) { Status(row.Detail); return; }
        if (node.IsDirectory) { Toggle(row); return; }
        OpenPair(node.Left?.FullPath ?? Path.Combine(_result.LeftPath, node.RelativePath),
            node.Right?.FullPath ?? Path.Combine(_result.RightPath, node.RelativePath));
    }

    private void RightClick(object sender, MouseButtonEventArgs e)
    {
        Tree.SelectedItem = e.OriginalSource is DependencyObject source
            ? (ItemsControl.ContainerFromElement(Tree, source) as DataGridRow)?.Item : null;
    }
    private void MenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = Selection == null;
    private string? MenuPath(object sender) =>
        (((MenuItem)sender).Tag as string == "Left" ? Selection?.Node.Left : Selection?.Node.Right)?.FullPath;
    private async void CopyPathClick(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        if (MenuPath(sender) is { } path) Clipboard.SetText(path);
        return Task.CompletedTask;
    });
    private async void RevealClick(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        if (MenuPath(sender) is { } path)
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            {
                UseShellExecute = false, Arguments = $"/select,\"{path}\""
            })?.Dispose();
        return Task.CompletedTask;
    });

    private async void CopyLeftClick(object sender, RoutedEventArgs e) => await Preview(CopyDirection.RightToLeft);
    private async void CopyRightClick(object sender, RoutedEventArgs e) => await Preview(CopyDirection.LeftToRight);
    private async void PreviewClick(object sender, RoutedEventArgs e) => await Preview(null);
    private Task Preview(CopyDirection? copy) => GuardAsync(async () =>
    {
        if (_result == null || !Sync.IsEnabled || copy != null && Selection == null) return;
        if (Paths.HasPendingEdit)
            throw new InvalidOperationException("请先按回车应用新路径，或在路径栏按 Esc 还原。");
        var dialog = new SyncPreviewDialog(_result, LeftReadOnly, RightReadOnly, copy, Selection?.Node.RelativePath)
        {
            Owner = Window.GetWindow(this)
        };
        dialog.ShowDialog();
        if (dialog.Executed) await RefreshAsync();
    });
    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (_result != null) await GuardAsync(() => ExportAsync(_result));
    }
    private async void SaveSessionClick(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        Session.FolderOptions = Options();
        SaveSession();
        return Task.CompletedTask;
    });

    public override void Navigate(int direction) => Jump(direction, null);
    private void Jump(int direction, string? search)
    {
        if (_tree?.Find(Selection, direction, search) is { } line) ShowTree(line.Node.RelativePath);
        else Status(search == null ? "没有可定位的差异" : "未找到匹配的路径");
    }
    public override void FindText()
    {
        SearchBar.Visibility = Visibility.Visible;
        Query.Focus();
        Query.SelectAll();
    }
    private void FindClick(object sender, RoutedEventArgs e) => FindText();
    private void CloseSearch(object sender, RoutedEventArgs e) { SearchBar.Visibility = Visibility.Collapsed; Tree.Focus(); }
    private void SearchNext(object sender, RoutedEventArgs e) => Jump(1, Query.Text);
    private void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Jump(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1, Query.Text);
        if (e.Key == Key.Escape) CloseSearch(sender, e);
    }
    public override void Dispose()
    {
        _ready = false;
        _scan?.Cancel();
        base.Dispose();
    }
}
