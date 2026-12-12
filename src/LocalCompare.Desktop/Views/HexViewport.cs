using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LocalCompare.Core;

namespace LocalCompare.Desktop.Views;

/// <summary>左右两栏共用一个可视行范围。每帧仅绘制屏幕内的文本，不为每个字节创建控件。</summary>
public sealed class HexViewport : Control
{
    private const int Header = 30, Row = 23;
    private static readonly Typeface Mono = new("Consolas");
    internal int Columns { get; set; } = 16;
    internal int Digits { get; set; } = 8;
    internal long FirstRow { get; set; }
    internal long PageStart { get; set; }
    internal IReadOnlyList<HexRow> Rows { get; set; } = [];
    internal long FocusOffset { get; set; } = -1;
    internal double Pan { get; set; }
    internal int VisibleRows => Math.Max(1, (int)((ActualHeight - Header) / Row));
    private double Cell => Format("0", Foreground).WidthIncludingTrailingWhitespace;
    private double Gutter => 18 + Digits * Cell;
    // 偏移和 ASCII 固定在两端，窄窗口与 32 字节模式仅滚动中间的十六进制列。
    internal double PaneWidth => Math.Max(0, ActualWidth / 2 - Gutter - Columns * Cell - 16);
    internal double ContentWidth => (Columns * 3 - 1) * Cell + 16;

    internal double Reveal(long offset)
    {
        double x = offset % Columns * 3 * Cell + 8;
        if (x < Pan) return Math.Max(0, x - Cell);
        if (x + Cell * 3 > Pan + PaneWidth) return x + Cell * 3 - PaneWidth;
        return Pan;
    }

    private Brush ColorFor(string key) => TryFindResource(key) as Brush ?? Foreground;

    private FormattedText Format(string value, Brush brush) => new(value, CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight, Mono, 13, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ForegroundProperty || e.Property == BackgroundProperty) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double half = ActualWidth / 2, cell = Cell, gutter = Gutter;
        double width = Math.Min(PaneWidth, ContentWidth);
        if (width <= 0) return;
        Brush muted = ColorFor("MutedBrush"), border = ColorFor("BorderBrush");
        dc.DrawRectangle(Background, null, new Rect(RenderSize));
        dc.DrawRectangle(ColorFor("PanelBrush"), null, new Rect(0, 0, ActualWidth, Header));
        string labels = string.Join(" ", Enumerable.Range(0, Columns).Select(i => i.ToString("X2")));
        for (int side = 0; side < 2; side++)
        {
            double start = side * half;
            double x = start + gutter + 8 - Pan, ascii = start + gutter + width + 8;
            Brush highlight = ColorFor(side == 0 ? "InlineLeftBrush" : "InlineRightBrush");
            dc.DrawText(Format("偏移", muted), new Point(start + 8, 7));
            dc.DrawRectangle(border, null, new Rect(start + gutter - 1, 0, 1, ActualHeight));
            dc.DrawRectangle(border, null, new Rect(ascii - 8, 0, 1, ActualHeight));
            var clip = new RectangleGeometry(new Rect(start + gutter, 0, width, ActualHeight));
            dc.PushClip(clip);
            dc.DrawText(Format(labels, muted), new Point(x, 7));
            dc.Pop();
            dc.DrawText(Format("ASCII", muted), new Point(ascii, 7));

            for (int i = 0; i <= VisibleRows; i++)
            {
                long index = FirstRow + i - PageStart;
                if (index < 0 || index >= Rows.Count) continue;
                HexRow row = Rows[(int)index];
                double y = Header + Row * i;
                int count = Math.Max(row.LeftAscii.Length, row.RightAscii.Length);
                bool focused = FocusOffset >= row.Offset && FocusOffset - row.Offset < count;
                if (focused)
                    dc.DrawRectangle(ColorFor("SelectedBrush"), null, new Rect(start, y, half, Row));
                dc.DrawText(Format(row.Offset.ToString($"X{Digits}"), focused ? Foreground : muted), new Point(start + 8, y + 4));
                string hex = side == 0 ? row.LeftHex : row.RightHex;
                string chars = side == 0 ? row.LeftAscii : row.RightAscii;
                if (chars.Length < count)
                {
                    if (hex.Length > 0) hex += " ";
                    hex += string.Join(" ", Enumerable.Repeat("--", count - chars.Length));
                    chars = chars.PadRight(count, '·');
                }
                var pen = focused ? new Pen(ColorFor("AccentBrush"), 1.5) : null;
                int active = focused ? (int)(FocusOffset - row.Offset) : -1;
                foreach (long offset in row.DifferenceOffsets)
                {
                    int pos = (int)(offset - row.Offset);
                    dc.DrawRectangle(highlight, null, new Rect(ascii + pos * cell, y + 1, cell, Row - 2));
                }
                if (focused) dc.DrawRectangle(null, pen, new Rect(ascii + active * cell, y + 1, cell, Row - 2));
                dc.DrawText(Format(chars, Foreground), new Point(ascii, y + 4));

                dc.PushClip(clip);
                foreach (long offset in row.DifferenceOffsets)
                {
                    int pos = (int)(offset - row.Offset);
                    dc.DrawRectangle(highlight, null, new Rect(x + (pos * 3 - 0.4) * cell, y + 1, 2.8 * cell, Row - 2));
                }
                if (focused)
                    dc.DrawRectangle(null, pen, new Rect(x + (active * 3 - 0.4) * cell, y + 1, 2.8 * cell, Row - 2));
                dc.DrawText(Format(hex, Foreground), new Point(x, y + 4));
                dc.Pop();
            }
        }
        dc.DrawRectangle(border, null, new Rect(half - 1, 0, 2, ActualHeight));
        dc.DrawRectangle(border, null, new Rect(0, Header - 1, ActualWidth, 1));
    }
}
