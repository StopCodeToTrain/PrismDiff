using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using LocalCompare.Desktop.Logic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LocalCompare.Desktop.Controls;

// 只绘制 AvalonEdit 当前可见的行，行号使用源文件坐标。
public sealed class TextPane : TextEditor
{
    private readonly NumberMargin numbers;
    private int selectedBlock = -1;
    private TextView View => TextArea.TextView;
    internal TextColumn Column { get; private set; } = new("", []);
    internal string InlineColor { get; set; } = "InlineLeftBrush";
    internal int TopIndex => View.VisualLinesValid && View.VisualLines.Count > 0
        ? View.VisualLines[0].FirstDocumentLine.LineNumber - 1 : 0;
    internal int BottomIndex => View.VisualLinesValid && View.VisualLines.Count > 0
        ? View.VisualLines[^1].LastDocumentLine.LineNumber - 1 : TopIndex;

    public TextPane()
    {
        IsReadOnly = true;
        FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        FontSize = 14;
        Padding = new Thickness(0);
        HorizontalScrollBarVisibility = ScrollBarVisibility.Visible;
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        SetResourceReference(LineNumbersForegroundProperty, "MutedBrush");
        TextArea.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        TextArea.LeftMargins.Add(numbers = new NumberMargin(this));
        View.BackgroundRenderers.Add(new RowBackground(this));
        View.LineTransformers.Add(new InlineColors(this));
        View.VisualLinesChanged += (_, _) => numbers.InvalidateVisual();
        View.ScrollOffsetChanged += (_, _) => numbers.InvalidateVisual();
    }

    internal void Present(TextColumn column, TextDocument? source = null)
    {
        Column = column;
        if (source == null) Document = new TextDocument(column.Content);
        else if (source != Document) Document = source;
        int largest = column.Lines.Length == 0 ? LineCount : column.Lines[^1].Row + 1;
        numbers.Width = Math.Max(48, 20 + largest.ToString().Length * 9);
        numbers.InvalidateVisual();
        View.Redraw();
    }

    internal void Highlight(int block)
    {
        if (selectedBlock == block) return;
        selectedBlock = block;
        View.InvalidateLayer(KnownLayer.Background);
        numbers.InvalidateVisual();
    }

    internal void JumpTo(int index)
    {
        int line = Math.Clamp(index + 1, 1, LineCount);
        TextArea.Caret.Line = line;
        ScrollToLine(line);
    }

    // 事件触发时外层 ScrollViewer 的偏移仍是上一帧的值。直接同步文本视图，
    // 使目标的滚动回调在同步锁释放前完成，避免下一帧反向跳回。
    internal void AlignWith(TextPane source, double? verticalOffset = null)
    {
        IScrollInfo target = View;
        target.SetHorizontalOffset(source.View.HorizontalOffset);
        target.SetVerticalOffset(Math.Max(0, verticalOffset ?? source.View.VerticalOffset));
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ForegroundProperty && numbers != null)
        {
            numbers.InvalidateVisual();
            View.Redraw();
        }
    }

    private Brush ColorFor(string key) => (Brush)FindResource(key);

    private sealed class RowBackground(TextPane pane) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView view, DrawingContext drawing)
        {
            if (!view.VisualLinesValid) return;
            foreach (var line in view.VisualLines)
            {
                int index = line.FirstDocumentLine.LineNumber - 1;
                if (index >= pane.Column.Lines.Length) continue;
                var row = pane.Column.Lines[index];
                var rect = new Rect(0, line.VisualTop - view.VerticalOffset, view.ActualWidth, line.Height);
                if (row.Background != null) drawing.DrawRectangle(pane.ColorFor(row.Background), null, rect);
                if (row.Block >= 0 && row.Block == pane.selectedBlock)
                {
                    drawing.PushOpacity(0.10);
                    drawing.DrawRectangle(pane.ColorFor("AccentBrush"), null, rect);
                    drawing.Pop();
                }
            }
        }
    }

    private sealed class InlineColors(TextPane pane) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.LineNumber > pane.Column.Lines.Length ||
                pane.Column.Lines[line.LineNumber - 1].Spans is not { Count: > 0 } spans) return;
            var brush = pane.ColorFor(pane.InlineColor);
            foreach (var span in spans)
                if (span.Start + span.Length <= line.Length)
                    ChangeLinePart(line.Offset + span.Start, line.Offset + span.Start + span.Length,
                        element => element.TextRunProperties.SetBackgroundBrush(brush));
        }
    }

    private sealed class NumberMargin(TextPane pane) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            var view = pane.View;
            if (!view.VisualLinesValid) return;
            dc.DrawRectangle(pane.ColorFor("PanelBrush"), null, new Rect(RenderSize));
            var typeface = new Typeface("Consolas");
            double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var line in view.VisualLines)
            {
                int index = line.FirstDocumentLine.LineNumber - 1;
                var row = index < pane.Column.Lines.Length ? pane.Column.Lines[index] : new(index, index + 1, -1, null);
                bool selected = row.Block >= 0 && row.Block == pane.selectedBlock;
                double y = line.VisualTop - view.VerticalOffset;
                if (selected) dc.DrawRectangle(pane.ColorFor("AccentBrush"), null, new Rect(0, y, 3, line.Height));
                if (row.Number == null) continue;
                var label = new FormattedText(row.Number.ToString()!, CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, 12, pane.ColorFor(selected ? "AccentBrush" : "MutedBrush"), scale);
                dc.DrawText(label, new Point(ActualWidth - label.Width - 9, y + (line.Height - label.Height) / 2));
            }
        }
    }
}
