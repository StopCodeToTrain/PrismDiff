using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LocalCompare.Core;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Desktop.Views;

public partial class TableCompareView : SessionView
{
    private const int FixedColumns = 2;
    private readonly List<char?> _separators = [null, ',', '\t', ';'];
    private TableDocument? _document;
    private CancellationTokenSource? _pending;
    private List<TableLine> _rows = [];
    private bool _syncing;
    private int _column = -1;
    private TableLine? Selected => LeftTable.SelectedItem as TableLine;

    public TableCompareView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        var options = session.TableOptions;
        if (!_separators.Contains(options.Delimiter))
        {
            _separators.Add(options.Delimiter);
            Delimiter.Items.Add(new ComboBoxItem { Content = $"自定义 ({options.Delimiter})" });
        }
        Delimiter.SelectedIndex = _separators.IndexOf(options.Delimiter);
        Keys.Text = string.Join(",", options.KeyColumns);
        Headers.IsChecked = options.HasHeader;
        SortKeys.IsChecked = options.SortByKey;
        IgnoreCase.IsChecked = options.IgnoreCase;
        IgnoreSpaces.IsChecked = options.IgnoreWhitespace;
        Tolerance.Text = options.NumericTolerance?.ToString(CultureInfo.InvariantCulture) ?? "";
        UpdateActions();
    }

    private TableCompareOptions Options() => TableDocument.ReadOptions(Session.TableOptions with
    {
        Delimiter = _separators[Delimiter.SelectedIndex],
        HasHeader = Headers.IsChecked == true,
        SortByKey = SortKeys.IsChecked == true,
        IgnoreCase = IgnoreCase.IsChecked == true,
        IgnoreWhitespace = IgnoreSpaces.IsChecked == true
    }, Keys.Text, Tolerance.Text);

    public override Task RefreshAsync() => GuardAsync(async () =>
    {
        if (_pending != null) return;
        _document = null;
        _column = -1;
        _rows = [];
        LeftTable.ItemsSource = RightTable.ItemsSource = null;
        LeftTable.Columns.Clear();
        RightTable.Columns.Clear();
        Warning.Visibility = Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        Empty.Text = "请选择左右表格";
        UpdateActions();
        var left = Session.LeftPath;
        var right = Session.RightPath;
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return;
        Empty.Text = "未完成比较";
        var options = Options();
        await RunAsync("正在读取并对齐表格…", async token =>
        {
            var doc = await Task.Run(() => TableDocument.LoadAsync(left, right, options, token), token);
            token.ThrowIfCancellationRequested();
            _document = doc;
            Session.TableOptions = options;
            Display();
            Remember();
        });
    });

    private async Task RunAsync(string text, Func<CancellationToken, Task> action)
    {
        using var pending = new CancellationTokenSource();
        _pending = pending;
        Tools.IsEnabled = Paths.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        Empty.Visibility = Visibility.Collapsed;
        Status(ProgressText.Text = text);
        try { await action(pending.Token); }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
            if (!Closed) Status("操作已取消");
        }
        finally
        {
            _pending = null;
            Tools.IsEnabled = Paths.IsEnabled = true;
            ProgressPanel.Visibility = Visibility.Collapsed;
            Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateActions();
        }
    }

    private void Display(int? selectedIndex = null)
    {
        if (_document == null) return;
        var result = _document.Result;
        _syncing = true;
        try
        {
            PopulateColumns(LeftTable, true, result);
            PopulateColumns(RightTable, false, result);
        }
        finally { _syncing = false; }
        var issues = new List<string>();
        int duplicate = result.Rows.Count(r => r.DuplicateKey);
        int missing = result.Rows.Count(r => r.Kind == TableDiffKind.MissingKey);
        if (duplicate > 0) issues.Add($"重复主键 {duplicate:N0} 行，按出现顺序配对");
        if (missing > 0) issues.Add($"缺少主键 {missing:N0} 行");
        if (_document.SameFile) issues.Add("两侧为同一文件，已禁用复制");
        var absent = result.Columns.Where(c => c.HasDifferences)
            .Select(c => $"{(c.LeftIndex == null ? "左" : "右")}侧缺列 {c.Name}");
        issues.AddRange(absent);
        Warning.ToolTip = Warning.Text = string.Join("　", issues);
        Warning.Visibility = issues.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyFilter(selectedIndex);
    }

    private void PopulateColumns(DataGrid grid, bool left, TableDiffResult result)
    {
        grid.ItemsSource = null;
        grid.FrozenColumnCount = 0;
        grid.Columns.Clear();
        DataGridTextColumn Column(string caption, string path, double width, Style style) => new()
        {
            Header = caption,
            Width = new DataGridLength(width),
            Binding = new Binding(path) { TargetNullValue = "—", FallbackValue = "—", Mode = BindingMode.OneWay },
            CellStyle = style,
            ElementStyle = (Style)Resources["Field"]
        };
        grid.Columns.Add(Column(left ? "左行号" : "右行号",
            left ? "Pair.Left.SourceRowNumber" : "Pair.Right.SourceRowNumber", 66, (Style)Resources["ValueCell"]));
        grid.Columns.Add(Column("状态", "Label", 80, (Style)Resources["RowState"]));
        for (int i = 0; i < result.Columns.Count; i++)
        {
            var column = result.Columns[i];
            int? source = left ? column.LeftIndex : column.RightIndex;
            string prefix = !source.HasValue ? "缺列 · " : column.IsKey ? "◆ " : "";
            string cell = $"Pair.Cells[{i}]";
            string value = cell + (left ? ".LeftValue" : ".RightValue");
            var style = new Style(typeof(DataGridCell), (Style)Resources["ValueCell"]);
            void Highlight(string path, object? expected, string brush)
            {
                var trigger = new DataTrigger { Binding = new Binding(path), Value = expected };
                trigger.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension(brush)));
                style.Triggers.Add(trigger);
            }
            Highlight(cell + ".HasDifferences", true, left ? "LeftBackground" : "RightBackground");
            Highlight(cell + ".WithinTolerance", true, "SameBackground");
            Highlight(value, null, "PlaceholderBrush");
            grid.Columns.Add(Column(prefix + column.Name, value, 143, style));
        }
        grid.FrozenColumnCount = FixedColumns;
    }

    private void ApplyFilter(int? index)
    {
        if (_document == null) return;
        var result = _document.Result;
        var filter = (TableFilter)Filter.SelectedIndex;
        _rows = result.Rows.Select((r, i) => new TableLine(i, r)).Where(r => r.Matches(filter)).ToList();
        _syncing = true;
        try { LeftTable.ItemsSource = RightTable.ItemsSource = _rows; }
        finally { _syncing = false; }
        Empty.Text = "没有符合条件的记录";
        Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (index.HasValue && _rows.Count > 0)
            Select(_rows.FirstOrDefault(r => r.Index >= index.Value) ?? _rows[^1], _column);
        Status($"显示 {_rows.Count:N0} / {result.Rows.Count:N0} 行",
            $"差异 {result.Rows.Count(r => r.HasDifferences):N0} 行　结构差异 {result.Columns.Count(c => c.HasDifferences):N0} 列");
        UpdateActions();
    }

    private void UpdateActions()
    {
        var row = Selected?.Pair;
        bool writable = _document is { SameFile: false };
        ToLeft.IsEnabled = writable && !LeftReadOnly && row?.Right != null;
        ToRight.IsEnabled = writable && !RightReadOnly && row?.Left != null;
        var cell = row?.Cells.ElementAtOrDefault(_column);
        CellLeft.IsEnabled = ToLeft.IsEnabled && cell?.RightValue != null;
        CellRight.IsEnabled = ToRight.IsEnabled && cell?.LeftValue != null;
        SaveLeft.IsEnabled = !LeftReadOnly && _document?.LeftDirty == true;
        SaveRight.IsEnabled = !RightReadOnly && _document?.RightDirty == true;
        ExportButton.IsEnabled = _document != null;
        Dirty(_document is { LeftDirty: true } or { RightDirty: true });
    }

    private void SheetScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (_syncing || !IsLoaded || e.OriginalSource is not ScrollViewer from) return;
        var other = sender == LeftTable ? RightTable : LeftTable;
        // 两表共享行高与列宽，纵向使用相同记录索引，横向使用相同像素偏移。
        if (FindScrollViewer(other) is not { } to) return;
        if (e.VerticalChange != 0 && to.VerticalOffset != from.VerticalOffset)
            to.ScrollToVerticalOffset(from.VerticalOffset);
        if (e.HorizontalChange != 0 && to.HorizontalOffset != from.HorizontalOffset)
            to.ScrollToHorizontalOffset(from.HorizontalOffset);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }

    private void SelectionUpdated(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || !IsLoaded) return;
        _syncing = true;
        try
        {
            var table = (DataGrid)sender;
            (sender == LeftTable ? RightTable : LeftTable).SelectedItem = table.SelectedItem;
            _column = (table.CurrentColumn?.DisplayIndex ?? 0) - FixedColumns;
            UpdateActions();
        }
        finally { _syncing = false; }
    }

    private void CellUpdated(object? sender, EventArgs e)
    {
        if (_syncing || !IsLoaded || sender is not DataGrid table || !table.IsKeyboardFocusWithin) return;
        _column = (table.CurrentColumn?.DisplayIndex ?? 0) - FixedColumns;
        UpdateActions();
    }

    private void Select(TableLine row, int column)
    {
        _syncing = true;
        try
        {
            _column = column;
            foreach (var grid in new[] { LeftTable, RightTable })
            {
                grid.SelectedItem = row;
                if (column >= 0 && column + FixedColumns < grid.Columns.Count)
                {
                    var field = grid.Columns[column + FixedColumns];
                    grid.CurrentCell = new DataGridCellInfo(row, field);
                    grid.ScrollIntoView(row, field);
                }
                else grid.ScrollIntoView(row);
            }
        }
        finally { _syncing = false; }
        UpdateActions();
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_document != null) ApplyFilter(Selected?.Index);
    }
    private async void ApplyClick(object sender, RoutedEventArgs e) => await ReloadAsync();
    private async void OptionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await ReloadAsync(); }
    }
    private void CancelClick(object sender, RoutedEventArgs e) => _pending?.Cancel();
    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (_document != null) await GuardAsync(() => ExportAsync(_document.Result));
    }
    private async void SaveSessionClick(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        Session.TableOptions = Options();
        SaveSession();
        return Task.CompletedTask;
    });

    private async void CopyLeft(object sender, RoutedEventArgs e) => await Copy(CopyDirection.RightToLeft, null);
    private async void CopyRight(object sender, RoutedEventArgs e) => await Copy(CopyDirection.LeftToRight, null);
    private async void CopyCellLeft(object sender, RoutedEventArgs e) => await Copy(CopyDirection.RightToLeft, _column);
    private async void CopyCellRight(object sender, RoutedEventArgs e) => await Copy(CopyDirection.LeftToRight, _column);
    private Task Copy(CopyDirection direction, int? column) => GuardAsync(async () =>
    {
        if (_pending != null || _document is not { } doc || Selected is not { } row ||
            (direction == CopyDirection.LeftToRight ? RightReadOnly : LeftReadOnly)) return;
        if (row.Pair.Kind is TableDiffKind.DuplicateKey or TableDiffKind.MissingKey &&
            !Confirm("此行的主键重复或缺失。确定按当前行配对复制？")) return;
        BusySaving = true;
        try
        {
            await RunAsync("正在复制并重新比较…", async token =>
            {
                await Task.Run(() => doc.Copy(row.Index, column, direction, token), token);
                Display(row.Index);
            });
        }
        finally { BusySaving = false; }
    });

    private async void SaveSideClick(object sender, RoutedEventArgs e) => await GuardAsync(async () =>
    {
        if (BusySaving) return;
        BusySaving = true;
        try { await SaveSides(sender == SaveLeft, sender == SaveRight); }
        finally { BusySaving = false; }
    });
    public override Task<bool> SaveAsync() => SaveSides(true, true);
    private async Task<bool> SaveSides(bool left, bool right)
    {
        if (_pending != null) return false;
        if (_document is not { } doc) return true;
        left &= doc.LeftDirty;
        right &= doc.RightDirty;
        if (!left && !right) return true;
        if (left && LeftReadOnly || right && RightReadOnly) throw new IOException("不能写入只读侧。");
        if (Paths.HasPendingEdit)
        {
            var targets = new List<string?>();
            if (left) targets.Add(Session.LeftPath);
            if (right) targets.Add(Session.RightPath);
            if (!Confirm("路径栏有未应用的更改。确定保存到当前表格的原路径？\n" + string.Join("\n", targets)))
                return false;
        }
        // 从目录中双击单侧独有文件时，目标侧可能连上级目录都不存在。
        string? parent = (left ? doc.MissingParent(true) : null) ?? (right ? doc.MissingParent(false) : null);
        if (parent != null && !Confirm($"保存时需要新建目标目录，确定继续？\n{parent}")) return false;
        await RunAsync("正在保存表格…", async token =>
        {
            if (parent != null) await Task.Run(() => Directory.CreateDirectory(parent), token);
            if (left) await Task.Run(() => doc.SaveAsync(true, token), token);
            if (right) await Task.Run(() => doc.SaveAsync(false, token), token);
            Status(left && right ? "已保存左右表格" : left ? "已保存左侧表格" : "已保存右侧表格");
        });
        return !(left && doc.LeftDirty || right && doc.RightDirty);
    }

    public override void FindText()
    {
        SearchBar.Visibility = Visibility.Visible;
        Query.Focus();
        Query.SelectAll();
    }
    private void FindClick(object sender, RoutedEventArgs e) => FindText();
    private void CloseSearch(object sender, RoutedEventArgs e) { SearchBar.Visibility = Visibility.Collapsed; LeftTable.Focus(); }
    private void SearchNext(object sender, RoutedEventArgs e) => Jump(1, Query.Text);
    private void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Jump(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1, Query.Text);
        if (e.Key == Key.Escape) CloseSearch(sender, e);
    }
    public override void Navigate(int direction) => Jump(direction, null);
    private void Jump(int direction, string? search)
    {
        if (_pending != null) return;
        int index = Selected == null ? direction > 0 ? -1 : 0 : LeftTable.SelectedIndex;
        for (int i = 0; i < _rows.Count; i++)
        {
            index = (index + direction + _rows.Count) % _rows.Count;
            var row = _rows[index];
            int column = row.FindColumn(search);
            if (column < 0 && (!string.IsNullOrEmpty(search) || !row.Pair.HasDifferences)) continue;
            Select(row, column);
            return;
        }
        Status(string.IsNullOrEmpty(search) ? "没有可定位的差异" : "未找到匹配的单元格");
    }

    public override void Dispose()
    {
        _pending?.Cancel();
        base.Dispose();
    }
}
