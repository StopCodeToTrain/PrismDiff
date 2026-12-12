using ICSharpCode.AvalonEdit.Document;
using LocalCompare.Desktop.Controls;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace LocalCompare.Desktop.Views;

public partial class TextCompareView : SessionView
{
    private sealed class Side(TextPane pane, bool readOnly)
    {
        public TextPane Pane { get; } = pane;
        public bool ReadOnly { get; set; } = readOnly;
        public TextDocument Source { get; } = new();
        public bool Modified => !Source.UndoStack.IsOriginalFile;
        public TextFileFormat Format { get; set; } = TextFiles.Default;
        public FileVersion? Version { get; set; }
        public void Load((TextFile File, FileVersion? Version) value)
        {
            Format = value.File.Format;
            Version = value.Version;
            Source.Text = value.File.Text;
            Source.UndoStack.ClearAll();
            Source.UndoStack.MarkAsOriginalFile();
        }
    }

    private readonly Side left, right;
    private Side active;
    private TextLayout? layout;
    private CancellationTokenSource reading = new(), calculating = new();
    private bool ready, presenting, syncing, saving;
    private int currentRow = -1, currentBlock = -1;

    public TextCompareView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        active = left = new(LeftEditor, LeftReadOnly);
        right = new(RightEditor, RightReadOnly);
        RightEditor.InlineColor = "InlineRightBrush";
        var options = session.TextOptions;
        Algorithm.SelectedIndex = (int)options.Algorithm;
        Filter.SelectedIndex = (int)options.DisplayFilter;
        Spaces.IsChecked = options.IgnoreWhitespace;
        Trim.IsChecked = options.IgnoreLeadingTrailingWhitespace;
        Trim.IsEnabled = !options.IgnoreWhitespace;
        Case.IsChecked = options.IgnoreCase;
        Endings.IsChecked = options.IgnoreLineEndings;
        Blanks.IsChecked = options.IgnoreBlankLines;
        Editing.IsEnabled = !left.ReadOnly || !right.ReadOnly;
        Connect(left, right);
        Connect(right, left);
        Minimap.Jump += Go;
        FindBar.Found += pane =>
        {
            active = pane == LeftEditor ? left : right;
            SelectFromCaret(active);
        };
        UpdateActions();
    }

    private void Connect(Side side, Side other)
    {
        var pane = side.Pane;
        pane.GotKeyboardFocus += (_, _) => { active = side; UpdateActions(); };
        pane.TextArea.Caret.PositionChanged += (_, _) => SelectFromCaret(side);
        pane.PreviewMouseLeftButtonUp += (_, _) => SelectFromCaret(side);
        pane.MouseDoubleClick += (_, _) =>
        {
            if (!side.ReadOnly && ready && !saving && Editing.IsChecked == false)
            {
                Editing.IsChecked = true;
                UpdateEditMode();
            }
        };
        var view = pane.TextArea.TextView;
        view.ScrollOffsetChanged += (_, _) => Synchronize(side, other);
        view.VisualLinesChanged += (_, _) => { if (side == active) UpdateViewport(pane); };
        side.Source.TextChanged += async (_, _) =>
        {
            if (ready && !presenting) await RecalculateAsync(delay: true);
        };
        side.Source.UndoStack.PropertyChanged += (_, _) =>
        {
            if (ready && !presenting) UpdateActions();
        };
    }

    public override async Task RefreshAsync()
    {
        if (saving) return;
        reading.Cancel();
        reading.Dispose();
        reading = new();
        var token = reading.Token;
        calculating.Cancel();
        ready = false;
        left.ReadOnly = LeftReadOnly;
        right.ReadOnly = RightReadOnly;
        layout = null;
        currentRow = currentBlock = -1;
        LeftEditor.Present(new("", []));
        RightEditor.Present(new("", []));
        Minimap.SetResult(null);
        LeftDetail.Inlines.Clear();
        RightDetail.Inlines.Clear();
        Position.Text = Metadata.Text = "";
        UpdateActions();
        Status("正在读取文本…");
        await GuardAsync(async () =>
        {
            bool missing = Session.ParentSessionId != null;
            var a = await TextFiles.ReadAsync(Session.LeftPath, missing, token);
            var b = await TextFiles.ReadAsync(Session.RightPath, missing, token);
            token.ThrowIfCancellationRequested();
            left.Load(a);
            right.Load(b);
            Editing.IsChecked = (!left.ReadOnly || !right.ReadOnly) && (a.Version == null || b.Version == null);
            ready = true;
            UpdateActions();
            await RecalculateAsync();
            if (!token.IsCancellationRequested && layout != null && (a.Version != null || b.Version != null))
                Remember();
        });
    }

    private async Task RecalculateAsync(bool delay = false, int? target = null)
    {
        calculating.Cancel();
        calculating.Dispose();
        calculating = new();
        var token = calculating.Token;
        layout = null;
        UpdateActions();
        Status("正在比较文本…");
        await GuardAsync(async () =>
        {
            if (delay) await Task.Delay(250, token);
            string a = left.Source.Text, b = right.Source.Text;
            var af = left.Format;
            var bf = right.Format;
            bool editing = Editing.IsChecked == true;
            var options = Session.TextOptions;
            var next = await Task.Run(() => TextLayout.Build(a, b, af, bf, options, editing, token), token);
            token.ThrowIfCancellationRequested();
            int oldRow = currentRow;
            double offset = active.Pane.VerticalOffset;
            presenting = true;
            try
            {
                layout = next;
                LeftEditor.Present(next.Left, editing ? left.Source : null);
                RightEditor.Present(next.Right, editing ? right.Source : null);
                Minimap.SetResult(next.Result);
                var result = next.Result;
                var stats = $"重要差异 {result.ImportantDifferenceCount}   次要差异 {result.UnimportantDifferenceCount}";
                Metadata.Text = string.Join("   ", new[]
                {
                    result.HasEncodingDifference ? "编码不同" : null,
                    result.IsApproximate ? "近似对齐" : null,
                    result.UnimportantDifferenceCount > 0 ? $"次要差异 {result.UnimportantDifferenceCount}" : null
                }.Where(value => value != null));
                Status(result.Blocks.Count == 0 ? result.HasEncodingDifference ? "文本相同，编码不同" : "文本相同" :
                    result.HasDifferences ? "比较完成" : "仅次要差异", stats);
                if (!editing)
                {
                    LeftEditor.ScrollToVerticalOffset(offset);
                    RightEditor.ScrollToVerticalOffset(offset);
                }
            }
            finally { presenting = false; }
            UpdateActions();
            if (target != null) Go(target.Value);
            else if (editing) SelectFromCaret(active);
            else if (oldRow >= 0 && next.Left.Lines.Length > 0)
                SelectRow(next.Left.Lines[next.Left.Find(oldRow)].Row);
            else if (next.Left.Lines.Length > 0)
                Go(next.Result.Blocks.FirstOrDefault()?.Rows.Start ?? 0);
            else SelectRow(-1);
            UpdateViewport(active.Pane);
        });
    }

    private async void OptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        Trim.IsEnabled = Spaces.IsChecked != true;
        Session.TextOptions = Session.TextOptions with
        {
            Algorithm = (DiffAlgorithm)Algorithm.SelectedIndex, DisplayFilter = (DisplayFilter)Filter.SelectedIndex,
            IgnoreWhitespace = Spaces.IsChecked == true, IgnoreLeadingTrailingWhitespace = Trim.IsChecked == true,
            IgnoreCase = Case.IsChecked == true, IgnoreLineEndings = Endings.IsChecked == true,
            IgnoreBlankLines = Blanks.IsChecked == true
        };
        await RecalculateAsync(target: sender == Filter ? Math.Max(0, currentRow) : null);
    }

    private void ToggleEdit(object sender, RoutedEventArgs e) => UpdateEditMode();

    private async void UpdateEditMode()
    {
        if (!ready) return;
        int column = active.Pane.TextArea.Caret.Column;
        await RecalculateAsync(target: Math.Max(0, currentRow));
        active.Pane.TextArea.Caret.Column = column;
        active.Pane.Focus();
    }

    private void Synchronize(Side from, Side to)
    {
        if (syncing || presenting || !ready) return;
        syncing = true;
        try
        {
            var source = from.Pane;
            var dest = to.Pane;
            double y = source.TextArea.TextView.VerticalOffset;
            if (layout?.Editing == true && source.Column.Lines.Length > 0 && dest.Column.Lines.Length > 0)
            {
                var sv = source.TextArea.TextView;
                var dv = dest.TextArea.TextView;
                int index = Math.Clamp(sv.GetDocumentLineByVisualTop(y).LineNumber - 1, 0, source.Column.Lines.Length - 1);
                int match = dest.Column.Find(source.Column.Lines[index].Row);
                y += dv.GetVisualTopByDocumentLine(match + 1) - sv.GetVisualTopByDocumentLine(index + 1);
            }
            dest.AlignWith(source, y);
            UpdateViewport(source);
        }
        finally { syncing = false; }
    }

    private void UpdateViewport(TextPane pane)
    {
        if (presenting || layout == null) return;
        var lines = pane.Column.Lines;
        if (lines.Length != 0)
            Minimap.SetViewport(lines[Math.Min(pane.TopIndex, lines.Length - 1)].Row,
                lines[Math.Min(pane.BottomIndex, lines.Length - 1)].Row);
    }

    private void SelectFromCaret(Side side)
    {
        if (presenting || layout == null || side != active) return;
        int index = side.Pane.TextArea.Caret.Line - 1;
        var rows = side.Pane.Column.Lines;
        SelectRow(index < rows.Length ? rows[index].Row : -1);
    }

    private void SelectRow(int row)
    {
        if (layout == null) return;
        var result = layout.Result;
        currentRow = row;
        var item = row >= 0 ? result.Rows[row] : default;
        currentBlock = row < 0 ? -1 : item.BlockId;
        LeftEditor.Highlight(currentBlock);
        RightEditor.Highlight(currentBlock);
        Position.Text = currentBlock < 0 ? $"共 {result.Blocks.Count} 处差异" :
            $"第 {currentBlock + 1}/{result.Blocks.Count} 处差异";
        LeftDetail.Inlines.Clear();
        RightDetail.Inlines.Clear();
        if (row >= 0)
        {
            Detail(LeftDetail, item.LeftRaw, item.LeftSpans, "InlineLeftBrush");
            Detail(RightDetail, item.RightRaw, item.RightSpans, "InlineRightBrush");
        }
        UpdateActions();
    }

    private static void Detail(TextBlock label, string? raw, IReadOnlyList<InlineSpan> spans, string color)
    {
        if (raw == null) return;
        string text = TextLines.Content(raw);
        int start = 0;
        foreach (var span in spans)
        {
            label.Inlines.Add(new Run(text[start..span.Start]));
            var highlight = new Run(text.Substring(span.Start, span.Length));
            highlight.SetResourceReference(TextElement.BackgroundProperty, color);
            label.Inlines.Add(highlight);
            start = span.Start + span.Length;
        }
        label.Inlines.Add(new Run(text[start..]));
        var ending = new Run(TextLines.Ending(raw) switch
        {
            "\r\n" => "  CRLF", "\r" => "  CR", "\n" => "  LF", _ => "  末行无换行"
        });
        ending.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        label.Inlines.Add(ending);
    }

    private void Go(int row)
    {
        if (layout == null || layout.Result.Rows.Count == 0) return;
        row = Math.Clamp(row, 0, layout.Result.Rows.Count - 1);
        if (!layout.Editing)
        {
            if (layout.Left.Lines.Length == 0) return;
            row = layout.Left.Lines[layout.Left.Find(row)].Row;
        }
        presenting = true;
        try
        {
            LeftEditor.JumpTo(layout.Left.Find(row));
            RightEditor.JumpTo(layout.Right.Find(row));
            SelectRow(row);
        }
        finally { presenting = false; }
        UpdateViewport(active.Pane);
    }

    public override void Navigate(int direction)
    {
        if (layout == null || layout.Result.Blocks.Count == 0) return;
        var blocks = layout.Result.Blocks;
        var block = direction > 0 ? blocks.FirstOrDefault(b => b.Rows.Start > currentRow) ?? blocks[0] :
            blocks.LastOrDefault(b => b.Rows.End <= currentRow) ?? blocks[^1];
        if (!layout.Editing && Filter.SelectedIndex == (int)DisplayFilter.IdenticalOnly)
        {
            currentRow = block.Rows.Start;
            Filter.SelectedIndex = (int)DisplayFilter.All;
            return;
        }
        Go(block.Rows.Start);
    }

    private void Copy(CopyDirection direction, bool all = false, bool line = false)
    {
        if (layout == null || saving || (!all && currentBlock < 0)) return;
        var to = direction == CopyDirection.LeftToRight ? right : left;
        if (to.ReadOnly) return;
        var result = layout.Result;
        if (all && !Confirm("将左侧全文复制到右侧？可撤销，保存后才会写入文件。")) return;
        var content = all ? result.CopyAll(direction) : line ? result.CopyLine(currentRow, direction) :
            result.CopyBlock(currentBlock, direction);
        active = to;
        Replace(to.Source, string.Concat(content));
    }

    // 仅记录实际变化的范围，避免每次采纳都把整个文件压入撤销栈。
    private static void Replace(TextDocument document, string text)
    {
        var old = document.Text;
        int start = 0, end = 0, length = Math.Min(old.Length, text.Length);
        while (start < length && old[start] == text[start]) start++;
        while (end < length - start && old[^(end + 1)] == text[^(end + 1)]) end++;
        if (old.Length != text.Length || start != length)
            document.Replace(start, old.Length - start - end, text.Substring(start, text.Length - start - end));
    }

    private void UpdateActions()
    {
        bool enabled = ready && !saving;
        bool canCopy = enabled && layout != null && currentBlock >= 0;
        LeftEditor.IsReadOnly = !enabled || left.ReadOnly || LeftEditor.Document != left.Source;
        RightEditor.IsReadOnly = !enabled || right.ReadOnly || RightEditor.Document != right.Source;
        CopyLeft.IsEnabled = canCopy && !left.ReadOnly;
        CopyRight.IsEnabled = canCopy && !right.ReadOnly;
        CopyAll.IsEnabled = enabled && !right.ReadOnly && layout?.Result.Blocks.Count > 0;
        UndoButton.IsEnabled = enabled && active.Source.UndoStack.CanUndo;
        RedoButton.IsEnabled = enabled && active.Source.UndoStack.CanRedo;
        SaveLeft.IsEnabled = enabled && !left.ReadOnly && (left.Modified || left.Version == null);
        SaveRight.IsEnabled = enabled && !right.ReadOnly && (right.Modified || right.Version == null);
        ExportButton.IsEnabled = layout != null;
        Filter.IsEnabled = Editing.IsChecked != true;
        Editing.IsEnabled = enabled && (!left.ReadOnly || !right.ReadOnly);
        LeftName.Text = Caption(Session.LeftTitle ?? "左侧", left);
        RightName.Text = Caption(Session.RightTitle ?? "右侧", right);
        bool dirty = ready && (left.Modified || right.Modified);
        if (dirty != Session.HasUnsavedChanges) Dirty(dirty);

        static string Caption(string title, Side side) =>
            title + (side.Modified ? " *" : "") + (side.ReadOnly ? "  只读" : "") + "     " + TextFiles.Describe(side.Format);
    }

    public override async Task<bool> SaveAsync()
    {
        if (!ready || saving) return false;
        if (left.Modified && !await SaveSideAsync(left)) return false;
        if (right.Modified && !await SaveSideAsync(right)) return false;
        return true;
    }

    private async Task<bool> SaveSideAsync(Side side)
    {
        if (!ready || saving || side.ReadOnly) return false;
        bool success = false;
        string? path = side == left ? Session.LeftPath : Session.RightPath;
        if (Paths.HasPendingEdit && !Confirm("路径栏有尚未应用的修改。仍按原路径保存吗？\n" +
            (path ?? "当前没有原路径，将另选文件。"))) return false;
        if (string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog { Filter = "文本文件|*.txt|所有文件|*.*" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return false;
            path = dialog.FileName;
        }
        saving = true;
        bool previousBusy = BusySaving;
        BusySaving = true;
        Paths.IsEnabled = false;
        UpdateActions();
        try
        {
            await GuardAsync(async () =>
            {
                var token = reading.Token;
                var opposite = side == left ? right : left;
                if (Workspace.SamePath(path, side == left ? Session.RightPath : Session.LeftPath) &&
                    (opposite.ReadOnly || opposite.Modified || side.Version == null))
                    throw new IOException("两侧指向同一文件，无法覆盖另一侧的只读或未保存内容。");
                var expected = (side == left ? Session.LeftPath : Session.RightPath) == path
                    ? side.Version : FileVersion.Capture(path);
                var text = side.Source.Text;
                var format = side.Format;
                if (Session.ParentSessionId != null && expected == null &&
                    Path.GetDirectoryName(path) is { } parent && !Directory.Exists(parent))
                {
                    if (!Confirm($"保存时需要新建目标目录，确定继续？\n{parent}")) return;
                    Directory.CreateDirectory(parent);
                }
                await Task.Run(() => SafeFileWriter.WriteIfUnchangedAsync(path, text, format, expected, token), token);
                side.Version = FileVersion.Capture(path);
                if (side == left) Session.LeftPath = path;
                else Session.RightPath = path;
                Paths.Sync();
                string saved = SafeFileWriter.ApplyLineEndings(text, format);
                Replace(side.Source, saved);
                side.Source.UndoStack.MarkAsOriginalFile();
                if (format.LineEndings == LineEndingKind.None)
                    side.Format = format with { LineEndings = EncodingDetector.DetectLineEndings(saved) };
                success = true;
                Remember();
                Status($"已保存 {path}");
            });
        }
        finally
        {
            saving = false;
            BusySaving = previousBusy;
            Paths.IsEnabled = true;
            UpdateActions();
        }
        return success;
    }

    public override void FindText()
    {
        if (active == left) FindBar.Open((LeftEditor, "左侧"), (RightEditor, "右侧"));
        else FindBar.Open((RightEditor, "右侧"), (LeftEditor, "左侧"));
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers != ModifierKeys.Control && Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift))
            || Keyboard.FocusedElement is TextBox) return;
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.N: Navigate(1); break;
            case Key.P: Navigate(-1); break;
            case Key.R: Copy(CopyDirection.LeftToRight, line: shift); break;
            case Key.L: Copy(CopyDirection.RightToLeft, line: shift); break;
            case Key.Z when !shift: Undo(sender, e); break;
            case Key.Z or Key.Y: Redo(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Previous(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next(object sender, RoutedEventArgs e) => Navigate(1);
    private void Undo(object sender, RoutedEventArgs e) { if (UndoButton.IsEnabled) active.Source.UndoStack.Undo(); }
    private void Redo(object sender, RoutedEventArgs e) { if (RedoButton.IsEnabled) active.Source.UndoStack.Redo(); }
    private void CopyToRight(object sender, RoutedEventArgs e) => Copy(CopyDirection.LeftToRight);
    private void CopyToLeft(object sender, RoutedEventArgs e) => Copy(CopyDirection.RightToLeft);
    private void CopyEverything(object sender, RoutedEventArgs e) => Copy(CopyDirection.LeftToRight, all: true);
    private void OpenFind(object sender, RoutedEventArgs e) => FindText();
    private async void SaveLeft_Click(object sender, RoutedEventArgs e) => await SaveSideAsync(left);
    private async void SaveRight_Click(object sender, RoutedEventArgs e) => await SaveSideAsync(right);
    private async void Export(object sender, RoutedEventArgs e) { if (layout != null) await ExportAsync(layout.Result); }
    private void SaveCurrentSession(object sender, RoutedEventArgs e) => SaveSession();

    public override void Dispose()
    {
        reading.Cancel();
        calculating.Cancel();
        reading.Dispose();
        calculating.Dispose();
        base.Dispose();
    }
}
