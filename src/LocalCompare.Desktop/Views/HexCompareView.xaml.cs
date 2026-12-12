using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LocalCompare.Core;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Binary;

namespace LocalCompare.Desktop.Views;

public partial class HexCompareView : SessionView
{
    private readonly HexDiffEngine _engine = new();
    private HexDiffResult? _result;
    private MediaFile _left = null!, _right = null!;
    private CancellationTokenSource? _load, _page;
    private int _requested = -1;
    private long _requestedStart;
    private bool _updating;
    private string _stats = "";

    public HexCompareView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        WidthPicker.SelectedIndex = session.HexOptions.BytesPerRow == 32 ? 1 : 0;
    }

    public override Task RefreshAsync() => GuardAsync(async () =>
    {
        _load?.Cancel();
        _page?.Cancel();
        _result = null;
        _requested = -1;
        Next.IsEnabled = Previous.IsEnabled = Jump.IsEnabled = false;
        Summary.Visibility = Visibility.Collapsed;
        Counts.Text = Offset.Text = "";
        Viewport.Rows = [];
        Viewport.FocusOffset = -1;
        Viewport.InvalidateVisual();
        RowsBar.Maximum = PanBar.Value = 0;
        Empty.Visibility = Visibility.Visible;
        string? left = Session.LeftPath, right = Session.RightPath;
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            Empty.Text = "请选择左右文件";
            Status(Empty.Text);
            return;
        }
        Empty.Text = "正在比较字节并计算校验值…";
        Status(Empty.Text);
        using var operation = _load = new CancellationTokenSource();
        var token = operation.Token;
        try
        {
            var (a, b, result, count) = await Task.Run(async () =>
            {
                var (fileA, fileB) = MediaFile.Pair(left, right);
                // 单侧缺失时只借用现有文件读取和计算校验值，缺失侧绝不生成文件。
                var diff = await _engine.CompareAsync(fileA.Length.HasValue ? fileA.Path : fileB.Path,
                    fileB.Length.HasValue ? fileB.Path : fileA.Path, cancellationToken: token);
                fileA.CheckForChanges();
                fileB.CheckForChanges();
                if (!fileA.Length.HasValue || !fileB.Length.HasValue)
                {
                    long size = fileA.Length ?? fileB.Length!.Value;
                    diff = diff with
                    {
                        LeftLength = fileA.Length ?? 0, RightLength = fileB.Length ?? 0,
                        Blocks = size == 0 ? [] : [new HexDiffBlock(0, size)]
                    };
                }
                return (fileA, fileB, diff, diff.DifferentByteCount);
            }, token);
            token.ThrowIfCancellationRequested();
            _left = a;
            _right = b;
            _result = result with { Options = Session.HexOptions };
            bool both = a.Length.HasValue && b.Length.HasValue;
            LeftSize.Text = $"左侧   {a.Size}";
            RightSize.Text = $"右侧   {b.Size}";
            LeftMd5.Text = a.Length.HasValue ? result.LeftHashes.Md5 : "—";
            RightMd5.Text = b.Length.HasValue ? result.RightHashes.Md5 : "—";
            LeftSha.Text = a.Length.HasValue ? result.LeftHashes.Sha256 : "—";
            RightSha.Text = b.Length.HasValue ? result.RightHashes.Sha256 : "—";
            SetCheck(SizeCheck, "大小", both ? a.Length == b.Length : null);
            SetCheck(Md5Check, "MD5", both ? LeftMd5.Text == RightMd5.Text : null);
            SetCheck(ShaCheck, "SHA-256", both ? LeftSha.Text == RightSha.Text : null);
            Summary.Visibility = Visibility.Visible;
            Jump.IsEnabled = _result.RowCount > 0;
            Next.IsEnabled = Previous.IsEnabled = result.HasDifferences;
            Viewport.Digits = Math.Max(8, Math.Max(result.LeftLength, result.RightLength).ToString("X").Length);
            _stats = $"{result.Blocks.Count:N0} 个差异块   {count:N0} 个差异字节";
            Counts.Text = !both ? "单侧缺失   " + _stats : _stats;
            Empty.Text = both ? "两个文件均为空" : "现有文件为空";
            Empty.Visibility = _result.RowCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            Status(!both ? "单侧文件缺失" : result.HasDifferences ? "比较完成" : "字节完全一致", _stats);
            Resize(0);
            Remember();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch
        {
            Empty.Text = "无法读取文件，请检查路径";
            throw;
        }
        finally
        {
            if (ReferenceEquals(_load, operation)) _load = null;
        }
    });

    private static void SetCheck(TextBlock label, string name, bool? same)
    {
        label.Text = name + (same switch { true => " 相同", false => " 不同", _ => " —" });
        label.SetResourceReference(ForegroundProperty, same switch { true => "SameBrush", false => "DiffBrush", _ => "MutedBrush" });
    }

    private void WidthChanged(object sender, SelectionChangedEventArgs e)
    {
        int width = WidthPicker.SelectedIndex == 1 ? 32 : 16;
        Session.HexOptions = new HexCompareOptions { BytesPerRow = width };
        long offset = Viewport.FirstRow * Viewport.Columns;
        Viewport.Columns = width;
        if (_result == null) return;
        _page?.Cancel();
        _requested = -1;
        Viewport.Rows = [];
        _result = _result with { Options = Session.HexOptions };
        Resize(offset / width);
        PanBar.Value = Viewport.FocusOffset >= 0 ? Viewport.Reveal(Viewport.FocusOffset) : 0;
    }

    private void ViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        LeftSha.FontSize = RightSha.FontSize = Math.Clamp((ActualWidth / 2 - 90) / 35.2, 10.5, 12);
        Resize(Viewport.FirstRow);
    }

    private void Resize(long first)
    {
        if (_result == null) return;
        _updating = true;
        RowsBar.ViewportSize = RowsBar.LargeChange = Viewport.VisibleRows;
        RowsBar.Maximum = Math.Max(0, _result.RowCount - Viewport.VisibleRows);
        RowsBar.Value = Math.Min(first, RowsBar.Maximum);
        PanBar.ViewportSize = PanBar.LargeChange = Viewport.PaneWidth;
        PanBar.SmallChange = 22;
        PanBar.Maximum = Math.Max(0, Viewport.ContentWidth - Viewport.PaneWidth);
        PanBar.Visibility = PanBar.Maximum > 0 ? Visibility.Visible : Visibility.Collapsed;
        _updating = false;
        ShowRows();
    }

    private void RowsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating) ShowRows();
    }

    private void ShowRows()
    {
        if (_result is not { } result || result.RowCount == 0) return;
        long first = Viewport.FirstRow = (long)Math.Round(RowsBar.Value);
        long end = Math.Min(result.RowCount, first + Viewport.VisibleRows + 1);
        Viewport.InvalidateVisual();
        if (!Offset.IsKeyboardFocused)
            Offset.Text = (OffsetVisible() ? Viewport.FocusOffset : first * Viewport.Columns).ToString("X");
        if (first >= Viewport.PageStart && end <= Viewport.PageStart + Viewport.Rows.Count)
        {
            _page?.Cancel();
            _requested = -1;
            return;
        }
        if (first >= _requestedStart && end <= _requestedStart + _requested) return;

        // 预读取上下各一屏，拖动滚动条时只接收最新请求的结果。
        long start = Math.Max(0, first - Viewport.VisibleRows);
        int count = (int)Math.Min(result.RowCount - start, Math.Min(32768, Viewport.VisibleRows * 3 + 2));
        _page?.Cancel();
        _requestedStart = start;
        _requested = count;
        _ = ReadPageAsync(result, start, count);
    }

    private async Task ReadPageAsync(HexDiffResult result, long start, int count)
    {
        using var request = _page = new CancellationTokenSource();
        var token = request.Token;
        var (a, b) = (_left, _right);
        try
        {
            var rows = await Task.Run(async () =>
            {
                var page = await _engine.ReadPageAsync(result, start, count, token);
                a.CheckForChanges();
                b.CheckForChanges();
                if (a.Length.HasValue && b.Length.HasValue) return page;
                return page.Select(row => row with
                {
                    LeftHex = a.Length.HasValue ? row.LeftHex : "",
                    LeftAscii = a.Length.HasValue ? row.LeftAscii : "",
                    RightHex = b.Length.HasValue ? row.RightHex : "",
                    RightAscii = b.Length.HasValue ? row.RightAscii : "",
                    DifferenceOffsets = Enumerable.Range(0, row.LeftAscii.Length).Select(i => row.Offset + i).ToArray()
                }).ToArray();
            }, token);
            token.ThrowIfCancellationRequested();
            Viewport.PageStart = start;
            Viewport.Rows = rows;
            Empty.Visibility = Visibility.Collapsed;
            Viewport.InvalidateVisual();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Viewport.Rows = [];
            Viewport.InvalidateVisual();
            Empty.Text = "页面读取失败，请按 F5 重新比较";
            Empty.Visibility = Visibility.Visible;
            Status(error.Message);
        }
        finally
        {
            if (ReferenceEquals(_page, request))
            {
                _page = null;
                _requested = -1;
            }
        }
    }

    private bool OffsetVisible() => Viewport.FocusOffset >= 0 &&
        Viewport.FocusOffset / Viewport.Columns >= Viewport.FirstRow &&
        Viewport.FocusOffset / Viewport.Columns < Viewport.FirstRow + Viewport.VisibleRows;

    public override void Navigate(int direction)
    {
        if (_result is not { HasDifferences: true } diff) return;
        long from = OffsetVisible() ? Viewport.FocusOffset : Viewport.FirstRow * Viewport.Columns - (direction > 0 ? 1 : 0);
        int index = HexNavigation.FindBlock(diff.Blocks, from, direction);
        var block = diff.Blocks[index];
        MoveTo(block.Offset);
        Status($"差异块 {index + 1:N0} / {diff.Blocks.Count:N0}    0x{block.Offset:X}    {block.Length:N0} 字节", _stats);
    }

    private void MoveTo(long offset)
    {
        Viewport.Focus();
        Viewport.FocusOffset = offset;
        RowsBar.Value = Math.Max(0, offset / Viewport.Columns - Viewport.VisibleRows / 3);
        PanBar.Value = Viewport.Reveal(offset);
        Offset.Text = offset.ToString("X");
        Viewport.InvalidateVisual();
    }

    private void JumpOffset(object sender, RoutedEventArgs e)
    {
        if (_result is null || _result.RowCount == 0) return;
        long length = Math.Max(_result.LeftLength, _result.RightLength);
        if (HexNavigation.TryParseOffset(Offset.Text, length, out long offset))
        {
            MoveTo(offset);
            Status($"字节偏移 0x{offset:X}", _stats);
        }
        else
        {
            Status($"请输入 0 至 {(length - 1):X} 范围内的十六进制偏移", _stats);
            Offset.Focus();
            Offset.SelectAll();
        }
    }

    private void GoPrevious(object sender, RoutedEventArgs e) => Navigate(-1);
    private void GoNext(object sender, RoutedEventArgs e) => Navigate(1);
    private void FocusViewport(object sender, MouseButtonEventArgs e) => Viewport.Focus();
    private void OffsetKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        JumpOffset(sender, e);
    }

    private void PanChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        Viewport.Pan = e.NewValue;
        Viewport.InvalidateVisual();
    }

    private void ViewportWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) PanBar.Value -= e.Delta / 2.0;
        else RowsBar.Value -= e.Delta / 40.0;
        e.Handled = true;
    }

    private void ViewportKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up: RowsBar.Value--; break;
            case Key.Down: RowsBar.Value++; break;
            case Key.PageUp: RowsBar.Value -= Viewport.VisibleRows; break;
            case Key.PageDown: RowsBar.Value += Viewport.VisibleRows; break;
            case Key.Home: RowsBar.Value = 0; break;
            case Key.End: RowsBar.Value = RowsBar.Maximum; break;
            case Key.Left: PanBar.Value -= PanBar.SmallChange; break;
            case Key.Right: PanBar.Value += PanBar.SmallChange; break;
            default: return;
        }
        e.Handled = true;
    }

    public override void FindText() { Offset.Focus(); Offset.SelectAll(); }
    public override void Dispose()
    {
        _load?.Cancel();
        _page?.Cancel();
        base.Dispose();
    }
}
