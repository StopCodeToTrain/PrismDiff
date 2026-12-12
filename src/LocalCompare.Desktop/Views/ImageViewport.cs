using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocalCompare.Desktop.Views;

/// <summary>所有模式都使用同一像素坐标系，切换或平移时两张图保持左上角对齐。</summary>
public sealed class ImageViewport : Control
{
    private BitmapSource? _left, _right, _heatmap;
    private ImageCompareMode _mode;
    private double _level = 0.5;
    private bool _fit = true;
    private double _scale = 1;
    private Vector _pan;
    private Point _lastPoint;
    private bool _movingDivider;
    private int PixelWidth => Math.Max(_left?.PixelWidth ?? 0, _right?.PixelWidth ?? 0);
    private int PixelHeight => Math.Max(_left?.PixelHeight ?? 0, _right?.PixelHeight ?? 0);
    private double PaneWidth => _mode == ImageCompareMode.SideBySide ? ActualWidth / 2 : ActualWidth;
    private double Density => VisualTreeHelper.GetDpi(this).DpiScaleX;
    private Point Origin => new((PaneWidth - PixelWidth * _scale) / 2 + _pan.X,
                                (ActualHeight - PixelHeight * _scale) / 2 + _pan.Y);
    private double SplitX => Origin.X + _level * PixelWidth * _scale;
    internal event Action<double>? ZoomChanged;
    internal event Action<double>? DividerMoved;

    internal void SetImages(BitmapSource? left, BitmapSource? right)
    {
        (_left, _right, _heatmap) = (left, right, null);
        Fit();
    }

    internal void SetHeatmap(BitmapSource? source)
    {
        _heatmap = source;
        InvalidateVisual();
    }

    internal void Display(ImageCompareMode mode, double level)
    {
        _mode = mode;
        _level = Math.Clamp(level, 0, 1);
        UpdateView();
    }

    internal void Fit()
    {
        _fit = true;
        _pan = default;
        UpdateView();
    }

    internal void ActualPixels()
    {
        _pan = default;
        _fit = false;
        _scale = 1 / Density;
        UpdateView();
    }

    internal void Zoom(double factor, Point? anchor = null)
    {
        if (PixelWidth == 0) return;
        var pos = anchor ?? new Point(PaneWidth / 2, ActualHeight / 2);
        if (pos.X >= PaneWidth) pos.X -= PaneWidth;
        var delta = pos - new Point(PaneWidth / 2, ActualHeight / 2);
        // 极小图适应窗口后可能已经超过常用倍率，放大操作不能反向缩小。
        double scale = Math.Clamp(_scale * factor,
            Math.Min(_scale, 1.0 / Math.Max(PixelWidth, PixelHeight)), Math.Max(_scale, 4096 / Density));
        _pan = delta - (delta - _pan) * (scale / _scale);
        _scale = scale;
        _fit = false;
        UpdateView();
    }

    private void UpdateView()
    {
        if (PixelWidth > 0 && PaneWidth > 0 && ActualHeight > 0)
        {
            if (_fit)
                _scale = Math.Min(Math.Max(1, PaneWidth - 24) / PixelWidth, Math.Max(1, ActualHeight - 24) / PixelHeight);
            double limitX = Math.Max(0, (PixelWidth * _scale - PaneWidth) / 2);
            double limitY = Math.Max(0, (PixelHeight * _scale - ActualHeight) / 2);
            _pan.X = Math.Clamp(_pan.X, -limitX, limitX);
            _pan.Y = Math.Clamp(_pan.Y, -limitY, limitY);
            RenderOptions.SetBitmapScalingMode(this, _scale * Density >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            ZoomChanged?.Invoke(_scale * Density);
        }
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        UpdateView();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _scale *= oldDpi.DpiScaleX / newDpi.DpiScaleX;
        UpdateView();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ForegroundProperty || e.Property == BackgroundProperty) InvalidateVisual();
    }

    private Brush Theme(string key) => TryFindResource(key) as Brush ?? Foreground;

    private Brush Checkerboard()
    {
        var tile = new DrawingGroup();
        using (var dc = tile.Open())
        {
            dc.DrawRectangle(Theme("PanelBrush"), null, new Rect(0, 0, 16, 16));
            dc.DrawRectangle(Theme("PlaceholderBrush"), null, new Rect(0, 0, 8, 8));
            dc.DrawRectangle(Theme("PlaceholderBrush"), null, new Rect(8, 8, 8, 8));
        }
        return new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 16, 16)
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Background, null, new Rect(RenderSize));
        if (PixelWidth == 0 || ActualHeight == 0 || PaneWidth == 0) return;
        var pattern = Checkerboard();
        var origin = Origin;
        var canvas = new Rect(origin.X, origin.Y, PixelWidth * _scale, PixelHeight * _scale);

        void Draw(BitmapSource? image)
        {
            if (image == null) return;
            dc.DrawImage(image, new Rect(origin.X, origin.Y, image.PixelWidth * _scale, image.PixelHeight * _scale));
        }

        if (_mode == ImageCompareMode.SideBySide)
        {
            for (int side = 0; side < 2; side++)
            {
                dc.PushTransform(new TranslateTransform(side * PaneWidth, 0));
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, PaneWidth, ActualHeight)));
                dc.DrawRectangle(pattern, null, canvas);
                Draw(side == 0 ? _left : _right);
                dc.Pop();
                dc.Pop();
            }
            dc.DrawRectangle(Theme("BorderBrush"), null, new Rect(PaneWidth - 0.5, 0, 1, ActualHeight));
            return;
        }
        dc.DrawRectangle(pattern, null, canvas);
        switch (_mode)
        {
            case ImageCompareMode.DiffHeatmap:
                Draw(_heatmap);
                break;
            case ImageCompareMode.Blend:
                Draw(_left);
                dc.PushOpacity(_level);
                Draw(_right);
                dc.Pop();
                break;
            case ImageCompareMode.Swipe:
                double x = SplitX;
                double boundary = Math.Clamp(x, 0, ActualWidth);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, boundary, ActualHeight)));
                Draw(_left);
                dc.Pop();
                dc.PushClip(new RectangleGeometry(new Rect(boundary, 0, ActualWidth - boundary, ActualHeight)));
                Draw(_right);
                dc.Pop();
                var accent = Theme("AccentBrush");
                dc.DrawRectangle(accent, null, new Rect(x - 1, canvas.Top, 2, canvas.Height));
                dc.DrawEllipse(accent, new Pen(Theme("PanelBrush"), 2), new Point(x, ActualHeight / 2), 8, 8);
                break;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.Delta > 0 ? 1.25 : 0.8, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (PixelWidth == 0) return;
        Focus();
        _lastPoint = e.GetPosition(this);
        _movingDivider = _mode == ImageCompareMode.Swipe && Math.Abs(_lastPoint.X - SplitX) <= 10;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point pos = e.GetPosition(this);
        bool onDivider = _mode == ImageCompareMode.Swipe && Math.Abs(pos.X - SplitX) <= 10;
        Cursor = onDivider || IsMouseCaptured && _movingDivider ? Cursors.SizeWE : Cursors.Hand;
        if (!IsMouseCaptured || PixelWidth == 0) return;
        if (_movingDivider)
            DividerMoved?.Invoke(Math.Clamp((pos.X - Origin.X) / (PixelWidth * _scale), 0, 1));
        else
        {
            _pan += pos - _lastPoint;
            UpdateView();
        }
        _lastPoint = pos;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
}
