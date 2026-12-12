using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace LocalCompare.Desktop.Controls;

public sealed class DiffMinimapControl : FrameworkElement
{
    private readonly DrawingGroup marks = new();
    private TextDiffResult? result;
    private int top, bottom;
    public event Action<int>? Jump;

    public DiffMinimapControl()
    {
        Cursor = Cursors.Hand;
        ClipToBounds = true;
        SizeChanged += (_, _) => RenderMarks();
        SetResourceReference(ThemeProperty, "AccentBrush");
    }

    // 主题切换时重新生成缩略图。平时滚动只移动视口框。
    private static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        "Theme", typeof(Brush), typeof(DiffMinimapControl), new PropertyMetadata(null,
            (control, _) => ((DiffMinimapControl)control).RenderMarks()));

    public void SetResult(TextDiffResult? value)
    {
        result = value;
        RenderMarks();
    }

    public void SetViewport(int start, int end)
    {
        if (top == start && bottom == end) return;
        top = start;
        bottom = end;
        InvalidateVisual();
    }

    private void RenderMarks()
    {
        InvalidateVisual();
        using var dc = marks.Open();
        if (result == null || ActualHeight < 1 || ActualWidth < 5) return;
        // 合并落在同一像素上的区块，绘图对象数只与可见高度相关。
        var pixels = new DiffKind[(int)Math.Ceiling(ActualHeight)];
        double unit = ActualHeight / Math.Max(1, result.Rows.Count);
        foreach (var block in result.Blocks)
        {
            int from = (int)(block.Rows.Start * unit);
            int end = Math.Min(pixels.Length, (int)Math.Ceiling(block.Rows.End * unit));
            for (int i = from; i < end; i++)
                if (pixels[i] == DiffKind.Equal || block.Kind != DiffKind.UnimportantDiff) pixels[i] = block.Kind;
        }
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == DiffKind.Equal) continue;
            int first = i;
            while (i + 1 < pixels.Length && pixels[i + 1] == pixels[first]) i++;
            string color = pixels[first] switch
            {
                DiffKind.Insert => "RightBrush", DiffKind.Delete => "LeftBrush",
                DiffKind.Modify => "DiffBrush", _ => "MutedBrush"
            };
            dc.DrawRectangle((Brush)FindResource(color), null, new Rect(3, first, ActualWidth - 5, i - first + 1));
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle((Brush)FindResource("PanelBrush"), null, new Rect(RenderSize));
        if (result == null || result.Rows.Count == 0 || ActualWidth <= 2 || ActualHeight <= 6) return;
        dc.DrawDrawing(marks);
        double unit = ActualHeight / result.Rows.Count;
        var frame = new Rect(1, Math.Min(ActualHeight - 5, top * unit + 1),
            ActualWidth - 2, Math.Max(4, (bottom - top + 1) * unit - 2));
        var brush = (Brush)FindResource("AccentBrush");
        dc.PushOpacity(.11);
        dc.DrawRectangle(brush, null, frame);
        dc.Pop();
        dc.DrawRectangle(null, new Pen(brush, 1.3), frame);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        JumpTo(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) JumpTo(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    private void JumpTo(double y)
    {
        if (result?.Rows.Count > 0 && ActualHeight > 0)
            Jump?.Invoke(Math.Clamp((int)(y * result.Rows.Count / ActualHeight), 0, result.Rows.Count - 1));
    }
}
