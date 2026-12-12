using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LocalCompare.Desktop.Logic;
using Microsoft.Win32;

namespace LocalCompare.Desktop.Controls;

public partial class PathBar : UserControl
{
    private SessionView _view = null!;
    private TextBox[] Inputs => [LeftInput, RightInput, BaseInput, OutputInput];

    private string?[] Paths => [_view.Session.LeftPath, _view.Session.RightPath, _view.Session.BasePath, _view.Session.OutputPath];
    internal bool HasPendingEdit => Inputs.Where((field, i) => field.Text != (Paths[i] ?? "")).Any();

    public PathBar()
    {
        InitializeComponent();
        foreach (var field in Inputs)
        {
            field.TextChanged += (_, _) => MarkPending();
            field.SizeChanged += (_, _) => RevealName(field);
            field.LostKeyboardFocus += (_, _) => RevealName(field);
        }
    }

    private static void RevealName(TextBox box)
    {
        if (box.IsKeyboardFocusWithin) return;
        box.CaretIndex = box.Text.Length;
        box.ScrollToHorizontalOffset(box.ExtentWidth);
    }

    private void MarkPending()
    {
        if (_view == null) return;
        var paths = Paths;
        int i = 0;
        foreach (var field in Inputs)
        {
            string path = paths[i++] ?? "";
            bool changed = field.Text != path;
            field.SetResourceReference(BorderBrushProperty, changed ? "DiffBrush" : "BorderBrush");
            field.ToolTip = changed ? $"回车应用路径，Esc 撤销输入。当前路径为「{path}」" : path;
        }
    }

    internal void Attach(SessionView view)
    {
        _view = view;
        if (view.Session.Type == SessionType.TextMerge)
            BasePanel.Visibility = OutputPanel.Visibility = Visibility.Visible;
        Sync();
    }

    public void Sync()
    {
        var s = _view.Session;
        LeftInput.Text = s.LeftPath ?? "";
        RightInput.Text = s.RightPath ?? "";
        BaseInput.Text = s.BasePath ?? "";
        OutputInput.Text = s.OutputPath ?? "";
        LeftLabel.Text = (s.LeftTitle ?? "左侧") + (s.IsReadOnly || s.LeftReadOnly ? " · 只读" : "");
        RightLabel.Text = (s.RightTitle ?? "右侧") + (s.IsReadOnly || s.RightReadOnly ? " · 只读" : "");
        BaseLabel.Text = s.BaseTitle ?? "基准";
        OutputLabel.Text = s.OutputTitle ?? "输出";
        foreach (var field in Inputs)
        {
            field.IsReadOnly = _view.IsExternalMerge;
            _ = field.Dispatcher.InvokeAsync(() => RevealName(field), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        foreach (var button in new[] { PickLeft, PickRight, PickBase, PickOutput })
            button.IsEnabled = !_view.IsExternalMerge;
        Swap.IsEnabled = !_view.IsExternalMerge;
        MarkPending();
    }

    internal int SideAt(Point p)
    {
        for (int i = 0; i < Inputs.Length; i++)
        {
            var box = Inputs[i];
            if (box.IsVisible && new Rect(box.TranslatePoint(default, this), box.RenderSize).Contains(p)) return i;
        }
        return p.X < ActualWidth / 2 ? 0 : 1;
    }

    internal Task DropAsync(string path, int side)
    {
        if (!IsEnabled || _view.IsExternalMerge) return Task.CompletedTask;
        if (side < 0) side = string.IsNullOrWhiteSpace(LeftInput.Text) ? 0 : 1;
        Inputs[side].Text = path;
        return SubmitAsync();
    }

    private async void Browse(object sender, RoutedEventArgs e)
    {
        int index = int.Parse((string)((Button)sender).Tag);
        if (_view.Session.Type == SessionType.FolderCompare)
        {
            var folder = new OpenFolderDialog { Title = "选择文件夹" };
            if (Directory.Exists(Inputs[index].Text)) folder.InitialDirectory = Inputs[index].Text;
            if (folder.ShowDialog(_view.Host) != true) return;
            Inputs[index].Text = folder.FolderName;
        }
        else
        {
            FileDialog dialog = index == 3 ? new SaveFileDialog { Title = "选择合并结果路径" }
                : new OpenFileDialog { Title = "选择文件" };
            if (File.Exists(Inputs[index].Text)) dialog.FileName = Inputs[index].Text;
            if (dialog.ShowDialog(_view.Host) != true) return;
            Inputs[index].Text = dialog.FileName;
        }
        await SubmitAsync();
    }

    private async void PathKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox) return;
        if (e.Key == Key.Enter) { e.Handled = true; await SubmitAsync(); }
        else if (e.Key == Key.Escape) { e.Handled = true; Sync(); }
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await SubmitAsync();

    private async void SwapClick(object sender, RoutedEventArgs e)
    {
        (LeftInput.Text, RightInput.Text) = (RightInput.Text, LeftInput.Text);
        await SubmitAsync(true);
    }

    internal Task SubmitAsync(bool swap = false) => _view.GuardAsync(async () =>
    {
        if (!IsEnabled || _view.BusySaving) return;
        var s = _view.Session;
        var paths = Inputs.Select(t => Workspace.Full(t.Text)).ToArray();
        if (s.Type == SessionType.TextMerge && paths.Take(3).Any(p => Workspace.SamePath(p, paths[3])))
            throw new IOException("合并结果路径不能覆盖输入文件。");
        if (!await _view.MayDiscardAsync()) { Sync(); return; }
        if (swap)
        {
            (s.LeftTitle, s.RightTitle) = (s.RightTitle, s.LeftTitle);
            (s.LeftReadOnly, s.RightReadOnly) = (s.RightReadOnly, s.LeftReadOnly);
        }
        (s.LeftPath, s.RightPath, s.BasePath, s.OutputPath) = (paths[0], paths[1], paths[2], paths[3]);
        Sync();
        _view.Host.UpdateTab(_view);
        await _view.RefreshAsync();
    });
}
