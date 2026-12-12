using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LocalCompare.Core;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Desktop.Views;

public partial class ImageCompareView : SessionView
{
    private PixelComparison? _pixels;
    private CancellationTokenSource? _load, _render;
    private bool _ready;
    private double _swipe = 50, _blend = 50;

    public ImageCompareView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        Viewport.ZoomChanged += scale => ZoomLabel.Text = scale < 0.1 ? $"{scale * 100:0.##}%" : $"{scale * 100:0}%";
        Viewport.DividerMoved += ratio => Level.Value = ratio * 100;
        Tolerance.Value = Math.Min(64, (int)session.ImageOptions.Tolerance);
        var selected = session.ImageOptions.Mode switch
        {
            ImageCompareMode.DiffHeatmap => Heatmap,
            ImageCompareMode.Swipe => Swipe,
            ImageCompareMode.Blend => Blend,
            _ => SideBySide
        };
        selected.IsChecked = true;
        _ready = true;
        ApplyMode();
    }

    public override Task RefreshAsync() => GuardAsync(async () =>
    {
        _load?.Cancel();
        _render?.Cancel();
        _pixels = null;
        Viewport.SetImages(null, null);
        Summary.Visibility = Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        ZoomLabel.Text = "—";
        string? left = Session.LeftPath, right = Session.RightPath;
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            Empty.Text = "请选择左右图片";
            Status(Empty.Text);
            return;
        }
        Empty.Text = "正在读取并比较像素…";
        Status(Empty.Text);
        using var operation = _load = new CancellationTokenSource();
        var token = operation.Token;
        try
        {
            var result = await Task.Run(() =>
            {
                var (a, b) = MediaFile.Pair(left, right);
                var frameA = Decode(a, token);
                var frameB = Decode(b, token);
                a.CheckForChanges();
                b.CheckForChanges();
                var diff = new PixelComparison(frameA, frameB, token);
                return (diff, left: DisplayInfo(a, frameA), right: DisplayInfo(b, frameB),
                        imageA: Bitmap(frameA, token), imageB: Bitmap(frameB, token));
            }, token);
            token.ThrowIfCancellationRequested();
            _pixels = result.diff;
            LeftInfo.Text = $"左图   {result.left}";
            RightInfo.Text = $"右图   {result.right}";
            LeftInfo.ToolTip = LeftInfo.Text;
            RightInfo.ToolTip = RightInfo.Text;
            Summary.Visibility = Visibility.Visible;
            Viewport.SetImages(result.imageA, result.imageB);
            Empty.Visibility = Visibility.Collapsed;
            UpdateResults();
            Remember();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch
        {
            Empty.Text = "图片无法加载，请检查文件和格式";
            throw;
        }
        finally
        {
            if (ReferenceEquals(_load, operation)) _load = null;
        }
    });

    private static string DisplayInfo(MediaFile file, PixelFrame? image) =>
        image == null ? file.Size : $"{image.Width} × {image.Height}    {file.Size}";

    private static PixelFrame? Decode(MediaFile file, CancellationToken token)
    {
        if (file.Length == null) return null;
        token.ThrowIfCancellationRequested();
        try
        {
            using var stream = File.OpenRead(file.Path);
            // 按需解码第一帧。拷贝完像素立即释放文件，显示与比较都使用同一 BGRA32 数据。
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnDemand;
            source.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            source.StreamSource = stream;
            source.EndInit();
            int width = source.PixelWidth, height = source.PixelHeight;
            int count = PixelFrame.CheckSize(width, height);
            token.ThrowIfCancellationRequested();
            BitmapSource bgra = source.Format == PixelFormats.Bgra32
                ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[count * 4];
            bgra.CopyPixels(bytes, width * 4, 0);
            return new PixelFrame(width, height, bytes);
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException)
        {
            throw new InvalidDataException($"无法解码“{Path.GetFileName(file.Path)}”，请检查图片是否损坏或系统是否支持该格式。", error);
        }
    }

    private static BitmapSource? Bitmap(PixelFrame? frame, CancellationToken token)
    {
        if (frame == null) return null;
        token.ThrowIfCancellationRequested();
        var result = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null);
        result.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Bgra, frame.Width * 4, 0);
        result.Freeze();
        return result;
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplyMode();
    }

    private void ApplyMode()
    {
        ImageCompareMode mode = Heatmap.IsChecked == true ? ImageCompareMode.DiffHeatmap :
            Swipe.IsChecked == true ? ImageCompareMode.Swipe :
            Blend.IsChecked == true ? ImageCompareMode.Blend : ImageCompareMode.SideBySide;
        Session.ImageOptions = Session.ImageOptions with { Mode = mode, Tolerance = (byte)Tolerance.Value };
        LevelControls.Visibility = mode is ImageCompareMode.Swipe or ImageCompareMode.Blend
            ? Visibility.Visible : Visibility.Collapsed;
        LevelTitle.Text = mode == ImageCompareMode.Swipe ? "卷帘位置" : "右图不透明度";
        Level.Value = mode == ImageCompareMode.Swipe ? _swipe : _blend;
        UpdateLevel();
        UpdateResults();
    }

    private void LevelChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready) UpdateLevel();
    }

    private void UpdateLevel()
    {
        ImageCompareMode mode = Session.ImageOptions.Mode;
        if (mode == ImageCompareMode.Swipe) _swipe = Level.Value;
        if (mode == ImageCompareMode.Blend) _blend = Level.Value;
        LevelValue.Text = $"{Level.Value:0}%";
        Viewport.Display(mode, Level.Value / 100);
    }

    private void ToleranceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        Session.ImageOptions = Session.ImageOptions with { Tolerance = (byte)Tolerance.Value };
        UpdateResults(debounce: true);
    }

    private void UpdateResults(bool debounce = false)
    {
        var options = Session.ImageOptions;
        ToleranceValue.Text = options.Tolerance.ToString();
        if (_pixels is not { } pixels) return;
        int count = pixels.CountAbove(options.Tolerance);
        double percent = 100.0 * count / pixels.Total;
        string ratio = percent switch
        {
            > 0 and < 0.001 => "<0.001%",
            > 99.999 and < 100 => ">99.999%",
            _ => $"{percent:0.###}%"
        };
        Counts.Text = $"差异像素  {count:N0}   ·   {ratio}";
        Counts.SetResourceReference(ForegroundProperty, count == 0 ? "SameBrush" : "DiffBrush");
        Status(count > 0 ? "发现像素差异" : options.Tolerance == 0 ? "像素完全一致" : "容差内一致",
            $"{pixels.Total:N0} 个像素   {Counts.Text}");
        _render?.Cancel();
        if (options.Mode != ImageCompareMode.DiffHeatmap) Viewport.SetHeatmap(null);
        Empty.Visibility = Visibility.Collapsed;
        if (options.Mode == ImageCompareMode.DiffHeatmap)
            _ = GuardAsync(() => RenderHeatmapAsync(pixels, options.Tolerance, debounce));
    }

    private async Task RenderHeatmapAsync(PixelComparison pixels, byte tolerance, bool debounce)
    {
        using var operation = _render = new CancellationTokenSource();
        var token = operation.Token;
        if (!debounce)
        {
            Empty.Text = "正在生成差异热图…";
            Empty.Visibility = Visibility.Visible;
        }
        try
        {
            if (debounce) await Task.Delay(75, token);
            var image = await Task.Run(() =>
                Bitmap(new PixelFrame(pixels.Width, pixels.Height, pixels.Heatmap(tolerance, token)), token), token);
            token.ThrowIfCancellationRequested();
            Viewport.SetHeatmap(image);
            Empty.Visibility = Visibility.Collapsed;
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch
        {
            Viewport.SetHeatmap(null);
            Empty.Text = "热图生成失败";
            Empty.Visibility = Visibility.Visible;
            throw;
        }
        finally
        {
            if (ReferenceEquals(_render, operation)) _render = null;
        }
    }

    private void FitImage(object sender, RoutedEventArgs e) => Viewport.Fit();
    private void ActualPixels(object sender, RoutedEventArgs e) => Viewport.ActualPixels();
    private void ZoomOut(object sender, RoutedEventArgs e) => Viewport.Zoom(0.8);
    private void ZoomIn(object sender, RoutedEventArgs e) => Viewport.Zoom(1.25);

    public override void Dispose()
    {
        _load?.Cancel();
        _render?.Cancel();
        _pixels = null;
        Viewport.SetImages(null, null);
        base.Dispose();
    }
}
